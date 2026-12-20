using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

/// <summary>
/// Предикат «поднимать ли окно при перезвоне» (P1-1): скрытое в трей или свёрнутое окно
/// напоминание не должно восстанавливать/активировать; TopMost — только для видимого окна.
/// </summary>
public sealed class ReminderWindowPolicyTests
{
    [Theory]
    [InlineData(true, false, true)]  // окно видимо и не свёрнуто — поднимаем (TopMost 10 с)
    [InlineData(true, true, false)]  // свёрнуто — не трогаем, только звук и тост
    [InlineData(false, false, false)] // скрыто в трей — не трогаем, только звук и тост
    [InlineData(false, true, false)]  // скрыто и свёрнуто — не трогаем
    public void ShouldRaise_OnlyForVisibleNonMinimizedWindow(bool visible, bool minimized, bool expected)
    {
        Assert.Equal(expected, ReminderWindowPolicy.ShouldRaise(visible, minimized));
    }
}
