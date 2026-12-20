using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>Управляемый HTTP-обработчик: каждый запрос уходит в заданный сценарий, без сети.</summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public ScriptedHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        _handler = handler;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => _handler(request, cancellationToken);
}

internal static class TestHttp
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HttpClient Client(HttpMessageHandler handler) => new(handler) { BaseAddress = new Uri("http://localhost/") };

    public static HttpResponseMessage JsonResponse(object value, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(JsonSerializer.Serialize(value, Json), Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Problem(HttpStatusCode status, string? title = null, string? detail = null)
    {
        var payload = new Dictionary<string, object?> { ["status"] = (int)status, ["title"] = title ?? "error" };
        if (detail is not null) payload["detail"] = detail;
        return new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, Json), Encoding.UTF8, "application/problem+json")
        };
    }

    public static HttpResponseMessage NoContent() => new(HttpStatusCode.NoContent);

    public static string? Bearer(HttpRequestMessage request)
        => request.Headers.Authorization?.Scheme == "Bearer" ? request.Headers.Authorization.Parameter : null;

    public static string Path(HttpRequestMessage request) => request.RequestUri!.AbsolutePath;

    public static UserDto Operator(int id, string login) => new(id, login, "Оператор " + login);

    public static AuthResponse Auth(UserDto user, string suffix) => new(
        user,
        "access-" + suffix,
        "refresh-" + suffix,
        DateTimeOffset.UtcNow.AddMinutes(15));

    public static NoteDto Note(
        int id = 1,
        int ticketNo = 1,
        string text = "Текст",
        string tag = "oplata",
        string status = "open",
        DateTimeOffset? remindAt = null,
        string cbState = "none",
        bool isOverdue = false)
        => new(id, ticketNo, text, tag, status, remindAt, cbState,
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            isOverdue);
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, string because, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition()) return;
            await Task.Delay(10);
        }

        Assert.True(condition(), "Не дождались: " + because);
    }
}

/// <summary>Фейковая реализация IShiftNoteApi для ReminderPlanner: хранит заметки в памяти и эмулирует семантику действий.</summary>
internal sealed class FakeApi : IShiftNoteApi
{
    private readonly object _lock = new();
    private readonly List<NoteDto> _notes = new();
    private readonly List<TagDto> _tags = new();
    private readonly List<AdminUserDto> _users = new();
    private ScheduleDto _schedule = new(null, null);
    private SoundSettingsDto _sound = new(SoundVolumePolicy.Default);
    private int _getCalls;
    private int _failNextGets;
    private TaskCompletionSource? _blockNextGet;
    private TaskCompletionSource? _getStarted;
    private TaskCompletionSource? _updateStarted;
    private TaskCompletionSource? _blockUpdate;

    public List<(int Id, ReminderRequest Request)> ReminderCalls { get; } = new();

    public List<ScheduleWriteRequest> ScheduleSaves { get; } = new();

    public List<int> SoundSaves { get; } = new();

    public bool FailGetSound { get; set; }

    public bool FailSaveSound { get; set; }

    public bool FailSaveSchedule { get; set; }

    /// <summary>Точная ошибка SaveScheduleAsync (например ApiException с errors по полям) важнее FailSaveSchedule.</summary>
    public Exception? SaveScheduleFailure { get; set; }

    /// <summary>Сбой GetScheduleAsync: имитация ошибки загрузки расписания на старте.</summary>
    public bool FailGetSchedule { get; set; }

    // --- Волна v0.5: администрирование пользователей -------------------------------------------------
    public List<AdminUserCreateRequest> UserCreates { get; } = new();

    public List<(int Id, AdminUserUpdateRequest Request)> UserUpdates { get; } = new();

    public List<int> UserDeletes { get; } = new();

    public int GetUsersCalls { get; private set; }

    public Exception? GetUsersFailure { get; set; }

    public Exception? CreateUserFailure { get; set; }

    public Exception? UpdateUserFailure { get; set; }

    public Exception? DeleteUserFailure { get; set; }

    public void SetUsers(params AdminUserDto[] users)
    {
        lock (_lock)
        {
            _users.Clear();
            _users.AddRange(users);
        }
    }

    /// <summary>Запросы SaveNoteAsync: (id существующей заметки или null, тело запроса).</summary>
    public List<(int? Id, NoteWriteRequest Request)> NoteSaves { get; } = new();

