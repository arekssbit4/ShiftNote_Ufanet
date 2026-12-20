using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class ShiftNoteApiClientTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task GetNotesAsync_SendsQueryAndBearer()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(new[] { TestBackend.Note(10, 100) });

        var notes = await ctx.Api.GetNotesAsync(new NotesQuery("open", "avaria", " 12/34 ", "new"));

        var note = Assert.Single(notes);
        Assert.Equal(10, note.Id);
        Assert.Equal(100, note.TicketNo);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero), note.CreatedAt);

        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes");
        Assert.Equal("GET", call.Method);
        Assert.Equal("/api/notes?status=open&tag=avaria&q=12%2F34&sort=new", call.Url);
        Assert.Equal("Bearer acc-1", call.Authorization);
    }

    [Fact]
    public async Task GetNotesAsync_WithoutFilters_DoesNotSendEmptyQuery()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(Array.Empty<NoteDto>());

        await ctx.Api.GetNotesAsync(new NotesQuery(" ", null, "", null));

        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes");
        Assert.Equal("/api/notes", call.Url);
    }

    [Fact]
    public async Task SaveNoteAsync_NewPost_CamelCaseAndUtcRemindAt()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(TestBackend.Note(10, 1));

        var remind = new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.FromHours(5));
        var saved = await ctx.Api.SaveNoteAsync(null, new NoteWriteRequest("Текст", "avaria", remind));

        Assert.Equal(10, saved.Id);
        Assert.Equal(1, saved.TicketNo);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes");
        Assert.Equal("POST", call.Method);
        using var body = JsonDocument.Parse(call.Body!);
        var root = body.RootElement;
        Assert.Equal("Текст", root.GetProperty("text").GetString());
        Assert.Equal("avaria", root.GetProperty("tag").GetString());
        Assert.Equal("2026-12-19T10:00:00.0000000Z", root.GetProperty("remindAt").GetString());
        Assert.False(root.TryGetProperty("ticketNo", out _));
        Assert.False(root.TryGetProperty("status", out _));
        Assert.False(root.TryGetProperty("subscriberName", out _));
        Assert.False(root.TryGetProperty("phone", out _));
    }

    [Fact]
    public async Task SaveNoteAsync_ExistingUsesPut()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(TestBackend.Note(10, 1));

        await ctx.Api.SaveNoteAsync(10, new NoteWriteRequest("Текст", "oplata", null));

        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes/10");
        Assert.Equal("PUT", call.Method);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("Текст", body.RootElement.GetProperty("text").GetString());
        Assert.Equal("oplata", body.RootElement.GetProperty("tag").GetString());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("remindAt").ValueKind);
    }

    [Fact]
    public async Task GetAndDeleteNote_UseIdRoutes()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (call, _) => call.Method == "DELETE"
            ? TestBackend.Status(HttpStatusCode.NoContent)
            : TestBackend.Json(TestBackend.Note(10, 100));

        var note = await ctx.Api.GetNoteAsync(10);
        await ctx.Api.DeleteNoteAsync(10);

        Assert.Equal(10, note.Id);
        Assert.Equal(1, ctx.Backend.Count("GET", "/api/notes/10"));
        Assert.Equal(1, ctx.Backend.Count("DELETE", "/api/notes/10"));
    }

    [Fact]
    public async Task UpdateReminderAsync_NormalizesAction_AndRejectsUnknownLocally()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(TestBackend.Note(10, 100));

        var remind = new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.FromHours(5));
        await ctx.Api.UpdateReminderAsync(10, new ReminderRequest(" Snooze ", remind));

        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes/10/reminder");
        Assert.Equal("PATCH", call.Method);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("snooze", body.RootElement.GetProperty("action").GetString());
        Assert.Equal("2026-12-19T10:00:00.0000000Z", body.RootElement.GetProperty("remindAt").GetString());

        var callsBefore = ctx.Backend.Calls().Length;
        await Assert.ThrowsAsync<ArgumentException>(() => ctx.Api.UpdateReminderAsync(10, new ReminderRequest("bogus")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctx.Api.GetNoteAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctx.Api.DeleteNoteAsync(0));
        Assert.Equal(callsBefore, ctx.Backend.Calls().Length);
    }

    [Fact]
    public async Task UpdateStatusAsync_PatchesStatusRoute_AndNormalizesStatus()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => TestBackend.Json(TestBackend.Note(10, 100) with { Status = "done", CbState = "none" });

        var updated = await ctx.Api.UpdateStatusAsync(10, new NoteStatusRequest(" Done "));

        Assert.Equal("done", updated.Status);
        Assert.Equal("none", updated.CbState);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/notes/10/status");
        Assert.Equal("PATCH", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("done", body.RootElement.GetProperty("status").GetString());

        var callsBefore = ctx.Backend.Calls().Length;
        await Assert.ThrowsAsync<ArgumentException>(() => ctx.Api.UpdateStatusAsync(10, new NoteStatusRequest("bogus")));
        await Assert.ThrowsAsync<ArgumentException>(() => ctx.Api.UpdateStatusAsync(10, new NoteStatusRequest("")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctx.Api.UpdateStatusAsync(0, new NoteStatusRequest("open")));
        Assert.Equal(callsBefore, ctx.Backend.Calls().Length);
    }

    [Fact]
    public async Task GetTagsAsync_ReadsSystemAndOwnTagsWithBearer()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnTags = (_, _) => TestBackend.Json(new[]
        {
            new TagDto("avaria", "Авария", "#F87171", true),
            new TagDto("VIP", "VIP", "#123456", false),
        });

        var tags = await ctx.Api.GetTagsAsync();

        Assert.Equal(2, tags.Count);
        Assert.True(tags[0].IsSystem);
        Assert.Equal("VIP", tags[1].Key);
        Assert.False(tags[1].IsSystem);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/tags");
        Assert.Equal("GET", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
    }

    [Fact]
    public async Task CreateTagAsync_PostsBodyAndAccepts201()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnTags = (_, _) => TestBackend.Json(
            new TagDto("VIP", "VIP", "#123456", false),
            HttpStatusCode.Created);

        var created = await ctx.Api.CreateTagAsync(new TagCreateRequest("VIP", "#123456"));

        Assert.Equal("VIP", created.Key);
        Assert.Equal("VIP", created.Label);
        Assert.False(created.IsSystem);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/tags");
        Assert.Equal("POST", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("VIP", body.RootElement.GetProperty("label").GetString());
        Assert.Equal("#123456", body.RootElement.GetProperty("color").GetString());
    }

    [Fact]
    public async Task CreateTagAsync_ServerError_PropagatesApiException()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnTags = (_, _) => TestBackend.Status(
            HttpStatusCode.BadRequest,
            "{\"title\":\"Bad Request\",\"errors\":{\"label\":[\"Тег уже существует\"]}}");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.CreateTagAsync(new TagCreateRequest("avaria")));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Тег уже существует", error.Message);
        Assert.True(ctx.Session.IsAuthenticated);
    }

    [Fact]
    public async Task GetScheduleAsync_ReadsLunchWithBearer()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSchedule = (_, _) => TestBackend.Json(new ScheduleDto("14:00", "15:00"));

        var schedule = await ctx.Api.GetScheduleAsync();

        Assert.Equal("14:00", schedule.LunchStart);
        Assert.Equal("15:00", schedule.LunchEnd);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/schedule");
        Assert.Equal("GET", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        Assert.Null(call.Body);
    }

    [Fact]
    public async Task GetScheduleAsync_DisabledLunch_ParsesNulls()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSchedule = (_, _) => TestBackend.Json(new ScheduleDto(null, null));

        var schedule = await ctx.Api.GetScheduleAsync();

        Assert.Null(schedule.LunchStart);
        Assert.Null(schedule.LunchEnd);
    }

    [Fact]
    public async Task SaveScheduleAsync_PutsCamelCaseBodyAndParsesResponse()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSchedule = (_, _) => TestBackend.Json(new ScheduleDto("14:00", "15:00"));

        var saved = await ctx.Api.SaveScheduleAsync(new ScheduleWriteRequest("14:00", "15:00"));

        Assert.Equal("14:00", saved.LunchStart);
        Assert.Equal("15:00", saved.LunchEnd);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/schedule");
        Assert.Equal("PUT", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        using var body = JsonDocument.Parse(call.Body!);
        var root = body.RootElement;
        Assert.Equal(2, root.EnumerateObject().Count());
        Assert.Equal("14:00", root.GetProperty("lunchStart").GetString());
        Assert.Equal("15:00", root.GetProperty("lunchEnd").GetString());
        Assert.False(root.TryGetProperty("LunchStart", out _));
        Assert.False(root.TryGetProperty("lunch_start", out _));
    }

    [Fact]
    public async Task SaveScheduleAsync_NormalizesWhitespaceAndEmptyToNull()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSchedule = (_, _) => TestBackend.Json(new ScheduleDto(null, null));

        var saved = await ctx.Api.SaveScheduleAsync(new ScheduleWriteRequest("   ", ""));

        Assert.Null(saved.LunchStart);
        Assert.Null(saved.LunchEnd);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/schedule");
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("lunchStart").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("lunchEnd").ValueKind);

        ctx.Backend.OnSchedule = (_, _) => TestBackend.Json(new ScheduleDto("14:00", "15:00"));
        await ctx.Api.SaveScheduleAsync(new ScheduleWriteRequest(" 14:00 ", " 15:00 "));

        var second = ctx.Backend.Calls().Last(c => c.Path == "/api/me/schedule");
        using var trimmed = JsonDocument.Parse(second.Body!);
        Assert.Equal("14:00", trimmed.RootElement.GetProperty("lunchStart").GetString());
        Assert.Equal("15:00", trimmed.RootElement.GetProperty("lunchEnd").GetString());
    }

    [Fact]
    public async Task SaveScheduleAsync_ValidationError_PropagatesFieldErrors()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSchedule = (_, _) => TestBackend.Status(
            HttpStatusCode.BadRequest,
            "{\"title\":\"Ошибка валидации\",\"errors\":{\"lunchStart\":[\"Начало обеда должно быть раньше конца.\"],\"lunchEnd\":[\"Конец обеда должен быть позже начала.\"]}}");

        var error = await Assert.ThrowsAsync<ApiException>(
            () => ctx.Api.SaveScheduleAsync(new ScheduleWriteRequest("15:00", "14:00")));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.NotNull(error.Errors);
        Assert.Equal(new[] { "Начало обеда должно быть раньше конца." }, error.Errors!["lunchStart"]);
        Assert.Equal(new[] { "Конец обеда должен быть позже начала." }, error.Errors!["lunchEnd"]);
        Assert.Equal("Начало обеда должно быть раньше конца.", error.Message);
        Assert.True(ctx.Session.IsAuthenticated);
    }

    [Fact]
    public async Task SaveScheduleAsync_On401RefreshesAndRetriesPut()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnRefresh = (_, _) => TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        ctx.Backend.OnSchedule = (call, _) =>
            call.Method == "PUT" && call.Authorization == "Bearer acc-1"
                ? TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\"}")
                : TestBackend.Json(new ScheduleDto("14:00", "15:00"));

        var saved = await ctx.Api.SaveScheduleAsync(new ScheduleWriteRequest("14:00", "15:00"));

        Assert.Equal("15:00", saved.LunchEnd);
        Assert.Equal(1, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(1, ctx.Backend.CountAuth("PUT", "/api/me/schedule", "Bearer acc-2"));
        Assert.Equal(2, ctx.Backend.Count("PUT", "/api/me/schedule"));
    }

    [Fact]
    public async Task GetSoundAsync_ReadsVolumeWithBearer()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSound = (_, _) => TestBackend.Json(new SoundSettingsDto(65));

        var sound = await ctx.Api.GetSoundAsync();

        Assert.Equal(65, sound.SoundVolume);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/sound");
        Assert.Equal("GET", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        Assert.Null(call.Body);
    }

    [Fact]
    public async Task SaveSoundAsync_PutsCamelCaseVolumeAndParsesResponse()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSound = (_, _) => TestBackend.Json(new SoundSettingsDto(70));

        var saved = await ctx.Api.SaveSoundAsync(70);

        Assert.Equal(70, saved.SoundVolume);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/sound");
        Assert.Equal("PUT", call.Method);
        Assert.Equal("Bearer acc-1", call.Authorization);
        using var body = JsonDocument.Parse(call.Body!);
        var root = body.RootElement;
        Assert.Single(root.EnumerateObject());
        Assert.Equal(70, root.GetProperty("soundVolume").GetInt32());
        Assert.False(root.TryGetProperty("SoundVolume", out _));
        Assert.False(root.TryGetProperty("volume", out _));
    }

    [Fact]
    public async Task SaveSoundAsync_ZeroVolume_IsSentAsZeroNotNull()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSound = (_, _) => TestBackend.Json(new SoundSettingsDto(0));

        var saved = await ctx.Api.SaveSoundAsync(0);

        Assert.Equal(0, saved.SoundVolume);
        var call = Assert.Single(ctx.Backend.Calls(), c => c.Path == "/api/me/sound");
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal(JsonValueKind.Number, body.RootElement.GetProperty("soundVolume").ValueKind);
        Assert.Equal(0, body.RootElement.GetProperty("soundVolume").GetInt32());
    }

    [Fact]
    public async Task SaveSoundAsync_ValidationError_PropagatesFieldErrors()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSound = (_, _) => TestBackend.Status(
            HttpStatusCode.BadRequest,
            "{\"title\":\"Ошибка валидации\",\"errors\":{\"soundVolume\":[\"Громкость должна быть от 0 до 100.\"]}}");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.SaveSoundAsync(150));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.NotNull(error.Errors);
        Assert.Equal(new[] { "Громкость должна быть от 0 до 100." }, error.Errors!["soundVolume"]);
        Assert.Equal("Громкость должна быть от 0 до 100.", error.Message);
        Assert.True(ctx.Session.IsAuthenticated);
    }

    [Fact]
    public async Task SaveSoundAsync_On401RefreshesAndRetriesPut()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnRefresh = (_, _) => TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        ctx.Backend.OnSound = (call, _) =>
            call.Method == "PUT" && call.Authorization == "Bearer acc-1"
                ? TestBackend.Status(HttpStatusCode.Unauthorized, "{\"title\":\"Unauthorized\"}")
                : TestBackend.Json(new SoundSettingsDto(55));

        var saved = await ctx.Api.SaveSoundAsync(55);

        Assert.Equal(55, saved.SoundVolume);
        Assert.Equal(1, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(1, ctx.Backend.CountAuth("PUT", "/api/me/sound", "Bearer acc-2"));
        Assert.Equal(2, ctx.Backend.Count("PUT", "/api/me/sound"));
    }

    [Fact]
    public async Task GetSoundAsync_Error_ThrowsApiException()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnSound = (_, _) => TestBackend.Status(HttpStatusCode.InternalServerError, "{\"title\":\"Internal Server Error\"}");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.GetSoundAsync());

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.True(ctx.Session.IsAuthenticated);
    }

    [Fact]
    public async Task TransientRefreshFailure_KeepsSession_AndNextCallRefreshes()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnRefresh = (_, _) => TestBackend.Status(HttpStatusCode.InternalServerError, "{\"title\":\"Internal Server Error\"}");
        ctx.Backend.OnNotes = (call, _) =>
            call.Authorization == "Bearer acc-1"
                ? TestBackend.Status(HttpStatusCode.Unauthorized)
                : TestBackend.Json(new[] { TestBackend.Note(10, 10) });

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.GetNotesAsync(new NotesQuery()));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(0, ctx.CountEvents("reset"));

        ctx.Backend.OnRefresh = (_, _) => TestBackend.Json(TestBackend.Auth(1, "op1", "acc-2", "ref-2"));
        var notes = await ctx.Api.GetNotesAsync(new NotesQuery());

        Assert.Single(notes);
        Assert.Equal(2, ctx.Backend.Count("POST", "/api/auth/refresh"));
        Assert.Equal(1, ctx.Backend.CountAuth("GET", "/api/notes", "Bearer acc-2"));
        Assert.Equal(2, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task Offline_ThrowsApiException_WithoutClearingSession()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");
        ctx.Backend.OnNotes = (_, _) => throw new HttpRequestException("connection refused");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Api.GetNotesAsync(new NotesQuery()));

        Assert.True(error.IsNetworkError);
        Assert.StartsWith("Нет связи с сервером", error.Message);
        Assert.True(ctx.Session.IsAuthenticated);
        Assert.Equal(0, ctx.CountEvents("reset"));
    }

    [Fact]
    public async Task OfflineLogin_ThrowsApiException_WithoutSession()
    {
        var ctx = new TestContext();
        ctx.Backend.OnLogin = (_, _) => throw new HttpRequestException("connection refused");

        var error = await Assert.ThrowsAsync<ApiException>(() => ctx.Session.LoginAsync(new LoginRequest("op1", "secret")));

        Assert.True(error.IsNetworkError);
        Assert.False(ctx.Session.IsAuthenticated);
        Assert.Equal(0, ctx.CountEvents("changed"));
    }

    [Fact]
    public async Task CallerCancellation_PropagatesOperationCanceled()
    {
        var ctx = new TestContext();
        await ctx.LoginAsync(1, "op1", "acc-1", "ref-1");

        var started = Gates.New();
        ctx.Backend.OnNotes = async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        };

        using var cts = new CancellationTokenSource();
        var task = ctx.Api.GetNotesAsync(new NotesQuery(), cts.Token);
        await Gates.WaitAsync(started, "notes request started");
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(ctx.Session.IsAuthenticated);
    }
}
