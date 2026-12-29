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

    // ---- A pull request closed unmerged ----

    /// <summary>A closed pull request as the forge keeps it: the head it closed at and the files it had then.</summary>
    private static PullRequestAnswer ClosedUnmerged() =>
        new(PullRequestStates.Closed, null, HeadSha: Moved, HeadBranch: Branch, IsCrossRepository: false, ChangedFiles: 3);

    /// <summary>A row whose pull request is closed and whose branch the board holds as adding nothing.</summary>
    private static ReviewCheckDto ClosedRow(
        string? kind = null, string stored = MergeVerdicts.None, bool? declared = false) =>
        EmptyRow(kind: kind, stored: stored) with { NoCodeDeclared = declared, PullRequestHeadSha = Moved };

    private static Rig ClosedRig(ReviewCheckDto row)
    {
        var rig = EmptyRig(row);
        rig.H.Forge.PullRequestAnswer = ClosedUnmerged();
        rig.H.Wire.Json("POST", Closed(row.Key), Fixtures.Issue(row.Key));
        return rig;
    }

    private static List<string> TicketComments(Rig rig) =>
        rig.H.Wire.To("POST", Comments("AER-1")).Select(c => c.Read<CommentCreateRequest>().Body).ToList();

    [Theory]
    [InlineData(null)]
    [InlineData(WorkKinds.Merge)]
    public async Task A_closed_pull_request_on_a_branch_that_adds_nothing_is_declared_and_said_on_the_ticket(string? kind)
    {
        using var rig = ClosedRig(ClosedRow(kind));

        await rig.RunAsync();
        await rig.Later().RunAsync();

        var request = Assert.Single(rig.H.Wire.To("POST", Emptied("AER-1"))).Read<PullRequestEmptiedRequest>();
        Assert.Equal((PrUrl, Tip, true), (request.Url, request.HeadSha, request.Closed));
        Assert.Empty(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Contains(
            "Its pull request was closed without merging and its branch adds nothing to main, so this ticket is finished with no code. The branch is kept.",
            TicketComments(rig));
        Assert.Single(TicketComments(rig), c => c.Contains("finished with no code", StringComparison.Ordinal));
        Assert.Contains("hatch: AER-1 pull request was closed unmerged and its branch adds nothing - finished with no code", rig.H.Say.Said);

        // A merge-column row is still reported closed, as before.
        Assert.Equal(kind is null, rig.H.Wire.To("POST", Closed("AER-1")).Count == 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task A_closed_pull_request_already_declared_or_on_a_board_that_does_not_say_is_left(bool? declared)
    {
        using var rig = ClosedRig(ClosedRow(declared: declared));

        await rig.RunAsync();

        AssertLeftAlone(rig);
        Assert.Empty(TicketComments(rig));
    }

    [Fact]
    public async Task A_closed_pull_request_on_a_clean_check_is_left_without_a_fetch()
    {
        using var rig = ClosedRig(ClosedRow(stored: MergeVerdicts.Clean));

        await rig.RunAsync();

        AssertLeftAlone(rig);
        Assert.DoesNotContain(rig.H.Workspace.Calls, c => c.StartsWith("fetch ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_closed_pull_request_whose_branch_git_says_holds_work_is_left()
    {
        using var rig = ClosedRig(ClosedRow());
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Clean();

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_closed_pull_request_with_work_in_a_second_checkout_is_left()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", matchedRemote: "https://example.test/two.git");
        const string Url = "https://example.test/one/pull/1";
        var row = Fixtures.Review(
            "AER-1", [one, two], [ClosedRow().MergeChecks[0] with { Canonical = "example.test/one" }], [], Url) with { NoCodeDeclared = false };
        using var rig = ClosedRig(row);
        rig.H.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Nothing();
        rig.H.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Clean();

        var runtime = rig.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        await rig.Train.TickAsync(runtime, default);

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_closed_pull_request_reopened_by_the_second_read_is_left()
    {
        using var rig = ClosedRig(ClosedRow());
        rig.H.Forge.PullRequestReading = (_, _, call) => call == 1 ? ClosedUnmerged() : Empty();

        await rig.RunAsync();

        AssertLeftAlone(rig);
        Assert.Equal(2, rig.H.Forge.PullRequestReads.Count);
    }

    [Fact]
    public async Task A_closed_pull_request_of_a_project_this_runner_does_not_drive_is_left()
    {
        using var rig = ClosedRig(ClosedRow());
        rig.H.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        AssertLeftAlone(rig);
    }

    [Fact]
    public async Task A_closed_pull_requests_ticket_the_board_will_not_finish_gets_no_comment()
    {
        using var rig = ClosedRig(ClosedRow());
        rig.H.Wire.Replace("POST", Emptied("AER-1"), HttpStatusCode.Conflict, "\"AER-1 is human work\"");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(TicketComments(rig));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_new_train_over_a_declared_closed_row_writes_no_comment()
    {
        using var rig = ClosedRig(ClosedRow(declared: true));

        await new MergeTrain().TickAsync(rig.Runtime, default);

        AssertLeftAlone(rig);
        Assert.Empty(TicketComments(rig));
    }

    // ---- A finished ticket's empty pull request ----

    private const string FinishedRoute = "/api/work/finished-pull-requests";

    private static FinishedPullRequestDto Finished(string key = "AER-1", string url = PrUrl) =>
        new(key, key[..key.IndexOf('-')], [Fixtures.Repository("https://example.test/repo.git", Fixtures.MergeCanonical)], url, Branch);

    /// <summary>A board whose review column is empty and whose done column holds <paramref name="rows"/>, each with an empty pull request in the forge's list.</summary>
    private static Rig FinishedRig(params FinishedPullRequestDto[] rows)
    {
        var rig = new Rig().Board();
        rig.H.Wire.Replace("GET", FinishedRoute, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(rows, Fixtures.Json));
        rig.H.Runtime.Readout.SetDrives(rows.Select(r => r.ProjectKey).Distinct().ToList());
        rig.H.Forge.PullRequestAnswer = Empty();
        rig.H.Forge.PullRequestList = new(rows.ToDictionary(r => r.PullRequestUrl, _ => Empty()), null);
        foreach (var row in rows)
        {
            rig.H.Workspace.Verdicts[(rig.H.Root, row.Key)] = Nothing();
            rig.H.Wire.Json("POST", Closed(row.Key), Fixtures.Issue(row.Key) with { StatusId = 4 });
            rig.H.Wire.Json("POST", Comments(row.Key), Fixtures.Comment());
        }

        return rig;
    }

    private static void AssertFinishedLeftAlone(Rig rig, string key = "AER-1")
    {
        Assert.Empty(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Empty(rig.H.Wire.To("POST", Closed(key)));
        Assert.Empty(rig.H.Wire.To("POST", Comments(key)));
    }

    [Fact]
    public async Task A_finished_tickets_empty_pull_request_is_closed_commented_and_marked_closed()
    {
        using var rig = FinishedRig(Finished());

        await rig.RunAsync();

        Assert.Equal([(rig.H.Root, PrUrl)], rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.MergeCalls);

        var onPullRequest = Assert.Single(rig.H.Forge.Comments);
        Assert.Contains("/issues/AER-1)", onPullRequest.Body, StringComparison.Ordinal);
        Assert.Contains("its ticket is finished, so it is closed with nothing merged", onPullRequest.Body, StringComparison.Ordinal);
        Assert.Contains("The branch is kept.", onPullRequest.Body, StringComparison.Ordinal);

        Assert.Equal(PrUrl, Assert.Single(rig.H.Wire.To("POST", Closed("AER-1"))).Read<PullRequestClosedRequest>().Url);
        var onTicket = Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body;
        Assert.Contains("closed it and kept its branch", onTicket, StringComparison.Ordinal);

        // It finishes nothing and writes no check: the ticket is already done.
        Assert.Empty(rig.H.Wire.To("POST", Emptied("AER-1")));
        Assert.Empty(rig.H.Wire.To("PUT", Put("AER-1")));
        Assert.Empty(rig.H.Wire.To("POST", Merged("AER-1")));
        Assert.Contains($"check {rig.H.Root} AER-1 {Branch}", rig.H.Workspace.Calls);
    }

    [Fact]
    public async Task A_finished_ticket_whose_pull_request_the_list_does_not_hold_costs_no_forge_read()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer>(), null);

        await rig.RunAsync();
        await rig.Later().RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Empty(rig.H.Workspace.Calls.Where(c => c.StartsWith("fetch ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_finished_tickets_pull_request_whose_list_cannot_be_read_is_left_and_said_once()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.PullRequestList = new(null, "gh is not installed");

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Empty(rig.H.Forge.PullRequestReads);
        Assert.Single(rig.H.Say.Complained, l => l.Contains("gh is not installed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task A_finished_tickets_pull_request_with_files_or_with_no_count_read_is_left(int? files)
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [PrUrl] = Empty() with { ChangedFiles = files } }, null);

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Empty(rig.H.Forge.PullRequestReads);
    }

    [Fact]
    public async Task A_finished_tickets_fork_is_left()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [PrUrl] = Empty() with { IsCrossRepository = true } }, null);

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
    }

    [Fact]
    public async Task A_finished_tickets_head_that_moves_before_the_second_read_is_left()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.PullRequestReading = (_, _, _) => Empty(Moved);

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Single(rig.H.Forge.PullRequestReads);
    }

    [Theory]
    [InlineData(MergeVerdicts.Clean)]
    [InlineData(MergeVerdicts.None)]
    public async Task A_finished_tickets_branch_that_holds_work_in_git_is_left(string kind)
    {
        using var rig = FinishedRig(Finished());
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = kind == MergeVerdicts.None ? Nothing(sha: Moved) : Clean();

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
    }

    [Fact]
    public async Task A_finished_ticket_with_work_in_a_second_checkout_is_left()
    {
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", matchedRemote: "https://example.test/two.git");
        const string Url = "https://example.test/one/pull/1";
        using var rig = FinishedRig(Finished(url: Url) with { Repositories = [one, two] });
        rig.H.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Nothing();
        rig.H.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Clean();

        var runtime = rig.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };
        await rig.Train.TickAsync(runtime, default);

        AssertFinishedLeftAlone(rig);
    }

    [Fact]
    public async Task A_runner_that_does_not_drive_the_project_leaves_a_finished_tickets_pull_request()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Runtime.Readout.SetDrives(["OTHER"]);

        await rig.RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Empty(rig.H.Forge.PullRequestListReads);
    }

    [Fact]
    public async Task A_runner_that_drives_nothing_does_not_even_ask_the_board()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Runtime.Readout.SetDrives([]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("GET", FinishedRoute));
        AssertFinishedLeftAlone(rig);
    }

    [Fact]
    public async Task A_close_the_forge_refuses_on_a_finished_ticket_is_said_once_and_not_tried_again_at_that_head()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Forge.CloseAnswer = new(false, "not allowed");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.CloseCalls);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Empty(rig.H.Wire.To("POST", Closed("AER-1")));
        Assert.Contains(
            "The forge would not close it - not allowed.",
            Assert.Single(rig.H.Wire.To("POST", Comments("AER-1"))).Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        // A new head is a new try.
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [PrUrl] = Empty(Moved) }, null);
        rig.H.Forge.PullRequestAnswer = Empty(Moved);
        rig.H.Workspace.Verdicts[(rig.H.Root, "AER-1")] = Nothing(sha: Moved);
        await rig.Later().RunAsync();
        Assert.Equal(2, rig.H.Forge.CloseCalls.Count);
    }

    [Fact]
    public async Task A_board_without_the_finished_route_is_said_once()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Wire.Replace("GET", FinishedRoute, HttpStatusCode.NotFound);

        await rig.RunAsync();
        await rig.Later().RunAsync();

        AssertFinishedLeftAlone(rig);
        Assert.Single(rig.H.Say.Complained, l => l.Contains("cannot list finished tickets' open pull requests", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_finished_ticket_the_board_would_not_mark_closed_still_has_its_ticket_told()
    {
        using var rig = FinishedRig(Finished());
        rig.H.Wire.Replace("POST", Closed("AER-1"), HttpStatusCode.InternalServerError, "no");

        await rig.RunAsync();

        Assert.Single(rig.H.Forge.CloseCalls);
        Assert.Single(rig.H.Wire.To("POST", Comments("AER-1")));
        Assert.Contains(rig.H.Say.Complained, l => l.Contains("would not take the closed pull request", StringComparison.Ordinal));
    }
}
