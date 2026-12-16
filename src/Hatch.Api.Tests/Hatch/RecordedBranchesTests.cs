using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="RecordedBranches"/>: a contribution's head branch is the branch
/// under review only while its pull request is the one the issue records.
/// </summary>
public class RecordedBranchesTests
{
    private const string One = "https://example.com/o/r/pull/1";
    private const string Two = "https://example.com/o/r/pull/2";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NoRecordedUrl_TheContributionsBranchCounts(string? recorded) =>
        Assert.Equal("contrib/theirs", RecordedBranches.Of(recorded, One, "contrib/theirs", "feature/read"));

    [Theory]
    [InlineData("https://example.com/o/r/pull/1")]
    [InlineData("HTTPS://EXAMPLE.COM/o/r/pull/1")]
    [InlineData("https://example.com/o/r/pull/1/")]
    [InlineData("  https://example.com/o/r/pull/1  ")]
    public void TheSamePullRequest_DifferingInCaseOrATrailingSlash_TheContributionsBranchCounts(string recorded) =>
        Assert.Equal("contrib/theirs", RecordedBranches.Of(recorded, One, "contrib/theirs", "feature/read"));

    [Fact]
    public void AnotherPullRequest_WithABranchRead_TheReadBranchCounts() =>
        Assert.Equal("feature/read", RecordedBranches.Of(Two, One, "contrib/theirs", "feature/read"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AnotherPullRequest_WithNoneRead_IsNull(string? read) =>
        Assert.Null(RecordedBranches.Of(Two, One, "contrib/theirs", read));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ABlankContributionBranch_FallsToTheReadBranch(string? contributed) =>
        Assert.Equal("feature/read", RecordedBranches.Of(One, One, contributed, "feature/read"));

    [Fact]
    public void ANullContributionUrl_WithOneRecorded_IsNotTheRecordedPullRequestsOwn()
    {
        Assert.Equal("feature/read", RecordedBranches.Of(Two, null, "contrib/theirs", "feature/read"));
        Assert.Null(RecordedBranches.Of(Two, null, "contrib/theirs", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NoRecordedUrl_TheContributionsPullRequestIsItsOwn(string? recorded) =>
        Assert.Equal(One, RecordedBranches.OwnPullRequest(recorded, One));

    [Theory]
    [InlineData("https://example.com/o/r/pull/1")]
    [InlineData("HTTPS://EXAMPLE.COM/o/r/pull/1/")]
    public void TheSamePullRequestRecorded_IsTheContributionsOwn(string recorded) =>
        Assert.Equal(One, RecordedBranches.OwnPullRequest(recorded, One));

    [Fact]
    public void AnotherPullRequestRecorded_IsNotTheContributionsOwn() =>
        Assert.Null(RecordedBranches.OwnPullRequest(Two, One));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ABlankContributionUrl_IsNull_WhateverIsRecorded(string? contributed)
    {
        Assert.Null(RecordedBranches.OwnPullRequest(Two, contributed));
        Assert.Equal(contributed, RecordedBranches.OwnPullRequest(null, contributed));
    }

    [Theory]
    [InlineData(null, One)]
    [InlineData(One, null)]
    [InlineData("", "")]
    public void ABlankUrl_IsNeverTheSamePullRequest(string? a, string? b) =>
        Assert.False(RecordedBranches.SamePullRequest(a, b));
}
