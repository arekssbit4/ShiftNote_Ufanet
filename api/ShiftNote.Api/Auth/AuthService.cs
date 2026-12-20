using System.Data;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;
using ShiftNote.Shared;

namespace ShiftNote.Api.Auth;

public sealed class AuthService(ShiftNoteDb db, JwtTokenService tokens, TimeProvider clock)
{
    private const int BcryptWorkFactor = 12;
    private const int LoginMin = 3;
    private const int LoginMax = 64;
    private const int PasswordMin = 8;
    private const int PasswordMaxBytes = 72;
    private const int NameMax = 128;

    public async Task<AuthResponse> RegisterAsync(RegisterRequest? request, CancellationToken ct)
    {
        var errors = ValidateRegistration(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var now = clock.GetUtcNow();
        var login = NormalizeLogin(request!.Login);
        var name = request.Name.Trim();

        if (await db.Users.AnyAsync(u => u.Login == login, ct))
            throw ApiException.Conflict("Логин уже занят.");

        var user = new User
        {
            Login = login,
            Name = name,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, BcryptWorkFactor),
            // Волна v0.5: саморегистрация всегда создаёт оператора — роль из тела запроса не берётся.
            Role = UserRoles.Operator,
            // Волна v0.5: при регистрации обед больше не назначается (оба NULL) — клиент спрашивает его при старте.
            LunchStart = null,
            LunchEnd = null,
            // Волна v0.3: громкость звука уведомлений по умолчанию 40 (как DEFAULT колонки users.sound_volume).
            SoundVolume = SoundRules.DefaultVolume,
            CreatedAt = now.UtcDateTime
        };
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicateKey(ex))
        {
            throw ApiException.Conflict("Логин уже занят.");
        }

