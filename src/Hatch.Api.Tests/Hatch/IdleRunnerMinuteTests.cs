using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What one idle runner costs the database in a minute, in statements, as one table: a line for each
/// route an idle loop asks, with the calls a minute, the statements a call and the product. A change
/// that adds a poll, shortens a wait or makes a read dearer fails here and names the line that moved;
/// a change that removes one edits a number, so the reviewer sees the total go down in the same diff.
///
/// <para><b>Counted as the wall would.</b> <see cref="DispatchReadCostTests"/> builds the controllers over
/// one context and skips authentication and scope, so its numbers leave out what a key's request costs
/// before the route runs. This test starts the real host with the wall up (<see cref="WalledHost"/>),
/// calls each route with a runner's key, and reads the statements off the request table
/// (<c>GET /api/diagnostics/requests</c>), which counts them through <see cref="StatementCounter"/> ahead of
/// the wall. Each route is called once to warm it, then once more between two reads of its row; the
/// second call's statements are the difference, and the row's count must have risen by one or the line
/// fails saying a call was missed.</para>
///
/// <para><b>The board.</b> The report seed's small board of 100 issues with what dispatch reads
/// (<see cref="DispatchBoard"/>), and one runner. The dispatch table shows that neither the size of the
/// board nor the size of the fleet moves any read here, so one of each is the whole instrument. The
/// runner's one declared checkout is bound to the first project: a declaration that matches no project
/// answers <c>[]</c> at once, and the count would be of a read that stopped early.</para>
///
/// <para><b>Review is built every call.</b> <see cref="ReviewShare"/> keeps an answer for
/// <see cref="HatchOptions.ReviewShareSeconds"/> (5, HA-3229), which is the age of the merge clock's own
/// 5 second tick, so a lone runner cannot count on the share: a second call would be answered from
/// memory in one case and built in the next. The test sets it to nothing, and counts the read a
/// runner pays when it is the only one asking.</para>
///
/// <para><b>A waiting route is counted without waiting.</b> <c>conversation-turns/next</c> and
/// <c>conversation-turns/takeover</c> look every <see cref="ConversationsController.RunnerPoll"/> until their
/// <c>wait</c> runs out, so a call of 20 seconds is its first look (with the key and anything read ahead
/// of the loop) and then one look more for each poll. The test measures <c>wait=0</c> and <c>wait=1</c>
/// and takes one look as the difference over the looks between them; it never waits out the 20
/// seconds. Nothing is queued and no takeover is open, so a look is the same statements every time.</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every run, so it must never name a
/// database anybody uses.</para>
/// </summary>
public class IdleRunnerMinuteTests
{
    // ---- The lines ----

    private const string Next = "conversation-turns/next";
    private const string Takeover = "conversation-turns/takeover";
    private const string ReviewDrivingATrain = "work/review (drives a train)";
    private const string ReviewDrivingNothing = "work/review (drives nothing)";
    private const string Runner = "runners/{name}";
    private const string Beat = "runners/sessions";
    private const string Queue = "work/queue?idle=true";

    private static readonly string[] Lines = [Next, Takeover, ReviewDrivingATrain, ReviewDrivingNothing, Runner, Beat, Queue];

    /// <summary>The line the total leaves out: the idle runner that drives nothing is the one counted.</summary>
    private const string NotInTheTotal = ReviewDrivingATrain;

    // ---- Where the calls a minute come from ----
    // Read off the CLI, which this project cannot reference, so each is named here with its source:
    //
    //   next, takeover   ConversationListener.WaitSeconds (Hatch.Cli/Conversations.cs) and
    //                    TakeoverWaitSeconds (Hatch.Cli/GoToWork.Takeover.cs) are both 20 seconds,
    //                    and a call is asked again the moment it answers: 3 a minute each.
    //   work/review      MergeTrain.ClockAsync ticks every mergeInterval seconds (5; GoToWork.cs) and the
    //                    poll asks once at the 60 second --interval. A runner that drives a train keeps
    //                    that tick: 12 + 1 = 13 a minute. One the board has told it drives nothing waits
    //                    MergeTrain.IdleInterval (30 seconds; MergeTrain.WaitAfterTick) between ticks:
    //                    2 + 1 = 3 a minute, and that "drives nothing" line is the one in the total.
    //   runners/{name}   MergeTrain.AskAsync waits Readout.DriveBound / 3, and DefaultDriveBound is 90
    //                    seconds: 2 a minute.
    //   runners/sessions the beat, once a minute.
    //   work/queue       Idle.ReportAsync, once a minute, with idle: true and descriptions: false.
    private const int ListenWaitSeconds = 20;
    private const int TakeoverWaitSeconds = 20;

