using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The New issue dialog's title bar, band, field order and paired row, rendered. The
/// title bar is plain, on the dialog's own ground; the band under it holds Project alone
/// and wears the project's colour; under that the form runs Type and Category on one row, Title, then Priority
/// and Pre-approval on one <c>.hatch-field-pair</c> row, Description, Parent, Starts in,
/// Who works it, One pull request (a story or a bug), and last a Dates section, folded
/// on opening, holding Ready to start and Due. Pressing another project's tile changes the band's
/// colour, the dialog's title and the key preview together. At a desktop width
/// the two levels share a row at half the form's width each; at
/// <c>iPhone 14 Pro</c> they stack, one per row, and the band wraps with no
/// sideways scroll. The phone case is skipped where WebKit is frozen, the same
/// as <see cref="TypesOnlyFitsPhoneTests"/>.
/// </summary>
public class NewIssueFieldOrderTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes within a pixel of each other are the same size.</summary>
    private const double Tolerance = 1;

    private const string ModalPanel = ".hatch-modal__panel";

    private const string TypePill = ".hatch-modal__panel .hatch-type-pill-press";

    private const string TypeBand = ".hatch-modal__panel .hatch-type-pill-band";

    /// <summary>
    /// Runs in the page: the dialog's field labels in document order, the paired
    /// row's box and column gap, and each level's box.
    /// </summary>
    private const string MeasureScript = """
        () => {
          const panel = document.querySelector('.hatch-modal__panel');
          const box = (el) => {
            const r = el.getBoundingClientRect();
            return { top: r.top, bottom: r.bottom, left: r.left, width: r.width };
          };
          // Two pairs: Type with Category, then Priority with Pre-approval.
          const pairs = [...panel.querySelectorAll('.hatch-field-pair')];
          const lead = (p) => p.querySelector('.hatch-field__label').textContent;
          const pair = pairs.find((p) => lead(p) === 'Priority');
          const fields = [...pair.querySelectorAll(':scope > .hatch-field')];
          const head = pairs.find((p) => lead(p) === 'Type');
          const headFields = [...head.querySelectorAll(':scope > .hatch-field')];
          return {
            headLabels: headFields.map((f) => f.querySelector('.hatch-field__label').textContent),
            headFields: headFields.map(box),
            pairCount: pairs.length,
            labels: [...panel.querySelectorAll('.hatch-field__label')].map((l) => l.textContent),
            pair: box(pair),
            gap: parseFloat(getComputedStyle(pair).columnGap),
            fields: fields.map(box),
            fieldLabels: fields.map((f) => f.querySelector('.hatch-field__label').textContent),
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    /// <summary>Runs in the page: the band's box and ground against the panel's, the plain title bar's ground, the dialog's title and the key preview as words, and whether the band holds a field label.</summary>
    private const string HeaderScript = """
        () => {
          const panel = document.querySelector('.hatch-modal__panel');
          const band = panel.querySelector('.hatch-modal__band');
          const box = band.getBoundingClientRect();
          return {
            bandWidth: box.width,
            bandLeft: box.left,
            panelLeft: panel.getBoundingClientRect().left + panel.clientLeft,
            panelWidth: panel.clientWidth,
            background: getComputedStyle(band).backgroundColor,
            heading: panel.querySelector('.hatch-modal__head h3').textContent,
            headBackground: getComputedStyle(panel.querySelector('.hatch-modal__head')).backgroundColor,
            bandLabels: band.querySelectorAll('.hatch-field__label').length,
            keyPreview: panel.querySelector('.hatch-key-preview').textContent,
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    /// <summary>Runs in the page: lets the open band's fade-in finish, so a screenshot shows it as a person sees it.</summary>
    private const string SettleScript = """
        async () => {
          // An endless animation never finishes, and a replaced one's promise may never settle, so the
          // wait is for the finite ones, and three seconds at most.
          const finite = document.getAnimations().filter((a) => a.effect?.getComputedTiming().iterations !== Infinity);
          await Promise.race([
            Promise.all(finite.map((a) => a.finished.catch(() => {}))),
            new Promise((resolve) => setTimeout(resolve, 3000)),
          ]);
        }
        """;

    /// <summary>Runs in the page: the open band of the level named (<c>priority</c> or <c>preapproval</c>) against the dialog's panel.</summary>
    private const string BandScript = """
        (level) => {
          const panel = document.querySelector('.hatch-modal__panel').getBoundingClientRect();
          const band = document.querySelector(`.hatch-modal__panel .hatch-${level}-band`).getBoundingClientRect();
          return {
            left: band.left,
            right: band.right,
            panelLeft: panel.left,
            panelRight: panel.right,
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLevels_ShareOneRowAtHalfWidthEachAtADesktopWidth() =>
        RunAsync("NewIssueFieldOrderDesktop", profile: null, stacked: false, width: null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLevels_StackOnePerRowAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("NewIssueFieldOrderPhone", DeviceProfile.IPhone14Pro, stacked: true, width: null);
    }

    /// <summary>
    /// The same stack, in Chromium at the iPhone 14 Pro's width: where WebKit is
    /// frozen the profile case above skips, and the breakpoint is a width, not an engine.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLevels_StackOnePerRowAtAPhoneWidthInChromium() =>
        RunAsync("NewIssueFieldOrderPhoneWidth", profile: null, stacked: true, width: 393);

    private async Task RunAsync(string name, DeviceProfile? profile, bool stacked, int? width)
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
            await SeedProjectAsync(harness.Services);

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForFirstColumnAsync(deadline);
            if (width is { } w) await harness.SetViewportAsync(deadline, w, 844);
            // The top bar's button: the plus and the word on a desk, the plus alone on a phone.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, ModalPanel);
            await harness.WaitForVisibleAsync(deadline, ".hatch-field-pair");

            // The dialog opens on work. Choose story first, so One pull request's row can be measured.
            var page = harness.Page!;
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForVisibleAsync(deadline, TypeBand);
            await deadline.BoundAsync("pressing story", () => page.Locator(TypeBand).GetByRole(AriaRole.Button, new() { Name = "story", Exact = true }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, TypeBand);
            await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-one-pr-steps");

            // A story: One pull request sits after Who works it and above the folded dates.
            var story = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog as a story", MeasureScript);
            output.WriteLine(story.ToString());
            await harness.ScreenshotAsync(deadline, $"{name}-story");
            AssertOrder(story, "story", ["Type", "Category", "Title", "Priority", "Pre-approval", "Description", "Parent", "Starts in", "Who works it", "One pull request", "Ready to start", "Due"]);
            AssertPair(story, stacked);
            AssertTypePair(story, stacked);

            await AssertDatesFoldAsync(harness, deadline, name);

            // The band wears the project: pressing another project's tile changes its colour, the title's words and the key preview together.
            await SwitchProjectAsync(harness, deadline, name, "BLU", "New story in BLU Blue Works", "BLU-1", BlueGround);
            await SwitchProjectAsync(harness, deadline, name, "ORD", "New story in ORD Order", "ORD-1", null);

            // A task: One pull request goes.
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForVisibleAsync(deadline, TypeBand);
            await harness.EvaluateAsync<JsonElement?>(deadline, "settling the type band", SettleScript);
            await harness.ScreenshotAsync(deadline, $"{name}-type-band");
            await deadline.BoundAsync("pressing task", () => page.Locator(TypeBand).GetByRole(AriaRole.Button, new() { Name = "task", Exact = true }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, TypeBand);
            await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel .hatch-one-pr-steps");
            var task = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog as a task", MeasureScript);
            output.WriteLine(task.ToString());
            await harness.ScreenshotAsync(deadline, $"{name}-task");
            AssertOrder(task, "task", ["Type", "Category", "Title", "Priority", "Pre-approval", "Description", "Parent", "Starts in", "Who works it", "Ready to start", "Due"]);
            Assert.DoesNotContain("One pull request", Labels(task));
            AssertPair(task, stacked);
            AssertTypePair(task, stacked);

            // Back to a story: One pull request comes again.
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForVisibleAsync(deadline, TypeBand);
            await deadline.BoundAsync("pressing story", () => page.Locator(TypeBand).GetByRole(AriaRole.Button, new() { Name = "story", Exact = true }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, TypeBand);
            await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-one-pr-steps");

            // Each level's open band, in a half-width column, stays inside the dialog.
            foreach (var level in new[] { "priority", "preapproval" })
            {
                await harness.ClickAsync(deadline, $".hatch-modal__panel .hatch-{level}-pill-press");
                await harness.WaitForVisibleAsync(deadline, $".hatch-modal__panel .hatch-{level}-band");
                var open = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the open {level} band", BandScript, level);
                output.WriteLine(open.ToString());
                await harness.ScreenshotAsync(deadline, $"{name}-{level}-band");
                Assert.True(open.GetProperty("left").GetDouble() >= open.GetProperty("panelLeft").GetDouble() - Tolerance, $"the open {level} band leaves the dialog on the left: {open}");
                Assert.True(open.GetProperty("right").GetDouble() <= open.GetProperty("panelRight").GetDouble() + Tolerance, $"the open {level} band leaves the dialog on the right: {open}");
                Assert.True(open.GetProperty("scrollWidth").GetDouble() <= open.GetProperty("innerWidth").GetDouble() + Tolerance, $"the page scrolls sideways with the {level} band open: {open}");
                await harness.ClickAsync(deadline, $".hatch-modal__panel .hatch-{level}-pill-press");
            }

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

    private const string DatesSummary = ".hatch-modal__panel .hatch-dates > summary";

    /// <summary>
    /// The Dates section: folded as the dialog opens with both date fields hidden, shown by a
    /// press and again by Enter and by Space, and a date set then folded is named on the
    /// heading line with its day - and still there, unchanged, when unfolded.
    /// </summary>
    private async Task AssertDatesFoldAsync(E2eHarness harness, Deadline deadline, string name)
    {
        var page = harness.Page!;
        var dates = page.Locator(".hatch-modal__panel .hatch-dates input[type=date]");

        Assert.Equal(2, await deadline.BoundAsync("counting date fields", () => dates.CountAsync()));
        Assert.False(await deadline.BoundAsync("reading the fold", () => page.Locator(".hatch-modal__panel .hatch-dates").EvaluateAsync<bool>("el => el.open")), "Dates is open as the dialog opens");
        Assert.False(await deadline.BoundAsync("reading Ready to start", () => dates.Nth(0).IsVisibleAsync()), "Ready to start shows while Dates is folded");
        Assert.False(await deadline.BoundAsync("reading Due", () => dates.Nth(1).IsVisibleAsync()), "Due shows while Dates is folded");
        await harness.ScreenshotAsync(deadline, $"{name}-dates-folded");

        // A press shows both.
        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        Assert.True(await deadline.BoundAsync("reading Due", () => dates.Nth(1).IsVisibleAsync()), "Due is hidden with Dates open");
        await harness.ScreenshotAsync(deadline, $"{name}-dates-open");

        // Enter and Space do the same from the keyboard.
        var summary = page.Locator(DatesSummary);
        await deadline.BoundAsync("focusing Dates", () => summary.FocusAsync());
        await deadline.BoundAsync("pressing Enter", () => page.Keyboard.PressAsync("Enter"));
        await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        await deadline.BoundAsync("pressing Space", () => page.Keyboard.PressAsync("Space"));
        await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");

        // A date set, then folded, is named on the heading, and kept.
        await deadline.BoundAsync("setting Ready to start", () => dates.Nth(0).FillAsync("2026-12-15"));
        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        // The heading learns of the fold from the details' own toggle event, a task later than the fold itself.
        await harness.WaitForVisibleAsync(deadline, $"{DatesSummary} .hatch-dates__set");
        var folded = await deadline.BoundAsync("reading the heading", () => summary.InnerTextAsync());
        output.WriteLine(folded);
        Assert.Contains("Ready to start", folded);
        Assert.Contains("Tuesday", folded);
        Assert.Contains("2026", folded);
        await harness.ScreenshotAsync(deadline, $"{name}-dates-folded-set");

        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        Assert.Equal("2026-12-15", await deadline.BoundAsync("reading the kept date", () => dates.Nth(0).InputValueAsync()));

        // The same for Due, then cleared and folded so the rest of the case starts as it did.
        await deadline.BoundAsync("setting Due", () => dates.Nth(1).FillAsync("2026-12-16"));
        await deadline.BoundAsync("clearing Ready to start", () => dates.Nth(0).FillAsync(""));
        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        await harness.WaitForVisibleAsync(deadline, $"{DatesSummary} .hatch-dates__set");
        var due = await deadline.BoundAsync("reading the heading", () => summary.InnerTextAsync());
        Assert.Contains("Due", due);
        Assert.Contains("Wednesday", due);
        Assert.DoesNotContain("Ready to start", due);

        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
        await deadline.BoundAsync("clearing Due", () => dates.Nth(1).FillAsync(""));
        await harness.ClickAsync(deadline, DatesSummary);
        await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel .hatch-dates input[type=date]");
    }

    /// <summary>The computed <c>background-color</c> of <c>#1f6feb</c>, the second project's colour.</summary>
    private const string BlueGround = "rgb(31, 111, 235)";

    /// <summary>Two projects and one column, written to the host's own database: the dialog files nowhere without a project, and the board draws no column without a status. One project has a colour and one has none.</summary>
    private static async Task SeedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.AddRange(
            new EfHatchProject { Key = "ORD", Name = "Order", CreatedAt = DateTimeOffset.UtcNow },
            new EfHatchProject { Key = "BLU", Name = "Blue Works", Color = "#1f6feb", CreatedAt = DateTimeOffset.UtcNow },
            new EfHatchStatus { Name = "todo", SortOrder = 10 });
        await db.SaveChangesAsync();
    }

    private static List<string> Labels(JsonElement m) =>
        m.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList();

    /// <summary>The expected labels appear in the dialog in this order, with nothing from the list missing.</summary>
    private static void AssertOrder(JsonElement m, string type, string[] expected)
    {
        var labels = Labels(m);
        var at = expected.Select(l => labels.IndexOf(l)).ToArray();
        Assert.True(at.All(i => i >= 0), $"a {type}'s dialog lacks one of {string.Join(", ", expected)}: {string.Join(", ", labels)}");
        Assert.True(at.SequenceEqual(at.Order()), $"a {type}'s fields are out of order: {string.Join(", ", labels)}");
    }

    /// <summary>
    /// Presses a project's tile and reads the band back: its ground (the colour, or
    /// <c>null</c> for the muted ground of a project with none), the title's words and the key
    /// preview, all changed by the one press, with the band as wide as the panel and no sideways scroll.
    /// </summary>
    private async Task SwitchProjectAsync(E2eHarness harness, Deadline deadline, string name, string key, string heading, string probableKey, string? ground)
    {
        var page = harness.Page!;
        await deadline.BoundAsync($"pressing the {key} tile", () => page.Locator(".hatch-modal__band .hatch-project-chooser__tile", new() { HasText = key }).First.ClickAsync());
        await harness.WaitForVisibleAsync(deadline, $".hatch-modal__panel .hatch-key-preview:text-is('{probableKey}')");

        var header = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the band under {key}", HeaderScript);
        output.WriteLine(header.ToString());
        await harness.ScreenshotAsync(deadline, $"{name}-band-{key}");

        Assert.Equal(heading, header.GetProperty("heading").GetString());
        // The title bar is plain: no project colour behind the title or the close button, and Type is not in the band.
        Assert.Equal("rgba(0, 0, 0, 0)", header.GetProperty("headBackground").GetString());
        Assert.Equal(0, header.GetProperty("bandLabels").GetInt32());
        Assert.Equal(probableKey, header.GetProperty("keyPreview").GetString());
        var background = header.GetProperty("background").GetString();
        if (ground is null)
            Assert.NotEqual(BlueGround, background);
        else
            Assert.Equal(ground, background);
        Assert.InRange(header.GetProperty("bandWidth").GetDouble(), header.GetProperty("panelWidth").GetDouble() - Tolerance, header.GetProperty("panelWidth").GetDouble() + Tolerance);
        Assert.InRange(header.GetProperty("bandLeft").GetDouble(), header.GetProperty("panelLeft").GetDouble() - Tolerance, header.GetProperty("panelLeft").GetDouble() + Tolerance);
        Assert.True(header.GetProperty("scrollWidth").GetDouble() <= header.GetProperty("innerWidth").GetDouble() + Tolerance, $"the page scrolls sideways: {header}");
    }

    /// <summary>Side by side at half each on a wide dialog; one under the other, each the full width, on a narrow one.</summary>
    /// <summary>Type and Category share the first row at a desktop width, and stack one to a row at a phone's.</summary>
    private static void AssertTypePair(JsonElement m, bool stacked)
    {
        Assert.Equal(2, m.GetProperty("pairCount").GetInt32());
        Assert.Equal(["Type", "Category"], m.GetProperty("headLabels").EnumerateArray().Select(l => l.GetString()!).ToArray());
        var fields = m.GetProperty("headFields").EnumerateArray().ToArray();
        var (a, b) = (fields[0], fields[1]);
        if (stacked)
            Assert.True(b.GetProperty("top").GetDouble() >= a.GetProperty("bottom").GetDouble() - Tolerance, $"Type and Category share a row at a phone width: {m}");
        else
            Assert.InRange(Math.Abs(a.GetProperty("top").GetDouble() - b.GetProperty("top").GetDouble()), 0, Tolerance);
    }

    private static void AssertPair(JsonElement m, bool stacked)
    {
        var pair = m.GetProperty("pair");
        var gap = m.GetProperty("gap").GetDouble();
        var fields = m.GetProperty("fields").EnumerateArray().ToArray();
        var labels = m.GetProperty("fieldLabels").EnumerateArray().Select(l => l.GetString()!).ToArray();
        Assert.Equal(["Priority", "Pre-approval"], labels);
        Assert.Equal(2, fields.Length);

        var width = pair.GetProperty("width").GetDouble();
        var (a, b) = (fields[0], fields[1]);
        var detail = m.ToString();

        if (stacked)
        {
            Assert.True(b.GetProperty("top").GetDouble() >= a.GetProperty("bottom").GetDouble() - Tolerance, $"the levels share a row at a phone width: {detail}");
            Assert.InRange(a.GetProperty("width").GetDouble(), width - Tolerance, width + Tolerance);
            Assert.InRange(b.GetProperty("width").GetDouble(), width - Tolerance, width + Tolerance);
        }
        else
        {
            var half = (width - gap) / 2;
            Assert.InRange(Math.Abs(a.GetProperty("top").GetDouble() - b.GetProperty("top").GetDouble()), 0, Tolerance);
            Assert.InRange(a.GetProperty("width").GetDouble(), half - Tolerance, half + Tolerance);
            Assert.InRange(b.GetProperty("width").GetDouble(), half - Tolerance, half + Tolerance);
            Assert.True(b.GetProperty("left").GetDouble() > a.GetProperty("left").GetDouble(), $"Pre-approval is not to the right of Priority: {detail}");
        }

        Assert.True(m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the page scrolls sideways: {detail}");
    }
}
