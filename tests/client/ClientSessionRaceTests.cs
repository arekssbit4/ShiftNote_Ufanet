using System.Net;
using System.Net.Http.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Регрессии гонок ClientSession/ShiftNoteApiClient: поздние login/refresh/notes после logout и смены аккаунта.
/// Тесты сформулированы как требования приёмки; запоздалый результат должен быть отклонён
/// (ApiException либо SessionChangedException — оба варианта допустимы для клиента).
/// Сеть не используется: HTTP-сценарии полностью детерминированы (TaskCompletionSource-ворота).
/// </summary>
public class ClientSessionRaceTests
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
    public async Task Late_login_after_logout_must_not_restore_session()
    {
        var loginStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loginGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (session, _) = Create((request, _) =>
            TestHttp.Path(request) == "/api/auth/login"
                ? (loginStarted.TrySetResult(), loginGate.Task).Item2
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var loginTask = session.LoginAsync(new LoginRequest("operator1", "password-123"));
        await loginStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await session.LogoutAsync();
        Assert.False(session.IsAuthenticated);

        // Ответ login приходит уже после logout.
        loginGate.SetResult(TestHttp.JsonResponse(TestHttp.Auth(TestHttp.Operator(1, "operator1"), "A")));
        try
        {
            await loginTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is ApiException or SessionChangedException)
        {
            // Допустимый вариант исправления: запоздалый login отклоняется исключением.
        }

        // Требование приёмки: вход, завершившийся после logout, не должен восстанавливать сессию.
        Assert.False(session.IsAuthenticated, "Поздний ответ login после logout восстановил сессию.");
        Assert.Null(session.User);
    }

    [Fact]
    public async Task Late_register_after_logout_must_not_restore_session()
    {
        var registerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registerGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (session, _) = Create((request, _) =>
            TestHttp.Path(request) == "/api/auth/register"
                ? (registerStarted.TrySetResult(), registerGate.Task).Item2
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var registerTask = session.RegisterAsync(new RegisterRequest("operator1", "password-123", "Оператор"));
        await registerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await session.LogoutAsync();
        Assert.False(session.IsAuthenticated);

        registerGate.SetResult(TestHttp.JsonResponse(TestHttp.Auth(TestHttp.Operator(1, "operator1"), "A")));
        try
        {
            await registerTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is ApiException or SessionChangedException)
        {
        }

        Assert.False(session.IsAuthenticated, "Поздний ответ register после logout восстановил сессию.");
        Assert.Null(session.User);
    }

    [Fact]
    public async Task Late_refresh_after_logout_must_not_restore_session()
    {
        var user = TestHttp.Operator(1, "operator1");
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logoutCalls = 0;

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return TestHttp.JsonResponse(TestHttp.Auth(user, "A"));
                case "/api/notes":
                    return TestHttp.Bearer(request) == "access-A"
                        ? TestHttp.Problem(HttpStatusCode.Unauthorized)
                        : TestHttp.JsonResponse(new[] { PlannerNotes.Due(5, DateTimeOffset.UtcNow.AddMinutes(10)) });
                case "/api/auth/refresh":
                    refreshStarted.TrySetResult();
                    return await refreshGate.Task;
                case "/api/auth/logout":
                    Interlocked.Increment(ref logoutCalls);
                    return TestHttp.NoContent();
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var getTask = api.GetNotesAsync(new NotesQuery());
        await refreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Logout успевает пройти, пока refresh ещё в полёте.
        await session.LogoutAsync();
        Assert.Equal(1, logoutCalls);
        Assert.False(session.IsAuthenticated);

        refreshGate.SetResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A2")));
        var lateCompleted = false;
        try
        {
            var notes = await getTask.WaitAsync(TimeSpan.FromSeconds(5));
            lateCompleted = notes.Count == 1;
        }
        catch (Exception ex) when (ex is ApiException or SessionChangedException)
        {
            // Допустимый вариант исправления: запоздалый запрос отклоняется.
        }

        // Требование приёмки: refresh, завершившийся после logout, не восстанавливает сессию.
        Assert.False(lateCompleted, "GET, начатый до logout, завершился после logout — запоздалый refresh принят клиентом.");
        Assert.False(session.IsAuthenticated, "Поздний refresh после logout восстановил сессию.");
        Assert.Null(session.User);
    }

    [Fact]
    public async Task Late_refresh_of_previous_account_must_not_replace_new_login()
    {
        var userA = TestHttp.Operator(1, "operator-a");
        var userB = TestHttp.Operator(2, "operator-b");
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    var login = (await request.Content!.ReadFromJsonAsync<LoginRequest>(TestHttp.Json))!.Login;
                    return TestHttp.JsonResponse(TestHttp.Auth(login == "operator-b" ? userB : userA, login == "operator-b" ? "B" : "A"));
                case "/api/notes":
                    return TestHttp.Bearer(request) == "access-A"
                        ? TestHttp.Problem(HttpStatusCode.Unauthorized)
                        : TestHttp.JsonResponse(Array.Empty<NoteDto>());
                case "/api/auth/refresh":
                    refreshStarted.TrySetResult();
                    return await refreshGate.Task;
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator-a", "password-123"));
        var getTask = api.GetNotesAsync(new NotesQuery());
        await refreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Пока refresh аккаунта A в полёте, оператор входит под аккаунтом B.
        await session.LoginAsync(new LoginRequest("operator-b", "password-123"));
        Assert.Equal(userB.Id, session.User!.Id);

        refreshGate.SetResult(TestHttp.JsonResponse(TestHttp.Auth(userA, "A2")));
        try
        {
            await getTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is ApiException or SessionChangedException)
        {
            // Допустимо: запоздалый запрос отклонён.
        }

        // Требование приёмки: поздний refresh аккаунта A не должен перетирать сессию аккаунта B.
        Assert.Equal(userB.Id, session.User?.Id);
        Assert.Equal("operator-b", session.User?.Login);
    }

    [Fact]
    public async Task Late_notes_of_previous_account_must_not_be_retried_with_new_account_token()
    {
        var userA = TestHttp.Operator(1, "operator-a");
        var userB = TestHttp.Operator(2, "operator-b");
        var firstGetStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGetGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retriedWith = new List<string?>();

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    var login = (await request.Content!.ReadFromJsonAsync<LoginRequest>(TestHttp.Json))!.Login;
                    return TestHttp.JsonResponse(TestHttp.Auth(login == "operator-b" ? userB : userA, login == "operator-b" ? "B" : "A"));
                case "/api/notes":
                    var bearer = TestHttp.Bearer(request);
                    if (bearer == "access-A")
                    {
                        firstGetStarted.TrySetResult();
                        return await firstGetGate.Task;
                    }
                    retriedWith.Add(bearer);
                    return TestHttp.JsonResponse(new[] { PlannerNotes.Due(99, DateTimeOffset.UtcNow.AddMinutes(10), ticketNo: 99, text: "B-ONLY") });
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator-a", "password-123"));
        var getTask = api.GetNotesAsync(new NotesQuery());
        await firstGetStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Сессия переключена на аккаунт B, затем приходит 401 на запрос, начатый под A.
        await session.LoginAsync(new LoginRequest("operator-b", "password-123"));
        firstGetGate.SetResult(TestHttp.Problem(HttpStatusCode.Unauthorized));

        IReadOnlyList<NoteDto>? leaked = null;
        Exception? error = null;
        try
        {
            leaked = await getTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            error = ex;
        }

        // Требование приёмки: запрос, начатый под A, не должен молча повториться под токеном B и вернуть чужие данные.
        Assert.True(error is not null && leaked is null,
            $"GET, начатый под A, повторён под токеном '{string.Join(",", retriedWith)}' и вернул {leaked?.Count} записей (id={string.Join(",", leaked?.Select(n => n.Id) ?? Array.Empty<int>())}).");
        Assert.True(error is ApiException or SessionChangedException, $"Неожиданный тип отказа: {error?.GetType().Name}");
    }

    [Fact]
    public async Task Late_notes_after_logout_with_401_is_rejected_without_retry()
    {
        var userA = TestHttp.Operator(1, "operator-a");
        var firstGetStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGetGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retried = 0;

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return TestHttp.JsonResponse(TestHttp.Auth(userA, "A"));
                case "/api/notes":
                    if (TestHttp.Bearer(request) == "access-A")
                    {
                        firstGetStarted.TrySetResult();
                        return await firstGetGate.Task;
                    }
                    Interlocked.Increment(ref retried);
                    return TestHttp.JsonResponse(Array.Empty<NoteDto>());
                case "/api/auth/logout":
                    return TestHttp.NoContent();
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator-a", "password-123"));
        var getTask = api.GetNotesAsync(new NotesQuery());
        await firstGetStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await session.LogoutAsync();
        firstGetGate.SetResult(TestHttp.Problem(HttpStatusCode.Unauthorized));

        // После выхода запоздалый ответ 401 отклоняется как устаревший (SessionChangedException) либо ApiException;
        // главное — без повторного запроса под новым/старым токеном.
        var error = await Record.ExceptionAsync(() => getTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(error is ApiException or SessionChangedException, $"Неожиданный тип отказа: {error?.GetType().Name ?? "null"}");
        Assert.Equal(0, retried);
        Assert.False(session.IsAuthenticated);
    }

    [Fact]
    public async Task Late_notes_after_logout_with_200_must_not_deliver_stale_data()
    {
        var userA = TestHttp.Operator(1, "operator-a");
        var firstGetStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGetGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return TestHttp.JsonResponse(TestHttp.Auth(userA, "A"));
                case "/api/notes":
                    firstGetStarted.TrySetResult();
                    return await firstGetGate.Task;
                case "/api/auth/logout":
                    return TestHttp.NoContent();
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator-a", "password-123"));
        var getTask = api.GetNotesAsync(new NotesQuery());
        await firstGetStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Logout прошёл; сервер успел сформировать ответ на старый GET (access-токен ещё не истёк).
        await session.LogoutAsync();
        Assert.False(session.IsAuthenticated);
        firstGetGate.SetResult(TestHttp.JsonResponse(new[] { PlannerNotes.Due(7, DateTimeOffset.UtcNow.AddMinutes(10), ticketNo: 7, text: "STALE-A") }));

        IReadOnlyList<NoteDto>? notes = null;
        Exception? error = null;
        try
        {
            notes = await getTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            error = ex;
        }

        // Требование приёмки: после logout запоздавший ответ не должен приниматься клиентом.
        Assert.True(error is not null && notes is null,
            $"После logout принят запоздавший ответ GET /api/notes: {notes?.Count} записей.");
        Assert.True(error is ApiException or SessionChangedException, $"Неожиданный тип отказа: {error?.GetType().Name}");
    }

    [Fact]
    public async Task Concurrent_401_responses_share_single_refresh_and_retry_with_new_token()
    {
        var user = TestHttp.Operator(1, "operator1");
        var refreshCalls = 0;
        var retriedWith = new List<string?>();

        var (session, api) = Create(async (request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return TestHttp.JsonResponse(TestHttp.Auth(user, "A"));
                case "/api/auth/refresh":
                    Interlocked.Increment(ref refreshCalls);
                    await Task.Delay(400); // refresh в полёте достаточно долго, чтобы оба 401 успели присоединиться
                    return TestHttp.JsonResponse(TestHttp.Auth(user, "A2"));
                case "/api/notes":
                    if (TestHttp.Bearer(request) == "access-A")
                        return TestHttp.Problem(HttpStatusCode.Unauthorized);
                    lock (retriedWith) retriedWith.Add(TestHttp.Bearer(request));
                    return TestHttp.JsonResponse(Array.Empty<NoteDto>());
                default:
                    return TestHttp.Problem(HttpStatusCode.NotFound);
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var first = api.GetNotesAsync(new NotesQuery());
        var second = api.GetNotesAsync(new NotesQuery());
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, refreshCalls);
        Assert.Equal(2, retriedWith.Count);
        Assert.All(retriedWith, token => Assert.Equal("access-A2", token));
    }

    [Fact]
    public async Task Refresh_success_raises_Changed_without_user_action()
    {
        var user = TestHttp.Operator(1, "operator1");
        var (session, api) = Create((request, _) =>
        {
            switch (TestHttp.Path(request))
            {
                case "/api/auth/login":
                    return Task.FromResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A")));
                case "/api/notes":
                    return Task.FromResult(TestHttp.Bearer(request) == "access-A"
                        ? TestHttp.Problem(HttpStatusCode.Unauthorized)
                        : TestHttp.JsonResponse(Array.Empty<NoteDto>()));
                case "/api/auth/refresh":
                    return Task.FromResult(TestHttp.JsonResponse(TestHttp.Auth(user, "A2")));
                default:
                    return Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound));
            }
        });

        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        var changed = 0;
        session.Changed += () => Interlocked.Increment(ref changed);

        await api.GetNotesAsync(new NotesQuery());

        // Факт v0.2: успешный refresh поднимает Changed. Таймер простоя это не продлевает — MainForm.OnSessionChanged
        // передаёт поколение в IdleTracker, который не сбрасывает отсчёт при Changed того же поколения
        // (см. StaticContractTests.MainForm_must_not_reset_idle_timer_on_session_changed и IdleTracker в tests/host).
        Assert.Equal(1, Volatile.Read(ref changed));
    }
}
