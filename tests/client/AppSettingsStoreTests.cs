using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Настройки v0.2 (IAppSettingsStore, AppSettingsStore): дефолты, сохранение в JSON-файл, битый файл,
/// валидация диапазона авто-выхода, событие Changed и проверка звука.
/// Реальный %APPDATA%\ShiftNote\settings.json и реестр автозапуска НЕ затрагиваются: используется
/// внутренний конструктор с временным путём и autostart=null (тестовый конструктор не трогает реестр).
/// </summary>
public sealed class AppSettingsStoreTests : IDisposable
{
    private static readonly AppSettings Defaults = new(
        SoundEnabled: true,
        WindowsToastEnabled: true,
        AutostartEnabled: false,
        MinimizeToTray: true,
        IdleLogoutMinutes: 10);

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

    private AppSettingsStore CreateStore(Action<int>? playSound = null)
        => new(SettingsPath, autostart: null!, playSound ?? (_ => { }));

    private void WriteSettingsFile(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);
    }

    [Fact]
    public async Task Missing_file_returns_documented_defaults_and_does_not_create_file()
    {
        Assert.Equal(10, AppSettingsStore.DefaultIdleLogoutMinutes);
        Assert.Equal(1440, AppSettingsStore.MaxIdleLogoutMinutes);
        Assert.Equal("ShiftNote", AppSettingsStore.AutostartValueName);

        var store = CreateStore();

        var settings = await store.GetAsync();

        Assert.Equal(Defaults, settings);
        Assert.True(settings.SoundEnabled);
        Assert.True(settings.WindowsToastEnabled);
        Assert.False(settings.AutostartEnabled);
        Assert.True(settings.MinimizeToTray);
        Assert.Equal(10, settings.IdleLogoutMinutes);
        Assert.Equal(Defaults, store.Current);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public async Task SaveAsync_persists_all_fields_and_new_store_reads_them_back()
    {
        var store = CreateStore();
        var saved = new AppSettings(
            SoundEnabled: false,
            WindowsToastEnabled: false,
            AutostartEnabled: true,
            MinimizeToTray: false,
            IdleLogoutMinutes: 30);

        await store.SaveAsync(saved);

        Assert.True(File.Exists(SettingsPath));
        using (var document = JsonDocument.Parse(File.ReadAllText(SettingsPath)))
        {
            var root = document.RootElement;
            var names = root.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(
                new[] { "autostartEnabled", "idleLogoutMinutes", "minimizeToTray", "soundEnabled", "windowsToastEnabled" },
                names);
            Assert.False(root.GetProperty("soundEnabled").GetBoolean());
            Assert.False(root.GetProperty("windowsToastEnabled").GetBoolean());
            Assert.True(root.GetProperty("autostartEnabled").GetBoolean());
            Assert.False(root.GetProperty("minimizeToTray").GetBoolean());
            Assert.Equal(30, root.GetProperty("idleLogoutMinutes").GetInt32());
        }

        // «Перезапуск приложения»: новый экземпляр читает сохранённый файл.
        var reloaded = await CreateStore().GetAsync();
        Assert.Equal(saved, reloaded);
        Assert.Equal(saved, store.Current);
    }

    [Fact]
    public async Task SaveAsync_overwrites_settings_and_leaves_no_temp_files()
    {
        var store = CreateStore();

        await store.SaveAsync(Defaults with { IdleLogoutMinutes = 5 });
        await store.SaveAsync(Defaults with { IdleLogoutMinutes = 15, MinimizeToTray = false });

        var files = Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray();
        Assert.Equal(new[] { "settings.json" }, files);
        Assert.Equal(15, (await CreateStore().GetAsync()).IdleLogoutMinutes);
        Assert.False((await CreateStore().GetAsync()).MinimizeToTray);
    }

    [Theory]
    [InlineData("{ это не json")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("\"строка\"")]
    [InlineData("null")]
    [InlineData("{\"soundEnabled\": false,")] // обрезанный файл (например, после сбоя записи)
    public async Task Broken_or_non_object_file_falls_back_to_defaults_without_throwing(string content)
    {
        WriteSettingsFile(content);

        var store = CreateStore();
        var settings = await store.GetAsync();

        Assert.Equal(Defaults, settings);
    }

    [Fact]
    public async Task Missing_or_invalid_fields_fall_back_per_field()
    {
        WriteSettingsFile(
            """
            {
              "soundEnabled": false,
              "windowsToastEnabled": "yes",
              "autostartEnabled": 1,
              "idleLogoutMinutes": "15"
            }
            """);

        var settings = await CreateStore().GetAsync();

        Assert.Equal(
            new AppSettings(
                SoundEnabled: false,
                WindowsToastEnabled: true,
                AutostartEnabled: false,
                MinimizeToTray: true,
                IdleLogoutMinutes: 10),
            settings);
    }

    [Fact]
    public async Task Property_names_are_case_insensitive_on_read()
    {
        WriteSettingsFile(
            """
            {
              "SoundEnabled": false,
              "WindowsToastEnabled": false,
              "AutostartEnabled": true,
              "MinimizeToTray": false,
              "IdleLogoutMinutes": 5
            }
            """);

        var settings = await CreateStore().GetAsync();

        Assert.Equal(new AppSettings(false, false, true, false, 5), settings);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(1441, 10)]
    [InlineData(999999, 10)]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(1440, 1440)]
    public async Task Idle_logout_minutes_from_file_are_clamped_to_default_when_out_of_range(int stored, int expected)
    {
        WriteSettingsFile("{\"idleLogoutMinutes\": " + stored + "}");

        var settings = await CreateStore().GetAsync();

        Assert.Equal(expected, settings.IdleLogoutMinutes);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1441)]
    public async Task SaveAsync_rejects_out_of_range_idle_minutes_without_writing(int minutes)
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.SaveAsync(Defaults with { IdleLogoutMinutes = minutes }));

        Assert.False(File.Exists(SettingsPath));
        Assert.Equal(Defaults, store.Current);
    }

    [Fact]
    public async Task SaveAsync_rejects_null_settings_without_writing()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.SaveAsync(null!));

        Assert.False(File.Exists(SettingsPath));
        Assert.Equal(Defaults, store.Current);
    }

    [Fact]
    public async Task SaveAsync_raises_Changed_with_saved_settings_and_zero_idle_disables_autologout()
    {
        var store = CreateStore();
        var events = new List<AppSettings>();
        store.Changed += settings => events.Add(settings);

        var saved = new AppSettings(true, true, false, true, 0);
        await store.SaveAsync(saved);

        var raised = Assert.Single(events);
        Assert.Equal(saved, raised);
        Assert.Equal(0, (await CreateStore().GetAsync()).IdleLogoutMinutes);
        Assert.Equal(0, store.Current.IdleLogoutMinutes);
    }

    [Fact]
    public async Task PlayTestSoundAsync_plays_even_when_sound_disabled_and_swallows_playback_errors()
    {
        var volumes = new List<int>();
        var store = CreateStore(volume => { lock (volumes) volumes.Add(volume); });
        await store.SaveAsync(Defaults with { SoundEnabled = false });

        await store.PlayTestSoundAsync(40);

        Assert.Equal(new[] { 40 }, volumes);

        var failing = CreateStore(_ => throw new InvalidOperationException("нет аудиоустройства"));
        await failing.PlayTestSoundAsync(40); // не должно бросать
    }

    [Fact]
    public async Task PlayTestSoundAsync_passes_selected_volume_to_player()
    {
        var volumes = new List<int>();
        var store = CreateStore(volume => { lock (volumes) volumes.Add(volume); });

        await store.PlayTestSoundAsync(50);
        await store.PlayTestSoundAsync(0);
        await store.PlayTestSoundAsync(100);

        Assert.Equal(new[] { 50, 0, 100 }, volumes);
    }

    [Fact]
    public async Task Cancelled_token_is_observed_by_all_methods()
    {
        WriteSettingsFile("{\"idleLogoutMinutes\": 15}");
        var store = CreateStore();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(Defaults, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PlayTestSoundAsync(40, cts.Token));
        Assert.Equal(15, (await store.GetAsync()).IdleLogoutMinutes);
    }
}
