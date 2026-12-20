using System.Runtime.InteropServices;

namespace ShiftNote.Client;

internal interface IDwmApi
{
    bool IsAvailable { get; }
    bool TrySetAttribute(IntPtr hwnd, int attribute, int value);
}

/// <summary>
/// Безопасная обёртка над dwmapi!DwmSetWindowAttribute: результат каждого вызова проверяется (S_OK == 0),
/// отсутствие DLL/точки входа или отказ атрибута на старой ОС не роняют приложение — вызывающий код
/// просто продолжает работать с нативной шапкой (graceful fallback).
/// </summary>
internal sealed class NativeDwmApi : IDwmApi
{
    private bool _unavailable;

    public bool IsAvailable => !_unavailable;

    public bool TrySetAttribute(IntPtr hwnd, int attribute, int value)
    {
        if (_unavailable || hwnd == IntPtr.Zero)
            return false;

        try
        {
            return DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _unavailable = true;
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
}

internal static class DwmWindowAttributes
{
    public const int UseImmersiveDarkMode = 20;
    public const int UseImmersiveDarkModeLegacy = 19;
    public const int WindowCornerPreference = 33;
    public const int BorderColor = 34;
    public const int CaptionColor = 35;
    public const int TextColor = 36;

    public const int CornerRound = 2; // DWMWCP_ROUND
}

internal sealed class DwmThemeApplyResult
{
    public bool Skipped { get; init; }
    public bool DarkModeApplied { get; init; }
    public bool UsedLegacyDarkModeAttribute { get; init; }
    public bool CornerApplied { get; init; }
    public bool BorderColorApplied { get; init; }
    public bool CaptionColorApplied { get; init; }
    public bool TextColorApplied { get; init; }

    public bool AnyApplied => DarkModeApplied || CornerApplied || BorderColorApplied || CaptionColorApplied || TextColorApplied;
}

/// <summary>
/// Применяет набор DWM-атрибутов окна под выбранную тему с кэшем последнего применения:
/// повторный вызов с тем же hwnd/темой не дёргает API, смена темы или hwnd (пересоздание хэндла)
/// переприменяет атрибуты. Атрибуты шапки (33–36) на Windows 10 не поддерживаются и молча
/// игнорируются по результату вызова; тёмная шапка пробует 20, затем legacy 19 (Win10 1809).
/// </summary>
internal sealed class DwmThemeStyler
{
    private readonly IDwmApi _api;
    private readonly object _gate = new();
    private IntPtr _appliedHwnd;
    private EffectiveTheme? _appliedTheme;

    public DwmThemeStyler(IDwmApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public DwmThemeApplyResult Apply(IntPtr hwnd, EffectiveTheme theme, bool force = false)
    {
        if (hwnd == IntPtr.Zero)
            return new DwmThemeApplyResult { Skipped = true };

        lock (_gate)
        {
            if (!force && hwnd == _appliedHwnd && _appliedTheme == theme)
                return new DwmThemeApplyResult { Skipped = true };

            DwmThemeApplyResult result;
            try
            {
                result = ApplyCore(hwnd, theme);
            }
            catch (Exception)
            {
                // сбой DWM API не должен влиять на работу окна; кэшируем, чтобы не повторять исключение
                result = new DwmThemeApplyResult();
            }

            _appliedHwnd = hwnd;
            _appliedTheme = theme;
            return result;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _appliedHwnd = IntPtr.Zero;
            _appliedTheme = null;
        }
    }

    private DwmThemeApplyResult ApplyCore(IntPtr hwnd, EffectiveTheme theme)
    {
        var palette = WindowThemePalette.For(theme);
        var darkValue = theme == EffectiveTheme.Dark ? 1 : 0;

        var darkApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.UseImmersiveDarkMode, darkValue);
        var legacy = false;
        if (!darkApplied)
        {
            darkApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.UseImmersiveDarkModeLegacy, darkValue);
            legacy = darkApplied;
        }

        var cornerApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.WindowCornerPreference, DwmWindowAttributes.CornerRound);
        var borderApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.BorderColor, palette.BorderColorRef);
        var captionApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.CaptionColor, palette.CaptionColorRef);
        var textApplied = _api.TrySetAttribute(hwnd, DwmWindowAttributes.TextColor, palette.TextColorRef);

        return new DwmThemeApplyResult
        {
            DarkModeApplied = darkApplied,
            UsedLegacyDarkModeAttribute = legacy,
            CornerApplied = cornerApplied,
            BorderColorApplied = borderApplied,
            CaptionColorApplied = captionApplied,
            TextColorApplied = textApplied
        };
    }
}
