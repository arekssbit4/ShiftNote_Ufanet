using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class IdleTrackerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);
    private DateTime _now = new(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);

    private IdleTracker CreateTracker() => new(Timeout, () => _now);

    private void Advance(TimeSpan span) => _now += span;

    [Fact]
    public void Login_StartsCountdown_ExpiresAfterTenMinutes()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromSeconds(1));
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void ChangedWithinSameGeneration_DoesNotExtendIdle()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        // имитация Changed после refresh токенов или фонового запроса: поколение и пользователь те же
        Advance(TimeSpan.FromMinutes(6));
        tracker.OnSessionChanged(1, true, 1, "op1");
        Advance(TimeSpan.FromMinutes(4));
        Assert.True(tracker.IsExpired);

        Advance(TimeSpan.FromSeconds(1));
        tracker.OnSessionChanged(1, true, 1, "op1");
        Assert.True(tracker.IsExpired);

        // даже если один тик пришёлся на момент Changed, таймер не должен сбрасываться
        var tracker2 = CreateTracker();
        tracker2.Touch();
        tracker2.OnSessionChanged(1, true, 1, "op1");
        Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(30));
        tracker2.OnSessionChanged(1, true, 1, "op1");
        Assert.False(tracker2.IsExpired);
        Advance(TimeSpan.FromSeconds(30));
        Assert.True(tracker2.IsExpired);
    }

    [Fact]
    public void RealActivity_Touch_ExtendsIdle()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(9));
        tracker.Touch();
        Advance(TimeSpan.FromMinutes(9));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void LogoutThenLoginSameAccount_StartsNewCountdown()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(8));
        tracker.OnSessionChanged(2, false, null, null);
        Advance(TimeSpan.FromMinutes(1));
        tracker.OnSessionChanged(3, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(9));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void NewLoginGeneration_SameUser_ExtendsIdle()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(9));
        tracker.OnSessionChanged(2, true, 1, "op1");
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(9));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void LoggedOutState_DoesNotRefreshIdle()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(9));
        tracker.OnSessionChanged(2, false, null, null);
        Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsExpired);

        // повторный Changed без входа (поколение выросло, но сессии нет) не должен продлевать простой
        tracker.OnSessionChanged(3, false, null, null);
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void InvalidTimeout_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IdleTracker(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IdleTracker(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void SetTimeout_ChangesExpiryOnTheFly()
    {
        var tracker = CreateTracker();
        tracker.Touch();
        tracker.OnSessionChanged(1, true, 1, "op1");

        Advance(TimeSpan.FromMinutes(5));
        tracker.SetTimeout(TimeSpan.FromMinutes(3));
        Assert.True(tracker.IsExpired);

        tracker.SetTimeout(TimeSpan.FromMinutes(15));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(9));
        Assert.False(tracker.IsExpired);

        Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.IsExpired);
    }

    [Fact]
    public void SetTimeout_InvalidRejected_AndKeepsPrevious()
    {
        var tracker = CreateTracker();

        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.SetTimeout(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.SetTimeout(TimeSpan.FromSeconds(-5)));
        Assert.Equal(Timeout, tracker.Timeout);
    }
}
