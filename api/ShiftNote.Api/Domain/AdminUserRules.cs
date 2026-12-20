using System.Text;
using ShiftNote.Shared;

namespace ShiftNote.Api.Domain;

/// <summary>
/// Админка пользователей (волна v0.5): валидация и нормализация запросов создания/обновления учётной записи.
/// Правила логина/имени совпадают с саморегистрацией (AuthService), кроме пароля: для админ-создаваемых
/// аккаунтов минимум 4 символа (а не 8), максимум — те же 72 байта UTF-8 (ограничение bcrypt).
/// </summary>
public static class AdminUserRules
{
    public const int LoginMin = 3;
    public const int LoginMax = 64;
    public const int PasswordMin = 4;
    public const int PasswordMaxBytes = 72;
    public const int NameMax = 128;

    /// <summary>Валидация тела POST /api/admin/users. Ключи ошибок — имена полей запроса.</summary>
    public static Dictionary<string, string[]> ValidateCreate(AdminUserCreateRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        ValidateLogin(request.Login, errors);
        ValidateName(request.Name, errors);
        ValidatePassword(request.Password, "password", errors);

        // Роль необязательна: null/пусто → operator; иначе только operator | admin.
        var role = UserRoles.Normalize(request.Role);
        if (!UserRoles.IsValid(role))
            errors["role"] = ["Роль: operator или admin."];

        AddLunchErrors(request.LunchStart, request.LunchEnd, errors);
        return errors;
    }

    /// <summary>
    /// Валидация тела PUT /api/admin/users/{id}. Все поля, кроме NewPassword, обязательны.
    /// Самозащита: администратор не может сменить роль собственной учётной записи (targetId == actorId).
    /// </summary>
    public static Dictionary<string, string[]> ValidateUpdate(
        AdminUserUpdateRequest? request, int targetId, int actorId, string currentRole)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        ValidateLogin(request.Login, errors);
        ValidateName(request.Name, errors);

        var rawRole = request.Role?.Trim() ?? "";
        if (rawRole.Length == 0)
        {
            errors["role"] = ["Роль обязательна: operator или admin."];
        }
        else if (!UserRoles.IsValid(rawRole))
        {
            errors["role"] = ["Роль: operator или admin."];
        }
        else if (targetId == actorId && !string.Equals(rawRole, currentRole, StringComparison.OrdinalIgnoreCase))
        {
            errors["role"] = ["Нельзя изменить роль собственной учётной записи."];
        }

        // Новый пароль необязателен: null/пустая (пробельная) строка — без изменения.
        if (!string.IsNullOrWhiteSpace(request.NewPassword))
            ValidatePassword(request.NewPassword, "newPassword", errors);

        AddLunchErrors(request.LunchStart, request.LunchEnd, errors);
        return errors;
    }

    /// <summary>Логин хранится в нижнем регистре без пробелов по краям (как при саморегистрации).</summary>
    public static string NormalizeLogin(string login) => login.Trim().ToLowerInvariant();

    public static string NormalizeName(string name) => name.Trim();

    private static void ValidateLogin(string? rawLogin, Dictionary<string, string[]> errors)
    {
        var login = rawLogin?.Trim() ?? "";
        if (login.Length < LoginMin || login.Length > LoginMax)
            errors["login"] = [$"Логин — от {LoginMin} до {LoginMax} символов."];
        else if (!login.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_'))
            errors["login"] = ["Логин: буквы, цифры, точка, дефис и подчёркивание."];
    }

    private static void ValidateName(string? rawName, Dictionary<string, string[]> errors)
    {
        var name = rawName?.Trim() ?? "";
        if (name.Length == 0)
            errors["name"] = ["Имя обязательно."];
        else if (name.Length > NameMax)
            errors["name"] = [$"Имя — не длиннее {NameMax} символов."];
    }

    // Пароль: 4..72 байта UTF-8 (нижняя граница — по символам, как при регистрации; верхняя — по байтам, лимит bcrypt).
    private static void ValidatePassword(string? password, string key, Dictionary<string, string[]> errors)
    {
        var value = password ?? "";
        if (value.Length < PasswordMin)
            errors[key] = [$"Пароль — не короче {PasswordMin} символов."];
        else if (Encoding.UTF8.GetByteCount(value) > PasswordMaxBytes)
            errors[key] = [$"Пароль — не длиннее {PasswordMaxBytes} байт."];
    }

    // Обед валидируется теми же правилами, что и PUT /api/me/schedule: оба null — выключен,
    // оба заданы — формат HH:mm и start < end; половинчатое состояние/формат/порядок — ошибки lunchStart/lunchEnd.
    private static void AddLunchErrors(string? lunchStart, string? lunchEnd, Dictionary<string, string[]> errors)
    {
        var lunchErrors = ScheduleRules.Validate(new ScheduleWriteRequest(lunchStart, lunchEnd));
        foreach (var (key, value) in lunchErrors) errors[key] = value;
    }
}
