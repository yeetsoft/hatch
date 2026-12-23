using System.Net;
using Hatch.Cli;

namespace Hatch.Cli.Tests;

/// <summary>The merge train's half for a pull request that changes no files: declared, closed, never merged.</summary>
public sealed partial class MergeTrainTests
{
    private const string Branch = "aer-1-thing";

    private static string Emptied(string key) => $"/api/work/{key}/emptied";

    /// <summary>git's word that the branch adds nothing to the trunk.</summary>
    private static Verdict Nothing(string? branch = Branch, string? sha = null) =>
        new(MergeVerdicts.None, "main", Trunk, branch, branch is null ? null : sha ?? Tip, []);

    private static PullRequestAnswer Empty(string? head = null) =>
        new(PullRequestStates.Open, null, HeadSha: head ?? Tip, HeadBranch: Branch, IsCrossRepository: false, ChangedFiles: 0);

    /// <summary>A driven row in the merges column, or the review column, whose stored check reads <paramref name="stored"/>.</summary>
    private static ReviewCheckDto EmptyRow(
        string key = "AER-1", string url = PrUrl, string? kind = WorkKinds.Merge, string stored = MergeVerdicts.Clean)
    {
        var row = MergeRow(key, Branch, url, kind);
        return row with { MergeChecks = [row.MergeChecks[0] with { Verdict = stored }] };
    }

    private static Rig EmptyRig(params ReviewCheckDto[] rows)
    {
        var rig = new Rig().Board(rows);
        rig.H.Forge.PullRequestAnswer = Empty();
        rig.H.Forge.MergeAnswer = new(true, null);
        foreach (var row in rows)
        {
            rig.H.Workspace.Verdicts[(rig.H.Root, row.Key)] = Nothing();
            rig.H.Wire.Json("POST", Emptied(row.Key), Fixtures.Issue(row.Key));
            rig.H.Wire.Json("POST", Comments(row.Key), Fixtures.Comment());
            rig.H.Wire.Reply("PUT", StatePath(row.Key), HttpStatusCode.NoContent);
        }

        return rig;
    }

    private static void AssertLeftAlone(Rig rig)
    {
        Assert.Empty(rig.H.Wire.To("POST", Emptied("AER-1")));
        Assert.Empty(rig.H.Forge.CloseCalls);
    }

    [Theory]
    [InlineData(WorkKinds.Merge, MergeVerdicts.Clean)]
    [InlineData(WorkKinds.Merge, MergeVerdicts.None)]
    [InlineData(null, MergeVerdicts.Clean)]
    [InlineData(null, MergeVerdicts.None)]
    public async Task An_empty_pull_request_is_declared_closed_and_never_merged(string? kind, string stored)
    {
        using var rig = EmptyRig(EmptyRow(kind: kind, stored: stored));

        await rig.RunAsync();

        var request = Assert.Single(rig.H.Wire.To("POST", Emptied("AER-1"))).Read<PullRequestEmptiedRequest>();
        Assert.Equal((PrUrl, Tip), (request.Url, request.HeadSha));
        Assert.Equal([(rig.H.Root, PrUrl)], rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);

        var onPullRequest = Assert.Single(rig.H.Forge.Comments);
        Assert.Contains("/issues/AER-1)", onPullRequest.Body, StringComparison.Ordinal);
        Assert.Contains("this pull request changes no files, so there is nothing to merge", onPullRequest.Body, StringComparison.Ordinal);
        Assert.Contains("The branch is kept.", onPullRequest.Body, StringComparison.Ordinal);

        var onTicket = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Contains("closed the pull request", onTicket, StringComparison.Ordinal);
        Assert.Contains("hatch: AER-1 pull request changes no files - finished with no code, and closed", rig.H.Say.Said);

        // A stored none that already says this is not written again; a clean one is corrected first.
        Assert.Equal(stored == MergeVerdicts.None ? 0 : 1, rig.H.Wire.To("PUT", Put("AER-1")).Count);
        Assert.Contains($"check {rig.H.Root} AER-1 {Branch}", rig.H.Workspace.Calls);
    }

    [Fact]
    public async Task An_empty_pull_request_the_board_will_not_finish_is_still_not_merged()
    {
        using var rig = EmptyRig(EmptyRow());
        rig.H.Wire.Replace("POST", Emptied("AER-1"), HttpStatusCode.Conflict, "\"AER-1 is human work\"");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Say.Complained);
        Assert.Equal(
            "Its pull request changes no files, so no runner merges it.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body);
    }

