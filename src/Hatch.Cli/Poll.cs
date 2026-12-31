using System.Net;

namespace Hatch.Cli;

/// <summary>
/// The loop's look at every branch in review: whether it still merges with the
/// trunk, asked of git, and what the build on its tip came to, asked of the
/// runner's own <c>gh</c> - both told to the board. For an issue that lands
/// straight on the trunk it asks something else of git instead: whether each
/// landing's sha is in origin's trunk, and which trunk tip holds it. Alongside
/// it, for every checkout with an origin whether or not anything of its is in
/// review, the build on the trunk's own tip (HA-95).
/// </summary>
/// <remarks>
/// <para><b>An idle loop must not fetch all night.</b> So the poll asks
/// <c>git ls-remote</c> - one round trip per checkout, and nothing written - and
/// fetches only where a ref it cares about has changed. "A ref it cares about"
/// is a fingerprint: the trunk's sha and every branch the key claims, name and
/// sha. An issue is unchanged when this runner has already taken a verdict at
/// that fingerprint, or when the board's stored <c>clean</c> or
/// <c>conflicted</c> verdict names the one branch at both the shas origin has
/// now - which is what stops a runner that was restarted fetching everything
/// once for nothing.</para>
///
/// <para>The board's verdict cannot vouch for the other two. <c>none</c> and
/// <c>ambiguous</c> carry no branch sha, so a pull request that has merged - the
/// commonest thing in the column - would be fetched every interval if the poll
/// compared what it saw with the last verdict. It remembers the fingerprint
/// instead, in memory, once the board has taken the verdict.</para>
///
/// <para><b>The build half asks about one sha, until its build concludes.</b>
/// <c>ls-remote</c> has already given every branch's tip, so it needs no fetch.
/// The branch is the one origin has for the issue or, where it has several, the
/// one the stored <c>clean</c> or <c>conflicted</c> merge check names (it
/// fetched, so it knows which is open); where it names none of them the poll
/// says so in one line and reads no build.
/// A build that has concluded on a sha does not change, short of a re-run, so a
/// <c>passed</c> or <c>failed</c> verdict is asked about once - and a board that
/// already holds one for the tip vouches for it, which is what stops a runner
/// that was restarted asking again. <c>pending</c> is asked again next interval.
/// <c>none</c> is asked again every interval for <see cref="NoneWindow"/> after
/// the board first heard about the sha, because a push's checks take a few
/// seconds to appear and a <c>none</c> straight after one is usually premature;
/// past it a review row is read again only once per <see cref="ConcludedNoneInterval"/>,
/// counted from the board's own <c>CheckedAt</c> so that runners share it, because
/// a build can start late and a <c>none</c> kept for good would hide it. A row in
/// the merges column is held to a stricter rule, because a build can start at any
/// time and a held row waits on it: it counts that window from when the pull
/// request reached the sha (the later of that and the board first hearing of it),
/// is never final while the pull request names a head other than the branch tip,
/// and past the window is still read once per <see cref="HeldNoneInterval"/>,
/// remembered in memory per checkout and key. A runner that cannot read builds
/// says so once and reads nothing, and nothing about it fails the merge half, a
/// pass or a night.</para>
///
/// <para><b>The landing half</b> has no branch to fingerprint: a landing is
/// looked at again only when the trunk's sha is not the one the board's stored
/// <c>ContainedBy</c> names or this runner last looked at, so a quiet trunk
/// costs the <c>ls-remote</c> alone. A landing that is not in the trunk is
/// remembered at that sha too, and nothing is written for it. It writes no
/// merge check and no build check.</para>
///
/// <para><b>The trunk half runs whether or not anything is in review.</b> The
/// merge and build halves above visit only a checkout whose review issues name
/// it, because their targets come from <c>/api/work/review</c> - a quiet
/// board would otherwise never have its trunk read at all. So, separately,
/// every checkout <see cref="Runtime.Checkouts"/> holds that has an origin gets
/// its trunk's build read the same way the branch half reads a tip's, reusing
/// the <c>ls-remote</c> heads the review half already took where there were
/// any. A trunk carries no issue for its verdict to ride in on, so the board's
/// stored trunk verdicts are read once a poll, and matched to a checkout by the
/// remote it spells - a project's canonical for it once the board has told
/// this runner one, else null - the same fallback the branch half's <c>where
/// the project binds one, else the remote it spelled</c> is.</para>
///
/// <para>It runs between passes on the loop's one thread, so it never overlaps
/// a session, and touches no worktree or index, so the tree stays on the trunk.
/// Nothing in it ends a night: every failure is one line, and a line that says
/// what the last poll's did is not said again until something changes.</para>
/// </remarks>
public sealed class Poll
{
    /// <summary>How long a sha that reads <c>none</c> is asked about at every poll, counted from when the board first heard about it. Past it, <see cref="ConcludedNoneInterval"/> applies.</summary>
    public static readonly TimeSpan NoneWindow = TimeSpan.FromMinutes(10);

    /// <summary>How often a review row's, or the trunk's, <c>none</c> is read again once it is past <see cref="NoneWindow"/>, counted from when the board last took a reading, so runners share it and a restarted one does not ask at once.</summary>
    public static readonly TimeSpan ConcludedNoneInterval = TimeSpan.FromMinutes(15);

    /// <summary>How often a merging row's <c>none</c> is read again once it is past <see cref="NoneWindow"/>, because a build can start at any time.</summary>
    public static readonly TimeSpan HeldNoneInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How often a trunk the board holds as <c>failed</c> is read again while its tip stays put, because
    /// a check started again by hand can pass with no new commit and the board should hear of it.
    /// </summary>
    public static readonly TimeSpan FailedTrunkInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The most times one sha's failing checks are re-run before the row is left
    /// failing for a person - enough for a double transient blip (a flaky registry,
    /// a lost runner) to clear on its own, not enough to spend a broken build's CI
    /// minutes forever behind retries that were never going to help.
    /// </summary>
    public const int RerunCap = 3;

