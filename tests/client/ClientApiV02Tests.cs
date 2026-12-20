using System.Net;
using System.Text;
using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Контракт v0.2 на стороне клиента: PATCH /api/notes/{id}/status, GET/POST /api/tags,
/// NoteWriteRequest без имени абонента/телефона/статуса и NoteDto с целым TicketNo.
/// Сеть не используется: ScriptedHandler фиксирует метод, путь, тело и bearer-токен каждого запроса.
/// </summary>
public class ClientApiV02Tests
{
    private sealed record Captured(string Method, string Path, string? Body, string? Auth);

    private static async Task<(ClientSession Session, ShiftNoteApiClient Api, List<Captured> Calls)> CreateLoggedInAsync(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        var calls = new List<Captured>();
        var gate = new object();
        var http = TestHttp.Client(new ScriptedHandler(async (request, ct) =>
        {
            if (TestHttp.Path(request) == "/api/auth/login")
                return TestHttp.JsonResponse(TestHttp.Auth(TestHttp.Operator(1, "operator1"), "A"));

            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (gate)
                calls.Add(new Captured(request.Method.Method, request.RequestUri!.PathAndQuery, body, TestHttp.Bearer(request)));
            return await handler(request, ct);
        }));

        var dispatcher = new UiDispatcher();
        var session = new ClientSession(http, dispatcher, new WebViewDataCleaner(dispatcher));
        var api = new ShiftNoteApiClient(http, session);
        await session.LoginAsync(new LoginRequest("operator1", "password-123"));
        return (session, api, calls);
    }

