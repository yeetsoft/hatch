using System.Text;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What each dispatch read costs the database, in statements, at two sizes of
/// board and two sizes of fleet, in one table. A change that adds a read per
/// runner or per gate fails here, and names the read and the count; a change
/// that removes one edits a number, so the reviewer sees it go down in the same
/// diff.
///
/// <para>The reads are <c>GET /api/work/next</c>, <c>GET /api/work/queue</c>,
/// <c>GET /api/work/queue?takers=true</c> and <c>GET /api/attention</c>. The
/// in-memory provider sends no SQL, so the count is taken on Postgres, through
/// the application's own <see cref="StatementCounter"/> inside a
/// <see cref="ScanTally"/>, and checked against <see cref="ReadCounter"/>, which
/// sees the same commands from the test's side: a difference means a command ran
/// outside the call.</para>
///
/// <para><b>The board.</b> 100 and 1,000 issues over the report seed's columns
/// and projects (see <see cref="ReadCostSeed"/>), with what dispatch reads and a
/// report does not: playbooks for the two columns before review, a dependency
/// on a tenth of the tasks, one ring of two that wait on each other, an open
/// question on one issue in twenty, a future <c>ReadyAt</c> on one in twenty,
/// and a tag on some of the tasks in <c>todo</c> that only the first runner has.
/// The history is the report seed's small one at both sizes: only the number of
/// issues varies.</para>
///
/// <para><b>The fleet.</b> One runner or four, all live and all declaring tags
/// and models. <c>runner-0</c> asks. The other three are marked preferred and
/// lack the tag, so a <c>next</c> from <c>runner-0</c> has to scan each of them
/// to learn that it may keep the tagged rows and must leave the rest.</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every
/// seed, so it must never name a database anybody uses.</para>
/// </summary>
public class DispatchReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private const string Next = "GET /api/work/next";
    private const string Queue = "GET /api/work/queue";
    private const string Takers = "GET /api/work/queue?takers=true";
    private const string Attention = "GET /api/attention";

    private static readonly string[] Reads = [Next, Queue, Takers, Attention];

    private static readonly int[] Boards = [100, 1000];
    private static readonly int[] Fleets = [1, 4];

    /// <summary>The tag only <c>runner-0</c> declares.</summary>
    private const string Gpu = "gpu";

    // ---- The table ----
    // Statements per call: (read, issues on the board, live runners) -> count.
    // Every statement of the call counts, the scans of peers included. A failure
    // prints the measured table in this shape, ready to paste.
    //
    // HA-2797 (peers judged from one load) is why none of the four grows with
    // the fleet any more: the board is loaded once a call - FoldBundleAsync's
    // own cache of the candidates, their briefs, the merge and build verdicts
    // and everything else a fold reads that is a function of scope and within
    // alone - and every peer's own fold draws on that one reading rather than
    // repeating it. A peer still folds its own declaration against what was
    // read, in memory, so the count below does not multiply by how many
    // runners are live, at either board size.
    //
    // It was 32 before HA-2796. ScanCoreAsync read Issues five times over for the
    // tree, the claim lineage, the dependency gate, the family gate and the WIP
    // section, and Statuses twice over - once for itself and once inside each of
    // the two priority trees it built. One PriorityTree now carries every one of
    // those reads, kept in (Rank, Id) order with the nine claim columns and each
    // epic's own WIP limit riding along, and its own Statuses read is the only
    // one taken - so IssueClaims.LineageAsync, FamilyGate.ForAsync and
    // Wip.LoadAsync each walk the one tree instead of reading Issues or Statuses
    // again. Fourteen statements fewer a scan: the four extra Issues reads, the
    // extra Statuses read, ProjectMembers, PersonScopes and PersonScopeProjects
    // (each read once per tree build, now built once), the second Playbooks read
    // Wip's own tree build used to make, and the key list, now read once a
    // request rather than once a helper that asks for it.

    private static readonly Dictionary<(string Read, int Board, int Fleet), int> Pinned = new()
    {
        // next: its own scan, then resolving the one row it returns - the brief,
        // the row's notes and questions, its ancestors, its playbook, and the one
        // issue it answers with, read for its own description. A runner that is not
        // preferred asks each preferred peer whether it could take a row before
        // keeping it, and the row picked here is one no peer can take - every peer
        // is asked, from the one load the asker's own scan already read, so asking
        // more of them costs nothing further. One statement more since HA-3274:
        // the project's active known failures, which the work item carries. One statement more
        // since HA-3321: the trunks each returned issue is fixing, read once for the batch.
        // One statement more since HA-3324: the issues a failing trunk names as its fix,
        // read once for the request, whatever the board or the fleet. Every read below rises by that one.
        // One statement more since HA-3327: the open trunk fixes, read once by the route when a
        // row stands in review or the merge column; the scan reads them in the HA-3324 statement above.
        // One statement more since HA-3338: the issue's read carries its project's failing trunks, read
        // once for the one issue it answers with, and without the fix issue's row.
        // One statement fewer since HA-3429: the election's one walk reads the live
        // sessions once, forge verdict included, where it used to read them a second
        // time for the sessions whose forge fails.
        // One statement more since HA-3403: the runners a person has set aside from a
        // project, read once by the election's walk, whatever the board or the fleet.
        // One statement more since HA-3529: the pitch the one issue it answers with
        // was filed from. The queue, whose cards never carry it, pays nothing.
        // Two statements fewer since HA-3797: the one issue it answers with reads its
        // own family - itself, its ancestors and its direct children - rather than
        // every issue on the board, the same change that makes GET /api/issues/{key}
        // cheaper. The queue, which projects a whole batch rather than one issue,
        // keeps the whole-board tree and pays nothing more.
        // One statement more since HA-3816: the dependencies whose far end the reader's scope does not
        // return, read once for the batch, for the one beyond-scope line. Every read that projects rises by it.
        [(Next, 100, 1)] = 73,
        [(Next, 100, 4)] = 73,
        [(Next, 1000, 1)] = 73,
        [(Next, 1000, 4)] = 73,

        // queue: its own scan, then the projection of every row it returns -
        // issues, comments, claims, the merge-train notes, and (descriptions=true,
        // the default) every row's description, read together once. No runner is
        // named, so no peer is asked and the fleet does not show. One statement
        // more than before HA-2797: the load now carries every runner's own
        // config too, the same one RunnerConfigs read Runner.JoinAsync always
        // made, so a name any fold asks about - the queue's own deadlock
        // marking included - answers from memory rather than a query. One statement more
        // since HA-3321: the trunks each row is fixing, read once for the batch.
        // Two statements more since HA-3456: the load now reads the live fleet once, ahead of the
        // WIP load that judges parked work against it, so the runner and session tables are read in
        // every load (measured: LegacyRunners x1, RunnerSessions x1; the key list and the configs
        // were already read). Constant, whatever the board or the fleet - and a peer read takes the
        // join from the load, so the other reads, which already made it, pay nothing more.
        [(Queue, 100, 1)] = 44,
        [(Queue, 100, 4)] = 44,
        [(Queue, 1000, 1)] = 44,
        [(Queue, 1000, 4)] = 44,

        // queue?takers=true: the queue (44), and every live runner's own fold
        // from the one load - no further statement, whatever the fleet. Unchanged by HA-3456: it
        // made the runner join itself before, and now takes it from the load.
        [(Takers, 100, 1)] = 44,
        [(Takers, 100, 4)] = 44,
        [(Takers, 1000, 1)] = 44,
        [(Takers, 1000, 4)] = 44,

        // attention: one load for the whole request, and every fold that draws
        // on it - deadlocks, the project line, runner capacity, who is waiting
        // on a runner - plus what the route reads besides. One statement more since HA-2950: the
        // Projects read that finds a train an unelected runner is driving. It
        // is one read whatever the board or the fleet; a project it lists adds
        // the elected-driver and ticket-key reads, which this board has none of.
        // Eleven statements fewer on the large board since HA-3265: a question on a
        // deferred ticket is no longer waiting, so the ambition walk skipped its issue.
        // One statement more since HA-3300: the read of which closed tickets hold a
        // look-back, so one a person closed can drop out. It is one read whatever the
        // board; the read of who closed them follows only where it finds any, which
        // this board has none of.
        // Sixteen statements more since HA-3411: the trains answer the train button's pip reads
        // (StandingTrains), built over this request's own load so it is still the one load. It is
        // the same sixteen whatever the board or the fleet; a shared answer costs a request none,
        // and this harness has none.
        // Three statements more since the trains answer learned who set a runner aside and who
        // chose a driver (HA-3403, HA-3404): attention builds that answer, so it pays them too,
        // flat in board size and fleet.
        // One statement more since HA-3761: the open issues that are human work, read once for
        // the whole request, whatever the board or the fleet; the walk that names each one is
        // made over this request's own load, so it asks nothing further.
        // Thirteen statements fewer on the small board and 117 on the large since HA-3812: a
        // waiting question finds its ambition by walking the request's own tree, not by one
        // statement a level (12 and 116 of them), and the human-work read and the stalled read
        // are one read of the few ids they are made of (one statement). The two boards now cost
        // the same: see FlatInBoardSize.
        [(Attention, 100, 1)] = 60,
        [(Attention, 100, 4)] = 60,
        [(Attention, 1000, 1)] = 60,
        [(Attention, 1000, 4)] = 60,
    };

    // ---- The shape ----
    // Four lists, each asserted whole. A later story that changes the shape of a
    // read moves its name from one list to another: one line, not sixteen numbers.

    /// <summary>Reads whose count is the same on a board of 100 and a board of 1,000, at each fleet.</summary>
    private static readonly string[] FlatInBoardSize = [Next, Queue, Takers, Attention];

    /// <summary>
    /// Reads whose count is greater on the larger board, at each fleet. Empty since HA-3812:
    /// <c>/api/attention</c> was the only one, because <c>Questions.ProjectAsync</c> found the
    /// ambition each waiting question hangs under by walking up the parents of its issue, one
    /// statement a level (12 on a board of 100, 116 on a board of 1,000). It now walks the
    /// request's own tree, so the two boards cost the same.
    /// </summary>
    private static readonly string[] GrowsWithBoardSize = [];

    /// <summary>Reads whose count is greater at four runners than at one, on each board. HA-2797 left this empty: see <see cref="FlatInFleet"/>.</summary>
    private static readonly string[] GrowsWithFleet = [];

    /// <summary>
    /// Reads whose count is the same at one runner and at four, on each board. <c>queue</c> names no
    /// runner, so it asks no peer. HA-2797 (peers judged from one load, under HA-2765) puts the other
    /// three here too: every peer's fold is made in memory from the one load <c>FoldBundleAsync</c>
    /// read for the call, not by a scan of its own, so asking more live runners costs nothing further.
    /// </summary>
    private static readonly string[] FlatInFleet = [Next, Queue, Takers, Attention];

    /// <summary>One call: what it cost, and what it showed it did.</summary>
    private sealed record Call(
        string Read, int Board, int Fleet, int Statements, int Scans, string Picked,
        IReadOnlyList<ReadCounter.Statement> Sent, IReadOnlyList<string> Problems);

    [SkippableFact]
    public async Task EveryDispatchRead_CostsWhatTheTableSays_AtTwoBoardsAndTwoFleets()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var calls = new List<Call>();
        foreach (var board in Boards)
        {
            var (connectionString, _) = await ReadCostSeed.SeedAsync(
                ReadCostSeed.Small, Now, board, async (db, columns, issues) => await SeedDispatchAsync(db, columns, issues));

            foreach (var fleet in Fleets)
            {
                var keys = await SetFleetAsync(connectionString, fleet);
                foreach (var read in Reads) calls.Add(await CallAsync(connectionString, keys, read, board, fleet));
            }
        }

        var failures = new List<string>();

        // 1. The reads did real work, or the counts below are of a read that
        //    stopped early.
        foreach (var call in calls.Where(c => c.Problems.Count > 0))
            failures.Add($"{Name(call)}: {string.Join("; ", call.Problems)}{Environment.NewLine}{Detail(call)}");

        // 2. The numbers.
        foreach (var call in calls)
        {
            var expected = Pinned[(call.Read, call.Board, call.Fleet)];
            if (call.Statements != expected)
                failures.Add($"{Name(call)}: expected {expected} statements, got {call.Statements}.{Environment.NewLine}{Detail(call)}");
        }

        // 3. The shape, in words.
        int Count(string read, int board, int fleet) =>
            calls.Single(c => c.Read == read && c.Board == board && c.Fleet == fleet).Statements;

        foreach (var read in Reads)
        {
            var listed = new[]
            {
                (FlatInBoardSize, "FlatInBoardSize"), (GrowsWithBoardSize, "GrowsWithBoardSize"),
            }.Where(l => l.Item1.Contains(read)).Select(l => l.Item2).ToList();
            if (listed.Count != 1)
                failures.Add($"{read} is in {(listed.Count == 0 ? "neither" : "both")} of the board-size lists");

            var fleetListed = new[] { (GrowsWithFleet, "GrowsWithFleet"), (FlatInFleet, "FlatInFleet") }
                .Where(l => l.Item1.Contains(read)).Select(l => l.Item2).ToList();
            if (fleetListed.Count != 1)
                failures.Add($"{read} is in {(fleetListed.Count == 0 ? "neither" : "both")} of the fleet lists");
        }

        foreach (var fleet in Fleets)
        {
            foreach (var read in FlatInBoardSize)
                if (Count(read, Boards[0], fleet) != Count(read, Boards[1], fleet))
                    failures.Add($"{read} is listed as flat in board size, but at {fleet} runner(s) it costs " +
                                 $"{Count(read, Boards[0], fleet)} on {Boards[0]} issues and {Count(read, Boards[1], fleet)} on {Boards[1]}.");

            foreach (var read in GrowsWithBoardSize)
                if (Count(read, Boards[1], fleet) <= Count(read, Boards[0], fleet))
                    failures.Add($"{read} is listed as growing with board size, but at {fleet} runner(s) it costs " +
                                 $"{Count(read, Boards[0], fleet)} on {Boards[0]} issues and {Count(read, Boards[1], fleet)} on {Boards[1]} - move it to FlatInBoardSize.");
        }

        foreach (var board in Boards)
        {
            foreach (var read in GrowsWithFleet)
                if (Count(read, board, Fleets[1]) <= Count(read, board, Fleets[0]))
                    failures.Add($"{read} is listed as growing with the fleet, but on {board} issues it costs " +
                                 $"{Count(read, board, Fleets[0])} at {Fleets[0]} runner and {Count(read, board, Fleets[1])} at {Fleets[1]} - move it to FlatInFleet.");

            foreach (var read in FlatInFleet)
                if (Count(read, board, Fleets[0]) != Count(read, board, Fleets[1]))
                    failures.Add($"{read} is listed as flat in the fleet, but on {board} issues it costs " +
                                 $"{Count(read, board, Fleets[0])} at {Fleets[0]} runner and {Count(read, board, Fleets[1])} at {Fleets[1]}.");
        }

        if (failures.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, failures) + Environment.NewLine + Environment.NewLine + Table(calls));
    }

    // ---- One scan, one load ----

    /// <summary>Tables a scan may read more than once: a repo-sourced project's own playbook file and dependency file, once per project it meets - never Issues, which this test caps on its own.</summary>
    private static readonly string[] UnboundedPerProject = ["PlaybookFiles", "DependencyFiles"];

    /// <summary>
    /// HA-2796's own claim, measured directly on <see cref="Dispatch.ScanAsync"/>
    /// rather than through a route: with no ancestor key, one scan reads
    /// <c>Issues</c> at most twice and every other table at most once, named
    /// exceptions aside. Run twice - once answering for nobody, and once naming a
    /// runner with <c>foldLetGo: false</c>, the shape every peer's own scan takes -
    /// since the two read different helpers and both have to hold.
    /// </summary>
    [SkippableFact]
    public async Task OneScan_ReadsIssuesAtMostTwice_AndEveryOtherTableAtMostOnce()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, Boards[0], async (db, columns, issues) => await SeedDispatchAsync(db, columns, issues));
        var keyIds = await SetFleetAsync(connectionString, 1);

        await AssertOneScanAsync(connectionString, keyIds, asking: null, foldLetGo: true);
        await AssertOneScanAsync(connectionString, keyIds, asking: RunnerName(0), foldLetGo: false);
    }

    /// <summary>
    /// HA-2797's own claim: a peer's fold starts no folds of its own, measured
    /// rather than taken on faith. Two folds of the same <see cref="ScanLoad"/>,
    /// under two different declarations - the shape every peer's own scan
    /// takes beside the asker's - and the second sends no statement at all:
    /// the board-wide read the first fold made (the candidates, their briefs,
    /// the merge and build verdicts, and everything else <c>FoldBundleAsync</c>
    /// shares) is reused in memory, and neither declaration here asks for
    /// anything further of its own.
    /// </summary>
    [SkippableFact]
    public async Task TwoFoldsOfTheSameLoad_TheSecondSendsNoStatementAtAll()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, Boards[0], async (db, columns, issues) => await SeedDispatchAsync(db, columns, issues));
        var keyIds = await SetFleetAsync(connectionString, 1);

        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString, StatementCounter.Instance));
        var time = new FakeTimeProvider(Now);
        var h = Harness.On(db, time, keyIds);

        using var scope = ScanTally.Begin("two-folds");
        var load = await h.Dispatch.LoadAsync(ScanCaller.Next, default);

        counter.Reset();
        await h.Dispatch.ScanAsync(
            ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            asking: null, foldLetGo: true, load: load);

        counter.Reset();
        await h.Dispatch.ScanAsync(
            ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            asking: new RunnerAsking(RunnerName(0), Now.AddMinutes(-10)), foldLetGo: false, load: load);

        Assert.True(
            counter.Statements.Count == 0,
            $"the second fold of the same load sent {counter.Statements.Count} statements, not none - " +
            $"read by table: {string.Join(", ", counter.Statements.GroupBy(s => s.Table).Select(g => $"{g.Key} x{g.Count()}"))}");
    }

    /// <summary>
    /// Acceptance criterion 1: <c>queue?takers=true</c> and <c>GET /api/attention</c>
    /// each make exactly one load, whatever the fleet - measured through the
    /// counter HA-2792 built, which <see cref="ScanTally.RecordLoad"/> feeds.
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task TakersAndAttention_EachMakeExactlyOneLoad(int fleet)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, Boards[0], async (db, columns, issues) => await SeedDispatchAsync(db, columns, issues));
        var keyIds = await SetFleetAsync(connectionString, fleet);

        await using var takersDb = new HatchContext(new ReadCounter().Options(connectionString, StatementCounter.Instance));
        var takersTime = new FakeTimeProvider(Now);
        var takersHarness = Harness.On(takersDb, takersTime, keyIds);
        using (var takersScope = ScanTally.Begin("takers-loads"))
        {
            var result = await takersHarness.Work.GetQueue(takers: true);
            Assert.True(result.Value is { Count: > 0 }, "queue?takers=true returned no rows, so the load count is of a call that stopped early");
            Assert.Equal(1, takersScope.Tally.Loads);
        }

        await using var attentionDb = new HatchContext(new ReadCounter().Options(connectionString, StatementCounter.Instance));
        var attentionTime = new FakeTimeProvider(Now);
        var attentionHarness = Harness.On(attentionDb, attentionTime, keyIds);
        using var attentionScope = ScanTally.Begin("attention-loads");
        var attention = await attentionHarness.Attention.GetAttention(default);
        Assert.True(attention.Value is not null, $"attention was refused ({attention.Result?.GetType().Name})");
        Assert.Equal(1, attentionScope.Tally.Loads);
    }

    private static async Task AssertOneScanAsync(string connectionString, Dictionary<string, Guid> keyIds, string? asking, bool foldLetGo)
    {
        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString, StatementCounter.Instance));
        var time = new FakeTimeProvider(Now);
        var h = Harness.On(db, time, keyIds);

        counter.Reset();
        using var scope = ScanTally.Begin("one-scan");
        await h.Dispatch.ScanAsync(
            ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            asking: asking is null ? null : new RunnerAsking(asking, Now.AddMinutes(-10)), foldLetGo: foldLetGo);

        Assert.True(scope.Tally.TreeBuilds == 1, $"one scan built {scope.Tally.TreeBuilds} priority trees, not one");

        var byTable = counter.Statements.GroupBy(s => s.Table).ToDictionary(g => g.Key, g => g.Count());
        string Detail() => string.Join(", ", byTable.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} x{kv.Value}"));

        var issues = byTable.GetValueOrDefault("Issues");
        Assert.True(issues <= 2, $"Issues was read {issues} times in one scan (asking: {asking ?? "nobody"}) - read by table: {Detail()}");

        foreach (var (table, count) in byTable)
        {
            if (table == "Issues" || UnboundedPerProject.Contains(table)) continue;
            Assert.True(count <= 1, $"{table} was read {count} times in one scan (asking: {asking ?? "nobody"}) - read by table: {Detail()}");
        }
    }

    // ---- What grows with history (HA-3889) ----

    /// <summary>The queue asks which projects the runner drives once, not once a row waiting to merge.</summary>
    [SkippableFact]
    public async Task Queue_SendsTheSameStatements_WithOneAndTwentyRowsWaitingToMerge()
    {
        SkipWithoutPostgres();

        var (connectionString, board) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, Boards[0], async (db, columns, issues) => await SeedDispatchAsync(db, columns, issues));
        var keyIds = await SetFleetAsync(connectionString, 1);

        await using var seed = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var merging = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        var (canonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        seed.AddRange(merging, new EfHatchProjectRepository
        {
            ProjectId = board.ProjectA, Remote = "https://example.com/o/r", Canonical = canonical!, CreatedAt = Now,
        });
        await seed.SaveChangesAsync();

        async Task<int> StatementsWithAsync(int rows)
        {
            var have = await seed.Issues.CountAsync(i => i.StatusId == merging.Id);
            seed.Issues.AddRange(Enumerable.Range(have, rows - have).Select(n => Filed(
                board.ProjectA, 10_000 + n, merging.Id, issue => issue.PullRequestUrl = $"https://example.com/o/r/pull/{n + 1}")));
            await seed.SaveChangesAsync();

            var (result, sent) = await MeasuredAsync(connectionString, keyIds, h => h.Work.GetQueue(runner: RunnerName(0)));
            var notes = result.Value!.Where(r => r.TrainNote is not null).Select(r => r.TrainNote).ToList();
            Assert.Equal(rows, notes.Count);
            Assert.All(notes, note => Assert.Contains("does not drive", note));
            return sent.Count;
        }

        var one = await StatementsWithAsync(1);
        Assert.Equal(one, await StatementsWithAsync(20));
    }

    /// <summary>The send-back count reads the newest few status changes of each issue, and counts what the whole trail counts up to one past the limit.</summary>
    [SkippableFact]
    public async Task SendBackStreaks_ReadTheNewestFewStatusChanges_AndCountAsTheWholeTrailDoes()
    {
        SkipWithoutPostgres();

        const int limit = 3;
        var (connectionString, issues) = await SeedSmallBoardAsync(async (db, b) =>
        {
            var trails = Enumerable.Range(1, 6).Select(n => Filed(b.ProjectA.Id, n, b.Doing.Id)).ToList();
            db.Issues.AddRange(trails);
            await db.SaveChangesAsync();

            var minute = 0;
            void Log(EfHatchIssue issue, string kind, object payload) => db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "Hatch", Kind = kind, Payload = System.Text.Json.JsonSerializer.Serialize(payload),
                At = Now.AddDays(-30).AddMinutes(++minute),
            });
            void SendBack(EfHatchIssue i) => Log(i, EfHatchIssueEvent.StatusChanged, new { from = "doing", to = "todo", sendback = true });
            void Return(EfHatchIssue i) => Log(i, EfHatchIssueEvent.StatusChanged, new { from = "todo", to = "doing" });
            void RoundTrips(EfHatchIssue i, int count)
            {
                for (var n = 0; n < count; n++) { SendBack(i); Return(i); }
            }

            // Long, long and caught mid-trip, short, broken by a real advance, never moved, and noisy.
            RoundTrips(trails[0], 20);
            RoundTrips(trails[1], 20);
            SendBack(trails[1]);
            RoundTrips(trails[2], 1);
            RoundTrips(trails[3], 20);
            Log(trails[3], EfHatchIssueEvent.StatusChanged, new { from = "doing", to = "review" });
            Return(trails[3]);
            RoundTrips(trails[3], 2);
            for (var n = 0; n < 20; n++)
            {
                RoundTrips(trails[5], 1);
                Log(trails[5], EfHatchIssueEvent.Commented, new { });
            }

            return trails;
        });

        var ids = issues.Select(i => i.Id).ToList();
        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString));

        var expected = new Dictionary<long, int>();
        foreach (var id in ids)
        {
            var whole = await db.IssueEvents.AsNoTracking().Where(e => e.IssueId == id)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id).ToListAsync();
            if (whole.Count > 0) expected[id] = Math.Min(SendBackStreak.Count(whole.Select(e => (e.Kind, e.Payload)), "doing"), limit + 1);
        }
        Assert.Equal([4, 4, 1, 2, 4], ids.Where(expected.ContainsKey).Select(id => expected[id]));

        counter.Reset();
        var counts = await SendBackStreak.CountsAsync(db, ids, "doing", limit, default);

        Assert.Equal(expected.OrderBy(e => e.Key), counts.OrderBy(c => c.Key));
        Assert.InRange(Assert.Single(counter.Statements).Rows, 1, ids.Count * (2 * limit + 2));

        foreach (var id in ids)
        {
            counter.Reset();
            Assert.Equal(expected.GetValueOrDefault(id), await SendBackStreak.ForIssueAsync(db, id, "doing", limit, default));
            Assert.InRange(Assert.Single(counter.Statements).Rows, 0, 2 * limit + 2);
        }
    }

    /// <summary>Attention's stalled and human-work rows are what a search of every issue finds, read by id.</summary>
    [SkippableFact]
    public async Task Attention_ReadsStalledAndHumanWorkRowsById()
    {
        SkipWithoutPostgres();

        var (connectionString, expected) = await SeedSmallBoardAsync(async (db, b) =>
        {
            var number = 0;
            EfHatchIssue File(int statusId, Action<EfHatchIssue>? with = null)
            {
                var issue = Filed(b.ProjectA.Id, ++number, statusId, with);
                // Board order is not the order they were filed in.
                issue.Rank = 1024L * (100 - number);
                db.Issues.Add(issue);
                return issue;
            }
            void Stall(EfHatchIssue i) { i.StalledAt = Now.AddMinutes(-1); i.StalledWhy = "stuck"; }

            var live = File(b.Doing.Id, Stall);
            var held = File(b.Todo.Id, i => i.Held = true);
            var both = File(b.Todo.Id, i => { Stall(i); i.Held = true; });
            var humanStalled = File(b.Doing.Id, i => { Stall(i); i.HumanWork = true; });
            var human = File(b.Todo.Id, i => i.HumanWork = true);
            File(b.Done.Id, Stall);
            File(b.Done.Id, i => i.Held = true);
            File(b.Later.Id, Stall);
            File(b.Later.Id, i => i.Held = true);
            File(b.Done.Id, i => i.HumanWork = true);
            File(b.Todo.Id);
            await db.SaveChangesAsync();
            var child = File(b.Todo.Id, i => i.ParentId = human.Id);
            await db.SaveChangesAsync();

            string[] Keys(params EfHatchIssue[] rows) => rows
                .OrderBy(i => i.StatusId == b.Todo.Id ? 0 : 1).ThenBy(i => i.Rank)
                .Select(i => IssueKey.Format(b.ProjectA.Key, i.Number)).ToArray();

            return (Stalled: Keys(live, held, both, humanStalled), Human: Keys(humanStalled, human, child));
        });

        var (result, sent) = await MeasuredAsync(connectionString, [], h => h.Attention.GetAttention(default));

        Assert.Equal(expected.Stalled, result.Value!.Stalled!.Select(s => s.Key));
        Assert.Equal(expected.Human, result.Value.HumanWork!.Select(s => s.Key));
        Assert.DoesNotContain(sent, s => s.Sql.Contains("\"StalledAt\" IS NOT NULL"));
    }

    /// <summary>A stalled train reads back one pass-over and one comment for each head, however long it has been stalling.</summary>
    [SkippableFact]
    public async Task Attention_ReadsBackOnePassOverAndOneCommentForEachStalledTrain()
    {
        SkipWithoutPostgres();

        var (connectionString, expected) = await SeedSmallBoardAsync(async (db, b) =>
        {
            var offRoster = new EfHatchProject { Key = "CCC", Name = "Gamma", CreatedAt = Now };
            db.Projects.Add(offRoster);
            await db.SaveChangesAsync();

            var rows = new List<TrainStalledDto>();
            foreach (var project in new[] { b.ProjectA, b.ProjectB, offRoster })
            {
                project.TrainStalledDrivers = RunnerTagColumn.Write(["here:/one", "here:/two"]);
                var old = Filed(project.Id, 1, b.Todo.Id);
                var head = Filed(project.Id, 2, b.Todo.Id);
                db.Issues.AddRange(old, head);
                await db.SaveChangesAsync();

                void PassOver(EfHatchIssue on, string runner, DateTimeOffset at) => db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = on.Id, Actor = "Hatch", Kind = EfHatchIssueEvent.DriverStalled,
                    Payload = System.Text.Json.JsonSerializer.Serialize(new { passedOver = runner, elected = "here:/next" }), At = at,
                });

                if (project != offRoster)
                {
                    for (var n = 0; n < 30; n++) PassOver(old, "here:/one", Now.AddDays(-20).AddMinutes(n));
                    // Two at one instant: the later one written is the newest.
                    PassOver(old, "here:/one", Now.AddHours(-1));
                    PassOver(head, "here:/two", Now.AddHours(-1));
                }
                for (var n = 0; n < 30; n++) PassOver(old, "here:/gone", Now.AddMinutes(n));

                for (var n = 0; n < 40; n++)
                    db.Comments.Add(new EfHatchComment { IssueId = head.Id, Author = "ann", Body = $"reason {n}", CreatedAt = Now.AddDays(-9).AddMinutes(n) });
                foreach (var body in new[] { "first of two", "second of two" })
                {
                    db.Comments.Add(new EfHatchComment { IssueId = head.Id, Author = "ann", Body = body, CreatedAt = Now });
                    await db.SaveChangesAsync();
                }

                if (project != offRoster)
                    rows.Add(new TrainStalledDto(project.Key, project.Name, "here:/two", "here:/next",
                        IssueKey.Format(project.Key, head.Number), Now.AddHours(-1), "second of two"));
            }

            return rows;
        });

        var (result, sent) = await MeasuredAsync(connectionString, [], h => h.Attention.GetAttention(default));

        Assert.Equal(expected, result.Value!.TrainStalled);
        foreach (var table in new[] { "IssueEvents", "Comments" })
            Assert.Equal(2, sent.Where(s => s.Sql.Contains($"\"{table}\"")).Max(s => s.Rows));
    }

    private static void SkipWithoutPostgres() => Skip.IfNot(
        HatchDatabase.Available,
        "HATCH_TEST_DATABASE_URL is unset - these read a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.");

    private sealed record SmallBoard(
        EfHatchProject ProjectA, EfHatchProject ProjectB,
        EfHatchStatus Todo, EfHatchStatus Doing, EfHatchStatus Done, EfHatchStatus Later);

    /// <summary>An empty scratch database with two projects and a short board, and whatever <paramref name="extend"/> files on it.</summary>
    private static async Task<(string ConnectionString, T Seeded)> SeedSmallBoardAsync<T>(Func<HatchContext, SmallBoard, Task<T>> extend)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var board = new SmallBoard(
            new EfHatchProject { Key = "AAA", Name = "Alpha", CreatedAt = Now },
            new EfHatchProject { Key = "BBB", Name = "Beta", CreatedAt = Now },
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true, IsImplementation = true },
            new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true },
            new EfHatchStatus { Name = "later", SortOrder = 50, IsDeferred = true });
        db.AddRange(board.ProjectA, board.ProjectB, board.Todo, board.Doing, board.Done, board.Later);
        await db.SaveChangesAsync();

        var seeded = await extend(db, board);
        await db.SaveChangesAsync();
        return (connectionString, seeded);
    }

    private static EfHatchIssue Filed(int projectId, int number, int statusId, Action<EfHatchIssue>? with = null)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId, Number = number, Type = "task", Title = $"issue {number}", StatusId = statusId,
            Rank = 1_000_000L + number, CreatedBy = ReadCostSeed.Actor, CreatedAt = Now.AddDays(-30), UpdatedAt = Now,
        };
        with?.Invoke(issue);
        return issue;
    }

    /// <summary>One call on a fresh context, and the statements it sent.</summary>
    private static async Task<(T Result, IReadOnlyList<ReadCounter.Statement> Sent)> MeasuredAsync<T>(
        string connectionString, Dictionary<string, Guid> keyIds, Func<Harness, Task<T>> call)
    {
        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString, StatementCounter.Instance));
        var h = Harness.On(db, new FakeTimeProvider(Now), keyIds);

        counter.Reset();
        using var scope = ScanTally.Begin("measured");
        var result = await call(h);
        return (result, counter.Statements);
    }

    // ---- One call ----

    private static string Name(Call c) => $"{c.Read} on {c.Board} issues with {c.Fleet} live runner(s)";

    /// <summary>The statements of a call, grouped by the first table each reads, and the line to paste.</summary>
    private static string Detail(Call c) =>
        $"    scans: {c.Scans}; first clear row: {(c.Picked.Length == 0 ? "none" : c.Picked)}" + Environment.NewLine
        + "    read by table: " + string.Join(", ", c.Sent.GroupBy(s => s.Table).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} x{g.Count()}"))
        + Environment.NewLine + $"    paste: [({Constant(c.Read)}, {c.Board}, {c.Fleet})] = {c.Statements},";

    private static string Constant(string read) => read switch
    {
        Next => nameof(Next), Queue => nameof(Queue), Takers => nameof(Takers), _ => nameof(Attention),
    };

    private static string Table(IEnumerable<Call> calls)
    {
        var text = new StringBuilder("Measured, paste-ready:").AppendLine();
        foreach (var read in Reads)
            foreach (var call in calls.Where(c => c.Read == read))
                text.AppendLine($"        [({Constant(read)}, {call.Board}, {call.Fleet})] = {call.Statements},");
        return text.ToString();
    }

    private static async Task<Call> CallAsync(string connectionString, Dictionary<string, Guid> keyIds, string read, int board, int fleet)
    {
        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString, StatementCounter.Instance));
        var time = new FakeTimeProvider(Now);
        var h = Harness.On(db, time, keyIds);

        counter.Reset();
        var problems = new List<string>();
        var picked = "";

        using var scope = ScanTally.Begin(read);
        switch (read)
        {
            case Next:
            {
                var result = await h.Work.GetNextWork(runner: "runner-0", tag: ["build", Gpu], model: ["sonnet"]);
                picked = result.Value?.Issue.Key ?? "";
                if (result.Value is null) problems.Add($"next returned no work ({result.Result?.GetType().Name}), so the count is of a read that stopped early");
                break;
            }
            case Queue:
            {
                var result = await h.Work.GetQueue();
                picked = result.Value?.FirstOrDefault(r => r.Blocked is null)?.Issue.Key ?? "";
                if (result.Value is null || !result.Value.Any(r => r.Blocked is null))
                    problems.Add("queue has no clear row, so the count is of a scan that stopped early");
                break;
            }
            case Takers:
            {
                var result = await h.Work.GetQueue(takers: true);
                picked = result.Value?.FirstOrDefault(r => r.Blocked is null)?.Issue.Key ?? "";
                if (result.Value is null || !result.Value.Any(r => r.Blocked is null))
                    problems.Add("queue?takers=true has no clear row, so the count is of a scan that stopped early");
                break;
            }
            default:
            {
                var result = await h.Attention.GetAttention(default);
                if (result.Value is null) problems.Add($"attention was refused ({result.Result?.GetType().Name})");
                else if (result.Value.Deadlocked is not { Count: > 0 }) problems.Add("attention found no deadlock, so the ring the seed made was not read");
                break;
            }
        }

        var statements = (int)scope.Tally.Statements;
        var sent = counter.Statements;
        if (sent.Count != statements)
            problems.Add($"the application's counter saw {statements} statements and the test's saw {sent.Count}: a command ran outside the call");

        // Peers are scanned: next scans each live peer once (the row it picks is
        // one no peer can take), and the takers read scans the board twice and
        // each live runner once.
        if (read == Next && scope.Tally.Scans != fleet)
            problems.Add($"next ran {scope.Tally.Scans} scans, not {fleet} (its own, and one per live peer)");

        if (read == Takers && scope.Tally.Scans != 2 + fleet)
            problems.Add($"queue?takers=true ran {scope.Tally.Scans} scans, not {2 + fleet} (one for the board, one for the undeclared board, one per live runner)");

        return new Call(read, board, fleet, statements, scope.Tally.Scans, picked, sent, problems);
    }

    // ---- The board ----

    /// <summary>What dispatch reads that a report does not. Everything is a function of an issue's place in the list, so both boards are built the same way.</summary>
    private static async Task SeedDispatchAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues)
    {
        // Without playbooks every row is blocked at once and a scan stops early.
        db.Playbooks.AddRange(Playbook(board.Todo, board.Doing), Playbook(board.Doing, board.Review));

        var tasks = issues.Select((issue, index) => (issue, index)).Where(t => t.issue.Type == "task").ToList();

        // A tag only runner-0 has, on a third of the tasks in progress: the rows a
        // task can be pulled from. A task in to do waits for its story to start,
        // and is never judged for a peer.
        foreach (var (issue, _) in tasks.Where(t => t.issue.StatusId == board.Doing).Where((_, n) => n % 3 == 0))
            issue.RunnerTags = RunnerTagColumn.Write([Gpu]);

        // A dependency on a tenth of the tasks, onto an earlier issue in another column.
        var made = new HashSet<(long, long)>();
        foreach (var (issue, index) in tasks.Where((_, n) => n % 10 == 5))
        {
            for (var j = index - 1 - index % 7; j >= 0; j--)
            {
                if (issues[j].StatusId == issue.StatusId) continue;
                db.Dependencies.Add(new EfHatchIssueDependency { IssueId = issue.Id, DependsOnId = issues[j].Id, CreatedBy = ReadCostSeed.Actor, CreatedAt = Now });
                made.Add((issue.Id, issues[j].Id));
                break;
            }
        }

        // One ring, so the attention read has a deadlock to find: a story A in to
        // do waits on a story B in progress, B waits on its own open child C, and
        // C waits on A. Made from issues already on the board, in the first
        // project, which the seed leaves in none of these places: A loses its
        // parent, B moves to in progress, and C moves under B.
        // Members that nothing else holds: a question or a date on the issue or
        // above it is judged before a dependency is, and would hide the ring.
        var position = issues.Select((issue, n) => (issue.Id, n)).ToDictionary(t => t.Id, t => t.n);
        var byId = issues.ToDictionary(i => i.Id);
        bool Free(EfHatchIssue issue)
        {
            for (EfHatchIssue? at = issue; at is not null; at = at.ParentId is { } up ? byId[up] : null)
                if (position[at.Id] % 20 is 7 or 13) return false;
            return true;
        }

        var inA = issues.Where(i => i.ProjectId == board.ProjectA).ToList();
        var a = inA.First(i => i.Type == "story" && i.StatusId == board.Todo && position[i.Id] % 20 is not (7 or 13));
        var b = inA.First(i => i.Type == "story" && i.StatusId == board.Inbox && Free(i));
        var c = inA.First(i => i.Type == "task" && i.StatusId == board.Todo && position[i.Id] % 20 is not (7 or 13) && !made.Any(m => m.Item1 == i.Id));
        a.ParentId = null;
        b.StatusId = board.Doing;
        c.ParentId = b.Id;
        foreach (var (waiting, waitedOn) in new[] { (a, b), (c, a) })
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = waitedOn.Id, CreatedBy = ReadCostSeed.Actor, CreatedAt = Now });

        for (var i = 0; i < issues.Count; i++)
        {
            // The report seed notes only the first hundred issues, and a brief
            // reads an issue's notes, so the row a read picks would cost more on
            // the small board for want of anything but size. One note on every
            // issue the seed left without one makes the boards alike.
            if (i >= ReadCostSeed.Small.OldComments)
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issues[i].Id, Author = "ann", Body = "a note", Kind = EfHatchComment.Note, CreatedAt = Now.AddDays(-100).AddHours(i),
                });

            // An open question on one issue in twenty, never answered.
            if (i % 20 == 7)
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issues[i].Id, Author = ReadCostSeed.Actor, Body = "which of the two?", Kind = EfHatchComment.Question,
                    CreatedAt = Now.AddDays(-2),
                });

            // Not ready yet, on one in twenty.
            if (i % 20 == 13) issues[i].ReadyAt = Now.AddDays(3);
        }

        // The report seed asks its sixty questions of the sixty issues after the
        // epics, whatever the size of the board, so on a small board the first
        // task in progress has one and on a large board it has none - and a
        // read that resolves it reads its questions. Every task in progress that
        // has none is given one, answered, so the row a read picks looks the same
        // on both boards.
        var asked = (await db.Comments.Where(c => c.Kind == EfHatchComment.Question).Select(c => c.IssueId).ToListAsync()).ToHashSet();
        var questions = tasks.Select(t => t.issue)
            .Where(t => t.StatusId == board.Doing && !asked.Contains(t.Id))
            .Select(t => new EfHatchComment
            {
                IssueId = t.Id, Author = ReadCostSeed.Actor, Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = Now.AddDays(-5),
            }).ToList();
        db.Comments.AddRange(questions);
        await db.SaveChangesAsync();

        db.Comments.AddRange(questions.Select(q => new EfHatchComment
        {
            IssueId = q.IssueId, Author = "ann", Body = "that way", Kind = EfHatchComment.Answer, AnswersId = q.Id, CreatedAt = Now.AddDays(-5).AddMinutes(30),
        }));
    }

    private static EfHatchPlaybook Playbook(int from, int to) => new()
    {
        FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet", Effort = "high",
        DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = Now, UpdatedAt = Now,
    };

    // ---- The fleet ----

    private static Guid KeyId(int n) => new(n + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    private static string RunnerName(int n) => $"runner-{n}";

    /// <summary>
    /// Replaces the runners with <paramref name="fleet"/> live ones. All declare
    /// models and tags; the first has one more tag than the rest, and the rest
    /// are preferred, so the first has to scan them to know what it may take.
    /// </summary>
    private static async Task<Dictionary<string, Guid>> SetFleetAsync(string connectionString, int fleet)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        db.LegacyRunners.RemoveRange(await db.LegacyRunners.ToListAsync());
        db.RunnerConfigs.RemoveRange(await db.RunnerConfigs.ToListAsync());
        await db.SaveChangesAsync();

        for (var n = 0; n < fleet; n++)
        {
            db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = RunnerName(n), Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now, State = EfHatchRunner.Running,
                Tags = n == 0 ? $"build\n{Gpu}" : "build", Models = "sonnet", Where = $"box-{n}:/work",
            });

            if (n > 0)
                db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = KeyId(n), Preferred = true, UpdatedAt = Now });
        }

        await db.SaveChangesAsync();
        return Enumerable.Range(0, 4).ToDictionary(RunnerName, KeyId);
    }

    // ---- The controllers ----

    /// <summary>The controllers, built over the one measured context.</summary>
    private sealed class Harness
    {
        public required WorkController Work { get; init; }
        public required AttentionController Attention { get; init; }
        public required Dispatch Dispatch { get; init; }

        public static Harness On(HatchContext db, FakeTimeProvider time, Dictionary<string, Guid> keyIds)
        {
            var actors = new StubActorDirectory();
            var auth = new AuthOptions();
            var authOptions = Microsoft.Extensions.Options.Options.Create(auth);
            var hatchOptions = Microsoft.Extensions.Options.Options.Create(new HatchOptions());
            var runners = new Runners(hatchOptions, authOptions, new StubHatchRevision());

            // The keys are an in-memory database the counter does not see, and
            // the one thing in it is who the runners are, so the peers come
            // through the same join production uses.
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            foreach (var (name, id) in keyIds)
                coreDb.ApiKeys.Add(new EfApiKey { Id = id, Name = name, Prefix = "hatch_ak_", Hash = [], CreatedAt = Now });
            coreDb.SaveChanges();

            var keys = new AuthService(coreDb, authOptions, time, NullLogger<AuthService>.Instance);
            var sessions = new RunnerSessions(runners);
            var caller = new StubCallerIdentity();
            var claims = TestClaims.With();
            var dispatch = new Dispatch(db, actors, claims, time, keys, sessions);

            var status = new BackupStatus(time);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hatch"] = "Host=db-test;Port=5433;Username=hatchuser;Password=s3cret;Database=hatchdb",
            }).Build();
            var backup = new BackupService(
                Microsoft.Extensions.Options.Options.Create(new HatchOptions { BackupPath = "" }), configuration,
                new NoBackupProcess(), status, time, NullLogger<BackupService>.Instance);

            return new Harness
            {
                Work = new WorkController(
                    db, actors, claims, time, hatchOptions, new RankService(db), caller, runners, keys, sessions,
                    new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(hatchOptions), db)),
                Attention = new AttentionController(
                    db, actors, runners, time, dispatch, backup, keys, new GooseWatch(time), hatchOptions, caller, sessions, authOptions),
                Dispatch = dispatch,
            };
        }
    }

    private sealed class NoBackupProcess : IBackupProcess
    {
        public Task<BackupProcessResult> RunAsync(BackupProcessStart start, Stream stdout, CancellationToken ct) =>
            Task.FromResult(new BackupProcessResult(0, ""));
    }
}
