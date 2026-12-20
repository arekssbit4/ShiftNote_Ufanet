using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using ShiftNote.UI;

namespace ShiftNote.Client;

public sealed class AppSettingsStore : IAppSettingsStore
{
    public const int DefaultIdleLogoutMinutes = 10;
    public const int MaxIdleLogoutMinutes = 1440;
    public const string AutostartValueName = "ShiftNote";
    public const string AutostartRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    internal const string AutostartRegistryFailureMessage =
        "Настройки сохранены, но автозапуск не применён: нет доступа к реестру.";

    internal const string AutostartPathFailureMessage =
        "Настройки сохранены, но автозапуск не применён: не удалось определить путь к приложению.";

    internal static readonly AppSettings Defaults = new(
        SoundEnabled: true,
        WindowsToastEnabled: true,
        AutostartEnabled: false,
        MinimizeToTray: true,
        IdleLogoutMinutes: DefaultIdleLogoutMinutes);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly IAutostartController _autostart;
    private readonly Action<int> _playSound;
    private AppSettings _current;
    private AppThemePreference _theme = AppThemePreferenceParser.Default;

    public AppSettingsStore()
        : this(DefaultSettingsPath(), new RegistryAutostartController(), NotificationSound.Play)
    {
    }

    internal AppSettingsStore(string path, IAutostartController autostart, Action<int> playSound)
    {
        _path = path;
        _autostart = autostart;
        _playSound = playSound;
        _current = LoadLocked();
    }

    public event Action<AppSettings>? Changed;

    public AppSettings Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    /// <summary>
    /// Тема окна из локальных настроек (поле theme в settings.json: light / dark / system).
    /// Хранится отдельно от записи AppSettings, чтобы Host читал её до появления поля в UI-контракте;
    /// отсутствие/мусор в файле → System (как ThemePreference в UI: следовать теме Windows).
    /// </summary>
    public AppThemePreference Theme
    {
        get
        {
            lock (_gate)
                return _theme;
        }
    }