    private readonly Dictionary<(string Path, string Key), string> _seen = [];
    private readonly Dictionary<(string Path, string Key), string> _seenBuild = [];
    private readonly Dictionary<(string Path, string Key), (string Sha, DateTimeOffset At)> _noneAt = [];
    private readonly Dictionary<(string Path, string Key), string> _seenLanding = [];
    private readonly Dictionary<string, string> _seenTrunk = [];
    private readonly Dictionary<string, (string Sha, DateTimeOffset At)> _failedAt = [];
    private readonly Dictionary<string, (string Sha, DateTimeOffset At)> _noneTrunkAt = [];
    private readonly Dictionary<string, string> _seenPlaybookFile = [];
    private readonly Dictionary<string, string> _seenDependencyFile = [];
    private readonly Dictionary<string, string> _seenChangelogFile = [];
    private DateTimeOffset? _last;
    private HashSet<string> _saidBefore = [];

    /// <summary>One issue in one checkout, and what the board already holds for it.</summary>
    /// <remarks>
    /// A target with <paramref name="Landing"/> set is a landing target: one landing of a trunk-landing issue, asked of git and never merge- or build-checked.
    /// One with <paramref name="RecordedBranch"/> set is checked and built on that branch, in place of a branch named for its key.
    /// </remarks>
    private sealed record Target(
        string Key, Checkouts.Polled Where, MergeCheckDto? Stored, BuildCheckDto? StoredBuild, LandingDto? Landing = null,
        string? PullRequestHeadSha = null, DateTimeOffset? PullRequestHeadSince = null, bool Merging = false,
        string? RecordedBranch = null);

    /// <summary>
    /// Takes the verdicts that are due, if this interval's poll is - once per
    /// <paramref name="intervalSeconds"/>, on the runtime's own clock.
    /// </summary>
    public async Task RunAsync(Runtime runtime, int intervalSeconds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var now = runtime.Clock.GetUtcNow();
        if (_last is { } last && now - last < TimeSpan.FromSeconds(intervalSeconds)) return;
        _last = now;

        var saying = new HashSet<string>();

        // A line said by the poll before this one is not said again: an origin
        // that is down for the night is one line and not four hundred.
        void Complain(string line)
        {
            saying.Add(line);
            if (!_saidBefore.Contains(line)) runtime.Say.Complain(line);
        }

        try
        {
            await PollAsync(runtime, Complain, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Nothing the poll does is worth a night: the pass that follows
            // works whatever the board says is workable, poll or no poll.
            Complain($"hatch: could not check the branches in review - {e.Message}");
        }

        _saidBefore = saying;
    }

    private async Task PollAsync(Runtime runtime, Action<string> complain, CancellationToken ct)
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

        var targets = new Dictionary<(string Path, string? BaseBranch), List<Target>>();
        foreach (var issue in review)
        {
            foreach (var where in Checkouts.ToPoll(issue.Repositories, runtime.Checkouts, runtime.Settings.BaseBranch))
            {
                if (where.Remote is null)
                {
                    complain($"hatch: {where.Path} has no origin remote, so there is nothing to report a verdict under");
                    continue;
                }

                // A trunk-landing issue has no branch to merge-check or build:
                // what is asked of git is whether each landing is in the trunk.
                if (issue.LandingWork is not null)
                {
                    var landingKey = (where.Path, where.BaseBranch);
                    if (!targets.TryGetValue(landingKey, out var landingList)) targets[landingKey] = landingList = [];

                    foreach (var landing in (issue.Landings ?? []).Where(l =>
                        where.Canonical is not null ? l.Canonical == where.Canonical : l.Remote == where.Remote))
                        landingList.Add(new Target(issue.Key, where, null, null, landing));

                    continue;
                }

                // The board's verdict for this repository: by the identity it
                // gave where the project binds one, and by the spelling this
                // runner used where it does not - a different spelling costs
                // one fetch, once, and never a wrong answer.
                var stored = issue.MergeChecks.FirstOrDefault(c =>
                    where.Canonical is not null ? c.Canonical == where.Canonical : c.Remote == where.Remote);

                var key = (where.Path, where.BaseBranch);
                if (!targets.TryGetValue(key, out var list)) targets[key] = list = [];
                var storedBuild = (issue.BuildChecks ?? []).FirstOrDefault(c =>
                    where.Canonical is not null ? c.Canonical == where.Canonical : c.Remote == where.Remote);

                list.Add(new Target(
                    issue.Key, where, stored, storedBuild, null,
                    issue.PullRequestHeadSha, issue.PullRequestHeadSince, issue.MergeWork is not null, issue.Branch));
            }
        }

        // Remembered so the trunk half below can reuse the ls-remote a
        // checkout's review issues already took, rather than asking origin a
        // second time for the same answer - null for a checkout origin did
        // not answer for, so the trunk half knows not to ask again either.
        var headsByPath = new Dictionary<string, RemoteHeads?>();

        foreach (var ((path, baseBranch), issues) in targets)
        {
            // Between checkouts, where a fetch has just taken however long it
            // took: an interrupt is answered here and not a poll later.
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(path.TrimEnd('/', '\\'));
            var workspace = runtime.Workspace(path, baseBranch);

            if (workspace.Heads() is not { } heads)
            {
                complain($"hatch: origin did not answer for {name}, so its branches in review were not checked");
                headsByPath[path] = null;
                continue;
            }

            headsByPath[path] = heads;

            // The merge half, and then the build half whatever it did: a build
            // that is still pending is asked about again on a branch that has
            // not moved, and neither half is the other's reason to stop.
            var branches = issues.Where(t => t.Landing is null).ToList();
            await CheckMergesAsync(runtime, complain, path, name, workspace, heads, branches, ct);
            await ReadBuildsAsync(runtime, complain, path, name, heads, branches, ct);
            await ConfirmLandingsAsync(
                runtime, complain, path, name, workspace, heads, issues.Where(t => t.Landing is not null).ToList(), ct);
        }

        // The trunk half: every checkout with an origin, whether or not
        // anything of its is in review - a repository's trunk is nobody's
        // issue, and a quiet board must not go all night without it.
        await ReadTrunksAsync(runtime, complain, headsByPath, ct);

        // The playbook-file half: every checkout with an origin, whether or
        // not any project reads the file (HA-459 AC4) - a quiet board must
        // not go all night without it either.
        await ReadPlaybookFilesAsync(runtime, complain, headsByPath, ct);

        // The dependency-file half, the same again for .hatch/dependencies.json
        // (HA-1915): every checkout with an origin, whether or not any
        // project reads it.
        await ReadDependencyFilesAsync(runtime, complain, headsByPath, ct);

        // A tool installed by hand mid-night, with no restart and no
        // declaration change: cheap, since it does nothing when nothing is
        // standing unmet (HA-3191).
        if (runtime.Provision is { } provision) await provision.RecheckAsync(ct);

        // The changelog-file half (HA-2367): only the checkouts whose
        // repository some project elects for a changelog, since the board
        // files a task for a gap it finds there.
        await ReadChangelogFilesAsync(runtime, complain, headsByPath, ct);
    }

