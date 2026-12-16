namespace Hatch.Cli.Tests;

/// <summary>The rules about branch names, which need no repository.</summary>
public sealed class BranchesTests
{
    [Theory]
    [InlineData("ha-31", "HA-31", true)]
    [InlineData("ha-31-thing", "HA-31", true)]
    [InlineData("HA-31-Thing", "HA-31", true)]
    [InlineData("ha-3-thing", "HA-31", false)]
    [InlineData("ha-310-thing", "HA-31", false)]
    [InlineData("ha-31thing", "HA-31", false)]
    [InlineData("main", "HA-31", false)]
    [InlineData("ha-31-2", "HA-31", true)]
    [InlineData("ha-31-thing-3", "HA-31", true)]
    [InlineData("ha-31-2", "HA-3", false)]
    [InlineData("ha-3-2", "HA-31", false)]
    [InlineData("ha-310-2", "HA-31", false)]
    public void A_branch_names_a_key_at_a_hyphen(string branch, string key, bool expected) =>
        Assert.Equal(expected, Branches.Names(branch, key));

    [Fact]
    public void A_dispatch_looks_for_the_branch_its_pull_request_comes_from_and_for_none_named_for_the_key()
    {
        var plain = Fixtures.Work("HA-31");
        Assert.Null(Branches.RecordedFor(plain));

        var read = plain with { Issue = plain.Issue with { PullRequestHeadBranch = "feature/x" } };
        Assert.Equal("feature/x", Branches.RecordedFor(read));
    }

    [Fact]
    public void A_contributions_recorded_branch_comes_before_the_one_read_off_the_forge()
    {
        var plain = Fixtures.Work("HA-31");
        var contribution = new ContributionDto(
            "https://forge.example/o/r/pull/7", "feature/theirs", "octocat", "NONE",
            DateTimeOffset.UnixEpoch, "runner-1");
        var work = plain with
        {
            Issue = plain.Issue with { Contribution = contribution, PullRequestHeadBranch = "feature/read" },
        };

        Assert.Equal("feature/theirs", Branches.RecordedFor(work));
    }

    private static WorkDto Replaced(string? recordedUrl, string? readBranch, string? branchKey = null)
    {
        var plain = Fixtures.Work("HA-31");
        var contribution = new ContributionDto(
            "https://forge.example/o/r/pull/7", "feature/theirs", "octocat", "NONE",
            DateTimeOffset.UnixEpoch, "runner-1");
        return plain with
        {
            BranchKey = branchKey,
            Issue = plain.Issue with
            {
                Contribution = contribution,
                PullRequestUrl = recordedUrl,
                PullRequestHeadBranch = readBranch,
            },
        };
    }

    [Fact]
    public void A_replaced_pull_requests_read_branch_stands_in_for_the_contributors()
    {
        var work = Replaced("https://forge.example/o/r/pull/9", "feature/read");

        Assert.Equal("feature/read", Branches.RecordedFor(work));
    }

    [Fact]
    public void A_replaced_pull_request_not_yet_read_looks_for_a_branch_named_for_the_key()
    {
        var work = Replaced("https://forge.example/o/r/pull/9", null);

        Assert.Null(Branches.RecordedFor(work));
    }

    [Fact]
    public void The_contributions_own_pull_request_matches_whatever_its_case_or_trailing_slash()
    {
        var work = Replaced("https://FORGE.example/o/r/pull/7/", null);

        Assert.Equal("feature/theirs", Branches.RecordedFor(work));
    }

    [Fact]
    public void A_task_on_a_shared_branch_checks_the_storys_branch_even_after_a_replacement()
    {
        var work = Replaced("https://forge.example/o/r/pull/9", "feature/read", branchKey: "HA-30");

        Assert.Null(Branches.RecordedFor(work));
    }

    [Theory]
    [InlineData("Deterministic Lifecycle Elements", "ha-31-deterministic-lifecycle-elements")]
    [InlineData("Workspace: the loop enters the issue's branch on origin, with the trunk merged in", "ha-31-workspace-the-loop-enters-the-issue-s")]
    [InlineData("  ---  ", "ha-31")]
    public void A_cut_name_is_the_key_and_the_title_as_words(string title, string expected) =>
        Assert.Equal(expected, Branches.Cut("HA-31", title));

    [Fact]
    public void A_taken_name_gets_the_first_free_number()
    {
        var taken = new HashSet<string> { "a", "a-2" };
        Assert.Equal("a-3", Branches.Free("a", taken.Contains));
        Assert.Equal("b", Branches.Free("b", taken.Contains));
    }

    [Theory]
    [InlineData("ha-31-b", "ha-31-b")]
    [InlineData("`ha-31-b`", "ha-31-b")]
    [InlineData("use ha-31-b please", "ha-31-b")]
    [InlineData("HA-31-B", "ha-31-b")]
    [InlineData("ha-31-a or ha-31-b", null)]
    [InlineData("a new one", null)]
    [InlineData("", null)]
    public void An_answer_chooses_a_branch_only_when_it_names_exactly_one(string answer, string? expected) =>
        Assert.Equal(expected, Branches.Chosen(answer, ["ha-31-a", "ha-31-b"]) is { } c ? c.ToLowerInvariant() : null);

    [Theory]
    [InlineData("ha-31-thing", true)]
    [InlineData("HA-31-thing", true)]
    [InlineData("ha-31", true)]
    [InlineData("bee-2-x", true)]
    [InlineData("ha-31x", false)]
    [InlineData("hax-3", false)]
    [InlineData("ha-x", false)]
    [InlineData("ha-", false)]
    [InlineData("feature/ha-31", false)]
    [InlineData("fix-the-thing", false)]
    public void A_branch_belongs_to_a_project_when_it_names_one_of_its_issues(string branch, bool expected) =>
        Assert.Equal(expected, Branches.BelongsToProject(branch, ["HA", "BEE"]));
}
