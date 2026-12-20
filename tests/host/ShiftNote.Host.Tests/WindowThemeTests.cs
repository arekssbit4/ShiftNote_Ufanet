using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class WindowThemeTests
{
    private const int Caption = DwmWindowAttributes.CaptionColor;
    private const int Text = DwmWindowAttributes.TextColor;
    private const int Border = DwmWindowAttributes.BorderColor;
    private const int Corner = DwmWindowAttributes.WindowCornerPreference;
    private const int DarkMode = DwmWindowAttributes.UseImmersiveDarkMode;
    private const int DarkModeLegacy = DwmWindowAttributes.UseImmersiveDarkModeLegacy;

    [Theory]
    [InlineData("light", AppThemePreference.Light)]
    [InlineData("dark", AppThemePreference.Dark)]
    [InlineData("system", AppThemePreference.System)]
    [InlineData(" DARK ", AppThemePreference.Dark)]
    [InlineData("System", AppThemePreference.System)]
    public void ParseThemeToken_RecognizesKnownValues(string raw, AppThemePreference expected)
    {
        Assert.True(AppThemePreferenceParser.TryParse(raw, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("auto")]
    [InlineData("тёмная")]
    public void ParseThemeToken_UnknownValue_IsFalse(string? raw)
    {
        Assert.False(AppThemePreferenceParser.TryParse(raw, out _));
    }

    [Theory]
    [InlineData(AppThemePreference.Light, false, EffectiveTheme.Light)]
    [InlineData(AppThemePreference.Light, true, EffectiveTheme.Light)]
    [InlineData(AppThemePreference.Dark, false, EffectiveTheme.Dark)]
    [InlineData(AppThemePreference.Dark, true, EffectiveTheme.Dark)]
    [InlineData(AppThemePreference.System, false, EffectiveTheme.Light)]
    [InlineData(AppThemePreference.System, true, EffectiveTheme.Dark)]
    public void ResolveTheme_FollowsPreferenceAndSystem(AppThemePreference preference, bool systemDark, EffectiveTheme expected)
    {
        Assert.Equal(expected, WindowThemeResolver.Resolve(preference, systemDark));
    }

    [Fact]
    public void Palette_LightAndDark_UseConceptColors()
    {
        var light = WindowThemePalette.For(EffectiveTheme.Light);
        var dark = WindowThemePalette.For(EffectiveTheme.Dark);

        Assert.False(light.IsDark);
        Assert.Equal(0x00FFFFFF, light.CaptionColorRef);
        Assert.Equal(0x0052423A, light.TextColorRef);  // #3A4252 -> COLORREF 0x00BBGGRR
        Assert.Equal(0x00EDE6E3, light.BorderColorRef); // #E3E6ED
        Assert.Equal(0xF3F4F8, light.BackgroundRgb);

        Assert.True(dark.IsDark);
        Assert.Equal(0x0017110E, dark.CaptionColorRef); // #0E1117
        Assert.Equal(0x00F8F4F2, dark.TextColorRef);    // #F2F4F8
        Assert.Equal(0x00372923, dark.BorderColorRef);  // #232937
        Assert.Equal(0x0B0D12, dark.BackgroundRgb);
    }

    [Fact]
    public void Styler_DarkTheme_SetsDarkModeAndAllWin11Attributes()
    {
        var api = new FakeDwmApi();
        var styler = new DwmThemeStyler(api);
        var hwnd = new IntPtr(42);

        var result = styler.Apply(hwnd, EffectiveTheme.Dark);

        Assert.False(result.Skipped);
        Assert.True(result.DarkModeApplied);
        Assert.False(result.UsedLegacyDarkModeAttribute);
        Assert.True(result.CornerApplied);
        Assert.True(result.CaptionColorApplied);
        Assert.True(result.TextColorApplied);
        Assert.True(result.BorderColorApplied);
        Assert.Equal(
            new (int Attribute, int Value)[]
            {
                (DarkMode, 1),
                (Corner, DwmWindowAttributes.CornerRound),
                (Border, 0x00372923),
                (Caption, 0x0017110E),
                (Text, 0x00F8F4F2)
            },
            api.Calls);
    }

    [Fact]
    public void Styler_LightTheme_SetsLightColorsAndDarkModeZero()
    {
        var api = new FakeDwmApi();
        var styler = new DwmThemeStyler(api);

        styler.Apply(new IntPtr(7), EffectiveTheme.Light);

        Assert.Equal(
            new (int Attribute, int Value)[]
            {
                (DarkMode, 0),
                (Corner, 2),
                (Border, 0x00EDE6E3),
                (Caption, 0x00FFFFFF),
                (Text, 0x0052423A)
            },
            api.Calls);
    }

    [Fact]
    public void Styler_WhenDarkModeAttr20Rejected_FallsBackToLegacy19()
    {
        var api = new FakeDwmApi();
        api.FailingAttributes.Add(DarkMode);
        var styler = new DwmThemeStyler(api);

        var result = styler.Apply(new IntPtr(1), EffectiveTheme.Dark);

        Assert.True(result.DarkModeApplied);
        Assert.True(result.UsedLegacyDarkModeAttribute);
        Assert.Contains((DarkMode, 1), api.Calls);
        Assert.Contains((DarkModeLegacy, 1), api.Calls);
    }

    [Fact]
    public void Styler_WhenAllAttributesRejected_DoesNotThrowAndReturnsFailedResult()
    {
        var api = new FakeDwmApi();
        api.FailAll = true;
        var styler = new DwmThemeStyler(api);

        var result = styler.Apply(new IntPtr(3), EffectiveTheme.Dark);

        Assert.False(result.Skipped);
        Assert.False(result.DarkModeApplied);
        Assert.False(result.AnyApplied);
        Assert.Equal(6, api.Calls.ToArray().Length); // 20, 19, 33, 34, 35, 36
    }

    [Fact]
    public void Styler_WhenApiThrows_DoesNotThrowAndCachesResult()
    {
        var api = new FakeDwmApi { ThrowOnCall = new DllNotFoundException("dwmapi.dll") };
        var styler = new DwmThemeStyler(api);
        var hwnd = new IntPtr(5);

        var first = styler.Apply(hwnd, EffectiveTheme.Dark);
        var second = styler.Apply(hwnd, EffectiveTheme.Dark);

        Assert.False(first.AnyApplied);
        Assert.True(second.Skipped);
        Assert.Single(api.Calls);
    }

    [Fact]
    public void Styler_CachesSameHwndAndTheme_AndReappliesOnForceThemeChangeOrNewHwnd()
    {
        var api = new FakeDwmApi();
        var styler = new DwmThemeStyler(api);
        var hwnd1 = new IntPtr(10);
        var hwnd2 = new IntPtr(20);

        styler.Apply(hwnd1, EffectiveTheme.Dark);
        var afterFirst = api.Calls.Count;

        var cached = styler.Apply(hwnd1, EffectiveTheme.Dark);
        Assert.True(cached.Skipped);
        Assert.Equal(afterFirst, api.Calls.ToArray().Length);

        var forced = styler.Apply(hwnd1, EffectiveTheme.Dark, force: true);
        Assert.False(forced.Skipped);
        Assert.Equal(afterFirst * 2, api.Calls.ToArray().Length);

        var otherTheme = styler.Apply(hwnd1, EffectiveTheme.Light);
        Assert.False(otherTheme.Skipped);
        Assert.Equal(afterFirst * 3, api.Calls.ToArray().Length);

        var otherHwnd = styler.Apply(hwnd2, EffectiveTheme.Light);
        Assert.False(otherHwnd.Skipped);
        Assert.Equal(afterFirst * 4, api.Calls.ToArray().Length);

        styler.Reset();
        var afterReset = styler.Apply(hwnd2, EffectiveTheme.Light);
        Assert.False(afterReset.Skipped);
        Assert.Equal(afterFirst * 5, api.Calls.ToArray().Length);
    }

    [Fact]
    public void Styler_ZeroHwnd_IsSkippedWithoutApiCalls()
    {
        var api = new FakeDwmApi();
        var styler = new DwmThemeStyler(api);

        var result = styler.Apply(IntPtr.Zero, EffectiveTheme.Dark);

        Assert.True(result.Skipped);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public void Styler_PartialSupport_CachesFailuresOfUnsupportedAttributes()
    {
        // Windows 10: тёмная шапка (20) работает, атрибуты 33–36 не поддерживаются
        var api = new FakeDwmApi();
        api.FailingAttributes.UnionWith(new[] { Corner, Border, Caption, Text });
        var styler = new DwmThemeStyler(api);
        var hwnd = new IntPtr(9);

        var result = styler.Apply(hwnd, EffectiveTheme.Dark);
        var callsAfterFirst = api.Calls.Count;
        var repeat = styler.Apply(hwnd, EffectiveTheme.Dark);

        Assert.True(result.DarkModeApplied);
        Assert.False(result.CornerApplied);
        Assert.False(result.CaptionColorApplied);
        Assert.True(repeat.Skipped);
        Assert.Equal(callsAfterFirst, api.Calls.ToArray().Length);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(null, false)]
    [InlineData("0", false)]
    public void SystemThemeValue_MapsAppsUseLightTheme(object? registryValue, bool expectedDark)
    {
        Assert.Equal(expectedDark, SystemThemeValue.IsDark(registryValue));
    }

    [Fact]
    public void NativeDwmApi_ZeroHwnd_ReturnsFalseWithoutCall()
    {
        var api = new NativeDwmApi();

        Assert.False(api.TrySetAttribute(IntPtr.Zero, DarkMode, 1));
    }

    [Theory]
    [InlineData("{\"type\":\"window\",\"action\":\"minimize\"}", HostWindowAction.Minimize)]
    [InlineData("{\"type\":\"window\",\"action\":\"maximize\"}", HostWindowAction.Maximize)]
    [InlineData("{\"type\":\"window\",\"action\":\"close\"}", HostWindowAction.Close)]
    [InlineData("{\"type\":\"WINDOW\",\"action\":\"Maximize\"}", HostWindowAction.Maximize)]
    public void WebMessage_WindowActions_Parsed(string json, HostWindowAction expected)
    {
        var message = HostWebMessage.Parse(json);

        Assert.Equal(expected, message.WindowAction);
        Assert.False(message.HasThemePreference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"type\":\"window\",\"action\":\"drag\"}")]
    [InlineData("{\"type\":\"other\",\"action\":\"close\"}")]
    public void WebMessage_InvalidOrUnknown_ReturnsNone(string? json)
    {
        var message = HostWebMessage.Parse(json);

        Assert.Equal(HostWebMessage.None, message);
    }

    [Theory]
    [InlineData("{\"type\":\"theme\",\"theme\":\"dark\"}", AppThemePreference.Dark)]
    [InlineData("{\"type\":\"theme\",\"theme\":\"system\"}", AppThemePreference.System)]
    [InlineData("{\"type\":\"theme\",\"theme\":\"light\"}", AppThemePreference.Light)]
    public void WebMessage_ThemeSignal_Parsed(string json, AppThemePreference expected)
    {
        var message = HostWebMessage.Parse(json);

        Assert.True(message.HasThemePreference);
        Assert.Equal(expected, message.ThemePreference);
        Assert.Equal(HostWindowAction.None, message.WindowAction);
    }

    [Theory]
    [InlineData("{\"type\":\"theme\",\"theme\":\"purple\"}")]
    [InlineData("{\"type\":\"theme\"}")]
    [InlineData("{\"type\":\"theme\",\"theme\":5}")]
    public void WebMessage_InvalidThemeSignal_IsIgnored(string json)
    {
        var message = HostWebMessage.Parse(json);

        Assert.False(message.HasThemePreference);
    }

    [Fact]
    public void WebMessage_WindowStateFormat_ContainsMaximizedFlag()
    {
        Assert.Equal("{\"type\":\"windowState\",\"maximized\":true}", HostWebMessage.FormatWindowState(true));
        Assert.Equal("{\"type\":\"windowState\",\"maximized\":false}", HostWebMessage.FormatWindowState(false));
    }

    private sealed class FakeDwmApi : IDwmApi
    {
        public bool IsAvailable => !FailAll;
        public bool FailAll { get; set; }
        public Exception? ThrowOnCall { get; set; }
        public HashSet<int> FailingAttributes { get; } = new();
        public List<(int Attribute, int Value)> Calls { get; } = new();

        public bool TrySetAttribute(IntPtr hwnd, int attribute, int value)
        {
            Calls.Add((attribute, value));

            if (ThrowOnCall is not null)
                throw ThrowOnCall;

            return !FailAll && !FailingAttributes.Contains(attribute);
        }
    }
}
