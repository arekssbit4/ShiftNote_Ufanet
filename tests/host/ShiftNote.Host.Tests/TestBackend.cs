using System.Net;
using System.Text;
using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Host.Tests;

internal sealed class TestContext
{
    private readonly List<string> _events = new();

    public TestContext()
    {
        Http = new HttpClient(Backend) { BaseAddress = new Uri("http://shiftnote.test/") };
        Cleaner = new WebViewDataCleaner(Dispatcher);
        Session = new ClientSession(Http, Dispatcher, Cleaner);
        Api = new ShiftNoteApiClient(Http, Session);
        Session.Changed += () => { lock (_events) _events.Add("changed"); };
        Session.Reset += () => { lock (_events) _events.Add("reset"); };
    }

    public TestBackend Backend { get; } = new();
    public UiDispatcher Dispatcher { get; } = new();
    public WebViewDataCleaner Cleaner { get; }
    public HttpClient Http { get; }
    public ClientSession Session { get; }
    public ShiftNoteApiClient Api { get; }

    public int CountEvents(string name)
    {
        lock (_events)
            return _events.Count(e => e == name);
    }

    public Task LoginAsync(int id, string login, string access, string refresh)
    {
        Backend.OnLogin = (_, _) => TestBackend.Json(TestBackend.Auth(id, login, access, refresh));
        return Session.LoginAsync(new LoginRequest(login, "secret"));
    }
}

internal sealed class TestBackend : HttpMessageHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly List<Call> _calls = new();

    public sealed record Call(string Method, string Path, string Url, string? Authorization, string? Body);

    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnLogin { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnRegister { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnRefresh { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnLogout { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnNotes { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnTags { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnSchedule { get; set; }
    public Func<Call, CancellationToken, Task<HttpResponseMessage>>? OnSound { get; set; }

    public static Task<HttpResponseMessage> Json(object value, HttpStatusCode status = HttpStatusCode.OK)
    {
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json")
        });
    }

    public static Task<HttpResponseMessage> Status(HttpStatusCode status, string? json = null)
    {
        var response = new HttpResponseMessage(status);
        if (json is not null)
            response.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return Task.FromResult(response);
    }

    public static AuthResponse Auth(int id, string login, string access, string refresh)
        => new(new UserDto(id, login, login.ToUpperInvariant()), access, refresh, DateTimeOffset.UtcNow.AddMinutes(15));

    public static NoteDto Note(int id, int ticketNo)
        => new(
            id,
            ticketNo,
            "Текст заметки",
            "avaria",
            "open",
            null,
            "pending",
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 9, 5, 0, TimeSpan.Zero),
            false);

    public static bool BodyHasToken(Call call, string token)
        => call.Body?.Contains($"\"{token}\"", StringComparison.Ordinal) == true;

    public int Count(string method, string path)
    {
        lock (_gate)
            return _calls.Count(c => c.Method == method && c.Path == path);
    }

    public int CountAuth(string method, string path, string authorization)
    {
        lock (_gate)
            return _calls.Count(c => c.Method == method && c.Path == path && c.Authorization == authorization);
    }

    public Call[] Calls()
    {
        lock (_gate)
            return _calls.ToArray();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var call = new Call(request.Method.Method, path, request.RequestUri.PathAndQuery, request.Headers.Authorization?.ToString(), body);
        lock (_gate)
            _calls.Add(call);

        var handler = path switch
        {
            "/api/auth/login" => OnLogin,
            "/api/auth/register" => OnRegister,
            "/api/auth/refresh" => OnRefresh,
            "/api/auth/logout" => OnLogout,
            "/api/tags" => OnTags,
            "/api/me/schedule" => OnSchedule,
            "/api/me/sound" => OnSound,
            _ when path.StartsWith("/api/notes", StringComparison.Ordinal) => OnNotes,
            _ => null
        };

        if (handler is null)
            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{\"title\":\"Not Found\"}", Encoding.UTF8, "application/json")
            };

        return await handler(call, cancellationToken).ConfigureAwait(false);
    }
}

internal static class Gates
{
    public static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static async Task WaitAsync(TaskCompletionSource gate, string what)
    {
        if (await Task.WhenAny(gate.Task, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false) != gate.Task)
            throw new TimeoutException("Не дождались: " + what);
        await gate.Task.ConfigureAwait(false);
    }

    public static async Task StaleAsync(Task task)
    {
        await Assert.ThrowsAsync<SessionChangedException>(() => task.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
    }

    public static async Task StaleAsync<T>(Task<T> task)
    {
        await Assert.ThrowsAsync<SessionChangedException>(() => task.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
    }
}
