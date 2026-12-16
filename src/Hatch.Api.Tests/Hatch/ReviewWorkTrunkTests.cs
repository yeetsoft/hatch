using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ReviewWork"/>'s trunk fold: a clean branch that fails only as its trunk
/// does waits for the issue fixing the trunk, rather than being sent a session to
/// fix it again.
/// </summary>
public class ReviewWorkTrunkTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Remote = "https://example.com/o/r";
    private const long Waiting = 20;
    private const long Fixing = 12;

    private static string Canon(string remote) => RemoteIdentity.Canonical(remote).Item1!;

    private static EfHatchMergeCheck Merge(string verdict = MergeVerdicts.Clean, string remote = Remote, string trunk = "main")
    {
        var (canonical, _) = RemoteIdentity.Canonical(remote);
        return new EfHatchMergeCheck
        {
            IssueId = Waiting, Remote = remote, Canonical = canonical!, Trunk = trunk, TrunkSha = new string('a', 40),
            Verdict = verdict, Branch = "aer-20-thing", BranchSha = new string('1', 40),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
    }

    private static EfHatchBuildCheck Build(string verdict, string[] failing, string remote = Remote)
    {
        var (canonical, _) = RemoteIdentity.Canonical(remote);
        return new EfHatchBuildCheck
        {
            IssueId = Waiting, Remote = remote, Canonical = canonical!, Branch = "aer-20-thing", Sha = new string('1', 40),
            ShaSince = Now, Verdict = verdict,
            Failing = EfHatchBuildCheck.WriteFailing(failing.Select(n => new FailingCheckDto(n)).ToList()),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
    }

    private static TrunkOutage Outage(
        string[]? checks = null, bool open = true, long? fix = Fixing, string? key = "AER-12") =>
        new(open, checks ?? ["api"], new string('a', 40), Now, fix is null ? null : key, fix);

    private static IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage> Trunks(
        TrunkOutage outage, string remote = Remote, string trunk = "main") =>
        new Dictionary<(string Canonical, string Trunk), TrunkOutage>
        {
            [(Canon(remote), trunk)] = outage,
        };

    private static ReviewWork.Judgement Judge(
        IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks, long issueId = Waiting) =>
        ReviewWork.Judge(null, [], merges, builds, trunks: trunks, issueId: issueId);

    private const string Sentence =
        "its build on 1111111 fails as `main` does (api) - waiting for AER-12 to fix the trunk";

    [Fact]
    public void ABranchFailingAsTheTrunkDoes_WaitsForTheFix()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage()));

        Assert.Equal(Sentence, judged.Fold);
        Assert.Equal([Fixing], judged.WaitsOn);
        Assert.Null(judged.Work);
        Assert.Equal(ReviewQuestions.BuildFailed, judged.Question);
        Assert.False(judged.DeadEnd);
        Assert.False(judged.WaitsOnApprover);
        Assert.Equal(WorkKinds.Conflicts, judged.Kind);
    }

    [Fact]
    public void ABranchFailingMoreThanTheTrunk_IsStillBuildWork()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api", "web"])], Trunks(Outage()));

        Assert.Null(judged.Fold);
        Assert.Null(judged.WaitsOn);
        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.Equal("its build on 1111111 failed", judged.Work);
    }

    [Fact]
    public void TheIssueFixingTheTrunk_IsBuildWork_WhichIsHowTheFixGetsWritten()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage()), issueId: Fixing);

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void ATrunkBuildingOnANewSha_WithAnOutageStanding_KeepsTheFold()
    {
        // A merged fix leaves the trunk pending on a new sha with no failed check:
        // the verdict no longer reads as failing, but the outage and its fix stand.
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage(open: false)));

        Assert.Equal(Sentence, judged.Fold);
        Assert.Equal([Fixing], judged.WaitsOn);
    }

    [Fact]
    public void ATrunkThatPasses_LeavesNoOutage_AndTheRowIsBuildWorkAgain()
    {
        // A passing verdict clears the outage's checks and lets go of the fix.
        var passed = new TrunkOutage(false, [], new string('c', 40), null, null, null);

        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(passed));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void NoIssueNamed_IsBuildWork_AsToday()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage(fix: null)));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void NoOutagesHandedOver_IsBuildWork_AsToday()
    {
        Assert.Equal(WorkKinds.Build, Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], null).Kind);
        Assert.Equal(WorkKinds.Build, Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage(), trunk: "other")).Kind);
    }

    [Fact]
    public void AConflictedBranch_IsConflictWork_WhateverTheTrunkSays()
    {
        var judged = Judge([Merge(MergeVerdicts.Conflicted)], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage()));

        Assert.Equal(WorkKinds.Conflicts, judged.Kind);
        Assert.Null(judged.Fold);
        Assert.Null(judged.WaitsOn);
        Assert.Equal("its branch conflicts with main", judged.Work);
    }

    [Fact]
    public void AFailedBuildNamingNoCheck_IsBuildWork_SinceNothingSaysItIsTheTrunks()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, [])], Trunks(Outage()));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void AnOutageWithNoFailedCheck_IsNotOneABranchCanFailAs()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(Outage(checks: [])));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void CheckNamesAreComparedByOrdinal()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Failed, ["API"])], Trunks(Outage()));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void SeveralFailedChecks_AllTheTrunks_AreNamedTogether()
    {
        var judged = Judge(
            [Merge()], [Build(BuildVerdicts.Failed, ["api", "web"])], Trunks(Outage(checks: ["api", "web", "lint"])));

        Assert.Equal("its build on 1111111 fails as `main` does (api, web) - waiting for AER-12 to fix the trunk", judged.Fold);
    }

    [Fact]
    public void TwoFailedRepositories_BothTheTrunks_SayOneClauseEach_AndWaitOnEachFix()
    {
        const string other = "https://example.com/o/s";
        var trunks = new Dictionary<(string Canonical, string Trunk), TrunkOutage>
        {
            [(Canon(Remote), "main")] = Outage(),
            [(Canon(other), "main")] = Outage(["web"], fix: 13, key: "AER-13"),
        };

        var judged = Judge(
            [Merge(), Merge(remote: other)],
            [Build(BuildVerdicts.Failed, ["api"]), Build(BuildVerdicts.Failed, ["web"], other)],
            trunks);

        Assert.Equal(
            "its build on 1111111 fails as `main` does (api) - waiting for AER-12 to fix the trunk; " +
            "its build on 1111111 fails as `main` does (web) - waiting for AER-13 to fix the trunk",
            judged.Fold);
        Assert.Equal([12L, 13L], judged.WaitsOn);
    }

    [Fact]
    public void TwoFailedRepositories_OneNotTheTrunks_IsBuildWork()
    {
        const string other = "https://example.com/o/s";

        var judged = Judge(
            [Merge(), Merge(remote: other)],
            [Build(BuildVerdicts.Failed, ["api"]), Build(BuildVerdicts.Failed, ["web"], other)],
            Trunks(Outage()));

        Assert.Null(judged.Fold);
        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void ARunningBuild_IsStillFolded_WithItsOwnSentence()
    {
        var judged = Judge([Merge()], [Build(BuildVerdicts.Pending, [])], Trunks(Outage()));

        Assert.Equal("its build on 1111111 is still running", judged.Fold);
        Assert.Null(judged.WaitsOn);
    }

    // ---- An ended outage keeps what it failed (HA-3362) ----

    private const string BringSentence =
        "its build on 1111111 failed as `main` did - its branch is brought current now that `main` passes";

    private static TrunkOutage Ended(string[]? checks = null, DateTimeOffset? at = null, bool open = false) =>
        new(open, open ? ["api"] : [], new string('a', 40), null, null, null,
            new EndedOutage(checks ?? ["api"], new string('2', 40), at ?? Now.AddMinutes(1)));

    private static ReviewWork.Judgement JudgeEnded(
        EfHatchMergeCheck merge, EfHatchBuildCheck build, TrunkOutage outage, bool mayBringCurrent = true) =>
        ReviewWork.Judge(null, [], [merge], [build], trunks: Trunks(outage), issueId: Waiting, mayBringCurrent: mayBringCurrent);

    private static EfHatchMergeCheck Behind()
    {
        var merge = Merge();
        merge.HoldsTrunk = false;
        return merge;
    }

    [Fact]
    public void AnEndedOutage_FoldsAndIsMarkedToBringCurrent()
    {
        var judged = JudgeEnded(Behind(), Build(BuildVerdicts.Failed, ["api"]), Ended());

        Assert.Equal(BringSentence, judged.Fold);
        Assert.True(judged.BringCurrent);
        Assert.Equal(ReviewQuestions.BuildFailed, judged.Question);
        Assert.Null(judged.WaitsOn);
        Assert.Null(judged.Work);
        Assert.False(judged.DeadEnd);
        Assert.Equal(WorkKinds.Conflicts, judged.Kind);
    }

    [Fact]
    public void AnEndedOutage_ACheckOutsideIt_IsBuildWork()
    {
        var judged = JudgeEnded(Behind(), Build(BuildVerdicts.Failed, ["api", "web"]), Ended());

        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.False(judged.BringCurrent);
    }

    [Fact]
    public void AnEndedOutage_AShaFirstHeardAfterThePass_IsBuildWork()
    {
        var judged = JudgeEnded(Behind(), Build(BuildVerdicts.Failed, ["api"]), Ended(at: Now.AddMinutes(-1)));

        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.False(judged.BringCurrent);
    }

    [Fact]
    public void AnEndedOutage_ABranchThatHoldsTheTrunk_IsBuildWork()
    {
        var merge = Merge();
        merge.HoldsTrunk = true;

        var judged = JudgeEnded(merge, Build(BuildVerdicts.Failed, ["api"]), Ended());

        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.False(judged.BringCurrent);
    }

    [Fact]
    public void AnEndedOutage_WhileTheTrunkFailsAgain_IsBuildWork()
    {
        var judged = JudgeEnded(Behind(), Build(BuildVerdicts.Failed, ["api"]), Ended(open: true));

        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.False(judged.BringCurrent);
    }

    [Fact]
    public void AnEndedOutage_NotForABranchARunnerMayNotWork_StaysBuildWork()
    {
        var judged = JudgeEnded(Behind(), Build(BuildVerdicts.Failed, ["api"]), Ended(), mayBringCurrent: false);

        Assert.Equal(WorkKinds.Build, judged.Kind);
        Assert.Null(judged.Fold);
        Assert.False(judged.BringCurrent);
    }

    [Fact]
    public void AnEndedOutage_ARebuiltShaThatFails_IsBuildWork()
    {
        // The branch was brought current: its new sha was first heard after the pass.
        var build = Build(BuildVerdicts.Failed, ["api"]);
        build.ShaSince = Now.AddMinutes(5);

        var judged = JudgeEnded(Behind(), build, Ended());

        Assert.Equal(WorkKinds.Build, judged.Kind);
    }

    [Fact]
    public void AnOpenOutageWithAFix_StillWinsOverAnEndedOne()
    {
        var outage = new TrunkOutage(true, ["api"], new string('a', 40), Now, "AER-12", Fixing,
            new EndedOutage(["api"], new string('2', 40), Now.AddMinutes(1)));

        var judged = Judge([Behind()], [Build(BuildVerdicts.Failed, ["api"])], Trunks(outage));

        Assert.Equal(Sentence, judged.Fold);
        Assert.False(judged.BringCurrent);
    }
}
