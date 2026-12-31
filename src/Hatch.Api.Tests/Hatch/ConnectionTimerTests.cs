using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The count of opens in progress belongs to one <see cref="ConnectionTimer"/>,
/// which is one app's. No connection is opened: the interceptor reads nothing
/// of what EF hands it but the duration.
/// </summary>
public class ConnectionTimerTests
{
    [Fact]
    public void AnOpenBegunOnOneTimer_IsNotCountedByAnother()
    {
        var one = new ConnectionTimer();
        var other = new ConnectionTimer();

        one.ConnectionOpening(null!, null!, default);

        Assert.Equal(1, one.Waiting);
        Assert.Equal(0, other.Waiting);

        one.ConnectionOpened(null!, new ConnectionEndEventData(
            null!, null!, null!, null, Guid.NewGuid(), false, DateTimeOffset.UtcNow, TimeSpan.Zero));

        Assert.Equal(0, one.Waiting);
        Assert.Equal(0, other.Waiting);
    }

    [Fact]
    public void AnOpenInsideATally_IsCountedForThatRoute_AndAnOpenOutsideOneInWaitingAlone()
    {
        var timer = new ConnectionTimer();
        var end = new ConnectionEndEventData(
            null!, null!, null!, null, Guid.NewGuid(), false, DateTimeOffset.UtcNow, TimeSpan.Zero);

        using (ScanTally.Begin("api/x"))
        {
            timer.ConnectionOpening(null!, null!, default);

            Assert.Equal(1, timer.Waiting);
            Assert.Equal(1, timer.WaitingFor("api/x"));
            Assert.Equal(0, timer.WaitingFor("api/y"));

            timer.ConnectionOpened(null!, end);

            Assert.Equal(0, timer.Waiting);
            Assert.Equal(0, timer.WaitingFor("api/x"));
        }

        timer.ConnectionOpening(null!, null!, default);

        Assert.Equal(1, timer.Waiting);
        Assert.Equal(0, timer.WaitingFor("api/x"));
        Assert.Equal(0, timer.WaitingFor("api/y"));

        timer.ConnectionOpened(null!, end);

        Assert.Equal(0, timer.Waiting);
    }
}
