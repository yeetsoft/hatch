using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3802's acceptance, rendered: the attention bar's read is sent only once
/// the board's own read has answered, or three seconds after the page opened,
/// whichever comes first. The badge still draws. Run at the desktop viewport in
/// Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit.
///
/// <para>The board's read is held at a route, and every request's time is kept
/// from a stopwatch started as the context opens. The cases assert order and a
/// lower bound only, never an upper bound a slow machine could miss: the slow
/// board is held until the attention read has been seen, so the ceiling is what
/// lets it through.</para>
/// </summary>
public class BackgroundReadsWaitTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The ceiling is three seconds from the frame mounting; the stopwatch starts a little before that, so this is a safe floor.</summary>
    private static readonly TimeSpan CeilingFloor = TimeSpan.FromSeconds(2.5);

    private static readonly Regex BoardRead = new(@"/api/board(\?.*)?$");
    private static readonly Regex AttentionRead = new(@"/api/attention(\?.*)?$");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAttentionRead_FollowsTheBoardsAnswer_AtTheDesktopProfile() =>
        RunAsync("BackgroundReadsFollowDesktop", "follows-desktop", null, boardHold: TimeSpan.FromSeconds(1.5), boardHeldUntilAttention: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAttentionRead_GoesAtTheCeiling_WhenTheBoardIsSlow_AtTheDesktopProfile() =>
        RunAsync("BackgroundReadsCeilingDesktop", "ceiling-desktop", null, boardHold: TimeSpan.Zero, boardHeldUntilAttention: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAttentionRead_FollowsTheBoardsAnswer_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BackgroundReadsFollowPhone", "follows-phone", DeviceProfile.IPhone14Pro, boardHold: TimeSpan.FromSeconds(1.5), boardHeldUntilAttention: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAttentionRead_GoesAtTheCeiling_WhenTheBoardIsSlow_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BackgroundReadsCeilingPhone", "ceiling-phone", DeviceProfile.IPhone14Pro, boardHold: TimeSpan.Zero, boardHeldUntilAttention: true);
    }

    private async Task RunAsync(string name, string label, DeviceProfile? profile, TimeSpan boardHold, bool boardHeldUntilAttention)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var clock = new Stopwatch();
            var attentionSent = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
            var boardAnswered = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);

            await harness.OpenAsync(deadline, baseUrl, "/", async context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.Method == "GET" && AttentionRead.IsMatch(request.Url)) attentionSent.TrySetResult(clock.Elapsed);
                };
                context.RequestFinished += (_, request) =>
                {
                    if (request.Method == "GET" && BoardRead.IsMatch(request.Url)) boardAnswered.TrySetResult(clock.Elapsed);
                };

                await context.RouteAsync(BoardRead, async route =>
                {
                    if (boardHeldUntilAttention)
                    {
                        // Held until the attention read has gone, so only the ceiling can have let it out.
                        await Task.WhenAny(attentionSent.Task, Task.Delay(TimeSpan.FromSeconds(30)));
                    }
                    else
                    {
                        await Task.Delay(boardHold);
                    }

                    await route.ContinueAsync();
                });

                clock.Start();
            });

            var sent = await deadline.BoundAsync("waiting for the attention read", () => attentionSent.Task);
            var answered = await deadline.BoundAsync("waiting for the board's answer", () => boardAnswered.Task);
            output.WriteLine($"board answered at {answered.TotalSeconds:F2} s, attention sent at {sent.TotalSeconds:F2} s");

            if (boardHeldUntilAttention)
            {
                Assert.True(sent >= CeilingFloor, $"the attention read went at {sent.TotalSeconds:F2} s, before the ceiling");
                Assert.True(sent < answered, "the board was held until the attention read went, so the ceiling is what sent it");
            }
            else
            {
                Assert.True(sent >= answered, $"the attention read went at {sent.TotalSeconds:F2} s, before the board answered at {answered.TotalSeconds:F2} s");
            }

            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.AttentionSelector);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }
}