    // ---- The table ----
    // (calls a minute, statements a call) for each route an idle loop asks. A failure prints the
    // measured table in this shape, ready to paste.
    //
    // What each number is, as measured with one runner on 100 issues:
    //   next, takeover   the first look plus 10 more (11 looks in 20 seconds, at the 2 second poll). A
    //                    failure prints the split, so a longer look and a longer wait read differently.
    //   work/review      10 for both lines: the same route, asked the same way today. The dispatch table
    //                    does not count it, so there is nothing to compare it with.
    //   work/queue       47 here against 37 for "GET /api/work/queue" in DispatchReadCostTests. That table
    //                    builds the controller over one context and sends no key, no scope and no
    //                    declared checkout; this one is the idle shape (a stub entry for every folded row),
    //                    asked by a runner by name and with its checkout declared, through the wall. The
    //                    10 are not broken down by cause here.
    //   runners/sessions, runners/{name}   25 and 17 since HA-3890, from 30 and 23. The beat is 26 since HA-4005:
    //                    it reads whether the key is the part's runner.
    private static readonly Dictionary<string, (int CallsPerMinute, int StatementsPerCall)> Pinned = new()
    {
        [Next] = (3, 14),
        [Takeover] = (3, 12),
        [ReviewDrivingATrain] = (13, 10),
        [ReviewDrivingNothing] = (3, 10),
        [Runner] = (2, 17),
        [Beat] = (1, 26),
        [Queue] = (1, 47),
    };

    /// <summary>The statements one idle runner sends in a minute: each line's calls times its statements, every line but <see cref="NotInTheTotal"/>.</summary>
    private const int TotalPerMinute = 215;

    private const string Machine = "box-0:/work";
    private const string RunnerName = "runner-0";

    /// <summary>A name that cannot be a real host: the repository the runner's one checkout declares.</summary>
    private const string Canonical = "forge.example/owner/repo";

    private static string Remote => $"https://{Canonical}";

    private sealed record Measured(string Line, int? Statements, IReadOnlyList<string> Problems, string? Split = null);

