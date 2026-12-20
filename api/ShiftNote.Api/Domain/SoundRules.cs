using ShiftNote.Api.Data;
using ShiftNote.Shared;

namespace ShiftNote.Api.Domain;

/// <summary>
/// Громкость звука уведомлений оператора (волна v0.3): целое 0..100, 100 — полный уровень встроенного
/// сигнала, 0 — без звука; по умолчанию 40. Хранение — users.sound_volume (SMALLINT NOT NULL DEFAULT 40).
/// </summary>
public static class SoundRules
{
    public const int DefaultVolume = 40;
    public const int MinVolume = 0;
    public const int MaxVolume = 100;

    /// <summary>
    /// Валидация тела PUT /api/me/sound.
    /// Ключи ошибок: body — тело не передано; soundVolume — значение отсутствует или вне 0..100.
    /// </summary>
    public static Dictionary<string, string[]> Validate(SoundSettingsWriteRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        if (request.SoundVolume is null)
        {
            errors["soundVolume"] = [$"Укажите громкость звука — целое число от {MinVolume} до {MaxVolume}."];
            return errors;
        }

        if (request.SoundVolume < MinVolume || request.SoundVolume > MaxVolume)
            errors["soundVolume"] = [$"Громкость звука — целое число от {MinVolume} до {MaxVolume}."];

        return errors;
    }

    /// <summary>Каноническое значение для сохранения. Вызывать только после Validate.</summary>
    public static int Normalize(SoundSettingsWriteRequest request) =>
        Math.Clamp(request.SoundVolume ?? DefaultVolume, MinVolume, MaxVolume);

    /// <summary>Записывает громкость в сущность пользователя (с ограничением домена 0..100).</summary>
    public static void Apply(User user, int volume) =>
        user.SoundVolume = Math.Clamp(volume, MinVolume, MaxVolume);

    /// <summary>
    /// DTO для ответа GET/PUT. Значение из БД ограничивается 0..100 на случай ручной правки в обход API.
    /// </summary>
    public static SoundSettingsDto ToDto(User user) => new(Math.Clamp(user.SoundVolume, MinVolume, MaxVolume));
}
