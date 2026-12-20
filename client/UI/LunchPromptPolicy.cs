using ShiftNote.Shared;

namespace ShiftNote.UI;

/// <summary>
/// Волна v0.5 «Обед при старте»: чистая политика окна «Когда у вас обед?».
/// Обед считается незаданным, если оба поля расписания пустые (lunchStart = null/lunchEnd = null —
/// так приходит ответ /api/me/schedule у нового пользователя) или корректного окна обеда нет.
/// Решение о показе принимается один раз за сессию входа пользователя (см. MainScreen.TryOpenLunchPrompt).
/// </summary>
public static class LunchPromptPolicy
{
    public const string DefaultStart = "14:00";
    public const string DefaultEnd = "15:00";
    public const string Title = "Когда у вас обед?";
    public const string EmptyError = "Укажите время обеда или нажмите «Позже».";

    /// <summary>Обед не задан: оба поля расписания пустые (или расписания нет вовсе).</summary>
    public static bool IsLunchMissing(ScheduleDto? schedule) =>
        schedule is null ||
        (string.IsNullOrWhiteSpace(schedule.LunchStart) && string.IsNullOrWhiteSpace(schedule.LunchEnd));

    /// <summary>
    /// Нужно ли для текущего пользователя в этой сессии входа принять решение об окне:
    /// решение ещё не принималось (decidedForUserId != currentUserId). Сбрасывается в MainScreen.ClearUiState
    /// при выходе/смене пользователя; при новом запуске приложения MainScreen создаётся заново.
    /// </summary>
    public static bool NeedsDecision(int? decidedForUserId, int? currentUserId) =>
        currentUserId is { } current && decidedForUserId != current;

    /// <summary>
    /// Показывать ли окно после успешной загрузки расписания: обед не задан
    /// (LunchWindow == null и оба поля расписания пустые).
    /// </summary>
    public static bool ShouldShow(ScheduleDto? schedule, LunchWindow? lunch) =>
        lunch is null && IsLunchMissing(schedule);

    /// <summary>
    /// Проверка полей окна: та же валидация, что в настройках (LunchSchedule.Validate), но пустые оба поля
    /// здесь не «выключить обед», а подсказка нажать «Позже»: окно спрашивает обед, а не способ его отключить.
    /// </summary>
    public static LunchValidation Validate(string? startText, string? endText)
    {
        var validation = LunchSchedule.Validate(startText, endText);
        if (validation.IsValid && !validation.IsEnabled)
            return new LunchValidation(null, null, EmptyError, null);
        return validation;
    }
}
