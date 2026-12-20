using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Endpoints;

/// <summary>
/// Админка пользователей (волна v0.5): список, создание, обновление и удаление учётных записей.
/// Вся группа закрыта политикой "Admin" (claim role=admin в access-токене): аноним → 401 problem+json,
/// оператор → 403 problem+json. Самозащита: нельзя сменить роль или удалить собственную учётную запись.
/// </summary>
public static class AdminUsersEndpoints
{
    private const int BcryptWorkFactor = 12;

    public static void MapAdminUsersEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/users").RequireAuthorization(UserRoles.AdminPolicy);
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapPut("/{id:int}", UpdateAsync);
        group.MapDelete("/{id:int}", DeleteAsync);
    }

    private static async Task<IResult> ListAsync(ShiftNoteDb db, CancellationToken ct)
    {
        // Порядок — по Id; NotesCount — число заметок владельца (коррелированный COUNT по notes).
        var rows = await db.Users.AsNoTracking()
            .OrderBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                u.Login,
                u.Name,
                u.Role,
                u.LunchStart,
                u.LunchEnd,
                u.SoundVolume,
                u.CreatedAt,
                NotesCount = db.Notes.Count(n => n.OwnerId == u.Id)
            })
            .ToListAsync(ct);

        return Results.Ok(rows.Select(r => ToDto(
            r.Id, r.Login, r.Name, r.Role, r.LunchStart, r.LunchEnd, r.SoundVolume, r.CreatedAt, r.NotesCount)).ToList());
    }

    private static async Task<IResult> CreateAsync(AdminUserCreateRequest? request, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var errors = AdminUserRules.ValidateCreate(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var login = AdminUserRules.NormalizeLogin(request!.Login);
        if (await db.Users.AnyAsync(u => u.Login == login, ct))
            throw ApiException.Conflict("Логин уже занят.");

        var now = clock.GetUtcNow();
        var user = new User
        {
            Login = login,
            Name = AdminUserRules.NormalizeName(request.Name),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, BcryptWorkFactor),
            // null/пусто → operator; валидация выше уже гарантирует operator|admin.
            Role = UserRoles.Normalize(request.Role),
            // Дефолты нового пользователя: громкость 40, нумерация заявок с 1, обед — как в запросе (оба null = выключен).
            SoundVolume = SoundRules.DefaultVolume,
            NextTicketNo = 1,
            CreatedAt = now.UtcDateTime
        };
        ScheduleRules.Apply(user, ScheduleRules.Normalize(new ScheduleWriteRequest(request.LunchStart, request.LunchEnd)));

        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (NotesEndpoints.IsDuplicateKey(ex))
        {
            throw ApiException.Conflict("Логин уже занят.");
        }

        // Отдельного GET /api/admin/users/{id} нет, поэтому Location указывает на реальный список пользователей.
        return Results.Created("/api/admin/users", ToDto(user.Id, user.Login, user.Name, user.Role, user.LunchStart,
            user.LunchEnd, user.SoundVolume, user.CreatedAt, notesCount: 0));
    }

    private static async Task<IResult> UpdateAsync(
        int id, AdminUserUpdateRequest? request, ClaimsPrincipal principal, ShiftNoteDb db, TimeProvider clock, CancellationToken ct)
    {
        var actorId = NotesEndpoints.RequireOwner(principal);

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiException.NotFound("Пользователь не найден.");

        var errors = AdminUserRules.ValidateUpdate(request, id, actorId, UserRoles.Normalize(user.Role));
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var login = AdminUserRules.NormalizeLogin(request!.Login);
        if (await db.Users.AnyAsync(u => u.Login == login && u.Id != id, ct))
            throw ApiException.Conflict("Логин уже занят.");

        var now = clock.GetUtcNow();
        user.Login = login;
        user.Name = AdminUserRules.NormalizeName(request.Name);
        user.Role = UserRoles.Normalize(request.Role);
        // Оба null очищают обед; иначе — канонический "HH:mm" (валидация уже пройдена).
        ScheduleRules.Apply(user, ScheduleRules.Normalize(new ScheduleWriteRequest(request.LunchStart, request.LunchEnd)));

        var passwordChanged = !string.IsNullOrWhiteSpace(request.NewPassword);
        if (passwordChanged)
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, BcryptWorkFactor);

        // Сохранение пользователя и отзыв сессий — одной транзакцией: при смене пароля все активные
        // refresh-токены пользователя отзываются (revoked_at = now), старые сессии больше не обновляются.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (NotesEndpoints.IsDuplicateKey(ex))
        {
            throw ApiException.Conflict("Логин уже занят.");
        }

        if (passwordChanged)
        {
            var nowUtc = now.UtcDateTime;
            await db.RefreshTokens
                .Where(t => t.UserId == id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
        }
        await transaction.CommitAsync(ct);

        var notesCount = await db.Notes.CountAsync(n => n.OwnerId == id, ct);
        return Results.Ok(ToDto(user.Id, user.Login, user.Name, user.Role, user.LunchStart, user.LunchEnd,
            user.SoundVolume, user.CreatedAt, notesCount));
    }

    private static async Task<IResult> DeleteAsync(int id, ClaimsPrincipal principal, ShiftNoteDb db, CancellationToken ct)
    {
        var actorId = NotesEndpoints.RequireOwner(principal);
        if (id == actorId)
            throw ApiException.Conflict("Нельзя удалить собственную учётную запись.");

        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == id, ct))
            throw ApiException.NotFound("Пользователь не найден.");

        // Удаляем зависимости явно в транзакции, не полагаясь только на ON DELETE CASCADE:
        // заметки, свои теги и refresh-токены, затем саму учётную запись.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Notes.Where(n => n.OwnerId == id).ExecuteDeleteAsync(ct);
        await db.UserTags.Where(t => t.OwnerId == id).ExecuteDeleteAsync(ct);
        await db.RefreshTokens.Where(t => t.UserId == id).ExecuteDeleteAsync(ct);
        var deleted = await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            // Пользователя успели удалить параллельно — откатываем удаление его зависимостей и отвечаем 404.
            await transaction.RollbackAsync(ct);
            throw ApiException.NotFound("Пользователь не найден.");
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static AdminUserDto ToDto(
        int id, string login, string name, string role, TimeSpan? lunchStart, TimeSpan? lunchEnd,
        int soundVolume, DateTime createdAt, int notesCount)
    {
        var lunch = ScheduleRules.ToDto(lunchStart, lunchEnd);
        return new AdminUserDto(
            id,
            login,
            name,
            UserRoles.Normalize(role),
            lunch.LunchStart,
            lunch.LunchEnd,
            Math.Clamp(soundVolume, SoundRules.MinVolume, SoundRules.MaxVolume),
            UtcTime.ToOffset(createdAt),
            notesCount);
    }
}
