using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3022's acceptance, in a real browser: <c>/peck/lists/{key}</c> shows one
/// list in rank order, split at the person's own line, with the counts the
/// masthead says. Seeded through the API, as <see cref="PeckKeepsListsTests"/>
/// does. Chromium on the <see cref="DeviceProfile.IPhone14ProChromium"/>
/// profile, since the offline check after it needs Chromium's own switch. The
/// wall is off, so the person is the one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckListTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    /// <summary>A todo in one of the two sections: the done todos in the fold below them are rows too, and are not these.</summary>
    private const string RowTitle = ".peck-list-section .peck-row-title";

    private const string SeededTitle = "Buy seed";

    private const string NextTitle = "Water plants";

    private const string InboxTitle = "Weed the bed";

    private const string DroppedTitle = "Mow the lawn";

    private const string DoneTitle = "Feed the chickens";

    /// <summary>
    /// Runs in the page: builds the list through the API, as the person at the
    /// machine - a todo with an asker, a source and a comment, placed above the
    /// line; one placed below it with neither; one left in the inbox; one
    /// dropped; one done. Answers every call's status, so a refusal is read in
    /// the failure, and the two placed todos' own keys.
    /// </summary>
    private const string SeedScript = """
        async ([key, seededTitle, nextTitle, inboxTitle, droppedTitle, doneTitle]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            const json = await response.json().catch(() => null);
            return { status: response.status, json };
          };
          const post = (path, body) => call('POST', path, body);
          const put = (path, body) => call('PUT', path, body);

          // A fresh install seeds no deferred column; one is needed to drop a todo into.
          const deferred = await post('/api/statuses', { name: 'dropped', isDeferred: true });

          const list = await post('/api/lists', { key, name: 'Chores' });
          const seed = await post(`/api/lists/${key}/todos`, { title: seededTitle, askedBy: { name: 'Theo' }, source: { kind: 'slack' } });
          const next = await post(`/api/lists/${key}/todos`, { title: nextTitle });
          const inbox = await post(`/api/lists/${key}/todos`, { title: inboxTitle });
          const dropped = await post(`/api/lists/${key}/todos`, { title: droppedTitle });
          const done = await post(`/api/lists/${key}/todos`, { title: doneTitle });

          const seedKey = seed.json?.key;
          const nextKey = next.json?.key;
          const droppedKey = dropped.json?.key;
          const doneKey = done.json?.key;

          const placeSeed = await put(`/api/todos/${seedKey}/place`);
          const placeNext = await put(`/api/todos/${nextKey}/place`);
          const dropIt = await put(`/api/todos/${droppedKey}/state`, { state: 'dropped' });
          const doneIt = await put(`/api/todos/${doneKey}/state`, { state: 'done' });
          const comment = await post(`/api/issues/${seedKey}/comments`, { body: 'Looks good.' });
          const line = await put(`/api/lists/${key}/today`, { afterKey: seedKey });

          return {
            statuses: [deferred, list, seed, next, inbox, dropped, done, placeSeed, placeNext, dropIt, doneIt, comment, line].map((r) => r.status),
            seedKey,
            nextKey,
          };
        }
        """;

    /// <summary>Runs in the page: the titles of every row, in the order drawn, and the masthead's count line.</summary>
    private const string ReadScreenScript = """
        () => ({
          rows: [...document.querySelectorAll('.peck-list-section .peck-row-title')].map((el) => el.textContent),
          counts: document.querySelector('.peck-list-count')?.textContent ?? null,
          comments: document.querySelector('.peck-row-comments')?.textContent ?? null,
          asker: document.querySelector('.peck-avatar-name')?.textContent ?? null,
        })
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ShowsTheListInRankOrderSplitAtTheLine()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckList");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(
                deadline, "building the list", SeedScript, new[] { ListKey, SeededTitle, NextTitle, InboxTitle, DroppedTitle, DoneTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, RowTitle);

            await AssertScreenAsync(harness, deadline, "with signal");

            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "at 390px, light");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-list-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-list-light")}");
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // No signal at all: Peck is closed and opened again, and still has the same rows.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, RowTitle);
            await AssertScreenAsync(harness, deadline, "with no signal");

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

    /// <summary>The rows in order, the inbox/dropped/done todos left out, the counts, the comment and the asker.</summary>
    private async Task AssertScreenAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"reading the screen {when}", () => harness.Page!.EvaluateAsync<JsonElement>(ReadScreenScript));
        output.WriteLine($"screen {when}: {read}");

        var rows = read.GetProperty("rows").EnumerateArray().Select(r => r.GetString()).ToList();
        Assert.Equal([SeededTitle, NextTitle], rows);
        Assert.Equal("1 to go · 1 done today", read.GetProperty("counts").GetString());
        Assert.Equal("1", read.GetProperty("comments").GetString());
        Assert.Equal("Theo", read.GetProperty("asker").GetString());
    }

    /// <summary>Nothing in the page is wider than it, at whatever viewport the page stands at now.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");
        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
    }
}
