using System.Globalization;
using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Волна v0.5 «Админка»: чистые правила AdminUsersPolicy (роль admin, подписи роли/обеда/даты, валидация форм,
/// разбор problem+json), поведение AdminUsersPanel (загрузка списка, создание, редактирование, удаление,
/// защита своей учётной записи, 403 «Доступ запрещён») и видимость кнопки «Пользователи» в MainScreen.
/// Компоненты Razor инстанцируются напрямую через рефлексию: без bUnit, сети и рендера.
/// </summary>
public sealed class AdminUsersPolicyTests
{
    // --- Политика: роли и подписи -----------------------------------------------------------------

    [Theory]
    [InlineData("admin", true)]
    [InlineData("ADMIN", true)]
    [InlineData(" Admin ", true)]
    [InlineData("operator", false)]
    [InlineData("administrator", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Policy_is_admin_only_for_admin_role_ignoring_case(string? role, bool expected)
    {
        Assert.Equal(expected, AdminUsersPolicy.IsAdmin(role is null ? null : new UserDto(1, "user", "Имя", role)));
        Assert.False(AdminUsersPolicy.IsAdmin(null));
    }

    [Fact]
    public void Policy_is_self_matches_by_user_id()
    {
        var me = new UserDto(5, "admin", "Админ", "admin");
        Assert.True(AdminUsersPolicy.IsSelf(User(5, "admin", "Админ", "admin"), me));
        Assert.False(AdminUsersPolicy.IsSelf(User(6, "other", "Другой", "operator"), me));
        Assert.False(AdminUsersPolicy.IsSelf(null, me));
        Assert.False(AdminUsersPolicy.IsSelf(User(5, "admin", "Админ", "admin"), null));
    }

    [Theory]
    [InlineData("admin", "admin", "Администратор")]
    [InlineData(" ADMIN ", "admin", "Администратор")]
    [InlineData("operator", "operator", "Оператор")]
    [InlineData(null, "operator", "Оператор")]
    [InlineData("unknown", "operator", "Оператор")]
    public void Policy_normalizes_role_and_labels(string? input, string normalized, string label)
    {
        Assert.Equal(normalized, AdminUsersPolicy.NormalizeRole(input));
        Assert.Equal(label, AdminUsersPolicy.RoleLabel(input));
    }

    [Fact]
    public void Policy_lunch_label_shows_window_or_not_set()
    {
        Assert.Equal("14:00–15:00", AdminUsersPolicy.LunchLabel("14:00", "15:00"));
        Assert.Equal(AdminUsersPolicy.MissingLunchLabel, AdminUsersPolicy.LunchLabel(null, null));
        Assert.Equal("не указан", AdminUsersPolicy.LunchLabel(null, null));
        Assert.Equal("не указан", AdminUsersPolicy.LunchLabel("14:00", null));
        Assert.Equal("не указан", AdminUsersPolicy.LunchLabel(null, "15:00"));
        Assert.Equal("не указан", AdminUsersPolicy.LunchLabel("15:00", "14:00"));
        Assert.Equal("не указан", AdminUsersPolicy.LunchLabel("abc", "15:00"));
    }

    [Fact]
    public void Policy_created_label_is_local_date_dd_mm_yyyy()
    {
        var created = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var label = AdminUsersPolicy.CreatedLabel(created);

        Assert.Equal(NoteFormat.ToLocal(created).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), label);
        Assert.Matches(@"^\d{2}\.\d{2}\.\d{4}$", label);
    }

    // --- Политика: валидация форм -----------------------------------------------------------------

    [Fact]
    public void Policy_validate_create_accepts_valid_data_with_and_without_lunch()
    {
        var withLunch = AdminUsersPolicy.ValidateCreate("operator2", "Иван Петров", "password-123", "operator", "13:00", "14:00");
        Assert.True(withLunch.IsValid);

        var withoutLunch = AdminUsersPolicy.ValidateCreate("operator2", "Иван Петров", "password-123", "admin", "", "");
        Assert.True(withoutLunch.IsValid);

        var withNullLunch = AdminUsersPolicy.ValidateCreate("operator2", "Иван Петров", "password-123", "operator", null, null);
        Assert.True(withNullLunch.IsValid);
    }

    [Fact]
    public void Policy_validate_create_requires_login_name_password_role_and_lunch_pair()
    {
        var empty = AdminUsersPolicy.ValidateCreate("", "", "", "", "", "");
        Assert.False(empty.IsValid);
        Assert.Equal("Укажите логин.", empty.LoginError);
        Assert.Equal("Имя обязательно.", empty.NameError);
        Assert.Equal("Пароль — не короче 8 символов.", empty.PasswordError);
        Assert.Null(empty.RoleError);
        Assert.Null(empty.LunchStartError);
        Assert.Null(empty.LunchEndError);

        Assert.Equal("Логин — от 3 до 64 символов.", AdminUsersPolicy.ValidateCreate("ab", "Имя", "password-123", "operator", "", "").LoginError);
        Assert.Equal("Логин — от 3 до 64 символов.", AdminUsersPolicy.ValidateCreate(new string('a', 65), "Имя", "password-123", "operator", "", "").LoginError);
        Assert.Equal("Логин: буквы, цифры, точка, дефис и подчёркивание.", AdminUsersPolicy.ValidateCreate("bad login", "Имя", "password-123", "operator", "", "").LoginError);
        Assert.Null(AdminUsersPolicy.ValidateCreate("user.name-1_ok", "Имя", "password-123", "operator", "", "").LoginError);

        Assert.Equal("Имя — не длиннее 128 символов.", AdminUsersPolicy.ValidateCreate("user1", new string('я', 129), "password-123", "operator", "", "").NameError);
        Assert.Null(AdminUsersPolicy.ValidateCreate("user1", new string('я', 128), "password-123", "operator", "", "").NameError);

        Assert.Equal("Пароль — не короче 8 символов.", AdminUsersPolicy.ValidateCreate("user1", "Имя", "1234567", "operator", "", "").PasswordError);
        Assert.Null(AdminUsersPolicy.ValidateCreate("user1", "Имя", "12345678", "operator", "", "").PasswordError);
        // 72 байта UTF-8: 24 кириллических символа = 48 байт (ок), 40 кириллических = 80 байт (ошибка).
        Assert.Null(AdminUsersPolicy.ValidateCreate("user1", "Имя", new string('я', 36), "operator", "", "").PasswordError);
        Assert.Equal("Пароль — не длиннее 72 байт.", AdminUsersPolicy.ValidateCreate("user1", "Имя", new string('я', 37), "operator", "", "").PasswordError);
        Assert.Equal("Пароль — не длиннее 72 байт.", AdminUsersPolicy.ValidateCreate("user1", "Имя", new string('a', 73), "operator", "", "").PasswordError);

        Assert.Equal("Роль: оператор или администратор.", AdminUsersPolicy.ValidateCreate("user1", "Имя", "password-123", "boss", "", "").RoleError);

        var half = AdminUsersPolicy.ValidateCreate("user1", "Имя", "password-123", "operator", "14:00", "");
        Assert.False(half.IsValid);
        Assert.Equal(LunchSchedule.EndMissingError, half.LunchEndError);

        var inverted = AdminUsersPolicy.ValidateCreate("user1", "Имя", "password-123", "operator", "15:00", "14:00");
        Assert.False(inverted.IsValid);
        Assert.Equal(LunchSchedule.EndBeforeStartError, inverted.LunchEndError);
    }

    [Fact]
    public void Policy_validate_update_allows_empty_new_password_and_checks_when_filled()
    {
        var unchanged = AdminUsersPolicy.ValidateUpdate("user1", "Имя", "operator", "14:00", "15:00", "");
        Assert.True(unchanged.IsValid);
        Assert.Null(unchanged.PasswordError);

        var nullPassword = AdminUsersPolicy.ValidateUpdate("user1", "Имя", "operator", "", "", null);
        Assert.True(nullPassword.IsValid);

        var shortPassword = AdminUsersPolicy.ValidateUpdate("user1", "Имя", "operator", "", "", "1234567");
        Assert.False(shortPassword.IsValid);
        Assert.Equal("Пароль — не короче 8 символов.", shortPassword.PasswordError);

        var tooLong = AdminUsersPolicy.ValidateUpdate("user1", "Имя", "operator", "", "", new string('a', 73));
        Assert.Equal("Пароль — не длиннее 72 байт.", tooLong.PasswordError);

        var halfLunch = AdminUsersPolicy.ValidateUpdate("user1", "Имя", "operator", "", "15:00", "");
        Assert.Equal(LunchSchedule.StartMissingError, halfLunch.LunchStartError);

        var badLogin = AdminUsersPolicy.ValidateUpdate("x", "Имя", "operator", "", "", "");
        Assert.Equal("Логин — от 3 до 64 символов.", badLogin.LoginError);
    }

    [Fact]
    public void Policy_read_api_errors_maps_problem_json_fields_for_create_and_update()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["login"] = new[] { "Логин уже занят." },
            ["name"] = new[] { "Имя обязательно." },
            ["password"] = new[] { "Пароль — не короче 8 символов." },
            ["lunchEnd"] = new[] { "Конец обеда должен быть позже начала." },
        };

        var forCreate = AdminUsersPolicy.ReadApiErrors(errors, updating: false);
        Assert.Equal("Логин уже занят.", forCreate.LoginError);
        Assert.Equal("Имя обязательно.", forCreate.NameError);
        Assert.Equal("Пароль — не короче 8 символов.", forCreate.PasswordError);
        Assert.Equal("Конец обеда должен быть позже начала.", forCreate.LunchEndError);
        Assert.Null(forCreate.LunchStartError);
        Assert.Null(forCreate.RoleError);

        // Для PUT пароль приходит в поле newPassword.
        var forUpdate = AdminUsersPolicy.ReadApiErrors(
            new Dictionary<string, string[]> { ["newPassword"] = new[] { "Пароль — не короче 8 символов." } },
            updating: true);
        Assert.Equal("Пароль — не короче 8 символов.", forUpdate.PasswordError);

        Assert.Same(AdminUserValidation.None, AdminUsersPolicy.ReadApiErrors(null, updating: false));
        Assert.Same(AdminUserValidation.None, AdminUsersPolicy.ReadApiErrors(new Dictionary<string, string[]>(), updating: true));
    }

    [Fact]
    public void Policy_describe_error_maps_403_401_and_keeps_server_message()
    {
        Assert.Equal("Доступ запрещён",
            AdminUsersPolicy.DescribeError(new ApiException(HttpStatusCode.Forbidden, "Доступ запрещён"), "fallback"));
        Assert.Equal(AdminUsersPolicy.ForbiddenMessage,
            AdminUsersPolicy.DescribeError(new ApiException(HttpStatusCode.Forbidden, "Forbidden"), "fallback"));
        Assert.Equal(AdminUsersPolicy.SessionExpiredMessage,
            AdminUsersPolicy.DescribeError(new ApiException(HttpStatusCode.Unauthorized, "Требуется авторизация"), "fallback"));
        Assert.Equal("Логин уже занят.",
            AdminUsersPolicy.DescribeError(new ApiException(HttpStatusCode.Conflict, "Логин уже занят."), "fallback"));
        Assert.Equal("Не удалось создать пользователя.",
            AdminUsersPolicy.DescribeError(new InvalidOperationException(""), "Не удалось создать пользователя."));
        Assert.Equal("boom",
            AdminUsersPolicy.DescribeError(new InvalidOperationException("boom"), "fallback"));
    }

    [Fact]
    public void ApiProblem_field_error_is_case_insensitive_and_skips_empty_values()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["LunchStart"] = new[] { "  ", "Начало обеда — в формате HH:mm." },
        };

        Assert.Equal("Начало обеда — в формате HH:mm.", ApiProblem.FieldError(errors, "lunchStart"));
        Assert.Null(ApiProblem.FieldError(errors, "lunchEnd"));
        Assert.Null(ApiProblem.FieldError(errors, ""));
        Assert.Null(ApiProblem.FieldError(null, "login"));
        Assert.Null(ApiProblem.FieldError(new Dictionary<string, string[]>(), "login"));
    }

    // --- AdminUsersPanel: загрузка списка ---------------------------------------------------------

    [Fact]
    public async Task Panel_loads_users_from_api()
    {
        var api = new FakeApi();
        api.SetUsers(
            User(1, "admin", "Админ", "admin"),
            User(2, "operator2", "Оператор 2", "operator", "14:00", "15:00", notes: 5));
        var session = Session(1, "admin", "admin");
        using var panel = CreatePanel(api, session, new Probe());

        await Call(panel, "LoadAsync");

        Assert.Equal(1, api.GetUsersCalls);
        var users = Field<IReadOnlyList<AdminUserDto>>(panel, "_users");
        Assert.Equal(2, users.Count);
        Assert.Equal("operator2", users[1].Login);
        Assert.Equal(5, users[1].NotesCount);
        Assert.Null(Field<string?>(panel, "_loadError"));
        Assert.False(Field<bool>(panel, "_usersLoading"));
    }

    [Fact]
    public async Task Panel_load_failure_shows_error_and_403_maps_to_access_denied()
    {
        var api = new FakeApi { GetUsersFailure = new ApiException(HttpStatusCode.Forbidden, "Доступ запрещён") };
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());

        await Call(panel, "LoadAsync");

        Assert.Equal("Доступ запрещён", Field<string?>(panel, "_loadError"));
        Assert.Empty(Field<IReadOnlyList<AdminUserDto>>(panel, "_users"));
        Assert.False(Field<bool>(panel, "_usersLoading"));

        api.GetUsersFailure = new ApiException(HttpStatusCode.InternalServerError, "Сервер упал (фейк).");
        await Call(panel, "LoadAsync");
        Assert.Equal("Сервер упал (фейк).", Field<string?>(panel, "_loadError"));
    }

    // --- AdminUsersPanel: создание -----------------------------------------------------------------

    [Fact]
    public async Task Panel_creates_user_with_trimmed_fields_normalized_lunch_and_reloads_list()
    {
        var api = new FakeApi();
        api.SetUsers(User(1, "admin", "Админ", "admin"));
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "OpenCreate");
        Assert.True(Field<bool>(panel, "_creating"));
        Assert.Equal(AdminUsersPolicy.OperatorRole, Field<string>(panel, "_createRole"));

        SetField(panel, "_createLogin", "  operator2 ");
        SetField(panel, "_createName", " Иван Петров ");
        SetField(panel, "_createPassword", "password-123");
        SetField(panel, "_createRole", AdminUsersPolicy.AdminRole);
        SetField(panel, "_createLunchStart", "13:00");
        SetField(panel, "_createLunchEnd", "14:00");

        await Call(panel, "SaveCreateAsync");

        var request = Assert.Single(api.UserCreates);
        Assert.Equal("operator2", request.Login);
        Assert.Equal("Иван Петров", request.Name);
        Assert.Equal("password-123", request.Password);
        Assert.Equal("admin", request.Role);
        Assert.Equal("13:00", request.LunchStart);
        Assert.Equal("14:00", request.LunchEnd);
        Assert.False(Field<bool>(panel, "_creating"));
        Assert.False(Field<bool>(panel, "_busy"));
        Assert.Null(Field<string?>(panel, "_createError"));
        Assert.Equal(2, api.GetUsersCalls); // список перечитан после создания
        Assert.Contains(Field<IReadOnlyList<AdminUserDto>>(panel, "_users"), u => u.Login == "operator2");
    }

    [Fact]
    public async Task Panel_create_with_empty_lunch_sends_null_times()
    {
        var api = new FakeApi();
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        Invoke(panel, "OpenCreate");
        SetField(panel, "_createLogin", "operator3");
        SetField(panel, "_createName", "Оператор 3");
        SetField(panel, "_createPassword", "password-123");
        SetField(panel, "_createLunchStart", "");
        SetField(panel, "_createLunchEnd", "");

        await Call(panel, "SaveCreateAsync");

        var request = Assert.Single(api.UserCreates);
        Assert.Equal("operator", request.Role);
        Assert.Null(request.LunchStart);
        Assert.Null(request.LunchEnd);
    }

    [Fact]
    public async Task Panel_create_blocks_invalid_form_without_api_call()
    {
        var api = new FakeApi();
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        Invoke(panel, "OpenCreate");
        SetField(panel, "_createLogin", "ab");
        SetField(panel, "_createName", "Имя");
        SetField(panel, "_createPassword", "short");
        SetField(panel, "_createLunchStart", "14:00");
        SetField(panel, "_createLunchEnd", "");

        await Call(panel, "SaveCreateAsync");

        Assert.Empty(api.UserCreates);
        Assert.True(Field<bool>(panel, "_creating"));
        Assert.NotNull(Field<string?>(panel, "_createLoginError"));
        Assert.NotNull(Field<string?>(panel, "_createPasswordError"));
        Assert.NotNull(Field<string?>(panel, "_createLunchEndError"));
        Assert.Null(Field<string?>(panel, "_createError"));
    }

    [Fact]
    public async Task Panel_create_server_error_keeps_form_open_and_maps_problem_json()
    {
        var api = new FakeApi
        {
            CreateUserFailure = new ApiException(HttpStatusCode.Conflict, "Логин уже занят."),
        };
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        Invoke(panel, "OpenCreate");
        FillCreateValid(panel);
        SetField(panel, "_createLogin", "taken");

        await Call(panel, "SaveCreateAsync");

        Assert.True(Field<bool>(panel, "_creating"));
        Assert.False(Field<bool>(panel, "_busy"));
        Assert.Equal("Логин уже занят.", Field<string?>(panel, "_createError"));
        Assert.Equal("taken", Field<string>(panel, "_createLogin"));

        // problem+json с errors по полям: ошибка поля показывается под полем, общий текст — в алерте.
        api.CreateUserFailure = new ApiException(
            HttpStatusCode.BadRequest,
            "Проверьте значения полей.",
            errors: new Dictionary<string, string[]> { ["login"] = new[] { "Логин: буквы, цифры, точка, дефис и подчёркивание." } });
        await Call(panel, "SaveCreateAsync");

        Assert.Equal("Логин: буквы, цифры, точка, дефис и подчёркивание.", Field<string?>(panel, "_createLoginError"));
        Assert.NotNull(Field<string?>(panel, "_createError"));

        api.CreateUserFailure = new ApiException(HttpStatusCode.Forbidden, "Доступ запрещён");
        await Call(panel, "SaveCreateAsync");
        Assert.Equal("Доступ запрещён", Field<string?>(panel, "_createError"));
    }

    [Fact]
    public async Task Panel_create_invokes_Api_and_cancel_closes_form()
    {
        var api = new FakeApi();
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        Invoke(panel, "OpenCreate");
        Invoke(panel, "CancelForms");
        Assert.False(Field<bool>(panel, "_creating"));

        // Пока форма закрыта, SaveCreateAsync ничего не делает.
        await Call(panel, "SaveCreateAsync");
        Assert.Empty(api.UserCreates);
    }

    // --- AdminUsersPanel: редактирование -----------------------------------------------------------

    [Fact]
    public async Task Panel_edit_prefills_form_and_sends_update_with_new_password_or_null()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var other = User(2, "operator2", "Оператор 2", "operator", "14:00", "15:00", notes: 3);
        var api = new FakeApi();
        api.SetUsers(admin, other);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "OpenEdit", other);
        Assert.NotNull(Field<AdminUserDto?>(panel, "_editing"));
        Assert.Equal("operator2", Field<string>(panel, "_editLogin"));
        Assert.Equal("Оператор 2", Field<string>(panel, "_editName"));
        Assert.Equal("operator", Field<string>(panel, "_editRole"));
        Assert.Equal("14:00", Field<string>(panel, "_editLunchStart"));
        Assert.Equal("15:00", Field<string>(panel, "_editLunchEnd"));
        Assert.Equal("", Field<string>(panel, "_editPassword"));
        Assert.False(Prop<bool>(panel, "IsEditingSelf"));

        // Без нового пароля — NewPassword = null, роль повышена до admin, обед сдвинут.
        SetField(panel, "_editRole", "admin");
        SetField(panel, "_editLunchStart", "12:00");
        SetField(panel, "_editLunchEnd", "13:00");
        await Call(panel, "SaveEditAsync");

        var first = Assert.Single(api.UserUpdates);
        Assert.Equal(2, first.Id);
        Assert.Equal("operator2", first.Request.Login);
        Assert.Equal("Оператор 2", first.Request.Name);
        Assert.Equal("admin", first.Request.Role);
        Assert.Equal("12:00", first.Request.LunchStart);
        Assert.Equal("13:00", first.Request.LunchEnd);
        Assert.Null(first.Request.NewPassword);
        Assert.Null(Field<AdminUserDto?>(panel, "_editing"));
        Assert.Equal(2, api.GetUsersCalls);

        // С новым паролем — NewPassword уходит как есть.
        var reloaded = Field<IReadOnlyList<AdminUserDto>>(panel, "_users").Single(u => u.Id == 2);
        Invoke(panel, "OpenEdit", reloaded);
        SetField(panel, "_editPassword", "new-password-1");
        SetField(panel, "_editLunchStart", "");
        SetField(panel, "_editLunchEnd", "");
        await Call(panel, "SaveEditAsync");

        var second = api.UserUpdates[^1];
        Assert.Equal("new-password-1", second.Request.NewPassword);
        Assert.Null(second.Request.LunchStart);
        Assert.Null(second.Request.LunchEnd);
    }

    [Fact]
    public async Task Panel_edit_self_keeps_original_role_even_if_field_was_changed()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var api = new FakeApi();
        api.SetUsers(admin);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "OpenEdit", admin);
        Assert.True(Prop<bool>(panel, "IsEditingSelf"));

        // Пользователь не может сменить роль сам себе через select (disabled), но даже программное
        // изменение поля не отправит понижение роли: уходит исходная роль учётной записи.
        SetField(panel, "_editRole", "operator");
        SetField(panel, "_editName", "Главный админ");
        await Call(panel, "SaveEditAsync");

        var update = Assert.Single(api.UserUpdates);
        Assert.Equal(1, update.Id);
        Assert.Equal("admin", update.Request.Role);
        Assert.Equal("Главный админ", update.Request.Name);
    }

    [Fact]
    public async Task Panel_edit_blocks_invalid_form_and_shows_server_errors()
    {
        var other = User(2, "operator2", "Оператор 2", "operator");
        var api = new FakeApi();
        api.SetUsers(User(1, "admin", "Админ", "admin"), other);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");
        Invoke(panel, "OpenEdit", other);

        SetField(panel, "_editLogin", "x");
        SetField(panel, "_editPassword", "123");
        SetField(panel, "_editLunchStart", "14:00");
        SetField(panel, "_editLunchEnd", "14:00");
        await Call(panel, "SaveEditAsync");

        Assert.Empty(api.UserUpdates);
        Assert.NotNull(Field<string?>(panel, "_editLoginError"));
        Assert.NotNull(Field<string?>(panel, "_editPasswordError"));
        Assert.NotNull(Field<string?>(panel, "_editLunchEndError"));
        Assert.NotNull(Field<AdminUserDto?>(panel, "_editing"));

        SetField(panel, "_editLogin", "operator2");
        SetField(panel, "_editPassword", "");
        SetField(panel, "_editLunchStart", "");
        SetField(panel, "_editLunchEnd", "");
        api.UpdateUserFailure = new ApiException(HttpStatusCode.Conflict, "Логин уже занят.");
        await Call(panel, "SaveEditAsync");

        Assert.Empty(api.UserUpdates);
        Assert.NotNull(Field<AdminUserDto?>(panel, "_editing"));
        Assert.Equal("Логин уже занят.", Field<string?>(panel, "_editError"));
        Assert.False(Field<bool>(panel, "_busy"));
    }

    // --- AdminUsersPanel: удаление -----------------------------------------------------------------

    [Fact]
    public async Task Panel_delete_asks_confirmation_deletes_and_reloads()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var other = User(2, "operator2", "Оператор 2", "operator");
        var api = new FakeApi();
        api.SetUsers(admin, other);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "AskDelete", other);
        Assert.Equal(other, Field<AdminUserDto?>(panel, "_deleteTarget"));

        await Call(panel, "ConfirmDeleteAsync");

        Assert.Equal(new[] { 2 }, api.UserDeletes);
        Assert.Null(Field<AdminUserDto?>(panel, "_deleteTarget"));
        Assert.Null(Field<string?>(panel, "_deleteError"));
        Assert.False(Field<bool>(panel, "_deleting"));
        Assert.Equal(2, api.GetUsersCalls);
        Assert.Equal(new[] { 1 }, Field<IReadOnlyList<AdminUserDto>>(panel, "_users").Select(u => u.Id).ToArray());
    }

    [Fact]
    public async Task Panel_cannot_delete_self_in_ui()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var api = new FakeApi();
        api.SetUsers(admin);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "AskDelete", admin);
        Assert.Null(Field<AdminUserDto?>(panel, "_deleteTarget"));

        // Даже если цель удаления подставлена в обход UI, ConfirmDeleteAsync не отправляет DELETE себя.
        SetField(panel, "_deleteTarget", admin);
        await Call(panel, "ConfirmDeleteAsync");
        Assert.Empty(api.UserDeletes);
    }

    [Fact]
    public async Task Panel_delete_error_stays_in_confirmation_and_cancel_clears_it()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var other = User(2, "operator2", "Оператор 2", "operator");
        var api = new FakeApi { DeleteUserFailure = new ApiException(HttpStatusCode.Forbidden, "Доступ запрещён") };
        api.SetUsers(admin, other);
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), new Probe());
        await Call(panel, "LoadAsync");

        Invoke(panel, "AskDelete", other);
        await Call(panel, "ConfirmDeleteAsync");

        Assert.Equal("Доступ запрещён", Field<string?>(panel, "_deleteError"));
        Assert.Equal(other, Field<AdminUserDto?>(panel, "_deleteTarget"));
        Assert.False(Field<bool>(panel, "_deleting"));

        Invoke(panel, "CancelDelete");
        Assert.Null(Field<AdminUserDto?>(panel, "_deleteTarget"));
        Assert.Null(Field<string?>(panel, "_deleteError"));
    }

    // --- AdminUsersPanel: закрытие, Escape, фокус-ловушка, dispose ------------------------------------

    [Fact]
    public async Task Panel_escape_cancels_delete_first_then_closes_panel()
    {
        var admin = User(1, "admin", "Админ", "admin");
        var other = User(2, "operator2", "Оператор 2", "operator");
        var api = new FakeApi();
        api.SetUsers(admin, other);
        var closed = new Probe();
        using var panel = CreatePanel(api, Session(1, "admin", "admin"), closed);
        await Call(panel, "LoadAsync");

        Invoke(panel, "AskDelete", other);
        await Call(panel, "OnKeyDown", new KeyboardEventArgs { Key = "Escape" });
        Assert.Null(Field<AdminUserDto?>(panel, "_deleteTarget"));
        Assert.Equal(0, closed.Calls);

        await Call(panel, "OnKeyDown", new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(1, closed.Calls);

        await Call(panel, "OnKeyDown", new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(1, closed.Calls);

        await Call(panel, "CloseAsync");
        Assert.Equal(2, closed.Calls);
    }

    [Fact]
    public void Panel_dispose_releases_focus_trap_once()
    {
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(AdminUsersPanel)));
        var js = new NullJsRuntime();
        var panel = new AdminUsersPanel();
        Inject(panel, "Api", new FakeApi());
        Inject(panel, "Session", Session(1, "admin", "admin"));
        Inject(panel, "JS", js);

        panel.Dispose();
        panel.Dispose();

        Assert.True(Field<bool>(panel, "_disposed"));
        var call = Assert.Single(js.Calls);
        Assert.Contains("admin-users-modal", call);
    }

    // --- MainScreen: кнопка «Пользователи» только для admin ------------------------------------------

    [Fact]
    public async Task MainScreen_admin_button_is_visible_and_opens_panel_only_for_admin_role()
    {
        var api = new FakeApi();
        var operatorSession = new FakeSession
        {
            IsAuthenticated = true,
            User = new UserDto(2, "operator2", "Оператор 2", "operator"),
        };
        await using (var screen = CreateScreen(api, operatorSession))
        {
            Assert.False(Prop<bool>(screen, "IsAdmin"));
            Invoke(screen, "OpenAdmin");
            Assert.False(Field<bool>(screen, "_adminOpen"));
        }

        var adminSession = new FakeSession
        {
            IsAuthenticated = true,
            User = new UserDto(1, "admin", "Админ", "ADMIN"),
        };
        await using (var screen = CreateScreen(api, adminSession))
        {
            Assert.True(Prop<bool>(screen, "IsAdmin"));
            Invoke(screen, "OpenAdmin");
            Assert.True(Field<bool>(screen, "_adminOpen"));
            Invoke(screen, "CloseAdmin");
            Assert.False(Field<bool>(screen, "_adminOpen"));

            Invoke(screen, "OpenAdmin");
            Invoke(screen, "ClearUiState");
            Assert.False(Field<bool>(screen, "_adminOpen"));
        }
    }

    [Fact]
    public async Task MainScreen_admin_button_is_hidden_for_anonymous_session()
    {
        var api = new FakeApi();
        var session = new FakeSession { IsAuthenticated = false, User = null };
        await using var screen = CreateScreen(api, session);

        Assert.False(Prop<bool>(screen, "IsAdmin"));
        Invoke(screen, "OpenAdmin");
        Assert.False(Field<bool>(screen, "_adminOpen"));
    }

    // --- Вспомогательное ---------------------------------------------------------------------------

    private static AdminUserDto User(
        int id, string login, string name, string role,
        string? lunchStart = null, string? lunchEnd = null, int notes = 0)
        => new(id, login, name, role, lunchStart, lunchEnd, SoundVolumePolicy.Default,
            new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero), notes);

    private static FakeSession Session(int id, string login, string role) => new()
    {
        IsAuthenticated = true,
        User = new UserDto(id, login, "Пользователь " + login, role),
    };

    private static void FillCreateValid(AdminUsersPanel panel)
    {
        SetField(panel, "_createLogin", "operator9");
        SetField(panel, "_createName", "Новый Оператор");
        SetField(panel, "_createPassword", "password-123");
        SetField(panel, "_createRole", AdminUsersPolicy.OperatorRole);
        SetField(panel, "_createLunchStart", "");
        SetField(panel, "_createLunchEnd", "");
    }

    private static AdminUsersPanel CreatePanel(FakeApi api, FakeSession session, Probe closed)
    {
        var panel = new AdminUsersPanel();
        Inject(panel, "Api", api);
        Inject(panel, "Session", session);
        Inject(panel, "JS", new NullJsRuntime());
        Inject(panel, "OnClose", EventCallback.Factory.Create(closed, () => closed.Record(null)));
        return panel;
    }

    private static MainScreen CreateScreen(FakeApi api, FakeSession session)
    {
        var screen = new MainScreen();
        Inject(screen, "Api", api);
        Inject(screen, "Native", new FakeNative());
        Inject(screen, "Session", session);
        return screen;
    }

    private static void Inject(object component, string propertyName, object? value)
    {
        var property = component.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено свойство {propertyName} у {component.GetType().Name}");
        property.SetValue(component, value);
    }

    private static T Field<T>(object component, string name)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        return (T)field.GetValue(component)!;
    }

    private static void SetField(object component, string name, object? value)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        field.SetValue(component, value);
    }

    private static T Prop<T>(object component, string name)
    {
        var property = component.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено свойство {name} у {component.GetType().Name}");
        return (T)property.GetValue(component)!;
    }

    private static Task Call(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return (Task)method.Invoke(component, args)!;
    }

    private static object? Invoke(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return method.Invoke(component, args);
    }

    private sealed class Probe : IHandleEvent
    {
        public int Calls { get; private set; }

        public void Record(object? argument) => Calls++;

        public Task HandleEventAsync(EventCallbackWorkItem item, object? arg) => item.InvokeAsync(arg);

        public Task StateHasChanged() => Task.CompletedTask;
    }

    private sealed class NullJsRuntime : IJSRuntime
    {
        public List<string> Calls { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier + ":" + string.Join("|", args?.Select(a => a?.ToString()) ?? Array.Empty<string>()));
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => InvokeAsync<TValue>(identifier, args);
    }
}
