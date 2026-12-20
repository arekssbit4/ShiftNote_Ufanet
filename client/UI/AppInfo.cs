using System.Reflection;

namespace ShiftNote.UI;

/// <summary>Версия приложения из метаданных сборки (не из строки в разметке).</summary>
public static class AppInfo
{
    public static string Version => ReadVersion(typeof(AppInfo).Assembly);

    public static string VersionLabel => "Версия " + Version;

    public static string ReadVersion(Assembly assembly)
    {
        var raw = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(raw))
            raw = assembly.GetName().Version?.ToString(3);

        if (string.IsNullOrWhiteSpace(raw))
            return "0.0.0";

        // SDK может дописать «+<revision>» к информационной версии — в интерфейсе показываем только номер.
        var plus = raw.IndexOf('+');
        if (plus >= 0)
            raw = raw[..plus];
        return raw.Trim();
    }
}