    public Task<AppSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            return Task.FromResult(_current);
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var theme = WriteLocked(settings);
            _theme = theme;
            _current = settings;
        }

        // Настройки звука/трея/авто-выхода применяются независимо от реестра, поэтому Changed
        // поднимаем до попытки записи автозапуска: даже при ошибке реестра окно получит новые значения.
        Changed?.Invoke(settings);

        // Ошибку автозапуска не глотаем: UI должен показать пользователю, что автозапуск не применён,
        // а не «Сохранено». settings.json при этом уже записан с выбранным значением autostartEnabled —
        // при следующем старте SyncAutostartOnStartup повторит синхронизацию реестра.
        ApplyAutostart(settings, throwOnError: true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Меняет только тему окна, сохраняя остальные настройки и поднимая Changed для перерисовки шапки.
    /// Нужен для синхронизации с UI, если тема ещё не входит в запись AppSettings.
    /// </summary>
    public Task SetThemeAsync(AppThemePreference theme, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AppSettings current;
        lock (_gate)
        {
            if (_theme == theme)
                return Task.CompletedTask;

            // Сначала атомарная запись, и только после её успеха меняем _theme:
            // при ошибке IO тема остаётся прежней и повторный вызов SetThemeAsync не блокируется.
            WriteLocked(_current, theme);
            _theme = theme;
            current = _current;
        }

        Changed?.Invoke(current);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Сверяет значение ShiftNote в HKCU\...\Run с сохранёнными настройками при старте приложения:
    /// снимает устаревшую запись, если автозапуск выключен (в т.ч. settings.json удалён/битый —
    /// тогда загружаются дефолты с AutostartEnabled=false), и записывает актуальный путь, если включён.
    /// Ошибки реестра не должны ронять запуск приложения.
    /// </summary>
    public void SyncAutostartOnStartup()
    {
        ApplyAutostart(Current, throwOnError: false);
    }

    public Task PlayTestSoundAsync(int volumePercent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Проверка звука должна играть даже при SoundEnabled=false и с выбранной в диалоге громкостью
        try
        {
            _playSound(volumePercent);
        }
        catch
        {
            // отсутствие аудиоустройства не должно ронять настройки
        }

        return Task.CompletedTask;
    }

    private void ApplyAutostart(AppSettings settings, bool throwOnError)
    {
        // null-контроллер допустим только в тестовом конструкторе, когда автозапуск не проверяется
        if (_autostart is null)
            return;

        try
        {
            _autostart.SetEnabled(settings.AutostartEnabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!throwOnError)
                return;

            var message = ex is AutostartPathException
                ? AutostartPathFailureMessage
                : AutostartRegistryFailureMessage;
            throw new AutostartApplyException(message, ex);
        }
    }

    /// <summary>
    /// Атомарно пишет settings.json (временный файл + Move с перезаписью) и возвращает тему,
    /// которая реально записана в файл. Состояние <see cref="_theme"/> не мутируется до успешной
    /// записи, поэтому сбой IO не оставляет стор в рассинхроне с файлом.
    /// </summary>
    private AppThemePreference WriteLocked(AppSettings settings, AppThemePreference? themeOverride = null)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = _path + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var node = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Настройки не являются JSON-объектом.");

            AppThemePreference themeToWrite;
            bool shouldWriteTheme;
            if (themeOverride.HasValue)
            {
                themeToWrite = themeOverride.Value;
                shouldWriteTheme = true;
            }
            else if (TryReadTheme(node, out var themeFromSettings))
            {
                // Поле theme уже появилось в AppSettings (UI-контракт) — значение из настроек приоритетнее
                themeToWrite = themeFromSettings;
                shouldWriteTheme = true;
            }
            else if (HasThemeProperty(node))
            {
                // Поле есть, но значение некорректное — нормализуем к текущей теме
                themeToWrite = _theme;
                shouldWriteTheme = true;
            }
            else
            {
                // Поля theme в AppSettings ещё нет: сохраняем выбранную тему, но дефолтную (system)
                // в файл не дописываем — обратная совместимость обычного SaveAsync
                themeToWrite = _theme;
                shouldWriteTheme = _theme != AppThemePreferenceParser.Default;
            }

            if (shouldWriteTheme)
                SetThemeProperty(node, themeToWrite);

            json = node.ToJsonString(JsonOptions);

            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            // Move с перезаписью заменяет файл целиком: читатель не увидит наполовину записанный JSON
            File.Move(tempPath, _path, overwrite: true);
            return themeToWrite;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // временный файл уберётся при следующем сохранении
                }
            }
        }
    }

    private AppSettings LoadLocked()
    {
        _theme = AppThemePreferenceParser.Default;
        try
        {
            if (!File.Exists(_path))
                return Defaults;

            return Parse(File.ReadAllText(_path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            // битый или недоступный файл настроек не должен мешать запуску: работаем на дефолтах
            _theme = AppThemePreferenceParser.Default;
            return Defaults;
        }
    }

    private AppSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return Defaults;

        _theme = ReadTheme(root);
        var idleMinutes = ReadInt(root, "idleLogoutMinutes", Defaults.IdleLogoutMinutes);
        if (idleMinutes < 0 || idleMinutes > MaxIdleLogoutMinutes)
            idleMinutes = Defaults.IdleLogoutMinutes;

        return new AppSettings(
            SoundEnabled: ReadBool(root, "soundEnabled", Defaults.SoundEnabled),
            WindowsToastEnabled: ReadBool(root, "windowsToastEnabled", Defaults.WindowsToastEnabled),
            AutostartEnabled: ReadBool(root, "autostartEnabled", Defaults.AutostartEnabled),
            MinimizeToTray: ReadBool(root, "minimizeToTray", Defaults.MinimizeToTray),
            IdleLogoutMinutes: idleMinutes);
    }

    private const string ThemePropertyName = "theme";
    private const string ThemePropertyNameAlt = "themePreference";

    private static bool IsThemePropertyName(string name)
        => string.Equals(name, ThemePropertyName, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, ThemePropertyNameAlt, StringComparison.OrdinalIgnoreCase);

    private static AppThemePreference ReadTheme(JsonElement root)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!IsThemePropertyName(property.Name))
                continue;

            if (property.Value.ValueKind == JsonValueKind.String
                && AppThemePreferenceParser.TryParse(property.Value.GetString(), out var parsed))
            {
                return parsed;
            }

            if (property.Value.ValueKind == JsonValueKind.Number
                && property.Value.TryGetInt32(out var number)
                && AppThemePreferenceParser.TryParseNumber(number, out parsed))
            {
                return parsed;
            }

            return AppThemePreferenceParser.Default;
        }

        return AppThemePreferenceParser.Default;
    }

    private static bool TryReadTheme(JsonObject node, out AppThemePreference theme)
    {
        theme = AppThemePreferenceParser.Default;
        foreach (var pair in node)
        {
            if (!IsThemePropertyName(pair.Key))
                continue;

            if (pair.Value is JsonValue value)
            {
                if (value.TryGetValue<string>(out var text) && AppThemePreferenceParser.TryParse(text, out theme))
                    return true;

                if (value.TryGetValue<int>(out var number) && AppThemePreferenceParser.TryParseNumber(number, out theme))
                    return true;
            }

            theme = AppThemePreferenceParser.Default;
            return false;
        }

        return false;
    }

    private static bool HasThemeProperty(JsonObject node)
    {
        foreach (var pair in node)
        {
            if (IsThemePropertyName(pair.Key))
                return true;
        }

        return false;
    }

    private static void SetThemeProperty(JsonObject node, AppThemePreference theme)
    {
        var keys = new List<string>();
        foreach (var pair in node)
        {
            if (IsThemePropertyName(pair.Key))
                keys.Add(pair.Key);
        }

        foreach (var key in keys)
            node.Remove(key);

        node[ThemePropertyName] = AppThemePreferenceParser.ToToken(theme);
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
    {
        if (!TryGetProperty(root, name, out var value))
            return fallback;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback
        };
    }

    private static int ReadInt(JsonElement root, string name, int fallback)
    {
        if (!TryGetProperty(root, name, out var value) || value.ValueKind != JsonValueKind.Number)
            return fallback;

        return value.TryGetInt32(out var result) ? result : fallback;
    }

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static void Validate(AppSettings settings)
    {
        if (settings.IdleLogoutMinutes < 0 || settings.IdleLogoutMinutes > MaxIdleLogoutMinutes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                settings.IdleLogoutMinutes,
                $"Таймаут бездействия должен быть от 0 до {MaxIdleLogoutMinutes} минут (0 — без авто-выхода).");
        }
    }

    private static string DefaultSettingsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "ShiftNote", "settings.json");
    }
}

