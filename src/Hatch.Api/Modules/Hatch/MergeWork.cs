namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What an issue in the merge column is waiting on, decided the way
/// <see cref="ReviewWork"/> decides it for review: from what runners have
/// reported about its branch. Unlike <see cref="ReviewWork.Judgement"/>,
/// <see cref="Judgement.Sentence"/> is never null - nothing in this column is
/// ever clear for an agent, since the whole point of the column (HA-289) is
/// that no agent runs here. Merging a branch that holds the trunk is a person's
/// call, which this judge defers; updating one that does not is the runner's
/// own, named by this sentence. A project that turns
/// <see cref="EfHatchProject.UpdateBeforeMerge"/> off skips the update: a
/// branch that merges cleanly and whose build passes is merged as it stands.
/// While a trunk is failing and an issue is named as its fix (HA-3293), a row
/// that would be brought current from it, or whose build fails only checks the
/// trunk has failed, is held rather than pushed or sent back: the fault is the
/// trunk's, not the branch's. The fix issue itself is judged as it always was.
/// </summary>
public static class MergeWork
{
    /// <summary>The kind of work an issue in the merge column is, and why it is not work where it is not. <see cref="Reason"/> is one of <see cref="MergeReasons"/>, so a read need not guess a state from the words of <see cref="Sentence"/>. <see cref="Question"/> is the one of <see cref="MergeQuestions"/> that decided it (empty for a Ready row), and <see cref="Asked"/> the ones the judge passed on its own walk, in the order it asked them. Neither changes an answer.</summary>
    public readonly record struct Judgement(string Kind, string Sentence, string Reason = "", string Question = "", IReadOnlyList<string>? Asked = null);

    /// <summary>How long a build check that reads <c>none</c> is given before its wait reads as stuck rather than settling, matching the CLI poll's own <c>NoneWindow</c> for the same reason: a push's checks take a few seconds to appear.</summary>
    public static readonly TimeSpan SettleWindow = TimeSpan.FromMinutes(10);

    /// <summary>How long the forge's pull request state may lag behind the branch it is about before the wait for it to catch up reads as stuck rather than settling.</summary>
    public static readonly TimeSpan ForgeCatchUpWindow = TimeSpan.FromMinutes(15);

