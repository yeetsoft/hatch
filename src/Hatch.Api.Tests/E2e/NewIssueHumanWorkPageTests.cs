using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3311: the New issue dialog's <b>Who works it</b> field, rendered and
/// driven against the real host and the built bundle, on a desk and a phone
/// profile. One issue is filed untouched, the field left at Inherit, and a
/// second after pressing Human first; each is then read back, and the second
/// must hold <c>humanWorkOwn: human</c> with <c>created</c> as its only event.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class NewIssueHumanWorkPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Panel = ".hatch-modal__panel";
    private const string Title = $"{Panel} .hatch-field input";
    private const string Steps = $"{Panel} .hatch-humanwork-steps";
    private const string Step = $"{Steps} .hatch-humanwork-step";
    private const string FileIt = $"{Panel} .hatch-newissue-actions button:has-text(\"File it\")";

    /// <summary>Runs in the page: the steps' own box against the dialog panel's, and the document's scroll width - whether the three steps stay inside the dialog.</summary>
    private const string MeasureScript = """
        () => {
          const box = (el) => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
          return {
            steps: box(document.querySelector('.hatch-modal__panel .hatch-humanwork-steps')),
            panel: box(document.querySelector('.hatch-modal__panel')),
            labels: [...document.querySelectorAll('.hatch-modal__panel .hatch-field__label')].map((l) => l.textContent),
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheField_FilesWhoWorksIt_AtDesktop() => RunAsync(null, "NewIssueHumanWork");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheField_FilesWhoWorksIt_AtThePhoneProfile() => RunAsync(DeviceProfile.IPhone14Pro, "NewIssueHumanWorkPhone");

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        if (profile is not null) Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var opener = E2eHarness.NewIssueSelector;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await SeedProjectAsync(harness.Services);

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            // 1. A fresh dialog shows "Who works it" with three steps, Inherit marked, inside the dialog.
            await harness.ClickAsync(deadline, opener);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.WaitForVisibleAsync(deadline, Steps);
            Assert.Equal(3, await deadline.BoundAsync("counting steps", () => page.Locator(Step).CountAsync()));
            Assert.True(await deadline.BoundAsync("reading Inherit", () => page.Locator(Step, new() { HasTextString = "Inherit" }).IsDisabledAsync()), "Inherit is not the marked step on a fresh dialog");

            var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the steps", MeasureScript);
            output.WriteLine(measured.ToString());
            var labels = measured.GetProperty("labels").EnumerateArray().Select(l => l.GetString()).ToList();
            Assert.True(labels.IndexOf("Who works it") >= 0, $"the dialog has no Who works it: {string.Join(", ", labels)}");
            Assert.True(labels.IndexOf("Starts in") >= 0 && labels.IndexOf("Starts in") < labels.IndexOf("Who works it"), $"Who works it does not follow Starts in: {string.Join(", ", labels)}");
            Assert.True(labels.IndexOf("Who works it") < labels.IndexOf("Ready to start"), $"Who works it does not come before Ready to start: {string.Join(", ", labels)}");
            Assert.True(
                measured.GetProperty("steps").GetProperty("left").GetDouble() >= measured.GetProperty("panel").GetProperty("left").GetDouble() - 1
                && measured.GetProperty("steps").GetProperty("right").GetDouble() <= measured.GetProperty("panel").GetProperty("right").GetDouble() + 1,
                $"the steps leave the dialog: {measured}");
            Assert.True(
                measured.GetProperty("scrollWidth").GetDouble() <= measured.GetProperty("innerWidth").GetDouble() + 1,
                $"the page scrolls sideways with the field drawn: {measured}");
            await Snap(harness, deadline, $"{name}-1-fresh-light");
            await deadline.BoundAsync("dark scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await Snap(harness, deadline, $"{name}-1-fresh-dark");
            await deadline.BoundAsync("light scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // 2. Filed untouched: the request carries no humanWork, and the issue is born inherit.
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).First.FillAsync("Filed at inherit"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the card",
                () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed at inherit" }).First.WaitForAsync());

            // 3. Pressing Human: that step becomes the marked one, and the second issue is born human.
            await harness.ClickAsync(deadline, opener);
            await harness.WaitForVisibleAsync(deadline, Steps);
            Assert.True(await deadline.BoundAsync("reading the reset", () => page.Locator(Step, new() { HasTextString = "Inherit" }).IsDisabledAsync()), "the field was not reset to Inherit after a filing");
            await deadline.BoundAsync("pressing Human", () => page.Locator(Step, new() { HasTextString = "Human" }).ClickAsync());
            Assert.True(await deadline.BoundAsync("reading Human", () => page.Locator(Step, new() { HasTextString = "Human" }).IsDisabledAsync()), "Human is not the marked step after the press");
            await Snap(harness, deadline, $"{name}-3-human-pressed");
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).First.FillAsync("Filed as human work"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the card",
                () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed as human work" }).First.WaitForAsync());

            // 4. The server holds what each filing sent, and each issue's events are `created` alone.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var plain = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-1", Web);
            var human = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-2", Web);
            Assert.Equal("inherit", plain!.HumanWorkOwn);
            Assert.Equal("human", human!.HumanWorkOwn);
            foreach (var key in new[] { "ORD-1", "ORD-2" })
            {
                var events = await http.GetFromJsonAsync<List<IssueEventDto>>($"/api/issues/{key}/events", Web);
                Assert.Equal([EfHatchIssueEvent.Created], events!.Select(e => e.Kind).ToList());
            }

            harness.AssertNoPageErrors();
            output.WriteLine($"{name}: the dialog filed one issue at inherit and one as human work.");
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

    /// <summary>The whole page, once the steps have stopped moving, so the field is in the picture on a phone too.</summary>
    private static async Task Snap(E2eHarness harness, Deadline deadline, string label)
    {
        await deadline.BoundAsync("letting the steps settle", () => harness.Page!.WaitForTimeoutAsync(400));
        await harness.FullPageScreenshotAsync(deadline, label);
    }

    /// <summary>One project and one column, written to the host's own database: the dialog files nowhere without a project, and the board draws no column without a status.</summary>
    private static async Task SeedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.AddRange(
            new EfHatchProject { Key = "ORD", Name = "Order", CreatedAt = DateTimeOffset.UtcNow },
            new EfHatchStatus { Name = "todo", SortOrder = 10 });
        await db.SaveChangesAsync();
    }
}
