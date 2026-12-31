using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The merge train: the pull request, merge and update halves that used to run
/// inside <see cref="Poll"/> - against a fake workspace, so what is asserted is
/// the order and the count of the calls and not what git or <c>gh</c> does with
/// them.
/// </summary>
public sealed partial class MergeTrainTests
{
    private const string Review = "/api/work/review";
    private const int Interval = 60;

    private static readonly string Trunk = new('a', 40);
    private static readonly string Moved = new('c', 40);
    private static readonly string Tip = new('b', 40);
    private static readonly string Tip2 = new('d', 40);
    private static readonly string Updated = new('e', 40);
    private static readonly string NewTrunk = new('f', 40);

    private static string Put(string key) => $"/api/issues/{key}/merge-check";

    private static RemoteHeads Heads(string? trunk = null, params (string Name, string Sha)[] branches) =>
        new("main", new Dictionary<string, string>(
            [new("main", trunk ?? Trunk), .. branches.Select(b => new KeyValuePair<string, string>(b.Name, b.Sha))]));

    private static Verdict Clean(bool? holdsTrunk = true) => new(MergeVerdicts.Clean, "main", Trunk, "aer-1-thing", Tip, [], holdsTrunk);

    /// <summary>A board that holds one unbound issue in review, and takes any verdict.</summary>
    private sealed class Rig : IDisposable
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        public Harness H { get; }

        public Rig() => H = new Harness(clock: Clock);
        public MergeTrain Train { get; } = new();

        public Runtime Runtime => H.Runtime with { Clock = Clock };

        public Rig Board(params ReviewCheckDto[] rows)
        {
            H.Wire.Json("GET", Review, rows);

            // The outside pull request half asks which project binds a checkout's repository; a board that
            // binds nothing says so, and the half has nothing to file. Tests about it Replace these.
            H.Wire.Json("GET", "/api/trunk-builds", Array.Empty<TrunkBuildDto>());
            H.Wire.Json("GET", FinishedRoute, Array.Empty<FinishedPullRequestDto>());
            H.Wire.Json("GET", "/api/projects", Array.Empty<ProjectDto>());
            foreach (var row in rows) H.Wire.Json("PUT", Put(row.Key), Fixtures.MergeCheck());
            H.Runtime.Readout.SetDrives(rows.Select(r => r.ProjectKey).Distinct().ToList());
            return this;
        }

        public Task RunAsync() => Train.TickAsync(Runtime, default);

        /// <summary>
        /// Time passing, to the next interval - with the loop's own beat still answering, so the list of
        /// driven projects stays fresh. <see cref="Silent"/> is time passing with nobody heard from.
        /// </summary>
        public Rig Later(int seconds = Interval)
        {
            Clock.Advance(TimeSpan.FromSeconds(seconds));
            if (H.Runtime.Readout.DrivesTold) H.Runtime.Readout.SetDrives([.. H.Runtime.Readout.DrivenProjects]);
            return this;
        }

        /// <summary>Time passing with no word from the board.</summary>
        public Rig Silent(int seconds)
        {
            Clock.Advance(TimeSpan.FromSeconds(seconds));
            return this;
        }

