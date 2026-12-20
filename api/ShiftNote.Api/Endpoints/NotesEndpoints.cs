using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Endpoints;

public static class NotesEndpoints
{
    public static void MapNotesEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/notes").RequireAuthorization();
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapGet("/{id:int}", GetAsync);
        group.MapPut("/{id:int}", UpdateAsync);
        group.MapDelete("/{id:int}", DeleteAsync);
        group.MapPatch("/{id:int}/reminder", UpdateReminderAsync);
        group.MapPatch("/{id:int}/status", UpdateStatusAsync);
    }

    private static async Task<IResult> ListAsync(HttpContext http, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var ownerId = RequireOwner(user);
        var query = new NotesQuery(
            http.Request.Query["status"].FirstOrDefault(),
            http.Request.Query["tag"].FirstOrDefault(),
            http.Request.Query["q"].FirstOrDefault(),
            http.Request.Query["sort"].FirstOrDefault());

        var errors = NoteQueries.Validate(query);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var now = clock.GetUtcNow();
        var notes = await NoteQueries.Apply(db.Notes.AsNoTracking(), ownerId, query, now).ToListAsync(ct);
        return Results.Ok(notes.Select(n => ToDto(n, now)).ToList());
    }

    private static async Task<IResult> CreateAsync(NoteWriteRequest? request, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var ownerId = RequireOwner(user);
        var now = clock.GetUtcNow();

        // Валидация полей без БД, затем членство тега в тегах владельца.
        var preErrors = NoteRules.ValidateWrite(request, null, null, now);
        if (preErrors.Count > 0) throw ApiException.Validation(preErrors);

        var ownerTags = await LoadOwnerTagsAsync(db, ownerId, ct);
        var errors = NoteRules.ValidateWrite(request, null, ownerTags, now);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var resolvedTag = NoteTags.Resolve(request!.Tag, ownerTags)!;
        var note = new Note { OwnerId = ownerId };

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Атомарный инкремент счётчика владельца: строка users блокируется до коммита, поэтому параллельные создания получают разные номера.
        await db.Users.Where(u => u.Id == ownerId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.NextTicketNo, u => u.NextTicketNo + 1), ct);
        var nextTicketNo = await db.Users.AsNoTracking()
            .Where(u => u.Id == ownerId)
            .Select(u => u.NextTicketNo)
            .SingleOrDefaultAsync(ct);
        if (nextTicketNo == 0) throw ApiException.Unauthorized("Владелец не найден.");

        note.TicketNo = nextTicketNo - 1;
        NoteRules.ApplyCreate(note, request, resolvedTag, now);
        db.Notes.Add(note);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicateKey(ex))
        {
            throw ApiException.Conflict("Номер заявки уже занят, повторите попытку.");
        }
        await transaction.CommitAsync(ct);

        var dto = ToDto(note, now);
        return Results.Created($"/api/notes/{note.Id}", dto);
    }

    private static async Task<IResult> GetAsync(int id, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var note = await FindOwnedAsync(db, RequireOwner(user), id, tracking: false, ct);
        return Results.Ok(ToDto(note, clock.GetUtcNow()));
    }

    private static async Task<IResult> UpdateAsync(int id, NoteWriteRequest? request, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var ownerId = RequireOwner(user);
        var note = await FindOwnedAsync(db, ownerId, id, tracking: true, ct);
        var now = clock.GetUtcNow();
        var ownerTags = await LoadOwnerTagsAsync(db, ownerId, ct);
        var errors = NoteRules.ValidateWrite(request, note, ownerTags, now);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var resolvedTag = NoteTags.Resolve(request!.Tag, ownerTags)!;
        NoteRules.ApplyWrite(note, request, resolvedTag, now);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(note, now));
    }

    private static async Task<IResult> DeleteAsync(int id, ClaimsPrincipal user, ShiftNoteDb db, CancellationToken ct)
    {
        var note = await FindOwnedAsync(db, RequireOwner(user), id, tracking: true, ct);
        db.Notes.Remove(note);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateReminderAsync(int id, ReminderRequest? request, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var note = await FindOwnedAsync(db, RequireOwner(user), id, tracking: true, ct);
        var now = clock.GetUtcNow();
        var errors = NoteRules.ValidateReminder(note, request, now);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        NoteRules.ApplyReminder(note, request!, now);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(note, now));
    }

    private static async Task<IResult> UpdateStatusAsync(int id, NoteStatusRequest? request, ClaimsPrincipal user, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var errors = NoteRules.ValidateStatus(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var note = await FindOwnedAsync(db, RequireOwner(user), id, tracking: true, ct);
        var now = clock.GetUtcNow();
        NoteRules.ApplyStatus(note, NoteRules.NormalizeStatus(request!.Status), now);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(note, now));
    }

    private static Task<List<string>> LoadOwnerTagsAsync(ShiftNoteDb db, int ownerId, CancellationToken ct) =>
        db.UserTags.AsNoTracking()
            .Where(t => t.OwnerId == ownerId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => t.Name)
            .ToListAsync(ct);

    private static async Task<Note> FindOwnedAsync(ShiftNoteDb db, int ownerId, int id, bool tracking, CancellationToken ct)
    {
        var source = tracking ? db.Notes : db.Notes.AsNoTracking();
        return await source.SingleOrDefaultAsync(n => n.Id == id && n.OwnerId == ownerId, ct)
            ?? throw ApiException.NotFound();
    }

    internal static int RequireOwner(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        if (!int.TryParse(raw, out var id) || id <= 0)
            throw ApiException.Unauthorized("В токене нет идентификатора владельца.");
        return id;
    }

    internal static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is MySqlException { Number: 1062 };

    private static NoteDto ToDto(Note note, DateTimeOffset now) => new(
        note.Id,
        note.TicketNo,
        note.Text,
        note.Tag,
        note.Status,
        UtcTime.ToOffset(note.RemindAt),
        note.CbState,
        UtcTime.ToOffset(note.CreatedAt),
        UtcTime.ToOffset(note.UpdatedAt),
        NoteRules.IsOverdue(note.CbState, note.RemindAt, now));
}
