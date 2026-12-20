using System.Net;
using System.Net.Http.Headers;
using ShiftNote.Shared;
using ShiftNote.UI;

namespace ShiftNote.Client;

public sealed class ShiftNoteApiClient : IShiftNoteApi
{
    private const string NotesUrl = "api/notes";
    private const string TagsUrl = "api/tags";
    private const string ScheduleUrl = "api/me/schedule";
    private const string SoundUrl = "api/me/sound";
    private const string AdminUsersUrl = "api/admin/users";

    private static readonly HashSet<string> ReminderActions = new(StringComparer.Ordinal) { "set", "snooze", "done", "missed" };
    private static readonly HashSet<string> NoteStatuses = new(StringComparer.Ordinal) { "open", "done" };

    private readonly HttpClient _http;
    private readonly ClientSession _session;

    public ShiftNoteApiClient(HttpClient http, ClientSession session)
    {
        _http = http;
        _session = session;
    }

    public Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return HttpJson.PostAsync<AuthResponse>(_http, "api/auth/register", request, cancellationToken);
    }

    public Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return HttpJson.PostAsync<AuthResponse>(_http, "api/auth/login", request, cancellationToken);
    }

    public Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return HttpJson.PostAsync<AuthResponse>(_http, "api/auth/refresh", request, cancellationToken);
    }

    public Task RevokeAsync(RefreshRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return HttpJson.PostNoContentAsync(_http, "api/auth/logout", request, cancellationToken);
    }

    public Task<IReadOnlyList<NoteDto>> GetNotesAsync(NotesQuery query, CancellationToken cancellationToken = default)
    {
        return ReadAuthorizedAsync<IReadOnlyList<NoteDto>>(HttpMethod.Get, BuildNotesUrl(query), null, cancellationToken);
    }

    public Task<NoteDto> GetNoteAsync(int id, CancellationToken cancellationToken = default)
    {
        EnsureId(id);
        return ReadAuthorizedAsync<NoteDto>(HttpMethod.Get, $"{NotesUrl}/{id}", null, cancellationToken);
    }

    public Task<NoteDto> SaveNoteAsync(int? id, NoteWriteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (id.HasValue)
            EnsureId(id.Value);

        var method = id.HasValue ? HttpMethod.Put : HttpMethod.Post;
        var url = id.HasValue ? $"{NotesUrl}/{id.Value}" : NotesUrl;
        return ReadAuthorizedAsync<NoteDto>(method, url, request, cancellationToken);
    }

    public async Task DeleteNoteAsync(int id, CancellationToken cancellationToken = default)
    {
        EnsureId(id);
        var epoch = _session.CurrentEpoch();
        using var response = await SendAuthorizedAsync(epoch, HttpMethod.Delete, $"{NotesUrl}/{id}", null, cancellationToken).ConfigureAwait(false);
        EnsureCurrent(epoch);
        try
        {
            await HttpJson.EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!_session.IsCurrent(epoch))
        {
            throw Stale();
        }

        EnsureCurrent(epoch);
    }

    public Task<NoteDto> UpdateReminderAsync(int id, ReminderRequest request, CancellationToken cancellationToken = default)
    {
        EnsureId(id);
        ArgumentNullException.ThrowIfNull(request);

        var action = request.Action?.Trim().ToLowerInvariant();
        if (action is null || !ReminderActions.Contains(action))
            throw new ArgumentException("Неизвестное действие напоминания. Допустимы: set, snooze, done, missed.", nameof(request));

        return ReadAuthorizedAsync<NoteDto>(
            HttpMethod.Patch,
            $"{NotesUrl}/{id}/reminder",
            new ReminderRequest(action, request.RemindAt),
            cancellationToken);
    }

    public Task<NoteDto> UpdateStatusAsync(int id, NoteStatusRequest request, CancellationToken cancellationToken = default)
    {
        EnsureId(id);
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status?.Trim().ToLowerInvariant();
        if (status is null || !NoteStatuses.Contains(status))
            throw new ArgumentException("Неизвестный статус заметки. Допустимы: open, done.", nameof(request));

        return ReadAuthorizedAsync<NoteDto>(
            HttpMethod.Patch,
            $"{NotesUrl}/{id}/status",
            new NoteStatusRequest(status),
            cancellationToken);
    }

    public Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        return ReadAuthorizedAsync<IReadOnlyList<TagDto>>(HttpMethod.Get, TagsUrl, null, cancellationToken);
    }

    public Task<TagDto> CreateTagAsync(TagCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // сервер отвечает 201 Created с телом TagDto; ReadAsync принимает любой 2xx
        return ReadAuthorizedAsync<TagDto>(HttpMethod.Post, TagsUrl, request, cancellationToken);
    }

    public Task<ScheduleDto> GetScheduleAsync(CancellationToken cancellationToken = default)
    {
        return ReadAuthorizedAsync<ScheduleDto>(HttpMethod.Get, ScheduleUrl, null, cancellationToken);
    }

    public Task<ScheduleDto> SaveScheduleAsync(ScheduleWriteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Пустое/пробельное время приводим к null (оба null — обед не учитывается); формат "HH:mm" проверяет сервер.
        var normalized = new ScheduleWriteRequest(NormalizeTime(request.LunchStart), NormalizeTime(request.LunchEnd));
        return ReadAuthorizedAsync<ScheduleDto>(HttpMethod.Put, ScheduleUrl, normalized, cancellationToken);
    }

    private static string? NormalizeTime(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public Task<SoundSettingsDto> GetSoundAsync(CancellationToken cancellationToken = default)
    {
        return ReadAuthorizedAsync<SoundSettingsDto>(HttpMethod.Get, SoundUrl, null, cancellationToken);
    }

    public Task<SoundSettingsDto> SaveSoundAsync(int volume, CancellationToken cancellationToken = default)
    {
        // Диапазон 0..100 проверяет сервер; клиент отправляет выбранное значение как есть.
        return ReadAuthorizedAsync<SoundSettingsDto>(
            HttpMethod.Put,
            SoundUrl,
            new SoundSettingsWriteRequest(volume),
            cancellationToken);
    }

    // Волна v0.5: администрирование пользователей. Тело запросов уходит как есть, проверки — на сервере.
    public Task<IReadOnlyList<AdminUserDto>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        return ReadAuthorizedAsync<IReadOnlyList<AdminUserDto>>(HttpMethod.Get, AdminUsersUrl, null, cancellationToken);
    }

    public Task<AdminUserDto> CreateUserAsync(AdminUserCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // сервер отвечает 201 Created с телом AdminUserDto; ReadAuthorizedAsync принимает любой 2xx
        return ReadAuthorizedAsync<AdminUserDto>(HttpMethod.Post, AdminUsersUrl, request, cancellationToken);
    }

    public Task<AdminUserDto> UpdateUserAsync(int id, AdminUserUpdateRequest request, CancellationToken cancellationToken = default)
    {
        EnsureUserId(id);
        ArgumentNullException.ThrowIfNull(request);
        return ReadAuthorizedAsync<AdminUserDto>(HttpMethod.Put, $"{AdminUsersUrl}/{id}", request, cancellationToken);
    }

    public async Task DeleteUserAsync(int id, CancellationToken cancellationToken = default)
    {
        EnsureUserId(id);
        var epoch = _session.CurrentEpoch();
        using var response = await SendAuthorizedAsync(epoch, HttpMethod.Delete, $"{AdminUsersUrl}/{id}", null, cancellationToken).ConfigureAwait(false);
        EnsureCurrent(epoch);
        try
        {
            await HttpJson.EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!_session.IsCurrent(epoch))
        {
            throw Stale();
        }

        EnsureCurrent(epoch);
    }

    // Запрос и чтение ответа привязаны к поколению сессии: выход или смена аккаунта
    // в любой момент до возврата данных превращает результат в SessionChangedException.
    private async Task<T> ReadAuthorizedAsync<T>(HttpMethod method, string relativeUrl, object? body, CancellationToken cancellationToken)
    {
        var epoch = _session.CurrentEpoch();
        using var response = await SendAuthorizedAsync(epoch, method, relativeUrl, body, cancellationToken).ConfigureAwait(false);
        EnsureCurrent(epoch);

        T result;
        try
        {
            result = await HttpJson.ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!_session.IsCurrent(epoch))
        {
            throw Stale();
        }

        EnsureCurrent(epoch);
        return result;
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(long epoch, HttpMethod method, string relativeUrl, object? body, CancellationToken cancellationToken)
    {
        var snapshot = _session.Snapshot();
        if (snapshot.Epoch != epoch)
            throw Stale();

        var token = snapshot.AccessToken;
        if (string.IsNullOrEmpty(token))
            throw new ApiException(HttpStatusCode.Unauthorized, "Требуется вход в систему.");

        var response = await SendOnceAsync(epoch, method, relativeUrl, body, token, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;
        response.Dispose();

        var refresh = await _session.TryRefreshAsync(epoch, token, cancellationToken).ConfigureAwait(false);
        switch (refresh)
        {
            case ClientSession.RefreshResult.Stale:
                throw Stale();
            case ClientSession.RefreshResult.SessionEnded:
                throw new ApiException(HttpStatusCode.Unauthorized, ClientSession.SessionExpiredMessage);
        }

        // refresh в том же поколении: пользователь тот же, повторяем ровно один раз с актуальным токеном
        var retry = _session.Snapshot();
        if (retry.Epoch != epoch)
            throw Stale();
        if (string.IsNullOrEmpty(retry.AccessToken))
            throw new ApiException(HttpStatusCode.Unauthorized, ClientSession.SessionExpiredMessage);

        response = await SendOnceAsync(epoch, method, relativeUrl, body, retry.AccessToken, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        var rejectedToken = retry.AccessToken;
        response.Dispose();

        var invalidated = await _session.InvalidateAsync(epoch, rejectedToken).ConfigureAwait(false);
        if (invalidated != ClientSession.InvalidateResult.SessionEnded)
            throw Stale();

        throw new ApiException(HttpStatusCode.Unauthorized, ClientSession.SessionExpiredMessage);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(long epoch, HttpMethod method, string relativeUrl, object? body, string accessToken, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            using var request = HttpJson.CreateRequest(method, relativeUrl, body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            response = await HttpJson.SendAsync(_http, request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!_session.IsCurrent(epoch))
        {
            throw Stale();
        }

        if (!_session.IsCurrent(epoch))
        {
            response.Dispose();
            throw Stale();
        }

        return response;
    }

    private void EnsureCurrent(long epoch)
    {
        if (!_session.IsCurrent(epoch))
            throw Stale();
    }

    private static SessionChangedException Stale() => new();

    private static string BuildNotesUrl(NotesQuery? query)
    {
        if (query is null)
            return NotesUrl;

        var parameters = new List<string>(4);
        AddParameter(parameters, "status", query.Status);
        AddParameter(parameters, "tag", query.Tag);
        AddParameter(parameters, "q", query.Q);
        AddParameter(parameters, "sort", query.Sort);

        return parameters.Count == 0 ? NotesUrl : $"{NotesUrl}?{string.Join("&", parameters)}";
    }

    private static void AddParameter(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            parameters.Add($"{name}={Uri.EscapeDataString(value.Trim())}");
    }

    private static void EnsureId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Идентификатор заметки должен быть положительным.");
    }

    private static void EnsureUserId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Идентификатор пользователя должен быть положительным.");
    }
}
