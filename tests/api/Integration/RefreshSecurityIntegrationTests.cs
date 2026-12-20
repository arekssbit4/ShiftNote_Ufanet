using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShiftNote.Api.Auth;
using ShiftNote.Api.Data;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Integration;

/// <summary>
/// Интеграционные проверки refresh-механики на настоящей MySQL (только БД с 'test' в имени, см. MySqlTestHost).
/// Без переменной SHIFTNOTE_TEST_CONNECTION все тесты ниже — Skipped, а не Passed: in-memory не равен MySQL.
/// </summary>
public class RefreshSecurityIntegrationTests
{
    private static async Task<HttpClient> ClientAsync() => (await MySqlTestHost.GetAsync()).CreateClient();

    private static string UniqueLogin(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string login)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(login, "password-123", "Оператор Тест"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string login)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "password-123"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(token));

    private static async Task<AuthResponse> RefreshOkAsync(HttpClient client, string token)
    {
        var response = await RefreshAsync(client, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static async Task WithDbAsync(Func<ShiftNoteDb, Task> action)
    {
        var factory = await MySqlTestHost.GetAsync();
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ShiftNoteDb>());
    }

    [SkippableFact]
    public async Task Refresh_race_with_same_token_has_exactly_one_winner()
    {
        var client = await ClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("race"));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 4)
            .Select(async _ =>
            {
                await start.Task;
                return await RefreshAsync(client, auth.RefreshToken);
            })
            .ToArray();
        start.SetResult();
        var responses = await Task.WhenAll(tasks);

        var winners = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        Assert.Single(winners);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        var rotated = await winners[0].Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotated);
        Assert.NotEqual(auth.RefreshToken, rotated!.RefreshToken);
        // Выданный победителю токен не проверяем: запоздавший дубль попадает в ветку reuse и отзывает всё семейство
        // (AuthService.cs:86-94) — исход зависит от планировщика, это отдельный вопрос к дизайну refresh.
    }

    [SkippableFact]
    public async Task Reuse_of_rotated_token_revokes_all_active_sessions_of_user()
    {
        var client = await ClientAsync();
        var login = UniqueLogin("family");
        var session1 = await RegisterAsync(client, login);
        var session2 = await LoginAsync(client, login);
        var session3 = await LoginAsync(client, login);

        var rotated1 = await RefreshOkAsync(client, session1.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session1.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, rotated1.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session2.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session3.RefreshToken)).StatusCode);
    }

    [SkippableFact]
    public async Task Logout_revokes_only_presented_token_but_late_reuse_kills_all_sessions()
    {
        var client = await ClientAsync();
        var login = UniqueLogin("logout");
        var session1 = await RegisterAsync(client, login);
        var session2 = await LoginAsync(client, login);
        var hash1 = RefreshTokenCodec.Hash(session1.RefreshToken);
        var hash2 = RefreshTokenCodec.Hash(session2.RefreshToken);

        var logout = await client.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(session1.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        await WithDbAsync(async db =>
        {
            var row1 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == hash1);
            var row2 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == hash2);
            Assert.NotNull(row1.RevokedAt);
            Assert.Null(row2.RevokedAt);
            // В БД хранится только SHA-256 хеш (64 hex), не сам refresh-токен.
            Assert.Equal(64, row1.TokenHash.Length);
            Assert.NotEqual(session1.RefreshToken, row1.TokenHash);
            Assert.NotEqual(session2.RefreshToken, row2.TokenHash);
        });

        // Фиксируем текущую семантику: предъявление уже отозванного (в т.ч. после logout) токена
        // отзывает все активные refresh-токены пользователя — включая другую сессию (AuthService.cs:86-94).
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session1.RefreshToken)).StatusCode);
        await WithDbAsync(async db =>
        {
            var row2 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == hash2);
            Assert.NotNull(row2.RevokedAt);
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session2.RefreshToken)).StatusCode);
    }

    [SkippableFact]
    public async Task Expired_refresh_token_is_rejected()
    {
        var client = await ClientAsync();
        var auth = await RegisterAsync(client, UniqueLogin("expired"));
        var hash = RefreshTokenCodec.Hash(auth.RefreshToken);

        await WithDbAsync(db =>
            db.RefreshTokens.Where(t => t.TokenHash == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, auth.RefreshToken)).StatusCode);
    }
}