    /// <remarks>
    /// <paramref name="outages"/> and <paramref name="issueKey"/> are the trunk
    /// outage rule's inputs. Both are no-ops when <paramref name="outages"/> is
    /// null, and for the row whose own key is the outage's fix issue, which is
    /// judged as if the trunk were passing. A conflicted branch is pushed back
    /// whatever the trunk is doing.
    /// </remarks>
    public static Judgement Judge(
        IReadOnlyList<EfHatchProjectRepository> bound,
        IReadOnlyList<EfHatchMergeCheck> merges,
        IReadOnlyList<EfHatchBuildCheck> builds,
        DateTimeOffset? pullRequestClosedAt,
        bool checksRequired,
        string? mergeState,
        string? mergeStateSha,
        DateTimeOffset now,
        string? reviewColumn = null,
        DateTimeOffset? pullRequestHeadSince = null,
        string? recordedBranch = null,
        string? fleetLacks = null,
        bool updateBeforeMerge = true,
        TrunkOutageMap? outages = null,
        string? issueKey = null)
    {
        // The questions the walk has passed so far, in the order it asked them.
        var asked = new List<string>();

        Judgement Hold(string why, string reason, string question) =>
            new(WorkKinds.Hold, why, reason, question, asked.ToArray());

        Judgement Pending(string why, string reason, string question) =>
            new(WorkKinds.Pending, why, reason, question, asked.ToArray());

        if (pullRequestClosedAt is not null)
            return Hold("its pull request was closed without merging", MergeReasons.Closed, MergeQuestions.PrOpen);

        if (mergeState == MergeStates.Draft)
            return Hold("its pull request is a draft", MergeReasons.Draft, MergeQuestions.PrOpen);

        asked.Add(MergeQuestions.PrOpen);

        var counted = ReviewWork.Counted(bound, merges);

        if (counted.Count == 0)
            return Pending($"no runner has checked its branch against {bound.FirstOrDefault()?.BaseBranch ?? "the trunk"} yet", MergeReasons.Unchecked, MergeQuestions.Checked);

        asked.Add(MergeQuestions.Checked);

        if (counted.Any(v => v.Verdict == MergeVerdicts.Conflicted))
            return new Judgement(WorkKinds.Pushback, $"its branch conflicts with the trunk - back to {reviewColumn ?? "review"} to fix it", MergeReasons.Conflict, MergeQuestions.Conflict, asked.ToArray());

        asked.Add(MergeQuestions.Conflict);

        if (counted.Any(v => v.Verdict == MergeVerdicts.Ambiguous))
            return Hold("more than one branch on origin is named for it - delete the ones that are not its branch", MergeReasons.Ambiguous, MergeQuestions.OneBranch);

        if (counted.All(v => v.Verdict == MergeVerdicts.None))
            return Hold(ReviewWork.NoBranchOnOrigin(counted, recordedBranch, issueKey), MergeReasons.NoBranch, MergeQuestions.OneBranch);

        asked.Add(MergeQuestions.OneBranch);

        var clean = counted.Where(v => v.Verdict == MergeVerdicts.Clean).ToList();
        var trunk = clean[0].Trunk;

        Judgement MergeOr(string sentence)
        {
            // Only the passing paths and the "requires no checks" paths come here:
            // by now the build has finished, and what is left is whether it passed.
            asked.Add(MergeQuestions.BuildFinished);
            asked.Add(MergeQuestions.BuildPassed);

            if (clean.FirstOrDefault(m => m.PlaybookFilePath is not null) is { PlaybookFilePath: { } path })
                return Hold($"its pull request changes {path} - a person merges it on the forge after reading it", MergeReasons.PlaybookFile, MergeQuestions.ProtectedFile);

            if (clean.FirstOrDefault(m => m.DependencyFilePath is not null) is { DependencyFilePath: { } dependencyPath })
            {
                var why = $"its pull request changes {dependencyPath} - a person merges it on the forge after reading it";
                return Hold(fleetLacks is null ? why : $"{why} - {fleetLacks}", MergeReasons.DependencyFile, MergeQuestions.ProtectedFile);
            }

            asked.Add(MergeQuestions.ProtectedFile);

            return new Judgement(WorkKinds.Merge, sentence, MergeReasons.Ready, "", asked.ToArray());
        }

        // The builds that are about the branch as the merge check read it. A
        // repository with no build verdict at all is not in either list: it
        // says nothing, which is the sentence it has always had.
        var builtAt = builds.Where(b => clean.Any(m => m.Canonical == b.Canonical)).ToList();
        var about = ReviewWork.AboutTheBranch(clean, builtAt);

        // A trunk's outage, where one names an issue other than this row's own as its fix.
        TrunkOutage? OutageOn(string canonical, string trunkBranch) =>
            outages?.For(canonical, trunkBranch) is { } outage
            && !string.Equals(outage.FixIssueKey, issueKey, StringComparison.Ordinal)
                ? outage
                : null;

        var failedBuilds = about.Where(b => b.Verdict == BuildVerdicts.Failed).ToList();
        if (failedBuilds.Count > 0)
        {
            // Each failed build is the open outage's (every check it fails is one the
            // trunk has failed), the ended outage's (the same, once the trunk passes
            // again and the branch is not already current), or the branch's own.
            var endedCovered = new List<EfHatchBuildCheck>();
            EfHatchBuildCheck? uncovered = null;
            foreach (var b in failedBuilds)
            {
                var merge = clean.First(m => m.Canonical == b.Canonical);
                var names = EfHatchBuildCheck.ReadFailing(b.Failing).Select(f => f.Name).ToList();
                var outage = OutageOn(b.Canonical, merge.Trunk);
                if (names.Count > 0 && outage is not null && names.All(n => outage.Checks.Contains(n)))
                    continue;

                if (outages?.Ended(b.Canonical, merge.Trunk) is { } ended && ended.Covers(b, merge))
                {
                    endedCovered.Add(b);
                    continue;
                }

                uncovered = b;
                break;
            }

            if (uncovered is not null)
                return new Judgement(WorkKinds.Pushback, $"its build on {Short(uncovered.Sha)} failed - back to {reviewColumn ?? "review"} to fix it", MergeReasons.BuildFailed, MergeQuestions.BuildFailed, asked.ToArray());

            // The trunk passes again and the branch is behind it: bringing it current
            // is the only fix, so the project's own update setting does not apply.
            if (endedCovered.Count > 0)
            {
                var ended = endedCovered[0];
                var endedTrunk = clean.First(m => m.Canonical == ended.Canonical).Trunk;
                return new Judgement(WorkKinds.Update, $"bringing its branch current from {endedTrunk} - its build on {Short(ended.Sha)} failed as {endedTrunk} did", MergeReasons.TrunkPassed, MergeQuestions.BuildFailed, asked.ToArray());
            }

            var first = failedBuilds[0];
            var firstTrunk = clean.First(m => m.Canonical == first.Canonical).Trunk;
            var heldBy = OutageOn(first.Canonical, firstTrunk)!;
            var checks = string.Join(", ", EfHatchBuildCheck.ReadFailing(first.Failing).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal));
            return Hold($"its build on {Short(first.Sha)} fails as {firstTrunk} does ({checks}) - waiting for {heldBy.FixIssueKey} to fix the trunk", MergeReasons.TrunkBuild, MergeQuestions.BuildFailed);
        }

