using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The dispatcher, the loop and every count that reads past a caller's scope
/// pass over the issues of a list: a todo in the leftmost column is never
/// offered, counted or asked about, and a board beside it reads as it did.
/// </summary>
/// <remarks>
/// Every case runs as a caller whose scope names the list, the one caller a
/// filtered read would show it to. The rows are written straight to the
/// database, a list issue always beside a board issue that is still found.
/// </remarks>
public class ListDispatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    // ---- The dispatcher ----

    [Theory]
    [InlineData("unassigned")]
    [InlineData("key")]
    [InlineData("person")]
    public async Task AListsIssueInTheLeftmostColumn_IsInNoAnswerOfNextQueueOrTheOneIssueDispatch(string assignment)
    {
        var w = await NewAsync();
        var mine = assignment == "person";
        var ada = w.Actors.AddPerson("Ada");
        w.Actors.Principal = ada;

        // The list's issue ranks first, so only the rule keeps it from being offered.
        var list = await w.FileAsync("story", "the list's", w.Todo, rank: 100, projectId: w.ListId);
        var board = await w.FileAsync("story", "the board's", w.Todo, rank: 2000);
        switch (assignment)
        {
            case "key":
                await w.AssignAsync(list, apiKeyId: w.Actors.AddKey("claude").Id);
                break;
            case "person":
                await w.AssignAsync(list, personId: ada.Id);
                await w.AssignAsync(board, personId: ada.Id);
                break;
        }

        var next = Value(await w.Work.GetNextWork(0, null, null, null, null, null, mine, default));
        var queue = Value(await w.Work.GetQueue(0, null, null, null, null, mine, default));
        var one = await w.Work.GetWork(w.KeyOf(list), null, null, null, null, default);

        Assert.Equal(w.KeyOf(board), next.Issue.Key);
        Assert.DoesNotContain(queue, e => e.Issue.Key == w.KeyOf(list));
        Assert.Contains(queue, e => e.Issue.Key == w.KeyOf(board));
        Assert.Null(one.Value);
        Assert.IsAssignableFrom<NotFoundResult>(one.Result);
    }

    /// <summary>
    /// A key that was let into a list and holds a todo in it. The request is handed the held set the way the filter does on the routes
    /// that read a todo, and no list: the todo is readable through the filters, and still in no answer of the dispatcher.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATodoAKeyHolds_IsInNoAnswerOfNextQueueTheOneIssueDispatchTheHopThePreemptionOrTheTrain(bool mine)
    {
        var w = await NewAsync();
        var ada = w.Actors.AddPerson("Ada");
        w.Actors.Principal = ada;
        var key = w.Actors.AddKey("claude");

        // Ranks first, in the leftmost column, held by the key: only the rule keeps the loop from taking it.
        var held = await w.FileAsync(EfHatchIssue.Todo, "the key's todo", w.Todo, rank: 100, projectId: w.ListId);
        await w.AssignAsync(held, apiKeyId: key.Id);
        await w.ExpressAsync(held);
        var board = await w.FileAsync("story", "the board's", w.Todo, rank: 2000);
        // A pass that is not --mine skips what a person holds, so the board's issue is Ada's only for the one that is.
        if (mine) await w.AssignAsync(board, personId: ada.Id);
        w.Scope.AllowedLists = new HashSet<int>();
        w.Scope.HeldTodos = new HashSet<long> { held.Id };
        w.Scope.HeldLists = new HashSet<int> { w.ListId };

        // The filters do show it, so the cases below are not passing on a todo nobody put there.
        Assert.Equal(held.Id, (await w.Db.Issues.SingleAsync(i => i.Id == held.Id)).Id);

        var next = Value(await w.Work.GetNextWork(0, null, null, null, null, null, mine, default));
        var queue = Value(await w.Work.GetQueue(0, null, null, null, null, mine, default));
        var one = await w.Work.GetWork(w.KeyOf(held), null, null, null, null, default);
        var hop = await w.Work.HopWork(w.KeyOf(held), null, null, null, default);

        Assert.Equal(w.KeyOf(board), next.Issue.Key);
        Assert.DoesNotContain(queue, e => e.Issue.Key == w.KeyOf(held));
        Assert.Null(one.Value);
        Assert.IsAssignableFrom<NotFoundResult>(one.Result);
        Assert.Null(hop.Value);
        Assert.IsAssignableFrom<NotFoundResult>(hop.Result);
        Assert.Equal(w.Todo, (await w.Setup.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == held.Id)).StatusId);

        // Preemption: a todo marked an emergency is no reason to stop a board's held issue.
        await w.EmergencyAsync(held);
        var heldBoard = await w.FileAsync("story", "held", w.InProgress);
        Assert.Null(await TestClaims.Preemption(w.Db, w.Time, actors: w.Actors).ForAsync(heldBoard, default));

        // The merge train: a todo in the merges column is no head of it, and its pull request is not polled.
        held.StatusId = w.Merges;
        held.PullRequestUrl = "https://example.com/o/r/pull/7";
        await w.Setup.SaveChangesAsync();
        var heads = await new Dispatch(w.Db, w.Actors, TestClaims.With(), w.Time).TrainHeadsAsync(Now, default);
        var review = await w.Work.GetReview(["https://example.com/o/r"], null, default);

        Assert.DoesNotContain(heads, h => h.IssueId == held.Id);
        Assert.DoesNotContain(Value(review), r => r.Key == w.KeyOf(held));
    }

    [Fact]
    public async Task AListsIssue_IsNeverHopped()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's", w.Todo, rank: 100, projectId: w.ListId);
        await w.ExpressAsync(list);
        await w.FileAsync("story", "the board's", w.Todo, rank: 2000);

        var hop = await w.Work.HopWork(w.KeyOf(list), null, null, null, default);

        Assert.Null(hop.Value);
        Assert.IsAssignableFrom<NotFoundResult>(hop.Result);
        Assert.Equal(w.Todo, (await w.Setup.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == list.Id)).StatusId);
    }

    [Fact]
    public async Task AListsIssue_UnderAnAncestorKeyOfAList_IsNotThere()
    {
        var w = await NewAsync();
        var epic = await w.FileAsync("epic", "the list's epic", w.Todo, projectId: w.ListId);
        await w.FileAsync("story", "under it", w.Todo, parentId: epic.Id, projectId: w.ListId);
        await w.FileAsync("story", "the board's", w.Todo);

        var queue = await w.Work.GetQueue(0, w.KeyOf(epic), null, null, null, false, default);

        Assert.True(queue.Value is null or { Count: 0 });
    }

    [Fact]
    public async Task AListsEmergency_DoesNotPreemptABoardsHeldIssue()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's alarm", w.Todo, projectId: w.ListId);
        await w.EmergencyAsync(list);
        var held = await w.FileAsync("story", "held", w.InProgress);

        var told = await TestClaims.Preemption(w.Db, w.Time, actors: w.Actors).ForAsync(held, default);

        Assert.Null(told);
    }

    [Fact]
    public async Task AListsIssueInTheMergesColumn_IsNoHeadOfTheTrain_AndItsPullRequestIsNotPolled()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's", w.Merges, projectId: w.ListId);
        list.PullRequestUrl = "https://example.com/o/r/pull/7";
        var board = await w.FileAsync("story", "the board's", w.Merges);
        board.PullRequestUrl = "https://example.com/o/r/pull/8";
        await w.Setup.SaveChangesAsync();

        var heads = await new Dispatch(w.Db, w.Actors, TestClaims.With(), w.Time).TrainHeadsAsync(Now, default);
        var review = await w.Work.GetReview(["https://example.com/o/r"], null, default);

        Assert.DoesNotContain(heads, h => h.IssueId == list.Id);
        Assert.DoesNotContain(Value(review), r => r.Key == w.KeyOf(list));
    }

    [Fact]
    public async Task AListsIssue_AsABlocker_BlocksNothing()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's", w.InProgress, projectId: w.ListId);
        var board = await w.FileAsync("story", "the board's", w.Todo);
        w.Setup.Dependencies.Add(new EfHatchIssueDependency
        {
            IssueId = board.Id, DependsOnId = list.Id, CreatedBy = "hatch-agent", CreatedAt = Now,
        });
        await w.Setup.SaveChangesAsync();

        var queue = Value(await w.Work.GetQueue(0, null, null, null, null, false, default));

        Assert.Null(queue.Single(e => e.Issue.Key == w.KeyOf(board)).Blocked);
    }

    [Fact]
    public async Task ABoardsIssue_StillWaitsOnABoardsBlocker()
    {
        var w = await NewAsync();
        var blocker = await w.FileAsync("story", "the board's blocker", w.InProgress);
        var board = await w.FileAsync("story", "the board's", w.Todo);
        w.Setup.Dependencies.Add(new EfHatchIssueDependency
        {
            IssueId = board.Id, DependsOnId = blocker.Id, CreatedBy = "hatch-agent", CreatedAt = Now,
        });
        await w.Setup.SaveChangesAsync();

        var queue = Value(await w.Work.GetQueue(0, null, null, null, null, false, default));

        Assert.NotNull(queue.Single(e => e.Issue.Key == w.KeyOf(board)).Blocked);
    }

    // ---- The trees ----

    [Fact]
    public async Task TheDispatchTree_HoldsNoListIssue_AndTheReadersTreeHoldsIt()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's", w.Todo, projectId: w.ListId);
        var board = await w.FileAsync("story", "the board's", w.Todo);

        var whole = await PriorityTree.ForAsync(w.Db, w.Actors, default, ignoreFilters: true);
        var reader = await PriorityTree.ForReaderAsync(w.Db, w.Actors, default);

        Assert.True(whole.TryGet(board.Id, out _));
        Assert.False(whole.TryGet(list.Id, out _));
        Assert.True(reader.TryGet(board.Id, out _));
        Assert.True(reader.TryGet(list.Id, out _));
    }

    // ---- The counts ----

    [Fact]
    public async Task AListsEpic_HasNoWipLimit()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("epic", "the list's epic", w.Todo, projectId: w.ListId);
        var board = await w.FileAsync("epic", "the board's epic", w.Todo);
        list.WipLimit = 2;
        board.WipLimit = 3;
        await w.Setup.SaveChangesAsync();

        var epics = await Wip.EpicsAsync(w.Db, [list.Id, board.Id], default);

        Assert.Equal([board.Id], epics.Keys);
    }

    [Fact]
    public async Task AListsStays_GiveNoColumnANormal()
    {
        var w = await NewAsync();
        await w.StaysAsync(ColumnNormals.MinimumStays, 600, w.ListId);

        var tree = await PriorityTree.ForAsync(w.Db, new StubActorDirectory(), default, ignoreFilters: true);
        var normals = await new ColumnNormals().ForAsync(w.Db, w.Statuses, Now, tree, default);

        Assert.All(normals, n => Assert.Null(n.Seconds));
    }

    [Fact]
    public async Task ABoardsStays_StillGiveAColumnANormal()
    {
        var w = await NewAsync();
        await w.StaysAsync(ColumnNormals.MinimumStays, 600, w.ProjectId);

        var tree = await PriorityTree.ForAsync(w.Db, new StubActorDirectory(), default, ignoreFilters: true);
        var normals = await new ColumnNormals().ForAsync(w.Db, w.Statuses, Now, tree, default);

        Assert.Equal(600, normals.Single(n => n.StatusId == w.InProgress).Seconds);
    }

    [Fact]
    public async Task TheBoardHealthTrail_ReadsNoEventOfAListsIssue()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("story", "the list's", w.InProgress, projectId: w.ListId);
        var board = await w.FileAsync("story", "the board's", w.InProgress);
        await w.MovedAsync(list, Now.AddHours(-1));
        await w.MovedAsync(board, Now.AddHours(-1));

        var read = await BoardHealthTrail.ReadAsync(
            w.Db, [EfHatchIssueEvent.StatusChanged], Now.AddDays(-1), null, null, default, everyProject: true);

        Assert.Equal([board.Id], read.Select(e => e.IssueId).Distinct());
    }

    [Fact]
    public async Task AnAmbitionBudget_CountsNoSpendOnAListsIssue()
    {
        var w = await NewAsync();
        var list = await w.FileAsync("ambition", "the list's", w.Todo, projectId: w.ListId);
        var board = await w.FileAsync("ambition", "the board's", w.Todo);
        await w.SpendAsync(list, 5m);
        await w.SpendAsync(board, 7m);

        var spent = await AmbitionBudget.SpentAsync(w.Db, [list.Id, board.Id], default);

        Assert.Equal(0m, spent[list.Id].Spent);
        Assert.Equal(7m, spent[board.Id].Spent);
    }

    [Fact]
    public async Task APressOnAListsQuestion_IsNotOurs_AndOnABoardsIsAnswered()
    {
        var (options, appDb, world) = await PressWorldAsync();
        await using (var setup = new HatchContext(options))
        {
            (await setup.Projects.SingleAsync(p => p.Id == world.ProjectId)).Kind = ProjectKinds.List;
            await setup.SaveChangesAsync();
        }

        // Let through to the list, so the filters alone would show the question.
        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [world.ProjectId]);
        var onList = await PressWorld.Presses(db, appDb).AnswerAsync(world.WorkspaceId, world.Press(), default);

        var (boardOptions, boardAppDb, boardWorld) = await PressWorldAsync();
        await using var boardDb = new HatchContext(boardOptions);
        var onBoard = await PressWorld.Presses(boardDb, boardAppDb).AnswerAsync(boardWorld.WorkspaceId, boardWorld.Press(), default);

        Assert.Equal(PressCase.NotOurs, onList.Case);
        Assert.Equal(PressCase.Answered, onBoard.Case);
        Assert.Empty(await db.Comments.Where(c => c.Kind == EfHatchComment.Answer).ToListAsync());
    }

    private static async Task<(DbContextOptions<HatchContext> Options, AppDbContext AppDb, PressWorld World)> PressWorldAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var appDb = RosterSeed.NewAppDb();
        await using var db = new HatchContext(options);
        return (options, appDb, await PressWorld.SeedAsync(db, appDb));
    }

    // ---- The world ----

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    /// <summary>
    /// A board, a list, and a context that is let through to the list - what a
    /// request whose scope names it holds. <see cref="Setup"/> writes on a
    /// context of its own that no filter reaches.
    /// </summary>
    private sealed class World
    {
        public required HatchContext Db { get; init; }

        /// <summary>The scope <see cref="Db"/> reads, so a case can hand the request a held set as the filter would for a key.</summary>
        public required RequestScope Scope { get; init; }
        public required HatchContext Setup { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required WorkController Work { get; init; }
        public required int ProjectId { get; init; }
        public required int ListId { get; init; }
        public required List<EfHatchStatus> Statuses { get; init; }
        public required int Todo { get; init; }
        public required int InProgress { get; init; }
        public required int Merges { get; init; }

        private int next = 1;

        public string KeyOf(EfHatchIssue issue) =>
            IssueKey.Format(issue.ProjectId == ListId ? "LST" : "AER", issue.Number);

        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int statusId, long rank = 1024, long? parentId = null, int? projectId = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId ?? ProjectId, Number = next++, Type = type, Title = title, Description = "",
                StatusId = statusId, Rank = rank, ParentId = parentId,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Setup.Issues.Add(issue);
            await Setup.SaveChangesAsync();
            return issue;
        }

        public async Task AssignAsync(EfHatchIssue issue, Guid? personId = null, Guid? apiKeyId = null)
        {
            issue.AssigneePersonId = personId;
            issue.AssigneeApiKeyId = apiKeyId;
            await Setup.SaveChangesAsync();
        }

        public async Task ExpressAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.Express;
            await Setup.SaveChangesAsync();
        }

        public async Task EmergencyAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Emergency;
            await Setup.SaveChangesAsync();
        }

        public async Task MovedAsync(EfHatchIssue issue, DateTimeOffset at)
        {
            Setup.IssueEvents.Add(Moved(issue.Id, at, Todo, InProgress));
            await Setup.SaveChangesAsync();
        }

        public async Task SpendAsync(EfHatchIssue issue, decimal usd)
        {
            Setup.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = Now.AddHours(-1), EndedAt = Now,
                DurationMs = 3_600_000, CostUsd = usd, CreatedAt = Now,
            });
            await Setup.SaveChangesAsync();
        }

        /// <summary><paramref name="count"/> issues of <paramref name="project"/> that each stood <paramref name="seconds"/> in progress and left for the merges column.</summary>
        public async Task StaysAsync(int count, long seconds, int project)
        {
            var left = Now.AddDays(-1);
            for (var i = 0; i < count; i++)
            {
                var issue = await FileAsync("task", "a task", Merges, projectId: project);
                Setup.IssueEvents.Add(Moved(issue.Id, left.AddSeconds(-seconds), Todo, InProgress));
                Setup.IssueEvents.Add(Moved(issue.Id, left, InProgress, Merges));
            }

            await Setup.SaveChangesAsync();
        }

        private static EfHatchIssueEvent Moved(long issueId, DateTimeOffset at, int from, int to) => new()
        {
            IssueId = issueId, Actor = "someone", Kind = EfHatchIssueEvent.StatusChanged, At = at,
            Payload = $"{{\"from\":\"{from}\",\"to\":\"{to}\",\"fromId\":{from},\"toId\":{to}}}",
        };
    }

    private static async Task<World> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var setup = new HatchContext(options);

        var board = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, MergesPullRequest = true, IsProtected = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        setup.AddRange(board, list, inbox, todo, doing, review, merges, done);
        await setup.SaveChangesAsync();

        setup.AddRange(Playbook(todo.Id, doing.Id), Playbook(doing.Id, review.Id));
        await setup.SaveChangesAsync();

        // The caller's scope is everything, and lets it through to the list.
        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new Microsoft.AspNetCore.Http.DefaultHttpContext()))
        {
            Current = VisibleProjects.Everything,
            AllowedLists = new HashSet<int> { list.Id },
        };
        var db = new HatchContext(options, scope);

        var actors = new StubActorDirectory();
        var time = new FakeTimeProvider(Now);
        var caller = new WorkControllerTests.StubCallerIdentity
        {
            Key = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now },
        };
        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);

        return new World
        {
            Db = db,
            Scope = scope,
            Setup = setup,
            Time = time,
            Actors = actors,
            Work = new WorkController(
                db, actors, TestClaims.With(), time, Options.Create(new HatchOptions()),
                new RankService(db), caller, runners, keys, new RunnerSessions(runners),
                new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(Options.Create(new HatchOptions())), db)),
            ProjectId = board.Id,
            ListId = list.Id,
            Statuses = [inbox, todo, doing, review, merges, done],
            Todo = todo.Id,
            InProgress = doing.Id,
            Merges = merges.Id,
        };
    }

    private static EfHatchPlaybook Playbook(int from, int to) => new()
    {
        FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet", Effort = "high",
        DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = Now, UpdatedAt = Now,
    };
}
