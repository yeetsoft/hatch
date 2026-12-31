using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Whether open human work says it is ready, and what blocks it (HA-4182): on the board, the search, the
/// cards by key, the single issue and the work read's children, for a reader who sees everything and one
/// who does not.
/// </summary>
public class HumanWorkStateTests
{
    private static readonly DateTimeOffset Noon = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    private static HumanWorkStateDto Ready() => new(true, null, [], null, false);

    private static HumanWorkStateDto WaitsOn(params string[] keys) => new(false, null, keys, null, false);

    private static void Same(HumanWorkStateDto? expected, HumanWorkStateDto? actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));

    /// <summary>The controllers one reader reads through.</summary>
    private sealed record Reader(BoardController Board, IssuesController Issues, WorkController Work);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required Reader All { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }
        public required int Deferred { get; init; }

        /// <summary>A reader whose scope holds the first project and not the other.</summary>
        public Reader Scoped() =>
            ReaderOver(ScopeSeed.Request(Options, ScopeSeed.Only(ProjectId)), Actors, Time);

        public async Task<EfHatchIssue> IssueAsync(
            string type, int? statusId = null, long? parentId = null, bool? human = null, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber++,
                Type = type,
                Title = $"a {type}",
                StatusId = statusId ?? Todo,
                Rank = 100,
                ParentId = parentId,
                HumanWork = human,
                CreatedBy = "hatch",
                CreatedAt = Noon.AddDays(-10),
                UpdatedAt = Noon,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public Task<EfHatchIssue> HumanAsync(long? parentId = null) => IssueAsync("task", parentId: parentId, human: true);

        public async Task DependsAsync(EfHatchIssue waiting, EfHatchIssue on)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency
            {
                IssueId = waiting.Id, DependsOnId = on.Id, CreatedBy = "hatch", CreatedAt = Noon,
            });
            await Db.SaveChangesAsync();
        }

        public async Task SetAsync(EfHatchIssue issue, Action<EfHatchIssue> change)
        {
            change(issue);
            await Db.SaveChangesAsync();
        }

        public string KeyOf(EfHatchIssue issue) =>
            IssueKey.Format(issue.ProjectId == ProjectId ? "AER" : "OPS", issue.Number);

        /// <summary>
        /// What the four reads say of one issue: the board, the search, the cards by key and the single
        /// issue. Fails where any two disagree, on the state or on what is beyond the reader's scope.
        /// </summary>
        public async Task<(HumanWorkStateDto? State, IReadOnlyList<string> FromBeyondScope, ParkedDto? Parked)> ReadAsync(
            EfHatchIssue issue, Reader? reader = null, int offsetMinutes = 0)
        {
            reader ??= All;
            var key = KeyOf(issue);

            var board = Value(await reader.Board.GetBoard(default, offsetMinutes: offsetMinutes))
                .Issues.Single(c => c.Key == key);
            var search = Value(await reader.Issues.SearchIssues(
                null, null, null, null, null, null, null, default, offsetMinutes: offsetMinutes)).Single(c => c.Key == key);
            var card = Value(await reader.Board.GetCards(key, default, offsetMinutes)).Single();
            var single = Value(await reader.Issues.GetIssue(key, default, offsetMinutes));

            foreach (var other in new[] { search, card })
            {
                Same(board.HumanWorkState, other.HumanWorkState);
                Assert.Equal(board.FromBeyondScope, other.FromBeyondScope);
                Assert.Equal(board.Parked, other.Parked);
            }

            Same(board.HumanWorkState, single.HumanWorkState);
            Assert.Equal(board.FromBeyondScope, single.FromBeyondScope);
            Assert.Equal(board.Parked, single.Parked);

            return (board.HumanWorkState, board.FromBeyondScope, board.Parked);
        }

        public async Task<IssueCardDto> ChildAsync(EfHatchIssue parent, EfHatchIssue child, Reader? reader = null)
        {
            var work = Value(await (reader ?? All).Work.GetWork(KeyOf(parent)));
            return work.Children.Single(c => c.Key == KeyOf(child));
        }
    }

    private static Reader ReaderOver(HatchContext db, StubActorDirectory actors, FakeTimeProvider time)
    {
        var claims = TestClaims.With();
        var caller = new StubCallerIdentity
        {
            ApiKey = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Noon },
        };
        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new AuthOptions()), new StubHatchRevision());
        var core = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(core, Options.Create(new AuthOptions()), time, NullLogger<AuthService>.Instance);

        return new Reader(
            new BoardController(db, actors, claims, time, TestClaims.DoneHorizon()),
            new IssuesController(db, new RankService(db), actors, claims, caller, time, new ProjectAccess(db, actors)),
            new WorkController(
                db, actors, claims, time, Options.Create(new HatchOptions()), new RankService(db), caller, runners, keys,
                new RunnerSessions(runners)));
    }

    private static async Task<Harness> NewAsync(DateTimeOffset? now = null)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Noon };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Noon };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 5 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 10, IsWip = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 15 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        var later = new EfHatchStatus { Name = "later", SortOrder = 30, IsDeferred = true };
        db.AddRange(project, other, todo, doing, review, done, later);
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        var time = new FakeTimeProvider(now ?? Noon);

        return new Harness
        {
            Options = options,
            Db = db,
            All = ReaderOver(db, actors, time),
            Time = time,
            Actors = actors,
            ProjectId = project.Id,
            OtherProjectId = other.Id,
            Todo = todo.Id,
            Review = review.Id,
            Done = done.Id,
            Deferred = later.Id,
        };
    }

    // ---- Waiting ----

    [Fact]
    public async Task AWaitOnAnOpenTicket_Blocks_UntilTheBlockerIsDone()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);
        var blocker = await h.IssueAsync("task");
        await h.DependsAsync(ticket, blocker);

        Same(WaitsOn(h.KeyOf(blocker)), (await h.ReadAsync(ticket)).State);
        Same(WaitsOn(h.KeyOf(blocker)), (await h.ChildAsync(parent, ticket)).HumanWorkState);

        await h.SetAsync(blocker, b => b.StatusId = h.Done);

        Same(Ready(), (await h.ReadAsync(ticket)).State);
        Same(Ready(), (await h.ChildAsync(parent, ticket)).HumanWorkState);
    }

    [Fact]
    public async Task AnAncestorsDependency_Blocks_AndNamesTheAncestor()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", human: true);
        var story = await h.IssueAsync("story", parentId: epic.Id);
        var ticket = await h.IssueAsync("task", parentId: story.Id);
        var blocker = await h.IssueAsync("bug");
        await h.DependsAsync(epic, blocker);

        var expected = new HumanWorkStateDto(false, null, [h.KeyOf(blocker)], h.KeyOf(epic), false);

        Same(expected, (await h.ReadAsync(ticket)).State);
        Same(expected, (await h.ChildAsync(story, ticket)).HumanWorkState);
    }

    [Fact]
    public async Task ASiblingEdgeTheSharedPullRequestSatisfies_DoesNotBlock()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story");
        await h.SetAsync(story, s => s.OnePullRequest = true);
        var first = await h.IssueAsync("task", h.Review, story.Id);
        var second = await h.HumanAsync(story.Id);
        await h.DependsAsync(second, first);

        Same(Ready(), (await h.ReadAsync(second)).State);
        Same(Ready(), (await h.ChildAsync(story, second)).HumanWorkState);

        await h.SetAsync(story, s => s.OnePullRequest = false);

        Same(WaitsOn(h.KeyOf(first)), (await h.ReadAsync(second)).State);
    }

    // ---- The start date ----

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(-1, true)]
    public async Task AStartDate_BlocksOnlyWhileItIsAhead(int days, bool ready)
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);
        var date = new DateTimeOffset(Noon.Date, TimeSpan.Zero).AddDays(days);
        await h.SetAsync(ticket, t => t.ReadyAt = date);

        var expected = ready ? Ready() : new HumanWorkStateDto(false, "2026-10-19", [], null, false);

        Same(expected, (await h.ReadAsync(ticket)).State);
        Same(expected, (await h.ChildAsync(parent, ticket)).HumanWorkState);
    }

    [Fact]
    public async Task AnAncestorsStartDate_DoesNotBlock()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        await h.SetAsync(parent, p => p.ReadyAt = Noon.AddDays(5));
        var ticket = await h.HumanAsync(parent.Id);

        Same(Ready(), (await h.ReadAsync(ticket)).State);
    }

    [Fact]
    public async Task ADateOnlyStart_IsJudgedOnTheReadersDay()
    {
        // Half an hour before midnight UTC: an hour east it is already the day the ticket starts.
        var h = await NewAsync(new DateTimeOffset(2026, 10, 18, 23, 30, 0, TimeSpan.Zero));
        var ticket = await h.HumanAsync();
        await h.SetAsync(ticket, t => t.ReadyAt = new DateTimeOffset(2026, 10, 19, 0, 0, 0, TimeSpan.Zero));

        Same(new HumanWorkStateDto(false, "2026-10-19", [], null, false), (await h.ReadAsync(ticket)).State);
        Same(Ready(), (await h.ReadAsync(ticket, offsetMinutes: 60)).State);
    }

    // ---- Pauses ----

    [Theory]
    [InlineData(ParkedPauses.Own)]
    [InlineData(ParkedPauses.Ancestor)]
    [InlineData(ParkedPauses.Project)]
    public async Task APause_Blocks_AndParkedSaysWhose(string pause)
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);

        if (pause == ParkedPauses.Own) await h.SetAsync(ticket, t => t.Priority = PriorityLevels.Paused);
        else if (pause == ParkedPauses.Ancestor) await h.SetAsync(parent, p => p.Priority = PriorityLevels.Paused);
        else
        {
            (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).Priority = ProjectPriorities.Paused;
            await h.Db.SaveChangesAsync();
        }

        var blocked = new HumanWorkStateDto(false, null, [], null, false);

        var read = await h.ReadAsync(ticket);
        Same(blocked, read.State);
        Assert.Equal(pause, read.Parked!.Pause);

        var child = await h.ChildAsync(parent, ticket);
        Same(blocked, child.HumanWorkState);
        Assert.Equal(pause, child.Parked!.Pause);
    }

    [Fact]
    public async Task AllThreeReasons_ShowAtOnce()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);
        var blocker = await h.IssueAsync("bug");
        await h.DependsAsync(ticket, blocker);
        await h.SetAsync(ticket, t =>
        {
            t.Priority = PriorityLevels.Paused;
            t.ReadyAt = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero);
        });

        var expected = new HumanWorkStateDto(false, "2026-10-20", [h.KeyOf(blocker)], null, false);

        var read = await h.ReadAsync(ticket);
        Same(expected, read.State);
        Assert.Equal(ParkedPauses.Own, read.Parked!.Pause);

        var child = await h.ChildAsync(parent, ticket);
        Same(expected, child.HumanWorkState);
        Assert.Equal(ParkedPauses.Own, child.Parked!.Pause);
    }

    // ---- What has no state ----

    [Theory]
    [InlineData("agent")]
    [InlineData("local")]
    [InlineData("done")]
    [InlineData("deferred")]
    public async Task WhatIsNotOpenHumanWork_ReadsNull(string kind)
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);
        var blocker = await h.IssueAsync("bug");
        await h.DependsAsync(ticket, blocker);
        await h.SetAsync(ticket, t =>
        {
            if (kind == "agent") t.HumanWork = false;
            if (kind == "local") t.HumanWorkLocal = true;
            if (kind == "done") t.StatusId = h.Done;
            if (kind == "deferred") t.StatusId = h.Deferred;
        });

        var key = h.KeyOf(ticket);
        Assert.Null(Value(await h.All.Issues.GetIssue(key, default)).HumanWorkState);
        Assert.Null(Value(await h.All.Board.GetCards(key, default)).Single().HumanWorkState);
        Assert.Null(Value(await h.All.Issues.SearchIssues(null, null, null, null, null, null, null, default))
            .Single(c => c.Key == key).HumanWorkState);
        Assert.All(Value(await h.All.Board.GetBoard(default)).Issues, c => Assert.Null(c.HumanWorkState));
        Assert.Null((await h.ChildAsync(parent, ticket)).HumanWorkState);
    }

    // ---- What a scoped reader is told ----

    [Fact]
    public async Task ABlockerBeyondScope_GivesNoKey_AndStillBlocks()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("story");
        var ticket = await h.HumanAsync(parent.Id);
        var seen = await h.IssueAsync("bug");
        var hidden = await h.IssueAsync("bug", projectId: h.OtherProjectId);
        await h.DependsAsync(ticket, hidden);
        var scoped = h.Scoped();

        var expected = new HumanWorkStateDto(false, null, [], null, true);
        var read = await h.ReadAsync(ticket, scoped);
        Same(expected, read.State);
        Assert.Empty(read.FromBeyondScope);
        Same(expected, (await h.ChildAsync(parent, ticket, scoped)).HumanWorkState);

        await h.DependsAsync(ticket, seen);

        Same(new HumanWorkStateDto(false, null, [h.KeyOf(seen)], null, true), (await h.ReadAsync(ticket, h.Scoped())).State);
        Same(WaitsOn(h.KeyOf(seen), h.KeyOf(hidden)), (await h.ReadAsync(ticket)).State);
    }

    [Fact]
    public async Task AHolderBeyondScope_GivesNoFrom_AndSaysSo()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", projectId: h.OtherProjectId);
        var story = await h.IssueAsync("story", parentId: epic.Id);
        var ticket = await h.HumanAsync(story.Id);
        var blocker = await h.IssueAsync("bug");
        await h.DependsAsync(epic, blocker);
        var scoped = h.Scoped();

        var expected = WaitsOn(h.KeyOf(blocker));

        var read = await h.ReadAsync(ticket, scoped);
        Same(expected, read.State);
        Assert.Equal([DisclosedValues.HumanWorkWaitsOn], read.FromBeyondScope);

        var child = await h.ChildAsync(story, ticket, scoped);
        Same(expected, child.HumanWorkState);
        Assert.Equal([DisclosedValues.HumanWorkWaitsOn], child.FromBeyondScope);
    }
}
