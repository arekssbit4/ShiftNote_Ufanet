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
/// Интеграционные проверки волны v0.5 «Админка» на реальной MySQL (только БД с 'test' в имени, см. MySqlTestHost):
/// сид admin/admin, роль admin в JWT и политика "Admin" (401/403 problem+json), CRUD /api/admin/users,
/// самозащита (роль/удаление себя), отзыв refresh-токенов при смене пароля, отсутствие обеда у нового пользователя.
/// </summary>
public class AdminUsersIntegrationTests
{
    private const string SeedAdminLogin = "admin";
    private const string SeedAdminPassword = "admin";
    private const string AdminUsersUrl = "/api/admin/users";

    private static async Task<HttpClient> CreateClientAsync()
    {
        var factory = await MySqlTestHost.GetAsync();
        return factory.CreateClient();
    }

    private static string UniqueLogin(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private static HttpRequestMessage Auth(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string login, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string login, string password = "password-123", string name = "Оператор Админка")
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(login, password, name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        return auth!;
    }

    private static async Task<AuthResponse> LoginAsSeedAdminAsync(HttpClient client) =>
        await LoginAsync(client, SeedAdminLogin, SeedAdminPassword);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<T>();
        Assert.NotNull(value);
        return value!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)expected, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("title").GetString()));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)expected, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
        return json;
    }

    private static async Task AssertProblemFieldAsync(HttpResponseMessage response, string field)
    {
        using var json = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = json.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"В problem+json нет ошибки поля '{field}'.");
    }

    private static async Task<JsonDocument> ReadDetailProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var json = await ReadProblemAsync(response, expected);
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("detail").GetString()));
        return json;
    }

    private static async Task<T?> ScalarAsync<T>(string sql, int userId)
    {
        var connectionString = Environment.GetEnvironmentVariable(MySqlTestHost.ConnectionVariable)!;
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@id", userId);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, typeof(T));
    }

    private static Task<long> CountOwnedRowsAsync(string table, string userColumn, int userId) =>
        ScalarAsync<long>($"SELECT COUNT(*) FROM `{table}` WHERE `{userColumn}` = @id", userId);

    private static async Task<AdminUserDto> CreateUserAsync(HttpClient client, string adminToken, AdminUserCreateRequest request)
    {
        var response = await client.SendAsync(Auth(HttpMethod.Post, AdminUsersUrl, adminToken, request));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<AdminUserDto>(response);
    }

    [SkippableFact]
    public async Task Seeded_admin_logs_in_with_role_admin_and_wrong_password_is_rejected()
    {
        var client = await CreateClientAsync();

        var auth = await LoginAsSeedAdminAsync(client);
        Assert.Equal(SeedAdminLogin, auth.User.Login);
        Assert.Equal("admin", auth.User.Role);
        Assert.Equal("Администратор", auth.User.Name);
        Assert.Equal("admin", await ScalarAsync<string>("SELECT role FROM users WHERE id = @id", auth.User.Id));

        // Неверный пароль встроенного администратора — 401 problem+json.
        var wrong = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(SeedAdminLogin, "admin-wrong"));
        await AssertProblemAsync(wrong, HttpStatusCode.Unauthorized);
    }

    [SkippableFact]
    public async Task Anonymous_and_non_admin_requests_are_rejected_with_401_and_403_problem_json()
    {
        var client = await CreateClientAsync();

        // Аноним: 401 problem+json на все маршруты админки.
        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Get, AdminUsersUrl),
                     (HttpMethod.Post, AdminUsersUrl),
                     (HttpMethod.Put, $"{AdminUsersUrl}/1"),
                     (HttpMethod.Delete, $"{AdminUsersUrl}/1")
                 })
        {
            using var request = new HttpRequestMessage(method, url);
            if (method != HttpMethod.Get && method != HttpMethod.Delete)
                request.Content = JsonContent.Create(new AdminUserCreateRequest("someone", "password", "Кто-то"));
            await AssertProblemAsync(await client.SendAsync(request), HttpStatusCode.Unauthorized);
        }

        // Обычный зарегистрированный оператор: аутентифицирован, но роль не admin → 403 problem+json.
        var op = await RegisterAsync(client, UniqueLogin("admin-op"));
        Assert.Equal("operator", op.User.Role);

        var list = await client.SendAsync(Auth(HttpMethod.Get, AdminUsersUrl, op.AccessToken));
        using (var json = await ReadProblemAsync(list, HttpStatusCode.Forbidden))
        {
            Assert.Equal("Доступ запрещён", json.RootElement.GetProperty("title").GetString());
        }
        await AssertProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Post, AdminUsersUrl, op.AccessToken,
                new AdminUserCreateRequest(UniqueLogin("x"), "pass", "Имя"))),
            HttpStatusCode.Forbidden);
        await AssertProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{op.User.Id}", op.AccessToken,
                new AdminUserUpdateRequest(op.User.Login, op.User.Name, "admin", null, null))),
            HttpStatusCode.Forbidden);
        await AssertProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Delete, $"{AdminUsersUrl}/{op.User.Id}", op.AccessToken)),
            HttpStatusCode.Forbidden);
    }

    [SkippableFact]
    public async Task Admin_list_contains_seed_admin_and_users_with_lunch_role_sound_and_notes_count()
    {
        var client = await CreateClientAsync();
        var admin = await LoginAsSeedAdminAsync(client);
        var login = UniqueLogin("admin-list");
        var created = await CreateUserAsync(client, admin.AccessToken,
            new AdminUserCreateRequest(login.ToUpperInvariant(), "pass", "Оператор Списка", "operator", "12:00", "13:00"));

        // У нового пользователя 2 заметки — NotesCount в списке должен это показать.
        var userSession = await LoginAsync(client, login, "pass");
        foreach (var text in new[] { "Первая заметка", "Вторая заметка" })
        {
            var note = await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", userSession.AccessToken, new NoteWriteRequest(text, "oplata", null)));
            Assert.Equal(HttpStatusCode.Created, note.StatusCode);
        }

        var response = await client.SendAsync(Auth(HttpMethod.Get, AdminUsersUrl, admin.AccessToken));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = await ReadAsync<List<AdminUserDto>>(response);

        // Порядок — по Id.
        Assert.Equal(users.Select(u => u.Id).OrderBy(id => id), users.Select(u => u.Id));
        Assert.Contains(users, u => u.Id == admin.User.Id && u.Login == SeedAdminLogin && u.Role == "admin" && u.LunchStart is null && u.LunchEnd is null);

        var listed = users.Single(u => u.Id == created.Id);
        Assert.Equal(login, listed.Login);
        Assert.Equal("Оператор Списка", listed.Name);
        Assert.Equal("operator", listed.Role);
        Assert.Equal("12:00", listed.LunchStart);
        Assert.Equal("13:00", listed.LunchEnd);
        Assert.Equal(40, listed.SoundVolume);
        Assert.Equal(2, listed.NotesCount);
        Assert.True(listed.CreatedAt > new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [SkippableFact]
    public async Task Admin_create_user_normalizes_login_defaults_null_lunch_and_rejects_duplicates_and_invalid_fields()
    {
        var client = await CreateClientAsync();
        var admin = await LoginAsSeedAdminAsync(client);

        // Создание: логин нормализуется (trim + lower), имя обрезается, обед по умолчанию null/null, роль — operator.
        var rawLogin = UniqueLogin("Admin-New");
        var create = await client.SendAsync(Auth(HttpMethod.Post, AdminUsersUrl, admin.AccessToken,
            new AdminUserCreateRequest("  " + rawLogin.ToUpperInvariant() + "  ", "pass", "  Новый Оператор  ")));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(AdminUsersUrl, create.Headers.Location?.OriginalString);
        var created = await ReadAsync<AdminUserDto>(create);
        Assert.Equal(rawLogin.ToLowerInvariant(), created.Login);
        Assert.Equal("Новый Оператор", created.Name);
        Assert.Equal("operator", created.Role);
        Assert.Null(created.LunchStart);
        Assert.Null(created.LunchEnd);
        Assert.Equal(40, created.SoundVolume);
        Assert.Equal(0, created.NotesCount);

        // Пароль из админки — минимум 4 символа: новый пользователь может войти.
        var session = await LoginAsync(client, rawLogin, "pass");
        Assert.Equal("operator", session.User.Role);
        Assert.Equal(created.Id, session.User.Id);
        Assert.Equal("operator", await ScalarAsync<string>("SELECT role FROM users WHERE id = @id", created.Id));

        // Дубликат логина (в т.ч. в другом регистре, после нормализации) → 409.
        var dup = await client.SendAsync(Auth(HttpMethod.Post, AdminUsersUrl, admin.AccessToken,
            new AdminUserCreateRequest(rawLogin.ToUpperInvariant(), "pass", "Дубль")));
        using (var json = await ReadDetailProblemAsync(dup, HttpStatusCode.Conflict))
        {
            Assert.Equal("Логин уже занят.", json.RootElement.GetProperty("detail").GetString());
        }

        // Валидация: короткий пароль, недопустимая роль, половинчатый/неверный обед, короткий логин, пустое имя.
        var badRequests = new (AdminUserCreateRequest Request, string Field)[]
        {
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "abc", "Имя"), "password"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", "root"), "role"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", "Admin"), "role"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", null, "09:00", null), "lunchEnd"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", null, null, "10:00"), "lunchStart"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", null, "9:00", "10:00"), "lunchStart"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "Имя", null, "10:00", "09:00"), "lunchEnd"),
            (new AdminUserCreateRequest("ab", "pass", "Имя"), "login"),
            (new AdminUserCreateRequest(UniqueLogin("admin-val"), "pass", "   "), "name")
        };
        foreach (var (request, field) in badRequests)
        {
            var response = await client.SendAsync(Auth(HttpMethod.Post, AdminUsersUrl, admin.AccessToken, request));
            await AssertProblemFieldAsync(response, field);
        }

        // Создание администратора с обедом: роль admin попадает в БД и в JWT нового пользователя.
        var secondAdminLogin = UniqueLogin("admin-2nd");
        var secondAdmin = await CreateUserAsync(client, admin.AccessToken,
            new AdminUserCreateRequest(secondAdminLogin, "pass", "Второй Админ", "admin", "09:00", "09:45"));
        Assert.Equal("admin", secondAdmin.Role);
        Assert.Equal("09:00", secondAdmin.LunchStart);
        Assert.Equal("09:45", secondAdmin.LunchEnd);

        var secondAdminSession = await LoginAsync(client, secondAdminLogin, "pass");
        Assert.Equal("admin", secondAdminSession.User.Role);
        var listResponse = await client.SendAsync(Auth(HttpMethod.Get, AdminUsersUrl, secondAdminSession.AccessToken));
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
    }

    [SkippableFact]
    public async Task Admin_updates_profile_role_lunch_and_password_revokes_old_refresh_and_keeps_new_login_working()
    {
        var client = await CreateClientAsync();
        var admin = await LoginAsSeedAdminAsync(client);

        var login = UniqueLogin("admin-upd");
        var created = await CreateUserAsync(client, admin.AccessToken, new AdminUserCreateRequest(login, "oldpass", "Старое Имя"));
        var session = await LoginAsync(client, login, "oldpass");

        // Полное обновление: логин (нормализуется), имя, роль admin, обед, новый пароль.
        var newLogin = UniqueLogin("admin-upd-new");
        var update = await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
            new AdminUserUpdateRequest("  " + newLogin.ToUpperInvariant() + " ", "  Новое Имя ", "admin", "08:30", "09:15", "newpass")));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await ReadAsync<AdminUserDto>(update);
        Assert.Equal(newLogin, updated.Login);
        Assert.Equal("Новое Имя", updated.Name);
        Assert.Equal("admin", updated.Role);
        Assert.Equal("08:30", updated.LunchStart);
        Assert.Equal("09:15", updated.LunchEnd);
        Assert.Equal(created.Id, updated.Id);

        // Старый пароль больше не подходит → 401.
        var oldLoginAttempt = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "oldpass"));
        await AssertProblemAsync(oldLoginAttempt, HttpStatusCode.Unauthorized);
        var oldLoginByNewLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(newLogin, "oldpass"));
        await AssertProblemAsync(oldLoginByNewLogin, HttpStatusCode.Unauthorized);

        // Старый refresh-токен отозван сменой пароля → 401.
        var oldRefresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(session.RefreshToken));
        await AssertProblemAsync(oldRefresh, HttpStatusCode.Unauthorized);

        // Новый пароль работает; в ответе и в новом токене — роль admin (доступ к админке).
        var relogin = await LoginAsync(client, newLogin, "newpass");
        Assert.Equal("admin", relogin.User.Role);
        var adminList = await client.SendAsync(Auth(HttpMethod.Get, AdminUsersUrl, relogin.AccessToken));
        Assert.Equal(HttpStatusCode.OK, adminList.StatusCode);

        // Обед сохранён на сервере и виден пользователю через /api/me/schedule.
        var scheduleResponse = await client.SendAsync(Auth(HttpMethod.Get, "/api/me/schedule", relogin.AccessToken));
        Assert.Equal(HttpStatusCode.OK, scheduleResponse.StatusCode);
        Assert.Equal(new ScheduleDto("08:30", "09:15"), await ReadAsync<ScheduleDto>(scheduleResponse));

        // Обновление без нового пароля не отзывает активные refresh-токены.
        var keep = await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
            new AdminUserUpdateRequest(newLogin, "Имя Без Смены Пароля", "admin", "08:30", "09:15", null)));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        Assert.Equal("Имя Без Смены Пароля", (await ReadAsync<AdminUserDto>(keep)).Name);
        var refreshResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(relogin.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);

        // Оба null в обновлении очищают обед.
        var cleared = await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
            new AdminUserUpdateRequest(newLogin, "Имя Без Смены Пароля", "admin", null, null)));
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var clearedDto = await ReadAsync<AdminUserDto>(cleared);
        Assert.Null(clearedDto.LunchStart);
        Assert.Null(clearedDto.LunchEnd);

        // Ошибки обновления: несуществующий id → 404; дубликат чужого логина → 409; невалидные поля → 400.
        using var notFound = await ReadProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/2147483000", admin.AccessToken,
                new AdminUserUpdateRequest(newLogin, "Имя", "operator", null, null))),
            HttpStatusCode.NotFound);
        Assert.Equal("Пользователь не найден.", notFound.RootElement.GetProperty("detail").GetString());

        using var duplicate = await ReadDetailProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
                new AdminUserUpdateRequest(SeedAdminLogin, "Имя", "operator", null, null))),
            HttpStatusCode.Conflict);
        Assert.Equal("Логин уже занят.", duplicate.RootElement.GetProperty("detail").GetString());

        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
                new AdminUserUpdateRequest(newLogin, "Имя", "root", null, null))),
            "role");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
                new AdminUserUpdateRequest(newLogin, "Имя", "operator", null, null, "abc"))),
            "newPassword");
        await AssertProblemFieldAsync(
            await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken,
                new AdminUserUpdateRequest(newLogin, "Имя", "operator", "09:00", null))),
            "lunchEnd");
    }

    [SkippableFact]
    public async Task Admin_cannot_change_own_role_but_can_update_own_profile()
    {
        var client = await CreateClientAsync();
        var seedAdmin = await LoginAsSeedAdminAsync(client);

        // Отдельный админ, чтобы не менять сид-учётку: самозащита проверяется на его собственной записи.
        var login = UniqueLogin("admin-self");
        var self = await CreateUserAsync(client, seedAdmin.AccessToken, new AdminUserCreateRequest(login, "selfpass", "Сам Админ", "admin"));
        var selfSession = await LoginAsync(client, login, "selfpass");

        // Попытка сменить роль собственной учётной записи admin → operator запрещена.
        var demote = await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{self.Id}", selfSession.AccessToken,
            new AdminUserUpdateRequest(login, "Сам Админ", "operator", null, null)));
        using (var json = await ReadProblemAsync(demote, HttpStatusCode.BadRequest))
        {
            Assert.Equal("Нельзя изменить роль собственной учётной записи.", json.RootElement.GetProperty("errors").GetProperty("role")[0].GetString());
        }
        Assert.Equal("admin", await ScalarAsync<string>("SELECT role FROM users WHERE id = @id", self.Id));

        // С полем роли admin (собственная роль не меняется) профиль обновляется.
        var update = await client.SendAsync(Auth(HttpMethod.Put, $"{AdminUsersUrl}/{self.Id}", selfSession.AccessToken,
            new AdminUserUpdateRequest(login, "Сам Админ Обновлённый", "admin", "11:00", "12:00")));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var dto = await ReadAsync<AdminUserDto>(update);
        Assert.Equal("Сам Админ Обновлённый", dto.Name);
        Assert.Equal("admin", dto.Role);
        Assert.Equal("11:00", dto.LunchStart);
    }

    [SkippableFact]
    public async Task Admin_deletes_user_with_dependencies_and_cannot_delete_self()
    {
        var client = await CreateClientAsync();
        var admin = await LoginAsSeedAdminAsync(client);

        var login = UniqueLogin("admin-del");
        var created = await CreateUserAsync(client, admin.AccessToken, new AdminUserCreateRequest(login, "delpass", "Удаляемый"));
        var session = await LoginAsync(client, login, "delpass");

        // Наполняем зависимости: 2 заметки, 1 свой тег, refresh-токен уже есть после логина.
        var tag = await client.SendAsync(Auth(HttpMethod.Post, "/api/tags", session.AccessToken, new TagCreateRequest("VIP")));
        Assert.Equal(HttpStatusCode.Created, tag.StatusCode);
        foreach (var text in new[] { "Заметка 1", "Заметка 2" })
        {
            var note = await client.SendAsync(Auth(HttpMethod.Post, "/api/notes", session.AccessToken, new NoteWriteRequest(text, "VIP", null)));
            Assert.Equal(HttpStatusCode.Created, note.StatusCode);
        }
        Assert.Equal(2, await CountOwnedRowsAsync("notes", "owner_id", created.Id));
        Assert.Equal(1, await CountOwnedRowsAsync("user_tags", "owner_id", created.Id));
        Assert.True(await CountOwnedRowsAsync("refresh_tokens", "user_id", created.Id) >= 1);

        // Удаление → 204; заметки, теги и refresh-токены удалены вместе с пользователем.
        var deleted = await client.SendAsync(Auth(HttpMethod.Delete, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await ScalarAsync<long>("SELECT COUNT(*) FROM users WHERE id = @id", created.Id));
        Assert.Equal(0, await CountOwnedRowsAsync("notes", "owner_id", created.Id));
        Assert.Equal(0, await CountOwnedRowsAsync("user_tags", "owner_id", created.Id));
        Assert.Equal(0, await CountOwnedRowsAsync("refresh_tokens", "user_id", created.Id));

        // Повторный вход и refresh удалённого пользователя → 401; повторное удаление → 404.
        var relogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(login, "delpass"));
        await AssertProblemAsync(relogin, HttpStatusCode.Unauthorized);
        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(session.RefreshToken));
        await AssertProblemAsync(refresh, HttpStatusCode.Unauthorized);
        using (var again = await ReadProblemAsync(
                   await client.SendAsync(Auth(HttpMethod.Delete, $"{AdminUsersUrl}/{created.Id}", admin.AccessToken)),
                   HttpStatusCode.NotFound))
        {
            Assert.Equal("Пользователь не найден.", again.RootElement.GetProperty("detail").GetString());
        }

        // Собственную учётную запись удалить нельзя → 409.
        var selfDelete = await client.SendAsync(Auth(HttpMethod.Delete, $"{AdminUsersUrl}/{admin.User.Id}", admin.AccessToken));
        using (var json = await ReadDetailProblemAsync(selfDelete, HttpStatusCode.Conflict))
        {
            Assert.Equal("Нельзя удалить собственную учётную запись.", json.RootElement.GetProperty("detail").GetString());
        }
        Assert.Equal(1, await ScalarAsync<long>("SELECT COUNT(*) FROM users WHERE id = @id", admin.User.Id));

        // Несуществующий id → 404.
        await AssertProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Delete, $"{AdminUsersUrl}/2147483000", admin.AccessToken)),
            HttpStatusCode.NotFound);
    }

    [SkippableFact]
    public async Task Fresh_registered_user_is_operator_without_lunch_and_cannot_set_role_via_registration()
    {
        var client = await CreateClientAsync();
        var login = UniqueLogin("admin-reg");

        // Лишнее поле role в теле регистрации игнорируется: саморегистрация всегда создаёт operator.
        using var raw = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = new StringContent(
                $"{{\"login\":\"{login}\",\"password\":\"password-123\",\"name\":\"Новичок\",\"role\":\"admin\",\"lunchStart\":\"09:00\",\"lunchEnd\":\"10:00\"}}",
                Encoding.UTF8, "application/json")
        };
        var response = await client.SendAsync(raw);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = await ReadAsync<AuthResponse>(response);
        Assert.Equal("operator", auth.User.Role);
        Assert.Equal("operator", await ScalarAsync<string>("SELECT role FROM users WHERE id = @id", auth.User.Id));

        // Обед при регистрации не задаётся: GET /api/me/schedule → оба null.
        var schedule = await client.SendAsync(Auth(HttpMethod.Get, "/api/me/schedule", auth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, schedule.StatusCode);
        Assert.Equal(new ScheduleDto(null, null), await ReadAsync<ScheduleDto>(schedule));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT lunch_start IS NULL FROM users WHERE id = @id", auth.User.Id));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT lunch_end IS NULL FROM users WHERE id = @id", auth.User.Id));

        // Свежий оператор в админку не попадает → 403.
        await AssertProblemAsync(
            await client.SendAsync(Auth(HttpMethod.Get, AdminUsersUrl, auth.AccessToken)),
            HttpStatusCode.Forbidden);
    }
}
