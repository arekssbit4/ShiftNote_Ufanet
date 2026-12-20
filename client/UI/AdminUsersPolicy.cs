using System.Globalization;
using System.Net;
using System.Text;
using ShiftNote.Shared;

namespace ShiftNote.UI;

/// <summary>Ошибки полей формы пользователя в панели администратора.</summary>
public sealed record AdminUserValidation(
    string? LoginError,
    string? NameError,
    string? PasswordError,
    string? RoleError,
    string? LunchStartError,
    string? LunchEndError)
{
    public static readonly AdminUserValidation None = new(null, null, null, null, null, null);

    public bool IsValid =>
        LoginError is null && NameError is null && PasswordError is null && RoleError is null &&
        LunchStartError is null && LunchEndError is null;
}

/// <summary>
/// Волна v0.5 «Админка»: чистые правила панели пользователей — кто администратор, как показывать роль/обед/дату,
/// клиентская валидация форм (зеркало серверных правил AuthService) и разбор ошибок problem+json.
/// </summary>
public static class AdminUsersPolicy
{
    public const string AdminRole = "admin";
    public const string OperatorRole = "operator";
    public const string AdminRoleLabel = "Администратор";
    public const string OperatorRoleLabel = "Оператор";
    public const string MissingLunchLabel = "не указан";
    public const string ForbiddenMessage = "Доступ запрещён";
    public const string SessionExpiredMessage = "Сессия истекла. Войдите снова.";

    public const int LoginMin = 3;
    public const int LoginMax = 64;
    public const int PasswordMin = 8;
    public const int PasswordMaxBytes = 72;
    public const int NameMax = 128;

    /// <summary>Кнопка «Пользователи» в шапке видна только роли admin (без учёта регистра).</summary>
    public static bool IsAdmin(UserDto? user) =>
        user is not null && string.Equals(user.Role?.Trim(), AdminRole, StringComparison.OrdinalIgnoreCase);

    /// <summary>Своя учётная запись: удалять себя и менять себе роль нельзя (сервер это тоже запрещает).</summary>
    public static bool IsSelf(AdminUserDto? user, UserDto? sessionUser) =>
        user is not null && sessionUser is not null && user.Id == sessionUser.Id;

    public static string NormalizeRole(string? role) =>
        string.Equals(role?.Trim(), AdminRole, StringComparison.OrdinalIgnoreCase) ? AdminRole : OperatorRole;

    public static string RoleLabel(string? role) =>
        NormalizeRole(role) == AdminRole ? AdminRoleLabel : OperatorRoleLabel;

    /// <summary>Обед в таблице: «14:00–15:00» или «не указан», если обед не задан/некорректен.</summary>
    public static string LunchLabel(string? start, string? end)
    {
        var lunch = LunchSchedule.FromSchedule(new ScheduleDto(start, end));
        return lunch is null ? MissingLunchLabel : lunch.Label;
    }

    /// <summary>Дата создания в локальном времени: «dd.MM.yyyy».</summary>
    public static string CreatedLabel(DateTimeOffset createdAt) =>
        NoteFormat.ToLocal(createdAt).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static AdminUserValidation ValidateCreate(string? login, string? name, string? password, string? role, string? lunchStart, string? lunchEnd)
    {
        var lunch = LunchSchedule.Validate(lunchStart, lunchEnd);
        return new AdminUserValidation(
            ValidateLogin(login),
            ValidateName(name),
            ValidatePassword(password, required: true),
            ValidateRole(role),
            lunch.StartError,
            lunch.EndError);
    }

    public static AdminUserValidation ValidateUpdate(string? login, string? name, string? role, string? lunchStart, string? lunchEnd, string? newPassword)
    {
        var lunch = LunchSchedule.Validate(lunchStart, lunchEnd);
        return new AdminUserValidation(
            ValidateLogin(login),
            ValidateName(name),
            ValidatePassword(newPassword, required: false),
            ValidateRole(role),
            lunch.StartError,
            lunch.EndError);
    }

    public static string? ValidateLogin(string? login)
    {
        var text = login?.Trim() ?? "";
        if (text.Length == 0)
            return "Укажите логин.";
        if (text.Length < LoginMin || text.Length > LoginMax)
            return $"Логин — от {LoginMin} до {LoginMax} символов.";
        foreach (var ch in text)
        {
            if (!char.IsLetterOrDigit(ch) && ch is not ('.' or '-' or '_'))
                return "Логин: буквы, цифры, точка, дефис и подчёркивание.";
        }
        return null;
    }

    public static string? ValidateName(string? name)
    {
        var text = name?.Trim() ?? "";
        if (text.Length == 0)
            return "Имя обязательно.";
        if (text.Length > NameMax)
            return $"Имя — не длиннее {NameMax} символов.";
        return null;
    }

    /// <summary>Пароль: при создании обязателен, при редактировании пустой — «не менять».</summary>
    public static string? ValidatePassword(string? password, bool required)
    {
        var text = password ?? "";
        if (text.Length == 0)
            return required ? $"Пароль — не короче {PasswordMin} символов." : null;
        if (text.Length < PasswordMin)
            return $"Пароль — не короче {PasswordMin} символов.";
        if (Encoding.UTF8.GetByteCount(text) > PasswordMaxBytes)
            return $"Пароль — не длиннее {PasswordMaxBytes} байт.";
        return null;
    }

    private static string? ValidateRole(string? role)
    {
        var text = role?.Trim();
        if (string.IsNullOrEmpty(text) ||
            string.Equals(text, AdminRole, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, OperatorRole, StringComparison.OrdinalIgnoreCase))
            return null;
        return "Роль: оператор или администратор.";
    }

    /// <summary>Текст ошибки API для панели: 403 → «Доступ запрещён», 401 → сессия истекла, иначе — сообщение сервера.</summary>
    public static string DescribeError(Exception exception, string fallback)
    {
        var status = ApiProblem.ReadStatus(exception);
        if (status == HttpStatusCode.Forbidden)
            return ForbiddenMessage;
        if (status == HttpStatusCode.Unauthorized)
            return SessionExpiredMessage;
        return NoteFormat.DescribeError(exception, fallback);
    }

    /// <summary>Ошибки полей из problem+json (ключи login/name/password|newPassword/role/lunchStart/lunchEnd).</summary>
    public static AdminUserValidation ReadApiErrors(IReadOnlyDictionary<string, string[]>? errors, bool updating)
    {
        if (errors is null || errors.Count == 0)
            return AdminUserValidation.None;

        var password = updating
            ? ApiProblem.FieldError(errors, "newPassword") ?? ApiProblem.FieldError(errors, "password")
            : ApiProblem.FieldError(errors, "password") ?? ApiProblem.FieldError(errors, "newPassword");

        return new AdminUserValidation(
            ApiProblem.FieldError(errors, "login"),
            ApiProblem.FieldError(errors, "name"),
            password,
            ApiProblem.FieldError(errors, "role"),
            ApiProblem.FieldError(errors, "lunchStart"),
            ApiProblem.FieldError(errors, "lunchEnd"));
    }
}
