using System.Net;
using ShiftNote.Client;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class SessionRaceTests
{
    [Fact]
    public async Task LateLoginAfterLogout_IsRejected_AndIssuedRefreshRevoked()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var loginStarted = Gates.New();
        var releaseLogin = Gates.New();
        ctx.Backend.OnLogin = async (_, _) =>
        {
            loginStarted.TrySetResult();
            await releaseLogin.Task;
            return await TestBackend.Json(TestBackend.Auth(2, "op2", "acc-2", "ref-2"));
        };

        var lateLogin = ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        await Gates.WaitAsync(loginStarted, "login started");

        await ctx.Session.LogoutAsync();
        Assert.False(ctx.Session.IsAuthenticated);
        var changedAfterLogout = ctx.CountEvents("changed");
        var resetsAfterLogout = ctx.CountEvents("reset");

        var latePairRevoked = Gates.New();
        ctx.Backend.OnLogout = (call, _) =>
        {
            if (TestBackend.BodyHasToken(call, "ref-2"))
                latePairRevoked.TrySetResult();
            return TestBackend.Status(HttpStatusCode.NoContent);
        };

        releaseLogin.TrySetResult();
        await Gates.StaleAsync(lateLogin);

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        await Gates.WaitAsync(latePairRevoked, "detached revoke of late login refresh token");
        Assert.Equal(changedAfterLogout, ctx.CountEvents("changed"));
        Assert.Equal(resetsAfterLogout, ctx.CountEvents("reset"));
    }

    [Fact]
    public async Task LateRegisterAfterLogout_IsRejected_AndIssuedRefreshRevoked()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var registerStarted = Gates.New();
        var releaseRegister = Gates.New();
        ctx.Backend.OnRegister = async (_, _) =>
        {
            registerStarted.TrySetResult();
            await releaseRegister.Task;
            return await TestBackend.Json(TestBackend.Auth(3, "op3", "acc-3", "ref-3"));
        };

        var lateRegister = ctx.Session.RegisterAsync(new RegisterRequest("op3", "pass", "Оператор 3"));
        await Gates.WaitAsync(registerStarted, "register started");

        await ctx.Session.LogoutAsync();
        var changedAfterLogout = ctx.CountEvents("changed");

        var latePairRevoked = Gates.New();
        ctx.Backend.OnLogout = (call, _) =>
        {
            if (TestBackend.BodyHasToken(call, "ref-3"))
                latePairRevoked.TrySetResult();
            return TestBackend.Status(HttpStatusCode.NoContent);
        };

        releaseRegister.TrySetResult();
        await Gates.StaleAsync(lateRegister);

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        await Gates.WaitAsync(latePairRevoked, "detached revoke of late register refresh token");
        Assert.Equal(changedAfterLogout, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task LateLoginFailureAfterLogout_DoesNotTouchState()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var loginStarted = Gates.New();
        var releaseLogin = Gates.New();
        ctx.Backend.OnLogin = async (_, _) =>
        {
            loginStarted.TrySetResult();
            await releaseLogin.Task;
            return await TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\",\"detail\":\"Неверный логин или пароль\"}");
        };

        var lateLogin = ctx.Session.LoginAsync(new LoginRequest("op2", "bad"));
        await Gates.WaitAsync(loginStarted, "login started");

        await ctx.Session.LogoutAsync();
        var changedAfterLogout = ctx.CountEvents("changed");

        releaseLogin.TrySetResult();
        await Gates.StaleAsync(lateLogin);

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Equal(changedAfterLogout, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task OverlappingLogins_FirstAppliedWins_LateLoginCannotOverride()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);

        var login1Started = Gates.New();
        var releaseLogin1 = Gates.New();
        ctx.Backend.OnLogin = async (call, _) =>
        {
            if (call.Body?.Contains("op1", StringComparison.Ordinal) == true)
            {
                login1Started.TrySetResult();
                await releaseLogin1.Task;
                return await TestBackend.Json(TestBackend.Auth(1, "op1", "acc-1", "ref-1"));
            }

            return await TestBackend.Json(TestBackend.Auth(2, "op2", "acc-2", "ref-2"));
        };

        var login1 = ctx.Session.LoginAsync(new LoginRequest("op1", "secret"));
        await Gates.WaitAsync(login1Started, "login op1 started");

        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        Assert.Equal("op2", ctx.Session.User?.Login);
        var changedAfterSecondLogin = ctx.CountEvents("changed");
        Assert.Equal(1, changedAfterSecondLogin);

        var latePairRevoked = Gates.New();
        ctx.Backend.OnLogout = (call, _) =>
        {
            if (TestBackend.BodyHasToken(call, "ref-1"))
                latePairRevoked.TrySetResult();
            return TestBackend.Status(HttpStatusCode.NoContent);
        };

        releaseLogin1.TrySetResult();
        await Gates.StaleAsync(login1);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(2, ctx.Session.User?.Id);
        Assert.Equal(changedAfterSecondLogin, ctx.CountEvents("changed"));
        await Gates.WaitAsync(latePairRevoked, "detached revoke of stale login refresh token");

        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(new[] { TestBackend.Note(5, 5) });
        var notes = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Single(notes);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-2"));
    }

    [Fact]
    public async Task RefreshSucceedsAfterLogout_DoesNotRestoreSession_AndRevokesLatePair()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var refreshStarted = Gates.New();
        var releaseRefresh = Gates.New();
        ctx.Backend.OnRefresh = async (_, _) =>
        {
            refreshStarted.TrySetResult();
            await releaseRefresh.Task;
            return await TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        };
        ctx.Backend.OnNotes = (call, _) =>
            call.Authorization == "Bearer acc-1"
                ? TestBackend.Status(HttpStatusCode.Unauthorized)
                : TestBackend.Json(Array.Empty<NoteDto>());

        var notes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(refreshStarted, "refresh started");

        await ctx.Session.LogoutAsync();
        Assert.False(ctx.Session.IsAuthenticated);
        var resetsAfterLogout = ctx.CountEvents("reset");
        var changedAfterLogout = ctx.CountEvents("changed");

        var latePairRevoked = Gates.New();
        ctx.Backend.OnLogout = (call, _) =>
        {
            if (TestBackend.BodyHasToken(call, "ref-2"))
                latePairRevoked.TrySetResult();
            return TestBackend.Status(HttpStatusCode.NoContent);
        };

        releaseRefresh.TrySetResult();
        await Gates.StaleAsync(notes);

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        await Gates.WaitAsync(latePairRevoked, "detached revoke of late refresh pair");
        Assert.Equal(resetsAfterLogout, ctx.CountEvents("reset"));
        Assert.Equal(changedAfterLogout, ctx.CountEvents("changed"));
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-1"));
        Assert.Equal(0, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-2"));
        Assert.Contains(ctx.Backend.Calls(), c => c.Path == "/api/auth/logout" && TestBackend.BodyHasToken(c, "ref-1"));
    }

    [Fact]
    public async Task RefreshSuccessAfterNewLogin_IsDiscarded_AndLatePairRevoked()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var refreshStarted = Gates.New();
        var releaseRefresh = Gates.New();
        ctx.Backend.OnRefresh = async (_, _) =>
        {
            refreshStarted.TrySetResult();
            await releaseRefresh.Task;
            return await TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        };
        ctx.Backend.OnNotes = (call, _) =>
            call.Authorization == "Bearer acc-new"
                ? TestBackend.Json(new[] { TestBackend.Note(8, 8) })
                : TestBackend.Status(HttpStatusCode.Unauthorized);

        var notes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(refreshStarted, "refresh started");

        var oldPairRevoked = Gates.New();
        var latePairRevoked = Gates.New();
        ctx.Backend.OnLogout = (call, _) =>
        {
            if (TestBackend.BodyHasToken(call, "ref-1"))
                oldPairRevoked.TrySetResult();
            if (TestBackend.BodyHasToken(call, "ref-2"))
                latePairRevoked.TrySetResult();
            return TestBackend.Status(HttpStatusCode.NoContent);
        };

        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        await Gates.WaitAsync(oldPairRevoked, "detached revoke of replaced session refresh token");
        var resetsAfterLogin = ctx.CountEvents("reset");
        var changedAfterLogin = ctx.CountEvents("changed");

        releaseRefresh.TrySetResult();
        await Gates.StaleAsync(notes);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal("op2", ctx.Session.User?.Login);
        await Gates.WaitAsync(latePairRevoked, "detached revoke of stale refresh pair");
        Assert.Equal(resetsAfterLogin, ctx.CountEvents("reset"));
        Assert.Equal(changedAfterLogin, ctx.CountEvents("changed"));

        var fresh = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Single(fresh);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-new"));
    }

    [Fact]
    public async Task RefreshFailureAfterNewLogin_DoesNotClearNewSession()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var refreshStarted = Gates.New();
        var releaseRefresh = Gates.New();
        ctx.Backend.OnRefresh = async (_, _) =>
        {
            refreshStarted.TrySetResult();
            await releaseRefresh.Task;
            return await TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\"}");
        };
        ctx.Backend.OnNotes = (call, _) =>
            call.Authorization == "Bearer acc-new"
                ? TestBackend.Json(new[] { TestBackend.Note(7, 7) })
                : TestBackend.Status(HttpStatusCode.Unauthorized);

        var notes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(refreshStarted, "refresh started");

        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        Assert.Equal("op2", ctx.Session.User?.Login);
        var resetsAfterLogin = ctx.CountEvents("reset");
        var changedAfterLogin = ctx.CountEvents("changed");

        releaseRefresh.TrySetResult();
        await Gates.StaleAsync(notes);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(2, ctx.Session.User?.Id);
        Assert.Equal(resetsAfterLogin, ctx.CountEvents("reset"));
        Assert.Equal(changedAfterLogin, ctx.CountEvents("changed"));
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-1"));

        var fresh = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Single(fresh);
        Assert.Equal(7, fresh[0].TicketNo);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-new"));
    }

    [Fact]
    public async Task LateNotesSuccessAfterLogout_IsNotReturned()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var notesStarted = Gates.New();
        var releaseNotes = Gates.New();
        ctx.Backend.OnNotes = async (_, _) =>
        {
            notesStarted.TrySetResult();
            await releaseNotes.Task;
            return await TestBackend.Json(new[] { TestBackend.Note(1, 1) });
        };

        var oldNotes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(notesStarted, "old notes started");

        await ctx.Session.LogoutAsync();
        var changedAfterLogout = ctx.CountEvents("changed");

        releaseNotes.TrySetResult();
        await Gates.StaleAsync(oldNotes);

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        Assert.Equal(changedAfterLogout, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task LateNotesSuccessAfterNewLogin_IsNotReturned_NewDataWorks()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-old", "ref-old");

        var notesStarted = Gates.New();
        var releaseNotes = Gates.New();
        ctx.Backend.OnNotes = async (call, _) =>
        {
            if (call.Authorization == "Bearer acc-old")
            {
                notesStarted.TrySetResult();
                await releaseNotes.Task;
                return await TestBackend.Json(new[] { TestBackend.Note(1, 1) });
            }

            return await TestBackend.Json(new[] { TestBackend.Note(2, 2) });
        };

        var oldNotes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(notesStarted, "old notes started");

        await ctx.Session.LogoutAsync();
        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        var changedBeforeRelease = ctx.CountEvents("changed");

        releaseNotes.TrySetResult();
        await Gates.StaleAsync(oldNotes);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal("op2", ctx.Session.User?.Login);
        Assert.Equal(changedBeforeRelease, ctx.CountEvents("changed"));

        var fresh = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Equal(2, Assert.Single(fresh).TicketNo);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-new"));
    }

    [Fact]
    public async Task LateNotesFailureAfterLogout_DoesNotTouchNewSession()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-old", "ref-old");

        var notesStarted = Gates.New();
        var releaseNotes = Gates.New();
        ctx.Backend.OnNotes = async (call, _) =>
        {
            if (call.Authorization == "Bearer acc-old")
            {
                notesStarted.TrySetResult();
                await releaseNotes.Task;
                return await TestBackend.Status(HttpStatusCode.InternalServerError, "{\"title\":\"Internal Server Error\"}");
            }

            return await TestBackend.Json(new[] { TestBackend.Note(2, 2) });
        };

        var oldNotes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(notesStarted, "old notes started");

        await ctx.Session.LogoutAsync();
        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        var resetsBeforeRelease = ctx.CountEvents("reset");
        var changedBeforeRelease = ctx.CountEvents("changed");

        releaseNotes.TrySetResult();
        await Gates.StaleAsync(oldNotes);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal("op2", ctx.Session.User?.Login);
        Assert.Equal(resetsBeforeRelease, ctx.CountEvents("reset"));
        Assert.Equal(changedBeforeRelease, ctx.CountEvents("changed"));

        var fresh = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Equal(2, Assert.Single(fresh).TicketNo);
    }

    [Fact]
    public async Task Late401FromOldRequest_DoesNotRefreshOrInvalidateNewSession()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-old", "ref-old");

        var notesStarted = Gates.New();
        var releaseNotes = Gates.New();
        ctx.Backend.OnNotes = async (call, _) =>
        {
            if (call.Authorization == "Bearer acc-old")
            {
                notesStarted.TrySetResult();
                await releaseNotes.Task;
                return await TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\"}");
            }

            return await TestBackend.Json(new[] { TestBackend.Note(2, 2) });
        };

        var oldNotes = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(notesStarted, "old notes started");

        await ctx.Session.LogoutAsync();
        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        var resetsBeforeRelease = ctx.CountEvents("reset");

        releaseNotes.TrySetResult();
        await Gates.StaleAsync(oldNotes);

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal("op2", ctx.Session.User?.Login);
        Assert.Equal(resetsBeforeRelease, ctx.CountEvents("reset"));
        Assert.Equal(0, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-old"));

        var fresh = await ctx.Api.GetNotesAsync(new NotesQuery());
        Assert.Equal(2, Assert.Single(fresh).TicketNo);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-new"));
    }

    [Fact]
    public async Task Concurrent401_SingleFlightRefresh_AllSucceed()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var refreshStarted = Gates.New();
        var releaseRefresh = Gates.New();
        var refreshCalls = 0;
        ctx.Backend.OnRefresh = async (_, _) =>
        {
            Interlocked.Increment(ref refreshCalls);
            refreshStarted.TrySetResult();
            await releaseRefresh.Task;
            return await TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        };

        var firstAttempts = 0;
        var allFirstAttempts = Gates.New();
        ctx.Backend.OnNotes = (call, _) =>
        {
            if (call.Authorization == "Bearer acc-1")
            {
                if (Interlocked.Increment(ref firstAttempts) == 5)
                    allFirstAttempts.TrySetResult();
                return TestBackend.Status(HttpStatusCode.Unauthorized);
            }

            return TestBackend.Json(new[] { TestBackend.Note(10, 10) });
        };

        var tasks = Enumerable.Range(0, 5).Select(_ => ctx.Api.GetNotesAsync(new NotesQuery())).ToArray();
        await Gates.WaitAsync(allFirstAttempts, "five first attempts");
        await Gates.WaitAsync(refreshStarted, "refresh started");

        releaseRefresh.TrySetResult();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.All(results, r => Assert.Equal(10, Assert.Single(r).TicketNo));
        Assert.Equal(1, refreshCalls);
        Assert.Equal(1, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(5, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-1"));
        Assert.Equal(5, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-2"));
        Assert.Equal(2, ctx.CountEvents("changed"));
        Assert.Equal(0, ctx.CountEvents("reset"));
    }

    [Fact]
    public async Task CancellingOneWaiter_DoesNotCancelSharedRefresh()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var refreshStarted = Gates.New();
        var releaseRefresh = Gates.New();
        var refreshCalls = 0;
        var refreshWasCancelled = true;
        ctx.Backend.OnRefresh = async (_, ct) =>
        {
            Interlocked.Increment(ref refreshCalls);
            refreshStarted.TrySetResult();
            await releaseRefresh.Task;
            refreshWasCancelled = ct.IsCancellationRequested;
            return await TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        };

        var firstAttempts = 0;
        var twoFirstAttempts = Gates.New();
        ctx.Backend.OnNotes = (call, _) =>
        {
            if (call.Authorization == "Bearer acc-1")
            {
                if (Interlocked.Increment(ref firstAttempts) == 2)
                    twoFirstAttempts.TrySetResult();
                return TestBackend.Status(HttpStatusCode.Unauthorized);
            }

            return TestBackend.Json(new[] { TestBackend.Note(11, 11) });
        };

        using var ctsA = new CancellationTokenSource();
        var taskA = ctx.Api.GetNotesAsync(new NotesQuery(), ctsA.Token);
        var taskB = ctx.Api.GetNotesAsync(new NotesQuery());
        await Gates.WaitAsync(twoFirstAttempts, "two first attempts");
        await Gates.WaitAsync(refreshStarted, "refresh started");

        ctsA.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taskA.WaitAsync(TimeSpan.FromSeconds(10)));

        releaseRefresh.TrySetResult();
        var resultB = await taskB.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(11, Assert.Single(resultB).TicketNo);
        Assert.Equal(1, refreshCalls);
        Assert.False(refreshWasCancelled);
        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-2"));
    }

    [Fact]
    public async Task Final401AfterRefresh_ClearsSessionOnce_AndDoesNotLoop()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogout = (_, _) => TestBackend.Status(HttpStatusCode.NoContent);
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnRefresh = (_, _) => TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        ctx.Backend.OnNotes = (_, _) => TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\"}");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.GetNotesAsync(new NotesQuery()));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Сессия истекла. Войдите снова.", error.Message);
        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Equal(1, ctx.CountEvents("reset"));
        Assert.Equal(3, ctx.CountEvents("changed")); // вход, применение refresh, очистка сессии
        Assert.Equal(1, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(2, ctx.Backend.Count("GET", "/api/notes"));

        var again = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.GetNotesAsync(new NotesQuery()));
        Assert.Equal("Требуется вход в систему.", again.Message);
        Assert.Equal(2, ctx.Backend.Count("GET", "/api/notes"));
        Assert.Equal(1, ctx.CountEvents("reset"));
    }

    [Fact]
    public async Task Logout_ClearsLocallyBeforeServerRevokeReturns_AndRevokeDoesNotTouchNewSession()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var revokeStarted = Gates.New();
        var releaseRevoke = Gates.New();
        var revokeBody = default(string);
        ctx.Backend.OnLogout = async (call, _) =>
        {
            revokeBody = call.Body;
            revokeStarted.TrySetResult();
            await releaseRevoke.Task;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };

        var logout = ctx.Session.LogoutAsync();
        await Gates.WaitAsync(revokeStarted, "revoke started");

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        Assert.Equal(1, ctx.CountEvents("reset"));
        Assert.Equal(2, ctx.CountEvents("changed"));
        Assert.False(logout.IsCompleted);
        Assert.False(ctx.Session.LastCleanupSucceeded);

        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));

        releaseRevoke.TrySetResult();
        await logout.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal("op2", ctx.Session.User?.Login);
        Assert.Contains("\"ref-1\"", revokeBody);
    }

    [Fact]
    public async Task Logout_WhenRevokeFails_StillClearsLocally_AndNewLoginWorks()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnLogout = (_, _) => throw new HttpRequestException("offline");

        await ctx.Session.LogoutAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Null(ctx.Session.User);
        Assert.Equal(1, ctx.CountEvents("reset"));
        Assert.Equal(2, ctx.CountEvents("changed"));
        Assert.False(ctx.Session.LastCleanupSucceeded);

        ctx.Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(2, "op2", "acc-new", "ref-new"));
        await ctx.Session.LoginAsync(new LoginRequest("op2", "secret"));
        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(3, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task SecondLogout_WhileFirstRevokePending_ReturnsImmediately()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var revokeStarted = Gates.New();
        var releaseRevoke = Gates.New();
        ctx.Backend.OnLogout = async (_, _) =>
        {
            revokeStarted.TrySetResult();
            await releaseRevoke.Task;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };

        var first = ctx.Session.LogoutAsync();
        await Gates.WaitAsync(revokeStarted, "revoke started");

        var second = ctx.Session.LogoutAsync();
        await second.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Equal(1, ctx.CountEvents("reset"));
        Assert.Equal(1, ctx.Backend.Count("POST", "/api/auth/logout"));

        releaseRevoke.TrySetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CleanerWithoutWebView_ReportsFailureHonestly()
    {
        var ctx = new TestContext();
        Assert.False(await ctx.Cleaner.ClearAsync());
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        await ctx.Session.LogoutAsync();
        Assert.False(ctx.Session.LastCleanupSucceeded);
    }
}
