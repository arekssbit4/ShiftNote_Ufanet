using Microsoft.Win32;

namespace ShiftNote.Client;

internal interface ISystemThemeProbe
{
    bool IsDark();
}

internal sealed class RegistrySystemThemeProbe : ISystemThemeProbe
{
    internal const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    internal const string AppsUseLightThemeValueName = "AppsUseLightTheme";

    public bool IsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            return SystemThemeValue.IsDark(key?.GetValue(AppsUseLightThemeValueName));
        }
        catch
        {
            // нет доступа к реестру/не Windows: считаем светлую тему темой по умолчанию
            return false;
        }
    }
}

internal static class SystemThemeValue
{
    // AppsUseLightTheme: 0 — тёмные приложения Windows, 1 — светлые; отсутствие значения → светлая
    public static bool IsDark(object? appsUseLightTheme)
        => appsUseLightTheme is int value && value == 0;
}
