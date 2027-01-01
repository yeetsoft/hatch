using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A parked ticket's question on the day a person chose to look again: when it is on the Ballot, what the card
/// says, what ends it, and that nothing but the Ballot and its row counts it.
/// </summary>
public class ParkedOnBallotTests
{
    private static readonly DateTimeOffset Now = AttentionControllerTests.Now;

    private static string Key(EfHatchIssue issue) => AttentionControllerTests.Key(issue);

    /// <summary>UTC midnight, <paramref name="days"/> from today.</summary>
    private static DateTimeOffset Day(int days) => new DateTimeOffset(Now.UtcDateTime.Date, TimeSpan.Zero).AddDays(days);

    // ---- When it comes ----

    [Fact]
    public async Task TheCard_ComesAtItsDaysMidnightInUtc_AndStaysAfter_AndTheTicketStaysParked()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(1));

        Assert.Empty((await BallotAsync(h)).Questions);

        h.Time.Advance(Day(1) - h.Time.GetUtcNow() - TimeSpan.FromSeconds(1));
        Assert.Empty((await BallotAsync(h)).Questions);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        var card = Assert.Single((await BallotAsync(h)).Questions);
        Assert.Equal((Key(s.Parked), "2026-09-10"), (card.LookAgain!.Key, card.LookAgain.On));
        Assert.Null(card.Split);

        h.Time.Advance(TimeSpan.FromDays(40));
        Assert.Single((await BallotAsync(h)).Questions);
        using var db = Fresh(h);
        Assert.Equal(PriorityLevels.Paused, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == s.Parked.Id)).Priority);
    }

    [Fact]
    public async Task TheCard_SaysWhenItWasParked_AndHowManyOpenTicketsAreUnderIt()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0), parkedAt: Now.AddDays(-40));
        var story = await h.FileAsync("story", "open", h.Todo, parentId: s.Parked.Id);
        await h.FileAsync("task", "open beneath", h.InProgress, parentId: story.Id);
        await h.FileAsync("story", "done", h.Done, parentId: s.Parked.Id);

        var card = Assert.Single((await BallotAsync(h)).Questions);

        Assert.Equal(Now.AddDays(-40), card.LookAgain!.ParkedSince);
        Assert.Equal(2, card.LookAgain.Under);
    }

    [Fact]
    public async Task ADayOnATicketWhoseQuestionMovedBeneathIt_IsStillOneCard()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));
        var child = await h.FileAsync("story", "beneath", h.Todo, parentId: s.Parked.Id);
        s.Question.IssueId = child.Id;
        await h.Db.SaveChangesAsync();

        var card = Assert.Single((await BallotAsync(h)).Questions);

        Assert.Equal(Key(s.Parked), card.LookAgain!.Key);
        Assert.Equal(Key(child), card.Question.IssueKey);
    }

    // ---- What ends it ----

    [Theory]
    [InlineData(ActorKind.Person)]
    [InlineData(ActorKind.Key)]
    public async Task AnAnsweredQuestion_NeverComes(string kind)
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));

        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Parked.Id, s.Question.Id, "this way", new AnsweringActor("someone", kind), null, default);

        Assert.Empty((await BallotAsync(h)).Questions);
        Assert.Equal(0, (await h.Attention.GetAttention(default)).Value!.ParkedOnBallot);
    }

    [Fact]
    public async Task LiftingThePause_EndsTheCard_AndTheQuestionWaitsInTheOrdinaryWay()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));

        Assert.True(PriorityWrites.Stage(s.Parked, null, null, "Ada", Now));
        await h.Db.SaveChangesAsync();

        var card = Assert.Single((await BallotAsync(h)).Questions);
        Assert.Null(card.LookAgain);
        Assert.Equal(0, (await h.Attention.GetAttention(default)).Value!.ParkedOnBallot);
    }

    [Fact]
    public async Task ALaterDay_TakesTheCardOff()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));

        s.Parked.LookAgainOn = Day(7);
        await h.Db.SaveChangesAsync();

        Assert.Empty((await BallotAsync(h)).Questions);
    }

    [Fact]
    public async Task AShelvedOrDoneTicket_HasNoCard()
    {
        var h = await AttentionControllerTests.NewAsync();
        var done = await SeedAsync(h, "done", Day(0));
        var shelved = await SeedAsync(h, "shelved", Day(0));
        var deferred = new EfHatchStatus { Name = "someday", SortOrder = 90, IsDeferred = true };
        h.Db.Add(deferred);
        await h.Db.SaveChangesAsync();
        done.Parked.StatusId = h.Done;
        shelved.Parked.StatusId = deferred.Id;
        await h.Db.SaveChangesAsync();

        Assert.Empty((await BallotAsync(h)).Questions);
    }

    // ---- Where it sorts ----

    [Fact]
    public async Task TheCards_SitWithTheSplitCards_AfterWhatHoldsWork_AndBeforeTheLookBacks_OldestFirst()
    {
        var h = await AttentionControllerTests.NewAsync();
        await SeedAsync(h, "day yesterday", Day(-1));
        await SeedAsync(h, "day three days ago", Day(-3));
        var split = await SeedAsync(h, "marked two days ago", null);
        split.Parked.SplitUnseenAt = Day(-2);
        var closed = await h.FileAsync("task", "closed", h.Done);
        var lookBack = await h.AskAsync(closed, "a look back", at: Now.AddDays(-9));
        lookBack.Level = QuestionLevels.MergeName;
        var open = await h.FileAsync("task", "open", h.Todo);
        await h.AskAsync(open, "holds work", at: Now);
        await h.Db.SaveChangesAsync();

        var ballot = await BallotAsync(h);

        Assert.Equal(
            ["holds work", "day three days ago", "marked two days ago", "day yesterday", "a look back"],
            ballot.Questions.Select(q => q.Question.Body));
    }

    [Fact]
    public async Task ATicketThatIsBoth_IsOneCard_WithBothMarks_AndCountsOnce()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));
        s.Parked.SplitUnseenAt = Now;
        await h.Db.SaveChangesAsync();

        var card = Assert.Single((await BallotAsync(h)).Questions);

        Assert.NotNull(card.Split);
        Assert.NotNull(card.LookAgain);
        Assert.Equal(1, (await h.Attention.GetAttention(default)).Value!.ParkedOnBallot);
    }

    [Fact]
    public async Task AKeysAnswer_LeavesTheSplitCard_AndDropsTheDay()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));
        s.Parked.SplitUnseenAt = Now;
        await h.Db.SaveChangesAsync();

        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Parked.Id, s.Question.Id, "a guess", new AnsweringActor("a-session", ActorKind.Key), null, default);

        var card = Assert.Single((await BallotAsync(h)).Questions);
        Assert.NotNull(card.Split);
        Assert.Null(card.LookAgain);
    }

    // ---- What it counts towards ----

    [Fact]
    public async Task OnlyTheBallotsRowCountsIt()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", null);
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.DecisionsLimit = 1;
        await h.Db.SaveChangesAsync();

        var without = await OtherCountsAsync(h);
        Assert.Equal(0, (await h.Attention.GetAttention(default)).Value!.ParkedOnBallot);

        s.Parked.LookAgainOn = Day(0);
        await h.Db.SaveChangesAsync();

        var attention = (await h.Attention.GetAttention(default)).Value!;
        Assert.Equal(1, attention.ParkedOnBallot);
        Assert.Empty(attention.Questions);
        Assert.Equal(without, await OtherCountsAsync(h));

        var items = (await h.Waiting.ReadAsync(false, [], default)).Items;
        Assert.DoesNotContain(items, i => i.Key == Key(s.Parked));

        var tree = await PriorityTree.ForAsync(h.Db, h.Actors, default, ignoreFilters: true);
        Assert.Equal(0, Assert.Single((await DecisionsOwed.ReadAsync(h.Db, tree, default)).Values).Owed);

        var goose = await new QuestionsWaitingCheck(h.Db, Options.Create(new HatchOptions()), h.Time, h.Actors).RunAsync(default);
        Assert.StartsWith("0 waiting questions", goose.Looked);
    }

    [Fact]
    public async Task TheQuestionClock_StaysStill()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.QuestionClockEasyMinutes = 1;
        project.QuestionClockHardMinutes = 1;
        project.QuestionClockLevel = QuestionLevels.BuildName;
        project.QuestionClockHardLevel = QuestionLevels.BuildName;
        s.Question.Undo = "easy";
        s.Question.Options = Questions.WriteOptions([new QuestionOptionDto("yes", null, true), new QuestionOptionDto("no")]);
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromDays(30));

        await new QuestionSettleJob(h.Db, h.Time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default);

        using var db = Fresh(h);
        Assert.Null((await db.Comments.AsNoTracking().SingleAsync(c => c.Id == s.Question.Id)).SettledAt);
    }

    // ---- Later, from two browsers ----

    [Fact]
    public async Task PressingLaterTwice_WritesOneEvent()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", Day(0));
        var on = IssueMoment.Format(Day(7), false)!;

        for (var press = 0; press < 2; press++)
        {
            using var request = Fresh(h);
            var controller = new IssueLookAgainController(
                request, h.Actors, TestClaims.With(), new StubCallerIdentity { Local = new Actor(ActorKind.Person, Guid.NewGuid(), "Ada") }, h.Time);
            Assert.Null((await controller.PutIssueLookAgain(Key(s.Parked), new LookAgainRequest(on), default)).Result);
        }

        using var db = Fresh(h);
        Assert.Equal(1, await db.IssueEvents.CountAsync(e => e.IssueId == s.Parked.Id && e.Kind == EfHatchIssueEvent.LookAgainChanged));
    }

    // ---- Seeding ----

    private sealed record Seeded(EfHatchIssue Parked, EfHatchComment Question);

    /// <summary>A parked epic with its question and, where given, a day to look again.</summary>
    private static async Task<Seeded> SeedAsync(
        AttentionControllerTests.Harness h, string body, DateTimeOffset? day, DateTimeOffset? parkedAt = null)
    {
        var parked = await h.FileAsync("epic", $"parked: {body}", h.Todo);
        parked.CreatedAt = (parkedAt ?? Now).AddDays(-1);
        var question = await h.AskAsync(parked, body);
        PriorityWrites.Stage(parked, PriorityLevels.Paused, null, "Ada", parkedAt ?? Now);
        parked.WaitsForQuestionId = question.Id;
        parked.LookAgainOn = day;
        await h.Db.SaveChangesAsync();
        return new Seeded(parked, question);
    }

    /// <summary>The health strip and where the time went, as JSON, so a change in either shows.</summary>
    private static async Task<string> OtherCountsAsync(AttentionControllerTests.Harness h)
    {
        var claims = TestClaims.With();
        var dispatch = new Dispatch(h.Db, h.Actors, claims, h.Time, h.Keys, h.Sessions);
        var auth = Options.Create(h.Auth);
        var health = new BoardHealthController(
            h.Db, h.Actors, h.RunnerList, dispatch, h.Time, new ColumnNormals(), new WaitHistory(), h.Caller, auth, h.Keys,
            new RunnerStateLog(h.RunnerList), h.Sessions);
        var split = new TimeSplitController(h.Db, h.Actors, dispatch, new RunnerStateLog(h.RunnerList), h.Keys, h.Time);

        var strip = (await health.GetBoardHealth(null, null, default)).Value!;
        var time = (await split.GetTimeSplit(null, null, null, null, default)).Value!;
        return JsonSerializer.Serialize(new { strip, time });
    }

    private static HatchContext Fresh(AttentionControllerTests.Harness h) => new(h.Options);

    private static Task<BallotDto> BallotAsync(AttentionControllerTests.Harness h) =>
        Ballot.BuildAsync(h.Db, h.Actors, h.Time, [], default);
}
