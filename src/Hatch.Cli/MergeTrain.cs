using System.Net;

namespace Hatch.Cli;

/// <summary>
/// The loop's own acting on what is in review: a pull request that merged or
/// closed advances or comments its issue, one judged <see cref="WorkKinds.Merge"/>
/// is merged, one judged <see cref="WorkKinds.Update"/> is brought current with
/// the trunk (so is a review row the board marked <c>BringCurrent</c>, after the
/// trunk's outage ended), and one judged <see cref="WorkKinds.Pushback"/> is carried back to
/// review, and a trunk-landing row the board judged <see cref="WorkKinds.Land"/>
/// is landed - all five told to the board - and the builds on the head's
/// branch and on the pull requests in review are read on the same clock.
/// </summary>
/// <remarks>
/// The clock is optional and lives apart from <see cref="TickAsync"/> itself:
/// the bare constructor stays inert, which is what lets a test construct one
/// and call <see cref="TickAsync"/> by hand, once, without a background loop
/// racing it. Only <see cref="Start"/> spins one up - the same "stop first,
/// then let go" shape as <see cref="Claim"/>.
/// </remarks>
public sealed class MergeTrain : IAsyncDisposable
{
    private readonly Dictionary<(string Path, string Key), string> _seenMergeRefusal = [];
    private readonly Dictionary<(string Path, string Key), string> _seenUpdate = [];

    // The head sha a cause was last commented at, per cause and issue: a
    // checkout that still matches none, a clean check that is still absent,
    // or a pull request that still fails to read is said once per sha and
    // not every tick - the same shape as _seenMergeRefusal above, keyed by
    // cause rather than checkout since "no checkout" is read before one
    // resolves. Shared between MergeApprovedAsync and UpdateApprovedAsync:
    // the three causes are about reading state, not about which action was
    // blocked, so the same issue at the same sha comments once whichever
    // half sees it.
    private readonly Dictionary<(string Cause, string Key), string> _seenSilentSkip = [];
    private readonly Dictionary<(string Path, string Key), string> _seenBuild = [];

    // When a review row's build was last asked of the forge, and for which sha:
    // a row whose build is still pending is asked again once ReviewInterval has
    // passed, and a new sha is asked at once.
    private readonly Dictionary<(string Path, string Key), (string Sha, DateTimeOffset At)> _reviewAskedAt = [];
    private readonly HashSet<string> _seenClosed = [];

    // When a project's rows were last read, for a runner that does not drive that project.
    private readonly Dictionary<string, DateTimeOffset> _projectReadAt = [];

    // An empty pull request's row: when it was last tried and at which head, and the head it was declared at.
    private readonly Dictionary<(string Path, string Key), (string Sha, DateTimeOffset At)> _emptyTried = [];
    private readonly Dictionary<(string Path, string Key), string> _emptyDeclared = [];

    // A board without the emptied route is said once for the life of the train, not once a ticket.
    private bool _saidNoEmptiedRoute;
    private bool _saidNoFinishedRoute;
    private HashSet<string> _saidBefore = [];
    private readonly OutsideFiler _filer = new();
    private readonly SecondTrySweep _secondTries = new();
    private readonly PullRequestRepair _repair = new();
    private readonly WaitingPullRequestOpener _opener = new();

    // The sentence a 409 from the merged route came back with, per issue: the
    // last tick's, and the one being built. One 409 is the race the walk-on
    // was written for; the same sentence twice running is not.
    private Dictionary<string, string> _walkedOn = [];
    private Dictionary<string, string> _walking = [];

    // A merge the board has refused with the same sentence twice running, per issue: the row as it
    // stood, the sentence, and when it was last reported. Every runner reports every merge it sees, on
    // every tick, and each report costs the board a whole-board read before it can refuse it - so a
    // refusal that is not going away is reported again only when its row changes or ReviewInterval has
    // passed. A refusal the row does not show, such as a claim held on the issue, still clears within
    // the interval.
    private readonly Dictionary<string, (string Row, string Sentence, DateTimeOffset At)> _refusedMerge = [];

    private readonly CancellationTokenSource _stop = new();
    private Task? _clock;
    private Task? _ask;

    // Whether the list of driven projects has aged out and not yet been refreshed: the tick that sees
    // it clear says so once.
    private bool _agedOut;

    /// <summary>
    /// How often a review row whose build is still <c>pending</c> or <c>none</c> is asked about again:
    /// the poll's <c>--interval</c>, so a column of pending builds does not spend the forge's budget on
    /// every tick. The head of the merges column is asked every tick regardless.
    /// </summary>
    public TimeSpan ReviewInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Starts the clock: <see cref="TickAsync"/>, then its own interval, until stopped.</summary>
    public static MergeTrain Start(Runtime runtime, TimeSpan interval, TimeSpan reviewInterval)
    {
        var train = new MergeTrain { ReviewInterval = reviewInterval };
        train._clock = Task.Run(() => train.ClockAsync(runtime, interval, train._stop.Token), CancellationToken.None);
        train._ask = Task.Run(() => train.AskAsync(runtime, train._stop.Token), CancellationToken.None);
        return train;
    }

