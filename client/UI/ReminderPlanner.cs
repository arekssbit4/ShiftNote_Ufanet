using System.Globalization;
using ShiftNote.Shared;

namespace ShiftNote.UI;

public sealed class ReminderPlanner : IAsyncDisposable
{
    private static readonly TimeSpan MaxIdle = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);

    private readonly IShiftNoteApi _api;
    private readonly INativeNotifications _native;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _lock = new();
    private readonly Dictionary<int, NoteDto> _pending = new();
    private readonly HashSet<string> _alerted = new();
    private readonly Queue<QueueItem> _queue = new();
    private Task? _loop;
    private bool _disposed;
    private bool _loopCompleted;
    private bool _resourcesDisposed;
    private int _activeResolvers;

    private sealed class QueueItem
    {
        public QueueItem(NoteDto note)
        {
            Note = note;
            Key = KeyOf(note);
        }

        public NoteDto Note { get; set; }
        public string Key { get; }
        public bool Announced { get; set; }
    }

    public ReminderPlanner(IShiftNoteApi api, INativeNotifications native)
    {
        _api = api;
        _native = native;
    }

    public event Action? Changed;

    public NoteDto? Current
    {
        get
        {
            lock (_lock) return _queue.Count > 0 ? _queue.Peek().Note : null;
        }
    }

    public int QueueLength
    {
        get
        {
            lock (_lock) return _queue.Count;
        }
    }

    public void Start()
    {
        if (_loop is not null || _disposed) return;
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public void NotifyChanged()
    {
        if (_disposed) return;
        ReleaseWake();
    }

    private void ReleaseWake()
    {
        try
        {
            if (_wake.CurrentCount != 0) return;
            _wake.Release();
        }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    public async Task<NoteDto?> ResolveCurrentAsync(string action)
    {
        lock (_lock)
        {
            if (_disposed) return null;
            _activeResolvers++;
        }

        try
        {
            CancellationToken ct;
            try
            {
                ct = _cts.Token;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                NoteDto? head;
                lock (_lock)
                {
                    if (_disposed) return null;
                    head = _queue.Count > 0 ? _queue.Peek().Note : null;
                }
                if (head is null) return null;

                var updated = await _api.UpdateReminderAsync(head.Id, new ReminderRequest(action), ct).ConfigureAwait(false);

                QueueItem? surfaced = null;
                lock (_lock)
                {
                    // выход мог случиться, пока ждали API: не воскрешаем очередь и не трогаем состояние после dispose
                    if (_disposed) return updated;

                    var oldKey = KeyOf(head);
                    if (_queue.Count > 0 && _queue.Peek().Key == oldKey) _queue.Dequeue();
                    _alerted.Remove(oldKey);
                    if (NoteFormat.IsPending(updated)) _pending[updated.Id] = updated;
                    else _pending.Remove(updated.Id);
                    if (_queue.Count > 0 && !_queue.Peek().Announced)
                    {
                        _queue.Peek().Announced = true;
                        surfaced = _queue.Peek();
                    }
                }

                await AnnounceAsync(surfaced).ConfigureAwait(false);
                RaiseChanged();
                return updated;
            }
            finally
            {
                _gate.Release();
                if (!_disposed) ReleaseWake();
            }
        }
        finally
        {
            lock (_lock)
                _activeResolvers--;
            TryDisposeResources();
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var wakeTask = _wake.WaitAsync(ct);
            while (!ct.IsCancellationRequested)
            {
                TimeSpan delay;
                try
                {
                    await _gate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        await RefreshCoreAsync(ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        _gate.Release();
                    }
                    delay = ComputeDelay();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    delay = RetryDelay;
                }

                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var delayTask = Task.Delay(delay, delayCts.Token);
                var completed = await Task.WhenAny(delayTask, wakeTask).ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;
                if (completed == wakeTask)
                {
                    delayCts.Cancel();
                    wakeTask = _wake.WaitAsync(ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            lock (_lock)
                _loopCompleted = true;
            TryDisposeResources();
        }
    }

    private async Task RefreshCoreAsync(CancellationToken ct)
    {
        var all = await _api.GetNotesAsync(new NotesQuery(), ct).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;

        QueueItem? surfaced = null;
        var changed = false;

        lock (_lock)
        {
            if (_disposed) return;

            var pendingByKey = new Dictionary<string, NoteDto>();
            foreach (var note in all)
            {
                if (NoteFormat.IsPending(note)) pendingByKey[KeyOf(note)] = note;
            }

            _pending.Clear();
            foreach (var note in pendingByKey.Values) _pending[note.Id] = note;

            _alerted.RemoveWhere(key => !pendingByKey.ContainsKey(key));

            if (_queue.Count > 0)
            {
                var kept = new List<QueueItem>(_queue.Count);
                foreach (var item in _queue)
                {
                    if (pendingByKey.TryGetValue(item.Key, out var fresh))
                    {
                        item.Note = fresh;
                        kept.Add(item);
                    }
                    else
                    {
                        changed = true;
                    }
                }
                if (kept.Count != _queue.Count)
                {
                    _queue.Clear();
                    foreach (var item in kept) _queue.Enqueue(item);
                }
            }

            foreach (var note in pendingByKey.Values.OrderBy(n => n.RemindAt).ThenBy(n => n.Id))
            {
                if (note.RemindAt is not { } due || due > now) continue;
                var key = KeyOf(note);
                if (!_alerted.Add(key)) continue;
                _queue.Enqueue(new QueueItem(note));
                changed = true;
            }

            if (_queue.Count > 0 && !_queue.Peek().Announced)
            {
                _queue.Peek().Announced = true;
                surfaced = _queue.Peek();
                changed = true;
            }
        }

        await AnnounceAsync(surfaced).ConfigureAwait(false);
        if (changed) RaiseChanged();
    }

    // Нативный алерт стартует под тем же lock, что и Dispose: после _disposed = true новый звук уже не запустить.
    private Task AnnounceAsync(QueueItem? item)
    {
        if (item is null) return Task.CompletedTask;
        Task task;
        lock (_lock)
        {
            if (_disposed) return Task.CompletedTask;
            try
            {
                task = _native.ShowReminderAsync(BuildNotification(item.Note));
            }
            catch
            {
                return Task.CompletedTask;
            }
        }
        return AwaitNativeAsync(task);
    }

    private static ReminderNotification BuildNotification(NoteDto note)
    {
        var body = NoteFormat.TicketLabel(note.TicketNo);
        var snippet = NoteFormat.TextSnippet(note.Text);
        if (snippet.Length > 0) body += $" · {snippet}";
        if (note.RemindAt is { } due) body += $" · {NoteFormat.FormatClock(due)}";
        return new ReminderNotification("Перезвон", body);
    }

    private static async Task AwaitNativeAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
            // нативный алерт не должен ломать очередь попапа
        }
    }

    private void RaiseChanged()
    {
        Action? handler;
        lock (_lock)
        {
            if (_disposed) return;
            handler = Changed;
        }
        handler?.Invoke();
    }

    private TimeSpan ComputeDelay()
    {
        lock (_lock)
        {
            if (_disposed) return MaxIdle;

            var queued = new HashSet<string>();
            foreach (var item in _queue) queued.Add(item.Key);

            DateTimeOffset? soonest = null;
            foreach (var note in _pending.Values)
            {
                if (note.RemindAt is not { } due || queued.Contains(KeyOf(note))) continue;
                if (soonest is null || due < soonest) soonest = due;
            }

            if (soonest is null) return MaxIdle;
            var delay = soonest.Value - DateTimeOffset.UtcNow;
            if (delay <= TimeSpan.Zero) return TimeSpan.Zero;
            return delay < MaxIdle ? delay : MaxIdle;
        }
    }

    private static string KeyOf(NoteDto note) => KeyOf(note.Id, note.RemindAt ?? default);

    private static string KeyOf(int id, DateTimeOffset remindAt) =>
        string.Create(CultureInfo.InvariantCulture, $"{id}@{remindAt.UtcTicks}");

    public async ValueTask DisposeAsync()
    {
        bool alreadyDisposed;
        lock (_lock)
        {
            alreadyDisposed = _disposed;
            if (!alreadyDisposed)
            {
                _disposed = true;
                Changed = null;
            }
        }

        if (alreadyDisposed)
        {
            TryDisposeResources();
            return;
        }

        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }

        var loop = _loop;
        if (loop is not null)
        {
            await Task.WhenAny(loop, Task.Delay(DisposeWait)).ConfigureAwait(false);
        }
        else
        {
            lock (_lock)
                _loopCompleted = true;
        }

        lock (_lock)
        {
            _pending.Clear();
            _alerted.Clear();
            _queue.Clear();
        }

        // Семафоры и CTS освобождаются только когда цикл завершён и нет активных ResolveCurrentAsync:
        // иначе Release()/WaitAsync() в чужом finally получили бы ObjectDisposedException.
        // Если цикл ещё ждёт ответ API, игнорирующий отмену, освобождение произойдёт из его finally.
        TryDisposeResources();
    }

    private void TryDisposeResources()
    {
        bool dispose;
        lock (_lock)
        {
            dispose = _disposed && _loopCompleted && _activeResolvers == 0 && !_resourcesDisposed;
            if (dispose)
                _resourcesDisposed = true;
        }

        if (!dispose)
            return;

        try { _wake.Dispose(); }
        catch (ObjectDisposedException) { }
        try { _gate.Dispose(); }
        catch (ObjectDisposedException) { }
        try { _cts.Dispose(); }
        catch (ObjectDisposedException) { }
    }
}
