using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3056's acceptance, in a real browser: Peck keeps every list the person is
/// in on the phone, asks again with each list's mark and is told <c>304</c>, and
/// with no signal at all, after being closed and opened again, still has every
/// list to read. The wall is off, so the person is the one at the machine.
/// Chromium at the desktop viewport.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckKeepsListsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Peck\")";

    private static readonly string Name = $".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

    private const string ListKey = "PECK";

    private const string TodoTitle = "Buy seed";

    /// <summary>
    /// Runs in the page: makes a list and a todo on it through the API, as the
    /// person at the machine. Answers the statuses, so a refusal is read in the failure.
    /// </summary>
    private const string SeedScript = """
        async ([key, title]) => {
          const post = async (path, body) => (await fetch(path, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(body),
          })).status;
          const list = await post('/api/lists', { key, name: 'Chores' });
          const todo = await post(`/api/lists/${key}/todos`, { title });
          return { list, todo };
        }
        """;

    /// <summary>
    /// Runs in the page: what Peck's database holds, or null while it is not
    /// there. It asks <c>databases()</c> first because opening a name nothing has
    /// yet would make an empty database of that name, which Peck would then find.
    /// </summary>
    private const string ReadKeptScript = """
        async () => {
          const found = await indexedDB.databases();
          if (!found.some((db) => db.name === 'peck')) return null;
          const db = await new Promise((resolve, reject) => {
            const open = indexedDB.open('peck');
            open.onsuccess = () => resolve(open.result);
            open.onerror = () => reject(open.error);
          });
          try {
            if (!db.objectStoreNames.contains('lists')) return null;
            const read = (store, ask) => new Promise((resolve, reject) => {
              const request = ask(db.transaction(store).objectStore(store));
              request.onsuccess = () => resolve(request.result);
              request.onerror = () => reject(request.error);
            });
            const lists = await read('lists', (s) => s.getAll());
            return {
              version: db.version,
              lists: lists.map((row) => ({
                key: row.key,
                myRole: row.myRole,
                mark: row.mark,
                answeredAt: row.answeredAt,
                open: row.full.open.map((todo) => todo.title),
                members: row.full.members.length,
              })),
              owner: (await read('meta', (s) => s.get('owner'))) ?? null,
              persist: (await read('meta', (s) => s.get('persist'))) ?? null,
            };
          } finally {
            db.close();
          }
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_KeepsEveryListForReadingWithNoSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckKeepsLists");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Name);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", SeedScript, new[] { ListKey, TodoTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.Equal(201, seeded.GetProperty("list").GetInt32());
            Assert.Equal(201, seeded.GetProperty("todo").GetInt32());

            // Peck's files are kept by its worker, so the reload below, and the one with no signal, find it.
            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));

            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Name);
            var kept = await WaitForTheListToBeKeptAsync(harness, deadline);
            output.WriteLine($"kept: {kept}");
            // Moves with `STEPS` in `keep/db.ts`: one more step is one more version.
            Assert.Equal(3, kept.GetProperty("version").GetInt32());
            Assert.Equal(LocalCaller.DefaultName, kept.GetProperty("owner").GetProperty("name").GetString());
            var list = kept.GetProperty("lists").EnumerateArray().Single();
            Assert.Equal(ListKey, list.GetProperty("key").GetString());
            Assert.Equal("owner", list.GetProperty("myRole").GetString());

            // A second look sends the list's mark, and a real browser lets Hatch's 304 through.
            var notModified = harness.Page!.WaitForResponseAsync(
                response => response.Url.EndsWith($"/api/lists/{ListKey}/full", StringComparison.Ordinal) && response.Status == 304);
            await harness.EvaluateAsync<bool>(deadline, "signalling that signal returned", "() => window.dispatchEvent(new Event('online'))");
            var response = await deadline.BoundAsync("waiting for a 304", () => notModified);
            Assert.Equal(304, response!.Status);

            // No signal at all: Peck is closed and opened again, and still has every list.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Peck.ListHeading);

            var offline = await harness.EvaluateAsync<JsonElement>(deadline, "reading what is kept, offline", ReadKeptScript);
            output.WriteLine($"kept offline: {offline}");
            var offlineList = offline.GetProperty("lists").EnumerateArray().Single();
            Assert.Equal(ListKey, offlineList.GetProperty("key").GetString());
            Assert.Equal(TodoTitle, offlineList.GetProperty("open").EnumerateArray().Single().GetString());
            Assert.Equal(LocalCaller.DefaultName, offline.GetProperty("owner").GetProperty("name").GetString());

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

    /// <summary>
    /// Reads Peck's database until it holds the seeded list with its todo. Polled from here:
    /// a page function that returns a promise is not awaited by a wait for a function.
    /// </summary>
    private static Task<JsonElement> WaitForTheListToBeKeptAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("waiting for the list to be kept", async () =>
        {
            while (true)
            {
                var kept = await harness.Page!.EvaluateAsync<JsonElement?>(ReadKeptScript);
                if (kept is { ValueKind: JsonValueKind.Object } read
                    && read.GetProperty("lists").EnumerateArray().Any(list =>
                        list.GetProperty("key").GetString() == ListKey
                        && list.GetProperty("open").EnumerateArray().Any(title => title.GetString() == TodoTitle)))
                    return read;

                await Task.Delay(250);
            }
        });
}