    /// <summary>The merge half for one checkout: fetch once if anything moved, and report the verdicts that are due.</summary>
    private async Task CheckMergesAsync(
        Runtime runtime, Action<string> complain, string path, string name, IWorkspace workspace,
        RemoteHeads heads, List<Target> issues, CancellationToken ct)
    {
        var moved = new List<(Target Target, string Fingerprint)>();
        foreach (var target in issues)
        {
            if (heads.Fingerprint(target.Key, target.RecordedBranch) is not { } fingerprint)
            {
                complain($"hatch: origin has no {heads.Trunk} for {name}, so its branches in review were not checked");
                break;
            }

            if (_seen.TryGetValue((path, target.Key), out var seen) && seen == fingerprint) continue;

            if (Vouches(target.Stored, heads, target.Key, target.RecordedBranch))
            {
                _seen[(path, target.Key)] = fingerprint;
                continue;
            }

            moved.Add((target, fingerprint));
        }

        if (moved.Count == 0) return;

        // Once, however many of the checkout's issues moved.
        if (!workspace.Fetch())
        {
            complain($"hatch: could not fetch from origin for {name}, so its branches in review were not checked");
            return;
        }

        var unknown = 0;
        foreach (var (target, fingerprint) in moved)
        {
            if (workspace.Check(target.Key, target.Where.PlaybookFilePath, target.RecordedBranch) is not { } verdict)
            {
                unknown++;
                continue;
            }

            try
            {
                await runtime.QuietBoard.MergeCheckAsync(
                    target.Key, verdict.ToRequest(target.Where.Remote!, runtime.RunnerName), ct);
            }
            catch (HatchException e)
            {
                // Not remembered: a verdict the board refused is asked
                // again next interval.
                complain($"hatch: {target.Key} - the board would not take the verdict on its branch - {e.Message}");
                continue;
            }

            _seen[(path, target.Key)] = fingerprint;

            if (target.Stored is null || !verdict.Says(target.Stored))
                runtime.Say.Line($"hatch: {verdict.Words(target.Key)}");
        }

        if (unknown > 0)
            complain($"hatch: {unknown} branch(es) in review in {name} could not be checked against {heads.Trunk}");
    }

    /// <summary>
    /// The landing half for one checkout: for each landing of a trunk-landing
    /// issue, ask git whether its sha is in origin's trunk, and tell the board
    /// which trunk tip holds it. Fetches once if any landing needs a look.
    /// </summary>
    /// <remarks>
    /// A landing needs a look only when the trunk has moved since the board
    /// last confirmed it or this runner last looked - a sha that is not on the
    /// trunk is remembered too, so an idle loop does not fetch all night for it.
    /// </remarks>
    private async Task ConfirmLandingsAsync(
        Runtime runtime, Action<string> complain, string path, string name, IWorkspace workspace,
        RemoteHeads heads, List<Target> targets, CancellationToken ct)
    {
        var due = new List<(Target Target, LandingDto Landing, string TrunkSha)>();
        foreach (var target in targets)
        {
            var landing = target.Landing!;
            if (!heads.Shas.TryGetValue(landing.Trunk, out var trunkSha))
            {
                complain($"hatch: origin has no {landing.Trunk} for {name}, so its landings in review were not checked");
                return;
            }

            if (landing.ContainedBy == trunkSha) continue;
            if (_seenLanding.TryGetValue((path, target.Key), out var seen) && seen == trunkSha) continue;

            due.Add((target, landing, trunkSha));
        }

        if (due.Count == 0) return;

        // Once, however many of the checkout's landings are due.
        if (!workspace.Fetch())
        {
            complain($"hatch: could not fetch from origin for {name}, so its landings in review were not checked");
            return;
        }

        foreach (var (target, landing, trunkSha) in due)
        {
            ct.ThrowIfCancellationRequested();

            if (!workspace.ResolveOnTrunk(landing.Sha, landing.Trunk).OnTrunk)
            {
                _seenLanding[(path, target.Key)] = trunkSha;
                continue;
            }

            try
            {
                await runtime.QuietBoard.LandedAsync(
                    target.Key,
                    new LandingWriteRequest(target.Where.Remote!, landing.Sha, landing.Trunk, trunkSha, runtime.RunnerName),
                    ct);
            }
            catch (HatchException e)
            {
                // Not remembered: a landing the board refused is asked
                // again next interval.
                complain($"hatch: {target.Key} - the board would not take the landing on {landing.Trunk} - {e.Message}");
                continue;
            }

            _seenLanding[(path, target.Key)] = trunkSha;

            if (landing.ContainedBy is null)
                runtime.Say.Line($"hatch: {target.Key} is on {landing.Trunk} at {Short(landing.Sha)}");
        }
    }

