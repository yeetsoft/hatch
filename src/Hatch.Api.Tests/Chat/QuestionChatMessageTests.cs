using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Where a question's own chat message lands and changes: one row per
/// questions-room when it is asked, from either controller that asks one, and
/// the same row edited - its id kept, its revision up - when it is answered,
/// overturned or moved to a new level. No Slack; <see cref="ChatOutbox"/> and
/// an in-memory <see cref="HatchContext"/> are what is under test. The content
/// itself is <see cref="QuestionChatContentTests"/>'s business.
/// </summary>
public class QuestionChatMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AskingThroughIssueThread_QueuesOneRowPerQuestionsRoom()
    {
        var h = await NewAsync();

        var asked = Value(await h.Thread.AddComment(
            h.Key, new CommentCreateRequest("leaf-weighted or child-weighted?", EfHatchComment.Question), default));

        var row = await h.Db.ChatMessages.SingleAsync();
        Assert.Equal(h.QuestionsRoom, row.RoomId);
        Assert.Equal($"comment:{asked.Id}", row.Subject);
        var content = ChatMessageContent.Read(row.Content)!;
        Assert.Equal($"❓ {h.Key} {h.Issue.Title}", content.Title);
        Assert.Equal("leaf-weighted or child-weighted?", content.Body);
    }

    [Fact]
    public async Task AskingThroughWorkController_OnASecondConsecutiveFail_QueuesOneRowPerQuestionsRoom()
    {
        var h = await NewAsync();
        var token = Guid.NewGuid();
        const int playbookId = 9;
        h.Issue.ClaimToken = token;
        await h.Db.SaveChangesAsync();

        await h.LogEventAsync(EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail, playbookId }, Now.AddMinutes(-10));
        h.Db.Verdicts.Add(new EfHatchVerdict
        {
            IssueId = h.Issue.Id, PlaybookId = playbookId, StatusId = h.Issue.StatusId, Verdict = CheckVerdicts.Fail,
            Findings = "still broken", Author = "hatch-agent", ClaimToken = token, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        Value(await h.Work.VerdictWork(h.Key, token, ct: default));

        var row = await h.Db.ChatMessages.SingleAsync();
        Assert.Equal(h.QuestionsRoom, row.RoomId);
        var question = await h.Db.Comments.SingleAsync(c => c.Kind == EfHatchComment.Question);
        Assert.Equal($"comment:{question.Id}", row.Subject);
        Assert.Contains("still broken", ChatMessageContent.Read(row.Content)!.Body);
    }

    [Fact]
    public async Task AnsweringThroughIssueThread_EditsTheSameRow()
    {
        var h = await NewAsync();
        var asked = Value(await h.Thread.AddComment(
            h.Key, new CommentCreateRequest("leaf-weighted or child-weighted?", EfHatchComment.Question), default));
        var before = await h.Db.ChatMessages.SingleAsync();

        Value(await h.Thread.AddComment(
            h.Key, new CommentCreateRequest("leaf-weighted", EfHatchComment.Answer, AnswersId: asked.Id), default));

        var after = await h.Db.ChatMessages.SingleAsync();
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(2, after.Revision);
        var content = ChatMessageContent.Read(after.Content)!;
        Assert.EndsWith($"_{Capitalized(h.Caller.Local!.Name)} said:_ \"leaf-weighted\" [change in Hatch]", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task OverturningALookBackQuestion_EditsTheSameRow()
    {
        var h = await NewAsync(issueTerminal: true);
        var question = new EfHatchComment
        {
            IssueId = h.Issue.Id, Author = "hatch-agent", AuthorKind = ActorKind.Key, Body = "leaf-weighted or child-weighted?",
            Kind = EfHatchComment.Question, Level = QuestionLevels.MergeName, CreatedAt = Now,
        };
        h.Db.Comments.Add(question);
        await h.Db.SaveChangesAsync();
        await h.Outbox.QueueAsync(
            ChatMessageKind.Question, $"comment:{question.Id}", h.ProjectId,
            QuestionChatContent.Build(h.Links, question.Id, h.Key, h.Issue.Title, question.Body, null, QuestionLevels.MergeName),
            default);
        await h.Db.SaveChangesAsync();
        var before = await h.Db.ChatMessages.SingleAsync();

        Assert.IsType<OkObjectResult>((await h.Overturn.Overturn(h.Key, question.Id, new QuestionOverturnRequest("child-weighted"), default)).Result);

        var after = await h.Db.ChatMessages.SingleAsync();
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(2, after.Revision);
        var content = ChatMessageContent.Read(after.Content)!;
        Assert.EndsWith($"_{Capitalized(h.Caller.Local!.Name)} said:_ \"child-weighted\" [change in Hatch]", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task ChangingALevel_EditsTheSameRow()
    {
        var h = await NewAsync();
        var question = new EfHatchComment
        {
            IssueId = h.Issue.Id, Author = h.Caller.Local!.Name, Body = "leaf-weighted or child-weighted?",
            Kind = EfHatchComment.Question,
            Options = Questions.WriteOptions([new QuestionOptionDto("leaf-weighted", Recommended: true), new QuestionOptionDto("child-weighted")]),
            CreatedAt = Now,
        };
        h.Db.Comments.Add(question);
        await h.Db.SaveChangesAsync();
        await h.Outbox.QueueAsync(
            ChatMessageKind.Question, $"comment:{question.Id}", h.ProjectId,
            QuestionChatContent.Build(h.Links, question.Id, h.Key, h.Issue.Title, question.Body, Questions.ReadOptions(question.Options), QuestionLevels.HoldName),
            default);
        await h.Db.SaveChangesAsync();
        var before = await h.Db.ChatMessages.SingleAsync();

        Value(await h.Level.PutQuestionLevel(h.Key, question.Id, new QuestionLevelRequest(QuestionLevels.BuildName), default));

        var after = await h.Db.ChatMessages.SingleAsync();
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(2, after.Revision);
        var content = ChatMessageContent.Read(after.Content)!;
        Assert.Contains("_🔨 Work goes ahead but won't merge until someone answers._", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task TwoWorkspacesBoundToOneProject_EachRoomGetsItsOwnRow()
    {
        var h = await NewAsync();
        var otherWorkspace = await h.Seed.WorkspaceAsync("TGLOBEX", h.ProjectId);
        var otherRoom = await h.Seed.RoomAsync(otherWorkspace, "C1", questions: true);

        var asked = Value(await h.Thread.AddComment(
            h.Key, new CommentCreateRequest("leaf-weighted or child-weighted?", EfHatchComment.Question), default));

        var rows = await h.Db.ChatMessages.OrderBy(m => m.RoomId).ToListAsync();
        Assert.Equal([h.QuestionsRoom, otherRoom], rows.Select(m => m.RoomId).OrderBy(id => id));
        Assert.All(rows, m => Assert.Equal($"comment:{asked.Id}", m.Subject));
    }

    [Fact]
    public async Task AQueuedQuestion_SaysWhenItGoesAhead_AndOffersToStopTheClock()
    {
        var h = await NewAsync();
        await StartClockAsync(h.Db, h.ProjectId);

        var asked = Value(await h.Thread.AddComment(h.Key, EasyQuestion(), default));

        var content = ChatMessageContent.Read((await h.Db.ChatMessages.SingleAsync()).Content)!;
        Assert.Contains("Goes ahead on \"leaf-weighted\" at 13:00 UTC. Easy to undo.", SlackChatProvider.Format(content));
        Assert.Equal(new ChatAction(ChatClockAction.Write(asked.Id), "Stop the clock"), content.Actions![^1]);
    }

    [Fact]
    public async Task AQueuedQuestion_WithNoClock_SaysItWaits()
    {
        var h = await NewAsync();

        Value(await h.Thread.AddComment(h.Key, EasyQuestion(), default));

        var content = ChatMessageContent.Read((await h.Db.ChatMessages.SingleAsync()).Content)!;
        Assert.Contains("No wait is set, so it waits for you.", SlackChatProvider.Format(content));
        Assert.DoesNotContain(content.Actions!, a => a.Label == "Stop the clock");
    }

    [Fact]
    public async Task ALevelSetBackToHold_SaysAPersonSetIt_AsSaved()
    {
        var h = await NewAsync();
        await StartClockAsync(h.Db, h.ProjectId);
        var asked = Value(await h.Thread.AddComment(h.Key, EasyQuestion(), default));

        Value(await h.Level.PutQuestionLevel(h.Key, asked.Id, new QuestionLevelRequest(QuestionLevels.BuildName), default));
        var raised = SlackChatProvider.Format(ChatMessageContent.Read((await h.Db.ChatMessages.SingleAsync()).Content)!);
        Value(await h.Level.PutQuestionLevel(h.Key, asked.Id, new QuestionLevelRequest(QuestionLevels.HoldName), default));
        var held = ChatMessageContent.Read((await h.Db.ChatMessages.SingleAsync()).Content)!;

        Assert.DoesNotContain("Goes ahead on", raised);
        Assert.Contains("A person set its level, so it waits for you.", SlackChatProvider.Format(held));
        Assert.DoesNotContain(held.Actions!, a => a.Label == "Stop the clock");
    }

    [Fact]
    public async Task ALinkedPersonsPress_StopsTheClockAsThem_AndEditsTheMessage()
    {
        var t = await PressedAsync();
        var events = await t.Db.IssueEvents.CountAsync();

        await t.Handler.HandleAsync(t.World.WorkspaceId, t.World.PressClock(), default);

        Assert.Empty(t.Provider.Replies);
        var stop = await t.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.QuestionClockStopped);
        Assert.Equal(t.World.PersonName, stop.Actor);
        Assert.Equal(events + 1, await t.Db.IssueEvents.CountAsync());
        Assert.NotNull((await t.Db.Comments.SingleAsync(c => c.Id == t.World.QuestionId)).ClockStoppedAt);

        var rows = await t.Db.ChatMessages.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            var content = ChatMessageContent.Read(row.Content)!;
            Assert.Equal(2, row.Revision);
            Assert.Contains("The clock is stopped. It waits for you.", SlackChatProvider.Format(content));
            Assert.DoesNotContain(content.Actions!, a => a.Id == ChatClockAction.Write(t.World.QuestionId));
        });
    }

    [Fact]
    public async Task ASecondPressOnAStoppedClock_WritesNothing_AndSaysNothing()
    {
        var t = await PressedAsync();
        await t.Handler.HandleAsync(t.World.WorkspaceId, t.World.PressClock(), default);
        var before = await PressWorld.SnapshotAsync(t.Db);

        await t.Handler.HandleAsync(t.World.WorkspaceId, t.World.PressClock(), default);

        Assert.Empty(t.Provider.Replies);
        Assert.Equal(before, await PressWorld.SnapshotAsync(t.Db));
    }

    [Theory]
    [InlineData("no-link", "Link your Slack account to answer from here")]
    [InlineData("cannot-see", "Your Hatch account cannot see this project")]
    [InlineData("answered", "This question already has an answer")]
    [InlineData("settled", "The work already went ahead on this question")]
    [InlineData("not-ours", "This button no longer works")]
    [InlineData("no-question", "This button no longer works")]
    public async Task ARefusedStop_WritesNothing_AndTellsThePresserWhy(string refusal, string title)
    {
        var t = await PressedAsync(wallOn: refusal == "cannot-see");
        var press = t.World.PressClock();
        switch (refusal)
        {
            case "no-link":
                press = t.World.PressClock(member: "U404");
                break;
            case "cannot-see":
                var other = await new ChatOutboxSeed(t.Db, PressWorld.Now).ProjectAsync("OTH");
                t.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = t.World.Person, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = PressWorld.Now });
                t.Db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = t.World.Person, ProjectId = other });
                break;
            case "answered":
                t.Db.Comments.Add(new EfHatchComment
                {
                    IssueId = t.World.IssueId, Author = "Grace", AuthorKind = ActorKind.Person, Body = "child-weighted",
                    Kind = EfHatchComment.Answer, AnswersId = t.World.QuestionId, CreatedAt = PressWorld.Now,
                });
                break;
            case "settled":
                (await t.Db.Comments.SingleAsync(c => c.Id == t.World.QuestionId)).SettledAt = PressWorld.Now;
                break;
            case "not-ours":
                press = press with { MessageId = "1.1" };
                break;
            default:
                press = press with { ActionId = ChatClockAction.Write(t.World.QuestionId + 1000) };
                break;
        }
        await t.Db.SaveChangesAsync();
        var before = await PressWorld.SnapshotAsync(t.Db);

        await t.Handler.HandleAsync(t.World.WorkspaceId, press, default);

        Assert.Equal(title, Assert.Single(t.Provider.Replies).Content.Title);
        Assert.Equal(before, await PressWorld.SnapshotAsync(t.Db));
        Assert.Null((await t.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == t.World.QuestionId)).ClockStoppedAt);
    }

    [Fact]
    public async Task AnAnswerButtonsPress_IsNotTheStopHandlers()
    {
        var t = await PressedAsync();
        var before = await PressWorld.SnapshotAsync(t.Db);

        await t.Handler.HandleAsync(t.World.WorkspaceId, t.World.Press(), default);

        Assert.Empty(t.Provider.Replies);
        Assert.Equal(before, await PressWorld.SnapshotAsync(t.Db));
    }

    private static CommentCreateRequest EasyQuestion() => new(
        "leaf-weighted or child-weighted?", EfHatchComment.Question,
        Options: [new QuestionOptionDto("leaf-weighted", Recommended: true), new QuestionOptionDto("child-weighted")],
        Undo: QuestionUndo.Easy);

    private static async Task StartClockAsync(HatchContext db, int projectId)
    {
        var project = await db.Projects.SingleAsync(p => p.Id == projectId);
        project.QuestionClockEasyMinutes = 60;
        project.QuestionClockLevel = QuestionLevels.BuildName;
        await db.SaveChangesAsync();
    }

    private sealed record Pressed(
        HatchContext Db, PressWorld World, FakeChatProvider Provider, QuestionClockPressHandler Handler);

    private static async Task<Pressed> PressedAsync(bool wallOn = false)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var appDb = RosterSeed.NewAppDb();
        var world = await PressWorld.SeedAsync(db, appDb);
        var provider = new FakeChatProvider();
        var handler = new QuestionClockPressHandler(
            PressWorld.Presses(db, appDb, wallOn), provider, new ChatLinks(Options.Create(new HatchOptions())),
            NullLogger<QuestionClockPressHandler>.Instance);

        return new Pressed(db, world, provider, handler);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    private static async Task<Harness> NewAsync(bool issueTerminal = false)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var time = new FakeTimeProvider(Now);
        var seed = new ChatOutboxSeed(db, Now);

        var projectId = await seed.ProjectAsync("HA");
        var workspace = await seed.WorkspaceAsync("TACME", projectId);
        var questionsRoom = await seed.RoomAsync(workspace, "C1", questions: true);

        var inProgress = new EfHatchStatus { Name = "In Progress", SortOrder = 20 };
        var checking = new EfHatchStatus { Name = "Checking", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true };
        db.Statuses.AddRange(inProgress, checking, done);
        await db.SaveChangesAsync();

        var issue = new EfHatchIssue
        {
            ProjectId = projectId, Number = 1, Type = "story", Title = "Rank weighting", Description = "",
            StatusId = issueTerminal ? done.Id : checking.Id, Rank = 1024,
            CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var outbox = new ChatOutbox(db, time);
        var actors = new StubActorDirectory();
        var caller = new WorkControllerTests.StubCallerIdentity { Local = new Actor(ActorKind.Person, Guid.NewGuid(), "nathan") };
        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new AuthOptions()), new StubHatchRevision());

        return new Harness(db, seed, outbox, links, issue, projectId, questionsRoom, caller)
        {
            Thread = new IssueThreadController(db, caller, time, outbox, links),
            Work = new WorkController(
                db, actors, TestClaims.With(), time, Options.Create(new HatchOptions()), new RankService(db),
                caller, runners, chatOutbox: outbox, links: links),
            Overturn = new QuestionOverturnController(db, new RankService(db), caller, time, outbox, links),
            Level = new QuestionLevelController(db, caller, time, outbox, links),
        };
    }

    private sealed class Harness(
        HatchContext db, ChatOutboxSeed seed, ChatOutbox outbox, ChatLinks links,
        EfHatchIssue issue, int projectId, int questionsRoom, WorkControllerTests.StubCallerIdentity caller)
    {
        public HatchContext Db { get; } = db;
        public ChatOutboxSeed Seed { get; } = seed;
        public ChatOutbox Outbox { get; } = outbox;
        public ChatLinks Links { get; } = links;
        public EfHatchIssue Issue { get; } = issue;
        public int ProjectId { get; } = projectId;
        public int QuestionsRoom { get; } = questionsRoom;
        public WorkControllerTests.StubCallerIdentity Caller { get; } = caller;
        public string Key => $"HA-{Issue.Number}";

        public required IssueThreadController Thread { get; init; }
        public required WorkController Work { get; init; }
        public required QuestionOverturnController Overturn { get; init; }
        public required QuestionLevelController Level { get; init; }

        public async Task LogEventAsync(string kind, object? payload, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = Issue.Id, Actor = "hatch-agent", Kind = kind,
                Payload = payload is null ? null : System.Text.Json.JsonSerializer.Serialize(payload), At = at,
            });
            await Db.SaveChangesAsync();
        }
    }

    private static string Capitalized(string name) => char.ToUpperInvariant(name[0]) + name[1..];
}
