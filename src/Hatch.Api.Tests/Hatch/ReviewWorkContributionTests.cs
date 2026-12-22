using Hatch.Api.Modules.Hatch;
using Xunit;

namespace Hatch.Api.Tests.Hatch;

public sealed class ReviewWorkContributionTests
{
    private const string Url = "https://example.com/o/r/pull/9";

    [Theory]
    [InlineData(false, null, false, true)]
    [InlineData(false, null, true, true)]
    [InlineData(false, Url, false, false)]
    [InlineData(false, Url, true, true)]
    [InlineData(true, Url, false, true)]
    [InlineData(true, Url, true, true)]
    [InlineData(true, null, false, true)]
    public void MayWorkBranch_IsFalseOnlyForAnUnapprovedContributionTheProjectDoesNotWork(
        bool runnersWork, string? url, bool preApproved, bool expected) =>
        Assert.Equal(expected, ReviewWork.MayWorkBranch(runnersWork, url, preApproved));

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void HeldContribution_OfARowTheJudgeWouldWork_FollowsTheSettingAndThePreApproval(
        bool runnersWork, bool preApproved, bool expected) =>
        Assert.Equal(expected, ReviewWork.HeldContribution(
            runnersWork, Url, new ReviewWork.Judgement("Conflicts", null), preApproved));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldContribution_OfARowTheJudgeFolds_IsNeverHeld(bool preApproved) =>
        Assert.False(ReviewWork.HeldContribution(
            false, Url, new ReviewWork.Judgement("Fold", "nothing for an agent to do"), preApproved));
}
