using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MySqlConnector;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Integration;

/// <summary>
/// Интеграционные проверки личного обеда оператора (волна v0.3, GET/PUT /api/me/schedule) на реальной MySQL:
/// при регистрации обед не задаётся (волна v0.5 — оба NULL), сохранение и чтение, выключение null/null, валидация, 401 и изоляция владельцев.
/// </summary>
public class ScheduleIntegrationTests
{
    // Волна v0.5: новый пользователь получает обед null/null — клиент спрашивает обед при первом запуске.
    private static readonly ScheduleDto UnsetSchedule = new(null, null);

    private static async Task<HttpClient> CreateClientAsync()
    {
        var factory = await MySqlTestHost.GetAsync();
        return factory.CreateClient();
    }

    private static string UniqueLogin(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string login, string password = "password-123", string name = "Оператор Обед")
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(login, password, name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static HttpRequestMessage Auth(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    private static async Task<ScheduleDto> GetScheduleAsync(HttpClient client, string token)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Get, "/api/me/schedule", token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var dto = await response.Content.ReadFromJsonAsync<ScheduleDto>();
        Assert.NotNull(dto);
        return dto!;
    }

    private static async Task<ScheduleDto> PutScheduleAsync(HttpClient client, string token, ScheduleWriteRequest request)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, request));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<ScheduleDto>();
        Assert.NotNull(dto);
        return dto!;
    }

    private static async Task<(TimeSpan? Start, TimeSpan? End)> ReadScheduleRowAsync(int userId)
    {
        var connectionString = Environment.GetEnvironmentVariable(MySqlTestHost.ConnectionVariable)!;
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand("SELECT lunch_start, lunch_end FROM users WHERE id = @id", connection);
        command.Parameters.AddWithValue("@id", userId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (
            reader.IsDBNull(0) ? null : reader.GetTimeSpan(0),
            reader.IsDBNull(1) ? null : reader.GetTimeSpan(1));
    }

    private static async Task AssertProblemFieldAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, json.RootElement.GetProperty("status").GetInt32());
        var errors = json.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"В problem+json нет ошибки поля '{field}'.");
    }

    private static HttpRequestMessage AuthWithRawJson(string token, string rawJson, string mediaType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/me/schedule");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(rawJson, Encoding.UTF8, mediaType);
        return request;
    }

    // 400 problem+json от ErrorHandlingMiddleware для битого JSON / тела не того формата: без поля errors.
    private static async Task AssertMalformedBodyProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Некорректный запрос", json.RootElement.GetProperty("title").GetString());
        Assert.False(json.RootElement.TryGetProperty("errors", out _));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
    }

    [SkippableFact]
    public async Task Registration_leaves_lunch_unset_null_null()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-reg"));

        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, auth.AccessToken));

        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Null(row.Start);
        Assert.Null(row.End);
    }

    [SkippableFact]
    public async Task Put_valid_schedule_is_saved_returned_and_read_back()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-put"));
        var token = auth.AccessToken;

        // Пробелы по краям обрезаются, ответ — канонический "HH:mm".
        var saved = await PutScheduleAsync(client, token, new ScheduleWriteRequest(" 09:05 ", " 10:00 "));
        Assert.Equal(new ScheduleDto("09:05", "10:00"), saved);
        Assert.Equal(saved, await GetScheduleAsync(client, token));
        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Equal(new TimeSpan(9, 5, 0), row.Start);
        Assert.Equal(new TimeSpan(10, 0, 0), row.End);

        // Границы суток 00:00–23:59 допустимы.
        var bounds = await PutScheduleAsync(client, token, new ScheduleWriteRequest("00:00", "23:59"));
        Assert.Equal(new ScheduleDto("00:00", "23:59"), bounds);
        Assert.Equal(bounds, await GetScheduleAsync(client, token));
        var boundsRow = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Equal(new TimeSpan(0, 0, 0), boundsRow.Start);
        Assert.Equal(new TimeSpan(23, 59, 0), boundsRow.End);
    }

    [SkippableFact]
    public async Task Put_null_null_disables_lunch_and_lunch_can_be_enabled_again()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-off"));
        var token = auth.AccessToken;

        var disabled = await PutScheduleAsync(client, token, new ScheduleWriteRequest(null, null));
        Assert.Equal(new ScheduleDto(null, null), disabled);
        Assert.Equal(disabled, await GetScheduleAsync(client, token));
        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Null(row.Start);
        Assert.Null(row.End);

        // Пустые/пробельные строки — то же выключение обеда.
        var enabled = await PutScheduleAsync(client, token, new ScheduleWriteRequest("12:30", "13:15"));
        Assert.Equal(new ScheduleDto("12:30", "13:15"), enabled);
        var disabledByEmpty = await PutScheduleAsync(client, token, new ScheduleWriteRequest("   ", ""));
        Assert.Equal(new ScheduleDto(null, null), disabledByEmpty);
        Assert.Equal(disabledByEmpty, await GetScheduleAsync(client, token));

        // После выключения обед снова включается обычным PUT.
        var reenabled = await PutScheduleAsync(client, token, new ScheduleWriteRequest("12:30", "13:15"));
        Assert.Equal(new ScheduleDto("12:30", "13:15"), reenabled);
        Assert.Equal(reenabled, await GetScheduleAsync(client, token));
    }

    [SkippableFact]
    public async Task Schedule_endpoints_require_authorization()
    {
        var client = await CreateClientAsync();

        var get = await client.GetAsync("/api/me/schedule");
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal("application/problem+json", get.Content.Headers.ContentType?.MediaType);

        using var put = new HttpRequestMessage(HttpMethod.Put, "/api/me/schedule")
        {
            Content = JsonContent.Create(new ScheduleWriteRequest("09:00", "10:00"))
        };
        var putResponse = await client.SendAsync(put);
        Assert.Equal(HttpStatusCode.Unauthorized, putResponse.StatusCode);
        Assert.Equal("application/problem+json", putResponse.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task Put_validation_rejects_bad_schedule_and_keeps_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-val"));
        var token = auth.AccessToken;

        // Задано только одно поле — ошибка на пустом поле, которое нужно заполнить.
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("14:00", null))),
            "lunchEnd");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("14:00", "   "))),
            "lunchEnd");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest(null, "15:00"))),
            "lunchStart");

        // Формат строго HH:mm (00:00–23:59).
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("9:00", "15:00"))),
            "lunchStart");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("24:00", "15:00"))),
            "lunchStart");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("14:00", "15:60"))),
            "lunchEnd");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("14-00", "15:00"))),
            "lunchStart");

        // Начало должно быть строго раньше конца (по минутам).
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("14:00", "14:00"))),
            "lunchEnd");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token, new ScheduleWriteRequest("15:00", "14:00"))),
            "lunchEnd");

        // Тело null — ошибка body.
        using var nullBody = Auth(HttpMethod.Put, "/api/me/schedule", token);
        nullBody.Content = new StringContent("null", Encoding.UTF8, "application/json");
        await AssertProblemFieldAsync(await client.SendAsync(nullBody), "body");

        // Ни один отклонённый PUT не изменил сохранённый обед (после регистрации он не задан — оба NULL).
        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, token));
        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Null(row.Start);
        Assert.Null(row.End);
    }

    [SkippableFact]
    public async Task Two_users_have_independent_lunches()
    {
        var client = await CreateClientAsync();
        var first = await RegisterAsync(client, UniqueLogin("lunch-a"));
        var second = await RegisterAsync(client, UniqueLogin("lunch-b"));

        Assert.Equal(new ScheduleDto("09:00", "09:45"),
            await PutScheduleAsync(client, first.AccessToken, new ScheduleWriteRequest("09:00", "09:45")));
        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, second.AccessToken));

        Assert.Equal(new ScheduleDto("13:00", "14:00"),
            await PutScheduleAsync(client, second.AccessToken, new ScheduleWriteRequest("13:00", "14:00")));
        Assert.Equal(new ScheduleDto("09:00", "09:45"), await GetScheduleAsync(client, first.AccessToken));
        Assert.Equal(new ScheduleDto("13:00", "14:00"), await GetScheduleAsync(client, second.AccessToken));

        var firstRow = await ReadScheduleRowAsync(first.User.Id);
        var secondRow = await ReadScheduleRowAsync(second.User.Id);
        Assert.Equal(new TimeSpan(9, 0, 0), firstRow.Start);
        Assert.Equal(new TimeSpan(9, 45, 0), firstRow.End);
        Assert.Equal(new TimeSpan(13, 0, 0), secondRow.Start);
        Assert.Equal(new TimeSpan(14, 0, 0), secondRow.End);
    }

    [SkippableFact]
    public async Task Put_body_edge_cases_follow_contract_and_keep_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-edge"));
        var token = auth.AccessToken;

        // Пустое тело без Content-Type — тело обязательно: 400 errors.body.
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/schedule", token)),
            "body");

        // Битый JSON — 400 problem+json от ErrorHandlingMiddleware («Некорректный запрос», без errors).
        await AssertMalformedBodyProblemAsync(
            await client.SendAsync(AuthWithRawJson(token, "{bad json")));

        // Тело не того типа: число вместо строки — тот же 400 «Некорректный запрос».
        await AssertMalformedBodyProblemAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"lunchStart\":1400,\"lunchEnd\":\"15:00\"}")));

        // Не-ASCII цифры: строка проходит JSON, но не строгий формат HH:mm → ошибка поля lunchStart.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"lunchStart\":\"١٤:٠٠\",\"lunchEnd\":\"15:00\"}")),
            "lunchStart");

        // Не-JSON Content-Type при непустом теле — 415 problem+json (ErrorHandlingMiddleware приводит
        // стандартный пустой 415 Minimal API к общему формату).
        var textPlainResponse = await client.SendAsync(
            AuthWithRawJson(token, "{\"lunchStart\":\"09:00\",\"lunchEnd\":\"10:00\"}", "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, textPlainResponse.StatusCode);
        Assert.Equal("application/problem+json", textPlainResponse.Content.Headers.ContentType?.MediaType);
        using (var json = JsonDocument.Parse(await textPlainResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal(415, json.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Неподдерживаемый тип содержимого", json.RootElement.GetProperty("title").GetString());
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("detail").GetString()));
        }

        // Ни один отклонённый PUT не изменил сохранённый обед.
        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, token));
        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Null(row.Start);
        Assert.Null(row.End);
    }

    [SkippableFact]
    public async Task Put_empty_body_with_text_plain_content_type_returns_body_error_and_keeps_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("lunch-empty-ct"));
        var token = auth.AccessToken;

        // Контракт (docs/full-plan.md:259-262, 697-699; readme/api.md:32, 107): 415 — только для не-JSON
        // Content-Type при НЕПУСТОМ теле; пустое тело — отсутствие обязательного тела → 400 problem+json
        // с ошибкой errors.body (как у SoundEndpoints: пустое тело при любом Content-Type → 400 errors.body).
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "", "text/plain")),
            "body");

        // Отклонённый PUT не изменил сохранённый обед.
        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, token));
        var row = await ReadScheduleRowAsync(auth.User.Id);
        Assert.Null(row.Start);
        Assert.Null(row.End);
    }

    [SkippableFact]
    public async Task Put_ignores_foreign_ids_in_body_and_changes_only_token_owner()
    {
        var client = await CreateClientAsync();
        var first = await RegisterAsync(client, UniqueLogin("lunch-fa"));
        var second = await RegisterAsync(client, UniqueLogin("lunch-fb"));

        // Чужие userId/ownerId/id в теле игнорируются: владелец всегда из JWT (sub).
        var response = await client.SendAsync(AuthWithRawJson(first.AccessToken,
            $"{{\"lunchStart\":\"09:00\",\"lunchEnd\":\"09:45\",\"userId\":{second.User.Id},\"ownerId\":{second.User.Id},\"id\":{second.User.Id}}}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new ScheduleDto("09:00", "09:45"), await response.Content.ReadFromJsonAsync<ScheduleDto>());

        Assert.Equal(new ScheduleDto("09:00", "09:45"), await GetScheduleAsync(client, first.AccessToken));
        Assert.Equal(UnsetSchedule, await GetScheduleAsync(client, second.AccessToken));

        var firstRow = await ReadScheduleRowAsync(first.User.Id);
        Assert.Equal(new TimeSpan(9, 0, 0), firstRow.Start);
        Assert.Equal(new TimeSpan(9, 45, 0), firstRow.End);
        var secondRow = await ReadScheduleRowAsync(second.User.Id);
        Assert.Null(secondRow.Start);
        Assert.Null(secondRow.End);
    }
}