    [SkippableFact(Timeout = 120_000)]
    public async Task OneIdleRunner_CostsWhatTheTableSays_ToTheDatabaseInAMinute()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));
        var now = DateTimeOffset.UtcNow;

        await using var host = await WalledHost.StartAsync(
            deadline, logs,
            services: s => s.Configure<HatchOptions>(o => o.ReviewShareSeconds = 0),
            board: async connection =>
            {
                await HatchDatabase.EmptyAsync(connection);
                await ReadCostSeed.SeedAsync(
                    ReadCostSeed.Small, now, 100,
                    async (db, columns, issues) =>
                    {
                        await DispatchBoard.SeedAsync(db, columns, issues, now);
                        db.ProjectRepositories.Add(new EfHatchProjectRepository
                        {
                            ProjectId = columns.ProjectA, Remote = Remote, Canonical = Canonical, SortOrder = 0, CreatedAt = now,
                        });
                    },
                    connectionString: connection);
            });

        // The runner's own key, which belongs to nobody as a runner's does, and a second that may read the table.
        using var runner = await host.AsKeyAsync(await host.MintKeyAsync(RunnerName, null));
        using var diagnostics = await host.AsKeyAsync(await host.MintKeyAsync("diagnostics-key", host.Some));

        var meter = new Meter(diagnostics, deadline);
        var checkout = $"remote={Uri.EscapeDataString(Remote)}";
        var where = Uri.EscapeDataString(Machine);
        var measured = new List<Measured>();

        // The beat first, so the runner exists for every read after it.
        var beat = JsonContent.Create(
            new RunnerHeartbeatRequest(
                Kind: "loop", Line: "idle", Remotes: [Remote], Models: ["sonnet"], Where: Machine, Host: "box-0", Agent: "claude"),
            options: JsonSerializerOptions.Web);
        measured.Add(await meter.MeasureAsync(
            Beat, "POST", "api/runners/sessions", () => runner.PostAsync("/api/runners/sessions", beat)));

        measured.Add(await meter.MeasureWaitingAsync(
            Next, "api/conversation-turns/next", ListenWaitSeconds,
            wait => runner.GetAsync($"/api/conversation-turns/next?where={where}&wait={wait}")));

        measured.Add(await meter.MeasureWaitingAsync(
            Takeover, "api/conversation-turns/takeover", TakeoverWaitSeconds,
            wait => runner.GetAsync($"/api/conversation-turns/takeover?where={where}&seen=&wait={wait}")));

        // What the CLI sends: Board.ReviewAsync declares the checkout and nothing else.
        var review = await meter.MeasureAsync(
            ReviewDrivingNothing, "GET", "api/work/review", () => runner.GetAsync($"/api/work/review?{checkout}"), mustAnswerRows: true);
        measured.Add(review);
        measured.Add(review with { Line = ReviewDrivingATrain });

        measured.Add(await meter.MeasureAsync(
            Runner, "GET", "api/runners/{name}", () => runner.GetAsync($"/api/runners/{Uri.EscapeDataString(RunnerName)}")));

        // What Idle.ReportAsync sends: Board.QueueAsync with the runner's name, descriptions off, idle on.
        measured.Add(await meter.MeasureAsync(
            Queue, "GET", "api/work/queue",
            () => runner.GetAsync($"/api/work/queue?offsetMinutes=0&runner={Uri.EscapeDataString(RunnerName)}&descriptions=false&idle=true&{checkout}"),
            mustAnswerRows: true));

        var failures = new List<string>();

        // 1. Every call did real work, or a count is of a read that stopped early.
        foreach (var m in measured)
            foreach (var problem in m.Problems.Distinct())
                failures.Add($"{m.Line}: {problem}");

        // 2. The numbers: each line, then each product, then the sum.
        foreach (var m in measured.Where(m => m.Statements is not null))
        {
            var (calls, expected) = Pinned[m.Line];
            if (m.Statements != expected)
                failures.Add($"{m.Line}: expected {expected} statements a call, got {m.Statements}{(m.Split is null ? "" : $" ({m.Split})")} ({calls} calls a minute: " +
                             $"{calls * expected} a minute pinned, {calls * m.Statements} measured).");
        }

        var complete = measured.All(m => m.Statements is not null) && Lines.All(l => measured.Any(m => m.Line == l));
        if (complete)
        {
            var total = Lines.Where(l => l != NotInTheTotal)
                .Sum(l => Pinned[l].CallsPerMinute * measured.Single(m => m.Line == l).Statements!.Value);
            if (total != TotalPerMinute)
                failures.Add($"the total: expected {TotalPerMinute} statements a minute, got {total}.");
        }

        if (failures.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, failures) + Environment.NewLine + Environment.NewLine + Table(measured));
    }

    /// <summary>The measured table, in the shape of <see cref="Pinned"/>, with each line's product and the total.</summary>
    private static string Table(IReadOnlyList<Measured> measured)
    {
        var text = new StringBuilder("Measured, paste-ready:").AppendLine();
        var total = 0;
        foreach (var line in Lines)
        {
            var statements = measured.FirstOrDefault(m => m.Line == line)?.Statements;
            var calls = Pinned[line].CallsPerMinute;
            var product = statements is { } s ? calls * s : (int?)null;
            if (line != NotInTheTotal) total += product ?? 0;

            text.AppendLine(
                $"        [{Constant(line)}] = ({calls}, {(statements is null ? "?" : statements.ToString())}),"
                + $"{(product is null ? "" : $" // {product} a minute")}{(line == NotInTheTotal ? ", not in the total" : "")}");
        }

        text.AppendLine($"    private const int TotalPerMinute = {total};");
        return text.ToString();
    }

    private static string Constant(string line) => line switch
    {
        Next => nameof(Next),
        Takeover => nameof(Takeover),
        ReviewDrivingATrain => nameof(ReviewDrivingATrain),
        ReviewDrivingNothing => nameof(ReviewDrivingNothing),
        Runner => nameof(Runner),
        Beat => nameof(Beat),
        _ => nameof(Queue),
    };

    /// <summary>How many times a waiting route looks in a call of <paramref name="waitSeconds"/>: the first, and one for each poll.</summary>
    private static int Looks(int waitSeconds) => 1 + (int)Math.Ceiling(TimeSpan.FromSeconds(waitSeconds) / ConversationsController.RunnerPoll);

    /// <summary>Reads a route's row of the request table before and after a call.</summary>
    private sealed class Meter(HttpClient diagnostics, Deadline deadline)
    {
        /// <summary>How long a row is waited for after a call: the table is written as the request ends, which a bodiless answer does not wait for.</summary>
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

        private async Task<(long Count, long Statements)> RowAsync(string method, string route)
        {
            using var response = await deadline.BoundAsync("reading the request table", () => diagnostics.GetAsync("/api/diagnostics/requests"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (var row in json.RootElement.GetProperty("rows").EnumerateArray())
                if (row.GetProperty("method").GetString() == method && row.GetProperty("route").GetString() == route)
                    return (row.GetProperty("count").GetInt64(), row.GetProperty("statements").GetInt64());

            return (0, 0);
        }

        /// <summary>
        /// The statements one call sent: the call made once to warm, then once between two reads of the row.
        /// </summary>
        public async Task<Measured> MeasureAsync(
            string line, string method, string route, Func<Task<HttpResponseMessage>> call, bool mustAnswerRows = false)
        {
            var problems = new List<string>();

            using (var warm = await deadline.BoundAsync($"warming {line}", call))
                Check(warm, line, mustAnswerRows, problems, await warm.Content.ReadAsStringAsync());

            var statements = await CountAsync(line, method, route, call, mustAnswerRows, problems);
            return new Measured(line, statements, problems);
        }

        /// <summary>One call between two reads of its row, or null where the row did not rise by exactly one.</summary>
        private async Task<int?> CountAsync(
            string line, string method, string route, Func<Task<HttpResponseMessage>> call, bool mustAnswerRows, List<string> problems)
        {
            var before = await RowAsync(method, route);

            using (var response = await deadline.BoundAsync($"calling {line}", call))
                Check(response, line, mustAnswerRows, problems, await response.Content.ReadAsStringAsync());

            var after = await RowAsync(method, route);
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); after.Count < before.Count + 1 && waited.Elapsed < Patience;)
            {
                await Task.Delay(50);
                after = await RowAsync(method, route);
            }

            if (after.Count != before.Count + 1)
            {
                problems.Add($"the request table's count of {method} {route} rose by {after.Count - before.Count}, not by one: a call was missed or another came in");
                return null;
            }

            return (int)(after.Statements - before.Statements);
        }

        /// <summary>
        /// A route that holds its call: its first look, then one look more for each poll, for as long as it is
        /// told to wait. Measured at <c>wait=0</c> and <c>wait=1</c> and taken from the difference, so the
        /// 20 seconds it will be asked for in a loop are never waited out.
        /// </summary>
        public async Task<Measured> MeasureWaitingAsync(
            string line, string route, int loopWaitSeconds, Func<int, Task<HttpResponseMessage>> call)
        {
            var problems = new List<string>();

            // Warm, then the first look alone.
            using (var warm = await deadline.BoundAsync($"warming {line}", () => call(0)))
                Check(warm, line, false, problems, await warm.Content.ReadAsStringAsync());

            var first = await CountAsync(line, "GET", route, () => call(0), false, problems);

            // A second of waiting, twice. A look more or fewer than the clock should give shows as two
            // answers that differ, and a third decides between them.
            var seconds = new List<int>();
            for (var i = 0; i < 3; i++)
            {
                if (await CountAsync(line, "GET", route, () => call(1), false, problems) is { } answer) seconds.Add(answer);
                if (i == 1 && seconds.Count == 2 && seconds[0] == seconds[1]) break;
            }

            if (first is null || seconds.Count == 0) return new Measured(line, null, problems);

            var agreed = seconds.GroupBy(s => s).OrderByDescending(g => g.Count()).First();
            if (agreed.Count() < 2)
            {
                problems.Add($"a wait of one second cost {string.Join(", ", seconds)} statements in three calls, so the number of looks it made is not steady: run it again");
                return new Measured(line, null, problems);
            }

            var between = Looks(1) - 1;
            var extra = agreed.Key - first.Value;
            if (extra < 0 || extra % between != 0)
            {
                problems.Add(
                    $"a wait of one second cost {agreed.Key} statements and none cost {first.Value}, which is not a whole number of looks " +
                    $"over the {between} between them: the count of looks was off by one from timer jitter, or a look is no longer the same each time");
                return new Measured(line, null, problems);
            }

            var look = extra / between;
            return new Measured(
                line, first.Value + (Looks(loopWaitSeconds) - 1) * look, problems,
                $"the first look and what is read ahead of it: {first.Value}; one look more: {look}; looks in {loopWaitSeconds} seconds: {Looks(loopWaitSeconds)}");
        }

        private static void Check(HttpResponseMessage response, string line, bool mustAnswerRows, List<string> problems, string body)
        {
            if (!response.IsSuccessStatusCode)
            {
                problems.Add($"answered {(int)response.StatusCode}, so the count is of a request the route refused: {body}");
                return;
            }

            if (mustAnswerRows && (body.Trim() is "" or "[]"))
                problems.Add("answered no rows, so the count is of a read that stopped early");
        }
    }
}