    /// <summary>
    /// The build half for one checkout: for each issue whose branch is the one
    /// branch origin has for it - or, where it has several, the one its stored
    /// merge check names - read the build on its tip unless something
    /// already vouches for it, and report what it came to.
    /// </summary>
    /// <remarks>
    /// Nothing in here throws out of the poll: a forge that cannot answer is one
    /// line per checkout and the rest of the checkout's issues are left alone
    /// this interval - one <c>gh</c> call that failed, not one per issue - and
    /// anything else is a line and the next checkout.
    /// </remarks>
    private async Task ReadBuildsAsync(
        Runtime runtime, Action<string> complain, string path, string name, RemoteHeads heads,
        List<Target> issues, CancellationToken ct)
    {
        try
        {
            var now = runtime.Clock.GetUtcNow();

            foreach (var target in issues)
            {
                ct.ThrowIfCancellationRequested();

                // The one branch, or the one the stored merge check names among
                // several: a build is about a tip, not about a guess between
                // two. None is silent - a merged, deleted branch is the
                // commonest case - but several that the merge check names none
                // of is a line, since nothing else says why no build is read.
                if (heads.BranchFor(target.Key, target.Stored, target.RecordedBranch) is not { } branch)
                {
                    if (heads.Candidates(target.Key, target.RecordedBranch) is { Count: > 1 } several)
                        complain($"hatch: {target.Key} has {several.Count} branches on origin in {name} ({string.Join(", ", several)}) and its merge check names none of them, so its build was not read");
                    continue;
                }
                var sha = heads.Shas[branch];

                var memory = (path, target.Key);
                if (_seenBuild.TryGetValue(memory, out var seen) && seen == sha) continue;

                // A none past its window: a review row reads it again once per
                // ConcludedNoneInterval; a row that is merging, once per
                // HeldNoneInterval, and at once if the pull request names another head.
                if (_noneAt.TryGetValue(memory, out var none) && none.Sha == sha)
                {
                    if (!target.Merging)
                    {
                        if (now - none.At < ConcludedNoneInterval) continue;
                    }
                    else if (now - none.At < HeldNoneInterval && !HeadDiffers(target, sha)) continue;
                }

                if (target.StoredBuild is { } storedBuild && storedBuild.Sha == sha)
                {
                    if (storedBuild.Verdict is BuildVerdicts.Passed or BuildVerdicts.Failed)
                    {
                        _seenBuild[memory] = sha;
                        continue;
                    }

                    // A stored none vouches for a review row only while the board's
                    // own reading is younger than the interval, so a second or a
                    // restarted runner does not ask inside it; for a merging row
                    // it is read once, and then held to its interval.
                    if (!target.Merging && Concluded(storedBuild, target, sha)
                        && now - storedBuild.CheckedAt < ConcludedNoneInterval)
                    {
                        _noneAt[memory] = (sha, storedBuild.CheckedAt);
                        continue;
                    }
                }

                var answer = await runtime.Forge(path, target.Where.Canonical).ReadAsync(sha, ct);
                if (answer.Read is not { } read)
                {
                    // The checkout and not the issue or the sha, so that the
                    // poll's dedupe holds however many issues are in review.
                    if (answer.Why is { } why) complain($"hatch: could not read builds in {name} - {why}");
                    return;
                }

                BuildCheckDto? kept;
                try
                {
                    kept = await runtime.QuietBoard.BuildCheckAsync(
                        target.Key,
                        new BuildCheckRequest(
                            target.Where.Remote!, branch, sha, read.Verdict,
                            read.Failing.Select(f => new FailingCheckDto(f.Name, f.Url)).ToList(),
                            runtime.RunnerName),
                        ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a verdict the board refused is asked
                    // again next interval. A board that predates build checks
                    // answers this way for every issue, and says so once.
                    complain($"hatch: {target.Key} - the board would not take the build on its branch - {e.Message}");
                    continue;
                }

                // What the board says it now holds, which is what says when it
                // first heard about the sha. A board that answered nothing has
                // only what was read: a none is asked about again.
                var concluded = kept is not null
                    ? Concluded(kept, target, sha)
                    : read.Verdict is BuildVerdicts.Passed or BuildVerdicts.Failed;
                if (!concluded) _noneAt.Remove(memory);
                else if (kept?.Verdict is BuildVerdicts.None) _noneAt[memory] = (sha, now);
                else
                {
                    _seenBuild[memory] = sha;
                    _noneAt.Remove(memory);
                }

                var was = target.StoredBuild;
                if (was is null || was.Sha != sha || was.Verdict != read.Verdict)
                    runtime.Say.Line($"hatch: {BuildWords(target.Key, sha, read)}");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            complain($"hatch: could not read builds in {name} - {e.Message}");
        }
    }

    /// <summary>
    /// The trunk half: for every checkout with an origin, read the build on its
    /// trunk's tip unless something already vouches for it, and report what it
    /// came to. A trunk is nobody's issue, so its verdicts are matched by
    /// remote and trunk name rather than ridden in on a review row, and read
    /// once for the whole poll rather than once per checkout.
    /// </summary>
    /// <remarks>
    /// Copies <see cref="ReadBuildsAsync"/>'s rules for when to ask again - see
    /// <see cref="ConcludedTrunk"/> - except that a <c>failed</c> trunk is read
    /// again every <see cref="FailedTrunkInterval"/> while its tip stays put, so a
    /// check that passes when started again by hand clears it with no new commit.
    /// Only a fresh failure is weighed for a re-run or a bug: a sha the board
    /// already holds as <c>failed</c> fetches no log and files nothing. Like it,
    /// it throws nothing out of the
    /// poll: a forge or a board that cannot answer is one line per checkout and
    /// the rest are left alone this interval.
    /// </remarks>
    private async Task ReadTrunksAsync(
        Runtime runtime, Action<string> complain, Dictionary<string, RemoteHeads?> headsByPath,
        CancellationToken ct)
    {
        var checkouts = runtime.Checkouts.Where(c => c.Remote is not null).ToList();
        if (checkouts.Count == 0) return;

        IReadOnlyList<TrunkBuildDto> stored;
        try
        {
            stored = await runtime.QuietBoard.TrunkBuildsAsync(ct);
        }
        catch (HatchException e)
        {
            complain($"hatch: could not read the board's trunk builds - {e.Message}");
            return;
        }

        var now = runtime.Clock.GetUtcNow();

        foreach (var checkout in checkouts)
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));

            try
            {
                RemoteHeads? heads;
                if (!headsByPath.TryGetValue(checkout.Path, out heads))
                {
                    heads = runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch).Heads();
                    headsByPath[checkout.Path] = heads;
                    if (heads is null)
                    {
                        complain($"hatch: origin did not answer for {name}, so its trunk build was not checked");
                        continue;
                    }
                }

                // Null either because origin did not answer for a checkout the
                // review half already tried, or because this trunk has no
                // branch of that name on origin - the first is already said,
                // and the second has nothing to build.
                if (heads?.TrunkSha is not { } sha) continue;

                if (_seenTrunk.TryGetValue(checkout.Path, out var seen) && seen == sha) continue;

                // A failed trunk is read again once the interval has passed. A runner that
                // was restarted holds nothing here, so it reads once and then waits.
                if (_failedAt.TryGetValue(checkout.Path, out var failedRead) && failedRead.Sha == sha
                    && now - failedRead.At < FailedTrunkInterval) continue;

                // A none past its window is read again once per interval.
                if (_noneTrunkAt.TryGetValue(checkout.Path, out var noneRead) && noneRead.Sha == sha
                    && now - noneRead.At < ConcludedNoneInterval) continue;

                var matched = stored.FirstOrDefault(t => t.Remote == checkout.Remote && t.Trunk == heads.Trunk);

                if (VouchesTrunk(matched, sha, now))
                {
                    if (matched!.Verdict == BuildVerdicts.Passed)
                    {
                        _seenTrunk[checkout.Path] = sha;
                        _noneTrunkAt.Remove(checkout.Path);
                    }
                    else _noneTrunkAt[checkout.Path] = (sha, matched.CheckedAt);
                    continue;
                }

                var answer = await runtime.Forge(checkout.Path, matched?.Canonical).ReadAsync(sha, ct);
                if (answer.Read is not { } read)
                {
                    if (answer.Why is { } why) complain($"hatch: could not read the trunk build in {name} - {why}");
                    continue;
                }

                // A sha the board already holds as failed is not a fresh failure: its logs are
                // not fetched, nothing is re-run and no bug is asked for. After Hatch's own
                // re-run the row is stored pending, so that read is still fresh.
                var alreadyFailed = matched is { Verdict: BuildVerdicts.Failed } && matched.Sha == sha;

                var reran = false;
                if (read.Verdict == BuildVerdicts.Failed && !alreadyFailed && matched is not null
                    && matched.ProjectKey is { } projectKey && runtime.Readout.Drives(projectKey)
                    && (matched.Sha == sha ? matched.RerunCount : 0) < RerunCap)
                {
                    var forge = runtime.Forge(checkout.Path, matched.Canonical);
                    var allTransient = true;
                    foreach (var check in read.Failing)
                    {
                        if (!BuildFailures.IsTransient(await forge.LogAsync(check, ct))) { allTransient = false; break; }
                    }

                    if (allTransient)
                    {
                        reran = true;
                        foreach (var check in read.Failing)
                        {
                            var rerunAnswer = await forge.RerunAsync(check, ct);
                            if (rerunAnswer.Outcome is null)
                            {
                                reran = false;
                                if (rerunAnswer.Why is { } why) complain($"hatch: could not re-run the failing checks in {name} - {why}");
                                break;
                            }
                        }
                    }
                }

                TrunkBuildDto? kept;
                try
                {
                    kept = await runtime.QuietBoard.TrunkBuildAsync(
                        new TrunkBuildRequest(
                            checkout.Remote!, heads.Trunk, sha, reran ? BuildVerdicts.Pending : read.Verdict,
                            read.Failing.Select(f => new FailingCheckDto(f.Name, f.Url)).ToList(),
                            runtime.RunnerName, Reran: reran),
                        ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a verdict the board refused is asked
                    // again next interval.
                    complain($"hatch: the board would not take the trunk build in {name} - {e.Message}");
                    continue;
                }

                var concluded = kept is not null
                    ? ConcludedTrunk(kept)
                    : read.Verdict is BuildVerdicts.Passed or BuildVerdicts.Failed;
                var verdict = kept?.Verdict ?? read.Verdict;
                if (!concluded)
                {
                    _failedAt.Remove(checkout.Path);
                    _noneTrunkAt.Remove(checkout.Path);
                }
                else if (verdict == BuildVerdicts.Failed)
                {
                    _failedAt[checkout.Path] = (sha, now);
                    _noneTrunkAt.Remove(checkout.Path);
                }
                else if (verdict == BuildVerdicts.None)
                {
                    _noneTrunkAt[checkout.Path] = (sha, now);
                    _failedAt.Remove(checkout.Path);
                }
                else
                {
                    _seenTrunk[checkout.Path] = sha;
                    _failedAt.Remove(checkout.Path);
                    _noneTrunkAt.Remove(checkout.Path);
                }

                if (reran)
                {
                    runtime.Say.Line($"hatch: {TrunkWords(heads.Trunk, sha, read)} - re-running");
                }
                else
                {
                    if (matched is null || matched.Sha != sha || matched.Verdict != read.Verdict)
                        runtime.Say.Line($"hatch: {TrunkWords(heads.Trunk, sha, read)}");

                    if (read.Verdict == BuildVerdicts.Failed && !alreadyFailed && kept is { BugIssueKey: null }
                        && kept.ProjectKey is { } boundProjectKey && runtime.Readout.Drives(boundProjectKey))
                    {
                        try
                        {
                            var filed = await runtime.QuietBoard.TrunkBuildBugAsync(kept.Id, ct);
                            if (filed is not null)
                            {
                                // A board older than the field leaves it null, which reads as filed.
                                var outcome = filed.TrunkFixWhy == "elected" ? $"{filed.Key} carries the fix" : $"filed {filed.Key}";
                                runtime.Say.Line($"hatch: {TrunkWords(heads.Trunk, sha, read)} - {outcome}");
                            }
                        }
                        catch (HatchException e) when (e.Status == HttpStatusCode.BadRequest)
                        {
                            // The project has auto-filing off, or lost its repository
                            // binding since the PUT above - the server's own "no," not a
                            // fault.
                        }
                        catch (HatchException e)
                        {
                            complain($"hatch: could not file a bug for the trunk build in {name} - {e.Message}");
                        }
                    }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                complain($"hatch: could not read the trunk build in {name} - {e.Message}");
            }
        }
    }