    // Точная форма problem+json сервера при ошибке валидации (Problems.WriteAsync + ApiException.Validation).
    private static HttpResponseMessage ValidationProblem(string field, string message)
        => new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                    title = "Ошибка валидации",
                    status = 400,
                    detail = "Проверьте значения полей.",
                    errors = new Dictionary<string, string[]> { [field] = new[] { message } }
                }, TestHttp.Json),
                Encoding.UTF8,
                "application/problem+json")
        };

    [Fact]
    public async Task UpdateStatusAsync_sends_patch_with_normalized_status_and_returns_updated_note()
    {
        var due = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var note = TestHttp.Note(id: 5, ticketNo: 9, status: "open", remindAt: due, cbState: "pending");
        var serverAnswer = note with { Status = "done", RemindAt = null, CbState = "none" };

        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            TestHttp.Path(request) == "/api/notes/5/status"
                ? Task.FromResult(TestHttp.JsonResponse(serverAnswer))
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var result = await api.UpdateStatusAsync(5, new NoteStatusRequest(" Done "));

        var call = Assert.Single(calls);
        Assert.Equal("PATCH", call.Method);
        Assert.Equal("/api/notes/5/status", call.Path);
        Assert.Equal("access-A", call.Auth);
        using (var body = JsonDocument.Parse(call.Body!))
        {
            var property = Assert.Single(body.RootElement.EnumerateObject());
            Assert.Equal("status", property.Name);
            Assert.Equal("done", property.Value.GetString());
        }

        Assert.Equal(5, result.Id);
        Assert.Equal(9, result.TicketNo);
        Assert.Equal("done", result.Status);
        // Сервер при переводе в done очищает перезвон (NoteRules.ApplyStatus) — клиент обязан принять такой DTO.
        Assert.Null(result.RemindAt);
        Assert.Equal("none", result.CbState);
    }

    [Fact]
    public async Task UpdateStatusAsync_reopen_sends_open()
    {
        var note = TestHttp.Note(id: 5, ticketNo: 9, status: "done");
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(TestHttp.JsonResponse(note with { Status = "open" })));

        var result = await api.UpdateStatusAsync(5, new NoteStatusRequest("OPEN"));

        var call = Assert.Single(calls);
        Assert.Equal("/api/notes/5/status", call.Path);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("open", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("open", result.Status);
    }

    [Fact]
    public async Task UpdateStatusAsync_rejects_invalid_input_locally_without_http()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(TestHttp.Problem(HttpStatusCode.BadRequest)));

        await Assert.ThrowsAsync<ArgumentException>(() => api.UpdateStatusAsync(5, new NoteStatusRequest("closed")));
        await Assert.ThrowsAsync<ArgumentException>(() => api.UpdateStatusAsync(5, new NoteStatusRequest("")));
        await Assert.ThrowsAsync<ArgumentException>(() => api.UpdateStatusAsync(5, new NoteStatusRequest("   ")));
        await Assert.ThrowsAsync<ArgumentException>(() => api.UpdateStatusAsync(5, new NoteStatusRequest(null!)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => api.UpdateStatusAsync(5, null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UpdateStatusAsync(0, new NoteStatusRequest("done")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UpdateStatusAsync(-3, new NoteStatusRequest("done")));
        Assert.Empty(calls);
    }

    [Fact]
    public async Task GetTagsAsync_uses_get_api_tags_with_bearer_and_parses_system_and_custom_tags()
    {
        var tags = new[]
        {
            new TagDto("oplata", "Оплата", "#FF7A00", true),
            new TagDto("drugoe", "Другое", "#6E727C", true),
            new TagDto("Авария", "Авария", "#00A0FF", false),
        };

        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            TestHttp.Path(request) == "/api/tags"
                ? Task.FromResult(TestHttp.JsonResponse(tags))
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var result = await api.GetTagsAsync();

        var call = Assert.Single(calls);
        Assert.Equal("GET", call.Method);
        Assert.Equal("/api/tags", call.Path);
        Assert.Equal("access-A", call.Auth);
        Assert.Null(call.Body);
        Assert.Equal(tags, result);
        Assert.True(result[0].IsSystem);
        Assert.False(result[2].IsSystem);
    }

    [Fact]
    public async Task CreateTagAsync_posts_label_and_color_and_accepts_201_created()
    {
        var (_, api, calls) = await CreateLoggedInAsync(async (request, ct) =>
        {
            var json = await request.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var label = doc.RootElement.GetProperty("label").GetString()!;
            var color = doc.RootElement.TryGetProperty("color", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            return TestHttp.JsonResponse(new TagDto(label, label, color ?? "#ABCDEF", false), HttpStatusCode.Created);
        });

        var created = await api.CreateTagAsync(new TagCreateRequest("Авария", "#00A0FF"));
        Assert.Equal(new TagDto("Авария", "Авария", "#00A0FF", false), created);

        var withoutColor = await api.CreateTagAsync(new TagCreateRequest("Свой тег", null));
        Assert.Equal("Свой тег", withoutColor.Key);
        Assert.Equal("Свой тег", withoutColor.Label);
        Assert.False(withoutColor.IsSystem);

        Assert.Equal(2, calls.Count);
        var first = calls[0];
        Assert.Equal("POST", first.Method);
        Assert.Equal("/api/tags", first.Path);
        Assert.Equal("access-A", first.Auth);
        using (var body = JsonDocument.Parse(first.Body!))
        {
            Assert.Equal("Авария", body.RootElement.GetProperty("label").GetString());
            Assert.Equal("#00A0FF", body.RootElement.GetProperty("color").GetString());
        }

        using (var body = JsonDocument.Parse(calls[1].Body!))
        {
            Assert.Equal("Свой тег", body.RootElement.GetProperty("label").GetString());
            Assert.True(!body.RootElement.TryGetProperty("color", out var color) || color.ValueKind == JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task CreateTagAsync_duplicate_name_400_throws_api_exception_with_server_message()
    {
        var (_, api, _) = await CreateLoggedInAsync((_, _) =>
            Task.FromResult(ValidationProblem("label", "Тег с таким названием уже есть.")));

        var error = await Assert.ThrowsAsync<ApiException>(() => api.CreateTagAsync(new TagCreateRequest("Авария", null)));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        // Сервер присылает title="Ошибка валидации", detail="Проверьте значения полей." и errors.label=["Тег с таким названием уже есть."].
        // Host отдаёт конкретный текст полевой ошибки из errors в Message и словарь Errors для UI (IApiProblemDetails).
        Assert.Equal("Тег с таким названием уже есть.", error.Message);
        Assert.NotEqual("Ошибка валидации", error.Message);
        Assert.NotEqual("Проверьте значения полей.", error.Message);
        var errors = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(error.Errors);
        Assert.Equal(new[] { "Тег с таким названием уже есть." }, errors["label"]);
        var problem = Assert.IsAssignableFrom<IApiProblemDetails>(error);
        Assert.Equal(HttpStatusCode.BadRequest, problem.StatusCode);
        Assert.Equal("Тег с таким названием уже есть.", ApiProblem.DescribeTagCreateError(error));
    }

    [Fact]
    public async Task CreateTagAsync_null_request_is_rejected_locally()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(TestHttp.Problem(HttpStatusCode.BadRequest)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => api.CreateTagAsync(null!));
        Assert.Empty(calls);
    }

    [Fact]
    public async Task SaveNoteAsync_v02_payload_contains_only_text_tag_and_remindAt()
    {
        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            Task.FromResult(TestHttp.JsonResponse(TestHttp.Note(id: 10, ticketNo: 3, status: "open"))));

        var remind = new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.FromHours(5));
        var saved = await api.SaveNoteAsync(null, new NoteWriteRequest("Текст заметки", "oplata", remind));

        var create = Assert.Single(calls);
        Assert.Equal("POST", create.Method);
        Assert.Equal("/api/notes", create.Path);
        Assert.Equal("access-A", create.Auth);
        using (var body = JsonDocument.Parse(create.Body!))
        {
            var names = body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "remindAt", "tag", "text" }, names);
            Assert.Equal("Текст заметки", body.RootElement.GetProperty("text").GetString());
            Assert.Equal("oplata", body.RootElement.GetProperty("tag").GetString());
            // Смещение +05:00 нормализуется в UTC на проводе.
            Assert.Equal("2026-12-19T10:00:00.0000000Z", body.RootElement.GetProperty("remindAt").GetString());
        }

        calls.Clear();
        await api.SaveNoteAsync(10, new NoteWriteRequest("Обновлено", "oplata", null));
        var update = Assert.Single(calls);
        Assert.Equal("PUT", update.Method);
        Assert.Equal("/api/notes/10", update.Path);
        using (var body = JsonDocument.Parse(update.Body!))
        {
            var names = body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "remindAt", "tag", "text" }, names);
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("remindAt").ValueKind);
        }

        Assert.Equal(3, saved.TicketNo);
    }

    [Fact]
    public async Task GetNotesAsync_parses_v02_dto_with_int_ticket_no_and_utc_remind_at()
    {
        const string json = """
            [{"id":1,"ticketNo":42,"text":"Позвонить повторно","tag":"oplata","status":"open",
              "remindAt":"2026-12-19T10:00:00Z","cbState":"pending",
              "createdAt":"2026-12-18T09:00:00Z","updatedAt":"2026-12-18T09:05:00Z","isOverdue":true}]
            """;

        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            TestHttp.Path(request) == "/api/notes"
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                })
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var notes = await api.GetNotesAsync(new NotesQuery(null, null, "42", null));

        var call = Assert.Single(calls);
        Assert.Equal("/api/notes?q=42", call.Path);

        var note = Assert.Single(notes);
        Assert.Equal(1, note.Id);
        Assert.Equal(42, note.TicketNo);
        Assert.Equal("Позвонить повторно", note.Text);
        Assert.Equal("oplata", note.Tag);
        Assert.Equal("open", note.Status);
        Assert.Equal("pending", note.CbState);
        Assert.True(note.IsOverdue);
        var remindAt = Assert.IsType<DateTimeOffset>(note.RemindAt);
        Assert.Equal(TimeSpan.Zero, remindAt.Offset);
        Assert.Equal(new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc), remindAt.UtcDateTime);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero), note.CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 9, 5, 0, TimeSpan.Zero), note.UpdatedAt);
    }

    [Fact]
    public async Task UpdateReminderAsync_sends_patch_reminder_and_rejects_unknown_action_locally()
    {
        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            Task.FromResult(TestHttp.JsonResponse(TestHttp.Note(id: 10, ticketNo: 1))));

        await api.UpdateReminderAsync(10, new ReminderRequest(" Done "));

        var call = Assert.Single(calls);
        Assert.Equal("PATCH", call.Method);
        Assert.Equal("/api/notes/10/reminder", call.Path);
        using (var body = JsonDocument.Parse(call.Body!))
        {
            Assert.Equal("done", body.RootElement.GetProperty("action").GetString());
        }

        calls.Clear();
        await Assert.ThrowsAsync<ArgumentException>(() => api.UpdateReminderAsync(10, new ReminderRequest("bogus")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UpdateReminderAsync(0, new ReminderRequest("done")));
        Assert.Empty(calls);
    }
}
