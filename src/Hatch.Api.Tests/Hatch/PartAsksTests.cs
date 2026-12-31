using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The two kinds that ask or pause, in memory: each is proposed and changes nothing, is pressed by a person and
/// makes the change in that person's name, and is refused to a person without the right with the proposal still
/// open. What every kind shares is <see cref="PartProposalsTests"/>'s.
/// </summary>
public class PartAsksTests
{
    private const string Ask = AskQuestion.Name;
    private const string Priority = SetPriority.Name;

    private const string Choice =
        """{"question":"Which way?","options":[{"label":"Left","detail":"the short way"},{"label":"Right"}],"recommend":1}""";

    private const string Pause = """{"level":"paused"}""";
    private const string Lift = """{"level":"inherit"}""";

    // ---- ask-question ----

    [Fact]
    public async Task AQuestion_IsProposed_ChangingNothing_AndAPersonsPressAsksItInTheirName()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();

        Assert.Null(await w.PlanAsync(Ask, ticket, Choice));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(EfHatchPartProposal.Open, row.State);
        Assert.Empty(await w.Db.Comments.ToListAsync());
        Assert.Empty(await w.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Asked).ToListAsync());
        var listed = Assert.IsAssignableFrom<IReadOnlyList<PartProposalDto>>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>((await w.Route(w.Ann).List(null, default)).Result).Value);
        var dto = Assert.Single(listed);
        Assert.Equal(("Ask the question", $"Ask on {ticket}, \"ticket 1\": Which way? Options: Left; Right."), (dto.Words, dto.Sentence));

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal((PartPressCase.Done, null), (pressed.Case, pressed.Why));
        var asked = Assert.Single(await w.Db.Comments.ToListAsync());
        Assert.Equal(("Ann", ActorKind.Person, EfHatchComment.Question, "Which way?"), (asked.Author, asked.AuthorKind, asked.Kind, asked.Body));
        Assert.Equal(QuestionLevels.HoldName, asked.Level);
        Assert.Null(asked.OnAnswer);
        Assert.Null(asked.OnAnswerOption);
        var options = Questions.ReadOptions(asked.Options)!;
        Assert.Equal(["Left", "Right"], options.Select(o => o.Label));
        Assert.Equal(("the short way", null), (options[0].Detail, options[1].Detail));
        Assert.Equal([false, true], options.Select(o => o.Recommended));
        var event_ = Assert.Single(await w.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Asked).ToListAsync());
        Assert.Equal("Ann", event_.Actor);
        var ended = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Pressed, "Ann", w.Ann.Id), (ended.State, ended.EndedBy, ended.ActedForId));
    }

    [Fact]
    public async Task APressedQuestion_IsQueuedToTheProjectsChatRooms_LikeAnyOtherQuestion()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var room = await w.Chat.Seed.RoomAsync(w.Workspace, "CQUESTIONS", questions: true);
        var proposals = new PartProposals(
            w.Db, w.Roster, Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = false }), w.Time,
            PartTestWorld.Moves(w.Db, w.Time), new StubActorDirectory(), w.Outbox, w.Links);
        var proposed = PartAnswer.Parse(Propose(Ask, PartChatWorld.KeyOf(issue), Choice)).Answer!.Propose;
        Assert.Null(await proposals.PlanAsync(7, proposed, w.Time.GetUtcNow(), default));
        var id = (await w.Db.PartProposals.IgnoreQueryFilters().SingleAsync()).Id;
        Assert.Empty(await w.RowsAsync());

        var pressed = await proposals.PressAsync(id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, pressed.Case);
        var question = await w.Db.Comments.SingleAsync();
        var queued = Assert.Single(await w.RowsAsync(), m => m.Subject == $"comment:{question.Id}");
        Assert.Equal(room, queued.RoomId);
        Assert.Contains("Which way?", PartChatWorld.ContentOf(queued).Body);
    }

    [Fact]
    public async Task APersonWithoutTheRight_MayNotAsk_AndItStaysOpen()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        await w.PlanAsync(Ask, ticket, Choice);
        var id = (await w.RowsAsync()).Single().Id;

        var pressed = await w.Proposals.PressAsync(id, w.Pat.Id, "Pat", PartProposals.Do, default);

        Assert.Equal(PartPressCase.NotAllowed, pressed.Case);
        Assert.Equal(EfHatchPartProposal.Open, (await w.RowsAsync()).Single().State);
        Assert.Empty(await w.Db.Comments.ToListAsync());
        Assert.Empty(await w.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Asked).ToListAsync());
    }

    [Fact]
    public async Task AQuestionAlreadyOpenOnTheTicket_IsNotProposed()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        var asked = await w.AskedAsync(ticket, "Which way?");

        Assert.Contains("already is as asked", await w.PlanAsync(Ask, ticket, Choice));
        Assert.Empty(await w.RowsAsync());

        // Answered, it is open no longer, and the same words may be asked again.
        w.Db.Comments.Add(new EfHatchComment
        {
            IssueId = asked.IssueId, Author = "Ann", Kind = EfHatchComment.Answer, AnswersId = asked.Id, Body = "Left", CreatedAt = World.Now,
        });
        await w.Db.SaveChangesAsync();

        Assert.Null(await w.PlanAsync(Ask, ticket, Choice));
        Assert.Single(await w.RowsAsync());
    }

    [Fact]
    public async Task AQuestion_WhoseTicketGotAnotherQuestionSince_IsNotAsked()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        await w.PlanAsync(Ask, ticket, Choice);
        var id = (await w.RowsAsync()).Single().Id;
        await w.AskedAsync(ticket, "Something else entirely?");

        var pressed = await w.Proposals.PressAsync(id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Stale, pressed.Case);
        Assert.Contains("open questions have changed", pressed.Why);
        Assert.Equal(EfHatchPartProposal.Stale, (await w.RowsAsync()).Single().State);
        Assert.Equal(["Something else entirely?"], await w.Db.Comments.Select(c => c.Body).ToListAsync());
    }

    [Fact]
    public void AQuestionHasNoUndo_SoItIsOnlyEverProposed() =>
        Assert.Contains("has no undo", PartActions.LevelRefusal(PartActions.Find(Ask)!, EfHatchPartLevel.Do));

    [Theory]
    [InlineData("""{"options":[{"label":"a"},{"label":"b"}],"recommend":0}""", "question")]
    [InlineData("""{"question":"  ","options":[{"label":"a"},{"label":"b"}],"recommend":0}""", "question is required")]
    [InlineData("""{"question":"q","options":[{"label":"a"}],"recommend":0}""", "fewer than two")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"A"}],"recommend":0}""", "both called")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":" "}],"recommend":0}""", "needs a label")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"b","extra":1}],"recommend":0}""", "takes with")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"b"}]}""", "recommend is the index")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"b"}],"recommend":2}""", "recommend is the index")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"b"}],"recommend":-1}""", "recommend is the index")]
    [InlineData("""{"question":"q","options":[{"label":"a"},{"label":"b"}],"recommend":0,"level":"merge"}""", "takes with")]
    public void AnAskWith_ThatBreaksARule_IsRefused(string with, string why)
    {
        var (answer, refusal) = PartAnswer.Parse(Propose(Ask, "AER-1", with));

        Assert.Null(answer);
        Assert.Contains(why, refusal);
    }

    [Fact]
    public void AnAskWith_ThatIsTooLong_IsRefused_AtTheRoutesOwnBounds()
    {
        string Refusal(string question, int options = 2, string label = "a", string? detail = null) =>
            PartAnswer.Parse(Propose(Ask, "AER-1", With(question, options, label, detail))).Refusal ?? "";

        Assert.Contains("question is at most 1000", Refusal(new string('q', PartAnswer.MaxTextLength + 1)));
        Assert.Equal("", Refusal(new string('q', PartAnswer.MaxTextLength)));
        Assert.Contains("at most 8 options", Refusal("q", QuestionOptionDto.MaxPerQuestion + 1));
        Assert.Equal("", Refusal("q", QuestionOptionDto.MaxPerQuestion));
        Assert.Contains("label is at most 120", Refusal("q", label: new string('l', QuestionOptionDto.MaxLabelLength + 1)));
        Assert.Equal("", Refusal("q", label: new string('l', QuestionOptionDto.MaxLabelLength)));
        Assert.Contains("detail is at most 2000", Refusal("q", detail: new string('d', QuestionOptionDto.MaxDetailLength + 1)));
        Assert.Equal("", Refusal("q", detail: new string('d', QuestionOptionDto.MaxDetailLength)));
    }

    // ---- set-priority ----

    [Fact]
    public async Task APause_IsProposed_ChangingNothing_AndAPersonsPressPausesItInTheirName_AndAnUndoPutsItBack()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync(priority: PriorityLevels.Low, setBy: w.Ula.Id);

        Assert.Null(await w.PlanAsync(Priority, ticket, Pause));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(EfHatchPartProposal.Open, row.State);
        Assert.Equal((PriorityLevels.Low, w.Ula.Id), await w.PriorityOfAsync(ticket));
        Assert.Empty(await w.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged).ToListAsync());
        var listed = Assert.IsAssignableFrom<IReadOnlyList<PartProposalDto>>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>((await w.Route(w.Ann).List(null, default)).Result).Value);
        Assert.Equal(($"Set the priority", $"Pause {ticket}, \"ticket 1\""), (listed.Single().Words, listed.Single().Sentence));

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal((PartPressCase.Done, null), (pressed.Case, pressed.Why));
        Assert.Equal((PriorityLevels.Paused, w.Ann.Id), await w.PriorityOfAsync(ticket));
        var changed = Assert.Single(await w.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged).ToListAsync());
        Assert.Equal("Ann", changed.Actor);
        Assert.Contains("\"to\":\"paused\"", changed.Payload);
        Assert.Equal(EfHatchPartProposal.Pressed, (await w.RowsAsync()).Single().State);
    }

    [Fact]
    public async Task APauseTheLevelDid_IsUndone_ToTheLevelAndWhoSetIt_InTheUndoersName()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync(priority: PriorityLevels.Low, setBy: w.Ula.Id);
        await w.SetLevelAsync(Priority, EfHatchPartLevel.Do);

        Assert.Null(await w.PlanAsync(Priority, ticket, Pause));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(EfHatchPartProposal.DoneAlone, row.State);
        Assert.Equal((PriorityLevels.Paused, w.Admin.Id), await w.PriorityOfAsync(ticket));
        Assert.StartsWith(PartActions.ActorPrefix, Assert.Single(await w.PriorityEventsAsync()).Actor);

        var undone = await w.Proposals.UndoAsync(row.Id, w.Ann.Id, "Ann", default);

        Assert.Equal((PartPressCase.Done, null), (undone.Case, undone.Why));
        Assert.Equal((PriorityLevels.Low, w.Ula.Id), await w.PriorityOfAsync(ticket));
        var events = await w.PriorityEventsAsync();
        Assert.Equal(2, events.Count);
        Assert.Equal("Ann", events[1].Actor);
        Assert.Contains("\"to\":\"low\"", events[1].Payload);
    }

    [Fact]
    public async Task ALiftOfASplitsPause_ClearsItsMark_AndTheUndoBringsItBack()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync(priority: PriorityLevels.Paused);
        var issue = await w.IssueOfAsync(ticket);
        issue.PrioritySetBySplit = true;
        await w.Db.SaveChangesAsync();
        await w.SetLevelAsync(Priority, EfHatchPartLevel.Do);

        Assert.Null(await w.PlanAsync(Priority, ticket, Lift));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((null, null), await w.PriorityOfAsync(ticket));
        Assert.False((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).PrioritySetBySplit);

        var undone = await w.Proposals.UndoAsync(row.Id, w.Ann.Id, "Ann", default);

        Assert.Equal((PartPressCase.Done, null), (undone.Case, undone.Why));
        var back = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal((PriorityLevels.Paused, null, true), (back.Priority, back.PrioritySetBy, back.PrioritySetBySplit));
    }

    [Fact]
    public async Task AnUndo_AfterThePriorityWasSetAgain_DoesNothing()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        await w.SetLevelAsync(Priority, EfHatchPartLevel.Do);
        await w.PlanAsync(Priority, ticket, Pause);
        var id = (await w.RowsAsync()).Single().Id;
        await w.SetPriorityAsync(ticket, PriorityLevels.Expedited);

        var undone = await w.Proposals.UndoAsync(id, w.Ann.Id, "Ann", default);

        Assert.Equal(PartPressCase.Stale, undone.Case);
        Assert.Contains("not what the part set", undone.Why);
        Assert.Equal(EfHatchPartProposal.DoneAlone, (await w.RowsAsync()).Single().State);
        Assert.Equal(PriorityLevels.Expedited, (await w.PriorityOfAsync(ticket)).Level);
    }

    [Fact]
    public async Task ALift_OnAPausedTicket_IsProposedAndPressed_AndOnAnyOtherIsNot()
    {
        var w = await World.NewAsync();
        var paused = await w.IssueAsync(priority: PriorityLevels.Paused, setBy: w.Ula.Id);
        var low = await w.IssueAsync(priority: PriorityLevels.Low, setBy: w.Ula.Id);
        var plain = await w.IssueAsync();

        var why = await w.PlanAsync((Priority, low, Lift), (Priority, plain, Lift), (Priority, paused, Lift));

        Assert.Contains($"{Priority} on {low}: it is not paused", why);
        Assert.Contains($"{Priority} on {plain}: the ticket already is as asked", why);
        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((await w.IssueOfAsync(paused)).Id, row.IssueId);
        var dto = PartProposals.Map((await w.Db.PartProposals.Include(p => p.Issue).ThenInclude(i => i!.Project).ToListAsync()).Single());
        Assert.Equal($"Lift the pause on {paused}, \"ticket 1\"", dto.Sentence);

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, pressed.Case);
        Assert.Equal((null, null), await w.PriorityOfAsync(paused));
        Assert.Equal("Ann", Assert.Single(await w.PriorityEventsAsync()).Actor);
    }

    [Fact]
    public async Task APauseOnAPausedTicket_IsNotProposed()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync(priority: PriorityLevels.Paused);

        Assert.Contains("already is as asked", await w.PlanAsync(Priority, ticket, Pause));

        Assert.Empty(await w.RowsAsync());
    }

    [Fact]
    public async Task APersonWithoutTheRight_MayNotSetThePriority_AndItStaysOpen()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        await w.PlanAsync(Priority, ticket, Pause);
        var id = (await w.RowsAsync()).Single().Id;

        var pressed = await w.Proposals.PressAsync(id, w.Pat.Id, "Pat", PartProposals.Do, default);

        Assert.Equal(PartPressCase.NotAllowed, pressed.Case);
        Assert.Equal(EfHatchPartProposal.Open, (await w.RowsAsync()).Single().State);
        Assert.Equal((null, null), await w.PriorityOfAsync(ticket));
        Assert.Empty(await w.PriorityEventsAsync());
    }

    [Fact]
    public async Task APause_WhoseTicketWasSetToAnotherLevelSince_IsNotDone()
    {
        var w = await World.NewAsync();
        var ticket = await w.IssueAsync();
        await w.PlanAsync(Priority, ticket, Pause);
        var id = (await w.RowsAsync()).Single().Id;
        await w.SetPriorityAsync(ticket, PriorityLevels.Expedited);

        var pressed = await w.Proposals.PressAsync(id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Stale, pressed.Case);
        Assert.Contains("its priority has changed", pressed.Why);
        Assert.Equal(PriorityLevels.Expedited, (await w.PriorityOfAsync(ticket)).Level);
    }

    [Theory]
    [InlineData("""{"level":"expedited"}""")]
    [InlineData("""{"level":"emergency"}""")]
    [InlineData("""{"level":"normal"}""")]
    [InlineData("""{"level":7}""")]
    [InlineData("""{}""")]
    [InlineData("""{"level":"paused","by":"Ann"}""")]
    public void AWith_ThatWouldRaiseATicket_OrIsNotALevel_IsRefused(string with)
    {
        var (answer, refusal) = PartAnswer.Parse(Propose(Priority, "AER-1", with));

        Assert.Null(answer);
        Assert.Contains("takes with", refusal);
    }

    // ---- both ----

    [Theory]
    [InlineData(Ask, Choice)]
    [InlineData(Priority, Pause)]
    public async Task ATicketThatIsNotThere_IsDropped(string kind, string with)
    {
        var w = await World.NewAsync();

        Assert.Contains($"{kind} on AER-404: there is no such ticket", await w.PlanAsync(kind, "AER-404", with));

        Assert.Empty(await w.RowsAsync());
    }

    // ---- what the part is shown ----

    [Fact]
    public void ALongerLook_NamesATicketsPriority_AndHowOldItsOpenQuestionsAre()
    {
        var state = new PartTicketState("paused", [TimeSpan.FromMinutes(5), TimeSpan.FromHours(3), TimeSpan.FromDays(2.5)]);

        var text = PartTexts.Look("head\n", "[]", [("AER-1", new PartTicket("t", "to do", "b", [], [], state))]);

        Assert.Contains("priority: paused\nopen questions: 3, asked 5m and 3h and 2d ago\n", text);
        Assert.Contains("open questions: none", PartTexts.Look(
            "head\n", "[]", [("AER-1", new PartTicket("t", "to do", "b", [], [], new PartTicketState("inherit", [])))]));
        Assert.DoesNotContain("priority:", PartTexts.Look("head\n", "[]", [("AER-1", new PartTicket("t", "to do", "b", [], []))]));
    }

    [Fact]
    public void AGlance_SaysWhereAWatchedTicketStands_AfterItsLastEvent()
    {
        var at = World.Now;
        var events = new PartEventNote[] { new("AER-1", "commented", "Ann", at), new("AER-2", "moved", "Ula", at), new("AER-1", "asked", "Ula", at) };
        var states = new Dictionary<string, PartTicketState> { ["AER-1"] = new("paused", [TimeSpan.FromHours(3)]) };

        var (_, text) = PartTexts.Glance(new PartGlance(at, [], [], [], [], events, [], [], states));

        var lines = text.Split('\n').ToList();
        var last = lines.FindLastIndex(l => l.StartsWith("asked by Ula"));
        Assert.Equal("now: priority paused; open questions 1, asked 3h ago", lines[last + 1]);
        Assert.Single(lines, l => l.StartsWith("now:"));
    }

    [Fact]
    public void AGlance_AtItsLimit_AddsNoStateLine()
    {
        var events = Enumerable.Range(0, PartTexts.MaxChanges).Select(_ => new PartEventNote("AER-1", "commented", "Ann", World.Now)).ToList();
        var states = new Dictionary<string, PartTicketState> { ["AER-1"] = new("paused", []) };

        var (_, text) = PartTexts.Glance(new PartGlance(World.Now, [], [], [], [], events, [], [], states));

        Assert.DoesNotContain("now: priority", text);
    }

    [Fact]
    public void TheKindsLines_NameBothNewKinds_AndTheirWiths()
    {
        var purpose = PartTexts.Purpose;

        Assert.Contains("  ask-question: ask a person a question on the ticket", purpose);
        Assert.Contains("\"with\": {\"question\":", purpose);
        Assert.Contains("  set-priority: pause a ticket", purpose);
        Assert.Contains("\"with\": {\"level\":\"paused|inherit\"}", purpose);
    }

    private static string Propose(string kind, string ticket, string with) =>
        $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{kind}}","ticket":"{{ticket}}","reason":"because","with":{{with}}}],"read":[]}""";

    private static string With(string question, int options, string label, string? detail)
    {
        var offered = Enumerable.Range(0, options).Select(i =>
            $"{{\"label\":\"{(i == 0 ? label : "other" + i)}\"" + (i == 0 && detail is not null ? $",\"detail\":\"{detail}\"" : "") + "}");
        return $"{{\"question\":\"{question}\",\"options\":[{string.Join(',', offered)}],\"recommend\":0}}";
    }

    /// <summary>A board with a project, one column, its owner Ann, Ula who set a level before, an admin Ada and Pat, not let in.</summary>
    private sealed class World
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        private int number;

        private World(HatchContext db, AppDbContext appDb)
        {
            (Db, AppDb) = (db, appDb);
            Proposals = PartTestWorld.Proposals(db, Time, appDb);
        }

        public HatchContext Db { get; }
        public AppDbContext AppDb { get; }
        public PartProposals Proposals { get; }
        public FakeTimeProvider Time { get; } = new(Now);
        public EfPerson Ann { get; } = Person("Ann", PersonRole.User);
        public EfPerson Ula { get; } = Person("Ula", PersonRole.User);
        public EfPerson Admin { get; } = Person("Ada", PersonRole.Admin);
        public EfPerson Pat { get; } = Person("Pat", PersonRole.Pending);
        public EfHatchProject Project { get; } = new() { Key = "AER", Name = "Aer", CreatedAt = Now };
        public EfHatchStatus Todo { get; } = new() { Name = "to do", SortOrder = 20 };

        public static async Task<World> NewAsync()
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var world = new World(db, Chat.RosterSeed.NewAppDb());
            world.AppDb.People.AddRange(world.Ann, world.Ula, world.Admin, world.Pat);
            await world.AppDb.SaveChangesAsync();

            db.AddRange(world.Project, world.Todo);
            await db.SaveChangesAsync();
            db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = world.Project.Id, PersonId = world.Ann.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now,
            });
            await db.SaveChangesAsync();
            return world;
        }

        private static EfPerson Person(string name, PersonRole role) => new() { Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

        public async Task<string> IssueAsync(int? priority = null, Guid? setBy = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = Project.Id, Number = ++number, Type = "task", Title = $"ticket {number}", Description = "", StatusId = Todo.Id,
                Rank = number * RankService.Gap, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
                Priority = priority, PrioritySetBy = setBy,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return $"AER-{issue.Number}";
        }

        private static int NumberOf(string key) => int.Parse(key[(key.IndexOf('-') + 1)..]);

        public Task<EfHatchIssue> IssueOfAsync(string key) =>
            Db.Issues.SingleAsync(i => i.Number == NumberOf(key));

        public async Task<(int? Level, Guid? SetBy)> PriorityOfAsync(string key)
        {
            var issue = await Db.Issues.AsNoTracking().SingleAsync(i => i.Number == NumberOf(key));
            return (issue.Priority, issue.PrioritySetBy);
        }

        public async Task SetPriorityAsync(string key, int level)
        {
            (await IssueOfAsync(key)).Priority = level;
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchIssueEvent>> PriorityEventsAsync() =>
            Db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged).OrderBy(e => e.Id).ToListAsync();

        /// <summary>An open question on the ticket, as a person asked it.</summary>
        public async Task<EfHatchComment> AskedAsync(string key, string body)
        {
            var question = new EfHatchComment
            {
                IssueId = (await IssueOfAsync(key)).Id, Author = "Ula", AuthorKind = ActorKind.Person, Kind = EfHatchComment.Question,
                Body = body, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question;
        }

        public Task<string?> PlanAsync(string kind, string ticket, string with) => PlanAsync((kind, ticket, with));

        public Task<string?> PlanAsync(params (string Kind, string Ticket, string With)[] items)
        {
            var proposed = items.Select(i =>
            {
                var (answer, refusal) = PartAnswer.Parse(Propose(i.Kind, i.Ticket, i.With));
                Assert.Null(refusal);
                return answer!.Propose[0];
            }).ToList();

            return Proposals.PlanAsync(7, proposed, Time.GetUtcNow(), default);
        }

        public async Task SetLevelAsync(string kind, string level)
        {
            Db.PartLevels.Add(new EfHatchPartLevel { Kind = kind, Level = level, SetBy = Admin.Name, SetById = Admin.Id, SetAt = Now });
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchPartProposal>> RowsAsync() => Db.PartProposals.AsNoTracking().OrderBy(p => p.Id).ToListAsync();

        public PartProposalsController Route(EfPerson person) =>
            new(Db, new StubCallerIdentity { Person = person }, Proposals);
    }
}