internal interface IAutostartController
{
    void SetEnabled(bool enabled);
}

/// <summary>
/// Ошибка применения автозапуска при сохранении настроек: settings.json уже записан,
/// но запись в HKCU\...\Run не выполнена. Текст сообщения показывается пользователю в UI.
/// </summary>
public sealed class AutostartApplyException : Exception
{
    public AutostartApplyException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Не удалось построить корректную команду запуска для значения Run (например, приложение
/// запущено способом, для которого нельзя определить путь к сборке). Отдельный тип нужен,
/// чтобы показать пользователю точную причину, а не «нет доступа к реестру».
/// </summary>
internal sealed class AutostartPathException : Exception
{
    public AutostartPathException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Строит строку для значения ShiftNote в HKCU\...\Run.
/// Apphost (ShiftNote.Client.exe) пишется как "\"путь\ShiftNote.Client.exe\"".
/// При запуске через dotnet host (dotnet run / dotnet ShiftNote.Client.dll) Environment.ProcessPath
/// указывает на dotnet.exe, поэтому одного пути недостаточно — пишем
/// "\"путь\dotnet.exe\" \"путь\ShiftNote.Client.dll\"". Голый "dotnet.exe" в реестр не попадает:
/// если надёжную команду собрать нельзя, возвращается null.
/// </summary>
internal static class AutostartCommandBuilder
{
    public static string? Build(string? processPath, string? entryAssemblyPath)
    {
        if (string.IsNullOrWhiteSpace(processPath))
            return null;

        var fileName = Path.GetFileName(processPath);
        if (IsDotnetHost(fileName))
        {
            // Без существующей сборки запуск по одной команде dotnet.exe невозможен
            if (string.IsNullOrWhiteSpace(entryAssemblyPath) || !File.Exists(entryAssemblyPath))
                return null;

            return $"{Quote(processPath)} {Quote(entryAssemblyPath)}";
        }

        // apphost приложения — обычный .exe (ShiftNote.Client.exe); прочие файлы без .exe не запускаются напрямую
        if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return null;

        return Quote(processPath);
    }

    private static bool IsDotnetHost(string fileName)
        => string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase)
           || string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase);

    private static string Quote(string path) => $"\"{path}\"";
}

internal sealed class RegistryAutostartController : IAutostartController
{
    private readonly string? _processPath;
    private readonly string? _entryAssemblyPath;

    public RegistryAutostartController()
        : this(Environment.ProcessPath ?? Application.ExecutablePath, Assembly.GetEntryAssembly()?.Location)
    {
    }

    internal RegistryAutostartController(string? processPath, string? entryAssemblyPath)
    {
        _processPath = processPath;
        _entryAssemblyPath = entryAssemblyPath;
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppSettingsStore.AutostartRunKey, writable: true)
            ?? throw new UnauthorizedAccessException("Не удалось открыть раздел автозапуска в реестре.");

        if (!enabled)
        {
            key.DeleteValue(AppSettingsStore.AutostartValueName, throwOnMissingValue: false);
            return;
        }

        var command = AutostartCommandBuilder.Build(_processPath, _entryAssemblyPath)
            ?? throw new AutostartPathException("Не удалось определить команду запуска ShiftNote для автозапуска.");
        key.SetValue(AppSettingsStore.AutostartValueName, command, RegistryValueKind.String);
    }
}
