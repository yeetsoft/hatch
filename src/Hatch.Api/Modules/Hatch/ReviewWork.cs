namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What an issue in review is waiting on, decided from what runners have
/// reported about its branch: conflict work, build work, or nothing an agent has
/// to do - and if nothing, the sentence that says why.
/// </summary>
/// <remarks>
/// <para><b>Code decides, and never a prompt.</b> A runner reports two facts, and
/// this is the one place that says what they mean: whether the branch merges
/// with the trunk (git's answer, taken by the runner) and what the build on the
/// branch's tip came to (<c>gh</c>'s, taken by the runner). Neither is read by the
/// server from a forge.</para>
///
/// <para><b>The order</b> is the order of what a person would do about each, and
/// <b>conflicts come first</b>. An issue whose branch conflicts is conflict work
/// whatever its build says: the merge commit gives the branch a new sha, so the
/// build's answer is about to be stale, and a pull request with a merge conflict
/// often gets no CI run at all.</para>
///
/// <list type="number">
/// <item>An issue that declared it finished with no code (<see cref="NoCode"/>):
/// folded, <i>finished with no code - a person closes it</i>. Asked first, since
/// a declared issue has no counted branch-finding check to say anything else -
/// the declaration is set aside the moment one exists - so this never hides a
/// conflict or a failed build.</item>
/// <item>Any <c>conflicted</c> merge check: <see cref="WorkKinds.Conflicts"/>.</item>
/// <item>No merge check, an ambiguous branch, or no branch at all: folded, with
/// the sentence each has always had. A build is about a branch, and these are
/// the states with no one branch to ask about. A branch a runner found on
/// origin already in the trunk is the exception to "the sentence each has
/// always had": folded, <i>everything on its branch is already in the trunk -
/// declare it finished with no code</i>, and marked a dead end, since no hop
/// carries a row with nothing to merge.</item>
/// <item>For the repositories whose merge check is <c>clean</c>, only build
/// verdicts about that merge check's own branch sha count - a verdict about any
/// other sha says nothing about the branch as it stands. Any <c>failed</c> one:
/// <see cref="WorkKinds.Build"/>, which is the one thing besides a conflict in
/// that column an agent has to do.</item>
/// <item>Where every failed repository's failure is <b>the trunk's</b> - an
/// outage stands on its trunk, the trunk's build names an issue that fixes it, that
/// issue is not this one, and every check the branch's build failed is one the
/// outage has failed - folded, <i>its build on &lt;sha&gt; fails as
/// &lt;trunk&gt; does (&lt;checks&gt;) - waiting for &lt;key&gt; to fix the
/// trunk</i>, and kinded as waiting on that issue (<see cref="Judgement.WaitsOn"/>).
/// A branch that also fails a check the trunk has not failed is still build work,
/// and so is the issue that fixes the trunk, which is how the fix gets written.
/// Asked of the failed builds before the one above, and only where the caller
/// handed the outages over: with none, nothing here changes.</item>
/// <item>Where every failed repository's failure is <b>an ended outage's</b> - the
/// trunk is passing again, the build began before that pass, every check it failed
/// is one the outage failed, and the branch does not already hold the trunk - folded,
/// <i>its build on &lt;sha&gt; failed as &lt;trunk&gt; did - its branch is brought
/// current now that &lt;trunk&gt; passes</i>, and marked <see cref="Judgement.BringCurrent"/>.
/// Asked after the one above, and only where the caller says it may
/// (<c>mayBringCurrent</c>).</item>
/// <item>Any <c>pending</c>: folded, <i>its build on &lt;sha&gt; is still
/// running</i>. Nothing is fixed until every check has concluded.</item>
/// <item>A clean repository whose build verdict is about a different sha than
/// its merge check read: <i>no runner has read its build on &lt;sha&gt;
/// yet</i>.</item>
/// <item>No build verdict at all in any clean repository: today's sentence,
/// unchanged - <i>its branch merges cleanly with &lt;trunk&gt; - nothing for an
/// agent to do</i>. That is also every repository whose builds cannot be read (a
/// runner without <c>gh</c>, one that is not signed in, a host it cannot reach),
/// which must cost nothing.</item>
/// <item>Every counted verdict <c>passed</c>: <i>... and its build passes</i>.</item>
/// <item>Otherwise <c>none</c>: <i>... and no checks ran on it</i>.</item>
/// </list>
///
/// <para>Where the project binds repositories only a verdict for one it still
/// binds counts, for a merge check and a build alike: a verdict about a
/// repository the project let go of is a fact about something nobody is asking
/// about. An unbound project counts every verdict, because it has no list to be
/// measured against.</para>
/// </remarks>
public static class ReviewWork
{
    /// <summary>The kind of work an issue in review is, and why it is not work where it is not.</summary>
    /// <param name="Kind">
    /// <see cref="WorkKinds.Build"/> when no counted merge check conflicts and a
    /// clean repository's build failed on the sha its merge check read;
    /// otherwise <see cref="WorkKinds.Conflicts"/>, which is also what a folded
    /// review row has always kept - nothing reads the kind of a folded row.
    /// </param>
    /// <param name="Fold">Null when there is something for an agent to do.</param>
    /// <param name="Work">What the agent would be asked to do, as a sentence, where <paramref name="Fold"/> is null; null where it is not.</param>
    /// <param name="DeadEnd">
    /// True where the row is folded and nothing will ever carry it past review:
    /// see <see cref="Carry"/>. Its <paramref name="Fold"/> then says so.
    /// </param>
    /// <param name="WaitsOnApprover">
    /// True where the row is folded as clean and idle only because an owner or
    /// approver has not approved it: its issue is below pre-approved, so the
    /// approve hop is not armed. The sentence says the same in words; this is the
    /// mark a caller reads instead of the words.
    /// </param>
    /// <param name="WaitsOn">
    /// The issues a folded row waits on to fix the trunk its failing build fails
    /// as, or null where it waits on none. Set, the row is not a dead end and no
    /// check carries it onward: it moves when the issue it names has.
    /// </param>
    /// <param name="BringCurrent">
    /// True where the row is folded because its failed build is the trunk's own, the
    /// trunk passes again, and the branch only needs bringing current from it. It is a
    /// mark for the driver to act on, not work for a session: the row is folded, waits
    /// on no issue, and no check carries it onward.
    /// </param>
    /// <param name="Reason">
    /// Why a folded row waits, as one of <see cref="ReviewReasons"/>, where the judge names one; null otherwise. The
    /// mark a caller reads instead of the words of <paramref name="Fold"/>.
    /// </param>
    /// <param name="Question">
    /// The one of <see cref="ReviewQuestions"/> that decided the row. It names a place the judge returns from and
    /// changes no answer.
    /// </param>
    /// <param name="Asked">
    /// The questions the judge passed on its own walk, in the order it asked them: never <paramref name="Question"/>,
    /// and always within <see cref="ReviewQuestions.Order"/>.
    /// </param>
    public readonly record struct Judgement(
        string Kind, string? Fold, string? Work = null, bool DeadEnd = false, bool WaitsOnApprover = false,
        IReadOnlyList<long>? WaitsOn = null, bool BringCurrent = false, string? Reason = null,
        string Question = "", IReadOnlyList<string>? Asked = null);

