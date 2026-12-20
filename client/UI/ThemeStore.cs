using System.Reflection;

namespace ShiftNote.UI;

/// <summary>
/// Переносит тему из settings.json в UI: Host-хранилище (AppSettingsStore) держит поле theme
/// отдельным свойством Theme; у прочих реализаций IAppSettingsStore темы нет → system.
/// </summary>
public static class ThemeStore
{
    public static string ReadSaved(IAppSettingsStore? store)
    {
        if (store is null) return ThemePreference.System;

        try
        {
            var property = store.GetType().GetProperty("Theme", BindingFlags.Public | BindingFlags.Instance);
            if (property is null || property.GetIndexParameters().Length != 0)
                return ThemePreference.System;

            var value = property.GetValue(store);
            return value is null ? ThemePreference.System : ThemePreference.Normalize(value.ToString());
        }
        catch (Exception)
        {
            return ThemePreference.System;
        }
    }
}
