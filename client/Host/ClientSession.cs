using System.Net;
using ShiftNote.Shared;
using ShiftNote.UI;

namespace ShiftNote.Client;

public sealed class ClientSession : IClientSession
{
    internal const string SessionExpiredMessage = "Сессия истекла. Войдите снова.";

    private static readonly TimeSpan RevokeTimeout = TimeSpan.FromSeconds(3);

    private readonly HttpClient _http;
    private readonly UiDispatcher _dispatcher;
    private readonly WebViewDataCleaner _webViewData;
    private readonly object _gate = new();

    // Поколение сессии растёт при каждом входе, выходе и принудительной очистке.
    // Асинхронные операции запоминают поколение на старте и применяют результат,
    // только если оно не изменилось: поздний ответ не должен трогать новую сессию.
    private long _epoch;

    private UserDto? _user;
    private string? _accessToken;
    private string? _refreshToken;
    private Task<RefreshResult>? _refreshTask;

    public ClientSession(HttpClient http, UiDispatcher dispatcher, WebViewDataCleaner webViewData)
    {
        _http = http;
        _dispatcher = dispatcher;
        _webViewData = webViewData;
    }

    internal enum RefreshResult
    {
        Refreshed,
        SessionEnded,
        Stale,
    }

    internal enum InvalidateResult
    {
        SessionEnded,
        Stale,
        Superseded,
    }

    internal readonly record struct SessionSnapshot(long Epoch, string? AccessToken);

    internal readonly record struct SessionState(long Epoch, bool IsAuthenticated, int? UserId, string? Login);

    public event Action? Changed;

    public event Action? Reset;

    public bool LastCleanupSucceeded { get; private set; }

    public UserDto? User
    {
        get
        {
            lock (_gate)
                return _user;
        }
    }

    public bool IsAuthenticated
    {
        get
        {
            lock (_gate)
                return _accessToken is not null && _user is not null;
        }
    }