    /// <summary>
    /// What a caller knows about an issue in review that the branch's own facts do
    /// not say: whether either hop that carries an issue out of review could. It
    /// is how a clean, pre-approved row learns it is a dead end - the approve hop
    /// needs a pull request and a merge column, the close hop needs children or a
    /// no-code declaration - rather than waiting on someone who is not coming.
    /// </summary>
    /// <param name="Key">The issue's key, which the sentence names in <c>hatch pr</c>.</param>
    /// <param name="HasPullRequest">A pull request is recorded on the issue.</param>
    /// <param name="HasChildren">The issue has children, which the close hop carries it on.</param>
    /// <param name="MergeColumnAfterReview">The column after review merges a pull request, so recording one would move the issue.</param>
    public readonly record struct Carry(string Key, bool HasPullRequest, bool HasChildren, bool MergeColumnAfterReview);

    /// <summary>
    /// The sentence for a review row held back because its branch is a
    /// contribution's and the project has not said runners work those - see
    /// <see cref="HeldContribution"/>. A pre-approved contribution is the exception.
    /// </summary>
    public const string ContributionHeld = "a contribution's branch is not worked by a runner unless the project says so";

    /// <summary>
    /// Whether a review row is held back as a contribution: the project does not
    /// have runners work contributions, the issue's contribution carries a pull
    /// request, and the judge would otherwise have dispatched it as conflict or
    /// build work, and the contribution was not pre-approved. A row the judge folds
    /// is not held here - it stays where it is.
    /// </summary>
    public static bool HeldContribution(bool runnersWork, string? contributionPullRequestUrl, Judgement judged, bool preApproved) =>
        MayWorkBranch(runnersWork, contributionPullRequestUrl, preApproved) is false && judged.Fold is null;

