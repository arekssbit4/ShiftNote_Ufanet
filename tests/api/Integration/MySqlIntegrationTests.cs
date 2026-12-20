using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Integration;

internal sealed class MySqlApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    public const string TestJwtKey = "integration-test-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = TestJwtKey,
                ["ConnectionStrings:Default"] = connectionString
            });
        });
    }
}

internal static class MySqlTestHost
{
    public const string ConnectionVariable = "SHIFTNOTE_TEST_CONNECTION";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MySqlApiFactory? _factory;

    public static async Task<MySqlApiFactory> GetAsync(CancellationToken ct = default)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        Skip.If(string.IsNullOrWhiteSpace(connectionString),
            $"MySQL для интеграционных тестов не настроена: переменная {ConnectionVariable} не задана.");

        var csb = new MySqlConnectionStringBuilder(connectionString);
        Skip.If(!csb.Database.Contains("test", StringComparison.OrdinalIgnoreCase),
            $"База '{csb.Database}' не похожа на тестовую (в имени нет 'test') — тест пропущен.");

        if (_factory is not null) return _factory;

        await Gate.WaitAsync(ct);
        try
        {
            if (_factory is null)
            {
                var factory = new MySqlApiFactory(connectionString!);
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ShiftNoteDb>();
                await db.Database.MigrateAsync(ct);
                _factory = factory;
            }
            return _factory;
        }
        finally
        {
            Gate.Release();
        }
    }
}

public class MySqlIntegrationTests
{
    private static readonly TagDto[] SystemTags =
    [
        new("avaria", "Авария", "#F87171", true),
        new("oplata", "Оплата", "#FBBF24", true),
        new("nastroika", "Настройка", "#60A5FA", true),
        new("zhaloba", "Жалоба", "#E879F9", true),
        new("drugoe", "Другое", "#6E727C", true)
    ];

    private static async Task<HttpClient> CreateClientAsync()
    {
        var factory = await MySqlTestHost.GetAsync();
        return factory.CreateClient();
    }

