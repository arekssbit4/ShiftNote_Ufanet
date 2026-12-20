using System.Collections.Concurrent;
using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

/// <summary>
/// P3-1: UiDispatcher не выполняет действие в чужом потоке. При созданном хэндле — маршалинг
/// в UI-поток через BeginInvoke, до создания хэндла — очередь до HandleCreated, после Dispose —
/// ошибка/пропуск. Без привязанного окна (headless-тесты) сохраняется синхронное поведение.
/// </summary>
public sealed class UiDispatcherTests
{
    [Fact]
    public void Post_WithoutAttachedTarget_RunsSynchronously()
    {
        var dispatcher = new UiDispatcher();
        var ran = false;

        dispatcher.Post(() => ran = true);

        Assert.True(ran);
    }

    [Fact]
    public async Task RunAsync_WithoutAttachedTarget_RunsInlineAndReturnsResult()
    {
        var dispatcher = new UiDispatcher();
        var callerThreadId = Environment.CurrentManagedThreadId;

        var threadId = await dispatcher.RunAsync<int>(() => Task.FromResult(Environment.CurrentManagedThreadId));

        Assert.Equal(callerThreadId, threadId);
    }

    [Fact]
    public async Task Post_WithHandle_FromBackgroundThread_ExecutesOnUiThread()
    {
        using var host = new UiThreadHost(createHandle: true);
        var called = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callerThreadId = Environment.CurrentManagedThreadId;

        host.Dispatcher.Post(() => called.TrySetResult(Environment.CurrentManagedThreadId));

        var threadId = await called.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(host.UiThreadId, threadId);
        Assert.NotEqual(callerThreadId, threadId);
    }

    [Fact]
    public async Task Post_BeforeHandleCreated_IsQueued_AndRunsOnUiThreadAfterHandleCreated()
    {
        using var host = new UiThreadHost(createHandle: false);
        var called = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callerThreadId = Environment.CurrentManagedThreadId;

        host.Dispatcher.Post(() => called.TrySetResult(Environment.CurrentManagedThreadId));

        // Пока хэндла нет, InvokeRequired недостоверен: действие не должно выполниться в вызывающем потоке
        await Task.Delay(150);
        Assert.False(called.Task.IsCompleted);

        host.CreateHandleOnUiThread();

        var threadId = await called.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(host.UiThreadId, threadId);
        Assert.NotEqual(callerThreadId, threadId);
    }

    [Fact]
    public async Task RunAsync_WithHandle_FromBackgroundThread_ExecutesOnUiThread()
    {
        using var host = new UiThreadHost(createHandle: true);
        var callerThreadId = Environment.CurrentManagedThreadId;
        int? executedOn = null;

        await host.Dispatcher.RunAsync(() => executedOn = Environment.CurrentManagedThreadId)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(host.UiThreadId, executedOn);
        Assert.NotEqual(callerThreadId, executedOn);
    }

    [Fact]
    public async Task RunAsyncGeneric_WithHandle_FromBackgroundThread_ReturnsResultFromUiThread()
    {
        using var host = new UiThreadHost(createHandle: true);

        var threadId = await host.Dispatcher
            .RunAsync<int>(() => Task.FromResult(Environment.CurrentManagedThreadId))
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(host.UiThreadId, threadId);
    }

    [Fact]
    public async Task RunAsync_BeforeHandleCreated_IsQueued_AndCompletesAfterHandleCreated()
    {
        using var host = new UiThreadHost(createHandle: false);

        var task = host.Dispatcher.RunAsync(() => { });
        await Task.Delay(150);
        Assert.False(task.IsCompleted);

        host.CreateHandleOnUiThread();

        await task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Post_AfterTargetDisposed_DoesNotExecuteAction()
    {
        using var host = new UiThreadHost(createHandle: true);
        host.DisposeControlOnUiThread();
        await WaitUntilAsync(() => host.Dispatcher.Target!.IsDisposed);
        var executed = false;

        host.Dispatcher.Post(() => executed = true);
        await Task.Delay(100);

        Assert.False(executed);
    }

    [Fact]
    public async Task RunAsync_AfterTargetDisposed_FaultsWithObjectDisposed()
    {
        using var host = new UiThreadHost(createHandle: true);
        host.DisposeControlOnUiThread();
        await WaitUntilAsync(() => host.Dispatcher.Target!.IsDisposed);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => host.Dispatcher.RunAsync(() => { }));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Условие не выполнилось за отведённое время.");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Отдельный STA-поток с WinForms Control и простым циклом обработки сообщений:
    /// позволяет проверить реальный BeginInvoke без показанного окна.
    /// </summary>
    private sealed class UiThreadHost : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new();
        private readonly ConcurrentQueue<Action> _commands = new();
        private Control? _control;
        private Exception? _startupError;
        private volatile bool _stop;

        public UiThreadHost(bool createHandle)
        {
            Dispatcher = new UiDispatcher();
            _thread = new Thread(() => Run(createHandle))
            {
                IsBackground = true,
                Name = "UiDispatcherTests UI"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();

            if (!_ready.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("UI-поток теста не запустился.");
            if (_startupError is not null)
                throw new InvalidOperationException("UI-поток теста упал при запуске.", _startupError);
        }

        public UiDispatcher Dispatcher { get; }

        public int UiThreadId { get; private set; }

        public void CreateHandleOnUiThread() => InvokeOnUiThread(() => _ = _control!.Handle);

        public void DisposeControlOnUiThread() => InvokeOnUiThread(() => _control!.Dispose());

        private void InvokeOnUiThread(Action action)
        {
            // До создания хэндла BeginInvoke недоступен, поэтому команды UI-потоку идут через очередь,
            // которую разбирает цикл обработки сообщений в Run
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _commands.Enqueue(() =>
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
            });
            completion.Task.GetAwaiter().GetResult();
        }

        private void Run(bool createHandle)
        {
            try
            {
                UiThreadId = Environment.CurrentManagedThreadId;
                _control = new Control();
                Dispatcher.Attach(_control);
                if (createHandle)
                    _ = _control.Handle;
                _ready.Set();

                while (!_stop || !_commands.IsEmpty)
                {
                    while (_commands.TryDequeue(out var command))
                        command();
                    Application.DoEvents();
                    Thread.Sleep(1);
                }

                _control.Dispose();
            }
            catch (Exception ex)
            {
                _startupError = ex;
                _ready.Set();
            }
        }

        public void Dispose()
        {
            _stop = true;
            if (_thread.IsAlive)
                _thread.Join(TimeSpan.FromSeconds(5));
            _ready.Dispose();
        }
    }
}
