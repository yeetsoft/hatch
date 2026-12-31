using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The board's question about human work: asked when enough runners have recused from one ticket in one
/// column, never twice in a column, and acting on its answer as the person who gave it - on the ticket, through
/// the API or by a press in chat. The clock is fake and moved between steps.
/// </summary>
public class HumanWorkAskTests
{
    // ---- When it asks ----

    [Fact]
    public async Task ThreeRunnersRecusing_AskOnce_QuotingEachOne_AndHoldTheTicket()
    {
        var h = await NewAsync();

        await h.RecuseAsync("alpha", "needs an outside account");
        await h.RecuseAsync("bravo", "needs an outside account");
        Assert.Empty(await h.AsksAsync());

        await h.RecuseAsync("charlie", null);

        var ask = Assert.Single(await h.AsksAsync());
        Assert.Equal(("Hatch", null, QuestionLevels.HoldName), (ask.Author, ask.AuthorKind, ask.Level));
        Assert.Equal((EfHatchComment.OnAnswerHumanWork, 0), (ask.OnAnswer, ask.OnAnswerOption));
        // Graded easy to undo, so the project's easy wait applies and the board settles it when that passes.
        Assert.Equal(QuestionUndo.Easy, ask.Undo);
        // Written by the third recusal, a minute before the harness moved the clock on.
        Assert.Equal(h.Now().AddMinutes(-1), ask.CreatedAt);
        Assert.Contains("\n- alpha: needs an outside account", ask.Body);
        Assert.Contains("\n- bravo: needs an outside account", ask.Body);
        Assert.Contains("\n- charlie: no reason given", ask.Body);
        Assert.DoesNotContain("a person", ask.Body);

        var options = Questions.ReadOptions(ask.Options)!;
        Assert.Equal(["Make it human work", "Leave it to runners"], options.Select(o => o.Label));
        Assert.Equal([true, false], options.Select(o => o.Recommended));

        var asked = await h.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Asked);
        Assert.Equal("Hatch", asked.Actor);

        // Held from every runner until somebody answers.
        var tree = await PriorityTree.ForAsync(h.Db, h.Actors, default);
        Assert.Equal((QuestionLevels.HoldName, 1, (string?)null), tree.EffectiveQuestion(h.IssueId));

