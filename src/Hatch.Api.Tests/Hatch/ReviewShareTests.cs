using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Callers of <c>GET /api/work/review</c> with the same scope and the same
/// checkouts share one answer for a few seconds, and only while nothing the
/// answer reads has been written (HA-3229).
///
/// <para>The first group needs no database: the share is driven with a fake
/// build and a fake clock, and the board version with the in-memory provider.
/// The second group reads the real route through the real controllers on
/// Postgres and counts the statements, so a second read that "costs nothing"
/// is shown to cost nothing. It points at <c>HATCH_TEST_DATABASE_URL</c>, which
/// is dropped and recreated, so it must never name a database anybody uses.</para>
/// </summary>
public class ReviewShareTests
{
    private static readonly DateTimeOffset Now = ReviewPollCostTests.Now;

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    // ---- Every table is classified ----

    [Fact]
    public void EveryTable_IsAnInputOrIgnored_AndNeverBoth()
    {
        var hatch = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql("Host=none").Options);
        var core = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=none").Options);

        var types = hatch.Model.GetEntityTypes().Concat(core.Model.GetEntityTypes()).Select(t => t.ClrType).Distinct().ToList();

        var neither = types.Where(t => !BoardVersion.Inputs.Contains(t) && !BoardVersion.LoadInputs.Contains(t) && !BoardVersion.Ignored.Contains(t)).Select(t => t.Name).ToList();
        var both = BoardVersion.Inputs.Intersect(BoardVersion.Ignored)
            .Concat(BoardVersion.LoadInputs.Intersect(BoardVersion.Ignored))
            .Concat(BoardVersion.Inputs.Intersect(BoardVersion.LoadInputs))
            .Select(t => t.Name).ToList();
        var unknown = BoardVersion.Inputs.Concat(BoardVersion.LoadInputs).Concat(BoardVersion.Ignored).Where(t => !types.Contains(t)).Select(t => t.Name).ToList();

