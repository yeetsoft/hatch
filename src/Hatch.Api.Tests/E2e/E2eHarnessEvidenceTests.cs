namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="E2eHarness.SaveEvidenceAsync"/>: a screenshot that throws is logged and the trace
/// is still saved. No browser needed.
/// </summary>
public class E2eHarnessEvidenceTests
{
    [Fact]
    public async Task AScreenshotThatThrows_IsLoggedAndTheTraceIsStillSaved()
    {
        var notes = new List<string>();
        var traced = false;

        await E2eHarness.SaveEvidenceAsync(
            () => throw new InvalidOperationException("Target crashed"),
            () => { traced = true; return Task.CompletedTask; },
            notes.Add);

        Assert.True(traced);
        Assert.Equal(["evidence screenshot failed: Target crashed"], notes);
    }

    [Fact]
    public async Task AScreenshotThatSucceeds_IsFollowedByTheTrace()
    {
        var order = new List<string>();

        await E2eHarness.SaveEvidenceAsync(
            () => { order.Add("screenshot"); return Task.CompletedTask; },
            () => { order.Add("trace"); return Task.CompletedTask; },
            _ => order.Add("note"));

        Assert.Equal(["screenshot", "trace"], order);
    }

    [Fact]
    public async Task ATraceThatThrows_IsNotSwallowed()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => E2eHarness.SaveEvidenceAsync(
            () => Task.CompletedTask,
            () => throw new InvalidOperationException("trace"),
            _ => { }));
    }
}