    public Task LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthenticateAsync("api/auth/login", request, cancellationToken);
    }

    public Task RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthenticateAsync("api/auth/register", request, cancellationToken);
    }

    private async Task AuthenticateAsync(string url, object request, CancellationToken cancellationToken)
    {
        var epoch = CurrentEpoch();
        AuthResponse auth;
        try
        {
            auth = await HttpJson.PostAsync<AuthResponse>(_http, url, request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!IsCurrent(epoch))
        {
            // запрос входа устарел вместе с поколением: его ошибка уже не относится к текущей сессии
            throw new SessionChangedException();
        }

        await ApplyNewAuthAsync(auth, epoch).ConfigureAwait(false);
    }

    public async Task LogoutAsync()
    {
        string? refreshToken;
        bool hadSession;

        lock (_gate)
        {
            hadSession = _user is not null || _accessToken is not null || _refreshToken is not null;
            refreshToken = _refreshToken;
            ClearLocked();
        }

        if (hadSession)
            await CleanupAsync(notify: true).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(refreshToken))
            await RevokeBestEffortAsync(refreshToken).ConfigureAwait(false);
    }

    internal SessionSnapshot Snapshot()
    {
        lock (_gate)
            return new SessionSnapshot(_epoch, _accessToken);
    }

    internal SessionState GetState()
    {
        lock (_gate)
            return new SessionState(_epoch, _accessToken is not null && _user is not null, _user?.Id, _user?.Login);
    }

    internal long CurrentEpoch()
    {
        lock (_gate)
            return _epoch;
    }

    internal bool IsCurrent(long epoch)
    {
        lock (_gate)
            return _epoch == epoch;
    }

    internal async Task<RefreshResult> TryRefreshAsync(long epoch, string failedAccessToken, CancellationToken cancellationToken)
    {
        Task<RefreshResult>? refreshTask = null;
        TaskCompletionSource<RefreshResult>? owner = null;
        string? ownerRefreshToken = null;
        var hasRefreshToken = false;

        lock (_gate)
        {
            if (_epoch != epoch)
                return RefreshResult.Stale;

            if (_accessToken is not null && !string.Equals(_accessToken, failedAccessToken, StringComparison.Ordinal))
                return RefreshResult.Refreshed;

            if (!string.IsNullOrEmpty(_refreshToken))
            {
                hasRefreshToken = true;
                if (_refreshTask is null || _refreshTask.IsCompleted)
                {
                    owner = new TaskCompletionSource<RefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _refreshTask = owner.Task;
                    ownerRefreshToken = _refreshToken;
                }

                refreshTask = _refreshTask;
            }
        }

        if (!hasRefreshToken)
            return await EndCurrentAsync(epoch).ConfigureAwait(false);

        if (owner is not null)
            _ = RunRefreshAsync(owner, epoch, ownerRefreshToken!);

        try
        {
            // WaitAsync отменяет только ожидание этого вызывающего; общий refresh продолжает работу для остальных
            return await refreshTask!.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException) when (!IsCurrent(epoch))
        {
            return RefreshResult.Stale;
        }
    }

    private async Task RunRefreshAsync(TaskCompletionSource<RefreshResult> completion, long epoch, string refreshToken)
    {
        try
        {
            completion.TrySetResult(await RefreshCoreAsync(epoch, refreshToken).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
    }

    internal async Task<InvalidateResult> InvalidateAsync(long epoch, string rejectedAccessToken)
    {
        lock (_gate)
        {
            if (_epoch != epoch)
                return InvalidateResult.Stale;

            if (!string.Equals(_accessToken, rejectedAccessToken, StringComparison.Ordinal))
                return InvalidateResult.Superseded;

            ClearLocked();
        }

        await CleanupAsync(notify: true).ConfigureAwait(false);
        return InvalidateResult.SessionEnded;
    }

    private async Task ApplyNewAuthAsync(AuthResponse auth, long startEpoch)
    {
        ValidateAuth(auth);

        bool applied;
        string? replacedRefreshToken;
        lock (_gate)
        {
            applied = _epoch == startEpoch;
            replacedRefreshToken = applied ? _refreshToken : null;
            if (applied)
            {
                ClearLocked();
                _user = auth.User;
                _accessToken = auth.AccessToken;
                _refreshToken = auth.RefreshToken;
            }
        }

        if (!applied)
        {
            // Пока шёл вход, сессия уже сменилась: пару не применяем, а выданный refresh отзываем в фоне
            _ = RevokeBestEffortAsync(auth.RefreshToken);
            throw new SessionChangedException();
        }

        if (!string.IsNullOrEmpty(replacedRefreshToken) && !string.Equals(replacedRefreshToken, auth.RefreshToken, StringComparison.Ordinal))
            _ = RevokeBestEffortAsync(replacedRefreshToken);

        _dispatcher.Post(() => Changed?.Invoke());
    }

    private async Task<RefreshResult> RefreshCoreAsync(long epoch, string refreshToken)
    {
        using var request = HttpJson.CreateRequest(HttpMethod.Post, "api/auth/refresh", new RefreshRequest(refreshToken));
        using var response = await HttpJson.SendAsync(_http, request, CancellationToken.None).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            var auth = await HttpJson.ReadAsync<AuthResponse>(response, CancellationToken.None).ConfigureAwait(false);
            ValidateAuth(auth);

            var applied = false;
            lock (_gate)
            {
                if (_epoch == epoch)
                {
                    _user = auth.User;
                    _accessToken = auth.AccessToken;
                    _refreshToken = auth.RefreshToken;
                    _refreshTask = null;
                    applied = true;
                }
            }

            if (!applied)
            {
                // refresh завершился после выхода или смены аккаунта: новую пару не применяем и отзываем в фоне
                _ = RevokeBestEffortAsync(auth.RefreshToken);
                return RefreshResult.Stale;
            }

            _dispatcher.Post(() => Changed?.Invoke());
            return RefreshResult.Refreshed;
        }

        if (HttpJson.IsTransient(response.StatusCode))
            throw await HttpJson.CreateErrorAsync(response, CancellationToken.None).ConfigureAwait(false);

        return await EndCurrentAsync(epoch).ConfigureAwait(false);
    }

    private async Task<RefreshResult> EndCurrentAsync(long epoch)
    {
        lock (_gate)
        {
            if (_epoch != epoch)
                return RefreshResult.Stale;

            ClearLocked();
        }

        await CleanupAsync(notify: true).ConfigureAwait(false);
        return RefreshResult.SessionEnded;
    }

    // Вызывается только под _gate: начинает новое поколение и стирает токены.
    private void ClearLocked()
    {
        _epoch++;
        _user = null;
        _accessToken = null;
        _refreshToken = null;
        _refreshTask = null;
    }

    private async Task CleanupAsync(bool notify)
    {
        if (notify)
        {
            _dispatcher.Post(() =>
            {
                Reset?.Invoke();
                Changed?.Invoke();
            });
        }

        LastCleanupSucceeded = await _webViewData.ClearAsync().ConfigureAwait(false);
    }

    private async Task RevokeBestEffortAsync(string refreshToken)
    {
        try
        {
            using var timeout = new CancellationTokenSource(RevokeTimeout);
            await HttpJson.PostNoContentAsync(_http, "api/auth/logout", new RefreshRequest(refreshToken), timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            // отзыв на сервере — best effort: при недоступности сервера локальный выход уже выполнен
        }
    }

    private static void ValidateAuth(AuthResponse? auth)
    {
        if (auth is null || auth.User is null || string.IsNullOrEmpty(auth.AccessToken))
            throw new ApiException(HttpStatusCode.BadGateway, HttpJson.InvalidResponseMessage);
    }
}
