using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using ShiftNote.Api.Auth;
using ShiftNote.Api.Data;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Api;

/// <summary>
/// Пробелы приёмки v0.1, закрытые на уровне HTTP-конвейера без MySQL:
/// истёкший/ещё не валидный JWT, отсутствие/некорректность owner-claim (sub), protected paths,
/// UTF-8 границы пароля и валидация заметок до обращения к БД.
/// Конвейерный PipelineWebFactory смотрит на закрытый порт 1, поэтому любой запрос, дошедший до БД, даёт 500 problem+json.
/// </summary>
public class JwtAndValidationPipelineTests : IClassFixture<PipelineWebFactory>
{
    private readonly PipelineWebFactory _factory;

    public JwtAndValidationPipelineTests(PipelineWebFactory factory) => _factory = factory;

    private static readonly JwtOptions PipelineJwt = new(
        PipelineWebFactory.TestJwtKey, "ShiftNote", "ShiftNote.Client", 15, 14);

    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static string ServiceToken(DateTimeOffset now, int userId = 7, string role = "operator") =>
        new JwtTokenService(PipelineJwt)
            .CreateAccessToken(new User { Id = userId, Login = "operator1", Name = "Оператор", Role = role }, now).Token;

    private static string HandToken(DateTimeOffset notBefore, DateTimeOffset expires, params (string Type, string Value)[] claims)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(PipelineWebFactory.TestJwtKey));
        var token = new JwtSecurityToken(
            issuer: "ShiftNote",
            audience: "ShiftNote.Client",
            claims: claims.Select(c => new Claim(c.Type, c.Value)),
            notBefore: notBefore.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static HttpRequestMessage WithToken(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected, params string[] errorKeys)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)expected, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("title").GetString()));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
        if (errorKeys.Length > 0)
        {
            var errors = json.RootElement.GetProperty("errors");
            foreach (var key in errorKeys)
                Assert.True(errors.TryGetProperty(key, out _), $"В problem+json нет ошибки поля '{key}'.");
        }
    }

    [Fact]
    public async Task Service_issued_token_passes_auth_owner_claim_and_reaches_query_validation()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Get, "/api/notes?status=closed", ServiceToken(DateTimeOffset.UtcNow));

        var response = await client.SendAsync(request);

        // 400 (валидация запроса), а не 401: токен принят, MapInboundClaims=false сохранил "sub", RequireOwner его прочитал.
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "status");
    }

    [Fact]
    public async Task Expired_service_token_is_rejected_with_401_problem()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Get, "/api/notes", ServiceToken(DateTimeOffset.UtcNow.AddMinutes(-30)));

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Not_yet_valid_token_is_rejected_with_401_problem()
    {
        var client = _factory.CreateClient();
        var utcNow = DateTimeOffset.UtcNow;
        var token = HandToken(utcNow.AddMinutes(5), utcNow.AddMinutes(15), ("sub", "7"));
        using var request = WithToken(HttpMethod.Get, "/api/notes", token);

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(null)]   // claim sub отсутствует вовсе
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("7.5")]
    [InlineData("99999999999999999999")] // переполнение int
    public async Task Token_without_valid_owner_claim_is_rejected_before_validation(string? sub)
    {
        var client = _factory.CreateClient();
        var utcNow = DateTimeOffset.UtcNow;
        var claims = sub is null
            ? new[] { ("unique_name", "operator1"), ("name", "Оператор") }
            : new[] { ("sub", sub), ("unique_name", "operator1") };
        var token = HandToken(utcNow.AddMinutes(-1), utcNow.AddMinutes(10), claims);
        // status=closed дал бы 400, если бы выполнение дошло до валидации запроса.
        using var request = WithToken(HttpMethod.Get, "/api/notes?status=closed", token);

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("empty-text", "text")]
    [InlineData("long-text", "text")]
    [InlineData("empty-tag", "tag")]
    [InlineData("past-remind", "remindAt")]
    public async Task Notes_create_validation_rejects_bad_payload_before_database(string scenario, string expectedField)
    {
        var client = _factory.CreateClient();
        var valid = new NoteWriteRequest("Текст", "oplata", null);
        var payload = scenario switch
        {
            "empty-text" => valid with { Text = " " },
            "long-text" => valid with { Text = new string('x', 4001) },
            "empty-tag" => valid with { Tag = "   " },
            "past-remind" => valid with { RemindAt = DateTimeOffset.UtcNow.AddMinutes(-5) },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var request = WithToken(HttpMethod.Post, "/api/notes", ServiceToken(DateTimeOffset.UtcNow), payload);

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, expectedField);
    }

    [Fact]
    public async Task Notes_create_with_null_body_returns_400_body_error()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/notes");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ServiceToken(DateTimeOffset.UtcNow));
        request.Content = new StringContent("null", Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "body");
    }

    [Theory]
    [InlineData("ab", "password-123", "Имя", "login")]
    [InlineData("bad login!", "password-123", "Имя", "login")]
    [InlineData("limituser", "short77", "Имя", "password")]        // 7 символов < 8
    [InlineData("limituser", "a-73-bytes", "Имя", "password")]     // см. следующий кейс: 73 ASCII-байта
    [InlineData("limituser", "пароль-123", "   ", "name")]
    public async Task Register_validation_rejects_bad_fields_before_database(string login, string password, string name, string expectedField)
    {
        var client = _factory.CreateClient();
        var actualPassword = password == "a-73-bytes" ? new string('a', 73) : password;

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(login, actualPassword, name));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, expectedField);
    }

    [Fact]
    public async Task Register_validation_rejects_utf8_password_over_72_bytes()
    {
        var client = _factory.CreateClient();
        // 37 кириллических 'я' = 37 символов (>= 8), но 74 байта UTF-8 (> 72): проверка обязана считать байты, а не Length.
        var password = new string('я', 37);

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("limituser", password, "Имя"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "password");
    }

    [Fact]
    public async Task Register_accepts_utf8_password_at_72_byte_boundary_and_fails_only_at_database()
    {
        var client = _factory.CreateClient();
        var exact72Bytes = new string('я', 36); // 36 * 2 = 72 байта

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("limituser", exact72Bytes, "Имя"));

        // Валидация пройдена (не 400 и в теле нет errors.password); дальше — попытка БД на закрытом порту 1.
        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Auth_endpoints_are_anonymous_and_validate_body_before_database()
    {
        var client = _factory.CreateClient();

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("   ", ""));
        await AssertProblemAsync(login, HttpStatusCode.BadRequest, "login", "password");

        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("   "));
        await AssertProblemAsync(refresh, HttpStatusCode.BadRequest, "refreshToken");

        var logout = await client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(""));
        await AssertProblemAsync(logout, HttpStatusCode.BadRequest, "refreshToken");
    }

    [Fact]
    public async Task Malformed_json_body_returns_400_problem_details()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Content = new StringContent("{bad json", Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Malformed_json_body_on_authorized_route_returns_400_problem_details()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Post, "/api/notes", ServiceToken(DateTimeOffset.UtcNow));
        request.Content = new StringContent("{bad json", Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("PUT", "/api/me/schedule")]
    [InlineData("PUT", "/api/me/sound")]
    [InlineData("POST", "/api/notes")]
    [InlineData("POST", "/api/tags")]
    public async Task Non_json_content_type_returns_415_problem_details(string method, string path)
    {
        var client = _factory.CreateClient();
        using var request = WithToken(new HttpMethod(method), path, ServiceToken(DateTimeOffset.UtcNow));
        request.Content = new StringContent("{\"x\":1}", Encoding.UTF8, "text/plain");

        var response = await client.SendAsync(request);

        // Единый формат для 415: и минимальный API-биндинг, и ручной разбор тела (SoundEndpoints/ScheduleEndpoints) отдают problem+json.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(415, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Неподдерживаемый тип содержимого", json.RootElement.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("detail").GetString()));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
    }

    [Fact]
    public async Task Operator_token_gets_403_problem_json_on_admin_users()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Get, "/api/admin/users", ServiceToken(DateTimeOffset.UtcNow));

        var response = await client.SendAsync(request);

        // Аутентифицирован, но роль operator не проходит политику "Admin" → 403 problem+json от событий JwtBearer.
        await AssertProblemAsync(response, HttpStatusCode.Forbidden);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Доступ запрещён", json.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Admin_role_token_passes_admin_policy_and_reaches_database()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Get, "/api/admin/users", ServiceToken(DateTimeOffset.UtcNow, 1, "admin"));

        var response = await client.SendAsync(request);

        // 500 (БД недоступна в конвейерном тесте), а не 401/403: политика "Admin" пропустила токен с ролью admin.
        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task Status_patch_validation_rejects_unknown_status_before_database()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Patch, "/api/notes/1/status", ServiceToken(DateTimeOffset.UtcNow), new NoteStatusRequest("closed"));

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "status");
    }

    [Fact]
    public async Task Status_patch_with_null_body_returns_400_body_error()
    {
        var client = _factory.CreateClient();
        using var request = WithToken(HttpMethod.Patch, "/api/notes/1/status", ServiceToken(DateTimeOffset.UtcNow));
        request.Content = new StringContent("null", Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "body");
    }

    [Fact]
    public async Task Tags_create_validation_rejects_bad_label_and_color_before_database()
    {
        var client = _factory.CreateClient();
        var token = ServiceToken(DateTimeOffset.UtcNow);

        using var emptyLabel = WithToken(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("   ", null));
        await AssertProblemAsync(await client.SendAsync(emptyLabel), HttpStatusCode.BadRequest, "label");

        using var longLabel = WithToken(HttpMethod.Post, "/api/tags", token, new TagCreateRequest(new string('т', 33), null));
        await AssertProblemAsync(await client.SendAsync(longLabel), HttpStatusCode.BadRequest, "label");

        using var badColor = WithToken(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("VIP", "red"));
        await AssertProblemAsync(await client.SendAsync(badColor), HttpStatusCode.BadRequest, "color");

        using var badColorHex = WithToken(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("VIP", "#GGGGGG"));
        await AssertProblemAsync(await client.SendAsync(badColorHex), HttpStatusCode.BadRequest, "color");
    }
}
