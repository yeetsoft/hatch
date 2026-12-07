using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The todos a ticket's own read carries, on the real host with the wall up and a real Postgres. One ticket holds all three links, and is
/// read by the list's member, who is told of the three todos and nothing else, and by every kind of reader who is not, who is told of none:
/// the whole answer of each read is searched for a todo's key, its title, and the list's key and name. Skipped out loud without a
/// database; <c>make test-api-db</c> runs it.
/// </summary>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class LinkedTodosHostTests
{
    private const int BudgetSeconds = 120;
    private const int TimeoutMs = (BudgetSeconds + 10) * 1000;
    private const string NoDatabase = $"{HatchDatabase.Variable} is unset - this runs on the real host over Postgres. Run `make test-api-db`.";

    /// <summary>The seeded list's key and name: what a read that names the list says.</summary>
    private static readonly Regex ListKeyAsAWord = new(@"\bLLL\b", RegexOptions.CultureInvariant);

    private static readonly Regex ListNameAsAValue = new("\"L\"", RegexOptions.CultureInvariant);
    private static readonly Regex AnyTodoKey = new(@"\bLLL-\d+\b", RegexOptions.CultureInvariant);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient client, string path, Deadline deadline)
    {
        using var response = await deadline.BoundAsync(path, () => client.GetAsync(path));
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> SendAsync(Func<Task<HttpResponseMessage>> send, string what, Deadline deadline)
    {
        using var response = await deadline.BoundAsync(what, send);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{what} answered {(int)response.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    [SkippableFact(Timeout = TimeoutMs)]
    public async Task ATicketWithAllThreeLinks_NamesItsTodosToTheMemberAlone_AndToNobodyElseOnAnyRead()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(BudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var owner = await host.AddPersonAsync("list owner", PersonRole.User);
        var admin = await host.AddPersonAsync("list admin", PersonRole.Admin);
        await host.MakeOwnerOfListAsync(owner);
        await StartNumberingAfterTheSeedAsync(host);

        using var ownerClient = await host.AsPersonAsync(owner);
        using var ownerKeyClient = await host.AsKeyAsync(await host.MintKeyAsync("linked-owner-key", owner));
        using var runnerClient = await host.AsKeyAsync(await host.MintKeyAsync("linked-runner-key", null));

        // T2 is a todo the ticket is filed from, through the queue's own change: the ticket is X.
        var t2 = await MakeTodoAsync(ownerClient, deadline, "second todo", null);
        var filed = await SendAsync(() => ownerClient.PostAsync("/api/todos/changes", Json(new
        {
            changes = new[] { new { id = Guid.NewGuid(), kind = "file", todo = t2, project = "AAA", type = "story" } },
        })), "filing the ticket", deadline);
        var result = filed.GetProperty("results").EnumerateArray().Single();
        Assert.True(result.GetProperty("outcome").GetString() == "written", result.ToString());
        var x = result.GetProperty("key").GetString()!;

        // The ticket starts as a copy of the todo's title; that copy is the ticket's own text, so it is put back to plain words, and
        // the marker stays what it says it is: the list's text.
        await ReplaceCopiedTitleAsync(host, x);

        // T1 is made from X, and T3 waits on X.
        var t1 = await MakeTodoAsync(ownerClient, deadline, "first todo", x);
        var t3 = await MakeTodoAsync(ownerClient, deadline, "third todo", null);
        await SendAsync(() => ownerClient.PutAsync($"/api/todos/{t3}/waits/{x}", Json(new { })), "the wait", deadline);
        string[] todoKeys = [t1, t2, t3];

        string[] reads =
        [
            $"/api/issues/{x}", $"/api/issues/{x}/comments", $"/api/issues/{x}/events",
            "/api/board", $"/api/plan/{x}",
            $"/api/issues?filedFromKey={x}", $"/api/issues?filedFromKey={t2}", $"/api/issues?text={WalledHost.ListMarker}",
            $"/api/search?q={WalledHost.ListMarker}", "/api/search?q=todo",
            $"/api/work/{x}", "/api/work/next", "/api/work/queue",
        ];

        // ---- Everybody who is not the member ----

        var readers = new (string Name, HttpClient Client)[]
        {
            ("a person outside the list, scope all", await host.AsPersonAsync(host.All)),
            ("a person whose scope holds nothing", await host.AsPersonAsync(host.None)),
            ("an admin outside the list", await host.AsPersonAsync(admin)),
            ("the member's key", ownerKeyClient),
            ("a runner's key", runnerClient),
        };

        var failures = new List<string>();
        foreach (var (name, client) in readers)
        {
            foreach (var path in reads)
            {
                var (status, body) = await GetAsync(client, path, deadline);
                if ((int)status >= 500) failures.Add($"{name} reads {path}: {(int)status}");

                // What the caller typed is theirs to read back, a todo's key in a query included.
                foreach (var typed in todoKeys) body = body.Replace(typed, "<typed>", StringComparison.Ordinal);
                foreach (var key in todoKeys)
                    if (body.Contains(key, StringComparison.Ordinal)) failures.Add($"{name} reads a todo's key {key} in {path}");
                if (AnyTodoKey.IsMatch(body)) failures.Add($"{name} reads a todo's key in {path}");
                if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal)) failures.Add($"{name} reads a todo's title in {path}");
                if (ListKeyAsAWord.IsMatch(body)) failures.Add($"{name} reads the list's key in {path}");
                if (ListNameAsAValue.IsMatch(body)) failures.Add($"{name} reads the list's name in {path}");
            }

            // The one that matters most reads the ticket, and it says nothing in its field of todos.
            var (readStatus, read) = await GetAsync(client, $"/api/issues/{x}", deadline);
            if (readStatus == HttpStatusCode.OK)
            {
                using var doc = JsonDocument.Parse(read);
                if (doc.RootElement.GetProperty("todos").GetArrayLength() != 0) failures.Add($"{name} reads todos on {x}");
            }
        }

        // The runner is let into the ticket, so its two dispatch reads are not answers about nothing.
        var (workStatus, _) = await GetAsync(runnerClient, $"/api/work/{x}", deadline);
        Assert.True(workStatus == HttpStatusCode.OK, $"the runner's key reads /api/work/{x} as {(int)workStatus}, so the dispatch read held nothing to search");
        var (queueStatus, queue) = await GetAsync(runnerClient, "/api/work/queue", deadline);
        Assert.True(queueStatus == HttpStatusCode.OK && queue.Contains($"\"{x}\"", StringComparison.Ordinal), $"the queue did not hold {x}");

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        // ---- The member ----

        var (ownStatus, own) = await GetAsync(ownerClient, $"/api/issues/{x}", deadline);
        Assert.True(ownStatus == HttpStatusCode.OK, own);
        using var ownDoc = JsonDocument.Parse(own);
        var root = ownDoc.RootElement;

        var todos = root.GetProperty("todos").EnumerateArray().ToDictionary(t => t.GetProperty("key").GetString()!);
        Assert.Equal(todoKeys.Order().ToArray(), todos.Keys.Order().ToArray());
        Assert.Equal(["pulled-in"], Links(todos[t1]));
        // Filing a ticket from a todo also makes the todo wait on it.
        Assert.Equal(["filed", "waits"], Links(todos[t2]));
        Assert.Equal(["waits"], Links(todos[t3]));
        Assert.All(todos.Values, t =>
        {
            Assert.Equal("open", t.GetProperty("state").GetString());
            Assert.Equal("LLL", t.GetProperty("listKey").GetString());
            Assert.Equal("L", t.GetProperty("listName").GetString());
            Assert.Contains(WalledHost.ListMarker, t.GetProperty("title").GetString());
        });

        // And none of the four fields names a todo, the member's read included.
        Assert.Equal(JsonValueKind.Null, root.GetProperty("filedFromKey").ValueKind);
        foreach (var field in new[] { "filedKeys", "dependsOnKeys", "dependentKeys" })
            Assert.Empty(root.GetProperty(field).EnumerateArray());
    }

    /// <summary>The seed wrote two issues into the list and into each board without counting them, so the next one is told to start after them.</summary>
    private static async Task StartNumberingAfterTheSeedAsync(WalledHost host)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(host.ConnectionString).Options;
        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [host.Seed.List.Project]);
        await db.Projects.Where(p => p.Id == host.Seed.List.Project).ExecuteUpdateAsync(s => s.SetProperty(p => p.NextIssueNumber, 3));
        await db.Projects.Where(p => p.Id == host.Seed.ProjectA).ExecuteUpdateAsync(s => s.SetProperty(p => p.NextIssueNumber, 3));
    }

    private static string[] Links(JsonElement todo) => todo.GetProperty("links").EnumerateArray().Select(l => l.GetString()!).ToArray();

    /// <summary>A todo made with the title <paramref name="what"/> and the list's marker; <paramref name="from"/> names the ticket it is made from.</summary>
    private static async Task<string> MakeTodoAsync(HttpClient client, Deadline deadline, string what, string? from)
    {
        var made = await SendAsync(() => client.PostAsync("/api/lists/LLL/todos",
            Json(new { title = $"{what} {WalledHost.ListMarker}", filedFromKey = from })), $"making {what}", deadline);
        return made.GetProperty("key").GetString()!;
    }

    /// <summary>Puts the title the queue copied from the todo, and the copy in the ticket's first event, back to plain words.</summary>
    private static async Task ReplaceCopiedTitleAsync(WalledHost host, string key)
    {
        IssueKey.TryParse(key, out var project, out var number);
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(host.ConnectionString).Options;
        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything);
        var ticket = await db.Issues.Include(i => i.Events).SingleAsync(i => i.Project!.Key == project && i.Number == number);
        ticket.Title = ticket.Title.Replace(WalledHost.ListMarker, "ticket", StringComparison.Ordinal);
        ticket.Description = ticket.Description.Replace(WalledHost.ListMarker, "ticket", StringComparison.Ordinal);
        foreach (var e in ticket.Events.Where(e => e.Payload is not null))
            e.Payload = e.Payload!.Replace(WalledHost.ListMarker, "ticket", StringComparison.Ordinal);
        await db.SaveChangesAsync();
    }

    [SkippableFact(Timeout = TimeoutMs)]
    public async Task WithPeckOff_TheMemberReadsNoTodos()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(BudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var owner = await host.AddPersonAsync("list owner", PersonRole.User);
        var admin = await host.AddPersonAsync("site admin", PersonRole.Admin);
        await host.MakeOwnerOfListAsync(owner);
        await StartNumberingAfterTheSeedAsync(host);
        using var ownerClient = await host.AsPersonAsync(owner);

        await MakeTodoAsync(ownerClient, deadline, "first todo", "AAA-1");
        var before = await SendAsync(() => ownerClient.GetAsync("/api/issues/AAA-1"), "reading the ticket", deadline);
        Assert.Equal(1, before.GetProperty("todos").GetArrayLength());

        using var adminClient = await host.AsPersonAsync(admin);
        await SendAsync(() => adminClient.PutAsync("/api/settings", Json(new { peckEnabled = false })), "turning Peck off", deadline);

        var after = await SendAsync(() => ownerClient.GetAsync("/api/issues/AAA-1"), "reading the ticket", deadline);
        Assert.Equal(0, after.GetProperty("todos").GetArrayLength());
    }
}
