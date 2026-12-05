namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="E2eHarness.WaitForFunctionAsync"/>: an <c>async</c> function is polled
/// until it answers true, not taken as true at its first answer, which is what
/// Playwright's own wait does. Needs a browser and nothing else; skips where
/// Chromium is not installed.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class E2eHarnessWaitTests
{
    private const string Phase = "waiting for a thing that never comes";

    [SkippableFact(Timeout = 120_000)]
    public async Task WaitingOnAnAsyncFunctionThatAnswersFalse_TimesOut()
    {
        var harness = new E2eHarness(nameof(WaitingOnAnAsyncFunctionThatAnswersFalse_TimesOut));

        try
        {
            var deadline = new Deadline(TimeSpan.FromSeconds(60), harness.LogsSoFar);
            await harness.LaunchBrowserAsync(deadline);
            await harness.OpenAsync(deadline, "about:blank", "about:blank");

            var wait = new Deadline(TimeSpan.FromSeconds(3), harness.LogsSoFar);
            var thrown = await Assert.ThrowsAsync<DeadlineExceededException>(
                () => harness.WaitForFunctionAsync(wait, Phase, "async () => false"));

            Assert.Contains(Phase, thrown.Message);
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WaitingOnAnAsyncFunction_PollsUntilItAnswersTrue()
    {
        var harness = new E2eHarness(nameof(WaitingOnAnAsyncFunction_PollsUntilItAnswersTrue));

        try
        {
            var deadline = new Deadline(TimeSpan.FromSeconds(60), harness.LogsSoFar);
            await harness.LaunchBrowserAsync(deadline);
            await harness.OpenAsync(deadline, "about:blank", "about:blank");

            var wait = new Deadline(TimeSpan.FromSeconds(3), harness.LogsSoFar);
            await harness.WaitForFunctionAsync(wait, "counting to five", "async () => (window.n = (window.n ?? 0) + 1) >= 5");

            Assert.True(await harness.EvaluateAsync<bool>(deadline, "reading the counter", "() => window.n >= 5"));
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WaitingOnASyncFunction_StillWorks()
    {
        var harness = new E2eHarness(nameof(WaitingOnASyncFunction_StillWorks));

        try
        {
            var deadline = new Deadline(TimeSpan.FromSeconds(60), harness.LogsSoFar);
            await harness.LaunchBrowserAsync(deadline);
            await harness.OpenAsync(deadline, "about:blank", "about:blank");

            var wait = new Deadline(TimeSpan.FromSeconds(3), harness.LogsSoFar);
            await harness.WaitForFunctionAsync(wait, "matching the argument", "(n) => n === 7", 7);
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }
}
