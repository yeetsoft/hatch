using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="FeedJob"/> against a board: the count in <see cref="FeedStanding"/>,
/// the daily limit, and idempotence across firings. The rule itself is
/// <see cref="FeedVerdictTests"/>'s.
/// </summary>
public class FeedJobTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Clock { get; init; }
        public required EfHatchProject Project { get; init; }
        public required int Draft { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }
        public required int Shelf { get; init; }
        public ListLogger Log { get; } = new();

        public FeedJob Job() => new(Db, new RankService(Db), Clock, Log);
        public Task RunAsync() => Job().RunAsync(CancellationToken.None);
        public Task<List<EfHatchIssue>> Brainstorms() =>
            Db.Issues.Include(i => i.Events).Where(i => i.Type == "brainstorm").OrderBy(i => i.Number).ToListAsync();
    }

    private sealed class ListLogger : ILogger<FeedJob>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static async Task<Board> NewBoardAsync(int? floor = 6, int batch = 10, int limit = 1, bool withRow = true, string brief = "Be bold.")
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var draft = new EfHatchStatus { Name = "draft", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        var shelf = new EfHatchStatus { Name = "shelf", SortOrder = 40, IsDeferred = true };
        db.AddRange(draft, review, done, shelf);
        await db.SaveChangesAsync();

        var project = new EfHatchProject
        {
            Key = "HA",
            Name = "HA",
            CreatedAt = Start,
            FeedFloor = floor,
            FeedBatchSize = batch,
            FeedDailyLimit = limit,
            FeedBrief = brief,
            FeedColumnIds = RunnerStatusIdsColumn.Write([draft.Id]),
        };
        db.Add(project);
        if (withRow)
        {
            db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = draft.Id,
                ToStatusId = review.Id,
                Types = "",
                Shape = EfHatchPlaybook.AnyShape,
                Model = "sonnet",
                Effort = "medium",
                CreatedAt = Start,
                UpdatedAt = Start,
            });
        }
        await db.SaveChangesAsync();

        return new Board
        {
            Db = db, Clock = new FakeTimeProvider(Start), Project = project,
            Draft = draft.Id, Review = review.Id, Done = done.Id, Shelf = shelf.Id,
        };
    }

    private static async Task<EfHatchIssue> AddAsync(
        Board board, string type, int statusId, long? parentId = null, long? filedFromId = null,
        string createdBy = "someone", DateTimeOffset? createdAt = null, int? preApproval = null, bool moved = false)
    {
        var project = board.Project;
        var issue = new EfHatchIssue
        {
            ProjectId = project.Id,
            Number = project.NextIssueNumber++,
            Type = type,
            Title = $"{type} {project.NextIssueNumber}",
            StatusId = statusId,
            ParentId = parentId,
            FiledFromId = filedFromId,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? board.Clock.GetUtcNow(),
            UpdatedAt = board.Clock.GetUtcNow(),
            PreApproval = preApproval,
            Rank = project.NextIssueNumber,
        };
        if (moved)
            issue.Events.Add(new EfHatchIssueEvent { Actor = "someone", Kind = EfHatchIssueEvent.StatusChanged, At = board.Clock.GetUtcNow() });
        board.Db.Issues.Add(issue);
        await board.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task AddEpicsAsync(Board board, int count, int statusId)
    {
        for (var i = 0; i < count; i++) await AddAsync(board, "epic", statusId);
    }

    private static int Asked(EfHatchIssue brainstorm)
    {
        var created = brainstorm.Events.Single(e => e.Kind == EfHatchIssueEvent.Created);
        return JsonDocument.Parse(created.Payload!).RootElement.GetProperty("asked").GetInt32();
    }

    [Fact]
    public async Task BelowTheFloor_FilesOneBrainstormAsTheBoard()
    {
        var board = await NewBoardAsync();
        await AddEpicsAsync(board, 2, board.Draft);

        await board.RunAsync();

        var issue = Assert.Single(await board.Brainstorms());
        Assert.Equal(ReflectionCadenceJob.Actor, issue.CreatedBy);
        Assert.Equal(board.Draft, issue.StatusId);
        Assert.True(issue.TitleStandIn);
        Assert.Null(issue.ParentId);
        Assert.Equal("Brainstorm: 10 ideas on 2026-12-18", issue.Title);
        Assert.Contains("> Be bold.", issue.Specification);
        Assert.Equal(10, Asked(issue));
    }

    [Fact]
    public async Task ASecondFiringWithNothingChanged_FilesNothing()
    {
        var board = await NewBoardAsync();
        await board.RunAsync();
        await board.RunAsync();

        Assert.Single(await board.Brainstorms());
    }

    [Fact]
    public async Task WhileABrainstormStandsLeftOfReview_NoneIsFiled_AndOnceInReviewTheNextMayBe()
    {
        var board = await NewBoardAsync(limit: 5);
        var first = await AddAsync(board, "brainstorm", board.Draft, createdBy: "a person");

        await board.RunAsync();
        Assert.Single(await board.Brainstorms());

        first.StatusId = board.Review;
        await board.Db.SaveChangesAsync();

        await board.RunAsync();
        Assert.Equal(2, (await board.Brainstorms()).Count);
    }

    [Fact]
    public async Task ABrainstormInADeferredOrTerminalColumn_IsNotOpen()
    {
        var board = await NewBoardAsync(limit: 5);
        await AddAsync(board, "brainstorm", board.Done, createdBy: "a person");
        await AddAsync(board, "brainstorm", board.Shelf, createdBy: "a person");

        await board.RunAsync();

        Assert.Equal(3, (await board.Brainstorms()).Count);
    }

    [Fact]
    public async Task TheDailyLimitHolds_AndTheNextFilesOnceADayHasPassed()
    {
        var board = await NewBoardAsync();
        await board.RunAsync();
        var first = Assert.Single(await board.Brainstorms());

        first.StatusId = board.Review;
        await board.Db.SaveChangesAsync();

        board.Clock.Advance(TimeSpan.FromHours(23));
        await board.RunAsync();
        Assert.Single(await board.Brainstorms());

        board.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        await board.RunAsync();
        Assert.Equal(2, (await board.Brainstorms()).Count);
    }

    [Fact]
    public async Task ABrainstormAPersonFiledByHand_NeverCountsAgainstTheLimit()
    {
        var board = await NewBoardAsync();
        await AddAsync(board, "brainstorm", board.Review, createdBy: "a person", createdAt: Start.AddHours(-1));

        await board.RunAsync();

        var all = await board.Brainstorms();
        Assert.Equal(2, all.Count);
        Assert.Equal(ReflectionCadenceJob.Actor, all[1].CreatedBy);
    }

    [Fact]
    public async Task TopLevelEpicsInTheCountedColumns_Count()
    {
        var board = await NewBoardAsync(floor: 3);
        await AddEpicsAsync(board, 3, board.Draft);

        await board.RunAsync();

        Assert.Empty(await board.Brainstorms());
    }

    [Fact]
    public async Task EpicsFiledFromABrainstormNobodyHasMoved_Count()
    {
        var board = await NewBoardAsync(floor: 3);
        // A brainstorm in review, so it is not open, and two epics it filed into a column the feed does not count.
        var brainstorm = await AddAsync(board, "brainstorm", board.Review, createdBy: "a person");
        await AddAsync(board, "epic", board.Review, filedFromId: brainstorm.Id);
        await AddAsync(board, "epic", board.Review, filedFromId: brainstorm.Id);
        await AddAsync(board, "epic", board.Draft);

        await board.RunAsync();

        Assert.Single(await board.Brainstorms());
    }

    [Fact]
    public async Task AnEpicFiledFromABrainstormAndAlsoInACountedColumn_CountsOnce()
    {
        var board = await NewBoardAsync(floor: 2);
        var brainstorm = await AddAsync(board, "brainstorm", board.Review, createdBy: "a person");
        await AddAsync(board, "epic", board.Draft, filedFromId: brainstorm.Id);

        await board.RunAsync();

        // One epic against a floor of two: still low, so one is filed.
        Assert.Equal(2, (await board.Brainstorms()).Count);
    }

    [Fact]
    public async Task AnEpicFiledFromABrainstormThatWasMovedOrPreApproved_DoesNotCount()
    {
        var board = await NewBoardAsync(floor: 2);
        var brainstorm = await AddAsync(board, "brainstorm", board.Review, createdBy: "a person");
        await AddAsync(board, "epic", board.Review, filedFromId: brainstorm.Id, moved: true);
        await AddAsync(board, "epic", board.Review, filedFromId: brainstorm.Id, preApproval: PreApprovalLevels.PreApproved);

        await board.RunAsync();

        Assert.Equal(2, (await board.Brainstorms()).Count);
    }

    [Fact]
    public async Task AnExpressEpicFiledFromABrainstorm_StillCounts()
    {
        var board = await NewBoardAsync(floor: 1);
        var brainstorm = await AddAsync(board, "brainstorm", board.Review, createdBy: "a person");
        await AddAsync(board, "epic", board.Review, filedFromId: brainstorm.Id, preApproval: PreApprovalLevels.Express);

        await board.RunAsync();

        Assert.Single(await board.Brainstorms());
    }

    [Fact]
    public async Task AChildEpic_AndAnEpicInAColumnNotCounted_DoNotCount()
    {
        var board = await NewBoardAsync(floor: 2);
        var parent = await AddAsync(board, "epic", board.Review);
        await AddAsync(board, "epic", board.Draft, parentId: parent.Id);
        await AddAsync(board, "epic", board.Done);
        await AddAsync(board, "story", board.Draft);

        await board.RunAsync();

        Assert.Single(await board.Brainstorms());
    }

    [Fact]
    public async Task AskedIsTheGap_WhereItIsLargerThanTheBatch()
    {
        var board = await NewBoardAsync(floor: 30, batch: 10);
        await AddEpicsAsync(board, 5, board.Draft);

        await board.RunAsync();

        Assert.Equal(25, Asked(Assert.Single(await board.Brainstorms())));
    }

    [Fact]
    public async Task TurningTheFeedOff_StopsIt()
    {
        var board = await NewBoardAsync();
        board.Project.FeedFloor = null;
        await board.Db.SaveChangesAsync();

        await board.RunAsync();

        Assert.Empty(await board.Brainstorms());
    }

    [Fact]
    public async Task WithNoPlaybookRow_FilesNothingAndLogsAWarning()
    {
        var board = await NewBoardAsync(withRow: false);

        await board.RunAsync();

        Assert.Empty(await board.Brainstorms());
        var warning = Assert.Single(board.Log.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("HA", warning.Message);
    }

    [Fact]
    public async Task TheVerdictSentence_SaysTheCountAgainstTheFloor()
    {
        var board = await NewBoardAsync();
        await AddEpicsAsync(board, 1, board.Draft);

        var (verdict, row) = await FeedStanding.ReadAsync(board.Db, board.Project, board.Clock.GetUtcNow(), CancellationToken.None);

        Assert.NotNull(row);
        Assert.Equal(FeedVerdictKind.Due, verdict.Kind);
        Assert.Equal("HA: 1 epic waiting against a floor of 6. A brainstorm for 10 ideas is due.", verdict.Sentence);
    }
}