        asked.Add(MergeQuestions.BuildFailed);

        var tip = clean[0];

        if (mergeStateSha is not null && !clean.Any(m => string.Equals(m.BranchSha, mergeStateSha, StringComparison.Ordinal)))
        {
            var aboutTip = builds.FirstOrDefault(b => b.Canonical == tip.Canonical && b.Sha == tip.BranchSha);
            if (aboutTip is not null && now - aboutTip.ShaSince >= ForgeCatchUpWindow)
                return Hold($"its pull request has not caught up with its branch in {ForgeCatchUpWindow.TotalMinutes:N0} minutes - it names {Short(mergeStateSha)}, its branch is at {Short(tip.BranchSha)}", MergeReasons.ForgeStalled, MergeQuestions.ForgeCaughtUp);

            return Pending($"waiting for the forge to catch up with its branch - its pull request names {Short(mergeStateSha)}, its branch is at {Short(tip.BranchSha)}", MergeReasons.ForgeCatchingUp, MergeQuestions.ForgeCaughtUp);
        }

        asked.Add(MergeQuestions.ForgeCaughtUp);

        // Off, a branch behind the trunk is judged as it stands: its clean merge
        // check says it merges without a conflict, and its own build is the one
        // that counts. The trunk's build after the merge catches what that misses.
        var holds = clean.All(m => m.HoldsTrunk == true);
        if (!holds && updateBeforeMerge)
        {
            var behind = clean.First(m => m.HoldsTrunk != true);
            if (OutageOn(behind.Canonical, behind.Trunk) is { } outage)
                return Hold($"{behind.Trunk} is failing and {outage.FixIssueKey} is fixing it - its branch is brought current once {behind.Trunk} passes", MergeReasons.TrunkFailing, MergeQuestions.HoldsTrunk);

            return new Judgement(WorkKinds.Update, $"bringing its branch current from {trunk}", MergeReasons.BehindTrunk, MergeQuestions.HoldsTrunk, asked.ToArray());
        }

        // The judge does not ask this where the project turns the update off.
        if (updateBeforeMerge)
            asked.Add(MergeQuestions.HoldsTrunk);

        var stands = holds ? $"its branch holds {trunk}" : $"its branch merges cleanly with {trunk}";

        if (about.FirstOrDefault(b => b.Verdict == BuildVerdicts.Pending) is { } running)
            return Pending($"its build on {Short(running.Sha)} is still running", MergeReasons.BuildRunning, MergeQuestions.BuildFinished);

        if (builtAt.Except(about).FirstOrDefault() is { } stale)
        {
            // The sha the merge check read is the one nobody has read a build on.
            var read = clean.First(m => m.Canonical == stale.Canonical).BranchSha;
            return Pending($"no runner has read its build on {Short(read)} yet", MergeReasons.BuildUnread, MergeQuestions.BuildFinished);
        }

        if (builtAt.Count == 0)
            return Pending($"{stands} - no checks have run on it yet", MergeReasons.NoChecksYet, MergeQuestions.BuildFinished);

        if (about.All(b => b.Verdict == BuildVerdicts.Passed))
            return MergeOr($"{stands} and its build passes");

        DateTimeOffset Since(EfHatchBuildCheck b) => BuildSince(b, pullRequestHeadSince, mergeStateSha);

        if (!about.All(b => now - Since(b) >= SettleWindow))
            return Pending($"{stands} and no checks ran on it", MergeReasons.NoChecksRan, MergeQuestions.BuildFinished);

        if (!checksRequired)
            return MergeOr($"{stands}; this project requires no checks");

        // The forge's state is about one sha; it says nothing of a branch that has moved since.
        var judgedSha = mergeStateSha is not null
            && clean.Any(m => string.Equals(m.BranchSha, mergeStateSha, StringComparison.Ordinal));

        if (judgedSha && mergeState == MergeStates.Clean)
            return MergeOr($"{stands}, no checks ran on it, and nothing is required of it");

        if (judgedSha && mergeState == MergeStates.Blocked)
            return Hold($"{stands} and no checks ran on it - its pull request is blocked by the repository's rules", MergeReasons.ChecksMissing, MergeQuestions.BuildFinished);

