namespace ShiftNote.Shared;

public sealed record RegisterRequest(string Login, string Password, string Name);
public sealed record LoginRequest(string Login, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record UserDto(int Id, string Login, string Name, string Role = "operator");
public sealed record AuthResponse(UserDto User, string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

// Волна v0.5 «Админка»: управление пользователями доступно только роли admin.
public sealed record AdminUserDto(int Id, string Login, string Name, string Role, string? LunchStart, string? LunchEnd, int SoundVolume, DateTimeOffset CreatedAt, int NotesCount);
public sealed record AdminUserCreateRequest(string Login, string Password, string Name, string? Role = null, string? LunchStart = null, string? LunchEnd = null);
public sealed record AdminUserUpdateRequest(string Login, string Name, string Role, string? LunchStart, string? LunchEnd, string? NewPassword = null);
public sealed record NotesQuery(string? Status = null, string? Tag = null, string? Q = null, string? Sort = null);
public sealed record NoteWriteRequest(string Text, string Tag, DateTimeOffset? RemindAt);
public sealed record NoteStatusRequest(string Status);
public sealed record ReminderRequest(string Action, DateTimeOffset? RemindAt = null);
public sealed record TagDto(string Key, string Label, string Color, bool IsSystem);
public sealed record TagCreateRequest(string Label, string? Color = null);
public sealed record NoteDto(int Id, int TicketNo, string Text, string Tag, string Status, DateTimeOffset? RemindAt, string CbState, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, bool IsOverdue);

// Волна v0.3 «Обед»: личный обед оператора. Время — строка "HH:mm" (локальное время оператора) или null;
// оба null — обед не учитывается. Контракт описан в docs/operator-day.md.
public sealed record ScheduleDto(string? LunchStart, string? LunchEnd);
public sealed record ScheduleWriteRequest(string? LunchStart, string? LunchEnd);

// Волна v0.3: громкость звука уведомлений за оператором (0..100, 100 = полный уровень встроенного
// сигнала, 0 = без звука), по умолчанию 40. Хранится в users.sound_volume.
public sealed record SoundSettingsDto(int SoundVolume);
public sealed record SoundSettingsWriteRequest(int? SoundVolume);
