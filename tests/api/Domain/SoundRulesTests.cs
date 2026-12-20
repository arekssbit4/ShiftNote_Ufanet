using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

/// <summary>Правила громкости звука уведомлений (v0.3): домен 0..100, дефолт 40, ключи ошибок body/soundVolume.</summary>
public class SoundRulesTests
{
    [Theory]
    [InlineData(0)]     // без звука — валидное значение
    [InlineData(1)]
    [InlineData(40)]    // дефолт
    [InlineData(73)]
    [InlineData(99)]
    [InlineData(100)]   // полный уровень встроенного сигнала
    public void Validate_accepts_volume_within_domain(int volume)
    {
        Assert.Empty(SoundRules.Validate(new SoundSettingsWriteRequest(volume)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(-100)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Validate_rejects_volume_out_of_domain_on_sound_volume(int volume)
    {
        var errors = SoundRules.Validate(new SoundSettingsWriteRequest(volume));

        Assert.Equal(["soundVolume"], errors.Keys);
        Assert.NotEmpty(errors["soundVolume"]);
    }

    [Fact]
    public void Validate_missing_volume_returns_sound_volume_error()
    {
        var errors = SoundRules.Validate(new SoundSettingsWriteRequest(null));

        Assert.Equal(["soundVolume"], errors.Keys);
    }

    [Fact]
    public void Validate_null_body_returns_body_error()
    {
        var errors = SoundRules.Validate(null);

        Assert.Equal(["body"], errors.Keys);
        Assert.NotEmpty(errors["body"]);
    }

    [Fact]
    public void Constants_match_contract()
    {
        Assert.Equal(40, SoundRules.DefaultVolume);
        Assert.Equal(0, SoundRules.MinVolume);
        Assert.Equal(100, SoundRules.MaxVolume);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(73)]
    [InlineData(100)]
    public void Normalize_returns_valid_volume_as_is(int volume)
    {
        Assert.Equal(volume, SoundRules.Normalize(new SoundSettingsWriteRequest(volume)));
    }

    [Fact]
    public void New_user_has_default_sound_volume_40()
    {
        Assert.Equal(40, new User().SoundVolume);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(100)]
    public void Apply_and_ToDto_round_trip(int volume)
    {
        var user = new User();

        SoundRules.Apply(user, volume);

        Assert.Equal(volume, user.SoundVolume);
        Assert.Equal(new SoundSettingsDto(volume), SoundRules.ToDto(user));
    }

    [Theory]
    [InlineData(-5, 0)]    // ручная правка в БД в обход API не отдаётся клиенту как есть
    [InlineData(150, 100)]
    [InlineData(40, 40)]
    public void ToDto_clamps_out_of_domain_database_value(int stored, int expected)
    {
        var user = new User { SoundVolume = stored };

        Assert.Equal(new SoundSettingsDto(expected), SoundRules.ToDto(user));
    }
}
