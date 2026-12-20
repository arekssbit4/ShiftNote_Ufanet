using System.Globalization;

namespace ShiftNote.Client;

public sealed class IdleTracker
{
    private TimeSpan _timeout;
    private readonly Func<DateTime> _utcNow;
    private string? _identity;
    private DateTime _lastActivityUtc;

    public IdleTracker(TimeSpan timeout, Func<DateTime>? utcNow = null)
    {
        ValidateTimeout(timeout);
        _timeout = timeout;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public TimeSpan Timeout => _timeout;

    public bool IsExpired
    {
        get
        {
            var now = _utcNow();
            return now - _lastActivityUtc >= _timeout;
        }
    }

    public void SetTimeout(TimeSpan timeout)
    {
        ValidateTimeout(timeout);
        _timeout = timeout;
    }

    public void Touch()
    {
        _lastActivityUtc = _utcNow();
    }

    // Отсчёт простоя продлевает только новая сессия (вход) или явный Touch от реальной активности.
    // Changed того же поколения (refresh токенов, фоновые запросы) identity не меняет и таймер не двигает.
    public void OnSessionChanged(long generation, bool isAuthenticated, int? userId, string? login)
    {
        var identity = isAuthenticated && userId.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{generation}:{userId.Value}:{login}")
            : null;

        if (identity is not null && !string.Equals(identity, _identity, StringComparison.Ordinal))
            _lastActivityUtc = _utcNow();

        _identity = identity;
    }

    private static void ValidateTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }
}
