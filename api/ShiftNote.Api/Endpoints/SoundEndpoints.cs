using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Endpoints;

/// <summary>
/// Громкость звука уведомлений оператора (волна v0.3): GET/PUT /api/me/sound.
/// Владелец — всегда из claim sub, тело запроса id не задаёт.
/// </summary>
public static class SoundEndpoints
{
    // Веб-дефолты: JSON в camelCase, имена свойств без учёта регистра (soundVolume / SoundVolume).
    // NumberHandling = Strict: JsonSerializerDefaults.Web включает AllowReadingFromString, из-за чего
    // {"soundVolume":"5"} молча принималось бы за 5; по контракту строка вместо числа — ошибка тела.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict
    };

    private static readonly Dictionary<string, string[]> BodyError = new()
    {
        ["body"] = ["Тело запроса должно быть JSON-объектом с полем soundVolume."]
    };

    public static void MapSoundEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/me").RequireAuthorization();
        group.MapGet("/sound", GetAsync);
        group.MapPut("/sound", UpdateAsync);
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);
        var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == ownerId, ct)
            ?? throw ApiException.Unauthorized("Владелец не найден.");
        return Results.Ok(SoundRules.ToDto(owner));
    }

    private static async Task<IResult> UpdateAsync(HttpRequest httpRequest, ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);

        // Тело читаем вручную, а не биндингом Minimal API: пустое тело, литерал null, битый JSON и
        // неверные типы полей должны давать единый 400 с errors.body (а не общий «Некорректный запрос»).
        // Content-Type проверяем сами, как это делает Minimal API для schedule/notes: непустое тело
        // с не-JSON Content-Type → 415 problem+json (пустое тело при любом Content-Type → 400 errors.body).
        using var buffer = new MemoryStream();
        await httpRequest.Body.CopyToAsync(buffer, ct);
        if (buffer.Length > 0 && !IsJsonContentType(httpRequest.ContentType))
        {
            throw new ApiException(StatusCodes.Status415UnsupportedMediaType,
                "Неподдерживаемый тип содержимого", "Ожидается Content-Type: application/json.");
        }
        buffer.Position = 0;

        SoundSettingsWriteRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<SoundSettingsWriteRequest>(buffer, JsonOptions, ct);
        }
        catch (JsonException)
        {
            throw ApiException.Validation(BodyError);
        }

        var errors = SoundRules.Validate(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var owner = await db.Users.SingleOrDefaultAsync(u => u.Id == ownerId, ct)
            ?? throw ApiException.Unauthorized("Владелец не найден.");
        SoundRules.Apply(owner, SoundRules.Normalize(request!));
        await db.SaveChangesAsync(ct);

        return Results.Ok(SoundRules.ToDto(owner));
    }

    // JSON Content-Type: application/json или application/*+json; регистр и параметры после ';' не важны.
    private static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var mediaType = contentType.Split(';', 2)[0].Trim();
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || (mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
                && mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));
    }
}