        // And said in both question rooms, under the question's own subject.
        var messages = await h.Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal($"comment:{ask.Id}", m.Subject));
    }

    [Fact]
    public async Task AFourthRecusal_DoesNotAskAgain()
    {
        var h = await NewAsync();
        foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await h.RecuseAsync(runner, "no");

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.RecuseAsync("delta", "no");

        Assert.Single(await h.AsksAsync());
    }

    [Fact]
    public async Task APersonLiftingARecusal_AndARunnerAddingAnother_DoesNotAskAgain()
    {
        var h = await NewAsync();
        foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await h.RecuseAsync(runner, "no");

        h.Time.Advance(TimeSpan.FromMinutes(5));
        h.AsPerson("Ada");
        Assert.NotNull((await h.Omissions.DeleteOmittedRunner(h.Key, "alpha", default)).Value);
        await h.RecuseAsync("delta", "no");

        Assert.Single(await h.AsksAsync());
        Assert.Equal(3, await h.Db.RunnerOmissions.CountAsync());
    }

    [Fact]
    public async Task OmissionsMadeByAPerson_AreNotRecusals_AndDoNotAsk()
    {
        var h = await NewAsync();
        h.AsPerson("Ada");

        foreach (var runner in new[] { "alpha", "bravo", "charlie" })
            Assert.NotNull((await h.Omissions.PutOmittedRunner(h.Key, runner, new OmitRunnerRequest("no"), default)).Value);

        Assert.Empty(await h.AsksAsync());
    }

    [Fact]
    public async Task ATicketThatIsAlreadyHumanWork_IsNotAskedAbout()
    {
        var h = await NewAsync();
        var issue = await h.Db.Issues.SingleAsync(i => i.Id == h.IssueId);
        issue.HumanWork = true;
        await h.Db.SaveChangesAsync();

        foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await h.RecuseAsync(runner, "no");

        Assert.Empty(await h.AsksAsync());
    }

    [Fact]
    public async Task ATicketThatIsHumanWorkThroughAnAncestor_IsNotAskedAbout()
    {
        var h = await NewAsync();
        var parent = new EfHatchIssue
        {
            ProjectId = h.ProjectId, Number = 2, Type = "epic", Title = "Parent", Description = "", HumanWork = true,
            StatusId = (await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).StatusId, Rank = 2048,
            CreatedBy = "operator", CreatedAt = h.Now(), UpdatedAt = h.Now(),
        };
        h.Db.Issues.Add(parent);
        await h.Db.SaveChangesAsync();
        (await h.Db.Issues.SingleAsync(i => i.Id == h.IssueId)).ParentId = parent.Id;
        await h.Db.SaveChangesAsync();

        foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await h.RecuseAsync(runner, "no");

        Assert.Empty(await h.AsksAsync());
    }

    [Fact]
    public async Task AfterTheTicketChangesColumn_AndThreeNewRecusalsStand_TheBoardAsksAgain()
    {
        var h = await NewAsync();
        foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await h.RecuseAsync(runner, "no");
        Assert.Single(await h.AsksAsync());

        // A person answers, and moves the ticket on; the move ends every recusal.
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.AnswerOnTicketAsync(h.Ask().Id, "Leave it to runners");
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.MoveAsync(h.Review);
        Assert.Empty(await h.Db.RunnerOmissions.ToListAsync());

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.RecuseAsync("alpha", "still no");
        await h.RecuseAsync("bravo", "still no");
        Assert.Single(await h.AsksAsync());
        await h.RecuseAsync("charlie", "still no");

        var asks = await h.AsksAsync();
        Assert.Equal(2, asks.Count);
        Assert.Equal(h.Now().AddMinutes(-1), asks[1].CreatedAt);
        Assert.Contains("\n- alpha: still no", asks[1].Body);
    }

    [Fact]
    public async Task ZeroTurnsTheQuestionOff_AndANegativeValueFallsBackToThree()
    {
        var off = await NewAsync(threshold: 0);
        foreach (var runner in new[] { "alpha", "bravo", "charlie", "delta" }) await off.RecuseAsync(runner, "no");
        Assert.Empty(await off.AsksAsync());

        Assert.Equal(0, TestClaims.With(humanWorkAskAfterRecusals: 0).HumanWorkAskAfterRecusals);
        Assert.Equal(3, TestClaims.With(humanWorkAskAfterRecusals: -1).HumanWorkAskAfterRecusals);
        Assert.Equal(3, new IssueClaims(Options.Create(new HatchOptions())).HumanWorkAskAfterRecusals);
        Assert.Equal(5, TestClaims.With(humanWorkAskAfterRecusals: 5).HumanWorkAskAfterRecusals);

        var two = await NewAsync(threshold: 2);
        await two.RecuseAsync("alpha", "no");
        Assert.Empty(await two.AsksAsync());
        await two.RecuseAsync("bravo", "no");
        Assert.Single(await two.AsksAsync());
    }

    // ---- What the answer does ----

    [Fact]
    public async Task MakingItHumanWork_OnTheTicket_SetsTheFlag_AsThePersonWhoAnswered()
    {
        var h = await NewAsync();
        await h.AskAsync();
        h.Time.Advance(TimeSpan.FromMinutes(10));

        await h.AnswerOnTicketAsync(h.Ask().Id, "Make it human work");

        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId);
        Assert.True(issue.HumanWork);
        Assert.Equal(h.Now(), issue.UpdatedAt);
        var changed = await h.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged);
        Assert.Equal(("Ada", h.Now()), (changed.Actor, changed.At));
        using var payload = JsonDocument.Parse(changed.Payload!);
        Assert.Equal("inherit", payload.RootElement.GetProperty("from").GetString());
        Assert.Equal("human", payload.RootElement.GetProperty("to").GetString());
    }

    [Fact]
    public async Task APressInChat_ForALinkedPerson_SetsTheFlag_AsThem()
    {
        var h = await NewAsync();
        await h.AskAsync();
        var ask = h.Ask();

        var outcome = await h.PressAsync(ask.Id, place: 0);

        Assert.Equal((PressCase.Answered, AnswerEffect.HumanWorkSet), (outcome.Case, outcome.Effect));
        Assert.True((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
        Assert.Equal("Ada", (await h.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged)).Actor);
        Assert.Equal("Ada", (await h.Db.Comments.SingleAsync(c => c.AnswersId == ask.Id)).Author);

        var reply = QuestionPressReplyContent.Build(new ChatLinks(Options.Create(new HatchOptions())), outcome);
        Assert.Equal("Marked as human work", reply!.Title);
    }

    [Fact]
    public async Task APressByAPersonWhoMayNotSetHumanWork_AnswersAndSetsNothing_AndSaysSo()
    {
        var h = await NewAsync(personRole: PersonRole.Pending);
        await h.AskAsync();

        var outcome = await h.PressAsync(h.Ask().Id, place: 0);

        Assert.Equal((PressCase.Answered, AnswerEffect.NotPermitted), (outcome.Case, outcome.Effect));
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
        Assert.Empty(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
        Assert.Single(await h.Db.Comments.Where(c => c.AnswersId == h.Ask().Id).ToListAsync());
        Assert.NotNull(QuestionPressReplyContent.Build(new ChatLinks(Options.Create(new HatchOptions())), outcome));
    }

    [Fact]
    public async Task AKeysAnswer_SetsNothing()
    {
        var h = await NewAsync();
        await h.AskAsync();
        h.AsKey("runner-1");

        Assert.NotNull((await h.Thread.AddComment(h.Key, new CommentCreateRequest("Make it human work", "answer", h.Ask().Id), default)).Value);

        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
        Assert.Empty(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
    }

    [Fact]
    public async Task AKeepAfterTheBoardSettled_SetsNothing_EvenWhereAPersonSetAgentSince()
    {
        var h = await NewAsync();
        await h.AskAsync();
        var ask = h.Ask();

        // The board settled it and marked the ticket; then a person gave it back to the agents.
        var question = await h.Db.Comments.SingleAsync(c => c.Id == ask.Id);
        question.Level = QuestionLevels.BuildName;
        question.SettledAt = h.Now();
        question.SettledOn = HumanWorkAsks.MakeHumanWork;
        var issue = await h.Db.Issues.SingleAsync(i => i.Id == h.IssueId);
        issue.HumanWork = false;
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();
        h.Time.Advance(TimeSpan.FromMinutes(10));

        await h.AnswerOnTicketAsync(ask.Id, HumanWorkAsks.MakeHumanWork);

        Assert.False((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
        Assert.Empty(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
        Assert.Single(await h.Db.Comments.Where(c => c.AnswersId == ask.Id).ToListAsync());
    }

    [Fact]
    public async Task LeavingItToRunners_ReleasesTheHold_AndChangesNothingElse()
    {
        var h = await NewAsync();
        await h.AskAsync();
        var before = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId);
        h.Time.Advance(TimeSpan.FromMinutes(10));

        await h.AnswerOnTicketAsync(h.Ask().Id, "Leave it to runners");

        var after = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId);
        Assert.Equal((before.HumanWork, before.StatusId, before.UpdatedAt), (after.HumanWork, after.StatusId, after.UpdatedAt));
        Assert.Empty(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
        Assert.Equal(3, await h.Db.RunnerOmissions.CountAsync());

        var tree = await PriorityTree.ForAsync(h.Db, h.Actors, default);
        Assert.Null(tree.EffectiveQuestion(h.IssueId));
    }

    [Fact]
    public async Task OnlyTheFirstAnswer_Acts_AndOnlyTheStoredOption()
    {
        var h = await NewAsync();
        await h.AskAsync();

        await h.AnswerOnTicketAsync(h.Ask().Id, "Leave it to runners");
        await h.AnswerOnTicketAsync(h.Ask().Id, "Make it human work");

        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
    }

    [Fact]
    public async Task AnAnswerInOtherWords_SetsNothing()
    {
        var h = await NewAsync();
        await h.AskAsync();

        await h.AnswerOnTicketAsync(h.Ask().Id, "make it human work");

        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
    }

    [Fact]
    public async Task AQuestionPostedThroughTheApi_CarriesNoStoredAction()
    {
        var h = await NewAsync();
        h.AsPerson("Ada");

        var result = await h.Thread.AddComment(
            h.Key, new CommentCreateRequest("Which?", "question", Options: [new("Make it human work"), new("Leave it to runners")]), default);
        var posted = result.Result is CreatedAtActionResult created ? (CommentDto)created.Value! : result.Value!;

        var stored = await h.Db.Comments.SingleAsync(c => c.Id == posted.Id);
        Assert.Equal((null, null), (stored.OnAnswer, stored.OnAnswerOption));

        await h.AnswerOnTicketAsync(posted.Id, "Make it human work");
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == h.IssueId)).HumanWork);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Start = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static async Task<Harness> NewAsync(int threshold = 3, PersonRole personRole = PersonRole.User)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var appDb = RosterSeed.NewAppDb();

        // The world a press needs: a project, a workspace with two question rooms, a linked person, one issue.
        var world = await PressWorld.SeedAsync(db, appDb, personName: "Ada");
        var person = await appDb.People.SingleAsync();
        person.Role = personRole;
        await appDb.SaveChangesAsync();

        // Its own question is not the one under test.
        db.Comments.RemoveRange(await db.Comments.ToListAsync());
        db.ChatMessages.RemoveRange(await db.ChatMessages.IgnoreQueryFilters().ToListAsync());
        await db.SaveChangesAsync();

        var review = new EfHatchStatus { Name = "In Review", SortOrder = 30 };
        db.Statuses.Add(review);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var time = new FakeTimeProvider(Start);
        var caller = new StubCaller { Person = person };
        var actors = new StubActorDirectory();
        var claims = TestClaims.With(humanWorkAskAfterRecusals: threshold);
        var outbox = new ChatOutbox(db, time);
        var links = new ChatLinks(Options.Create(new HatchOptions()));

        return new Harness
        {
            Db = db,
            AppDb = appDb,
            World = world,
            Time = time,
            Caller = caller,
            Actors = actors,
            Review = review.Id,
            Omissions = new IssueRunnerOmissionsController(db, actors, claims, caller, time, outbox, links),
            Thread = new IssueThreadController(db, caller, time, outbox, links),
            Issues = new IssuesController(db, new RankService(db), actors, claims, caller, time, new ProjectAccess(db, actors)),
            Presses = new QuestionPresses(
                db, RosterSeed.For(db, appDb), new QuestionAnswers(db, time, outbox, links), Options.Create(new AuthOptions())),
        };
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required AppDbContext AppDb { get; init; }
        public required PressWorld World { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubCaller Caller { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int Review { get; init; }
        public required IssueRunnerOmissionsController Omissions { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required IssuesController Issues { get; init; }
        public required QuestionPresses Presses { get; init; }

        public long IssueId => World.IssueId;
        public int ProjectId => World.ProjectId;
        public string Key => World.IssueKey;

        public DateTimeOffset Now() => Time.GetUtcNow();

        public void AsPerson(string name)
        {
            Caller.Key = null;
            Caller.Person = new EfPerson { Name = name, CreatedAt = Start, UpdatedAt = Start };
        }

        public void AsKey(string name)
        {
            Caller.Person = null;
            Caller.Key = new EfApiKey { Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Start };
        }

        /// <summary>A runner recusing from the ticket: an omission of itself, written by its own key.</summary>
        public async Task RecuseAsync(string runner, string? reason)
        {
            AsKey(runner);
            Assert.NotNull((await Omissions.PutOmittedRunner(Key, runner, new OmitRunnerRequest(reason), default)).Value);
            Time.Advance(TimeSpan.FromMinutes(1));
        }

        /// <summary>Three runners recuse, so the board asks.</summary>
        public async Task AskAsync()
        {
            foreach (var runner in new[] { "alpha", "bravo", "charlie" }) await RecuseAsync(runner, "needs an outside account");
        }

        public async Task<List<EfHatchComment>> AsksAsync() =>
            await Db.Comments.AsNoTracking()
                .Where(c => c.OnAnswer == EfHatchComment.OnAnswerHumanWork).OrderBy(c => c.Id).ToListAsync();

        public EfHatchComment Ask() => AsksAsync().GetAwaiter().GetResult().Last();

        public async Task AnswerOnTicketAsync(long questionId, string body)
        {
            AsPerson("Ada");
            Assert.NotNull((await Thread.AddComment(Key, new CommentCreateRequest(body, "answer", questionId), default)).Value);
            Db.ChangeTracker.Clear();
        }

        public async Task MoveAsync(int statusId)
        {
            AsPerson("Ada");
            Assert.NotNull((await Issues.MoveIssue(Key, new IssueMoveRequest(statusId, null, null), default)).Value);
            Db.ChangeTracker.Clear();
        }

        /// <summary>A press on the first room's message, once the sender has delivered it.</summary>
        public async Task<PressOutcome> PressAsync(long questionId, int place)
        {
            var subject = $"comment:{questionId}";
            foreach (var row in await Db.ChatMessages.IgnoreQueryFilters().Where(m => m.Subject == subject).ToListAsync())
            {
                row.ExternalId = row.RoomId == World.RoomOne ? PressWorld.MessageOne : PressWorld.MessageTwo;
                row.SentRevision = row.Revision;
            }
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();

            var press = new ChatPress(
                PressWorld.Member, PressWorld.ChannelOne, PressWorld.MessageOne, ChatPressAction.Write(questionId, place), null, "https://hooks.example/reply-address");
            return await Presses.AnswerAsync(World.WorkspaceId, press, default);
        }
    }

    /// <summary>Whoever the test says is calling: a person, or a key named for a runner.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; set; }
        public EfApiKey? Key { get; set; }
        public Actor? Local { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });
        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }
}