    public int GetSoundCalls { get; private set; }

    public int GetCalls => Volatile.Read(ref _getCalls);

    public void SetNotes(params NoteDto[] notes)
    {
        lock (_lock)
        {
            _notes.Clear();
            _notes.AddRange(notes);
        }
    }

    public void FailNextGetCalls(int count) => Interlocked.Exchange(ref _failNextGets, count);

    /// <summary>Следующий GetNotesAsync зависнет, пока не завершить returned TCS; ct отменяет ожидание как у HttpClient.</summary>
    public (TaskCompletionSource Started, TaskCompletionSource Release) BlockNextGet()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _getStarted = started;
            _blockNextGet = release;
        }
        return (started, release);
    }

    public async Task<IReadOnlyList<NoteDto>> GetNotesAsync(NotesQuery query, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _getCalls);

        TaskCompletionSource? started;
        TaskCompletionSource? block;
        lock (_lock)
        {
            started = _getStarted;
            block = _blockNextGet;
            _getStarted = null;
            _blockNextGet = null;
        }

        started?.TrySetResult();
        if (block is not null)
            await block.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.Decrement(ref _failNextGets) >= 0)
            throw new ApiException(HttpStatusCode.InternalServerError, "Fake transient failure");

        lock (_lock)
            return _notes.ToList();
    }

    /// <summary>Следующий UpdateReminderAsync зависнет до Release и намеренно проигнорирует ct (API, не замечающий отмену).</summary>
    public (TaskCompletionSource Started, TaskCompletionSource Release) BlockNextReminderUpdate()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _updateStarted = started;
            _blockUpdate = release;
        }
        return (started, release);
    }

    public async Task<NoteDto> UpdateReminderAsync(int id, ReminderRequest request, CancellationToken cancellationToken = default)
    {
        TaskCompletionSource? started;
        TaskCompletionSource? block;
        lock (_lock)
        {
            started = _updateStarted;
            block = _blockUpdate;
            _updateStarted = null;
            _blockUpdate = null;
        }

        started?.TrySetResult();
        if (block is not null)
            await block.Task.ConfigureAwait(false);

        lock (_lock)
        {
            ReminderCalls.Add((id, request));
            var index = _notes.FindIndex(n => n.Id == id);
            if (index < 0) throw new ApiException(HttpStatusCode.NotFound, "Запись не найдена.");
            var note = _notes[index];
            var action = request.Action.Trim().ToLowerInvariant();
            var updated = action switch
            {
                "done" => note with { CbState = "done", UpdatedAt = DateTimeOffset.UtcNow },
                "missed" => note with { CbState = "missed", UpdatedAt = DateTimeOffset.UtcNow },
                "snooze" => note with { RemindAt = DateTimeOffset.UtcNow.AddMinutes(5), CbState = "pending", UpdatedAt = DateTimeOffset.UtcNow },
                "set" => note with { RemindAt = request.RemindAt, CbState = "pending", UpdatedAt = DateTimeOffset.UtcNow },
                _ => throw new ArgumentOutOfRangeException(nameof(request), action)
            };
            _notes[index] = updated;
            return updated;
        }
    }

    public Task<NoteDto> UpdateStatusAsync(int id, NoteStatusRequest request, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var index = _notes.FindIndex(n => n.Id == id);
            if (index < 0) throw new ApiException(HttpStatusCode.NotFound, "Запись не найдена.");
            var note = _notes[index];
            var status = request.Status.Trim().ToLowerInvariant();
            // Семантика сервера (NoteRules.ApplyStatus): done обнуляет перезвон.
            var updated = status == "done"
                ? note with { Status = "done", RemindAt = null, CbState = "none", UpdatedAt = DateTimeOffset.UtcNow }
                : note with { Status = "open", UpdatedAt = DateTimeOffset.UtcNow };
            _notes[index] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<TagDto>>(_tags.ToList());
    }

    public void SetTags(params TagDto[] tags)
    {
        lock (_lock)
        {
            _tags.Clear();
            _tags.AddRange(tags);
        }
    }

    public Task<TagDto> CreateTagAsync(TagCreateRequest request, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var tag = new TagDto(request.Label.Trim(), request.Label.Trim(), request.Color ?? "#123456", false);
            _tags.Add(tag);
            return Task.FromResult(tag);
        }
    }

    public void SetSchedule(string? lunchStart, string? lunchEnd)
    {
        lock (_lock)
            _schedule = new ScheduleDto(lunchStart, lunchEnd);
    }

    public Task<ScheduleDto> GetScheduleAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (FailGetSchedule)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось загрузить обед (фейк).");
            return Task.FromResult(_schedule);
        }
    }

    public Task<ScheduleDto> SaveScheduleAsync(ScheduleWriteRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (SaveScheduleFailure is not null)
                throw SaveScheduleFailure;
            if (FailSaveSchedule)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось сохранить обед (фейк).");
            ScheduleSaves.Add(request);
            _schedule = new ScheduleDto(request.LunchStart, request.LunchEnd);
            return Task.FromResult(_schedule);
        }
    }

    public void SetSound(int soundVolume)
    {
        lock (_lock)
            _sound = new SoundSettingsDto(soundVolume);
    }

    public Task<SoundSettingsDto> GetSoundAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            GetSoundCalls++;
            if (FailGetSound)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось загрузить громкость (фейк).");
            return Task.FromResult(_sound);
        }
    }

    public Task<SoundSettingsDto> SaveSoundAsync(int volume, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (FailSaveSound)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось сохранить громкость (фейк).");
            SoundSaves.Add(volume);
            _sound = new SoundSettingsDto(volume);
            return Task.FromResult(_sound);
        }
    }

    // --- Волна v0.5: администрирование пользователей -------------------------------------------------
    public Task<IReadOnlyList<AdminUserDto>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            GetUsersCalls++;
            if (GetUsersFailure is not null)
                throw GetUsersFailure;
            return Task.FromResult<IReadOnlyList<AdminUserDto>>(_users.ToList());
        }
    }

    public Task<AdminUserDto> CreateUserAsync(AdminUserCreateRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (CreateUserFailure is not null)
                throw CreateUserFailure;
            UserCreates.Add(request);
            var nextId = _users.Count == 0 ? 1 : _users.Max(u => u.Id) + 1;
            var created = new AdminUserDto(
                nextId,
                request.Login.Trim().ToLowerInvariant(),
                request.Name.Trim(),
                request.Role ?? "operator",
                request.LunchStart,
                request.LunchEnd,
                SoundVolumePolicy.Default,
                DateTimeOffset.UtcNow,
                0);
            _users.Add(created);
            return Task.FromResult(created);
        }
    }

    public Task<AdminUserDto> UpdateUserAsync(int id, AdminUserUpdateRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (UpdateUserFailure is not null)
                throw UpdateUserFailure;
            var index = _users.FindIndex(u => u.Id == id);
            if (index < 0) throw new ApiException(HttpStatusCode.NotFound, "Пользователь не найден.");
            UserUpdates.Add((id, request));
            var updated = _users[index] with
            {
                Login = request.Login,
                Name = request.Name,
                Role = request.Role,
                LunchStart = request.LunchStart,
                LunchEnd = request.LunchEnd,
            };
            _users[index] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task DeleteUserAsync(int id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (DeleteUserFailure is not null)
                throw DeleteUserFailure;
            var index = _users.FindIndex(u => u.Id == id);
            if (index < 0) throw new ApiException(HttpStatusCode.NotFound, "Пользователь не найден.");
            UserDeletes.Add(id);
            _users.RemoveAt(index);
            return Task.CompletedTask;
        }
    }

    public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task RevokeAsync(RefreshRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<NoteDto> GetNoteAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<NoteDto> SaveNoteAsync(int? id, NoteWriteRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            NoteSaves.Add((id, request));
            var now = DateTimeOffset.UtcNow;
            if (id is null)
            {
                var nextId = _notes.Count == 0 ? 1 : _notes.Max(n => n.Id) + 1;
                var ticketNo = _notes.Count == 0 ? 1 : _notes.Max(n => n.TicketNo) + 1;
                var created = new NoteDto(nextId, ticketNo, request.Text, request.Tag, "open", request.RemindAt, "none", now, now, false);
                _notes.Add(created);
                return Task.FromResult(created);
            }

            var index = _notes.FindIndex(n => n.Id == id.Value);
            if (index < 0) throw new ApiException(HttpStatusCode.NotFound, "Запись не найдена.");
            var updated = _notes[index] with
            {
                Text = request.Text,
                Tag = request.Tag,
                RemindAt = request.RemindAt,
                CbState = request.RemindAt is null ? "none" : "pending",
                UpdatedAt = now,
            };
            _notes[index] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task DeleteNoteAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class FakeNative : INativeNotifications
{
    private readonly object _lock = new();
    private readonly List<ReminderNotification> _shown = new();
    private readonly List<int> _soundVolumes = new();

    public int Calls
    {
        get
        {
            lock (_lock) return _shown.Count;
        }
    }

    public IReadOnlyList<ReminderNotification> Shown
    {
        get
        {
            lock (_lock) return _shown.ToList();
        }
    }

    public IReadOnlyList<int> SoundVolumes
    {
        get
        {
            lock (_lock) return _soundVolumes.ToList();
        }
    }

    public bool Throw { get; set; }

    public Task ShowReminderAsync(ReminderNotification notification)
    {
        lock (_lock) _shown.Add(notification);
        if (Throw) throw new InvalidOperationException("Нативное уведомление недоступно (фейк).");
        return Task.CompletedTask;
    }

    public void SetSoundVolume(int volumePercent)
    {
        lock (_lock) _soundVolumes.Add(volumePercent);
    }
}

/// <summary>Фейковое хранилище локальных настроек для диалога настроек (без файла и реестра).</summary>
internal sealed class FakeAppSettingsStore : IAppSettingsStore
{
    private readonly object _lock = new();
    private readonly List<AppSettings> _saved = new();
    private readonly List<int> _testVolumes = new();
    private AppSettings _current = new(true, true, false, true, 10);

    public IReadOnlyList<AppSettings> Saved
    {
        get
        {
            lock (_lock) return _saved.ToList();
        }
    }

    public IReadOnlyList<int> TestVolumes
    {
        get
        {
            lock (_lock) return _testVolumes.ToList();
        }
    }

    public bool FailSave { get; set; }

    public bool FailGet { get; set; }

    /// <summary>Тема из локального поля theme (как у настоящего AppSettingsStore); по умолчанию — как в системе.</summary>
    public string Theme { get; set; } = ThemePreference.System;

    /// <summary>Имитация AutostartApplyException из AppSettingsStore: settings.json записан, реестр — нет.</summary>
    public bool FailSaveWithAutostart { get; set; }

    /// <summary>Текст как в AppSettingsStore.AutostartRegistryFailureMessage.</summary>
    public const string AutostartFailureMessage = "Настройки сохранены, но автозапуск не применён: нет доступа к реестру.";

    public void Set(AppSettings settings)
    {
        lock (_lock)
            _current = settings;
    }

    public Task<AppSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (FailGet)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось загрузить настройки (фейк).");
            return Task.FromResult(_current);
        }
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (FailSave)
                throw new ApiException(HttpStatusCode.InternalServerError, "Не удалось сохранить настройки (фейк).");
            // Как настоящий AppSettingsStore: сначала файл и _current, затем применение автозапуска.
            _saved.Add(settings);
            _current = settings;
            if (FailSaveWithAutostart)
                throw new AutostartApplyException(AutostartFailureMessage);
            return Task.CompletedTask;
        }
    }

    public Task PlayTestSoundAsync(int volumePercent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
            _testVolumes.Add(volumePercent);
        return Task.CompletedTask;
    }
}

/// <summary>Минимальная сессия для проверки MainScreen без сети и ClientSession.</summary>
internal sealed class FakeSession : IClientSession
{
    public UserDto? User { get; set; }

    public bool IsAuthenticated { get; set; }

    public event Action? Changed;

    public void RaiseChanged() => Changed?.Invoke();

    public Task LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task LogoutAsync() => throw new NotSupportedException();
}

internal static class PlannerNotes
{
    public static readonly DateTimeOffset BaseNow = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    public static NoteDto Due(
        int id,
        DateTimeOffset remindAt,
        int? ticketNo = null,
        string cbState = "pending",
        string status = "open",
        string text = "Текст")
        => new(id, ticketNo ?? id, text, "oplata", status, remindAt, cbState,
            BaseNow.AddHours(-1), BaseNow.AddHours(-1), false);
}
