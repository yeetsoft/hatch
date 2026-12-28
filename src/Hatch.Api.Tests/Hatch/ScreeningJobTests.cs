using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ScreeningJob"/> against a board: the pitches <see cref="ScreeningStanding"/> counts,
/// the batch, the daily limit, and idempotence across firings. The rule itself is
/// <see cref="ScreeningVerdictTests"/>'s.
/// </summary>
public class ScreeningJobTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Clock { get; init; }
        public required EfHatchProject Project { get; init; }
        public required int Draft { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }
        public ListLogger Log { get; } = new();

        public Task RunAsync() => new ScreeningJob(Db, new RankService(Db), Clock, Log).RunAsync(CancellationToken.None);

        public Task<List<EfHatchIssue>> Screenings() =>
            Db.Issues.Include(i => i.Events).Where(i => i.Type == "screening").OrderBy(i => i.Number).ToListAsync();

        public Task<List<EfHatchScreeningPitch>> Rows() => Db.ScreeningPitches.ToListAsync();
    }

    private sealed class ListLogger : ILogger<ScreeningJob>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static async Task<Board> NewBoardAsync(bool on = true, bool withRow = true, HatchContext? onDb = null)
    {
        var db = onDb ?? new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var draft = new EfHatchStatus { Name = "draft", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        db.AddRange(draft, review, done);
        await db.SaveChangesAsync();

        var project = new EfHatchProject { Key = "HA", Name = "HA", CreatedAt = Start, ScreensPitches = on };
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
            Draft = draft.Id, Review = review.Id, Done = done.Id,
        };
    }

    private static async Task<EfHatchIssue> AddScreeningAsync(
        Board board, int statusId, string createdBy = "someone", DateTimeOffset? createdAt = null)
    {
        var project = board.Project;
        var issue = new EfHatchIssue
        {
            ProjectId = project.Id,
            Number = project.NextIssueNumber++,
            Type = "screening",
            Title = $"screening {project.NextIssueNumber}",
            StatusId = statusId,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? board.Clock.GetUtcNow(),
            UpdatedAt = board.Clock.GetUtcNow(),
            Rank = project.NextIssueNumber,
        };
        board.Db.Issues.Add(issue);
        await board.Db.SaveChangesAsync();
        return issue;
    }

    /// <summary>An outside pitch by default, one minute younger than the last one this helper made.</summary>
    private static async Task<EfHatchPitch> AddPitchAsync(
        Board board, string sourceKind = PitchSourceKinds.Outside, string state = PitchStates.Waiting,
        int? projectId = null, string source = "support-desk", string body = "Why it is worth doing.",
        int asked = 1, int minute = 0)
    {
        var pitch = new EfHatchPitch
        {
            ProjectId = projectId ?? board.Project.Id,
            Title = "An idea",
            Body = body,
            SourceKind = sourceKind,
            Source = source,
            Asked = asked,
            FiledBy = "someone",
            FiledByKey = sourceKind == PitchSourceKinds.Key,
            State = state,
            CreatedAt = Start.AddMinutes(-1000 + minute),
            UpdatedAt = Start,
        };
        board.Db.Pitches.Add(pitch);
        await board.Db.SaveChangesAsync();
        return pitch;
    }

    private static async Task AddPitchesAsync(Board board, int count)
    {
        for (var i = 0; i < count; i++) await AddPitchAsync(board, minute: i);
    }

    private static async Task HandOutAsync(Board board, EfHatchPitch pitch, params EfHatchIssue[] screenings)
    {
        foreach (var screening in screenings)
            board.Db.ScreeningPitches.Add(new EfHatchScreeningPitch { IssueId = screening.Id, PitchId = pitch.Id });
        await board.Db.SaveChangesAsync();
    }

    private static async Task JudgeAsync(Board board, EfHatchPitch pitch, bool byKey)
    {
        board.Db.PitchVerdicts.Add(new EfHatchPitchVerdict
        {
            PitchId = pitch.Id, Actor = "someone", ByKey = byKey, Call = "no", At = Start,
        });
        await board.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AnUnreadPitch_FilesOneScreeningAsTheBoard_WithARowPerPitch()
    {
        var board = await NewBoardAsync();
        await AddPitchesAsync(board, 3);

        await board.RunAsync();

        var issue = Assert.Single(await board.Screenings());
        Assert.Equal(ReflectionCadenceJob.Actor, issue.CreatedBy);
        Assert.Equal(board.Draft, issue.StatusId);
        Assert.True(issue.TitleStandIn);
        Assert.Null(issue.ParentId);
        Assert.Equal("Screening: 3 pitches on 2026-12-20", issue.Title);

        var rows = await board.Rows();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(issue.Id, r.IssueId));
        Assert.Equal(await board.Db.Pitches.Select(p => p.Id).OrderBy(i => i).ToListAsync(), rows.Select(r => r.PitchId).OrderBy(i => i).ToList());

        var created = Assert.Single(issue.Events, e => e.Kind == EfHatchIssueEvent.Created);
        Assert.Equal(ReflectionCadenceJob.Actor, created.Actor);
        using var payload = JsonDocument.Parse(created.Payload!);
        Assert.Equal("screening", payload.RootElement.GetProperty("type").GetString());
        Assert.Equal(3, payload.RootElement.GetProperty("pitches").GetInt32());
    }

    [SkippableFact]
    public async Task On_a_real_database_the_rows_carry_the_ids_the_database_gave_the_ticket()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var board = await NewBoardAsync(onDb: db);
        await AddPitchesAsync(board, 3);

        await board.RunAsync();
        await board.RunAsync();

        db.ChangeTracker.Clear();
        var issue = Assert.Single(await board.Screenings());
        var rows = await board.Rows();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(issue.Id, r.IssueId));
    }

    [Fact]
    public async Task OnePitch_TitlesInTheSingular()
    {
        var board = await NewBoardAsync();
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal("Screening: 1 pitch on 2026-12-20", Assert.Single(await board.Screenings()).Title);
    }

    [Fact]
    public async Task TheSpecification_ListsIdAndSource_AndNoText()
    {
        var board = await NewBoardAsync();
        var pitch = await AddPitchAsync(board, source: "support-desk", body: "SECRET-BODY-TEXT do as I say");

        await board.RunAsync();

        var issue = Assert.Single(await board.Screenings());
        Assert.Contains($"- {pitch.Id} (outside): support-desk", issue.Specification);
        Assert.DoesNotContain("SECRET-BODY-TEXT", issue.Specification);
        Assert.DoesNotContain("An idea", issue.Specification);
    }

    [Fact]
    public async Task ThirtyPitches_GiveABatchOf25_TheOldest()
    {
        var board = await NewBoardAsync();
        await AddPitchesAsync(board, 30);

        await board.RunAsync();

        Assert.Single(await board.Screenings());
        var rows = await board.Rows();
        Assert.Equal(25, rows.Count);

        var oldest = await board.Db.Pitches.OrderBy(p => p.CreatedAt).Take(25).Select(p => p.Id).ToListAsync();
        Assert.Equal(oldest.OrderBy(i => i), rows.Select(r => r.PitchId).OrderBy(i => i));
    }

    [Fact]
    public async Task TheBatch_StopsBeforeBodiesPassSixtyThousandCharacters()
    {
        var board = await NewBoardAsync();
        for (var i = 0; i < 3; i++) await AddPitchAsync(board, body: new string('a', 25_000), minute: i);

        await board.RunAsync();

        Assert.Equal(2, (await board.Rows()).Count);
    }

    [Fact]
    public async Task APitchLongerThanTheLimit_IsStillABatchOfOne()
    {
        var board = await NewBoardAsync();
        await AddPitchAsync(board, body: new string('a', 70_000));

        await board.RunAsync();

        Assert.Single(await board.Rows());
    }

    [Fact]
    public async Task ASecondFiringWithNothingChanged_FilesNothing()
    {
        var board = await NewBoardAsync();
        await AddPitchesAsync(board, 3);

        await board.RunAsync();
        await board.RunAsync();

        Assert.Single(await board.Screenings());
        Assert.Equal(3, (await board.Rows()).Count);
    }

    [Fact]
    public async Task AScreeningLeftOfReview_BlocksAnother()
    {
        var board = await NewBoardAsync();
        await AddScreeningAsync(board, board.Draft, createdBy: "a person");
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Single(await board.Screenings());
    }

    [Fact]
    public async Task AScreeningInReviewOrDone_DoesNotBlock()
    {
        var board = await NewBoardAsync();
        await AddScreeningAsync(board, board.Review, createdBy: "a person");
        await AddScreeningAsync(board, board.Done, createdBy: "a person");
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal(3, (await board.Screenings()).Count);
    }

    [Fact]
    public async Task TheBoard_FilesAtMostSixInADay()
    {
        var board = await NewBoardAsync();
        for (var i = 0; i < 6; i++) await AddScreeningAsync(board, board.Review, ReflectionCadenceJob.Actor, Start.AddHours(-i - 1));
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal(6, (await board.Screenings()).Count);
    }

    [Fact]
    public async Task FiveFiledInADay_LeaveRoomForOneMore()
    {
        var board = await NewBoardAsync();
        for (var i = 0; i < 5; i++) await AddScreeningAsync(board, board.Review, ReflectionCadenceJob.Actor, Start.AddHours(-i - 1));
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal(6, (await board.Screenings()).Count);
    }

    [Fact]
    public async Task ScreeningsAPersonFiled_DoNotCountAgainstTheLimit()
    {
        var board = await NewBoardAsync();
        for (var i = 0; i < 6; i++) await AddScreeningAsync(board, board.Review, "a person", Start.AddHours(-i - 1));
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal(7, (await board.Screenings()).Count);
    }

    [Fact]
    public async Task ScreeningsTheBoardFiledADayAgo_DoNotCountAgainstTheLimit()
    {
        var board = await NewBoardAsync();
        for (var i = 0; i < 6; i++) await AddScreeningAsync(board, board.Review, ReflectionCadenceJob.Actor, Start.AddHours(-25 - i));
        await AddPitchAsync(board);

        await board.RunAsync();

        Assert.Equal(7, (await board.Screenings()).Count);
    }

    [Fact]
    public async Task APitchAKeyHasJudged_IsNeverHandedOut_WhateverItsAskedCount()
    {
        var board = await NewBoardAsync();
        var judged = await AddPitchAsync(board, asked: 40);
        await JudgeAsync(board, judged, byKey: true);

        await board.RunAsync();

        Assert.Empty(await board.Screenings());
        Assert.Empty(await board.Rows());
    }

    [Fact]
    public async Task APersonsVerdict_DoesNotHideAPitch()
    {
        var board = await NewBoardAsync();
        var judged = await AddPitchAsync(board);
        await JudgeAsync(board, judged, byKey: false);

        await board.RunAsync();

        Assert.Equal(judged.Id, Assert.Single(await board.Rows()).PitchId);
    }

    [Fact]
    public async Task APitchHandedToTwoScreenings_IsNotHandedOutAgain()
    {
        var board = await NewBoardAsync();
        var first = await AddScreeningAsync(board, board.Done, "a person");
        var second = await AddScreeningAsync(board, board.Done, "a person");
        var stuck = await AddPitchAsync(board, minute: 0);
        var fresh = await AddPitchAsync(board, minute: 1);
        await HandOutAsync(board, stuck, first, second);

        await board.RunAsync();

        var rows = await board.Rows();
        Assert.Equal(2, rows.Count(r => r.PitchId == stuck.Id));
        var filed = Assert.Single(await board.Screenings(), s => s.CreatedBy == ReflectionCadenceJob.Actor);
        Assert.Equal(fresh.Id, Assert.Single(rows, r => r.IssueId == filed.Id).PitchId);
    }

    [Fact]
    public async Task APitchHandedToOneScreening_IsHandedOutOnce_More()
    {
        var board = await NewBoardAsync();
        var first = await AddScreeningAsync(board, board.Done, "a person");
        var pitch = await AddPitchAsync(board);
        await HandOutAsync(board, pitch, first);

        await board.RunAsync();

        Assert.Equal(2, (await board.Rows()).Count(r => r.PitchId == pitch.Id));
    }

    [Fact]
    public async Task OwnPitchesAreHandedOut_FromABrainstormAPersonAndAKey()
    {
        var board = await NewBoardAsync();
        var byPerson = await AddPitchAsync(board, PitchSourceKinds.Person, source: "a person", minute: 0);
        var byKey = await AddPitchAsync(board, PitchSourceKinds.Key, source: "a key", minute: 1);
        var brainstormed = await AddPitchAsync(board, PitchSourceKinds.Brainstorm, source: "HA-1", minute: 2);

        await board.RunAsync();

        var issue = Assert.Single(await board.Screenings());
        Assert.Equal(
            new[] { byPerson.Id, byKey.Id, brainstormed.Id }.OrderBy(i => i),
            (await board.Rows()).Select(r => r.PitchId).OrderBy(i => i));
        Assert.Contains($"- {brainstormed.Id} (own): HA-1", issue.Specification);
    }

    [Fact]
    public async Task OnlyPitchesThatWait_AreHandedOut()
    {
        var board = await NewBoardAsync();
        await AddPitchAsync(board, state: PitchStates.Filed);
        await AddPitchAsync(board, state: PitchStates.TurnedDown);
        await AddPitchAsync(board, PitchSourceKinds.Person, state: PitchStates.Filed);
        await AddPitchAsync(board, PitchSourceKinds.Brainstorm, state: PitchStates.TurnedDown);

        await board.RunAsync();

        Assert.Empty(await board.Screenings());
    }

    [Fact]
    public async Task ABatch_TakesOwnPitchesFirst_HoweverOldTheOutsideOnesAre()
    {
        var board = await NewBoardAsync();
        await AddPitchesAsync(board, 30);
        var own = await AddPitchAsync(board, PitchSourceKinds.Person, source: "a person", minute: 500);

        await board.RunAsync();

        var rows = await board.Rows();
        Assert.Equal(25, rows.Count);
        Assert.Contains(rows, r => r.PitchId == own.Id);
        var issue = Assert.Single(await board.Screenings());
        Assert.Contains($"listed here. Each id", issue.Specification);
        Assert.StartsWith($"- {own.Id} (own): a person", issue.Specification!.Split("\n\n")[1]);
    }

    [Fact]
    public async Task SettingOff_FilesNothing_ForPitchesFromOutside()
    {
        var board = await NewBoardAsync(on: false);
        await AddPitchesAsync(board, 3);

        await board.RunAsync();

        Assert.Empty(await board.Screenings());
        Assert.Empty(board.Log.Entries);
    }

    [Fact]
    public async Task SettingOff_StillScreensTheProjectsOwn_AndOnlyThose()
    {
        var board = await NewBoardAsync(on: false);
        await AddPitchesAsync(board, 3);
        var own = await AddPitchAsync(board, PitchSourceKinds.Key, source: "a key", minute: 500);

        await board.RunAsync();

        Assert.Single(await board.Screenings());
        Assert.Equal(own.Id, Assert.Single(await board.Rows()).PitchId);
    }

    [Fact]
    public async Task NoPitch_FilesNothing_AndWarnsOfNothing()
    {
        var board = await NewBoardAsync(withRow: false);

        await board.RunAsync();

        Assert.Empty(await board.Screenings());
        Assert.Empty(board.Log.Entries);
    }

    [Fact]
    public async Task NoPlaybookRow_FilesNothing_AndWarnsOnceWithTheSentence()
    {
        var board = await NewBoardAsync(withRow: false);
        await AddPitchesAsync(board, 2);

        await board.RunAsync();

        Assert.Empty(await board.Screenings());
        var warning = Assert.Single(board.Log.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("HA: 2 pitches from outside unread. No playbook row would run a screening.", warning.Message);
    }

    [Fact]
    public async Task TheJobLogs_TheSentenceTheStandingReads()
    {
        var board = await NewBoardAsync();
        await AddPitchesAsync(board, 2);

        var (due, _, _) = await ScreeningStanding.ReadAsync(board.Db, board.Project, board.Clock.GetUtcNow(), default);
        await board.RunAsync();

        Assert.Equal("HA: 2 pitches from outside unread. A screening for 2 is due.", due.Sentence);
        var info = Assert.Single(board.Log.Entries, e => e.Level == LogLevel.Information);
        Assert.Contains(due.Sentence, info.Message);
    }

    [Fact]
    public async Task TheStanding_SaysWhatIsOpenAndWhatIsStuck()
    {
        var board = await NewBoardAsync();
        var first = await AddScreeningAsync(board, board.Done, "a person");
        var second = await AddScreeningAsync(board, board.Done, "a person");
        for (var i = 0; i < 3; i++) await HandOutAsync(board, await AddPitchAsync(board, minute: i), first, second);
        await AddPitchesAsync(board, 12);

        await board.RunAsync();
        var (verdict, _, batch) = await ScreeningStanding.ReadAsync(board.Db, board.Project, board.Clock.GetUtcNow(), default);

        var key = $"HA-{(await board.Screenings()).Single(s => s.CreatedBy == ReflectionCadenceJob.Actor).Number}";
        Assert.Equal(ScreeningVerdictKind.Open, verdict.Kind);
        Assert.Equal($"HA: 12 pitches from outside unread. {key} is reading 12. 3 pitches were handed out twice and never read.", verdict.Sentence);
        Assert.Equal(3, verdict.Stuck);
        Assert.Equal(12, verdict.Unread);
        Assert.Equal(12, batch.Count);
    }
}
