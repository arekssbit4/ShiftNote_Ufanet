using System.Drawing;

namespace ShiftNote.Client;

/// <summary>
/// Выбор темы окна из локальных настроек (поле theme в settings.json).
/// Токены light / dark / system совпадают с ThemePreference в UI; отсутствие или неизвестное значение → system
/// (как в UI-политике: следовать теме Windows).
/// </summary>
public enum AppThemePreference
{
    Light = 0,
    Dark = 1,
    System = 2
}

public enum EffectiveTheme
{
    Light = 0,
    Dark = 1
}

internal static class AppThemePreferenceParser
{
    public const string LightToken = "light";
    public const string DarkToken = "dark";
    public const string SystemToken = "system";

    public const AppThemePreference Default = AppThemePreference.System;

    public static bool TryParse(string? value, out AppThemePreference preference)
    {
        preference = Default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var token = value.Trim();
        if (string.Equals(token, LightToken, StringComparison.OrdinalIgnoreCase))
        {
            preference = AppThemePreference.Light;
            return true;
        }

        if (string.Equals(token, DarkToken, StringComparison.OrdinalIgnoreCase))
        {
            preference = AppThemePreference.Dark;
            return true;
        }

        if (string.Equals(token, SystemToken, StringComparison.OrdinalIgnoreCase))
        {
            preference = AppThemePreference.System;
            return true;
        }

        return false;
    }

    public static bool TryParseNumber(int value, out AppThemePreference preference)
    {
        preference = (AppThemePreference)value;
        return value is >= (int)AppThemePreference.Light and <= (int)AppThemePreference.System;
    }

    // Неизвестное значение enum → system (как отсутствие/мусор в settings.json); выбор темы окна
    // для неизвестного enum задаёт WindowThemeResolver (light) — поведение окна не меняется.
    public static string ToToken(AppThemePreference preference) => preference switch
    {
        AppThemePreference.Light => LightToken,
        AppThemePreference.Dark => DarkToken,
        AppThemePreference.System => SystemToken,
        _ => SystemToken
    };
}

internal static class WindowThemeResolver
{
    public static EffectiveTheme Resolve(AppThemePreference preference, bool systemUsesDark) => preference switch
    {
        AppThemePreference.Dark => EffectiveTheme.Dark,
        AppThemePreference.System => systemUsesDark ? EffectiveTheme.Dark : EffectiveTheme.Light,
        _ => EffectiveTheme.Light
    };
}

/// <summary>
/// Цвета шапки/границы/фона WebView2 по теме из CONCEPT §7 (шаг A).
/// Rgb хранится как 0xRRGGBB; для DWM переводится в COLORREF (0x00BBGGRR).
/// </summary>
internal readonly record struct WindowThemePalette(
    EffectiveTheme Theme,
    int CaptionRgb,
    int TextRgb,
    int BorderRgb,
    int BackgroundRgb)
{
    public static readonly WindowThemePalette Light = new(
        EffectiveTheme.Light,
        CaptionRgb: 0xFFFFFF,
        TextRgb: 0x3A4252,
        BorderRgb: 0xE3E6ED,
        BackgroundRgb: 0xF3F4F8);

    public static readonly WindowThemePalette Dark = new(
        EffectiveTheme.Dark,
        CaptionRgb: 0x0E1117,
        TextRgb: 0xF2F4F8,
        BorderRgb: 0x232937,
        BackgroundRgb: 0x0B0D12);

    public bool IsDark => Theme == EffectiveTheme.Dark;

    public int CaptionColorRef => DwmColor.ToColorRef(CaptionRgb);
    public int TextColorRef => DwmColor.ToColorRef(TextRgb);
    public int BorderColorRef => DwmColor.ToColorRef(BorderRgb);

    public static WindowThemePalette For(EffectiveTheme theme)
        => theme == EffectiveTheme.Dark ? Dark : Light;

    public static Color ToColor(int rgb)
        => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
}

internal static class DwmColor
{
    // COLORREF: 0x00BBGGRR (R в младшем байте)
    public static int ToColorRef(int rgb)
        => ((rgb >> 16) & 0xFF) | (rgb & 0xFF00) | ((rgb & 0xFF) << 16);
}
