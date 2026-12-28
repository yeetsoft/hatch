using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What it costs one runner to ask the board about itself, and what the board may and may not write to answer
/// (HA-3888): <c>GET runners/{name}</c> and <c>GET runners/{name}/failures</c> send no write, a session gone quiet
/// still reads as ended, and the election is walked once.
/// </summary>
/// <remarks>Every case needs Postgres: the cost is a count of the statements it was sent.</remarks>
public class RunnerReadTests
{
    private const string Name = "here:/checkouts/one";
    private const string Remote = "git@example.com:o/r.git";
    private const int Horizon = 60;
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly RunnerHeartbeatRequest Beat = new(Kind: "loop", Where: "here:/tree", Remotes: [Remote]);

    [SkippableFact]
    public async Task AReadOfOneRunner_WritesNothing_EvenWhenASessionHasGoneQuiet()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var statements = await h.CountAsync(() => h.Runners.GetRunner(Name, default));

        // 19 statements before HA-3888: the sweep's UPDATE, and the election walked twice.
        Assert.Equal(GetRunnerStatements, statements.Count);
        Assert.DoesNotContain(statements, WritesSomething);
    }

    [SkippableFact]
    public async Task TheFailuresOfOneRunner_ReadWritesNothing_EvenWhenASessionHasGoneQuiet()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var statements = await h.CountAsync(() => h.Runners.GetRunnerFailures(Name, default));

        // 6 statements before HA-3888: the sweep's UPDATE among them.
        Assert.Equal(GetFailuresStatements, statements.Count);
        Assert.DoesNotContain(statements, WritesSomething);
    }

    [SkippableFact]
    public async Task AReadOfOneRunner_WalksTheElectionOnce()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();

        var one = await h.CountAsync(() => h.Runners.GetRunner(Name, default));
        var drivers = await h.CountAsync(() => h.Rule.DriversAsync(h.Db, h.Keys, h.Time.GetUtcNow(), default));

        // The election's own reads, counted by walking it alone, make up the read exactly once.
        Assert.NotEmpty(drivers);
        Assert.Equal(1, Occurrences(one, drivers.First()));
        Assert.Equal(1, Occurrences(drivers, drivers.First()));
    }

    [SkippableFact]
    public async Task ASessionGoneQuiet_ReadsAsEndedWhereItWentQuiet_AndTheStoredRowIsLeftAlone()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var runner = Assert.IsType<RunnerDto>((await h.Runners.GetRunner(Name, default)).Value);

        var session = Assert.Single(runner.Sessions);
        Assert.Equal(Now.AddSeconds(Horizon), session.EndedAt);
        Assert.Equal(Now, session.LastSeenAt);
        Assert.Empty(runner.Failures);

        var stored = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(stored.EndedAt);
    }

    [SkippableFact]
    public async Task ALiveSession_ReadsAsOpen_AndASweptOneKeepsItsStoredEnd()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();

        var live = Assert.Single(Assert.IsType<RunnerDto>((await h.Runners.GetRunner(Name, default)).Value).Sessions);
        Assert.Null(live.EndedAt);

        // The list read sweeps it, stamping the moment of the sweep, and the one-runner read reports that stamp.
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Runners.GetRunners(default);
        var swept = Assert.Single(await h.Db.RunnerSessions.AsNoTracking().ToListAsync());
        Assert.Equal(h.Time.GetUtcNow(), swept.EndedAt);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var after = Assert.Single(Assert.IsType<RunnerDto>((await h.Runners.GetRunner(Name, default)).Value).Sessions);
        Assert.Equal(swept.EndedAt, after.EndedAt);
    }

    [SkippableFact]
    public async Task ABeat_WalksTheElectionOnce_AndTellsItsRestartsFromThatWalk()
    {
        await using var h = await NewAsync();
        await h.BeatAsync();
        var project = await h.Db.Projects.SingleAsync();
        project.TrainRestartSeq = 1;
        project.TrainRestartHeard = "[]";
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromSeconds(10));

        RunnerInstructionDto? told = null;
        var statements = await h.CountAsync(async () => told = (await h.Runners.SessionHeartbeat(Beat, default)).Value);

        Assert.Equal([new TrainRestartToldDto("AER", 1)], told!.Restarts);
        var walk = (await h.CountAsync(() => h.Rule.DriversAsync(h.Db, h.Keys, h.Time.GetUtcNow(), default))).First();
        Assert.Equal(1, Occurrences(statements, walk));
    }

    private static int Occurrences(IReadOnlyList<ReadCounter.Statement> statements, ReadCounter.Statement of) =>
        statements.Count(s => s.Sql == of.Sql);

    private static bool WritesSomething(ReadCounter.Statement s)
    {
        var sql = s.Sql.TrimStart();
        return sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
            || sql.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
            || sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What the statement count of each read is pinned to. A change that moves either one says so here.</summary>
    private const int GetRunnerStatements = 14;
    private const int GetFailuresStatements = 5;

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the cost is a count of statements sent to a real Postgres.");
        var connectionString = await HatchDatabase.PrepareAsync();

        var counter = new ReadCounter();
        var db = new HatchContext(counter.Options(connectionString, StatementCounter.Instance));
        db.Add(new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now });
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, Options.Create(new AuthOptions { Enabled = false }), time, NullLogger<AuthService>.Instance);
        var rule = new Runners(
            Options.Create(new HatchOptions { RunnerGoneAfterSeconds = Horizon }),
            Options.Create(new AuthOptions { Enabled = false }),
            new StubHatchRevision());
        var caller = new StubCallerIdentity
        {
            Person = new EfPerson { Id = Guid.NewGuid(), Name = "Nathan", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now },
        };
        var actors = new StubActorDirectory();
        var messages = global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, time, wall: false, actors: actors);
        var claims = TestClaims.With();
        var sessions = new RunnerSessions(rule);

        var runners = new RunnersController(
            db, rule, claims, caller, actors, time, Options.Create(new AuthOptions { Enabled = false }), new StubSiteSettings(), keys,
            sessions, new Dispatch(db, actors, claims, time), new StubHatchRevision(), new StubRunnerBuilds(),
            new RunnerStateLog(rule), messages, new RunnerTakeovers(db, sessions, time), NullLogger<RunnersController>.Instance);

        var key = (await keys.CreateApiKeyAsync(Name, null, default))!.Key;
        caller.Person = null;
        caller.ApiKey = key;

        var repo = new EfHatchProjectRepository
        {
            ProjectId = (await db.Projects.SingleAsync()).Id, Remote = Remote, Canonical = RemoteIdentity.Canonical(Remote).Canonical!,
            SortOrder = 0, CreatedAt = Now,
        };
        db.ProjectRepositories.Add(repo);
        await db.SaveChangesAsync();

        return new Harness(runners, db, time, keys, rule, counter);
    }

    private sealed class Harness(
        RunnersController runners, HatchContext db, FakeTimeProvider time, AuthService keys, Runners rule, ReadCounter counter) : IAsyncDisposable
    {
        public RunnersController Runners { get; } = runners;
        public HatchContext Db { get; } = db;
        public FakeTimeProvider Time { get; } = time;
        public AuthService Keys { get; } = keys;
        public Runners Rule { get; } = rule;

        public Task BeatAsync() => Runners.SessionHeartbeat(Beat, default);

        /// <summary>The statements one call sent, and nothing else the test did around it.</summary>
        public async Task<IReadOnlyList<ReadCounter.Statement>> CountAsync(Func<Task> call)
        {
            counter.Reset();
            await call();
            counter.Stop();
            return counter.Statements;
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
