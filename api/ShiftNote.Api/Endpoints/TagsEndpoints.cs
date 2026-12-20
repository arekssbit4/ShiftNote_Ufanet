using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Endpoints;

public static class TagsEndpoints
{
    public static void MapTagsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/tags").RequireAuthorization();
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);
        var custom = await db.UserTags.AsNoTracking()
            .Where(t => t.OwnerId == ownerId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .ToListAsync(ct);

        var result = NoteTags.System
            .Select(t => new TagDto(t.Key, t.Label, t.Color, true))
            .Concat(custom.Select(t => new TagDto(t.Name, t.Name, t.Color, false)))
            .ToList();
        return Results.Ok(result);
    }

    private static async Task<IResult> CreateAsync(TagCreateRequest? request, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var ownerId = NotesEndpoints.RequireOwner(user);
        if (request is null)
        {
            throw ApiException.Validation(new Dictionary<string, string[]>
            {
                ["body"] = ["Тело запроса обязательно."]
            });
        }

        var errors = new Dictionary<string, string[]>();
        var label = request.Label?.Trim() ?? "";
        if (label.Length == 0 || label.Length > NoteTags.LabelMax)
            errors["label"] = [$"Название тега — от 1 до {NoteTags.LabelMax} символов."];
        else if (NoteTags.IsSystemKey(label) || NoteTags.IsSystemName(label))
            errors["label"] = ["Такой системный тег уже существует."];

        var rawColor = request.Color?.Trim() ?? "";
        if (rawColor.Length > 0 && !TagColors.IsValidHex(rawColor))
            errors["color"] = ["Цвет — в формате #RRGGBB."];
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var lowerLabel = label.ToLowerInvariant();
        if (await db.UserTags.AnyAsync(t => t.OwnerId == ownerId && t.Name.ToLower() == lowerLabel, ct))
        {
            errors["label"] = ["Тег с таким названием уже есть."];
            throw ApiException.Validation(errors);
        }

        var color = rawColor.Length > 0
            ? rawColor.ToUpperInvariant()
            : TagColors.DefaultFor(await db.UserTags.CountAsync(t => t.OwnerId == ownerId, ct));

        var now = clock.GetUtcNow();
        var tag = new UserTag
        {
            OwnerId = ownerId,
            Name = label,
            Color = color,
            CreatedAt = now.UtcDateTime
        };
        db.UserTags.Add(tag);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (NotesEndpoints.IsDuplicateKey(ex))
        {
            errors["label"] = ["Тег с таким названием уже есть."];
            throw ApiException.Validation(errors);
        }

        // Отдельного маршрута GET /api/tags/{name} нет, поэтому Location указывает на реальный список тегов владельца,
        // в котором созданный тег уже присутствует.
        return Results.Created("/api/tags", new TagDto(tag.Name, tag.Name, tag.Color, false));
    }
}
