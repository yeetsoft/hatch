using System.Net;

namespace Hatch.Cli;

/// <summary>
/// Reads the finished CI runs of every repository this runner drives: tells the board which tests passed
/// only on a second try - <c>POST /api/second-tries</c> - and keeps the project's one bug a nightly run's
/// failure open, through <see cref="NightlyRunBugs"/>. The merge train calls <see cref="SweepAsync"/> last
/// on each tick, so a look never delays a merge.
/// </summary>
/// <remarks>
/// <para>What was reported is kept in memory only. After a restart a run is read again and the board answers
/// <c>known</c> for each second-try case it already holds, and <see cref="NightlyRunBugs"/> finds its bug
/// already holds the run's link, which costs the forge calls and nothing else.</para>
///
/// <para>The forge is read at most once every <see cref="Every"/> for a checkout, for at most
/// <see cref="MaxRunsRead"/> runs of the newest hundred, none older than <see cref="Window"/>. A project
/// with its second tries turned off (<c>FilesSecondTryTickets</c>) still gets its runs read for a nightly
/// failure - the switch governs the second-try half alone.</para>
/// </remarks>
public sealed class SecondTrySweep
{
    /// <summary>How long a checkout is left alone after it was looked at.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    /// <summary>How far back a run is read. The board counts a run for as long.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>The most runs whose checks are read for one checkout in one look.</summary>
    public const int MaxRunsRead = 10;

    /// <summary>The characters that end a line, the ones the board's route refuses in a name.</summary>
    private static readonly char[] LineBreaks = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

    private readonly Dictionary<string, DateTimeOffset> _lookedAt = new(StringComparer.Ordinal);
    private readonly HashSet<(string Path, long Id, int Attempt)> _done = [];
    private readonly HashSet<(string Path, long Id, int Attempt)> _nightlyDone = [];

    // A complaint that stands between looks, per checkout. The train says a line only when the last tick did
    // not, so one that is not handed over every tick would be said again at every look.
    private readonly Dictionary<string, List<string>> _standing = new(StringComparer.Ordinal);

    private bool _saidNoRoute;

    /// <summary>The key a complaint about the board's own answers stands under, as no checkout has an empty path.</summary>
    private const string BoardKey = "";

    public async Task SweepAsync(Runtime runtime, Action<string> complain, CancellationToken ct)
    {
        if (runtime.Readout.DrivenProjects.Count == 0) return;

        foreach (var lines in _standing.Values.ToList())
        {
            foreach (var line in lines) complain(line);
        }

        var now = runtime.Clock.GetUtcNow();
        var due = runtime.Checkouts
            .Where(c => c.Remote is not null)
            .Where(c => !_lookedAt.TryGetValue(c.Path, out var at) || now - at >= Every)
            .ToList();
        if (due.Count == 0) return;

        foreach (var checkout in due) _lookedAt[checkout.Path] = now;

        IReadOnlyList<TrunkBuildDto> trunks;
        IReadOnlyList<ProjectDto> projects;
        try
        {
            trunks = await runtime.QuietBoard.TrunkBuildsAsync(ct);
            projects = await runtime.QuietBoard.ProjectsAsync(ct);
            _standing.Remove(BoardKey);
        }
        catch (HatchException e)
        {
            Stand(complain, BoardKey, [$"hatch: could not read what projects bind a repository, so no second try is reported - {e.Message}"]);
            return;
        }

        foreach (var checkout in due)
        {
            ct.ThrowIfCancellationRequested();

            _standing.Remove(checkout.Path);

            if (OutsidePullRequests.Resolve(checkout.Remote, trunks, projects) is not { } home) continue;
            if (!runtime.Readout.Drives(home.Project.Key)) continue;

            var canonical = trunks.First(t => t.Remote == checkout.Remote).Canonical;
            var forge = runtime.Forge(checkout.Path, canonical);

            var said = new List<string>();
            var goOn = true;
            try
            {
                goOn = await LookAsync(runtime, forge, checkout, home.Project.FilesSecondTryTickets, home.Project.Id, said, now, ct);
            }
            catch (Exception e) when (e is HatchException or HttpRequestException)
            {
                Note(said, $"hatch: could not look for tests that needed a second try in {NameOf(checkout)} - {e.Message}");
            }

            Stand(complain, checkout.Path, said);
            if (!goOn) return;
        }
    }

