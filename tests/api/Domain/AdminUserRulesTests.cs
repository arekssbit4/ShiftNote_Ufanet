using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

/// <summary>
/// Волна v0.5 «Админка»: юнит-проверки правил валидации пользователей (без БД).
/// Логин/имя — как при саморегистрации; пароль админ-создаваемых аккаунтов — минимум 4 символа, максимум 72 байта UTF-8;
/// роль — только operator|admin; обед — правила ScheduleRules; самосмена роли запрещена.
/// </summary>
public class AdminUserRulesTests
{
    private static AdminUserCreateRequest Create(
        string login = "newuser",
        string password = "pass",
        string name = "Новый Оператор",
        string? role = null,
        string? lunchStart = null,
        string? lunchEnd = null) => new(login, password, name, role, lunchStart, lunchEnd);

    private static AdminUserUpdateRequest Update(
        string login = "newuser",
        string name = "Новый Оператор",
        string role = "operator",
        string? lunchStart = null,
        string? lunchEnd = null,
        string? newPassword = null) => new(login, name, role, lunchStart, lunchEnd, newPassword);

    [Fact]
    public void Create_with_null_body_returns_body_error()
    {
        var errors = AdminUserRules.ValidateCreate(null);

        Assert.Equal(["body"], errors.Keys);
    }

    [Fact]
    public void Create_with_valid_fields_has_no_errors_and_role_defaults_to_operator()
    {
        Assert.Empty(AdminUserRules.ValidateCreate(Create()));
        Assert.Empty(AdminUserRules.ValidateCreate(Create(role: "")));
        Assert.Empty(AdminUserRules.ValidateCreate(Create(role: "   ")));
        Assert.Equal(UserRoles.Operator, UserRoles.Normalize(null));
        Assert.Equal(UserRoles.Operator, UserRoles.Normalize(""));
        Assert.Equal(UserRoles.Admin, UserRoles.Normalize(" admin "));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("bad login!")]
    [InlineData("логин@почта")]
    public void Create_rejects_invalid_login_format(string login)
    {
        var errors = AdminUserRules.ValidateCreate(Create(login: login));

        Assert.Equal(["login"], errors.Keys);
    }

    [Fact]
    public void Create_rejects_login_out_of_length_bounds()
    {
        Assert.Equal(["login"], AdminUserRules.ValidateCreate(Create(login: new string('a', 2))).Keys);
        Assert.Equal(["login"], AdminUserRules.ValidateCreate(Create(login: new string('a', 65))).Keys);
        // Границы 3 и 64 допустимы; пробелы по краям обрезаются.
        Assert.Empty(AdminUserRules.ValidateCreate(Create(login: "  abc  ")));
        Assert.Empty(AdminUserRules.ValidateCreate(Create(login: new string('a', 64))));
    }

    [Fact]
    public void Create_password_min_is_4_chars_and_max_is_72_utf8_bytes()
    {
        // 3 символа — меньше минимума 4 (для саморегистрации минимум 8, здесь — 4).
        Assert.Equal(["password"], AdminUserRules.ValidateCreate(Create(password: "abc")).Keys);
        // Ровно 4 — допустимо.
        Assert.Empty(AdminUserRules.ValidateCreate(Create(password: "abcd")));
        // 72 байта UTF-8 (36 кириллических 'я') — допустимо; 73 ASCII-байта и 74 байта кириллицей — нет.
        Assert.Empty(AdminUserRules.ValidateCreate(Create(password: new string('я', 36))));
        Assert.Equal(["password"], AdminUserRules.ValidateCreate(Create(password: new string('a', 73))).Keys);
        Assert.Equal(["password"], AdminUserRules.ValidateCreate(Create(password: new string('я', 37))).Keys);
    }

    [Fact]
    public void Create_name_is_required_and_limited_to_128_chars()
    {
        Assert.Equal(["name"], AdminUserRules.ValidateCreate(Create(name: "   ")).Keys);
        Assert.Equal(["name"], AdminUserRules.ValidateCreate(Create(name: new string('и', 129))).Keys);
        Assert.Empty(AdminUserRules.ValidateCreate(Create(name: new string('и', 128))));
    }

    [Theory]
    [InlineData("superuser")]
    [InlineData("Admin")]
    [InlineData("ADMIN")]
    [InlineData("оператор")]
    public void Create_role_allows_only_lowercase_operator_or_admin(string role)
    {
        var errors = AdminUserRules.ValidateCreate(Create(role: role));

        Assert.Equal(["role"], errors.Keys);
    }

    [Theory]
    [InlineData("operator")]
    [InlineData("admin")]
    [InlineData(" admin ")]
    public void Create_accepts_operator_and_admin_roles(string role)
    {
        Assert.Empty(AdminUserRules.ValidateCreate(Create(role: role)));
    }

