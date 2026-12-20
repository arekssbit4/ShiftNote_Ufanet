using ShiftNote.Shared;

namespace ShiftNote.UI;

public interface IShiftNoteApi
{
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken = default);
    Task RevokeAsync(RefreshRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NoteDto>> GetNotesAsync(NotesQuery query, CancellationToken cancellationToken = default);
    Task<NoteDto> GetNoteAsync(int id, CancellationToken cancellationToken = default);
    Task<NoteDto> SaveNoteAsync(int? id, NoteWriteRequest request, CancellationToken cancellationToken = default);
    Task DeleteNoteAsync(int id, CancellationToken cancellationToken = default);
    Task<NoteDto> UpdateReminderAsync(int id, ReminderRequest request, CancellationToken cancellationToken = default);
    Task<NoteDto> UpdateStatusAsync(int id, NoteStatusRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken = default);
    Task<TagDto> CreateTagAsync(TagCreateRequest request, CancellationToken cancellationToken = default);
    Task<ScheduleDto> GetScheduleAsync(CancellationToken cancellationToken = default);
    Task<ScheduleDto> SaveScheduleAsync(ScheduleWriteRequest request, CancellationToken cancellationToken = default);
    Task<SoundSettingsDto> GetSoundAsync(CancellationToken cancellationToken = default);
    Task<SoundSettingsDto> SaveSoundAsync(int volume, CancellationToken cancellationToken = default);
    // Волна v0.5: администрирование пользователей (только роль admin; остальным сервер отвечает 403).
    Task<IReadOnlyList<AdminUserDto>> GetUsersAsync(CancellationToken cancellationToken = default);
    Task<AdminUserDto> CreateUserAsync(AdminUserCreateRequest request, CancellationToken cancellationToken = default);
    Task<AdminUserDto> UpdateUserAsync(int id, AdminUserUpdateRequest request, CancellationToken cancellationToken = default);
    Task DeleteUserAsync(int id, CancellationToken cancellationToken = default);
}

public interface IClientSession
{
    UserDto? User { get; }
    bool IsAuthenticated { get; }
    event Action? Changed;
    Task LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync();
}

public sealed record ReminderNotification(string Title, string Body);

public interface INativeNotifications
{
    Task ShowReminderAsync(ReminderNotification notification);
    void SetSoundVolume(int volumePercent);
}

public sealed record AppSettings(
    bool SoundEnabled,
    bool WindowsToastEnabled,
    bool AutostartEnabled,
    bool MinimizeToTray,
    int IdleLogoutMinutes);

public interface IAppSettingsStore
{
    Task<AppSettings> GetAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task PlayTestSoundAsync(int volumePercent, CancellationToken cancellationToken = default);
}
