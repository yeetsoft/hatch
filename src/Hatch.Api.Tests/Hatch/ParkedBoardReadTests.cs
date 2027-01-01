using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Which tickets are parked, and the board read that sends them apart (HA-4120). A ticket is parked when it
/// is paused - by its project, by its own level or by an ancestor's - and stands in a column the board draws
/// that is not a done column.
/// </summary>
public class ParkedBoardReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Filed = Now.AddDays(-10);

    private static BoardDto Value(ActionResult<BoardDto> result) =>
        result.Value ?? throw new InvalidOperationException("expected a value");

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required BoardController Board { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int ProjectId { get; init; }
        public required string ProjectKey { get; init; }
        public required int InProgress { get; init; }
        public required int Todo { get; init; }
        public required int Done { get; init; }
        public required int Deferred { get; init; }

        public async Task<EfHatchIssue> IssueAsync(
            string type, int statusId, long? parentId = null, int? priority = null, int? projectId = null,
            DateTimeOffset? createdAt = null, DateTimeOffset? closedAt = null)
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
                Priority = priority,
                ClosedAt = closedAt,
                CreatedBy = "hatch",
                CreatedAt = createdAt ?? Filed,
                UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public string KeyOf(EfHatchIssue issue) => IssueKey.Format(ProjectKey, issue.Number);

        /// <summary>The event the issue route writes when a level is set; the row itself is the caller's to set.</summary>
        public async Task PausedAsync(EfHatchIssue issue, DateTimeOffset at, string actor = "ann", Guid? setter = null)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = actor, Kind = EfHatchIssueEvent.PriorityChanged, At = at,
                Payload = "{\"from\":\"inherit\",\"to\":\"paused\"}",
            });
            issue.Priority = PriorityLevels.Paused;
            issue.PrioritySetBy = setter;
            await Db.SaveChangesAsync();
        }

        /// <summary>Asks a question on <paramref name="on"/> and makes <paramref name="waiting"/> wait for it, as a split's dialog does.</summary>
        public async Task<EfHatchComment> WaitsForAsync(EfHatchIssue waiting, EfHatchIssue on, string body)
        {
            var question = new EfHatchComment { IssueId = on.Id, Author = "nimbus", Body = body, Kind = EfHatchComment.Question, CreatedAt = Now };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            waiting.WaitsForQuestionId = question.Id;
            await Db.SaveChangesAsync();
            return question;
        }

        /// <summary>Answers <paramref name="question"/>, on the ticket it was asked on.</summary>
        public async Task AnswerAsync(EfHatchComment question, DateTimeOffset at, string by, string body)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = question.IssueId, Author = by, Body = body, Kind = EfHatchComment.Answer,
                AnswersId = question.Id, CreatedAt = at,
            });
            await Db.SaveChangesAsync();
        }

        public async Task PauseProjectAsync(DateTimeOffset at, string by, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.Priority = ProjectPriorities.Paused;
            project.PriorityAt = at;
            project.PriorityBy = by;
            await Db.SaveChangesAsync();
        }

        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        public async Task StoriesOnEpicsAsync()
        {
            (await Db.Projects.SingleAsync(p => p.Id == ProjectId)).StoriesOnEpics = true;
            await Db.SaveChangesAsync();
        }

        public async Task<IssueCardDto> CardAsync(EfHatchIssue issue)
        {
            var cards = Assert.IsAssignableFrom<IReadOnlyList<IssueCardDto>>(
                (await Board.GetCards(KeyOf(issue), default)).Value);
            return Assert.Single(cards);
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 5 };
        var inProgress = new EfHatchStatus { Name = "in progress", SortOrder = 10, IsWip = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        var later = new EfHatchStatus { Name = "later", SortOrder = 30, IsDeferred = true };
        db.AddRange(project, todo, inProgress, done, later);
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        return new Harness
        {
            Db = db,
            Options = options,
            Actors = actors,
            Board = new BoardController(db, actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48)),
            ProjectId = project.Id,
            ProjectKey = project.Key,
            Todo = todo.Id,
            InProgress = inProgress.Id,
            Done = done.Id,
            Deferred = later.Id,
        };
    }

    // ---- The field, on each pause ----

    [Fact]
    public async Task ATicketThatIsNotPaused_HasNoParked()
    {
        var h = await NewAsync();
        var plain = await h.IssueAsync("bug", h.Todo);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Null(Assert.Single(board.Issues).Parked);
        Assert.Null((await h.CardAsync(plain)).Parked);
    }

    [Fact]
    public async Task AnOwnPause_NamesTheNewestChangeToPaused_AndWhoSetIt()
    {
        var h = await NewAsync();
        var ann = h.Actors.AddPerson("Ann");
        var issue = await h.IssueAsync("bug", h.Todo);
        await h.PausedAsync(issue, Now.AddDays(-3), actor: "somebody", setter: ann.Id);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Parked;

        Assert.Equal(new ParkedDto(ParkedPauses.Own, null, Now.AddDays(-3), "Ann"), parked);
    }

    [Fact]
    public async Task WhoIsTheEventsActor_WhereNoSetterIsRecorded_AndNullWhereNothingIs()
    {
        var h = await NewAsync();
        var issue = await h.IssueAsync("bug", h.Todo);
        await h.PausedAsync(issue, Now.AddDays(-3), actor: "ann");

        Assert.Equal("ann", Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Parked!.By);

        h.Db.IssueEvents.RemoveRange(h.Db.IssueEvents);
        await h.Db.SaveChangesAsync();
        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Parked!;

        Assert.Null(parked.By);
        Assert.Equal(Filed, parked.Since);
    }

    [Fact]
    public async Task AnAncestorsPause_NamesTheAncestor()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        await h.PausedAsync(epic, Now.AddDays(-2));
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(story)).Parked;

        Assert.Equal(new ParkedDto(ParkedPauses.Ancestor, h.KeyOf(epic), Now.AddDays(-2), "ann"), parked);
    }

    [Fact]
    public async Task AProjectsPause_IsWhenAndByWhomTheProjectWasPaused()
    {
        var h = await NewAsync();
        await h.PauseProjectAsync(Now.AddDays(-1), "Bea");
        await h.IssueAsync("bug", h.Todo);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Parked;

        Assert.Equal(new ParkedDto(ParkedPauses.Project, null, Now.AddDays(-1), "Bea"), parked);
    }

    [Fact]
    public async Task TheProjectsPause_IsNamedBeforeTheOwn_AndTheOwnBeforeAnAncestors()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        await h.PausedAsync(epic, Now.AddDays(-5));
        var both = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        await h.PausedAsync(both, Now.AddDays(-4));

        Assert.Equal(ParkedPauses.Own, (await h.CardAsync(both)).Parked!.Pause);

        await h.PauseProjectAsync(Now.AddDays(-1), "Bea");

        Assert.Equal(ParkedPauses.Project, (await h.CardAsync(both)).Parked!.Pause);
    }

    [Fact]
    public async Task ATicketFiledAlreadyPaused_WasParkedWhenItWasFiled()
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Parked!;

        Assert.Equal(Filed, parked.Since);
    }

    [Fact]
    public async Task Since_IsNeverBeforeTheTicketWasFiled()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        await h.PausedAsync(epic, Now.AddDays(-30));
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id, createdAt: Now.AddDays(-2));

        Assert.Equal(Now.AddDays(-2), (await h.CardAsync(story)).Parked!.Since);
    }

    [Fact]
    public async Task ADoneOrADeferredTicket_IsNotParked_PausedOrNot()
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", h.Done, priority: PriorityLevels.Paused, closedAt: Now.AddHours(-1));
        var later = await h.IssueAsync("bug", h.Deferred, priority: PriorityLevels.Paused);
        await h.PauseProjectAsync(Now.AddDays(-1), "Bea");

        var board = Value(await h.Board.GetBoard(default));

        Assert.All(board.Issues, i => Assert.Null(i.Parked));
        Assert.Null((await h.CardAsync(later)).Parked);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheAncestor_GetsTheKindAndNoKeyAndNoName()
    {
        var raw = new ParkedRead.Raw(ParkedPauses.Ancestor, "HID-1", Now, "Ann");
        var hidden = new Disclosure(["AER-1"], false, false);
        var seen = new Disclosure(["AER-1", "HID-1"], false, false);

        Assert.Equal(new ParkedDto(ParkedPauses.Ancestor, null, Now, null), ParkedRead.Shown(raw, hidden));
        Assert.Equal(new ParkedDto(ParkedPauses.Ancestor, "HID-1", Now, "Ann"), ParkedRead.Shown(raw, seen));
        Assert.Null(ParkedRead.Shown(null, hidden));
    }

    // ---- What it waits for (HA-4145) ----

    private const string Question = "Has the payments provider approved our account?";

    [Fact]
    public async Task AParkedTicket_NamesTheQuestionItWaitsFor_AndTheTicketItIsAskedOn()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync("bug", h.Todo);
        var below = await h.IssueAsync("task", h.Todo);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        await h.WaitsForAsync(waiting, below, Question);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(waiting)).Parked!;

        Assert.Equal(new ParkedWaitsForDto(h.KeyOf(below), Question), parked.WaitsFor);
    }

    [Fact]
    public async Task ATicketUnderAParkedEpic_SaysWhatTheEpicWaitsFor_AndNamesTheEpicAsBefore()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        await h.PausedAsync(epic, Now.AddDays(-2));
        await h.WaitsForAsync(epic, epic, Question);

        var parked = (await h.CardAsync(story)).Parked!;

        Assert.Equal(ParkedPauses.Ancestor, parked.Pause);
        Assert.Equal(h.KeyOf(epic), parked.From);
        Assert.Equal(new ParkedWaitsForDto(h.KeyOf(epic), Question), parked.WaitsFor);
    }

    [Fact]
    public async Task APauseWithNoQuestion_AndAProjectPause_HaveNoWaitsFor()
    {
        var h = await NewAsync();
        var byHand = await h.IssueAsync("bug", h.Todo);
        await h.PausedAsync(byHand, Now.AddDays(-3));

        Assert.Null((await h.CardAsync(byHand)).Parked!.WaitsFor);

        var other = await h.IssueAsync("bug", h.Todo);
        await h.PauseProjectAsync(Now.AddDays(-1), "Bea");

        var inProject = (await h.CardAsync(other)).Parked!;
        Assert.Equal(ParkedPauses.Project, inProject.Pause);
        Assert.Null(inProject.WaitsFor);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheTicketTheQuestionIsOn_IsToldItWaits_AndNoMore()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        var waiting = await h.IssueAsync("bug", h.Todo);
        var elsewhere = await h.IssueAsync("task", h.Todo, projectId: hidden);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        await h.WaitsForAsync(waiting, elsewhere, Question);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var card = Assert.Single(Value(await new BoardController(
            scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48)).GetBoard(default)).Issues);

        Assert.Equal(new ParkedWaitsForDto(null, null), card.Parked!.WaitsFor);
        Assert.DoesNotContain("HID", System.Text.Json.JsonSerializer.Serialize(card.Parked));
        Assert.DoesNotContain("payments", System.Text.Json.JsonSerializer.Serialize(card.Parked));
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheParkedAncestor_IsToldItWaits_AndNoMore()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        var ann = h.Actors.AddPerson("Ann");
        var epic = await h.IssueAsync("epic", h.Todo, projectId: hidden);
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        // A level set in another project is honoured only while the person who set it is live.
        await h.PausedAsync(epic, Now.AddDays(-2), setter: ann.Id);
        await h.WaitsForAsync(epic, epic, Question);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var card = Assert.Single(Value(await new BoardController(
            scoped, h.Actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48)).GetBoard(default)).Issues);

        Assert.Null(card.Parked!.From);
        Assert.Equal(new ParkedWaitsForDto(null, null), card.Parked.WaitsFor);
    }

    [Fact]
    public void Shown_HidesTheQuestionWhereItsTicketIsHidden_AndOnlyThere()
    {
        var raw = new ParkedRead.Raw(ParkedPauses.Own, null, Now, "Ann", Question, "HID-1", true);
        var hidden = new Disclosure(["AER-1"], false, false);
        var seen = new Disclosure(["AER-1", "HID-1"], false, false);

        Assert.Equal(new ParkedWaitsForDto(null, null), ParkedRead.Shown(raw, hidden)!.WaitsFor);
        Assert.Equal(new ParkedWaitsForDto("HID-1", Question), ParkedRead.Shown(raw, seen)!.WaitsFor);
        Assert.Null(ParkedRead.Shown(raw with { WaitsFor = false }, seen)!.WaitsFor);
    }

    // ---- Its answer (HA-4149) ----

    private const string Answer = "Yes, signed off on the 12th.";

    [Fact]
    public async Task AnAnsweredWait_CarriesTheAnswer_WithWhoAndWhen()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync("bug", h.Todo);
        var below = await h.IssueAsync("task", h.Todo);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        var question = await h.WaitsForAsync(waiting, below, Question);
        await h.AnswerAsync(question, Now.AddDays(-1), "Cel", Answer);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(waiting)).Parked!;

        Assert.Equal(new ParkedWaitsForDto(h.KeyOf(below), Question, new ParkedAnsweredDto(Now.AddDays(-1), "Cel", Answer)), parked.WaitsFor);
    }

    [Fact]
    public async Task AnUnansweredWait_HasNoAnswered()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync("bug", h.Todo);
        var below = await h.IssueAsync("task", h.Todo);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        await h.WaitsForAsync(waiting, below, Question);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(waiting)).Parked!;

        Assert.Null(parked.WaitsFor!.Answered);
    }

    [Fact]
    public async Task AQuestionAnsweredTwice_ShowsTheNewestAnswer()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync("bug", h.Todo);
        var below = await h.IssueAsync("task", h.Todo);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        var question = await h.WaitsForAsync(waiting, below, Question);
        await h.AnswerAsync(question, Now.AddDays(-2), "Cel", "First answer.");
        await h.AnswerAsync(question, Now.AddDays(-1), "Dev", Answer);

        var parked = Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(waiting)).Parked!;

        Assert.Equal(new ParkedAnsweredDto(Now.AddDays(-1), "Dev", Answer), parked.WaitsFor!.Answered);
    }

    [Fact]
    public async Task AnEpicsAnsweredQuestion_ReachesItsStory()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        await h.PausedAsync(epic, Now.AddDays(-2));
        var question = await h.WaitsForAsync(epic, epic, Question);
        await h.AnswerAsync(question, Now.AddDays(-1), "Cel", Answer);

        var parked = (await h.CardAsync(story)).Parked!;

        Assert.Equal(new ParkedAnsweredDto(Now.AddDays(-1), "Cel", Answer), parked.WaitsFor!.Answered);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheTicketTheQuestionIsOn_IsToldItWasAnswered_AndNoMore()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        var waiting = await h.IssueAsync("bug", h.Todo);
        var elsewhere = await h.IssueAsync("task", h.Todo, projectId: hidden);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        var question = await h.WaitsForAsync(waiting, elsewhere, Question);
        await h.AnswerAsync(question, Now.AddDays(-1), "Cel", Answer);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var card = Assert.Single(Value(await new BoardController(
            scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48)).GetBoard(default)).Issues);

        Assert.Equal(new ParkedAnsweredDto(Now.AddDays(-1), null, null), card.Parked!.WaitsFor!.Answered);
        Assert.DoesNotContain("Cel", System.Text.Json.JsonSerializer.Serialize(card.Parked));
        Assert.DoesNotContain("signed off", System.Text.Json.JsonSerializer.Serialize(card.Parked));
    }

    [Fact]
    public void Shown_AnsweredHidesWhoAndWhatWhereItsTicketIsHidden_AndAtAlwaysLeaves()
    {
        var raw = new ParkedRead.Raw(ParkedPauses.Own, null, Now, "Ann", Question, "HID-1", true, WaitsForAnsweredAt: Now.AddDays(-1), WaitsForAnsweredBy: "Cel", WaitsForAnsweredBody: Answer);
        var hidden = new Disclosure(["AER-1"], false, false);
        var seen = new Disclosure(["AER-1", "HID-1"], false, false);

        Assert.Equal(new ParkedAnsweredDto(Now.AddDays(-1), null, null), ParkedRead.Shown(raw, hidden)!.WaitsFor!.Answered);
        Assert.Equal(new ParkedAnsweredDto(Now.AddDays(-1), "Cel", Answer), ParkedRead.Shown(raw, seen)!.WaitsFor!.Answered);
    }

    // ---- The day to look again ----

    private static readonly DateTimeOffset LookAgain = new(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheCard_CarriesTheDayToLookAgain_AsABareDate_WhereItsPauseWaitsForAQuestion()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync("bug", h.Todo);
        var below = await h.IssueAsync("task", h.Todo);
        await h.PausedAsync(waiting, Now.AddDays(-3));
        await h.WaitsForAsync(waiting, below, Question);
        waiting.LookAgainOn = LookAgain;
        await h.Db.SaveChangesAsync();

        Assert.Equal("2027-03-01", (await h.CardAsync(waiting)).Parked!.LookAgainOn);
        Assert.Equal("2027-03-01",
            Assert.Single(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == h.KeyOf(waiting)).Parked!.LookAgainOn);
    }

    [Fact]
    public async Task ADayLeftWhereThePauseWaitsForNothing_IsNotRead()
    {
        var h = await NewAsync();
        var byHand = await h.IssueAsync("bug", h.Todo);
        await h.PausedAsync(byHand, Now.AddDays(-3));
        byHand.LookAgainOn = LookAgain;
        await h.Db.SaveChangesAsync();

        Assert.Null((await h.CardAsync(byHand)).Parked!.LookAgainOn);
    }

    [Fact]
    public async Task ATicketUnderAParkedEpic_ReadsTheEpicsDay()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        await h.PausedAsync(epic, Now.AddDays(-2));
        await h.WaitsForAsync(epic, epic, Question);
        epic.LookAgainOn = LookAgain;
        await h.Db.SaveChangesAsync();

        Assert.Equal("2027-03-01", (await h.CardAsync(story)).Parked!.LookAgainOn);
    }

    [Fact]
    public void Shown_HidesTheDay_WithAnAncestorTheReaderMayNotSee_AndOnlyThere()
    {
        var raw = new ParkedRead.Raw(ParkedPauses.Ancestor, "HID-1", Now, "Ann", Question, "HID-1", true, LookAgain);
        var hidden = new Disclosure(["AER-1"], false, false);
        var seen = new Disclosure(["AER-1", "HID-1"], false, false);

        Assert.Null(ParkedRead.Shown(raw, hidden)!.LookAgainOn);
        Assert.Equal("2027-03-01", ParkedRead.Shown(raw, seen)!.LookAgainOn);
        Assert.Equal("2027-03-01", ParkedRead.Shown(raw with { Pause = ParkedPauses.Own, FromKey = null }, hidden)!.LookAgainOn);
    }

    // ---- The board read ----

    [Fact]
    public async Task WithNoParkedParameter_EveryCardStaysWhereItWas_WithTheField()
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.Todo);

        var board = Value(await h.Board.GetBoard(default, columnCards: 5));

        Assert.Equal(2, board.Issues.Count);
        Assert.Equal(1, board.Issues.Count(i => i.Parked is not null));
        Assert.Null(board.ParkedCounts);
        Assert.Null(board.ParkedCards);
        var json = System.Text.Json.JsonSerializer.Serialize(board, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("parkedCounts", json);
        Assert.DoesNotContain("parkedCards", json);
    }

    [Fact]
    public async Task Counts_LeavesParkedCardsOutOfTheColumns_AndCountsThemByColumnAndProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.InProgress, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.Todo, projectId: other, priority: PriorityLevels.Paused);
        var plain = await h.IssueAsync("bug", h.Todo);

        var board = Value(await h.Board.GetBoard(default, columnCards: 5, parked: "counts"));

        Assert.Equal(h.KeyOf(plain), Assert.Single(board.Issues).Key);
        Assert.Equal(new TerminalCountDto(h.Todo, "AER", 1), Assert.Single(board.ColumnCounts!));
        Assert.Equal(
            [new TerminalCountDto(h.Todo, "AER", 2), new TerminalCountDto(h.Todo, "OTH", 1), new TerminalCountDto(h.InProgress, "AER", 1)],
            board.ParkedCounts);
        Assert.Null(board.ParkedCards);
    }

    [Fact]
    public async Task Cards_SendsThemApart_InTheBoardsOrder_CutAtColumnCardsInEveryColumn_AndFullColumnsLiftsIt()
    {
        var h = await NewAsync();
        var cards = new List<EfHatchIssue>();
        for (var n = 0; n < 3; n++)
        {
            var issue = await h.IssueAsync("bug", h.InProgress, priority: PriorityLevels.Paused);
            issue.Rank = 1000 + n;
            cards.Add(issue);
        }
        for (var n = 0; n < 3; n++) await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);
        await h.Db.SaveChangesAsync();

        var cut = Value(await h.Board.GetBoard(default, columnCards: 2, parked: "cards"));

        Assert.Empty(cut.Issues);
        Assert.Equal(
            [h.Todo, h.Todo, h.InProgress, h.InProgress], cut.ParkedCards!.Select(c => c.StatusId));
        Assert.Equal([h.KeyOf(cards[0]), h.KeyOf(cards[1])], cut.ParkedCards!.Where(c => c.StatusId == h.InProgress).Select(c => c.Key));
        Assert.Equal(
            [new TerminalCountDto(h.Todo, "AER", 3), new TerminalCountDto(h.InProgress, "AER", 3)], cut.ParkedCounts);

        var lifted = Value(await h.Board.GetBoard(default, columnCards: 2, fullColumns: h.InProgress.ToString(), parked: "cards"));

        Assert.Equal(5, lifted.ParkedCards!.Count);

        Assert.Equal(6, Value(await h.Board.GetBoard(default, parked: "cards")).ParkedCards!.Count);
    }

    [Fact]
    public async Task AnyOtherValueOfParked_IsABadRequest_WithOneSentence()
    {
        var h = await NewAsync();

        var result = await h.Board.GetBoard(default, parked: "all");

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("parked is counts or cards - not 'all'", bad.Value);
        Assert.IsType<BadRequestObjectResult>((await h.Board.GetBoard(default, parked: "")).Result);
    }

    [Fact]
    public async Task AStoryDot_OnAParkedEpic_GoesWithIt_DoneAndPastHorizonToo_AndIsNeverCounted()
    {
        var h = await NewAsync();
        await h.StoriesOnEpicsAsync();
        var epic = await h.IssueAsync("epic", h.InProgress);
        await h.PausedAsync(epic, Now.AddDays(-2));
        var open = await h.IssueAsync("story", h.InProgress, parentId: epic.Id);
        var done = await h.IssueAsync("story", h.Done, parentId: epic.Id, closedAt: Now.AddHours(-1));
        var old = await h.IssueAsync("story", h.Done, parentId: epic.Id, closedAt: Now.AddDays(-30));

        var board = Value(await h.Board.GetBoard(default, terminalCards: 5, parked: "cards"));

        Assert.Empty(board.Issues);
        Assert.Empty(board.PastHorizon!);
        Assert.Equal(
            new[] { h.KeyOf(epic), h.KeyOf(open), h.KeyOf(done), h.KeyOf(old) }.Order(),
            board.ParkedCards!.Select(c => c.Key).Order());
        Assert.Equal(new TerminalCountDto(h.InProgress, "AER", 1), Assert.Single(board.ParkedCounts!));
    }

    [Fact]
    public async Task ADot_OnAParkedWorkTicket_GoesWithIt_DoneAndPastHorizonToo_AndIsNeverCounted()
    {
        var h = await NewAsync();
        await h.StoriesOnEpicsAsync();
        var parent = await h.IssueAsync("work", h.InProgress);
        await h.PausedAsync(parent, Now.AddDays(-2));
        var open = await h.IssueAsync("work", h.InProgress, parentId: parent.Id);
        var story = await h.IssueAsync("story", h.InProgress, parentId: parent.Id);
        var done = await h.IssueAsync("work", h.Done, parentId: parent.Id, closedAt: Now.AddHours(-1));
        var old = await h.IssueAsync("story", h.Done, parentId: parent.Id, closedAt: Now.AddDays(-30));

        var board = Value(await h.Board.GetBoard(default, terminalCards: 5, parked: "cards"));

        Assert.Empty(board.Issues);
        Assert.Empty(board.PastHorizon!);
        Assert.Equal(
            new[] { h.KeyOf(parent), h.KeyOf(open), h.KeyOf(story), h.KeyOf(done), h.KeyOf(old) }.Order(),
            board.ParkedCards!.Select(c => c.Key).Order());
        Assert.Equal(new TerminalCountDto(h.InProgress, "AER", 1), Assert.Single(board.ParkedCounts!));
    }

    [Fact]
    public async Task AStoryDot_OnAParkedEpic_IsNotCutByColumnCards()
    {
        var h = await NewAsync();
        await h.StoriesOnEpicsAsync();
        var epic = await h.IssueAsync("epic", h.InProgress);
        await h.PausedAsync(epic, Now.AddDays(-2));
        for (var n = 0; n < 3; n++) await h.IssueAsync("story", h.InProgress, parentId: epic.Id);

        var board = Value(await h.Board.GetBoard(default, columnCards: 1, parked: "cards"));

        Assert.Equal(4, board.ParkedCards!.Count);
        Assert.Equal(1, Assert.Single(board.ParkedCounts!).Count);
    }

    [Fact]
    public async Task AStoryDot_OnAnEpicThatIsNotParked_StaysInIssues_PausedOrNot_AndIsNotCounted()
    {
        var h = await NewAsync();
        await h.StoriesOnEpicsAsync();
        var epic = await h.IssueAsync("epic", h.InProgress);
        var paused = await h.IssueAsync("story", h.InProgress, parentId: epic.Id, priority: PriorityLevels.Paused);
        var plain = await h.IssueAsync("story", h.InProgress, parentId: epic.Id);

        var board = Value(await h.Board.GetBoard(default, parked: "cards"));

        Assert.Contains(board.Issues, i => i.Key == h.KeyOf(paused));
        Assert.Contains(board.Issues, i => i.Key == h.KeyOf(plain));
        Assert.Empty(board.ParkedCards!);
        Assert.Empty(board.ParkedCounts!);
        Assert.NotNull(board.Issues.Single(i => i.Key == h.KeyOf(paused)).Parked);
    }

    [Fact]
    public async Task AReaderScopedToOneProject_GetsCountsAndCardsForThatProjectOnly()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        await h.IssueAsync("bug", h.Todo, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.Todo, projectId: hidden, priority: PriorityLevels.Paused);
        await h.IssueAsync("bug", h.Todo, projectId: hidden, priority: PriorityLevels.Paused);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var board = new BoardController(scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48));
        var read = Value(await board.GetBoard(default, parked: "cards"));

        Assert.Equal(new TerminalCountDto(h.Todo, "AER", 1), Assert.Single(read.ParkedCounts!));
        Assert.All(read.ParkedCards!, c => Assert.Equal("AER", c.ProjectKey));
        Assert.Single(read.ParkedCards!);
    }

    // ---- The issue read ----

    [Fact]
    public async Task TheIssueRead_SaysWhyATicketIsParked_ForEachPause()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Todo);
        await h.PausedAsync(epic, Now.AddDays(-2));
        var story = await h.IssueAsync("story", h.Todo, parentId: epic.Id);
        var plain = await h.IssueAsync("bug", h.Todo);

        var read = await IssueProjection.ToDtoAsync(h.Db, h.Actors, story, TestClaims.With(), Now, default);

        Assert.Equal(new ParkedDto(ParkedPauses.Ancestor, h.KeyOf(epic), Now.AddDays(-2), "ann"), read.Parked);
        Assert.Null((await IssueProjection.ToDtoAsync(h.Db, h.Actors, plain, TestClaims.With(), Now, default)).Parked);

        await h.PauseProjectAsync(Now.AddDays(-1), "Bea");

        var inProject = await IssueProjection.ToDtoAsync(h.Db, h.Actors, plain, TestClaims.With(), Now, default);
        Assert.Equal(new ParkedDto(ParkedPauses.Project, null, Now.AddDays(-1), "Bea"), inProject.Parked);
    }
}