    [Fact]
    public void Create_lunch_follows_schedule_rules()
    {
        // Оба null — обед выключен; оба заданы валидно — ок.
        Assert.Empty(AdminUserRules.ValidateCreate(Create(lunchStart: null, lunchEnd: null)));
        Assert.Empty(AdminUserRules.ValidateCreate(Create(lunchStart: "09:00", lunchEnd: "10:00")));
        // Половинчатое состояние — ошибка на пустом поле.
        Assert.Equal(["lunchEnd"], AdminUserRules.ValidateCreate(Create(lunchStart: "09:00", lunchEnd: null)).Keys);
        Assert.Equal(["lunchStart"], AdminUserRules.ValidateCreate(Create(lunchStart: null, lunchEnd: "10:00")).Keys);
        // Формат и порядок.
        Assert.Equal(["lunchStart"], AdminUserRules.ValidateCreate(Create(lunchStart: "9:00", lunchEnd: "10:00")).Keys);
        Assert.Equal(["lunchEnd"], AdminUserRules.ValidateCreate(Create(lunchStart: "10:00", lunchEnd: "09:00")).Keys);
        Assert.Equal(["lunchEnd"], AdminUserRules.ValidateCreate(Create(lunchStart: "10:00", lunchEnd: "10:00")).Keys);
    }

    [Fact]
    public void Create_collects_errors_for_several_fields_at_once()
    {
        var errors = AdminUserRules.ValidateCreate(Create(login: "x", password: "1", name: "", role: "root", lunchStart: "9:00", lunchEnd: null));

        Assert.Contains("login", errors.Keys);
        Assert.Contains("password", errors.Keys);
        Assert.Contains("name", errors.Keys);
        Assert.Contains("role", errors.Keys);
        Assert.Contains("lunchStart", errors.Keys);
    }

    [Fact]
    public void Update_with_null_body_returns_body_error()
    {
        var errors = AdminUserRules.ValidateUpdate(null, targetId: 2, actorId: 1, currentRole: UserRoles.Admin);

        Assert.Equal(["body"], errors.Keys);
    }

    [Fact]
    public void Update_requires_role_and_rejects_unknown_role()
    {
        var missing = AdminUserRules.ValidateUpdate(Update(role: ""), targetId: 2, actorId: 1, currentRole: UserRoles.Admin);
        Assert.Equal(["role"], missing.Keys);
        Assert.Equal("Роль обязательна: operator или admin.", missing["role"][0]);

        var unknown = AdminUserRules.ValidateUpdate(Update(role: "root"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin);
        Assert.Equal(["role"], unknown.Keys);
    }

    [Fact]
    public void Update_forbids_changing_own_role_only_when_role_actually_changes()
    {
        // Смена роли собственной учётной записи admin → operator запрещена.
        var self = AdminUserRules.ValidateUpdate(Update(role: "operator"), targetId: 1, actorId: 1, currentRole: UserRoles.Admin);
        Assert.Equal(["role"], self.Keys);
        Assert.Equal(["Нельзя изменить роль собственной учётной записи."], self["role"]);

        // Собственная запись с той же ролью (полное обновление) — разрешена: меняются имя/логин/обед.
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(role: "admin", name: "Новое имя"), targetId: 1, actorId: 1, currentRole: UserRoles.Admin));

        // Роль другого пользователя менять можно.
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(role: "admin"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
    }

    [Fact]
    public void Update_new_password_is_optional_but_when_set_obeys_4_to_72_bytes()
    {
        // null / пустая / пробельная строка — без изменения пароля.
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(newPassword: null), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(newPassword: ""), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(newPassword: "   "), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
        // Заданный пароль — те же границы 4..72 байт, ключ ошибки — имя поля newPassword.
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(newPassword: "abcd"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
        Assert.Equal(["newPassword"], AdminUserRules.ValidateUpdate(Update(newPassword: "abc"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin).Keys);
        Assert.Equal(["newPassword"], AdminUserRules.ValidateUpdate(Update(newPassword: new string('a', 73)), targetId: 2, actorId: 1, currentRole: UserRoles.Admin).Keys);
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(newPassword: new string('я', 36)), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
    }

    [Fact]
    public void Update_validates_login_name_and_lunch_like_create()
    {
        Assert.Equal(["login"], AdminUserRules.ValidateUpdate(Update(login: "x"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin).Keys);
        Assert.Equal(["name"], AdminUserRules.ValidateUpdate(Update(name: " "), targetId: 2, actorId: 1, currentRole: UserRoles.Admin).Keys);
        Assert.Equal(["lunchEnd"], AdminUserRules.ValidateUpdate(Update(lunchStart: "09:00", lunchEnd: null), targetId: 2, actorId: 1, currentRole: UserRoles.Admin).Keys);
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(lunchStart: "09:00", lunchEnd: "10:00"), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
        // Оба null очищают обед — валидное обновление.
        Assert.Empty(AdminUserRules.ValidateUpdate(Update(lunchStart: null, lunchEnd: null), targetId: 2, actorId: 1, currentRole: UserRoles.Admin));
    }

    [Fact]
    public void Normalization_trims_login_and_lowercases_it()
    {
        Assert.Equal("admin", AdminUserRules.NormalizeLogin("  Admin "));
        Assert.Equal("new.user-1_x", AdminUserRules.NormalizeLogin("New.User-1_X"));
        Assert.Equal("Иван Петров", AdminUserRules.NormalizeName("  Иван Петров  "));
    }

    [Fact]
    public void UserRoles_all_contains_only_operator_and_admin()
    {
        Assert.Equal(["operator", "admin"], UserRoles.All);
        Assert.True(UserRoles.IsValid("operator"));
        Assert.True(UserRoles.IsValid("admin"));
        Assert.False(UserRoles.IsValid(null));
        Assert.False(UserRoles.IsValid(""));
        Assert.False(UserRoles.IsValid("Operator"));
    }
}
