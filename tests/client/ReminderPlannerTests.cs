using System.Diagnostics;
using System.Reflection;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Приёмочные сценарии очереди напоминаний ReminderPlanner: порядок, дедупликация, snooze/done/missed,
/// устойчивость к сбоям API/нативного алерта, содержимое уведомления v0.2 и освобождение ресурсов (DisposeAsync).
/// Планировщик работает на реальном фоне (Task.Run), синхронизация — через ожидание наблюдаемых условий с таймаутом.
/// </summary>
public class ReminderPlannerTests
{
    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    [Fact]
    public async Task Due_pending_notes_are_queued_in_due_order_and_only_head_is_announced()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(3, now.AddMinutes(-1), ticketNo: 3),
            PlannerNotes.Due(1, now.AddMinutes(-3), ticketNo: 1),
            PlannerNotes.Due(2, now.AddMinutes(-2), ticketNo: 2),
            PlannerNotes.Due(4, now.AddMinutes(10), ticketNo: 4),
            PlannerNotes.Due(5, now.AddMinutes(-4), ticketNo: 5, cbState: "none"),
            PlannerNotes.Due(6, now.AddMinutes(-5), ticketNo: 6, status: "done"));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        var changed = 0;
        planner.Changed += () => Interlocked.Increment(ref changed);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 3 && Volatile.Read(ref changed) >= 1, "очередь из 3 просроченных перезвонов");
        Assert.Equal(1, planner.Current!.Id); // самые ранние RemindAt — первые
        Assert.Equal(1, native.Calls);        // алерт только для головы очереди

        var resolved1 = await planner.ResolveCurrentAsync("done");
        Assert.Equal(1, resolved1!.Id);
        Assert.Equal("done", resolved1.CbState);
        Assert.Equal(2, planner.Current!.Id);
        Assert.Equal(2, planner.QueueLength);
        Assert.Equal(2, native.Calls); // следующая голова анонсирована

        var resolved2 = await planner.ResolveCurrentAsync("missed");
        Assert.Equal(2, resolved2!.Id);
        Assert.Equal("missed", resolved2.CbState);
        Assert.Equal(3, planner.Current!.Id);
        Assert.Equal(1, planner.QueueLength);
        Assert.Equal(3, native.Calls);

        var resolved3 = await planner.ResolveCurrentAsync("done");
        Assert.Equal(3, resolved3!.Id);
        Assert.Null(planner.Current);
        Assert.Equal(0, planner.QueueLength);
        Assert.Equal(3, native.Calls); // пустая очередь — новых алертов нет

        Assert.Equal(
            new[] { (1, "done"), (2, "missed"), (3, "done") },
            api.ReminderCalls.Select(c => (c.Id, c.Request.Action)).ToArray());
    }

    [Fact]
    public async Task Native_notification_carries_ticket_number_and_snippet_without_subscriber()
    {
        var now = Now;
        var remindAt = now.AddMinutes(-1);
        var api = new FakeApi();
        api.SetNotes(PlannerNotes.Due(5, remindAt, ticketNo: 7, text: "  Первая строка\n\nвторая   строка "));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => native.Calls == 1, "нативное уведомление для головы очереди");

        var notification = Assert.Single(native.Shown);
        Assert.Equal("Перезвон", notification.Title);
        Assert.Equal(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Заявка № 7 · Первая строка вторая строка · {NoteFormat.FormatClock(remindAt)}"),
            notification.Body);
        // В уведомлении нет данных абонента (в v0.2 их нет и в DTO).
        Assert.DoesNotContain("Абонент", notification.Body);
        Assert.DoesNotContain("+7", notification.Body);
    }

    [Fact]
    public async Task Native_notification_truncates_long_text_and_omits_empty_snippet()
    {
        var now = Now;
        var firstDue = now.AddMinutes(-2);
        var secondDue = now.AddMinutes(-1);
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, firstDue, ticketNo: 11, text: new string('я', 100)),
            PlannerNotes.Due(2, secondDue, ticketNo: 12, text: "   "));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls == 1, "2 записи в очереди и 1 анонс");

        var first = native.Shown[0];
        Assert.Equal(
            $"Заявка № 11 · {new string('я', 59)}… · {NoteFormat.FormatClock(firstDue)}",
            first.Body);

        await planner.ResolveCurrentAsync("done");
        await Wait.UntilAsync(() => native.Calls == 2, "анонс второй головы очереди");

        var second = native.Shown[1];
        Assert.Equal("Перезвон", second.Title);
        // Пустой текст: без лишних разделителей « ·  · ».
        Assert.Equal($"Заявка № 12 · {NoteFormat.FormatClock(secondDue)}", second.Body);
    }

    [Fact]
    public async Task Repeated_refresh_does_not_duplicate_queue_or_reannounce()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2)),
            PlannerNotes.Due(2, now.AddMinutes(-1)));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls == 1, "2 записи в очереди и 1 анонс");

        for (var i = 0; i < 3; i++)
        {
            var expectedCalls = api.GetCalls + 1;
            planner.NotifyChanged();
            await Wait.UntilAsync(() => api.GetCalls >= expectedCalls, $"повторный опрос #{i + 1}");
        }

        await Task.Delay(100);
        Assert.Equal(2, planner.QueueLength);
        Assert.Equal(1, planner.Current!.Id);
        Assert.Equal(1, native.Calls);
    }

    [Fact]
    public async Task Snooze_removes_head_rearms_later_and_announces_next()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2), ticketNo: 101),
            PlannerNotes.Due(2, now.AddMinutes(-1), ticketNo: 102));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls == 1, "2 записи в очереди и 1 анонс");

        var snoozed = await planner.ResolveCurrentAsync("snooze");
        Assert.Equal(1, snoozed!.Id);
        Assert.Equal("pending", snoozed.CbState);
        Assert.NotNull(snoozed.RemindAt);
        Assert.True(snoozed.RemindAt > now.AddMinutes(4), "snooze должен перенести перезвон в будущее (≈ +5 минут)");
        Assert.Equal((1, "snooze"), (api.ReminderCalls.Single().Id, api.ReminderCalls.Single().Request.Action));
        Assert.Equal(2, planner.Current!.Id);
        Assert.Equal(1, planner.QueueLength);
        Assert.Equal(2, native.Calls); // B анонсирована сразу после снятия A

        // A перенесена в будущее: после фонового опроса остаётся pending, но не в очереди и не дублируется.
        var calls = api.GetCalls;
        planner.NotifyChanged();
        await Wait.UntilAsync(() => api.GetCalls > calls, "опрос после snooze");
        await Task.Delay(100);
        Assert.Equal(1, planner.QueueLength);
        Assert.Equal(2, planner.Current!.Id);
        Assert.Equal(2, native.Calls);

        // Срок A наступил (эмулируем, сдвинув RemindAt в прошлое): A возвращается в очередь,
        // но повторно не анонсируется, пока голова — уже анонсированная B.
        api.SetNotes(
            PlannerNotes.Due(1, Now.AddSeconds(-5), ticketNo: 101),
            PlannerNotes.Due(2, now.AddMinutes(-1), ticketNo: 102));
        calls = api.GetCalls;
        planner.NotifyChanged();
        await Wait.UntilAsync(() => planner.QueueLength == 2, "A снова в очереди после наступления срока");
        Assert.Equal(2, planner.Current!.Id);
        Assert.Equal(2, native.Calls);

        var doneB = await planner.ResolveCurrentAsync("done");
        Assert.Equal(2, doneB!.Id);
        Assert.Equal(1, planner.Current!.Id);
        Assert.Equal(3, native.Calls); // теперь анонсируется A
        Assert.Contains("Заявка № 101", native.Shown[2].Body);
    }

    [Fact]
    public async Task Note_resolved_externally_is_removed_from_queue_and_next_is_announced()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2)),
            PlannerNotes.Due(2, now.AddMinutes(-1)));
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls == 1, "2 записи в очереди и 1 анонс");

        // Заметку 1 закрыли в другом месте (например, с другого рабочего места) — она больше не pending.
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2), status: "done", cbState: "none"),
            PlannerNotes.Due(2, now.AddMinutes(-1)));
        var calls = api.GetCalls;
        planner.NotifyChanged();

        await Wait.UntilAsync(() => planner.QueueLength == 1, "удаление неактуальной заметки из очереди");
        Assert.Equal(2, planner.Current!.Id);
        Assert.True(api.GetCalls > calls);
        await Wait.UntilAsync(() => native.Calls == 2, "анонс новой головы очереди");
        Assert.Equal(2, native.Calls);
    }

    [Fact]
    public async Task Resolve_when_queue_empty_returns_null_without_api_or_native_calls()
    {
        var api = new FakeApi();
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);

        Assert.Null(await planner.ResolveCurrentAsync("done"));

        Assert.Empty(api.ReminderCalls);
        Assert.Equal(0, native.Calls);
        Assert.Equal(0, planner.QueueLength);
        Assert.Null(planner.Current);
    }

    [Fact]
    public async Task Native_alert_failure_does_not_break_queue_or_resolution()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2)),
            PlannerNotes.Due(2, now.AddMinutes(-1)));
        var native = new FakeNative { Throw = true };
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls >= 1, "очередь собрана несмотря на сбой нативного алерта");

        var resolved = await planner.ResolveCurrentAsync("done");
        Assert.Equal(1, resolved!.Id);
        Assert.Equal(2, planner.Current!.Id);
        await Wait.UntilAsync(() => native.Calls == 2, "попытка алерта для следующей головы");
        Assert.Equal(2, native.Calls);
    }

    [Fact]
    public async Task Refresh_error_does_not_kill_loop_and_next_signal_recovers()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(PlannerNotes.Due(1, now.AddMinutes(-1)));
        api.FailNextGetCalls(1);
        var native = new FakeNative();
        await using var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => api.GetCalls >= 1, "первый (падающий) опрос API");
        Assert.Equal(0, planner.QueueLength);

        planner.NotifyChanged(); // цикл не умер после исключения: следующий сигнал поднимает новый опрос
        await Wait.UntilAsync(() => planner.QueueLength == 1, "восстановление после ошибки API");
        Assert.Equal(1, planner.Current!.Id);
    }

    [Fact]
    public async Task DisposeAsync_clears_queue_stops_loop_and_ignores_later_calls()
    {
        var now = Now;
        var api = new FakeApi();
        api.SetNotes(
            PlannerNotes.Due(1, now.AddMinutes(-2)),
            PlannerNotes.Due(2, now.AddMinutes(-1)));
        var native = new FakeNative();
        var planner = new ReminderPlanner(api, native);
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 2 && native.Calls == 1, "2 записи в очереди");

        await planner.DisposeAsync();

        Assert.Equal(0, planner.QueueLength);
        Assert.Null(planner.Current);

        var callsAfterDispose = api.GetCalls;
        planner.NotifyChanged();
        Assert.Null(await planner.ResolveCurrentAsync("done")); // dispose → null без обращения к API
        await Task.Delay(150);
        Assert.Equal(callsAfterDispose, api.GetCalls);
        Assert.Empty(api.ReminderCalls);

        await planner.DisposeAsync(); // повторный вызов идемпотентен
        Assert.Equal(0, planner.QueueLength);
    }

    [Fact]
    public async Task DisposeAsync_during_inflight_poll_cancels_loop_and_completes_quickly()
    {
        var api = new FakeApi();
        api.SetNotes(PlannerNotes.Due(1, Now.AddMinutes(-1)));
        var native = new FakeNative();
        var planner = new ReminderPlanner(api, native);
        var (started, release) = api.BlockNextGet();

        planner.Start();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var stopwatch = Stopwatch.StartNew();
        var disposeTask = planner.DisposeAsync().AsTask();
        var completed = await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(3)));
        stopwatch.Stop();
        release.TrySetResult();

        Assert.Same(disposeTask, completed); // DisposeAsync не ждёт 2-секундный таймаут: опрос отменяется по ct
        await disposeTask;
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(1500), $"DisposeAsync занял {stopwatch.ElapsedMilliseconds} мс");
        Assert.Equal(0, planner.QueueLength);
        Assert.Null(planner.Current);
        Assert.Equal(0, native.Calls);
    }

    private static T PrivateField<T>(ReminderPlanner planner, string name)
    {
        var field = typeof(ReminderPlanner).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return Assert.IsType<T>(field!.GetValue(planner));
    }

    private static void AssertSemaphoresDisposed(ReminderPlanner planner)
    {
        Assert.Throws<ObjectDisposedException>(() => PrivateField<SemaphoreSlim>(planner, "_wake").Release());
        Assert.Throws<ObjectDisposedException>(() => PrivateField<SemaphoreSlim>(planner, "_gate").Release());
        Assert.Throws<ObjectDisposedException>(() => _ = PrivateField<CancellationTokenSource>(planner, "_cts").Token);
    }

    [Fact]
    public async Task DisposeAsync_without_start_disposes_semaphores_and_cts()
    {
        var planner = new ReminderPlanner(new FakeApi(), new FakeNative());

        await planner.DisposeAsync();

        AssertSemaphoresDisposed(planner);
        await planner.DisposeAsync(); // повторный вызов идемпотентен
        AssertSemaphoresDisposed(planner);
    }

    [Fact]
    public async Task DisposeAsync_after_started_loop_disposes_semaphores_and_cts()
    {
        var api = new FakeApi();
        api.SetNotes(PlannerNotes.Due(1, Now.AddMinutes(-1)));
        var planner = new ReminderPlanner(api, new FakeNative());
        planner.Start();

        await Wait.UntilAsync(() => planner.QueueLength == 1, "первый опрос и очередь");
        await planner.DisposeAsync();

        AssertSemaphoresDisposed(planner);
    }

    [Fact]
    public async Task DisposeAsync_during_inflight_ResolveCurrent_disposes_semaphores_only_when_resolver_finishes()
    {
        var api = new FakeApi();
        api.SetNotes(PlannerNotes.Due(1, Now.AddMinutes(-1)));
        var planner = new ReminderPlanner(api, new FakeNative());
        planner.Start();
        await Wait.UntilAsync(() => planner.QueueLength == 1, "очередь для резолвера");

        var (started, release) = api.BlockNextReminderUpdate();
        var resolveTask = planner.ResolveCurrentAsync("done");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var disposeTask = planner.DisposeAsync().AsTask();
        var finished = await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(disposeTask, finished); // цикл отменяется быстро, а резолвер ещё держит _gate

        // Пока ResolveCurrentAsync не завершился, семафоры живы: Release() в его finally не должен бросать.
        var gate = PrivateField<SemaphoreSlim>(planner, "_gate");
        release.TrySetResult();

        var result = await resolveTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
        Assert.Equal("done", result!.CbState);

        // После завершения последнего резолвера ресурсы освобождены.
        Assert.Throws<ObjectDisposedException>(() => gate.Release());
        AssertSemaphoresDisposed(planner);
    }
}
