using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="GooseStuckCheck"/> - the <c>stuck</c> check, HA-3558's own, over
/// HA-3549's own summary. Pinned here: the bound on the board's own mark, the
/// paused carve-out, the merge-column liveness gate, a ready step no live
/// runner can take, the rings-and-chains walk over <see cref="Deadlocks.Find"/>,
/// that a reason change keeps the clock and dropping out loses it, the fold of
/// two equal sweeps, and the off switch. It opens no finding, so there is no
/// <c>GooseFindingsTests</c> reconciler to defer to - the sighting reconcile is
/// this file's own.
/// </summary>
public class GooseStuckCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(60);

    [Fact]
    public void TheCheck_IsNamedStuck()
    {
        var h = new Harness();
        Assert.Equal("stuck", h.NewCheck().Name);
        Assert.Equal(GooseStuckCheck.CheckName, h.NewCheck().Name);
    }

    [Fact]
    public async Task AMarkedTicket_EntersConcludedAtTheBound_NotAMinuteShort()
    {
        var h = new Harness();
        var (issue, _) = await h.SeedStuckQuestionAsync();
        var key = h.KeyOf(issue);

        await h.SweepAsync();

        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        var observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        observation = await h.SweepAsync();
        Assert.Equal(key, observation.Concluded);
    }

    [Fact]
    public async Task APausedProject_ExcludesAMergeRowWithNoDriver_EvenWithALiveRunner()
    {
        var h = new Harness();
        var head = await h.SeedMergingHeadAsync();
        await h.AssertStuckAsync(head);
        await h.AddLoopRunnerAsync("alder");
        await h.PauseProjectAsync();

        await h.SweepAsync();
        h.Time.Advance(Bound);
        var observation = await h.SweepAsync();

        Assert.Equal("none", observation.Concluded);
    }

    [Fact]
    public async Task APausedIssue_ExcludesAMergeRowWithNoDriver_EvenWithALiveRunner()
    {
        var h = new Harness();
        var head = await h.SeedMergingHeadAsync();
        await h.AssertStuckAsync(head);
        await h.AddLoopRunnerAsync("alder");
        await h.PauseIssueAsync(head);

        await h.SweepAsync();
        h.Time.Advance(Bound);
        var observation = await h.SweepAsync();

        Assert.Equal("none", observation.Concluded);
    }

    [Fact]
    public async Task TheLivenessGate_ExcludesAMergeRowWithNoRunnerLive_ButIncludesItOnceOneIs()
    {
        var h = new Harness();
        var head = await h.SeedMergingHeadAsync();
        await h.AssertStuckAsync(head);
        var key = h.KeyOf(head);

        await h.SweepAsync();
        h.Time.Advance(Bound);
        var observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);

        await h.AddLoopRunnerAsync("alder");
        await h.SweepAsync();
        h.Time.Advance(Bound);
        observation = await h.SweepAsync();

        Assert.Equal(key, observation.Concluded);
    }

    [Fact]
    public async Task AQuestionSetAside_IsOfferedOnNoTicketsMessage()
    {
        var h = new Harness();
        var (issue, question) = await h.SeedStuckQuestionAsync();
        question.Options = Questions.WriteOptions([new("a"), new("b")]);
        await h.Db.SaveChangesAsync();
        var closed = await h.SeedAsync("task", h.Done);
        Assert.Contains(issue.Id, (await h.NewTicketMessages(h.NewReadyWork()).ReadAsync(default)).Questions.Keys);

        await QuestionSetAsideTests.SetAsideAsync(h.Db, question.Id, closed.Id);

        Assert.DoesNotContain(issue.Id, (await h.NewTicketMessages(h.NewReadyWork()).ReadAsync(default)).Questions.Keys);
    }

    [Fact]
    public async Task AReasonChange_KeepsTheClock()
    {
        var h = new Harness(stallResumeMinutes: 0);
        var (issue, question) = await h.SeedStuckQuestionAsync();
        var key = h.KeyOf(issue);

        await h.SweepAsync();
        h.Time.Advance(Bound - TimeSpan.FromMinutes(5));
        await h.SweepAsync();

        // The question is answered, but the same ticket is stalled with no
        // resume window - a different reason, the same "stuck".
        await h.AnswerAsync(question);
        h.StallWithNoResume(issue);
        await h.AssertStalledAndStuckAsync(issue);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var observation = await h.SweepAsync();

        Assert.Equal(key, observation.Concluded);
    }

    [Fact]
    public async Task ATicketThatStopsBeingStuck_LosesItsClock_AndComingBackRestartsIt()
    {
        var h = new Harness();
        var (issue, question) = await h.SeedStuckQuestionAsync();
        var key = h.KeyOf(issue);

        await h.SweepAsync();
        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        await h.SweepAsync();

        await h.AnswerAsync(question);
        await h.SweepAsync();
        Assert.Empty(await h.Db.GooseSightings.Where(s => s.Subject == key).ToListAsync());

        // A minute would have been enough on the old clock - it is not on a new one.
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);

        // Back again: a fresh clock, not the old one's remainder.
        await h.AskAsync(issue);
        await h.SweepAsync();
        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        observation = await h.SweepAsync();
        Assert.Equal(key, observation.Concluded);
    }

    [Fact]
    public async Task ATicketInTheFirstColumn_IsNeverCounted_AndMovingItOnStartsItsClockThere()
    {
        var h = new Harness();
        var issue = await h.SeedAsync("task", h.Todo);
        await h.AskAsync(issue);
        var key = h.KeyOf(issue);

        var seed = new ChatOutboxSeed(h.Db, Now);
        var workspace = await seed.WorkspaceAsync("T1", h.ProjectId);
        var owner = Guid.NewGuid();
        h.AppDb.People.Add(new EfPerson { Id = owner, Name = "P", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
        await h.AppDb.SaveChangesAsync();
        h.Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = h.ProjectId, PersonId = owner, Role = ProjectMemberRole.Owner, CreatedAt = Now });
        await h.Db.SaveChangesAsync();
        await seed.LinkAsync(workspace, owner);

        await h.SweepAsync();
        h.Time.Advance(Bound);
        var observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);
        Assert.Empty(h.Db.GooseSightings);
        Assert.Empty(h.Db.ChatMessages);

        issue.StatusId = h.InProgress;
        await h.Db.SaveChangesAsync();
        await h.SweepAsync(); // the clock starts here

        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        observation = await h.SweepAsync();
        Assert.Equal("none", observation.Concluded);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        observation = await h.SweepAsync();
        Assert.Equal(key, observation.Concluded);
    }

    [Fact]
    public async Task TwoSweepsWithTheSameStuckSet_FoldIntoOneEntry()
    {
        var h = new Harness();
        await h.SeedStuckQuestionAsync();

        await h.SweepAsync();
        h.Time.Advance(Bound);
        var first = await h.SweepAsync();

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var second = await h.SweepAsync();

        Assert.Equal(first.Concluded, second.Concluded);
        Assert.NotEqual(first.Looked, second.Looked);

        var checkName = h.NewCheck().Name;
        Assert.True(
            new GooseEntry(checkName, first.Looked, first.Concluded, false, null)
                .SameConclusionAs(new GooseEntry(checkName, second.Looked, second.Concluded, false, null)));
    }

    [Fact]
    public async Task ABoundOfZero_TurnsTheCheckOff_AndClearsExistingRows()
    {
        var h = new Harness();
        await h.SeedStuckQuestionAsync();

        await h.SweepAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
        Assert.NotEmpty(await h.Db.GooseSightings.Where(s => s.Check == "stuck").ToListAsync());

        h.UseBound(0);
        var observation = await h.SweepAsync();

        Assert.Equal("turned off", observation.Looked);
        Assert.Equal("nothing standing", observation.Concluded);
        Assert.Empty(await h.Db.GooseSightings.Where(s => s.Check == "stuck").ToListAsync());
    }

    [Fact]
    public void ANegativeBound_ActsAsSixtyMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(60), GooseSettings.StuckBound(new HatchOptions { GooseStuckMinutes = -1 }));
        Assert.Equal(TimeSpan.FromMinutes(60), GooseSettings.StuckBound(new HatchOptions()));
    }

    // ---- UntakenSteps: a ready step no live runner can take ----

    [Fact]
    public void UntakenSteps_WithNoRunnerLive_NamesNothing()
    {
        var step = ReadyStep(1, []);
        Assert.Empty(GooseStuckCheck.UntakenSteps([step], liveRunnerCount: 0));
    }

    [Fact]
    public void UntakenSteps_WithALiveRunner_NamesOnlyTheStepWithNoTaker()
    {
        var taken = ReadyStep(1, ["alder"]);
        var untaken = ReadyStep(2, []);

        Assert.Equal([2L], GooseStuckCheck.UntakenSteps([taken, untaken], liveRunnerCount: 1));
    }

    private static Dispatch.ReadyStep ReadyStep(long issueId, IReadOnlyList<string> takers) =>
        new(issueId, 1, "AER", IssueKey.Format("AER", (int)issueId), issueId, takers, [], []);

    // ---- RingsAndChains: Deadlocks.Find's ids, trimmed to what stands for itself ----

    private static readonly EfHatchStatus RingStatus = new() { Name = "todo", SortOrder = 10 };

    private static ScanRow RRow(long id, IReadOnlyList<long>? waitsOn = null, bool deadEnd = false) =>
        new(
            new EfHatchIssue
            {
                Id = id, ProjectId = 1, Number = (int)id, Type = "task", Title = "t", Description = "",
                StatusId = RingStatus.Id, Rank = id, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            },
            RingStatus, null, null, null, "normal", false,
            WaitsOn: waitsOn, DeadEnd: deadEnd);

    [Fact]
    public void RingsAndChains_ATwoRingWithNoDeadEnd_CountsBothTickets()
    {
        var rows = new[] { RRow(1, [2]), RRow(2, [1]) };

        Assert.Equal(new HashSet<long> { 1, 2 }, GooseStuckCheck.RingsAndChains(rows));
    }

    [Fact]
    public void RingsAndChains_TenTicketsBehindOneDeadEnd_NamesOnlyTheDeadEnd()
    {
        var rows = new List<ScanRow> { RRow(1, [], deadEnd: true) };
        for (long id = 2; id <= 11; id++) rows.Add(RRow(id, [id - 1]));

        Assert.Equal(new HashSet<long> { 1 }, GooseStuckCheck.RingsAndChains(rows));
    }

    [Fact]
    public void RingsAndChains_ARowWaitingOnARingWithNoDeadEnd_CountsItToo()
    {
        var rows = new[] { RRow(1, [2]), RRow(2, [1]), RRow(3, [1]) };

        Assert.Equal(new HashSet<long> { 1, 2, 3 }, GooseStuckCheck.RingsAndChains(rows));
    }

    [Fact]
    public void RingsAndChains_AChainWithNoDeadlock_NamesNothing()
    {
        var rows = new[] { RRow(1, []), RRow(2, [1]), RRow(3, [2]) };

        Assert.Empty(GooseStuckCheck.RingsAndChains(rows));
    }

    internal sealed class Harness
    {
        public HatchContext Db { get; }

        public FakeTimeProvider Time { get; } = new(Now);

        public AppDbContext AppDb { get; } = RosterSeed.NewAppDb();

        /// <summary>What tells a project's only owner, built for each sweep. A test may replace it with a subclass.</summary>
        public Func<TicketMessages, StuckOwnerMessages> Owners { get; set; }

        /// <summary>The wall, off unless a test turns it on.</summary>
        public AuthOptions Auth { get; } = new() { Enabled = false };

        public int ProjectId { get; }
        public int Todo { get; }
        public int InProgress { get; }
        public int Review { get; }
        public int Merging { get; }
        public int Done { get; }

        private readonly EfHatchProject project;
        private readonly StubActorDirectory actors = new();
        private readonly IssueClaims claims;
        private readonly Dispatch dispatch;
        private readonly Runners runners;
        private readonly HatchOptions goose = new();
        private int nextNumber = 1;

        /// <summary>
        /// <paramref name="stallResumeMinutes"/> is zero only for the test that
        /// needs a stall to hold with no resume window - every other test takes
        /// the shipped default, where a bare stall resumes itself and so is no
        /// stand-in reason. <paramref name="options"/> puts the board on a real database; with none it is in memory.
        /// </summary>
        public Harness(int stallResumeMinutes = TestClaims.StallResumeMinutes, DbContextOptions<HatchContext>? options = null)
        {
            claims = TestClaims.With(stallResumeMinutes: stallResumeMinutes);
            DbOptions = options ?? new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            Db = new(DbOptions);

            project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
            var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
            var merging = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
            var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
            Db.AddRange(project, todo, doing, review, merging, done);
            Db.SaveChanges();

            ProjectId = project.Id;
            Todo = todo.Id;
            InProgress = doing.Id;
            Review = review.Id;
            Merging = merging.Id;
            Done = done.Id;

            dispatch = new Dispatch(Db, actors, claims, Time);
            Owners = tickets => new StuckOwnerMessages(
                Db, RosterSeed.For(Db, AppDb), new ChatOutbox(Db, Time), Links, tickets, Options.Create(Auth), Time,
                NullLogger<StuckOwnerMessages>.Instance);
            // Wide on purpose, as TrainNoDriverCheckTests' own harness is: a
            // seeded runner must still read as live across a sweep that
            // advances the clock a full bound's worth of minutes.
            runners = new Runners(
                Options.Create(new HatchOptions { RunnerGoneAfterSeconds = 7200 }),
                Options.Create(new AuthOptions { Enabled = false }), new StubRevision());

            // Without this, every row in progress is stuck on "no playbook
            // covers this move" regardless of a question - a true clear row
            // needs somewhere a playbook would carry it.
            Db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = InProgress, ToStatusId = Review, Types = "", Shape = EfHatchPlaybook.AnyShape,
                Prompt = "do the thing", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
            });
            Db.SaveChanges();
        }

        public void UseBound(int minutes) => goose.GooseStuckMinutes = minutes;

        public string KeyOf(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

        public void UsePublicUrl(string url) => goose.PublicBaseUrl = url;

        public ChatLinks Links => new(Options.Create(goose));

        /// <summary>One sweep's ready work, shared by the check and the waiting list as one job scope shares it.</summary>
        public GooseStuckCheck NewCheck()
        {
            var work = new ReadyWork(dispatch, Db, runners, claims, Time);
            return new(Db, work, Options.Create(goose), Time, Owners(NewTicketMessages(work)));
        }

        /// <summary>What builds a ticket's message, over the waiting list as <c>GET /api/waiting</c> reads it.</summary>
        public TicketMessages NewTicketMessages(ReadyWork work)
        {
            var keys = new AuthService(AppDb, Options.Create(Auth), Time, NullLogger<AuthService>.Instance);
            var caller = new StubCallerIdentity();
            var backup = new BackupService(
                Options.Create(new HatchOptions()), new ConfigurationBuilder().Build(),
                new AttentionControllerTests.FakeBackupProcess(), new BackupStatus(Time), Time, NullLogger<BackupService>.Instance);
            var attention = new AttentionRead(
                Db, actors, runners, Time, dispatch, backup, keys, new GooseWatch(Time), Options.Create(goose), caller,
                new RunnerSessions(runners), Options.Create(Auth));

            return new TicketMessages(
                Db, new Waiting(Db, actors, Time, dispatch, attention, new StuckList(Db, work, Time), caller, keys), Links);
        }

        public StuckList NewStuckList() => new(Db, NewReadyWork(), Time);

        public ReadyWork NewReadyWork() => new(dispatch, Db, runners, claims, Time);

        /// <summary>The stuck list over another context on the same store, as a room's flow report reads it in a scope of its own.</summary>
        public StuckList NewStuckList(HatchContext db) => new(db, new ReadyWork(new Dispatch(db, actors, claims, Time), db, runners, claims, Time), Time);

        /// <summary>The options <see cref="Db"/> was made with, so another context can read the same store.</summary>
        public DbContextOptions<HatchContext> DbOptions { get; }

        /// <summary>One sweep, the way a new job scope runs it: a fresh read of the board, and a fresh check.</summary>
        public async Task<GooseObservation> SweepAsync()
        {
            var observation = await NewCheck().RunAsync(CancellationToken.None);
            await Db.SaveChangesAsync();
            return observation;
        }

        public async Task<EfHatchIssue> SeedAsync(string type, int statusId, long? parentId = null)
        {
            var number = nextNumber++;
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId, Number = number, Type = type, Title = "a thing", Description = "",
                StatusId = statusId, Rank = number, ParentId = parentId, CreatedBy = "test",
                CreatedAt = Time.GetUtcNow(), UpdatedAt = Time.GetUtcNow(),
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.Created, At = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchComment> AskAsync(EfHatchIssue issue, string author = "runner")
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = author, Body = "Which way?", Kind = EfHatchComment.Question, CreatedAt = Time.GetUtcNow(),
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question;
        }

        public async Task AnswerAsync(EfHatchComment question)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = question.IssueId, Author = "person", Body = "Yes", Kind = EfHatchComment.Answer,
                AnswersId = question.Id, CreatedAt = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A task in progress with one open question - the board's own mark, via QuestionFold.</summary>
        public async Task<(EfHatchIssue Issue, EfHatchComment Question)> SeedStuckQuestionAsync()
        {
            var issue = await SeedAsync("task", InProgress);
            var question = await AskAsync(issue);
            return (issue, question);
        }

        public void StallWithNoResume(EfHatchIssue issue)
        {
            issue.StalledAt = Time.GetUtcNow();
            issue.StalledWhy = "waiting on a decision";
            Db.SaveChanges();
        }

        /// <summary>
        /// A merges-column row with a clean, trunk-holding branch and a passed
        /// build, and no driver - TrainNoDriverCheckTests' own pattern.
        /// </summary>
        public async Task<EfHatchIssue> SeedMergingHeadAsync(string remote = "https://example.com/o/r")
        {
            var issue = await SeedAsync("story", Merging);
            issue.PullRequestUrl = $"{remote}/pull/1";
            await Db.SaveChangesAsync();

            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
                Verdict = MergeVerdicts.Clean, Branch = "aer-1-a-thing", BranchSha = new string('b', 40), HoldsTrunk = true,
                CheckedAt = Time.GetUtcNow(), Runner = "host:/checkout", CheckedBy = "runner",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Branch = "aer-1-a-thing", Sha = new string('b', 40),
                ShaSince = Time.GetUtcNow(), Verdict = BuildVerdicts.Passed, CheckedAt = Time.GetUtcNow(),
                Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();

            return issue;
        }

        public async Task AddLoopRunnerAsync(string name)
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name, Kind = EfHatchRunner.LoopKind, State = EfHatchRunner.Running,
                FirstSeenAt = Time.GetUtcNow(), LastSeenAt = Time.GetUtcNow(), Standing = true,
            });
            await Db.SaveChangesAsync();
        }

        public async Task PauseProjectAsync()
        {
            project.Priority = ProjectPriorities.Paused;
            await Db.SaveChangesAsync();
        }

        public async Task PauseIssueAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Paused;
            await Db.SaveChangesAsync();
        }

        /// <summary>Reads the row the way the check does, so a seed mistake fails here and not as a missing sighting.</summary>
        public async Task AssertStuckAsync(EfHatchIssue issue)
        {
            var scan = await dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
            var row = scan.Rows.Single(r => r.Issue.Id == issue.Id);
            Assert.True(row.Stuck);
        }

        public async Task AssertStalledAndStuckAsync(EfHatchIssue issue)
        {
            var scan = await dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
            var row = scan.Rows.Single(r => r.Issue.Id == issue.Id);
            Assert.True(row.Stuck);
            Assert.Contains("stalled", row.Blocked);
        }
    }

    private sealed class StubRevision : IHatchRevision
    {
        public string Revision => "dev";
        public int Sequence => 0;
        public DateTimeOffset? BuiltAt => null;
        public bool IsDevelopment => true;
    }
}
