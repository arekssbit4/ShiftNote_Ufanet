using System.Globalization;
using System.Net;
using ShiftNote.Shared;

namespace ShiftNote.UI;

public static class NoteFormat
{
    public const string StatusOpen = "open";
    public const string StatusDone = "done";
    public const string CbPending = "pending";
    public const string CbMissed = "missed";
    public const string CbDone = "done";
    public const string FallbackTagKey = "drugoe";
    public const string FallbackTagColor = "#6E727C";

    public static TagDto? FindTag(IReadOnlyList<TagDto>? tags, string? key)
    {
        if (tags is null || string.IsNullOrEmpty(key)) return null;
        foreach (var tag in tags)
        {
            if (string.Equals(tag.Key, key, StringComparison.Ordinal)) return tag;
        }
        return null;
    }

    public static string TagLabel(IReadOnlyList<TagDto>? tags, string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return "Без тега";
        var found = FindTag(tags, tag);
        return found is null || string.IsNullOrWhiteSpace(found.Label) ? tag : found.Label;
    }

    public static string TagColor(IReadOnlyList<TagDto>? tags, string? tag)
    {
        var found = FindTag(tags, tag);
        return found is null || string.IsNullOrWhiteSpace(found.Color) ? FallbackTagColor : found.Color;
    }

    public static string TicketLabel(int ticketNo) =>
        string.Create(CultureInfo.InvariantCulture, $"Заявка № {ticketNo}");

    public static string TextSnippet(string? text, int maxLength = 60)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length <= maxLength) return flat;
        return flat[..(maxLength - 1)].TrimEnd() + "…";
    }

    public static string StatusLabel(string? status) => status == StatusDone ? "Решено" : "Открыто";

    public static string CallbackStateLabel(string? cbState) => cbState switch
    {
        CbDone => "Перезвон: позвонил",
        CbMissed => "Перезвон: пропущен",
        _ => string.Empty,
    };

    public static bool IsPending(NoteDto note) =>
        note.Status == StatusOpen && note.CbState == CbPending && note.RemindAt is not null;

    public static bool IsOverdue(NoteDto note, DateTimeOffset now) =>
        note.Status == StatusOpen &&
        note.CbState == CbPending &&
        note.RemindAt is { } due &&
        (note.IsOverdue || due <= now);

    public static DateTimeOffset LocalToUtc(DateTime local) =>
        new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)).ToUniversalTime();

    public static DateTime ToLocal(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, TimeZoneInfo.Local).DateTime;

    public static string FormatLocal(DateTimeOffset value) =>
        ToLocal(value).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FormatClock(DateTimeOffset value) =>
        ToLocal(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDateTimeInput(DateTime local) =>
        local.ToString(local.Second == 0 ? "yyyy-MM-ddTHH:mm" : "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    public static string FormatCountdown(DateTimeOffset due, DateTimeOffset now)
    {
        var left = due - now;
        if (left <= TimeSpan.Zero) return "просрочен";
        var hours = (int)left.TotalHours;
        return hours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"через {hours}:{left.Minutes:00}:{left.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"через {left.Minutes:00}:{left.Seconds:00}");
    }

    public static string FormatOverdue(DateTimeOffset due, DateTimeOffset now)
    {
        var late = now - due;
        if (late.TotalMinutes < 1) return "просрочен только что";
        if (late.TotalHours < 1) return string.Create(CultureInfo.InvariantCulture, $"просрочен {(int)late.TotalMinutes} мин");
        if (late.TotalDays < 1) return string.Create(CultureInfo.InvariantCulture, $"просрочен {(int)late.TotalHours} ч {late.Minutes} мин");
        return string.Create(CultureInfo.InvariantCulture, $"просрочен {(int)late.TotalDays} дн");
    }

    public static string FormatRelative(DateTimeOffset due, DateTimeOffset now)
    {
        var span = due - now;
        if (span <= TimeSpan.Zero) return "время уже прошло, напоминание сработает сразу";
        if (span.TotalMinutes < 1) return "менее чем через минуту";
        if (span.TotalHours < 1) return string.Create(CultureInfo.InvariantCulture, $"через {(int)Math.Ceiling(span.TotalMinutes)} мин");
        if (span.TotalDays < 1) return string.Create(CultureInfo.InvariantCulture, $"через {(int)span.TotalHours} ч {span.Minutes} мин");
        return string.Create(CultureInfo.InvariantCulture, $"через {(int)span.TotalDays} дн");
    }

    public static string DescribeError(Exception exception, string fallback = "Не удалось выполнить запрос. Попробуйте ещё раз.")
    {
        return exception switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Сессия истекла. Войдите снова.",
            HttpRequestException { StatusCode: HttpStatusCode.BadRequest } => "Сервер отклонил данные. Проверьте поля.",
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Запись не найдена — возможно, её уже удалили.",
            HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "Конфликт данных. Обновите список.",
            TaskCanceledException => "Сервер не ответил. Проверьте подключение.",
            HttpRequestException => "Нет связи с сервером. Проверьте подключение.",
            _ => string.IsNullOrWhiteSpace(exception.Message) ? fallback : exception.Message,
        };
    }
}
