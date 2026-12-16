using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ReviewWork.Judgement.Reason"/>: the mark a reader takes instead of the words of the sentence, for the
/// four folds that wait on a build or on nobody having looked.
/// </summary>
public class ReviewWorkReasonTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Remote = "https://example.com/o/r";

    private static EfHatchMergeCheck Merge(string sha = "1", string verdict = MergeVerdicts.Clean, string? branch = "a-branch")
    {
        var (canonical, _) = RemoteIdentity.Canonical(Remote);
        return new EfHatchMergeCheck
        {
            IssueId = 1, Remote = Remote, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = verdict, Branch = branch, BranchSha = new string(sha[0], 40),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
    }

    private static EfHatchBuildCheck Build(string verdict, string sha = "1")
    {
        var (canonical, _) = RemoteIdentity.Canonical(Remote);
        return new EfHatchBuildCheck
        {
            IssueId = 1, Remote = Remote, Canonical = canonical!, Branch = "a-branch", Sha = new string(sha[0], 40),
            ShaSince = Now, Verdict = verdict, Failing = EfHatchBuildCheck.WriteFailing([]),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
    }

    private static ReviewWork.Judgement Judge(
        IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds, int preApproval = PreApprovalLevels.PreApproved) =>
        ReviewWork.Judge(null, [], merges, builds, preApproval: preApproval);

    [Fact]
    public void NoMergeCheck_IsUnchecked()
    {
        Assert.Equal(ReviewReasons.Unchecked, Judge([], []).Reason);
    }

    [Fact]
    public void ABuildReadOnAnotherCommit_IsBuildUnread()
    {
        Assert.Equal(ReviewReasons.BuildUnread, Judge([Merge("1")], [Build(BuildVerdicts.Passed, "2")]).Reason);
    }

    [Fact]
    public void ARunningBuild_IsBuildRunning()
    {
        Assert.Equal(ReviewReasons.BuildRunning, Judge([Merge()], [Build(BuildVerdicts.Pending)]).Reason);
    }

    [Theory]
    [InlineData(PreApprovalLevels.PreApproved)]
    [InlineData(PreApprovalLevels.None)]
    public void ACleanRowWithNothingToDo_IsClean_WhetherOrNotAPersonMustApproveIt(int level)
    {
        Assert.Equal(ReviewReasons.Clean, Judge([Merge()], [Build(BuildVerdicts.Passed)], level).Reason);
        Assert.Equal(ReviewReasons.Clean, Judge([Merge()], [], level).Reason);
    }

    [Fact]
    public void EveryOtherJudgement_NamesNoReason()
    {
        Assert.Null(Judge([Merge()], [Build(BuildVerdicts.Failed)]).Reason);
        Assert.Null(Judge([Merge()], [Build(BuildVerdicts.None)]).Reason);
        Assert.Null(ReviewWork.Judge("nothing to change", [], [], []).Reason);
    }

    // ---- The question that decided, and the ones the walk passed (HA-3437) ----

    private static readonly string[] Walk = ReviewQuestions.Order;

    /// <summary>The question that decided, and that <see cref="ReviewWork.Judgement.Asked"/> holds exactly what the walk passed first.</summary>
    private static void AssertQuestion(ReviewWork.Judgement judged, string question, params string[] passed)
    {
        Assert.Equal(question, judged.Question);
        Assert.Equal(passed, judged.Asked);
        Assert.DoesNotContain(question, judged.Asked!);
        Assert.Empty(judged.Asked!.Except(Walk));
    }

    [Fact]
    public void ANoCodeDeclaration_IsDecidedByNoCode()
    {
        AssertQuestion(ReviewWork.Judge("nothing to change", [], [], []), ReviewQuestions.NoCode);
    }

    [Fact]
    public void AConflict_IsDecidedByConflict()
    {
        AssertQuestion(Judge([Merge(verdict: MergeVerdicts.Conflicted)], []), ReviewQuestions.Conflict, ReviewQuestions.NoCode);
    }

    [Fact]
    public void NoMergeCheck_IsDecidedByChecked()
    {
        AssertQuestion(Judge([], []), ReviewQuestions.Checked, ReviewQuestions.NoCode, ReviewQuestions.Conflict);
    }

    [Fact]
    public void MoreThanOneBranch_IsDecidedByOneBranch()
    {
        AssertQuestion(
            Judge([Merge(verdict: MergeVerdicts.Ambiguous)], []), ReviewQuestions.OneBranch,
            ReviewQuestions.NoCode, ReviewQuestions.Conflict, ReviewQuestions.Checked);
    }

    [Theory]
    [InlineData("a-branch")]
    [InlineData(null)]
    public void NoBranchOnOrigin_IsDecidedByOneBranch(string? branch)
    {
        var judged = Judge([Merge(verdict: MergeVerdicts.None, branch: branch)], []);

        AssertQuestion(judged, ReviewQuestions.OneBranch, ReviewQuestions.NoCode, ReviewQuestions.Conflict, ReviewQuestions.Checked);
        Assert.Equal(branch is not null, judged.DeadEnd);
    }

    [Fact]
    public void AFailedBuild_IsDecidedByBuildFailed()
    {
        AssertQuestion(
            Judge([Merge()], [Build(BuildVerdicts.Failed)]), ReviewQuestions.BuildFailed,
            ReviewQuestions.NoCode, ReviewQuestions.Conflict, ReviewQuestions.Checked, ReviewQuestions.OneBranch);
    }

    [Fact]
    public void ARunningBuild_AndAnUnreadOne_AreDecidedByBuildFinished()
    {
        var passed = new[] { ReviewQuestions.NoCode, ReviewQuestions.Conflict, ReviewQuestions.Checked, ReviewQuestions.OneBranch, ReviewQuestions.BuildFailed };

        AssertQuestion(Judge([Merge()], [Build(BuildVerdicts.Pending)]), ReviewQuestions.BuildFinished, passed);
        AssertQuestion(Judge([Merge("1")], [Build(BuildVerdicts.Passed, "2")]), ReviewQuestions.BuildFinished, passed);
    }

    [Fact]
    public void ACleanRow_NoChecksRan_AndADeadEnd_AreDecidedByBuildPassed()
    {
        var passed = new[]
        {
            ReviewQuestions.NoCode, ReviewQuestions.Conflict, ReviewQuestions.Checked, ReviewQuestions.OneBranch,
            ReviewQuestions.BuildFailed, ReviewQuestions.BuildFinished,
        };
        var deadEnd = new ReviewWork.Carry("AER-1", HasPullRequest: false, HasChildren: false, MergeColumnAfterReview: true);

        AssertQuestion(Judge([Merge()], [Build(BuildVerdicts.Passed)]), ReviewQuestions.BuildPassed, passed);
        AssertQuestion(Judge([Merge()], []), ReviewQuestions.BuildPassed, passed);
        AssertQuestion(Judge([Merge()], [Build(BuildVerdicts.None)]), ReviewQuestions.BuildPassed, passed);

        var dead = ReviewWork.Judge(null, [], [Merge()], [Build(BuildVerdicts.Passed)], carry: deadEnd);
        Assert.True(dead.DeadEnd);
        AssertQuestion(dead, ReviewQuestions.BuildPassed, passed);
    }
}