        return Hold($"{stands} and no checks ran on it", MergeReasons.ChecksMissing, MergeQuestions.BuildFinished);
    }

    /// <summary>When a build check's wait is counted from: the pull request's head, if that is later and is the sha the build is about.</summary>
    private static DateTimeOffset BuildSince(EfHatchBuildCheck b, DateTimeOffset? pullRequestHeadSince, string? mergeStateSha) =>
        pullRequestHeadSince is { } since
        && mergeStateSha is not null
        && string.Equals(mergeStateSha, b.Sha, StringComparison.Ordinal)
        && since > b.ShaSince
            ? since
            : b.ShaSince;

    /// <summary>
    /// The earliest instant after <paramref name="now"/> at which
    /// <see cref="Judge"/> could answer differently with nothing written,
    /// because one of its two windows runs out: a build's wait for the forge
    /// (<see cref="ForgeCatchUpWindow"/>) or for its checks to appear
    /// (<see cref="SettleWindow"/>). Null when no window is still open.
    /// </summary>
    /// <remarks>
    /// Taken over every build the row has, whether or not the branch the judge
    /// walks reaches the window, so it can be earlier than the true flip and
    /// never later: an answer that ends early is only built again.
    /// </remarks>
    public static DateTimeOffset? NextFlip(
        IEnumerable<EfHatchBuildCheck> builds, DateTimeOffset? pullRequestHeadSince, string? mergeStateSha, DateTimeOffset now)
    {
        DateTimeOffset? earliest = null;
        foreach (var b in builds)
        {
            foreach (var at in new[] { b.ShaSince + ForgeCatchUpWindow, BuildSince(b, pullRequestHeadSince, mergeStateSha) + SettleWindow })
                if (at > now && (earliest is null || at < earliest)) earliest = at;
        }

        return earliest;
    }

    private static string Short(string? sha) => sha is null ? "" : sha.Length > 7 ? sha[..7] : sha;
}

/// <summary>
/// Why <see cref="MergeWork.Judge"/> answered as it did: one value for each
/// place it returns, so a read of the train never has to guess a state from the
/// words of a sentence. The set is closed; a new return takes a new value.
/// </summary>
public static class MergeReasons
{
    // Merge: nothing stands in the way.
    public const string Ready = "ready";

    // Update: a runner brings the branch current.
    public const string TrunkPassed = "trunk-passed";
    public const string BehindTrunk = "behind-trunk";

    // Pushback: back to review.
    public const string Conflict = "conflict";
    public const string BuildFailed = "build-failed";

    // Hold, for a person.
    public const string Closed = "closed";
    public const string Draft = "draft";
    public const string Ambiguous = "ambiguous";
    public const string NoBranch = "no-branch";
    public const string PlaybookFile = "playbook-file";
    public const string DependencyFile = "dependency-file";
    public const string ForgeStalled = "forge-stalled";
    public const string ChecksMissing = "checks-missing";

    // Hold, for the trunk.
    public const string TrunkBuild = "trunk-build";
    public const string TrunkFailing = "trunk-failing";

    // Pending, a runner moves it.
    public const string Unchecked = "unchecked";
    public const string BuildUnread = "build-unread";

    // Pending, the forge moves it.
    public const string ForgeCatchingUp = "forge-catching-up";
    public const string BuildRunning = "build-running";
    public const string NoChecksYet = "no-checks-yet";
    public const string NoChecksRan = "no-checks-ran";
}

/// <summary>
/// The questions <see cref="MergeWork.Judge"/> asks of a row in the merge
/// column, each named once. A judgement says which one decided it and which it
/// passed on the way. The set is closed; <see cref="Order"/> is the order a
/// reader lays them out in, which the judge's own walk keeps except where the
/// update setting skips <see cref="HoldsTrunk"/>.
/// </summary>
public static class MergeQuestions
{
    public const string PrOpen = "pr-open";
    public const string Checked = "checked";
    public const string Conflict = "conflict";
    public const string OneBranch = "one-branch";
    public const string BuildFailed = "build-failed";
    public const string ForgeCaughtUp = "forge-caught-up";
    public const string HoldsTrunk = "holds-trunk";
    public const string BuildFinished = "build-finished";
    public const string BuildPassed = "build-passed";
    public const string ProtectedFile = "protected-file";

    public static readonly string[] Order =
    [
        PrOpen, Checked, Conflict, OneBranch, BuildFailed, ForgeCaughtUp,
        HoldsTrunk, BuildFinished, BuildPassed, ProtectedFile,
    ];
}
