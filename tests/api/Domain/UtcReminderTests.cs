using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

/// <summary>UTC-границы напоминаний: смещения времени, граница overdue и нормализация перед записью в MySQL.</summary>
public class UtcReminderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static NoteWriteRequest Request(DateTimeOffset? remindAt) =>
        new("Текст", "oplata", remindAt);

    private static Note NewNote() => new() { Id = 1, OwnerId = 7, Status = "open", CbState = CallbackStates.None };

    [Fact]
    public void ValidateWrite_rejects_remind_that_is_future_on_wall_clock_but_past_in_utc()
    {
        // Настенное время 14:30 (+03:00) «больше» 12:00 UTC, но фактический момент — 11:30 UTC, т.е. в прошлом.
        var remindAt = new DateTimeOffset(2026, 12, 18, 14, 30, 0, TimeSpan.FromHours(3));

        var errors = NoteRules.ValidateWrite(Request(remindAt), null, [], Now);

        Assert.Contains("remindAt", errors.Keys);
    }

    [Fact]
    public void ValidateWrite_accepts_future_instant_with_nonzero_offset()
    {
        // 15:30 (+03:00) = 12:30 UTC — в будущем относительно Now.
        var remindAt = new DateTimeOffset(2026, 12, 18, 15, 30, 0, TimeSpan.FromHours(3));

        Assert.Empty(NoteRules.ValidateWrite(Request(remindAt), null, [], Now));
    }

    [Fact]
    public void ApplyCreate_normalizes_offset_remind_to_utc_and_marks_pending()
    {
        var note = NewNote();
        var remindAt = new DateTimeOffset(2026, 12, 18, 17, 15, 0, TimeSpan.FromHours(5)); // 12:15 UTC

        NoteRules.ApplyCreate(note, Request(remindAt), NoteTags.Oplata, Now);

        Assert.Equal(new DateTime(2026, 12, 18, 12, 15, 0, DateTimeKind.Utc), note.RemindAt);
        Assert.Equal(DateTimeKind.Utc, note.RemindAt!.Value.Kind);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.Equal(Now.UtcDateTime, note.UpdatedAt);
    }

    [Fact]
    public void ValidateReminder_set_rejects_offset_time_that_is_past_in_utc()
    {
        var note = NewNote();
        var pastWithOffset = new DateTimeOffset(2026, 12, 18, 14, 30, 0, TimeSpan.FromHours(3)); // 11:30 UTC

        Assert.Contains("remindAt", NoteRules.ValidateReminder(note, new ReminderRequest("set", pastWithOffset), Now).Keys);
    }

    [Fact]
    public void ApplyReminder_set_stores_utc_ticks_for_offset_time()
    {
        var note = NewNote();
        var futureWithOffset = new DateTimeOffset(2026, 12, 18, 17, 0, 0, TimeSpan.FromHours(5)); // 12:00 UTC == Now; берём +1 мин
        var request = new ReminderRequest("set", futureWithOffset.AddMinutes(1));

        Assert.Empty(NoteRules.ValidateReminder(note, request, Now));
        NoteRules.ApplyReminder(note, request, Now);

        Assert.Equal(new DateTime(2026, 12, 18, 12, 1, 0, DateTimeKind.Utc), note.RemindAt);
        Assert.Equal(DateTimeKind.Utc, note.RemindAt!.Value.Kind);
    }

    [Fact]
    public void IsOverdue_boundary_is_strict_and_kind_agnostic()
    {
        // Ровно now — ещё не просрочено; на 1 тик раньше — уже просрочено.
        Assert.False(NoteRules.IsOverdue(CallbackStates.Pending, Now.UtcDateTime, Now));
        Assert.True(NoteRules.IsOverdue(CallbackStates.Pending, Now.AddTicks(-1).UtcDateTime, Now));

        // MySQL DATETIME возвращает DateTimeKind.Unspecified с UTC-тиками — overdue должен считаться так же.
        var fromMySql = DateTime.SpecifyKind(Now.AddMinutes(-1).UtcDateTime, DateTimeKind.Unspecified);
        Assert.True(NoteRules.IsOverdue(CallbackStates.Pending, fromMySql, Now));
    }

    [Fact]
    public void UtcTime_returns_zero_offset_for_mysql_kinds()
    {
        var unspecified = new DateTime(2026, 12, 18, 23, 59, 59, DateTimeKind.Unspecified);

        var result = UtcTime.ToOffset(unspecified);

        Assert.Equal(TimeSpan.Zero, result.Offset);
        Assert.Equal(new DateTime(2026, 12, 18, 23, 59, 59), result.UtcDateTime);
    }
}
