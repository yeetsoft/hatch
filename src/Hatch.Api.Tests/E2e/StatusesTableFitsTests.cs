using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The Statuses table scrolls sideways inside its card rather than being cut
/// off by it: at a 1230px desktop window and at the <c>iPhone 14 Pro</c>
/// profile the page itself never scrolls sideways, and the last status's Delete
/// button can be scrolled to and hit. The phone case is skipped where WebKit is
/// not installed or is frozen, the same as <see cref="TypesOnlyFitsPhoneTests"/>.
/// The button is never pressed: Delete has no confirm step, so a press would
/// delete the status.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class StatusesTableFitsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Scroller = ".hatch-statuses-card .hatch-table-scroll--scroll";

    private const string LastDelete = ".hatch-statuses-card tbody tr:last-child button:text-is(\"Delete\")";

    /// <summary>Where the scroller and the last Delete button stand once the button has been scrolled to, and what is on top at its centre.</summary>
    private const string MeasureScript = """
        () => {
          const scroller = document.querySelector('.hatch-statuses-card .hatch-table-scroll--scroll');
          const buttons = document.querySelectorAll('.hatch-statuses-card tbody tr:last-child button');
          const del = [...buttons].find((b) => b.textContent.trim() === 'Delete');
          del.scrollIntoView({ block: 'nearest', inline: 'center' });
          const box = del.getBoundingClientRect();
          const area = scroller.getBoundingClientRect();
          const top = document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2);
          return {
            pageScrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
            scrollerScrollWidth: scroller.scrollWidth,
            scrollerClientWidth: scroller.clientWidth,
            insideScroller: box.left >= area.left - 0.5 && box.right <= area.right + 0.5,
            insideWindow: box.left >= 0 && box.right <= window.innerWidth,
            hit: top === del || del.contains(top),
          };
        }
        """;

    private sealed record Measured(
        double PageScrollWidth, double InnerWidth, double ScrollerScrollWidth, double ScrollerClientWidth,
        bool InsideScroller, bool InsideWindow, bool Hit);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheStatusesTable_ReachesEveryControlAt1230() =>
        RunAsync("StatusesTableFitsDesktop", profile: null, mustOverflow: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheStatusesTable_ScrollsInsideItsCardAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("StatusesTableFitsPhone", DeviceProfile.IPhone14Pro, mustOverflow: true);
    }

    private async Task RunAsync(string name, DeviceProfile? profile, bool mustOverflow)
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

            await harness.OpenAsync(deadline, baseUrl, "/statuses");
            if (profile is null) await harness.SetViewportAsync(deadline, 1230, 800);
            await harness.WaitForVisibleAsync(deadline, Scroller);
            await harness.WaitForVisibleAsync(deadline, LastDelete);

            var read = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the table", MeasureScript);
            var m = new Measured(
                read.GetProperty("pageScrollWidth").GetDouble(), read.GetProperty("innerWidth").GetDouble(),
                read.GetProperty("scrollerScrollWidth").GetDouble(), read.GetProperty("scrollerClientWidth").GetDouble(),
                read.GetProperty("insideScroller").GetBoolean(), read.GetProperty("insideWindow").GetBoolean(), read.GetProperty("hit").GetBoolean());
            output.WriteLine(m.ToString());

            Assert.True(m.PageScrollWidth <= m.InnerWidth, $"the page runs off the screen: {m}");
            if (mustOverflow)
                Assert.True(m.ScrollerScrollWidth > m.ScrollerClientWidth, $"the table does not scroll inside its card, so the case proves nothing: {m}");
            Assert.True(m.InsideScroller, $"the last Delete button is outside the scroll box: {m}");
            Assert.True(m.InsideWindow, $"the last Delete button is off the screen: {m}");
            Assert.True(m.Hit, $"something covers the last Delete button: {m}");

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
