namespace ShiftNote.Client;

/// <summary>
/// Решает, можно ли напоминанию поднимать главное окно.
/// Скрытое в трей или свёрнутое окно трогать нельзя: оператор может работать в другой программе,
/// уведомление должно оставаться «вне приложения» (только звук и тост), а окно поднимается
/// только по явному действию пользователя — клику по тосту или двойному клику по трею.
/// </summary>
internal static class ReminderWindowPolicy
{
    public static bool ShouldRaise(bool visible, bool minimized) => visible && !minimized;
}
