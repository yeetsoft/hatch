using System.Net;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// The outside pull request half of the merge train: an open pull request no issue records is filed in
/// review by the project's driver, once, or passed over with a reason.
/// </summary>
public sealed partial class MergeTrainTests
{
    private const string OutsideUrl = "https://example.test/repo/pull/50";
    private const string Issues = "/api/issues";
    private const string TrunkBuilds = "/api/trunk-builds";
    private const string Projects = "/api/projects";
    private const string Contribution = "/api/issues/AER-50/contribution";
    private const string Move = "/api/issues/AER-50/move";
    private const string FiledComments = "/api/issues/AER-50/comments";

    private static ProjectDto AProject(int id, string key, params string[] canonicals) =>
        AProject(id, key, true, canonicals);

    private static ProjectDto AProject(int id, string key, bool filesContributions, params string[] canonicals) =>
        new(id, key, key, 0, DateTimeOffset.UnixEpoch, null, null,
            [.. canonicals.Select(c => new ProjectRepositoryDto($"https://{c}.git", c, null))],
            null, [], false, false, FilesContributions: filesContributions);

    /// <summary>A pull request the forge lists, opened an hour and a half before the rig's clock by default.</summary>
    private static PullRequestAnswer Outsider(
        long number = 50, string head = "feature/x", string login = "octocat", bool isFork = false,
        string merge = MergeStates.Clean, string baseBranch = "main", int minutesOld = 90, string? title = "Fix the thing",
        string? body = "What it does.\n\nWhy it does it.") =>
        new(PullRequestStates.Open, null, new string('b', 40), number, merge, ReviewDecisions.None, baseBranch, null,
            head, login, isFork, title, body, new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero).AddMinutes(-minutesOld));

    private static string AsJson(object body) => JsonSerializer.Serialize(body, Fixtures.Json);

    /// <summary>
    /// A board that binds the checkout's repository to <c>AER</c> and holds nothing in review, with this runner
    /// driving <c>AER</c>, a forge that lists <paramref name="pr"/>, and a board that takes every write. The
    /// issue is not findable by its pull request until it has been created.
    /// </summary>
    private static Rig Outside(PullRequestAnswer pr, bool drives = true, string[]? projectKeys = null)
    {
        var rig = new Rig().Board();
        var wire = rig.H.Wire;
        var created = false;

        wire.Replace("GET", TrunkBuilds, HttpStatusCode.OK, AsJson(new[] { Fixtures.TrunkBuild() }));
        wire.Replace("GET", Projects, HttpStatusCode.OK, AsJson(new[] { AProject(1, "AER", Fixtures.MergeCanonical) }));
        wire.Replace("GET", Statuses, HttpStatusCode.OK, AsJson(new[]
        {
            Fixtures.Status(1, "Backlog"), Fixtures.Status(3, "In Progress"), Fixtures.Status(4, "In Review"),
            Fixtures.Status(5, "Done", terminal: true),
        }));
        wire.Serve("GET", Issues, _ => AsJson(created ? new[] { Fixtures.Card("AER-50") } : []));
        wire.Serve("POST", Issues, _ =>
        {
            created = true;
            return AsJson(Fixtures.Issue("AER-50", statusId: 1));
        });
        wire.Json("PUT", Contribution, Fixtures.Issue("AER-50", statusId: 1));
        wire.Json("POST", Move, Fixtures.Issue("AER-50", statusId: 4));
        wire.Json("POST", FiledComments, new CommentDto(1, "me", "x", "comment", null, null, DateTimeOffset.UnixEpoch));

        rig.H.Runtime.Readout.SetDrives(drives ? [.. projectKeys ?? ["AER"]] : []);
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [OutsideUrl] = pr }, null);
        return rig;
    }

    private static IssueCreateRequest Filed(Rig rig) =>
        Assert.Single(rig.H.Wire.To("POST", Issues)).Read<IssueCreateRequest>();

    // ---- The mirrored chain a Hatch-made pull request's envelope carries ----

    private const string Instance = "https://hatch.example.test";

    private static PullRequestEnvelopeIssue Chained(
        string key, string title, string? type = null, string? description = null, bool truncated = false) =>
        new(key, title, type, description, null, null, null, truncated);

    /// <summary>An outside pull request whose body carries an envelope - <paramref name="chainOwnFirst"/> is the pull request's own ticket first, root last, as the wire format is.</summary>
    private static PullRequestAnswer Enveloped(
        IReadOnlyList<PullRequestEnvelopeIssue> chainOwnFirst, int version = PullRequestEnvelope.CurrentVersion,
        string? instance = Instance, PullRequestAnswer? basis = null)
    {
        var pr = basis ?? Outsider();
        var envelope = new PullRequestEnvelope(version, instance, null, chainOwnFirst);
        return pr with { Body = PullRequestEnvelopeWriter.Replace(pr.Body ?? "", envelope) };
    }

    /// <summary>
    /// A board like <see cref="Outside"/>'s, but one where every <c>POST</c> to <see cref="Issues"/> mints the
    /// next number and wires up that issue's own contribution, move and comments route - since mirroring a
    /// chain creates more than one issue for a single pull request. <paramref name="foundByOrigin"/> answers
    /// the find-by-origin read for the origin keys it names, as if an earlier pull request had already
    /// mirrored them; every other origin key is not found.
    /// </summary>
    private static Rig Mirror(
        PullRequestAnswer pr, int firstNumber = 50, IReadOnlyDictionary<string, IssueCardDto>? foundByOrigin = null)
    {
        var rig = new Rig().Board();
        var wire = rig.H.Wire;
        var next = firstNumber;
        var found = foundByOrigin ?? new Dictionary<string, IssueCardDto>();

        wire.Replace("GET", TrunkBuilds, HttpStatusCode.OK, AsJson(new[] { Fixtures.TrunkBuild() }));
        wire.Replace("GET", Projects, HttpStatusCode.OK, AsJson(new[] { AProject(1, "AER", Fixtures.MergeCanonical) }));
        wire.Replace("GET", Statuses, HttpStatusCode.OK, AsJson(new[]
        {
            Fixtures.Status(1, "Backlog"), Fixtures.Status(3, "In Progress"), Fixtures.Status(4, "In Review"),
            Fixtures.Status(5, "Done", terminal: true),
        }));

        wire.Serve("GET", Issues, call =>
        {
            if (call.Query.Contains("pullRequestUrl=", StringComparison.Ordinal)) return "[]";

            foreach (var (originKey, card) in found)
            {
                if (call.Query.Contains($"originKey={Uri.EscapeDataString(originKey)}", StringComparison.Ordinal))
                    return AsJson(new[] { card });
            }

            return "[]";
        });

        wire.Serve("POST", Issues, call =>
        {
            var request = call.Read<IssueCreateRequest>();
            var key = $"AER-{next++}";
            var issue = Fixtures.Issue(key, type: request.Type, title: request.Title, parentKey: request.ParentKey, statusId: 1);

            wire.Json("PUT", $"/api/issues/{key}/contribution", issue);
            wire.Json("POST", $"/api/issues/{key}/move", issue with { StatusId = 4 });
            wire.Json("POST", $"/api/issues/{key}/comments", new CommentDto(1, "me", "x", "comment", null, null, DateTimeOffset.UnixEpoch));

            return AsJson(issue);
        });

        rig.H.Runtime.Readout.SetDrives(["AER"]);
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [OutsideUrl] = pr }, null);
        return rig;
    }

    private static ContributionRequest Recorded(Rig rig) =>
        Assert.Single(rig.H.Wire.To("PUT", Contribution)).Read<ContributionRequest>();

    [Fact]
    public async Task An_outside_pull_request_is_filed_as_a_task_in_review_with_its_record_in_that_order()
    {
        using var rig = Outside(Outsider());

        await rig.RunAsync();

        var order = rig.H.Wire.Calls.Where(c => c.Method != "GET").Select(c => c.Route).ToList();
        Assert.Equal([$"POST {Issues}", $"PUT {Contribution}", $"POST {FiledComments}", $"POST {Move}"], order);

        var issue = Filed(rig);
        Assert.Equal(1, issue.ProjectId);
        Assert.Equal("task", issue.Type);
        Assert.Equal("Fix the thing", issue.Title);
        Assert.Equal(new ContributionRequest(OutsideUrl, "feature/x", "octocat", "MEMBER"), Recorded(rig));
        Assert.Equal(4, Assert.Single(rig.H.Wire.To("POST", Move)).Read<IssueMoveRequest>().StatusId);
        Assert.Contains($"hatch: AER-50 filed from pull request #50 ({OutsideUrl}) -> In Review", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_pull_request_the_board_pre_approved_for_a_member_says_so_in_its_line()
    {
        using var rig = Outside(Outsider());
        var approved = Fixtures.Issue("AER-50", statusId: 1) with
        {
            PreApproval = PreApprovalLevels.PreApprovedName,
            PreApprovalOwn = PreApprovalLevels.PreApprovedName,
            Contribution = new ContributionDto(OutsideUrl, "feature/x", "octocat", "MEMBER", DateTimeOffset.UnixEpoch, "me", PreApprovedFor: "Octavia"),
        };
        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.OK, AsJson(approved));

        await rig.RunAsync();

        Assert.Contains(
            $"hatch: AER-50 filed from pull request #50 ({OutsideUrl}) -> In Review, pre-approved for Octavia", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_record_that_names_nobody_is_not_said_to_be_pre_approved_even_where_the_issue_reads_so()
    {
        using var rig = Outside(Outsider());
        var inherited = Fixtures.Issue("AER-50", statusId: 1) with
        {
            PreApproval = PreApprovalLevels.PreApprovedName,
            Contribution = new ContributionDto(OutsideUrl, "feature/x", "octocat", "MEMBER", DateTimeOffset.UnixEpoch, "me"),
        };
        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.OK, AsJson(inherited));

        await rig.RunAsync();

        Assert.Contains($"hatch: AER-50 filed from pull request #50 ({OutsideUrl}) -> In Review", rig.H.Say.Said);
        Assert.DoesNotContain(rig.H.Say.Said, line => line.Contains("pre-approved", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_description_is_a_header_and_then_the_body_exactly_as_written()
    {
        var body = "# Heading\n\n  indented\r\n- list\n\n```\ncode\n```\n";
        using var rig = Outside(Outsider(body: body));

        await rig.RunAsync();

        Assert.Equal(
            $"Filed from pull request #50 ({OutsideUrl}) by @octocat (MEMBER), head branch `feature/x`, opened 2026-09-27 00:30 UTC.\n\n"
            + "Project: AER, because it is the primary repository of AER.\n\n" + body,
            Filed(rig).Description);
    }

    [Fact]
    public async Task A_version_zero_title_and_first_line_record_where_the_pull_request_came_from()
    {
        using var rig = Outside(Outsider(title: "HA-12 Something", body: "[HA-12](https://other.example/apps/hatch/issues/HA-12)\n\nrest"));

        await rig.RunAsync();

        var record = Recorded(rig);
        Assert.Equal("HA-12", record.OriginKey);
        Assert.Equal("HA", record.OriginProjectKey);
        Assert.NotNull(record.OriginInstance);
        Assert.Equal(0, record.EnvelopeVersion);
    }

    [Fact]
    public async Task The_association_the_forge_gave_is_recorded_as_it_gave_it()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.AssociationFor[50] = new AssociationAnswer("COLLABORATOR", null);

        await rig.RunAsync();

        Assert.Equal("COLLABORATOR", Recorded(rig).AuthorAssociation);
    }

    [Fact]
    public async Task Two_ticks_and_two_runners_file_a_pull_request_once()
    {
        using var rig = Outside(Outsider());
        var second = new MergeTrain();

        await rig.RunAsync();
        await rig.Later().RunAsync();
        await second.TickAsync(rig.Runtime, default);

        Assert.Single(rig.H.Wire.To("POST", Issues));
        Assert.Single(rig.H.Wire.To("PUT", Contribution));
        Assert.Single(rig.H.Wire.To("POST", Move));
        Assert.Empty(rig.H.Say.Complained);
    }

    [Fact]
    public async Task A_pull_request_a_review_row_already_records_is_not_looked_up_or_read_about()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("GET", Review, HttpStatusCode.OK, AsJson(new[] { Fixtures.Review("AER-7", pullRequestUrl: OutsideUrl + "/") }));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Wire.To("GET", Issues));
        Assert.Empty(rig.H.Forge.AssociationReads);
    }

    [Fact]
    public async Task A_pull_request_some_issue_records_is_passed_over_without_a_word_even_when_it_looks_like_a_draft()
    {
        using var rig = Outside(Outsider(merge: MergeStates.Draft));
        rig.H.Wire.Replace("GET", Issues, HttpStatusCode.OK, AsJson(new[] { Fixtures.Card("AER-9") }));

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Say.Said);
        Assert.Single(rig.H.Wire.To("GET", Issues));
    }

    [Fact]
    public async Task A_pull_request_younger_than_ten_minutes_is_passed_over_once_and_filed_once_it_is_older()
    {
        using var rig = Outside(Outsider(minutesOld: 5));

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Forge.AssociationReads);
        Assert.Equal(
            [$"hatch: pull request #50 ({OutsideUrl}) is not filed - it was opened less than 10 minutes ago"],
            rig.H.Say.Said);

        await rig.Later(600).RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Issues));
    }

    [Theory]
    [InlineData("branch", "its branch aer-12-thing is named for an issue on the board")]
    [InlineData("draft", "it is a draft")]
    [InlineData("fork", "it comes from a fork")]
    [InlineData("base", "it merges into release, not main")]
    [InlineData("stranger", "its author is none, not a member, owner or collaborator")]
    [InlineData("unread", "could not read who its author is - HTTP 403")]
    public async Task A_pull_request_that_is_not_to_be_filed_is_passed_over_once_with_its_reason(string kind, string reason)
    {
        var pr = kind switch
        {
            "branch" => Outsider(head: "aer-12-thing"),
            "draft" => Outsider(merge: MergeStates.Draft),
            "fork" => Outsider(isFork: true),
            "base" => Outsider(baseBranch: "release"),
            _ => Outsider(),
        };
        using var rig = Outside(pr);
        if (kind == "stranger") rig.H.Forge.AssociationAnswer = new AssociationAnswer("NONE", null);
        if (kind == "unread") rig.H.Forge.AssociationAnswer = new AssociationAnswer(null, "HTTP 403");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Equal([$"hatch: pull request #50 ({OutsideUrl}) is not filed - {reason}"], rig.H.Say.Said);
    }

    [Fact]
    public async Task A_pull_request_the_forge_did_not_say_was_a_fork_about_is_passed_over_as_one()
    {
        using var rig = Outside(Outsider() with { IsCrossRepository = null });

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.EndsWith("it comes from a fork", Assert.Single(rig.H.Say.Said), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_branch_named_for_the_key_of_any_project_on_the_board_is_passed_over()
    {
        using var rig = Outside(Outsider(head: "bee-3-other"));
        rig.H.Wire.Replace("GET", Projects, HttpStatusCode.OK, AsJson(new[]
        {
            AProject(1, "AER", Fixtures.MergeCanonical), AProject(2, "BEE", "other.example/repo"),
        }));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Contains("bee-3-other is named for an issue", Assert.Single(rig.H.Say.Said), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stranger_is_asked_about_once_and_not_every_tick()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.AssociationAnswer = new AssociationAnswer("NONE", null);

        await rig.RunAsync();
        await rig.Later().RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.AssociationReads);
    }

    [Fact]
    public async Task A_reason_that_changes_is_said_again()
    {
        using var rig = Outside(Outsider(merge: MergeStates.Draft));

        await rig.RunAsync();
        rig.H.Forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [OutsideUrl] = Outsider(isFork: true) }, null);
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Say.Said.Count);
        Assert.EndsWith("it is a draft", rig.H.Say.Said[0], StringComparison.Ordinal);
        Assert.EndsWith("it comes from a fork", rig.H.Say.Said[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_runner_that_does_not_drive_the_project_files_nothing_and_reads_no_association()
    {
        using var rig = Outside(Outsider(), drives: false);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Forge.AssociationReads);
        Assert.Empty(rig.H.Say.Said);
    }

    [Fact]
    public async Task A_runner_that_drives_another_project_files_nothing_and_reads_no_association()
    {
        using var rig = Outside(Outsider(), projectKeys: ["BEE"]);

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Forge.AssociationReads);
        Assert.Empty(rig.H.Forge.PullRequestListReads);
    }

    [Fact]
    public async Task A_project_with_files_contributions_off_files_nothing_and_reads_no_pull_request()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("GET", Projects, HttpStatusCode.OK, AsJson(new[]
        {
            AProject(1, "AER", false, Fixtures.MergeCanonical),
        }));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Forge.PullRequestListReads);
        Assert.Empty(rig.H.Say.Said);
    }

    [Fact]
    public async Task A_repository_no_project_binds_and_one_the_board_has_not_reported_file_nothing_and_say_nothing()
    {
        using var unbound = Outside(Outsider());
        unbound.H.Wire.Replace("GET", Projects, HttpStatusCode.OK, "[]");
        using var unreported = Outside(Outsider());
        unreported.H.Wire.Replace("GET", TrunkBuilds, HttpStatusCode.OK, "[]");

        await unbound.RunAsync();
        await unreported.RunAsync();

        Assert.Empty(unbound.H.Wire.To("POST", Issues));
        Assert.Empty(unreported.H.Wire.To("POST", Issues));
        Assert.Empty(unbound.H.Say.Said);
        Assert.Empty(unreported.H.Say.Complained);
    }

    [Fact]
    public async Task Where_two_projects_bind_a_repository_the_one_it_is_primary_for_files_it_and_the_description_says_why()
    {
        using var rig = Outside(Outsider(), projectKeys: ["BEE"]);
        rig.H.Wire.Replace("GET", Projects, HttpStatusCode.OK, AsJson(new[]
        {
            AProject(1, "AER", "other.example/repo", Fixtures.MergeCanonical), AProject(2, "BEE", Fixtures.MergeCanonical),
        }));

        await rig.RunAsync();

        var issue = Filed(rig);
        Assert.Equal(2, issue.ProjectId);
        Assert.Contains("Project: BEE, because it is the primary repository of BEE, of the 2 projects that bind it.", issue.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_no_project_has_it_as_primary_the_lowest_id_wins_and_the_base_is_the_bindings_own()
    {
        var trunks = new[] { Fixtures.TrunkBuild() };
        var second = AProject(7, "SEC", "other.example/repo", Fixtures.MergeCanonical);
        var first = AProject(3, "FST", "other.example/repo", Fixtures.MergeCanonical.ToUpperInvariant());
        first = first with
        {
            Repositories = [first.Repositories[0], first.Repositories[1] with { BaseBranch = "develop" }],
        };

        var home = OutsidePullRequests.Resolve("https://example.test/repo.git", trunks, [second, first])!;

        Assert.Equal("FST", home.Project.Key);
        Assert.Equal("develop", home.BaseBranch);
        Assert.Equal("2 projects bind it, none as its primary repository, and FST has the lowest id", home.Why);
    }

    [Fact]
    public void The_base_is_the_trunk_the_board_reads_where_the_binding_names_none()
    {
        var home = OutsidePullRequests.Resolve(
            "https://example.test/repo.git", [Fixtures.TrunkBuild(trunk: "trunk")], [AProject(1, "AER", Fixtures.MergeCanonical)])!;

        Assert.Equal("trunk", home.BaseBranch);
    }

    [Fact]
    public async Task A_409_from_the_record_route_is_passed_over_with_its_reason_and_the_orphan_is_commented_on()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.Conflict, $"{OutsideUrl} is already the contribution of AER-3");

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Move));
        Assert.Contains(
            $"hatch: pull request #50 ({OutsideUrl}) is not filed - the board already holds it - {OutsideUrl} is already the contribution of AER-3",
            rig.H.Say.Said);
        var comment = Assert.Single(rig.H.Wire.To("POST", FiledComments)).Read<CommentCreateRequest>().Body;
        Assert.Contains("Filed in error", comment, StringComparison.Ordinal);
        Assert.Contains("AER-3", comment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_record_that_fails_is_resumed_on_the_next_tick_on_the_same_issue_and_never_filed_twice()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.InternalServerError, "boom");

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Wire.To("POST", Move));
        Assert.Single(rig.H.Say.Complained);

        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.OK, AsJson(Fixtures.Issue("AER-50", statusId: 1)));
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Issues));
        Assert.Equal(2, rig.H.Wire.To("PUT", Contribution).Count);
        Assert.Single(rig.H.Wire.To("POST", Move));
        Assert.Contains($"hatch: AER-50 filed from pull request #50 ({OutsideUrl}) -> In Review", rig.H.Say.Said);
    }

    [Fact]
    public async Task A_move_that_fails_is_resumed_at_the_move_even_though_the_issue_now_records_the_pull_request()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("POST", Move, HttpStatusCode.Conflict, "the WIP limit is reached");

        await rig.RunAsync();
        rig.H.Wire.Replace("POST", Move, HttpStatusCode.OK, AsJson(Fixtures.Issue("AER-50", statusId: 4)));
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Issues));
        Assert.Single(rig.H.Wire.To("PUT", Contribution));
        Assert.Equal(2, rig.H.Wire.To("POST", Move).Count);
        Assert.Contains($"hatch: AER-50 filed from pull request #50 ({OutsideUrl}) -> In Review", rig.H.Say.Said);
    }

    // ---- The link back to the ticket ----

    private static string LinkLine(Rig rig) => $"[AER-50]({rig.H.Runtime.QuietBoard.Client.Origin}/issues/AER-50)";

    private static string TicketComment(Rig rig, int index = 0) =>
        rig.H.Wire.To("POST", FiledComments)[index].Read<CommentCreateRequest>().Body;

    [Fact]
    public async Task The_description_gets_the_ticket_link_on_its_first_line_and_the_ticket_says_so()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.Bodies[OutsideUrl] = "What it does.\n\nWhy.";

        await rig.RunAsync();

        var edit = Assert.Single(rig.H.Forge.BodyEdits);
        Assert.Equal(OutsideUrl, edit.Url);
        Assert.Equal(LinkLine(rig) + "\n\nWhat it does.\n\nWhy.", edit.Body);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Equal("Linked from the first line of the pull request's description.", TicketComment(rig));
        Assert.Single(rig.H.Wire.To("POST", Move));
    }

    [Fact]
    public async Task An_empty_description_becomes_the_link_alone()
    {
        using var rig = Outside(Outsider());

        await rig.RunAsync();

        Assert.Equal(LinkLine(rig), Assert.Single(rig.H.Forge.BodyEdits).Body);
    }

    [Fact]
    public async Task A_description_that_already_opens_with_the_link_is_left_alone_and_the_ticket_says_so_once()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.Bodies[OutsideUrl] = LinkLine(rig) + "\r\n\nrest";

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Empty(rig.H.Forge.BodyEdits);
        Assert.Empty(rig.H.Forge.Comments);
        Assert.Empty(rig.H.Wire.To("POST", FiledComments));
        Assert.Single(rig.H.Wire.To("POST", Move));
    }

    [Fact]
    public async Task A_description_that_cannot_be_edited_is_linked_by_a_pull_request_comment_with_the_reason()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.EditAnswer = new BodyEditAnswer(false, "must have admin rights");

        await rig.RunAsync();

        var comment = Assert.Single(rig.H.Forge.Comments);
        Assert.Equal((OutsideUrl, LinkLine(rig)), (comment.Url, comment.Body));
        var said = TicketComment(rig);
        Assert.StartsWith("The description could not be edited (must have admin rights), so the link is in a comment", said);
        Assert.Single(rig.H.Wire.To("POST", Move));
    }

    [Fact]
    public async Task A_description_that_cannot_be_read_is_linked_by_a_pull_request_comment_with_the_reason()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.BodyAnswer = new PullRequestBodyAnswer(null, "gh is not signed in");

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.BodyEdits);
        Assert.Single(rig.H.Forge.Comments);
        Assert.StartsWith("The description could not be read (gh is not signed in), so the link is in a comment", TicketComment(rig));
    }

    [Fact]
    public async Task A_description_the_link_would_push_past_the_limit_is_left_and_the_link_is_commented()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.Bodies[OutsideUrl] = new string('x', PullRequestEnvelopeWriter.GitHubBodyLimit);

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.BodyEdits);
        Assert.Equal(LinkLine(rig), Assert.Single(rig.H.Forge.Comments).Body);
        Assert.Contains("too long", TicketComment(rig), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_description_that_fits_exactly_is_edited()
    {
        using var rig = Outside(Outsider());
        var line = LinkLine(rig);
        rig.H.Forge.Bodies[OutsideUrl] = new string('x', PullRequestEnvelopeWriter.GitHubBodyLimit - line.Length - 2);

        await rig.RunAsync();

        Assert.Equal(PullRequestEnvelopeWriter.GitHubBodyLimit, Assert.Single(rig.H.Forge.BodyEdits).Body.Length);
        Assert.Empty(rig.H.Forge.Comments);
    }

    [Fact]
    public async Task A_link_the_forge_refuses_both_ways_is_tried_on_three_ticks_and_then_said_not_linked_once()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.EditAnswer = new BodyEditAnswer(false, "no edit");
        rig.H.Forge.CommentAnswer = new CommentAnswer(false, "no comment");

        await rig.RunAsync();
        Assert.Empty(rig.H.Wire.To("POST", FiledComments));
        await rig.Later().RunAsync();
        Assert.Empty(rig.H.Wire.To("POST", FiledComments));
        await rig.Later().RunAsync();
        await rig.Later().RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(3, rig.H.Forge.BodyEdits.Count);
        Assert.Equal(3, rig.H.Forge.Comments.Count);
        var said = TicketComment(rig);
        Assert.StartsWith("Not linked:", said);
        Assert.Contains("no edit", said, StringComparison.Ordinal);
        Assert.Contains("no comment", said, StringComparison.Ordinal);
        Assert.Single(rig.H.Wire.To("POST", FiledComments));
        Assert.Single(rig.H.Wire.To("POST", Move));
    }

    [Fact]
    public async Task A_ticket_comment_that_fails_is_retried_without_commenting_on_the_pull_request_twice()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.EditAnswer = new BodyEditAnswer(false, "no edit");
        rig.H.Wire.Replace("POST", FiledComments, HttpStatusCode.InternalServerError, "boom");

        await rig.RunAsync();
        rig.H.Wire.Replace("POST", FiledComments, HttpStatusCode.OK,
            AsJson(new CommentDto(1, "me", "x", "comment", null, null, DateTimeOffset.UnixEpoch)));
        await rig.Later().RunAsync();
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.Comments);
        Assert.Equal(2, rig.H.Wire.To("POST", FiledComments).Count);
        Assert.NotEmpty(rig.H.Say.Complained);
        Assert.Single(rig.H.Wire.To("POST", Move));
    }

    [Fact]
    public async Task A_move_that_fails_still_links_and_the_link_is_not_made_twice()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("POST", Move, HttpStatusCode.Conflict, "the WIP limit is reached");

        await rig.RunAsync();
        Assert.Single(rig.H.Forge.BodyEdits);

        rig.H.Wire.Replace("POST", Move, HttpStatusCode.OK, AsJson(Fixtures.Issue("AER-50", statusId: 4)));
        await rig.Later().RunAsync();

        Assert.Single(rig.H.Forge.BodyEdits);
        Assert.Single(rig.H.Wire.To("POST", FiledComments));
        Assert.Equal(2, rig.H.Wire.To("POST", Move).Count);
    }

    [Fact]
    public async Task A_link_that_failed_is_retried_after_the_move_and_the_move_is_not_made_again()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.EditAnswer = new BodyEditAnswer(false, "no edit");
        rig.H.Forge.CommentAnswer = new CommentAnswer(false, "no comment");

        await rig.RunAsync();
        Assert.Single(rig.H.Wire.To("POST", Move));
        Assert.Single(rig.H.Say.Said, l => l.Contains("-> In Review", StringComparison.Ordinal));

        rig.H.Forge.CommentAnswer = null;
        await rig.Later().RunAsync();

        Assert.Equal(2, rig.H.Forge.Comments.Count); // the one refused, and the one that took
        Assert.Single(rig.H.Wire.To("POST", Move));
        Assert.Single(rig.H.Wire.To("POST", FiledComments));
        Assert.Single(rig.H.Say.Said, l => l.Contains("-> In Review", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pull_request_the_board_already_holds_is_never_linked()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("PUT", Contribution, HttpStatusCode.Conflict, $"{OutsideUrl} is already the contribution of AER-3");

        await rig.RunAsync();

        Assert.Empty(rig.H.Forge.BodyReads);
        Assert.Empty(rig.H.Forge.BodyEdits);
        Assert.Empty(rig.H.Forge.Comments);
    }

    [Fact]
    public async Task Only_the_pull_requests_own_issue_is_linked_and_never_a_mirrored_ancestor()
    {
        var chain = new[] { Chained("HA-3", "The task", "task"), Chained("HA-2", "The story", "story") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var edit = Assert.Single(rig.H.Forge.BodyEdits);
        Assert.Equal($"[AER-51]({rig.H.Runtime.QuietBoard.Client.Origin}/issues/AER-51)", edit.Body);
        Assert.Empty(rig.H.Wire.To("POST", "/api/issues/AER-50/comments"));
    }

    [Fact]
    public async Task The_title_is_never_touched()
    {
        using var rig = Outside(Outsider());

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("PATCH", "/api/issues/AER-50"));
        Assert.Empty(rig.H.Forge.Opened);
    }

    [Fact]
    public async Task A_board_with_no_review_column_leaves_the_issue_where_it_was_filed_and_says_so()
    {
        using var rig = Outside(Outsider());
        rig.H.Wire.Replace("GET", Statuses, HttpStatusCode.OK, AsJson(new[] { Fixtures.Status(5, "Done", terminal: true) }));

        await rig.RunAsync();

        Assert.Empty(rig.H.Wire.To("POST", Move));
        Assert.Contains("no review column", Assert.Single(rig.H.Say.Complained), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forge_that_cannot_list_complains_once_and_files_nothing()
    {
        using var rig = Outside(Outsider());
        rig.H.Forge.PullRequestList = new(null, "gh is not installed");

        await rig.RunAsync();
        await rig.Later().RunAsync();

        Assert.Equal(["hatch: could not read pull requests in checkout - gh is not installed"], rig.H.Say.Complained);
        Assert.Empty(rig.H.Wire.To("POST", Issues));
    }

    // ---- The mirrored chain: an envelope hangs the pull request's issue under copies of its ancestors ----

    [Fact]
    public async Task A_chain_of_an_epic_a_story_and_a_task_mirrors_as_three_issues_in_review()
    {
        var chain = new[]
        {
            Chained("HA-3", "The task", "task"),
            Chained("HA-2", "The story", "story"),
            Chained("HA-1", "The epic", "epic"),
        };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var order = rig.H.Wire.Calls.Where(c => c.Method != "GET").Select(c => c.Route).ToList();
        Assert.Equal(
            [
                "POST /api/issues", "PUT /api/issues/AER-50/contribution", "POST /api/issues/AER-50/move",
                "POST /api/issues", "PUT /api/issues/AER-51/contribution", "POST /api/issues/AER-51/move",
                "POST /api/issues", "PUT /api/issues/AER-52/contribution", "POST /api/issues/AER-52/comments", "POST /api/issues/AER-52/move",
            ],
            order);

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("epic", created[0].Type);
        Assert.Equal("The epic", created[0].Title);
        Assert.Null(created[0].ParentKey);
        Assert.Equal("story", created[1].Type);
        Assert.Equal("The story", created[1].Title);
        Assert.Equal("AER-50", created[1].ParentKey);
        Assert.Equal("task", created[2].Type);
        Assert.Equal("The task", created[2].Title);
        Assert.Equal("AER-51", created[2].ParentKey);

        var epicRecord = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution")).Read<ContributionRequest>();
        Assert.Null(epicRecord.PullRequestUrl);
        Assert.Equal(Instance, epicRecord.OriginInstance);
        Assert.Equal("HA", epicRecord.OriginProjectKey);
        Assert.Equal("HA-1", epicRecord.OriginKey);

        var storyRecord = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-51/contribution")).Read<ContributionRequest>();
        Assert.Null(storyRecord.PullRequestUrl);
        Assert.Equal("HA-2", storyRecord.OriginKey);

        var taskRecord = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-52/contribution")).Read<ContributionRequest>();
        Assert.Equal(OutsideUrl, taskRecord.PullRequestUrl);
        Assert.Equal("HA-3", taskRecord.OriginKey);
        Assert.Equal(1, taskRecord.EnvelopeVersion);
    }

    [Fact]
    public async Task A_second_pull_request_under_the_same_story_joins_it_and_creates_nothing_for_the_ancestors()
    {
        var found = new Dictionary<string, IssueCardDto>
        {
            ["HA-1"] = Fixtures.Card("AER-10", type: "epic"),
            ["HA-2"] = Fixtures.Card("AER-11", type: "story"),
        };
        var chain = new[]
        {
            Chained("HA-4", "Second task", "task"),
            Chained("HA-2", "The story", "story"),
            Chained("HA-1", "The epic", "epic"),
        };
        using var rig = Mirror(Enveloped(chain), foundByOrigin: found);

        await rig.RunAsync();

        var created = Assert.Single(rig.H.Wire.To("POST", Issues)).Read<IssueCreateRequest>();
        Assert.Equal("task", created.Type);
        Assert.Equal("AER-11", created.ParentKey);
        Assert.Empty(rig.H.Wire.To("PUT", "/api/issues/AER-10/contribution"));
        Assert.Empty(rig.H.Wire.To("POST", "/api/issues/AER-10/move"));
        Assert.Empty(rig.H.Wire.To("PUT", "/api/issues/AER-11/contribution"));
        Assert.Empty(rig.H.Wire.To("POST", "/api/issues/AER-11/move"));
    }

    [Fact]
    public async Task An_illegal_pairing_folds_to_the_nearest_legal_ancestor_and_the_description_says_so()
    {
        var chain = new[]
        {
            Chained("HA-4", "Own", "task"),
            Chained("HA-3", "The bug", "bug"),
            Chained("HA-2", "The task", "task"),
            Chained("HA-1", "The epic", "epic"),
        };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("epic", created[0].Type);
        Assert.Equal("task", created[1].Type);
        Assert.Equal("AER-50", created[1].ParentKey);
        Assert.Equal("bug", created[2].Type);
        Assert.Equal("AER-50", created[2].ParentKey);
        Assert.Contains("Hangs under AER-50 rather than AER-51", created[2].Description, StringComparison.Ordinal);
        Assert.Contains("a bug does not hang under a task here", created[2].Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_malformed_envelope_files_plain_with_the_note()
    {
        var pr = Outsider(body: $"{PullRequestEnvelopeMarkers.Start}\nnot json\n{PullRequestEnvelopeMarkers.End}");
        using var rig = Mirror(pr);

        await rig.RunAsync();

        var created = Assert.Single(rig.H.Wire.To("POST", Issues)).Read<IssueCreateRequest>();
        Assert.Equal("task", created.Type);
        Assert.Null(created.ParentKey);

        var record = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution")).Read<ContributionRequest>();
        Assert.Null(record.OriginInstance);
        Assert.Null(record.OriginKey);
        Assert.NotNull(record.EnvelopeNote);
    }

    [Fact]
    public async Task Version_zero_records_the_origin_and_parents_nothing()
    {
        using var rig = Mirror(Outsider(
            title: "HA-12 Something", body: "[HA-12](https://other.example/apps/hatch/issues/HA-12)\n\nrest"));

        await rig.RunAsync();

        var created = Assert.Single(rig.H.Wire.To("POST", Issues)).Read<IssueCreateRequest>();
        Assert.Equal("task", created.Type);
        Assert.Null(created.ParentKey);

        var record = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution")).Read<ContributionRequest>();
        Assert.Equal("HA-12", record.OriginKey);
        Assert.Equal("HA", record.OriginProjectKey);
        Assert.Equal(0, record.EnvelopeVersion);
        Assert.Null(record.EnvelopeNote);
    }

    [Fact]
    public async Task An_envelope_with_no_instance_is_unreadable_and_files_plain_with_a_note()
    {
        var envelope = new PullRequestEnvelope(1, null, null, [Chained("HA-1", "Own")]);
        var pr = Outsider() with { Body = PullRequestEnvelopeWriter.Replace("", envelope) };
        using var rig = Mirror(pr);

        await rig.RunAsync();

        var created = Assert.Single(rig.H.Wire.To("POST", Issues)).Read<IssueCreateRequest>();
        Assert.Equal("task", created.Type);

        var record = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution")).Read<ContributionRequest>();
        Assert.Null(record.OriginInstance);
        Assert.NotNull(record.EnvelopeNote);
    }

    [Fact]
    public async Task A_key_longer_than_the_board_can_record_is_unreadable_and_files_plain_with_a_note()
    {
        var longKey = "HA-" + new string('1', 40);
        var envelope = new PullRequestEnvelope(1, Instance, null, [Chained(longKey, "Own")]);
        var pr = Outsider() with { Body = PullRequestEnvelopeWriter.Replace("", envelope) };
        using var rig = Mirror(pr);

        await rig.RunAsync();

        var record = Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution")).Read<ContributionRequest>();
        Assert.Null(record.OriginKey);
        Assert.NotNull(record.EnvelopeNote);
    }

    [Fact]
    public async Task A_reflection_root_mirrors_as_an_epic()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "The cadence", "reflection") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("epic", created[0].Type);
    }

    [Fact]
    public async Task An_ambition_root_mirrors_as_an_epic()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "The long view", "ambition") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("epic", created[0].Type);
    }

    [Fact]
    public async Task A_screening_root_mirrors_as_a_task_and_takes_no_parent_in_the_table()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "Pitches", "screening") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("task", created[0].Type);
        Assert.Empty(OutsidePullRequests.LegalParents["screening"]);
    }

    [Fact]
    public async Task A_shaping_root_mirrors_as_a_task_and_takes_no_parent_in_the_table()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "Levels", "shaping") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("task", created[0].Type);
        Assert.Empty(OutsidePullRequests.LegalParents["shaping"]);
    }

    [Fact]
    public async Task A_work_ticket_mirrors_as_a_work_ticket_and_hangs_under_work_an_epic_or_a_reflection()
    {
        var chain = new[] { Chained("HA-2", "Own", "work"), Chained("HA-1", "Whole", "work") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("work", created[0].Type);
        Assert.Equal(["work", "epic", "reflection"], OutsidePullRequests.LegalParents["work"]);
        Assert.Contains("work", OutsidePullRequests.LegalParents["story"]);
        Assert.Contains("work", OutsidePullRequests.LegalParents["task"]);
        Assert.Contains("work", OutsidePullRequests.LegalParents["bug"]);
        Assert.Equal("work", OutsidePullRequests.FoldType("work"));
    }

    [Fact]
    public void A_refusal_names_a_work_ticket_never_a_work()
    {
        var (parent, note) = OutsidePullRequests.ResolveParent("work", [("HA-1", "task")]);

        Assert.Null(parent);
        Assert.Equal("Hangs under no mirrored ancestor: a work ticket does not hang under a task here.", note);
    }

    [Fact]
    public async Task A_brainstorm_root_mirrors_as_a_task_and_takes_no_parent_in_the_table()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "Ideas", "brainstorm") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("task", created[0].Type);
        Assert.Empty(OutsidePullRequests.LegalParents["brainstorm"]);
    }

    [Fact]
    public async Task A_type_this_board_does_not_know_mirrors_as_a_task()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "Something else") };
        using var rig = Mirror(Enveloped(chain));

        await rig.RunAsync();

        var created = rig.H.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>()).ToList();
        Assert.Equal("task", created[0].Type);
    }

    [Fact]
    public async Task An_ancestor_whose_record_fails_is_resumed_without_a_second_create_for_it()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "The epic", "epic") };
        using var rig = Mirror(Enveloped(chain));
        rig.H.Wire.Replace("PUT", "/api/issues/AER-50/contribution", HttpStatusCode.InternalServerError, "boom");

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", Issues));
        Assert.Empty(rig.H.Wire.To("POST", "/api/issues/AER-50/move"));
        Assert.Single(rig.H.Say.Complained);

        rig.H.Wire.Replace("PUT", "/api/issues/AER-50/contribution", HttpStatusCode.OK, AsJson(Fixtures.Issue("AER-50", statusId: 1)));
        await rig.Later().RunAsync();

        var posts = rig.H.Wire.To("POST", Issues);
        Assert.Equal(2, posts.Count);
        var own = posts[1].Read<IssueCreateRequest>();
        Assert.Equal("AER-50", own.ParentKey);
        Assert.Equal(2, rig.H.Wire.To("PUT", "/api/issues/AER-50/contribution").Count);
        Assert.Single(rig.H.Wire.To("POST", "/api/issues/AER-50/move"));
        Assert.Single(rig.H.Wire.To("PUT", "/api/issues/AER-51/contribution"));
    }

    [Fact]
    public async Task A_409_on_an_ancestors_record_is_walked_on()
    {
        var chain = new[] { Chained("HA-2", "Own", "task"), Chained("HA-1", "The epic", "epic") };
        using var rig = Mirror(Enveloped(chain));
        rig.H.Wire.Replace("PUT", "/api/issues/AER-50/contribution", HttpStatusCode.Conflict, "already recorded");

        await rig.RunAsync();

        Assert.Single(rig.H.Wire.To("POST", "/api/issues/AER-50/move"));
        var posts = rig.H.Wire.To("POST", Issues);
        Assert.Equal(2, posts.Count);
        Assert.Equal("AER-50", posts[1].Read<IssueCreateRequest>().ParentKey);
    }
}
