namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="SharedBrowsers"/>: one browser per engine for the process, and a new
/// one when the shared one has gone. Skips where Chromium is not installed.
/// In a collection that does not run beside any other, because one case here closes the
/// shared browser, and that cannot land under a case that is using it. Only this class
/// waits for the rest; where no browser is installed its cases skip at once.
/// </summary>
[Collection(SharedBrowserClosedCollection.Name)]
public class SharedBrowsersTests
{
    [SkippableFact(Timeout = 120_000)]
    public async Task TwoAsks_GetTheSameBrowser()
    {
        var first = await SharedBrowsers.BrowserAsync();
        var second = await SharedBrowsers.BrowserAsync();

        Assert.Same(first, second);
        Assert.True(first.IsConnected);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AfterTheBrowserIsClosed_TheNextAskGetsAConnectedNewOne()
    {
        var first = await SharedBrowsers.BrowserAsync();
        await first.CloseAsync();

        var third = await SharedBrowsers.BrowserAsync();

        Assert.NotSame(first, third);
        Assert.True(third.IsConnected);
    }

    // The lease below runs everywhere: it takes the macOS decision as a parameter and needs no browser.

    [Fact]
    public async Task OnMacOs_TwoWebKitLeasesDoNotOverlap()
    {
        var gate = new WebKitGate(oneAtATime: true);

        var first = gate.Take();
        await first.Held.WaitAsync(TimeSpan.FromSeconds(5));

        var second = gate.Take();
        await Task.Delay(100);
        Assert.False(second.Held.IsCompleted, "a second WebKit case got in while the first held the lease");

        first.Release();
        await second.Held.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task OnMacOs_ReleasingLetsTheNextInOneAtATime()
    {
        var gate = new WebKitGate(oneAtATime: true);
        var first = gate.Take();
        var second = gate.Take();
        var third = gate.Take();
        await first.Held.WaitAsync(TimeSpan.FromSeconds(5));

        first.Release();
        await second.Held.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        Assert.False(third.Held.IsCompleted, "releasing one lease let two in");

        second.Release();
        await third.Held.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task OnMacOs_ReleasingTwiceGivesBackOnce()
    {
        var gate = new WebKitGate(oneAtATime: true);
        var first = gate.Take();
        var second = gate.Take();
        var third = gate.Take();
        await first.Held.WaitAsync(TimeSpan.FromSeconds(5));

        first.Release();
        await second.Held.WaitAsync(TimeSpan.FromSeconds(5));
        first.Release();

        await Task.Delay(100);
        Assert.False(third.Held.IsCompleted, "a lease released twice let a second case in");
    }

    [Fact]
    public async Task OnMacOs_ALeaseAbandonedByAThrowingLaunchIsReleased()
    {
        var gate = new WebKitGate(oneAtATime: true);

        // What the harness does: take it, launch, and give it back from disposal however the launch ended.
        var failing = gate.Take();
        try
        {
            await failing.Held;
            throw new InvalidOperationException("the launch threw");
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            failing.Release();
        }

        await gate.Take().Held.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task OnMacOs_ALeaseGivenUpOnWhileWaitingNeverTakesItsTurn()
    {
        var gate = new WebKitGate(oneAtATime: true);
        var first = gate.Take();
        var abandoned = gate.Take();
        var next = gate.Take();
        await first.Held.WaitAsync(TimeSpan.FromSeconds(5));

        // A case whose wait ran past its deadline: it is disposed without ever having been let in.
        abandoned.Release();
        first.Release();

        await next.Held.WaitAsync(TimeSpan.FromSeconds(5));

        // The abandoned lease did not take the turn and keep it: the lease after `next` is still reachable.
        next.Release();
        await gate.Take().Held.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task OffMacOs_WebKitLeasesAreHeldAtOnce()
    {
        var gate = new WebKitGate(oneAtATime: false);

        await gate.Take().Held.WaitAsync(TimeSpan.FromSeconds(5));
        await gate.Take().Held.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("webkit", 9, true, false)]
    [InlineData("webkit", 10, true, true)]
    [InlineData("webkit", 40, true, true)]
    [InlineData("webkit", 40, false, false)]
    [InlineData("chromium", 40, true, false)]
    public void WebKitIsRelaunchedOnMacOsOnly_AfterEnoughCases(string engine, int served, bool macOs, bool due) =>
        Assert.Equal(due, SharedBrowsers.RelaunchDue(engine, served, macOs));
}

/// <summary>
/// The collection <see cref="SharedBrowsersTests"/> is in. xunit runs a collection that disables
/// parallelization after the parallel ones have finished, one case at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SharedBrowserClosedCollection
{
    public const string Name = "Shared browser closed";
}
