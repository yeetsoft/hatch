using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/goose/actions</c>: the pauses and human-work questions the board made by itself, in the order and the
/// window the route says, and for the caller's own reach.
/// </summary>
public class GooseActionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AQuestionSetAside_IsListedOnceWhereItIsAskedNow()
    {
        var h = Open();
        var project = await h.ProjectAsync("AER");
        var from = await h.IssueAsync(project, 7, "Stuck ticket");
        var to = await h.IssueAsync(project, 8, "The parked half");
        var asked = h.Question(from, Now.AddHours(-1), "- runner-a: no tool");
        await h.Db.SaveChangesAsync();
        await QuestionSetAsideTests.SetAsideAsync(h.Db, asked.Id, to.Id);

        var action = Assert.Single(await h.ListAsync());

        Assert.Equal(("AER-8", "open"), (action.IssueKey, action.State));
    }

    [Fact]
    public async Task AStandingPause_AnEndedOne_AndAnOpenQuestion_AreAllAnswered_WithTheirShape()
    {
        var h = Open();
        var keyA = h.Key("runner-a");
        var keyB = h.Key("runner-b");
        h.Db.RunnerFailures.AddRange(
            Failure(keyA, "Mac:/repo", Now.AddHours(-3), why: "paused for a build"),
            Failure(keyB, "Box:/repo", Now.AddHours(-5), ended: Now.AddHours(-4)));
        h.Db.RunnerSessions.Add(Session(keyA, "Mac:/repo", pausedUntil: Now.AddHours(1)));
        var project = await h.ProjectAsync("AER");
        var issue = await h.IssueAsync(project, 7, "Stuck ticket");
        var asked = h.Question(issue, Now.AddHours(-1), "- runner-a: no tool\n- runner-b: not mine");
        await h.Db.SaveChangesAsync();

        var actions = await h.ListAsync();

        Assert.Equal(["question", "pause", "pause"], actions.Select(a => a.Kind));

        var question = actions[0];
        Assert.Equal(Now.AddHours(-1), question.At);
        Assert.Equal("open", question.State);
        Assert.Equal("2 runners have recused.", question.Line);
        Assert.Equal("AER-7", question.IssueKey);
        Assert.Equal("Stuck ticket", question.IssueTitle);
        Assert.Equal(["runner-a", "runner-b"], question.Runners);
        Assert.Null(question.Answer);
        Assert.Null(question.AnsweredBy);
        Assert.Null(question.Runner);
        Assert.Null(question.EndedAt);

        var standing = actions[1];
        Assert.Equal(Now.AddHours(-3), standing.At);
        Assert.Equal("standing", standing.State);
        Assert.Equal("paused for a build", standing.Line);
        Assert.Equal("runner-a", standing.Runner);
        Assert.Equal("Mac:/repo", standing.Where);
        Assert.Null(standing.EndedAt);
        Assert.Null(standing.IssueKey);
        Assert.Null(standing.Runners);

        var ended = actions[2];
        Assert.Equal("ended", ended.State);
        Assert.Equal("runner-b", ended.Runner);
        Assert.Equal(Now.AddHours(-4), ended.EndedAt);
        Assert.Equal(RunnerFailureWords.Sentence(RunnerFailureKinds.BoardPaused), ended.Line);
        Assert.NotEqual(0, asked.Id);
    }

    [Fact]
    public async Task AnAnsweredQuestion_CarriesTheLatestAnswer_AndWhoGaveIt()
    {
        var h = Open();
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        var question = h.Question(issue, Now.AddHours(-3), "- r: x");
        await h.Db.SaveChangesAsync();
        h.Db.Comments.AddRange(
            Answer(issue, question, "First", "ana", Now.AddHours(-2)),
            Answer(issue, question, "Second", "bob", Now.AddHours(-1)));
        await h.Db.SaveChangesAsync();

        var action = Assert.Single(await h.ListAsync());

        Assert.Equal("answered", action.State);
        Assert.Equal("Second", action.Answer);
        Assert.Equal("bob", action.AnsweredBy);
    }

    [Fact]
    public async Task AQuestionTheBoardDidNotMake_IsNotAnAction()
    {
        var h = Open();
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = "someone", Body = "Which one?", Kind = EfHatchComment.Question, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task ACallerNarrowedToOneProject_DoesNotSeeAQuestionOnAnother()
    {
        var h = Open();
        var visible = await h.ProjectAsync("AER");
        var hidden = await h.ProjectAsync("OPS");
        h.Question(await h.IssueAsync(visible, 1, "seen"), Now, "- r: x");
        h.Question(await h.IssueAsync(hidden, 1, "unseen"), Now, "- r: x");
        await h.Db.SaveChangesAsync();

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(visible.Id));
        var actions = await h.ListAsync(scoped);

        Assert.Equal("AER-1", Assert.Single(actions).IssueKey);
    }

    [Fact]
    public async Task AKeyedCaller_LosesAPauseOnARunnerItDoesNotOwn_AndKeepsItsOwn()
    {
        var h = Open(wall: true);
        var me = Guid.NewGuid();
        var mine = h.Key("mine", owner: me);
        var theirs = h.Key("theirs", owner: Guid.NewGuid());
        h.Db.RunnerFailures.AddRange(
            Failure(mine, "A:/r", Now.AddHours(-2), ended: Now.AddHours(-1)),
            Failure(theirs, "B:/r", Now.AddHours(-2), ended: Now.AddHours(-1)));
        await h.Db.SaveChangesAsync();

        h.Caller.ApiKey = h.Keys.Keys.Single(k => k.Name == "mine");
        h.Actors.Principal = new Actor(ActorKind.Person, me, "Me");

        Assert.Equal("mine", Assert.Single(await h.ListAsync()).Runner);

        h.Actors.Principal = new Actor(ActorKind.Person, Guid.NewGuid(), "Someone else");
        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task AnOpenRow_WithNoLiveSession_ReadsEnded_AtItsLastReport()
    {
        var h = Open();
        var key = h.Key("runner");
        var row = Failure(key, "A:/r", Now.AddHours(-2));
        row.LastReportedAt = Now.AddMinutes(-30);
        h.Db.RunnerFailures.Add(row);
        // A pause that ran out is not in force.
        h.Db.RunnerSessions.Add(Session(key, "A:/r", pausedUntil: Now.AddMinutes(-10)));
        await h.Db.SaveChangesAsync();

        var action = Assert.Single(await h.ListAsync());

        Assert.Equal("ended", action.State);
        Assert.Equal(Now.AddMinutes(-30), action.EndedAt);
    }

    [Fact]
    public async Task TheWindow_DropsAnEndedPause_ButKeepsAStandingOne_AndZeroKeepsAll()
    {
        var h = Open(keepDays: 7);
        var key = h.Key("runner");
        h.Db.RunnerFailures.AddRange(
            Failure(key, "old-ended", Now.AddDays(-20), ended: Now.AddDays(-10)),
            Failure(key, "old-standing", Now.AddDays(-20)),
            Failure(key, "fresh-ended", Now.AddDays(-3), ended: Now.AddDays(-2)));
        h.Db.RunnerSessions.Add(Session(key, "old-standing", pausedUntil: Now.AddDays(1)));
        await h.Db.SaveChangesAsync();

        var kept = await h.ListAsync();
        Assert.Equal(["fresh-ended", "old-standing"], kept.Select(a => a.Where).Order());

        var all = Open(keepDays: 0);
        all.Db.RunnerFailures.Add(Failure(all.Key("runner"), "ancient", Now.AddDays(-400), ended: Now.AddDays(-399)));
        await all.Db.SaveChangesAsync();
        Assert.Single(await all.ListAsync());
    }

    [Fact]
    public async Task TheWindow_DropsAQuestionAnsweredPastIt_ButKeepsAnOpenOne()
    {
        var h = Open(keepDays: 7);
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        var answered = h.Question(issue, Now.AddDays(-30), "- r: x");
        h.Question(issue, Now.AddDays(-30).AddMinutes(1), "- r: y");
        await h.Db.SaveChangesAsync();
        h.Db.Comments.Add(Answer(issue, answered, "done", "ana", Now.AddDays(-20)));
        await h.Db.SaveChangesAsync();

        Assert.Equal("open", Assert.Single(await h.ListAsync()).State);
    }

    [Fact]
    public async Task AQuestionTheBoardSettled_ReadsSettled_OnWhatItWentAheadOn_ByTheBoard_AndKeepsItsAskedTime()
    {
        var h = Open();
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        var asked = h.Question(issue, Now.AddHours(-3), "- r: x");
        asked.Level = QuestionLevels.BuildName;
        asked.SettledAt = Now.AddHours(-1);
        asked.SettledOn = "Make it human work";
        await h.Db.SaveChangesAsync();

        var action = Assert.Single(await h.ListAsync());

        Assert.Equal(("settled", Now.AddHours(-3)), (action.State, action.At));
        Assert.Equal("Make it human work", action.Answer);
        Assert.Equal(DecisionsReport.BoardName, action.AnsweredBy);
    }

    [Fact]
    public async Task ASettledQuestionAnsweredSince_ReadsAnswered_AndOneBackAtHoldReadsOpen()
    {
        var h = Open();
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        var kept = h.Question(issue, Now.AddHours(-3), "- r: x");
        kept.Level = QuestionLevels.BuildName;
        kept.SettledAt = Now.AddHours(-2);
        var lowered = h.Question(issue, Now.AddHours(-2), "- r: y");
        lowered.Level = QuestionLevels.HoldName;
        lowered.SettledAt = Now.AddHours(-1);
        await h.Db.SaveChangesAsync();
        h.Db.Comments.Add(Answer(issue, kept, "Make it human work", "ana", Now.AddMinutes(-30)));
        await h.Db.SaveChangesAsync();

        var states = (await h.ListAsync()).Select(a => (a.Answer, a.State)).ToList();

        Assert.Equal([((string?)null, "open"), ("Make it human work", "answered")], states);
    }

    [Fact]
    public async Task TheWindow_KeepsASettledQuestionWhileItsSettlingIsWithinIt_AndDropsItAfter()
    {
        var h = Open(keepDays: 7);
        var issue = await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t");
        var fresh = h.Question(issue, Now.AddDays(-30), "- r: x");
        fresh.Level = QuestionLevels.BuildName;
        fresh.SettledAt = Now.AddDays(-2);
        fresh.SettledOn = "Make it human work";
        var old = h.Question(issue, Now.AddDays(-30).AddMinutes(1), "- r: y");
        old.Level = QuestionLevels.BuildName;
        old.SettledAt = Now.AddDays(-10);
        old.SettledOn = "Make it human work";
        await h.Db.SaveChangesAsync();

        var action = Assert.Single(await h.ListAsync());

        Assert.Equal(("settled", Now.AddDays(-30)), (action.State, action.At));
    }

    [Fact]
    public async Task APauseComesBeforeAQuestionAtTheSameInstant()
    {
        var h = Open();
        var key = h.Key("runner");
        h.Db.RunnerFailures.Add(Failure(key, "A:/r", Now, ended: Now));
        h.Question(await h.IssueAsync(await h.ProjectAsync("AER"), 1, "t"), Now, "- r: x");
        await h.Db.SaveChangesAsync();

        Assert.Equal(["pause", "question"], (await h.ListAsync()).Select(a => a.Kind));
    }

    [Fact]
    public void QuotedRunners_ReadsBackWhatBodyWrote()
    {
        var rows = new[]
        {
            new EfHatchIssueRunnerOmission { IssueId = 1, RunnerName = "alpha", By = "alpha", Reason = "no tool: gone", At = Now },
            new EfHatchIssueRunnerOmission { IssueId = 1, RunnerName = "beta", By = "beta", At = Now },
        };

        Assert.Equal(["alpha", "beta"], HumanWorkAsks.QuotedRunners(HumanWorkAsks.Body(rows)));
        Assert.Empty(HumanWorkAsks.QuotedRunners("nothing quoted here"));
    }

    private static Harness Open(bool wall = false, int keepDays = 30)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new Harness(options, new HatchContext(options), wall, keepDays);
    }

    private static EfHatchRunnerFailure Failure(
        EfApiKey key, string where, DateTimeOffset began, DateTimeOffset? ended = null, string? why = null) => new()
    {
        ApiKeyId = key.Id, Where = where, Kind = RunnerFailureKinds.BoardPaused, Why = why,
        BeganAt = began, LastReportedAt = ended ?? began, EndedAt = ended,
    };

    private static EfHatchRunnerSession Session(EfApiKey key, string where, DateTimeOffset pausedUntil) => new()
    {
        ApiKeyId = key.Id, Where = where, Kind = "agent", State = "idle", StartedAt = Now.AddDays(-1), LastSeenAt = Now,
        AgentDownKind = RunnerAgentDownKinds.BoardPaused, AgentDownUntil = pausedUntil,
    };

    private static EfHatchComment Answer(
        EfHatchIssue issue, EfHatchComment question, string body, string author, DateTimeOffset at) => new()
    {
        IssueId = issue.Id, Author = author, Body = body, Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = at,
    };

    private sealed class Harness(DbContextOptions<HatchContext> options, HatchContext db, bool wall, int keepDays)
    {
        public DbContextOptions<HatchContext> Options { get; } = options;
        public HatchContext Db { get; } = db;
        public StubAuthService Keys { get; } = new();
        public StubCallerIdentity Caller { get; } = new();
        public StubActorDirectory Actors { get; } = new();

        public EfApiKey Key(string name, Guid? owner = null)
        {
            var key = new EfApiKey
            {
                Id = Guid.NewGuid(), Name = name, Prefix = "hatch_ak_xx", Hash = [1], CreatedAt = Now, OwnerPersonId = owner,
            };
            Keys.Keys.Add(key);
            return key;
        }

        public async Task<EfHatchProject> ProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();
            return project;
        }

        public async Task<EfHatchIssue> IssueAsync(EfHatchProject project, int number, string title)
        {
            var status = await Db.Statuses.FirstOrDefaultAsync();
            if (status is null)
            {
                status = new EfHatchStatus { Name = "todo", SortOrder = 20 };
                Db.Statuses.Add(status);
                await Db.SaveChangesAsync();
            }

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = number, Type = "task", Title = title, StatusId = status.Id,
                Rank = number * 1000, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>A board question as <see cref="HumanWorkAsks"/> writes it; the first line is fixed, the rest is <paramref name="quoted"/>.</summary>
        public EfHatchComment Question(EfHatchIssue issue, DateTimeOffset at, string quoted)
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch", Kind = EfHatchComment.Question, CreatedAt = at,
                Body = $"{quoted.Split('\n').Length} runners have recused.\n\n{quoted}\n",
                OnAnswer = EfHatchComment.OnAnswerHumanWork,
            };
            Db.Comments.Add(question);
            return question;
        }

        public Task<IReadOnlyList<GooseActionDto>> ListAsync(HatchContext? context = null) => ListCoreAsync(context ?? Db);

        private async Task<IReadOnlyList<GooseActionDto>> ListCoreAsync(HatchContext context)
        {
            var controller = new GooseActionsController(
                context, Keys, Caller, Actors, Options2(new AuthOptions { Enabled = wall }),
                Options2(new HatchOptions { GooseKeepDays = keepDays }), new FakeTimeProvider(Now));
            var result = await controller.ListActions(default);
            return Assert.IsAssignableFrom<IReadOnlyList<GooseActionDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        }

        private static IOptions<T> Options2<T>(T value) where T : class => Microsoft.Extensions.Options.Options.Create(value);
    }
}