    /// <summary>
    /// Whether a runner may work the branch: false only for a contribution's branch the
    /// project has not said runners work and that was not pre-approved, which is also
    /// the one a failed-as-the-trunk row is not marked for bringing current. A
    /// pre-approved contribution is worked whatever the project says about the rest.
    /// </summary>
    /// <param name="preApproved">The contribution's record carries a pre-approval; read off the record, not the issue's current level.</param>
    public static bool MayWorkBranch(bool runnersWork, string? contributionPullRequestUrl, bool preApproved) =>
        runnersWork || preApproved || contributionPullRequestUrl is null;

    /// <summary>
    /// Why a row has no unmerged branch on origin. Where a runner found its
    /// branch on origin already in the trunk, that is said, with the way out;
    /// otherwise none is named for its key, or, where its contribution recorded a
    /// head branch, that branch is not there.
    /// </summary>
    /// <param name="none">The counted <c>none</c> verdicts.</param>
    /// <param name="key">The issue's key, for the command it names. A placeholder where the caller has none.</param>
    internal static string NoBranchOnOrigin(IEnumerable<EfHatchMergeCheck> none, string? recordedBranch, string? key = null) =>
        none.FirstOrDefault(v => v.Branch is { Length: > 0 }) is { Branch: { } inTrunk } found
            ? $"everything on its branch `{inTrunk}` is already in {found.Trunk} - declare it finished with no code " +
              $"(`hatch pr {key ?? "<key>"} --clear`, then `hatch pr {key ?? "<key>"} --none \"why\"`)"
            : recordedBranch is { Length: > 0 } branch
                ? $"its recorded branch `{branch}` is not on origin"
                : "no branch on origin is named for it";

    public static Judgement Judge(
        EfHatchIssue issue, IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds,
        string? recordedBranch = null, int preApproval = PreApprovalLevels.PreApproved, Carry? carry = null,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null, bool mayBringCurrent = true) =>
        Judge(issue.NoCode, issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(), merges, builds, recordedBranch, preApproval, carry, trunks, issue.Id, mayBringCurrent);

