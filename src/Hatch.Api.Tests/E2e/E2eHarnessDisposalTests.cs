namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="E2eHarness.DisposeAsync"/>'s own hard bound: the same shape
/// <see cref="DeadlineTests"/> already proves of <see cref="Deadline"/> alone,
/// but naming disposal's own phase - a stuck native call underneath a
/// bounded phase is still reported, with its own message, inside the outer
/// budget, rather than hanging the test host. No browser needed.
/// </summary>
public class E2eHarnessDisposalTests
{
    [Fact]
    public async Task ADisposalThatNeverCompletes_IsReportedInsideTheOuterBound()
    {
        var hard = new Deadline(TimeSpan.FromMilliseconds(20), () => "");

        var ex = await Assert.ThrowsAsync<DeadlineExceededException>(
            () => hard.BoundAsync("disposing the harness", () => Task.Delay(Timeout.Infinite)));

        Assert.Contains("disposing the harness", ex.Message, StringComparison.Ordinal);
    }
}
