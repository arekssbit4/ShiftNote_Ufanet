using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

/// <summary>Правила личного обеда (v0.3): строгий формат HH:mm, парность полей, порядок start &lt; end, канонический вывод.</summary>
public class ScheduleRulesTests
{
    [Theory]
    [InlineData("09:00", "10:00")]
    [InlineData("14:00", "15:00")]
    [InlineData("00:00", "23:59")]
    [InlineData("23:58", "23:59")]
    [InlineData(" 08:05 ", " 09:05 ")] // пробелы по краям обрезаются
    public void Validate_accepts_valid_pair(string start, string end)
    {
        Assert.Empty(ScheduleRules.Validate(new ScheduleWriteRequest(start, end)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "\t")]
    public void Validate_accepts_both_empty_as_disabled_lunch(string? start, string? end)
    {
        Assert.Empty(ScheduleRules.Validate(new ScheduleWriteRequest(start, end)));
    }

    [Fact]
    public void Validate_null_body_returns_body_error()
    {
        var errors = ScheduleRules.Validate(null);

        Assert.Equal(["body"], errors.Keys);
    }

    [Fact]
    public void Validate_start_only_returns_error_on_missing_end()
    {
        var errors = ScheduleRules.Validate(new ScheduleWriteRequest("14:00", null));

        Assert.Equal(["lunchEnd"], errors.Keys);
    }

    [Fact]
    public void Validate_end_only_or_whitespace_start_returns_error_on_missing_start()
    {
        Assert.Equal(["lunchStart"], ScheduleRules.Validate(new ScheduleWriteRequest(null, "15:00")).Keys);
        Assert.Equal(["lunchStart"], ScheduleRules.Validate(new ScheduleWriteRequest("   ", "15:00")).Keys);
    }

    [Theory]
    [InlineData("9:00")]       // нет ведущего нуля
    [InlineData("09:0")]       // минуты из одной цифры
    [InlineData("24:00")]      // часы вне 00–23
    [InlineData("23:60")]      // минуты вне 00–59
    [InlineData("12-00")]
    [InlineData("12:00:00")]
    [InlineData("ab:cd")]
    [InlineData("+1:00")]
    [InlineData("-1:00")]
    [InlineData("٠٩:٠٠")]       // не-ASCII цифры не принимаются
    public void Validate_rejects_bad_start_format_on_lunch_start(string start)
    {
        var errors = ScheduleRules.Validate(new ScheduleWriteRequest(start, "15:00"));

        Assert.Equal(["lunchStart"], errors.Keys);
    }

    [Theory]
    [InlineData("9:00")]
    [InlineData("24:00")]
    [InlineData("14:60")]
    [InlineData("15-00")]
    [InlineData("15:00:00")]
    [InlineData("")]
    public void Validate_rejects_bad_end_format_or_missing_end_on_lunch_end(string end)
    {
        // Пустая строка трактуется как «поле не задано» → ошибка парности на том же ключе lunchEnd.
        var errors = ScheduleRules.Validate(new ScheduleWriteRequest("14:00", end));

        Assert.Equal(["lunchEnd"], errors.Keys);
    }

    [Theory]
    [InlineData("14:00", "14:00")] // равные границы запрещены
    [InlineData("15:00", "14:00")]
    [InlineData("23:59", "00:00")] // ночной обед через полночь не поддерживается: start < end в одних сутках
    public void Validate_rejects_start_not_before_end_on_lunch_end(string start, string end)
    {
        var errors = ScheduleRules.Validate(new ScheduleWriteRequest(start, end));

        Assert.Equal(["lunchEnd"], errors.Keys);
    }

    [Fact]
    public void Validate_reports_format_errors_for_both_fields_without_pairing_noise()
    {
        var errors = ScheduleRules.Validate(new ScheduleWriteRequest("25:00", "99:99"));

        Assert.Equal(["lunchStart", "lunchEnd"], errors.Keys);
    }

    [Fact]
    public void Normalize_returns_canonical_hh_mm_after_trim()
    {
        var schedule = ScheduleRules.Normalize(new ScheduleWriteRequest(" 09:05 ", " 10:00 "));

        Assert.Equal(new ScheduleDto("09:05", "10:00"), schedule);
    }

    [Fact]
    public void Normalize_empty_pair_disables_lunch()
    {
        Assert.Equal(new ScheduleDto(null, null), ScheduleRules.Normalize(new ScheduleWriteRequest("  ", "")));
        Assert.Equal(new ScheduleDto(null, null), ScheduleRules.Normalize(new ScheduleWriteRequest(null, null)));
    }

    [Fact]
    public void Apply_stores_time_spans_and_ToDto_formats_them_back()
    {
        var user = new User();

        ScheduleRules.Apply(user, ScheduleRules.Normalize(new ScheduleWriteRequest("09:05", "10:00")));

        Assert.Equal(new TimeSpan(9, 5, 0), user.LunchStart);
        Assert.Equal(new TimeSpan(10, 0, 0), user.LunchEnd);
        Assert.Equal(new ScheduleDto("09:05", "10:00"), ScheduleRules.ToDto(user));

        ScheduleRules.Apply(user, ScheduleRules.Normalize(new ScheduleWriteRequest(null, null)));

        Assert.Null(user.LunchStart);
        Assert.Null(user.LunchEnd);
        Assert.Equal(new ScheduleDto(null, null), ScheduleRules.ToDto(user));
    }

    [Fact]
    public void ToDto_zero_pads_midnight_and_late_evening()
    {
        var dto = ScheduleRules.ToDto(new TimeSpan(0, 0, 0), new TimeSpan(23, 59, 0));

        Assert.Equal(new ScheduleDto("00:00", "23:59"), dto);
    }

    [Fact]
    public void ToDto_treats_partial_null_as_disabled_lunch()
    {
        Assert.Equal(new ScheduleDto(null, null), ScheduleRules.ToDto(new TimeSpan(14, 0, 0), null));
        Assert.Equal(new ScheduleDto(null, null), ScheduleRules.ToDto(null, new TimeSpan(15, 0, 0)));
    }

    [Fact]
    public void Defaults_are_14_00_to_15_00()
    {
        Assert.Equal(new TimeSpan(14, 0, 0), ScheduleRules.DefaultLunchStart);
        Assert.Equal(new TimeSpan(15, 0, 0), ScheduleRules.DefaultLunchEnd);
        Assert.Equal("14:00", ScheduleRules.FormatTime(ScheduleRules.DefaultLunchStart));
        Assert.Equal("15:00", ScheduleRules.FormatTime(ScheduleRules.DefaultLunchEnd));
    }
}