    /// <summary>
    /// The judgement from the facts alone, for a caller that has projected rows
    /// rather than loaded issues: the issue's no-code declaration and the
    /// repositories its project binds, in sort order.
    /// </summary>
    /// <param name="preApproval">
    /// The issue's effective <see cref="PreApprovalLevels"/>, which decides what a
    /// clean, green row says it waits on. It defaults to preapproved, which adds
    /// nothing: a caller that reads only <see cref="Judgement.Fold"/> or
    /// <see cref="Judgement.Kind"/> need not say.
    /// </param>
    /// <param name="carry">
    /// What the caller knows of the hops that carry an issue out of review. Given,
    /// it lets a clean, pre-approved row with no pull request, no children and a
    /// merge column after review say it is a dead end; left out, every row keeps
    /// the plain sentence, which is right for a caller that reads only
    /// <see cref="Judgement.Fold"/> or <see cref="Judgement.Kind"/>.
    /// </param>
    /// <param name="trunks">
    /// The outage on each trunk the caller's repositories build, keyed on the
    /// repository's canonical form and the trunk's name - see
    /// <see cref="TrunkOutages.ForAsync(HatchContext, IEnumerable{string}, Services.Auth.IActorDirectory, CancellationToken)"/>.
    /// Left out, no failure is the trunk's.
    /// </param>
    /// <param name="issueId">The issue judged, which is never made to wait on its own fix.</param>
    /// <param name="mayBringCurrent">
    /// Whether a branch that failed only as the trunk did may be marked for bringing
    /// current. A caller that holds the row back - a contribution's branch the project
    /// does not have runners work - says no, and the row is judged as it was.
    /// </param>
    public static Judgement Judge(
        string? noCode, IReadOnlyList<EfHatchProjectRepository> bound,
        IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds,
        string? recordedBranch = null, int preApproval = PreApprovalLevels.PreApproved, Carry? carry = null,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null, long issueId = 0,
        bool mayBringCurrent = true)
    {
        // The questions the walk has passed so far, in the order it asked them.
        var asked = new List<string>();

        Judgement Name(Judgement judgement, string question) =>
            judgement with { Question = question, Asked = asked.ToArray() };

        if (NoCode.Declared(noCode)) return Name(Fold(NoCode.Sentence), ReviewQuestions.NoCode);

        asked.Add(ReviewQuestions.NoCode);

        var counted = Counted(bound, merges);

        if (counted.Any(v => v.Verdict == MergeVerdicts.Conflicted))
            return Name(new Judgement(WorkKinds.Conflicts, null,
                $"its branch conflicts with {counted.First(v => v.Verdict == MergeVerdicts.Conflicted).Trunk}"), ReviewQuestions.Conflict);

        asked.Add(ReviewQuestions.Conflict);

        if (counted.Count == 0)
            return Name(Fold($"no runner has checked its branch against {bound.FirstOrDefault()?.BaseBranch ?? "the trunk"} yet", ReviewReasons.Unchecked), ReviewQuestions.Checked);

        asked.Add(ReviewQuestions.Checked);

        if (counted.Any(v => v.Verdict == MergeVerdicts.Ambiguous))
            return Name(Fold("more than one branch on origin is named for it - delete the ones that are not its branch"), ReviewQuestions.OneBranch);

        // A branch already in the trunk is no row any hop carries: it has no
        // pull request that adds anything, so a person declares it finished.
        // Dead end whatever the pre-approval says, since that never helps.
        if (counted.All(v => v.Verdict == MergeVerdicts.None))
        {
            var said = NoBranchOnOrigin(counted, recordedBranch, carry?.Key);
            return Name(counted.Any(v => v.Branch is { Length: > 0 })
                ? Fold(said) with { DeadEnd = true }
                : Fold(said), ReviewQuestions.OneBranch);
        }

        asked.Add(ReviewQuestions.OneBranch);

        var clean = counted.Where(v => v.Verdict == MergeVerdicts.Clean).ToList();
        var trunk = clean[0].Trunk;

        // The builds that are about the branch as the merge check read it. A
        // repository with no build verdict at all is not in either list: it
        // says nothing, which is the sentence it has always had.
        var builtAt = builds.Where(b => clean.Any(m => m.Canonical == b.Canonical)).ToList();
        var about = AboutTheBranch(clean, builtAt);

        if (about.FirstOrDefault(b => b.Verdict == BuildVerdicts.Failed) is { } failed)
        {
            if (TrunkWait(clean, about, trunks, issueId) is { } waiting) return Name(waiting, ReviewQuestions.BuildFailed);

            if (mayBringCurrent && EndedWait(clean, about, trunks) is { } bringCurrent) return Name(bringCurrent, ReviewQuestions.BuildFailed);

            return Name(new Judgement(WorkKinds.Build, null, $"its build on {Short(failed.Sha)} failed"), ReviewQuestions.BuildFailed);
        }

        asked.Add(ReviewQuestions.BuildFailed);

        if (about.FirstOrDefault(b => b.Verdict == BuildVerdicts.Pending) is { } running)
            return Name(Fold($"its build on {Short(running.Sha)} is still running", ReviewReasons.BuildRunning), ReviewQuestions.BuildFinished);

        if (builtAt.Except(about).FirstOrDefault() is { } stale)
        {
            // The sha the merge check read is the one nobody has read a build on.
            var read = clean.First(m => m.Canonical == stale.Canonical).BranchSha;
            return Name(Fold($"no runner has read its build on {Short(read)} yet", ReviewReasons.BuildUnread), ReviewQuestions.BuildFinished);
        }

        asked.Add(ReviewQuestions.BuildFinished);

        var deadEnd = IsDeadEnd(preApproval, carry);

        if (builtAt.Count == 0)
            return Name(deadEnd
                ? DeadEnd($"its branch merges cleanly with {trunk}", carry!.Value.Key)
                : Idle($"its branch merges cleanly with {trunk} - nothing for an agent to do", preApproval), ReviewQuestions.BuildPassed);

        if (!about.All(b => b.Verdict == BuildVerdicts.Passed))
            return Name(Fold($"its branch merges cleanly with {trunk} and no checks ran on it"), ReviewQuestions.BuildPassed);

        return Name(deadEnd
            ? DeadEnd($"its branch merges cleanly with {trunk} and its build passes", carry!.Value.Key)
            : Idle($"its branch merges cleanly with {trunk} and its build passes - nothing for an agent to do", preApproval), ReviewQuestions.BuildPassed);
    }