    [Fact]
    public async Task A_runner_that_does_not_drive_the_project_leaves_an_empty_pull_request()
    {
        using var rig = EmptyRig(EmptyRow());
        rig.H.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        AssertLeftAlone(rig);
        Assert.Empty(rig.H.Forge.MergeCalls);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task A_pull_request_with_files_or_with_no_count_read_is_not_empty(int? files)
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Forge.PullRequestAnswer = Empty() with { ChangedFiles = files };

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_forks_empty_pull_request_is_left()
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Forge.PullRequestAnswer = Empty() with { IsCrossRepository = true };

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_head_that_moves_before_the_second_read_is_left()
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Forge.PullRequestReading = (_, _, call) => call == 1 ? Empty() : Empty(Moved);

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_fetch_that_fails_closes_nothing_and_is_tried_again_only_an_interval_later()
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Workspace.FetchAnswer = false;
        int Fetches() => rig.H.Workspace.Calls.Count(c => c.StartsWith("fetch ", StringComparison.Ordinal));

        await rig.RunAsync();
        await rig.Later(5).RunAsync();

        AssertLeftAlone(rig);
        Assert.Equal(1, Fetches());

        await rig.Later().RunAsync();
        Assert.Equal(2, Fetches());
    }

    [Theory]
    [InlineData(MergeVerdicts.Clean)]
    [InlineData(MergeVerdicts.None)]
    public async Task A_branch_that_moved_or_gained_work_by_the_fetch_is_left(string kind)
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] =
            kind == MergeVerdicts.None ? Nothing(sha: Moved) : Clean();

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Theory]
    [InlineData(MergeVerdicts.Clean, 0)]
    [InlineData(MergeVerdicts.None, 1)]
    public async Task A_second_repository_must_hold_no_work_before_it_is_declared(string second, int closes)
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", matchedRemote: "https://example.test/two.git");
        const string Url = "https://example.test/one/pull/1";
        var row = Fixtures.Review(
            "AER-1", [one, two], [EmptyRow().MergeChecks[0] with { Canonical = "example.test/one" }], [], Url);
        using var rig = EmptyRig(row);
        rig.H.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Nothing();
        rig.H.Workspace.Verdicts[("/checkouts/two", "AER-1")] = second == MergeVerdicts.None ? Nothing(null) : Clean();

        var runtime = rig.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        await rig.Train.TickAsync(runtime, default);

        Assert.Equal(closes, rig.H.Forge.CloseCalls.Count);
        Assert.Equal(closes, rig.H.Wire.To("POST", Emptied("AER-1")).Count);
        // The second repository had no stored check, so it is written along with the first.
        Assert.Equal(closes * 2, rig.H.Wire.To("PUT", Put("AER-1")).Count);
    }

    [Fact]
    public async Task A_board_without_the_route_is_said_once_and_nothing_is_closed_or_merged()
    {
        using var rig = EmptyRig(EmptyRow(), EmptyRow("AER-2", PrUrl2, kind: null));
        foreach (var key in new[] { "AER-1", "AER-2" })
            rig.H.Wire.Replace("POST", Emptied(key), HttpStatusCode.NotFound);

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Single(rig.H.Say.Complained, l => l.Contains("cannot finish an empty pull request", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_close_the_forge_refuses_is_said_and_not_tried_again()
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Forge.CloseAnswer = new(false, "not allowed");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Contains(
            "The forge would not close the pull request - not allowed.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
        Assert.Contains("hatch: AER-1 pull request changes no files - finished with no code, but the forge would not close it - not allowed", rig.H.Say.Said);
    }

    [Fact]
    public async Task Two_ticks_close_once_and_a_restart_forgets_that_it_did()
    {
        using var rig = EmptyRig(EmptyRow(kind: null));
        rig.H.Wire.Reply("POST", Heard, HttpStatusCode.NoContent);

        await rig.RunAsync();
        await rig.Later().RunAsync();
        Assert.Single(rig.H.Forge.CloseCalls);

        rig.H.Runtime.Readout.Hear([new TrainRestartToldDto("AER", 1)]);
        await rig.RunAsync();
        Assert.Equal(2, rig.H.Forge.CloseCalls.Count);
    }

    [Fact]
    public async Task A_merged_pull_request_on_a_none_check_is_reported_merged_and_not_emptied()
    {
        using var rig = EmptyRig(EmptyRow(stored: MergeVerdicts.None));
        rig.H.Forge.PullRequestAnswer = Empty() with { State = PullRequestStates.Merged };
        rig.H.Wire.Json("POST", Merged("AER-1"), Fixtures.Issue("AER-1") with { StatusId = 4 });
        rig.H.Wire.Json("GET", Statuses, new[] { Fixtures.Status(4, "Done") });

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Merged("AER-1")));
        AssertLeftAlone(rig);
    }
}
