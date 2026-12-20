using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class ThemeBootScriptTests
{
    [Theory]
    [InlineData(AppThemePreference.Light, "light")]
    [InlineData(AppThemePreference.Dark, "dark")]
    [InlineData(AppThemePreference.System, "system")]
    public void Build_SetsOnlyWhitelistedThemeTokenAndColorScheme(AppThemePreference preference, string expectedToken)
    {
        var script = ThemeBootScript.Build(preference);

        Assert.Contains("var p='" + expectedToken + "';", script);
        Assert.Contains("root.setAttribute('data-theme',p)", script);
        Assert.Contains("p==='light'?'light':(p==='dark'?'dark':'light dark')", script);
        Assert.Contains("'light dark'", script);
        // Скрипт не ломает страницу и не зависит от пользовательских строк:
        // только одиночные кавычки, без navigator/postMessage/HTML-инъекций.
        Assert.DoesNotContain("\"", script);
        Assert.DoesNotContain("<", script);
        Assert.DoesNotContain("navigator", script);
        Assert.DoesNotContain("postMessage", script);
        Assert.DoesNotContain("chrome.webview", script);
    }

    [Fact]
    public void Build_System_FallsBackToPrefersColorSchemeThroughCssAndLightDark()
    {
        var script = ThemeBootScript.Build(AppThemePreference.System);

        // data-theme='system' включает CSS @media (prefers-color-scheme: dark),
        // а color-scheme 'light dark' до загрузки CSS следует системной теме WebView2/Windows
        Assert.Contains("var p='system';", script);
        Assert.Contains("'light dark'", script);
        Assert.Contains("MutationObserver", script);
        Assert.Contains("DOMContentLoaded", script);
    }

    [Fact]
    public void Build_UnknownEnumValue_DoesNotLeakNumberIntoScript()
    {
        var script = ThemeBootScript.Build((AppThemePreference)999);

        Assert.DoesNotContain("999", script);
        Assert.Contains("var p='system';", script);
        Assert.Contains("'light dark'", script);
    }

    [Theory]
    [InlineData(0, "light")]
    [InlineData(1, "dark")]
    [InlineData(2, "system")]
    [InlineData(999, "system")]
    [InlineData(-1, "system")]
    public void ResolveToken_WhitelistsKnownValuesAndFallsBackToSystem(int raw, string expected)
    {
        var preference = (AppThemePreference)raw;

        Assert.Equal(expected, ThemeBootScript.ResolveToken(preference));
        Assert.Equal(expected, AppThemePreferenceParser.ToToken(preference));
    }

    [Theory]
    [InlineData("https://0.0.0.0/", "https://0.0.0.0/", true)]
    [InlineData("https://0.0.0.0", "https://0.0.0.0/", true)]
    [InlineData("https://0.0.0.0/index.html", "https://0.0.0.0/index.html", true)]
    [InlineData("https://0.0.0.0/?theme=dark", "https://0.0.0.0/?theme=dark", true)]
    [InlineData("HTTPS://0.0.0.0/", "https://0.0.0.0/", true)]
    [InlineData("https://0.0.0.0/#anchor", "https://0.0.0.0/", true)]
    [InlineData("https://0.0.0.0/other", "https://0.0.0.0/", false)]
    [InlineData("https://0.0.0.0/?a=1", "https://0.0.0.0/?a=2", false)]
    [InlineData("https://evil.example/", "https://0.0.0.0/", false)]
    [InlineData("http://0.0.0.0/", "https://0.0.0.0/", false)]
    [InlineData("https://0.0.0.0:8443/", "https://0.0.0.0/", false)]
    [InlineData("about:blank", "about:blank", false)]
    [InlineData("file:///C:/app/wwwroot/index.html", "file:///C:/app/wwwroot/index.html", false)]
    [InlineData("", "https://0.0.0.0/", false)]
    [InlineData(null, "https://0.0.0.0/", false)]
    [InlineData("https://0.0.0.0/", null, false)]
    [InlineData("not a uri", "https://0.0.0.0/", false)]
    public void IsTrustedSource_AcceptsOnlyCurrentAppDocument(string? source, string? documentSource, bool expected)
    {
        Assert.Equal(expected, HostWebMessage.IsTrustedSource(source, documentSource));
    }

    [Fact]
    public void Parse_MessageAtSizeLimit_IsParsed()
    {
        const string core = "{\"type\":\"theme\",\"theme\":\"dark\"}";
        var atLimit = core + new string(' ', HostWebMessage.MaxJsonLength - core.Length);

        var message = HostWebMessage.Parse(atLimit);

        Assert.Equal(HostWebMessage.MaxJsonLength, atLimit.Length);
        Assert.True(message.HasThemePreference);
        Assert.Equal(AppThemePreference.Dark, message.ThemePreference);
    }

    [Fact]
    public void Parse_OneCharOverSizeLimit_IsIgnored()
    {
        const string core = "{\"type\":\"theme\",\"theme\":\"dark\"}";
        var overLimit = core + new string(' ', HostWebMessage.MaxJsonLength - core.Length + 1);

        Assert.Equal(HostWebMessage.None, HostWebMessage.Parse(overLimit));
    }

    [Fact]
    public void Parse_HugeValidMessage_IsIgnoredBeforeJsonParsing()
    {
        var huge = "{\"type\":\"theme\",\"theme\":\"dark\",\"pad\":\"" + new string('a', HostWebMessage.MaxJsonLength) + "\"}";

        Assert.True(huge.Length > HostWebMessage.MaxJsonLength);
        Assert.Equal(HostWebMessage.None, HostWebMessage.Parse(huge));
    }
}
