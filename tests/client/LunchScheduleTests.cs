using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// v0.3 «Обед»: разбор/формат "HH:mm", валидация пары полей, полуоткрытый интервал [начало, конец),
/// перенос перезвона на конец обеда и тексты индикатора в шапке.
/// </summary>
public class LunchScheduleTests
{
    private static readonly LunchWindow Lunch = new(new TimeOnly(14, 0), new TimeOnly(15, 0));

    private static DateTime Local(int hour, int minute, int second = 0)
        => new(2026, 12, 19, hour, minute, second, DateTimeKind.Unspecified);

    [Theory]
    [InlineData("00:00", 0, 0)]
    [InlineData("09:05", 9, 5)]
    [InlineData("14:00", 14, 0)]
    [InlineData("23:59", 23, 59)]
    [InlineData(" 14:30 ", 14, 30)]
    public void TryParseTime_accepts_HH_mm(string text, int hour, int minute)
    {
        Assert.True(LunchSchedule.TryParseTime(text, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("24:00")]
    [InlineData("9:00")]
    [InlineData("14:60")]
    [InlineData("1400")]
    [InlineData("14:00:00")]
    [InlineData("ab:cd")]
    [InlineData("14-00")]
    public void TryParseTime_rejects_non_HH_mm(string? text)
    {
        Assert.False(LunchSchedule.TryParseTime(text, out _));
    }

    [Fact]
    public void FormatTime_and_FormatLabel_use_HH_mm_and_en_dash()
    {
        Assert.Equal("14:00", LunchSchedule.FormatTime(new TimeOnly(14, 0)));
        Assert.Equal("09:05", LunchSchedule.FormatTime(new TimeOnly(9, 5)));
        Assert.Equal("14:00–15:00", LunchSchedule.FormatLabel(new TimeOnly(14, 0), new TimeOnly(15, 0)));
        Assert.Equal("14:00–15:00", Lunch.Label);
    }

    [Fact]
    public void Validate_both_empty_disables_lunch()
    {
        var result = LunchSchedule.Validate(null, null);

        Assert.True(result.IsValid);
        Assert.False(result.IsEnabled);
        Assert.Null(result.LunchStart);
        Assert.Null(result.LunchEnd);
        Assert.Null(result.StartError);
        Assert.Null(result.EndError);
    }

    [Fact]
    public void Validate_whitespace_only_is_treated_as_empty()
    {
        var result = LunchSchedule.Validate("  ", "");

        Assert.True(result.IsValid);
        Assert.False(result.IsEnabled);
    }

    [Fact]
    public void Validate_only_start_filled_is_field_error_on_end()
    {
        var result = LunchSchedule.Validate("14:00", "");

        Assert.False(result.IsValid);
        Assert.False(result.IsEnabled);
        Assert.Null(result.StartError);
        Assert.Equal(LunchSchedule.EndMissingError, result.EndError);
    }

    [Fact]
    public void Validate_only_end_filled_is_field_error_on_start()
    {
        var result = LunchSchedule.Validate("", "15:00");

        Assert.False(result.IsValid);
        Assert.False(result.IsEnabled);
        Assert.Equal(LunchSchedule.StartMissingError, result.StartError);
        Assert.Null(result.EndError);
    }

    [Fact]
    public void Validate_reports_format_errors_per_field()
    {
        var bothBad = LunchSchedule.Validate("14", "15:99");
        Assert.False(bothBad.IsValid);
        Assert.Equal(LunchSchedule.StartFormatError, bothBad.StartError);
        Assert.Equal(LunchSchedule.EndFormatError, bothBad.EndError);

        var endBad = LunchSchedule.Validate("14:00", "99:00");
        Assert.False(endBad.IsValid);
        Assert.Null(endBad.StartError);
        Assert.Equal(LunchSchedule.EndFormatError, endBad.EndError);
    }

    [Theory]
    [InlineData("14:00", "14:00")]
    [InlineData("15:00", "14:00")]
    [InlineData("23:59", "00:00")]
    public void Validate_end_must_be_later_than_start(string start, string end)
    {
        var result = LunchSchedule.Validate(start, end);

        Assert.False(result.IsValid);
        Assert.False(result.IsEnabled);
        Assert.Equal(LunchSchedule.EndBeforeStartError, result.EndError);
    }

    [Fact]
    public void Validate_valid_pair_returns_normalized_values()
    {
        var result = LunchSchedule.Validate(" 14:00 ", "15:00");

        Assert.True(result.IsValid);
        Assert.True(result.IsEnabled);
        Assert.Equal("14:00", result.LunchStart);
        Assert.Equal("15:00", result.LunchEnd);
        Assert.Null(result.StartError);
        Assert.Null(result.EndError);
    }

    [Fact]
    public void Error_texts_are_russian_and_specific()
    {
        Assert.Equal("Укажите начало обеда или очистите оба поля.", LunchSchedule.StartMissingError);
        Assert.Equal("Укажите конец обеда или очистите оба поля.", LunchSchedule.EndMissingError);
        Assert.Equal("Начало обеда — в формате HH:mm.", LunchSchedule.StartFormatError);
        Assert.Equal("Конец обеда — в формате HH:mm.", LunchSchedule.EndFormatError);
        Assert.Equal("Конец обеда должен быть позже начала.", LunchSchedule.EndBeforeStartError);
        Assert.Equal("Пусто — обед не учитывается", LunchSchedule.EmptyHint);
    }

    [Fact]
    public void FromSchedule_parses_valid_pair_and_ignores_disabled_or_broken()
    {
        var parsed = LunchSchedule.FromSchedule(new ScheduleDto("14:00", "15:00"));
        Assert.NotNull(parsed);
        Assert.Equal(new TimeOnly(14, 0), parsed!.Start);
        Assert.Equal(new TimeOnly(15, 0), parsed.End);

        Assert.Null(LunchSchedule.FromSchedule(null));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto(null, null)));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto("14:00", null)));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto(null, "15:00")));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto("15:00", "14:00")));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto("14:00", "14:00")));
        Assert.Null(LunchSchedule.FromSchedule(new ScheduleDto("14", "15:00")));
    }

    [Fact]
    public void Contains_uses_half_open_interval()
    {
        Assert.False(Lunch.Contains(Local(13, 59, 59)));
        Assert.False(Lunch.Contains(new TimeOnly(13, 59, 59)));
        Assert.True(Lunch.Contains(Local(14, 0)));
        Assert.True(Lunch.Contains(new TimeOnly(14, 0)));
        Assert.True(Lunch.Contains(Local(14, 30)));
        Assert.True(Lunch.Contains(Local(14, 59, 59)));
        Assert.False(Lunch.Contains(Local(15, 0)));
        Assert.False(Lunch.Contains(new TimeOnly(15, 0)));
        Assert.False(Lunch.Contains(Local(15, 0, 1)));
    }

    [Fact]
    public void MoveToEnd_moves_moment_to_lunch_end_on_the_same_date()
    {
        var moved = Lunch.MoveToEnd(Local(14, 30, 15));

        Assert.Equal(new DateTime(2026, 12, 19, 15, 0, 0, DateTimeKind.Unspecified), moved);
        Assert.Equal(DateTimeKind.Unspecified, moved.Kind);
        Assert.False(Lunch.Contains(moved));

        var nextDay = Lunch.MoveToEnd(new DateTime(2026, 12, 20, 14, 5, 0, DateTimeKind.Unspecified));
        Assert.Equal(new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Unspecified), nextDay);
    }

    [Fact]
    public void Indicator_before_lunch_shows_countdown()
    {
        Assert.Equal("Обед через 0:50", LunchSchedule.DescribeIndicator(Lunch, Local(13, 10)));
        Assert.Equal("Обед через 2:00", LunchSchedule.DescribeIndicator(Lunch, Local(12, 0)));
        Assert.Equal("Обед через 1:00", LunchSchedule.DescribeIndicator(Lunch, Local(13, 0)));
        Assert.Equal("Обед через 0:01", LunchSchedule.DescribeIndicator(Lunch, Local(13, 59)));
        // 13:59:30 — до обеда ещё полминуты, отсчёт не должен показывать 0:00.
        Assert.Equal("Обед через 0:01", LunchSchedule.DescribeIndicator(Lunch, Local(13, 59, 30)));
        // Полночь — ещё до обеда этих суток.
        Assert.Equal("Обед через 14:00", LunchSchedule.DescribeIndicator(Lunch, Local(0, 0)));
    }

    [Fact]
    public void Indicator_during_lunch_shows_end_time()
    {
        Assert.Equal("Обед до 15:00", LunchSchedule.DescribeIndicator(Lunch, Local(14, 0)));
        Assert.Equal("Обед до 15:00", LunchSchedule.DescribeIndicator(Lunch, Local(14, 30)));
        Assert.Equal("Обед до 15:00", LunchSchedule.DescribeIndicator(Lunch, Local(14, 59, 59)));
    }

    [Fact]
    public void Indicator_after_lunch_shows_window_label()
    {
        Assert.Equal("Обед 14:00–15:00", LunchSchedule.DescribeIndicator(Lunch, Local(15, 0)));
        Assert.Equal("Обед 14:00–15:00", LunchSchedule.DescribeIndicator(Lunch, Local(18, 45)));
        Assert.Equal("Обед 14:00–15:00", LunchSchedule.DescribeIndicator(Lunch, Local(23, 59)));
    }

    [Fact]
    public void Indicator_uses_schedule_times_for_other_windows()
    {
        var custom = new LunchWindow(new TimeOnly(12, 30), new TimeOnly(13, 15));

        Assert.Equal("Обед через 0:45", LunchSchedule.DescribeIndicator(custom, Local(11, 45)));
        Assert.Equal("Обед до 13:15", LunchSchedule.DescribeIndicator(custom, Local(12, 30)));
        Assert.Equal("Обед 12:30–13:15", LunchSchedule.DescribeIndicator(custom, Local(13, 15)));
    }

    [Fact]
    public void Form_conflict_texts_use_lunch_label_and_end_time()
    {
        Assert.Equal("Перезвон попадает на обед (14:00–15:00).", LunchSchedule.DescribeRemindConflict(Lunch));
        Assert.Equal("Перенести на 15:00", LunchSchedule.MoveButtonLabel(Lunch));
    }

    [Fact]
    public void Form_move_past_lunch_blocked_when_lunch_end_of_the_day_already_passed()
    {
        // Просроченная заметка: перезвон вчера в 14:30 (внутри обеда), сейчас уже следующие сутки —
        // перенос на вчерашние 15:00 дал бы прошедшее время, сервер отклонил бы remindAt.
        var overdueYesterday = new DateTime(2026, 12, 18, 14, 30, 0, DateTimeKind.Unspecified);
        Assert.False(LunchSchedule.CanMoveRemindPastLunch(Lunch, overdueYesterday, Local(10, 0)));

        // Ровно в момент конца обеда переносить уже нельзя (нужно строго будущее время).
        var atLunchEnd = new DateTime(2026, 12, 18, 15, 0, 0, DateTimeKind.Unspecified);
        Assert.False(LunchSchedule.CanMoveRemindPastLunch(Lunch, overdueYesterday, atLunchEnd));

        // После конца обеда той же датой — тоже нельзя.
        var afterLunchEnd = new DateTime(2026, 12, 18, 15, 0, 1, DateTimeKind.Unspecified);
        Assert.False(LunchSchedule.CanMoveRemindPastLunch(Lunch, overdueYesterday, afterLunchEnd));
    }

    [Fact]
    public void Form_move_past_lunch_allowed_only_when_lunch_end_is_still_ahead()
    {
        // Тот же день, 14:31 — конец обеда 15:00 ещё впереди, перенос допустим.
        Assert.True(LunchSchedule.CanMoveRemindPastLunch(Lunch, Local(14, 30), Local(14, 31)));
        // Ровно в начале обеда — тоже можно.
        Assert.True(LunchSchedule.CanMoveRemindPastLunch(Lunch, Local(14, 0), Local(14, 0)));
        // За секунду до конца обеда — ещё можно (15:00 > 14:59:59).
        Assert.True(LunchSchedule.CanMoveRemindPastLunch(Lunch, Local(14, 59), Local(14, 59, 59)));
        Assert.Equal("Перезвон уже просрочен — выберите будущее время.", LunchSchedule.RemindPastLunchMessage);
    }

    // --- Волна v0.5: <input type="time" step="60"> в WebView2 отдаёт "HH:mm:00" -------------------------

    [Theory]
    [InlineData("14:00", "14:00")]
    [InlineData("14:00:00", "14:00")]
    [InlineData(" 09:30:00 ", "09:30")]
    [InlineData(" 09:30 ", "09:30")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    [InlineData("14:00:30", "14:00:30")]
    [InlineData("1430", "1430")]
    [InlineData("9:00:00", "9:00:00")]
    [InlineData("14:00:00:00", "14:00:00:00")]
    [InlineData("ab:cd:00", "ab:cd")]
    public void NormalizeInput_trims_and_strips_only_zero_seconds(string? raw, string expected)
    {
        Assert.Equal(expected, LunchSchedule.NormalizeInput(raw));
    }

    [Fact]
    public void NormalizeInput_with_seconds_makes_Validate_accept_pair_and_returns_HH_mm()
    {
        var start = LunchSchedule.NormalizeInput("14:00:00");
        var end = LunchSchedule.NormalizeInput("15:00:00");
        Assert.Equal("14:00", start);
        Assert.Equal("15:00", end);

        var result = LunchSchedule.Validate(start, end);

        Assert.True(result.IsValid);
        Assert.True(result.IsEnabled);
        Assert.Equal("14:00", result.LunchStart);
        Assert.Equal("15:00", result.LunchEnd);
        Assert.Null(result.StartError);
        Assert.Null(result.EndError);
    }

    [Fact]
    public void NormalizeInput_keeps_non_zero_seconds_and_Validate_reports_format_error()
    {
        var start = LunchSchedule.NormalizeInput("14:00:30");
        var end = LunchSchedule.NormalizeInput("15:00:00");
        Assert.Equal("14:00:30", start);
        Assert.Equal("15:00", end);

        var result = LunchSchedule.Validate(start, end);

        Assert.False(result.IsValid);
        Assert.False(result.IsEnabled);
        Assert.Equal(LunchSchedule.StartFormatError, result.StartError);
        Assert.Null(result.EndError);
    }

    [Fact]
    public void NormalizeInput_does_not_relax_TryParseTime()
    {
        // Семантика TryParseTime строго "HH:mm": сырое значение с секундами по-прежнему невалидно.
        Assert.False(LunchSchedule.TryParseTime("14:00:00", out _));
        Assert.True(LunchSchedule.TryParseTime(LunchSchedule.NormalizeInput("14:00:00"), out var time));
        Assert.Equal(new TimeOnly(14, 0), time);
    }

    [Fact]
    public void NormalizeInput_empty_pair_still_gives_LunchPromptPolicy_EmptyError()
    {
        var validation = LunchPromptPolicy.Validate(
            LunchSchedule.NormalizeInput(""),
            LunchSchedule.NormalizeInput(null));

        Assert.False(validation.IsValid);
        Assert.Equal(LunchPromptPolicy.EmptyError, validation.StartError);
        Assert.Null(validation.EndError);
    }

    [Fact]
    public void NormalizeInput_pair_from_prompt_defaults_with_seconds_is_valid_for_LunchPromptPolicy()
    {
        var validation = LunchPromptPolicy.Validate(
            LunchSchedule.NormalizeInput(LunchPromptPolicy.DefaultStart + ":00"),
            LunchSchedule.NormalizeInput(LunchPromptPolicy.DefaultEnd + ":00"));

        Assert.True(validation.IsValid);
        Assert.True(validation.IsEnabled);
        Assert.Equal("14:00", validation.LunchStart);
        Assert.Equal("15:00", validation.LunchEnd);
    }
}