        public void Dispose() => H.Dispose();
    }

    // ---- The pull request half ----

    private const string PrUrl = "https://github.com/o/r/pull/1";
    private const string PrUrl2 = "https://github.com/o/r/pull/2";
    private const string Statuses = "/api/statuses";

    private static string Merged(string key) => $"/api/work/{key}/merged";
    private static string Closed(string key) => $"/api/work/{key}/closed";
    private static string StatePath(string key) => $"/api/issues/{key}/pull-request-state";
    private static string BroughtCurrentPath(string key) => $"/api/issues/{key}/brought-current";

    private static PullRequestAnswer Forged(
        string state = PullRequestStates.Open, string? head = null, string? merge = MergeStates.Clean,
        string? review = ReviewDecisions.Approved) =>
        new(state, null, HeadSha: head ?? Tip, MergeState: merge, ReviewDecision: review);

    /// <summary>An issue in review whose board holds the three the forge is said to answer with.</summary>
    private static ReviewCheckDto Holding(
        string key, string url, string? head = null, string? merge = MergeStates.Clean,
        string? review = ReviewDecisions.Approved) =>
        Fixtures.Review(key, pullRequestUrl: url) with
        {
            PullRequestHeadSha = head ?? Tip, PullRequestMergeState = merge, PullRequestReviewDecision = review,
        };

    [Fact]
    public async Task The_heads_row_is_read_before_every_other_row_in_review()
    {
        const string HeadUrl = "https://github.com/o/r/pull/999";
        var others = Enumerable.Range(1, 19)
            .Select(n => Fixtures.Review($"AER-{n}", pullRequestUrl: $"https://github.com/o/r/pull/{n}"))
            .ToArray();
        var head = Fixtures.Review(
            "AER-20", pullRequestUrl: HeadUrl, mergeWork: new MergeWorkDto(WorkKinds.Merge, "merge", IsHead: true));

        using var rig = new Rig().Board([.. others, head]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null);

        await rig.RunAsync();

        Assert.Equal($"{rig.H.Root} {HeadUrl}", rig.H.Forge.PullRequestReads.First());
    }

    [Fact]
    public async Task A_merged_pull_request_advances_the_issue_with_the_url_that_was_read_and_is_announced()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null, Body: "what it says");
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}"], rig.H.Forge.PullRequestReads);
        var sent = Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>();
        Assert.Equal(PrUrl, sent.Url);
        Assert.Equal("what it says", sent.Body);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
    }

    /// <summary>The train made this merge itself, so the board's record of who last drove names it - HA-2948.</summary>
    [Fact]
    public async Task A_merge_the_train_made_itself_says_so_on_the_merged_request()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Body: "what it says");
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        var sent = Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>();
        Assert.True(sent.MadeMerge);
        Assert.Equal("what it says", sent.Body);
    }

    [Fact]
    public async Task A_merged_pull_request_advances_the_issue_on_state_alone_with_no_verdict_held_and_no_branch_left()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        var sent = Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>();
        Assert.Equal(PrUrl, sent.Url);
        Assert.Null(sent.Body);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
        Assert.Empty(rig.H.Workspace.Calls);
    }

    [Theory]
    [InlineData(PullRequestStates.Open)]
    [InlineData(PullRequestStates.Closed)]
    [InlineData(PullRequestStates.Unknown)]
    public async Task An_open_closed_or_unknown_pull_request_is_not_advanced_and_nothing_is_said(string state)
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();
        rig.H.Forge.PullRequestAnswer = new(state, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.DoesNotContain(rig.H.Say.Said, l => l.Contains("pull request", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_issue_with_no_pull_request_url_is_never_asked_about()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.PullRequestReads);
    }

    [Fact]
    public async Task A_409_from_the_merged_route_is_not_a_fault_and_the_poll_carries_on_to_the_next_issue()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl),
            Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-2")] = Clean();
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");
        rig.H.Wire.Json("POST", Merged("AER-2"), Fixtures.Issue("AER-2") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}", $"{rig.H.Root} {PrUrl2}"], rig.H.Forge.PullRequestReads);
        Assert.Single(rig.H.Wire.To("POST", Merged("AER-2")));
        Assert.Contains("hatch: AER-2 pull request merged -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_forge_that_cannot_answer_pull_requests_complains_once_for_the_checkout_and_leaves_its_other_issues_alone()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl),
            Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-2")] = Clean();
        rig.H.Forge.PullRequestAnswer = new(null, "gh is not installed");

        await rig.RunAsync();

        Assert.Single(rig.H.Forge.PullRequestReads);
        Assert.Equal(["hatch: could not read pull requests in checkout - gh is not installed"], rig.H.Say.Complained);
    }

    [Fact]
    public async Task The_same_unreadable_forge_on_two_consecutive_intervals_complains_once()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();
        rig.H.Forge.PullRequestAnswer = new(null, "gh is not installed");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(["hatch: could not read pull requests in checkout - gh is not installed"], rig.H.Say.Complained);
    }

    [Fact]
    public async Task One_read_per_issue_when_its_project_binds_two_repositories()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", primary: false, matchedRemote: "https://example.test/two.git");
        using var rig = new Rig().Board(Fixtures.Review("AER-1", [one, two], pullRequestUrl: PrUrl));

        var runtime = rig.H.Runtime with
        {
            Clock = rig.Clock,
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        foreach (var path in new[] { "/checkouts/one", "/checkouts/two" })
        {
            rig.H.Workspace.HeadsFor[path] = Heads(branches: ("aer-1-thing", Tip));
            rig.H.Workspace.Verdicts[(path, "AER-1")] = Clean();
        }
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null);

        await rig.Train.TickAsync(runtime, default);

        Assert.Single(rig.H.Forge.PullRequestReads);
    }

    private static string PullUrl(int n) => $"https://github.com/o/r/pull/{n}";

    private static void Listed(Rig rig, params (string Url, PullRequestAnswer Answer)[] open) =>
        rig.H.Forge.PullRequestList = new(open.ToDictionary(o => o.Url, o => o.Answer), null);

    [Fact]
    public async Task Twenty_rows_in_review_cost_one_list_and_no_read_of_their_own()
    {
        var rows = Enumerable.Range(1, 20).Select(n => Holding($"AER-{n}", PullUrl(n))).ToArray();
        using var rig = new Rig().Board(rows);
        Listed(rig, [.. Enumerable.Range(1, 20).Select(n => (PullUrl(n), Forged()))]);

        await rig.RunAsync();

        Assert.Equal([rig.H.Root], rig.H.Forge.PullRequestListReads);
        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task A_row_absent_from_the_list_is_read_on_its_own_and_absence_alone_never_advances_it()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl), Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Forge.PullRequestFor[PrUrl] = Forged(PullRequestStates.Merged);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}", $"{rig.H.Root} {PrUrl2}"], rig.H.Forge.PullRequestReads);
        Assert.Single(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-2")));
    }

    [Fact]
    public async Task A_row_the_list_holds_open_is_never_read_on_its_own_and_an_identical_one_is_not_put()
    {
        using var rig = new Rig().Board(Holding("AER-1", PrUrl));
        Listed(rig, (PrUrl, Forged()));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Theory]
    [InlineData("head")]
    [InlineData("merge")]
    [InlineData("review")]
    public async Task A_listed_change_in_only_one_of_the_three_is_put_without_a_read_of_its_own(string which)
    {
        using var rig = new Rig().Board(Holding(
            "AER-1", PrUrl,
            head: which == "head" ? Tip2 : null,
            merge: which == "merge" ? MergeStates.Behind : MergeStates.Clean,
            review: which == "review" ? ReviewDecisions.ReviewRequired : ReviewDecisions.Approved));
        Listed(rig, (PrUrl, Forged()));
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1")));
        Assert.Empty(rig.H.Forge.PullRequestReads);
    }

    [Fact]
    public async Task A_listed_row_whose_merge_state_is_not_yet_computed_is_read_on_its_own()
    {
        using var rig = new Rig().Board(Holding("AER-1", PrUrl));
        Listed(rig, (PrUrl, Forged(merge: MergeStates.Unknown)));
        rig.H.Forge.PullRequestFor[PrUrl] = Forged();

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}"], rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_complains_once_for_the_checkout_and_reads_no_row()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl), Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Forge.PullRequestList = new(null, "gh is not installed");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(["hatch: could not read pull requests in checkout - gh is not installed"], rig.H.Say.Complained);
        Assert.Empty(rig.H.Forge.PullRequestReads);
    }

    [Fact]
    public async Task Rows_on_two_checkouts_cost_one_list_each()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", primary: true, matchedRemote: "https://example.test/two.git");
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", [one], pullRequestUrl: PrUrl), Fixtures.Review("AER-2", [two], pullRequestUrl: PrUrl2));

        var runtime = rig.H.Runtime with
        {
            Clock = rig.Clock,
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: true),
            ],
        };

        await rig.Train.TickAsync(runtime, default);

        Assert.Equal(["/checkouts/one", "/checkouts/two"], rig.H.Forge.PullRequestListReads.Order());
    }

    // ---- The merge half ----

    private const string MergeCanonical = Fixtures.MergeCanonical;

    private static string Comments(string key) => $"/api/issues/{key}/comments";

    private static ReviewCheckDto MergeRow(
        string key, string branch, string pullRequestUrl, string? kind = WorkKinds.Merge, string? judgedSha = null,
        bool isHead = true, string? projectKey = null, IReadOnlyList<BuildCheckDto>? builds = null) =>
        Fixtures.MergeRow(key, branch, pullRequestUrl, kind, judgedSha ?? Tip, isHead, projectKey, builds);

    [Fact]
    public async Task A_merge_row_whose_head_still_matches_the_judged_sha_is_merged_and_announced()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>().Url);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);

        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Contains(Tip, comment, StringComparison.Ordinal);
        Assert.Contains("test:/checkout", comment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_moved_head_is_not_merged_and_comments_once()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Moved);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_closed_pull_request_on_a_merge_row_comments_once_and_is_never_merged()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null);
        rig.H.Wire.Json("POST", Closed("AER-1"), Fixtures.Issue("AER-1"));
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Its pull request was closed without merging.", comment);
        Assert.Empty(rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_409_from_the_closed_route_is_not_a_fault_and_comments_nothing()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null);
        rig.H.Wire.Reply("POST", Closed("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task An_open_pull_request_the_board_holds_nothing_of_is_put_with_the_three_the_forge_said()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged();
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        var put = Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1"))).Read<PullRequestStateRequest>();
        Assert.Equal(
            new PullRequestStateRequest(PrUrl, Tip, MergeStates.Clean, ReviewDecisions.Approved, put.Runner), put);
        Assert.False(string.IsNullOrEmpty(put.Runner));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task The_branch_the_pull_request_comes_from_rides_the_put_so_the_board_can_check_that_branch()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged() with { HeadBranch = "feature/not-named-for-the-key" };
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        var put = Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1"))).Read<PullRequestStateRequest>();
        Assert.Equal("feature/not-named-for-the-key", put.HeadBranch);
    }

    [Fact]
    public async Task A_board_that_holds_the_three_but_no_branch_is_told_the_branch_once()
    {
        using var rig = new Rig().Board(Holding("AER-1", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged() with { HeadBranch = "aer-1-thing" };
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Equal("aer-1-thing", Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1"))).Read<PullRequestStateRequest>().HeadBranch);
    }

    [Fact]
    public async Task A_board_that_holds_the_three_and_the_branch_is_never_put()
    {
        using var rig = new Rig().Board(Holding("AER-1", PrUrl) with { Branch = "aer-1-thing" });
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged() with { HeadBranch = "aer-1-thing" };
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task An_answer_that_read_no_branch_is_put_without_one_never_with_a_blank()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged() with { HeadBranch = "  " };
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Null(Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1"))).Read<PullRequestStateRequest>().HeadBranch);
    }

    [Fact]
    public async Task An_open_pull_request_the_board_already_holds_the_same_three_of_is_never_put_on_any_tick()
    {
        using var rig = new Rig().Board(Holding("AER-1", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged();
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));

        await rig.Later().RunAsync();
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
        Assert.Equal(2, rig.H.Forge.PullRequestReads.Count);
    }

    [Theory]
    [InlineData("head")]
    [InlineData("merge")]
    [InlineData("review")]
    public async Task A_change_in_only_one_of_the_three_is_put(string which)
    {
        using var rig = new Rig().Board(Holding(
            "AER-1", PrUrl,
            head: which == "head" ? Tip2 : null,
            merge: which == "merge" ? MergeStates.Behind : MergeStates.Clean,
            review: which == "review" ? ReviewDecisions.ReviewRequired : ReviewDecisions.Approved));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged();
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task A_merged_pull_request_is_posted_to_the_merged_route_and_never_put()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged(PullRequestStates.Merged);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task A_closed_pull_request_on_a_merge_row_is_posted_to_the_closed_route_and_never_put()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged(PullRequestStates.Closed);
        rig.H.Wire.Json("POST", Closed("AER-1"), Fixtures.Issue("AER-1"));
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Closed("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task An_unknown_read_is_never_put()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = Forged(PullRequestStates.Unknown);
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Theory]
    [InlineData(null, MergeStates.Clean, ReviewDecisions.Approved)]
    [InlineData("tip", null, ReviewDecisions.Approved)]
    [InlineData("tip", MergeStates.Clean, null)]
    public async Task An_answer_that_did_not_read_all_three_is_never_put(string? head, string? merge, string? review)
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(
            PullRequestStates.Open, null, HeadSha: head is null ? null : Tip, MergeState: merge, ReviewDecision: review);
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
    }

    [Fact]
    public async Task A_404_from_the_state_route_complains_once_reads_the_next_issue_and_asks_again_next_tick()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl),
            Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestAnswer = Forged();
        rig.H.Wire.Reply("PUT", StatePath("AER-2"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}", $"{rig.H.Root} {PrUrl2}"], rig.H.Forge.PullRequestReads);
        Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-2")));
        Assert.Equal(
            ["hatch: AER-1 - the board does not know pull request state yet - it will be asked again next tick"],
            rig.H.Say.Complained);

        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("PUT", StatePath("AER-1")).Count);
        Assert.Single(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_409_from_the_state_route_is_not_a_fault_and_the_next_issue_is_still_put()
    {
        using var rig = new Rig().Board(
            Fixtures.Review("AER-1", pullRequestUrl: PrUrl),
            Fixtures.Review("AER-2", pullRequestUrl: PrUrl2));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestAnswer = Forged();
        rig.H.Wire.Reply("PUT", StatePath("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");
        rig.H.Wire.Reply("PUT", StatePath("AER-2"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("PUT", StatePath("AER-2")));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_review_row_s_closed_pull_request_is_never_posted_to_the_closed_route()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, kind: null));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Closed("AER-1")));
    }

    [Fact]
    public async Task A_gh_pr_merge_refusal_comments_the_reason_verbatim_once_and_is_never_retried()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(false, "a required review is still outstanding");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.MergeCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Contains("a required review is still outstanding", comment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_merge_refused_at_one_trunk_is_asked_again_once_the_branch_is_judged_clean_at_the_next()
    {
        // A project that merges without updating keeps the branch's sha while the trunk moves under
        // it, so a refusal remembered by the branch's sha alone would stand for good.
        var row = MergeRow("AER-1", "aer-1-thing", PrUrl);
        using var rig = new Rig().Board(row);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(false, "Pull request is not mergeable");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();
        await rig.Later().RunAsync();
        Assert.Single(rig.H.Forge.MergeCalls);

        var movedTrunk = row with
        {
            MergeChecks = [row.MergeChecks[0] with { TrunkSha = new string('d', 40), HoldsTrunk = false }],
        };
        rig.H.Wire.Replace("GET", Review, HttpStatusCode.OK, JsonSerializer.Serialize(new[] { movedTrunk }, Fixtures.Json));
        rig.H.Forge.MergeAnswer = new(true, null);

        await rig.Later().RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip), (rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
        Assert.Single(rig.H.Wire.To("POST", Merged("AER-1")));
    }

    [Fact]
    public async Task A_409_from_the_merged_route_on_a_merge_row_is_not_a_fault_and_the_poll_reaches_the_next_merge_row()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl),
            MergeRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl] = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null, HeadSha: Tip2);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");
        rig.H.Wire.Json("POST", Merged("AER-2"), Fixtures.Issue("AER-2") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-2"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip), (rig.H.Root, PrUrl2, Tip2)], rig.H.Forge.MergeCalls);
        Assert.Single(rig.H.Wire.To("POST", Merged("AER-2")));
        Assert.Contains("hatch: AER-2 pull request merged -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_merge_row_behind_the_head_is_left_untouched_this_tick()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl),
            MergeRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2, isHead: false));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl] = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null, HeadSha: Tip2);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_held_row_ahead_of_the_head_does_not_suppress_it()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl, kind: WorkKinds.Hold),
            MergeRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2, isHead: true));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null, HeadSha: Tip2);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-2"), Fixtures.Issue("AER-2") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-2"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl2, Tip2)], rig.H.Forge.MergeCalls);
    }

    [Theory]
    [InlineData(WorkKinds.Update, 2)]
    [InlineData(WorkKinds.Hold, 1)]
    [InlineData(null, 1)]
    public async Task A_row_not_judged_merge_is_never_asked_about_by_this_half(string? kind, int pullRequestReads)
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, kind: kind));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);

        await rig.RunAsync();

        // The pull-request half above still reads it, MergeWork or no, and the
        // update half below reads it again for a row judged Update - what is
        // this half's alone is that it never calls MergeAsync or comments.
        Assert.Equal(pullRequestReads, rig.H.Forge.PullRequestReads.Count);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_runner_with_no_checkout_of_the_repository_skips_the_row_and_says_so_once()
    {
        var repo = Fixtures.Repository("https://example.other/repo.git", MergeCanonical);
        var stored = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", MergeCanonical, holdsTrunk: true) with
        {
            Remote = "https://example.other/repo.git", TrunkSha = Trunk, Branch = "aer-1-thing", BranchSha = Tip,
        };
        var review = Fixtures.Review(
            "AER-1", [repo], pullRequestUrl: PrUrl,
            mergeWork: new MergeWorkDto(WorkKinds.Merge, "its branch holds main and its build passes"),
            checks: [stored]);
        using var rig = new Rig().Board(review);

        // Unrelated to the issue's own (unmatched) repository: the standing
        // checkout still gets its trunk build read every poll, stubbed quiet
        // here so the only thing under test is this half's silence.
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads();
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Equal(
            "No checkout here matches its repository, so its pull request is not read.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
        Assert.Equal(
            "hatch: AER-1 - no checkout here matches its repository, so its pull request is not read",
            Assert.Single(rig.H.Say.Complained));
    }

    [Fact]
    public async Task A_forge_that_cannot_read_the_pull_request_on_a_merge_row_is_skipped_with_the_one_checkout_complaint()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(null, "gh is not installed");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Equal(
            "Could not read its pull request in checkout - gh is not installed.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);

        // The pull-request half above complains about the same checkout too -
        // its own, separate dedupe - so this proves no crash and nothing else
        // said, not that the whole poll says it only once.
        Assert.NotEmpty(rig.H.Say.Complained);
        Assert.All(
            rig.H.Say.Complained,
            l => Assert.Equal("hatch: could not read pull requests in checkout - gh is not installed", l));
    }

    [Fact]
    public async Task A_merge_row_whose_chosen_repository_holds_no_clean_check_comments_once()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", matchedRemote: "https://example.test/two.git");
        var cleanOnTwo = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", "example.test/two", holdsTrunk: true) with
        {
            Remote = "https://example.test/two.git", Branch = "aer-1-thing", BranchSha = Tip,
        };
        var review = Fixtures.Review(
            "AER-1", [one, two], pullRequestUrl: PrUrl,
            mergeWork: new MergeWorkDto(WorkKinds.Merge, "its branch holds main and its build passes"),
            checks: [cleanOnTwo]);
        using var rig = new Rig().Board(review);
        var runtime = rig.H.Runtime with
        {
            Clock = rig.Clock,
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.Train.TickAsync(runtime, default);

        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Equal(
            "There is no clean merge check for one yet to act on.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
    }

    [Fact]
    public async Task No_checkout_comments_once_across_two_ticks_and_again_once_the_head_sha_moves()
    {
        var repo = Fixtures.Repository("https://example.other/repo.git", MergeCanonical);
        ReviewCheckDto Row(string? sha) =>
            Fixtures.Review(
                "AER-1", [repo], pullRequestUrl: PrUrl,
                mergeWork: new MergeWorkDto(WorkKinds.Merge, "its branch holds main and its build passes")) with
            {
                PullRequestHeadSha = sha,
            };
        using var rig = new Rig().Board(Row(Tip));
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));

        rig.H.Wire.Replace(
            "GET", Review, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { Row(Moved) }, Fixtures.Json));
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Comments("AER-1")).Count);
    }

    [Fact]
    public async Task No_clean_check_comments_once_across_two_ticks_and_again_once_the_head_sha_moves()
    {
        var repo = Fixtures.Repository("https://example.test/repo.git", MergeCanonical);
        ReviewCheckDto Row(string? sha) =>
            Fixtures.Review(
                "AER-1", [repo], pullRequestUrl: PrUrl,
                mergeWork: new MergeWorkDto(WorkKinds.Merge, "its branch holds main and its build passes")) with
            {
                PullRequestHeadSha = sha,
            };
        using var rig = new Rig().Board(Row(Tip));
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));

        rig.H.Wire.Replace(
            "GET", Review, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { Row(Moved) }, Fixtures.Json));
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Comments("AER-1")).Count);
    }

    [Fact]
    public async Task A_pull_request_read_failure_comments_once_across_two_ticks_and_again_once_the_head_sha_moves()
    {
        ReviewCheckDto Row(string? sha) => MergeRow("AER-1", "aer-1-thing", PrUrl) with { PullRequestHeadSha = sha };
        using var rig = new Rig().Board(Row(Tip));
        rig.H.Forge.PullRequestAnswer = new(null, "gh is not installed");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));

        rig.H.Wire.Replace(
            "GET", Review, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { Row(Moved) }, Fixtures.Json));
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Comments("AER-1")).Count);
    }

    // ---- The update half ----

    /// <summary>
    /// A row in the merges column, judged <paramref name="kind"/> (<see
    /// cref="WorkKinds.Update"/> unless said otherwise): the project's one
    /// repository, bound so <c>where.Canonical</c> resolves to <see
    /// cref="MergeCanonical"/>, and a clean merge check on <paramref name="branch"/>
    /// whose shas already match origin - so Poll's own merge-check half vouches
    /// for it and fetches nothing, leaving only this half to call the forge.
    /// Null <paramref name="kind"/> is an ordinary review row: no <c>MergeWork</c>
    /// at all.
    /// </summary>
    private static ReviewCheckDto UpdateRow(
        string key, string branch, string? pullRequestUrl = PrUrl, string? kind = WorkKinds.Update, string? judgedSha = null,
        bool isHead = true, string? playbookFilePath = null, string? dependencyFilePath = null,
        string? dependencyFileContent = null)
    {
        var sha = judgedSha ?? Tip;
        var repo = Fixtures.Repository("https://example.test/repo.git", MergeCanonical);
        var stored = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", MergeCanonical, holdsTrunk: true) with
        {
            Remote = "https://example.test/repo.git", TrunkSha = Trunk, Branch = branch, BranchSha = sha,
            PlaybookFilePath = playbookFilePath, DependencyFilePath = dependencyFilePath,
            DependencyFileContent = dependencyFileContent,
        };

        return Fixtures.Review(
            key, [repo], pullRequestUrl: pullRequestUrl,
            mergeWork: kind is null ? null : new MergeWorkDto(kind, "its branch holds main but needs the trunk brought in", isHead),
            checks: [stored]);
    }

    [Fact]
    public async Task A_row_whose_head_still_matches_the_judged_sha_is_updated_and_announced()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Reply("PUT", BroughtCurrentPath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, 7L, Tip)], rig.H.Forge.UpdateCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Brought its branch current with main, as test:/checkout.", comment);
        Assert.Contains("hatch: AER-1 branch brought current with main", rig.H.Say.Said);
        var mark = Assert.Single(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1"))).Read<BroughtCurrentRequest>();
        Assert.Equal(new BroughtCurrentRequest("main", Trunk, "test:/checkout"), mark);
    }

    // ---- A review row the board marked BringCurrent ----

    private static ReviewCheckDto MarkedReviewRow(string key = "AER-1") =>
        UpdateRow(key, "aer-1-thing", kind: null) with { BringCurrent = true };

    [Fact]
    public async Task A_marked_review_row_is_updated_once_and_announced_without_a_brought_current_mark()
    {
        using var rig = new Rig().Board(MarkedReviewRow());
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal([(rig.H.Root, 7L, Tip)], rig.H.Forge.UpdateCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Brought its branch current with main, as test:/checkout.", comment);
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_review_row_without_the_mark_is_left_alone()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing", kind: null));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_marked_review_row_in_a_project_this_runner_does_not_drive_is_left_alone()
    {
        using var rig = new Rig().Board(MarkedReviewRow());
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_marked_review_row_whose_head_moved_is_not_touched_and_says_so_once()
    {
        using var rig = new Rig().Board(MarkedReviewRow());
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Moved, Number: 7);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.StartsWith("Its pull request's head is now ", comment);
    }

    [Fact]
    public async Task A_marked_review_row_that_will_not_merge_says_so_once_and_is_not_retried()
    {
        using var rig = new Rig().Board(MarkedReviewRow());
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Conflicted, "merge conflict between base and head");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.UpdateCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Its branch does not merge cleanly with main - nothing was pushed.", comment);
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
    }

    [Fact]
    public async Task A_workflow_refusal_on_a_marked_review_row_falls_back_to_git_without_a_brought_current_mark()
    {
        using var rig = new Rig().Board(MarkedReviewRow());
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.WorkflowRefused, WorkflowRefusal);
        rig.H.Workspace.SyncedFor[(rig.H.Root, "AER-1")] =
            new Synced(SyncOutcome.Pushed, "main", "aer-1-thing", Sha: Updated, TrunkSha: NewTrunk);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Contains($"sync {rig.H.Root} AER-1 aer-1-thing", rig.H.Workspace.Calls);
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
        Assert.Single(rig.H.Wire.To("PUT", Put("AER-1")));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_row_held_behind_a_failing_trunk_makes_no_update_call_and_no_pushback()
    {
        const string Sentence = "main is failing and AER-12 is fixing it - its branch is brought current once main passes";
        var row = UpdateRow("AER-1", "aer-1-thing", kind: WorkKinds.Hold, isHead: false) with
        {
            MergeWork = new MergeWorkDto(WorkKinds.Hold, Sentence, IsHead: false),
        };
        using var rig = new Rig().Board(row);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Wire.To("POST", Pushback("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
    }

    [Fact]
    public async Task A_tick_over_parked_rows_writes_nothing()
    {
        const string Sentence = "paused - a person set it aside, and nothing picks it up until they set it back";

        // As the board answers them: a merge row held and not the head, a review row with every mark off,
        // and a landing row held.
        var merging = MergeRow("AER-1", "aer-1-thing", PrUrl, kind: WorkKinds.Hold, isHead: false) with
        {
            MergeWork = new MergeWorkDto(WorkKinds.Hold, Sentence, IsHead: false),
        };
        var reviewing = Fixtures.Review("AER-2", pullRequestUrl: PrUrl2) with { ApproveHop = false, BringCurrent = false };
        var landing = LandingRow("AER-3", kind: WorkKinds.Hold);

        using var rig = new Rig().Board(merging, reviewing, landing);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Forge.UpdateCalls);
        // Every write is a call that is not a GET: no merge, hop, landing, pushback, comment or mark.
        Assert.DoesNotContain(rig.H.Wire.Calls, c => !c.Route.StartsWith("GET ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_contributions_row_is_updated_at_its_recorded_branchs_sha_with_no_branch_named_for_its_key()
    {
        using var rig = new Rig().Board(UpdateRow("HA-2300", "ar-77-something") with { Branch = "ar-77-something" });
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("ar-77-something", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("HA-2300"), Fixtures.Comment());
        rig.H.Wire.Reply("PUT", BroughtCurrentPath("HA-2300"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, 7L, Tip)], rig.H.Forge.UpdateCalls);
    }

    [Fact]
    public async Task A_contributions_row_is_merged_at_its_recorded_branchs_sha_with_no_branch_named_for_its_key()
    {
        using var rig = new Rig().Board(MergeRow("HA-2300", "ar-77-something", PrUrl) with { Branch = "ar-77-something" });
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("ar-77-something", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("HA-2300"), Fixtures.Issue("HA-2300") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("HA-2300"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_404_from_the_brought_current_route_complains_once_and_does_not_stop_the_rest_of_the_update()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(
            ["hatch: AER-1 - the board does not know it was brought current yet - it will be asked again next tick"],
            rig.H.Say.Complained);
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Contains("hatch: AER-1 branch brought current with main", rig.H.Say.Said);
        Assert.Single(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
    }

    [Fact]
    public async Task A_moved_head_is_not_updated_and_comments_once()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Moved, Number: 7);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_conflicted_update_comments_once_and_is_not_repeated_at_the_same_judged_sha()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Conflicted, "merge conflict between base and head");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.UpdateCalls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Its branch does not merge cleanly with main - nothing was pushed.", comment);
        Assert.Empty(rig.H.Say.Said.Where(l => l.StartsWith("hatch: AER-1", StringComparison.Ordinal)));
        Assert.Empty(rig.H.Wire.To("PUT", Put("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
    }

    [Fact]
    public async Task A_successful_update_writes_its_own_merge_check_when_the_second_read_already_shows_the_new_head()
    {
        using var rig = new Rig().Board(UpdateRow(
            "AER-1", "aer-1-thing", playbookFilePath: ".hatch/playbooks.yaml",
            dependencyFilePath: ".hatch/dependencies.json", dependencyFileContent: "{\"dependencies\":[\"postgres\"]}"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));

        // Before UpdateAsync runs, every read (including the pull request
        // half's own, ahead of this one) still finds the judged sha; the
        // read right after it - the fast path's own - already shows the new
        // head the forge's merge produced.
        rig.H.Forge.PullRequestReading = (_, _, _) => rig.H.Forge.UpdateCalls.Count == 0
            ? new PullRequestAnswer(PullRequestStates.Open, null, HeadSha: Tip, Number: 7)
            : new PullRequestAnswer(PullRequestStates.Open, null, HeadSha: Updated, Base: "main", BaseSha: NewTrunk);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        var put = Assert.Single(rig.H.Wire.To("PUT", Put("AER-1"))).Read<MergeCheckRequest>();
        Assert.Equal(Updated, put.BranchSha);
        Assert.Equal("aer-1-thing", put.Branch);
        Assert.Equal(MergeVerdicts.Clean, put.Verdict);
        Assert.True(put.HoldsTrunk);
        Assert.Empty(put.Files!);
        Assert.Equal(".hatch/playbooks.yaml", put.PlaybookFilePath);
        Assert.Equal(".hatch/dependencies.json", put.DependencyFilePath);
        Assert.Equal("{\"dependencies\":[\"postgres\"]}", put.DependencyFileContent);
        Assert.Equal("main", put.Trunk);
        Assert.Equal(NewTrunk, put.TrunkSha);
        Assert.Empty(rig.H.Workspace.Calls);
    }

    [Fact]
    public async Task A_successful_update_s_merge_check_follows_on_a_later_tick_once_the_background_merge_finishes()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));

        var finished = false;
        rig.H.Forge.PullRequestReading = (_, _, _) => rig.H.Forge.UpdateCalls.Count == 0
            ? new PullRequestAnswer(PullRequestStates.Open, null, HeadSha: Tip, Number: 7)
            : finished
                ? new PullRequestAnswer(PullRequestStates.Open, null, HeadSha: Updated, Base: "main", BaseSha: NewTrunk)
                // The fast path's own read, same tick as the update: the
                // forge's background merge has not finished yet, so this
                // still shows the old head.
                : new PullRequestAnswer(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        Assert.Empty(rig.H.Wire.To("PUT", Put("AER-1")));

        finished = true;
        await rig.Later().RunAsync();

        var put = Assert.Single(rig.H.Wire.To("PUT", Put("AER-1"))).Read<MergeCheckRequest>();
        Assert.Equal(Updated, put.BranchSha);
        Assert.True(put.HoldsTrunk);
        Assert.Empty(rig.H.Workspace.Calls);
    }

    [Fact]
    public async Task A_generic_update_failure_complains_is_retried_next_interval_and_says_why_on_the_ticket_once()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(null, "gh is not installed");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Forge.UpdateCalls.Count);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("The forge would not bring its branch current with main - gh is not installed. This runner keeps asking.", comment);
        Assert.All(rig.H.Say.Complained, l => Assert.Equal("hatch: could not bring AER-1's branch current in checkout - gh is not installed", l));
        Assert.DoesNotContain(rig.H.Workspace.Calls, c => c.StartsWith("sync", StringComparison.Ordinal));
    }

    private const string WorkflowRefusal =
        "refusing to allow an OAuth App to create or update workflow `.github/workflows/ci.yml` without `workflow` scope";

    [Fact]
    public async Task A_workflow_refusal_brings_the_branch_current_with_git_and_tells_the_board_as_an_update_does()
    {
        using var rig = new Rig().Board(UpdateRow(
            "AER-1", "aer-1-thing", playbookFilePath: ".hatch/playbooks.yaml",
            dependencyFilePath: ".hatch/dependencies.json", dependencyFileContent: "{\"dependencies\":[\"postgres\"]}"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.WorkflowRefused, WorkflowRefusal);
        rig.H.Workspace.SyncedFor[(rig.H.Root, "AER-1")] =
            new Synced(SyncOutcome.Pushed, "main", "aer-1-thing", Sha: Updated, TrunkSha: NewTrunk);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Reply("PUT", BroughtCurrentPath("AER-1"), HttpStatusCode.NoContent);

        await rig.RunAsync();

        // The branch the board judged, not one guessed from the key.
        Assert.Contains($"sync {rig.H.Root} AER-1 aer-1-thing", rig.H.Workspace.Calls);
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal(
            $"Brought its branch current with main with git, as test:/checkout. The forge would not with this runner's sign-in - {WorkflowRefusal}.",
            comment);
        Assert.Contains(rig.H.Say.Said, l => l.StartsWith("hatch: AER-1 branch brought current with main with git", StringComparison.Ordinal));

        var mark = Assert.Single(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1"))).Read<BroughtCurrentRequest>();
        Assert.Equal(new BroughtCurrentRequest("main", NewTrunk, "test:/checkout"), mark);

        var put = Assert.Single(rig.H.Wire.To("PUT", Put("AER-1"))).Read<MergeCheckRequest>();
        Assert.Equal(MergeVerdicts.Clean, put.Verdict);
        Assert.True(put.HoldsTrunk);
        Assert.Equal("aer-1-thing", put.Branch);
        Assert.Equal(Updated, put.BranchSha);
        Assert.Equal("main", put.Trunk);
        Assert.Equal(NewTrunk, put.TrunkSha);
        Assert.Equal(".hatch/playbooks.yaml", put.PlaybookFilePath);
        Assert.Equal(".hatch/dependencies.json", put.DependencyFilePath);

        // The forge's refusal is the forge answering, not a lost sign-in, and nothing is said as a complaint.
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_workflow_refusal_git_cannot_push_either_says_both_once_and_is_not_tried_again_at_the_same_sha()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.WorkflowRefused, WorkflowRefusal);
        rig.H.Workspace.SyncedFor[(rig.H.Root, "AER-1")] =
            new Synced(SyncOutcome.Refused, "main", "aer-1-thing", Sha: Updated, Why: "permission denied (publickey)");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.UpdateCalls);
        Assert.Single(rig.H.Workspace.Calls, c => c.StartsWith("sync", StringComparison.Ordinal));
        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal(
            $"Could not bring its branch current with main. The forge would not with this runner's sign-in - {WorkflowRefusal}. "
            + "Git could not either - origin refused the push - permission denied (publickey).",
            comment);
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", Put("AER-1")));
    }

    [Fact]
    public async Task A_workflow_refusal_whose_merge_conflicts_in_git_says_so_like_the_forges_own_conflict()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.WorkflowRefused, WorkflowRefusal);
        rig.H.Workspace.SyncedFor[(rig.H.Root, "AER-1")] =
            new Synced(SyncOutcome.Conflicted, "main", "aer-1-thing", Files: [".github/workflows/ci.yml"]);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        var comment = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Equal("Its branch does not merge cleanly with main - nothing was pushed.", comment);
        Assert.Empty(rig.H.Wire.To("PUT", BroughtCurrentPath("AER-1")));
    }

    [Theory]
    [InlineData(WorkKinds.Merge)]
    [InlineData(WorkKinds.Hold)]
    [InlineData(null)]
    public async Task A_row_not_judged_update_is_never_asked_about_by_this_half(string? kind)
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing", kind: kind));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip, Number: 7);
        rig.H.Forge.MergeAnswer = new(true, null);

        await rig.RunAsync();

        // The merge half above still reads it and acts on a Merge row - what is
        // this half's alone is that it never calls UpdateAsync.
        Assert.Empty(rig.H.Forge.UpdateCalls);
    }

    [Fact]
    public async Task An_update_row_with_no_pull_request_url_is_never_asked_about_by_this_half()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing", pullRequestUrl: null));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Forge.UpdateCalls);
    }

    [Fact]
    public async Task A_runner_with_no_checkout_of_the_repository_skips_the_update_half_and_says_so_once()
    {
        var repo = Fixtures.Repository("https://example.other/repo.git", MergeCanonical);
        var stored = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", MergeCanonical, holdsTrunk: true) with
        {
            Remote = "https://example.other/repo.git", TrunkSha = Trunk, Branch = "aer-1-thing", BranchSha = Tip,
        };
        var review = Fixtures.Review(
            "AER-1", [repo], pullRequestUrl: PrUrl,
            mergeWork: new MergeWorkDto(WorkKinds.Update, "its branch holds main but needs the trunk brought in"),
            checks: [stored]);
        using var rig = new Rig().Board(review);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads();
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Equal(
            "No checkout here matches its repository, so its pull request is not read.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
        Assert.Equal(
            "hatch: AER-1 - no checkout here matches its repository, so its pull request is not read",
            Assert.Single(rig.H.Say.Complained));
    }

    [Fact]
    public async Task A_forge_that_cannot_read_the_pull_request_on_an_update_row_is_skipped_with_the_one_checkout_complaint()
    {
        using var rig = new Rig().Board(UpdateRow("AER-1", "aer-1-thing"));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(null, "gh is not installed");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Equal(
            "Could not read its pull request in checkout - gh is not installed.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
        Assert.NotEmpty(rig.H.Say.Complained);
        Assert.All(
            rig.H.Say.Complained,
            l => Assert.Equal("hatch: could not read pull requests in checkout - gh is not installed", l));
    }

    [Fact]
    public async Task An_update_row_whose_chosen_repository_holds_no_clean_check_comments_once()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", matchedRemote: "https://example.test/two.git");
        var cleanOnTwo = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", "example.test/two", holdsTrunk: true) with
        {
            Remote = "https://example.test/two.git", Branch = "aer-1-thing", BranchSha = Tip,
        };
        var review = Fixtures.Review(
            "AER-1", [one, two], pullRequestUrl: PrUrl,
            mergeWork: new MergeWorkDto(WorkKinds.Update, "its branch holds main but needs the trunk brought in"),
            checks: [cleanOnTwo]);
        using var rig = new Rig().Board(review);
        var runtime = rig.H.Runtime with
        {
            Clock = rig.Clock,
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.Train.TickAsync(runtime, default);

        Assert.Empty(rig.H.Forge.UpdateCalls);
        Assert.Equal(
            "There is no clean merge check for one yet to act on.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
    }

    [Fact]
    public async Task Two_projects_heads_both_act_in_the_same_tick()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl, isHead: true),
            UpdateRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2, isHead: true));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl] = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null, HeadSha: Tip2, Number: 7);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Forge.UpdateAnswer = new(UpdateOutcomes.Updated, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Json("POST", Comments("AER-2"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
        Assert.Equal([(rig.H.Root, 7L, Tip2)], rig.H.Forge.UpdateCalls);
    }

    // ---- The pushback half ----

    private static string Pushback(string key) => $"/api/work/{key}/pushback";

    /// <summary>
    /// A row in the merges column, judged <paramref name="kind"/> (<see
    /// cref="WorkKinds.Pushback"/> unless said otherwise). This half itself reads
    /// nothing from git or <c>gh</c> - only <c>issue.MergeWork</c> and
    /// <c>issue.PullRequestUrl</c> - but the row still needs a repository and a
    /// clean, up to date merge check the same as <see cref="MergeRow"/> gives,
    /// so Poll's own merge-check half vouches for it and leaves this half as the
    /// only thing with anything to say. Null <paramref name="kind"/> is an
    /// ordinary review row: no <c>MergeWork</c> at all.
    /// </summary>
    private static ReviewCheckDto PushbackRow(string key, string branch, string pullRequestUrl, string? kind = WorkKinds.Pushback)
    {
        var repo = Fixtures.Repository("https://example.test/repo.git", MergeCanonical);
        var stored = Fixtures.MergeCheck(MergeVerdicts.Clean, "main", MergeCanonical, holdsTrunk: true) with
        {
            Remote = "https://example.test/repo.git", TrunkSha = Trunk, Branch = branch, BranchSha = Tip,
        };

        return Fixtures.Review(
            key, [repo], pullRequestUrl: pullRequestUrl,
            mergeWork: kind is null ? null : new MergeWorkDto(kind, "its branch conflicts with main - back to review to fix it"),
            checks: [stored]);
    }

    [Fact]
    public async Task A_pushback_row_is_asked_about_once_and_the_issue_leaves_the_column()
    {
        using var rig = new Rig().Board(PushbackRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Wire.Json("POST", Pushback("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "In Review") });

        await rig.RunAsync();

        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Pushback("AER-1"))).Read<PullRequestPushbackRequest>().Url);
        Assert.Contains("hatch: AER-1 pull request pushed back -> In Review", rig.H.Say.Said);
    }

    [Theory]
    [InlineData(WorkKinds.Merge)]
    [InlineData(WorkKinds.Update)]
    [InlineData(WorkKinds.Hold)]
    [InlineData(WorkKinds.Pending)]
    [InlineData(null)]
    public async Task A_row_not_judged_pushback_is_never_asked_about_by_this_half(string? kind)
    {
        using var rig = new Rig().Board(PushbackRow("AER-1", "aer-1-thing", PrUrl, kind: kind));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));

        await rig.RunAsync();

        // kind: null also covers a review row with no MergeWork at all.
        Assert.Empty(rig.H.Wire.To("POST", Pushback("AER-1")));
    }

    [Fact]
    public async Task A_409_from_the_pushback_route_is_a_silent_walk_on()
    {
        using var rig = new Rig().Board(PushbackRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Wire.Reply("POST", Pushback("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();

        Assert.Empty(rig.H.Say.Complained);
        Assert.Empty(rig.H.Say.Said);
    }

    // ---- The approve half ----

    private static string Hop(string key) => $"/api/work/{key}/hop";

    /// <summary>An ordinary review row the board marked as a clear approve hop (<paramref name="marked"/>), or did not.</summary>
    private static ReviewCheckDto ApproveRow(string key, bool marked = true) =>
        Fixtures.Review(key, pullRequestUrl: PrUrl) with { ApproveHop = marked };

    [Fact]
    public async Task A_marked_review_row_in_a_driven_project_is_hopped_once_and_announced()
    {
        using var rig = new Rig().Board(ApproveRow("AER-1"));
        rig.H.Wire.Json("POST", Hop("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 5 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(5, "Approved") });

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Hop("AER-1")));
        Assert.Contains("hatch: AER-1 approved -> Approved", rig.H.Say.Said);
    }

    [Fact]
    public async Task An_approve_row_in_a_project_this_runner_does_not_drive_is_left_alone()
    {
        using var rig = new Rig().Board(ApproveRow("AER-1"));
        rig.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Hop("AER-1")));
    }

    [Fact]
    public async Task A_review_row_the_board_did_not_mark_is_never_hopped_by_this_half()
    {
        using var rig = new Rig().Board(ApproveRow("AER-1", marked: false));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Hop("AER-1")));
    }

    [Fact]
    public async Task A_409_from_the_hop_route_is_walked_past_and_the_next_row_is_still_tried()
    {
        using var rig = new Rig().Board(ApproveRow("AER-1"), ApproveRow("AER-2"));
        rig.H.Wire.Reply("POST", Hop("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");
        rig.H.Wire.Json("POST", Hop("AER-2"), Fixtures.Issue("AER-2") with { StatusId = 5 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(5, "Approved") });

        await rig.RunAsync();

        Assert.Empty(rig.H.Say.Complained);
        Assert.Single(rig.H.Wire.To("POST", Hop("AER-1")));
        Assert.Single(rig.H.Wire.To("POST", Hop("AER-2")));
        Assert.Contains("hatch: AER-2 approved -> Approved", rig.H.Say.Said);
    }

    // ---- The landing half ----

    private static string Landed(string key) => $"/api/work/{key}/landed";

    /// <summary>
    /// A trunk-landing row in review, judged <paramref name="kind"/> (<see
    /// cref="WorkKinds.Land"/> unless said otherwise). It carries no pull
    /// request and no <c>MergeWork</c>, so no other half acts on it.
    /// </summary>
    private static ReviewCheckDto LandingRow(string key, string? kind = WorkKinds.Land, bool landings = true) =>
        Fixtures.Review(key) with
        {
            LandingWork = kind is null ? null : new LandingWorkDto(kind, "landed and green"),
            Landings = landings
                ? [new LandingDto("https://example.test/repo.git", MergeCanonical, "main", Trunk, null, DateTimeOffset.UnixEpoch, null)]
                : null,
        };

    [Fact]
    public async Task A_land_row_is_landed_once_and_announced()
    {
        using var rig = new Rig().Board(LandingRow("AER-1"));
        rig.H.Wire.Json("POST", Landed("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Landed("AER-1")));
        Assert.Contains("hatch: AER-1 landed on main -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_land_row_without_landings_is_announced_on_the_trunk()
    {
        using var rig = new Rig().Board(LandingRow("AER-1", landings: false));
        rig.H.Wire.Json("POST", Landed("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Contains("hatch: AER-1 landed on the trunk -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_land_row_whose_project_is_not_driven_is_never_landed()
    {
        using var rig = new Rig().Board(LandingRow("AER-1"));
        rig.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Landed("AER-1")));
    }

    [Theory]
    [InlineData(WorkKinds.Pending)]
    [InlineData(WorkKinds.Hold)]
    [InlineData(null)]
    public async Task A_row_not_judged_land_is_never_landed(string? kind)
    {
        using var rig = new Rig().Board(LandingRow("AER-1", kind));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Landed("AER-1")));
    }

    [Fact]
    public async Task A_409_from_the_landed_route_is_a_silent_walk_on()
    {
        using var rig = new Rig().Board(LandingRow("AER-1"));
        rig.H.Wire.Reply("POST", Landed("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();

        Assert.Empty(rig.H.Say.Complained);
        Assert.Empty(rig.H.Say.Said);
    }

    [Fact]
    public async Task A_500_from_the_landed_route_is_complained_of_once_and_tried_again_next_tick()
    {
        using var rig = new Rig().Board(LandingRow("AER-1"));
        rig.H.Wire.Reply("POST", Landed("AER-1"), HttpStatusCode.InternalServerError, "boom");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Landed("AER-1")).Count);
        var line = Assert.Single(rig.H.Say.Complained);
        Assert.StartsWith("hatch: AER-1 - the board would not take the landing - ", line);
    }

    // ---- The driven gate ----

    [Fact]
    public async Task An_open_merges_column_row_whose_project_is_not_driven_is_read_but_never_acted_on()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl), MergeRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestAnswer = Forged();

        await rig.RunAsync();

        Assert.NotEmpty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("AER-2")));
        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Closed("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    // ---- The pace of a runner that does not drive ----

    private static Rig PacedRig(bool drives, params ReviewCheckDto[] rows)
    {
        var rig = new Rig().Board(rows.Length > 0 ? rows : [MergeRow("AER-1", "aer-1-thing", PrUrl)]);
        if (!drives) rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("aer-2-other", Tip2)]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        return rig;
    }

    [Fact]
    public async Task A_runner_that_does_not_drive_a_project_reads_its_pull_requests_once_per_interval()
    {
        using var rig = PacedRig(drives: false);

        await rig.RunAsync();
        await rig.RunAsync();
        Assert.Single(rig.H.Forge.PullRequestListReads);

        await rig.Later().RunAsync();
        Assert.Equal(2, rig.H.Forge.PullRequestListReads.Count);
    }

    [Fact]
    public async Task A_runner_that_drives_a_project_reads_its_pull_requests_every_tick()
    {
        using var rig = PacedRig(drives: true);

        await rig.RunAsync();
        await rig.RunAsync();

        Assert.Equal(2, rig.H.Forge.PullRequestListReads.Count);
    }

    [Fact]
    public async Task A_merge_found_on_the_paced_tick_is_still_reported_by_a_runner_that_does_not_drive()
    {
        using var rig = PacedRig(drives: false);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        await rig.RunAsync();
        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-1")));

        await rig.Later().RunAsync();
        Assert.Single(rig.H.Wire.To("POST", Merged("AER-1")));
    }

    [Fact]
    public async Task Two_rows_of_one_project_a_runner_does_not_drive_are_both_read_in_the_tick_that_reads()
    {
        using var rig = PacedRig(
            drives: false, MergeRow("AER-1", "aer-1-thing", PrUrl), MergeRow("AER-2", "aer-2-other", PrUrl2, judgedSha: Tip2));

        await rig.RunAsync();

        Assert.Contains(rig.H.Forge.PullRequestReads, r => r.EndsWith(PrUrl));
        Assert.Contains(rig.H.Forge.PullRequestReads, r => r.EndsWith(PrUrl2));
    }

    [Fact]
    public async Task A_restart_of_a_project_makes_a_runner_that_does_not_drive_it_read_again_at_once()
    {
        using var rig = PacedRig(drives: false);

        await rig.RunAsync();
        await rig.RunAsync();
        Assert.Single(rig.H.Forge.PullRequestListReads);

        rig.H.Runtime.Readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.RunAsync();

        Assert.Equal(2, rig.H.Forge.PullRequestListReads.Count);
    }

    [Theory]
    [InlineData(WorkKinds.Merge)]
    [InlineData(WorkKinds.Hold)]
    public async Task A_merged_pull_request_on_a_merges_column_row_closes_it_with_no_driver_and_no_branch(string kind)
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, kind: kind));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: []);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>().Url);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
        Assert.Empty(rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_409_from_the_merged_route_on_a_non_driven_merges_column_row_is_a_silent_walk_on()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();

        // The first 409 is the race the walk-on was written for: nothing about the merge is said.
        // (The told-nothing line is another matter, and has its own tests.)
        Assert.DoesNotContain(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.H.Say.Said, l => l.Contains("pull request merged", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_loop_told_it_drives_nothing_says_so_once_while_it_lasts_and_again_when_it_changes()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);

        await rig.RunAsync();
        await rig.RunAsync();

        var line = Assert.Single(rig.H.Say.Complained, l => l.Contains("drives no merge train", StringComparison.Ordinal));
        Assert.Contains("AER", line, StringComparison.Ordinal);

        rig.Runtime.Readout.SetDrives(["AER"]);
        await rig.RunAsync();
        rig.Runtime.Readout.SetDrives([]);
        await rig.RunAsync();

        Assert.Equal(2, rig.H.Say.Complained.Count(l => l.Contains("drives no merge train", StringComparison.Ordinal)));
    }

    // ---- A driving list that expires ----

    private const string RunnerRoute = "/api/runners/test%3A%2Fcheckout";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static RunnerDto RunnerAnswer(IReadOnlyList<string> drives, int goneAfterSeconds) =>
        new("test:/checkout", "key", default, default, null, null, null, "working", null, null, null, null,
            goneAfterSeconds, [], null, null, null, null, null, Drives: drives);

    private static void SetUpAMerge(Rig rig)
    {
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
    }

    [Fact]
    public async Task A_loop_the_board_has_not_confirmed_within_the_bound_merges_nothing()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        SetUpAMerge(rig);

        rig.Silent((int)Bound.TotalSeconds + 1);
        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.False(rig.Runtime.Readout.Drives("AER"));
    }

    [Fact]
    public async Task A_loop_inside_the_bound_still_merges()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        SetUpAMerge(rig);

        rig.Silent((int)Bound.TotalSeconds - 1);
        await rig.RunAsync();

        Assert.Single(rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task An_aged_out_loop_still_reports_a_merge_made_by_hand()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: []);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        rig.Silent((int)Bound.TotalSeconds + 1);
        await rig.RunAsync();

        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>().Url);
        Assert.Empty(rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_list_that_ages_out_is_said_once_over_three_ticks_and_never_as_told_nothing()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        SetUpAMerge(rig);

        rig.Silent((int)Bound.TotalSeconds + 1);
        await rig.RunAsync();
        await rig.Silent(5).RunAsync();
        await rig.Silent(5).RunAsync();

        var line = Assert.Single(rig.H.Say.Complained, l => l.Contains("has stopped driving", StringComparison.Ordinal));
        Assert.Contains("AER", line, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.H.Say.Complained, l => l.Contains("drives no merge train", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_loop_the_board_names_a_project_for_again_says_it_drives_again_once_and_can_age_out_again()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        SetUpAMerge(rig);

        rig.Silent((int)Bound.TotalSeconds + 1);
        await rig.RunAsync();

        rig.Runtime.Readout.SetDrives(["AER"]);
        await rig.RunAsync();
        await rig.Silent(5).RunAsync();

        Assert.Single(rig.H.Say.Said, l => l.Contains("drives again", StringComparison.Ordinal));

        rig.Silent((int)Bound.TotalSeconds + 1);
        await rig.RunAsync();

        Assert.Equal(2, rig.H.Say.Complained.Count(l => l.Contains("has stopped driving", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_bound_the_board_gives_is_the_one_a_silent_loop_stops_at()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDriveBound(TimeSpan.FromSeconds(30));

        rig.Silent(29);
        Assert.True(rig.Runtime.Readout.Drives("AER"));

        rig.Silent(2);
        Assert.False(rig.Runtime.Readout.Drives("AER"));
    }

    /// <summary>
    /// Lets fake time pass a second at a time, with real time between so the ask and the tick can run,
    /// until the condition holds - never one jump, which can land before the ask has set its next wait.
    /// </summary>
    private static async Task StepUntilAsync(Rig rig, Func<bool> until, string what, Func<bool>? always = null)
    {
        var real = System.Diagnostics.Stopwatch.StartNew();
        while (real.ElapsedMilliseconds < 30_000)
        {
            if (until()) return;
            Assert.True(always?.Invoke() ?? true, "the invariant broke while waiting for " + what);
            rig.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5);
        }

        Assert.Fail($"waited for {what}, and it did not happen");
    }

    [Fact]
    public async Task The_ask_keeps_a_loop_driving_across_several_bounds_with_no_beat_at_all()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Wire.Serve("GET", RunnerRoute, _ => JsonSerializer.Serialize(RunnerAnswer(["AER"], 90), Fixtures.Json));
        var started = rig.Clock.GetUtcNow();

        await using var train = MergeTrain.Start(rig.Runtime, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(Interval));
        await StepUntilAsync(
            rig, () => rig.Clock.GetUtcNow() - started > Bound * 3 + Bound, "four bounds to pass",
            always: () => rig.Runtime.Readout.Drives("AER"));

        Assert.True(rig.H.Wire.Count("GET", RunnerRoute) >= 9);
    }

    [Fact]
    public async Task A_loop_the_board_no_longer_elects_stops_within_one_ask_and_not_one_bound()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        string[] drives = ["AER"];
        rig.H.Wire.Serve("GET", RunnerRoute, _ => JsonSerializer.Serialize(RunnerAnswer(drives, 90), Fixtures.Json));

        await using var train = MergeTrain.Start(rig.Runtime, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(Interval));
        await Harness.Eventually(() => rig.H.Wire.Count("GET", RunnerRoute) >= 1, "the first ask");
        Assert.True(rig.Runtime.Readout.Drives("AER"));

        drives = [];
        var changed = rig.Clock.GetUtcNow();
        await StepUntilAsync(rig, () => !rig.Runtime.Readout.Drives("AER"), "the loop to stop driving");

        Assert.True(rig.Clock.GetUtcNow() - changed < Bound);
    }

    [Fact]
    public async Task A_failed_read_changes_nothing_and_the_list_ages()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Wire.Reply("GET", RunnerRoute, HttpStatusCode.InternalServerError, "boom");

        await using var train = MergeTrain.Start(rig.Runtime, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(Interval));
        Assert.True(rig.Runtime.Readout.Drives("AER"));
        await StepUntilAsync(rig, () => !rig.Runtime.Readout.Drives("AER"), "the list to age");

        Assert.True(rig.Runtime.Readout.DrivesAgedOut);
    }

    [Fact]
    public async Task The_ask_waits_for_a_first_beat()
    {
        using var rig = new Rig();
        rig.H.Wire.Json("GET", Review, Array.Empty<ReviewCheckDto>());
        rig.H.Wire.Json("GET", "/api/trunk-builds", Array.Empty<TrunkBuildDto>());
        rig.H.Wire.Json("GET", "/api/projects", Array.Empty<ProjectDto>());

        await using var train = MergeTrain.Start(rig.Runtime, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(Interval));
        for (var step = 0; step < 3; step++)
        {
            rig.Clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(Harness.Beat * 2);
        }

        Assert.Equal(0, rig.H.Wire.Count("GET", RunnerRoute));
        Assert.False(rig.Runtime.Readout.DrivesTold);
    }

    [Fact]
    public async Task A_loop_not_yet_told_anything_says_nothing_about_driving()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);

        await rig.RunAsync();

        Assert.DoesNotContain(rig.H.Say.Complained, l => l.Contains("drives no merge train", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_409_that_repeats_with_the_same_sentence_is_said_once_while_it_lasts()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();
        Assert.DoesNotContain(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));

        await rig.RunAsync();
        var said = Assert.Single(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));
        Assert.Contains("AER-1 moved", said, StringComparison.Ordinal);

        await rig.RunAsync();
        Assert.Single(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every runner reports every merge it sees, and the board pays a whole-board read for each report
    /// before it refuses one. A refusal that came back twice running is not reported again on every tick:
    /// only once the interval has passed.
    /// </summary>
    [Fact]
    public async Task A_merge_refused_twice_running_is_not_reported_again_until_the_interval_passes()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 is claimed\"");

        // The first 409 is a race, and is asked again next tick; the second is a refusal.
        await rig.RunAsync();
        await rig.RunAsync();
        Assert.Equal(2, rig.H.Wire.To("POST", Merged("AER-1")).Count);

        await rig.RunAsync();
        await rig.Later(Interval - 1).RunAsync();
        Assert.Equal(2, rig.H.Wire.To("POST", Merged("AER-1")).Count);

        // Still one line while it lasts, on the ticks that skip as on the ones that ask.
        Assert.Single(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));

        await rig.Later(1).RunAsync();
        Assert.Equal(3, rig.H.Wire.To("POST", Merged("AER-1")).Count);
        Assert.Single(rig.H.Say.Complained, l => l.Contains("would not take the merge", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_merge_is_reported_again_at_once_when_its_row_changes()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 is claimed\"");

        await rig.RunAsync();
        await rig.RunAsync();
        await rig.RunAsync();
        Assert.Equal(2, rig.H.Wire.To("POST", Merged("AER-1")).Count);

        // The branch moved on: a new head is a new row, whatever the board said about the old one.
        var moved = MergeRow("AER-1", "aer-1-thing", PrUrl, judgedSha: Tip2) with { PullRequestHeadSha = Tip2 };
        rig.H.Wire.Replace("GET", Review, HttpStatusCode.OK, JsonSerializer.Serialize(new[] { moved }, Fixtures.Json));
        await rig.RunAsync();

        Assert.Equal(3, rig.H.Wire.To("POST", Merged("AER-1")).Count);
    }

    [Fact]
    public async Task A_refused_merge_the_board_then_takes_is_announced_and_forgotten()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Reply("POST", Merged("AER-1"), HttpStatusCode.Conflict, "\"AER-1 is claimed\"");
        await rig.RunAsync();
        await rig.RunAsync();

        rig.H.Wire.Replace("POST", Merged("AER-1"), HttpStatusCode.OK,
            JsonSerializer.Serialize(Fixtures.Issue("AER-1") with { StatusId = 4 }, Fixtures.Json));
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        await rig.Later().RunAsync();

        Assert.Equal(3, rig.H.Wire.To("POST", Merged("AER-1")).Count);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_closed_pull_request_on_a_merges_column_row_is_left_alone_with_no_driver()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Closed("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Empty(rig.H.Forge.MergeCalls);
    }

    [Fact]
    public async Task A_merges_column_row_whose_project_is_driven_is_merged_exactly_as_today()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>().Url);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task The_gate_is_evaluated_per_row_not_once_per_tick()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl, projectKey: "AER"),
            MergeRow("ZEN-1", "zen-1-thing", PrUrl2, judgedSha: Tip2, projectKey: "ZEN"));
        rig.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("zen-1-thing", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl] = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.MergeAnswer = new(true, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl, Tip)], rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Wire.To("POST", Merged("ZEN-1")));
        Assert.Empty(rig.H.Wire.To("PUT", StatePath("ZEN-1")));
    }

    [Fact]
    public async Task A_review_column_row_acts_regardless_of_the_driven_set()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, kind: null));
        rig.Runtime.Readout.SetDrives([]);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Merged, null);
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {PrUrl}"], rig.H.Forge.PullRequestReads);
        var merged = Assert.Single(rig.H.Wire.To("POST", Merged("AER-1"))).Read<PullRequestMergedRequest>();
        Assert.Equal(PrUrl, merged.Url);
        // Reporting a merge this runner only saw on the forge, not one it made
        // itself - the board's record of who last drove names nothing for it.
        Assert.Null(merged.MadeMerge);
        Assert.Contains("hatch: AER-1 pull request merged -> Done", rig.H.Say.Said);
    }

    [Fact]
    public async Task Cancellation_ends_the_poll_rather_than_being_swallowed_as_a_failure()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1"));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Train.TickAsync(rig.Runtime, cancelled.Token));
    }

    // ---- The head's build ----

    private static string BuildPut(string key) => $"/api/issues/{key}/build-check";

    private static ForgeAnswer Built(string verdict) => new(new BuildRead(verdict, []), null);

    /// <summary>A board that takes any build verdict for AER-1 and answers with <paramref name="kept"/>.</summary>
    private static Rig Taking(Rig rig, BuildCheckDto? kept = null, string verdict = BuildVerdicts.Passed)
    {
        rig.H.Wire.Json("PUT", BuildPut("AER-1"), kept ?? Fixtures.Build(verdict, MergeCanonical, Tip));
        rig.H.Forge.Answer = Built(verdict);
        return rig;
    }

    [Fact]
    public async Task A_head_with_no_stored_build_has_its_build_read_and_written_in_one_tick()
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)));

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip}"], rig.H.Forge.Reads);
        var put = Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1"))).Read<BuildCheckRequest>();
        Assert.Equal(
            (rig.Runtime.Checkouts.Single().Remote, "aer-1-thing", Tip, BuildVerdicts.Passed, rig.Runtime.RunnerName),
            (put.Remote, put.Branch, put.Sha, put.Verdict, put.Runner));
        Assert.Empty(put.Failing!);
        Assert.Contains($"hatch: AER-1 build on {Tip[..7]} passed", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_failed_build_is_written_with_the_checks_that_failed()
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)), verdict: BuildVerdicts.Failed);
        rig.H.Forge.Answer = new(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", "https://x.test/api")]), null);

        await rig.RunAsync();

        var put = Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1"))).Read<BuildCheckRequest>();
        var failing = Assert.Single(put.Failing!);
        Assert.Equal(("api", "https://x.test/api"), (failing.Name, failing.Url));
    }

    [Theory]
    [InlineData(BuildVerdicts.Passed)]
    [InlineData(BuildVerdicts.Failed)]
    public async Task A_concluded_build_is_read_once_and_not_again_on_an_unchanged_board(string verdict)
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)), verdict: verdict);

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.Reads);
        Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1")));
    }

    [Fact]
    public async Task A_pending_build_is_asked_again_every_tick()
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)), verdict: BuildVerdicts.Pending);

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Forge.Reads.Count);
    }

    [Fact]
    public async Task A_none_inside_the_window_is_asked_again_and_one_past_it_is_not()
    {
        var since = DateTimeOffset.UnixEpoch;
        var inside = Fixtures.Build(BuildVerdicts.None, MergeCanonical, Tip, since) with { CheckedAt = since + Poll.NoneWindow - TimeSpan.FromSeconds(1) };
        using var asking = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold, builds: [inside])), inside, BuildVerdicts.None);

        await asking.RunAsync();
        await asking.Later().RunAsync();

        Assert.Equal(2, asking.H.Forge.Reads.Count);

        // The board's own answer, past the window, is what ends the asking.
        var past = inside with { CheckedAt = since + Poll.NoneWindow };
        using var settled = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)), past, BuildVerdicts.None);

        await settled.RunAsync();
        await settled.Later().RunAsync();

        Assert.Single(settled.H.Forge.Reads);

        // And a board that already holds the none past the window is not asked at all.
        using var holding = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold, builds: [past])), past, BuildVerdicts.None);

        await holding.RunAsync();

        Assert.Empty(holding.H.Forge.Reads);
    }

    [Fact]
    public async Task A_build_the_board_already_holds_concluded_for_the_sha_is_not_read()
    {
        var stored = Fixtures.Build(BuildVerdicts.Passed, MergeCanonical, Tip);
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold, builds: [stored])));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
        Assert.Empty(rig.H.Wire.To("PUT", BuildPut("AER-1")));
    }

    [Fact]
    public async Task A_stored_build_about_another_sha_is_read_again()
    {
        var stored = Fixtures.Build(BuildVerdicts.Passed, MergeCanonical, Moved);
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold, builds: [stored])));

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip}"], rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_row_that_is_not_the_head_is_not_read()
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold, isHead: false)));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_head_of_a_project_this_runner_does_not_drive_is_not_read()
    {
        using var rig = Taking(new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold)));
        rig.H.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_head_with_no_clean_merge_check_is_not_read()
    {
        var row = MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold);
        row = row with { MergeChecks = [row.MergeChecks[0] with { Verdict = MergeVerdicts.Conflicted }] };
        using var rig = Taking(new Rig().Board(row));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_forge_that_cannot_answer_is_one_line_and_one_attempt_and_the_merge_half_still_runs()
    {
        using var rig = new Rig().Board(
            MergeRow("AER-1", "aer-1-thing", PrUrl), MergeRow("AER-2", "aer-2-thing", PrUrl2));
        rig.H.Forge.Answer = new(null, "gh is not installed");
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Open, null, HeadSha: Moved);
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Json("POST", Comments("AER-2"), Fixtures.Comment());

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Forge.Reads.Count);
        Assert.Equal(["hatch: could not read builds in checkout - gh is not installed"], rig.H.Say.Complained);
        Assert.NotEmpty(rig.H.Forge.PullRequestReads);
        Assert.NotEmpty(rig.H.Wire.To("POST", Comments("AER-1")));
    }

    [Fact]
    public async Task A_board_that_refuses_the_build_is_one_complaint_and_is_asked_again()
    {
        using var rig = new Rig().Board(MergeRow("AER-1", "aer-1-thing", PrUrl, WorkKinds.Hold));
        rig.H.Forge.Answer = Built(BuildVerdicts.Passed);
        rig.H.Wire.Reply("PUT", BuildPut("AER-1"), HttpStatusCode.Conflict, "\"AER-1 moved\"");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Forge.Reads.Count);
        var line = Assert.Single(rig.H.Say.Complained);
        Assert.StartsWith("hatch: AER-1 - the board would not take the build on its branch - ", line);
    }

    // ---- A review row's build ----
    //
    // No Poll runs in any of these, so each is a row read while every runner is in a session.

    /// <summary>An ordinary review row - no merges-column work - whose pull request head the board holds.</summary>
    private static ReviewCheckDto InReview(
        string key = "AER-1", string? head = null, IReadOnlyList<BuildCheckDto>? builds = null) =>
        MergeRow(key, "aer-1-thing", PrUrl, kind: null, builds: builds) with { PullRequestHeadSha = head ?? Tip };

    [Fact]
    public async Task A_review_row_has_its_build_on_the_pull_request_head_read_and_written_by_a_tick()
    {
        using var rig = Taking(new Rig().Board(InReview()));

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip}"], rig.H.Forge.Reads);
        var put = Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1"))).Read<BuildCheckRequest>();
        Assert.Equal(
            (rig.Runtime.Checkouts.Single().Remote, "aer-1-thing", Tip, BuildVerdicts.Passed, rig.Runtime.RunnerName),
            (put.Remote, put.Branch, put.Sha, put.Verdict, put.Runner));
    }

    [Fact]
    public async Task A_review_row_reads_the_head_the_board_holds_and_not_the_stale_clean_checks_sha()
    {
        using var rig = Taking(new Rig().Board(InReview(head: Tip2)));

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip2}"], rig.H.Forge.Reads);
        Assert.Equal(Tip2, Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1"))).Read<BuildCheckRequest>().Sha);
    }

    [Fact]
    public async Task A_review_row_whose_pull_request_reads_closed_is_not_read()
    {
        using var rig = Taking(new Rig().Board(InReview(head: Tip2)));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null, HeadSha: Tip2);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
        Assert.Empty(rig.H.Wire.To("PUT", BuildPut("AER-1")));
    }

    [Fact]
    public async Task A_closed_pull_requests_frozen_head_leaves_one_build_check_through_restarts()
    {
        using var rig = Taking(new Rig().Board(InReview(head: Tip2)));
        rig.H.Forge.PullRequestAnswer = new(PullRequestStates.Closed, null, HeadSha: Tip2);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: ("aer-1-thing", Tip));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();

        async Task PassAsync()
        {
            await new Poll().RunAsync(rig.Runtime, Interval, default);
            await using var train = new MergeTrain();
            await train.TickAsync(rig.Runtime, default);
            rig.Later();
        }

        await PassAsync();
        var put = Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1"))).Read<BuildCheckRequest>();
        Assert.Equal(Tip, put.Sha);

        var held = InReview(head: Tip2, builds: [Fixtures.Build(BuildVerdicts.Passed, MergeCanonical, Tip)]);
        rig.H.Wire.Replace("GET", Review, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { held }, Fixtures.Json));
        await PassAsync();
        await PassAsync();

        Assert.Single(rig.H.Wire.To("PUT", BuildPut("AER-1")));
        Assert.Equal([$"{rig.H.Root} {Tip}"], rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_review_row_of_a_project_this_runner_does_not_drive_is_not_read()
    {
        using var rig = Taking(new Rig().Board(InReview()));
        rig.H.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
        Assert.Empty(rig.H.Wire.To("PUT", BuildPut("AER-1")));
    }

    [Fact]
    public async Task A_pending_review_row_is_asked_again_only_once_the_interval_has_passed()
    {
        using var rig = Taking(new Rig().Board(InReview()), verdict: BuildVerdicts.Pending);

        await rig.RunAsync();
        await rig.Later(5).RunAsync();
        await rig.Later(5).RunAsync();

        Assert.Single(rig.H.Forge.Reads);

        await rig.Later(Interval).RunAsync();

        Assert.Equal(2, rig.H.Forge.Reads.Count);
    }

    [Fact]
    public async Task A_review_row_whose_head_moved_is_read_at_once()
    {
        using var rig = Taking(new Rig().Board(InReview()), verdict: BuildVerdicts.Pending);

        await rig.RunAsync();
        rig.H.Wire.Replace(
            "GET", Review, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { InReview(head: Tip2) }, Fixtures.Json));
        await rig.Later(5).RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip}", $"{rig.H.Root} {Tip2}"], rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_review_row_whose_read_failed_waits_the_interval_too()
    {
        using var rig = new Rig().Board(InReview());
        rig.H.Forge.Answer = new(null, "gh is not installed");

        await rig.RunAsync();
        await rig.Later(5).RunAsync();

        Assert.Single(rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_review_row_the_board_already_holds_a_concluded_build_for_is_not_read()
    {
        var stored = Fixtures.Build(BuildVerdicts.Passed, MergeCanonical, Tip);
        using var rig = Taking(new Rig().Board(InReview(builds: [stored])));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
        Assert.Empty(rig.H.Wire.To("PUT", BuildPut("AER-1")));
    }

    [Fact]
    public async Task A_review_row_with_a_stored_build_about_another_sha_is_read()
    {
        var stored = Fixtures.Build(BuildVerdicts.Passed, MergeCanonical, Moved);
        using var rig = Taking(new Rig().Board(InReview(builds: [stored])));

        await rig.RunAsync();

        Assert.Equal([$"{rig.H.Root} {Tip}"], rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_review_row_with_no_pull_request_head_on_the_board_is_not_read()
    {
        using var rig = Taking(new Rig().Board(InReview() with { PullRequestHeadSha = null }));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
    }

    [Fact]
    public async Task A_trunk_landing_row_is_not_read()
    {
        var landing = InReview() with { LandingWork = new LandingWorkDto(WorkKinds.Land, "its build passes") };
        using var rig = Taking(new Rig().Board(landing));

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.Reads);
    }

    // ---- The clock: Start and DisposeAsync ----

    [Fact]
    public async Task Start_ticks_on_its_own_interval_until_disposed()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));

        var train = MergeTrain.Start(rig.Runtime, Harness.Beat, TimeSpan.FromSeconds(Interval));
        await StepUntilAsync(rig, () => rig.H.Forge.PullRequestReads.Count >= 2, "the clock to tick at least twice");

        await train.DisposeAsync();
        var countAtDispose = rig.H.Forge.PullRequestReads.Count;
        await Task.Delay(Harness.Beat * 6);

        Assert.Equal(countAtDispose, rig.H.Forge.PullRequestReads.Count);
    }

    [Fact]
    public async Task A_bare_constructor_stays_inert_until_Start_is_called()
    {
        using var rig = new Rig().Board(Fixtures.Review("AER-1", pullRequestUrl: PrUrl));

        await Task.Delay(Harness.Beat * 6);

        Assert.Empty(rig.H.Forge.PullRequestReads);
    }

    // ---- A restart the board tells of ----

    private const string Heard = "/api/trains/AER/restart/heard";

    private static Rig RefusingRig(params ReviewCheckDto[] rows)
    {
        var rig = new Rig().Board(rows);
        rig.H.Workspace.HeadsFor[rig.H.Root] = Heads(branches: [("aer-1-thing", Tip), ("lab-1-thing", Tip2)]);
        rig.H.Forge.PullRequestFor[PrUrl] = new(PullRequestStates.Open, null, HeadSha: Tip);
        rig.H.Forge.PullRequestFor[PrUrl2] = new(PullRequestStates.Open, null, HeadSha: Tip2);
        rig.H.Forge.MergeAnswer = new(false, "a required review is still outstanding");
        rig.H.Wire.Json("POST", Comments("AER-1"), Fixtures.Comment());
        rig.H.Wire.Json("POST", Comments("LAB-1"), Fixtures.Comment());
        rig.H.Wire.Reply("POST", Heard, HttpStatusCode.NoContent);
        return rig;
    }

    private static ReviewCheckDto LabRow() => MergeRow("LAB-1", "lab-1-thing", PrUrl2, judgedSha: Tip2, projectKey: "LAB");

    [Fact]
    public async Task A_restart_of_one_project_makes_its_refusal_comment_again_and_leaves_another_projects_alone()
    {
        using var rig = RefusingRig(MergeRow("AER-1", "aer-1-thing", PrUrl), LabRow());

        await rig.RunAsync();
        await rig.Later().RunAsync();
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Single(rig.H.Wire.To("POST", Comments("LAB-1")));

        rig.H.Runtime.Readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Comments("AER-1")).Count);
        Assert.Single(rig.H.Wire.To("POST", Comments("LAB-1")));
    }

    [Fact]
    public async Task A_heard_restart_is_told_to_the_board_once_and_said_in_one_line()
    {
        using var rig = RefusingRig(MergeRow("AER-1", "aer-1-thing", PrUrl));
        var readout = rig.H.Runtime.Readout;

        readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.RunAsync();

        Assert.Equal(1, Assert.Single(rig.H.Wire.To("POST", Heard)).Read<TrainRestartHeardRequest>().Sequence);
        var line = Assert.Single(rig.H.Say.Said, l => l.Contains("restarted the train", StringComparison.Ordinal));
        Assert.Contains("AER", line, StringComparison.Ordinal);

        readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.Later().RunAsync();
        Assert.Single(rig.H.Wire.To("POST", Heard));

        readout.Hear([new TrainRestartToldDto("AER", 2)]);
        await rig.Later().RunAsync();
        Assert.Equal(2, rig.H.Wire.To("POST", Heard).Count);
        Assert.Equal(2, rig.H.Wire.To("POST", Heard)[1].Read<TrainRestartHeardRequest>().Sequence);
    }

    [Fact]
    public async Task A_heard_call_the_board_refuses_leaves_the_restart_unconfirmed_so_it_is_forgotten_and_told_again()
    {
        using var rig = RefusingRig(MergeRow("AER-1", "aer-1-thing", PrUrl));
        rig.H.Wire.Replace("POST", Heard, HttpStatusCode.InternalServerError, "");
        var readout = rig.H.Runtime.Readout;

        await rig.RunAsync();
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));

        readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.Later().RunAsync();
        Assert.Equal(2, rig.H.Wire.To("POST", Comments("AER-1")).Count);

        readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Wire.To("POST", Heard).Count);
        Assert.Equal(3, rig.H.Wire.To("POST", Comments("AER-1")).Count);
    }

    [Fact]
    public async Task Hearing_nothing_forgets_nothing()
    {
        using var rig = RefusingRig(MergeRow("AER-1", "aer-1-thing", PrUrl));
        await rig.RunAsync();

        rig.H.Runtime.Readout.Hear(null);
        rig.H.Runtime.Readout.Hear([]);
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Heard));
    }
}
