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
/// A todo that waits on a ticket, on the real host with the wall up and a real Postgres: what the board, the plan, the queue, search and
/// a ticket's own page say before and after, to the list's member and to everybody who is not. Skipped out loud without a database;
/// <c>make test-api-db</c> runs it.
/// </summary>
public class TodoWaitsHostTests
{
    private const int BudgetSeconds = 90;
    private const int TimeoutMs = (BudgetSeconds + 10) * 1000;
    private const string NoDatabase = $"{HatchDatabase.Variable} is unset - this runs on the real host over Postgres. Run `make test-api-db`.";

    private static readonly Regex ListKeyAsAWord = new(@"\bLLL\b", RegexOptions.CultureInvariant);

    /// <summary>What a person or a key reads, each a route a wait must not move.</summary>
    private static readonly string[] Reads =
    [
        "/api/board", "/api/plan/AAA-1", "/api/work/queue", "/api/issues/AAA-1", "/api/issues/AAA-1/events", "/api/search?q=issue",
    ];

    /// <summary>The stamps a read puts on itself: the time it was made, which differs between any two reads.</summary>
    private static Regex ReadClock() => new("\"(at|asOf)\":\"[^\"]*\"", RegexOptions.CultureInvariant);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<string> BodyAsync(HttpClient client, string path, Deadline deadline)
    {
        using var response = await deadline.BoundAsync(path, () => client.GetAsync(path));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path} answered {(int)response.StatusCode}: {body}");
        return ReadClock().Replace(body, "\"$1\":\"<read time>\"");
    }

    private static DbContextOptions<HatchContext> OptionsOf(WalledHost host) =>
        new DbContextOptionsBuilder<HatchContext>().UseNpgsql(host.ConnectionString).Options;

    [SkippableFact(Timeout = TimeoutMs)]
    public async Task AWait_ChangesNothingTheBoardReads_AndNothingAnOutsiderReads()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(BudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var owner = await host.AddPersonAsync("list owner", PersonRole.User);
        var outsider = await host.AddPersonAsync("list outsider", PersonRole.User);
        var admin = await host.AddPersonAsync("list admin", PersonRole.Admin);
        await host.MakeOwnerOfListAsync(owner);

        using var ownerClient = await host.AsPersonAsync(owner);
        using var outsiderClient = await host.AsPersonAsync(outsider);
        using var adminClient = await host.AsPersonAsync(admin);
        using var ownerKeyClient = await host.AsKeyAsync(await host.MintKeyAsync("waits-key", owner));
        using var outsiderKeyClient = await host.AsKeyAsync(await host.MintKeyAsync("waits-outsider-key", outsider));
        var callers = new (string Name, HttpClient Client)[]
        {
            ("the member", ownerClient),
            ("an outsider", outsiderClient),
            ("an admin outside the list", adminClient),
            ("the member's key", ownerKeyClient),
            ("an outsider's key", outsiderKeyClient),
        };

        var before = new Dictionary<(string, string), string>();
        foreach (var (name, client) in callers)
            foreach (var path in Reads) before[(name, path)] = await BodyAsync(client, path, deadline);

        var ticket = await TicketRowAsync(host, "AAA", 1);
        var eventsBefore = await EventCountAsync(host, ticket.Id);

        using var put = await deadline.BoundAsync("the wait", () => ownerClient.PutAsync("/api/todos/LLL-1/waits/AAA-1", Json(new { })));
        var answer = await put.Content.ReadAsStringAsync();
        Assert.True(put.StatusCode == HttpStatusCode.OK, $"PUT wait answered {(int)put.StatusCode}: {answer}");
        using (var doc = JsonDocument.Parse(answer))
            Assert.Contains("AAA-1", doc.RootElement.GetProperty("dependsOnKeys").EnumerateArray().Select(e => e.GetString()));

        var failures = new List<string>();
        foreach (var (name, client) in callers)
            foreach (var path in Reads)
            {
                // The one read that is meant to change: the member's own read of the ticket now names the todo that waits
                // on it, in its list of todos. That, and what every other reader is told of it, is held in LinkedTodosHostTests.
                if (name == "the member" && path == "/api/issues/AAA-1") continue;

                var after = await BodyAsync(client, path, deadline);
                if (after != before[(name, path)]) failures.Add($"{name} reads {path} differently once a todo waits on the ticket: {Difference(before[(name, path)], after)}");
                if (after.Contains(WalledHost.ListMarker, StringComparison.Ordinal))
                    failures.Add($"{name} reads the list's text in {path}");
                if (ListKeyAsAWord.IsMatch(after))
                    failures.Add($"{name} reads the list's key in {path}");
            }

        // The ticket has no event of the wait, and its UpdatedAt has not moved.
        Assert.Equal(ticket.UpdatedAt, (await TicketRowAsync(host, "AAA", 1)).UpdatedAt);
        Assert.Equal(eventsBefore, await EventCountAsync(host, ticket.Id));

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [SkippableFact(Timeout = TimeoutMs)]
    public async Task ATodoNamesWhatItWaitsOn_BlankWhereTheReaderCannotSee_AndTheWaitGoesWithTheTicketOrTheTodo()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(BudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var owner = await host.AddPersonAsync("list owner", PersonRole.User);
        await host.MakeOwnerOfListAsync(owner);

        // Sees A and not B: a member of the list who cannot see the ticket B holds.
        await host.MakeMemberOfListAsync(host.Some);

        using var ownerClient = await host.AsPersonAsync(owner);
        using var narrowClient = await host.AsPersonAsync(host.Some);

        foreach (var key in new[] { "AAA-1", "BBB-1" })
        {
            using var wait = await deadline.BoundAsync("a wait", () => ownerClient.PutAsync($"/api/todos/LLL-1/waits/{key}", Json(new { })));
            Assert.True(wait.StatusCode == HttpStatusCode.OK, $"PUT wait on {key} answered {(int)wait.StatusCode}");
        }

        // A todo may wait on more than one ticket, and the member reads both by name.
        var own = await TicketsOfAsync(ownerClient, deadline);
        Assert.Equal(["AAA-1", "BBB-1"], own.Select(t => t.GetProperty("key").GetString()).Order().ToArray());
        Assert.All(own, t => Assert.True(t.GetProperty("waits").GetBoolean()));
        Assert.All(own, t => Assert.False(t.GetProperty("landed").GetBoolean()));

        // A member who cannot see B reads the todo waiting on it, and nothing of B.
        var narrow = await TicketsOfAsync(narrowClient, deadline);
        Assert.Equal(2, narrow.Count);
        var hidden = Assert.Single(narrow, t => string.IsNullOrEmpty(t.GetProperty("key").GetString()));
        Assert.True(hidden.GetProperty("waits").GetBoolean());
        Assert.False(hidden.GetProperty("landed").GetBoolean());
        Assert.True(string.IsNullOrEmpty(hidden.GetProperty("title").GetString()));
        Assert.True(string.IsNullOrEmpty(hidden.GetProperty("column").GetString()));
        Assert.Contains(narrow, t => t.GetProperty("key").GetString() == "AAA-1");

        // The todo's own page, read by that member, drops the ticket they cannot see: it is left out and never thrown on.
        using (var page = JsonDocument.Parse(await BodyAsync(narrowClient, "/api/issues/LLL-1", deadline)))
        {
            var waits = page.RootElement.GetProperty("dependsOnKeys").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("AAA-1", waits);
            Assert.DoesNotContain("BBB-1", waits);
        }

        // The wait is a row in the dependency table, and it goes with either end.
        await using var db = ScopeSeed.Request(OptionsOf(host), VisibleProjects.Everything, [host.Seed.List.Project]);
        var todoId = host.Seed.List.Issue;
        Assert.Equal(2, await db.Dependencies.CountAsync(d => d.IssueId == todoId && d.DependsOn!.Project!.Kind == ProjectKinds.Board));

        var b = await TicketRowAsync(host, "BBB", 1);
        Assert.Equal(1, await DeleteRowAsync(db, b.Id));
        Assert.Equal(1, await db.Dependencies.CountAsync(d => d.IssueId == todoId && d.DependsOn!.Project!.Kind == ProjectKinds.Board));
        var left = await TicketsOfAsync(ownerClient, deadline);
        Assert.Equal(["AAA-1"], left.Select(t => t.GetProperty("key").GetString()).ToArray());

        // Moving the ticket to another project keeps the wait.
        var a = await TicketRowAsync(host, "AAA", 1);
        await db.Issues.Where(i => i.Id == a.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ProjectId, host.Seed.ProjectB).SetProperty(i => i.Number, 77));
        Assert.Equal(1, await db.Dependencies.CountAsync(d => d.IssueId == todoId && d.DependsOn!.Project!.Kind == ProjectKinds.Board));
        Assert.Equal(["BBB-77"], (await TicketsOfAsync(ownerClient, deadline)).Select(t => t.GetProperty("key").GetString()).ToArray());

        // Deleting the todo takes the wait with it.
        Assert.Equal(1, await DeleteRowAsync(db, todoId));
        Assert.Equal(0, await db.Dependencies.CountAsync(d => d.IssueId == todoId && d.DependsOn!.Project!.Kind == ProjectKinds.Board));
    }

    // SQL, since EF refuses ExecuteDelete on a table it shares with a search split.
    private static Task<int> DeleteRowAsync(HatchContext db, long issueId) =>
        db.Database.ExecuteSqlAsync($"DELETE FROM hatch.\"Issues\" WHERE \"Id\" = {issueId}");

    private static async Task<IssueRow> TicketRowAsync(WalledHost host, string project, int number)
    {
        await using var db = ScopeSeed.Request(OptionsOf(host), VisibleProjects.Everything);
        return await db.Issues.AsNoTracking().Where(i => i.Project!.Key == project && i.Number == number)
            .Select(i => new IssueRow(i.Id, i.UpdatedAt)).SingleAsync();
    }

    private static async Task<int> EventCountAsync(WalledHost host, long issueId)
    {
        await using var db = ScopeSeed.Request(OptionsOf(host), VisibleProjects.Everything);
        return await db.IssueEvents.CountAsync(e => e.IssueId == issueId);
    }

    private sealed record IssueRow(long Id, DateTimeOffset UpdatedAt);

    /// <summary>Where two bodies first part, with a little of each around it.</summary>
    private static string Difference(string was, string now)
    {
        var at = 0;
        while (at < was.Length && at < now.Length && was[at] == now[at]) at++;
        string Around(string text) => text.Substring(Math.Max(0, at - 60), Math.Min(text.Length - Math.Max(0, at - 60), 140));
        return $"at {at}: was ...{Around(was)}... now ...{Around(now)}...";
    }

    private static async Task<List<JsonElement>> TicketsOfAsync(HttpClient client, Deadline deadline)
    {
        var body = await BodyAsync(client, "/api/lists/LLL/full", deadline);
        using var doc = JsonDocument.Parse(body);
        var todos = doc.RootElement.GetProperty("open").EnumerateArray().Concat(doc.RootElement.GetProperty("closed").EnumerateArray());
        var todo = todos.Single(t => t.GetProperty("key").GetString() == "LLL-1");
        return todo.GetProperty("tickets").EnumerateArray().Select(t => t.Clone()).ToList();
    }
}
