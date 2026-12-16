using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The New issue dialog's "Starts in" field, rendered and used. It sits between
/// Parent and Who works it and draws the columns an issue may be born in, the leftmost
/// pressed, with no deferred or done column and no "or park it" shelf. Pressing
/// another column and filing lands the issue there; leaving it alone lands it in
/// the leftmost. At a phone width the steps wrap inside the dialog with no sideways
/// scroll. The phone profile case is skipped where WebKit is frozen, the same as
/// <see cref="NewIssueFieldOrderTests"/>, so the width is also run in Chromium.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class NewIssueStartsInTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const double Tolerance = 1;

    private const string Panel = ".hatch-modal__panel";

    private const string Steps = ".hatch-modal__panel .hatch-status-steps";

    private const string Title = ".hatch-modal__panel .hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) input";

    private const string FileIt = ".hatch-modal__panel .hatch-newissue-actions button:has-text(\"File it\")";

    /// <summary>Runs in the page: the labels in order, the steps' names and which is pressed, each step's box and the dialog's own.</summary>
    private const string MeasureScript = """
        () => {
          const panel = document.querySelector('.hatch-modal__panel');
          const steps = panel.querySelector('.hatch-status-steps');
          const box = (el) => {
            const r = el.getBoundingClientRect();
            return { top: r.top, bottom: r.bottom, left: r.left, right: r.right };
          };
          const buttons = [...steps.querySelectorAll('button')];
          return {
            labels: [...panel.querySelectorAll('.hatch-field__label')].map((l) => l.textContent),
            group: steps.getAttribute('aria-label'),
            names: buttons.map((b) => b.textContent),
            pressed: buttons.filter((b) => b.getAttribute('aria-pressed') === 'true').map((b) => b.textContent),
            disabled: buttons.filter((b) => b.disabled).map((b) => b.textContent),
            shelf: steps.querySelector('.hatch-status-shelf-label') !== null,
            steps: box(steps),
            buttons: buttons.map(box),
            panel: box(panel),
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheField_FilesWhereItIsPressedAtADesktopWidth() =>
        RunAsync("NewIssueStartsInDesktop", profile: null, phone: false, width: null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheField_FitsThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("NewIssueStartsInPhone", DeviceProfile.IPhone14Pro, phone: true, width: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheField_FitsAPhoneWidthInChromium() =>
        RunAsync("NewIssueStartsInPhoneWidth", profile: null, phone: true, width: 320);

    /// <summary>
    /// The other mount: off the board the console reads the columns itself when the dialog opens, so a
    /// page with no board in it - the plan - offers the same steps, leftmost pressed.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheConsole_OffTheBoard_OffersTheSameColumns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueStartsInConsole");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var starts = await SeedAsync(harness.Services);

            await harness.OpenAsync(deadline, baseUrl, "/plan");
            var page = harness.Page!;
            await harness.WaitForTopBarAsync(deadline);
            await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, ".hatch-omni-input");
            await deadline.BoundAsync("typing the command", () => page.Keyboard.TypeAsync(">new issue"));
            await deadline.BoundAsync("running it", () => page.Keyboard.PressAsync("Enter"));
            await harness.WaitForVisibleAsync(deadline, Steps);

            var opened = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog opened from the console", MeasureScript);
            output.WriteLine(opened.ToString());
            await harness.ScreenshotAsync(deadline, "NewIssueStartsInConsole-open");
            Assert.Equal(starts.Select(c => c.Name), Strings(opened, "names"));
            Assert.Equal([starts[0].Name], Strings(opened, "pressed"));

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

    private async Task RunAsync(string name, DeviceProfile? profile, bool phone, int? width)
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
            var starts = await SeedAsync(harness.Services);
            Assert.True(starts.Count >= 2, $"the migrated board has fewer than two columns to start in: {string.Join(", ", starts)}");

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForFirstColumnAsync(deadline);
            if (width is { } w) await harness.SetViewportAsync(deadline, w, 844);
            await harness.ClickAsync(deadline, E2eHarness.NewIssueSelector);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.WaitForVisibleAsync(deadline, Steps);

            var opened = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog as it opens", MeasureScript);
            output.WriteLine(opened.ToString());
            await harness.ScreenshotAsync(deadline, $"{name}-open");

            // Between Parent and Who works it, the group named for what it chooses.
            var labels = Strings(opened, "labels");
            Assert.True(labels.IndexOf("Parent") >= 0 && labels.IndexOf("Parent") < labels.IndexOf("Starts in") && labels.IndexOf("Starts in") < labels.IndexOf("Who works it"), $"Starts in is out of place: {string.Join(", ", labels)}");
            Assert.Equal("Choose the column the new issue starts in", opened.GetProperty("group").GetString());

            // Only the columns an issue may start in, the leftmost pressed, and no shelf.
            Assert.Equal(starts.Select(c => c.Name), Strings(opened, "names"));
            Assert.Equal([starts[0].Name], Strings(opened, "pressed"));
            Assert.False(opened.GetProperty("shelf").GetBoolean());
            AssertFits(opened);

            // Leave it alone: it lands leftmost.
            await FileAsync(harness, deadline, "Left alone");
            Assert.Equal(starts[0].Name, await LandedAsync(harness.Services, "Left alone"));

            // Press another column: it lands there.
            await harness.ClickAsync(deadline, E2eHarness.NewIssueSelector);
            await harness.WaitForVisibleAsync(deadline, Steps);
            var second = starts[1].Name;
            await deadline.BoundAsync($"pressing {second}", () => harness.Page!.Locator(Steps).GetByRole(AriaRole.Button, new() { Name = second, Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, $"{Steps} button.here:text-is('{second}')");
            var picked = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the dialog with {second} pressed", MeasureScript);
            output.WriteLine(picked.ToString());
            await harness.ScreenshotAsync(deadline, $"{name}-picked");
            Assert.Equal([second], Strings(picked, "pressed"));
            await FileAsync(harness, deadline, "Picked");
            Assert.Equal(second, await LandedAsync(harness.Services, "Picked"));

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

    private static async Task FileAsync(E2eHarness harness, Deadline deadline, string title)
    {
        await deadline.BoundAsync("typing the title", () => harness.Page!.Locator(Title).FillAsync(title));
        await harness.ClickAsync(deadline, FileIt);
        // On the board the dialog closes and the board reloads where it stands.
        await harness.WaitForHiddenAsync(deadline, Panel);
    }

    private static async Task<string> LandedAsync(IServiceProvider services, string title)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var issue = await db.Issues.AsNoTracking().SingleAsync(i => i.Title == title);
        return (await db.Statuses.AsNoTracking().SingleAsync(s => s.Id == issue.StatusId)).Name;
    }

    /// <summary>
    /// One project, written to the host's own database: the dialog files nowhere without one. The columns
    /// are the migrated board's own; what comes back is the ones an issue may start in, in board order,
    /// which is what the field must draw. The case presses the second.
    /// </summary>
    private static async Task<List<(int Id, string Name)>> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.Add(new EfHatchProject { Key = "ORD", Name = "Order", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        return statuses.Where(s => !s.IsDeferred && !s.IsTerminal).Select(s => (s.Id, s.Name)).ToList();
    }

    private static List<string> Strings(JsonElement m, string property) =>
        m.GetProperty(property).EnumerateArray().Select(l => l.GetString()!).ToList();

    /// <summary>The steps, every one of them, stay inside the dialog, and nothing scrolls sideways. They wrap rather than overflow.</summary>
    private static void AssertFits(JsonElement m)
    {
        var panel = m.GetProperty("panel");
        var steps = m.GetProperty("steps");
        var detail = m.ToString();
        Assert.True(steps.GetProperty("left").GetDouble() >= panel.GetProperty("left").GetDouble() - Tolerance, $"the steps leave the dialog on the left: {detail}");
        Assert.True(steps.GetProperty("right").GetDouble() <= panel.GetProperty("right").GetDouble() + Tolerance, $"the steps leave the dialog on the right: {detail}");
        foreach (var button in m.GetProperty("buttons").EnumerateArray())
            Assert.True(button.GetProperty("right").GetDouble() <= panel.GetProperty("right").GetDouble() + Tolerance, $"a step leaves the dialog on the right: {detail}");
        Assert.True(m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the page scrolls sideways: {detail}");
    }
}
