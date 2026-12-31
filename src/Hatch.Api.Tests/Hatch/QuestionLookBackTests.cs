using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A <c>merge</c> question stays waiting after its issue closes, and reads as
/// a look back; its answers read as given after the fact when they come after
/// the close. Both are derived when read - nothing is stored.
/// </summary>
public class QuestionLookBackTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AMergeQuestionOnAClosedIssue_IsInTheOpenListAndTheBallot_AndAHoldOneIsNot()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var merge = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.AskAsync(closed, QuestionLevels.HoldName);
        await h.AskAsync(closed, QuestionLevels.BuildName);

        var listed = Assert.IsAssignableFrom<IReadOnlyList<QuestionDto>>((await h.Controller.GetQuestions(true, default)).Value);
        var ballot = Assert.Single((await h.Ballot.GetBallot(null, default)).Value!.Roots);

        Assert.Equal(merge.Id, Assert.Single(listed).Id);
        Assert.Equal(merge.Id, Assert.Single(ballot.Questions).Id);
        Assert.True(ballot.IsTerminal);
    }

    [Fact]
    public async Task LookBack_IsTrueOnlyOnAnOpenMergeQuestionOfAClosedIssue()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var live = await h.FileAsync(h.Open);
        var openOnClosed = await h.AskAsync(closed, QuestionLevels.MergeName);
        var answeredOnClosed = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.AnswerAsync(answeredOnClosed, Now.AddHours(1));
        var onLive = await h.AskAsync(live, QuestionLevels.MergeName);
        var holdOnClosed = await h.AskAsync(closed, QuestionLevels.HoldName);

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);

        Assert.True(all[openOnClosed.Id].LookBack);
        Assert.False(all[answeredOnClosed.Id].LookBack);
        Assert.False(all[onLive.Id].LookBack);
        Assert.False(all[holdOnClosed.Id].LookBack);
    }

    [Fact]
    public async Task AnAnswerGivenAfterTheIssueClosed_ReadsAnsweredAfter_AndOneGivenBeforeDoesNot()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var before = await h.AskAsync(closed, QuestionLevels.MergeName);
        var after = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.AnswerAsync(before, Now.AddHours(-1));
        await h.AnswerAsync(after, Now.AddHours(1));

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);

        Assert.False(Assert.Single(all[before.Id].Answers).AnsweredAfter);
        Assert.True(Assert.Single(all[after.Id].Answers).AnsweredAfter);
    }

    [Fact]
    public async Task AnAnswerOnAnIssueThatNeverClosed_IsNeverAnsweredAfter()
    {
        var h = await NewAsync();
        var live = await h.FileAsync(h.Open);
        var question = await h.AskAsync(live, QuestionLevels.HoldName);
        await h.AnswerAsync(question, Now.AddDays(30));

        var read = Assert.Single((await h.Controller.GetQuestions(false, default)).Value!);

        Assert.False(Assert.Single(read.Answers).AnsweredAfter);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task AKeyOnlyAnswer_IsWaitingAndALookBack_OnAnOpenOrAClosedIssue(string level)
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var onOpen = await h.AskAsync(open, level);
        var onClosed = await h.AskAsync(closed, level);
        await h.AnswerAsync(onOpen, Now.AddHours(1), ActorKind.Key);
        await h.AnswerAsync(onClosed, Now.AddHours(1), ActorKind.Key);

        var waiting = await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync();
        Assert.Contains(onOpen.Id, waiting);
        Assert.Contains(onClosed.Id, waiting);

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);
        Assert.True(all[onOpen.Id].LookBack);
        Assert.True(all[onClosed.Id].LookBack);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task ASettledUnansweredQuestion_IsALookBack_AtBothLevels_OnAnOpenIssue(string level)
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var settled = await h.AskAsync(open, level);
        settled.SettledAt = Now.AddHours(-1);
        var unsettled = await h.AskAsync(open, level);
        await h.Db.SaveChangesAsync();

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);

        Assert.True(all[settled.Id].LookBack);
        Assert.Equal(Now.AddHours(-1), all[settled.Id].SettledAt);
        Assert.False(all[unsettled.Id].LookBack);
        Assert.Null(all[unsettled.Id].SettledAt);
        Assert.Contains(settled.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Equal(QuestionStand.LookBack, (await Questions.StandingAsync(h.Db, settled.Id, default))!.Stand);
        Assert.Equal(QuestionStand.Unanswered, (await Questions.StandingAsync(h.Db, unsettled.Id, default))!.Stand);
    }

    [Fact]
    public async Task ASettledQuestionAPersonLoweredToHold_IsNotALookBack()
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var question = await h.AskAsync(open, QuestionLevels.HoldName);
        question.SettledAt = Now.AddHours(-1);
        await h.Db.SaveChangesAsync();

        Assert.False(Assert.Single((await h.Controller.GetQuestions(false, default)).Value!).LookBack);
    }

    [Fact]
    public async Task ASettledQuestionAPersonRaisedAgain_IsNotALookBack_AndNotTheBoardsDecision()
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var question = await h.AskAsync(open, QuestionLevels.BuildName);
        question.SettledAt = Now.AddHours(-1);
        await h.Db.SaveChangesAsync();
        Assert.True(Assert.Single((await h.Controller.GetQuestions(false, default)).Value!).LookBack);

        // What QuestionLevelController writes when a person changes the level: the board's settling is cleared.
        question.SettledAt = null;
        question.PersonLevelAt = Now;
        await h.Db.SaveChangesAsync();

        var read = Assert.Single((await h.Controller.GetQuestions(false, default)).Value!);
        Assert.False(read.LookBack);
        Assert.Null(read.SettledAt);
        Assert.False(Questions.HoldsMerge(read));
        Assert.Equal(QuestionStand.Unanswered, (await Questions.StandingAsync(h.Db, question.Id, default))!.Stand);
    }

    [Fact]
    public async Task OnlyASettledBuildQuestionWithNoAnswerOnALiveIssue_HoldsAMerge()
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var deferred = await h.FileAsync(h.Deferred);
        var build = await h.AskAsync(open, QuestionLevels.BuildName);
        var merge = await h.AskAsync(open, QuestionLevels.MergeName);
        var unsettled = await h.AskAsync(open, QuestionLevels.BuildName);
        var answered = await h.AskAsync(open, QuestionLevels.BuildName);
        var parked = await h.AskAsync(deferred, QuestionLevels.BuildName);
        foreach (var q in new[] { build, merge, answered, parked }) q.SettledAt = Now.AddHours(-1);
        await h.Db.SaveChangesAsync();
        await h.AnswerAsync(answered, Now.AddMinutes(-5), ActorKind.Key);

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);

        Assert.True(Questions.HoldsMerge(all[build.Id]));
        Assert.False(Questions.HoldsMerge(all[merge.Id]));
        Assert.False(Questions.HoldsMerge(all[unsettled.Id]));
        Assert.False(Questions.HoldsMerge(all[answered.Id]));
        Assert.False(Questions.HoldsMerge(all[parked.Id]));
    }

    [Fact]
    public async Task AKeyOnlyAnswer_AtHold_IsNeitherWaitingNorALookBack()
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var question = await h.AskAsync(open, QuestionLevels.HoldName);
        await h.AnswerAsync(question, Now.AddHours(1), ActorKind.Key);

        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        var read = Assert.Single((await h.Controller.GetQuestions(false, default)).Value!);
        Assert.False(read.LookBack);
    }

    [Fact]
    public async Task APersonsAnswerBesideAKeysAnswer_ClearsItFromWaitingAndAsALookBack()
    {
        var h = await NewAsync();
        var open = await h.FileAsync(h.Open);
        var question = await h.AskAsync(open, QuestionLevels.MergeName);
        await h.AnswerAsync(question, Now.AddHours(1), ActorKind.Key);
        await h.AnswerAsync(question, Now.AddHours(2), ActorKind.Person);

        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        var read = Assert.Single((await h.Controller.GetQuestions(false, default)).Value!);
        Assert.False(read.LookBack);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName)]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task AnUnansweredQuestionOnADeferredIssue_IsNotWaiting_AtAnyLevel(string level)
    {
        var h = await NewAsync();
        var deferred = await h.FileAsync(h.Deferred);
        var live = await h.FileAsync(h.Open);
        var parked = await h.AskAsync(deferred, level);
        var owed = await h.AskAsync(live, level);

        var waiting = await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync();
        Assert.DoesNotContain(parked.Id, waiting);
        Assert.Contains(owed.Id, waiting);

        var listed = (await h.Controller.GetQuestions(true, default)).Value!;
        Assert.Equal(owed.Id, Assert.Single(listed).Id);
        var ballot = (await h.Ballot.GetBallot(null, default)).Value!;
        Assert.Equal(owed.Id, Assert.Single(Assert.Single(ballot.Roots).Questions).Id);

        var all = (await h.Controller.GetQuestions(false, default)).Value!.ToDictionary(q => q.Id);
        Assert.True(all[parked.Id].Obviated);
        Assert.False(all[parked.Id].LookBack);
        Assert.False(all[owed.Id].Obviated);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task AKeyOnlyAnswerOnADeferredIssue_IsNotWaiting(string level)
    {
        var h = await NewAsync();
        var deferred = await h.FileAsync(h.Deferred);
        var question = await h.AskAsync(deferred, level);
        await h.AnswerAsync(question, Now.AddHours(1), ActorKind.Key);

        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Empty((await h.Controller.GetQuestions(true, default)).Value!);

        // Still on the record, and still marked as a look back there.
        var read = Assert.Single((await h.Controller.GetQuestions(false, default)).Value!);
        Assert.True(read.Obviated);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName)]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task MovingAnIssueOutOfADeferredColumn_BringsItsQuestionsBack_AndHoldingNeverLeft(string level)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(h.Deferred);
        var question = await h.AskAsync(issue, level);

        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Contains(question.Id, await Questions.Holding(h.Db).Select(c => c.Id).ToListAsync());

        issue.StatusId = h.Open;
        await h.Db.SaveChangesAsync();

        Assert.Contains(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Contains(question.Id, await Questions.Holding(h.Db).Select(c => c.Id).ToListAsync());
        var read = Assert.Single((await h.Controller.GetQuestions(true, default)).Value!);
        Assert.False(read.Obviated);
    }

    [Fact]
    public async Task ADoneIssuesQuestions_BehaveAsTheyDid_HoldAndBuildSilent_LookBacksStay()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var hold = await h.AskAsync(closed, QuestionLevels.HoldName);
        var build = await h.AskAsync(closed, QuestionLevels.BuildName);
        var merge = await h.AskAsync(closed, QuestionLevels.MergeName);
        var keyAnswered = await h.AskAsync(closed, QuestionLevels.BuildName);
        await h.AnswerAsync(keyAnswered, Now.AddHours(1), ActorKind.Key);

        var waiting = await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync();

        Assert.DoesNotContain(hold.Id, waiting);
        Assert.DoesNotContain(build.Id, waiting);
        Assert.Contains(merge.Id, waiting);
        Assert.Contains(keyAnswered.Id, waiting);
    }

    [Fact]
    public async Task AKeyOnlyAnsweredQuestion_DoesNotHoldWorkThroughEffectiveQuestion()
    {
        var h = await NewAsync();
        var story = await h.FileAsync(h.Open);
        var task = await h.FileAsync(h.Open, parentId: story.Id);
        var question = await h.AskAsync(story, QuestionLevels.BuildName);
        await h.AnswerAsync(question, Now.AddHours(1), ActorKind.Key);

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        Assert.Null(tree.EffectiveQuestion(task.Id));
        Assert.Null(tree.EffectiveQuestion(story.Id));
    }

    private static object Plain(Harness h, int toId) => new { from = "in progress", to = "done", fromId = h.Open, toId };

    [Fact]
    public async Task AMergeQuestionOnAnIssueAPersonMovedToDone_IsNotWaiting_OnTheOpenListOrTheBallot()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var question = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.MovedAsync(closed, Plain(h, h.Done));

        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Empty((await h.Controller.GetQuestions(true, default)).Value!);
        Assert.Empty((await h.Ballot.GetBallot(null, default)).Value!.Roots);
    }

    [Theory]
    [InlineData("merged")]
    [InlineData("landed")]
    [InlineData("approved")]
    [InlineData("epic")]
    public async Task AMergeQuestionOnAnIssueTheBoardClosed_StaysWaiting(string boardKey)
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var question = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.MovedAsync(closed, new Dictionary<string, object?>
        {
            ["from"] = "in progress", ["to"] = "done", ["fromId"] = h.Open, ["toId"] = h.Done, [boardKey] = true,
        });

        Assert.Contains(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Equal(question.Id, Assert.Single((await h.Controller.GetQuestions(true, default)).Value!).Id);
        Assert.Equal(question.Id, Assert.Single(Assert.Single((await h.Ballot.GetBallot(null, default)).Value!.Roots).Questions).Id);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task AKeyAnsweredQuestion_FollowsWhoClosedTheIssue(string level)
    {
        var h = await NewAsync();
        var byPerson = await h.FileAsync(h.Done, closedAt: Now);
        var byBoard = await h.FileAsync(h.Done, closedAt: Now);
        var personsQuestion = await h.AskAsync(byPerson, level);
        var boardsQuestion = await h.AskAsync(byBoard, level);
        await h.AnswerAsync(personsQuestion, Now.AddHours(1), ActorKind.Key);
        await h.AnswerAsync(boardsQuestion, Now.AddHours(1), ActorKind.Key);
        await h.MovedAsync(byPerson, Plain(h, h.Done));
        await h.MovedAsync(byBoard, new { from = "in progress", to = "done", fromId = h.Open, toId = h.Done, merged = true });

        var waiting = await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync();

        Assert.DoesNotContain(personsQuestion.Id, waiting);
        Assert.Contains(boardsQuestion.Id, waiting);
    }

    [Fact]
    public async Task APlainMoveIntoAnotherColumn_IsNotThisIssuesClose_SoTheLookBackStays()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var question = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.MovedAsync(closed, Plain(h, h.Open));

        Assert.Contains(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
    }

    [Fact]
    public async Task MovingAPersonClosedIssueBackOut_BringsTheLookBackBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(h.Done, closedAt: Now);
        var question = await h.AskAsync(issue, QuestionLevels.MergeName);
        await h.MovedAsync(issue, Plain(h, h.Done));
        Assert.DoesNotContain(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());

        issue.StatusId = h.Open;
        issue.ClosedAt = null;
        await h.Db.SaveChangesAsync();
        await h.MovedAsync(issue, new { from = "done", to = "in progress", fromId = h.Done, toId = h.Open });

        Assert.Contains(question.Id, await (await Questions.WaitingAsync(h.Db, default)).Select(c => c.Id).ToListAsync());
        Assert.Equal(question.Id, Assert.Single((await h.Controller.GetQuestions(true, default)).Value!).Id);
    }

    [Fact]
    public async Task ThePageOfAPersonClosedIssue_StillListsTheQuestion()
    {
        var h = await NewAsync();
        var closed = await h.FileAsync(h.Done, closedAt: Now);
        var question = await h.AskAsync(closed, QuestionLevels.MergeName);
        await h.MovedAsync(closed, Plain(h, h.Done));

        var asked = await Questions.ForIssueAsync(h.Db, closed.Id, default);

        var read = Assert.Single(asked);
        Assert.Equal(question.Id, read.Id);
        Assert.True(read.LookBack);
        Assert.Empty(read.Answers);
    }

    [Fact]
    public void PersonClosed_ReadsTheNewestMoveOnly_AndAnythingUnclearIsNotAPersons()
    {
        const string plain = """{"from":"in progress","to":"done","fromId":3,"toId":9}""";
        const string board = """{"from":"in progress","to":"done","fromId":3,"toId":9,"merged":true}""";

        Assert.False(PersonClosed.Is(9, []));
        Assert.False(PersonClosed.Is(9, [(EfHatchIssueEvent.Commented, plain)]));
        Assert.False(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, "not json")]));
        Assert.False(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, null)]));
        Assert.False(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, """{"from":"a","to":"b"}""")]));
        Assert.False(PersonClosed.Is(8, [(EfHatchIssueEvent.StatusChanged, plain)]));

        Assert.True(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, plain)]));
        // Events that are not moves are stepped over, as LastVerdict does.
        Assert.True(PersonClosed.Is(9, [(EfHatchIssueEvent.Commented, null), (EfHatchIssueEvent.StatusChanged, plain)]));

        // Newest first: an older plain move followed by a board move reads as the board's.
        Assert.False(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, board), (EfHatchIssueEvent.StatusChanged, plain)]));
        // And the other way round, the person's later move wins.
        Assert.True(PersonClosed.Is(9, [(EfHatchIssueEvent.StatusChanged, plain), (EfHatchIssueEvent.StatusChanged, board)]));
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required QuestionsController Controller { get; init; }
        public required BallotController Ballot { get; init; }
        public required int ProjectId { get; init; }
        public required int Open { get; init; }
        public required int Done { get; init; }
        public required int Deferred { get; init; }

        private int next = 1;
        private int events = 1;

        public async Task<EfHatchIssue> FileAsync(int statusId, DateTimeOffset? closedAt = null, long? parentId = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId, Number = next++, Type = "task", Title = $"issue {next}",
                StatusId = statusId, Rank = 1024, ParentId = parentId, CreatedBy = "person", CreatedAt = Now.AddDays(-1),
                UpdatedAt = Now.AddDays(-1), ClosedAt = closedAt,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>A <c>status_changed</c> event with exactly this payload, as the code that moved the issue wrote it.</summary>
        public async Task MovedAsync(EfHatchIssue issue, object payload)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "someone", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddMinutes(events++),
                Payload = System.Text.Json.JsonSerializer.Serialize(payload),
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>Set on the row, as the level route is for a person alone.</summary>
        public async Task<EfHatchComment> AskAsync(EfHatchIssue issue, string level)
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = "agent", Body = "A question", Kind = EfHatchComment.Question,
                Level = level, CreatedAt = Now.AddHours(-2),
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question;
        }

        public async Task AnswerAsync(EfHatchComment question, DateTimeOffset at, string? authorKind = null)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = question.IssueId, Author = authorKind == ActorKind.Key ? "hatch-loop" : "person", Body = "Yes",
                Kind = EfHatchComment.Answer, AnswersId = question.Id, AuthorKind = authorKind, CreatedAt = at,
            });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var open = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var deferred = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        db.AddRange(project, open, done, deferred);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db, Controller = new QuestionsController(db), Ballot = new BallotController(db, new StubActorDirectory(), new FakeTimeProvider(Now)),
            ProjectId = project.Id, Open = open.Id, Done = done.Id, Deferred = deferred.Id,
        };
    }
}
