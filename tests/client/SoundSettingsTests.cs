using System.Reflection;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// v0.3 «Громкость звука»: чистая политика 0..100 (дефолт 40), поведение диалога настроек
/// (загрузка с сервера, сохранение, частичная ошибка, «Проверить звук») и MainScreen
/// (загрузка громкости → Native.SetSoundVolume, дефолт при ошибке API, сброс при выходе).
/// Компоненты Razor инстанцируются напрямую через рефлексию: без bUnit и без рендера, проверяются
/// реальные методы компонента с фейковыми Store/Api/Native/Session (сеть, файл и реестр не трогаются).
/// </summary>
public sealed class SoundSettingsTests
{
    // --- Политика громкости -----------------------------------------------------------------------

    [Fact]
    public void Policy_default_is_40_and_range_is_0_to_100()
    {
        Assert.Equal(40, SoundVolumePolicy.Default);
        Assert.Equal(0, SoundVolumePolicy.Min);
        Assert.Equal(100, SoundVolumePolicy.Max);
        Assert.Equal(5, SoundVolumePolicy.Step);
    }

    [Theory]
    [InlineData(-25, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(999, 100)]
    public void Policy_clamps_volume(int input, int expected)
    {
        Assert.Equal(expected, SoundVolumePolicy.Clamp(input));
    }

    [Fact]
    public void Policy_from_dto_defaults_on_null_and_clamps_server_value()
    {
        Assert.Equal(40, SoundVolumePolicy.FromDto(null));
        Assert.Equal(65, SoundVolumePolicy.FromDto(new SoundSettingsDto(65)));
        Assert.Equal(0, SoundVolumePolicy.FromDto(new SoundSettingsDto(0)));
        Assert.Equal(100, SoundVolumePolicy.FromDto(new SoundSettingsDto(150)));
        Assert.Equal(0, SoundVolumePolicy.FromDto(new SoundSettingsDto(-10)));
    }

    [Fact]
    public void Policy_label_shows_clamped_percent()
    {
        Assert.Equal("40%", SoundVolumePolicy.Label(40));
        Assert.Equal("0%", SoundVolumePolicy.Label(0));
        Assert.Equal("100%", SoundVolumePolicy.Label(100));
        Assert.Equal("100%", SoundVolumePolicy.Label(250));
        Assert.Equal("0%", SoundVolumePolicy.Label(-5));
    }

    // --- SettingsDialog ---------------------------------------------------------------------------

    [Fact]
    public async Task SettingsDialog_loads_sound_volume_from_api()
    {
        var api = new FakeApi();
        api.SetSound(65);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);

        await Call(dialog, "LoadAsync");

        Assert.Equal(65, Field<int>(dialog, "_soundVolume"));
        Assert.Null(Field<string?>(dialog, "_loadError"));
        Assert.False(Field<bool>(dialog, "_loading"));
        Assert.Equal(1, api.GetSoundCalls);
    }

    [Fact]
    public async Task SettingsDialog_save_sends_selected_volume_and_lunch_to_server()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");

        // Пользователь подвинул слайдер: 75% вместо загруженных 40%.
        SetField(dialog, "_soundVolume", 75);
        await Call(dialog, "SaveAsync");

