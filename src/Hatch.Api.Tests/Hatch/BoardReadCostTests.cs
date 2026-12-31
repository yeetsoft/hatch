using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a read of the board costs the database, at a thousand issues and 300,000 events (HA-3799).
///
/// <para>The board is the screen people wait on, and what it reads should follow the board, not
/// the history. Three reads used to follow the history: the newest move of every card, taken by
/// grouping every status change in the house; the priority tree, which reads every issue; and the
/// full family gate, built whenever one card stood past its column's normal, for the one answer
/// the board takes from it (is this card a leaf). The first and the last now follow the board.
/// The tree is still read whole: every card's level, claim and disclosure is read off it.</para>
///
/// <para>The seed is <see cref="ReadCostSeed"/> at a thousand issues, and then: enough closed
/// stories under open epics that the past-horizon list holds <see cref="PastCards"/>, and
/// <see cref="ClosedTasks"/> closed tasks that are on no board, each with
/// <see cref="OldMoves"/> status changes from before the report window. The normals are the warm
/// ones, as a request almost always meets them: the answer is kept five minutes. A cold read is
/// the same board's statements plus the normals' own.</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every seed, so it must
/// never name a database anybody uses.</para>
/// </summary>
public class BoardReadCostTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The cards the board holds past its done horizon, as the install the ticket was written from did.</summary>
    internal const int PastCards = 87;

    /// <summary>Closed tasks that stand on no board.</summary>
    internal const int ClosedTasks = 1960;

    /// <summary>Status changes each of those closed tasks has, all before the window: 294,000 in all.</summary>
    internal const int OldMoves = 150;

    internal const int SeedIssues = 1000;

    /// <summary>
    /// The board's answer on the seed, as SHA-256 of its JSON. Both histories share it: events on
    /// cards that are not on the board change nothing the board says. A deliberate change to what
    /// the board answers re-records it, from the figure the failure prints.
    /// </summary>
    private const string Digest = "6F792D36B2F42333D8ADA9276A0E1B281B600409468E513AD72A703DB94E8E3B";

    [SkippableFact]
    public async Task TheBoardRead_CostsWhatTheBoardHolds_AndNotWhatTheHistoryHolds()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var runs = new List<Run>();
        foreach (var moves in new[] { 0, OldMoves })
            runs.Add(await MeasureOnAsync(moves));

        foreach (var r in runs)
            output.WriteLine(
                $"{r.OldMoves} old moves: {r.Cost.Statements} statements, {r.Cost.Rows} rows returned, " +
                $"{r.Events} events, median {r.MedianMs:F0} ms, digest {r.Digest}{Environment.NewLine}  read: {r.Cost.Read}");

        var failures = new List<string>();
        var (none, heavy) = (runs[0], runs[1]);

        // 1. The seed made what it says it made, or the counts are of a different board.
        foreach (var r in runs)
        {
            if (r.Aged == 0) failures.Add($"{r.OldMoves} old moves: no card was aged, so the gate was never asked for");
            if (r.Past != PastCards) failures.Add($"{r.OldMoves} old moves: {r.Past} cards past the horizon, not {PastCards}");
        }

        if (heavy.Events < 300_000 - 10_000)
            failures.Add($"the heavy seed holds {heavy.Events} events, not about 300,000");

        // 2. Events on issues off the board change nothing the board reads from IssueEvents, nor
        //    how many statements it sends.
        if (heavy.Cost.Statements != none.Cost.Statements)
            failures.Add($"{heavy.Cost.Statements} statements with {OldMoves} old moves a closed task, {none.Cost.Statements} with none");
        if (heavy.Cost.RowsRead.GetValueOrDefault("IssueEvents") != none.Cost.RowsRead.GetValueOrDefault("IssueEvents"))
            failures.Add(
                $"IssueEvents rows read: {heavy.Cost.RowsRead.GetValueOrDefault("IssueEvents")} with {OldMoves} old moves a closed task, " +
                $"{none.Cost.RowsRead.GetValueOrDefault("IssueEvents")} with none");

        // 3. The entered-column read is told from the others by its text, and takes the cards on the
        //    board and no more.
        foreach (var r in runs)
        {
            var moved = r.Sent.Where(IsEnteredColumnRead).ToList();
            if (moved.Count != 1)
            {
                failures.Add($"{r.OldMoves} old moves: {moved.Count} statements read the status changes for the entered-column time, not one");
                continue;
            }

            if (moved[0].MaxArrayParameter != r.Cards)
                failures.Add($"{r.OldMoves} old moves: the entered-column read was sent {moved[0].MaxArrayParameter} ids, the board holds {r.Cards} cards");
            if (moved[0].Rows > r.Cards)
                failures.Add($"{r.OldMoves} old moves: the entered-column read returned {moved[0].Rows} rows for {r.Cards} cards");
        }

        if (none.Sent.FirstOrDefault(IsEnteredColumnRead)?.Rows != heavy.Sent.FirstOrDefault(IsEnteredColumnRead)?.Rows)
            failures.Add("the entered-column read returned a different number of rows with the old moves than without");

        // 4. The board's answer is what it was. The newest move of every card is also read the long
        //    way, here, so a narrowed read cannot have drifted from the grouped one.
        foreach (var r in runs)
        {
            if (Digest.Length > 0 && r.Digest != Digest)
                failures.Add(
                    $"{r.OldMoves} old moves: the board's answer on the seed is now {r.Digest}, it was {Digest}. A deliberate change " +
                    "to what the board answers re-records the figure here (HA-3800 will).");
            if (r.EnteredDrift.Count > 0)
                failures.Add($"{r.OldMoves} old moves: EnteredColumnAt differs from the newest status change on {r.EnteredDrift.Count} cards, first {r.EnteredDrift[0]}");
        }

        // 5. Nothing the full family gate reads: no changelog tasks, and none of the work log.
        foreach (var r in runs)
        {
            foreach (var st in r.Sent.Where(x => x.Table is "ChangelogTasks" or "WorkLogEntries"))
                failures.Add($"{r.OldMoves} old moves: a statement began on {st.Table}: {Trim(st.Sql)}");

            // The whole issue row is read once, for the reader's priority tree, which the family
            // gate and the meter share. The full gate used to read a second.
            var trees = r.Sent.Count(x => x.Table == "Issues" && x.Sql.Contains("\"RunnerTags\"", StringComparison.Ordinal));
            if (trees != Trees) failures.Add($"{r.OldMoves} old moves: {trees} statements loaded the whole issue row, not {Trees}");
        }

        // 6. The statements and the rows Postgres read, as literals. The entered-column read is an
        //    index-only scan on (IssueId, Kind, At) and fetches no table row, so IssueEvents is absent
        //    from both. A change that reads more, or less, says so here.
        foreach (var r in runs)
        {
            var (statements, read) = Pinned[r.OldMoves];
            if (r.Cost.Statements != statements)
                failures.Add($"{r.OldMoves} old moves: the board sent {r.Cost.Statements} statements, not {statements}");
            if (r.Cost.Read != read)
                failures.Add($"{r.OldMoves} old moves: Postgres read {r.Cost.Read}, not {read}");
        }

        // 7. A limited read (HA-3803) on the same seed. The pinned statements above are for the
        //    unlimited read and do not move; this one only has to be smaller, hold what it should, and
        //    say how many cards each terminal column holds in all.
        await using (var db = Open(heavy.ConnectionString))
        {
            var normals = new ColumnNormals();
            var whole = (await Build(db, normals).GetBoard(default)).Value!;
            var limited = (await Build(db, normals).GetBoard(default, LimitedCards)).Value!;
            var (wholeSize, limitedSize) = (JsonSerializer.Serialize(whole).Length, JsonSerializer.Serialize(limited).Length);
            output.WriteLine(
                $"whole: {wholeSize} bytes, {whole.Issues.Count} cards and {whole.PastHorizon!.Count} past the horizon; " +
                $"terminalCards={LimitedCards}: {limitedSize} bytes, {limited.Issues.Count} cards and {limited.PastHorizon!.Count} past the horizon");

            if (limitedSize >= wholeSize)
                failures.Add($"the limited answer is {limitedSize} bytes, the whole one {wholeSize}");

            var terminal = whole.Statuses.Where(st => st.IsTerminal).Select(st => st.Id).ToHashSet();
            foreach (var id in terminal)
            {
                var held = limited.Issues.Count(i => i.StatusId == id);
                var past = limited.PastHorizon!.Count(i => i.StatusId == id);
                if (held > LimitedCards) failures.Add($"column {id} holds {held} cards in the limited answer, over {LimitedCards}");
                if (past > LimitedCards) failures.Add($"column {id} holds {past} past the horizon in the limited answer, over {LimitedCards}");
                var expected = Math.Min(LimitedCards, whole.Issues.Count(i => i.StatusId == id));
                if (held != expected) failures.Add($"column {id} holds {held} cards in the limited answer, not {expected}");
            }

            foreach (var group in whole.Issues.Where(i => terminal.Contains(i.StatusId)).GroupBy(i => (i.StatusId, i.ProjectKey)))
            {
                var counted = limited.TerminalCounts!.SingleOrDefault(c => c.StatusId == group.Key.StatusId && c.ProjectKey == group.Key.ProjectKey)?.Count;
                if (counted != group.Count())
                    failures.Add($"terminalCounts says {counted} for column {group.Key.StatusId} of {group.Key.ProjectKey}, the whole answer holds {group.Count()}");
            }

            if (limited.TerminalCounts!.Sum(c => c.Count) != whole.Issues.Count(i => terminal.Contains(i.StatusId)))
                failures.Add("terminalCounts names a column or a project the whole answer does not");

            // Every card the limited answer holds is a card the whole one holds, and nothing was added.
            var wholeKeys = whole.Issues.Concat(whole.PastHorizon).Select(i => i.Key).ToHashSet();
            foreach (var card in limited.Issues.Concat(limited.PastHorizon))
                if (!wholeKeys.Contains(card.Key)) failures.Add($"the limited answer holds {card.Key}, the whole one does not");

            // Each story left out of either list is counted under its epic, and no other.
            var leftOut = whole.Issues.Concat(whole.PastHorizon)
                .Where(i => i.Type == "story" && i.ParentKey is not null && terminal.Contains(i.StatusId))
                .Select(i => (i.Key, i.ParentKey!))
                .Where(x => !limited.Issues.Concat(limited.PastHorizon).Any(c => c.Key == x.Key))
                .GroupBy(x => x.Item2)
                .ToDictionary(g => g.Key, g => g.Count());
            foreach (var (epic, count) in leftOut)
                if (limited.TrimmedStories!.GetValueOrDefault(epic) != count)
                    failures.Add($"trimmedStories says {limited.TrimmedStories!.GetValueOrDefault(epic)} for {epic}, {count} stories were left out");
            foreach (var (epic, count) in limited.TrimmedStories!)
                if (!leftOut.ContainsKey(epic)) failures.Add($"trimmedStories says {count} for {epic}, and no story of it was left out");
        }

        // 8. A read that also cuts the queued columns (HA-3814): smaller still, at most the limit in
        //    every limited column, no deferred card, and the whole of each cut column counted.
        await using (var db = Open(heavy.ConnectionString))
        {
            var normals = new ColumnNormals();
            var whole = (await Build(db, normals).GetBoard(default)).Value!;
            var terminalOnly = (await Build(db, normals).GetBoard(default, LimitedCards)).Value!;
            var cut = (await Build(db, normals).GetBoard(default, LimitedCards, LimitedCards)).Value!;
            var (terminalSize, cutSize) = (JsonSerializer.Serialize(terminalOnly).Length, JsonSerializer.Serialize(cut).Length);
            output.WriteLine($"terminalCards={LimitedCards}: {terminalSize} bytes; with columnCards={LimitedCards}: {cutSize} bytes, {cut.Issues.Count} cards");

            if (cutSize >= terminalSize)
                failures.Add($"the cut answer is {cutSize} bytes, the terminal-only one {terminalSize}");

            var limitedIds = whole.Statuses.Where(st => !st.IsTerminal && !st.IsDeferred && !st.IsWip).Select(st => st.Id).ToHashSet();
            var deferred = whole.Statuses.Where(st => st.IsDeferred).Select(st => st.Id).ToHashSet();
            if (limitedIds.Count == 0) failures.Add("the seed has no limited column");
            foreach (var id in limitedIds)
            {
                var held = cut.Issues.Count(i => i.StatusId == id);
                var all = whole.Issues.Count(i => i.StatusId == id);
                if (all <= LimitedCards) failures.Add($"column {id} holds only {all} cards in the seed, so the cut proves nothing");
                if (held != Math.Min(LimitedCards, all)) failures.Add($"column {id} holds {held} cards in the cut answer, not {Math.Min(LimitedCards, all)}");
            }

            if (cut.Issues.Any(i => deferred.Contains(i.StatusId)))
                failures.Add("the cut answer holds a card from a deferred column");

            foreach (var group in whole.Issues.Where(i => limitedIds.Contains(i.StatusId)).GroupBy(i => (i.StatusId, i.ProjectKey)))
            {
                var counted = cut.ColumnCounts!.SingleOrDefault(c => c.StatusId == group.Key.StatusId && c.ProjectKey == group.Key.ProjectKey)?.Count;
                if (counted != group.Count())
                    failures.Add($"columnCounts says {counted} for column {group.Key.StatusId} of {group.Key.ProjectKey}, the whole answer holds {group.Count()}");
            }

            if (cut.ColumnCounts!.Sum(c => c.Count) != whole.Issues.Count(i => limitedIds.Contains(i.StatusId)))
                failures.Add("columnCounts names a column or a project the whole answer does not");

            // The WIP and terminal columns are what the terminal-only read held.
            foreach (var id in whole.Statuses.Where(st => st.IsWip || st.IsTerminal).Select(st => st.Id))
                if (cut.Issues.Count(i => i.StatusId == id) != terminalOnly.Issues.Count(i => i.StatusId == id))
                    failures.Add($"column {id} differs between the terminal-only and the cut answer");
        }

        if (failures.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, failures));
    }

    /// <summary>The limit the second read asks for.</summary>
    private const int LimitedCards = 30;

    /// <summary>
    /// Parked tickets (HA-4120): a board with some paused costs at most two statements more than the pinned
    /// board with none - the priority changes of the tickets whose level it is, and the paused projects' rows -
    /// whichever way `parked` is asked. The seed has no paused ticket, so this one pauses some, and gives half
    /// of them a change to read.
    /// </summary>
    [SkippableFact]
    public async Task TheBoardRead_WithParkedTickets_CostsAtMostTwoStatementsMore()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, SeedIssues, async (db, board, issues) =>
            {
                await ExtendAsync(db, board, issues, 0);

                var paused = issues.Where(i => i.StatusId != board.Done && i.StatusId != board.Later).Take(40).Select(i => i.Id).ToList();
                await db.Issues.Where(i => paused.Contains(i.Id)).ExecuteUpdateAsync(s => s.SetProperty(i => i.Priority, PriorityLevels.Paused));
                db.IssueEvents.AddRange(paused.Take(20).Select(id => new EfHatchIssueEvent
                {
                    IssueId = id, Actor = ReadCostSeed.Actor, Kind = EfHatchIssueEvent.PriorityChanged, At = Now.AddDays(-2),
                    Payload = "{\"from\":\"inherit\",\"to\":\"paused\"}",
                }));
                await db.SaveChangesAsync();
            });

        var normals = new ColumnNormals();
        await using (var warm = Open(connectionString))
            Assert.NotNull((await Build(warm, normals).GetBoard(default)).Value);

        var baseline = Pinned[0].Statements;
        var failures = new List<string>();
        foreach (var parked in new string?[] { null, "counts", "cards" })
        {
            BoardDto? answer = null;
            var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
            {
                answer = (await Build(db, normals).GetBoard(default, parked: parked)).Value
                    ?? throw new InvalidOperationException("the read was refused");
            });

            var held = answer!.Issues.Count(i => i.Parked is not null) + (answer.ParkedCards?.Count ?? 0) + (answer.ParkedCounts?.Sum(c => c.Count) ?? 0);
            output.WriteLine($"parked={parked ?? "(none)"}: {measured.Cost.Statements} statements, {held} parked cards, read: {measured.Cost.Read}");

            if (held == 0) failures.Add($"parked={parked}: the seed paused tickets and the board holds no parked card");
            if (measured.Cost.Statements > baseline + 2)
                failures.Add($"parked={parked}: {measured.Cost.Statements} statements, over {baseline} and two more");
        }

        if (failures.Count > 0) Assert.Fail(string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Human work (HA-4182): a board holding open human cards costs one statement more than the pinned board
    /// with none - the unmet dependency edges, read once however many cards ask. The seed marks no human work,
    /// so this one marks some.
    /// </summary>
    [SkippableFact]
    public async Task TheBoardRead_WithOpenHumanWork_CostsOneStatementMore()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, SeedIssues, async (db, board, issues) =>
            {
                await ExtendAsync(db, board, issues, 0);

                var human = issues.Where(i => i.StatusId != board.Done && i.StatusId != board.Later).Take(40).Select(i => i.Id).ToList();
                await db.Issues.Where(i => human.Contains(i.Id)).ExecuteUpdateAsync(s => s.SetProperty(i => i.HumanWork, true));
            });

        var normals = new ColumnNormals();
        await using (var warm = Open(connectionString))
            Assert.NotNull((await Build(warm, normals).GetBoard(default)).Value);

        BoardDto? answer = null;
        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            answer = (await Build(db, normals).GetBoard(default)).Value
                ?? throw new InvalidOperationException("the read was refused");
        });

        var open = answer!.Issues.Count(i => i.HumanWorkState is not null);
        output.WriteLine($"{measured.Cost.Statements} statements, {open} open human cards, read: {measured.Cost.Read}");

        Assert.True(open > 1, $"the seed marked human work and the board holds {open} cards with a state");
        Assert.Equal(Pinned[0].Statements + 1, measured.Cost.Statements);
    }

    /// <summary>
    /// What the board sends and Postgres reads on the seed, by old moves a closed task. The two
    /// differ in <c>Issues</c> only because the planner joins the tree's rows another way once
    /// <c>IssueEvents</c> is large; neither reads a row of it. Before HA-3799: 28 statements and
    /// <c>Comments=1760;IssueEvents=7893;Issues=18500;Projects=829;Statuses=65</c> with none, the same
    /// but <c>IssueEvents=301893</c> with 150.
    /// </summary>
    private static readonly Dictionary<int, (int Statements, string Read)> Pinned = new()
    {
        [0] = (19, "Comments=1540;Issues=13451;Projects=827;Statuses=47"),
        [OldMoves] = (19, "Comments=1540;Issues=15474;Projects=827;Statuses=47"),
    };

    /// <summary>The statements that load the whole issue row: the reader's priority tree, read once.</summary>
    private const int Trees = 1;

    private static string Trim(string sql) => sql.ReplaceLineEndings(" ")[..Math.Min(sql.Length, 160)];

    /// <summary>The status changes read for when each card entered its column: the only statement that names the kind and no other.</summary>
    internal static bool IsEnteredColumnRead(ReadCounter.Statement s) =>
        s.Table == "IssueEvents"
        && s.Sql.Contains($"'{EfHatchIssueEvent.StatusChanged}'", StringComparison.Ordinal)
        && !s.Sql.Contains($"'{EfHatchIssueEvent.PriorityChanged}'", StringComparison.Ordinal)
        && s.Sql.Contains("MAX(", StringComparison.OrdinalIgnoreCase);

    internal sealed record Run(
        int OldMoves, ReadCounter.Cost Cost, IReadOnlyList<ReadCounter.Statement> Sent, int Cards, int Aged, int Past,
        long Events, double MedianMs, string Digest, IReadOnlyList<string> EnteredDrift, string ConnectionString);

    internal static async Task<Run> MeasureOnAsync(int oldMoves)
    {
        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, SeedIssues, (db, board, issues) => ExtendAsync(db, board, issues, oldMoves));

        var normals = new ColumnNormals();

        // One to warm the normals and the plans, then seven timed. The API is idle, so the wall time
        // is the database's.
        await using (var warm = Open(connectionString))
            Assert.NotNull((await Build(warm, normals).GetBoard(default)).Value);

        var times = new List<double>();
        for (var n = 0; n < 7; n++)
        {
            await using var db = Open(connectionString);
            var controller = Build(db, normals);
            var clock = Stopwatch.StartNew();
            var timed = await controller.GetBoard(default);
            times.Add(clock.Elapsed.TotalMilliseconds);
            Assert.NotNull(timed.Value);
        }

        BoardDto? answer = null;
        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            answer = (await Build(db, normals).GetBoard(default)).Value
                ?? throw new InvalidOperationException("the read was refused - a refusal costs nothing and would be written down as a cheap read");
        });

        var json = JsonSerializer.Serialize(answer);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        await using var after = Open(connectionString);
        var events = await after.IssueEvents.LongCountAsync();

        // The newest status change of every card, taken the long way.
        var newest = new Dictionary<string, DateTimeOffset>();
        await using (var command = after.Database.GetDbConnection().CreateCommand())
        {
            await after.Database.OpenConnectionAsync();
            command.CommandText =
                $"SELECT p.\"Key\" || '-' || i.\"Number\", max(e.\"At\") FROM {HatchContext.Schema}.\"IssueEvents\" e " +
                $"JOIN {HatchContext.Schema}.\"Issues\" i ON i.\"Id\" = e.\"IssueId\" " +
                $"JOIN {HatchContext.Schema}.\"Projects\" p ON p.\"Id\" = i.\"ProjectId\" " +
                $"WHERE e.\"Kind\" = '{EfHatchIssueEvent.StatusChanged}' GROUP BY 1";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) newest[reader.GetString(0)] = reader.GetFieldValue<DateTimeOffset>(1);
        }

        var cards = answer!.Issues.Concat(answer.PastHorizon).ToList();
        var drift = cards
            .Where(c => c.EnteredColumnAt != (newest.TryGetValue(c.Key, out var at) ? at : DateTimeOffset.MinValue)
                && newest.ContainsKey(c.Key))
            .Select(c => c.Key)
            .ToList();

        times.Sort();
        return new Run(
            oldMoves, measured.Cost, measured.Statements, cards.Count, answer.Issues.Count(i => i.Aged),
            answer.PastHorizon.Count, events, times[times.Count / 2], digest, drift, connectionString);
    }

    internal static HatchContext Open(string connectionString) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

    /// <summary>The controller as production builds it, with a dispatcher, over one context.</summary>
    internal static BoardController Build(HatchContext db, ColumnNormals normals)
    {
        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();
        var auth = new AuthOptions();
        var authOptions = Microsoft.Extensions.Options.Options.Create(auth);
        var runners = new Runners(
            Microsoft.Extensions.Options.Options.Create(new HatchOptions()), authOptions, new StubHatchRevision());

        // The keys are checked against an in-memory database, which the counter does not see.
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, authOptions, time, NullLogger<AuthService>.Instance);

        return new BoardController(
            db, actors, TestClaims.With(), time, TestClaims.DoneHorizon(48), normals,
            new Dispatch(db, actors, TestClaims.With(), time, keys, new RunnerSessions(runners)));
    }

    /// <summary>
    /// Closed stories under open epics until the past-horizon list holds <see cref="PastCards"/>, and
    /// <see cref="ClosedTasks"/> closed tasks with <paramref name="oldMoves"/> status changes each,
    /// written by the database from a series.
    /// </summary>
    private static async Task ExtendAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues, int oldMoves)
    {
        var cutoff = Now.AddHours(-48);
        // An epic in a deferred column keeps its stories off the past-horizon list, as does one closed since the cutoff.
        var open = issues.Where(i => i.Type == "epic" && i.StatusId != board.Later && (i.StatusId != board.Done || i.ClosedAt >= cutoff)).ToList();
        var epicIds = open.Select(e => e.Id).ToHashSet();
        var have = issues.Count(i => i.Type == "story" && i.StatusId == board.Done && i.ClosedAt < cutoff && i.ParentId is { } p && epicIds.Contains(p));

        Assert.True(have <= PastCards, $"the seed already holds {have} past-horizon stories");

        var numbers = issues.GroupBy(i => i.ProjectId).ToDictionary(g => g.Key, g => g.Max(i => i.Number));
        var made = new List<EfHatchIssue>();

        EfHatchIssue Closed(string type, EfHatchIssue parent, int n, DateTimeOffset closedAt)
        {
            numbers[parent.ProjectId]++;
            return new EfHatchIssue
            {
                ProjectId = parent.ProjectId, Number = numbers[parent.ProjectId], Type = type, Title = $"closed {type} {n}",
                StatusId = board.Done, ParentId = parent.Id, Rank = 1_000_000 + n, ClosedAt = closedAt,
                CreatedBy = ReadCostSeed.Actor, CreatedAt = Now.AddDays(-110), UpdatedAt = Now,
            };
        }

        for (var n = 0; n < PastCards - have; n++)
            made.Add(Closed("story", open[n % open.Count], n, Now.AddDays(-70 - n % 20)));

        db.Issues.AddRange(made);
        await db.SaveChangesAsync();

        var stories = issues.Where(i => i.Type == "story").ToList();
        var tasks = new List<EfHatchIssue>();
        for (var n = 0; n < ClosedTasks; n++)
            tasks.Add(Closed("task", stories[n % stories.Count], n, Now.AddDays(-80 - n % 10)));

        db.Issues.AddRange(tasks);
        await db.SaveChangesAsync();

        if (oldMoves == 0) return;

        // Each closed task goes back and forth between doing and review, ending in done, all of it
        // before the thirty days the reports read.
#pragma warning disable EF1003 // integer ids and a constant kind, no input
        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {HatchContext.Schema}.\"IssueEvents\" (\"IssueId\", \"Actor\", \"Kind\", \"At\", \"Payload\") " +
            $"SELECT i.\"Id\", 'bo', '{EfHatchIssueEvent.StatusChanged}', " +
            "timestamptz '2025-10-01 00:00:00+00' + g * interval '30 minutes', " +
            $"jsonb_build_object('from', 'doing', 'to', 'review', 'fromId', {board.Doing}, 'toId', {board.Review}) " +
            $"FROM {HatchContext.Schema}.\"Issues\" i CROSS JOIN generate_series(1, {oldMoves}) g " +
            "WHERE i.\"Title\" LIKE 'closed task %'");
#pragma warning restore EF1003
    }
}
