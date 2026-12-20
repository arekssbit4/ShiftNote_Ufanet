using ShiftNote.Client;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class AppSettingsStoreTests : IDisposable
{
    private readonly string _directory;
    private readonly string _path;
    private readonly FakeAutostart _autostart = new();
    private int _soundPlays;
    private int _lastSoundVolume = -1;

    public AppSettingsStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ShiftNote.HostTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "settings.json");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // временная папка теста не должна влиять на результат
        }
    }

    private AppSettingsStore CreateStore() => new(_path, _autostart, volume =>
    {
        Interlocked.Exchange(ref _lastSoundVolume, volume);
        Interlocked.Increment(ref _soundPlays);
    });

    private static AppSettings Defaults => new(true, true, false, true, 10);

    private static AppSettings Custom => new(false, false, true, false, 25);

    [Fact]
    public async Task MissingFile_ReturnsDefaults()
    {
        var store = CreateStore();

        var settings = await store.GetAsync();

        Assert.Equal(Defaults, settings);
        Assert.Equal(Defaults, store.Current);
        Assert.False(File.Exists(_path));
        Assert.Empty(_autostart.Calls);
    }

    [Fact]
    public async Task SaveThenNewStore_ReadsSameSettings()
    {
        var store = CreateStore();
        await store.SaveAsync(Custom);

        var reloaded = CreateStore();
        var settings = await reloaded.GetAsync();

        Assert.Equal(Custom, settings);
        Assert.True(File.Exists(_path));
        Assert.False(File.Exists(_path + ".tmp"));
        var json = await File.ReadAllTextAsync(_path);
        Assert.Contains("\"soundEnabled\": false", json);
        Assert.Contains("\"idleLogoutMinutes\": 25", json);
    }

    [Fact]
    public async Task Save_OverwritesExistingFileAtomically()
    {
        await File.WriteAllTextAsync(_path, "{ broken json");
        var store = CreateStore();

        await store.SaveAsync(Custom);
        await store.SaveAsync(Defaults);

        Assert.Equal(Defaults, await CreateStore().GetAsync());
        Assert.Equal(new[] { true, false }, _autostart.Calls);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("{\"soundEnabled\":\"yes\",\"idleLogoutMinutes\":\"ten\"}")]
    public async Task BrokenOrUnexpectedJson_ReturnsDefaults(string content)
    {
        await File.WriteAllTextAsync(_path, content);

        var settings = await CreateStore().GetAsync();

        Assert.Equal(Defaults, settings);
    }

    [Fact]
    public async Task PartialJson_UsesDefaultsForMissingFields()
    {
        await File.WriteAllTextAsync(_path, "{\"soundEnabled\":false}");

        var settings = await CreateStore().GetAsync();

        Assert.Equal(Defaults with { SoundEnabled = false }, settings);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(1441)]
    [InlineData(999999)]
    public async Task OutOfRangeIdleTimeoutInFile_FallsBackToDefault(int stored)
    {
        await File.WriteAllTextAsync(_path, $"{{\"soundEnabled\":false,\"idleLogoutMinutes\":{stored}}}");

        var settings = await CreateStore().GetAsync();

        Assert.Equal(Defaults with { SoundEnabled = false }, settings);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1441)]
    public async Task Save_OutOfRangeIdleLogoutMinutes_Throws(int minutes)
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SaveAsync(Defaults with { IdleLogoutMinutes = minutes }));

        Assert.False(File.Exists(_path));
        Assert.Equal(Defaults, store.Current);
        Assert.Empty(_autostart.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1440)]
    public async Task Save_AcceptsIdleLogoutMinutesAtBounds(int minutes)
    {
        var store = CreateStore();
        var settings = Defaults with { IdleLogoutMinutes = minutes };

        await store.SaveAsync(settings);

        Assert.Equal(settings, await CreateStore().GetAsync());
    }

    [Fact]
    public async Task Save_AppliesAutostartAndRaisesChanged()
    {
        var store = CreateStore();
        var changes = new List<AppSettings>();
        store.Changed += changes.Add;

        await store.SaveAsync(Defaults with { AutostartEnabled = true });
        await store.SaveAsync(Defaults with { AutostartEnabled = false });

        Assert.Equal(new[] { true, false }, _autostart.Calls);
        Assert.Equal(2, changes.Count);
        Assert.True(changes[0].AutostartEnabled);
        Assert.False(changes[1].AutostartEnabled);
    }

    [Fact]
    public async Task Save_WhenAutostartFails_PersistsSettingsAndThrowsAutostartError()
    {
        _autostart.Failure = new UnauthorizedAccessException("no access");
        var store = CreateStore();
        var changed = new List<AppSettings>();
        store.Changed += changed.Add;

        var settings = Defaults with { AutostartEnabled = true };
        var error = await Assert.ThrowsAsync<AutostartApplyException>(() => store.SaveAsync(settings));

        Assert.Equal(AppSettingsStore.AutostartRegistryFailureMessage, error.Message);
        Assert.Contains("автозапуск не применён", error.Message);
        Assert.IsType<UnauthorizedAccessException>(error.InnerException);
        // Файл и остальные настройки сохранены, окно получает Changed, но ошибка реестра не проглочена
        Assert.Equal(settings, store.Current);
        Assert.Equal(settings, await CreateStore().GetAsync());
        Assert.Single(changed);
    }

    [Fact]
    public async Task Save_WhenAutostartPathCannotBeBuilt_ReportsPathError()
    {
        _autostart.Failure = new AutostartPathException("no command");
        var store = CreateStore();

        var error = await Assert.ThrowsAsync<AutostartApplyException>(
            () => store.SaveAsync(Defaults with { AutostartEnabled = true }));

        Assert.Equal(AppSettingsStore.AutostartPathFailureMessage, error.Message);
        Assert.Contains("не удалось определить путь", error.Message);
    }

    [Fact]
    public void SyncAutostartOnStartup_WhenAutostartDisabledInSettings_RemovesStaleRegistryValue()
    {
        File.WriteAllText(_path, "{\"autostartEnabled\": false}");
        var store = CreateStore();

        store.SyncAutostartOnStartup();

        Assert.Equal(new[] { false }, _autostart.Calls);
    }

    [Fact]
    public void SyncAutostartOnStartup_WhenSettingsFileMissing_DisablesAutostartByDefault()
    {
        var store = CreateStore();

        store.SyncAutostartOnStartup();

        Assert.Equal(new[] { false }, _autostart.Calls);
    }

    [Fact]
    public void SyncAutostartOnStartup_WhenSettingsFileBroken_DisablesAutostartByDefault()
    {
        File.WriteAllText(_path, "{ broken json");
        var store = CreateStore();

        store.SyncAutostartOnStartup();

        Assert.Equal(new[] { false }, _autostart.Calls);
    }

    [Fact]
    public void SyncAutostartOnStartup_WhenAutostartEnabledInSettings_WritesRegistryValue()
    {
        File.WriteAllText(_path, "{\"autostartEnabled\": true}");
        var store = CreateStore();

        store.SyncAutostartOnStartup();

        Assert.Equal(new[] { true }, _autostart.Calls);
    }

    [Fact]
    public void SyncAutostartOnStartup_WhenRegistryFails_DoesNotThrow()
    {
        File.WriteAllText(_path, "{\"autostartEnabled\": true}");
        _autostart.Failure = new UnauthorizedAccessException("no access");
        var store = CreateStore();
        var changed = 0;
        store.Changed += _ => changed++;

        var exception = Record.Exception(store.SyncAutostartOnStartup);

        Assert.Null(exception);
        Assert.True(store.Current.AutostartEnabled);
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task Save_NullSettings_Throws()
    {
        var store = CreateStore();

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.SaveAsync(null!));
    }

    [Fact]
    public async Task PlayTestSound_PlaysImmediately_EvenWhenSoundDisabled()
    {
        var store = CreateStore();
        await store.SaveAsync(Defaults with { SoundEnabled = false });

        await store.PlayTestSoundAsync(50);

        Assert.Equal(1, _soundPlays);
        Assert.Equal(50, _lastSoundVolume);
    }

    [Fact]
    public async Task CancelledToken_Throws()
    {
        var store = CreateStore();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(Custom, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PlayTestSoundAsync(40, cts.Token));
    }

    [Fact]
    public async Task MissingFile_ThemeDefaultsToSystem()
    {
        var store = CreateStore();

        await store.GetAsync();

        Assert.Equal(AppThemePreference.System, store.Theme);
    }

    [Theory]
    [InlineData("dark", AppThemePreference.Dark)]
    [InlineData("system", AppThemePreference.System)]
    [InlineData("light", AppThemePreference.Light)]
    [InlineData("DARK", AppThemePreference.Dark)]
    [InlineData("purple", AppThemePreference.System)]
    [InlineData("", AppThemePreference.System)]
    [InlineData(null, AppThemePreference.System)]
    public async Task StoredThemeField_IsParsedTolerantly(string? stored, AppThemePreference expected)
    {
        var json = stored is null ? "{}" : $"{{\"theme\":\"{stored}\"}}";
        await File.WriteAllTextAsync(_path, json);

        var store = CreateStore();
        await store.GetAsync();

        Assert.Equal(expected, store.Theme);
    }

    [Fact]
    public async Task StoredNumericTheme_IsParsed()
    {
        await File.WriteAllTextAsync(_path, "{\"theme\":2}");

        var store = CreateStore();
        await store.GetAsync();

        Assert.Equal(AppThemePreference.System, store.Theme);
    }

    [Fact]
    public async Task BrokenJson_ThemeFallsBackToSystem()
    {
        await File.WriteAllTextAsync(_path, "{ broken json");

        var store = CreateStore();
        await store.GetAsync();

        Assert.Equal(AppThemePreference.System, store.Theme);
    }

    [Fact]
    public async Task SaveWithoutThemeField_PreservesThemeInFileAndReload()
    {
        await File.WriteAllTextAsync(_path, "{\"theme\":\"dark\",\"soundEnabled\":true}");
        var store = CreateStore();
        Assert.Equal(AppThemePreference.Dark, store.Theme);

        await store.SaveAsync(Defaults with { SoundEnabled = false });

        var reloaded = CreateStore();
        Assert.Equal(Defaults with { SoundEnabled = false }, await reloaded.GetAsync());
        Assert.Equal(AppThemePreference.Dark, reloaded.Theme);
        var json = await File.ReadAllTextAsync(_path);
        Assert.Contains("\"theme\": \"dark\"", json);
    }

    [Fact]
    public async Task SaveWithoutThemeField_DefaultTheme_KeepsFileBackwardCompatible()
    {
        var store = CreateStore();

        await store.SaveAsync(Defaults);

        var json = await File.ReadAllTextAsync(_path);
        Assert.DoesNotContain("theme", json);
        Assert.Equal(AppThemePreference.System, store.Theme);
    }

    [Fact]
    public async Task SetThemeAsync_PersistsThemeRaisesChangedAndKeepsSettings()
    {
        var store = CreateStore();
        await store.SaveAsync(Custom);
        var changed = new List<AppSettings>();
        store.Changed += changed.Add;

        await store.SetThemeAsync(AppThemePreference.Dark);

        Assert.Equal(AppThemePreference.Dark, store.Theme);
        Assert.Single(changed);
        Assert.Equal(Custom, changed[0]);
        var reloaded = CreateStore();
        Assert.Equal(Custom, await reloaded.GetAsync());
        Assert.Equal(AppThemePreference.Dark, reloaded.Theme);
        var json = await File.ReadAllTextAsync(_path);
        Assert.Contains("\"theme\": \"dark\"", json);
        Assert.Contains("\"idleLogoutMinutes\": 25", json);
    }

    [Fact]
    public async Task SetThemeAsync_SameTheme_DoesNotRewriteOrRaiseChanged()
    {
        var store = CreateStore();
        var changed = 0;
        store.Changed += _ => changed++;

        await store.SetThemeAsync(AppThemePreference.System);

        Assert.Equal(0, changed);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public async Task SetThemeAsync_WhenWriteFails_KeepsThemeAndAllowsRetry()
    {
        var store = CreateStore();
        await store.SaveAsync(Custom);
        var changed = new List<AppSettings>();
        store.Changed += changed.Add;
        var blocker = _path + ".tmp";
        Directory.CreateDirectory(blocker);

        var error = await Record.ExceptionAsync(() => store.SetThemeAsync(AppThemePreference.Dark));

        Assert.NotNull(error);
        Assert.True(error is IOException or UnauthorizedAccessException, error!.GetType().FullName);
        // Неудачная запись не мутирует тему: повторный SetThemeAsync(Dark) не блокируется условием _theme == theme
        Assert.Equal(AppThemePreference.System, store.Theme);
        Assert.Empty(changed);
        var onDisk = CreateStore();
        Assert.Equal(Custom, await onDisk.GetAsync());
        Assert.Equal(AppThemePreference.System, onDisk.Theme);

        Directory.Delete(blocker);
        await store.SetThemeAsync(AppThemePreference.Dark);

        Assert.Equal(AppThemePreference.Dark, store.Theme);
        Assert.Single(changed);
        Assert.Equal(Custom, changed[0]);
        var reloaded = CreateStore();
        Assert.Equal(Custom, await reloaded.GetAsync());
        Assert.Equal(AppThemePreference.Dark, reloaded.Theme);
    }

    [Fact]
    public async Task SaveAsync_WhenWriteFails_DoesNotMutateThemeCurrentOrRaiseChanged()
    {
        var store = CreateStore();
        await store.SetThemeAsync(AppThemePreference.Dark);
        var changed = new List<AppSettings>();
        store.Changed += changed.Add;
        var blocker = _path + ".tmp";
        Directory.CreateDirectory(blocker);

        var error = await Record.ExceptionAsync(() => store.SaveAsync(Custom));

        Assert.NotNull(error);
        Assert.True(error is IOException or UnauthorizedAccessException, error!.GetType().FullName);
        Assert.Equal(AppThemePreference.Dark, store.Theme);
        Assert.Equal(Defaults, store.Current);
        Assert.Empty(changed);
        Assert.Empty(_autostart.Calls);

        Directory.Delete(blocker);
        await store.SaveAsync(Custom);

        Assert.Equal(AppThemePreference.Dark, store.Theme);
        Assert.Equal(Custom, store.Current);
        Assert.Single(changed);
        var reloaded = CreateStore();
        Assert.Equal(Custom, await reloaded.GetAsync());
        Assert.Equal(AppThemePreference.Dark, reloaded.Theme);
        var json = await File.ReadAllTextAsync(_path);
        Assert.Contains("\"theme\": \"dark\"", json);
        Assert.DoesNotContain("themePreference", json);
    }

    private sealed class FakeAutostart : IAutostartController
    {
        private readonly List<bool> _calls = new();
        private readonly object _gate = new();

        public Exception? Failure { get; set; }

        public bool[] Calls
        {
            get
            {
                lock (_gate)
                    return _calls.ToArray();
            }
        }

        public void SetEnabled(bool enabled)
        {
            if (Failure is not null)
                throw Failure;

            lock (_gate)
                _calls.Add(enabled);
        }
    }
}
