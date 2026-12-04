namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="SharedBrowsers"/>: one browser per engine for the process, and a new
/// one when the shared one has gone. Skips where Chromium is not installed.
/// In the Quartz collection like every browser case, so that closing the shared
/// browser here cannot land under a case that is using it.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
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
}
