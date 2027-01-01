using System.Reflection;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A split a session made that no person has seen: which split marks it, that its question is on the Ballot though
/// the ticket is parked, what clears the mark, and that nothing but the Ballot and its row counts it.
/// </summary>
public class SplitUnseenTests
{
    private static readonly DateTimeOffset Now = AttentionControllerTests.Now;

    private static string Key(EfHatchIssue issue) => AttentionControllerTests.Key(issue);

    // ---- What marks ----

    [Fact]
    public async Task ASplitByAKey_MarksTheNewEpic_AndKeepsHowManyMoved()
    {
        var h = await AttentionControllerTests.NewAsync();
        var (epic, blocked) = await EpicAsync(h);
        ClaimFor(epic, "a-session");
        await h.Db.SaveChangesAsync();

        var result = await SplitAsync(h, epic, blocked, AKey());

        using var db = Fresh(h);
        var made = await ByKeyAsync(db, result.NewKey);
        Assert.Equal(Now, made.SplitUnseenAt);
        Assert.True(made.PrioritySetBySplit);
        Assert.Null(made.PrioritySetBy);
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == epic.Id);
        Assert.Equal((null, false), (original.SplitUnseenAt, original.PrioritySetBySplit));

        var payloads = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == made.Id && e.Kind == EfHatchIssueEvent.SplitOff).Select(e => e.Payload!).ToListAsync();
        var payload = JsonDocument.Parse(Assert.Single(payloads)).RootElement;
        Assert.Equal(("new", 1), (payload.GetProperty("role").GetString(), payload.GetProperty("setAside").GetInt32()));
    }

    [Fact]
    public async Task ASplitByAPerson_SetsNoMark()
    {
        var h = await AttentionControllerTests.NewAsync();
        var (epic, blocked) = await EpicAsync(h);

        var result = await SplitAsync(h, epic, blocked, new StubCallerIdentity { Local = APerson() });

        using var db = Fresh(h);
        var made = await ByKeyAsync(db, result.NewKey);
        Assert.Equal((null, false), (made.SplitUnseenAt, made.PrioritySetBySplit));
    }

    // ---- The card ----

    [Fact]
    public async Task AMarkedQuestion_IsOnTheBallot_ThoughItsTicketIsParked_AndSaysWhoParkedWhat()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?", setAside: 3);

        var ballot = await BallotAsync(h);

        var card = Assert.Single(ballot.Questions);
        Assert.Equal("which way?", card.Question.Body);
        Assert.Equal(new BallotSplitDto(Key(s.Marked), Key(s.From), "a-session", 3), card.Split);
        // Drawn in the list by issue too, on its own ticket.
        var node = Assert.Single(ballot.Roots);
        Assert.Equal(Key(s.Marked), node.Key);
        Assert.Equal(s.Question.Id, Assert.Single(node.Questions).Id);
    }

    [Fact]
    public async Task AnUnmarkedParkedQuestion_IsStillOffTheBallot()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        s.Marked.SplitUnseenAt = null;
        await h.Db.SaveChangesAsync();

        Assert.Empty((await BallotAsync(h)).Questions);
    }

    [Fact]
    public async Task TheCards_ComeAfterTheQuestionsThatHoldWork_AndBeforeTheLookBacks()
    {
        var h = await AttentionControllerTests.NewAsync();
        var later = await SeedAsync(h, "marked later", markedAt: Now.AddHours(-1));
        var earlier = await SeedAsync(h, "marked earlier", markedAt: Now.AddHours(-2));

        var closed = await h.FileAsync("task", "closed", h.Done);
        var lookBack = await h.AskAsync(closed, "a look back", at: Now.AddDays(-9));
        lookBack.Level = QuestionLevels.MergeName;
        var open = await h.FileAsync("task", "open", h.Todo);
        await h.AskAsync(open, "holds work", at: Now);
        await h.Db.SaveChangesAsync();

        var ballot = await BallotAsync(h);

        Assert.Equal(["holds work", "marked earlier", "marked later", "a look back"], ballot.Questions.Select(q => q.Question.Body));
        Assert.Null(ballot.Questions[0].Split);
        Assert.Null(ballot.Questions[3].Split);
        Assert.NotEqual(later.Question.Id, earlier.Question.Id);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheOriginal_GetsNoKeyForIt()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        s.From.ProjectId = await h.AddProjectAsync("HID");
        await h.Db.SaveChangesAsync();

        var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var ballot = await Ballot.BuildAsync(scoped, h.Actors, h.Time, [], default);

        var card = Assert.Single(ballot.Questions);
        Assert.Equal(Key(s.Marked), card.Split!.Key);
        Assert.Null(card.Split.FromKey);
    }

    [Fact]
    public async Task TheProjectFilter_NarrowsTheCards()
    {
        var h = await AttentionControllerTests.NewAsync();
        await SeedAsync(h, "which way?");
        var other = await h.AddProjectAsync("OPS");

        Assert.Empty((await Ballot.BuildAsync(h.Db, h.Actors, h.Time, [other], default)).Questions);
        Assert.Single((await Ballot.BuildAsync(h.Db, h.Actors, h.Time, [h.ProjectId], default)).Questions);
    }

    // ---- What clears it ----

    [Fact]
    public async Task APersonsAnswer_ClearsTheMark_AndLeavesThePause()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");

        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Marked.Id, s.Question.Id, "this way", new AnsweringActor("Ada", ActorKind.Person), null, default);

        using var db = Fresh(h);
        var marked = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == s.Marked.Id);
        Assert.Equal((null, PriorityLevels.Paused), (marked.SplitUnseenAt, marked.Priority));
        Assert.Empty((await BallotAsync(h)).Questions);
    }

    [Fact]
    public async Task AKeysAnswer_LeavesTheCard()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");

        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Marked.Id, s.Question.Id, "a guess", new AnsweringActor("a-session", ActorKind.Key), null, default);

        var card = Assert.Single((await BallotAsync(h)).Questions);
        Assert.NotNull(card.Split);
        Assert.Equal("a guess", Assert.Single(card.Question.Answers).Body);
    }

    [Fact]
    public async Task AKeysAnswerThatMakesALookBack_IsStillDrawnAndOrderedAsACard()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        s.Question.Level = QuestionLevels.MergeName;
        await h.Db.SaveChangesAsync();
        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Marked.Id, s.Question.Id, "a guess", new AnsweringActor("a-session", ActorKind.Key), null, default);
        var open = await h.FileAsync("task", "open", h.Todo);
        var closed = await h.FileAsync("task", "closed", h.Done);
        var lookBack = await h.AskAsync(closed, "a look back", at: Now.AddDays(-9));
        lookBack.Level = QuestionLevels.MergeName;
        await h.AskAsync(open, "holds work");
        await h.Db.SaveChangesAsync();

        var ballot = await BallotAsync(h);

        Assert.Equal(["holds work", "which way?", "a look back"], ballot.Questions.Select(q => q.Question.Body));
        Assert.NotNull(ballot.Questions[1].Split);
        Assert.Null(ballot.Questions[1].IssueStatus);
    }

    [Fact]
    public async Task APersonLiftingThePause_ClearsTheMark_AndTheQuestionWaitsInTheOrdinaryWay()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");

        Assert.True(PriorityWrites.Stage(s.Marked, null, null, "Ada", Now));
        await h.Db.SaveChangesAsync();

        Assert.Null(s.Marked.SplitUnseenAt);
        Assert.False(s.Marked.PrioritySetBySplit);
        var card = Assert.Single((await BallotAsync(h)).Questions);
        Assert.Null(card.Split);
    }

    [Fact]
    public async Task ABulkPriorityEdit_ClearsTheMark()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        var person = APerson();
        h.Actors.Me = person;
        h.Actors.Live.Add(person);
        var issues = new IssuesController(
            h.Db, new RankService(h.Db), h.Actors, TestClaims.With(), new StubCallerIdentity { Local = person }, h.Time,
            new ProjectAccess(h.Db, h.Actors));

        await issues.BulkEdit(new IssueBulkEditRequest([Key(s.Marked)], Priority: PriorityLevels.OwnName(null)), default);

        using var db = Fresh(h);
        var marked = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == s.Marked.Id);
        Assert.Equal((null, null, false), (marked.Priority, marked.SplitUnseenAt, marked.PrioritySetBySplit));
    }

    [Fact]
    public async Task OverturningASessionsAnswer_ClearsTheMark()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        s.Question.Level = QuestionLevels.BuildName;
        await h.Db.SaveChangesAsync();
        await new QuestionAnswers(h.Db, h.Time).WriteAsync(
            s.Marked.Id, s.Question.Id, "a guess", new AnsweringActor("a-session", ActorKind.Key), null, default);
        var overturn = new QuestionOverturnController(
            h.Db, new RankService(h.Db), new StubCallerIdentity { Local = APerson() }, h.Time);

        var result = await overturn.Overturn(Key(s.Marked), s.Question.Id, new QuestionOverturnRequest("the other way"), default);

        Assert.IsType<OkObjectResult>(result.Result);
        using var db = Fresh(h);
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == s.Marked.Id)).SplitUnseenAt);
    }

    // ---- Leave it parked ----

    [Fact]
    public async Task LeavingItParked_ClearsTheMark_LeavesTheQuestionOpen_AndASecondPressWritesNothing()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");

        // Two browsers: a context each.
        for (var press = 0; press < 2; press++)
        {
            using var request = Fresh(h);
            var seen = new IssueSplitSeenController(request, new StubCallerIdentity { Local = APerson() }, h.Time);
            Assert.IsType<NoContentResult>(await seen.PostSeen(Key(s.Marked), default));
        }

        using var db = Fresh(h);
        var marked = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == s.Marked.Id);
        Assert.Equal((null, PriorityLevels.Paused), (marked.SplitUnseenAt, marked.Priority));
        // A person seeing the split does not lift the pause, so it still crosses project lines.
        Assert.True(marked.PrioritySetBySplit);
        Assert.Equal(1, await db.IssueEvents.CountAsync(e => e.IssueId == s.Marked.Id && e.Kind == EfHatchIssueEvent.SplitSeen));
        Assert.False(await db.Comments.AnyAsync(c => c.AnswersId == s.Question.Id));
        Assert.Empty((await BallotAsync(h)).Questions);
    }

    [Fact]
    public async Task LeavingItParked_OnNoSuchTicket_Is404()
    {
        var h = await AttentionControllerTests.NewAsync();
        var seen = new IssueSplitSeenController(h.Db, new StubCallerIdentity { Local = APerson() }, h.Time);

        Assert.IsType<NotFoundResult>(await seen.PostSeen("AER-999", default));
    }

    [Fact]
    public async Task AKey_PressingLeaveItParked_IsRefused()
    {
        var method = typeof(IssueSplitSeenController).GetMethod(nameof(IssueSplitSeenController.PostSeen))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>()!;
        Assert.False(attribute.AcceptKey);
        Assert.Null(typeof(IssueSplitSeenController).GetCustomAttribute<RequireRoleAttribute>());

        var key = new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "Claude", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("hatch_ak_secret"), CreatedAt = Now,
        };
        var context = new DefaultHttpContext();
        context.SetApiKey(key);
        var options = Options.Create(new AuthOptions { Enabled = true });
        var caller = new CallerIdentity(
            new HttpContextAccessor { HttpContext = context }, new StubAuthService(null), options, new StubSiteSettings());
        var gate = new RoleGate(caller, options, NullLogger<RoleGate>.Instance);

        var verdict = await gate.EvaluateAsync("POST", "/api/issues/AER-1/split/seen", null, attribute.Minimum, attribute.AcceptKey, default);

        Assert.False(verdict.IsAllowed);
        Assert.Equal(RoleDecision.KeyNotAccepted, verdict.Reason);
    }

    // ---- What it counts towards ----

    [Fact]
    public async Task OnlyTheBallotsRowCountsIt()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.DecisionsLimit = 1;
        await h.Db.SaveChangesAsync();

        var attention = (await h.Attention.GetAttention(default)).Value!;
        Assert.Equal(1, attention.ParkedOnBallot);
        Assert.Empty(attention.Questions);

        // The unparked original is stuck here for want of a playbook; nothing lists the parked one.
        var items = (await h.Waiting.ReadAsync(false, [], default)).Items;
        Assert.DoesNotContain(items, i => i.Key == Key(s.Marked));
        Assert.DoesNotContain(items, i => i.Kind is WaitingKinds.QuestionOptions or WaitingKinds.QuestionProse);

        var tree = await PriorityTree.ForAsync(h.Db, h.Actors, default, ignoreFilters: true);
        Assert.Equal(0, Assert.Single((await DecisionsOwed.ReadAsync(h.Db, tree, default)).Values).Owed);
    }

    [Fact]
    public async Task AQuestionWhoseTicketIsNotParked_IsNotCountedTwice()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        s.Marked.Priority = null;
        await h.Db.SaveChangesAsync();

        var attention = (await h.Attention.GetAttention(default)).Value!;

        Assert.Equal(0, attention.ParkedOnBallot);
        Assert.Single(attention.Questions);
        Assert.Null(Assert.Single((await BallotAsync(h)).Questions).Split);
    }

    [Fact]
    public async Task TheQuestion_DoesNotSettle_WhileMarked()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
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

    // ---- A cut ----

    [Fact]
    public async Task ACard_ForASplitThatCutATicket_SaysWhatWasCut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        await SayCutAsync(h, s, s.From.Id);

        var card = Assert.Single((await BallotAsync(h)).Questions);

        Assert.Equal(new BallotCutDto(Key(s.From), 2, 5, "the page works without it", 91), card.Split!.Cut);
    }

    [Fact]
    public async Task ACutTicketTheReaderCannotSee_IsNotSaid()
    {
        var h = await AttentionControllerTests.NewAsync();
        var s = await SeedAsync(h, "which way?");
        var hidden = await h.FileAsync("story", "somewhere else", h.Todo);
        hidden.ProjectId = await h.AddProjectAsync("HID");
        await h.Db.SaveChangesAsync();
        await SayCutAsync(h, s, hidden.Id);

        var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var card = Assert.Single((await Ballot.BuildAsync(scoped, h.Actors, h.Time, [], default)).Questions);

        Assert.Null(card.Split!.Cut);
        Assert.Equal(Key(s.From), card.Split.FromKey);
    }

    /// <summary>The newest <c>new</c> event of the parked ticket, saying a ticket was cut.</summary>
    private static async Task SayCutAsync(AttentionControllerTests.Harness h, Seeded s, long cutId)
    {
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = s.Marked.Id,
            Actor = "a-session",
            Kind = EfHatchIssueEvent.SplitOff,
            Payload = JsonSerializer.Serialize(new
            {
                role = "new", from = Key(s.From), to = Key(s.Marked), setAside = 1,
                cutId, criteriaMoved = 2, criteriaTotal = 5, standsAlone = "the page works without it", commentId = 91,
            }),
            At = Now,
        });
        await h.Db.SaveChangesAsync();
    }

    // ---- Seeding ----

    private sealed record Seeded(EfHatchIssue From, EfHatchIssue Marked, EfHatchComment Question);

    /// <summary>A parked epic a session split off, with its question, as the split leaves it.</summary>
    private static async Task<Seeded> SeedAsync(
        AttentionControllerTests.Harness h, string body, DateTimeOffset? markedAt = null, int setAside = 1)
    {
        var from = await h.FileAsync("epic", $"original of {body}", h.Todo);
        var marked = await h.FileAsync("epic", $"parked: {body}", h.Todo);
        var question = await h.AskAsync(marked, body);
        marked.FiledFromId = from.Id;
        marked.Priority = PriorityLevels.Paused;
        marked.WaitsForQuestionId = question.Id;
        marked.SplitUnseenAt = markedAt ?? Now;
        marked.PrioritySetBySplit = true;
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = marked.Id,
            Actor = "a-session",
            Kind = EfHatchIssueEvent.SplitOff,
            Payload = JsonSerializer.Serialize(new { role = "new", from = Key(from), to = Key(marked), setAside }),
            At = Now,
        });
        await h.Db.SaveChangesAsync();
        return new Seeded(from, marked, question);
    }

    private static async Task<(EfHatchIssue Epic, EfHatchIssue Blocked)> EpicAsync(AttentionControllerTests.Harness h)
    {
        var epic = await h.FileAsync("epic", "Payments", h.Todo);
        await h.FileAsync("story", "done", h.Done, parentId: epic.Id);
        var blocked = await h.FileAsync("story", "the charge", h.Todo, parentId: epic.Id);
        // The seeding above numbers issues itself, so the project's next number is moved past them.
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).NextIssueNumber = 100;
        await h.Db.SaveChangesAsync();
        return (epic, blocked);
    }

    private static async Task<SplitResultDto> SplitAsync(
        AttentionControllerTests.Harness h, EfHatchIssue epic, EfHatchIssue blocked, ICallerIdentity caller)
    {
        var claims = TestClaims.With();
        var dispatch = new Dispatch(h.Db, h.Actors, claims, h.Time);
        var plan = (await new IssueSplitController(h.Db, h.Actors, claims, dispatch, h.Time)
            .GetSplit(Key(epic), [Key(blocked)], null, default)).Value!;
        var write = new IssueSplitWriteController(h.Db, h.Actors, claims, dispatch, new RankService(h.Db), caller, h.Time);

        var result = await write.PostSplit(
            Key(epic), new SplitRequest([Key(blocked)], null, null, "which one?", null, plan.Stamp, null, false), default);

        return Assert.IsType<SplitResultDto>(Assert.IsType<CreatedResult>(result.Result).Value);
    }

    private static StubCallerIdentity AKey() => new()
    {
        ApiKey = new EfApiKey { Id = Guid.NewGuid(), Name = "a-session", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("hatch_ak_secret"), CreatedAt = Now },
    };

    private static Actor APerson() => new(ActorKind.Person, Guid.NewGuid(), "Ada");

    /// <summary>A live claim on <paramref name="issue"/>, held by <paramref name="by"/> - the gate <see cref="IssueSplitWriteController"/> asks a key for.</summary>
    private static void ClaimFor(EfHatchIssue issue, string by)
    {
        issue.ClaimToken = Guid.NewGuid();
        issue.ClaimedBy = by;
        issue.ClaimRunner = "runner-1";
        issue.ClaimedAt = Now;
        issue.ClaimHeartbeatAt = Now;
    }

    private static HatchContext Fresh(AttentionControllerTests.Harness h) => new(h.Options);

    private static Task<BallotDto> BallotAsync(AttentionControllerTests.Harness h) =>
        Ballot.BuildAsync(h.Db, h.Actors, h.Time, [], default);

    private static async Task<EfHatchIssue> ByKeyAsync(HatchContext db, string key)
    {
        IssueKey.TryParse(key, out _, out var number);
        return await db.Issues.AsNoTracking().SingleAsync(i => i.Number == number);
    }
}
