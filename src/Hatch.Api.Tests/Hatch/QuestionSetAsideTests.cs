using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A question set aside and asked again elsewhere: <see cref="QuestionSetAside"/> writes it, and everything that
/// decides whether a question is open, or a decision, reads it as neither.
/// </summary>
public class QuestionSetAsideTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Loads the question tracked, sets it aside onto <paramref name="to"/> and saves, as the split will.</summary>
    internal static async Task<EfHatchComment> SetAsideAsync(HatchContext db, long questionId, long to)
    {
        var old = await db.Comments.SingleAsync(c => c.Id == questionId);
        var asked = await QuestionSetAside.StageAsync(db, old, to, "splitter", ActorKind.Key, Now, default);
        await db.SaveChangesAsync();
        return asked;
    }

    // ---- the helper ----

    [Fact]
    public async Task TheNewQuestion_HasTheSameWordsOptionsUndoAndReason_AndNoLevelTheBoardSet()
    {
        var w = await NewAsync();
        var old = await w.AskAsync(level: QuestionLevels.BuildName);
        old.Reason = QuestionReasons.Money;
        old.SettledAt = Now.AddHours(-1);
        old.SettledOn = "per-node";
        old.OnAnswer = EfHatchComment.OnAnswerHumanWork;
        old.OnAnswerOption = 0;
        await w.Db.SaveChangesAsync();

        var asked = await SetAsideAsync(w.Db, old.Id, w.Parked.Id);

        var read = await w.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == asked.Id);
        Assert.Equal((w.Parked.Id, EfHatchComment.Question, "splitter", ActorKind.Key, Now),
            (read.IssueId, read.Kind, read.Author, read.AuthorKind, read.CreatedAt));
        Assert.Equal((old.Body, old.Options, old.Undo), (read.Body, read.Options, read.Undo));
        Assert.Equal(QuestionReasons.Money, read.Reason);
        Assert.Equal((old.OnAnswer, old.OnAnswerOption), (read.OnAnswer, read.OnAnswerOption));
        Assert.True(Questions.ReadOptions(read.Options)!.Single(o => o.Recommended).Recommended);
        Assert.Null(read.Level);
        Assert.Null(read.PersonLevelAt);
        Assert.Null(read.SettledAt);
        Assert.Null(read.SettledOn);
        Assert.Null(read.AskedAgainId);

        Assert.Equal(asked.Id, (await w.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == old.Id)).AskedAgainId);
        var said = await w.Db.IssueEvents.AsNoTracking().SingleAsync(e => e.Kind == EfHatchIssueEvent.Asked);
        Assert.Equal((w.Parked.Id, "splitter"), (said.IssueId, said.Actor));
    }

    [Fact]
    public async Task ALevelAPersonSet_MovesWithTheQuestion()
    {
        var w = await NewAsync();
        var old = await w.AskAsync(level: QuestionLevels.MergeName);
        old.PersonLevelAt = Now.AddHours(-1);
        await w.Db.SaveChangesAsync();

        var asked = await SetAsideAsync(w.Db, old.Id, w.Parked.Id);

        Assert.Equal((QuestionLevels.MergeName, old.PersonLevelAt), (asked.Level, asked.PersonLevelAt));
    }

    [Fact]
    public async Task TheHelper_SavesNothing_AndQueuesNoChatMessage()
    {
        var w = await NewAsync();
        var old = await w.AskAsync();

        var tracked = await w.Db.Comments.SingleAsync(c => c.Id == old.Id);
        await QuestionSetAside.StageAsync(w.Db, tracked, w.Parked.Id, "splitter", ActorKind.Key, Now, default);

        Assert.Equal(1, await w.Db.Comments.CountAsync());
        Assert.Null((await w.Db.Comments.AsNoTracking().SingleAsync()).AskedAgainId);
        await w.Db.SaveChangesAsync();
        Assert.Equal(2, await w.Db.Comments.CountAsync());
        Assert.Empty(await w.Db.ChatMessages.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task TheHelper_RefusesANoteAnAnsweredQuestionAndOneAlreadySetAside()
    {
        var w = await NewAsync();
        var note = new EfHatchComment { IssueId = w.From.Id, Author = "a", Body = "b", CreatedAt = Now };
        w.Db.Comments.Add(note);
        await w.Db.SaveChangesAsync();
        var answered = await w.AskAsync();
        await w.AnswerAsync(answered, ActorKind.Person);
        var gone = await w.AskAsync();
        await SetAsideAsync(w.Db, gone.Id, w.Parked.Id);

        foreach (var id in new[] { note.Id, answered.Id, gone.Id })
            await Assert.ThrowsAsync<InvalidOperationException>(() => SetAsideAsync(w.Db, id, w.Parked.Id));
    }

    // ---- open and waiting ----

    [Fact]
    public async Task ASetAsideQuestion_IsNotOpenWaitingOrHolding_AndTheNewOneHoldsNothingWhileParked()
    {
        var w = await NewAsync();
        var (old, asked) = await w.SetAsideOneAsync();

        Assert.Equal([asked.Id], await Questions.Open(w.Db).Select(c => c.Id).ToListAsync());
        Assert.Empty(await (await Questions.WaitingAsync(w.Db, default)).ToListAsync());
        Assert.Empty(await (await Questions.WaitingAsync(w.Db, default, ignoreFilters: true)).ToListAsync());
        Assert.Equal([asked.Id], await Questions.Holding(w.Db).Select(c => c.Id).ToListAsync());

        foreach (var ignore in new[] { false, true })
            Assert.DoesNotContain(w.From.Id, (await Questions.WaitingLevelsAsync(w.Db, default, ignore)).Keys);

        Assert.Equal(QuestionStand.SetAside, (await Questions.StandingAsync(w.Db, old.Id, default))!.Stand);
    }

    [Fact]
    public async Task AKeysAnswerOnASetAsideQuestion_MakesNoLookBack()
    {
        var w = await NewAsync();
        var (old, _) = await w.SetAsideOneAsync(level: QuestionLevels.BuildName);
        // Only a race could write this: the answer route refuses it.
        await w.AnswerAsync(old, ActorKind.Key);

        Assert.Empty(await (await Questions.WaitingAsync(w.Db, default)).ToListAsync());
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName, false)]
    [InlineData(QuestionLevels.MergeName, true)]
    public async Task TheQuestionList_CarriesWhereItIsAskedNow_AndNoLookBackOrForecast(string level, bool closed)
    {
        var w = await NewAsync();
        var old = await w.AskAsync(level: level);
        if (level == QuestionLevels.BuildName) old.SettledAt = Now.AddHours(-1);
        if (closed) w.From.StatusId = w.World.Done;
        await w.Db.SaveChangesAsync();

        await SetAsideAsync(w.Db, old.Id, w.Parked.Id);

        var read = (await Questions.ForIssueAsync(w.Db, w.From.Id, default)).Single();
        Assert.Equal(new AskedAgainDto("AER-2"), read.AskedAgain);
        Assert.False(read.LookBack);
        Assert.False(Questions.HoldsMerge(read));
        Assert.Null(read.Settle);
        Assert.Empty(read.Answers);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheOtherTicket_IsGivenNoKey()
    {
        var w = await NewAsync();
        var elsewhere = await w.HiddenIssueAsync();
        var old = await w.AskAsync();
        await SetAsideAsync(w.Db, old.Id, elsewhere.Id);
        w.Scope.Current = new VisibleProjects(false, new HashSet<int> { w.World.ProjectId });

        var read = (await Questions.ForIssueAsync(w.Db, w.From.Id, default)).Single();
        var said = await QuestionAskedAgain.ForAsync(w.Db, w.From.Id, old.Id, default);

        Assert.Equal(new AskedAgainDto(null), read.AskedAgain);
        Assert.Equal("Asked again on another ticket", QuestionAskedAgain.Sentence(said!.Key));
    }

    [Fact]
    public async Task TheThread_CarriesThePointerOnTheOldQuestionAlone()
    {
        var w = await NewAsync();
        var (old, _) = await w.SetAsideOneAsync();

        var thread = (await w.Thread().GetComments("AER-1", default)).Value!;

        var read = Assert.Single(thread);
        Assert.Equal((old.Id, new AskedAgainDto("AER-2")), (read.Id, read.AskedAgain));
        Assert.NotNull(read.Options);
    }

    [Fact]
    public async Task TheAskedCounts_LeaveItOut()
    {
        var w = await NewAsync();
        var old = await w.AskAsync();

        Assert.Single(await QuestionAsks.OpenBodiesAsync(w.Db, w.From.Id, default));
        await SetAsideAsync(w.Db, old.Id, w.Parked.Id);

        Assert.Empty(await QuestionAsks.OpenBodiesAsync(w.Db, w.From.Id, default));
        Assert.Empty(await QuestionAsks.OpenAskedAtAsync(w.Db, w.From.Id, default));
    }

    [Fact]
    public async Task TheRunsFinishers_OfferNeitherKindOfQuestion()
    {
        var w = await NewAsync();
        var options = await w.AskAsync();
        var prose = await w.AskAsync(prose: true);
        var item = new WaitingItemDto(
            WaitingKinds.QuestionOptions, "AER-1", "AER", "t", "d", "w", Now, 1, 1, 1, WaitingClearers.Person, []);
        await SetAsideAsync(w.Db, options.Id, w.Parked.Id);
        await SetAsideAsync(w.Db, prose.Id, w.Parked.Id);

        Assert.Null(await new QuestionFinisher(w.Db, null!, null!, null!).OfferAsync(item, Guid.NewGuid(), new HashSet<string>(), default));
        Assert.Null(await new ProseQuestionFinisher(w.Db).OfferAsync(item, Guid.NewGuid(), new HashSet<string>(), default));
    }

    [Fact]
    public async Task TheSettlingSweep_NeverSettlesIt()
    {
        var w = await NewAsync();
        var (old, _) = await w.SetAsideOneAsync();
        var job = new QuestionSettleJob(w.Db, new FakeTimeProvider(Now.AddDays(30)), NullLogger<QuestionSettleJob>.Instance);

        await job.RunAsync(default);

        Assert.Null((await w.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == old.Id)).SettledAt);
        Assert.Null(await QuestionSettleRead.ReadAsync(w.Db, Now.AddDays(30), old.Id, default));
    }

    [Fact]
    public async Task TheDecisionsTrail_CountsItAsNeitherAnsweredNorOwed()
    {
        var w = await NewAsync();
        var (old, asked) = await w.SetAsideOneAsync();

        var questions = await QuestionTrail.ReadAsync(w.Db, null, null, default);

        Assert.DoesNotContain(questions, q => q.Id == old.Id);
        Assert.Contains(questions, q => q.Id == asked.Id);
    }

    [Fact]
    public async Task ALimitedProject_OwesNothingForIt()
    {
        var w = await NewAsync();
        (await w.Db.Projects.SingleAsync(p => p.Id == w.World.ProjectId)).DecisionsLimit = 5;
        await w.Db.SaveChangesAsync();
        var old = await w.AskAsync();
        var tree = await PriorityTree.ForReaderAsync(w.Db, new StubActorDirectory(), default);
        Assert.Single((await DecisionsOwed.ReadAsync(w.Db, tree, default))[w.World.ProjectId].Questions);

        await SetAsideAsync(w.Db, old.Id, w.Parked.Id);

        Assert.Empty((await DecisionsOwed.ReadAsync(w.Db, tree, default))[w.World.ProjectId].Questions);
    }

    [Fact]
    public async Task ASessionSettingOneAside_PutsNothingOnTheBallot()
    {
        var w = await NewAsync();
        var (_, _) = await w.SetAsideOneAsync(level: QuestionLevels.BuildName);

        var ballot = (await new BallotController(w.Db, new StubActorDirectory(), new FakeTimeProvider(Now)).GetBallot(null, default)).Value!;

        Assert.Empty(ballot.Questions);
    }

    // ---- refusals ----

    [Fact]
    public async Task AnsweringChangingTheLevelStoppingTheClockAndOverturning_AreRefused_AndSayWhereItIs()
    {
        var w = await NewAsync();
        var (old, _) = await w.SetAsideOneAsync(level: QuestionLevels.BuildName);
        var said = "Not decided now. Asked again on AER-2";

        var answer = await w.Thread().AddComment(
            "AER-1", new CommentCreateRequest("per-node", Kind: EfHatchComment.Answer, AnswersId: old.Id), default);
        var level = await new QuestionLevelController(w.Db, w.Caller, w.Time)
            .PutQuestionLevel("AER-1", old.Id, new QuestionLevelRequest(QuestionLevels.MergeName), default);
        var clock = await new QuestionClockController(w.Db, w.Caller, w.Time)
            .PutQuestionClock("AER-1", old.Id, new QuestionClockRequest(Stopped: true), default);
        var overturn = await new QuestionOverturnController(w.Db, new RankService(w.Db), w.Caller, w.Time)
            .Overturn("AER-1", old.Id, new QuestionOverturnRequest("global"), default);

        foreach (var result in new[] { answer.Result, level.Result, clock.Result, overturn.Result })
            Assert.Equal(said, Assert.IsType<ConflictObjectResult>(result).Value);
        Assert.False(await w.Db.Comments.AnyAsync(c => c.Kind == EfHatchComment.Answer));
        Assert.Null((await w.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == old.Id)).ClockStoppedAt);
    }

    [Fact]
    public async Task APromote_FindsNoAnswerToPromote()
    {
        var w = await NewAsync();
        var (old, _) = await w.SetAsideOneAsync();

        var promote = await new QuestionPromoteController(w.Db, w.Caller, w.Time)
            .Promote("AER-1", old.Id, new QuestionPromoteRequest(null), default);

        Assert.IsType<BadRequestObjectResult>(promote.Result);
    }

    // ---- deleting the newer one ----

    [Fact]
    public async Task DeletingTheNewQuestion_OpensTheOldOneAgain()
    {
        var w = await NewAsync();
        var (old, asked) = await w.SetAsideOneAsync();

        w.Db.ChangeTracker.Clear();
        var tracked = await w.Db.Comments.ToListAsync();
        w.Db.Comments.Remove(tracked.Single(c => c.Id == asked.Id));
        await w.Db.SaveChangesAsync();

        Assert.Equal([old.Id], await Questions.Open(w.Db).Select(c => c.Id).ToListAsync());
    }

    private static async Task<Harness> NewAsync()
    {
        var scope = new RequestScope();
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, scope);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, 60, 1440, QuestionLevels.BuildName);
        var from = await world.IssueAsync();
        var parked = await world.IssueAsync(status: world.Deferred);
        return new Harness { World = world, Scope = scope, From = from, Parked = parked };
    }

    private sealed class Harness
    {
        public required QuestionSettleWorld World { get; init; }
        public required RequestScope Scope { get; init; }
        public required EfHatchIssue From { get; init; }

        /// <summary>The parked half, in a deferred column, so a question there waits on nobody.</summary>
        public required EfHatchIssue Parked { get; init; }

        public HatchContext Db => World.Db;
        public StubCallerIdentity Caller { get; } = new();
        public FakeTimeProvider Time { get; } = new(Now);

        public IssueThreadController Thread() => new(Db, Caller, Time);

        public Task<EfHatchComment> AskAsync(string? level = null, bool prose = false) =>
            World.AskAsync(From, QuestionUndo.Easy, Now.AddHours(-2), level, prose: prose);

        public async Task<(EfHatchComment Old, EfHatchComment Asked)> SetAsideOneAsync(string? level = null)
        {
            var old = await AskAsync(level);
            return (old, await SetAsideAsync(Db, old.Id, Parked.Id));
        }

        public async Task AnswerAsync(EfHatchComment question, string kind)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = question.IssueId, Author = "somebody", AuthorKind = kind, Body = "per-node",
                Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue in a second project, which a narrowed reader does not see.</summary>
        public async Task<EfHatchIssue> HiddenIssueAsync()
        {
            var project = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "story", Title = "hidden", Description = "",
                StatusId = World.Deferred, Rank = 1024, CreatedBy = "person", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }
    }
}
