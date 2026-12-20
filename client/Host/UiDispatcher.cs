namespace ShiftNote.Client;

/// <summary>
/// Маршалит вызовы из фоновых потоков в UI-поток WinForms-окна.
/// Действие не выполняется в чужом потоке: при созданном хэндле — через
/// <see cref="Control.BeginInvoke(Delegate)"/> (или сразу, если вызов уже в UI-потоке),
/// до создания хэндла — ставится в очередь и выполняется после <see cref="Control.HandleCreated"/>.
/// Если окно ещё не привязано (<see cref="Attach"/> не вызывался — headless-тесты без WinForms),
/// действие выполняется синхронно в вызывающем потоке.
/// </summary>
public sealed class UiDispatcher
{
    private readonly object _gate = new();
    private readonly Queue<PendingItem> _pending = new();
    private Control? _target;

    public Control? Target => Volatile.Read(ref _target);

    public void Attach(Control target)
    {
        ArgumentNullException.ThrowIfNull(target);

        lock (_gate)
        {
            if (ReferenceEquals(_target, target))
                return;

            if (_target is not null)
            {
                _target.HandleCreated -= OnHandleCreated;
                _target.Disposed -= OnTargetDisposed;
            }

            _target = target;
            target.HandleCreated += OnHandleCreated;
            target.Disposed += OnTargetDisposed;
        }

        // Хэндл мог быть создан до Attach — тогда сразу отправляем накопленную очередь
        if (target.IsHandleCreated)
            FlushPending(target);
    }

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var target = Target;
        if (target is null)
        {
            // Окно не привязано (headless-режим): UI-потока нет, выполняем как раньше синхронно
            action();
            return;
        }

        if (target.IsDisposed)
            return; // окно закрыто — обновлять нечего

        if (!target.IsHandleCreated)
        {
            // Пока хэндл не создан, Control.InvokeRequired всегда false, поэтому выполнять действие
            // в вызывающем (возможно, фоновом) потоке нельзя — ставим в очередь до HandleCreated.
            Enqueue(new PendingItem(action, Fail: null));
            return;
        }

        if (!target.InvokeRequired)
        {
            // Уже в UI-потоке (InvokeRequired достоверен только при созданном хэндле)
            action();
            return;
        }

        try
        {
            target.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Окно закрывается между проверкой и BeginInvoke: в чужом потоке не выполняем,
            // для Post потеря уведомления при закрытии безопасна
        }
    }

    public Task RunAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var target = Target;
        if (target is null)
        {
            action();
            return Task.CompletedTask;
        }

        if (target.IsDisposed)
            return Task.FromException(new ObjectDisposedException(nameof(Control)));

        if (!target.IsHandleCreated)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(
                new PendingItem(() => ExecuteAndComplete(action, completion), ex => completion.TrySetException(ex)));
            return completion.Task;
        }

        if (!target.InvokeRequired)
        {
            action();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            target.BeginInvoke(new Action(() => ExecuteAndComplete(action, tcs)));
        }
        catch (InvalidOperationException ex)
        {
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    public Task<T> RunAsync<T>(Func<Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var target = Target;
        if (target is null)
            return action();

        if (target.IsDisposed)
            return Task.FromException<T>(new ObjectDisposedException(nameof(Control)));

        if (!target.IsHandleCreated)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(
                new PendingItem(() => _ = ExecuteAndCompleteAsync(action, completion), ex => completion.TrySetException(ex)));
            return completion.Task;
        }

        if (!target.InvokeRequired)
            return action();

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            target.BeginInvoke(new Action(() => _ = ExecuteAndCompleteAsync(action, tcs)));
        }
        catch (InvalidOperationException ex)
        {
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    private void Enqueue(PendingItem item)
    {
        lock (_gate)
            _pending.Enqueue(item);

        // Хэндл мог появиться между проверкой в вызывающем коде и постановкой в очередь
        var target = Target;
        if (target is not null && !target.IsDisposed && target.IsHandleCreated)
            FlushPending(target);
    }

    private void OnHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Control target)
            FlushPending(target);
    }

    private void OnTargetDisposed(object? sender, EventArgs e)
    {
        List<PendingItem> items;
        lock (_gate)
        {
            if (_target is not null)
            {
                _target.HandleCreated -= OnHandleCreated;
                _target.Disposed -= OnTargetDisposed;
            }

            items = new List<PendingItem>(_pending);
            _pending.Clear();
        }

        // Очередь до создания хэндла уже не выполнится — завершаем ожидающие задачи ошибкой
        foreach (var item in items)
            item.Fail?.Invoke(new ObjectDisposedException(nameof(Control)));
    }

    private void FlushPending(Control target)
    {
        while (true)
        {
            PendingItem item;
            lock (_gate)
            {
                if (_pending.Count == 0)
                    return;
                item = _pending.Dequeue();
            }

            if (target.IsDisposed || !target.IsHandleCreated)
            {
                item.Fail?.Invoke(new ObjectDisposedException(nameof(Control)));
                continue;
            }

            try
            {
                // BeginInvoke (а не прямой вызов) — чтобы не выполнять пользовательский код
                // внутри обработчика HandleCreated и дождаться штатной очереди сообщений
                target.BeginInvoke(item.Run);
            }
            catch (InvalidOperationException ex)
            {
                item.Fail?.Invoke(ex);
            }
        }
    }

    private static void ExecuteAndComplete(Action action, TaskCompletionSource completion)
    {
        try
        {
            action();
            completion.TrySetResult();
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
    }

    private static async Task ExecuteAndCompleteAsync<T>(Func<Task<T>> action, TaskCompletionSource<T> completion)
    {
        try
        {
            completion.TrySetResult(await action());
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
    }

    private sealed record PendingItem(Action Run, Action<Exception>? Fail);
}
