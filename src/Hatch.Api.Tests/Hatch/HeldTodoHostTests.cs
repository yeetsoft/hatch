using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A key that was let into a list reads and comments on the todo it has, on the real host with the wall up, and on nothing else: no
/// other todo in the list, no list, no write but the comment, and no board read that was built for the board. It reads the todo for as
/// long as the todo is assigned to it and it reaches the list.
/// </summary>
/// <remarks>
/// Needs Postgres, and is skipped out loud without it. Run it with <c>make test-api-db</c>. The in-memory twin, which also covers a changed
/// owner, is <see cref="TodoMineTests"/>.
/// </remarks>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class HeldTodoHostTests
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "LLL";
    private const string Held = "LLL-2";
    private const string NotHeld = "LLL-1";

    private static readonly Regex HeldKeyAsAWord = new(@"\bLLL-2\b", RegexOptions.CultureInvariant);
    private static readonly Regex ListKeyAsAWord = new(@"\bLLL\b", RegexOptions.CultureInvariant);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var message = new HttpRequestMessage(method, path);
        if (body is not null) message.Content = Json(body);

        using var response = await client.SendAsync(message);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Describe(string phase, HttpMethod method, string path, HttpStatusCode status, string body) =>
        $"{phase}: {method} {path} answered {(int)status} {(body.Length > 160 ? body[..160] : body)}";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AKeyThatHoldsATodo_ReadsItAndCommentsOnIt_AndSeesNothingElseOfTheList()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var member = await host.AddPersonAsync("list owner", PersonRole.User);
        await host.MakeOwnerOfListAsync(member);
        var key = await host.MintKeyLetIntoListAsync("held-reader", member);
        await host.GiveListTodoToKeyAsync(key, 2);
        using var client = await host.AsKeyAsync(key);
        var failures = new List<string>();

        async Task<(HttpStatusCode Status, string Body)> AskAsync(HttpMethod method, string path, object? body = null) =>
            await deadline.BoundAsync($"{method} {path}", () => SendAsync(client, method, path, body));

        async Task ExpectAsync(string phase, HttpMethod method, string path, Func<HttpStatusCode, bool> ok, object? body = null)
        {
            var (status, answer) = await AskAsync(method, path, body);
            if (!ok(status)) failures.Add(Describe(phase, method, path, status, answer));
        }

        static bool Ok(HttpStatusCode s) => (int)s is >= 200 and < 300;
        static bool NotFound(HttpStatusCode s) => s == HttpStatusCode.NotFound;

        // What it has: the todos it holds, and for each the reads and the comment.
        var (mineStatus, mine) = await AskAsync(HttpMethod.Get, "/api/todos/mine");
        if (mineStatus != HttpStatusCode.OK || !HeldKeyAsAWord.IsMatch(mine) || mine.Contains(NotHeld, StringComparison.Ordinal))
            failures.Add(Describe("mine is only the held todo", HttpMethod.Get, "/api/todos/mine", mineStatus, mine));

        await ExpectAsync("the held todo", HttpMethod.Get, $"/api/issues/{Held}", Ok);
        await ExpectAsync("its comments", HttpMethod.Get, $"/api/issues/{Held}/comments", Ok);
        await ExpectAsync("its events", HttpMethod.Get, $"/api/issues/{Held}/events", Ok);
        await ExpectAsync("a plain note", HttpMethod.Post, $"/api/issues/{Held}/comments", Ok, new { body = "drafted it" });
        await ExpectAsync("the image it links", HttpMethod.Get, $"/api/images/{host.Seed.List.Attachment}", Ok);
        await ExpectAsync("the file it links", HttpMethod.Get, $"/api/attachments/{host.Seed.List.Attachment}", Ok);

        // A question, an answer and a message on a todo are refused, as for anybody.
        foreach (var kind in new[] { "question", "answer", "message" })
            await ExpectAsync($"a {kind}", HttpMethod.Post, $"/api/issues/{Held}/comments", s => s == HttpStatusCode.BadRequest, new { body = "hello", kind });

        // The queue takes a comment on the held todo, and refuses everything else in a sentence.
        var changeA = Guid.NewGuid();
        var changeB = Guid.NewGuid();
        var changeC = Guid.NewGuid();
        var (queueStatus, queued) = await AskAsync(HttpMethod.Post, "/api/todos/changes", new
        {
            changes = new object[]
            {
                new { id = changeA, kind = "comment", todo = Held, body = "from the queue" },
                new { id = changeB, kind = "state", todo = Held, state = "done" },
                new { id = changeC, kind = "comment", todo = NotHeld, body = "not mine" },
            },
        });
        using (var doc = JsonDocument.Parse(queued))
        {
            var results = doc.RootElement.GetProperty("results");
            string Outcome(int i) => results[i].GetProperty("outcome").GetString()!;
            if (queueStatus != HttpStatusCode.OK || Outcome(0) != "written" || Outcome(1) != "refused" || Outcome(2) != "refused"
                || results[1].GetProperty("reason").GetString() != TodoKeyRefusals.For(TodoKeyRefusals.State))
                failures.Add(Describe("the queue", HttpMethod.Post, "/api/todos/changes", queueStatus, queued));
        }

        // Every other todo in the list is a todo nothing has.
        await ExpectAsync("another todo", HttpMethod.Get, $"/api/issues/{NotHeld}", NotFound);
        await ExpectAsync("its comments", HttpMethod.Get, $"/api/issues/{NotHeld}/comments", NotFound);
        await ExpectAsync("its events", HttpMethod.Get, $"/api/issues/{NotHeld}/events", NotFound);
        await ExpectAsync("a note on it", HttpMethod.Post, $"/api/issues/{NotHeld}/comments", NotFound, new { body = "hello" });

        // The list is nothing to a key.
        var (listsStatus, lists) = await AskAsync(HttpMethod.Get, "/api/lists");
        if (listsStatus != HttpStatusCode.OK || ListKeyAsAWord.IsMatch(lists) || lists.Contains(WalledHost.ListMarker, StringComparison.Ordinal))
            failures.Add(Describe("no list", HttpMethod.Get, "/api/lists", listsStatus, lists));
        await ExpectAsync("the list", HttpMethod.Get, $"/api/lists/{ListKey}", NotFound);
        await ExpectAsync("its todos", HttpMethod.Get, $"/api/lists/{ListKey}/todos", NotFound);
        await ExpectAsync("its whole read", HttpMethod.Get, $"/api/lists/{ListKey}/full", NotFound);
        await ExpectAsync("who asked", HttpMethod.Get, $"/api/lists/{ListKey}/heard", NotFound);
        await ExpectAsync("its report", HttpMethod.Get, $"/api/lists/{ListKey}/report?from=2026-01-01&to=2026-02-01", NotFound);
        await ExpectAsync("its members", HttpMethod.Put, $"/api/lists/{ListKey}/members/{member.Id}", NotFound, new { role = "owner" });

        // Every write but the comment is refused for the todo it holds, in a sentence saying whose act it is, and answers 404 for any other.
        async Task RefusedAsync(string phase, HttpMethod method, string path, string act, object? body = null)
        {
            var (status, answer) = await AskAsync(method, path, body);
            if (status != HttpStatusCode.Forbidden || !answer.Contains(TodoKeyRefusals.For(act), StringComparison.Ordinal))
                failures.Add(Describe(phase, method, path, status, answer));
        }

        await RefusedAsync("a state change", HttpMethod.Put, $"/api/todos/{Held}/state", TodoKeyRefusals.State, new { state = "done" });
        await RefusedAsync("a place", HttpMethod.Put, $"/api/todos/{Held}/place", TodoKeyRefusals.Place, new { });
        await RefusedAsync("an edit", HttpMethod.Patch, $"/api/issues/{Held}", TodoKeyRefusals.Edit, new { title = "renamed" });
        await RefusedAsync("an assignee", HttpMethod.Put, $"/api/issues/{Held}/assignee", TodoKeyRefusals.Assignee, new { kind = (string?)null, id = (Guid?)null });
        await RefusedAsync("a delete", HttpMethod.Delete, $"/api/issues/{Held}", TodoKeyRefusals.Delete);
        await RefusedAsync("a move", HttpMethod.Post, $"/api/issues/{Held}/move", TodoKeyRefusals.Move, new { });
        await ExpectAsync("a state change on another todo", HttpMethod.Put, $"/api/todos/{NotHeld}/state", NotFound, new { state = "done" });
        await ExpectAsync("an edit of another todo", HttpMethod.Patch, $"/api/issues/{NotHeld}", NotFound, new { title = "renamed" });
        await ExpectAsync("a delete of another todo", HttpMethod.Delete, $"/api/issues/{NotHeld}", NotFound);

        // The board's own reads never show it: none carries the marker.
        foreach (var path in new[]
        {
            "/api/board", "/api/issues", $"/api/issues?text={WalledHost.HeldMarker}", $"/api/search?q={WalledHost.HeldMarker}",
            "/api/plan", "/api/changelog", "/api/projects", "/api/work/queue", "/api/work/next",
        })
        {
            var (status, body) = await AskAsync(HttpMethod.Get, path);
            if ((int)status >= 500) failures.Add(Describe("a board read", HttpMethod.Get, path, status, body));
            if (body.Contains(WalledHost.HeldMarker, StringComparison.Ordinal) || HeldKeyAsAWord.IsMatch(body)
                || body.Contains(WalledHost.ListMarker, StringComparison.Ordinal) || ListKeyAsAWord.IsMatch(body))
                failures.Add($"a board read: GET {path} answered {(int)status} and its body names the held todo or its list");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [SkippableTheory(Timeout = CaseTimeoutMs)]
    [InlineData("taken back")]
    [InlineData("member removed")]
    [InlineData("agent row removed")]
    [InlineData("key revoked")]
    public async Task ATodoIsTheKeys_OnlyWhileTheKeyHasItAndReachesTheList_AndThenItIs404(string ending)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var member = await host.AddPersonAsync("list owner", PersonRole.User);
        await host.MakeOwnerOfListAsync(member);
        var key = await host.MintKeyLetIntoListAsync("held-reader", member);
        await host.GiveListTodoToKeyAsync(key, 2);
        using var client = await host.AsKeyAsync(key);

        var (before, _) = await deadline.BoundAsync("before", () => SendAsync(client, HttpMethod.Get, $"/api/issues/{Held}"));
        Assert.Equal(HttpStatusCode.OK, before);

        switch (ending)
        {
            case "taken back": await host.TakeListTodoBackAsync(2); break;
            case "member removed": await host.RemoveFromListAsync(member, agentOnly: false); break;
            case "agent row removed": await host.RemoveFromListAsync(member, agentOnly: true); break;
            case "key revoked": await host.RevokeAsync(key); break;
        }

        var failures = new List<string>();
        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, $"/api/issues/{Held}", null),
            (HttpMethod.Get, $"/api/issues/{Held}/comments", null),
            (HttpMethod.Get, $"/api/issues/{Held}/events", null),
            (HttpMethod.Post, $"/api/issues/{Held}/comments", new { body = "late" }),
            (HttpMethod.Get, $"/api/images/{host.Seed.List.Attachment}", null),
        })
        {
            var (status, answer) = await deadline.BoundAsync($"{method} {path}", () => SendAsync(client, method, path, body));
            // A revoked key is refused at the wall before any route reads the todo: it is not let in, and the todo is not shown.
            var expected = ending == "key revoked" ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound;
            if (status != expected || answer.Contains(WalledHost.HeldMarker, StringComparison.Ordinal))
                failures.Add(Describe(ending, method, path, status, answer));
        }

        if (ending != "key revoked")
        {
            var (mineStatus, mine) = await deadline.BoundAsync("mine", () => SendAsync(client, HttpMethod.Get, "/api/todos/mine"));
            if (mineStatus != HttpStatusCode.OK || mine.Contains(Held, StringComparison.Ordinal))
                failures.Add(Describe(ending, HttpMethod.Get, "/api/todos/mine", mineStatus, mine));
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
