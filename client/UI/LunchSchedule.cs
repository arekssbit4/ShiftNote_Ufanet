using System.Globalization;
using ShiftNote.Shared;

namespace ShiftNote.UI;

/// <summary>Итог проверки пары полей «Обед»: нормализованное время "HH:mm" и ошибки полей.</summary>
public sealed record LunchValidation(
    string? LunchStart,
    string? LunchEnd,
    string? StartError,
    string? EndError)
{
    public bool IsValid => StartError is null && EndError is null;

    public bool IsEnabled => LunchStart is not null && LunchEnd is not null;
}

/// <summary>Обед оператора в локальном времени: полуоткрытый интервал [Start, End).</summary>
public sealed record LunchWindow(TimeOnly Start, TimeOnly End)
{
    /// <summary>Подпись вида «14:00–15:00».</summary>
    public string Label => LunchSchedule.FormatLabel(Start, End);

    /// <summary>Попадание момента в обед: [начало, конец) — 14:00 входит, 15:00 уже нет.</summary>
    public bool Contains(TimeOnly time) => time >= Start && time < End;

    public bool Contains(DateTime localMoment) => Contains(TimeOnly.FromDateTime(localMoment));

    /// <summary>Конец обеда той же датой, что и переданный момент (локальное время без Kind).</summary>
    public DateTime MoveToEnd(DateTime localMoment) =>
        DateTime.SpecifyKind(localMoment.Date + End.ToTimeSpan(), DateTimeKind.Unspecified);
}

/// <summary>
/// Чистая логика функции «Обед» (docs/operator-day.md): разбор/формат "HH:mm", валидация пары,
/// попадание времени в обед, перенос на конец обеда и тексты индикатора в шапке.
/// </summary>
public static class LunchSchedule
{
    public const string TimeFormat = "HH:mm";
    public const string EmptyHint = "Пусто — обед не учитывается";

    public const string StartMissingError = "Укажите начало обеда или очистите оба поля.";
    public const string EndMissingError = "Укажите конец обеда или очистите оба поля.";
    public const string StartFormatError = "Начало обеда — в формате HH:mm.";
    public const string EndFormatError = "Конец обеда — в формате HH:mm.";
    public const string EndBeforeStartError = "Конец обеда должен быть позже начала.";

    /// <summary>Просроченный перезвон не переносим на конец уже прошедшего обеда — просим выбрать будущее время.</summary>
    public const string RemindPastLunchMessage = "Перезвон уже просрочен — выберите будущее время.";

    /// <summary>
    /// Приводит сырое значение из &lt;input type="time" step="60"&gt; к виду "HH:mm".
    /// Blazor WebView2 при @onchange отдаёт время с секундами ("14:00:00"), а не "14:00":
    /// без нормализации строгая валидация TryParseTime/Validate всегда ругалась бы на формат.
    /// Обрезает пробелы по краям; строку ровно вида "HH:mm:00" (длина 8, ':' на позициях 2 и 5,
    /// оканчивается на ":00") укорачивает до первых 5 символов. Всё остальное возвращается как есть —
    /// ошибку формата покажет Validate. Семантику TryParseTime/Validate не меняет: они строго "HH:mm".
    /// </summary>
    public static string NormalizeInput(string? raw)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 8
            && trimmed[2] == ':'
            && trimmed[5] == ':'
            && trimmed.EndsWith(":00", StringComparison.Ordinal))
        {
            return trimmed.Substring(0, 5);
        }

        return trimmed;
    }

    /// <summary>Строго "HH:mm" (00:00–23:59); пусто/пробелы и любой другой формат — false.</summary>
    public static bool TryParseTime(string? text, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length != 5 || trimmed[2] != ':')
            return false;

        return TimeOnly.TryParseExact(trimmed, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    public static string FormatTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static string FormatLabel(TimeOnly start, TimeOnly end) => $"{FormatTime(start)}–{FormatTime(end)}";

    /// <summary>
    /// Валидация пары из полей «Начало обеда» / «Конец обеда»:
    /// оба пустых — обед выключен; заполнено одно — ошибка поля; формат "HH:mm"; start &lt; end.
    /// </summary>
    public static LunchValidation Validate(string? startText, string? endText)
    {
        var startEmpty = string.IsNullOrWhiteSpace(startText);
        var endEmpty = string.IsNullOrWhiteSpace(endText);

        if (startEmpty && endEmpty)
            return new LunchValidation(null, null, null, null);
        if (startEmpty)
            return new LunchValidation(null, null, StartMissingError, null);
        if (endEmpty)
            return new LunchValidation(null, null, null, EndMissingError);

        var startOk = TryParseTime(startText, out var start);
        var endOk = TryParseTime(endText, out var end);
        if (!startOk || !endOk)
        {
            return new LunchValidation(
                null,
                null,
                startOk ? null : StartFormatError,
                endOk ? null : EndFormatError);
        }

        if (start >= end)
            return new LunchValidation(null, null, null, EndBeforeStartError);

        return new LunchValidation(FormatTime(start), FormatTime(end), null, null);
    }

    /// <summary>Обед из ответа API; оба null или некорректные данные — обед не учитывается (null).</summary>
    public static LunchWindow? FromSchedule(ScheduleDto? schedule)
    {
        if (schedule is null)
            return null;
        if (!TryParseTime(schedule.LunchStart, out var start) || !TryParseTime(schedule.LunchEnd, out var end))
            return null;
        if (start >= end)
            return null;

        return new LunchWindow(start, end);
    }

    /// <summary>
    /// Текст индикатора в шапке (локальное время): до обеда — «Обед через 0:50» (обратный отсчёт),
    /// во время — «Обед до 15:00», после — «Обед 14:00–15:00».
    /// </summary>
    public static string DescribeIndicator(LunchWindow lunch, DateTime localNow)
    {
        var time = TimeOnly.FromDateTime(localNow);

        if (time < lunch.Start)
        {
            // Минуты округляем вверх: пока обед не начался, отсчёт не должен показывать 0:00.
            var raw = lunch.Start.ToTimeSpan() - time.ToTimeSpan();
            var left = TimeSpan.FromMinutes(Math.Ceiling(raw.TotalMinutes));
            var hours = (int)left.TotalHours;
            return string.Create(CultureInfo.InvariantCulture, $"Обед через {hours}:{left.Minutes:00}");
        }

        if (time < lunch.End)
            return $"Обед до {FormatTime(lunch.End)}";

        return $"Обед {lunch.Label}";
    }

    public static string DescribeRemindConflict(LunchWindow lunch) => $"Перезвон попадает на обед ({lunch.Label}).";

    public static string MoveButtonLabel(LunchWindow lunch) => $"Перенести на {FormatTime(lunch.End)}";

    /// <summary>
    /// Есть ли смысл переносить перезвон на конец обеда: только если конец обеда ещё в будущем.
    /// Для просроченной заметки (remind_at в прошлом, обед той даты уже закончился) MoveToEnd дал бы
    /// прошедшее время — сервер отклонит remindAt (NoteRules: remindAt должен быть в будущем).
    /// </summary>
    public static bool CanMoveRemindPastLunch(LunchWindow lunch, DateTime localMoment, DateTime localNow) =>
        lunch.MoveToEnd(localMoment) > localNow;
}
