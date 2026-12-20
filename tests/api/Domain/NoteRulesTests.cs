using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

public class NoteRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static NoteWriteRequest ValidRequest(
        string text = " Перезвонить после перезагрузки ",
        string tag = " oplata ",
        DateTimeOffset? remindAt = null) =>
        new(text, tag, remindAt);

    private static Note ExistingNote(
        string status = "open",
        string cbState = "none",
        DateTime? remindAt = null,
        string tag = NoteTags.Oplata) => new()
    {
        Id = 1,
        OwnerId = 7,
        TicketNo = 5,
        Text = "Текст",
        Tag = tag,
        Status = status,
        CbState = cbState,
        RemindAt = remindAt,
        CreatedAt = Now.AddDays(-1).UtcDateTime,
        UpdatedAt = Now.AddDays(-1).UtcDateTime
    };

    [Fact]
    public void Valid_open_note_without_reminder_has_no_errors()
    {
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(), null, [], Now));
    }

    [Fact]
    public void Null_request_reports_body_error()
    {
        Assert.True(NoteRules.ValidateWrite(null, null, [], Now).ContainsKey("body"));
        Assert.True(NoteRules.ValidateStatus(null).ContainsKey("body"));
        Assert.True(NoteRules.ValidateReminder(ExistingNote(), null, Now).ContainsKey("body"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateWrite_rejects_empty_text(string text)
    {
        Assert.Contains("text", NoteRules.ValidateWrite(ValidRequest(text: text), null, [], Now).Keys);
    }

    [Fact]
    public void ValidateWrite_checks_text_limit()
    {
        var errors = NoteRules.ValidateWrite(ValidRequest(text: new string('x', 4001)), null, [], Now);

        Assert.Contains("text", errors.Keys);
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(text: new string('x', 4000)), null, [], Now));
    }

    [Theory]
    [InlineData(" oplata ")]
    [InlineData("AVARIA")]
    [InlineData("nastroika")]
    [InlineData("zhaloba")]
    [InlineData("drugoe")]
    public void ValidateWrite_accepts_system_tags_case_insensitively(string tag)
    {
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(tag: tag), null, [], Now));
    }

    [Fact]
    public void ValidateWrite_accepts_owner_custom_tag_and_canonicalizes_its_name()
    {
        var ownerTags = new[] { "VIP", "Срочно" };

        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(tag: " vip "), null, ownerTags, Now));
        Assert.Equal("VIP", NoteTags.Resolve(" vip ", ownerTags));
        Assert.Equal("Срочно", NoteTags.Resolve("срочно", ownerTags));
        Assert.Equal("oplata", NoteTags.Resolve(" OPLATA ", ownerTags));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("other")]
    [InlineData("VIP")]
    public void ValidateWrite_rejects_unknown_or_empty_tag(string tag)
    {
        var errors = NoteRules.ValidateWrite(ValidRequest(tag: tag), null, [], Now);

        Assert.Contains("tag", errors.Keys);
    }

    [Fact]
    public void ValidateWrite_without_owner_tags_defers_custom_tag_membership_but_rejects_empty_tag()
    {
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(tag: "VIP"), null, null, Now));
        Assert.Contains("tag", NoteRules.ValidateWrite(ValidRequest(tag: "  "), null, null, Now).Keys);
        Assert.Contains("text", NoteRules.ValidateWrite(ValidRequest(text: " "), null, null, Now).Keys);
    }

    [Fact]
    public void Resolve_returns_null_for_foreign_or_unknown_tag()
    {
        Assert.Null(NoteTags.Resolve("VIP", []));
        Assert.Null(NoteTags.Resolve("VIP", ["Срочно"]));
        Assert.Null(NoteTags.Resolve("   ", ["VIP"]));
        Assert.Null(NoteTags.Resolve(null, ["VIP"]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void ValidateWrite_rejects_past_or_current_remind_on_create(int offsetMinutes)
    {
        var remindAt = Now.AddMinutes(offsetMinutes);

        var errors = NoteRules.ValidateWrite(ValidRequest(remindAt: remindAt), null, [], Now);

        Assert.Contains("remindAt", errors.Keys);
    }

    [Fact]
    public void ValidateWrite_allows_future_remind_on_create()
    {
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(remindAt: Now.AddMinutes(10)), null, [], Now));
    }

    [Fact]
    public void ValidateWrite_allows_unchanged_past_reminder_on_update()
    {
        var existing = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(-10).UtcDateTime);
        var sameInstantWithOtherOffset = new DateTimeOffset(existing.RemindAt!.Value).ToOffset(TimeSpan.FromHours(3));
        var request = ValidRequest(remindAt: sameInstantWithOtherOffset);

        Assert.Empty(NoteRules.ValidateWrite(request, existing, [], Now));
    }

    [Fact]
    public void ValidateWrite_rejects_changed_past_reminder_on_update()
    {
        var existing = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(-10).UtcDateTime);
        var request = ValidRequest(remindAt: Now.AddMinutes(-5));

        Assert.Contains("remindAt", NoteRules.ValidateWrite(request, existing, [], Now).Keys);
    }

    [Fact]
    public void ValidateWrite_rejects_any_remind_for_done_note_on_update()
    {
        var doneWithRemind = ExistingNote("done", CallbackStates.None, null);
        var pastRemind = ExistingNote("done", CallbackStates.Pending, Now.AddMinutes(-10).UtcDateTime);

        Assert.Contains("remindAt", NoteRules.ValidateWrite(ValidRequest(remindAt: Now.AddMinutes(10)), doneWithRemind, [], Now).Keys);
        Assert.Contains("remindAt", NoteRules.ValidateWrite(ValidRequest(remindAt: Now.AddMinutes(-20)), pastRemind, [], Now).Keys);
        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(remindAt: null), doneWithRemind, [], Now));
    }

    [Fact]
    public void ApplyCreate_always_opens_note_and_sets_reminder_state()
    {
        var note = new Note { OwnerId = 7, TicketNo = 3 };
        var remindAt = Now.AddMinutes(15);

        NoteRules.ApplyCreate(note, ValidRequest(remindAt: remindAt), NoteTags.Oplata, Now);

        Assert.Equal("open", note.Status);
        Assert.Equal("Перезвонить после перезагрузки", note.Text);
        Assert.Equal(NoteTags.Oplata, note.Tag);
        Assert.Equal(remindAt.UtcDateTime, note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.Equal(3, note.TicketNo);
        Assert.Equal(Now.UtcDateTime, note.CreatedAt);
        Assert.Equal(Now.UtcDateTime, note.UpdatedAt);
    }

    [Fact]
    public void ApplyCreate_without_remind_sets_none_state()
    {
        var note = new Note { OwnerId = 7, TicketNo = 1 };

        NoteRules.ApplyCreate(note, ValidRequest(), NoteTags.Drugoe, Now);

        Assert.Null(note.RemindAt);
        Assert.Equal(CallbackStates.None, note.CbState);
    }

    [Fact]
    public void ApplyWrite_changes_only_text_tag_remind_and_keeps_status_and_ticket()
    {
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(10).UtcDateTime);
        var done = ExistingNote("done", CallbackStates.None, null);
        done.TicketNo = 9;

        NoteRules.ApplyWrite(note, ValidRequest(text: "  Новый текст  ", tag: "AVARIA"), NoteTags.Avaria, Now);
        NoteRules.ApplyWrite(done, ValidRequest(text: "Правка решённой", tag: "VIP"), "VIP", Now);

        Assert.Equal("Новый текст", note.Text);
        Assert.Equal("avaria", note.Tag);
        Assert.Equal("open", note.Status);
        Assert.Equal(5, note.TicketNo);
        Assert.Equal(Now.UtcDateTime, note.UpdatedAt);

        Assert.Equal("Правка решённой", done.Text);
        Assert.Equal("VIP", done.Tag);
        Assert.Equal("done", done.Status);
        Assert.Equal(9, done.TicketNo);
        Assert.Null(done.RemindAt);
        Assert.Equal(CallbackStates.None, done.CbState);
    }

    [Fact]
    public void ApplyWrite_sets_pending_reminder_for_open_note_with_future_time()
    {
        var note = ExistingNote();
        var remindAt = Now.AddMinutes(15);

        NoteRules.ApplyWrite(note, ValidRequest(remindAt: remindAt), NoteTags.Oplata, Now);

        Assert.Equal(remindAt.UtcDateTime, note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.Equal(Now.UtcDateTime, note.UpdatedAt);
    }

    [Fact]
    public void ApplyWrite_clears_reminder_when_request_has_no_remindAt()
    {
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(10).UtcDateTime);

        NoteRules.ApplyWrite(note, ValidRequest(remindAt: null), NoteTags.Oplata, Now);

        Assert.Null(note.RemindAt);
        Assert.Equal(CallbackStates.None, note.CbState);
    }

    [Fact]
    public void ApplyWrite_preserves_existing_reminder_when_time_is_unchanged()
    {
        var remindAt = Now.AddMinutes(-10).UtcDateTime;
        var note = ExistingNote("open", CallbackStates.Pending, remindAt);

        NoteRules.ApplyWrite(note, ValidRequest(remindAt: UtcTime.ToOffset(remindAt)), NoteTags.Oplata, Now);

        Assert.Equal(remindAt, note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.True(NoteRules.IsOverdue(note.CbState, note.RemindAt, Now));
    }

    [Fact]
    public void Snooze_truncates_milliseconds_to_whole_seconds()
    {
        var nowWithMs = Now.AddMilliseconds(450);
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddHours(-1).UtcDateTime);

        NoteRules.ApplyReminder(note, new ReminderRequest("snooze"), nowWithMs);

        Assert.Equal(new DateTime(2026, 12, 18, 12, 5, 0, DateTimeKind.Utc), note.RemindAt);
        Assert.Equal(0, note.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(DateTimeKind.Utc, note.RemindAt!.Value.Kind);
        Assert.Equal(CallbackStates.Pending, note.CbState);
    }

    [Fact]
    public void Snooze_then_overdue_then_put_with_same_time_in_seconds_is_allowed_and_keeps_reminder()
    {
        // Сценарий из ревью: snooze ставит время с миллисекундами, UI присылает то же время без миллисекунд.
        var nowWithMs = Now.AddMilliseconds(450);
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddHours(-1).UtcDateTime);
        NoteRules.ApplyReminder(note, new ReminderRequest("snooze"), nowWithMs);

        var later = nowWithMs.AddMinutes(6); // перезвон уже просрочен
        Assert.True(NoteRules.IsOverdue(note.CbState, note.RemindAt, later));

        var sameTimeInSeconds = UtcTime.ToOffset(note.RemindAt!.Value);
        var request = ValidRequest(text: " Только текст поправили ", remindAt: sameTimeInSeconds);

        Assert.Empty(NoteRules.ValidateWrite(request, note, [], later));

        NoteRules.ApplyWrite(note, request, NoteTags.Oplata, later);
        Assert.Equal("Только текст поправили", note.Text);
        Assert.Equal(new DateTime(2026, 12, 18, 12, 5, 0, DateTimeKind.Utc), note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.True(NoteRules.IsOverdue(note.CbState, note.RemindAt, later));
    }

    [Fact]
    public void ValidateWrite_treats_legacy_millisecond_reminder_as_unchanged_by_second()
    {
        // Старая запись в БД с миллисекундами (например, поставленная прежней версией snooze).
        var legacy = new DateTime(2026, 12, 18, 11, 50, 0, DateTimeKind.Utc).AddMilliseconds(750);
        var note = ExistingNote("open", CallbackStates.Pending, legacy);
        var sameSecondWithoutMs = new DateTimeOffset(2026, 12, 18, 11, 50, 0, TimeSpan.Zero);

        Assert.Empty(NoteRules.ValidateWrite(ValidRequest(remindAt: sameSecondWithoutMs), note, [], Now));

        NoteRules.ApplyWrite(note, ValidRequest(text: "Правка", remindAt: sameSecondWithoutMs), NoteTags.Oplata, Now);
        Assert.Equal(new DateTime(2026, 12, 18, 11, 50, 0, DateTimeKind.Utc), note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
        Assert.True(NoteRules.IsOverdue(note.CbState, note.RemindAt, Now));
    }

    [Fact]
    public void ValidateWrite_rejects_changed_past_reminder_even_within_same_second_range()
    {
        var legacy = new DateTime(2026, 12, 18, 11, 50, 0, DateTimeKind.Utc).AddMilliseconds(750);
        var note = ExistingNote("open", CallbackStates.Pending, legacy);

        // Другая секунда в прошлом — это уже новое время, его менять на прошлое нельзя.
        Assert.Contains("remindAt", NoteRules.ValidateWrite(ValidRequest(remindAt: new DateTimeOffset(2026, 12, 18, 11, 50, 1, TimeSpan.Zero)), note, [], Now).Keys);
        Assert.Contains("remindAt", NoteRules.ValidateWrite(ValidRequest(remindAt: new DateTimeOffset(2026, 12, 18, 11, 49, 59, TimeSpan.Zero)), note, [], Now).Keys);
        Assert.Contains("remindAt", NoteRules.ValidateWrite(ValidRequest(remindAt: Now.AddMinutes(-5)), note, [], Now).Keys);
    }

    [Fact]
    public void ApplyCreate_and_Set_normalize_remind_to_whole_seconds()
    {
        var created = new Note { OwnerId = 7, TicketNo = 1 };
        var futureWithMs = Now.AddMinutes(15).AddMilliseconds(321);
        NoteRules.ApplyCreate(created, ValidRequest(remindAt: futureWithMs), NoteTags.Oplata, Now);
        Assert.Equal(Now.AddMinutes(15).UtcDateTime, created.RemindAt);
        Assert.Equal(0, created.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);

        var note = ExistingNote();
        var setTime = Now.AddMinutes(25).AddMilliseconds(999);
        var request = new ReminderRequest("set", setTime);
        Assert.Empty(NoteRules.ValidateReminder(note, request, Now));
        NoteRules.ApplyReminder(note, request, Now);
        Assert.Equal(Now.AddMinutes(25).UtcDateTime, note.RemindAt);
        Assert.Equal(0, note.RemindAt!.Value.Ticks % TimeSpan.TicksPerSecond);
    }

    [Theory]
    [InlineData("open")]
    [InlineData(" DONE ")]
    [InlineData("Open")]
    public void ValidateStatus_accepts_open_and_done(string status)
    {
        Assert.Empty(NoteRules.ValidateStatus(new NoteStatusRequest(status)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("closed")]
    [InlineData("overdue")]
    public void ValidateStatus_rejects_unknown_status(string status)
    {
        Assert.Contains("status", NoteRules.ValidateStatus(new NoteStatusRequest(status)).Keys);
    }

    [Fact]
    public void ApplyStatus_done_clears_reminder_and_open_keeps_it_cleared()
    {
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(10).UtcDateTime);

        NoteRules.ApplyStatus(note, "done", Now);
        Assert.Equal("done", note.Status);
        Assert.Null(note.RemindAt);
        Assert.Equal(CallbackStates.None, note.CbState);
        Assert.Equal(Now.UtcDateTime, note.UpdatedAt);

        NoteRules.ApplyStatus(note, "open", Now);
        Assert.Equal("open", note.Status);
        Assert.Null(note.RemindAt);
        Assert.Equal(CallbackStates.None, note.CbState);
    }

    [Fact]
    public void ApplyStatus_open_on_open_note_keeps_active_reminder()
    {
        var remindAt = Now.AddMinutes(10).UtcDateTime;
        var note = ExistingNote("open", CallbackStates.Pending, remindAt);

        NoteRules.ApplyStatus(note, "open", Now);

        Assert.Equal("open", note.Status);
        Assert.Equal(remindAt, note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
    }

    [Theory]
    [InlineData(CallbackStates.Pending, -1, true)]
    [InlineData(CallbackStates.Pending, 1, false)]
    [InlineData(CallbackStates.Pending, 0, false)]
    [InlineData(CallbackStates.Done, -5, false)]
    [InlineData(CallbackStates.Missed, -5, false)]
    [InlineData(CallbackStates.None, -5, false)]
    public void IsOverdue_true_only_for_pending_with_past_time(string cbState, int offsetMinutes, bool expected)
    {
        var remindAt = Now.AddMinutes(offsetMinutes).UtcDateTime;

        Assert.Equal(expected, NoteRules.IsOverdue(cbState, remindAt, Now));
    }

    [Fact]
    public void IsOverdue_is_false_without_remind_time()
    {
        Assert.False(NoteRules.IsOverdue(CallbackStates.Pending, null, Now));
    }

    [Fact]
    public void Set_reminder_marks_pending_with_requested_time()
    {
        var note = ExistingNote();
        var remindAt = Now.AddMinutes(30);

        Assert.Empty(NoteRules.ValidateReminder(note, new ReminderRequest("set", remindAt), Now));
        NoteRules.ApplyReminder(note, new ReminderRequest("set", remindAt), Now);

        Assert.Equal(remindAt.UtcDateTime, note.RemindAt);
        Assert.Equal(CallbackStates.Pending, note.CbState);
    }

    [Fact]
    public void Set_requires_future_time()
    {
        var note = ExistingNote();

        Assert.Contains("remindAt", NoteRules.ValidateReminder(note, new ReminderRequest("set", null), Now).Keys);
        Assert.Contains("remindAt", NoteRules.ValidateReminder(note, new ReminderRequest("set", Now), Now).Keys);
        Assert.Contains("remindAt", NoteRules.ValidateReminder(note, new ReminderRequest("set", Now.AddMinutes(-1)), Now).Keys);
    }

    [Fact]
    public void Snooze_counts_from_now_not_from_old_time()
    {
        var overdue = ExistingNote("open", CallbackStates.Pending, Now.AddHours(-3).UtcDateTime);
        var future = ExistingNote("open", CallbackStates.Pending, Now.AddHours(2).UtcDateTime);

        NoteRules.ApplyReminder(overdue, new ReminderRequest("snooze"), Now);
        NoteRules.ApplyReminder(future, new ReminderRequest("snooze"), Now);

        Assert.Equal(Now.AddMinutes(5).UtcDateTime, overdue.RemindAt);
        Assert.Equal(Now.AddMinutes(5).UtcDateTime, future.RemindAt);
        Assert.Equal(CallbackStates.Pending, overdue.CbState);
        Assert.False(NoteRules.IsOverdue(overdue.CbState, overdue.RemindAt, Now));
    }

    [Fact]
    public void Done_and_missed_close_active_reminder()
    {
        var called = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(-5).UtcDateTime);
        var missed = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(-5).UtcDateTime);

        Assert.Empty(NoteRules.ValidateReminder(called, new ReminderRequest("done"), Now));
        NoteRules.ApplyReminder(called, new ReminderRequest("done"), Now);
        Assert.Empty(NoteRules.ValidateReminder(missed, new ReminderRequest("missed"), Now));
        NoteRules.ApplyReminder(missed, new ReminderRequest("missed"), Now);

        Assert.Equal(CallbackStates.Done, called.CbState);
        Assert.Equal(CallbackStates.Missed, missed.CbState);
        Assert.False(NoteRules.IsOverdue(called.CbState, called.RemindAt, Now));
        Assert.False(NoteRules.IsOverdue(missed.CbState, missed.RemindAt, Now));
    }

    [Theory]
    [InlineData("snooze", CallbackStates.None, null)]
    [InlineData("snooze", CallbackStates.None, -5)]
    [InlineData("snooze", CallbackStates.Done, -5)]
    [InlineData("snooze", CallbackStates.Missed, -5)]
    [InlineData("done", CallbackStates.None, null)]
    [InlineData("done", CallbackStates.Done, -5)]
    [InlineData("missed", CallbackStates.Missed, -5)]
    public void Snooze_done_and_missed_require_active_pending_reminder(string action, string cbState, int? offsetMinutes)
    {
        DateTime? remindAt = offsetMinutes.HasValue ? Now.AddMinutes(offsetMinutes.Value).UtcDateTime : null;
        var note = ExistingNote("open", cbState, remindAt);

        var errors = NoteRules.ValidateReminder(note, new ReminderRequest(action), Now);

        Assert.Contains("action", errors.Keys);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("snooze")]
    [InlineData("done")]
    [InlineData("missed")]
    public void Reminder_actions_are_rejected_for_done_note(string action)
    {
        var note = ExistingNote("done", CallbackStates.Pending, Now.AddMinutes(10).UtcDateTime);
        var request = new ReminderRequest(action, action == "set" ? Now.AddMinutes(20) : null);

        Assert.Contains("action", NoteRules.ValidateReminder(note, request, Now).Keys);
    }

    [Fact]
    public void Unknown_action_is_rejected()
    {
        var note = ExistingNote("open", CallbackStates.Pending, Now.AddMinutes(10).UtcDateTime);

        Assert.Contains("action", NoteRules.ValidateReminder(note, new ReminderRequest("postpone"), Now).Keys);
        Assert.Contains("action", NoteRules.ValidateReminder(note, new ReminderRequest(" "), Now).Keys);
    }

    [Fact]
    public void Set_reminder_is_allowed_again_after_done_or_missed_state()
    {
        foreach (var state in new[] { CallbackStates.Done, CallbackStates.Missed })
        {
            var note = ExistingNote("open", state, Now.AddMinutes(-5).UtcDateTime);
            var remindAt = Now.AddMinutes(25);

            Assert.Empty(NoteRules.ValidateReminder(note, new ReminderRequest("set", remindAt), Now));
            NoteRules.ApplyReminder(note, new ReminderRequest("set", remindAt), Now);

            Assert.Equal(CallbackStates.Pending, note.CbState);
            Assert.Equal(remindAt.UtcDateTime, note.RemindAt);
        }
    }

    [Fact]
    public void UtcTime_converts_mysql_unspecified_dates_as_utc()
    {
        var fromMysql = new DateTime(2026, 12, 18, 10, 30, 0, DateTimeKind.Unspecified);

        var offset = UtcTime.ToOffset(fromMysql);

        Assert.Equal(TimeSpan.Zero, offset.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 10, 30, 0, TimeSpan.Zero), offset);
        Assert.Null(UtcTime.ToOffset((DateTime?)null));
    }
}
