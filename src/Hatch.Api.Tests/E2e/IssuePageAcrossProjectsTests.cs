using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3796's third criterion, rendered: an epic with children in two projects, one outside the reader's scope.
///
/// <para>The reader's scope reaches project SEE and not project HID. On the epic's page the Depends on list
/// draws the reachable one with its title and the hidden one as a single line that names nothing (no key, no
/// link, no Remove); the remand and close dialogs list the reachable child and not the hidden one. On the story under it the Origin section lists the reachable
/// ancestor and stops at the hidden one. No hidden title appears on either page.</para>
///
/// <para>Seeded through the signed-in page while the reader is still unscoped, then the scope row is written
/// and the page reloaded. The reader is an administrator so the Done and shelf columns are not refused.</para>
/// </summary>
public class IssuePageAcrossProjectsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The sections, found by their heading: the section's own id is its storage key, and the page sets no DOM id on these two.</summary>
    private const string Origin = "details.hatch-issue-section:has(> summary:has-text(\"Origin (\"))";

    private const string DependsOn = "details.hatch-issue-section:has(> summary:has-text(\"Depends on (\"))";

    /// <summary>Titles that occur nowhere else, so finding one on a page is a leak.</summary>
    private static readonly string[] HiddenTitles = ["Hidden ambition", "Hidden story", "Hidden dependency"];

    /// <summary>
    /// Runs in the page, as Mary, with her scope still open: two projects, an ambition and a story in HID, an
    /// epic under the ambition in SEE with a story of each project under it and a story of each project it waits on (an issue may not wait on its own descendant),
    /// a contribution record on the epic and on the ambition, and a shelf. Answers every status the calls gave.
    /// </summary>
    private const string SeedScript = """
        async () => {
          const statuses = [];
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            statuses.push(`${method} ${path} ${response.status}`);
            return response.status < 300 && response.headers.get('content-type')?.includes('json') ? await response.json() : null;
          };
          const file = async (projectId, type, title, parentKey) =>
            (await call('POST', '/api/issues', { projectId, type, title, parentKey: parentKey ?? null })).key;

          const see = await call('POST', '/api/projects', { key: 'SEE', name: 'Seen' });
          const hid = await call('POST', '/api/projects', { key: 'HID', name: 'Hidden' });

          const ambition = await file(hid.id, 'ambition', 'Hidden ambition', null);
          const epic = await file(see.id, 'epic', 'Reachable epic', ambition);
          const seenChild = await file(see.id, 'story', 'Reachable story', epic);
          const hiddenChild = await file(hid.id, 'story', 'Hidden story', epic);
          const waitedOn = await file(see.id, 'story', 'Reachable dependency', null);
          const hiddenWaitedOn = await file(hid.id, 'story', 'Hidden dependency', null);

          const contribution = (n) => ({
            pullRequestUrl: `https://example.com/pull/${n}`,
            headBranch: `branch-${n}`,
            authorLogin: 'author',
            authorAssociation: 'MEMBER',
          });
          await call('PUT', `/api/issues/${epic}/contribution`, contribution(1));
          await call('PUT', `/api/issues/${ambition}/contribution`, contribution(2));

          await call('POST', `/api/issues/${epic}/dependencies`, { dependsOnKey: hiddenWaitedOn });
          await call('POST', `/api/issues/${epic}/dependencies`, { dependsOnKey: waitedOn });

          await call('POST', '/api/statuses', { name: 'Shelved', isDeferred: true });
          return { statuses, seeProjectId: see.id, ambition, epic, seenChild, hiddenChild, waitedOn, hiddenWaitedOn };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnEpicAcrossProjects_DrawsWhatTheReaderMaySee_AtTheDesktopProfile() => RunAsync("IssueAcrossProjectsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnEpicAcrossProjects_DrawsWhatTheReaderMaySee_AtThePhoneProfileInChromium() =>
        RunAsync("IssueAcrossProjectsPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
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
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, "Mary Maple", PersonRole.Admin);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the " + profileName);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "seeding two projects", SeedScript);
            output.WriteLine($"seeded: {seeded}");
            Assert.All(
                seeded.GetProperty("statuses").EnumerateArray().Select(s => s.GetString()!),
                s => Assert.True(s.EndsWith(" 200") || s.EndsWith(" 201") || s.EndsWith(" 204"), s));
            var ambition = seeded.GetProperty("ambition").GetString()!;
            var epic = seeded.GetProperty("epic").GetString()!;
            var seenChild = seeded.GetProperty("seenChild").GetString()!;
            var hiddenChild = seeded.GetProperty("hiddenChild").GetString()!;
            var waitedOn = seeded.GetProperty("waitedOn").GetString()!;
            var hiddenWaitedOn = seeded.GetProperty("hiddenWaitedOn").GetString()!;
            Assert.Equal(["HID-1", "SEE-1", "SEE-2", "HID-2", "SEE-3", "HID-3"], [ambition, epic, seenChild, hiddenChild, waitedOn, hiddenWaitedOn]);

            // Now the reader's scope reaches SEE and not HID.
            var seeId = seeded.GetProperty("seeProjectId").GetInt32();
            await deadline.BoundAsync("scoping the reader to SEE", async () =>
            {
                using var scope = harness.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                db.PersonScopes.Add(new EfHatchPersonScope
                {
                    PersonId = mary.Id, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = DateTimeOffset.UtcNow,
                });
                db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = mary.Id, ProjectId = seeId });
                await db.SaveChangesAsync();
            });

            var page = harness.Page!;

            // The story: its origin chain climbs to the epic and stops at the card the server leaves out.
            await harness.GoToAsync(deadline, $"/issues/{seenChild}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await harness.WaitForVisibleAsync(deadline, Origin);
            var origin = await deadline.BoundAsync(
                "reading the origin rows",
                () => page.Locator(Origin + " li.hatch-progress-row .hatch-plan-key").AllInnerTextsAsync());
            Assert.Equal([epic], origin);
            await AssertNoHiddenTitleAsync(harness, deadline, $"the story's page at the {profileName} profile", ambition);
            output.WriteLine($"story page: {await harness.ScreenshotAsync(deadline, $"across-projects-story-{profileName}")}");

            // The epic: the hidden dependency is one line naming nothing, the reachable one has its title.
            await harness.GoToAsync(deadline, $"/issues/{epic}");
            await harness.WaitForVisibleAsync(deadline, DependsOn);
            var rows = page.Locator(DependsOn + " li.hatch-progress-row");
            await Task.Delay(1500); // the cards the rows draw from are read after the section opens
            var section = await deadline.BoundAsync("reading the Depends on section", () => page.Locator(DependsOn).First.InnerTextAsync());
            output.WriteLine($"depends on: {section}");
            // The reachable edge draws whole. The hidden one is withheld by the server (dependsOnBeyondScope), so the
            // page draws one muted line for it, after the visible rows, with no key, no link and no Remove button.
            var seenRow = rows.Filter(new() { Has = page.Locator($".hatch-plan-key:text-is(\"{waitedOn}\")") });
            Assert.Equal(1, await seenRow.CountAsync());
            Assert.Equal("Reachable dependency", (await seenRow.Locator(".hatch-progress-title").InnerTextAsync()).Trim());
            Assert.Equal(1, await seenRow.Locator(".hatch-type-badge").CountAsync());
            Assert.Equal(1, await seenRow.Locator(".hatch-status-pill").CountAsync());
            Assert.Equal(0, await rows.Filter(new() { HasText = "Hidden" }).CountAsync());
            var beyond = page.Locator(DependsOn + " .hatch-depends-beyond");
            Assert.Equal(1, await beyond.CountAsync());
            Assert.Equal("Waits on an issue in a project outside your scope", (await beyond.InnerTextAsync()).Trim());
            Assert.Equal(0, await beyond.Locator("a, button").CountAsync());
            Assert.Equal(0, await page.Locator(DependsOn + " .hatch-depends-beyond ~ li").CountAsync());
            // The count stays the number of keys the reader can see: the reachable one.
            Assert.Contains("Depends on (1)", section);
            Assert.DoesNotContain(hiddenWaitedOn, section);
            await AssertNoHiddenTitleAsync(harness, deadline, $"the epic's page at the {profileName} profile", ambition, hiddenWaitedOn);
            output.WriteLine($"epic page: {await harness.FullPageScreenshotAsync(deadline, $"across-projects-epic-{profileName}")}");

            // Remand: the dialog lists the reachable child alone.
            var picker = page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Status: .* Move " + epic) });
            await deadline.BoundAsync("waiting for the status pill", () => picker.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await picker.ClickAsync();
            var press = page.GetByRole(AriaRole.Button, new() { Name = $"Remand {epic} to a dream in Shelved" });
            await deadline.BoundAsync("waiting for the press", () => press.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await Task.Delay(500); // the band fades in
            var dialog = page.Locator("[aria-modal=\"true\"]");
            await press.ClickAsync();
            await deadline.BoundAsync("waiting for the remand dialog", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await AssertOfferAsync(harness, deadline, dialog, seenChild, hiddenChild, "remand");
            output.WriteLine($"remand dialog: {await harness.ScreenshotAsync(deadline, $"across-projects-remand-{profileName}")}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Leave it on the board" }).ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden }));

            // Close, last, since it moves the epic: the move saves, then the dialog offers its children.
            if (!await page.Locator(".hatch-status-band").IsVisibleAsync()) await picker.ClickAsync();
            var done = page.Locator("button.hatch-status-step", new() { HasText = "Done" });
            await deadline.BoundAsync("waiting for the Done step", () => done.First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await done.First.ClickAsync();
            await deadline.BoundAsync("waiting for the close dialog", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await AssertOfferAsync(harness, deadline, dialog, seenChild, hiddenChild, "close");
            output.WriteLine($"close dialog: {await harness.ScreenshotAsync(deadline, $"across-projects-close-{profileName}")}");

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

    /// <summary>The dialog's list is exactly the reachable child, and nothing of the hidden one is in it.</summary>
    private static async Task AssertOfferAsync(E2eHarness harness, Deadline deadline, ILocator dialog, string seenChild, string hiddenChild, string which)
    {
        var items = await deadline.BoundAsync($"reading the {which} list", () => dialog.Locator(".hatch-cascade-list li").AllInnerTextsAsync());
        Assert.Single(items);
        Assert.Contains(seenChild, items[0]);
        var text = await deadline.BoundAsync($"reading the {which} dialog", () => dialog.InnerTextAsync());
        Assert.DoesNotContain(hiddenChild, text);
        foreach (var title in HiddenTitles) Assert.DoesNotContain(title, text);
    }

    /// <summary>No hidden title is anywhere in the page's text, and the hidden ambition's key is not drawn either.</summary>
    private static async Task AssertNoHiddenTitleAsync(E2eHarness harness, Deadline deadline, string when, string ambition, string hiddenWaitedOn = "")
    {
        var text = await harness.EvaluateAsync<string>(deadline, $"reading {when}", "() => document.body.textContent ?? ''");
        foreach (var title in HiddenTitles) Assert.False(text.Contains(title, StringComparison.Ordinal), $"{when} drew \"{title}\"");
        if (when.StartsWith("the epic", StringComparison.Ordinal))
            Assert.False(text.Contains(hiddenWaitedOn, StringComparison.Ordinal), $"{when} drew the hidden dependency {hiddenWaitedOn}");
        if (when.StartsWith("the story", StringComparison.Ordinal))
            Assert.False(text.Contains(ambition, StringComparison.Ordinal), $"{when} drew the hidden ancestor {ambition}");
    }
}