    /// <summary>
    /// Keeps the list of driven projects fresh while the main loop is busy on one long ticket and sends
    /// no beat. It reads the runner as the board sees it - the election and the board's own bound, in one
    /// answer - and moves no last-seen time on the board: a hung loop must not read as live because the
    /// train asked. It starts only once a first beat has answered, since an early empty answer would say
    /// the board told this runner nothing. A read that fails changes nothing, so the list ages.
    /// It is its own task beside the tick so a slow tick cannot starve it.
    /// </summary>
    private async Task AskAsync(Runtime runtime, CancellationToken ct)
    {
        try
        {
            while (!runtime.Readout.DrivesTold)
                await Task.Delay(TimeSpan.FromSeconds(1), runtime.Clock, ct);

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var answer = await runtime.QuietBoard.RunnerAsync(runtime.RunnerName, ct);
                    runtime.Readout.Hear(answer?.Restarts);
                    if (answer?.Drives is { } drives)
                    {
                        if (answer.GoneAfterSeconds > 0)
                            runtime.Readout.SetDriveBound(TimeSpan.FromSeconds(answer.GoneAfterSeconds));
                        runtime.Readout.SetDrives(drives);
                    }
                }
                catch (Exception e) when (e is HttpRequestException or HatchException)
                {
                    // Nothing changes: the list ages, and a loop the board cannot be asked about stops driving.
                }

                var wait = runtime.Readout.DriveBound / 3;
                await Task.Delay(wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait, runtime.Clock, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ClockAsync(Runtime runtime, TimeSpan interval, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Read before the tick, so a project named while it runs ends the wait at once.
                var named = runtime.Readout.ProjectNamed;
                await TickAsync(runtime, ct);

                using var waking = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var wait = Task.Delay(WaitAfterTick(runtime.Readout, interval), runtime.Clock, waking.Token);
                await Task.WhenAny(named, wait);

                // Whichever ended first, the other must not leave a timer behind.
                await waking.CancelAsync();
                try { await wait; }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>How long a loop the board has told it drives nothing waits between looks, at the least.</summary>
    public static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the clock waits after a tick: <paramref name="interval"/>, or the longer of that and
    /// <see cref="IdleInterval"/> when the board has told this loop it drives nothing. A loop not yet told
    /// anything, and one whose drives have aged out, keeps <paramref name="interval"/>.
    /// </summary>
    internal static TimeSpan WaitAfterTick(ReadoutState readout, TimeSpan interval) =>
        readout.DrivesTold && readout.DrivenProjects.Count == 0 && interval < IdleInterval ? IdleInterval : interval;

    /// <summary>Stops the clock first, then lets it go - the same order <see cref="Claim.ReleaseAsync"/> uses.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        foreach (var task in new[] { _clock, _ask })
        {
            if (task is null) continue;
            try { await task; }
            catch (Exception)
            {
                // Whatever the clock died of, it is not a reason to fail the
                // stop - and this already runs on the way out.
            }
        }

        _stop.Dispose();
    }

    /// <summary>
    /// Takes the pull request, outside pull request, build, empty pull request, merge, update, pushback
    /// and landing halves in that order, against what is in review right now. Nothing it does throws
    /// out: a cause that persists across calls is said once and not every
    /// call.
    /// </summary>
    public async Task TickAsync(Runtime runtime, CancellationToken ct)
    {
        // Before anything is read: nothing is mutated while a pass reads it, and the ask only ever hears.
        await ForgetAsync(runtime, ct);

        var saying = new HashSet<string>();
        _walking = [];

        // A line said by the train before this one is not said again: an
        // origin that is down for the night is one line and not four hundred.
        void Complain(string line)
        {
            saying.Add(line);
            if (!_saidBefore.Contains(line)) runtime.Say.Complain(line);
        }

        SayAgedOut(runtime, Complain);

        try
        {
            await TickCoreAsync(runtime, Complain, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Nothing the train does is worth a night: the pass that follows
            // works whatever the board says is workable, train or no train.
            Complain($"hatch: could not check the branches in review - {e.Message}");
        }

        _saidBefore = saying;
        _walkedOn = _walking;
    }

    /// <summary>
    /// A restart the board told this loop of: forgets what the train remembers for that project, says one
    /// line, and tells the board it heard. The next pass asks every question again, so a refusal that stands
    /// is commented again. A call to the board that fails leaves the restart unconfirmed, and the board
    /// tells it again.
    /// </summary>
    private async Task ForgetAsync(Runtime runtime, CancellationToken ct)
    {
        foreach (var restart in runtime.Readout.TakeRestarts())
        {
            ct.ThrowIfCancellationRequested();
            Forget(restart.Project);
            _repair.Forget(restart.Project);
            _opener.Forget(restart.Project);
            runtime.Say.Line($"hatch: the board restarted the train for {restart.Project} - this loop forgot what it had said and will look at the head again");

            try
            {
                await runtime.QuietBoard.HeardRestartAsync(restart.Project, restart.Sequence, ct);
                runtime.Readout.Heard(restart.Project, restart.Sequence);
            }
            catch (Exception e) when (e is HttpRequestException or HatchException)
            {
                // Unconfirmed: the board tells it again and the loop forgets again, which is harmless.
            }
        }
    }

    /// <summary>Drops everything the train holds about one project's tickets, and every line it said that names one.</summary>
    private void Forget(string project)
    {
        var prefix = project + "-";
        bool Mine(string key) => key.StartsWith(prefix, StringComparison.Ordinal);

        static void Drop<TValue>(Dictionary<(string, string), TValue> map, Func<string, bool> mine)
        {
            foreach (var k in map.Keys.Where(k => mine(k.Item2)).ToList()) map.Remove(k);
        }

        Drop(_seenMergeRefusal, Mine);
        Drop(_seenUpdate, Mine);
        Drop(_seenSilentSkip, Mine);
        Drop(_seenBuild, Mine);
        Drop(_reviewAskedAt, Mine);
        _projectReadAt.Remove(project);
        Drop(_emptyTried, Mine);
        Drop(_emptyDeclared, Mine);
        _seenClosed.RemoveWhere(k => Mine(k));
        foreach (var k in _walkedOn.Keys.Where(Mine).ToList()) _walkedOn.Remove(k);
        foreach (var k in _walking.Keys.Where(Mine).ToList()) _walking.Remove(k);
        foreach (var k in _refusedMerge.Keys.Where(Mine).ToList()) _refusedMerge.Remove(k);

        var named = new System.Text.RegularExpressions.Regex($@"\b{System.Text.RegularExpressions.Regex.Escape(project)}-\d+\b");
        _saidBefore.RemoveWhere(line => named.IsMatch(line));
    }

    /// <summary>
    /// What a review row says that a refused merge could turn on: the pull request it names, the
    /// head it is at, and the board's own merge judgement. A refusal remembered against one of these
    /// is reported again as soon as any of them changes.
    /// </summary>
    private static string RowOf(ReviewCheckDto issue) =>
        string.Join('\n', issue.PullRequestUrl, issue.PullRequestHeadSha, issue.MergeWork?.Kind, issue.MergeWork?.Sentence);

    /// <summary>
    /// A <c>409</c> from the merged route is walked on the first time: the row
    /// moved between the read and the write. The same sentence for the same
    /// row on the next tick is a refusal that is not going away, and is said -
    /// through the train's said-once dedupe, so while it lasts it is one line.
    /// </summary>
    private void NoteWalkOn(Action<string> complain, string key, string? sentence)
    {
        if (sentence is not { Length: > 0 }) return;
        _walking[key] = sentence;
        if (_walkedOn.TryGetValue(key, out var before) && string.Equals(before, sentence, StringComparison.Ordinal))
            complain($"hatch: {key} - the board would not take the merge - {sentence}");
    }

    /// <summary>
    /// A list of driven projects the board has not confirmed within its bound drives nothing (see
    /// <see cref="ReadoutState.Drives"/>), and the terminal says so once, naming the projects. The line
    /// carries the bound and not the time since, so the train's said-once rule keeps it to one line.
    /// When the board names a project for this runner again, one line says it drives again.
    /// </summary>
    private void SayAgedOut(Runtime runtime, Action<string> complain)
    {
        if (runtime.Readout.DrivesAgedOut)
        {
            _agedOut = true;
            var projects = string.Join(", ", runtime.Readout.DrivenProjects.Order(StringComparer.Ordinal));
            complain($"hatch: the board has not confirmed this runner drives {projects} in "
                + $"{(int)runtime.Readout.DriveBound.TotalSeconds} seconds - this runner has stopped driving "
                + (runtime.Readout.DrivenProjects.Count == 1 ? "it" : "them"));
        }
        else if (_agedOut && runtime.Readout.DrivenProjects is { Count: > 0 } named)
        {
            _agedOut = false;
            runtime.Say.Line($"hatch: the board names {string.Join(", ", named.Order(StringComparer.Ordinal))} for this runner again - it drives again");
        }
    }

    private async Task TickCoreAsync(Runtime runtime, Action<string> complain, CancellationToken ct)
    {
        IReadOnlyList<ReviewCheckDto> review;
        try
        {
            review = await runtime.QuietBoard.ReviewAsync(runtime.Checkouts, ct);
        }
        catch (HatchException e)
        {
            complain($"hatch: could not read what is in review to check - {e.Message}");
            return;
        }

        // The head's row goes first in every half below: a stable sort, so a
        // board that returns rows in rank order still reads that way among
        // the rest.
        review = [.. review.OrderBy(i => i.MergeWork?.IsHead == true ? 0 : 1)];

        SayToldNothing(runtime, complain, review);

        // The pull request half, independent of the merge and update halves
        // below it: keyed on the issue rather than the checkout, since
        // PullRequestUrl is one field on one issue however many repositories
        // its project binds.
        var lists = new Dictionary<string, PullRequestListAnswer>();
        var answers = new Dictionary<string, PullRequestAnswer>();
        await ReadPullRequestsAsync(runtime, complain, review, lists, answers, ct);

        // A pull request recorded on the wrong ticket is put right before the filer looks, so the filer's own
        // live check finds it recorded and never files it as an outsider. Only the project's driver does it.
        await RepairPullRequestsAsync(runtime, complain, review, lists, ct);

        // A pull request left waiting on its ticket is opened, or - where one is already open from its branch -
        // recorded, before the filer looks, for the same reason. Only the project's driver does it.
        await OpenWaitingPullRequestsAsync(runtime, complain, review, lists, ct);

        // Right after it, so the list it read is the list this one files from: one read of a
        // path a tick. Only the project's driver files, and nothing here throws out of the tick.
        await FileOutsidePullRequestsAsync(runtime, complain, review, lists, ct);

        // Before the merge half, and on this clock rather than the poll's: the
        // poll waits on a runner between sessions, and a head whose build
        // passed a moment ago should not wait for one. It reads the forge and
        // writes the board and touches no git but, rarely, one fetch of origin's refs (a waiting pull request
        // whose branch moved on), which moves no branch and no tree, so it never overlaps a session's work.
        await ReadBuildsAsync(runtime, complain, review, answers, ct);

        // Before the merge half, so an empty pull request is closed and not merged. The list is stale for a
        // row this declares - the board has moved it - so no later half sees it.
        var emptied = await CloseEmptyAsync(runtime, complain, review, answers, ct);
        if (emptied.Count > 0) review = [.. review.Where(i => !emptied.Contains(i.Key))];

        // A finished ticket's empty pull request is closed too. Its own read and its own failure: it touches
        // no row of the review list, so nothing after it depends on it.
        await CloseEmptyFinishedAsync(runtime, complain, lists, ct);

        await MergeApprovedAsync(runtime, complain, review, ct);

        await UpdateApprovedAsync(runtime, complain, review, ct);

        // Ordered after the two halves above rather than before them for no
        // reason that matters: unlike those two, this one writes to nothing
        // but the board, and the board's own route re-judges the issue's
        // stored merge and build checks itself - so a row this tick read as
        // pushback a moment ago that the board no longer agrees with costs
        // one 409, walked on the same way Board.PushbackAsync documents, and
        // never a wrong move either way.
        await PushbackApprovedAsync(runtime, complain, review, ct);

        // The approve half: a pre-approved row the board marked as a clear approve hop
        // goes into the merges column now, rather than when a runner between two
        // sessions comes by. It writes to nothing but the board, whose hop route
        // judges the row again, so a row that stopped being clear costs one 409.
        await ApproveClearAsync(runtime, complain, review, ct);

        // Last, and for the same reason: it writes to nothing but the board,
        // whose route re-judges the row itself.
        await CarryLandedAsync(runtime, complain, review, ct);

        // After every merge step, so a look at the forge's finished runs never delays a merge. It reads the
        // forge and writes the board, and touches no git and no tree.
        await ReportSecondTriesAsync(runtime, complain, ct);
    }

    /// <summary>
    /// A loop that has been told, by a heartbeat, that it drives no project,
    /// while the merge column holds work in a repository it has a checkout of.
    /// It still reports a merge made by hand and merges nothing itself, and
    /// nothing else says so. Keyed on the projects and not the issues, so a
    /// row arriving does not say it again; a loop not yet told anything says
    /// nothing, since the train starts before the first beat.
    /// </summary>
    private static void SayToldNothing(Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review)
    {
        if (!runtime.Readout.DrivesTold || runtime.Readout.DrivenProjects.Count > 0) return;

        var projects = review
            .Where(i => i.MergeWork is not null
                && Checkouts.ToPoll(i.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch).Any())
            .Select(i => i.ProjectKey)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (projects.Count == 0) return;

        complain($"hatch: the board says this runner drives no merge train, while the merge column holds work for "
            + $"{string.Join(", ", projects)} - it reports merges made by hand and merges nothing itself");
    }

    /// <summary>
    /// The pull request half: for every issue in review that carries a
    /// <c>pullRequestUrl</c>, ask <c>gh</c> what it reads - from one list of the
    /// checkout's open pull requests, or, for a row the list does not account
    /// for, from a read of that pull request alone - and, on <c>merged</c>,
    /// advance the issue; on <c>open</c>, put the forge's head, merge state and
    /// review decision on the board where they differ from what it holds (see
    /// <see cref="PutPullRequestStateAsync"/>). There is no stored verdict and no
    /// window logic like <see cref="Poll.NoneWindow"/> - an open pull request is
    /// asked about every interval by design, and a merged one stops appearing in
    /// <c>/api/work/review</c> at all, so nothing asks again.
    /// </summary>
    /// <remarks>
    /// Keyed on the issue and not the checkout, unlike Poll's own merge-check,
    /// build-check and trunk halves: a merge or build verdict is per repository,
    /// but a pull request url is one field on one issue however many
    /// repositories its project binds - so the checkout is only somewhere for
    /// <c>gh</c> to run, taken as the first one <see cref="Checkouts.ToPoll"/>
    /// yields for the issue (<c>gh pr view</c> resolves the repository from the
    /// url itself, so any checkout reads a pull request in any repository; the
    /// halves that act on it use <see cref="Checkouts.ForPullRequest"/>). The list is per checkout too: asked at most once a
    /// tick, by the first row that resolves to the path, and kept for the rest.
    /// A row is accounted for by it when its url is listed with a merge state
    /// that is not <see cref="MergeStates.Unknown"/>; any other row - absent
    /// because merged, closed, past the list's limit or in another repository,
    /// or listed before the forge had computed its mergeability - falls back to
    /// the read of its own. <c>failed</c> is the per-checkout dedupe the other
    /// halves get for free by being grouped by checkout already: the first
    /// failing <c>gh</c> call for a path adds it, and every later issue on that
    /// path is skipped silently for the rest of this tick. The outer try/catch
    /// keeps anything unanticipated here from propagating into
    /// <see cref="TickAsync"/> and aborting the halves that run after it.
    /// A merge-column row (<c>MergeWork</c> not null) is read on every runner
    /// but acted on, past a <c>merged</c> read, only where this runner drives
    /// its project: a merge somebody already made needs read access alone, so
    /// any runner reports it - branch on origin or not - while the closed
    /// record and the open put stay the driver's.
    /// </remarks>
    private async Task ReadPullRequestsAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        Dictionary<string, PullRequestListAnswer> lists, Dictionary<string, PullRequestAnswer> answers, CancellationToken ct)
    {
        var failed = new HashSet<string>();
        var readNow = new HashSet<string>();

        // A remembered refusal goes with its row: an issue that has left review is forgotten.
        foreach (var gone in _refusedMerge.Keys.Where(k => !review.Any(r => r.Key == k)).ToList())
            _refusedMerge.Remove(gone);

        try
        {
            foreach (var issue in review)
            {
                if (issue.PullRequestUrl is not { Length: > 0 } url) continue;
                var driven = issue.MergeWork is null || runtime.Readout.Drives(issue.ProjectKey);
                ct.ThrowIfCancellationRequested();

                var where = Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch)
                    .FirstOrDefault();
                if (where is null)
                {
                    // The board listed this row for a checkout this runner holds, so
                    // the two disagree about which: said, since nothing else is.
                    complain($"hatch: {issue.Key} - no checkout here matches its repository, so its pull request is not read");
                    continue;
                }

                if (failed.Contains(where.Path)) continue;

                // A project this runner does not drive is read once per ReviewInterval, not every tick;
                // readNow keeps a second row of the same project, in the tick that reads it, from being skipped.
                var project = issue.ProjectKey;
                if (!runtime.Readout.Drives(project) && !readNow.Contains(project))
                {
                    var at = runtime.Clock.GetUtcNow();
                    if (_projectReadAt.TryGetValue(project, out var last) && at - last < ReviewInterval) continue;
                    _projectReadAt[project] = at; // before the read, so a read that fails waits too
                    readNow.Add(project);
                }

                var name = Path.GetFileName(where.Path.TrimEnd('/', '\\'));
                var forge = runtime.Forge(where.Path, where.Canonical);

                if (!lists.TryGetValue(where.Path, out var list))
                    lists[where.Path] = list = await forge.ReadOpenPullRequestsAsync(ct);

                if (list.Open is null)
                {
                    failed.Add(where.Path);
                    if (list.Why is { } listWhy) complain($"hatch: could not read pull requests in {name} - {listWhy}");
                    continue;
                }

                // A row the list does not hold, or holds with a merge state the forge had not yet
                // computed, is read on its own: absence cannot tell merged from closed from past
                // the limit, and only pr view can.
                var answer = list.Find(url) is { MergeState: not MergeStates.Unknown } listed
                    ? listed
                    : await forge.ReadPullRequestAsync(url, ct);
                if (answer.State is not { } state)
                {
                    failed.Add(where.Path);
                    if (answer.Why is { } why) complain($"hatch: could not read pull requests in {name} - {why}");
                    continue;
                }

                answers[issue.Key] = answer;

                // Reporting a merge somebody already made is every runner's; the closed record and
                // the open put are the elected driver's alone.
                if (!driven && state != PullRequestStates.Merged) continue;

                if (issue.MergeWork is not null && state == PullRequestStates.Closed)
                {
                    (IssueDto? Issue, string? WalkOn) closed;
                    try
                    {
                        closed = await runtime.QuietBoard.ClosedAsync(
                            issue.Key, new PullRequestClosedRequest(url, runtime.RunnerName), ct);
                    }
                    catch (HatchException e)
                    {
                        complain($"hatch: {issue.Key} - the board would not take the closed pull request - {e.Message}");
                        continue;
                    }

                    if (closed.WalkOn is null && _seenClosed.Add(issue.Key))
                    {
                        await runtime.QuietBoard.CommentAsync(
                            issue.Key, "Its pull request was closed without merging.", ct);
                    }

                    continue;
                }

                if (state == PullRequestStates.Open)
                {
                    await PutPullRequestStateAsync(runtime, complain, issue, url, answer, ct);
                    continue;
                }

                if (state != PullRequestStates.Merged) continue;

                // A refusal that stands is not reported again until its row changes or the interval
                // passes. Carried into this tick's walk-ons all the same, so the line saying so stays
                // one line while it lasts rather than lapsing on the ticks that skip.
                var row = RowOf(issue);
                var now = runtime.Clock.GetUtcNow();
                if (_refusedMerge.TryGetValue(issue.Key, out var refused)
                    && refused.Row == row && now - refused.At < ReviewInterval)
                {
                    NoteWalkOn(complain, issue.Key, refused.Sentence);
                    continue;
                }

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    result = await runtime.QuietBoard.MergedAsync(
                        issue.Key, new PullRequestMergedRequest(url, runtime.RunnerName, Body: answer.Body), ct);
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not take the merge - {e.Message}");
                    continue;
                }

                if (result.WalkOn is not null)
                {
                    // The first 409 is a race and is asked again next tick, as it always was. The same
                    // sentence a second time running is a refusal, and is remembered.
                    if (_walkedOn.TryGetValue(issue.Key, out var before) && string.Equals(before, result.WalkOn, StringComparison.Ordinal))
                        _refusedMerge[issue.Key] = (row, result.WalkOn, now);
                    NoteWalkOn(complain, issue.Key, result.WalkOn);
                    continue;
                }

                _refusedMerge.Remove(issue.Key);

                var to = await ResolvedColumnNameAsync(runtime, result.Issue!.StatusId, ct);
                runtime.Say.Line($"hatch: {PullRequestWords(issue.Key, to)}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not read pull requests - {e.Message}");
        }
    }

    /// <summary>
    /// The misplaced pull request half: an issue in review with none recorded gets the one its branch has,
    /// even off another ticket a key recorded it on - see <see cref="PullRequestRepair"/>. The outer
    /// try/catch keeps anything unanticipated here from propagating into <see cref="TickAsync"/> and
    /// aborting the halves that run after it.
    /// </summary>
    private async Task RepairPullRequestsAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        Dictionary<string, PullRequestListAnswer> lists, CancellationToken ct)
    {
        try
        {
            await _repair.RepairAsync(runtime, complain, review, lists, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not put misplaced pull requests right - {e.Message}");
        }
    }

    /// <summary>
    /// The waiting pull request half: an issue in review whose pull request was written and left waiting is
    /// opened by the project's driver - see <see cref="WaitingPullRequestOpener"/>. The outer try/catch
    /// keeps anything unanticipated here from propagating into <see cref="TickAsync"/> and aborting the
    /// halves that run after it.
    /// </summary>
    private async Task OpenWaitingPullRequestsAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        Dictionary<string, PullRequestListAnswer> lists, CancellationToken ct)
    {
        try
        {
            await _opener.OpenAsync(runtime, complain, review, lists, _repair, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not open waiting pull requests - {e.Message}");
        }
    }

    /// <summary>
    /// The outside pull request half: an open pull request on a repository this runner drives that no
    /// issue records is filed as an issue in review - see <see cref="OutsideFiler"/>. The outer try/catch
    /// keeps anything unanticipated here from propagating into <see cref="TickAsync"/> and aborting the
    /// halves that run after it.
    /// </summary>
    private async Task FileOutsidePullRequestsAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        Dictionary<string, PullRequestListAnswer> lists, CancellationToken ct)
    {
        try
        {
            await _filer.FileAsync(runtime, complain, review, lists, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not file outside pull requests - {e.Message}");
        }
    }

    /// <summary>
    /// The second-try half: the finished runs of a repository this runner drives are read for the tests that
    /// passed only on a second try, and the board is told - see <see cref="SecondTrySweep"/>. The outer
    /// try/catch keeps anything unanticipated here from ending the tick.
    /// </summary>
    private async Task ReportSecondTriesAsync(Runtime runtime, Action<string> complain, CancellationToken ct)
    {
        try
        {
            await _secondTries.SweepAsync(runtime, complain, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not report tests that needed a second try - {e.Message}");
        }
    }

    /// <summary>
    /// Tell the board what the forge says of an open pull request, when that is
    /// news: all three of the answer's head, merge state and review decision
    /// read, and any of them different from what <paramref name="issue"/> holds.
    /// An answer that did not read all three (a failed read, a fake that says
    /// nothing) writes nothing, and an identical one writes nothing either, so a
    /// quiet pull request costs no call after the first.
    /// </summary>
    /// <remarks>
    /// A <c>404</c> is a board that predates the route: said once (the caller
    /// de-duplicates across ticks) and asked again next tick. A <c>409</c> is
    /// the row having moved between the read and the write, and is walked on
    /// silently the way <see cref="Board.MergedAsync"/> treats it.
    /// </remarks>
    private static async Task PutPullRequestStateAsync(
        Runtime runtime, Action<string> complain, ReviewCheckDto issue, string url, PullRequestAnswer answer,
        CancellationToken ct)
    {
        if (answer.HeadSha is not { } sha || answer.MergeState is not { } merge
            || answer.ReviewDecision is not { } review) return;

        // The pull request is the pointer to the issue's change, so the branch it comes
        // from is kept beside its state. News only while the board holds none: the head
        // branch of a pull request does not change, and a blank is never sent.
        var headBranch = answer.HeadBranch is { Length: > 0 } read && !string.IsNullOrWhiteSpace(read) ? read : null;
        var branchIsNews = headBranch is not null && issue.Branch is not { Length: > 0 };

        if (!branchIsNews
            && string.Equals(sha, issue.PullRequestHeadSha, StringComparison.Ordinal)
            && string.Equals(merge, issue.PullRequestMergeState, StringComparison.Ordinal)
            && string.Equals(review, issue.PullRequestReviewDecision, StringComparison.Ordinal)) return;

        try
        {
            await runtime.QuietBoard.PullRequestStateAsync(
                issue.Key, new PullRequestStateRequest(url, sha, merge, review, runtime.RunnerName, headBranch), ct);
        }
        catch (HatchException e) when (e.Status == HttpStatusCode.NotFound)
        {
            complain($"hatch: {issue.Key} - the board does not know pull request state yet - it will be asked again next tick");
        }
        catch (HatchException e) when (e.Status == HttpStatusCode.Conflict)
        {
            // The row changed between the read and the write.
        }
        catch (HatchException e)
        {
            complain($"hatch: {issue.Key} - the board would not take the pull request's state - {e.Message}");
        }
    }

    /// <summary>
    /// The build half: for the head of the merge train, read the build on the tip its clean merge
    /// check names, and for a row in the review column the build on its pull request's head, and put
    /// each on the board unless something already vouches for that sha. The head is read of any
    /// <see cref="WorkKinds"/>, since a head judged <see cref="WorkKinds.Hold"/> while its build is
    /// pending is the whole point; a review row is one in neither the merges column nor a trunk
    /// landing, so a ticket in review gets its build onto the board while every runner is in a session.
    /// </summary>
    /// <remarks>
    /// The poll reads the same builds, but only between sessions, and it is the
    /// half that reads git; this one needs none. The head's sha is the one its own clean merge check
    /// names. A review row's is <see cref="ReviewCheckDto.PullRequestHeadSha"/>, which the pull
    /// request half keeps current every tick - the clean check's sha is written by the poll, which
    /// does not run in a session, so it is missing or stale in the very case this exists for. A row
    /// without that sha is skipped, and the pull request half supplies it within a tick. So is a
    /// review row whose pull request this tick read as closed: a closed one keeps the head it had, so
    /// the poll's read at the branch tip stands alone. A verdict that concluded
    /// (see <see cref="Poll.Concluded"/>) is remembered per sha in <c>_seenBuild</c>
    /// and not asked again. A <c>pending</c> one, a <c>none</c> inside <see cref="Poll.NoneWindow"/>
    /// and one the board refused are asked again every tick for the head, and no more often than
    /// <see cref="ReviewInterval"/> for a review row. <c>failed</c> is the same per-checkout dedupe
    /// <see cref="ReadPullRequestsAsync"/> keeps, and the outer try/catch keeps anything
    /// unanticipated here from propagating into <see cref="TickAsync"/> and aborting the halves
    /// that run after it.
    /// </remarks>
    private async Task ReadBuildsAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        IReadOnlyDictionary<string, PullRequestAnswer> answers, CancellationToken ct)
    {
        var failed = new HashSet<string>();
        try
        {
            foreach (var issue in review)
            {
                var head = issue.MergeWork?.IsHead == true;
                var inReview = issue.MergeWork is null && issue.LandingWork is null;
                if (!head && !inReview) continue;
                if (!runtime.Readout.Drives(issue.ProjectKey)) continue;
                if (issue.PullRequestUrl is not { Length: > 0 } url) continue;
                if (!head && answers.TryGetValue(issue.Key, out var pr) && pr.State == PullRequestStates.Closed) continue;
                ct.ThrowIfCancellationRequested();

                var where = Checkouts.ForPullRequest(url, issue.Repositories,
                    Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch));
                if (where is null || where.Remote is null || failed.Contains(where.Path)) continue;

                string branch, sha;
                if (head)
                {
                    var clean = issue.MergeChecks
                        .FirstOrDefault(c => c.Canonical == where.Canonical && c.Verdict == MergeVerdicts.Clean);
                    if (clean is not { Branch: { } cleanBranch, BranchSha: { } cleanSha }) continue;
                    (branch, sha) = (cleanBranch, cleanSha);
                }
                else
                {
                    var named = issue.Branch is { Length: > 0 } b
                        ? b
                        : issue.MergeChecks.FirstOrDefault(c => c.Canonical == where.Canonical && c.Branch is { Length: > 0 })?.Branch;
                    if (issue.PullRequestHeadSha is not { Length: > 0 } headSha || named is null) continue;
                    (branch, sha) = (named, headSha);
                }

                var key = (where.Path, issue.Key);
                if (_seenBuild.TryGetValue(key, out var seen) && seen == sha) continue;

                var stored = issue.BuildChecks?.FirstOrDefault(c => c.Canonical == where.Canonical);
                if (Poll.VouchesBuild(stored, sha))
                {
                    _seenBuild[key] = sha;
                    continue;
                }

                if (!head)
                {
                    var now = runtime.Clock.GetUtcNow();
                    if (_reviewAskedAt.TryGetValue(key, out var asked) && asked.Sha == sha && now - asked.At < ReviewInterval) continue;

                    // Before the read, so a read that fails or a put the board refuses waits the interval too.
                    _reviewAskedAt[key] = (sha, now);
                }

                var answer = await runtime.Forge(where.Path, where.Canonical).ReadAsync(sha, ct);
                if (answer.Read is not { } read)
                {
                    failed.Add(where.Path);
                    // The same words as the poll's, so a cause both share reads as one line.
                    var name = Path.GetFileName(where.Path.TrimEnd('/', '\\'));
                    if (answer.Why is { } why) complain($"hatch: could not read builds in {name} - {why}");
                    continue;
                }

                BuildCheckDto? kept;
                try
                {
                    kept = await runtime.QuietBoard.BuildCheckAsync(
                        issue.Key,
                        new BuildCheckRequest(
                            where.Remote, branch, sha, read.Verdict,
                            read.Failing.Select(f => new FailingCheckDto(f.Name, f.Url)).ToList(),
                            runtime.RunnerName),
                        ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a verdict the board refused is asked again.
                    complain($"hatch: {issue.Key} - the board would not take the build on its branch - {e.Message}");
                    continue;
                }

                // What the board says it now holds, which is what says when it
                // first heard about the sha. A board that answered nothing has
                // only what was read: a none is asked about again.
                var concluded = kept is not null
                    ? Poll.Concluded(kept)
                    : read.Verdict is BuildVerdicts.Passed or BuildVerdicts.Failed;
                if (concluded) _seenBuild[key] = sha;

                if (stored is null || stored.Sha != sha || stored.Verdict != read.Verdict)
                    runtime.Say.Line($"hatch: {Poll.BuildWords(issue.Key, sha, read)}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not read builds - {e.Message}");
        }
    }

    private const string NoCheckoutCause = "no checkout";
    private const string NoCleanCheckCause = "no clean check";
    private const string PullRequestReadFailedCause = "pull request read failed";

    private const string NoCheckoutSentence =
        "No checkout here matches its repository, so its pull request is not read.";

    private static string NoCleanCheckSentence(string name) => $"There is no clean merge check for {name} yet to act on.";

    private static string PullRequestReadFailedSentence(string name, string? why) =>
        why is { Length: > 0 }
            ? $"Could not read its pull request in {name} - {why}."
            : $"Could not read its pull request in {name}.";

    /// <summary>
    /// Comments <paramref name="sentence"/> on <paramref name="issue"/>, once per
    /// <paramref name="cause"/> and head sha (<see cref="ReviewCheckDto.PullRequestHeadSha"/>) -
    /// the same shape <see cref="_seenMergeRefusal"/> dedupes "gh would not merge" on, but keyed
    /// by cause and issue rather than checkout, since <see cref="NoCheckoutCause"/> is read before
    /// any checkout resolves for the issue at all.
    /// </summary>
    private async Task SilentSkipAsync(Runtime runtime, string cause, ReviewCheckDto issue, string sentence, CancellationToken ct)
    {
        var sha = issue.PullRequestHeadSha ?? "unknown";
        var key = (cause, issue.Key);
        if (_seenSilentSkip.TryGetValue(key, out var seen) && seen == sha) return;
        _seenSilentSkip[key] = sha;
        await runtime.QuietBoard.CommentAsync(issue.Key, sentence, ct);
    }

    /// <summary>
    /// The merge half: for every issue in the merges column the judge marked
    /// <see cref="WorkKinds.Merge"/>, merge its pull request and advance it -
    /// <see cref="WorkKinds.Update"/> and <see cref="WorkKinds.Hold"/> rows, and
    /// every row in the review column (<c>MergeWork</c> null), are left for
    /// whatever else acts on them and not asked about here at all.
    /// </summary>
    /// <remarks>
    /// Keyed on the issue, the same as <see cref="ReadPullRequestsAsync"/> and
    /// for the same reason - a pull request url is one field on one issue
    /// however many repositories its project binds. <c>judgedSha</c> is read
    /// from the resolved checkout's own clean verdict rather than any bound
    /// repository's, since the pull request lives in exactly one of them: the
    /// one its url names, which <see cref="Checkouts.ForPullRequest"/> resolved
    /// <c>where</c> to - null, and a skip, on a runner that holds no checkout
    /// of it. <c>failed</c> is the same per-checkout dedupe
    /// <see cref="ReadPullRequestsAsync"/> keeps, and <c>_seenMergeRefusal</c>
    /// is the same idea again, remembered across intervals rather than within
    /// one: a head that has moved, or a merge <c>gh</c> refused, is reported
    /// once per sha and not every interval - "never a retry storm". The outer
    /// try/catch keeps anything unanticipated here from propagating into
    /// <see cref="TickAsync"/> and aborting the halves that run after it.
    /// </remarks>
    private async Task MergeApprovedAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review, CancellationToken ct)
    {
        var failed = new Dictionary<string, string?>();
        try
        {
            foreach (var issue in review)
            {
                if (issue.MergeWork?.Kind != WorkKinds.Merge || issue.MergeWork?.IsHead != true
                    || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                if (issue.PullRequestUrl is not { Length: > 0 } url) continue;
                ct.ThrowIfCancellationRequested();

                var where = Checkouts.ForPullRequest(url, issue.Repositories,
                    Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch));
                if (where is null)
                {
                    await SilentSkipAsync(runtime, NoCheckoutCause, issue, NoCheckoutSentence, ct);
                    continue;
                }

                var name = Path.GetFileName(where.Path.TrimEnd('/', '\\'));
                if (failed.TryGetValue(where.Path, out var priorWhy))
                {
                    await SilentSkipAsync(
                        runtime, PullRequestReadFailedCause, issue, PullRequestReadFailedSentence(name, priorWhy), ct);
                    continue;
                }

                var judgedCheck = issue.MergeChecks
                    .FirstOrDefault(c => c.Canonical == where.Canonical && c.Verdict == MergeVerdicts.Clean);
                var judgedSha = judgedCheck?.BranchSha;
                if (judgedSha is null)
                {
                    await SilentSkipAsync(runtime, NoCleanCheckCause, issue, NoCleanCheckSentence(name), ct);
                    continue;
                }

                var pr = await runtime.Forge(where.Path, where.Canonical).ReadPullRequestAsync(url, ct);
                if (pr.State is not { } state)
                {
                    failed[where.Path] = pr.Why;
                    if (pr.Why is { } why) complain($"hatch: could not read pull requests in {name} - {why}");
                    await SilentSkipAsync(
                        runtime, PullRequestReadFailedCause, issue, PullRequestReadFailedSentence(name, pr.Why), ct);
                    continue;
                }

                if (state == PullRequestStates.Closed) continue;

                // Merging it would add nothing to the trunk. CloseEmptyAsync clears it where the board agrees;
                // where it cannot, this says why the row stands.
                if (state == PullRequestStates.Open && pr.ChangedFiles == 0)
                {
                    await SilentSkipAsync(runtime, EmptyPullRequestCause, issue, EmptyPullRequestSentence, ct);
                    continue;
                }

                // Remembered at the branch's sha and the trunk's the verdict was read against: a project
                // that merges a branch without bringing it current (UpdateBeforeMerge off) keeps the same
                // branch sha while the trunk moves under it, and a refusal at one trunk - a conflict the
                // poll had not seen yet - is asked again once the poll has judged it clean at the next.
                var dedupeKey = (where.Path, issue.Key);
                var judgedAt = $"{judgedSha}@{judgedCheck!.TrunkSha}";
                var alreadySeen = _seenMergeRefusal.TryGetValue(dedupeKey, out var seenAt) && seenAt == judgedAt;

                if (state != PullRequestStates.Open || pr.HeadSha != judgedSha)
                {
                    if (alreadySeen) continue;
                    _seenMergeRefusal[dedupeKey] = judgedAt;
                    await runtime.QuietBoard.CommentAsync(
                        issue.Key,
                        $"Its pull request's head is now {pr.HeadSha ?? "unknown"}, not the {judgedSha} this "
                        + "runner approved to merge - skipping until a fresh verdict says it is clean again.",
                        ct);
                    continue;
                }

                // The same dedupe as above, now stopping the gh pr merge call
                // itself and not only the comment about it: a refusal on this
                // sha is asked about once, not every interval.
                if (alreadySeen) continue;

                var merge = await runtime.Forge(where.Path, where.Canonical).MergeAsync(url, judgedSha, ct);
                if (!merge.Merged)
                {
                    _seenMergeRefusal[dedupeKey] = judgedAt;
                    await runtime.QuietBoard.CommentAsync(issue.Key, $"gh would not merge its pull request - {merge.Why}", ct);
                    continue;
                }

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    result = await runtime.QuietBoard.MergedAsync(
                        issue.Key, new PullRequestMergedRequest(url, runtime.RunnerName, MadeMerge: true, Body: pr.Body), ct);
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not take the merge - {e.Message}");
                    continue;
                }

                if (result.WalkOn is not null)
                {
                    NoteWalkOn(complain, issue.Key, result.WalkOn);
                    continue;
                }

                await runtime.QuietBoard.CommentAsync(
                    issue.Key, $"Merged its pull request at {judgedSha}, as {runtime.RunnerName}.", ct);

                var to = await ResolvedColumnNameAsync(runtime, result.Issue!.StatusId, ct);
                runtime.Say.Line($"hatch: {PullRequestWords(issue.Key, to)}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not merge approved pull requests - {e.Message}");
        }
    }

    private const string EmptyPullRequestCause = "empty pull request";

    private const string EmptyPullRequestSentence = "Its pull request changes no files, so no runner merges it.";

    /// <summary>
    /// Finishes a ticket whose pull request has nothing to merge: an open one that changes no files is
    /// declared to the board and then closed, its branch kept, and one already closed unmerged, whose
    /// branch adds nothing to the trunk, is declared. Only the project's driver does it. Returns the keys
    /// declared.
    /// </summary>
    /// <remarks>
    /// The stored merge check is only where a row is picked from, and <c>clean</c> is picked as well as
    /// <c>none</c>: the check written after bringing a branch current says <c>clean</c> of a branch that
    /// adds nothing, and the poll trusts it. So the forge must say 0 changed files, at the head the check
    /// read, and then git must say <c>none</c> in every checkout this runner holds of the project, after a
    /// fetch. Anything that cannot be read leaves the row as it is. A row is tried at most once a
    /// <see cref="ReviewInterval"/> at one head, and not again once declared, whether the forge closed the
    /// pull request or would not.
    /// <para>A closed pull request keeps the head and the file count it had when it closed, so neither is
    /// read: git is the whole answer. Its row is picked only on a stored <c>none</c>, so a branch that
    /// still holds work costs no fetch, and only while the board says it is not declared, since a closed
    /// pull request never changes and the board answers a second declaration as it did the first. A board
    /// that does not say is left alone.</para>
    /// </remarks>
    private async Task<IReadOnlySet<string>> CloseEmptyAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review,
        IReadOnlyDictionary<string, PullRequestAnswer> answers, CancellationToken ct)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var issue in review)
            {
                if (issue.PullRequestUrl is not { Length: > 0 } url
                    || issue.Landing == Landings.Trunk
                    || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                ct.ThrowIfCancellationRequested();

                var held = Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch);
                var where = Checkouts.ForPullRequest(url, issue.Repositories, held);
                if (where?.Remote is null) continue;

                if (StoredCheck(issue, where) is not { BranchSha: { } sha } check) continue;
                if (!answers.TryGetValue(issue.Key, out var answer)) continue;

                var alreadyClosed = answer.State == PullRequestStates.Closed;
                if (alreadyClosed
                    ? check.Verdict != MergeVerdicts.None || issue.NoCodeDeclared != false || !IsClosedUnmerged(answer)
                    : check.Verdict is not (MergeVerdicts.None or MergeVerdicts.Clean) || !IsEmptyAt(answer, sha)) continue;

                var key = (where.Path, issue.Key);
                if (_emptyDeclared.TryGetValue(key, out var done) && done == sha) continue;

                var now = runtime.Clock.GetUtcNow();
                if (_emptyTried.TryGetValue(key, out var tried) && tried.Sha == sha && now - tried.At < ReviewInterval) continue;
                _emptyTried[key] = (sha, now);

                var forge = runtime.Forge(where.Path, where.Canonical);
                if (await ConfirmEmptyAsync(runtime, issue.Key, held, where, issue.Branch ?? answer.HeadBranch, answer, sha, forge, url, ct)
                        is not { } found) continue;

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    // Written first, so the board holds the row instead of merging it, whatever follows.
                    foreach (var (one, verdict) in found)
                    {
                        if (one.Remote is not { } remote) continue;
                        if (StoredCheck(issue, one) is { } stored && stored.Verdict == verdict.Kind
                            && stored.Branch == verdict.Branch && stored.BranchSha == verdict.BranchSha) continue;
                        await runtime.QuietBoard.MergeCheckAsync(
                            issue.Key, verdict.ToRequest(remote, runtime.RunnerName), ct);
                    }

                    result = await runtime.QuietBoard.EmptiedAsync(
                        issue.Key, new PullRequestEmptiedRequest(url, sha, runtime.RunnerName, alreadyClosed), ct);
                }
                catch (HatchException e) when (e.Status == HttpStatusCode.NotFound)
                {
                    if (!_saidNoEmptiedRoute)
                        runtime.Say.Complain($"hatch: {issue.Key} - the board cannot finish an empty pull request's ticket yet, so it is left open");
                    _saidNoEmptiedRoute = true;
                    continue;
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not finish its empty pull request - {e.Message}");
                    continue;
                }

                // A 409, or nothing back: the row is not one the board will finish.
                if (result.Issue is null) continue;
                declared.Add(issue.Key);

                if (alreadyClosed)
                {
                    _emptyDeclared[key] = sha;
                    await runtime.QuietBoard.CommentAsync(
                        issue.Key,
                        $"Its pull request was closed without merging and its branch adds nothing to {check.Trunk}, "
                        + "so this ticket is finished with no code. The branch is kept.",
                        ct);
                    runtime.Say.Line($"hatch: {issue.Key} pull request was closed unmerged and its branch adds nothing - finished with no code");
                    continue;
                }

                var closed = await forge.CloseAsync(url, ct);
                _emptyDeclared[key] = sha;

                if (closed.Closed)
                {
                    var link = $"[{issue.Key}]({runtime.QuietBoard.Client.Origin}/issues/{issue.Key})";
                    var said = await forge.CommentAsync(
                        url,
                        $"{link}: this pull request changes no files, so there is nothing to merge. "
                        + "The ticket is finished with no code. The branch is kept.",
                        ct);
                    if (!said.Commented) complain($"hatch: {issue.Key} - could not comment on its closed pull request - {said.Why}");
                }

                await runtime.QuietBoard.CommentAsync(
                    issue.Key,
                    closed.Closed
                        ? $"Its pull request changed no files, so this ticket is finished with no code. {runtime.RunnerName} closed the pull request and kept its branch."
                        : $"Its pull request changes no files, so this ticket is finished with no code. The forge would not close the pull request - {closed.Why}.",
                    ct);
                runtime.Say.Line($"hatch: {issue.Key} pull request changes no files - finished with no code, "
                    + (closed.Closed ? "and closed" : $"but the forge would not close it - {closed.Why}"));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not close empty pull requests - {e.Message}");
        }

        return declared;
    }

    /// <summary>
    /// The checks made before a pull request with nothing to merge is closed or its ticket declared. Asked of git
    /// again, in every checkout the runner holds of the project, after a fetch, since a branch in a second
    /// repository may still hold work: each must say <c>none</c>, and the pull request's own branch, which
    /// need not be named for the key, must stand at <paramref name="sha"/>. Then the forge is asked a
    /// second time and must still say what <paramref name="answer"/> did: closed unmerged, or open, empty
    /// and at <paramref name="sha"/>. Null where anything cannot be read or does not agree; otherwise what
    /// git said, per checkout.
    /// </summary>
    private async Task<List<(Checkouts.Polled Checkout, Verdict Verdict)>?> ConfirmEmptyAsync(
        Runtime runtime, string key, IReadOnlyList<Checkouts.Polled> held, Checkouts.Polled where,
        string? recordedBranch, PullRequestAnswer answer, string sha, IForge forge, string url, CancellationToken ct)
    {
        var found = new List<(Checkouts.Polled Checkout, Verdict Verdict)>();
        foreach (var one in held)
        {
            var workspace = runtime.Workspace(one.Path, one.BaseBranch);
            if (!workspace.Fetch() || workspace.Check(key) is not { Kind: MergeVerdicts.None } verdict) break;

            if (one.Path == where.Path)
            {
                if (workspace.Check(key, recordedBranch: recordedBranch)
                        is not { Kind: MergeVerdicts.None } own
                    || own.BranchSha != sha
                    || (answer.HeadBranch is { } head && own.Branch != head)) break;
                verdict = own;
            }

            found.Add((one, verdict));
        }

        if (found.Count != held.Count) return null;

        var again = await forge.ReadPullRequestAsync(url, ct);
        var agrees = answer.State == PullRequestStates.Closed ? IsClosedUnmerged(again) : IsEmptyAt(again, sha);
        return agrees ? found : null;
    }

    /// <summary>
    /// Closes an open pull request that changes no files on a ticket somebody already finished, and keeps
    /// its branch. The ticket's column does not change, and no merge check or declaration is written: the
    /// board is only told the pull request is closed, which takes the ticket off its list.
    /// </summary>
    /// <remarks>
    /// <para>Only the project's driver acts, and the checks are the review half's own
    /// (<see cref="ConfirmEmptyAsync"/>). A ticket whose pull request is not in the open-pull-request list this
    /// tick reads anyway costs no forge call: the list is the only look, so a merged or already closed pull
    /// request, and one past the list's limit, are left. Said once and not tried again at the same head: a
    /// refusal from the forge, which the ticket is told. The memory is the process's.</para>
    /// </remarks>
    private async Task CloseEmptyFinishedAsync(
        Runtime runtime, Action<string> complain, Dictionary<string, PullRequestListAnswer> lists, CancellationToken ct)
    {
        try
        {
            // A runner that drives nothing closes nothing, so it does not ask.
            if (runtime.Readout.DrivenProjects.Count == 0) return;

            IReadOnlyList<FinishedPullRequestDto> finished;
            try
            {
                finished = await runtime.QuietBoard.FinishedPullRequestsAsync(runtime.Checkouts, ct);
            }
            catch (HatchException e) when (e.Status == HttpStatusCode.NotFound)
            {
                if (!_saidNoFinishedRoute)
                    runtime.Say.Complain("hatch: the board cannot list finished tickets' open pull requests yet, so an empty one is left open");
                _saidNoFinishedRoute = true;
                return;
            }
            catch (HatchException e)
            {
                complain($"hatch: could not read finished tickets' open pull requests - {e.Message}");
                return;
            }

            foreach (var row in finished)
            {
                if (!runtime.Readout.Drives(row.ProjectKey)) continue;
                ct.ThrowIfCancellationRequested();

                var held = Checkouts.ToPoll(row.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch);
                var where = Checkouts.ForPullRequest(row.PullRequestUrl, row.Repositories, held);
                if (where?.Remote is null) continue;

                var list = await PullRequestRepair.ReadListAsync(runtime, complain, where, lists, ct);
                if (list.Find(row.PullRequestUrl) is not { } listed || listed.HeadSha is not { Length: > 0 } sha || !IsEmptyAt(listed, sha))
                    continue;

                var key = (where.Path, row.Key);
                if (_emptyDeclared.TryGetValue(key, out var done) && done == sha) continue;

                var now = runtime.Clock.GetUtcNow();
                if (_emptyTried.TryGetValue(key, out var tried) && tried.Sha == sha && now - tried.At < ReviewInterval) continue;
                _emptyTried[key] = (sha, now);

                var forge = runtime.Forge(where.Path, where.Canonical);
                if (await ConfirmEmptyAsync(runtime, row.Key, held, where, row.Branch ?? listed.HeadBranch, listed, sha, forge, row.PullRequestUrl, ct)
                        is null) continue;

                var closed = await forge.CloseAsync(row.PullRequestUrl, ct);
                _emptyDeclared[key] = sha;

                if (closed.Closed)
                {
                    var link = $"[{row.Key}]({runtime.QuietBoard.Client.Origin}/issues/{row.Key})";
                    var said = await forge.CommentAsync(
                        row.PullRequestUrl,
                        $"{link}: this pull request changes no files and its ticket is finished, so it is closed with nothing merged. "
                        + "The branch is kept.",
                        ct);
                    if (!said.Commented) complain($"hatch: {row.Key} - could not comment on its closed pull request - {said.Why}");

                    try
                    {
                        await runtime.QuietBoard.ClosedAsync(row.Key, new PullRequestClosedRequest(row.PullRequestUrl, runtime.RunnerName), ct);
                    }
                    catch (HatchException e)
                    {
                        complain($"hatch: {row.Key} - the board would not take the closed pull request - {e.Message}");
                    }
                }

                await runtime.QuietBoard.CommentAsync(
                    row.Key,
                    closed.Closed
                        ? $"Its pull request changed no files, so {runtime.RunnerName} closed it and kept its branch."
                        : $"Its pull request changes no files and is still open. The forge would not close it - {closed.Why}.",
                    ct);
                runtime.Say.Line($"hatch: {row.Key} pull request changes no files and its ticket is finished - "
                    + (closed.Closed ? "closed" : $"the forge would not close it - {closed.Why}"));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not close empty pull requests of finished tickets - {e.Message}");
        }
    }

    /// <summary>Whether the forge says this pull request is open, changes no files, and stands at <paramref name="sha"/> in its own repository.</summary>
    private static bool IsEmptyAt(PullRequestAnswer pr, string sha) =>
        pr.State == PullRequestStates.Open && pr.ChangedFiles == 0 && pr.HeadSha == sha && pr.IsCrossRepository != true;

    /// <summary>Whether the forge says this pull request is closed without merging, and its head is in its own repository.</summary>
    private static bool IsClosedUnmerged(PullRequestAnswer pr) =>
        pr.State == PullRequestStates.Closed && pr.IsCrossRepository != true;

    /// <summary>The merge check the board holds for one checkout: its repository's, or, where the project binds nothing, the only one.</summary>
    private static MergeCheckDto? StoredCheck(ReviewCheckDto issue, Checkouts.Polled where) =>
        where.Canonical is { } canonical
            ? issue.MergeChecks.FirstOrDefault(c => c.Canonical == canonical)
            : issue.MergeChecks is [var only] ? only : null;

    /// <summary>
    /// The update half: for every issue in the merges column the judge marked
    /// <see cref="WorkKinds.Update"/>, bring its branch current with the trunk
    /// by asking the forge to update it, and for every review row
    /// (<c>MergeWork</c> null) the board marked <c>BringCurrent</c> - the ended
    /// trunk outage's failed build - do the same. <see cref="WorkKinds.Merge"/>
    /// and <see cref="WorkKinds.Hold"/> rows, and every other review row, are
    /// left for whatever else acts on them and not asked about here at all.
    /// </summary>
    /// <remarks>
    /// The same shape as <see cref="MergeApprovedAsync"/> right above it, and
    /// for the same reason: a pull request's head is read first and compared
    /// against <c>judgedSha</c>, so a branch that moved under the board is
    /// never handed to the forge at all - the forge's own
    /// <c>expected_head_sha</c> guard (see <see cref="GhForge.UpdateAsync"/>)
    /// is only the race between that read and this call, not the whole of the
    /// check. <c>_seenUpdate</c> is the same dedupe idea as
    /// <c>_seenMergeRefusal</c> - a head that has moved, or an update that
    /// conflicts, is reported once per judged sha, not every interval. A
    /// generic failure (the forge unreachable, or the account refused) is
    /// never remembered, so it is retried next interval the way a transient
    /// one should be - <c>complain</c>'s own dedupe is what stops it being
    /// said more than once for as long as it persists. The outer try/catch
    /// keeps anything unanticipated here from propagating into
    /// <see cref="TickAsync"/> and aborting the halves that run after it.
    /// </remarks>
    private async Task UpdateApprovedAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review, CancellationToken ct)
    {
        var failed = new Dictionary<string, string?>();
        try
        {
            foreach (var issue in review)
            {
                // A merge-column row the judge marked update and the train's own head, or a review
                // row the board marked BringCurrent (the ended trunk outage's failed build).
                var qualifies = issue.MergeWork is null
                    ? issue.BringCurrent
                    : issue.MergeWork.Kind == WorkKinds.Update && issue.MergeWork.IsHead;
                if (!qualifies || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                if (issue.PullRequestUrl is not { Length: > 0 } url) continue;
                ct.ThrowIfCancellationRequested();

                var where = Checkouts.ForPullRequest(url, issue.Repositories,
                    Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch));
                if (where is null)
                {
                    await SilentSkipAsync(runtime, NoCheckoutCause, issue, NoCheckoutSentence, ct);
                    continue;
                }

                var name = Path.GetFileName(where.Path.TrimEnd('/', '\\'));
                if (failed.TryGetValue(where.Path, out var priorWhy))
                {
                    await SilentSkipAsync(
                        runtime, PullRequestReadFailedCause, issue, PullRequestReadFailedSentence(name, priorWhy), ct);
                    continue;
                }

                var judged = issue.MergeChecks
                    .FirstOrDefault(c => c.Canonical == where.Canonical && c.Verdict == MergeVerdicts.Clean);
                if (judged?.BranchSha is not { } judgedSha)
                {
                    await SilentSkipAsync(runtime, NoCleanCheckCause, issue, NoCleanCheckSentence(name), ct);
                    continue;
                }

                var pr = await runtime.Forge(where.Path, where.Canonical).ReadPullRequestAsync(url, ct);
                if (pr.State is not { } state)
                {
                    failed[where.Path] = pr.Why;
                    if (pr.Why is { } why) complain($"hatch: could not read pull requests in {name} - {why}");
                    await SilentSkipAsync(
                        runtime, PullRequestReadFailedCause, issue, PullRequestReadFailedSentence(name, pr.Why), ct);
                    continue;
                }

                if (state == PullRequestStates.Closed) continue;

                var dedupeKey = (where.Path, issue.Key);
                var alreadySeen = _seenUpdate.TryGetValue(dedupeKey, out var seenSha) && seenSha == judgedSha;

                if (state != PullRequestStates.Open || pr.HeadSha != judgedSha)
                {
                    if (alreadySeen)
                    {
                        // Our own update landing, read on a later tick: the
                        // forge's background merge has now finished, and
                        // what it produced is a fact we already hold, not a
                        // question to ask git.
                        await TryWriteUpdateMergeCheckAsync(runtime, issue, where, judged, dedupeKey, pr, ct);
                        continue;
                    }

                    _seenUpdate[dedupeKey] = judgedSha;
                    await runtime.QuietBoard.CommentAsync(
                        issue.Key,
                        $"Its pull request's head is now {pr.HeadSha ?? "unknown"}, not the {judgedSha} this "
                        + "runner approved to bring current - skipping until a fresh verdict says it is clean again.",
                        ct);
                    continue;
                }

                if (alreadySeen || pr.Number is not { } number) continue;

                var updated = await runtime.Forge(where.Path, where.Canonical).UpdateAsync(number, judgedSha, ct);

                switch (updated.Outcome)
                {
                    case UpdateOutcomes.Updated:
                        _seenUpdate[dedupeKey] = judgedSha;
                        await runtime.QuietBoard.CommentAsync(
                            issue.Key, $"Brought its branch current with {judged.Trunk}, as {runtime.RunnerName}.", ct);
                        runtime.Say.Line($"hatch: {UpdateWords(issue.Key, judged.Trunk)}");

                        // A review row has no mark to write: the board refuses one outside a merging
                        // column, and the clean check written next is what ends the BringCurrent mark.
                        if (issue.MergeWork is not null)
                        {
                            try
                            {
                                await runtime.QuietBoard.BroughtCurrentAsync(
                                    issue.Key, new BroughtCurrentRequest(judged.Trunk, judged.TrunkSha, runtime.RunnerName), ct);
                            }
                            catch (HatchException e) when (e.Status == HttpStatusCode.NotFound)
                            {
                                complain($"hatch: {issue.Key} - the board does not know it was brought current yet - it will be asked again next tick");
                            }
                            catch (HatchException e) when (e.Status == HttpStatusCode.Conflict)
                            {
                                // The row changed between the read and the write.
                            }
                            catch (HatchException e)
                            {
                                complain($"hatch: {issue.Key} - the board would not take the brought-current mark - {e.Message}");
                            }
                        }

                        // The fast path: read the pull request again, right
                        // away, in case the forge's merge already finished in
                        // the moment it took to answer the update itself. The
                        // slow path above is what catches it otherwise, on a
                        // later tick.
                        var fresh = await runtime.Forge(where.Path, where.Canonical).ReadPullRequestAsync(url, ct);
                        await TryWriteUpdateMergeCheckAsync(runtime, issue, where, judged, dedupeKey, fresh, ct);
                        break;

                    case UpdateOutcomes.Conflicted:
                        _seenUpdate[dedupeKey] = judgedSha;
                        await runtime.QuietBoard.CommentAsync(
                            issue.Key, $"Its branch does not merge cleanly with {judged.Trunk} - nothing was pushed.", ct);
                        break;

                    case UpdateOutcomes.WorkflowRefused:
                        await UpdateWithGitAsync(runtime, complain, issue, where, judged, judgedSha, dedupeKey, updated.Why, ct);
                        break;

                    default:
                        // Retried every tick, since a forge that could not be reached may answer the next; said on
                        // the terminal while it lasts, and once per head on the ticket - where the stall watch's own
                        // reason is read - so a head that will not move says why on the board as well as here.
                        complain($"hatch: could not bring {issue.Key}'s branch current in {name} - {updated.Why}");
                        await SilentSkipAsync(runtime, UpdateRefusedCause, issue, UpdateRefusedSentence(judged.Trunk, updated.Why), ct);
                        break;
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not bring approved branches current - {e.Message}");
        }
    }

    /// <summary>
    /// The update half's way past a forge that will make the merge but not with this sign-in
    /// (<see cref="UpdateOutcomes.WorkflowRefused"/>): the same merge of the trunk into the branch,
    /// made with git in this checkout and pushed over its own remote - <see cref="IWorkspace.Sync"/>,
    /// the call the end of an increment already makes on a pull request's branch. It writes objects
    /// and pushes a fast-forward; no tree, index or local branch moves, so it never overlaps a session
    /// working in the same checkout.
    /// </summary>
    /// <remarks>
    /// Tried once per judged sha, like a conflict: a git that cannot do it now will not on the next
    /// tick either, and a runner that cannot is the stall watch's to pass over. Success is told the
    /// board exactly as the forge's own update is - the comment, the brought-current mark and a clean
    /// merge check holding the trunk at the pushed sha - except that the merge check needs no second
    /// read of the forge, since git already named both shas.
    /// </remarks>
    private async Task UpdateWithGitAsync(
        Runtime runtime, Action<string> complain, ReviewCheckDto issue, Checkouts.Polled where, MergeCheckDto judged,
        string judgedSha, (string Path, string Key) dedupeKey, string? refused, CancellationToken ct)
    {
        _seenUpdate[dedupeKey] = judgedSha;

        var synced = runtime.Workspace(where.Path, judged.Trunk).Sync(issue.Key, judged.Branch);
        switch (synced.Outcome)
        {
            case SyncOutcome.Pushed when synced.Sha is { } sha:
                await runtime.QuietBoard.CommentAsync(
                    issue.Key,
                    $"Brought its branch current with {judged.Trunk} with git, as {runtime.RunnerName}. "
                    + $"The forge would not with this runner's sign-in - {refused}.",
                    ct);
                runtime.Say.Line($"hatch: {UpdateWords(issue.Key, judged.Trunk)} with git - the forge would not change a workflow file with this sign-in");

                var trunkSha = synced.TrunkSha ?? judged.TrunkSha;
                // As above: a review row has no brought-current mark to write.
                if (issue.MergeWork is not null)
                {
                    try
                    {
                        await runtime.QuietBoard.BroughtCurrentAsync(
                            issue.Key, new BroughtCurrentRequest(judged.Trunk, trunkSha, runtime.RunnerName), ct);
                    }
                    catch (HatchException e) when (e.Status == HttpStatusCode.Conflict)
                    {
                        // The row changed between the read and the write.
                    }
                    catch (HatchException e)
                    {
                        complain($"hatch: {issue.Key} - the board would not take the brought-current mark - {e.Message}");
                    }
                }

                if (where.Remote is { } remote && trunkSha is not null)
                {
                    _seenUpdate[dedupeKey] = sha;
                    await runtime.QuietBoard.MergeCheckAsync(
                        issue.Key,
                        new MergeCheckRequest(
                            remote, judged.Trunk, trunkSha, MergeVerdicts.Clean, judged.Branch, sha, [], runtime.RunnerName,
                            true, judged.PlaybookFilePath, judged.DependencyFilePath, judged.DependencyFileContent),
                        ct);
                }
                break;

            case SyncOutcome.Current:
                // Origin's branch already holds the trunk: the board's check is behind, and the poll's next
                // read of the branch says so. Nothing to push and nothing to say.
                break;

            case SyncOutcome.Conflicted:
                await runtime.QuietBoard.CommentAsync(
                    issue.Key, $"Its branch does not merge cleanly with {judged.Trunk} - nothing was pushed.", ct);
                break;

            default:
                var why = GitSyncWhy(synced, judged.Branch);
                complain($"hatch: could not bring {issue.Key}'s branch current - the forge refused ({refused}) and git could not ({why})");
                await runtime.QuietBoard.CommentAsync(
                    issue.Key,
                    $"Could not bring its branch current with {judged.Trunk}. The forge would not with this runner's "
                    + $"sign-in - {refused}. Git could not either - {why}.",
                    ct);
                break;
        }
    }

    /// <summary>Why <see cref="IWorkspace.Sync"/> did not push, in a clause.</summary>
    private static string GitSyncWhy(Synced synced, string? branch) => synced.Outcome switch
    {
        SyncOutcome.OldGit => "this git is too old to merge without a worktree",
        SyncOutcome.NoTrunk => "no trunk could be named in this checkout",
        SyncOutcome.FetchFailed => "the fetch from origin did not go",
        SyncOutcome.NoBranch => $"origin has no branch {branch}",
        SyncOutcome.Ambiguous => $"origin has more than one branch for it ({string.Join(", ", synced.Branches ?? [])})",
        SyncOutcome.Refused => $"origin refused the push - {synced.Why}",
        _ => synced.Why ?? synced.Outcome.ToString(),
    };

    private const string UpdateRefusedCause = "update refused";

    private static string UpdateRefusedSentence(string trunk, string? why) =>
        $"The forge would not bring its branch current with {trunk} - {why ?? "it gave no reason"}. This runner keeps asking.";

    /// <summary>
    /// Writes the merge check an update's own success already answers, from
    /// <paramref name="pr"/>'s freshest read - the fast path's second read in
    /// the same tick, or the slow path's top-of-loop one on a later tick. A
    /// success at the forge <em>is</em> <c>holdsTrunk: true</c> at the new
    /// sha, because the forge performed that merge itself: this runs no git
    /// and asks the board once, naming the new sha.
    /// </summary>
    /// <remarks>
    /// Writes nothing, and advances <see cref="_seenUpdate"/> not at all, when
    /// the read does not yet show a sha other than <paramref name="judged"/>'s
    /// own - the forge's background merge has not finished, see
    /// <see cref="GhForge.UpdateAsync"/>'s own remarks for why that can still
    /// be true on this same read - when the pull request is no longer open,
    /// or when the read carries no base branch or sha (an older <c>gh</c>, or
    /// a fake that answers neither); the caller's own dedupe and comment,
    /// where it has one, is what a true refusal falls back to.
    /// <paramref name="judged"/>'s own <c>PlaybookFilePath</c> and
    /// <c>DependencyFilePath</c>/<c>DependencyFileContent</c> are carried
    /// forward unchanged onto the new check: an update merges the trunk's
    /// changes into the branch, never the branch's own changes into the
    /// trunk, so a branch that already changed the playbook or dependency
    /// file still changes it at the new sha, and one that did not cannot
    /// start to - carrying the value forward can only keep a row held that
    /// was already held, never release one that should not be.
    /// </remarks>
    private async Task TryWriteUpdateMergeCheckAsync(
        Runtime runtime, ReviewCheckDto issue, Checkouts.Polled where, MergeCheckDto judged,
        (string Path, string Key) dedupeKey, PullRequestAnswer pr, CancellationToken ct)
    {
        if (pr.State != PullRequestStates.Open || pr.HeadSha is not { } sha || sha == judged.BranchSha
            || pr.Base is not { } baseRef || pr.BaseSha is not { } baseSha) return;

        _seenUpdate[dedupeKey] = sha;
        await runtime.QuietBoard.MergeCheckAsync(
            issue.Key,
            new MergeCheckRequest(
                where.Remote!, baseRef, baseSha, MergeVerdicts.Clean, judged.Branch, sha, [], runtime.RunnerName,
                true, judged.PlaybookFilePath, judged.DependencyFilePath, judged.DependencyFileContent),
            ct);
    }

    /// <summary>
    /// The pushback half: for every issue in the merges column the judge marked
    /// <see cref="WorkKinds.Pushback"/>, ask the board to carry it back to review -
    /// <see cref="WorkKinds.Merge"/>, <see cref="WorkKinds.Update"/> and
    /// <see cref="WorkKinds.Hold"/> rows, and every row in the review column
    /// (<c>MergeWork</c> null), are left for whatever else acts on them and not
    /// asked about here at all. Unlike <see cref="MergeApprovedAsync"/> and
    /// <see cref="UpdateApprovedAsync"/> above it, this never checks
    /// <c>IsHead</c>: a row judged <c>pushback</c> is never the train's head in
    /// the first place (see <see cref="Dispatch.Train"/>), so waiting for its
    /// turn would wait forever.
    /// </summary>
    /// <remarks>
    /// This asks nothing of <c>gh</c> and keeps no <c>judgedSha</c>: the board's
    /// own route re-judges the issue's stored merge and build checks itself, so
    /// there is nothing here for a fresh read to be compared against, and
    /// nothing that needs remembering across ticks either - a successful
    /// pushback moves the issue out of the merge column, so it is no longer
    /// judged <see cref="WorkKinds.Pushback"/> and this half never visits it
    /// again; a <c>409</c> says nothing at all; and a genuine refusal is a line
    /// the outer <c>complain</c> already keeps from repeating verbatim. The
    /// outer try/catch keeps anything unanticipated here from propagating into
    /// <see cref="TickAsync"/> and aborting the halves that run after it.
    /// </remarks>
    private async Task PushbackApprovedAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review, CancellationToken ct)
    {
        try
        {
            foreach (var issue in review)
            {
                if (issue.MergeWork?.Kind != WorkKinds.Pushback || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                if (issue.PullRequestUrl is not { Length: > 0 } url) continue;
                ct.ThrowIfCancellationRequested();

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    result = await runtime.QuietBoard.PushbackAsync(
                        issue.Key, new PullRequestPushbackRequest(url, runtime.RunnerName), ct);
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not take the pushback - {e.Message}");
                    continue;
                }

                if (result.WalkOn is not null) continue;

                var to = await ResolvedColumnNameAsync(runtime, result.Issue!.StatusId, ct);
                runtime.Say.Line($"hatch: {PushbackWords(issue.Key, to)}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not push back approved pull requests - {e.Message}");
        }
    }

    /// <summary>
    /// The approve half: for every review row the board marked
    /// <see cref="ReviewCheckDto.ApproveHop"/> in a project this loop drives,
    /// call the hop route that carries it into the merges column. The board
    /// decides which rows those are - the train judges nothing here.
    /// </summary>
    /// <remarks>
    /// Without this, only a runner between two sessions makes the approve hop,
    /// and a pre-approved row whose build had passed waited while every runner
    /// was in one. The hop route judges the row again as it is written, so a
    /// row that stopped being clear since the read answers <c>409</c> and is
    /// walked past; a refusal is a line <c>complain</c> keeps from repeating.
    /// A row is asked about on every tick until it moves, so that a hop is
    /// never later than one tick behind the row going clear.
    /// </remarks>
    private async Task ApproveClearAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review, CancellationToken ct)
    {
        try
        {
            foreach (var issue in review)
            {
                if (!issue.ApproveHop || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                ct.ThrowIfCancellationRequested();

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    result = await runtime.QuietBoard.HopAsync(runtime.Checkouts, issue.Key, ct);
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not take the approval - {e.Message}");
                    continue;
                }

                if (result.WalkOn is not null || result.Issue is null) continue;

                var to = await ResolvedColumnNameAsync(runtime, result.Issue.StatusId, ct);
                runtime.Say.Line($"hatch: {issue.Key} approved -> {to}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not approve clear pull requests - {e.Message}");
        }
    }

    /// <summary>
    /// The landing half: for every trunk-landing issue in review the board
    /// judged <see cref="WorkKinds.Land"/>, call the route that carries it to
    /// its next column. Rows judged <see cref="WorkKinds.Pending"/> or
    /// <see cref="WorkKinds.Hold"/>, and rows with no <c>LandingWork</c> at all
    /// (every pull-request row), are left alone.
    /// </summary>
    /// <remarks>
    /// Like <see cref="PushbackApprovedAsync"/> this asks nothing of <c>gh</c>
    /// and keeps nothing across ticks: the route re-judges the row, writes the
    /// ticket's comment itself (so this half writes none), and a landed row
    /// leaves review. A <c>409</c> says the row moved under this call and is
    /// walked past silently; a genuine refusal is a line the outer
    /// <c>complain</c> keeps from repeating verbatim, and the next tick tries
    /// again. The outer try/catch keeps anything unanticipated here from
    /// propagating into <see cref="TickAsync"/>.
    /// </remarks>
    private async Task CarryLandedAsync(
        Runtime runtime, Action<string> complain, IReadOnlyList<ReviewCheckDto> review, CancellationToken ct)
    {
        try
        {
            foreach (var issue in review)
            {
                if (issue.LandingWork?.Kind != WorkKinds.Land || !runtime.Readout.Drives(issue.ProjectKey)) continue;
                ct.ThrowIfCancellationRequested();

                (IssueDto? Issue, string? WalkOn) result;
                try
                {
                    result = await runtime.QuietBoard.LandWorkAsync(issue.Key, ct);
                }
                catch (HatchException e)
                {
                    complain($"hatch: {issue.Key} - the board would not take the landing - {e.Message}");
                    continue;
                }

                if (result.WalkOn is not null) continue;

                var trunk = issue.Landings?.FirstOrDefault()?.Trunk ?? "the trunk";
                var to = await ResolvedColumnNameAsync(runtime, result.Issue!.StatusId, ct);
                runtime.Say.Line($"hatch: {issue.Key} landed on {trunk} -> {to}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not land approved issues - {e.Message}");
        }
    }

    /// <summary>The column a merged pull request advanced its issue into, by name - <c>"?"</c> where it cannot be read.</summary>
    private static async Task<string> ResolvedColumnNameAsync(Runtime runtime, int statusId, CancellationToken ct)
    {
        try
        {
            var statuses = await runtime.QuietBoard.StatusesAsync(ct);
            return statuses.FirstOrDefault(s => s.Id == statusId)?.Name ?? "?";
        }
        catch (HatchException)
        {
            return "?";
        }
    }

    /// <summary>A line for the terminal: <c>HA-12 pull request merged -> Done</c>.</summary>
    private static string PullRequestWords(string key, string to) => $"{key} pull request merged -> {to}";

    /// <summary>A line for the terminal: <c>HA-12 pull request pushed back -> In Review</c>.</summary>
    private static string PushbackWords(string key, string to) => $"{key} pull request pushed back -> {to}";

    /// <summary>A line for the terminal: <c>HA-12 branch brought current with main</c>.</summary>
    private static string UpdateWords(string key, string trunk) => $"{key} branch brought current with {trunk}";
}