        var rawRefresh = IssueRefreshToken(user.Id, now);
        await db.SaveChangesAsync(ct);
        return BuildResponse(user, rawRefresh, now);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest? request, CancellationToken ct)
    {
        var errors = ValidateLogin(request);
        if (errors.Count > 0) throw ApiException.Validation(errors);

        var login = NormalizeLogin(request!.Login);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Login == login, ct);
        if (user is null || !VerifyPassword(request.Password, user.PasswordHash))
            throw ApiException.Unauthorized("Неверный логин или пароль.");

        var now = clock.GetUtcNow();
        var rawRefresh = IssueRefreshToken(user.Id, now);
        await db.SaveChangesAsync(ct);
        return BuildResponse(user, rawRefresh, now);
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest? request, CancellationToken ct)
    {
        var raw = request?.RefreshToken?.Trim() ?? "";
        if (raw.Length == 0)
            throw ApiException.Validation(new Dictionary<string, string[]> { ["refreshToken"] = ["Нужен refresh-токен."] });

        var now = clock.GetUtcNow();
        var hash = RefreshTokenCodec.Hash(raw);

        // InnoDB может выбрать нашу транзакцию жертвой deadlock (1213) при параллельных запросах/вставках
        // в refresh_tokens — это транзиентная ошибка, транзакция уже откатана, повторяем попытку с чистым трекером.
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await RefreshInTransactionAsync(hash, now, ct);
            }
            catch (Exception ex) when (attempt < maxAttempts && IsTransientLockError(ex))
            {
                // IssueRefreshToken мог успеть добавить сущность до отката — убираем её, чтобы не вставилась дважды.
                db.ChangeTracker.Clear();
                await Task.Delay(Random.Shared.Next(5, 25), ct);
            }
        }
    }

    private async Task<AuthResponse> RefreshInTransactionAsync(string hash, DateTimeOffset now, CancellationToken ct)
    {
        var nowUtc = now.UtcDateTime;

        // READ COMMITTED обязателен: при дефолтном REPEATABLE READ массовый UPDATE по user_id в ветке reuse
        // берёт next-key/gap-локи на ix_refresh_tokens_user и удерживает лок уже отозванной строки, а победитель
        // в это же время вставляет новый токен в тот же индексный диапазон — встречная блокировка даёт deadlock 1213.
        // В READ COMMITTED InnoDB не ставит gap-локи на UPDATE-сканирование и снимает локи с несовпавших строк,
        // при этом claim по id по-прежнему сериализует гонку и сохраняет детекцию reuse.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var stored = await db.RefreshTokens.AsNoTracking()
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.User is null)
            throw ApiException.Unauthorized("Refresh-токен недействителен.");

        if (stored.RevokedAt is not null)
        {
            // Отозванный токен предъявили повторно — гасим все активные токены пользователя.
            await db.RefreshTokens
                .Where(t => t.UserId == stored.UserId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
            await transaction.CommitAsync(ct);
            throw ApiException.Unauthorized("Refresh-токен уже использован.");
        }

        if (stored.ExpiresAt <= nowUtc)
            throw ApiException.Unauthorized("Срок действия refresh-токена истёк.");

        // Атомарный захват: при гонке двух запросов с одним токеном обновит только один.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
        if (claimed != 1)
        {
            // Токен уже забрал параллельный запрос — повторное использование, гасим все активные токены пользователя.
            await db.RefreshTokens
                .Where(t => t.UserId == stored.UserId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
            await transaction.CommitAsync(ct);
            throw ApiException.Unauthorized("Refresh-токен уже использован.");
        }

        var rawRefresh = IssueRefreshToken(stored.UserId, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return BuildResponse(stored.User, rawRefresh, now);
    }

    public async Task LogoutAsync(RefreshRequest? request, CancellationToken ct)
    {
        var raw = request?.RefreshToken?.Trim() ?? "";
        if (raw.Length == 0)
            throw ApiException.Validation(new Dictionary<string, string[]> { ["refreshToken"] = ["Нужен refresh-токен."] });

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var hash = RefreshTokenCodec.Hash(raw);
        await db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
    }

    private string IssueRefreshToken(int userId, DateTimeOffset now)
    {
        var raw = RefreshTokenCodec.Generate();
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TokenHash = RefreshTokenCodec.Hash(raw),
            CreatedAt = now.UtcDateTime,
            ExpiresAt = now.AddDays(tokens.RefreshTokenDays).UtcDateTime
        });
        return raw;
    }

    private AuthResponse BuildResponse(User user, string rawRefresh, DateTimeOffset now)
    {
        var (accessToken, expiresAt) = tokens.CreateAccessToken(user, now);
        return new AuthResponse(new UserDto(user.Id, user.Login, user.Name, UserRoles.Normalize(user.Role)), accessToken, rawRefresh, expiresAt);
    }

    private static Dictionary<string, string[]> ValidateRegistration(RegisterRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        var login = request.Login?.Trim() ?? "";
        if (login.Length < LoginMin || login.Length > LoginMax)
            errors["login"] = [$"Логин — от {LoginMin} до {LoginMax} символов."];
        else if (!login.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_'))
            errors["login"] = ["Логин: буквы, цифры, точка, дефис и подчёркивание."];

        var password = request.Password ?? "";
        if (password.Length < PasswordMin)
            errors["password"] = [$"Пароль — не короче {PasswordMin} символов."];
        else if (Encoding.UTF8.GetByteCount(password) > PasswordMaxBytes)
            errors["password"] = [$"Пароль — не длиннее {PasswordMaxBytes} байт."];

        var name = request.Name?.Trim() ?? "";
        if (name.Length == 0)
            errors["name"] = ["Имя обязательно."];
        else if (name.Length > NameMax)
            errors["name"] = [$"Имя — не длиннее {NameMax} символов."];

        return errors;
    }

    private static Dictionary<string, string[]> ValidateLogin(LoginRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Тело запроса обязательно."];
            return errors;
        }

        if (string.IsNullOrWhiteSpace(request.Login)) errors["login"] = ["Логин обязателен."];
        if (string.IsNullOrEmpty(request.Password)) errors["password"] = ["Пароль обязателен."];
        return errors;
    }

    private static string NormalizeLogin(string login) => login.Trim().ToLowerInvariant();

    private static bool VerifyPassword(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }

    private static bool IsTransientLockError(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            // 1213 — ER_LOCK_DEADLOCK, 1205 — ER_LOCK_WAIT_TIMEOUT.
            if (current is MySqlException { Number: 1213 or 1205 })
                return true;
        }
        return false;
    }

    private static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is MySqlException { Number: 1062 };
}