    /// <summary>
    /// One checkout's look: the second-try pass, then - over the same runs, oldest first - the nightly pass.
    /// False where the board does not know the second-try route, and nothing more is worth asking it about
    /// second tries this time; the nightly pass still runs first.
    /// </summary>
    private async Task<bool> LookAsync(
        Runtime runtime, IForge forge, CheckoutEntry checkout, bool filesSecondTries, int projectId,
        List<string> said, DateTimeOffset now, CancellationToken ct)
    {
        var name = NameOf(checkout);

        var listed = await forge.ReadFinishedRunsAsync(ct);
        if (listed.Runs is null)
        {
            Note(said, $"hatch: could not read finished runs in {name} - {listed.Why}");
            return true;
        }

        var read = 0;
        var goOn = true;
        var nightlyRuns = new List<(FinishedRun Run, IReadOnlyList<string> Messages)>();

        foreach (var run in listed.Runs.OrderByDescending(r => r.RanAt))
        {
            ct.ThrowIfCancellationRequested();

            // Newest first, so every run after this one is older still.
            if (now - run.RanAt > Window) break;

            // The second-try half counts as done where the project has it turned off.
            var secondTryDone = !filesSecondTries || _done.Contains((checkout.Path, run.Id, run.Attempt));
            var nightlyDone = _nightlyDone.Contains((checkout.Path, run.Id, run.Attempt));
            if (secondTryDone && nightlyDone) continue;
            if (read++ >= MaxRunsRead) break;

            var marks = await forge.ReadRunMarksAsync(run.Suite, ct);
            if (marks.Messages is null)
            {
                Note(said, $"hatch: could not read the checks of a run in {name} - {marks.Why}");
                continue;
            }

            if (!nightlyDone) nightlyRuns.Add((run, marks.Nightly ?? []));
            if (secondTryDone) continue;

            var cases = Cases(marks.Messages);
            if (cases.Count == 0)
            {
                _done.Add((checkout.Path, run.Id, run.Attempt));
                continue;
            }

            var accepted = true;
            foreach (var batch in cases.Chunk(SecondTriesRequest.MaxCases))
            {
                try
                {
                    var request = new SecondTriesRequest(
                        checkout.Remote!, run.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), run.Url, run.Branch,
                        run.RanAt, batch, runtime.RunnerName);
                    var outcomes = await runtime.QuietBoard.SecondTriesAsync(request, ct);
                    foreach (var outcome in outcomes ?? []) Tell(runtime, outcome);
                }
                catch (HatchException e) when (e.Status == HttpStatusCode.NotFound)
                {
                    if (!_saidNoRoute)
                    {
                        _saidNoRoute = true;
                        runtime.Say.Complain("hatch: the board cannot take tests that needed a second try yet, so none is reported");
                    }

                    accepted = false;
                    goOn = false;
                    break;
                }
                catch (Exception e) when (e is HatchException or HttpRequestException)
                {
                    Note(said, $"hatch: could not report tests that needed a second try in {name} - {e.Message}");
                    accepted = false;
                    break;
                }
            }

            if (accepted) _done.Add((checkout.Path, run.Id, run.Attempt));
            if (!goOn) break;
        }

        // Oldest first, so a run from before a close is never put on the bug a later run filed.
        foreach (var (run, messages) in nightlyRuns.OrderBy(r => r.Run.RanAt))
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await NightlyRunBugs.LookAsync(runtime, projectId, run, messages, ct);
                _nightlyDone.Add((checkout.Path, run.Id, run.Attempt));
            }
            catch (Exception e) when (e is HatchException or HttpRequestException)
            {
                Note(said, $"hatch: could not report a failed nightly run in {name} - {e.Message}");
                break;
            }
        }

        return goOn;
    }

    /// <summary>
    /// The cases the messages name: the first line is the test's name and the rest is what its first try failed
    /// with. A name that is empty or too long is dropped, since the board refuses a whole report for one, and a
    /// name counts once.
    /// </summary>
    public static IReadOnlyList<SecondTryCase> Cases(IEnumerable<string> messages)
    {
        var cases = new List<SecondTryCase>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in messages)
        {
            // The board strips NULs before it trims, so a name of nothing else is empty to it.
            var message = raw.Replace("\0", "");

            var end = message.IndexOfAny(LineBreaks);
            var name = (end < 0 ? message : message[..end]).Trim();
            if (name.Length == 0 || name.Length > SecondTryCase.MaxName) continue;
            if (!seen.Add(name)) continue;

            string? error = null;
            if (end >= 0)
            {
                var skip = message[end] == '\r' && end + 1 < message.Length && message[end + 1] == '\n' ? 2 : 1;
                var rest = message[(end + skip)..];
                if (!string.IsNullOrWhiteSpace(rest)) error = Cut(rest, SecondTryCase.MaxError);
            }

            cases.Add(new SecondTryCase(name, error));
        }

        return cases;
    }

    /// <summary>The text cut to <paramref name="max"/> characters, never between the halves of a surrogate pair.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        return char.IsHighSurrogate(text[max - 1]) ? text[..(max - 1)] : text[..max];
    }

    private static void Tell(Runtime runtime, SecondTryOutcomeDto outcome)
    {
        var key = outcome.IssueKey is { Length: > 0 } k ? k : "a ticket";
        if (outcome.Outcome == SecondTryOutcomes.Filed)
            runtime.Say.Line($"hatch: {key} filed - {outcome.Case} passed only on a second try");
        else if (outcome.Outcome == SecondTryOutcomes.Added)
            runtime.Say.Line($"hatch: {key} has another run - {outcome.Case} passed only on a second try");
    }

    private static string NameOf(CheckoutEntry checkout) => Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));

    private static void Note(List<string> said, string line)
    {
        if (!said.Contains(line)) said.Add(line);
    }

    /// <summary>Keeps <paramref name="lines"/> standing for <paramref name="key"/>, saying each now, or lets the key go where there are none.</summary>
    private void Stand(Action<string> complain, string key, List<string> lines)
    {
        if (lines.Count == 0)
        {
            _standing.Remove(key);
            return;
        }

        _standing[key] = lines;
        foreach (var line in lines) complain(line);
    }
}
