using ShiftNote.Shared;

namespace ShiftNote.UI;

/// <summary>
/// Громкость звука уведомлений (v0.3): персональная настройка 0..100, хранится на сервере
/// (users.sound_volume). 100 — полный уровень встроенного сигнала, 0 — без звука; дефолт 40.
/// </summary>
public static class SoundVolumePolicy
{
    public const int Default = 40;
    public const int Min = 0;
    public const int Max = 100;
    public const int Step = 5;

    public static int Clamp(int volumePercent) =>
        volumePercent < Min ? Min : volumePercent > Max ? Max : volumePercent;

    public static int FromDto(SoundSettingsDto? dto) => dto is null ? Default : Clamp(dto.SoundVolume);

    public static string Label(int volumePercent) => $"{Clamp(volumePercent)}%";
}
