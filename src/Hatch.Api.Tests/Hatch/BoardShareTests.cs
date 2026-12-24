using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The board, the attention panel, the board's health and the work queue read one tree and one load between
/// them, and only while nothing either reads has been written (HA-3890).
///
/// <para>The first group needs no database: the version counter is driven with the in-memory provider, and the
/// share with a fake build and a fake clock. The second reads the real routes through the real controllers on
/// Postgres and counts trees, loads and statements with <see cref="ScanTally"/>, so a second read that "builds
/// nothing" is shown to build nothing. It points at <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and
/// recreated, so it must never name a database anybody uses.</para>
/// </summary>
public class BoardShareTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    private const string Board = "board";
    private const string Attention = "attention";
    private const string Health = "health";
    private const string Queue = "queue";
    private const string IdleQueue = "idle-queue";

    private static readonly string[] Routes = [Board, Attention, Health, Queue];

    // ---- The second counter ----

    /// <summary>A row of a type, made without the compiler's "required" check: the in-memory provider reads none of its columns.</summary>
    private static T Make<T>() where T : class
    {
        var row = (T)Activator.CreateInstance(typeof(T), nonPublic: true)!;
        foreach (var property in typeof(T).GetProperties().Where(p => p is { CanWrite: true } && p.PropertyType == typeof(string) && p.GetValue(row) is null))
            property.SetValue(row, "x");
        return row;
    }

    private static readonly Dictionary<string, Func<object>> LoadWrites = new()
    {
        [nameof(EfHatchComment)] = () => new EfHatchComment { IssueId = 1, Author = "bo", Body = "a word", CreatedAt = Now },
        [nameof(EfHatchWorkLogEntry)] = () => Make<EfHatchWorkLogEntry>(),
        [nameof(EfHatchIssueDependency)] = () => new EfHatchIssueDependency { IssueId = 1, DependsOnId = 2, CreatedBy = "bo", CreatedAt = Now },
        [nameof(EfHatchIssueRunnerOmission)] = () => new EfHatchIssueRunnerOmission { IssueId = 1, RunnerName = "r", By = "bo", At = Now },
        [nameof(EfHatchPlaybook)] = () => Make<EfHatchPlaybook>(),
        [nameof(EfHatchWipLimit)] = () => new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 },
        [nameof(EfHatchRunnerConfig)] = () => new EfHatchRunnerConfig { ApiKeyId = Guid.NewGuid(), UpdatedAt = Now },
        [nameof(EfHatchChangelogTask)] = () => Make<EfHatchChangelogTask>(),
        [nameof(EfHatchCapability)] = () => Make<EfHatchCapability>(),
        [nameof(EfHatchCapabilityVerdict)] = () => Make<EfHatchCapabilityVerdict>(),
        [nameof(EfHatchDependencyFile)] = () => Make<EfHatchDependencyFile>(),
    };

    public static TheoryData<string> LoadInputNames => new(LoadWrites.Keys);

    private static HatchContext InMemory(BoardVersion version) => new(
        new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(version.Interceptors).Options);

    [Fact]
    public void TheLoadInputsTest_NamesEveryTypeOnTheSet()
    {
        Assert.Equal(
            BoardVersion.LoadInputs.Select(t => t.Name).Order(StringComparer.Ordinal),
            LoadWrites.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(LoadInputNames))]
    public async Task ASave_OfALoadInput_MovesTheLoadCounter_AndNotTheReviewOne(string name)
    {
        var version = new BoardVersion();
        await using var db = InMemory(version);

        db.Add(LoadWrites[name]());
        await db.SaveChangesAsync();

        Assert.Equal(0, version.Current);
        Assert.Equal(1, version.LoadCurrent);
    }

    [Fact]
    public async Task ASave_OfAReviewInput_MovesBothCounters()
    {
        var version = new BoardVersion();
        await using var db = InMemory(version);

        db.Projects.Add(new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now });
        await db.SaveChangesAsync();

        Assert.Equal(1, version.Current);
        Assert.Equal(1, version.LoadCurrent);
    }

    [Fact]
    public async Task ASave_OfATableNeitherReads_MovesNeither()
    {
        var version = new BoardVersion();
        await using var db = InMemory(version);

        db.Add(Make<EfHatchRunnerSession>());
        db.Add(new EfHatchIssueEvent { IssueId = 1, Actor = "bo", Kind = EfHatchIssueEvent.Created, At = Now });
        await db.SaveChangesAsync();

        Assert.Equal(0, version.Current);
        Assert.Equal(0, version.LoadCurrent);
    }

    [Fact]
    public async Task ARunnerBeat_WhichOnlyStampsTheConfig_MovesNothing_AndAChangedTagDoes()
    {
        var version = new BoardVersion();
        await using var db = InMemory(version);

        var config = new EfHatchRunnerConfig { ApiKeyId = Guid.NewGuid(), UpdatedAt = Now, Tags = "[]" };
        db.RunnerConfigs.Add(config);
        await db.SaveChangesAsync();
        var seen = version.LoadCurrent;

        // The beat sets every field it was sent and then stamps the row; what it was sent is what was there.
        config.Tags = "[]";
        config.UpdatedAt = Now.AddSeconds(5);
        await db.SaveChangesAsync();
        Assert.Equal(seen, version.LoadCurrent);

        config.Tags = "[\"gpu\"]";
        config.UpdatedAt = Now.AddSeconds(10);
        await db.SaveChangesAsync();
        Assert.Equal(seen + 1, version.LoadCurrent);
    }

    [SkippableFact]
    public async Task ASave_OfALoadInput_InsideATransaction_MovesTheLoadCounter_AtTheCommit_AndTheHigherLevelWins()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await HatchDatabase.PrepareAsync();
        var version = new BoardVersion();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(version.Interceptors).Options);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 });
            await db.SaveChangesAsync();
            Assert.Equal(0, version.LoadCurrent);

            db.Projects.Add(new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now });
            await db.SaveChangesAsync();
            Assert.Equal(0, version.LoadCurrent);

            await transaction.CommitAsync();
        }

        // The save of a review input after the load input must not lower what the commit moves.
        Assert.Equal(1, version.Current);
        Assert.Equal(1, version.LoadCurrent);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.Epics, Limit = 2 });
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.Equal(1, version.LoadCurrent);
    }

    // ---- The shares, with a fake build ----

    private sealed class Droppable(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
        : AnswerShare<string>(version, time, options)
    {
        protected override long Version(BoardVersion board) => board.LoadCurrent;

        protected override bool DropsWhenEnded => true;

        public int Held2 => Held;
    }

    private static Droppable Share(FakeTimeProvider time, BoardVersion version, int seconds = 5) =>
        new(version, time, Options.Create(new HatchOptions { ReviewShareSeconds = seconds }));

    [Fact]
    public async Task AnEntry_IsGone_WhenItsLifeEnds_OnAFakeClock()
    {
        var time = new FakeTimeProvider(Now);
        var share = Share(time, new BoardVersion());

        await share.GetAsync("k", _ => Task.FromResult(new AnswerShare<string>.Built("a", null)), default);
        Assert.Equal(1, share.Held2);

        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, share.Held2);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, share.Held2);
    }

    [Fact]
    public async Task AnEntry_EndsAtItsFlip_AndNoLater()
    {
        var time = new FakeTimeProvider(Now);
        var share = Share(time, new BoardVersion());

        await share.GetAsync("k", _ => Task.FromResult(new AnswerShare<string>.Built("a", Now.AddSeconds(2))), default);
        time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(0, share.Held2);
    }

    [Fact]
    public async Task AWrite_ReplacesTheEntry_SoACopyKeepsOne()
    {
        var time = new FakeTimeProvider(Now);
        var version = new BoardVersion();
        var share = Share(time, version);

        await share.GetAsync("k", _ => Task.FromResult(new AnswerShare<string>.Built("a", null)), default);
        version.BumpLoad();
        var second = await share.GetAsync("k", _ => Task.FromResult(new AnswerShare<string>.Built("b", null)), default);

        Assert.Equal("b", second);
        Assert.Equal(1, share.Held2);

        // The replaced entry's timer is gone with it: the clock reaching its end removes nothing of the new one.
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, share.Held2);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, share.Held2);
    }

    [Fact]
    public async Task WithTheSettingAtZero_NothingIsKept()
    {
        var time = new FakeTimeProvider(Now);
        var share = Share(time, new BoardVersion(), seconds: 0);
        var builds = 0;

        for (var n = 0; n < 3; n++)
            await share.GetAsync("k", _ =>
            {
                builds++;
                return Task.FromResult(new AnswerShare<string>.Built("a", null));
            }, default);

        Assert.Equal(3, builds);
        Assert.Equal(0, share.Held2);
    }

    [Fact]
    public async Task TheLoadShareAndTheTreeShare_ReadTheLoadCounter_NotTheReviewOne()
    {
        var time = new FakeTimeProvider(Now);
        var version = new BoardVersion();
        var share = Share(time, version);
        var builds = 0;
        Task<AnswerShare<string>.Built> Build(CancellationToken _) => Task.FromResult(new AnswerShare<string>.Built($"{++builds}", null));

        await share.GetAsync("k", Build, default);

        // A write the review answer does not read, which the load does: the entry ends.
        version.BumpLoad();
        await share.GetAsync("k", Build, default);
        Assert.Equal(2, builds);

        // A write both read moves the load counter too.
        version.Bump();
        await share.GetAsync("k", Build, default);
        Assert.Equal(3, builds);
    }

    // ---- The routes, on Postgres ----

    private sealed record Read(string Answer, int Trees, int Loads, int Statements);

    private sealed class Rig
    {
        public required string ConnectionString { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required BoardVersion Version { get; init; }
        public required TreeShare Trees { get; init; }
        public required LoadShare Loads { get; init; }
        public required ReadCostSeed.Board Seeded { get; init; }

        public DbContextOptions<HatchContext> Options(bool interceptors = true) =>
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(ConnectionString)
                .AddInterceptors(interceptors ? [StatementCounter.Instance, .. Version.Interceptors] : [StatementCounter.Instance]).Options;

        public RequestScope OnlyAlpha() => new() { Current = new VisibleProjects(false, new HashSet<int> { Seeded.ProjectA }) };

        public static RequestScope Everything() => new() { Current = VisibleProjects.Everything };

        /// <summary>One read of a route through a fresh context, as a request makes it: what it answered and what it cost.</summary>
        public async Task<Read> ReadAsync(string route, RequestScope? scope = null)
        {
            await using var db = new HatchContext(Options(), scope);
            return await ReadAsync(route, db);
        }

        public async Task<Read> ReadAsync(string route, HatchContext db)
        {
            var h = Controllers(db);
            using var tally = ScanTally.Begin(route);
            var answer = route switch
            {
                Board => Json(await h.Board.GetBoard(default)),
                Attention => Json(await h.Attention.GetAttention(default)),
                Health => Json(await h.Health.GetBoardHealth(null, null, default)),
                Queue => Json(await h.Work.GetQueue(0, null, default)),
                IdleQueue => Json(await h.Work.GetQueue(0, null, default, idle: true)),
                _ => throw new ArgumentOutOfRangeException(nameof(route), route, null),
            };

            return new Read(answer, tally.Tally.TreeBuilds, tally.Tally.Loads, (int)tally.Tally.Statements);
        }

        /// <summary>A write through a context that carries the version's interceptors.</summary>
        public async Task WriteAsync(Func<HatchContext, Task> write)
        {
            await using var db = new HatchContext(Options());
            await write(db);
        }

        /// <summary>A write the interceptors never see, as another copy's would be.</summary>
        public async Task WriteAroundTheInterceptorsAsync(Func<HatchContext, Task> write)
        {
            await using var db = new HatchContext(Options(interceptors: false));
            await write(db);
        }

        public Controllers Controllers(HatchContext db, bool shared = true)
        {
            var actors = new StubActorDirectory();
            var authOptions = Microsoft.Extensions.Options.Options.Create(new AuthOptions());
            var hatchOptions = Microsoft.Extensions.Options.Options.Create(new HatchOptions());
            var runners = new Runners(hatchOptions, authOptions, new StubHatchRevision());

            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var keys = new AuthService(coreDb, authOptions, Time, NullLogger<AuthService>.Instance);
            var sessions = new RunnerSessions(runners);
            var caller = new StubCallerIdentity();
            var claims = TestClaims.With();
            var trees = shared ? Trees : null;
            var loads = shared ? Loads : null;
            var dispatch = new Dispatch(db, actors, claims, Time, keys, sessions, null, null, trees, loads);

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hatch"] = "Host=db-test;Port=5433;Username=hatchuser;Password=s3cret;Database=hatchdb",
            }).Build();
            var backup = new BackupService(
                Microsoft.Extensions.Options.Options.Create(new HatchOptions { BackupPath = "" }), configuration,
                new NoBackupProcess(), new BackupStatus(Time), Time, NullLogger<BackupService>.Instance);

            return new Controllers
            {
                Board = new BoardController(db, actors, claims, Time, TestClaims.DoneHorizon(48), new ColumnNormals(), dispatch, trees),
                Attention = new AttentionController(
                    db, actors, runners, Time, dispatch, backup, keys, new GooseWatch(Time), hatchOptions, caller, sessions, authOptions),
                Health = new BoardHealthController(
                    db, actors, runners, dispatch, Time, new ColumnNormals(), new WaitHistory(), caller, authOptions, keys,
                    new RunnerStateLog(runners), sessions, trees),
                Work = new WorkController(
                    db, actors, claims, Time, hatchOptions, new RankService(db), caller, runners, keys, sessions,
                    new ChangelogMessages(new ChatOutbox(db, Time), new ChatLinks(hatchOptions), db),
                    treeShare: trees, loadShare: loads),
                Dispatch = dispatch,
            };
        }
    }

    private sealed class Controllers
    {
        public required BoardController Board { get; init; }
        public required AttentionController Attention { get; init; }
        public required BoardHealthController Health { get; init; }
        public required WorkController Work { get; init; }
        public required Dispatch Dispatch { get; init; }
    }

    private sealed class NoBackupProcess : IBackupProcess
    {
        public Task<BackupProcessResult> RunAsync(BackupProcessStart start, Stream stdout, CancellationToken ct) =>
            Task.FromResult(new BackupProcessResult(0, ""));
    }

    private static string Json<T>(ActionResult<T> result) =>
        JsonSerializer.Serialize(
            result.Value ?? (result.Result as OkObjectResult)?.Value
            ?? throw new InvalidOperationException($"the route refused: {result.Result}"));

    private static EfHatchPlaybook Playbook(int from, int to) => new()
    {
        FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet", Effort = "high",
        DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = Now, UpdatedAt = Now,
    };

    private static async Task<Rig> RigAsync(int shareSeconds = 5)
    {
        var (connectionString, board) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, 100,
            (db, columns, _) =>
            {
                // Without playbooks every row is blocked at once and a scan stops early.
                db.Playbooks.AddRange(Playbook(columns.Todo, columns.Doing), Playbook(columns.Doing, columns.Review));
                return Task.CompletedTask;
            });

        var time = new FakeTimeProvider(Now);
        var version = new BoardVersion();
        var options = Microsoft.Extensions.Options.Options.Create(new HatchOptions { ReviewShareSeconds = shareSeconds });

        return new Rig
        {
            ConnectionString = connectionString,
            Time = time,
            Version = version,
            Trees = new TreeShare(version, time, options),
            Loads = new LoadShare(version, time, options),
            Seeded = board,
        };
    }

    // ---- Criteria 1 and 2: a second read builds nothing, and callers share a build ----

    [SkippableTheory]
    [InlineData(Board)]
    [InlineData(Attention)]
    [InlineData(Health)]
    [InlineData(Queue)]
    public async Task ASecondRead_InsideTheLife_BuildsNoTree_ReadsNoLoad_AndAnswersTheSame(string route)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        var first = await rig.ReadAsync(route);
        var second = await rig.ReadAsync(route);

        Assert.Equal(1, first.Trees);
        Assert.Equal(route is Attention or Queue ? 1 : 0, first.Loads);
        Assert.Equal(0, second.Trees);
        Assert.Equal(0, second.Loads);
        Assert.True(second.Statements < first.Statements, $"the second read sent {second.Statements} statements, the first {first.Statements}");
        Assert.Equal(first.Answer, second.Answer);
    }

    [SkippableTheory]
    [InlineData(Board)]
    [InlineData(Attention)]
    [InlineData(Health)]
    [InlineData(Queue)]
    public async Task ARead_JustInsideTheLife_BuildsNothing(string route)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        await rig.ReadAsync(route);
        rig.Time.Advance(TimeSpan.FromSeconds(4.9));
        var second = await rig.ReadAsync(route);

        Assert.Equal(0, second.Trees);
        Assert.Equal(0, second.Loads);
    }

    [SkippableTheory]
    [InlineData(Board)]
    [InlineData(Attention)]
    [InlineData(Health)]
    [InlineData(Queue)]
    public async Task ARead_PastTheLife_BuildsAgain(string route)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        await rig.ReadAsync(route);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        var second = await rig.ReadAsync(route);

        Assert.Equal(1, second.Trees);
    }

    public static TheoryData<string, string> EveryPair()
    {
        var pairs = new TheoryData<string, string>();
        foreach (var first in Routes)
            foreach (var second in Routes)
                pairs.Add(first, second);
        return pairs;
    }

    [SkippableTheory]
    [MemberData(nameof(EveryPair))]
    public async Task OneRoutesRead_IsAnotherRoutesTree_AndTheLoadOfTheTwoThatFoldOne(string first, string second)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        var a = await rig.ReadAsync(first);
        var b = await rig.ReadAsync(second);

        Assert.Equal(1, a.Trees);
        Assert.Equal(0, b.Trees);

        // The two that fold share a load. The board and the health strip read none, and so build none.
        static bool Folds(string route) => route is Attention or Queue;
        Assert.Equal(Folds(second) && !Folds(first) ? 1 : 0, b.Loads);
    }

    [SkippableFact]
    public async Task AnIdleQueue_OnAColdCache_BuildsOneTree_AsDoesAPlainOne()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);

        var idle = await (await RigAsync()).ReadAsync(IdleQueue);
        var plain = await (await RigAsync()).ReadAsync(Queue);

        Assert.Equal(1, idle.Trees);
        Assert.Equal(1, plain.Trees);
    }

    [SkippableFact]
    public async Task AnIdleQueue_WithTheShareOff_BuildsOneTree_Too()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(shareSeconds: 0);

        Assert.Equal(1, (await rig.ReadAsync(IdleQueue)).Trees);
        Assert.Equal(1, (await rig.ReadAsync(Queue)).Trees);
    }

    [SkippableFact]
    public async Task CallersWhoAskWhileOneIsBuilding_WaitForIt_AndNoneStartsAnother()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        var reads = await Task.WhenAll(Enumerable.Range(0, 8).Select(n => Task.Run(() =>
            rig.ReadAsync(n % 2 == 0 ? Queue : Attention))));

        Assert.Equal(1, reads.Sum(r => r.Trees));
        Assert.Equal(1, reads.Sum(r => r.Loads));
        Assert.All(reads.Where((_, n) => n % 2 == 0), r => Assert.Equal(reads[0].Answer, r.Answer));
    }

    // ---- Criterion 6: the setting at zero ----

    [SkippableTheory]
    [InlineData(Board)]
    [InlineData(Attention)]
    [InlineData(Health)]
    [InlineData(Queue)]
    public async Task WithTheSettingAtZero_EveryReadBuildsItsOwn(string route)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync(shareSeconds: 0);

        var first = await rig.ReadAsync(route);
        var second = await rig.ReadAsync(route);

        Assert.Equal(1, first.Trees);
        Assert.Equal(1, second.Trees);
        Assert.Equal(first.Loads, second.Loads);
        Assert.Equal(first.Statements, second.Statements);
        Assert.Equal(first.Answer, second.Answer);
    }

    // ---- What a write empties ----

    [SkippableTheory]
    [InlineData("a comment")]
    [InlineData("a dependency")]
    [InlineData("an omission")]
    [InlineData("a playbook")]
    [InlineData("a work-in-progress limit")]
    [InlineData("a runner's config")]
    [InlineData("a project")]
    public async Task AWrite_OfWhatTheLoadReads_IsSeenAtTheNextRead(string write)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Queue);
        await rig.ReadAsync(Board);

        await rig.WriteAsync(async db =>
        {
            var issues = await db.Issues.OrderBy(i => i.Id).Where(i => i.Type == "task").Take(2).ToListAsync();
            switch (write)
            {
                case "a comment":
                    db.Comments.Add(new EfHatchComment { IssueId = issues[0].Id, Author = "bo", Body = "which?", Kind = EfHatchComment.Question, CreatedAt = Now });
                    break;
                case "a dependency":
                    db.Dependencies.Add(new EfHatchIssueDependency { IssueId = issues[0].Id, DependsOnId = issues[1].Id, CreatedBy = "bo", CreatedAt = Now });
                    break;
                case "an omission":
                    db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = issues[0].Id, RunnerName = "runner-0", By = "bo", At = Now });
                    break;
                case "a playbook":
                    (await db.Playbooks.FirstAsync()).Prompt = "do another thing";
                    break;
                case "a work-in-progress limit":
                    db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 });
                    break;
                case "a runner's config":
                    db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = Guid.NewGuid(), Preferred = true, UpdatedAt = Now });
                    break;
                default:
                    (await db.Projects.FirstAsync()).Name = "Renamed";
                    break;
            }

            await db.SaveChangesAsync();
        });

        var queue = await rig.ReadAsync(Queue);
        Assert.Equal(1, queue.Trees);
        Assert.Equal(1, queue.Loads);
        // The board reads the tree the queue just rebuilt.
        Assert.Equal(0, (await rig.ReadAsync(Board)).Trees);
    }

    [SkippableFact]
    public async Task AWrite_OfAnInput_OfTheReviewAnswer_EmptiesTheBoardsTreeToo()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Board);

        await rig.WriteAsync(async db =>
        {
            (await db.Projects.FirstAsync()).Name = "Renamed";
            await db.SaveChangesAsync();
        });

        Assert.Equal(1, (await rig.ReadAsync(Board)).Trees);
    }

    [SkippableFact]
    public async Task ARunnerBeat_WhichOnlyStampsItsConfig_LeavesTheShareAlone()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        var key = Guid.NewGuid();
        await rig.WriteAsync(async db =>
        {
            db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = key, Tags = "[]", UpdatedAt = Now });
            await db.SaveChangesAsync();
        });

        await rig.ReadAsync(Queue);

        await rig.WriteAsync(async db =>
        {
            var config = await db.RunnerConfigs.SingleAsync(c => c.ApiKeyId == key);
            config.Tags = "[]";
            config.UpdatedAt = Now.AddSeconds(5);
            await db.SaveChangesAsync();
        });

        var second = await rig.ReadAsync(Queue);
        Assert.Equal(0, second.Trees);
        Assert.Equal(0, second.Loads);
    }

    [SkippableFact]
    public async Task AWrite_ToATableNeitherReads_LeavesTheShareAlone()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Queue);

        await rig.WriteAsync(async db =>
        {
            var issue = await db.Issues.FirstAsync();
            db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "bo", Kind = EfHatchIssueEvent.Created, At = Now });
            await db.SaveChangesAsync();
        });

        var second = await rig.ReadAsync(Queue);
        Assert.Equal(0, second.Trees);
        Assert.Equal(0, second.Loads);
    }

    // ---- Criterion 5: what is read fresh ----

    [SkippableFact]
    public async Task ACardsOwnMove_ShowsAtTheNextBoardRead_WhicheverCopyAnswers()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Board);

        // A move written around the interceptors, as another copy would write it: this copy's tree is not ended.
        string moved = "";
        await rig.WriteAroundTheInterceptorsAsync(async db =>
        {
            var todo = await db.Issues.OrderBy(i => i.Id).FirstAsync(i => i.ProjectId == rig.Seeded.ProjectA && i.StatusId == rig.Seeded.Todo && i.Type == "task");
            todo.StatusId = rig.Seeded.Doing;
            moved = $"AER-{todo.Number}";
            await db.SaveChangesAsync();
        });

        var read = await rig.ReadAsync(Board);
        Assert.Equal(0, read.Trees);

        using var document = JsonDocument.Parse(read.Answer);
        var card = document.RootElement.GetProperty("Issues").EnumerateArray()
            .Single(c => c.GetProperty("Key").GetString() == moved);
        Assert.Equal(rig.Seeded.Doing, card.GetProperty("StatusId").GetInt32());
    }

    [SkippableFact]
    public async Task ACardsOwnClaim_ShowsAtTheNextBoardRead_WithTheTreeStillShared()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Board);

        string claimed = "";
        await rig.WriteAroundTheInterceptorsAsync(async db =>
        {
            var task = await db.Issues.OrderBy(i => i.Id).FirstAsync(i => i.StatusId == rig.Seeded.Doing && i.Type == "task");
            task.ClaimToken = Guid.NewGuid();
            task.ClaimedBy = "runner-0";
            task.ClaimedAt = Now;
            task.ClaimHeartbeatAt = Now;
            claimed = $"{(await db.Projects.FindAsync(task.ProjectId))!.Key}-{task.Number}";
            await db.SaveChangesAsync();
        });

        var read = await rig.ReadAsync(Board);
        Assert.Equal(0, read.Trees);

        using var document = JsonDocument.Parse(read.Answer);
        var card = document.RootElement.GetProperty("Issues").EnumerateArray()
            .Single(c => c.GetProperty("Key").GetString() == claimed);
        Assert.Contains("runner-0", card.GetProperty("Claim").GetRawText());
    }

    // ---- Criterion 4: what never uses the shared copy ----

    [SkippableFact]
    public async Task WorkNext_AndWorkByKey_CostWhatTheyDid_WithAWarmShare()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        async Task<(Read Cost, string Answer)> NextAsync()
        {
            await using var db = new HatchContext(rig.Options());
            var h = rig.Controllers(db);
            using var tally = ScanTally.Begin("next");
            var result = await h.Work.GetNextWork(runner: "runner-0");
            var answer = result.Value is null ? result.Result?.GetType().Name ?? "" : result.Value.Issue.Key;
            return (new Read(answer, tally.Tally.TreeBuilds, tally.Tally.Loads, (int)tally.Tally.Statements), answer);
        }

        async Task<Read> ByKeyAsync(string key)
        {
            await using var db = new HatchContext(rig.Options());
            var h = rig.Controllers(db);
            using var tally = ScanTally.Begin("work-by-key");
            await h.Work.GetWork(key, runner: "runner-0");
            return new Read("", tally.Tally.TreeBuilds, tally.Tally.Loads, (int)tally.Tally.Statements);
        }

        var cold = await NextAsync();
        var coldByKey = await ByKeyAsync("AER-2");

        // Warm every share the four reads keep.
        foreach (var route in Routes) await rig.ReadAsync(route);

        var warm = await NextAsync();
        var warmByKey = await ByKeyAsync("AER-2");

        Assert.True(cold.Cost.Trees >= 1 && cold.Cost.Loads >= 1, "next builds a tree and reads a load of its own");
        Assert.Equal(cold.Cost.Trees, warm.Cost.Trees);
        Assert.Equal(cold.Cost.Loads, warm.Cost.Loads);
        Assert.Equal(cold.Cost.Statements, warm.Cost.Statements);
        Assert.Equal(cold.Answer, warm.Answer);

        Assert.True(coldByKey.Trees >= 1, "work by key builds a tree of its own");
        Assert.Equal(coldByKey.Trees, warmByKey.Trees);
        Assert.Equal(coldByKey.Statements, warmByKey.Statements);
    }

    [SkippableFact]
    public void OnlyTheFourReads_AskForASharedCopy()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "Hatch.Api", "Modules", "Hatch")))
            root = root.Parent;
        Skip.If(root is null, "the source tree is not beside the test binary");

        var folder = Path.Combine(root!.FullName, "src", "Hatch.Api", "Modules", "Hatch");
        var allowed = new[]
        {
            "BoardController.cs", "BoardHealthController.cs", "AttentionController.cs", "WorkController.cs", "Dispatch.cs",
            "ReviewShare.cs", "HatchModule.cs", "HatchOptions.cs", "TrainsRead.cs", "IssueProjection.cs", "Waiting.cs",
        };

        var users = Directory.EnumerateFiles(folder, "*.cs")
            .Where(f => !allowed.Contains(Path.GetFileName(f)))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("SharedLoadAsync") || text.Contains("TreeShare") || text.Contains("LoadShare");
            })
            .Select(Path.GetFileName)
            .ToList();
        Assert.True(users.Count == 0, $"these read the shared tree or load, which only the board, the health strip, the attention panel, the queue and the waiting list may (five): {string.Join(", ", users)}");

        // Inside the two controllers that take the queue and the claim, the shared load is the queue's alone.
        var work = File.ReadAllText(Path.Combine(folder, "WorkController.cs"));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(work, @"SharedLoadAsync\(").Count);
        var dispatch = File.ReadAllText(Path.Combine(folder, "Dispatch.cs"));
        Assert.Equal(0, System.Text.RegularExpressions.Regex.Matches(dispatch, @"(?<!\w)SharedLoadAsync\(ScanCaller\.(Next|Claim|Take)").Count);
    }

    // ---- Scopes ----

    [SkippableFact]
    public async Task TwoCallersWithDifferentScopes_ShareOneLoad_AndEachGetsTheAnswerItGetsAlone()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);

        var alone = await RigAsync(shareSeconds: 0);
        var aloneAlpha = await alone.ReadAsync(Queue, alone.OnlyAlpha());
        var aloneAll = await alone.ReadAsync(Queue, Rig.Everything());
        var aloneAlphaAttention = await alone.ReadAsync(Attention, alone.OnlyAlpha());
        var aloneAllAttention = await alone.ReadAsync(Attention, Rig.Everything());

        var rig = await RigAsync();
        var alpha = await rig.ReadAsync(Queue, rig.OnlyAlpha());
        var all = await rig.ReadAsync(Queue, Rig.Everything());
        var alphaAttention = await rig.ReadAsync(Attention, rig.OnlyAlpha());
        var allAttention = await rig.ReadAsync(Attention, Rig.Everything());

        Assert.Equal(1, alpha.Loads);
        Assert.Equal(0, all.Loads);
        Assert.Equal(0, alphaAttention.Loads);
        Assert.Equal(0, allAttention.Loads);

        Assert.NotEqual(aloneAlpha.Answer, aloneAll.Answer);
        Assert.Equal(aloneAlpha.Answer, alpha.Answer);
        Assert.Equal(aloneAll.Answer, all.Answer);
        Assert.Equal(aloneAlphaAttention.Answer, alphaAttention.Answer);
        Assert.Equal(aloneAllAttention.Answer, allAttention.Answer);
    }

    [SkippableFact]
    public async Task ManyFolds_AtOnce_OverOneLoad_EachGiveTheAnswerTheyGiveAlone()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);

        var alone = await RigAsync(shareSeconds: 0);
        var expected = new[]
        {
            (await alone.ReadAsync(Queue, alone.OnlyAlpha())).Answer,
            (await alone.ReadAsync(Queue, Rig.Everything())).Answer,
        };

        var rig = await RigAsync();
        var reads = await Task.WhenAll(Enumerable.Range(0, 12).Select(n => Task.Run(() =>
            rig.ReadAsync(Queue, n % 2 == 0 ? rig.OnlyAlpha() : Rig.Everything()))));

        Assert.Equal(1, reads.Sum(r => r.Loads));
        Assert.Equal(1, reads.Sum(r => r.Trees));
        for (var n = 0; n < reads.Length; n++)
            Assert.Equal(expected[n % 2], reads[n].Answer);
    }

    // ---- A tree older than the rows ----

    [SkippableFact]
    public async Task ATreeAndLoad_OlderThanANewIssue_StillAnswerTheBoardAndTheQueue()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();
        await rig.ReadAsync(Queue);
        await rig.ReadAsync(Board);

        // Filed through another copy: this one's counters do not move, so its tree does not hold it.
        string fresh = "";
        await rig.WriteAroundTheInterceptorsAsync(async db =>
        {
            var story = await db.Issues.OrderBy(i => i.Id).FirstAsync(i => i.Type == "story" && i.StatusId == rig.Seeded.Doing);
            var number = await db.Issues.Where(i => i.ProjectId == story.ProjectId).MaxAsync(i => i.Number) + 1;
            var issue = new EfHatchIssue
            {
                ProjectId = story.ProjectId, Number = number, Type = "task", Title = "filed a moment ago", StatusId = rig.Seeded.Doing,
                ParentId = story.Id, Rank = 1L << 40, CreatedBy = "bo", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();
            fresh = $"{(await db.Projects.FindAsync(issue.ProjectId))!.Key}-{issue.Number}";
        });

        var board = await rig.ReadAsync(Board);
        var queue = await rig.ReadAsync(Queue);
        var attention = await rig.ReadAsync(Attention);

        Assert.Equal(0, board.Trees);
        Assert.Equal(0, queue.Loads);
        Assert.Equal(0, attention.Loads);

        // The board draws it from its own fresh rows. The queue leaves it out until the next load holds it.
        using (var document = JsonDocument.Parse(board.Answer))
            Assert.Contains(document.RootElement.GetProperty("Issues").EnumerateArray(), c => c.GetProperty("Key").GetString() == fresh);
        Assert.DoesNotContain("filed a moment ago", queue.Answer);

        rig.Version.Bump();
        Assert.Contains("filed a moment ago", (await rig.ReadAsync(Queue)).Answer);
    }

    // ---- The share keeps one, and drops it ----

    [SkippableFact]
    public async Task TheCopy_KeepsOneTreeAndOneLoad_AndDropsThemWhenTheirLifeEnds()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await RigAsync();

        await rig.ReadAsync(Queue);
        await rig.ReadAsync(Board);
        Assert.Equal(1, rig.Trees.Held);
        Assert.Equal(1, rig.Loads.Held);

        await rig.WriteAsync(async db =>
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 });
            await db.SaveChangesAsync();
        });
        await rig.ReadAsync(Queue);
        Assert.Equal(1, rig.Trees.Held);
        Assert.Equal(1, rig.Loads.Held);

        rig.Time.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(0, rig.Trees.Held);
        Assert.Equal(0, rig.Loads.Held);
    }
}
