using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// P2-2: предзаполнение и отправка перезвона в форме заметки.
/// pending и missed с сохранённым временем предзаполняются включёнными и отправляют то же время
/// (сервер сохраняет отметку перезвона); done не предзаполняется; legacy missed без времени
/// получает явное предупреждение, что отметка будет снята.
/// </summary>
public class NoteFormPolicyTests
{
    private static readonly DateTimeOffset DueUtc = new(2026, 12, 19, 10, 15, 30, TimeSpan.Zero);

    private static NoteDto Note(string cbState, DateTimeOffset? remindAt, string status = "open", string text = "Текст")
        => new(1, 1, text, "oplata", status, remindAt, cbState,
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            false);

    [Fact]
    public void Pending_with_time_is_prefilled_with_the_same_instant()
    {
        var note = Note("pending", DueUtc);

        Assert.True(NoteFormPolicy.ShouldPrefillReminder(note));
        Assert.False(NoteFormPolicy.IsMissedWithoutTime(note));

        var local = NoteFormPolicy.InitialRemindLocal(note);
        Assert.NotNull(local);
        Assert.Equal(DateTimeKind.Unspecified, local!.Value.Kind);
        Assert.Equal(DueUtc, NoteFormat.LocalToUtc(local.Value));
    }

    [Fact]
    public void Missed_with_time_is_prefilled_and_saving_edited_text_sends_the_same_remind_at()
    {
        var note = Note("missed", DueUtc);

        Assert.True(NoteFormPolicy.ShouldPrefillReminder(note));
        Assert.False(NoteFormPolicy.IsMissedWithoutTime(note));

        // Состояние формы после предзаполнения: чекбокс включён, в поле — существующее время.
        var local = NoteFormPolicy.InitialRemindLocal(note);
        Assert.NotNull(local);

        var request = NoteFormPolicy.BuildWriteRequest("  Новый текст  ", " oplata ", remindEnabled: true, local);

        Assert.Equal("Новый текст", request.Text);
        Assert.Equal("oplata", request.Tag);
        // Время не изменилось → сервер не сбрасывает cb_state = missed (NoteRules.ApplyRemind).
        Assert.Equal(DueUtc, request.RemindAt);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("missed")]
    public void Prefill_truncates_milliseconds_to_seconds_like_the_datetime_input(string cbState)
    {
        var withMs = new DateTimeOffset(2026, 12, 19, 10, 15, 30, 789, TimeSpan.Zero);
        var expected = new DateTimeOffset(2026, 12, 19, 10, 15, 30, TimeSpan.Zero);

        var local = NoteFormPolicy.InitialRemindLocal(Note(cbState, withMs));

        Assert.NotNull(local);
        Assert.Equal(0, local!.Value.Millisecond);
        // Ровно то же время показывается в input datetime-local и уходит обратно на сервер (в секундах).
        Assert.Equal(expected, NoteFormat.LocalToUtc(local.Value));
        Assert.Equal(NoteFormat.FormatDateTimeInput(local.Value), NoteFormat.FormatDateTimeInput(NoteFormat.ToLocal(withMs)));
    }

    [Fact]
    public void Overdue_pending_note_is_prefilled_and_keeps_its_past_time_on_save()
    {
        var past = new DateTimeOffset(2026, 12, 19, 8, 45, 12, 500, TimeSpan.Zero);
        var note = Note("pending", past);
        var now = past.AddHours(1);

        Assert.True(NoteFormat.IsOverdue(note, now));

        var local = NoteFormPolicy.InitialRemindLocal(note);
        Assert.NotNull(local);
        Assert.Equal(0, local!.Value.Millisecond);

        var request = NoteFormPolicy.BuildWriteRequest("Уточнил текст", "oplata", remindEnabled: true, local);
        // Просроченное время уходит тем же (с точностью до секунды), а не null и не «сейчас».
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 8, 45, 12, TimeSpan.Zero), request.RemindAt);
    }

    [Fact]
    public void Done_none_and_time_less_notes_are_not_prefilled()
    {
        Assert.False(NoteFormPolicy.ShouldPrefillReminder(Note("done", DueUtc)));
        Assert.False(NoteFormPolicy.ShouldPrefillReminder(Note("none", DueUtc)));
        Assert.False(NoteFormPolicy.ShouldPrefillReminder(Note("pending", null)));
        Assert.False(NoteFormPolicy.ShouldPrefillReminder(null));

        Assert.Null(NoteFormPolicy.InitialRemindLocal(Note("done", DueUtc)));
        Assert.Null(NoteFormPolicy.InitialRemindLocal(Note("none", DueUtc)));
        Assert.Null(NoteFormPolicy.InitialRemindLocal(Note("pending", null)));
        Assert.Null(NoteFormPolicy.InitialRemindLocal(null));

        Assert.False(NoteFormPolicy.IsMissedWithoutTime(Note("done", DueUtc)));
        Assert.False(NoteFormPolicy.IsMissedWithoutTime(Note("pending", null)));
        Assert.False(NoteFormPolicy.IsMissedWithoutTime(null));
    }

    [Fact]
    public void Legacy_missed_without_time_is_flagged_explicitly_not_cleared_silently()
    {
        var legacy = Note("missed", null);

        Assert.False(NoteFormPolicy.ShouldPrefillReminder(legacy));
        Assert.Null(NoteFormPolicy.InitialRemindLocal(legacy));
        Assert.True(NoteFormPolicy.IsMissedWithoutTime(legacy));
        Assert.Contains("отметка о перезвоне будет снята", NoteFormPolicy.LegacyMissedWarning);
    }

    [Fact]
    public void BuildWriteRequest_sends_null_when_reminder_off_or_time_missing_and_utc_when_enabled()
    {
        var local = new DateTime(2026, 12, 19, 15, 15, 30, DateTimeKind.Unspecified);

        var off = NoteFormPolicy.BuildWriteRequest(" Текст ", " oplata ", remindEnabled: false, local);
        Assert.Equal("Текст", off.Text);
        Assert.Equal("oplata", off.Tag);
        Assert.Null(off.RemindAt);

        var missingTime = NoteFormPolicy.BuildWriteRequest("Текст", "oplata", remindEnabled: true, remindLocal: null);
        Assert.Null(missingTime.RemindAt);

        var on = NoteFormPolicy.BuildWriteRequest("Текст", "oplata", remindEnabled: true, local);
        Assert.Equal(NoteFormat.LocalToUtc(local), on.RemindAt);
        Assert.Equal(TimeSpan.Zero, on.RemindAt!.Value.Offset);
    }
}
