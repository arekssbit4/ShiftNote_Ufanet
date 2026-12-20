using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Endpoints;

/// <summary>
/// Личный обед оператора (волна v0.3): GET/PUT /api/me/schedule. Владелец — всегда из claim sub, тело запроса id не задаёт.
/// </summary>
public static class ScheduleEndpoints
{
    // Веб-дефолты JSON: camelCase и имена свойств без учёта регистра (lunchStart / LunchStart).
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapScheduleEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/me").RequireAuthorization();
        group.MapGet("/schedule", GetAsync);
        group.MapPut("/schedule", UpdateAsync);
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);
        var owner = await db.Users.AsNoTracking()
            .Where(u => u.Id == ownerId)
            .Select(u => new { u.LunchStart, u.LunchEnd })
            .SingleOrDefaultAsync(ct)
            ?? throw ApiException.Unauthorized("Владелец не найден.");
        return Results.Ok(ScheduleRules.ToDto(owner.LunchStart, owner.LunchEnd));
    }

    private static async Task<IResult> UpdateAsync(HttpRequest httpRequest, ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);

        // Тело читаем вручную, как в SoundEndpoints: биндинг Minimal API проверяет Content-Type до чтения
        // тела, из-за чего пустое тело с text/plain давало 415 вместо 400 errors.body. Контракт:
        // пустое тело (при любом Content-Type) и литерал null → 400 errors.body;
        // непустое тело с не-JSON Content-Type → 415 problem+json.
        using var buffer = new MemoryStream();
        await httpRequest.Body.CopyToAsync(buffer, ct);
        if (buffer.Length > 0 && !IsJsonContentType(httpRequest.ContentType))
        {
            throw new ApiException(StatusCodes.Status415UnsupportedMediaType,
                "Неподдерживаемый тип содержимого", "Ожидается Content-Type: application/json.");
        }

        ScheduleWriteRequest? request = null;
        if (buffer.Length > 0)
        {
            buffer.Position = 0;
            // Битый JSON и поля неверного типа не перехватываем: JsonException ловит ErrorHandlingMiddleware
            // и отдаёт 400 «Некорректный запрос» без errors — как и при прежнем биндинге Minimal API.
            request = await JsonSerializer.DeserializeAsync<ScheduleWriteRequest>(buffer, JsonOptions, ct);
        }

        var errors = ScheduleRules.Validate(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var owner = await db.Users.SingleOrDefaultAsync(u => u.Id == ownerId, ct)
            ?? throw ApiException.Unauthorized("Владелец не найден.");
        ScheduleRules.Apply(owner, ScheduleRules.Normalize(request!));
        await db.SaveChangesAsync(ct);

        // Отвечаем сохранённым значением из сущности (канонический "HH:mm" или оба null).
        return Results.Ok(ScheduleRules.ToDto(owner));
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
