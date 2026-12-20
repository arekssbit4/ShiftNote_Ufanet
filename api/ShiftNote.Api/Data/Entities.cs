using ShiftNote.Api.Domain;

namespace ShiftNote.Api.Data;

public sealed class User
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Name { get; set; } = "";
    // Роль учётной записи (v0.5): 'operator' | 'admin'; тот же дефолт закреплён DEFAULT-ом в БД.
    public string Role { get; set; } = UserRoles.Operator;
    public int NextTicketNo { get; set; } = 1;
    public TimeSpan? LunchStart { get; set; }
    public TimeSpan? LunchEnd { get; set; }
    // Громкость звука уведомлений (v0.3): 0..100, по умолчанию 40; тот же дефолт закреплён DEFAULT-ом в БД.
    public int SoundVolume { get; set; } = SoundRules.DefaultVolume;
    public DateTime CreatedAt { get; set; }
    public List<Note> Notes { get; set; } = [];
    public List<RefreshToken> RefreshTokens { get; set; } = [];
    public List<UserTag> Tags { get; set; } = [];
}

public sealed class Note
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int TicketNo { get; set; }
    public string Text { get; set; } = "";
    public string Tag { get; set; } = NoteTags.Drugoe;
    public string Status { get; set; } = NoteStatuses.Open;
    public DateTime? RemindAt { get; set; }
    public string CbState { get; set; } = CallbackStates.None;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class UserTag
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class RefreshToken
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
