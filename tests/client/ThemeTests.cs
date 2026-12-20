using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Тема оформления v1 (CONCEPT.md §9, вариант «б»): выбор «Светлая / Тёмная / Как в системе»
/// хранится в локальном поле theme (settings.json) через существующий AppSettingsStore Host,
/// применяется без перезапуска через data-theme на html и postMessage {type:'theme'} в Host.
/// Реальный профиль и реестр не затрагиваются: временный settings.json + авто-запуск=null.
/// </summary>
public sealed class ThemeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ShiftNote.Tests", Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // временная папка в TEMP — не роняем тест из-за очистки
        }
    }

    [Theory]
    [InlineData(null, "system")]
    [InlineData("", "system")]
    [InlineData("   ", "system")]
    [InlineData("system", "system")]
    [InlineData("LIGHT", "light")]
    [InlineData(" Dark ", "dark")]
    [InlineData("dark", "dark")]
    [InlineData("neon", "system")]
    public void ThemePreference_normalizes_saved_values_and_falls_back_to_system(string? input, string expected)
    {
        Assert.Equal(expected, ThemePreference.Normalize(input));
        Assert.Equal(expected, ThemePreference.ToAttributeValue(input));
    }

    [Theory]
    [InlineData("light", "Светлая")]
    [InlineData("dark", "Тёмная")]
    [InlineData("system", "Как в системе")]
    [InlineData("unknown", "Как в системе")]
    [InlineData(null, "Как в системе")]
    public void ThemePreference_labels_match_settings_switch(string? input, string expected)
    {
        Assert.Equal(expected, ThemePreference.Label(input));
    }

    [Fact]
    public async Task ThemeApplier_is_noop_without_js_runtime()
    {
        Assert.True(await ThemeApplier.ApplyAsync(null, "dark"));
    }

    [Fact]
    public async Task ThemeApplier_sets_data_theme_and_posts_message_to_host()
    {
        var js = new FakeJsRuntime();

        Assert.True(await ThemeApplier.ApplyAsync(js, "Dark"));

        var (identifier, script) = Assert.Single(js.Calls);
        Assert.Equal("eval", identifier);
        Assert.Contains("document.documentElement.setAttribute('data-theme','dark')", script);
        Assert.Contains("document.documentElement.style.colorScheme='dark'", script);
        Assert.Contains("postMessage({type:'theme',theme:'dark'})", script);
    }

    [Theory]
    [InlineData("light", "light")]
    [InlineData("Dark", "dark")]
    [InlineData("system", "light dark")]
    [InlineData(null, "light dark")]
    public async Task ThemeApplier_sets_inline_color_scheme_for_theme(string? preference, string expected)
    {
        var js = new FakeJsRuntime();

        Assert.True(await ThemeApplier.ApplyAsync(js, preference));

        var (_, script) = Assert.Single(js.Calls);
        Assert.Contains("document.documentElement.style.colorScheme='" + expected + "'", script);
    }

    [Fact]
    public async Task ThemeApplier_normalizes_invalid_preference_to_system()
    {
        var js = new FakeJsRuntime();

        Assert.True(await ThemeApplier.ApplyAsync(js, "не-тема"));

        var (_, script) = Assert.Single(js.Calls);
        Assert.Contains("setAttribute('data-theme','system')", script);
        Assert.Contains("postMessage({type:'theme',theme:'system'})", script);
    }

    [Fact]
    public async Task ThemeApplier_swallows_disconnected_js_errors()
    {
        var errors = new Exception[]
        {
            new InvalidOperationException("JS runtime disposed"),
            new OperationCanceledException("cancelled"),
            new JSDisconnectedException("disconnected"),
            new JSException("js error"),
        };
        foreach (var error in errors)
        {
            var js = new FakeJsRuntime { ThrowOnInvoke = error };
            Assert.False(await ThemeApplier.ApplyAsync(js, "light")); // не должно бросать, тема не применена
        }
    }

    [Theory]
    [InlineData("{\"theme\":\"dark\"}", "dark")]
    [InlineData("{\"theme\":\"light\"}", "light")]
    [InlineData("{\"theme\":\"system\"}", "system")]
    [InlineData("{\"theme\":\"broken-value\"}", "system")]
    [InlineData("{}", "system")]
    public async Task ThemeStore_reads_saved_theme_from_host_settings_file(string json, string expected)
    {
        WriteSettings(json);
        var store = CreateStore();
        await store.GetAsync();

        Assert.Equal(expected, ThemeStore.ReadSaved(store));
    }

    [Fact]
    public async Task ThemeStore_defaults_to_system_when_file_is_missing()
    {
        var store = CreateStore();
        await store.GetAsync();

        Assert.Equal(ThemePreference.System, ThemeStore.ReadSaved(store));
        Assert.Equal(ThemePreference.System, ThemeStore.ReadSaved(null));
    }

    [Fact]
    public async Task ThemeStore_reads_theme_from_public_Theme_property_of_store()
    {
        var store = new FakeAppSettingsStore { Theme = " Dark " };

        Assert.Equal(ThemePreference.Dark, ThemeStore.ReadSaved(store));

        store.Theme = "light";
        Assert.Equal(ThemePreference.Light, ThemeStore.ReadSaved(store));

        store.Theme = "invalid";
        Assert.Equal(ThemePreference.System, ThemeStore.ReadSaved(store));
    }

    [Fact]
    public async Task Saving_local_settings_does_not_erase_saved_theme_in_host_file()
    {
        WriteSettings("{\"theme\":\"dark\",\"soundEnabled\":true}");
        var store = CreateStore();
        await store.GetAsync();
        Assert.Equal(ThemePreference.Dark, ThemeStore.ReadSaved(store));

        await store.SaveAsync(new AppSettings(true, true, false, true, 10));

        var reloaded = CreateStore();
        await reloaded.GetAsync();
        Assert.Equal(ThemePreference.Dark, ThemeStore.ReadSaved(reloaded));
    }

    [Fact]
    public async Task SettingsDialog_loads_saved_theme_and_applies_selected_theme_on_save_without_restart()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore { Theme = ThemePreference.Dark };
        var js = new FakeJsRuntime();
        using var dialog = CreateDialog(store, api, js);

        await Call(dialog, "LoadAsync");
        Assert.Equal(ThemePreference.Dark, Field<string>(dialog, "_theme"));

        var setTheme = typeof(SettingsDialog).GetMethod("SetTheme", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Не найден SettingsDialog.SetTheme");
        setTheme.Invoke(dialog, new object[] { ThemePreference.Light });
        Assert.Equal(ThemePreference.Light, Field<string>(dialog, "_theme"));

        await Call(dialog, "SaveAsync");

        Assert.True(Field<bool>(dialog, "_saved"));
        Assert.Single(store.Saved);
        var (identifier, script) = Assert.Single(js.Calls);
        Assert.Equal("eval", identifier);
        Assert.Contains("setAttribute('data-theme','light')", script);
        Assert.Contains("style.colorScheme='light'", script);
        Assert.Contains("postMessage({type:'theme',theme:'light'})", script);
    }

    [Fact]
    public async Task SettingsDialog_defaults_to_system_theme_when_store_has_no_value()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        var js = new FakeJsRuntime();
        using var dialog = CreateDialog(store, api, js);

        await Call(dialog, "LoadAsync");
        Assert.Equal(ThemePreference.System, Field<string>(dialog, "_theme"));

        await Call(dialog, "SaveAsync");

        var (_, script) = Assert.Single(js.Calls);
        Assert.Contains("setAttribute('data-theme','system')", script);
        Assert.Contains("postMessage({type:'theme',theme:'system'})", script);
    }

    [Fact]
    public async Task SettingsDialog_does_not_apply_theme_when_local_settings_fail()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore { FailSaveWithAutostart = true };
        var js = new FakeJsRuntime();
        using var dialog = CreateDialog(store, api, js);

        await Call(dialog, "LoadAsync");
        await Call(dialog, "SaveAsync");

        Assert.Empty(js.Calls); // localFailure: тема не применяется и не считается сохранённой
        Assert.False(Field<bool>(dialog, "_saved"));
        Assert.NotNull(Field<string?>(dialog, "_saveError"));
        Assert.Single(api.ScheduleSaves);
        Assert.Single(api.SoundSaves);
    }

    [Fact]
    public async Task SettingsDialog_theme_apply_failure_is_not_reported_as_saved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        var js = new FakeJsRuntime { ThrowOnInvoke = new InvalidOperationException("JS runtime disposed") };
        using var dialog = CreateDialog(store, api, js);

        await Call(dialog, "LoadAsync");
        await Call(dialog, "SaveAsync");

        Assert.Single(store.Saved);
        Assert.Single(api.ScheduleSaves);
        Assert.Equal(new[] { 40 }, api.SoundSaves);
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("тему оформить не удалось", error!);
        Assert.Contains("интерфейс не подтвердил применение темы", error!);
    }

    [Fact]
    public async Task Home_applies_saved_theme_once_on_first_render()
    {
        var store = new FakeAppSettingsStore { Theme = ThemePreference.Dark };
        var js = new FakeJsRuntime();
        var session = new FakeSession { IsAuthenticated = false };
        var home = new Home();
        Inject(home, "Store", store);
        Inject(home, "JS", js);
        Inject(home, "Session", session);
        try
        {
            CallVoid(home, "OnInitialized");

            await CallTask(home, "OnAfterRenderAsync", true);

            var (identifier, script) = Assert.Single(js.Calls);
            Assert.Equal("eval", identifier);
            Assert.Contains("setAttribute('data-theme','dark')", script);
            Assert.Contains("postMessage({type:'theme',theme:'dark'})", script);
        }
        finally
        {
            home.Dispose();
        }
    }

    // --- helpers ---------------------------------------------------------------------------------------

    private AppSettingsStore CreateStore()
        => new(SettingsPath, autostart: null!, playSound: _ => { });

    private void WriteSettings(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);
    }

    private static SettingsDialog CreateDialog(FakeAppSettingsStore store, FakeApi api, FakeJsRuntime js)
    {
        var dialog = new SettingsDialog();
        Inject(dialog, "Store", store);
        Inject(dialog, "Api", api);
        Inject(dialog, "JS", js);
        return dialog;
    }

    private static void Inject(object component, string propertyName, object? value)
    {
        var property = component.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено свойство {propertyName} у {component.GetType().Name}");
        property.SetValue(component, value);
    }

    private static T Field<T>(object component, string name)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        return (T)field.GetValue(component)!;
    }

    private static Task Call(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return (Task)method.Invoke(component, args)!;
    }

    private static void CallVoid(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        method.Invoke(component, args);
    }

    private static Task CallTask(object component, string methodName, params object?[] args)
        => Call(component, methodName, args);

    private sealed class FakeJsRuntime : IJSRuntime
    {
        public List<(string Identifier, string Script)> Calls { get; } = new();

        public Exception? ThrowOnInvoke { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnInvoke is not null)
                throw ThrowOnInvoke;
            Calls.Add((identifier, args is { Length: > 0 } ? args[0]?.ToString() ?? string.Empty : string.Empty));
            return ValueTask.FromResult(default(TValue)!);
        }
    }
}
