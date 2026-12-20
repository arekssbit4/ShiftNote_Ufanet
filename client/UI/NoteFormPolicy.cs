using ShiftNote.Shared;

namespace ShiftNote.UI;

/// <summary>
/// Правила формы заметки для перезвона (P2-2):
/// - pending и missed с сохранённым временем предзаполняются включёнными с тем же временем,
///   чтобы сохранение текста отправляло неизменённое время и сервер сохранял отметку перезвона;
/// - done не предзаполняется: перезвон уже снят/снимается сервером;
/// - legacy-missed без времени явно предупреждает, что при сохранении отметка будет снята.
/// </summary>
public static class NoteFormPolicy
{
    public const string LegacyMissedWarning =
        "Перезвон отмечен как пропущенный, но время перезвона не сохранено. При сохранении заметки отметка о перезвоне будет снята.";

    public static bool ShouldPrefillReminder(NoteDto? note)
    {
        if (note is null || note.RemindAt is null)
            return false;

        return string.Equals(note.CbState, NoteFormat.CbPending, StringComparison.Ordinal) ||
               string.Equals(note.CbState, NoteFormat.CbMissed, StringComparison.Ordinal);
    }

    /// <summary>Legacy-заметка: состояние missed, а времени перезвона нет — отправить прежнее время невозможно.</summary>
    public static bool IsMissedWithoutTime(NoteDto? note) =>
        note is not null &&
        note.RemindAt is null &&
        string.Equals(note.CbState, NoteFormat.CbMissed, StringComparison.Ordinal);

    /// <summary>Начальное значение поля перезвона (локальное время с точностью до секунды, как в input datetime-local).</summary>
    public static DateTime? InitialRemindLocal(NoteDto? note)
    {
        if (!ShouldPrefillReminder(note))
            return null;

        var local = NoteFormat.ToLocal(note!.RemindAt!.Value);
        return new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
    }

    public static DateTimeOffset? BuildRemindAt(bool remindEnabled, DateTime? remindLocal) =>
        remindEnabled && remindLocal is { } local ? NoteFormat.LocalToUtc(local) : null;

    public static NoteWriteRequest BuildWriteRequest(string text, string tag, bool remindEnabled, DateTime? remindLocal) =>
        new(text.Trim(), tag.Trim(), BuildRemindAt(remindEnabled, remindLocal));

    /// <summary>
    /// Выбрана ли опция тега в &lt;select&gt;: сравнение ключей Ordinal, как в NoteFormat.FindTag/EnsureSelectedTag.
    /// Blazor не переустанавливает value у select, когда опции приходят после первой отрисовки (тег показывался
    /// первым в списке, а не сохранённым), поэтому выбранная опция помечается атрибутом selected сама.
    /// </summary>
    public static bool IsTagSelected(string? optionKey, string? selectedKey) =>
        !string.IsNullOrEmpty(optionKey) && string.Equals(optionKey, selectedKey, StringComparison.Ordinal);

    /// <summary>Подсказка «Добавьте текст заметки.» гаснет при вводе, как только поле перестало быть пустым.</summary>
    public static string? ClearTextErrorOnInput(string? currentError, string? text) =>
        string.IsNullOrWhiteSpace(text) ? currentError : null;
}
