namespace ShiftNote.UI;

/// <summary>
/// Пользовательский выбор темы оформления (поле theme в локальных настройках settings.json).
/// Значения совпадают с data-theme на &lt;html&gt;: system — следовать теме Windows (по умолчанию).
/// </summary>
public static class ThemePreference
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };

    public static string ToAttributeValue(string? value) => Normalize(value);

    public static string Label(string? value) => Normalize(value) switch
    {
        Light => "Светлая",
        Dark => "Тёмная",
        _ => "Как в системе",
    };
}
