using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="HopWaitingCheck"/> - HA-3472: a pre-approved ticket whose next
/// move is an approve or close hop has been clear for longer than a bound and
/// nothing has moved it. Pinned here: when it opens and closes, what starts the
/// row's clock and what must not, what keeps a row out, the count, the off
/// switch, and what the evidence says. The reconciler itself is
/// <c>GooseFindingsTests</c>'s.
/// </summary>
public class HopWaitingCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(10);

    [Fact]
    public void TheCheck_IsNamedHopWaiting()
    {
        var h = new Harness();
        Assert.Equal("hop-waiting", h.NewCheck().Name);
        Assert.Equal(HopWaitingCheck.CheckName, h.NewCheck().Name);
    }

    [Fact]
    public async Task AnApproveHopClearForTheBound_OpensOneFindingAtTheBound_KeptAcrossSweeps_AndClosesWhenItMoves()
    {
        var h = new Harness();
        var story = await h.SeedApproveHopAsync();
        await h.AssertHopAsync(story, HopKinds.Approve);

        await h.SweepAsync();
        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();

        var finding = Assert.Single(await h.OpenFindingsAsync());
        Assert.Equal("AER", finding.Subject);
        Assert.Equal(h.ProjectId, finding.ProjectId);
        Assert.Equal("AER has 1 ticket ready for the board to move and nothing has moved it", finding.Sentence);

        var key = h.KeyOf(story);
        var evidence = GooseFindingEvidence.Read(finding.Evidence);
        var row = evidence.Single(e => e.Label == key).Value;
        Assert.StartsWith("approve hop, clear for 10 min, since ", row);

        // The same finding, not a new one, across many more sweeps.
        for (var i = 0; i < 5; i++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(5));
            await h.SweepAsync();
        }

        var kept = Assert.Single(await h.OpenFindingsAsync());
        Assert.Equal(finding.Id, kept.Id);
        Assert.Equal(1, await h.Db.GooseFindings.CountAsync(f => f.Check == "hop-waiting"));

        await h.MoveAsync(story, h.Merging);
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
        Assert.NotNull((await h.Db.GooseFindings.SingleAsync(f => f.Check == "hop-waiting")).ClosedAt);
    }

    [Fact]
    public async Task AnApproveHopThatMovesToDone_ClosesTheFindingOnTheNextSweep()
    {
        var h = new Harness();
        var story = await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());

        await h.MoveAsync(story, h.Done);
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ACloseHop_Opens_AndTheLastChildClosing_RestartsItsClock()
    {
        var h = new Harness();
        var (story, child) = await h.SeedCloseHopAsync();
        await h.AssertHopAsync(story, HopKinds.Close);

        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        // The child's own move, a minute before the bound: the hop waited for it.
        await h.RecordMoveAsync(child);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        // Ten minutes from the story's own events has passed, but not from the child's move.
        h.Time.Advance(Bound - TimeSpan.FromMinutes(2));
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();

        var finding = Assert.Single(await h.OpenFindingsAsync());
        var evidence = GooseFindingEvidence.Read(finding.Evidence);
        Assert.StartsWith("close hop, clear for 10 min, since ", evidence.Single(e => e.Label == h.KeyOf(story)).Value);
    }

    [Fact]
    public async Task RewritingCheckedAtWithNoEvent_DoesNotRestartTheClock()
    {
        var h = new Harness();
        await h.SeedApproveHopAsync();

        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        foreach (var check in await h.Db.MergeChecks.ToListAsync()) check.CheckedAt = h.Time.GetUtcNow();
        foreach (var check in await h.Db.BuildChecks.ToListAsync()) check.CheckedAt = h.Time.GetUtcNow();
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        foreach (var check in await h.Db.MergeChecks.ToListAsync()) check.CheckedAt = h.Time.GetUtcNow();
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Single(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ANewBuildResult_RestartsTheClock_AndClosesAnOpenFinding()
    {
        var h = new Harness();
        var story = await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = story.Id, Actor = "runner", Kind = EfHatchIssueEvent.BuildCheckChanged, At = h.Time.GetUtcNow(),
        });
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ALiveClaimOnTheRow_IsNotCounted()
    {
        var h = new Harness();
        var story = await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());

        h.Claim(story, "alder");
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ARowFoldedForAPerson_IsNotCounted()
    {
        var h = new Harness();
        var story = await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());

        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = story.Id, Author = "runner", Body = "Which way?", Kind = EfHatchComment.Question, CreatedAt = h.Time.GetUtcNow(),
        });
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task TwoRows_GiveACountOfTwo_AndOneMovingKeepsTheFindingAtOne()
    {
        var h = new Harness();
        var first = await h.SeedApproveHopAsync();
        var second = await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();

        var finding = Assert.Single(await h.OpenFindingsAsync());
        Assert.Equal("AER has 2 tickets ready for the board to move and nothing has moved them", finding.Sentence);
        var evidence = GooseFindingEvidence.Read(finding.Evidence);
        Assert.Contains(evidence, e => e.Label == h.KeyOf(first));
        Assert.Contains(evidence, e => e.Label == h.KeyOf(second));

        await h.MoveAsync(first, h.Merging);
        await h.SweepAsync();

        var kept = Assert.Single(await h.OpenFindingsAsync());
        Assert.Equal(finding.Id, kept.Id);
        Assert.Equal("AER has 1 ticket ready for the board to move and nothing has moved it", kept.Sentence);
        Assert.DoesNotContain(GooseFindingEvidence.Read(kept.Evidence), e => e.Label == h.KeyOf(first));

        await h.MoveAsync(second, h.Done);
        await h.SweepAsync();

        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ABoundOfZero_TurnsTheCheckOff_AndClosesAnOpenFinding()
    {
        var h = new Harness();
        await h.SeedApproveHopAsync();
        h.Time.Advance(TimeSpan.FromHours(3));

        h.UseBound(0);
        await h.SweepAsync();
        Assert.Empty(await h.Db.GooseFindings.ToListAsync());

        h.UseBound(10);
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());

        h.UseBound(0);
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());
    }

    [Fact]
    public async Task ANegativeBound_ActsAsTen()
    {
        var h = new Harness();
        await h.SeedApproveHopAsync();
        h.UseBound(-5);

        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Empty(await h.OpenFindingsAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Single(await h.OpenFindingsAsync());
        Assert.Equal(TimeSpan.FromMinutes(10), GooseSettings.HopWaitingBound(new HatchOptions { GooseHopWaitingMinutes = -1 }));
        Assert.Equal(TimeSpan.FromMinutes(10), GooseSettings.HopWaitingBound(new HatchOptions()));
    }

    [Fact]
    public async Task TheEvidence_NamesAHeldRunnerAndAnIdleOne()
    {
        var h = new Harness();
        await h.SeedApproveHopAsync();
        var busy = await h.SeedAsync("task", h.InProgress);
        await h.AddLoopRunnerAsync("alder");
        await h.AddLoopRunnerAsync("birch");

        h.Time.Advance(Bound);
        h.Claim(busy, "alder");
        foreach (var runner in await h.Db.LegacyRunners.ToListAsync()) runner.LastSeenAt = h.Time.GetUtcNow();
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read(Assert.Single(await h.OpenFindingsAsync()).Evidence);
        Assert.Equal($"holding {h.KeyOf(busy)} (in progress)", evidence.Single(e => e.Label == "alder").Value);
        Assert.Equal("idle", evidence.Single(e => e.Label == "birch").Value);
    }

    [Fact]
    public async Task TheEvidence_SaysSoWhenNoRunnerIsLive()
    {
        var h = new Harness();
        await h.SeedApproveHopAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read(Assert.Single(await h.OpenFindingsAsync()).Evidence);
        Assert.Equal("no runner is live", evidence.Single(e => e.Label == "live runners").Value);
    }

    [Fact]
    public async Task APlainReviewTaskThatIsNoHop_OpensNothing()
    {
        var h = new Harness();
        var story = await h.SeedAsync("story", h.InProgress);
        await h.SeedAsync("task", h.Review, parentId: story.Id);

        h.Time.Advance(TimeSpan.FromHours(3));
        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.ToListAsync());
    }

    private sealed class Harness
    {
        public HatchContext Db { get; }

        public FakeTimeProvider Time { get; } = new(Now);

        public int ProjectId { get; }
        public int Todo { get; }
        public int InProgress { get; }
        public int Review { get; }
        public int Merging { get; }
        public int Done { get; }

        private readonly StubActorDirectory actors = new();
        private readonly IssueClaims claims = TestClaims.With();
        private readonly Dispatch dispatch;
        private readonly Runners runners;
        private readonly HatchOptions goose = new();
        private int nextNumber = 1;

        public Harness()
        {
            Db = new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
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
            runners = new Runners(
                Options.Create(new HatchOptions()), Options.Create(new AuthOptions { Enabled = false }), new StubRevision());
        }

        public void UseBound(int minutes) => goose.GooseHopWaitingMinutes = minutes;

        public string KeyOf(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

        public HopWaitingCheck NewCheck() =>
            new(Db, new ReadyWork(dispatch, Db, runners, claims, Time), Options.Create(goose), Time);

        /// <summary>One sweep, the way a new job scope runs it: a fresh read of the board, and a fresh check.</summary>
        public async Task<GooseObservation> SweepAsync()
        {
            var observation = await NewCheck().RunAsync(CancellationToken.None);
            await Db.SaveChangesAsync();
            return observation;
        }

        public Task<List<EfHatchGooseFinding>> OpenFindingsAsync() =>
            Db.GooseFindings.Where(f => f.Check == "hop-waiting" && f.ClosedAt == null).ToListAsync();

        /// <summary>Reads the row the way the check does, so a seed mistake fails here and not as a missing finding.</summary>
        public async Task AssertHopAsync(EfHatchIssue issue, string kind)
        {
            var scan = await dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
            var row = scan.Rows.Single(r => r.Issue.Id == issue.Id);
            Assert.Null(row.Blocked);
            Assert.True(row.Hop);
            Assert.Equal(kind, row.HopKind);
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

        /// <summary>
        /// A pre-approved story in review with a pull request recorded, a clean
        /// merge check and a passing build: the approve hop. Every change event is
        /// written at the current time, which is when the row's clock starts.
        /// </summary>
        public async Task<EfHatchIssue> SeedApproveHopAsync()
        {
            var story = await SeedAsync("story", Review);
            story.PullRequestUrl = "https://example.com/o/r/pull/1";
            await MakeReadyAsync(story);
            return story;
        }

        /// <summary>A pre-approved story in review with no pull request and its one child done: the close hop.</summary>
        public async Task<(EfHatchIssue Story, EfHatchIssue Child)> SeedCloseHopAsync()
        {
            var story = await SeedAsync("story", Review);
            var child = await SeedAsync("task", Done, parentId: story.Id);
            await RecordMoveAsync(child);
            await MakeReadyAsync(story);
            return (story, child);
        }

        private async Task MakeReadyAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.PreApproved;

            var remote = "https://example.com/o/r";
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
                Verdict = MergeVerdicts.Clean, Branch = "aer-1-thing", BranchSha = new string('b', 40),
                CheckedAt = Time.GetUtcNow(), Runner = "host:/checkout", CheckedBy = "runner",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = remote, Canonical = canonical!, Branch = "aer-1-thing", Sha = new string('b', 40),
                ShaSince = Time.GetUtcNow(), Verdict = BuildVerdicts.Passed, CheckedAt = Time.GetUtcNow(),
                Runner = "host:/checkout", CheckedBy = "runner",
            });

            foreach (var kind in new[]
            {
                EfHatchIssueEvent.StatusChanged, EfHatchIssueEvent.PreApprovalChanged,
                EfHatchIssueEvent.MergeCheckChanged, EfHatchIssueEvent.BuildCheckChanged,
            })
            {
                Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "test", Kind = kind, At = Time.GetUtcNow() });
            }

            await Db.SaveChangesAsync();
        }

        public async Task RecordMoveAsync(EfHatchIssue issue)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
        }

        public async Task MoveAsync(EfHatchIssue issue, int statusId)
        {
            var row = await Db.Issues.SingleAsync(i => i.Id == issue.Id);
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = row.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = Time.GetUtcNow(),
            });
            row.StatusId = statusId;
            await Db.SaveChangesAsync();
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

        public void Claim(EfHatchIssue issue, string runner, string where = "host:/one")
        {
            var row = Db.Issues.Single(i => i.Id == issue.Id);
            var now = Time.GetUtcNow();
            row.ClaimToken = Guid.NewGuid();
            row.ClaimedBy = runner;
            row.ClaimRunner = where;
            row.ClaimedAt = now;
            row.ClaimHeartbeatAt = now;
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = runner, Kind = EfHatchIssueEvent.ClaimTaken, At = now,
                Payload = $"{{\"to\":\"{runner} at {where}\",\"from\":null}}",
            });
            Db.SaveChanges();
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
