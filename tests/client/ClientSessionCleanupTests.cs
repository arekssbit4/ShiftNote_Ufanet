using System.Net;
using System.Net.Http.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Очистка локального состояния/события Reset+Changed при logout, истечении refresh и transient-сбоях.
/// WebViewDataCleaner в unit-harness без подключённого BlazorWebView детерминированно возвращает false
/// (LastCleanupSucceeded = false); реальная очистка localStorage/WebView2 проверяется только в native E2E.
/// </summary>
public class ClientSessionCleanupTests
{
    private static (ClientSession Session, ShiftNoteApiClient Api) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        var http = TestHttp.Client(new ScriptedHandler(handler));
        var dispatcher = new UiDispatcher();
        var session = new ClientSession(http, dispatcher, new WebViewDataCleaner(dispatcher));
        return (session, new ShiftNoteApiClient(http, session));
    }

    [Fact]
    public async Task Logout_clears_state_and_fires_reset_and_changed_once_with_presented_refresh_token()
    {
        var user = TestHttp.Operator(1, "operator1");
        var logoutBodies = new List<RefreshRequest>();

        var (session, _) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return TestHttp.JsonResponse(TestHttp.Auth(user, "A"));
                case "/api/auth/logout":
                    var body = await request.Content!.ReadFromJsonAsync<RefreshRequest>(TestHttp.Json);
                    lock (logoutBodies) logoutBodies.Add(body!);
                    return TestHttp.NoContent();
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var changed = 0;
        var resets = 0;
        session.Changed += () => Interlocked.Increment(ref changed);
        session.Reset += () => Interlocked.Increment(ref resets);

        await session.LogoutAsync();

        Assert.False(session.IsAuthenticated);
        Assert.Null(session.User);
        Assert.Equal(1, resets);
        Assert.Equal(1, changed);
        var presented = Assert.Single(logoutBodies);
        Assert.Equal("refresh-A", presented.RefreshToken);
        // WebView не подключён: ClearAsync детерминированно возвращает false (реальная очистка — только native E2E).
        Assert.False(session.LastCleanupSucceeded);

        // Повторный logout без сессии: HTTP-вызова нет, Reset/Changed повторно не поднимаются.
        await session.LogoutAsync();
        Assert.Equal(1, resets);
        Assert.Equal(1, changed);
        Assert.Single(logoutBodies);
    }

    [Fact]
    public async Task Logout_still_clears_local_state_when_server_revoke_fails()
    {
        var user = TestHttp.Operator(1, "operator1");
        var logoutCalls = 0;

        var (session, _) = Create((request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return Task.FromResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A")));
                case "/api/auth/logout":
                    Interlocked.Increment(ref logoutCalls);
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.InternalServerError));
                default:
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound));
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var changed = 0;
        var resets = 0;
        session.Changed += () => Interlocked.Increment(ref changed);
        session.Reset += () => Interlocked.Increment(ref resets);

        await session.LogoutAsync(); // best effort: ошибка сервера не должна выбрасываться наружу

        Assert.Equal(1, logoutCalls);
        Assert.False(session.IsAuthenticated);
        Assert.Null(session.User);
        Assert.Equal(1, resets);
        Assert.Equal(1, changed);
        Assert.False(session.LastCleanupSucceeded);
    }

    [Fact]
    public async Task Rejected_refresh_clears_session_and_runs_cleanup_notification()
    {
        var user = TestHttp.Operator(1, "operator1");

        var (session, api) = Create((request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return Task.FromResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A")));
                case "/api/notes":
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.Unauthorized));
                case "/api/auth/refresh":
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.Unauthorized));
                default:
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound));
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var changed = 0;
        var resets = 0;
        session.Changed += () => Interlocked.Increment(ref changed);
        session.Reset += () => Interlocked.Increment(ref resets);

        var error = await Assert.ThrowsAsync<ApiException>(() => api.GetNotesAsync(new NotesQuery()));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Сессия истекла. Войдите снова.", error.Message);
        Assert.False(session.IsAuthenticated);
        Assert.Null(session.User);
        Assert.Equal(1, resets);
        Assert.Equal(1, changed);
        Assert.False(session.LastCleanupSucceeded);
    }

    [Fact]
    public async Task Transient_refresh_500_keeps_session_and_does_not_reset()
    {
        var user = TestHttp.Operator(1, "operator1");
        var refreshCalls = 0;

        var (session, api) = Create((request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return Task.FromResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A")));
                case "/api/notes":
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.Unauthorized));
                case "/api/auth/refresh":
                    Interlocked.Increment(ref refreshCalls);
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.InternalServerError));
                default:
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound));
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var changed = 0;
        var resets = 0;
        session.Changed += () => Interlocked.Increment(ref changed);
        session.Reset += () => Interlocked.Increment(ref resets);

        var error = await Assert.ThrowsAsync<ApiException>(() => api.GetNotesAsync(new NotesQuery()));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Equal(1, refreshCalls);
        // Временный 5xx refresh не должен разлогинивать оператора и запускать очистку.
        Assert.True(session.IsAuthenticated);
        Assert.Equal(user.Id, session.User?.Id);
        Assert.Equal(0, resets);
        Assert.Equal(0, changed);
    }
}