        var savedSettings = Assert.Single(store.Saved);
        Assert.Equal(new AppSettings(true, true, false, true, 10), savedSettings);
        var savedLunch = Assert.Single(api.ScheduleSaves);
        Assert.Equal("14:00", savedLunch.LunchStart);
        Assert.Equal("15:00", savedLunch.LunchEnd);
        Assert.Equal(new[] { 75 }, api.SoundSaves);
        Assert.True(Field<bool>(dialog, "_saved"));
        Assert.Null(Field<string?>(dialog, "_saveError"));
    }

    [Fact]
    public async Task SettingsDialog_sound_save_failure_shows_partial_message_and_keeps_dialog_state()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.FailSaveSound = true;
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 70);

        await Call(dialog, "SaveAsync");

        Assert.Single(store.Saved); // локальные настройки записаны
        Assert.Single(api.ScheduleSaves); // обед сохранён
        Assert.Empty(api.SoundSaves); // громкость — нет
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("Локальные настройки сохранены, но громкость звука сохранить не удалось", error!);
        Assert.Equal(70, Field<int>(dialog, "_soundVolume"));
        Assert.False(Field<bool>(dialog, "_saving"));
    }

    [Fact]
    public async Task SettingsDialog_test_sound_passes_current_slider_volume()
    {
        var api = new FakeApi();
        api.SetSound(40);
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");

        SetField(dialog, "_soundVolume", 85);
        await Call(dialog, "TestSoundAsync");

        Assert.Equal(new[] { 85 }, store.TestVolumes);
        Assert.Null(Field<string?>(dialog, "_soundError"));
        Assert.NotNull(Field<string?>(dialog, "_soundMessage"));
        Assert.False(Field<bool>(dialog, "_testingSound"));
    }

    [Fact]
    public async Task SettingsDialog_sound_load_failure_shows_load_error_and_blocks_save()
    {
        var api = new FakeApi();
        api.FailGetSound = true;
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);

        await Call(dialog, "LoadAsync");

        Assert.NotNull(Field<string?>(dialog, "_loadError"));
        Assert.False(Field<bool>(dialog, "_loading"));
        Assert.Equal(40, Field<int>(dialog, "_soundVolume"));

        await Call(dialog, "SaveAsync");
        Assert.Empty(store.Saved);
        Assert.Empty(api.SoundSaves);
    }

    [Fact]
    public async Task SettingsDialog_load_clamps_out_of_range_server_volume()
    {
        var api = new FakeApi();
        api.SetSound(500);
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);

        await Call(dialog, "LoadAsync");

        Assert.Equal(100, Field<int>(dialog, "_soundVolume"));
    }

    // --- MainScreen -------------------------------------------------------------------------------

    [Fact]
    public async Task MainScreen_loads_sound_volume_and_pushes_it_to_native()
    {
        var api = new FakeApi();
        api.SetSound(70);
        var native = new FakeNative();
        await using var screen = CreateScreen(api, native);

        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        Assert.Equal(70, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 70 }, native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_sound_api_error_keeps_default_40_and_still_applies_it_to_native()
    {
        var api = new FakeApi();
        api.FailGetSound = true;
        var native = new FakeNative();
        await using var screen = CreateScreen(api, native);

        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 40 }, native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_reload_after_settings_applies_new_volume()
    {
        var api = new FakeApi();
        api.SetSound(40);
        var native = new FakeNative();
        await using var screen = CreateScreen(api, native);

        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);
        api.SetSound(65);
        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        Assert.Equal(65, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 40, 65 }, native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_stale_epoch_result_is_not_applied()
    {
        var api = new FakeApi();
        api.SetSound(70);
        var native = new FakeNative();
        await using var screen = CreateScreen(api, native);
        SetField(screen, "_epoch", 5);

        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Empty(native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_clear_ui_state_resets_volume_to_default_and_native()
    {
        var api = new FakeApi();
        api.SetSound(70);
        var native = new FakeNative();
        await using var screen = CreateScreen(api, native);
        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        Invoke(screen, "ClearUiState");

        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 70, 40 }, native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_close_settings_reloads_sound_volume()
    {
        var api = new FakeApi();
        api.SetSound(40);
        var native = new FakeNative();
        var session = new FakeSession { IsAuthenticated = true };
        await using var screen = CreateScreen(api, native, session);
        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);

        api.SetSound(65);
        SetField(screen, "_settingsOpen", true);
        await Call(screen, "CloseSettings");

        Assert.False(Field<bool>(screen, "_settingsOpen"));
        Assert.Equal(65, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 40, 65 }, native.SoundVolumes);
    }

    [Fact]
    public async Task MainScreen_dispose_resets_volume_to_default_and_native()
    {
        var api = new FakeApi();
        api.SetSound(70);
        var native = new FakeNative();
        var screen = CreateScreen(api, native);
        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);
        Assert.Equal(70, Field<int>(screen, "_soundVolume"));

        await screen.DisposeAsync();

        Assert.True(Field<bool>(screen, "_disposed"));
        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 70, 40 }, native.SoundVolumes);
    }

    // --- Рефлексия по компонентам Razor ------------------------------------------------------------

    private static SettingsDialog CreateDialog(FakeAppSettingsStore store, FakeApi api)
    {
        var dialog = new SettingsDialog();
        Inject(dialog, "Store", store);
        Inject(dialog, "Api", api);
        return dialog;
    }

    private static MainScreen CreateScreen(FakeApi api, FakeNative native, FakeSession? session = null)
    {
        var screen = new MainScreen();
        Inject(screen, "Api", api);
        Inject(screen, "Native", native);
        Inject(screen, "Session", session ?? new FakeSession { IsAuthenticated = true });
        return screen;
    }

    private static CancellationTokenSource Lifetime(MainScreen screen) => Field<CancellationTokenSource>(screen, "_lifetime");

    private static void Inject(object component, string propertyName, object value)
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

    private static void SetField(object component, string name, object? value)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        field.SetValue(component, value);
    }

    private static Task Call(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return (Task)method.Invoke(component, args)!;
    }

    private static object? Invoke(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return method.Invoke(component, args);
    }
}
