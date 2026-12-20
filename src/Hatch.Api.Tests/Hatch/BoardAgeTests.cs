using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the board read says about how long each card has stood in its column:
/// when it entered, and whether it is past the column's normal.
/// </summary>
public class BoardAgeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException("expected a value");

    [Fact]
    public async Task ACardPastNormal_IsAged_AndEntersAtItsNewestMove()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddHours(-3));

        var board = Value(await h.Board().GetBoard(default));

        var seen = board.Issues.Single(i => i.Key == h.KeyOf(card));
        Assert.True(seen.Aged);
        Assert.Equal(Now.AddHours(-3), seen.EnteredColumnAt);
    }

    [Fact]
    public async Task ACardWithNoMoves_EntersAtItsCreation()
    {
        var h = await NewAsync();
        var card = await h.IssueAsync("task", h.ToDo, parentId: null, createdAt: Now.AddDays(-4));

        var board = Value(await h.Board().GetBoard(default));

        Assert.Equal(Now.AddDays(-4), board.Issues.Single(i => i.Key == h.KeyOf(card)).EnteredColumnAt);
    }

    [Fact]
    public async Task ACardAtNormal_IsNotAged()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddHours(-1));

        var board = Value(await h.Board().GetBoard(default));

        Assert.False(board.Issues.Single(i => i.Key == h.KeyOf(card)).Aged);
    }

    [Fact]
    public async Task AStoryWithAnOpenChild_IsNotAged_HoweverOld()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var story = await h.StandingAsync(h.InProgress, Now.AddDays(-9), type: "story");
        await h.IssueAsync("task", h.ToDo, story.Id, Now.AddDays(-9));

        var board = Value(await h.Board().GetBoard(default));

        Assert.False(board.Issues.Single(i => i.Key == h.KeyOf(story)).Aged);
    }

    [Fact]
    public async Task UnderTenStays_GiveANullNormal_AndNothingAged()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 9, 3600);
        await h.StandingAsync(h.InProgress, Now.AddDays(-9));

        var board = Value(await h.Board().GetBoard(default));

        Assert.Null(board.Normals!.Single(n => n.StatusId == h.InProgress).Seconds);
        Assert.DoesNotContain(board.Issues, i => i.Aged);
    }

    [Fact]
    public async Task NormalsHaveOneEntryForEveryActiveColumn()
    {
        var h = await NewAsync();

        var board = Value(await h.Board().GetBoard(default));

        Assert.Equal([h.InProgress, h.InReview], board.Normals!.Select(n => n.StatusId));
    }

    [Fact]
    public async Task AScopedReader_SeesTheSameNormals_AsAnUnscopedOne()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FinishedStaysAsync(h.InProgress, 10, 3600, projectId: other);
        var shared = new ColumnNormals();

        // The scoped reader asks first, so it is the one that fills the cache.
        var scoped = Value(await h.Board(shared, scopedTo: h.ProjectId).GetBoard(default));
        var unscoped = Value(await h.Board(shared).GetBoard(default));

        Assert.Equal(3600, scoped.Normals!.Single(n => n.StatusId == h.InProgress).Seconds);
        Assert.Equal(
            unscoped.Normals!.Select(n => (n.StatusId, n.Seconds)),
            scoped.Normals!.Select(n => (n.StatusId, n.Seconds)));
    }

    [Fact]
    public async Task At_IsTheBoardsInstant()
    {
        var h = await NewAsync();

        var board = Value(await h.Board().GetBoard(default));

        Assert.Equal(Now, board.At);
    }

    [Fact]
    public async Task ACardPausedItself_ShowsNoAge()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-9));
        await h.SetPriorityAsync(card, PriorityLevels.Paused, Now.AddDays(-1));

        var seen = await h.CardAsync(card);

        Assert.False(seen.Aged);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("story")]
    public async Task ACardUnderAPausedParent_ShowsNoAge(string parentType)
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var parent = await h.IssueAsync(parentType, h.ToDo, null, Now.AddDays(-30));
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-9), parentId: parent.Id);
        await h.SetPriorityAsync(parent, PriorityLevels.Paused, Now.AddDays(-1));

        var seen = await h.CardAsync(card);

        Assert.False(seen.Aged);
    }

    [Fact]
    public async Task AnUnpausedCard_LeavesOutEveryPauseInTheColumn()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var entered = Now.AddDays(-5);
        var card = await h.StandingAsync(h.InProgress, entered);
        // Two hours, three days paused, one hour, one day paused, then the rest.
        await h.SetPriorityAsync(card, PriorityLevels.Paused, entered.AddHours(2));
        await h.SetPriorityAsync(card, null, entered.AddHours(2).AddDays(3));
        await h.SetPriorityAsync(card, PriorityLevels.Paused, entered.AddHours(3).AddDays(3));
        await h.SetPriorityAsync(card, null, entered.AddHours(3).AddDays(4));

        var seen = await h.CardAsync(card);

        Assert.True(seen.Aged);
        Assert.Equal((long)TimeSpan.FromDays(4).TotalSeconds, seen.PausedSeconds);
        Assert.Equal(entered, seen.EnteredColumnAt);
    }

    [Fact]
    public async Task ACardPastNormalOnlyOnPlainTime_IsNotAged()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-3).AddMinutes(-30));
        await h.SetPriorityAsync(card, PriorityLevels.Paused, Now.AddDays(-3));
        await h.SetPriorityAsync(card, null, Now);

        var seen = await h.CardAsync(card);

        Assert.False(seen.Aged);
        Assert.Equal((long)TimeSpan.FromDays(3).TotalSeconds, seen.PausedSeconds);
    }

    [Fact]
    public async Task APauseBegunBeforeTheColumn_CountsOnlyFromEntry_AndAnEarlierOneNotAtAll()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-2));
        // Over and done with before the card arrived.
        await h.SetPriorityAsync(card, PriorityLevels.Paused, Now.AddDays(-20));
        await h.SetPriorityAsync(card, null, Now.AddDays(-10));
        // Begun before it arrived, over a day after.
        await h.SetPriorityAsync(card, PriorityLevels.Paused, Now.AddDays(-4));
        await h.SetPriorityAsync(card, null, Now.AddDays(-1));

        var seen = await h.CardAsync(card);

        Assert.True(seen.Aged);
        Assert.Equal((long)TimeSpan.FromDays(1).TotalSeconds, seen.PausedSeconds);
    }

    [Fact]
    public async Task AStoryWithItsOwnLevelUnderAPausedEpic_KeepsAging()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var epic = await h.IssueAsync("epic", h.ToDo, null, Now.AddDays(-30));
        var story = await h.StandingAsync(h.InProgress, Now.AddDays(-9), "story", epic.Id);
        await h.SetPriorityAsync(story, PriorityLevels.Normal, Now.AddDays(-20));
        await h.SetPriorityAsync(epic, PriorityLevels.Paused, Now.AddDays(-5));

        var seen = await h.CardAsync(story);

        Assert.True(seen.Aged);
        Assert.Equal(0, seen.PausedSeconds);
    }

    [Fact]
    public async Task AScopedReader_GetsThePauseOfAParentTheyCannotSee()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var epic = await h.IssueAsync("epic", h.ToDo, null, Now.AddDays(-30), other);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-4), parentId: epic.Id);

        // A level crosses a project line only on its setter's authority.
        epic.PrioritySetBy = h.Actors.AddPerson("Ada").Id;
        await h.SetPriorityAsync(epic, PriorityLevels.Paused, Now.AddDays(-3));
        await h.SetPriorityAsync(epic, PriorityLevels.Normal, Now.AddDays(-1));

        var board = Value(await h.Board(scopedTo: h.ProjectId).GetBoard(default));

        var seen = board.Issues.Single(i => i.Key == h.KeyOf(card));
        Assert.Equal((long)TimeSpan.FromDays(2).TotalSeconds, seen.PausedSeconds);
        Assert.DoesNotContain(board.Issues, i => i.Key == $"OTH-{epic.Number}");
    }

    // ---- A paused project ----

    [Fact]
    public async Task ACardInAPausedProject_ShowsNoAge()
    {
        var h = await NewAsync();
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-9));
        Assert.True((await h.CardAsync(card)).Aged);

        await h.SetProjectLevelAsync(ProjectPriorities.Paused, Now.AddDays(-1));

        Assert.False((await h.CardAsync(card)).Aged);
    }

    [Fact]
    public async Task AnUnpausedProject_BringsACardBackAtTheAgeItHad()
    {
        var h = await NewAsync();
        // The column's normal is read from another project: a pause leaves the project's own stays out of it.
        await h.FinishedStaysAsync(h.InProgress, 10, 3600, projectId: await h.AddProjectAsync("REF"));
        // Three days and half an hour in the column, three of them with the project paused.
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-3).AddMinutes(-30));
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, Now.AddDays(-3));
        Assert.False((await h.CardAsync(card)).Aged);

        await h.SetProjectLevelAsync(ProjectPriorities.Normal, Now);

        var seen = await h.CardAsync(card);
        Assert.False(seen.Aged);   // half an hour of its own time, under the hour's normal
        Assert.Equal((long)TimeSpan.FromDays(3).TotalSeconds, seen.PausedSeconds);
    }

    [Fact]
    public async Task APauseBeforeTheRecord_IsLeftOutWhole_FromTheUnpauseEventAlone()
    {
        var h = await NewAsync();
        // The column's normal is read from another project: a pause leaves the project's own stays out of it.
        await h.FinishedStaysAsync(h.InProgress, 10, 3600, projectId: await h.AddProjectAsync("REF"));
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-9));

        // Paused four days ago by a change nothing recorded, unpaused one day ago by one that did:
        // the event says when the level it replaced was set.
        await h.SetProjectLevelAsync(ProjectPriorities.Normal, Now.AddDays(-1), since: Now.AddDays(-4), was: ProjectPriorities.Paused);

        var seen = await h.CardAsync(card);

        Assert.True(seen.Aged);
        Assert.Equal((long)TimeSpan.FromDays(3).TotalSeconds, seen.PausedSeconds);
    }

    [Fact]
    public async Task ACardPausedOnItsOwnInsideAPausedProject_HasTheOverlapCountedOnce()
    {
        var h = await NewAsync();
        // The column's normal is read from another project: a pause leaves the project's own stays out of it.
        await h.FinishedStaysAsync(h.InProgress, 10, 3600, projectId: await h.AddProjectAsync("REF"));
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-9));
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, Now.AddDays(-6));
        await h.SetPriorityAsync(card, PriorityLevels.Paused, Now.AddDays(-5));   // inside the project's pause
        await h.SetPriorityAsync(card, null, Now.AddDays(-2));                    // and out of it, still inside the project's
        await h.SetProjectLevelAsync(ProjectPriorities.Normal, Now.AddDays(-1));

        var seen = await h.CardAsync(card);

        Assert.Equal((long)TimeSpan.FromDays(5).TotalSeconds, seen.PausedSeconds);   // -6d to -1d, once
    }

    [Fact]
    public async Task ACardInAnUnpausedProject_UnderAnEpicInAPausedOne_KeepsAgingUnlessTheEpicIsPaused()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FinishedStaysAsync(h.InProgress, 10, 3600);
        var epic = await h.IssueAsync("epic", h.ToDo, null, Now.AddDays(-30), other);
        var card = await h.StandingAsync(h.InProgress, Now.AddDays(-4), parentId: epic.Id);

        // A level crosses a project line only on its setter's authority.
        epic.PrioritySetBy = h.Actors.AddPerson("Ada").Id;
        await h.Db.SaveChangesAsync();
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, Now.AddDays(-3), projectId: other);

        var seen = await h.CardAsync(card);
        Assert.True(seen.Aged);
        Assert.Equal(0, seen.PausedSeconds);

        await h.SetPriorityAsync(epic, PriorityLevels.Paused, Now.AddDays(-2));

        Assert.False((await h.CardAsync(card)).Aged);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required int ProjectId { get; init; }
        public required string ProjectKey { get; init; }
        public required int ToDo { get; init; }
        public required int InProgress { get; init; }
        public required int InReview { get; init; }
        public required int Done { get; init; }
        public StubActorDirectory Actors { get; } = new();

        public BoardController Board(ColumnNormals? normals = null, int? scopedTo = null) => new(
            scopedTo is { } id ? ScopeSeed.Request(Options, ScopeSeed.Only(id)) : Db,
            Actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48),
            normals ?? new ColumnNormals());

        public string KeyOf(EfHatchIssue issue) => IssueKey.Format(ProjectKey, issue.Number);

        public async Task<EfHatchIssue> IssueAsync(
            string type, int statusId, long? parentId, DateTimeOffset createdAt, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber++,
                Type = type,
                Title = $"a {type}",
                StatusId = statusId,
                Rank = 100,
                ParentId = parentId,
                CreatedBy = "hatch",
                CreatedAt = createdAt,
                UpdatedAt = createdAt,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>A card standing in <paramref name="statusId"/> since <paramref name="since"/>, by a status change.</summary>
        public async Task<EfHatchIssue> StandingAsync(
            int statusId, DateTimeOffset since, string type = "task", long? parentId = null)
        {
            var issue = await IssueAsync(type, statusId, parentId, since.AddDays(-30));
            await MoveAsync(issue.Id, since, ToDo, statusId);
            return issue;
        }

        /// <summary>
        /// <paramref name="count"/> issues that each stood in <paramref name="statusId"/> for
        /// <paramref name="seconds"/> and left it a day ago, on to review.
        /// </summary>
        public async Task FinishedStaysAsync(int statusId, int count, long seconds, int? projectId = null)
        {
            var left = Now.AddDays(-1);
            for (var i = 0; i < count; i++)
            {
                var issue = await IssueAsync("task", InReview, null, Now.AddDays(-20), projectId);
                await MoveAsync(issue.Id, left.AddSeconds(-seconds), ToDo, statusId);
                await MoveAsync(issue.Id, left, statusId, InReview);
            }
        }

        public async Task MoveAsync(long issueId, DateTimeOffset at, int from, int to)
        {
            var names = await Db.Statuses.ToDictionaryAsync(s => s.Id, s => s.Name);
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId,
                Actor = "someone",
                Kind = EfHatchIssueEvent.StatusChanged,
                Payload = $"{{\"from\":\"{names[from]}\",\"to\":\"{names[to]}\",\"fromId\":{from},\"toId\":{to}}}",
                At = at,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<IssueCardDto> CardAsync(EfHatchIssue issue) =>
            Value(await Board().GetBoard(default)).Issues.Single(i => i.Key == KeyOf(issue));

        /// <summary>An issue's own priority, set on the row and in the trail at <paramref name="at"/>; null is inherit.</summary>
        public async Task SetPriorityAsync(EfHatchIssue issue, int? priority, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id,
                Actor = "someone",
                Kind = EfHatchIssueEvent.PriorityChanged,
                Payload = $"{{\"from\":\"{PriorityLevels.OwnName(issue.Priority)}\",\"to\":\"{PriorityLevels.OwnName(priority)}\"}}",
                At = at,
            });
            issue.Priority = priority;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A project's level, set on the row and recorded as the level route records it: one event saying what it was
        /// and when that was set. <paramref name="was"/> and <paramref name="since"/> are what the project held before,
        /// as the row says unless told otherwise (a null <paramref name="since"/> from the row's own <c>PriorityAt</c>).
        /// </summary>
        public async Task SetProjectLevelAsync(
            string level, DateTimeOffset at, int? projectId = null, string? was = null, DateTimeOffset? since = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var from = was ?? project.Priority;
            var replaced = since ?? project.PriorityAt;
            Db.ProjectEvents.Add(new EfHatchProjectEvent
            {
                ProjectId = project.Id,
                Actor = "someone",
                Kind = EfHatchProjectEvent.PriorityChanged,
                Payload = System.Text.Json.JsonSerializer.Serialize(new { from, to = level, since = replaced }),
                At = at,
            });
            project.Priority = level;
            project.PriorityAt = at;
            await Db.SaveChangesAsync();
        }

        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var toDo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var inProgress = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
        var inReview = new EfHatchStatus { Name = "in review", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, toDo, inProgress, inReview, done);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            ProjectId = project.Id,
            ProjectKey = project.Key,
            ToDo = toDo.Id,
            InProgress = inProgress.Id,
            InReview = inReview.Id,
            Done = done.Id,
        };
    }
}
