using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="TrainNoDriverCheck"/> - the <c>train-no-driver</c> check, HA-3442's
/// own <see cref="FindingCheck"/>. Pinned here: when it opens (on the first
/// sweep, with no runner passing the election), what it says, that it closes
/// when a runner passes or the head changes, and that the train-ready setting at
/// zero turns it off. The reconciler itself is <c>GooseFindingsTests</c>'s.
/// </summary>
public class TrainNoDriverCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Name_IsTrainNoDriver()
    {
        Assert.Equal("train-no-driver", NewHarness().Check.Name);
    }

    [Fact]
    public async Task AReadyHeadAndNoRunner_OpensOneFindingOnTheFirstSweep()
    {
        var h = NewHarness();
        var head = await h.SeedMergingHeadAsync();

        await h.SweepAsync();

        var finding = await h.Db.GooseFindings.SingleAsync();
        Assert.Equal("train-no-driver", finding.Check);
        Assert.Equal("AER", finding.Subject);
        Assert.Equal(IssueKey.Format("AER", head.Number), finding.Token);
        Assert.Equal(h.ProjectId, finding.ProjectId);
        Assert.Equal($"Nobody can drive AER's merge train, and AER-{head.Number} is ready to merge.", finding.Sentence);
        Assert.Null(finding.ClosedAt);
    }

    [Fact]
    public async Task TheEvidence_NamesEachLiveRunnerAndItsFirstFailedTest()
    {
        var h = NewHarness();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();
        await h.SeedRunnerHeardAtAsync("here:/one", Now);
        await h.SeedRunnerHeardAtAsync("gone:/two", Now.AddHours(-3));

        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync()).Evidence);
        Assert.Equal(IssueKey.Format("AER", head.Number), evidence.Single(e => e.Label == "head").Value);
        Assert.Equal("merge", evidence.Single(e => e.Label == "judged").Value);
        Assert.Equal(
            "Cannot drive. It holds no checkout of AER's repository.",
            evidence.Single(e => e.Label == "here:/one").Value);
        Assert.DoesNotContain(evidence, e => e.Label == "gone:/two");
        Assert.DoesNotContain(evidence, e => e.Label == "runners");
    }

    [Fact]
    public async Task WithNoLiveRunnerAtAll_OneLineSaysSo()
    {
        var h = NewHarness();
        await h.SeedMergingHeadAsync();
        await h.SeedRunnerHeardAtAsync("gone:/two", Now.AddHours(-3));

        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync()).Evidence);
        Assert.Equal("No runner has been heard from in 60 minutes.", evidence.Single(e => e.Label == "runners").Value);
        Assert.DoesNotContain(evidence, e => e.Label == "gone:/two");
    }

    [Fact]
    public async Task ARunnerComingLiveAndPassing_ClosesItOnTheNextSweep()
    {
        var h = NewHarness();
        await h.SeedMergingHeadAsync();
        await h.SweepAsync();
        Assert.Null((await h.Db.GooseFindings.SingleAsync()).ClosedAt);

        await h.BindRepositoryAsync("https://example.com/o/r");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SeedDriverAsync("here:/one");
        await h.SweepAsync();

        var finding = await h.Db.GooseFindings.SingleAsync();
        Assert.Equal(h.Time.GetUtcNow(), finding.ClosedAt);
    }

    [Fact]
    public async Task AHeadThatChanges_ClosesTheOldFindingAndOpensANew()
    {
        var h = NewHarness();
        var first = await h.SeedMergingHeadAsync();
        await h.SweepAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.MoveOutOfMergesAsync(first);
        var second = await h.SeedMergingHeadAsync();
        await h.SweepAsync();

        var findings = await h.Db.GooseFindings.OrderBy(f => f.Id).ToListAsync();
        Assert.Equal(2, findings.Count);
        Assert.Equal(IssueKey.Format("AER", first.Number), findings[0].Token);
        Assert.NotNull(findings[0].ClosedAt);
        Assert.Equal(IssueKey.Format("AER", second.Number), findings[1].Token);
        Assert.Null(findings[1].ClosedAt);
    }

    [Fact]
    public async Task TheHeadLeavingAndNoOtherTakingItsPlace_ClosesTheFinding()
    {
        var h = NewHarness();
        var head = await h.SeedMergingHeadAsync();
        await h.SweepAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.MoveOutOfMergesAsync(head);
        await h.SweepAsync();

        Assert.NotNull((await h.Db.GooseFindings.SingleAsync()).ClosedAt);
    }

    [Fact]
    public async Task TrainReadyMinutesAtZero_ClosesItAndOpensNoOther()
    {
        var h = NewHarness();
        await h.SeedMergingHeadAsync();
        await h.SweepAsync();
        Assert.Null((await h.Db.GooseFindings.SingleAsync()).ClosedAt);

        h.Check = h.BuildCheck(0);
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.SweepAsync();

        var finding = await h.Db.GooseFindings.SingleAsync();
        Assert.Equal(h.Time.GetUtcNow(), finding.ClosedAt);
    }

    [Fact]
    public async Task AProjectWithADriver_OpensNone()
    {
        var h = NewHarness();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();
        await h.SeedDriverAsync("here:/one");

        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.ToListAsync());
    }

    [Fact]
    public async Task AHeadFiledFromAFinding_OpensNone()
    {
        var h = NewHarness();
        var head = await h.SeedMergingHeadAsync();
        h.Db.GooseFindings.Add(new EfHatchGooseFinding
        {
            Check = "some-other-check", Subject = "whatever", Token = "whatever",
            BeganAt = Now, OpenedAt = Now, Sentence = "s", BugIssueId = head.Id,
        });
        await h.Db.SaveChangesAsync();

        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "train-no-driver").ToListAsync());
    }

    [Fact]
    public async Task Looked_NamesTheProjectTheHeadAndThatNobodyDrives()
    {
        var h = NewHarness();
        var head = await h.SeedMergingHeadAsync();

        var observation = await h.Check.RunAsync(CancellationToken.None);

        Assert.Equal($"AER: AER-{head.Number} judged merge, no driver", observation.Looked);
    }

    [Fact]
    public async Task NoProjectHasAHead_LooksAtNothingAndOpensNothing()
    {
        var h = NewHarness();

        var observation = await h.Check.RunAsync(CancellationToken.None);

        Assert.Equal("no project has a merge train head", observation.Looked);
        Assert.Empty(await h.Db.GooseFindings.ToListAsync());
    }

    private static Harness NewHarness(int? trainReadyMinutes = null)
    {
        var h = new Harness();
        if (trainReadyMinutes is { } minutes) h.Check = h.BuildCheck(minutes);
        return h;
    }

    private sealed class Harness
    {
        public HatchContext Db { get; }

        public FakeTimeProvider Time { get; } = new(Now);

        public TrainNoDriverCheck Check { get; set; }

        public int ProjectId { get; }

        public int MergesStatusId { get; }

        private readonly IssuesController issues;
        private readonly AppDbContext coreDb;
        private readonly IAuthService keys;
        private readonly Dispatch dispatch;
        private readonly Runners runners;
        private readonly IOptions<HatchOptions> options;
        private int nextRunnerSeen;

        public Harness()
        {
            Db = new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            Db.Projects.Add(project);
            var merges = new EfHatchStatus { Name = "merges", SortOrder = 40, IsProtected = true, MergesPullRequest = true };
            Db.Add(merges);
            Db.SaveChanges();
            ProjectId = project.Id;
            MergesStatusId = merges.Id;

            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            coreDb = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            keys = new AuthService(coreDb, Options.Create(new AuthOptions { Enabled = false }), Time, NullLogger<AuthService>.Instance);
            dispatch = new Dispatch(Db, actors, claims, Time);
            // Wide on purpose: a seeded driver must still read as live across a
            // sweep that advances the clock a full bound's worth of minutes.
            runners = new Runners(
                Options.Create(new HatchOptions { RunnerGoneAfterSeconds = 3600 }),
                Options.Create(new AuthOptions { Enabled = false }), new StubRevision());

            var caller = new StubCaller();
            issues = new IssuesController(Db, new RankService(Db), actors, claims, caller, Time, new ProjectAccess(Db, actors));

            options = Options.Create(new HatchOptions());
            Check = BuildCheck(null);
        }

        public TrainNoDriverCheck BuildCheck(int? trainReadyMinutes)
        {
            var opts = trainReadyMinutes is { } minutes
                ? Options.Create(new HatchOptions { GooseTrainReadyMinutes = minutes })
                : options;
            return new TrainNoDriverCheck(Db, dispatch, runners, keys, opts, Time);
        }

        public async Task SweepAsync()
        {
            await Check.RunAsync(CancellationToken.None);
            await Db.SaveChangesAsync();
        }

        /// <summary>A remote bound to the shared project - RunnersControllerTests' own pattern.</summary>
        public async Task<EfHatchProjectRepository> BindRepositoryAsync(string remote)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var repo = new EfHatchProjectRepository
            {
                ProjectId = ProjectId, Remote = remote, Canonical = canonical!, SortOrder = 0, CreatedAt = Now,
            };
            Db.ProjectRepositories.Add(repo);
            await Db.SaveChangesAsync();
            return repo;
        }

        /// <summary>
        /// A merges-column row with a clean, trunk-holding branch and a passed
        /// build - RunnersControllerTests' own <c>SeedMergingHeadAsync</c>.
        /// </summary>
        public async Task<EfHatchIssue> SeedMergingHeadAsync(string remote = "https://example.com/o/r")
        {
            var created = Value(await issues.CreateIssue(
                new IssueCreateRequest(ProjectId, "story", "a thing", null, null, null, null), default));
            var issue = await FindAsync(created.Key);
            issue.StatusId = MergesStatusId;
            issue.PullRequestUrl = $"{remote}/pull/1";
            await Db.SaveChangesAsync();

            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Trunk = "main",
                TrunkSha = new string('a', 40), Verdict = MergeVerdicts.Clean, Branch = "aer-1-a-thing",
                BranchSha = new string('b', 40), HoldsTrunk = true, CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Branch = "aer-1-a-thing",
                Sha = new string('b', 40), ShaSince = Now, Verdict = BuildVerdicts.Passed,
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();

            return issue;
        }

        /// <summary>
        /// Puts the seeded head behind the trunk and fails the trunk with another
        /// issue, outside the merges column, named as its fix.
        /// </summary>
        public async Task HoldBehindFailingTrunkAsync()
        {
            foreach (var check in await Db.MergeChecks.ToListAsync()) check.HoldsTrunk = false;
            var created = Value(await issues.CreateIssue(
                new IssueCreateRequest(ProjectId, "bug", "the fix", null, null, null, null), default));
            var fix = await FindAsync(created.Key);
            var elsewhere = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            Db.Add(elsewhere);
            await Db.SaveChangesAsync();
            fix.StatusId = elsewhere.Id;

            var remote = "https://example.com/o/r";
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                Remote = remote, Canonical = canonical!, Trunk = "main", Sha = new string('1', 40), ShaSince = Now,
                Verdict = BuildVerdicts.Failed, Failing = EfHatchBuildCheck.WriteFailing([new FailingCheckDto("api", null)]),
                OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(["api"]), FailingSince = Now, FixIssueId = fix.Id,
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A second, unrelated row in the same merges column, for the "behind" count.</summary>
        public async Task SeedBehindAsync()
        {
            var created = Value(await issues.CreateIssue(
                new IssueCreateRequest(ProjectId, "story", "another thing", null, null, null, null), default));
            var issue = await FindAsync(created.Key);
            issue.StatusId = MergesStatusId;
            await Db.SaveChangesAsync();
        }

        private async Task<EfHatchIssue> FindAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>A live, eligible runner for the shared project, written straight to the table.</summary>
        public async Task SeedDriverAsync(string name, string remote = "git@example.com:o/r.git")
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name, Kind = EfHatchRunner.LoopKind, State = EfHatchRunner.Running,
                FirstSeenAt = Now.AddSeconds(nextRunnerSeen++), LastSeenAt = Time.GetUtcNow(), Remotes = remote,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A runner last heard from at <paramref name="heardAt"/>, with a checkout of no bound repository.</summary>
        public async Task SeedRunnerHeardAtAsync(string name, DateTimeOffset heardAt, string remote = "git@example.com:o/elsewhere.git")
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name, Kind = EfHatchRunner.LoopKind, State = EfHatchRunner.Running,
                FirstSeenAt = Now.AddSeconds(nextRunnerSeen++), LastSeenAt = heardAt, Remotes = remote,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>Moves <paramref name="issue"/> out of the merges column, so it is no head.</summary>
        public async Task MoveOutOfMergesAsync(EfHatchIssue issue)
        {
            var elsewhere = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            Db.Add(elsewhere);
            await Db.SaveChangesAsync();
            issue.StatusId = elsewhere.Id;
            await Db.SaveChangesAsync();
        }

        public void AddDriverStalledEvent(long issueId, string passedOver, string elected, DateTimeOffset? at = null)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId, Actor = "Hatch", Kind = EfHatchIssueEvent.DriverStalled,
                Payload = JsonSerializer.Serialize(new { passedOver, elected }), At = at ?? Time.GetUtcNow(),
            });
            Db.SaveChanges();
        }

        private static T Value<T>(ActionResult<T> result) =>
            result.Result is CreatedAtActionResult created ? (T)created.Value! : result.Value!;
    }

    private sealed class StubRevision : IHatchRevision
    {
        public string Revision => "dev";
        public int Sequence => 0;
        public DateTimeOffset? BuiltAt => null;
        public bool IsDevelopment => true;
    }

    private sealed class StubCaller : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(CallerIdentity.Unattributed);
    }
}