        Assert.True(neither.Count == 0,
            $"a table is on none of BoardVersion.Inputs, LoadInputs and Ignored - say whether the review answer or the board's load reads it: {string.Join(", ", neither)}");
        Assert.True(both.Count == 0, $"a table is on more than one of BoardVersion's three sets: {string.Join(", ", both)}");
        Assert.True(unknown.Count == 0, $"BoardVersion names a type no context has: {string.Join(", ", unknown)}");
    }

    // ---- The board version ----

    [Fact]
    public async Task ASave_OfAnInput_MovesTheVersion_AndOfAnIgnoredTable_DoesNot()
    {
        var version = new BoardVersion();
        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(version.Interceptors).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        Assert.Equal(1, version.Current);

        db.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 });
        await db.SaveChangesAsync();
        Assert.Equal(1, version.Current);

        // A save with nothing to write moves nothing.
        await db.SaveChangesAsync();
        Assert.Equal(1, version.Current);

        project.Name = "Beta";
        await db.SaveChangesAsync();
        Assert.Equal(2, version.Current);
    }

    [SkippableFact]
    public async Task ASave_InsideATransaction_MovesTheVersion_AtTheCommit_AndNeverOnARollback()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await HatchDatabase.PrepareAsync();

        var version = new BoardVersion();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(version.Interceptors).Options);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.Projects.Add(new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now });
            await db.SaveChangesAsync();
            Assert.Equal(0, version.Current);

            await transaction.CommitAsync();
        }
        Assert.Equal(1, version.Current);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.Projects.Add(new EfHatchProject { Key = "BEE", Name = "Beta", CreatedAt = Now });
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        Assert.Equal(1, version.Current);

        // And a plain save, which EF wraps in a transaction of its own, moves it once.
        db.ChangeTracker.Clear();
        db.Projects.Add(new EfHatchProject { Key = "CEE", Name = "Gamma", CreatedAt = Now });
        await db.SaveChangesAsync();
        Assert.Equal(2, version.Current);
    }

    // ---- The share, with a fake build ----

    private sealed class Fixture
    {
        public FakeTimeProvider Time { get; } = new(Now);
        public BoardVersion Version { get; } = new();
        public ReviewShare Share { get; }
        public int Builds;

        public Fixture(int seconds = 5) =>
            Share = new ReviewShare(Version, Time, Options.Create(new HatchOptions { ReviewShareSeconds = seconds }));

        public Task<IReadOnlyList<ReviewCheckDto>> ReadAsync(string key = "k", DateTimeOffset? flipAt = null, CancellationToken ct = default) =>
            Share.GetAsync(key, _ =>
            {
                var n = Interlocked.Increment(ref Builds);
                return Task.FromResult(new ReviewShare.Built([Row($"AER-{n}")], flipAt));
            }, ct);
    }

    private static ReviewCheckDto Row(string key) => new(key, [], []);

    [Fact]
    public async Task ASecondRead_InsideTheLife_IsTheFirstOnesAnswer()
    {
        var f = new Fixture();

        var first = await f.ReadAsync();
        f.Time.Advance(TimeSpan.FromSeconds(4));
        var second = await f.ReadAsync();

        Assert.Equal(1, f.Builds);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task ARead_AtTheEndOfTheLife_BuildsAgain()
    {
        var f = new Fixture();

        await f.ReadAsync();
        f.Time.Advance(TimeSpan.FromSeconds(5));
        await f.ReadAsync();

        Assert.Equal(2, f.Builds);
    }

    [Fact]
    public async Task AWrite_ToAnInput_IsSeenByTheNextRead_WithNoChangeToTheClock()
    {
        var f = new Fixture();

        await f.ReadAsync();
        f.Version.Bump();
        await f.ReadAsync();

        Assert.Equal(2, f.Builds);
    }

    [Fact]
    public async Task AnAnswer_EndsAtTheFlip_WhenThatIsSoonerThanTheLife()
    {
        var f = new Fixture(seconds: 3600);
        var flip = Now.AddSeconds(90);

        await f.ReadAsync(flipAt: flip);
        f.Time.Advance(TimeSpan.FromSeconds(89));
        await f.ReadAsync(flipAt: flip);
        Assert.Equal(1, f.Builds);

        f.Time.Advance(TimeSpan.FromSeconds(1));
        await f.ReadAsync(flipAt: flip);
        Assert.Equal(2, f.Builds);
    }

    [Fact]
    public async Task TwoKeys_NeverShare()
    {
        var f = new Fixture();

        var a = await f.ReadAsync("scope-a");
        var b = await f.ReadAsync("scope-b");

        Assert.Equal(2, f.Builds);
        Assert.NotEqual(a[0].Key, b[0].Key);
    }

    [Fact]
    public async Task WithTheSettingAtZero_EveryReadBuilds()
    {
        var f = new Fixture(seconds: 0);

        await f.ReadAsync();
        await f.ReadAsync();
        await f.ReadAsync();

        Assert.Equal(3, f.Builds);
    }

    [Fact]
    public async Task ACallerWhoAsksWhileOneIsBuilding_WaitsForIt()
    {
        var f = new Fixture();
        var gate = new TaskCompletionSource();
        var builds = 0;

        var first = f.Share.GetAsync("k", async _ =>
        {
            Interlocked.Increment(ref builds);
            await gate.Task;
            return new ReviewShare.Built([Row("AER-1")], null);
        }, default);

        var second = f.Share.GetAsync("k", _ =>
        {
            Interlocked.Increment(ref builds);
            return Task.FromResult(new ReviewShare.Built([Row("AER-2")], null));
        }, default);

        Assert.False(second.IsCompleted);
        gate.SetResult();

        Assert.Equal("AER-1", (await first)[0].Key);
        Assert.Equal("AER-1", (await second)[0].Key);
        Assert.Equal(1, builds);
    }

    [Fact]
    public async Task ACancelledBuilder_DoesNotFailTheCallersWaitingOnIt()
    {
        var f = new Fixture();
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource();

        var builder = f.Share.GetAsync("k", async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new ReviewShare.Built([], null);
        }, cancel.Token);
        await started.Task;

        var waiter = f.ReadAsync();
        Assert.False(waiter.IsCompleted);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => builder);

        Assert.Equal("AER-1", (await waiter)[0].Key);
        Assert.Equal(1, f.Builds);
    }

    [Fact]
    public async Task AWaiter_WhoIsItselfCancelled_Throws_AndLeavesTheBuildAlone()
    {
        var f = new Fixture();
        var gate = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();

        var builder = f.Share.GetAsync("k", async _ =>
        {
            await gate.Task;
            return new ReviewShare.Built([Row("AER-1")], null);
        }, default);

        var waiter = f.ReadAsync(ct: cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);

        gate.SetResult();
        Assert.Equal("AER-1", (await builder)[0].Key);
        Assert.Equal(0, f.Builds);
    }

    // ---- The route, on Postgres ----

    private sealed class Rig
    {
        public required string ConnectionString { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required BoardVersion Version { get; init; }
        public required ReviewShare Share { get; init; }
        public required ReadCounter Counter { get; init; }
        public required StubActorDirectory Actors { get; init; }

        public DbContextOptions<HatchContext> Options => Counter.Options(ConnectionString, Version.Interceptors);

        /// <summary>One read through a fresh context, as a request would make it, and what it cost.</summary>
        public async Task<(IReadOnlyList<ReviewCheckDto> Rows, int Statements)> ReadAsync(RequestScope? scope = null, CancellationToken ct = default)
        {
            Counter.Reset();
            await using var db = new HatchContext(Options, scope);
            var result = await Controller(db).GetReview([ReviewPollCostTests.Remote], true, ct);
            var rows = result.Value ?? throw new InvalidOperationException($"the route refused: {result.Result}");
            Counter.Stop();
            return (rows, Counter.Statements.Count);
        }

        /// <summary>A write, through a context that carries the version's interceptors.</summary>
        public async Task WriteAsync(Func<HatchContext, Task> write)
        {
            await using var db = new HatchContext(Options);
            await write(db);
        }

        public WorkController Controller(HatchContext db)
        {
            var authOptions = Microsoft.Extensions.Options.Options.Create(new AuthOptions());
            var runners = new Runners(Microsoft.Extensions.Options.Options.Create(new HatchOptions()), authOptions, new StubHatchRevision());
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var keys = new AuthService(coreDb, authOptions, Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService>.Instance);

            return new WorkController(
                db, Actors, TestClaims.With(), Time, Microsoft.Extensions.Options.Options.Create(new HatchOptions()),
                new RankService(db), new StubCallerIdentity(), runners, keys, new RunnerSessions(runners), reviewShare: Share);
        }

        public async Task<BuildCheckDto> PutBuildAsync(string key, string branch, string sha, string verdict)
        {
            await using var db = new HatchContext(Options);
            var caller = new StubCallerIdentity { Person = new EfPerson { Name = "runner", CreatedAt = Now, UpdatedAt = Now } };
            var result = await new BuildCheckController(db, caller, Time).PutBuildCheck(
                key, new BuildCheckRequest(ReviewPollCostTests.Remote, branch, sha, verdict, null, "runner-1"), default);
            return result.Value ?? throw new InvalidOperationException($"the route refused: {result.Result}");
        }
    }

    private static async Task<Rig> RigAsync(ReviewPollCostTests.Shape shape, int shareSeconds = 5)
    {
        var connectionString = await ReviewPollCostTests.SeedAsync(50, shape);
        var time = new FakeTimeProvider(Now);
        var version = new BoardVersion();
        var actors = new StubActorDirectory();
        actors.Live.Add(new Actor(ActorKind.Person, ReviewPollCostTests.LivePerson, "live"));

        return new Rig
        {
            ConnectionString = connectionString,
            Time = time,
            Version = version,
            Share = new ReviewShare(version, time, Options.Create(new HatchOptions { ReviewShareSeconds = shareSeconds })),
            Counter = new ReadCounter(),
            Actors = actors,
        };
    }

    [SkippableFact]
    public async Task ASecondRead_InsideTheLife_CostsNoStatement_AndIsTheSameAnswer()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Train);

        var (first, firstCost) = await rig.ReadAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(4));
        var (second, secondCost) = await rig.ReadAsync();

        Assert.True(firstCost > 2, "the first read builds the answer");
        Assert.Equal(0, secondCost);
        Assert.Equal(Serialise(first), Serialise(second));
    }

    [SkippableFact]
    public async Task ASecondRead_PastTheLife_BuildsAgain()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Train);

        var (_, firstCost) = await rig.ReadAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        var (_, secondCost) = await rig.ReadAsync();

        Assert.Equal(firstCost, secondCost);
    }

    [SkippableFact]
    public async Task WithTheSettingAtZero_TheRoute_CostsAsItDidBefore()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Train, shareSeconds: 0);

        var (first, firstCost) = await rig.ReadAsync();
        var (second, secondCost) = await rig.ReadAsync();

        Assert.True(firstCost > 2);
        Assert.Equal(firstCost, secondCost);
        Assert.Equal(Serialise(first), Serialise(second));
    }

    [SkippableFact]
    public async Task ARowMovedIntoMerges_IsSeenByTheNextRead_WithNoChangeToTheClock()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Busy);

        var (before, _) = await rig.ReadAsync();
        var loose = before.Single(r => r.BranchTitle == "up for review");
        Assert.Null(loose.MergeWork);

        await rig.WriteAsync(async db =>
        {
            var merges = await db.Statuses.SingleAsync(s => s.MergesPullRequest);
            var row = await db.Issues.SingleAsync(i => i.Title == "up for review");
            row.StatusId = merges.Id;
            await db.SaveChangesAsync();
        });

        var (after, cost) = await rig.ReadAsync();

        Assert.True(cost > 0, "the move was a write to an input, so the next read builds");
        Assert.NotNull(after.Single(r => r.BranchTitle == "up for review").MergeWork);
    }

    [SkippableFact]
    public async Task APassingBuild_OnAMergesRow_IsSeenByTheNextRead_WithNoChangeToTheClock()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Busy);

        // The head's branch holds the trunk, so what it waits on is a build.
        await rig.WriteAsync(async db =>
        {
            var row = await db.Issues.SingleAsync(i => i.Title == "at the head of the train");
            (await db.MergeChecks.SingleAsync(c => c.IssueId == row.Id)).HoldsTrunk = true;
            await db.SaveChangesAsync();
        });

        var (before, _) = await rig.ReadAsync();
        var head = before.Single(r => r.BranchTitle == "at the head of the train");
        Assert.NotNull(head.MergeWork);
        Assert.Equal(WorkKinds.Pending, head.MergeWork!.Kind);

        var sha = head.PullRequestHeadSha!;
        var number = head.Key.Split('-')[1];
        await rig.PutBuildAsync(head.Key, $"ha-{number}-branch", sha, BuildVerdicts.Passed);

        var (after, cost) = await rig.ReadAsync();

        Assert.True(cost > 0);
        Assert.Equal(WorkKinds.Merge, after.Single(r => r.BranchTitle == "at the head of the train").MergeWork!.Kind);
    }

    [SkippableFact]
    public async Task AWrite_ToATableTheAnswerDoesNotRead_LeavesTheShareAlone()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Train);

        await rig.ReadAsync();
        var seen = rig.Version.Current;

        await rig.WriteAsync(async db =>
        {
            var issue = await db.Issues.FirstAsync();
            db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = "bo", Body = "a word", CreatedAt = Now });
            await db.SaveChangesAsync();
        });

        Assert.Equal(seen, rig.Version.Current);
        var (_, cost) = await rig.ReadAsync();
        Assert.Equal(0, cost);
    }

    [SkippableFact]
    public async Task TwoScopes_NeverShareAnAnswer()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(ReviewPollCostTests.Shape.Across);

        int alphaId;
        await using (var db = new HatchContext(rig.Options))
            alphaId = (await db.Projects.SingleAsync(p => p.Key == "AER")).Id;

        var onlyAlpha = new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { alphaId }) };
        var everything = new RequestScope { Current = VisibleProjects.Everything };

        var (seesAlpha, firstCost) = await rig.ReadAsync(onlyAlpha);
        var (seesAll, secondCost) = await rig.ReadAsync(everything);
        var (seesAlphaAgain, thirdCost) = await rig.ReadAsync(onlyAlpha);

        Assert.All(seesAlpha, r => Assert.Equal("AER", r.ProjectKey));
        Assert.Contains(seesAll, r => r.ProjectKey == "BEE");
        Assert.True(seesAll.Count > seesAlpha.Count);
        Assert.True(firstCost > 0 && secondCost > 0, "a different scope builds its own");
        Assert.Equal(0, thirdCost);
        Assert.Same(seesAlpha, seesAlphaAgain);
    }

    [SkippableFact]
    public async Task ARowCrossingTheSettleWindow_IsSeenAtThatInstant()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);

        // An hour of life, so that what ends the answer is the window and nothing else.
        var rig = await RigAsync(ReviewPollCostTests.Shape.Busy, shareSeconds: 3600);

        // The head row's branch holds the trunk, and the one build read on it said none, nine minutes ago.
        await rig.WriteAsync(async db =>
        {
            var row = await db.Issues.SingleAsync(i => i.Title == "at the head of the train");
            var check = await db.MergeChecks.SingleAsync(c => c.IssueId == row.Id);
            check.HoldsTrunk = true;
            db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = row.Id, Remote = check.Remote, Canonical = check.Canonical, Branch = check.Branch, Sha = check.BranchSha!,
                ShaSince = Now.AddMinutes(-9), Verdict = BuildVerdicts.None, CheckedAt = Now.AddMinutes(-9), Runner = "runner-1", CheckedBy = "runner-1",
            });
            await db.SaveChangesAsync();
        });

        var (before, _) = await rig.ReadAsync();
        var head = before.Single(r => r.BranchTitle == "at the head of the train").MergeWork!;
        Assert.Equal(WorkKinds.Pending, head.Kind);

        // One second before the window ends: the same answer, from the share.
        rig.Time.SetUtcNow(Now.AddMinutes(1).AddSeconds(-1));
        var (early, earlyCost) = await rig.ReadAsync();
        Assert.Equal(0, earlyCost);
        Assert.Equal(WorkKinds.Pending, early.Single(r => r.BranchTitle == "at the head of the train").MergeWork!.Kind);

        // At the instant: built again, and the judgement is different.
        rig.Time.SetUtcNow(Now.AddMinutes(1));
        var (late, lateCost) = await rig.ReadAsync();
        Assert.True(lateCost > 0);
        Assert.Equal(WorkKinds.Hold, late.Single(r => r.BranchTitle == "at the head of the train").MergeWork!.Kind);
    }

    private static string Serialise(IReadOnlyList<ReviewCheckDto> rows) =>
        System.Text.Json.JsonSerializer.Serialize(rows, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
}
