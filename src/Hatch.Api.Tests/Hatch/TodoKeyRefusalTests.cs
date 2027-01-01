using System.Reflection;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.TodoChangeKinds;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a key may not do to a todo it holds, and the audit that holds every route and every kind of change to it.
/// </summary>
/// <remarks>
/// The tables below are the audit, written once, the way <c>AdminSurfaceTests</c> lists what a key reaches: a route or a kind of
/// change that writes and is not named here fails the build with its name in it, and so does a name that no longer exists. The
/// fix is to decide what a key that holds the todo gets, and to write it beside the name.
/// </remarks>
public class TodoKeyRefusalTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    /// <summary>
    /// Every route that writes, names a todo by <c>{key}</c> and lets a key in, as "Controller.Action", and the act a key that holds
    /// the todo is told it may not do. The act is the one the action's <see cref="TodoActAttribute"/> names, or the generic one.
    /// </summary>
    private static readonly Dictionary<string, string> RefusedRoutes = new()
    {
        // The states and the rank: a todo is closed, reopened, placed and handed on by a person.
        ["TodosController.PutTodoState"] = TodoKeyRefusals.State,
        ["TodosController.PutTodoPlace"] = TodoKeyRefusals.Place,
        ["TodosController.PutTodoInbox"] = TodoKeyRefusals.Inbox,
        ["TodosController.PostTodoHandoff"] = TodoKeyRefusals.Handoff,

        // The fields, the delete and the move. A todo's title, notes, due date, asker and source are fields of the patch.
        ["IssuesController.PatchIssue"] = TodoKeyRefusals.Edit,
        ["IssuesController.DeleteIssue"] = TodoKeyRefusals.Delete,
        ["IssuesController.MoveIssue"] = TodoKeyRefusals.Move,

        // Who has it, a file on it, a wait, and a claim.
        ["AssigneeController.PutIssueAssignee"] = TodoKeyRefusals.Assignee,
        ["IssueAttachmentsController.PostIssueAttachment"] = TodoKeyRefusals.Attach,
        ["TodoWaitsController.PutWait"] = TodoKeyRefusals.Wait,
        ["TodoWaitsController.DeleteWait"] = TodoKeyRefusals.Wait,
        ["IssueThreadController.PutCommentSent"] = TodoKeyRefusals.Sent,
        ["IssueClaimController.TakeClaim"] = TodoKeyRefusals.Claim,
        ["IssueClaimController.Heartbeat"] = TodoKeyRefusals.Claim,
        ["IssueClaimController.ReleaseClaim"] = TodoKeyRefusals.Claim,
    };

    /// <summary>
    /// Routes that write and are the board's own, which a key reaches for a board issue and is refused for a todo it holds, in the
    /// generic sentence: a person's call, with nothing more to say of which one.
    /// </summary>
    private static readonly HashSet<string> RefusedGenerically =
    [
        "BroughtCurrentController.PutBroughtCurrent",
        "BuildCheckController.PutBuildCheck",
        "IssueCapabilitiesController.DeleteCapability",
        "IssueCapabilitiesController.PatchCapability",
        "IssueCapabilitiesController.PostCapability",
        "IssueCapabilitiesController.PostVerdict",
        "IssueCapabilitiesController.PutOrder",
        "IssueChangesController.PostOutcome",
        "IssueContributionController.PutIssueContribution",
        "IssueDangerousController.PutIssueDangerous",
        "IssueDependenciesController.AddDependency",
        "IssueDependenciesController.RemoveDependency",
        "IssueDesignController.PostIssueDesigned",
        "IssueDreamsController.PutIssueDreams",
        "IssueHumanNoteController.PutIssueHumanNote",
        "IssueHumanWorkController.PutIssueHumanWork",
        "IssueMessagesController.Deliver",
        "IssueNoCodeController.PutIssueNoCode",
        "IssueOnePrController.PutIssueOnePr",
        "IssuePicksController.PatchIssuePicks",
        "IssueReleaseNoteController.PutIssueReleaseNote",
        "IssueRemandController.Remand",
        "IssueRunnerOmissionsController.DeleteOmittedRunner",
        "IssueRunnerOmissionsController.PutOmittedRunner",
        "IssueRunnerTagsController.PutIssueRunnerTags",
        "IssueServesController.PutServes",
        "IssueSplitRequestController.PostSplitDeclined",
        "IssueSplitWriteController.PostSplit",
        "IssueStopgapController.PutIssueStopgap",
        "IssueWaitingPullRequestController.PutWaitingPullRequest",
        "IssueWorkLogController.PostEntry",
        "LandingController.PutLanding",
        "MergeCheckController.PutMergeCheck",
        "PullRequestStateController.PutPullRequestState",
        "QuestionOverturnController.Overturn",
        "VerdictsController.PostVerdict",
        "WorkController.ClosedWork",
        "WorkController.HopWork",
        "WorkController.LandedWork",
        "WorkController.MergedWork",
        "WorkController.PushbackWork",
        "WorkController.EmptiedWork",
        "WorkController.VerdictWork",
    ];

    /// <summary>The one write a key makes to a todo it holds.</summary>
    private static readonly string[] AllowedRoutes = ["IssueThreadController.AddComment"];

    /// <summary>Routes whose <c>{key}</c> is a list's or a project's, not a todo's: the filter reads no todo from them.</summary>
    private static readonly HashSet<string> NamesNoTodo =
    [
        "ListsController.AddTodo",
        "ListsController.DeleteAgent",
        "ListsController.DeleteList",
        "ListsController.DeleteMember",
        "ListsController.PatchList",
        "ListsController.PutAgent",
        "ListsController.PutMember",
        "ListsController.PutToday",
    ];

    /// <summary>
    /// Every kind of change, as the <c>kind</c> it is sent under, and the sentence a key is answered <c>refused</c> with. A kind that
    /// names a todo says the act is a person's; <c>make</c>, <c>today</c> and <c>clock</c> name none and keep the old sentence.
    /// </summary>
    private static readonly Dictionary<string, string> RefusedKinds = new()
    {
        ["edit"] = TodoKeyRefusals.For(TodoKeyRefusals.Edit),
        ["pick"] = TodoKeyRefusals.For(TodoKeyRefusals.Edit),
        ["state"] = TodoKeyRefusals.For(TodoKeyRefusals.State),
        ["place"] = TodoKeyRefusals.For(TodoKeyRefusals.Place),
        ["assign"] = TodoKeyRefusals.For(TodoKeyRefusals.Assignee),
        ["handoff"] = TodoKeyRefusals.For(TodoKeyRefusals.Handoff),
        ["file"] = TodoKeyRefusals.For(TodoKeyRefusals.File),
        ["wait"] = TodoKeyRefusals.For(TodoKeyRefusals.Wait),
        ["unwait"] = TodoKeyRefusals.For(TodoKeyRefusals.Wait),
        ["sent"] = TodoKeyRefusals.For(TodoKeyRefusals.Sent),

        // Time, a split and the assignee write on a board issue keep their own sentences.
        ["time"] = TimeTodoChange.NotAPerson,
        ["make"] = TodoChangeQueue.KeyMayOnlyComment,
        ["today"] = TodoChangeQueue.KeyMayOnlyComment,
        ["clock"] = TodoChangeQueue.KeyMayOnlyComment,
    };

    /// <summary>The kinds a key may send.</summary>
    private static readonly string[] AllowedKinds = ["comment"];

    // ----- the routes -----

    /// <summary>Every non-read action in the module that lets a key in and has <c>{key}</c> in its route, as "Controller.Action".</summary>
    private static Dictionary<string, MethodInfo> KeyedWrites() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true, Namespace: "Hatch.Api.Modules.Hatch" } && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && HttpMethodOf(m) is not null && HttpMethodOf(m) is not ("GET" or "HEAD" or "OPTIONS"))
                .Where(m => (m.GetCustomAttribute<RequireRoleAttribute>() ?? t.GetCustomAttribute<RequireRoleAttribute>()) is { AcceptKey: true })
                .Where(m => TemplateOf(t, m).Contains("{key}", StringComparison.Ordinal))
                .Select(m => ($"{t.Name}.{m.Name}", m)))
            .ToDictionary(a => a.Item1, a => a.m);

    private static string? HttpMethodOf(MethodInfo action) =>
        action.GetCustomAttributes<HttpMethodAttribute>().SelectMany(a => a.HttpMethods).FirstOrDefault();

    private static string TemplateOf(Type controller, MethodInfo action)
    {
        var prefix = controller.GetCustomAttribute<RouteAttribute>()?.Template ?? "";
        var own = action.GetCustomAttributes<HttpMethodAttribute>().Select(a => a.Template).FirstOrDefault(t => t is not null) ?? "";
        return $"{prefix}/{own}";
    }

    [Fact]
    public void EveryRouteThatWritesToATodoIsListed_AndEveryListedRouteStillExists()
    {
        var found = KeyedWrites().Keys.ToHashSet();
        var listed = RefusedRoutes.Keys.Concat(RefusedGenerically).Concat(AllowedRoutes).Concat(NamesNoTodo).ToList();

        Assert.True(listed.Count == listed.Distinct().Count(), "a route is listed twice: " + string.Join(", ", listed.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));

        var unlisted = found.Except(listed).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(unlisted.Count == 0, string.Join(", ", unlisted)
            + " write, name a todo by {key} and let a key in, and TodoKeyRefusalTests lists them nowhere. Say what a key that holds the todo gets, beside each name.");

        var stale = listed.Except(found).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(stale.Count == 0, string.Join(", ", stale)
            + " are listed in TodoKeyRefusalTests and are no route that writes, names a todo by {key} and lets a key in. Take them off the list.");
    }

    [Fact]
    public void EachRoutesActionNamesTheActTheTestSays()
    {
        foreach (var (name, method) in KeyedWrites())
        {
            var named = method.GetCustomAttribute<TodoActAttribute>()?.Act;
            var marked = method.GetCustomAttribute<KeyMayWriteTodoAttribute>() is not null;

            Assert.True(marked == AllowedRoutes.Contains(name), $"{name} {(marked ? "carries" : "lacks")} [KeyMayWriteTodo], and the test says it {(marked ? "must not" : "must")}");

            if (RefusedRoutes.TryGetValue(name, out var act))
                Assert.True(named == act, $"{name} names the act \"{named}\" and the test says \"{act}\"");
            else if (RefusedGenerically.Contains(name))
                Assert.True(named is null, $"{name} names the act \"{named}\", and the test lists it as refused in the generic sentence");
        }
    }

    [Fact]
    public void NoOtherActionMayWriteToATodoAKeyHolds()
    {
        var marked = typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<KeyMayWriteTodoAttribute>() is not null)
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Equal(AllowedRoutes.Order(), marked.Order());
    }

    [Fact]
    public async Task AKeyThatHoldsTheTodo_IsRefusedOnEveryListedRoute_InTheRoutesSentence_AndNothingIsWritten()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);
        var before = await SnapshotAsync(w);
        var actions = KeyedWrites();

        foreach (var name in RefusedRoutes.Keys.Concat(RefusedGenerically))
        {
            var (result, reached) = await RunAsync(asKey, actions[name], "TODO-1");

            Assert.False(reached, $"{name} reached its action");
            var refused = Assert.IsType<ObjectResult>(result);
            Assert.True(refused.StatusCode == 403, $"{name} answered {refused.StatusCode}");
            Assert.Equal(TodoKeyRefusals.For(RefusedRoutes.GetValueOrDefault(name, TodoKeyRefusals.Generic)), refused.Value);
            Assert.EndsWith("comment on it, or post a draft and it goes back to them", (string)refused.Value!);
        }

        Assert.Equal(before, await SnapshotAsync(w));
    }

    [Fact]
    public async Task AKey_MayCommentOnATodoItHolds_ThroughTheRoute()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);
        var actions = KeyedWrites();

        foreach (var name in AllowedRoutes)
        {
            var (result, reached) = await RunAsync(asKey, actions[name], "TODO-1");
            Assert.True(reached, name);
            Assert.Null(result);
        }
    }

    [Fact]
    public async Task ATodoTheKeyDoesNotHold_AListAndABoardIssue_AreLeftToTheirOwnAnswer()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);
        var actions = KeyedWrites();

        // Another's todo, one nobody holds, a todo that is not there, a list's key, a board issue and a key that parses as nothing.
        foreach (var named in new[] { "TODO-2", "TODO-3", "TODO-99", "TODO", "AER-1", "nonsense" })
            foreach (var name in RefusedRoutes.Keys)
            {
                var (result, reached) = await RunAsync(asKey, actions[name], named);
                Assert.True(reached && result is null, $"{name} was answered for {named}, which the key does not hold");
            }
    }

    [Fact]
    public async Task AReadAndAPerson_AreNeverRefused()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);
        var asMary = await w.OpenAsync(w.Mary);
        var actions = KeyedWrites();

        // A read is not a write, whoever sends it.
        var (read, reachedRead) = await RunAsync(asKey, actions["TodosController.PutTodoState"], "TODO-1", method: "GET");
        Assert.True(reachedRead && read is null);

        // A person is not a key: the todo is theirs.
        foreach (var name in RefusedRoutes.Keys)
        {
            var (result, reached) = await RunAsync(asMary, actions[name], "TODO-1");
            Assert.True(reached && result is null, $"{name} was refused to a person");
        }
    }

    /// <summary>A key that has lost its todo - handed on, or let out of the list - is answered as for any other todo it does not hold.</summary>
    [Fact]
    public async Task ATodoTheKeyNoLongerHolds_IsNotRefusedInASentence()
    {
        var (w, key) = await WorldAsync();
        await w.EditRowAsync("TODO-1", i => { i.AssigneeApiKeyId = null; i.AssigneePersonId = w.Mary.Id; });
        var asKey = await w.OpenHeldKeyAsync(key);

        var (result, reached) = await RunAsync(asKey, KeyedWrites()["TodosController.PutTodoState"], "TODO-1");
        Assert.True(reached && result is null);
    }

    /// <summary>The bulk route names its keys in a body, and a held todo is hidden from it: nothing is written.</summary>
    [Fact]
    public async Task TheBulkRoute_CannotReachATodoAKeyHolds()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);

        // Not a route marked TakesHeldTodos, so the scope is not filled.
        asKey.Scope.HeldTodos = new HashSet<long>();
        asKey.Scope.HeldLists = new HashSet<int>();
        var before = await SnapshotAsync(w);

        var answer = await asKey.Issues.BulkEdit(new IssueBulkEditRequest(["TODO-1"], DueAt: Now.AddDays(9).ToString("O")), default);

        Assert.True(answer.Result is not null || answer.Value is { Changed.Count: 0 }, "the bulk edit answered as if it had edited the todo");
        Assert.Equal(before, await SnapshotAsync(w));
    }

    // ----- the queue -----

    [Fact]
    public void EveryKindOfChange_IsListed_AndEveryListedKindStillExists()
    {
        var found = KindsOf().Keys.ToHashSet();
        var listed = RefusedKinds.Keys.Concat(AllowedKinds).ToList();

        foreach (var name in found.Except(listed).OrderBy(n => n, StringComparer.Ordinal))
            Assert.Fail($"the kind of change \"{name}\" is not listed in TodoKeyRefusalTests. Say what a key that sends it gets.");

        foreach (var name in listed.Except(found).OrderBy(n => n, StringComparer.Ordinal))
            Assert.Fail($"\"{name}\" is listed in TodoKeyRefusalTests and is no kind of change. Take it off the list.");
    }

    [Fact]
    public void AKindAcceptsAKey_ExactlyWhereTheTestSaysItDoes()
    {
        foreach (var (name, kind) in KindsOf())
            Assert.True(kind.AcceptsKey == AllowedKinds.Contains(name), $"the kind \"{name}\" accepts a key: {kind.AcceptsKey}");
    }

    [Fact]
    public async Task EachKindAKeyMayNotSend_IsAnsweredRefusedInItsSentence_AndTheCommentAfterItIsWritten()
    {
        var (w, key) = await WorldAsync();
        var asKey = await w.OpenHeldKeyAsync(key);
        var before = await SnapshotAsync(w);

        foreach (var (kind, sentence) in RefusedKinds)
        {
            // Named about a todo the key holds, one it does not, and one that is not there: the sentence is the same, so nothing leaks.
            foreach (var todo in new[] { "TODO-1", "TODO-2", "TODO-99" })
            {
                var results = await TodoChangesControllerTests.Send(
                    asKey.Changes,
                    kind == "make"
                        ? new { id = Guid.NewGuid(), kind, list = "TODO", fields = new { title = "x", splitFromKey = todo } }
                        : new { id = Guid.NewGuid(), kind, todo, list = "TODO" },
                    new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = $"after {kind}" });

                Assert.True(results[0].Outcome == "refused", $"{kind} for {todo}: {results[0].Outcome}");

                // A split is the one make that names a todo, and it says so in the split's sentence.
                var expected = kind == "make" ? ListsController.NotAPersonSplit : sentence;
                Assert.Equal(expected, results[0].Reason);
                Assert.Equal("written", results[1].Outcome);
            }
        }

        // A make that splits nothing keeps the old sentence.
        var plain = await TodoChangesControllerTests.Send(asKey.Changes, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "x" } });
        Assert.Equal(TodoChangeQueue.KeyMayOnlyComment, plain[0].Reason);

        // Nothing but the comments was written.
        var after = await SnapshotAsync(w);
        Assert.Equal(before.Todos, after.Todos);
        Assert.Equal(RefusedKinds.Count * 3, (await w.CommentsAsync("TODO-1")).Count);
    }

    // ----- the helpers -----

    private static Dictionary<string, ITodoChangeKind> KindsOf() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(ITodoChangeKind).IsAssignableFrom(t))
            .Select(t => (ITodoChangeKind)Activator.CreateInstance(t)!)
            .ToDictionary(k => k.Kind);

    /// <summary>A list the key reaches, with the todo it holds (TODO-1), another's (TODO-2) and one nobody has (TODO-3).</summary>
    private static async Task<(TodoWorld World, EfApiKey Key)> WorldAsync()
    {
        var w = await TodoWorld.NewAsync();
        var key = new EfApiKey { Id = Guid.NewGuid(), Name = "mary-agent", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = w.Mary.Id };
        w.Keys.Keys.Add(key);
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(key.Id), default);

        var project = await w.ProjectAsync("TODO");
        await using var db = new HatchContext(w.Options);
        for (var number = 1; number <= 3; number++)
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = number, Type = EfHatchIssue.Todo, Title = $"TODO todo {number}", StatusId = w.Inbox.Id, Rank = 1000 * number,
                AssigneeApiKeyId = number == 1 ? key.Id : null, AssigneePersonId = number == 2 ? w.Mary.Id : null,
                CreatedBy = "test", CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1),
            });
        await db.SaveChangesAsync();
        return (w, key);
    }

    /// <summary>Runs the filter for <paramref name="action"/> as <paramref name="session"/> sends it, and says what it answered and whether it let the request on.</summary>
    private static async Task<(IActionResult? Result, bool Reached)> RunAsync(TodoSession session, MethodInfo action, string key, string? method = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(session.Db).AddSingleton<IActorDirectory>(session.Actors);

        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        http.Request.Method = method ?? HttpMethodOf(action)!;

        var routes = new RouteData();
        routes.Values["key"] = key;

        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = action.DeclaringType!.GetTypeInfo(),
            MethodInfo = action,
            EndpointMetadata = action.DeclaringType.GetCustomAttributes(true).Concat(action.GetCustomAttributes(true)).ToList(),
        };

        var context = new ResourceExecutingContext(new ActionContext(http, routes, descriptor), [], []);
        var reached = false;
        await new TodoKeyRefusalFilter().OnResourceExecutionAsync(context, () =>
        {
            reached = true;
            return Task.FromResult<ResourceExecutedContext>(null!);
        });

        return (context.Result, reached);
    }

    /// <summary>What a refused request must leave alone: every todo's fields and updated time, and every event and comment.</summary>
    private static async Task<Snapshot> SnapshotAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        var todos = (await db.Issues.IgnoreQueryFilters().AsNoTracking().OrderBy(i => i.Id).ToListAsync())
            .Select(i => $"{i.Id}|{i.Title}|{i.StatusId}|{i.Rank}|{i.AssigneePersonId}|{i.AssigneeApiKeyId}|{i.DueAt}|{i.UpdatedAt:O}|{i.InboxAt}|{i.Description}")
            .ToList();
        var rows = (await db.IssueEvents.IgnoreQueryFilters().AsNoTracking().CountAsync(), await db.Attachments.IgnoreQueryFilters().CountAsync(),
            await db.TodoChanges.CountAsync());
        return new Snapshot(todos, rows);
    }

    private sealed record Snapshot(List<string> Todos, (int Events, int Attachments, int Records) Rows)
    {
        public bool Equals(Snapshot? other) => other is not null && Todos.SequenceEqual(other.Todos) && Rows == other.Rows;
        public override int GetHashCode() => Rows.GetHashCode();
    }
}