    private static string UniqueLogin(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string login, string password = "password-123", string name = "Оператор Тест")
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

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<T>();
        Assert.NotNull(value);
        return value!;
    }

    private static NoteWriteRequest Note(
        string text = "Перезвонить после перезагрузки роутера",
        string tag = "oplata",
        DateTimeOffset? remindAt = null) => new(text, tag, remindAt);

    private static async Task<NoteDto> CreateNoteAsync(HttpClient client, string token, NoteWriteRequest request)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, request));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<NoteDto>(response);
    }

    private static async Task<NoteDto> PatchStatusAsync(HttpClient client, string token, int id, string status)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/status", token, new NoteStatusRequest(status)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<NoteDto>(response);
    }

    private static async Task<TagDto> CreateTagAsync(HttpClient client, string token, TagCreateRequest request)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, request));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<TagDto>(response);
    }

    private static async Task AssertProblemFieldAsync(HttpResponseMessage response, HttpStatusCode expected, string field)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)expected, json.RootElement.GetProperty("status").GetInt32());
        var errors = json.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"В problem+json нет ошибки поля '{field}'.");
    }

    private static async Task AssertBodyIsNullErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = json.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"В problem+json нет ошибки поля '{field}'.");
    }

    [SkippableFact]
    public async Task Register_login_refresh_rotation_and_logout()
    {
        var client = await CreateClientAsync();
        var login = UniqueLogin("auth");
        var before = DateTimeOffset.UtcNow;

        var registered = await RegisterAsync(client, login.ToUpperInvariant());
        Assert.Equal(login, registered.User.Login);
        Assert.False(string.IsNullOrWhiteSpace(registered.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(registered.RefreshToken));
        Assert.True(registered.ExpiresAt > before);
        Assert.True(registered.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(16));

        var duplicate = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(login, "password-123", "Другой"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("application/problem+json", duplicate.Content.Headers.ContentType?.MediaType);

        var badRegistration = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("x", "1", ""));
        Assert.Equal(HttpStatusCode.BadRequest, badRegistration.StatusCode);
        using (var problem = JsonDocument.Parse(await badRegistration.Content.ReadAsStringAsync()))
        {
            var errors = problem.RootElement.GetProperty("errors");
            Assert.True(errors.TryGetProperty("login", out _));
            Assert.True(errors.TryGetProperty("password", out _));
            Assert.True(errors.TryGetProperty("name", out _));
        }

        var wrongLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "wrong-password-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongLogin.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "password-123"));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var loggedIn = await ReadAsync<AuthResponse>(loginResponse);
        Assert.Equal(registered.User.Id, loggedIn.User.Id);
        Assert.NotEqual(registered.RefreshToken, loggedIn.RefreshToken);

        var refreshResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(loggedIn.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var rotated = await ReadAsync<AuthResponse>(refreshResponse);
        Assert.NotEqual(loggedIn.RefreshToken, rotated.RefreshToken);
        Assert.Equal(registered.User.Id, rotated.User.Id);

        // Повторное предъявление старого refresh-токена отклоняется и гасит все активные токены пользователя.
        var reuse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(loggedIn.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        var afterReuse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);

        var freshResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "password-123"));
        var fresh = await ReadAsync<AuthResponse>(freshResponse);

        var logout = await client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(fresh.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var afterLogout = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(fresh.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
        var repeatedLogout = await client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(fresh.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, repeatedLogout.StatusCode);

        var unknown = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("unknown-refresh-token"));
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
    }

    [SkippableFact]
    public async Task Notes_crud_is_owner_scoped_and_foreign_ids_return_404()
    {
        var client = await CreateClientAsync();
        var userA = await RegisterAsync(client, UniqueLogin("owner-a"));
        var userB = await RegisterAsync(client, UniqueLogin("owner-b"));

        var createResponse = await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userA.AccessToken, Note()));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await ReadAsync<NoteDto>(createResponse);
        Assert.True(created.Id > 0);
        Assert.Equal(1, created.TicketNo);
        Assert.Equal("open", created.Status);
        Assert.Equal("oplata", created.Tag);
        Assert.Equal("none", created.CbState);
        Assert.Null(created.RemindAt);
        Assert.False(created.IsOverdue);
        Assert.Equal(TimeSpan.Zero, created.CreatedAt.Offset);
        Assert.Equal($"/api/notes/{created.Id}", createResponse.Headers.Location?.OriginalString);

        var listA = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes", userA.AccessToken)));
        Assert.Contains(listA, n => n.Id == created.Id);
        var listB = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes", userB.AccessToken)));
        Assert.DoesNotContain(listB, n => n.Id == created.Id);

        var foreignRequests = new[]
        {
            Auth(HttpMethod.Get, $"/api/notes/{created.Id}", userB.AccessToken),
            Auth(HttpMethod.Put, $"/api/notes/{created.Id}", userB.AccessToken, Note(text: "Чужая правка")),
            Auth(HttpMethod.Delete, $"/api/notes/{created.Id}", userB.AccessToken),
            Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/reminder", userB.AccessToken, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(10))),
            Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/status", userB.AccessToken, new NoteStatusRequest("done"))
        };
        foreach (var request in foreignRequests)
        {
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var afterForeign = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{created.Id}", userA.AccessToken)));
        Assert.Equal("Перезвонить после перезагрузки роутера", afterForeign.Text);
        Assert.Equal("open", afterForeign.Status);
        Assert.Equal(1, afterForeign.TicketNo);

        var updateResponse = await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", userA.AccessToken, Note(text: "Обновлённый текст")));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await ReadAsync<NoteDto>(updateResponse);
        Assert.Equal("Обновлённый текст", updated.Text);
        Assert.Equal(created.TicketNo, updated.TicketNo);
        Assert.Equal("open", updated.Status);

        var deleteResponse = await client.SendAsync(Auth(HttpMethod.Delete, $"/api/notes/{created.Id}", userA.AccessToken));
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{created.Id}", userA.AccessToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Auth(HttpMethod.Delete, $"/api/notes/{created.Id}", userA.AccessToken))).StatusCode);
    }

    [SkippableFact]
    public async Task Ticket_numbers_are_auto_incremented_per_owner_and_never_reused()
    {
        var client = await CreateClientAsync();
        var userA = await RegisterAsync(client, UniqueLogin("tickets-a"));
        var userB = await RegisterAsync(client, UniqueLogin("tickets-b"));

        var a1 = await CreateNoteAsync(client, userA.AccessToken, Note(text: "A1"));
        var a2 = await CreateNoteAsync(client, userA.AccessToken, Note(text: "A2"));
        var a3 = await CreateNoteAsync(client, userA.AccessToken, Note(text: "A3"));
        Assert.Equal(new[] { 1, 2, 3 }, new[] { a1.TicketNo, a2.TicketNo, a3.TicketNo });

        var b1 = await CreateNoteAsync(client, userB.AccessToken, Note(text: "B1"));
        var b2 = await CreateNoteAsync(client, userB.AccessToken, Note(text: "B2"));
        Assert.Equal(new[] { 1, 2 }, new[] { b1.TicketNo, b2.TicketNo });

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Auth(HttpMethod.Delete, $"/api/notes/{a2.Id}", userA.AccessToken))).StatusCode);

        var a4 = await CreateNoteAsync(client, userA.AccessToken, Note(text: "A4"));
        Assert.Equal(4, a4.TicketNo);
        var b3 = await CreateNoteAsync(client, userB.AccessToken, Note(text: "B3"));
        Assert.Equal(3, b3.TicketNo);

        var edited = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{a1.Id}", userA.AccessToken, Note(text: "A1 правка", tag: "avaria"))));
        Assert.Equal(1, edited.TicketNo);
        Assert.Equal("open", edited.Status);

        var listA = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?sort=old", userA.AccessToken)));
        Assert.Equal(new[] { 1, 3, 4 }, listA.Select(n => n.TicketNo).ToArray());
    }

    [SkippableFact]
    public async Task Concurrent_note_creates_get_distinct_ticket_numbers()
    {
        var client = await CreateClientAsync();
        var user = await RegisterAsync(client, UniqueLogin("tickets-race"));

        var attempts = Enumerable.Range(0, 8)
            .Select(i => client.SendAsync(Auth(HttpMethod.Post, "/api/notes", user.AccessToken, Note(text: $"Параллельная заметка {i}"))))
            .ToArray();
        var responses = await Task.WhenAll(attempts);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var tickets = new List<int>();
        foreach (var response in responses)
            tickets.Add((await ReadAsync<NoteDto>(response)).TicketNo);
        Assert.Equal(Enumerable.Range(1, 8).ToArray(), tickets.OrderBy(t => t).ToArray());
    }

    [SkippableFact]
    public async Task Tags_create_list_and_validate_custom_tags()
    {
        var client = await CreateClientAsync();
        var user = await RegisterAsync(client, UniqueLogin("tags"));
        var token = user.AccessToken;

        var initial = await ReadAsync<List<TagDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/tags", token)));
        Assert.Equal(SystemTags, initial);

        var vipResponse = await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("  VIP  ")));
        Assert.Equal(HttpStatusCode.Created, vipResponse.StatusCode);
        // P3-3: 201 обязан нести Location на реальный маршрут списка тегов владельца.
        Assert.Equal("/api/tags", vipResponse.Headers.Location?.OriginalString);
        var vip = await ReadAsync<TagDto>(vipResponse);
        Assert.Equal("VIP", vip.Key);
        Assert.Equal("VIP", vip.Label);
        Assert.Equal("#F87171", vip.Color);
        Assert.False(vip.IsSystem);

        var urgent = await CreateTagAsync(client, token, new TagCreateRequest("Срочно", "#4ade80"));
        Assert.Equal("Срочно", urgent.Key);
        Assert.Equal("Срочно", urgent.Label);
        Assert.Equal("#4ADE80", urgent.Color);
        Assert.False(urgent.IsSystem);

        var list = await ReadAsync<List<TagDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/tags", token)));
        Assert.Equal(7, list.Count);
        Assert.Equal(SystemTags, list.Take(5).ToArray());
        Assert.Equal([vip, urgent], list.Skip(5).ToArray());

        foreach (var badLabel in new[] { "", "   ", new string('т', 33) })
            await AssertProblemFieldAsync(
                await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest(badLabel))),
                HttpStatusCode.BadRequest, "label");

        foreach (var duplicate in new[] { "VIP", "vip", "  Vip  ", "СРОЧНО" })
            await AssertProblemFieldAsync(
                await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest(duplicate))),
                HttpStatusCode.BadRequest, "label");

        foreach (var systemCollision in new[] { "avaria", "AVARIA", "Оплата", "оплата", "Другое", "zhaloba" })
            await AssertProblemFieldAsync(
                await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest(systemCollision))),
                HttpStatusCode.BadRequest, "label");

        foreach (var badColor in new[] { "red", "#12345", "#1234567", "#GGGGGG", "123456" })
            await AssertProblemFieldAsync(
                await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("Цветной", badColor))),
                HttpStatusCode.BadRequest, "color");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", token, new TagCreateRequest("Цветной", "#12345")))).StatusCode);

        var afterInvalid = await ReadAsync<List<TagDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/tags", token)));
        Assert.Equal(7, afterInvalid.Count);
    }

    [SkippableFact]
    public async Task Tags_are_isolated_between_owners()
    {
        var client = await CreateClientAsync();
        var userA = await RegisterAsync(client, UniqueLogin("tags-iso-a"));
        var userB = await RegisterAsync(client, UniqueLogin("tags-iso-b"));

        var alpha = await CreateTagAsync(client, userA.AccessToken, new TagCreateRequest("Альфа"));
        var beta = await CreateTagAsync(client, userB.AccessToken, new TagCreateRequest("Бета"));

        var listA = await ReadAsync<List<TagDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/tags", userA.AccessToken)));
        var listB = await ReadAsync<List<TagDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/tags", userB.AccessToken)));
        Assert.Contains(listA, t => !t.IsSystem && t.Key == "Альфа");
        Assert.DoesNotContain(listB, t => t.Key == "Альфа");
        Assert.Contains(listB, t => !t.IsSystem && t.Key == "Бета");
        Assert.DoesNotContain(listA, t => t.Key == "Бета");
        Assert.Equal(6, listA.Count);
        Assert.Equal(6, listB.Count);

        var own = await CreateNoteAsync(client, userA.AccessToken, Note(tag: " альфа "));
        Assert.Equal("Альфа", own.Tag);
        Assert.Equal(alpha.Key, own.Tag);

        var ownB = await CreateNoteAsync(client, userB.AccessToken, Note(tag: beta.Key));
        Assert.Equal("Бета", ownB.Tag);

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userA.AccessToken, Note(tag: "Бета"))),
            HttpStatusCode.BadRequest, "tag");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userB.AccessToken, Note(tag: "Альфа"))),
            HttpStatusCode.BadRequest, "tag");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userA.AccessToken, Note(tag: "other"))),
            HttpStatusCode.BadRequest, "tag");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userA.AccessToken, Note(tag: "   "))),
            HttpStatusCode.BadRequest, "tag");

        var updated = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{ownB.Id}", userB.AccessToken, Note(text: "Обновлено", tag: "бета"))));
        Assert.Equal("Бета", updated.Tag);
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{ownB.Id}", userB.AccessToken, Note(text: "Чужой тег", tag: "Альфа"))),
            HttpStatusCode.BadRequest, "tag");

        Assert.Equal("VIP", (await CreateTagAsync(client, userA.AccessToken, new TagCreateRequest("VIP"))).Key);
        Assert.Equal("VIP", (await CreateTagAsync(client, userB.AccessToken, new TagCreateRequest("VIP"))).Key);
    }

    [SkippableFact]
    public async Task Status_patch_switches_open_done_and_done_clears_reminder()
    {
        var client = await CreateClientAsync();
        var userA = await RegisterAsync(client, UniqueLogin("status-a"));
        var userB = await RegisterAsync(client, UniqueLogin("status-b"));
        var token = userA.AccessToken;

        var future = DateTimeOffset.UtcNow.AddMinutes(20);
        var created = await CreateNoteAsync(client, token, Note(remindAt: future));
        Assert.Equal("open", created.Status);
        Assert.Equal("pending", created.CbState);
        Assert.NotNull(created.RemindAt);

        var done = await PatchStatusAsync(client, token, created.Id, " DONE ");
        Assert.Equal("done", done.Status);
        Assert.Null(done.RemindAt);
        Assert.Equal("none", done.CbState);
        Assert.False(done.IsOverdue);
        Assert.Equal(created.TicketNo, done.TicketNo);
        Assert.Equal(created.Text, done.Text);

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/reminder", token, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(15)))),
            HttpStatusCode.BadRequest, "action");

        var reopened = await PatchStatusAsync(client, token, created.Id, "open");
        Assert.Equal("open", reopened.Status);
        Assert.Null(reopened.RemindAt);
        Assert.Equal("none", reopened.CbState);

        var reminded = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/reminder", token, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(15)))));
        Assert.Equal("pending", reminded.CbState);

        var doneAgain = await PatchStatusAsync(client, token, created.Id, "done");
        Assert.Equal("done", doneAgain.Status);
        Assert.Null(doneAgain.RemindAt);
        Assert.Equal("none", doneAgain.CbState);

        var reopenedAgain = await PatchStatusAsync(client, token, created.Id, "open");
        Assert.Equal("open", reopenedAgain.Status);

        foreach (var badStatus in new[] { "closed", "overdue", "", "   " })
            await AssertProblemFieldAsync(
                await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/status", token, new NoteStatusRequest(badStatus))),
                HttpStatusCode.BadRequest, "status");

        using var nullBody = new HttpRequestMessage(HttpMethod.Patch, $"/api/notes/{created.Id}/status");
        nullBody.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        nullBody.Content = new StringContent("null", Encoding.UTF8, "application/json");
        await AssertBodyIsNullErrorAsync(await client.SendAsync(nullBody), "body");

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/status", userB.AccessToken, new NoteStatusRequest("done")))).StatusCode);
        var untouched = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{created.Id}", token)));
        Assert.Equal("open", untouched.Status);
    }

    [SkippableFact]
    public async Task Note_write_contract_create_and_put_validation()
    {
        var client = await CreateClientAsync();
        var userA = await RegisterAsync(client, UniqueLogin("write-a"));
        var userB = await RegisterAsync(client, UniqueLogin("write-b"));
        var token = userA.AccessToken;

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(remindAt: DateTimeOffset.UtcNow.AddMinutes(-1)))),
            HttpStatusCode.BadRequest, "remindAt");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(text: "   "))),
            HttpStatusCode.BadRequest, "text");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(tag: "unknown"))),
            HttpStatusCode.BadRequest, "tag");

        var created = await CreateNoteAsync(client, token, Note(text: "Первая", tag: "avaria"));
        Assert.Equal(1, created.TicketNo);
        Assert.Equal("open", created.Status);
        Assert.Equal("avaria", created.Tag);
        Assert.Equal("none", created.CbState);

        var future = DateTimeOffset.UtcNow.AddMinutes(30);
        var updateResponse = await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token, new NoteWriteRequest("Обновлено", "nastroika", future)));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await ReadAsync<NoteDto>(updateResponse);
        Assert.Equal("Обновлено", updated.Text);
        Assert.Equal("nastroika", updated.Tag);
        Assert.Equal(1, updated.TicketNo);
        Assert.Equal("open", updated.Status);
        Assert.Equal("pending", updated.CbState);
        // Сервер нормализует RemindAt к целым секундам (P2-1).
        Assert.Equal(NoteRules.TruncateToSeconds(future.UtcDateTime), updated.RemindAt!.Value.UtcDateTime);
        Assert.Equal(0, updated.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);

        await PatchStatusAsync(client, token, created.Id, "done");

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token, new NoteWriteRequest("Правка", "oplata", DateTimeOffset.UtcNow.AddMinutes(10)))),
            HttpStatusCode.BadRequest, "remindAt");

        var doneEdit = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token, new NoteWriteRequest("Правка решённой", "zhaloba", null))));
        Assert.Equal("Правка решённой", doneEdit.Text);
        Assert.Equal("zhaloba", doneEdit.Tag);
        Assert.Equal("done", doneEdit.Status);
        Assert.Equal(1, doneEdit.TicketNo);
        Assert.Null(doneEdit.RemindAt);
        Assert.Equal("none", doneEdit.CbState);

        var foreignPut = await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", userB.AccessToken, new NoteWriteRequest("Чужая", "oplata", null)));
        Assert.Equal(HttpStatusCode.NotFound, foreignPut.StatusCode);
        Assert.Equal("application/problem+json", foreignPut.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task Reminder_lifecycle_overdue_and_validation()
    {
        var client = await CreateClientAsync();
        var user = await RegisterAsync(client, UniqueLogin("reminder"));
        var token = user.AccessToken;

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(remindAt: DateTimeOffset.UtcNow.AddMinutes(-1)))),
            HttpStatusCode.BadRequest, "remindAt");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(text: " "))),
            HttpStatusCode.BadRequest, "text");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", token, Note(tag: "other"))),
            HttpStatusCode.BadRequest, "tag");

        var future = DateTimeOffset.UtcNow.AddMinutes(20);
        var created = await CreateNoteAsync(client, token, Note(remindAt: future));
        Assert.Equal("pending", created.CbState);
        // Сервер нормализует RemindAt к целым секундам (P2-1).
        Assert.Equal(NoteRules.TruncateToSeconds(future.UtcDateTime), created.RemindAt!.Value.UtcDateTime);
        Assert.Equal(0, created.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);
        Assert.False(created.IsOverdue);
        Assert.Equal("open", created.Status);
        var id = created.Id;

        var snoozeBefore = DateTimeOffset.UtcNow;
        var snoozed = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("snooze"))));
        var snoozeAfter = DateTimeOffset.UtcNow;
        Assert.Equal("pending", snoozed.CbState);
        Assert.InRange(snoozed.RemindAt!.Value, snoozeBefore.AddMinutes(5).AddSeconds(-2), snoozeAfter.AddMinutes(5).AddSeconds(2));

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(-1)))),
            HttpStatusCode.BadRequest, "remindAt");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("set"))),
            HttpStatusCode.BadRequest, "remindAt");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("postpone"))),
            HttpStatusCode.BadRequest, "action");

        var called = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("done"))));
        Assert.Equal("done", called.CbState);
        Assert.False(called.IsOverdue);
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{id}/reminder", token, new ReminderRequest("snooze"))),
            HttpStatusCode.BadRequest, "action");

        var due = await CreateNoteAsync(client, token, Note(text: "Просроченный", remindAt: DateTimeOffset.UtcNow.AddSeconds(1)));
        Assert.Equal(2, due.TicketNo);
        await Task.Delay(1600);

        var overdue = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{due.Id}", token)));
        Assert.True(overdue.IsOverdue);
        var overdueList = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?status=overdue", token)));
        Assert.Contains(overdueList, n => n.Id == due.Id && n.IsOverdue);

        var edited = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{due.Id}", token, Note(text: "Уточнить статус", tag: "oplata", remindAt: overdue.RemindAt))));
        Assert.Equal("pending", edited.CbState);
        Assert.True(edited.IsOverdue);
        Assert.Equal(2, edited.TicketNo);
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{due.Id}", token, Note(text: "Уточнить статус", tag: "oplata", remindAt: DateTimeOffset.UtcNow.AddMinutes(-30)))),
            HttpStatusCode.BadRequest, "remindAt");

        var missed = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{due.Id}/reminder", token, new ReminderRequest("missed"))));
        Assert.Equal("missed", missed.CbState);
        Assert.False(missed.IsOverdue);
        var overdueAfterMissed = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?status=overdue", token)));
        Assert.DoesNotContain(overdueAfterMissed, n => n.Id == due.Id);

        var setAgain = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{due.Id}/reminder", token, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(15)))));
        Assert.Equal("pending", setAgain.CbState);

        var resolved = await PatchStatusAsync(client, token, due.Id, "done");
        Assert.Equal("done", resolved.Status);
        Assert.Equal("none", resolved.CbState);
        Assert.Null(resolved.RemindAt);
        Assert.False(resolved.IsOverdue);
        Assert.Equal(2, resolved.TicketNo);
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{due.Id}/reminder", token, new ReminderRequest("set", DateTimeOffset.UtcNow.AddMinutes(15)))),
            HttpStatusCode.BadRequest, "action");
    }

    private static async Task ExecuteSqlAsync(string sql, params (string Name, object Value)[] parameters)
    {
        var connectionString = Environment.GetEnvironmentVariable(MySqlTestHost.ConnectionVariable)!;
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    [SkippableFact]
    public async Task Snoozed_overdue_note_can_be_saved_with_same_time_in_seconds()
    {
        var client = await CreateClientAsync();
        var user = await RegisterAsync(client, UniqueLogin("remind-ms"));
        var token = user.AccessToken;

        var created = await CreateNoteAsync(client, token, Note(text: "Перезвонить", remindAt: DateTimeOffset.UtcNow.AddMinutes(15)));
        var snoozed = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Patch, $"/api/notes/{created.Id}/reminder", token, new ReminderRequest("snooze"))));
        Assert.Equal("pending", snoozed.CbState);
        // Snooze нормализует время к целым секундам.
        Assert.Equal(0, snoozed.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);

        // Эмулируем старую запись: перезвон в прошлом и с миллисекундами (как ставила прежняя версия snooze).
        await ExecuteSqlAsync(
            "UPDATE notes SET remind_at = CAST(CONCAT(DATE_FORMAT(remind_at - INTERVAL 1 HOUR, '%Y-%m-%d %H:%i:%s'), '.500000') AS DATETIME(6)) WHERE id = @id",
            ("@id", created.Id));

        var overdue = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{created.Id}", token)));
        Assert.True(overdue.IsOverdue);
        Assert.Equal("pending", overdue.CbState);
        Assert.NotEqual(0, overdue.RemindAt!.Value.Millisecond);

        // UI присылает то же время, но без миллисекунд (в поле ввода только секунды).
        var sameSecond = new DateTimeOffset(
            overdue.RemindAt.Value.UtcDateTime.Year, overdue.RemindAt.Value.UtcDateTime.Month,
            overdue.RemindAt.Value.UtcDateTime.Day, overdue.RemindAt.Value.UtcDateTime.Hour,
            overdue.RemindAt.Value.UtcDateTime.Minute, overdue.RemindAt.Value.UtcDateTime.Second,
            TimeSpan.Zero);

        var putResponse = await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token,
            new NoteWriteRequest("Правка только текста", "oplata", sameSecond)));
        Assert.Equal(HttpStatusCode.OK, putResponse.StatusCode);
        var edited = await ReadAsync<NoteDto>(putResponse);
        Assert.Equal("Правка только текста", edited.Text);
        Assert.Equal("pending", edited.CbState);
        Assert.True(edited.IsOverdue);
        Assert.Equal(sameSecond.UtcDateTime, edited.RemindAt!.Value.UtcDateTime);
        Assert.Equal(created.TicketNo, edited.TicketNo);

        var persisted = await ReadAsync<NoteDto>(await client.SendAsync(Auth(HttpMethod.Get, $"/api/notes/{created.Id}", token)));
        Assert.Equal(sameSecond.UtcDateTime, persisted.RemindAt!.Value.UtcDateTime);
        Assert.Equal("pending", persisted.CbState);

        // Изменение времени на другое прошлое по-прежнему запрещено.
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token,
                new NoteWriteRequest("Правка", "oplata", sameSecond.AddSeconds(-1)))),
            HttpStatusCode.BadRequest, "remindAt");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"/api/notes/{created.Id}", token,
                new NoteWriteRequest("Правка", "oplata", DateTimeOffset.UtcNow.AddMinutes(-5)))),
            HttpStatusCode.BadRequest, "remindAt");
    }

    [SkippableFact]
    public async Task List_filters_search_and_sort_work_against_mysql()
    {
        var client = await CreateClientAsync();
        var user = await RegisterAsync(client, UniqueLogin("list"));
        var token = user.AccessToken;
        var now = DateTimeOffset.UtcNow;

        await CreateTagAsync(client, token, new TagCreateRequest("VIP", "#4ade80"));

        var a = await CreateNoteAsync(client, token, Note(text: "Роутер перезагрузить", tag: "oplata", remindAt: now.AddMinutes(60)));
        await Task.Delay(40);
        var b = await CreateNoteAsync(client, token, Note(text: "Оплата не прошла", tag: "avaria"));
        await Task.Delay(40);
        var c = await CreateNoteAsync(client, token, Note(text: "Вопрос закрыт", tag: "oplata"));
        await PatchStatusAsync(client, token, c.Id, "done");
        await Task.Delay(40);
        var d = await CreateNoteAsync(client, token, Note(text: "Клиент VIP", tag: "VIP"));

        Assert.Equal(new[] { 1, 2, 3, 4 }, new[] { a.TicketNo, b.TicketNo, c.TicketNo, d.TicketNo });

        var all = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes", token)));
        Assert.Equal(new[] { d.Id, c.Id, b.Id, a.Id }, all.Select(n => n.Id).ToArray());

        var old = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?sort=old", token)));
        Assert.Equal(new[] { a.Id, b.Id, c.Id, d.Id }, old.Select(n => n.Id).ToArray());

        var byRemind = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?sort=remind", token)));
        Assert.Equal(new[] { a.Id, d.Id, c.Id, b.Id }, byRemind.Select(n => n.Id).ToArray());

        var open = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?status=open", token)));
        Assert.Equal(new[] { d.Id, b.Id, a.Id }, open.Select(n => n.Id).ToArray());

        var done = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?status=done", token)));
        Assert.Equal(new[] { c.Id }, done.Select(n => n.Id).ToArray());

        var oplata = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?tag=oplata", token)));
        Assert.Equal(new[] { c.Id, a.Id }, oplata.Select(n => n.Id).ToArray());

        var avaria = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?tag=avaria", token)));
        Assert.Equal(new[] { b.Id }, avaria.Select(n => n.Id).ToArray());

        var custom = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?tag=VIP", token)));
        Assert.Equal(new[] { d.Id }, custom.Select(n => n.Id).ToArray());

        var missingTag = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?tag=missing", token)));
        Assert.Empty(missingTag);

        var searchTicket = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=2", token)));
        Assert.Equal(new[] { b.Id }, searchTicket.Select(n => n.Id).ToArray());

        var searchTicket4 = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=4", token)));
        Assert.Equal(new[] { d.Id }, searchTicket4.Select(n => n.Id).ToArray());

        var searchText = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=" + Uri.EscapeDataString("ОПЛАТА не"), token)));
        Assert.Equal(new[] { b.Id }, searchText.Select(n => n.Id).ToArray());

        var searchMixed = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=" + Uri.EscapeDataString("vip"), token)));
        Assert.Equal(new[] { d.Id }, searchMixed.Select(n => n.Id).ToArray());

        var searchNone = await ReadAsync<List<NoteDto>>(await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=" + Uri.EscapeDataString("нет такого"), token)));
        Assert.Empty(searchNone);

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?status=closed", token)),
            HttpStatusCode.BadRequest, "status");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?sort=random", token)),
            HttpStatusCode.BadRequest, "sort");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?tag=" + new string('t', 65), token)),
            HttpStatusCode.BadRequest, "tag");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Get, "/api/notes?q=" + new string('x', 101), token)),
            HttpStatusCode.BadRequest, "q");
    }

    [SkippableFact]
    public async Task Concurrent_refresh_claims_token_exactly_once()
    {
        var factory = await MySqlTestHost.GetAsync();
        var client = factory.CreateClient();
        var user = await RegisterAsync(client, UniqueLogin("race-refresh"));

        // Параллельные запросы с одним refresh-токеном: атомарный claim в БД пропускает ровно один.
        var attempts = Enumerable.Range(0, 8)
            .Select(_ => client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(user.RefreshToken)))
            .ToArray();
        var responses = await Task.WhenAll(attempts);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        var rotated = await ReadAsync<AuthResponse>(winner);
        Assert.NotEqual(user.RefreshToken, rotated.RefreshToken);

        // Проигравшие гонку предъявили уже отозванный токен — сработала детекция reuse, новый токен тоже погашен.
        var afterRace = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterRace.StatusCode);
    }

    [SkippableFact]
    public async Task Concurrent_logout_is_idempotent_and_revokes_token()
    {
        var factory = await MySqlTestHost.GetAsync();
        var client = factory.CreateClient();
        var user = await RegisterAsync(client, UniqueLogin("race-logout"));

        var attempts = Enumerable.Range(0, 5)
            .Select(_ => client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(user.RefreshToken)))
            .ToArray();
        var responses = await Task.WhenAll(attempts);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));

        var refreshAfterLogout = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(user.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogout.StatusCode);

        var repeated = await client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(user.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
    }
}