    /// <summary>
    /// The fold for a branch that fails only as its trunk does, or null where any
    /// failed repository's failure is the branch's own. Every failed build must be
    /// the trunk's: one that is not leaves the row build work, since fixing the
    /// trunk would not make the branch green.
    /// </summary>
    /// <remarks>
    /// "An outage stands" is read from the checks it has failed, not from the
    /// trunk's latest verdict: a pending build on a new sha with no failed check
    /// says nothing, and the outage - and the issue fixing it - stand until a
    /// build passes, which clears both. So a merged fix keeps the fold through
    /// the build that follows it.
    /// </remarks>
    private static Judgement? TrunkWait(
        IReadOnlyList<EfHatchMergeCheck> clean, IReadOnlyList<EfHatchBuildCheck> about,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks, long issueId)
    {
        if (trunks is null || trunks.Count == 0) return null;

        var clauses = new List<string>();
        var fixes = new List<long>();

        foreach (var build in about.Where(b => b.Verdict == BuildVerdicts.Failed))
        {
            var merge = clean.First(m => m.Canonical == build.Canonical && m.BranchSha == build.Sha);
            if (!trunks.TryGetValue((build.Canonical, merge.Trunk), out var outage)
                || outage.FixIssueId is not { } fix || fix == issueId || outage.FixIssueKey is not { } key
                || outage.Checks.Count == 0)
                return null;

            var names = EfHatchBuildCheck.ReadFailing(build.Failing)
                .Select(f => f.Name).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0 || names.Any(n => !outage.Checks.Contains(n, StringComparer.Ordinal)))
                return null;

            clauses.Add($"its build on {Short(build.Sha)} fails as `{merge.Trunk}` does ({string.Join(", ", names)}) - waiting for {key} to fix the trunk");
            fixes.Add(fix);
        }

