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
/// Интеграционные проверки громкости звука уведомлений (волна v0.3, GET/PUT /api/me/sound) на реальной MySQL:
/// дефолт 40 при регистрации, сохранение и чтение, границы 0/100, валидация, 401 и изоляция владельцев.
/// </summary>
public class SoundIntegrationTests
{
    private static readonly SoundSettingsDto DefaultSound = new(40);

    private static async Task<HttpClient> CreateClientAsync()
    {
        var factory = await MySqlTestHost.GetAsync();
        return factory.CreateClient();
    }

    private static string UniqueLogin(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string login, string password = "password-123", string name = "Оператор Звук")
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

    private static async Task<SoundSettingsDto> GetSoundAsync(HttpClient client, string token)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Get, "/api/me/sound", token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var dto = await response.Content.ReadFromJsonAsync<SoundSettingsDto>();
        Assert.NotNull(dto);
        return dto!;
    }

    private static async Task<SoundSettingsDto> PutSoundAsync(HttpClient client, string token, int? volume)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Put, "/api/me/sound", token, new SoundSettingsWriteRequest(volume)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<SoundSettingsDto>();
        Assert.NotNull(dto);
        return dto!;
    }

    private static async Task<int> ReadVolumeRowAsync(int userId)
    {
        var connectionString = Environment.GetEnvironmentVariable(MySqlTestHost.ConnectionVariable)!;
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand("SELECT sound_volume FROM users WHERE id = @id", connection);
        command.Parameters.AddWithValue("@id", userId);
        var value = await command.ExecuteScalarAsync();
        Assert.NotNull(value);
        return Convert.ToInt32(value);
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
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/me/sound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // mediaType == "" → Content-Type не задаём (проверка поведения «без Content-Type»).
        request.Content = mediaType.Length == 0
            ? new ByteArrayContent(Encoding.UTF8.GetBytes(rawJson))
            : new StringContent(rawJson, Encoding.UTF8, mediaType);
        return request;
    }

    [SkippableFact]
    public async Task Registration_creates_default_sound_volume_40()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-reg"));

        Assert.Equal(DefaultSound, await GetSoundAsync(client, auth.AccessToken));
        Assert.Equal(40, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Put_valid_volume_is_saved_returned_and_read_back_including_bounds_0_and_100()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-put"));
        var token = auth.AccessToken;

        var saved = await PutSoundAsync(client, token, 73);
        Assert.Equal(new SoundSettingsDto(73), saved);
        Assert.Equal(saved, await GetSoundAsync(client, token));
        Assert.Equal(73, await ReadVolumeRowAsync(auth.User.Id));

        // 0 («без звука») — валидное значение: не должно подменяться DEFAULT-ом 40 ни в UPDATE, ни в БД.
        var muted = await PutSoundAsync(client, token, 0);
        Assert.Equal(new SoundSettingsDto(0), muted);
        Assert.Equal(muted, await GetSoundAsync(client, token));
        Assert.Equal(0, await ReadVolumeRowAsync(auth.User.Id));

        // 100 — полный уровень встроенного сигнала.
        var full = await PutSoundAsync(client, token, 100);
        Assert.Equal(new SoundSettingsDto(100), full);
        Assert.Equal(full, await GetSoundAsync(client, token));
        Assert.Equal(100, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Put_validation_rejects_out_of_range_missing_and_null_volume_and_keeps_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-val"));
        var token = auth.AccessToken;

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/sound", token, new SoundSettingsWriteRequest(101))),
            "soundVolume");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/sound", token, new SoundSettingsWriteRequest(-1))),
            "soundVolume");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/sound", token, new SoundSettingsWriteRequest(null))),
            "soundVolume");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":null}")),
            "soundVolume");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{}")),
            "soundVolume");

        // Ни один отклонённый PUT не изменил сохранённую громкость.
        Assert.Equal(DefaultSound, await GetSoundAsync(client, token));
        Assert.Equal(40, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Put_without_body_or_with_malformed_json_returns_body_error()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-body"));
        var token = auth.AccessToken;

        // PUT без тела вовсе.
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, "/api/me/sound", token)),
            "body");
        // Литерал null.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "null")),
            "body");
        // Битый JSON.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{bad json")),
            "body");
        // JSON не того типа: массив и строка вместо числа.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "[73]")),
            "body");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":\"громко\"}")),
            "body");
        // Число в виде строки не приводится к int (NumberHandling.Strict): "5" — неверный тип, errors.body.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":\"5\"}")),
            "body");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":true}")),
            "body");

        // Сохранённая громкость не изменилась.
        Assert.Equal(DefaultSound, await GetSoundAsync(client, token));
        Assert.Equal(40, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Put_with_non_json_content_type_returns_415_problem_json_and_keeps_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-ct"));
        var token = auth.AccessToken;

        // Валидный JSON, но Content-Type text/plain — 415 problem+json, значение не меняется.
        var textPlain = await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":73}", "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, textPlain.StatusCode);
        Assert.Equal("application/problem+json", textPlain.Content.Headers.ContentType?.MediaType);
        using (var json = JsonDocument.Parse(await textPlain.Content.ReadAsStringAsync()))
        {
            Assert.Equal(415, json.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Неподдерживаемый тип содержимого", json.RootElement.GetProperty("title").GetString());
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("detail").GetString()));
            Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
        }

        // Без Content-Type с непустым телом — тоже 415 (как у остальных JSON-эндпоинтов).
        var noContentType = await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":73}", ""));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, noContentType.StatusCode);

        // Пустое тело при не-JSON Content-Type — всё равно 400 errors.body, а не 415
        // (по контракту 415 только для непустого тела; SoundEndpoints проверяет Content-Type после чтения тела).
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "", "text/plain")),
            "body");

        // application/json с параметром charset принимается (проверяется штатным JsonContent и AuthWithRawJson).
        Assert.Equal(new SoundSettingsDto(73), await PutSoundAsync(client, token, 73));
        Assert.Equal(new SoundSettingsDto(73), await GetSoundAsync(client, token));
        Assert.Equal(73, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Put_fractional_sound_volume_returns_body_error_and_keeps_saved_value()
    {
        var client = await CreateClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("sound-frac"));
        var token = auth.AccessToken;

        // soundVolume — строго целое 0..100: дробные числа не усекаются и не округляются (5.0 — не 5),
        // при строгом чтении int это ошибка десериализации → 400 на errors.body.
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":5.0}")),
            "body");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":5.5}")),
            "body");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":-0.5}")),
            "body");
        await AssertProblemFieldAsync(
            await client.SendAsync(AuthWithRawJson(token, "{\"soundVolume\":1e2}")),
            "body");

        // Ни один отклонённый PUT не изменил сохранённую громкость (в т.ч. 5.0 не сохранилось как 5).
        Assert.Equal(DefaultSound, await GetSoundAsync(client, token));
        Assert.Equal(40, await ReadVolumeRowAsync(auth.User.Id));
    }

    [SkippableFact]
    public async Task Sound_endpoints_require_authorization()
    {
        var client = await CreateClientAsync();

        var get = await client.GetAsync("/api/me/sound");
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal("application/problem+json", get.Content.Headers.ContentType?.MediaType);

        using var put = new HttpRequestMessage(HttpMethod.Put, "/api/me/sound")
        {
            Content = JsonContent.Create(new SoundSettingsWriteRequest(73))
        };
        var putResponse = await client.SendAsync(put);
        Assert.Equal(HttpStatusCode.Unauthorized, putResponse.StatusCode);
        Assert.Equal("application/problem+json", putResponse.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task Two_users_have_independent_sound_volumes()
    {
        var client = await CreateClientAsync();
        var first = await RegisterAsync(client, UniqueLogin("sound-a"));
        var second = await RegisterAsync(client, UniqueLogin("sound-b"));

        Assert.Equal(new SoundSettingsDto(73), await PutSoundAsync(client, first.AccessToken, 73));
        Assert.Equal(DefaultSound, await GetSoundAsync(client, second.AccessToken));

        // Чужие id в теле игнорируются: владелец всегда из JWT (sub), поэтому меняется только первый.
        using var foreignIds = AuthWithRawJson(first.AccessToken,
            $"{{\"soundVolume\":55,\"userId\":{second.User.Id},\"ownerId\":{second.User.Id},\"id\":{second.User.Id}}}");
        var foreignResponse = await client.SendAsync(foreignIds);
        Assert.Equal(HttpStatusCode.OK, foreignResponse.StatusCode);
        Assert.Equal(new SoundSettingsDto(55), await foreignResponse.Content.ReadFromJsonAsync<SoundSettingsDto>());
        Assert.Equal(DefaultSound, await GetSoundAsync(client, second.AccessToken));

        Assert.Equal(new SoundSettingsDto(0), await PutSoundAsync(client, second.AccessToken, 0));
        Assert.Equal(new SoundSettingsDto(55), await GetSoundAsync(client, first.AccessToken));
        Assert.Equal(new SoundSettingsDto(0), await GetSoundAsync(client, second.AccessToken));

        Assert.Equal(55, await ReadVolumeRowAsync(first.User.Id));
        Assert.Equal(0, await ReadVolumeRowAsync(second.User.Id));
    }
}
