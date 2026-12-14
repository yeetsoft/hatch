using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using static global::Hatch.Api.Tests.Hatch.ScopeRouteMatrixTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3020: every route that exists only for Peck wears
/// <see cref="RequirePeckAttribute"/>, so it refuses while Peck is off, and
/// turning Peck off and on again takes nothing away.
/// </summary>
/// <remarks>
/// <para><b>Which routes are Peck's.</b> One in <see cref="ListsController"/> or
/// <see cref="TodosController"/>, one that takes lists
/// (<see cref="TakesListsAttribute"/>), or one under <c>api/lists</c>,
/// <c>api/todos</c> or <c>api/peck</c>. The rule is read off the code, so a route
/// added later is caught without anybody listing it. What it catches and should
/// not is named, with a reason, in <see cref="AnswersWhileOff"/> or
/// <see cref="SharedWithTheBoard"/>.</para>
///
/// <para>The two checks of the attributes need no database. The case that turns
/// Peck off runs on the real host over Postgres, and is skipped out loud without
/// it. Run it with <c>make test-api-db</c>.</para>
/// </remarks>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class PeckRouteTests
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>Belt and braces over <see cref="Deadline"/>, a little past its own budget.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Refused = "Peck is off; an admin can turn it on in Settings";

    private const string ListKey = "PCK";

    private static readonly string[] Prefixes = ["api/lists", "api/todos", "api/peck"];

    /// <summary>Peck's own, and left open on purpose.</summary>
    private static readonly (string Route, string Why)[] AnswersWhileOff =
    [
        ("PeckController.GetPeck", "it says whether Peck is on, so it answers either way"),
    ];

    /// <summary>
    /// Routes that reach a todo and that the board calls too. A literal on
    /// purpose: a route added later would otherwise excuse itself. Who may reach a
    /// list through one is the membership rule's to decide.
    /// </summary>
    private static readonly (string Route, string Why)[] SharedWithTheBoard =
    [
        ("IssuesController.GetIssue", "the board reads every issue with it"),
        ("IssuesController.PatchIssue", "the board edits every issue with it"),
        ("IssuesController.DeleteIssue", "the board deletes an issue with it"),
        ("IssueThreadController.GetComments", "the board reads an issue's comments with it"),
        ("IssueThreadController.AddComment", "the board comments on an issue with it"),
        ("IssueThreadController.GetEvents", "the board reads an issue's history with it"),
        ("AssigneeController.PutIssueAssignee", "the board assigns an issue with it"),
        ("IssueAttachmentsController.PostIssueAttachment", "the board uploads onto an issue with it"),
        ("AttachmentsController.GetAttachment", "the board serves a file with it"),
        ("ImagesController.GetImage", "the board serves a picture with it"),
    ];

    private sealed record Route(string Name, string Address, bool IsPecks, bool Refuses);

    /// <summary>
    /// A new route of Peck's fails the build until it wears the attribute, or is
    /// named as one the board calls too. The failure names it.
    /// </summary>
    [Fact]
    public void EveryRouteThatIsOnlyPecks_RefusesWhilePeckIsOff()
    {
        var excused = AnswersWhileOff.Concat(SharedWithTheBoard).Select(e => e.Route).ToHashSet();

        var problems = Routes()
            .Where(r => r.IsPecks && !r.Refuses && !excused.Contains(r.Name))
            .Select(r => $"`{r.Name}` ({r.Address}) is Peck's and does not wear `[RequirePeck]`. Add it, or, if the board also calls it, " +
                         "add it to `SharedWithTheBoard` with a reason. Peck's routes refuse while it is off (HA-3020).")
            .Order()
            .ToList();

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// The clock setting is Peck's alone and lives under <c>api/me</c>, where the rule above does not look, so
    /// it is named here: <c>PUT /api/me/clock</c> must refuse while Peck is off.
    /// </summary>
    [Fact]
    public void TheClockRoute_WearsRequirePeck()
    {
        var put = typeof(MeClockController).GetMethod(nameof(MeClockController.PutClock))!;

        Assert.True(Wears<RequirePeckAttribute>(typeof(MeClockController), put), "MeClockController.PutClock must wear [RequirePeck]");
    }

    /// <summary>
    /// <c>api/me/work-sessions</c> is not under Peck's own prefixes, so the rule that
    /// reads the routes off the code does not reach it: each action is named here.
    /// </summary>
    [Fact]
    public void EveryWorkSessionRoute_WearsRequirePeck()
    {
        var actions = typeof(MeWorkSessionsController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToList();

        Assert.Equal(13, actions.Count);
        Assert.All(actions, m => Assert.True(
            Wears<RequirePeckAttribute>(typeof(MeWorkSessionsController), m),
            $"MeWorkSessionsController.{m.Name} must wear [RequirePeck]"));
    }

    /// <summary>
    /// An exception holds only while it is true: the route is still there, still
    /// one the rule would catch, and still does not wear the attribute.
    /// </summary>
    [Fact]
    public void EveryExceptionIsStillOne()
    {
        var routes = Routes().ToDictionary(r => r.Name);
        var problems = new List<string>();

        foreach (var (name, why) in AnswersWhileOff.Concat(SharedWithTheBoard))
        {
            if (string.IsNullOrWhiteSpace(why)) problems.Add($"`{name}` is excused and says no reason");

            if (!routes.TryGetValue(name, out var route))
                problems.Add($"`{name}` is excused and is not a route - it was renamed or removed");
            else if (!route.IsPecks)
                problems.Add($"`{name}` is excused and nothing makes it Peck's - take it off the list");
            else if (route.Refuses)
                problems.Add($"`{name}` is excused and wears `[RequirePeck]` - take the attribute off, or take it off the list");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// An admin turns Peck off: each of its routes refuses a person and a key, the
    /// wall and the role gate still answer first, and the issue routes stay open.
    /// The admin turns it on again and the list, its members, its todos, a today
    /// line and the history read as they did.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TurningPeckOff_RefusesItsRoutes_AndDeletesNothing()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the wall and the switch run on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        var admin = await host.AsPersonAsync(host.Some);
        var owner = await host.AsPersonAsync(host.All);
        var member = await host.AsPersonAsync(host.None);
        var key = await host.AsKeyAsync(await host.MintKeyAsync("peck-routes", host.All));
        var nobody = await host.AsNobodyAsync();

        async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, Req req)
        {
            using var message = new HttpRequestMessage(req.Method, req.Path);
            if (req.Json is not null) message.Content = new StringContent(req.Json, Encoding.UTF8, "application/json");

            using var response = await deadline.BoundAsync($"{req.Method} {req.Path}", () => client.SendAsync(message));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        async Task DoAsync(HttpClient client, Req req)
        {
            var (status, body) = await SendAsync(client, req);
            Assert.True((int)status is >= 200 and < 300, $"{req.Method} {req.Path} answered {(int)status} {body}");
        }

        async Task SwitchAsync(bool on)
        {
            using var response = await deadline.BoundAsync(
                $"turning Peck {(on ? "on" : "off")}", () => admin.PutAsJsonAsync("/api/settings", new { peckEnabled = on }));
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"the switch answered {(int)response.StatusCode} {body}");
        }

        // A list with a second member, a ranked todo with a comment, one still in the inbox, and a today line each.
        await DoAsync(owner, Post("/api/lists", new { key = ListKey, name = "kept" }));
        await DoAsync(owner, Put($"/api/lists/{ListKey}/members/{host.None.Id}", new { role = "member" }));
        await DoAsync(owner, Post($"/api/lists/{ListKey}/todos", new { title = "ranked" }));
        await DoAsync(owner, Post($"/api/lists/{ListKey}/todos", new { title = "waiting" }));
        await DoAsync(owner, Put($"/api/todos/{ListKey}-1/place", new { }));
        await DoAsync(owner, Put($"/api/lists/{ListKey}/today", new { afterKey = $"{ListKey}-1" }));
        await DoAsync(member, Put($"/api/lists/{ListKey}/today", new { afterKey = $"{ListKey}-1" }));
        await DoAsync(owner, Post($"/api/issues/{ListKey}-1/comments", new { body = "a comment" }));

        // The issue routes are the board's too, so they answer on or off; the list's own routes do not.
        (HttpClient Client, string Path)[] issueReads =
        [
            (owner, $"/api/issues/{ListKey}-1"),
            (owner, $"/api/issues/{ListKey}-1/comments"),
            (owner, $"/api/issues/{ListKey}-1/events"),
            (owner, $"/api/issues/{ListKey}-2"),
            (owner, $"/api/issues/{ListKey}-2/events"),
        ];
        (HttpClient Client, string Path)[] listReads =
        [
            (owner, "/api/lists"),
            (owner, $"/api/lists/{ListKey}"),
            (owner, $"/api/lists/{ListKey}/todos"),
            (member, $"/api/lists/{ListKey}/todos"),
            (admin, "/api/lists/all"),
        ];

        async Task<List<string>> ReadAsync((HttpClient Client, string Path)[] reads)
        {
            var answers = new List<string>();
            foreach (var (client, path) in reads)
            {
                var (status, body) = await SendAsync(client, Get(path));
                Assert.True(status == HttpStatusCode.OK, $"GET {path} answered {(int)status} {body}");
                answers.Add($"GET {path} {body}");
            }

            return answers;
        }

        var issuesBefore = await ReadAsync(issueReads);
        var listsBefore = await ReadAsync(listReads);

        // A probe for each route that refuses, from the one table that holds a request for every route taking a list.
        var refusing = Routes().Where(r => r.IsPecks && r.Refuses).Select(r => r.Name).ToList();
        var probes = ScopeListMatrixTests.ListTaking.Where(p => refusing.Contains(p.Name)).ToList();
        var unprobed = refusing.Except(probes.Select(p => p.Name)).ToList();
        Assert.True(unprobed.Count == 0, $"add a probe to ScopeListMatrixTests.ListTaking for: {string.Join(", ", unprobed)}");

        var target = new Target(ListKey, 0, 0, 0, [], 0, 0, "", 0, 0, host.All.Id, 0, 0, 0);

        await SwitchAsync(on: false);

        var failures = new List<string>();

        foreach (var (name, probe) in probes)
        {
            var req = probe.Builds[0](target);

            foreach (var (who, client) in new[] { ("a person", probe.AdminOnly ? admin : owner), ("a key", key) })
            {
                var (status, body) = await SendAsync(client, req);
                // An admin's route takes no key, nor does a person's own work session, and the role gate says so before Peck is asked.
                var expected = (probe.AdminOnly || name.StartsWith("MeWorkSessionsController.", StringComparison.Ordinal)) && client == key
                    ? "key_not_accepted"
                    : Refused;
                if (status != HttpStatusCode.Forbidden || Error(body) != expected)
                    failures.Add($"off: {name} to {who} answered {(int)status} {body}, not 403 {expected}");
            }

            if (probe.AdminOnly)
            {
                var (status, body) = await SendAsync(owner, req);
                if (status != HttpStatusCode.Forbidden || Error(body) != "not_admin")
                    failures.Add($"off: {name} to a person who is not an admin answered {(int)status} {body}, not 403 not_admin");
            }

            var (signedOut, _) = await SendAsync(nobody, req);
            if (signedOut != HttpStatusCode.Unauthorized)
                failures.Add($"off: {name} signed out answered {(int)signedOut}, not 401");
        }

        // The clock setting is Peck's too, though it lives under api/me: a person is told Peck is off, a key is
        // told by the role gate that a key is not taken, which answers first, and nobody signed in is not let in.
        var clockReq = Put("/api/me/clock", new { on = false });
        var (clockPerson, clockPersonBody) = await SendAsync(owner, clockReq);
        if (clockPerson != HttpStatusCode.Forbidden || Error(clockPersonBody) != Refused)
            failures.Add($"off: PUT /api/me/clock to a person answered {(int)clockPerson} {clockPersonBody}, not 403 {Refused}");

        var (clockKey, clockKeyBody) = await SendAsync(key, clockReq);
        if (clockKey != HttpStatusCode.Forbidden || Error(clockKeyBody) != "key_not_accepted")
            failures.Add($"off: PUT /api/me/clock to a key answered {(int)clockKey} {clockKeyBody}, not 403 key_not_accepted");

        var (clockSignedOut, _) = await SendAsync(nobody, clockReq);
        if (clockSignedOut != HttpStatusCode.Unauthorized)
            failures.Add($"off: PUT /api/me/clock signed out answered {(int)clockSignedOut}, not 401");

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        foreach (var client in new[] { owner, key })
        {
            var (status, body) = await SendAsync(client, Get("/api/peck"));
            Assert.True(status == HttpStatusCode.OK, $"GET /api/peck answered {(int)status} {body}");
            Assert.False(JsonDocument.Parse(body).RootElement.GetProperty("enabled").GetBoolean());
        }

        Assert.Equal(issuesBefore, await ReadAsync(issueReads));

        await SwitchAsync(on: true);

        Assert.Equal(listsBefore, await ReadAsync(listReads));
        Assert.Equal(issuesBefore, await ReadAsync(issueReads));

        // Every route answers again. Deletes last, though each of these is refused for the rows the list holds.
        foreach (var (name, probe) in probes.OrderBy(p => p.Probe.Destructive || p.Probe.Last))
        {
            var (status, body) = await SendAsync(probe.AdminOnly ? admin : owner, probe.Builds[0](target));
            if (status is HttpStatusCode.Forbidden || (status is HttpStatusCode.NotFound && !probe.MemberAnswersNotFound) || (int)status >= 500)
                failures.Add($"on again: {name} answered {(int)status} {body}");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>The <c>error</c> of a refusal's body, or nothing where it has none.</summary>
    private static string? Error(string body)
    {
        if (!body.StartsWith('{')) return null;

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
    }

    /// <summary>
    /// Every action of every controller the API ships, as <c>Controller.Action</c>.
    /// Not only the Hatch module's: a route of Peck's put somewhere else is still
    /// one.
    /// </summary>
    private static IEnumerable<Route> Routes() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m =>
                {
                    var templates = Templates(t, m).ToList();
                    var verbs = m.GetCustomAttributes<HttpMethodAttribute>().SelectMany(a => a.HttpMethods);
                    var isPecks = t == typeof(ListsController)
                        || t == typeof(TodosController)
                        || Wears<TakesListsAttribute>(t, m)
                        || templates.Any(template => Prefixes.Any(prefix => IsUnder(template, prefix)));

                    return new Route(
                        $"{t.Name}.{m.Name}", $"{string.Join(", ", verbs)} {string.Join(", ", templates)}",
                        isPecks, Wears<RequirePeckAttribute>(t, m));
                }));

    private static bool Wears<TAttribute>(Type controller, MethodInfo action) where TAttribute : Attribute =>
        action.IsDefined(typeof(TAttribute), true) || controller.IsDefined(typeof(TAttribute), true);

    /// <summary>The templates an action answers at: its own under the controller's, or alone where it starts at the root.</summary>
    private static IEnumerable<string> Templates(Type controller, MethodInfo action)
    {
        var prefixes = controller.GetCustomAttributes<RouteAttribute>(true).Select(r => r.Template).DefaultIfEmpty("").ToList();
        var own = action.GetCustomAttributes<HttpMethodAttribute>().Select(a => a.Template)
            .Concat(action.GetCustomAttributes<RouteAttribute>().Select(r => r.Template));
        var name = controller.Name.Replace("Controller", "");

        foreach (var template in own)
        {
            var rooted = template is not null && (template.StartsWith('/') || template.StartsWith("~/", StringComparison.Ordinal));
            var joined = rooted ? [template!] : prefixes.Select(prefix => $"{prefix}/{template}");

            foreach (var path in joined)
                yield return path.TrimStart('~').Trim('/').Replace("[controller]", name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool IsUnder(string template, string prefix) =>
        template.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || template.StartsWith($"{prefix}/", StringComparison.OrdinalIgnoreCase);
}