        return new Judgement(WorkKinds.Conflicts, string.Join("; ", clauses), WaitsOn: fixes.Distinct().ToList());
    }

    /// <summary>
    /// The fold for a branch whose every failed build is the ended outage's: the trunk
    /// passes again and the branch only needs bringing current from it. Null where
    /// any failed build is the branch's own, so the row stays build work.
    /// </summary>
    private static Judgement? EndedWait(
        IReadOnlyList<EfHatchMergeCheck> clean, IReadOnlyList<EfHatchBuildCheck> about,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks)
    {
        if (trunks is null || trunks.Count == 0) return null;

        var clauses = new List<string>();

        foreach (var build in about.Where(b => b.Verdict == BuildVerdicts.Failed))
        {
            var merge = clean.First(m => m.Canonical == build.Canonical && m.BranchSha == build.Sha);
            if (!trunks.TryGetValue((build.Canonical, merge.Trunk), out var outage)
                || outage.Open || outage.Ended is not { } ended || !ended.Covers(build, merge))
                return null;

            clauses.Add($"its build on {Short(build.Sha)} failed as `{merge.Trunk}` did - its branch is brought current now that `{merge.Trunk}` passes");
        }

        return clauses.Count == 0
            ? null
            : new Judgement(WorkKinds.Conflicts, string.Join("; ", clauses), BringCurrent: true);
    }

    /// <summary>
    /// Whether a pre-approved row the judge folds as clean has no hop to carry it:
    /// no pull request for the approve hop, no children for the close hop, and a
    /// merge column for the approve hop to carry a recorded one into. A declared
    /// no-code issue never gets here - it folds first. Below pre-approved the row
    /// waits on a person, which <see cref="WaitsOnApprover"/> says.
    /// </summary>
    private static bool IsDeadEnd(int preApproval, Carry? carry) =>
        preApproval >= PreApprovalLevels.PreApproved
        && carry is { HasPullRequest: false, HasChildren: false, MergeColumnAfterReview: true };

    private static Judgement DeadEnd(string state, string key) =>
        new(WorkKinds.Conflicts,
            $"{state}, but it is pre-approved with no pull request recorded, so nothing carries it past review - " +
            $"record its pull request with `hatch pr {key} <url>`",
            DeadEnd: true);

    /// <summary>The merge verdicts for repositories the project still binds - every one, if it binds none.</summary>
    public static IReadOnlyList<EfHatchMergeCheck> Counted(
        IReadOnlyList<EfHatchProjectRepository> bound, IReadOnlyList<EfHatchMergeCheck> merges) =>
        bound.Count == 0 ? merges : merges.Where(v => bound.Any(r => r.Canonical == v.Canonical)).ToList();

    /// <summary>
    /// The build verdicts about the branch as a clean merge check read it - a
    /// verdict on any other sha says nothing about the branch as it stands.
    /// </summary>
    public static IReadOnlyList<EfHatchBuildCheck> AboutTheBranch(
        IReadOnlyList<EfHatchMergeCheck> clean, IReadOnlyList<EfHatchBuildCheck> builds) =>
        builds.Where(b => clean.Any(m => m.Canonical == b.Canonical && m.BranchSha == b.Sha)).ToList();

    /// <summary>
    /// What a clean, green review row adds to "nothing for an agent to do": that a
    /// person has to approve it. Only the approve hop carries an issue past review,
    /// and only <see cref="PreApprovalLevels.PreApproved"/> arms it, so anything
    /// below that waits on an owner or approver, and express says it does not help.
    /// A preapproved issue that still reaches the fold - no pull request recorded,
    /// or nothing for the merge judge to merge - is not held by an approver, so it
    /// keeps the bare sentence.
    /// </summary>
    private static string WaitsOnApprover(int preApproval) => preApproval switch
    {
        >= PreApprovalLevels.PreApproved => "",
        PreApprovalLevels.Express => "; express does not carry it past review, so it waits for an owner or approver to approve it",
        _ => "; it waits for an owner or approver to approve it",
    };

    /// <summary>
    /// A clean row with nothing for an agent to do, saying - and marking - that a
    /// person has to approve it where its issue is below pre-approved.
    /// </summary>
    private static Judgement Idle(string state, int preApproval) =>
        new(WorkKinds.Conflicts, state + WaitsOnApprover(preApproval), WaitsOnApprover: preApproval < PreApprovalLevels.PreApproved,
            Reason: ReviewReasons.Clean);

    /// <summary>A folded row, which keeps the conflicts kind it has always had.</summary>
    private static Judgement Fold(string why, string? reason = null) => new(WorkKinds.Conflicts, why, Reason: reason);

    private static string Short(string? sha) => sha is null ? "" : sha.Length > 7 ? sha[..7] : sha;
}

/// <summary>
/// Why <see cref="ReviewWork.Judge"/> folded a row, where the reason is one a reader acts on. The values are
/// the marks <see cref="ReviewWork.Judgement.Reason"/> carries, so nothing reads the sentence.
/// </summary>
public static class ReviewReasons
{
    /// <summary>No runner has checked the branch against the trunk yet.</summary>
    public const string Unchecked = "unchecked";

    /// <summary>The branch's build was read on a commit other than the one its merge check read.</summary>
    public const string BuildUnread = "build-unread";

    /// <summary>The branch's build is still running.</summary>
    public const string BuildRunning = "build-running";

    /// <summary>The branch merges cleanly and nothing is left for an agent to do.</summary>
    public const string Clean = "clean";
}

/// <summary>
/// The questions <see cref="ReviewWork.Judge"/> asks of a row in review, each
/// named once, so a judgement says which one decided it and which it passed.
/// The set is closed; <see cref="Order"/> is the order a reader lays them out in.
/// </summary>
public static class ReviewQuestions
{
    public const string NoCode = "no-code";
    public const string Checked = "checked";
    public const string Conflict = "conflict";
    public const string OneBranch = "one-branch";
    public const string BuildFailed = "build-failed";
    public const string BuildFinished = "build-finished";
    public const string BuildPassed = "build-passed";

    public static readonly string[] Order =
    [
        NoCode, Checked, Conflict, OneBranch, BuildFailed, BuildFinished, BuildPassed,
    ];
}