    /// <summary>
    /// The playbook-file half: for every checkout with an origin, read the
    /// path the board's own answer names off its trunk once per moved sha,
    /// and put what it found to the board - a real forge link where <c>gh
    /// browse</c> can give one. Matched by remote and trunk name rather than
    /// ridden in on a review row, and read once for the whole poll rather
    /// than once per checkout, the same as <see cref="ReadTrunksAsync"/> -
    /// run whether or not any project reads the file.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ReadTrunksAsync"/>, which never touches git, this
    /// half fetches once a checkout's playbook file is due to be read, the
    /// same fetch <see cref="CheckMergesAsync"/> takes. Throws nothing out of
    /// the poll: every failure is one line and nothing more.
    /// </remarks>
    private async Task ReadPlaybookFilesAsync(
        Runtime runtime, Action<string> complain, Dictionary<string, RemoteHeads?> headsByPath,
        CancellationToken ct)
    {
        var checkouts = runtime.Checkouts.Where(c => c.Remote is not null).ToList();
        if (checkouts.Count == 0) return;

        PlaybookFilesDto stored;
        try
        {
            stored = await runtime.QuietBoard.PlaybookFilesAsync(ct);
        }
        catch (HatchException e)
        {
            complain($"hatch: could not read the board's playbook files - {e.Message}");
            return;
        }

        foreach (var checkout in checkouts)
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));

            try
            {
                var workspace = runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch);

                RemoteHeads? heads;
                if (!headsByPath.TryGetValue(checkout.Path, out heads))
                {
                    heads = workspace.Heads();
                    headsByPath[checkout.Path] = heads;
                    if (heads is null)
                    {
                        complain($"hatch: origin did not answer for {name}, so its playbook file was not checked");
                        continue;
                    }
                }

                if (heads?.TrunkSha is not { } sha) continue;

                if (_seenPlaybookFile.TryGetValue(checkout.Path, out var seen) && seen == sha) continue;

                var matched = stored.Files.FirstOrDefault(f => f.Remote == checkout.Remote && f.Trunk == heads.Trunk);

                if (matched?.Sha == sha)
                {
                    _seenPlaybookFile[checkout.Path] = sha;
                    continue;
                }

                if (!workspace.Fetch())
                {
                    complain($"hatch: could not fetch from origin for {name}, so its playbook file was not checked");
                    continue;
                }

                var blob = workspace.ReadBlob(heads.Trunk, stored.Path);
                if (blob.Outcome == BlobOutcome.Failed)
                {
                    complain($"hatch: could not read {stored.Path} in {name} - {blob.Why}");
                    continue;
                }

                var content = blob.Outcome == BlobOutcome.Found ? Convert.ToBase64String(blob.Content!) : null;
                var url = await runtime.Forge(checkout.Path, matched?.Canonical).FileUrlAsync(stored.Path, heads.Trunk, ct);

                try
                {
                    await runtime.QuietBoard.PlaybookFileAsync(
                        new PlaybookFileRequest(checkout.Remote!, heads.Trunk, sha, content, url, runtime.RunnerName), ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a write the board refused is asked
                    // again next interval.
                    complain($"hatch: could not put the playbook file in {name} - {e.Message}");
                    continue;
                }

                _seenPlaybookFile[checkout.Path] = sha;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                complain($"hatch: could not check the playbook file in {name} - {e.Message}");
            }
        }
    }

    /// <summary>
    /// The dependency-file half: for every checkout with an origin, read the
    /// path the board's own answer names off its trunk once per moved sha,
    /// and put what it found to the board - a real forge link where <c>gh
    /// browse</c> can give one. Matched by remote and trunk name rather than
    /// ridden in on a review row, and read once for the whole poll rather
    /// than once per checkout, the same as <see cref="ReadTrunksAsync"/> -
    /// run whether or not any project reads the file.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ReadTrunksAsync"/>, which never touches git, this
    /// half fetches once a checkout's dependency file is due to be read, the
    /// same fetch <see cref="CheckMergesAsync"/> takes. Throws nothing out of
    /// the poll: every failure is one line and nothing more.
    /// </remarks>
    private async Task ReadDependencyFilesAsync(
        Runtime runtime, Action<string> complain, Dictionary<string, RemoteHeads?> headsByPath,
        CancellationToken ct)
    {
        var checkouts = runtime.Checkouts.Where(c => c.Remote is not null).ToList();
        if (checkouts.Count == 0) return;

        DependencyFilesDto stored;
        try
        {
            stored = await runtime.QuietBoard.DependencyFilesAsync(ct);
        }
        catch (HatchException e)
        {
            complain($"hatch: could not read the board's dependency files - {e.Message}");
            return;
        }

        foreach (var checkout in checkouts)
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));

            try
            {
                var workspace = runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch);

                RemoteHeads? heads;
                if (!headsByPath.TryGetValue(checkout.Path, out heads))
                {
                    heads = workspace.Heads();
                    headsByPath[checkout.Path] = heads;
                    if (heads is null)
                    {
                        complain($"hatch: origin did not answer for {name}, so its dependency file was not checked");
                        continue;
                    }
                }

                if (heads?.TrunkSha is not { } sha) continue;

                if (_seenDependencyFile.TryGetValue(checkout.Path, out var seen) && seen == sha) continue;

                var matched = stored.Files.FirstOrDefault(f => f.Remote == checkout.Remote && f.Trunk == heads.Trunk);

                if (matched?.Sha == sha)
                {
                    _seenDependencyFile[checkout.Path] = sha;
                    continue;
                }

                if (!workspace.Fetch())
                {
                    complain($"hatch: could not fetch from origin for {name}, so its dependency file was not checked");
                    continue;
                }

                var blob = workspace.ReadBlob(heads.Trunk, stored.Path);
                if (blob.Outcome == BlobOutcome.Failed)
                {
                    complain($"hatch: could not read {stored.Path} in {name} - {blob.Why}");
                    continue;
                }

                var content = blob.Outcome == BlobOutcome.Found ? Convert.ToBase64String(blob.Content!) : null;
                var url = await runtime.Forge(checkout.Path, matched?.Canonical).FileUrlAsync(stored.Path, heads.Trunk, ct);

                DependencyFileDto? held;
                try
                {
                    held = await runtime.QuietBoard.DependencyFileAsync(
                        new DependencyFileRequest(checkout.Remote!, heads.Trunk, sha, content, url, runtime.RunnerName), ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a write the board refused is asked
                    // again next interval.
                    complain($"hatch: could not put the dependency file in {name} - {e.Message}");
                    continue;
                }

                _seenDependencyFile[checkout.Path] = sha;

                // A declaration that changed mid-night is met now, not at the next restart.
                if (runtime.Provision is { } provision && held is { State: Provision.ParsedState })
                {
                    await provision.EnsureAsync(
                        held.Entries.Select(entry => new DeclaredDependency(entry.Id, entry.Version)).ToList(), ct);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                complain($"hatch: could not check the dependency file in {name} - {e.Message}");
            }
        }
    }

    /// <summary>
    /// The changelog half: for every checkout whose repository a project elects
    /// for a changelog, reads <c>.hatch/changelog.yml</c> off the trunk and
    /// puts its exact bytes - once per sha. The board judges them against its
    /// own projection and, where the file is behind, files the task.
    /// </summary>
    /// <remarks>
    /// The same shape as <see cref="ReadDependencyFilesAsync"/>, narrowed to
    /// the elected checkouts. Throws nothing out of the poll: every failure is
    /// one line and nothing more, and a put the board refused is asked again
    /// next poll.
    /// </remarks>
    private async Task ReadChangelogFilesAsync(
        Runtime runtime, Action<string> complain, Dictionary<string, RemoteHeads?> headsByPath,
        CancellationToken ct)
    {
        var checkouts = runtime.Checkouts.Where(c => c.Remote is not null).ToList();
        if (checkouts.Count == 0) return;

        ChangelogFilesDto stored;
        try
        {
            stored = await runtime.QuietBoard.ChangelogFilesAsync(checkouts.Select(c => c.Remote!), ct);
        }
        catch (HatchException e)
        {
            complain($"hatch: could not read the board's changelog files - {e.Message}");
            return;
        }

        var elected = (stored.ElectedRemotes ?? []).ToHashSet();

        foreach (var checkout in checkouts.Where(c => elected.Contains(c.Remote!)))
        {
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));

            try
            {
                var workspace = runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch);

                RemoteHeads? heads;
                if (!headsByPath.TryGetValue(checkout.Path, out heads))
                {
                    heads = workspace.Heads();
                    headsByPath[checkout.Path] = heads;
                    if (heads is null)
                    {
                        complain($"hatch: origin did not answer for {name}, so its changelog file was not checked");
                        continue;
                    }
                }

                if (heads?.TrunkSha is not { } sha) continue;

                if (_seenChangelogFile.TryGetValue(checkout.Path, out var seen) && seen == sha) continue;

                var matched = stored.Files.FirstOrDefault(f => f.Remote == checkout.Remote && f.Trunk == heads.Trunk);

                if (matched?.Sha == sha)
                {
                    _seenChangelogFile[checkout.Path] = sha;
                    continue;
                }

                if (!workspace.Fetch())
                {
                    complain($"hatch: could not fetch from origin for {name}, so its changelog file was not checked");
                    continue;
                }

                var blob = workspace.ReadBlob(heads.Trunk, stored.Path);
                if (blob.Outcome == BlobOutcome.Failed)
                {
                    complain($"hatch: could not read {stored.Path} in {name} - {blob.Why}");
                    continue;
                }

                var content = blob.Outcome == BlobOutcome.Found ? Convert.ToBase64String(blob.Content!) : null;
                var url = await runtime.Forge(checkout.Path, matched?.Canonical).FileUrlAsync(stored.Path, heads.Trunk, ct);

                try
                {
                    await runtime.QuietBoard.ChangelogFileAsync(
                        new ChangelogFileRequest(checkout.Remote!, heads.Trunk, sha, content, url, runtime.RunnerName), ct);
                }
                catch (HatchException e)
                {
                    // Not remembered: a write the board refused is asked
                    // again next interval.
                    complain($"hatch: could not put the changelog file in {name} - {e.Message}");
                    continue;
                }

                _seenChangelogFile[checkout.Path] = sha;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                complain($"hatch: could not check the changelog file in {name} - {e.Message}");
            }
        }
    }

    /// <summary>The first 7 characters of a sha, for a terminal line - unchanged where it is shorter.</summary>
    private static string Short(string sha) => sha.Length > 7 ? sha[..7] : sha;

    /// <summary>The trunk equivalent of the build half's vouching: <c>passed</c>, and <c>none</c> past its window while the board's reading is younger than <see cref="ConcludedNoneInterval"/>. A stored <c>failed</c> vouches for nothing, because it is read again every <see cref="FailedTrunkInterval"/>.</summary>
    private static bool VouchesTrunk(TrunkBuildDto? stored, string sha, DateTimeOffset now) =>
        stored is not null && stored.Sha == sha && ConcludedTrunk(stored)
        && (stored.Verdict == BuildVerdicts.Passed
            || (stored.Verdict == BuildVerdicts.None && now - stored.CheckedAt < ConcludedNoneInterval));

    /// <summary>The trunk equivalent of <see cref="Concluded"/>.</summary>
    private static bool ConcludedTrunk(TrunkBuildDto check) => check.Verdict switch
    {
        BuildVerdicts.Passed or BuildVerdicts.Failed => true,
        BuildVerdicts.None => check.CheckedAt - check.ShaSince >= NoneWindow,
        _ => false,
    };

    /// <summary>The trunk equivalent of <see cref="BuildWords"/>: <c>main build on 1a2b3c4 failed (api, CI)</c>.</summary>
    private static string TrunkWords(string trunk, string sha, BuildRead read)
    {
        var at = sha.Length > 7 ? sha[..7] : sha;

        return read.Verdict switch
        {
            BuildVerdicts.Failed => $"{trunk} build on {at} failed ({string.Join(", ", read.Failing.Select(f => f.Name))})",
            BuildVerdicts.Passed => $"{trunk} build on {at} passed",
            BuildVerdicts.Pending => $"{trunk} build on {at} is still running",
            _ => $"{trunk} build on {at} - no checks ran",
        };
    }

    /// <summary>
    /// Whether a merging row's pull request names a head other than the branch
    /// tip. An unset head counts as matching, so a board that predates it gets
    /// the review row's rule.
    /// </summary>
    private static bool HeadDiffers(Target target, string sha) =>
        target.PullRequestHeadSha is { } head && !string.Equals(head, sha, StringComparison.Ordinal);

    /// <summary>
    /// Whether the board's stored build still vouches for a sha: the row-blind
    /// rule the merge train's own head-build read uses (<see cref="MergeTrain"/>),
    /// since it already holds the one current sha from the head's clean merge
    /// check and has no <see cref="Target"/> to ask the merging row's rule of.
    /// </summary>
    internal static bool VouchesBuild(BuildCheckDto? stored, string sha) =>
        stored is not null && stored.Sha == sha && Concluded(stored);

    /// <summary>
    /// Whether a verdict is past asking about, short of a re-run: <c>passed</c>
    /// and <c>failed</c> always, <c>none</c> once it was read ten minutes or more
    /// after the board first heard about the sha. <c>CheckedAt</c> and not now:
    /// it stops asking only after a read that was itself taken past the window.
    /// The row-blind rule - what the merge train's own head-build read uses,
    /// and what a review row's rule in <see cref="Concluded(BuildCheckDto,Target,string)"/>
    /// reduces to.
    /// </summary>
    internal static bool Concluded(BuildCheckDto check) => check.Verdict switch
    {
        BuildVerdicts.Passed or BuildVerdicts.Failed => true,
        BuildVerdicts.None => check.CheckedAt - check.ShaSince >= NoneWindow,
        _ => false,
    };

    /// <summary>
    /// The row-aware version <see cref="ReadBuildsAsync"/> asks: a review row is
    /// exactly <see cref="Concluded(BuildCheckDto)"/>; a merging row counts the
    /// window from the later of <c>ShaSince</c> and the pull request reaching
    /// the sha, and is never concluded while the pull request names another
    /// head.
    /// </summary>
    private static bool Concluded(BuildCheckDto check, Target target, string sha)
    {
        if (!target.Merging) return Concluded(check);

        switch (check.Verdict)
        {
            case BuildVerdicts.Passed or BuildVerdicts.Failed:
                return true;
            case BuildVerdicts.None:
                if (HeadDiffers(target, sha)) return false;
                var since = target.PullRequestHeadSince is { } head && head > check.ShaSince ? head : check.ShaSince;
                return check.CheckedAt - since >= NoneWindow;
            default:
                return false;
        }
    }

    /// <summary>A line for the terminal: <c>HA-12 build on 1a2b3c4 failed (api, CI)</c>.</summary>
    internal static string BuildWords(string key, string sha, BuildRead read)
    {
        var at = sha.Length > 7 ? sha[..7] : sha;

        return read.Verdict switch
        {
            BuildVerdicts.Failed => $"{key} build on {at} failed ({string.Join(", ", read.Failing.Select(f => f.Name))})",
            BuildVerdicts.Passed => $"{key} build on {at} passed",
            BuildVerdicts.Pending => $"{key} build on {at} is still running",
            _ => $"{key} build on {at} - no checks ran",
        };
    }

    /// <summary>
    /// Whether the board's stored verdict is still about what origin has: it
    /// names the one branch the key claims, at the trunk's and the branch's
    /// shas as they are now. Only <c>clean</c> and <c>conflicted</c> can - the
    /// other two carry no branch sha to compare.
    /// </summary>
    private static bool Vouches(MergeCheckDto? stored, RemoteHeads heads, string key, string? recordedBranch)
    {
        if (stored is not { Verdict: MergeVerdicts.Clean or MergeVerdicts.Conflicted, Branch: { } branch }) return false;
        if (stored.Verdict == MergeVerdicts.Clean && stored.HoldsTrunk is null) return false;

        return heads.Candidates(key, recordedBranch) is [var only]
            && only == branch
            && stored.BranchSha == heads.Shas[only]
            && stored.TrunkSha == heads.TrunkSha
            && stored.Trunk == heads.Trunk;
    }
}
