using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The sweep that settles waiting questions, on the in-memory provider: what it settles, what it leaves, what it
/// writes, and that a second run changes nothing. The race between two sweeps is in
/// <see cref="QuestionSettleJobDatabaseTests"/>, since only a real database can lock a row.
/// </summary>
public class QuestionSettleJobTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static async Task<(QuestionSettleWorld World, QuestionSettleJob Job, FakeTimeProvider Time)> NewAsync(
        int? easy = 60, int? hard = 1440, string? level = QuestionLevels.BuildName, ChatOutbox? outbox = null, ChatLinks? links = null,
        string? hardLevel = null)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, easy, hard, level, hardLevel: hardLevel);
        var time = new FakeTimeProvider(Now);
        return (world, new QuestionSettleJob(db, time, NullLogger<QuestionSettleJob>.Instance, outbox, links), time);
    }

    private static async Task<EfHatchComment> ReadAsync(QuestionSettleWorld w, EfHatchComment question) =>
        await w.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == question.Id);

    private static Task<List<EfHatchIssueEvent>> LevelEventsAsync(QuestionSettleWorld w) =>
        w.Db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.QuestionLevelChanged).ToListAsync();

    [Fact]
    public async Task AnEasyQuestionPastItsWait_IsSettledToTheProjectsLevel_WithOneEventFromTheBoard()
    {
        var (w, job, _) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-61));

        await job.RunAsync(default);

        var read = await ReadAsync(w, question);
        Assert.Equal(QuestionLevels.BuildName, read.Level);
        Assert.Equal(Now, read.SettledAt);

        var e = Assert.Single(await LevelEventsAsync(w));
        Assert.Equal(issue.Id, e.IssueId);
        Assert.Equal(DecisionsReport.BoardName, e.Actor);
        Assert.Equal(Now, e.At);
        using var payload = JsonDocument.Parse(e.Payload!);
        var root = payload.RootElement;
        Assert.Equal(question.Id, root.GetProperty("questionId").GetInt64());
        Assert.Equal("hold", root.GetProperty("from").GetString());
        Assert.Equal("build", root.GetProperty("to").GetString());
        Assert.True(root.GetProperty("settled").GetBoolean());
        Assert.Equal("easy", root.GetProperty("grade").GetString());
        Assert.Equal(60, root.GetProperty("waitMinutes").GetInt32());
        Assert.Equal("per-node", read.SettledOn);
        Assert.Equal("per-node", root.GetProperty("option").GetString());
        Assert.False(root.GetProperty("needsPerson").GetBoolean());
    }

    [Fact]
    public async Task ARecommendationThatNeedsAPerson_IsSettledOnTheFallback_AndSaysSo()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-59), options: QuestionSettleWorld.Chore);

        await job.RunAsync(default);
        Assert.Null((await ReadAsync(w, question)).SettledOn);

        time.Advance(TimeSpan.FromMinutes(2));
        await job.RunAsync(default);

        var read = await ReadAsync(w, question);
        Assert.Equal("skip", read.SettledOn);
        Assert.Equal(QuestionLevels.BuildName, read.Level);
        using var payload = JsonDocument.Parse(Assert.Single(await LevelEventsAsync(w)).Payload!);
        Assert.Equal("skip", payload.RootElement.GetProperty("option").GetString());
        Assert.True(payload.RootElement.GetProperty("needsPerson").GetBoolean());
    }

    [Fact]
    public async Task AHardQuestion_WaitsTheHardWait_AndSettlesToMergeWhenTheClockSaysMerge()
    {
        var (w, job, _) = await NewAsync(level: QuestionLevels.MergeName);
        var issue = await w.IssueAsync();
        var young = await w.AskAsync(issue, QuestionUndo.Hard, Now.AddMinutes(-1439));
        var old = await w.AskAsync(issue, QuestionUndo.Hard, Now.AddMinutes(-1441));

        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, young)).SettledAt);
        Assert.Equal(QuestionLevels.MergeName, (await ReadAsync(w, old)).Level);
        var e = Assert.Single(await LevelEventsAsync(w));
        using var payload = JsonDocument.Parse(e.Payload!);
        Assert.Equal("hard", payload.RootElement.GetProperty("grade").GetString());
        Assert.Equal(1440, payload.RootElement.GetProperty("waitMinutes").GetInt32());
    }

    [Fact]
    public async Task FiftyNineMinutesWaits_AndSixtyOneSettles()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-59));

        await job.RunAsync(default);
        Assert.Null((await ReadAsync(w, question)).SettledAt);

        time.Advance(TimeSpan.FromMinutes(2));
        await job.RunAsync(default);

        Assert.Equal(Now.AddMinutes(2), (await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task AProjectWithNoClock_SettlesNothing_EvenAtSixtyOneDays()
    {
        var (w, job, _) = await NewAsync(easy: null, hard: null, level: null);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddDays(-61));

        await job.RunAsync(default);

        var read = await ReadAsync(w, question);
        Assert.Null(read.Level);
        Assert.Null(read.SettledAt);
        Assert.Empty(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task ADangerousTicket_AndATicketUnderADangerousAncestor_StillHold()
    {
        var (w, job, _) = await NewAsync();
        var flagged = await w.IssueAsync(dangerous: "runs a load test");
        var epic = await w.IssueAsync("epic", dangerous: "deletes a database");
        var story = await w.IssueAsync(parentId: epic.Id);
        var task = await w.IssueAsync("task", parentId: story.Id);
        var onFlagged = await w.AskAsync(flagged, QuestionUndo.Easy, Now.AddDays(-2));
        var onTask = await w.AskAsync(task, QuestionUndo.Easy, Now.AddDays(-2));

        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, onFlagged)).SettledAt);
        Assert.Null((await ReadAsync(w, onTask)).SettledAt);
        Assert.Empty(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task AnAncestorLoop_DoesNotHangTheSweep_AndSettlesWhereNothingIsDangerous()
    {
        var (w, job, _) = await NewAsync();
        var a = await w.IssueAsync();
        var b = await w.IssueAsync(parentId: a.Id);
        a.ParentId = b.Id;
        await w.Db.SaveChangesAsync();
        var question = await w.AskAsync(a, QuestionUndo.Easy, Now.AddDays(-1));

        await job.RunAsync(default);

        Assert.NotNull((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task EveryOtherQuestion_IsLeftAlone()
    {
        var (w, job, _) = await NewAsync();
        var live = await w.IssueAsync();
        var closed = await w.IssueAsync(status: w.Done);
        var parked = await w.IssueAsync(status: w.Deferred);
        var old = Now.AddDays(-3);

        var answered = await w.AskAsync(live, QuestionUndo.Easy, old);
        w.Db.Comments.Add(new EfHatchComment
        {
            IssueId = live.Id, Author = "person", Body = "yes", Kind = EfHatchComment.Answer, AnswersId = answered.Id, CreatedAt = Now.AddDays(-2),
        });
        await w.Db.SaveChangesAsync();

        var terminal = await w.AskAsync(closed, QuestionUndo.Easy, old);
        var deferred = await w.AskAsync(parked, QuestionUndo.Easy, old);
        var personBuild = await w.AskAsync(live, QuestionUndo.Easy, old, level: QuestionLevels.BuildName);
        var personMerge = await w.AskAsync(live, QuestionUndo.Easy, old, level: QuestionLevels.MergeName);
        var noGrade = await w.AskAsync(live, null, old);
        var noRecommendation = await w.AskAsync(live, QuestionUndo.Easy, old, options: [new QuestionOptionDto("a"), new QuestionOptionDto("b")]);
        var needsPerson = await w.AskAsync(live, QuestionUndo.Easy, old, options: [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true)]);
        var prose = await w.AskAsync(live, QuestionUndo.Easy, old, prose: true);

        await job.RunAsync(default);

        foreach (var question in new[] { answered, terminal, deferred, personBuild, personMerge, noGrade, noRecommendation, needsPerson, prose })
            Assert.Null((await ReadAsync(w, question)).SettledAt);
        Assert.Equal(QuestionLevels.BuildName, (await ReadAsync(w, personBuild)).Level);
        Assert.Equal(QuestionLevels.MergeName, (await ReadAsync(w, personMerge)).Level);
        Assert.Empty(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task TwoRuns_WriteOneEvent_AndASettledQuestionKeepsItsFirstTime()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));

        await job.RunAsync(default);
        time.Advance(TimeSpan.FromMinutes(5));
        await job.RunAsync(default);

        Assert.Single(await LevelEventsAsync(w));
        Assert.Equal(Now, (await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task ALevelAPersonLowersAfterSettling_StaysAtHold()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
        await job.RunAsync(default);

        var row = await w.Db.Comments.SingleAsync(c => c.Id == question.Id);
        row.Level = QuestionLevels.HoldName;
        await w.Db.SaveChangesAsync();
        time.Advance(TimeSpan.FromHours(3));
        await job.RunAsync(default);

        Assert.Equal(QuestionLevels.HoldName, (await ReadAsync(w, question)).Level);
        Assert.Single(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task ALevelAPersonSetsAfterSettling_IsNotSettledAgain_OnAnyLaterSweep()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
        await job.RunAsync(default);

        // What QuestionLevelController writes for a person's change.
        var row = await w.Db.Comments.SingleAsync(c => c.Id == question.Id);
        row.Level = QuestionLevels.HoldName;
        row.SettledAt = null;
        row.PersonLevelAt = time.GetUtcNow();
        await w.Db.SaveChangesAsync();
        time.Advance(TimeSpan.FromHours(3));
        await job.RunAsync(default);
        await job.RunAsync(default);

        var read = await ReadAsync(w, question);
        Assert.Equal(QuestionLevels.HoldName, read.Level);
        Assert.Null(read.SettledAt);
        Assert.Single(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task AQuestionAPersonSetALevelOn_ThatWasNeverSettled_IsLeftAtHold()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
        var row = await w.Db.Comments.SingleAsync(c => c.Id == question.Id);
        row.PersonLevelAt = Now.AddMinutes(-30);
        await w.Db.SaveChangesAsync();

        await job.RunAsync(default);
        time.Advance(TimeSpan.FromHours(3));
        await job.RunAsync(default);

        var read = await ReadAsync(w, question);
        Assert.Equal(QuestionLevels.HoldName, QuestionLevels.Normalise(read.Level));
        Assert.Null(read.SettledAt);
        Assert.Empty(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task ASettledQuestion_ReadsAsALookBack_AtBothLevels()
    {
        foreach (var level in new[] { QuestionLevels.BuildName, QuestionLevels.MergeName })
        {
            var (w, job, _) = await NewAsync(level: level);
            var issue = await w.IssueAsync();
            var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
            var before = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default));
            Assert.False(before.LookBack);
            Assert.Null(before.SettledAt);

            await job.RunAsync(default);

            var after = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default));
            Assert.Equal(question.Id, after.Id);
            Assert.Equal(level, after.Level);
            Assert.True(after.LookBack);
            Assert.Equal(Now, after.SettledAt);
            Assert.Equal(QuestionStand.LookBack, (await Questions.StandingAsync(w.Db, question.Id, default))!.Stand);
        }
    }

    [Fact]
    public async Task SettlingRequeuesTheQuestionsChatMessage_AtTheNewLevel()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var time = new FakeTimeProvider(Now);
        var seed = new ChatOutboxSeed(db, Now);
        var projectId = await seed.ProjectAsync("HA");
        var workspace = await seed.WorkspaceAsync("TACME", projectId);
        await seed.RoomAsync(workspace, "C1", questions: true);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, 60, 1440, QuestionLevels.BuildName, projectId);
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var outbox = new ChatOutbox(db, time);
        var job = new QuestionSettleJob(db, time, NullLogger<QuestionSettleJob>.Instance, outbox, links);

        var issue = await world.IssueAsync();
        var question = await world.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
        await outbox.QueueAsync(
            ChatMessageKind.Question, $"comment:{question.Id}", projectId,
            QuestionChatContent.Build(links, question.Id, $"HA-{issue.Number}", issue.Title, question.Body, Questions.ReadOptions(question.Options), QuestionLevels.HoldName),
            default);
        await db.SaveChangesAsync();
        var before = await db.ChatMessages.SingleAsync();

        await job.RunAsync(default);

        var after = await db.ChatMessages.SingleAsync();
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(2, after.Revision);
        var text = SlackChatProvider.Format(ChatMessageContent.Read(after.Content)!);
        Assert.Contains("_🔨 Work goes ahead but won't merge until someone answers._", text);
        Assert.Contains("The board went ahead on \"per-node\" at 12:00 UTC, after the 1-hour wait for easy questions, at build.", text);
        Assert.DoesNotContain("Stop the clock", after.Content);
        Assert.DoesNotContain("needed a person", text);
    }

    [Fact]
    public void TheMessageOfASettleOnTheFallback_NamesIt_AboveTheLevel()
    {
        var links = new ChatLinks(Options.Create(new HatchOptions()));

        var text = SlackChatProvider.Format(QuestionChatContent.Build(
            links, 1, "AER-1", "issue", "Which?", QuestionSettleWorld.Chore, QuestionLevels.BuildName,
            settle: QuestionSettleNotes.Settled(
                new QuestionSettling.Settling(QuestionUndo.Easy, 60, QuestionLevels.BuildName, "skip", true), Now)));

        var went = text.IndexOf("The board went ahead on \"skip\" at ", StringComparison.Ordinal);
        var needed = text.IndexOf("The recommendation needed a person, and nobody was there.", StringComparison.Ordinal);
        var level = text.IndexOf("Work goes ahead", StringComparison.Ordinal);
        Assert.True(went >= 0 && went < needed && needed < level, text);
    }

    // ---- The forecast the sweep itself decides by ----

    [Fact]
    public async Task AQuestionAskedTwentyMinutesAgo_ForecastsFortyMinutesOnAtPerNode()
    {
        var (w, _, _) = await NewAsync(easy: 60, hard: 1440, level: QuestionLevels.BuildName);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-20));

        var read = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default));

        Assert.Equal(Now.AddMinutes(40), read.Settle!.At);
        Assert.Equal("per-node", read.Settle.Option);
        Assert.Null(read.Settle.Why);
    }

    [Fact]
    public async Task AStoppedClock_ReadsStopped_AndStaysAtHoldPastItsWait_WhileASiblingSettles()
    {
        var (w, job, time) = await NewAsync(easy: 60, hard: 1440, level: QuestionLevels.BuildName);
        var issue = await w.IssueAsync();
        var stopped = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-20));
        var sibling = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-20));

        var outcome = await QuestionClockStop.StopAsync(w.Db, issue.Id, stopped.Id, "Nathan", Now, null, null, default);
        Assert.Equal(QuestionClockStopOutcome.Stopped, outcome);

        var readAfterStop = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default), q => q.Id == stopped.Id);
        Assert.Equal(QuestionSettling.WhyCodes.Stopped, readAfterStop.Settle!.Why);
        Assert.Null(readAfterStop.Settle.At);

        time.Advance(TimeSpan.FromMinutes(41));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, stopped)).SettledAt);
        var siblingRow = await ReadAsync(w, sibling);
        Assert.Equal(QuestionLevels.BuildName, siblingRow.Level);
        Assert.Equal(60, siblingRow.SettledWaitMinutes);
    }

    [Fact]
    public async Task ADangerousAncestor_ReadsDangerousInTheForecast()
    {
        var (w, _, _) = await NewAsync();
        var epic = await w.IssueAsync("epic", dangerous: "deletes a database");
        var task = await w.IssueAsync("task", parentId: epic.Id);
        var question = await w.AskAsync(task, QuestionUndo.Easy, Now.AddDays(-2));

        var read = Assert.Single(await Questions.ForIssueAsync(w.Db, task.Id, default));

        Assert.Equal(QuestionSettling.WhyCodes.Dangerous, read.Settle!.Why);
        Assert.Null(read.Settle.At);
    }

    // ---- Parked: the clock does not run while the ticket is paused ----

    public enum ParkedBy { Itself, AnAncestor, ItsProject }

    [Fact]
    public async Task TheQuestionASplitNames_DoesNotSettle_AndSettlesOnceTheMarkIsTakenBack()
    {
        var (w, job, time) = await NewAsync(easy: 60);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);
        async Task MarkAsync(bool marked)
        {
            var row = await w.Db.Issues.FirstAsync(i => i.Id == issue.Id);
            row.SplitAskedAt = marked ? time.GetUtcNow() : null;
            row.SplitAskedQuestionId = marked ? question.Id : null;
            await w.Db.SaveChangesAsync();
        }

        await MarkAsync(true);
        time.Advance(TimeSpan.FromDays(3));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
        var read = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time)).Settle!;
        Assert.Equal(QuestionSettling.WhyCodes.Split, read.Why);
        Assert.Null(read.At);

        // The time marked still counts toward the wait, so it is long overdue.
        await MarkAsync(false);
        await job.RunAsync(default);

        Assert.NotNull((await ReadAsync(w, question)).SettledAt);
    }

    [Theory]
    [InlineData(ParkedBy.Itself)]
    [InlineData(ParkedBy.AnAncestor)]
    [InlineData(ParkedBy.ItsProject)]
    public async Task AParkedQuestion_DoesNotSettle_AndSettlesFortyMinutesAfterTheTicketComesBack(ParkedBy by)
    {
        var (w, job, time) = await NewAsync(easy: 60);
        var epic = await w.IssueAsync("epic");
        var issue = await w.IssueAsync(parentId: epic.Id);
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);
        Task ParkAsync(bool parked) => by switch
        {
            ParkedBy.Itself => w.SetPriorityAsync(issue, parked ? PriorityLevels.Paused : null, time.GetUtcNow()),
            ParkedBy.AnAncestor => w.SetPriorityAsync(epic, parked ? PriorityLevels.Paused : null, time.GetUtcNow()),
            _ => w.SetProjectPriorityAsync(parked ? ProjectPriorities.Paused : ProjectPriorities.Normal, time.GetUtcNow()),
        };
        async Task<QuestionSettleDto> ReadSettleAsync() =>
            Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time)).Settle!;

        time.Advance(TimeSpan.FromMinutes(20));
        await ParkAsync(true);
        time.Advance(TimeSpan.FromDays(3));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
        var parkedRead = await ReadSettleAsync();
        Assert.Equal(QuestionSettling.WhyCodes.Parked, parkedRead.Why);
        Assert.Null(parkedRead.At);

        await ParkAsync(false);
        var back = time.GetUtcNow();
        var returned = await ReadSettleAsync();
        Assert.Null(returned.Why);
        Assert.Equal(back.AddMinutes(40), returned.At);

        time.Advance(TimeSpan.FromMinutes(39));
        await job.RunAsync(default);
        Assert.Null((await ReadAsync(w, question)).SettledAt);

        time.Advance(TimeSpan.FromMinutes(1));
        await job.RunAsync(default);
        Assert.Equal(back.AddMinutes(40), (await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task TimeParkedBeforeTheQuestionWasAsked_ChangesNothing()
    {
        var (w, job, time) = await NewAsync(easy: 60);
        var issue = await w.IssueAsync();
        await w.SetPriorityAsync(issue, PriorityLevels.Paused, Now.AddHours(-5));
        await w.SetPriorityAsync(issue, null, Now.AddHours(-2));
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now.AddMinutes(-59));

        var read = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time));
        Assert.Equal(Now.AddMinutes(1), read.Settle!.At);

        time.Advance(TimeSpan.FromMinutes(1));
        await job.RunAsync(default);

        Assert.NotNull((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task AClockAPersonStopped_StaysStopped_WhenTheTicketComesBack()
    {
        var (w, job, time) = await NewAsync(easy: 60);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);
        await QuestionClockStop.StopAsync(w.Db, issue.Id, question.Id, "person", Now, null, null, default);

        await w.SetPriorityAsync(issue, PriorityLevels.Paused, Now);
        var parked = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time));
        Assert.Equal(QuestionSettling.WhyCodes.Stopped, parked.Settle!.Why);

        time.Advance(TimeSpan.FromHours(2));
        await w.SetPriorityAsync(issue, null, time.GetUtcNow());
        time.Advance(TimeSpan.FromHours(2));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
        var back = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time));
        Assert.Equal(QuestionSettling.WhyCodes.Stopped, back.Settle!.Why);
    }

    [Fact]
    public async Task ParkingAndReturning_EachPutTheQuestionsChatMessageRight_AndAQuietMinuteEditsNothing()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var time = new FakeTimeProvider(Now);
        var seed = new ChatOutboxSeed(db, Now);
        var projectId = await seed.ProjectAsync("HA");
        var workspace = await seed.WorkspaceAsync("TACME", projectId);
        await seed.RoomAsync(workspace, "C1", questions: true);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, 60, 1440, QuestionLevels.BuildName, projectId);
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var outbox = new ChatOutbox(db, time);
        var job = new QuestionSettleJob(db, time, NullLogger<QuestionSettleJob>.Instance, outbox, links);

        var issue = await world.IssueAsync();
        var question = await world.AskAsync(issue, QuestionUndo.Easy, Now);
        await outbox.QueueAsync(
            ChatMessageKind.Question, $"comment:{question.Id}", projectId,
            QuestionChatContent.Build(
                links, question.Id, $"HA-{issue.Number}", issue.Title, question.Body, Questions.ReadOptions(question.Options),
                QuestionLevels.HoldName, settle: await QuestionSettleNotes.ReadAsync(db, Now, question.Id, default)),
            default);
        await db.SaveChangesAsync();

        async Task<(int Revision, string Text, string Content)> RunAsync()
        {
            await job.RunAsync(default);
            var row = await db.ChatMessages.AsNoTracking().SingleAsync();
            return (row.Revision, SlackChatProvider.Format(ChatMessageContent.Read(row.Content)!), row.Content);
        }

        time.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(1, (await RunAsync()).Revision);

        await world.SetPriorityAsync(issue, PriorityLevels.Paused, time.GetUtcNow());
        var parked = await RunAsync();
        Assert.Equal(2, parked.Revision);
        Assert.Contains("The clock is stopped because the ticket is parked.", parked.Text);
        Assert.DoesNotContain("Goes ahead on", parked.Text);
        Assert.DoesNotContain("Stop the clock", parked.Content);

        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, (await RunAsync()).Revision);

        await world.SetPriorityAsync(issue, null, time.GetUtcNow());
        var back = await RunAsync();
        Assert.Equal(3, back.Revision);
        Assert.Contains("Goes ahead on \"per-node\" at 14:00 UTC.", back.Text);
        Assert.Contains("Stop the clock", back.Content);
    }

    // ---- A level for each grade ----

    /// <summary>One easy and one hard question, both asked <paramref name="ago"/>, swept once; the levels they read after.</summary>
    private static async Task<(string? Easy, string? Hard)> SweepBothAsync(
        QuestionSettleWorld w, QuestionSettleJob job, TimeSpan ago)
    {
        var issue = await w.IssueAsync();
        var easy = await w.AskAsync(issue, QuestionUndo.Easy, Now - ago);
        var hard = await w.AskAsync(issue, QuestionUndo.Hard, Now - ago);

        await job.RunAsync(default);

        return ((await ReadAsync(w, easy)).Level, (await ReadAsync(w, hard)).Level);
    }

    [Fact]
    public async Task EasyAndHardQuestionsOnOneProject_SettleToTheirOwnLevels()
    {
        var (w, job, _) = await NewAsync(level: QuestionLevels.MergeName, hardLevel: QuestionLevels.BuildName);

        var levels = await SweepBothAsync(w, job, TimeSpan.FromDays(2));

        Assert.Equal((QuestionLevels.MergeName, QuestionLevels.BuildName), levels);
    }

    [Fact]
    public async Task WithEveryOwnerAway_EachGradeStillSettlesToItsOwnLevel()
    {
        var (w, job, _) = await NewAsync(easy: 4320, hard: 5760, level: QuestionLevels.MergeName, hardLevel: QuestionLevels.BuildName);
        await w.SetAwayWaitsAsync(60, 120);
        await w.AddOwnerAsync(awayUntil: Now.AddDays(2));

        var levels = await SweepBothAsync(w, job, TimeSpan.FromHours(3));

        Assert.Equal((QuestionLevels.MergeName, QuestionLevels.BuildName), levels);
    }

    [Fact]
    public async Task AProjectWithTheOneLevelFromBefore_SettlesBothGradesToIt()
    {
        var (w, job, _) = await NewAsync(level: QuestionLevels.MergeName);

        var levels = await SweepBothAsync(w, job, TimeSpan.FromDays(2));

        Assert.Equal((QuestionLevels.MergeName, QuestionLevels.MergeName), levels);
    }

    // ---- Away: while every owner is away, the project's second pair applies ----

    [Fact]
    public async Task WithTheOnlyOwnerAway_AnEasyQuestionSettlesAtTheAwayWait_AndWithThemBackItDoesNot()
    {
        var (w, job, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        var owner = await w.AddOwnerAsync(awayUntil: Now.AddDays(2));
        var issue = await w.IssueAsync();
        var away = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Equal(QuestionLevels.BuildName, (await ReadAsync(w, away)).Level);
        Assert.Equal(60, (await ReadAsync(w, away)).SettledWaitMinutes);

        // Back: the row is cleared, and a question asked now waits the usual day.
        await w.ClearAwayAsync(owner);
        var back = await w.AskAsync(issue, QuestionUndo.Easy, time.GetUtcNow());
        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, back)).SettledAt);
    }

    [Fact]
    public async Task WhenTheAwayTimePasses_TheUsualWaitIsInForceAgain_WithNothingStoredToUndo()
    {
        var (w, job, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        await w.AddOwnerAsync(awayUntil: Now.AddMinutes(30));
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task WithTwoOwnersAndOneAway_TheUsualPairApplies()
    {
        var (w, job, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        await w.AddOwnerAsync(awayUntil: Now.AddDays(2));
        await w.AddOwnerAsync(awayUntil: null);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task WithNoOwner_TheUsualPairApplies()
    {
        var (w, job, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task AnApproverAwayIsNotAnOwnerAway()
    {
        var (w, job, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        await w.AddOwnerAsync(awayUntil: null);
        await w.AddOwnerAsync(awayUntil: Now.AddDays(2), role: ProjectMemberRole.Approver);
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Null((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task AProjectWithOnlyAnAwayWait_StillSettlesWhenItsOwnersAreAway()
    {
        var (w, job, time) = await NewAsync(easy: null, hard: null);
        await w.SetAwayWaitsAsync(60, null);
        await w.AddOwnerAsync(awayUntil: Now.AddDays(2));
        var issue = await w.IssueAsync();
        var question = await w.AskAsync(issue, QuestionUndo.Easy, Now);

        time.Advance(TimeSpan.FromMinutes(61));
        await job.RunAsync(default);

        Assert.Equal(QuestionLevels.BuildName, (await ReadAsync(w, question)).Level);
    }

    [Fact]
    public async Task TheForecast_ShowsTheAwayTime_WhileEveryOwnerIsAway_AndTheUsualOneAfter()
    {
        var (w, _, time) = await NewAsync(easy: 1440, hard: 2880);
        await w.SetAwayWaitsAsync(60, null);
        var owner = await w.AddOwnerAsync(awayUntil: Now.AddDays(2));
        var issue = await w.IssueAsync();
        await w.AskAsync(issue, QuestionUndo.Easy, Now);

        var away = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time));
        Assert.Equal(Now.AddMinutes(60), away.Settle!.At);

        await w.ClearAwayAsync(owner);
        var back = Assert.Single(await Questions.ForIssueAsync(w.Db, issue.Id, default, time));
        Assert.Equal(Now.AddMinutes(1440), back.Settle!.At);
    }

    // ---- The board's human-work question settles to the action it stores ----

    private static Task<List<EfHatchIssueEvent>> HumanWorkEventsAsync(QuestionSettleWorld w) =>
        w.Db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync();

    [Fact]
    public async Task AfterTheEasyWait_TheHumanWorkQuestion_MarksTheTicket_ByTheBoard_AndStaysUnanswered()
    {
        var (w, job, _) = await NewAsync();
        var issue = await w.IssueAsync();
        var question = await w.AskHumanWorkAsync(issue, Now.AddMinutes(-61));

        await job.RunAsync(default);

        Assert.True((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        var e = Assert.Single(await HumanWorkEventsAsync(w));
        Assert.Equal(DecisionsReport.BoardName, e.Actor);
        Assert.Equal(Now, e.At);
        using var payload = JsonDocument.Parse(e.Payload!);
        Assert.Equal("inherit", payload.RootElement.GetProperty("from").GetString());
        Assert.Equal("human", payload.RootElement.GetProperty("to").GetString());
        Assert.Equal(question.Id, payload.RootElement.GetProperty("questionId").GetInt64());

        var read = await ReadAsync(w, question);
        Assert.Equal(HumanWorkAsks.MakeHumanWork, read.SettledOn);
        Assert.Equal(Now, read.SettledAt);
        Assert.Empty(await w.Db.Comments.AsNoTracking().Where(c => c.AnswersId == question.Id).ToListAsync());
        Assert.Single(await LevelEventsAsync(w));
    }

    [Fact]
    public async Task BeforeTheEasyWait_TheHumanWorkQuestion_MarksNothing()
    {
        var (w, job, _) = await NewAsync();
        var issue = await w.IssueAsync();
        await w.AskHumanWorkAsync(issue, Now.AddMinutes(-59));

        await job.RunAsync(default);

        Assert.Null((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        Assert.Empty(await HumanWorkEventsAsync(w));
    }

    public enum Holds { NoWait, Dangerous, Parked, ClockStopped, NoGrade, NoPlaceStored }

    [Theory]
    [InlineData(Holds.NoWait)]
    [InlineData(Holds.Dangerous)]
    [InlineData(Holds.Parked)]
    [InlineData(Holds.ClockStopped)]
    [InlineData(Holds.NoGrade)]
    public async Task TheHumanWorkQuestion_HoldsAsItAlwaysDid_AndMarksNothing(Holds hold)
    {
        var (w, job, _) = await NewAsync(easy: hold == Holds.NoWait ? null : 60);
        var issue = await w.IssueAsync(dangerous: hold == Holds.Dangerous ? "runs a load test" : null);
        var question = await w.AskHumanWorkAsync(issue, Now.AddDays(-2), undo: hold == Holds.NoGrade ? null : QuestionUndo.Easy);
        if (hold == Holds.Parked) await w.SetPriorityAsync(issue, PriorityLevels.Paused, Now.AddDays(-2));
        if (hold == Holds.ClockStopped)
        {
            var row = await w.Db.Comments.SingleAsync(c => c.Id == question.Id);
            row.ClockStoppedAt = Now.AddDays(-1);
            await w.Db.SaveChangesAsync();
        }

        await job.RunAsync(default);

        Assert.Null((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        Assert.Empty(await HumanWorkEventsAsync(w));
        Assert.Null((await ReadAsync(w, question)).SettledAt);
    }

    [Fact]
    public async Task TheStoredPlace_DecidesWhatSettlingDoes_NotTheWordsOfTheOption()
    {
        var (w, job, _) = await NewAsync();
        var issue = await w.IssueAsync();
        // The action is stored on the second option, and the board settles on the first: nothing acts.
        var question = await w.AskHumanWorkAsync(issue, Now.AddMinutes(-61), place: 1);

        await job.RunAsync(default);

        Assert.NotNull((await ReadAsync(w, question)).SettledAt);
        Assert.Null((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        Assert.Empty(await HumanWorkEventsAsync(w));
    }

    [Fact]
    public async Task ATicketAlreadyHumanWork_IsSettledOnce_WithNoSecondEvent()
    {
        var (w, job, _) = await NewAsync();
        var issue = await w.IssueAsync();
        var row = await w.Db.Issues.SingleAsync(i => i.Id == issue.Id);
        row.HumanWork = true;
        await w.Db.SaveChangesAsync();
        var question = await w.AskHumanWorkAsync(issue, Now.AddMinutes(-61));

        await job.RunAsync(default);
        await job.RunAsync(default);

        Assert.NotNull((await ReadAsync(w, question)).SettledAt);
        Assert.Single(await LevelEventsAsync(w));
        Assert.Empty(await HumanWorkEventsAsync(w));
    }

    [Fact]
    public async Task ASecondSweep_DoesNotMarkTheTicketAgain()
    {
        var (w, job, time) = await NewAsync();
        var issue = await w.IssueAsync();
        await w.AskHumanWorkAsync(issue, Now.AddMinutes(-61));

        await job.RunAsync(default);
        time.Advance(TimeSpan.FromMinutes(5));
        await job.RunAsync(default);

        Assert.Single(await HumanWorkEventsAsync(w));
    }

    [Fact]
    public async Task TheSettledMessage_SaysTheTicketIsNowHumanWork()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var time = new FakeTimeProvider(Now);
        var seed = new ChatOutboxSeed(db, Now);
        var projectId = await seed.ProjectAsync("HA");
        var workspace = await seed.WorkspaceAsync("TACME", projectId);
        await seed.RoomAsync(workspace, "C1", questions: true);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, 60, 1440, QuestionLevels.BuildName, projectId);
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var outbox = new ChatOutbox(db, time);
        var job = new QuestionSettleJob(db, time, NullLogger<QuestionSettleJob>.Instance, outbox, links);
        var issue = await world.IssueAsync();
        var question = await world.AskHumanWorkAsync(issue, Now.AddHours(-2));

        await job.RunAsync(default);

        var message = await db.ChatMessages.SingleAsync();
        var text = SlackChatProvider.Format(ChatMessageContent.Read(message.Content)!);
        Assert.Contains("The board went ahead on \"Make it human work\"", text);
        Assert.Contains("The ticket is now human work.", text);
        Assert.NotNull((await db.Comments.AsNoTracking().SingleAsync(c => c.Id == question.Id)).SettledAt);
    }

    [Fact]
    public void AnOrdinarySettle_SaysNothingOfHumanWork()
    {
        var settling = new QuestionSettling.Settling("easy", 60, QuestionLevels.BuildName, "per-node", false);

        Assert.DoesNotContain(QuestionSettleNotes.Settled(settling, Now).Lines, l => l.Contains("human work"));
        Assert.Contains("The ticket is now human work.", QuestionSettleNotes.Settled(settling, Now, humanWork: true).Lines);
    }
}

/// <summary>A project, its columns and a clock on a context, and the questions a sweep reads - shared by the sweep's tests.</summary>
internal sealed class QuestionSettleWorld
{
    public required HatchContext Db { get; init; }
    public required int ProjectId { get; init; }
    public required int Open { get; init; }
    public required int Done { get; init; }
    public required int Deferred { get; init; }

    private int next = 1;

    public static readonly IReadOnlyList<QuestionOptionDto> Recommended =
        [new("per-node", "Cheaper to run.", Recommended: true), new("global")];

    /// <summary>A recommendation that is a chore, and the option that goes on without it.</summary>
    public static readonly IReadOnlyList<QuestionOptionDto> Chore =
        [new("by hand", "Run it yourself.", Recommended: true, NeedsPerson: true), new("skip", "Leave it out.", GoesOn: true)];

    /// <summary>A project (or <paramref name="existingProject"/>) with a question clock, and a live, a done and a deferred column.</summary>
    public static async Task<QuestionSettleWorld> SeedAsync(
        HatchContext db, DateTimeOffset now, int? easy, int? hard, string? level, int? existingProject = null, string? hardLevel = null)
    {
        EfHatchProject project;
        if (existingProject is { } id)
        {
            project = await db.Projects.SingleAsync(p => p.Id == id);
        }
        else
        {
            project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = now };
            db.Projects.Add(project);
        }

        project.QuestionClockEasyMinutes = easy;
        project.QuestionClockHardMinutes = hard;
        project.QuestionClockLevel = level;
        project.QuestionClockHardLevel = hardLevel;

        var open = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var deferred = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        db.AddRange(open, done, deferred);
        await db.SaveChangesAsync();

        return new QuestionSettleWorld { Db = db, ProjectId = project.Id, Open = open.Id, Done = done.Id, Deferred = deferred.Id };
    }

    /// <summary>An issue's own priority, set on the row and in the trail at <paramref name="at"/>; null is inherit.</summary>
    public async Task SetPriorityAsync(EfHatchIssue issue, int? priority, DateTimeOffset at)
    {
        Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id, Actor = "person", Kind = EfHatchIssueEvent.PriorityChanged, At = at,
            Payload = JsonSerializer.Serialize(new { from = PriorityLevels.OwnName(issue.Priority), to = PriorityLevels.OwnName(priority) }),
        });
        var row = await Db.Issues.SingleAsync(i => i.Id == issue.Id);
        row.Priority = priority;
        issue.Priority = priority;
        await Db.SaveChangesAsync();
    }

    /// <summary>The project's level, set on the row and in its trail at <paramref name="at"/>, as the level route records it.</summary>
    public async Task SetProjectPriorityAsync(string level, DateTimeOffset at)
    {
        var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
        Db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = ProjectId, Actor = "person", Kind = EfHatchProjectEvent.PriorityChanged, At = at,
            Payload = JsonSerializer.Serialize(new { from = project.Priority, to = level, since = project.PriorityAt }),
        });
        project.Priority = level;
        project.PriorityAt = at;
        await Db.SaveChangesAsync();
    }

    /// <summary>Sets the project's away waits, which apply while every owner is away.</summary>
    public async Task SetAwayWaitsAsync(int? easy, int? hard)
    {
        var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
        project.QuestionClockAwayEasyMinutes = easy;
        project.QuestionClockAwayHardMinutes = hard;
        await Db.SaveChangesAsync();
    }

    /// <summary>A new member of the project - an owner unless <paramref name="role"/> says otherwise - away until <paramref name="awayUntil"/>, or present where null.</summary>
    public async Task<Guid> AddOwnerAsync(DateTimeOffset? awayUntil, string role = ProjectMemberRole.Owner)
    {
        var person = Guid.NewGuid();
        Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = ProjectId, PersonId = person, Role = role, CreatedAt = DateTimeOffset.UnixEpoch });
        if (awayUntil is { } until) Db.PersonAways.Add(new EfHatchPersonAway { PersonId = person, Until = until, SetAt = DateTimeOffset.UnixEpoch });
        await Db.SaveChangesAsync();
        return person;
    }

    /// <summary>The person says they are back.</summary>
    public async Task ClearAwayAsync(Guid person)
    {
        Db.PersonAways.RemoveRange(Db.PersonAways.Where(a => a.PersonId == person));
        await Db.SaveChangesAsync();
    }

    public async Task<EfHatchIssue> IssueAsync(string type = "story", int? status = null, long? parentId = null, string? dangerous = null)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = ProjectId, Number = next++, Type = type, Title = $"issue {next}", Description = "",
            StatusId = status ?? Open, Rank = 1024, ParentId = parentId, Dangerous = dangerous,
            CreatedBy = "person", CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
        };
        Db.Issues.Add(issue);
        await Db.SaveChangesAsync();
        return issue;
    }

    /// <summary>
    /// The board's own question about human work, as <see cref="HumanWorkAsks"/> stores it: the first option carries
    /// the action, and it is graded <paramref name="undo"/> (easy, as it is asked).
    /// </summary>
    public async Task<EfHatchComment> AskHumanWorkAsync(
        EfHatchIssue issue, DateTimeOffset at, string? undo = QuestionUndo.Easy, int place = 0)
    {
        var question = new EfHatchComment
        {
            IssueId = issue.Id, Author = "Hatch", Body = "3 runners have recused. Should it become human work?",
            Kind = EfHatchComment.Question, Undo = undo, CreatedAt = at,
            Options = Questions.WriteOptions(
            [
                new QuestionOptionDto(HumanWorkAsks.MakeHumanWork, "Marks it.", Recommended: true),
                new QuestionOptionDto(HumanWorkAsks.LeaveToRunners, "Releases it."),
            ]),
            OnAnswer = EfHatchComment.OnAnswerHumanWork, OnAnswerOption = place,
        };
        Db.Comments.Add(question);
        await Db.SaveChangesAsync();
        return question;
    }

    /// <summary>A question at hold, as an agent asks it: with a recommendation unless <paramref name="options"/> or <paramref name="prose"/> says otherwise.</summary>
    public async Task<EfHatchComment> AskAsync(
        EfHatchIssue issue, string? undo, DateTimeOffset at, string? level = null,
        IReadOnlyList<QuestionOptionDto>? options = null, bool prose = false)
    {
        var question = new EfHatchComment
        {
            IssueId = issue.Id, Author = "hatch-agent", Body = "per-node or global?", Kind = EfHatchComment.Question,
            Level = level, Undo = undo, CreatedAt = at,
            Options = prose ? null : Questions.WriteOptions(options ?? Recommended),
        };
        Db.Comments.Add(question);
        await Db.SaveChangesAsync();
        return question;
    }
}
