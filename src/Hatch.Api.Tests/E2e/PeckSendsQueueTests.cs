using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3058's acceptance, in a real browser: changes made on the phone with no
/// signal reach Hatch once each, in the order made, each with the time it was
/// made. Peck ships no door for a test, so the case writes three rows into the
/// queue's own database from the page, as the phone would have left them, and
/// opens Peck, which sends whatever it finds. Then it puts the same three rows
/// back and opens Peck again, a second send of the same changes, and finds
/// Hatch's list as it was. The wall is off, so the person is the one at the
/// machine. Chromium at the desktop viewport.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckSendsQueueTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    internal const string Heading = "h1:text-is(\"Peck\")";

    /// <summary>The list screen's headline: <c>/peck/</c> opens a list once the phone holds one (HA-3023), so this stands where <see cref="Heading"/> did.</summary>
    internal const string ListHeading = "h1:text-is(\"Today\")";

    internal static readonly string Name = $".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

    internal const string ListKey = "PECK";

    internal const string SeededTitle = "Buy seed";

    internal const string EditedTitle = "Buy seeds";

    internal const string MadeTitle = "Sow the beans";

    /// <summary>Runs in the page: makes a list and a todo on it through the API, answering the statuses.</summary>
    internal const string SeedScript = """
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

    /// <summary>Runs in the page: the whole list as Hatch answers it now.</summary>
    private const string ReadListScript = """
        async (key) => {
          const response = await fetch(`/api/lists/${key}/full`);
          if (!response.ok) throw new Error(`the list answered ${response.status}`);
          return await response.json();
        }
        """;

    /// <summary>
    /// Runs in the page: what Peck's database holds of the lists, the open and
    /// the closed titles of each, or null while it is not there. It asks
    /// <c>databases()</c> first because opening a name nothing has yet would
    /// make an empty database of that name, which Peck would then find.
    /// </summary>
    internal const string ReadKeptScript = """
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
            const lists = await new Promise((resolve, reject) => {
              const request = db.transaction('lists').objectStore('lists').getAll();
              request.onsuccess = () => resolve(request.result);
              request.onerror = () => reject(request.error);
            });
            return {
              version: db.version,
              lists: lists.map((row) => ({
                key: row.key,
                open: row.full.open.map((todo) => todo.title),
                closed: row.full.closed.map((todo) => todo.title),
              })),
            };
          } finally {
            db.close();
          }
        }
        """;

    /// <summary>
    /// Runs in the page: adds rows to the queue in one transaction, in the order
    /// given, and answers how many rows the queue then holds. It opens the
    /// database with no version, so it never upgrades it. Nothing here tells the
    /// sender: it reads the queue when Peck opens.
    /// </summary>
    internal const string QueueScript = """
        async (rows) => {
          const db = await new Promise((resolve, reject) => {
            const open = indexedDB.open('peck');
            open.onsuccess = () => resolve(open.result);
            open.onerror = () => reject(open.error);
          });
          try {
            return await new Promise((resolve, reject) => {
              const transaction = db.transaction('changes', 'readwrite');
              const store = transaction.objectStore('changes');
              for (const row of rows) store.add(row);
              const counted = store.count();
              transaction.oncomplete = () => resolve(counted.result);
              transaction.onerror = () => reject(transaction.error);
              transaction.onabort = () => reject(transaction.error);
            });
          } finally {
            db.close();
          }
        }
        """;

    /// <summary>Runs in the page: the queue's length, and the ids and reasons of what was set aside.</summary>
    internal const string ReadQueueScript = """
        async () => {
          const db = await new Promise((resolve, reject) => {
            const open = indexedDB.open('peck');
            open.onsuccess = () => resolve(open.result);
            open.onerror = () => reject(open.error);
          });
          try {
            const read = (store) => new Promise((resolve, reject) => {
              const request = db.transaction(store).objectStore(store).getAll();
              request.onsuccess = () => resolve(request.result);
              request.onerror = () => reject(request.error);
            });
            const aside = await read('aside');
            return {
              changes: (await read('changes')).length,
              aside: aside.map((row) => ({ id: row.id, kind: row.change.kind, why: row.why })),
            };
          } finally {
            db.close();
          }
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_SendsItsQueueOnceEachInOrderWithItsOwnTimes()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckSendsQueue");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", SeedScript, new[] { ListKey, SeededTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.Equal(201, seeded.GetProperty("list").GetInt32());
            Assert.Equal(201, seeded.GetProperty("todo").GetInt32());

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Name);
            await WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
                Titles(list, "open").SequenceEqual([SeededTitle]));

            // The route takes a change to a todo as no earlier than the todo, and none later than its own clock.
            var before = await ReadListAsync(harness, deadline);
            var seededTodo = before.GetProperty("open").EnumerateArray().Single();
            var seededKey = seededTodo.GetProperty("key").GetString()!;
            var madeFrom = DateTimeOffset.Parse(seededTodo.GetProperty("createdAt").GetString()!).ToUnixTimeMilliseconds();
            var makeAt = madeFrom + 1_000;
            var editAt = madeFrom + 2_000;
            var stateAt = madeFrom + 3_000;
            output.WriteLine($"seeded todo {seededKey} created {seededTodo.GetProperty("createdAt")} (unix ms {madeFrom})");

            var makeId = Guid.NewGuid().ToString();
            var editId = Guid.NewGuid().ToString();
            var stateId = Guid.NewGuid().ToString();
            var rows = new object[]
            {
                new { id = makeId, madeAt = makeAt, list = ListKey, kind = "make", fields = new { title = MadeTitle } },
                new
                {
                    id = editId, madeAt = editAt, list = ListKey, kind = "edit", todo = seededKey,
                    fields = new { title = new { was = SeededTitle, to = EditedTitle } },
                },
                new { id = stateId, madeAt = stateAt, list = ListKey, kind = "state", todo = makeId, state = "done", was = "open" },
            };

            await deadline.BoundAsync("waiting for the clock to pass the last change", async () =>
            {
                while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() <= madeFrom + 5_000) await Task.Delay(100);
            });

            var held = await harness.EvaluateAsync<int>(deadline, "leaving three changes in the queue", QueueScript, rows);
            Assert.Equal(3, held);

            await OpenPeckAndWaitForTheQueueToEmptyAsync(harness, deadline, "sending the queue");
            var first = await ReadListAsync(harness, deadline);
            output.WriteLine($"after the send: {first}");

            var open = first.GetProperty("open").EnumerateArray().ToList();
            var closed = first.GetProperty("closed").EnumerateArray().ToList();
            Assert.Equal(seededKey, Assert.Single(open).GetProperty("key").GetString());
            var made = Assert.Single(closed);

            Assert.Equal(MadeTitle, made.GetProperty("title").GetString());
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(makeAt), Time(made, "createdAt"));
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(stateAt), Time(made, "closedAt"));

            var edited = open[0];
            Assert.Equal(EditedTitle, edited.GetProperty("title").GetString());
            var retitled = Assert.Single(EventsOf(edited, "retitled"));
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(editAt), Time(retitled, "at"));

            var created = Assert.Single(EventsOf(made, "created"));
            var statusChanged = Assert.Single(EventsOf(made, "status_changed"));
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(stateAt), Time(statusChanged, "at"));

            var createdId = created.GetProperty("id").GetInt64();
            var retitledId = retitled.GetProperty("id").GetInt64();
            var statusChangedId = statusChanged.GetProperty("id").GetInt64();
            output.WriteLine($"event ids: created {createdId}, retitled {retitledId}, status_changed {statusChangedId}");
            Assert.True(
                createdId < retitledId && retitledId < statusChangedId,
                $"events were not written in the order made: created {createdId}, retitled {retitledId}, status_changed {statusChangedId}");

            await WaitForTheKeptAsync(harness, deadline, "waiting for the phone to hold what was sent", list =>
                Titles(list, "open").SequenceEqual([EditedTitle]) && Titles(list, "closed").SequenceEqual([MadeTitle]));

            // The same three changes again, with the same ids and times: a second send, which writes nothing.
            var firstSeen = Describe(first);
            var held2 = await harness.EvaluateAsync<int>(deadline, "leaving the same three changes in the queue", QueueScript, rows);
            Assert.Equal(3, held2);

            await OpenPeckAndWaitForTheQueueToEmptyAsync(harness, deadline, "sending the same queue again");
            var second = await ReadListAsync(harness, deadline);
            output.WriteLine($"after the replay: {second}");
            Assert.Equal(firstSeen, Describe(second));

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
    /// Opens Peck again, which makes it read the queue and send it, then waits for
    /// the queue to empty. A change set aside fails the case, naming it.
    /// </summary>
    private static async Task OpenPeckAndWaitForTheQueueToEmptyAsync(E2eHarness harness, Deadline deadline, string phase)
    {
        await deadline.BoundAsync($"reloading: {phase}", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, Name);

        await deadline.BoundAsync($"waiting: {phase}", async () =>
        {
            while (true)
            {
                var queue = await harness.Page!.EvaluateAsync<JsonElement>(ReadQueueScript);
                var aside = queue.GetProperty("aside");
                if (aside.GetArrayLength() > 0)
                    throw new Xunit.Sdk.XunitException($"Hatch set a change aside while {phase}: {aside}");
                if (queue.GetProperty("changes").GetInt32() == 0) return;

                await Task.Delay(250);
            }
        });
    }

    internal static Task<JsonElement> ReadListAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the list", ReadListScript, ListKey);

    /// <summary>Reads Peck's database until the list it keeps is one <paramref name="wanted"/> accepts. Polled from here, since a page function that returns a promise is not awaited by a wait for a function.</summary>
    internal static Task<JsonElement> WaitForTheKeptAsync(
        E2eHarness harness, Deadline deadline, string phase, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync(phase, async () =>
        {
            while (true)
            {
                var kept = await harness.Page!.EvaluateAsync<JsonElement?>(ReadKeptScript);
                if (kept is { ValueKind: JsonValueKind.Object } read)
                {
                    var list = read.GetProperty("lists").EnumerateArray()
                        .Where(row => row.GetProperty("key").GetString() == ListKey)
                        .Cast<JsonElement?>().FirstOrDefault();
                    if (list is { } found && wanted(found)) return found;
                }

                await Task.Delay(250);
            }
        });

    internal static IEnumerable<string?> Titles(JsonElement list, string side) =>
        list.GetProperty(side).EnumerateArray().Select(title => title.GetString());

    private static IEnumerable<JsonElement> EventsOf(JsonElement todo, string kind) =>
        todo.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == kind);

    private static DateTimeOffset Time(JsonElement of, string field) =>
        DateTimeOffset.Parse(of.GetProperty(field).GetString()!);

    /// <summary>Every todo with its state, times and events, so two reads of the list compare as text.</summary>
    private static string Describe(JsonElement list) =>
        string.Join(
            "\n",
            list.GetProperty("open").EnumerateArray().Concat(list.GetProperty("closed").EnumerateArray())
                .OrderBy(todo => todo.GetProperty("key").GetString(), StringComparer.Ordinal)
                .Select(todo =>
                    $"{todo.GetProperty("key").GetString()} '{todo.GetProperty("title").GetString()}' {todo.GetProperty("state").GetString()} " +
                    $"created {Time(todo, "createdAt").ToUnixTimeMilliseconds()} " +
                    $"closed {(todo.GetProperty("closedAt").ValueKind == JsonValueKind.Null ? "-" : Time(todo, "closedAt").ToUnixTimeMilliseconds().ToString())} " +
                    "events " + string.Join(
                        ",",
                        todo.GetProperty("events").EnumerateArray().Select(e =>
                            $"{e.GetProperty("id").GetInt64()}:{e.GetProperty("kind").GetString()}@{Time(e, "at").ToUnixTimeMilliseconds()}"))));
}
