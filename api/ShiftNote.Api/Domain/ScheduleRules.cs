using System.Globalization;
using System.Text.RegularExpressions;
using ShiftNote.Api.Data;
using ShiftNote.Shared;

namespace ShiftNote.Api.Domain;

/// <summary>
/// Личный обед оператора (волна v0.3): разбор, валидация и канонический формат "HH:mm".
/// Контракт — docs/operator-day.md; хранение — users.lunch_start / users.lunch_end (TIME NULL, локальное время оператора).
/// Оба NULL — обед не учитывается; половинчатое состояние (задано только одно поле) запрещено валидацией.
/// </summary>
public static partial class ScheduleRules
{
    public const string DefaultLunchStartText = "14:00";
    public const string DefaultLunchEndText = "15:00";

    public static readonly TimeSpan DefaultLunchStart = new(14, 0, 0);
    public static readonly TimeSpan DefaultLunchEnd = new(15, 0, 0);

    // Строго "HH:mm": ровно две цифры часов (00–23), двоеточие, ровно две цифры минут (00–59). "9:00", "24:00", "12:60" — неформат.
    // [0-9] вместо \d: \d в .NET матчит и не-ASCII цифры.
    [GeneratedRegex(@"^([01][0-9]|2[0-3]):[0-5][0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    /// <summary>
    /// Валидация тела PUT /api/me/schedule.
    /// Ключи ошибок: lunchStart / lunchEnd / body — по имени поля, которое нужно исправить.
    /// </summary>
    public static Dictionary<string, string[]> Validate(ScheduleWriteRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        var startRaw = Clean(request.LunchStart);
        var endRaw = Clean(request.LunchEnd);
        var start = ParseMinutes(startRaw);
        var end = ParseMinutes(endRaw);

        if (startRaw is not null && start is null)
            errors["lunchStart"] = ["Начало обеда — в формате HH:mm (00:00–23:59)."];
        if (endRaw is not null && end is null)
            errors["lunchEnd"] = ["Конец обеда — в формате HH:mm (00:00–23:59)."];

        if (startRaw is null && endRaw is null)
            return errors; // оба поля пустые — обед выключен, это валидное состояние

        if (startRaw is null)
            errors["lunchStart"] = ["Укажите и начало, и конец обеда или оставьте оба поля пустыми."];
        if (endRaw is null)
            errors["lunchEnd"] = ["Укажите и начало, и конец обеда или оставьте оба поля пустыми."];

        // Порядок проверяем только когда оба времени разобраны: иначе пользователь получит лишнюю ошибку поверх ошибки формата.
        if (start is not null && end is not null && start.Value >= end.Value)
            errors["lunchEnd"] = ["Конец обеда должен быть позже начала."];

        return errors;
    }

    /// <summary>
    /// Каноническое значение для сохранения и ответа ("HH:mm" или оба null).
    /// Вызывать только после Validate: невалидный ввод превращается в выключенный обед.
    /// </summary>
    public static ScheduleDto Normalize(ScheduleWriteRequest request)
    {
        var start = ParseMinutes(Clean(request.LunchStart));
        var end = ParseMinutes(Clean(request.LunchEnd));
        if (start is null || end is null) return new ScheduleDto(null, null);
        return new ScheduleDto(FormatMinutes(start.Value), FormatMinutes(end.Value));
    }

    /// <summary>Записывает нормализованный обед в сущность пользователя.</summary>
    public static void Apply(User user, ScheduleDto schedule)
    {
        var start = ParseMinutes(Clean(schedule.LunchStart));
        var end = ParseMinutes(Clean(schedule.LunchEnd));
        user.LunchStart = start is null ? null : TimeSpan.FromMinutes(start.Value);
        user.LunchEnd = end is null ? null : TimeSpan.FromMinutes(end.Value);
    }

    /// <summary>DTO для ответа GET/PUT: значения из БД форматируются в канонический "HH:mm".</summary>
    public static ScheduleDto ToDto(User user) => ToDto(user.LunchStart, user.LunchEnd);

    public static ScheduleDto ToDto(TimeSpan? lunchStart, TimeSpan? lunchEnd)
    {
        // Половинчатое состояние в БД невозможно через API; если оно всё же встретилось, считаем обед выключенным.
        if (lunchStart is null || lunchEnd is null) return new ScheduleDto(null, null);
        return new ScheduleDto(FormatTime(lunchStart.Value), FormatTime(lunchEnd.Value));
    }

    public static string FormatTime(TimeSpan value) => FormatMinutes((int)value.TotalMinutes);

    private static string FormatMinutes(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    // Пустая/пробельная строка = null (поле не задано). Иначе — строка после trim.
    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim() ?? "";
        return trimmed.Length == 0 ? null : trimmed;
    }

    // "HH:mm" → минуты от полуночи (0..1439); null — если поле пустое или формат неверный.
    private static int? ParseMinutes(string? raw)
    {
        if (raw is null || !TimePattern().IsMatch(raw)) return null;
        var hours = int.Parse(raw.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        var minutes = int.Parse(raw.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        return hours * 60 + minutes;
    }
}
