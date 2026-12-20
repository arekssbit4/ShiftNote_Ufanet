using ShiftNote.Api.Data;
using ShiftNote.Shared;

namespace ShiftNote.Api.Domain;

public static class NoteRules
{
    public const int SnoozeMinutes = 5;
    public const int TextMax = 4000;

    public static bool IsOverdue(string cbState, DateTime? remindAt, DateTimeOffset now) =>
        cbState == CallbackStates.Pending && remindAt.HasValue && remindAt.Value < now.UtcDateTime;

    public static bool HasActiveReminder(Note note) =>
        note.CbState == CallbackStates.Pending && note.RemindAt.HasValue;

    // Время перезвона храним и сравниваем с точностью до секунды: UI показывает и присылает время без миллисекунд,
    // а в MySQL DATETIME(6) у старых записей (например, после snooze) могут быть доли секунды.
    public static DateTime TruncateToSeconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);

    private static DateTime NormalizeRemindAt(DateTimeOffset value) =>
        TruncateToSeconds(value.ToUniversalTime().UtcDateTime);

    // ownerTags == null: быстрая проверка до обращения к БД — тег проверяется только на непустоту, членство в тегах владельца откладывается.
    public static Dictionary<string, string[]> ValidateWrite(
        NoteWriteRequest? request,
        Note? existing,
        IReadOnlyCollection<string>? ownerTags,
        DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        var text = Clean(request.Text);
        if (text.Length == 0) errors["text"] = ["Текст заметки обязателен."];
        else if (text.Length > TextMax) errors["text"] = [$"Текст — не длиннее {TextMax} символов."];

        if (Clean(request.Tag).Length == 0)
            errors["tag"] = ["Тег: системный ключ или тег, созданный оператором."];
        else if (ownerTags is not null && NoteTags.Resolve(request.Tag, ownerTags) is null)
            errors["tag"] = ["Тег: системный ключ или тег, созданный оператором."];

        if (request.RemindAt.HasValue)
        {
            var remindAt = NormalizeRemindAt(request.RemindAt.Value);
            if (existing?.Status == NoteStatuses.Done)
            {
                errors["remindAt"] = ["Нельзя задать перезвон решённой заметке."];
            }
            else
            {
                // Неизменённое время уже поставленного перезвона не проверяем по now: иначе нельзя редактировать просроченную заметку.
                // Сравнение с точностью до секунды, чтобы старые записи с миллисекундами не ломали сохранение.
                var unchanged = existing?.RemindAt is { } current && TruncateToSeconds(current) == remindAt;
                if (!unchanged && remindAt <= now.UtcDateTime)
                    errors["remindAt"] = ["Время перезвона должно быть в будущем."];
            }
        }

        return errors;
    }

    public static void ApplyCreate(Note note, NoteWriteRequest request, string resolvedTag, DateTimeOffset now)
    {
        note.Text = Clean(request.Text);
        note.Tag = resolvedTag;
        note.Status = NoteStatuses.Open;
        ApplyRemind(note, request.RemindAt);
        note.CreatedAt = now.UtcDateTime;
        note.UpdatedAt = now.UtcDateTime;
    }

    public static void ApplyWrite(Note note, NoteWriteRequest request, string resolvedTag, DateTimeOffset now)
    {
        note.Text = Clean(request.Text);
        note.Tag = resolvedTag;
        ApplyRemind(note, request.RemindAt);
        note.UpdatedAt = now.UtcDateTime;
    }

    private static void ApplyRemind(Note note, DateTimeOffset? requestRemindAt)
    {
        if (requestRemindAt is null)
        {
            note.RemindAt = null;
            note.CbState = CallbackStates.None;
            return;
        }

        var remindAt = NormalizeRemindAt(requestRemindAt.Value);
        // Неизменённое (с точностью до секунды) время сохраняет текущее состояние перезвона (pending/done/missed),
        // но само значение нормализуется до целых секунд.
        var unchanged = note.RemindAt is { } current && TruncateToSeconds(current) == remindAt;
        note.RemindAt = remindAt;
        if (!unchanged) note.CbState = CallbackStates.Pending;
    }

    public static Dictionary<string, string[]> ValidateStatus(NoteStatusRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        if (!NoteStatuses.All.Contains(NormalizeStatus(request.Status)))
            errors["status"] = ["Статус: open или done."];

        return errors;
    }

    public static string NormalizeStatus(string? status) => Clean(status).ToLowerInvariant();

    public static void ApplyStatus(Note note, string status, DateTimeOffset now)
    {
        note.Status = status;
        if (status == NoteStatuses.Done)
        {
            note.RemindAt = null;
            note.CbState = CallbackStates.None;
        }
        note.UpdatedAt = now.UtcDateTime;
    }

    public static Dictionary<string, string[]> ValidateReminder(Note note, ReminderRequest? request, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        var action = Clean(request.Action).ToLowerInvariant();
        if (!ReminderActions.All.Contains(action))
        {
            errors["action"] = ["Действие: set, snooze, done или missed."];
            return errors;
        }

        if (note.Status == NoteStatuses.Done)
        {
            errors["action"] = ["Заметка решена, перезвон недоступен."];
            return errors;
        }

        if (action == ReminderActions.Set)
        {
            if (request.RemindAt is null) errors["remindAt"] = ["Для действия set нужно время перезвона."];
            else if (NormalizeRemindAt(request.RemindAt.Value) <= now.UtcDateTime)
                errors["remindAt"] = ["Время перезвона должно быть в будущем."];
        }
        else if (!HasActiveReminder(note))
        {
            errors["action"] = ["У заметки нет активного перезвона."];
        }

        return errors;
    }

    public static void ApplyReminder(Note note, ReminderRequest request, DateTimeOffset now)
    {
        switch (Clean(request.Action).ToLowerInvariant())
        {
            case ReminderActions.Set:
                note.RemindAt = NormalizeRemindAt(request.RemindAt!.Value);
                note.CbState = CallbackStates.Pending;
                break;
            case ReminderActions.Snooze:
                // Отсчёт всегда от текущего момента, а не от старого remind_at; миллисекунды отбрасываем.
                note.RemindAt = TruncateToSeconds(now.AddMinutes(SnoozeMinutes).UtcDateTime);
                note.CbState = CallbackStates.Pending;
                break;
            case ReminderActions.Done:
                note.CbState = CallbackStates.Done;
                break;
            case ReminderActions.Missed:
                note.CbState = CallbackStates.Missed;
                break;
        }

        note.UpdatedAt = now.UtcDateTime;
    }

    private static string Clean(string? value) => value?.Trim() ?? "";
}
