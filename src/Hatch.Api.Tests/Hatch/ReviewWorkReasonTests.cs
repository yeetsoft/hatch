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

    private static EfHatchMergeCheck Merge(string sha = "1")
    {
        var (canonical, _) = RemoteIdentity.Canonical(Remote);
        return new EfHatchMergeCheck
        {
            IssueId = 1, Remote = Remote, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = MergeVerdicts.Clean, Branch = "a-branch", BranchSha = new string(sha[0], 40),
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
}
