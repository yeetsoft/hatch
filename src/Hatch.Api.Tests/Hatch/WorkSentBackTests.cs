using System.Text.Json;
using Hatch.Api.Common;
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
/// Work under a ticket a person sent back to be broken down again waits: no
/// session is spawned for it and no hop carries it, and the next work the scan
/// hands out is the parent, with what changed since it was broken down.
/// </summary>
/// <remarks>
/// A parent is sent back through the real issue route - cross into the column
/// that feeds implementation, then move left - so StartedAt is written by the
/// code that writes it, not planted.
/// </remarks>
public class WorkSentBackTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private const string SentBack = "was sent back to be broken down again, so this waits until it is moved back to \"to do\"";

    // ---- The wait ----

    [Fact]
    public async Task AParentSentBack_HoldsEveryOpenChildAndIsWhatNextHandsOut()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "what was asked");
        await h.KeyPatchesAsync(parent, specification: "the breakdown");
        var done = await h.FileAsync("task", "finished", parent);
        var feeder = await h.FileAsync("task", "in the feeder column", parent);
        var open = await h.FileAsync("task", "unclaimed where code is written", parent);
        var backlog = await h.FileAsync("task", "still in the backlog", parent);
        await h.MoveDirectAsync(done, h.Done);
        await h.MoveDirectAsync(feeder, h.Todo);
        await h.MoveDirectAsync(open, h.Doing);

        await h.PersonPatchesAsync(parent, description: "what is asked now");
        await h.PersonMovesAsync(parent, h.Todo);
        await h.PersonMovesAsync(parent, h.Backlog);

        var queue = await h.QueueAsync();
        foreach (var child in new[] { feeder, open, backlog })
        {
            var row = queue.Single(e => e.Issue.Key == child);
            Assert.Equal($"{parent} {SentBack}", row.Blocked);
            Assert.Equal(BlockedKinds.Family, row.BlockedKind);
            Assert.False(row.Hop);
        }

        h.BecomeAKey();
        var next = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.Equal(parent, next.Issue.Key);
        Assert.Equal("what was asked", next.SinceBreakdown?.DescriptionWas);
    }

    [Fact]
    public async Task AGrandchild_IsHeldByAGrandparentSentBack()
    {
        var h = await NewAsync();
        var grandparent = await h.FileAsync("epic", "the epic");
        var parent = await h.FileAsync("story", "the story", grandparent);
        var child = await h.FileAsync("task", "the task", parent);
        await h.MoveDirectAsync(parent, h.Todo);
        await h.MoveDirectAsync(child, h.Todo);
        await h.PersonMovesAsync(grandparent, h.Todo);
        await h.PersonMovesAsync(grandparent, h.Backlog);

        var queue = await h.QueueAsync();

        Assert.Equal($"{grandparent} {SentBack}", queue.Single(e => e.Issue.Key == child).Blocked);
        Assert.Equal($"{grandparent} {SentBack}", queue.Single(e => e.Issue.Key == parent).Blocked);
    }

    [Fact]
    public async Task AKeysCrossing_WithNoStarter_StillHolds()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "the task", parent);
        await h.MoveDirectAsync(child, h.Todo);
        await h.SetStartedAsync(parent, h.Backlog, by: null);

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.Equal($"{parent} {SentBack}", row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Fact]
    public async Task AParentSentBackOnlyToTheBacklog_HoldsItsChildren()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "in the backlog too", parent);
        await h.PersonMovesAsync(parent, h.Todo);
        await h.PersonMovesAsync(parent, h.Backlog);

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.Equal($"{parent} {SentBack}", row.Blocked);
    }

    [Fact]
    public async Task AChildASessionHolds_KeepsItsClaim_AndTheParentIsFoldedByTheRelativesClaim()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "claimed", parent);
        await h.MoveDirectAsync(child, h.Doing);
        await h.PersonMovesAsync(parent, h.Todo);
        await h.PersonMovesAsync(parent, h.Backlog);
        await h.ClaimAsync(child);

        var queue = await h.QueueAsync();
        var held = queue.Single(e => e.Issue.Key == child);
        var folded = queue.Single(e => e.Issue.Key == parent);

        Assert.NotNull(held.Blocked);
        Assert.DoesNotContain("broken down again", held.Blocked);
        Assert.NotNull(folded.Blocked);
        Assert.DoesNotContain("broken down again", folded.Blocked);
    }

    // ---- Dispatched as before ----

    [Fact]
    public async Task AParentNeverStarted_HoldsNothingBack()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "the task", parent);
        await h.MoveDirectAsync(child, h.Todo);

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.DoesNotContain("broken down again", row.Blocked ?? "");
    }

    [Fact]
    public async Task ATicketWithNothingUnderIt_SentBack_IsDispatchedAsBefore()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        await h.PersonMovesAsync(parent, h.Todo);
        await h.PersonMovesAsync(parent, h.Backlog);

        h.BecomeAKey();
        var next = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.Equal(parent, next.Issue.Key);
    }

    [Fact]
    public async Task AnAmbition_SentBack_HoldsNothingUnderIt()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "the ambition");
        var child = await h.FileAsync("epic", "the epic", ambition);
        await h.MoveDirectAsync(child, h.Todo);
        await h.SetStartedAsync(ambition, h.Backlog, by: Guid.NewGuid());

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.DoesNotContain("broken down again", row.Blocked ?? "");
    }

    /// <summary>
    /// An ambition started and standing in the implementation column, with a pass
    /// row, a row that shapes it out of the backlog, and a pass that ended two hours
    /// ago having done nothing. Work-in-progress is ticked, so an epic is read as the
    /// board reads one.
    /// </summary>
    private static async Task<(Harness H, string Ambition)> IdleAmbitionAsync()
    {
        var h = await NewAsync();
        foreach (var status in await h.Db.Statuses.Where(s => s.Id == h.Doing || s.Id == h.Review).ToListAsync())
            status.IsWip = true;
        h.Db.Add(new EfHatchPlaybook
        {
            FromStatusId = h.Doing, ToStatusId = h.Doing, Types = "ambition", Shape = "any", Prompt = "carve", Model = "sonnet", Effort = "high",
            CreatedAt = Now, UpdatedAt = Now,
        });
        h.Db.Add(new EfHatchPlaybook
        {
            FromStatusId = h.Backlog, ToStatusId = h.Todo, Types = "ambition", Shape = "any", Prompt = "shape", Model = "opus", Effort = "high",
            ShapesAmbition = true, CreatedAt = Now, UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var ambition = await h.FileAsync("ambition", "the ambition");
        await h.SetStartedAsync(ambition, h.Doing, by: Guid.NewGuid());
        var ambitionNumber = int.Parse(ambition[(ambition.IndexOf((char)45) + 1)..]);
        var id = (await h.Db.Issues.SingleAsync(i => i.Number == ambitionNumber)).Id;
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = id, SessionId = "pass", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.Doing, PlaybookToStatusId = h.Doing, Outcome = ClaimOutcomes.Worked,
        });
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();
        return (h, ambition);
    }

    [Fact]
    public async Task AnAmbitionSentBackByAnIdlePass_LeavesAnEpicLeftOfTheImplementationColumnWaiting_AndOneRightOfItRunning()
    {
        var (h, ambition) = await IdleAmbitionAsync();
        var waiting = await h.FileAsync("epic", "the epic left of the column", ambition);
        var running = await h.FileAsync("epic", "the epic in the column", ambition);
        await h.MoveDirectAsync(waiting, h.Todo);
        await h.MoveDirectAsync(running, h.Doing);

        // Room for both: a full room is not a hop.
        var ambitionNumber = int.Parse(ambition[(ambition.IndexOf((char)45) + 1)..]);
        (await h.Db.Issues.SingleAsync(i => i.Number == ambitionNumber)).WipLimit = 3;
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();

        Assert.Equal(HopKinds.SendBack, (await h.QueueAsync()).Single(e => e.Issue.Key == ambition).HopKind);
        h.BecomeAKey();
        Value(await h.Work.HopWork(ambition, null, null, null, default));
        h.Db.ChangeTracker.Clear();

        var queue = await h.QueueAsync();
        var left = queue.Single(e => e.Issue.Key == waiting);
        var inside = queue.Single(e => e.Issue.Key == running);

        Assert.Equal("its parent epic is not running, so nothing pulls it in", left.Blocked);
        Assert.False(left.Hop);
        Assert.DoesNotContain("parent epic is not running", inside.Blocked ?? "");
        Assert.DoesNotContain("broken down again", inside.Blocked ?? "");
        var runningNumber = int.Parse(running[(running.IndexOf((char)45) + 1)..]);
        Assert.Equal(h.Doing, (await h.Db.Issues.SingleAsync(i => i.Number == runningNumber)).StatusId);
    }

    [Fact]
    public async Task AnAmbition_WhosePassDidNothing_IsSentBackShapedAgainAndThenWaitsForAPerson()
    {
        var (h, ambition) = await IdleAmbitionAsync();

        // The pass did nothing: the board carries it back to the column that shapes it.
        var hop = (await h.QueueAsync()).Single(e => e.Issue.Key == ambition);
        Assert.True(hop.Hop);
        Assert.Equal(HopKinds.SendBack, hop.HopKind);
        Assert.Equal(h.Backlog, hop.ToStatus!.Id);

        h.BecomeAKey();
        Assert.Equal(h.Backlog, Value(await h.Work.HopWork(ambition, null, null, null, default)).StatusId);
        h.Db.ChangeTracker.Clear();

        // The shaping session does its move, into the shaping row's own column.
        await h.PersonMovesAsync(ambition, h.Todo);

        // Shaped again, it waits for a person to start it: nothing hops it, nothing runs it.
        var waiting = (await h.QueueAsync()).Single(e => e.Issue.Key == ambition);
        Assert.False(waiting.Hop);
        Assert.Equal("waits for a person to start it - move it into \"in progress\"", waiting.Blocked);
        Assert.Equal(BlockedKinds.Person, waiting.BlockedKind);
    }

    [Theory]
    [InlineData("todo")]
    [InlineData("doing")]
    [InlineData("review")]
    public async Task AParentInTheFeederColumnOrRightOfIt_HoldsNothingBack(string column)
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "the task", parent);
        await h.MoveDirectAsync(child, h.Todo);
        await h.SetStartedAsync(parent, column switch { "todo" => h.Todo, "doing" => h.Doing, _ => h.Review }, by: Guid.NewGuid());

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.DoesNotContain("broken down again", row.Blocked ?? "");
    }

    [Fact]
    public async Task AChildInTheMergeColumn_IsNotHeld()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story");
        var child = await h.FileAsync("task", "up for merge", parent);
        await h.MoveDirectAsync(child, h.Review);
        await h.PersonMovesAsync(parent, h.Todo);
        await h.PersonMovesAsync(parent, h.Backlog);

        var row = (await h.QueueAsync()).Single(e => e.Issue.Key == child);

        Assert.DoesNotContain("broken down again", row.Blocked ?? "");
    }

    // ---- The column ----

    [Fact]
    public void LeftOfSendBack_IsTrueOnlyStrictlyLeftOfTheFeederColumn()
    {
        var statuses = Board();
        var byName = statuses.ToDictionary(s => s.Name, s => s.Id);

        Assert.True(Columns.LeftOfSendBack(statuses, byName["backlog"]));
        Assert.False(Columns.LeftOfSendBack(statuses, byName["to do"]));
        Assert.False(Columns.LeftOfSendBack(statuses, byName["in progress"]));
        Assert.False(Columns.LeftOfSendBack(statuses, byName["review"]));
        Assert.False(Columns.LeftOfSendBack(statuses, byName["done"]));
        Assert.False(Columns.LeftOfSendBack(statuses, byName["shelved"]));
        Assert.False(Columns.LeftOfSendBack(statuses, 9999));
    }

    [Fact]
    public void LeftOfSendBack_IsFalseOnABoardWithNoFeeder()
    {
        var statuses = new List<EfHatchStatus>
        {
            new() { Id = 1, Name = "backlog", SortOrder = 10 },
            new() { Id = 2, Name = "done", SortOrder = 20, IsTerminal = true },
        };

        Assert.Null(Columns.SendBack(statuses));
        Assert.False(Columns.LeftOfSendBack(statuses, 1));
    }

    private static List<EfHatchStatus> Board() =>
    [
        new() { Id = 1, Name = "backlog", SortOrder = 5 },
        new() { Id = 2, Name = "to do", SortOrder = 10 },
        new() { Id = 3, Name = "in progress", SortOrder = 20, IsImplementation = true },
        new() { Id = 4, Name = "review", SortOrder = 30, MergesPullRequest = true },
        new() { Id = 5, Name = "done", SortOrder = 40, IsTerminal = true },
        new() { Id = 6, Name = "shelved", SortOrder = 50, IsDeferred = true },
    ];

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required WorkControllerTests.StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required WorkController Work { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int Backlog { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

        private const string RunnerName = "a-runner";

        public void BecomeAKey()
        {
            Caller.Person = null;
            Caller.Key = new EfApiKey { Name = RunnerName, Prefix = "hatch_ak_", Hash = [], CreatedAt = Now };
        }

        public void BecomeAPerson()
        {
            Caller.Key = null;
            Caller.Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };
        }

        public async Task<string> FileAsync(string type, string description, string? parentKey = null)
        {
            BecomeAPerson();
            var created = Created(await Issues.CreateIssue(
                new IssueCreateRequest(ProjectId, type, "a thing", description, parentKey, null, null), default));
            Db.ChangeTracker.Clear();
            return created.Key;
        }

        public Task KeyPatchesAsync(string key, string specification)
        {
            BecomeAKey();
            return PatchAsync(key, new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, Specification: specification));
        }

        public Task PersonPatchesAsync(string key, string description)
        {
            BecomeAPerson();
            return PatchAsync(key, new IssuePatchRequest(null, description, null, null, null, null, null, null, null, null));
        }

        /// <summary>A person drags the issue to a column, by the real route: a crossing into the feeder column starts it.</summary>
        public Task PersonMovesAsync(string key, int statusId)
        {
            BecomeAPerson();
            return PatchAsync(key, new IssuePatchRequest(null, null, null, statusId, null, null, null, null, null, null));
        }

        private async Task PatchAsync(string key, IssuePatchRequest request)
        {
            Value(await Issues.PatchIssue(key, request, default));
            Db.ChangeTracker.Clear();
        }

        /// <summary>Puts a child in a column with no route in between, so it starts nothing.</summary>
        public async Task MoveDirectAsync(string key, int statusId)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.StatusId = statusId;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Marks an issue started and stands it in a column, as a crossing leaves it.</summary>
        public async Task SetStartedAsync(string key, int statusId, Guid? by)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.StatusId = statusId;
            issue.StartedAt = Now.AddHours(-1);
            issue.StartedBy = by;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task ClaimAsync(string key)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = RunnerName;
            issue.ClaimRunner = "a-machine";
            issue.ClaimedAt = Time.GetUtcNow().AddMinutes(-1);
            issue.ClaimHeartbeatAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task<IReadOnlyList<QueueEntryDto>> QueueAsync()
        {
            BecomeAKey();
            Db.ChangeTracker.Clear();
            return Value(await Work.GetQueue(0, null, default));
        }

        private static int NumberOf(string key) => int.Parse(key[(key.IndexOf('-') + 1)..]);
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var backlog = new EfHatchStatus { Name = "backlog", SortOrder = 5 };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 30, MergesPullRequest = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, backlog, todo, doing, review, done);
        await db.SaveChangesAsync();

        foreach (var (from, to) in new[] { (backlog, todo), (todo, doing) })
            db.Add(new EfHatchPlaybook
            {
                FromStatusId = from.Id,
                ToStatusId = to.Id,
                Types = "",
                Shape = "any",
                Prompt = "do the thing",
                Model = "sonnet",
                Effort = "high",
                CreatedAt = Now,
                UpdatedAt = Now,
            });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new WorkControllerTests.StubCallerIdentity();
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);

        return new Harness
        {
            Db = db,
            Caller = caller,
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Work = new WorkController(
                db, actors, TestClaims.With(), time, Options.Create(new HatchOptions()), ranks, caller, runners, keys,
                new RunnerSessions(runners),
                new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(Options.Create(new HatchOptions())), db)),
            Time = time,
            ProjectId = project.Id,
            Backlog = backlog.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Review = review.Id,
            Done = done.Id,
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(Microsoft.AspNetCore.Mvc.IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
