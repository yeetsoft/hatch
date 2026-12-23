using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The merge train, the attention panel, the review reminders and the goose's questions each read a projection: none
/// sends SQL naming a description, a specification or a search vector. Against Postgres, since only it writes SQL.
/// </summary>
public class ColumnReadProjectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private const string Remote = "https://example.test/acme/aerie.git";

    private static readonly string[] Unread = ["\"Description\"", "\"Specification\"", "SearchVector", "TitleVector"];

    [SkippableFact]
    public async Task TheMergeTrain_ReadsNoIssueText()
    {
        var board = await SeedAsync();
        await using var db = board.Open();

        var heads = await board.Dispatch(db).TrainHeadsAsync(Now, default);

        // A merge only where the row came with its project's repositories.
        var head = Assert.Single(heads);
        Assert.Equal((board.MergingKey, WorkKinds.Merge), (head.Key, head.Kind));
        AssertNoIssueText(board.Counter.Statements.Where(IsMergesRead));
    }

    [SkippableFact]
    public async Task TheAttentionPanel_ReadsTheMergesColumnWithNoIssueText()
    {
        var board = await SeedAsync();
        await using var db = board.Open();

        var attention = (await board.Attention(db).GetAttention(default)).Value!;

        Assert.Equal(board.MergingKey, Assert.Single(attention.ApprovedWaiting!).Key);
        AssertNoIssueText(board.Counter.Statements.Where(IsMergesRead));
    }

    [SkippableFact]
    public async Task TheReviewReminders_ReadNoIssueText()
    {
        var board = await SeedAsync();
        await using var db = board.Open();
        var tree = await PriorityTree.ForReaderAsync(db, new StubActorDirectory(), default);
        board.Counter.Reset();

        var owed = Assert.Single((await DecisionsOwed.ReadAsync(db, tree, default)).Values);

        Assert.Equal([board.ReviewKey], owed.PullRequests);
        Assert.Single(owed.Questions);
        AssertNoIssueText(board.Counter.Statements.Where(s => s.LoadsIssues && s.Sql.Contains("\"ProjectRepositories\"")));
    }

    [SkippableFact]
    public async Task TheGooseQuestions_ReadNoIssueText()
    {
        var board = await SeedAsync();
        await using var db = board.Open();

        await board.GooseAsync(db, keepDays: 30);

        AssertNoIssueText(board.Counter.Statements.Where(s => s.Sql.Contains("\"Comments\"")));
    }

    [SkippableFact]
    public async Task TheGooseQuestions_SendNoRowForOneAnsweredBeforeTheCutoff()
    {
        var board = await SeedAsync();
        await using var db = board.Open();

        var actions = await board.GooseAsync(db, keepDays: 30);

        Assert.Equal(["open", "answered"], actions.Select(a => a.State));
        Assert.Equal("recently", actions[1].Answer);
        var sent = board.Counter.Statements.Where(s => s.Sql.Contains("\"Comments\"")).ToList();
        Assert.Equal([2L, 1L], sent.Select(s => s.Rows));

        Assert.Equal(3, (await board.GooseAsync(db, keepDays: 0)).Count);
    }

    private static bool IsMergesRead(ReadCounter.Statement s) =>
        s.LoadsIssues && s.Sql.Contains("\"ProjectRepositories\"") && s.Sql.Contains("\"Contributions\"");

    private static void AssertNoIssueText(IEnumerable<ReadCounter.Statement> statements)
    {
        var sent = statements.ToList();

        Assert.NotEmpty(sent);
        Assert.All(sent, s => Assert.All(Unread, column => Assert.DoesNotContain(column, s.Sql)));
    }

    // ---- The board ----

    private sealed record Board(string Connection, string MergingKey, string ReviewKey)
    {
        public ReadCounter Counter { get; } = new();

        /// <summary>A fresh context whose every statement <see cref="Counter"/> sees, counted from here.</summary>
        public HatchContext Open()
        {
            Counter.Reset();
            return new HatchContext(Counter.Options(Connection));
        }

        private static readonly FakeTimeProvider Time = new(Now);

        private readonly IAuthService keys = new AuthService(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
            Options.Create(new AuthOptions()), Time, NullLogger<AuthService>.Instance);

        private readonly Runners runners = new(
            Options.Create(new HatchOptions()), Options.Create(new AuthOptions()), new StubHatchRevision());

        public Dispatch Dispatch(HatchContext db) =>
            new(db, new StubActorDirectory(), TestClaims.With(), Time, keys, new RunnerSessions(runners));

        public AttentionController Attention(HatchContext db)
        {
            var backup = new BackupService(
                Options.Create(new HatchOptions { BackupPath = "" }), new ConfigurationBuilder().Build(),
                new NoBackupProcess(), new BackupStatus(Time), Time, NullLogger<BackupService>.Instance);
            return new AttentionController(
                db, new StubActorDirectory(), runners, Time, Dispatch(db), backup, keys, new GooseWatch(Time),
                Options.Create(new HatchOptions()), new WorkControllerTests.StubCallerIdentity(), new RunnerSessions(runners),
                Options.Create(new AuthOptions()));
        }

        public Task<IReadOnlyList<GooseActionDto>> GooseAsync(HatchContext db, int keepDays)
        {
            Counter.Reset();
            return GooseActions.ReadAsync(db, keys, (true, null), new HatchOptions { GooseKeepDays = keepDays }, Now, default);
        }
    }

    private sealed class NoBackupProcess : IBackupProcess
    {
        public Task<BackupProcessResult> RunAsync(BackupProcessStart start, Stream stdout, CancellationToken ct) =>
            Task.FromResult(new BackupProcessResult(0, ""));
    }

    /// <summary>
    /// One project with a repository and a decisions limit: a ticket ready in the merges column, one waiting on an
    /// approver in review, and three board questions - answered long ago, answered lately, and open.
    /// </summary>
    private static async Task<Board> SeedAsync()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - run `make test-api-db`, or point the variable at a scratch database.");
        var connection = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

        var review = new EfHatchStatus { Name = "review", SortOrder = 30 };
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 35, IsProtected = true, MergesPullRequest = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now, DecisionsLimit = 4 };
        db.AddRange(review, merges, done, project);
        await db.SaveChangesAsync();

        var canonical = RemoteIdentity.Canonical(Remote).Canonical!;
        db.Add(new EfHatchProjectRepository { ProjectId = project.Id, Remote = Remote, Canonical = canonical, CreatedAt = Now });

        EfHatchIssue Issue(int number, EfHatchStatus status) => new()
        {
            ProjectId = project.Id, Number = number, Type = "story", Title = $"row {number}", StatusId = status.Id,
            Description = "a description", Specification = "a specification", Rank = number, CreatedBy = "test",
            CreatedAt = Now, UpdatedAt = Now, PullRequestUrl = $"https://example.test/acme/aerie/pull/{number}",
        };

        var merging = Issue(1, merges);
        var reviewing = Issue(2, review);
        db.AddRange(merging, reviewing);
        await db.SaveChangesAsync();

        foreach (var issue in new[] { merging, reviewing })
        {
            db.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = canonical, Canonical = canonical, Trunk = "main", TrunkSha = "t1",
                Branch = "aer", BranchSha = "b1", Verdict = MergeVerdicts.Clean, HoldsTrunk = true,
                CheckedAt = Now, Runner = "somewhere", CheckedBy = "hatch",
            });
            db.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = canonical, Canonical = canonical, Branch = "aer", Sha = "b1",
                ShaSince = Now, Verdict = BuildVerdicts.Passed, CheckedAt = Now, Runner = "somewhere", CheckedBy = "hatch",
            });
        }

        EfHatchComment Question(int daysAgo) => new()
        {
            IssueId = reviewing.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?",
            Kind = EfHatchComment.Question, OnAnswer = EfHatchComment.OnAnswerHumanWork, CreatedAt = Now.AddDays(-daysAgo),
        };

        var old = Question(90);
        var recent = Question(80);
        var open = Question(70);
        db.AddRange(old, recent, open);
        await db.SaveChangesAsync();

        EfHatchComment Answer(EfHatchComment question, string body, int daysAgo) => new()
        {
            IssueId = reviewing.Id, Author = "ana", Body = body, Kind = EfHatchComment.Answer, AnswersId = question.Id,
            CreatedAt = Now.AddDays(-daysAgo),
        };

        db.AddRange(Answer(old, "long ago", 60), Answer(recent, "recently", 1));
        await db.SaveChangesAsync();

        return new Board(connection, "AER-1", "AER-2");
    }
}
