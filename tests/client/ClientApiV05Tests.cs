using System.Net;
using System.Text;
using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Контракт v0.5 на стороне клиента: GET/POST /api/admin/users, PUT/DELETE /api/admin/users/{id},
/// тела AdminUserCreateRequest/AdminUserUpdateRequest (camelCase), 201/204 как успех,
/// problem+json 400/403/409 → ApiException с полями и текстом сервера.
/// Сеть не используется: ScriptedHandler фиксирует метод, путь, тело и bearer-токен каждого запроса.
/// </summary>
public class ClientApiV05Tests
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
                return TestHttp.JsonResponse(TestHttp.Auth(TestHttp.Operator(1, "admin"), "A"));

            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (gate)
                calls.Add(new Captured(request.Method.Method, request.RequestUri!.PathAndQuery, body, TestHttp.Bearer(request)));
            return await handler(request, ct);
        }));

        var dispatcher = new UiDispatcher();
        var session = new ClientSession(http, dispatcher, new WebViewDataCleaner(dispatcher));
        var api = new ShiftNoteApiClient(http, session);
        await session.LoginAsync(new LoginRequest("admin", "password-123"));
        return (session, api, calls);
    }

    private static AdminUserDto AdminUser(
        int id = 2,
        string login = "operator2",
        string name = "Оператор 2",
        string role = "operator",
        string? lunchStart = null,
        string? lunchEnd = null,
        int notesCount = 0)
        => new(id, login, name, role, lunchStart, lunchEnd, 40,
            new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero), notesCount);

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

    private static HttpResponseMessage ConflictProblem(string detail)
        => new(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    type = "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                    title = "Конфликт",
                    status = 409,
                    detail
                }, TestHttp.Json),
                Encoding.UTF8,
                "application/problem+json")
        };

    private static HttpResponseMessage ForbiddenProblem()
        => new(HttpStatusCode.Forbidden)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    type = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
                    title = "Доступ запрещён",
                    status = 403
                }, TestHttp.Json),
                Encoding.UTF8,
                "application/problem+json")
        };

    // --- GET /api/admin/users ----------------------------------------------------------------------

    [Fact]
    public async Task GetUsersAsync_uses_get_api_admin_users_with_bearer_and_parses_admin_dto()
    {
        var users = new[]
        {
            AdminUser(1, "admin", "Админ", "admin", "13:00", "14:00", notesCount: 7),
            AdminUser(2, "operator2", "Оператор 2", "operator"),
        };
        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            TestHttp.Path(request) == "/api/admin/users"
                ? Task.FromResult(TestHttp.JsonResponse(users))
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        var result = await api.GetUsersAsync();

        var call = Assert.Single(calls);
        Assert.Equal("GET", call.Method);
        Assert.Equal("/api/admin/users", call.Path);
        Assert.Equal("access-A", call.Auth);
        Assert.Null(call.Body);

        Assert.Equal(2, result.Count);
        var first = result[0];
        Assert.Equal(1, first.Id);
        Assert.Equal("admin", first.Login);
        Assert.Equal("Админ", first.Name);
        Assert.Equal("admin", first.Role);
        Assert.Equal("13:00", first.LunchStart);
        Assert.Equal("14:00", first.LunchEnd);
        Assert.Equal(40, first.SoundVolume);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero), first.CreatedAt);
        Assert.Equal(7, first.NotesCount);
        Assert.Null(result[1].LunchStart);
        Assert.Null(result[1].LunchEnd);
    }

    // --- POST /api/admin/users ---------------------------------------------------------------------

    [Fact]
    public async Task CreateUserAsync_posts_camel_case_payload_and_accepts_201_created()
    {
        var created = AdminUser(3, "operator9", "Новый Оператор", "operator", "13:00", "14:00");
        created = created with { SoundVolume = SoundVolumePolicy.Default };
        var (_, api, calls) = await CreateLoggedInAsync(async (request, ct) =>
        {
            var json = await request.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            // Сервер возвращает 201 Created с телом AdminUserDto.
            return TestHttp.JsonResponse(created, HttpStatusCode.Created);
        });

        var result = await api.CreateUserAsync(new AdminUserCreateRequest("operator9", "password-123", "Новый Оператор", "operator", "13:00", "14:00"));

        var call = Assert.Single(calls);
        Assert.Equal("POST", call.Method);
        Assert.Equal("/api/admin/users", call.Path);
        Assert.Equal("access-A", call.Auth);
        using (var body = JsonDocument.Parse(call.Body!))
        {
            var names = body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "login", "lunchEnd", "lunchStart", "name", "password", "role" }, names);
            Assert.Equal("operator9", body.RootElement.GetProperty("login").GetString());
            Assert.Equal("password-123", body.RootElement.GetProperty("password").GetString());
            Assert.Equal("Новый Оператор", body.RootElement.GetProperty("name").GetString());
            Assert.Equal("operator", body.RootElement.GetProperty("role").GetString());
            Assert.Equal("13:00", body.RootElement.GetProperty("lunchStart").GetString());
            Assert.Equal("14:00", body.RootElement.GetProperty("lunchEnd").GetString());
        }

        Assert.Equal(3, result.Id);
        Assert.Equal("operator9", result.Login);
        Assert.Equal("operator", result.Role);
    }

    [Fact]
    public async Task CreateUserAsync_without_lunch_sends_null_or_absent_times()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) =>
            Task.FromResult(TestHttp.JsonResponse(AdminUser(4, "operator4", "Оператор 4"), HttpStatusCode.Created)));

        await api.CreateUserAsync(new AdminUserCreateRequest("operator4", "password-123", "Оператор 4"));

        var call = Assert.Single(calls);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.Equal("operator4", body.RootElement.GetProperty("login").GetString());
        Assert.True(!body.RootElement.TryGetProperty("lunchStart", out var start) || start.ValueKind == JsonValueKind.Null);
        Assert.True(!body.RootElement.TryGetProperty("lunchEnd", out var end) || end.ValueKind == JsonValueKind.Null);
        Assert.True(!body.RootElement.TryGetProperty("role", out var role) || role.ValueKind == JsonValueKind.Null);
    }

    // --- PUT /api/admin/users/{id} -----------------------------------------------------------------

    [Fact]
    public async Task UpdateUserAsync_puts_payload_to_id_url()
    {
        var updated = AdminUser(7, "operator7", "Обновлённый", "admin", "12:00", "13:00");
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(TestHttp.JsonResponse(updated)));

        var result = await api.UpdateUserAsync(7, new AdminUserUpdateRequest("operator7", "Обновлённый", "admin", "12:00", "13:00", "new-password-1"));

        var call = Assert.Single(calls);
        Assert.Equal("PUT", call.Method);
        Assert.Equal("/api/admin/users/7", call.Path);
        Assert.Equal("access-A", call.Auth);
        using (var body = JsonDocument.Parse(call.Body!))
        {
            var names = body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "login", "lunchEnd", "lunchStart", "name", "newPassword", "role" }, names);
            Assert.Equal("operator7", body.RootElement.GetProperty("login").GetString());
            Assert.Equal("Обновлённый", body.RootElement.GetProperty("name").GetString());
            Assert.Equal("admin", body.RootElement.GetProperty("role").GetString());
            Assert.Equal("12:00", body.RootElement.GetProperty("lunchStart").GetString());
            Assert.Equal("13:00", body.RootElement.GetProperty("lunchEnd").GetString());
            Assert.Equal("new-password-1", body.RootElement.GetProperty("newPassword").GetString());
        }

        Assert.Equal(7, result.Id);
        Assert.Equal("admin", result.Role);
    }

    [Fact]
    public async Task UpdateUserAsync_without_new_password_sends_null_or_absent_password()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) =>
            Task.FromResult(TestHttp.JsonResponse(AdminUser(7, "operator7", "Оператор 7"))));

        await api.UpdateUserAsync(7, new AdminUserUpdateRequest("operator7", "Оператор 7", "operator", null, null, null));

        var call = Assert.Single(calls);
        Assert.Equal("PUT", call.Method);
        Assert.Equal("/api/admin/users/7", call.Path);
        using var body = JsonDocument.Parse(call.Body!);
        Assert.True(!body.RootElement.TryGetProperty("newPassword", out var password) || password.ValueKind == JsonValueKind.Null);
        Assert.True(!body.RootElement.TryGetProperty("lunchStart", out var start) || start.ValueKind == JsonValueKind.Null);
        Assert.True(!body.RootElement.TryGetProperty("lunchEnd", out var end) || end.ValueKind == JsonValueKind.Null);
    }

    // --- DELETE /api/admin/users/{id} --------------------------------------------------------------

    [Fact]
    public async Task DeleteUserAsync_sends_delete_to_id_url_and_accepts_204_no_content()
    {
        var (_, api, calls) = await CreateLoggedInAsync((request, _) =>
            TestHttp.Path(request) == "/api/admin/users/9"
                ? Task.FromResult(TestHttp.NoContent())
                : Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound)));

        await api.DeleteUserAsync(9);

        var call = Assert.Single(calls);
        Assert.Equal("DELETE", call.Method);
        Assert.Equal("/api/admin/users/9", call.Path);
        Assert.Equal("access-A", call.Auth);
        Assert.Null(call.Body);
    }

    // --- Локальные проверки аргументов (без HTTP) ---------------------------------------------------

    [Fact]
    public async Task Admin_methods_reject_invalid_arguments_locally_without_http()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(TestHttp.Problem(HttpStatusCode.BadRequest)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => api.CreateUserAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => api.UpdateUserAsync(5, null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UpdateUserAsync(0, new AdminUserUpdateRequest("login", "Имя", "operator", null, null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.UpdateUserAsync(-3, new AdminUserUpdateRequest("login", "Имя", "operator", null, null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.DeleteUserAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.DeleteUserAsync(-1));

        Assert.Empty(calls);
    }

    // --- 403 / 409 / 400 problem+json --------------------------------------------------------------

    [Fact]
    public async Task Admin_methods_403_problem_json_throws_api_exception_with_access_denied()
    {
        var (_, api, calls) = await CreateLoggedInAsync((_, _) => Task.FromResult(ForbiddenProblem()));

        var get = await Assert.ThrowsAsync<ApiException>(() => api.GetUsersAsync());
        Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
        Assert.Equal("Доступ запрещён", get.Message);

        var create = await Assert.ThrowsAsync<ApiException>(() =>
            api.CreateUserAsync(new AdminUserCreateRequest("operator9", "password-123", "Оператор 9")));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal("Доступ запрещён", create.Message);

        var update = await Assert.ThrowsAsync<ApiException>(() =>
            api.UpdateUserAsync(2, new AdminUserUpdateRequest("operator2", "Оператор 2", "operator", null, null)));
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal("Доступ запрещён", update.Message);

        var delete = await Assert.ThrowsAsync<ApiException>(() => api.DeleteUserAsync(2));
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal("Доступ запрещён", delete.Message);

        Assert.Equal(4, calls.Count);
        Assert.All(calls, call => Assert.Equal("access-A", call.Auth));
    }

    [Fact]
    public async Task CreateUserAsync_409_conflict_throws_api_exception_with_server_message()
    {
        var (_, api, _) = await CreateLoggedInAsync((_, _) => Task.FromResult(ConflictProblem("Логин уже занят.")));

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            api.CreateUserAsync(new AdminUserCreateRequest("operator2", "password-123", "Оператор 2")));

        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal("Логин уже занят.", error.Message);
        Assert.Equal("Логин уже занят.", AdminUsersPolicy.DescribeError(error, "Не удалось создать пользователя."));
    }

    [Fact]
    public async Task UpdateUserAsync_409_conflict_throws_api_exception_with_server_message()
    {
        var (_, api, _) = await CreateLoggedInAsync((_, _) => Task.FromResult(ConflictProblem("Логин уже занят.")));

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            api.UpdateUserAsync(2, new AdminUserUpdateRequest("taken", "Оператор 2", "operator", null, null)));

        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal("Логин уже занят.", error.Message);
        Assert.Equal("Логин уже занят.", AdminUsersPolicy.DescribeError(error, "Не удалось сохранить пользователя."));
    }

    [Fact]
    public async Task CreateUserAsync_400_validation_problem_exposes_field_errors()
    {
        const string message = "Пароль — не короче 8 символов.";
        var (_, api, _) = await CreateLoggedInAsync((_, _) => Task.FromResult(ValidationProblem("password", message)));

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            api.CreateUserAsync(new AdminUserCreateRequest("operator2", "short", "Оператор 2")));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(message, error.Message);
        Assert.NotEqual("Ошибка валидации", error.Message);
        Assert.NotEqual("Проверьте значения полей.", error.Message);
        var errors = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(error.Errors);
        Assert.Equal(new[] { message }, errors["password"]);
        Assert.Equal(message, ApiProblem.FieldError(error.Errors, "password"));
        Assert.Equal(message, AdminUsersPolicy.ReadApiErrors(error.Errors, updating: false).PasswordError);
        Assert.Null(AdminUsersPolicy.ReadApiErrors(error.Errors, updating: false).LoginError);
    }

    [Fact]
    public async Task UpdateUserAsync_400_validation_problem_exposes_lunch_field_errors()
    {
        const string message = "Конец обеда должен быть позже начала.";
        var (_, api, _) = await CreateLoggedInAsync((_, _) => Task.FromResult(ValidationProblem("lunchEnd", message)));

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            api.UpdateUserAsync(2, new AdminUserUpdateRequest("operator2", "Оператор 2", "operator", "15:00", "14:00")));

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(message, error.Message);
        var errors = AdminUsersPolicy.ReadApiErrors(error.Errors, updating: true);
        Assert.Equal(message, errors.LunchEndError);
        Assert.Null(errors.PasswordError);
    }

    [Fact]
    public async Task DeleteUserAsync_404_problem_json_throws_api_exception_not_found()
    {
        var (_, api, _) = await CreateLoggedInAsync((_, _) =>
            Task.FromResult(TestHttp.Problem(HttpStatusCode.NotFound, "Ресурс не найден", "Пользователь не найден.")));

        var error = await Assert.ThrowsAsync<ApiException>(() => api.DeleteUserAsync(42));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal("Пользователь не найден.", error.Message);
    }
}
