using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>show</c>, <c>start</c>, <c>move</c>, <c>comment</c> and <c>pr</c> - the
/// five things a working session does to one ticket.
/// </summary>
public sealed class IssueCommandsTests
{
    private static BoardDto ABoard() =>
        new(
            [
                Fixtures.Status(2, "To Do"),
                Fixtures.Status(3, "In Progress") with { IsImplementation = true },
                Fixtures.Status(4, "Done", terminal: true),
                Fixtures.Status(5, "Shelved", deferred: true),
                Fixtures.Status(6, "Approved") with { IsProtected = true },
            ],
            []);

    private static IssueDto AnIssue(
        string key = "AER-12",
        string? parent = null,
        IReadOnlyList<string>? children = null,
        IReadOnlyList<string>? dependsOn = null,
        IReadOnlyList<string>? dependents = null,
        string? readyAt = null,
        string? dueAt = null,
        string? pr = null,
        string? noCode = null,
        IReadOnlyList<LandingDto>? landings = null,
        string? filedFrom = null,
        IReadOnlyList<string>? filed = null,
        ContributionDto? contribution = null,
        IReadOnlyList<TrunkFixDto>? trunkFix = null) =>
        Fixtures.Issue(key) with
        {
            FiledFromKey = filedFrom,
            FiledKeys = filed ?? [],
            ParentKey = parent,
            ChildKeys = children ?? [],
            DependsOnKeys = dependsOn ?? [],
            DependentKeys = dependents ?? [],
            ReadyAt = readyAt,
            DueAt = dueAt,
            PullRequestUrl = pr,
            NoCode = noCode,
            Landings = landings ?? [],
            Contribution = contribution,
            TrunkFix = trunkFix,
        };

    // ---- show ----

    [Fact]
    public async Task Show_says_of_each_message_whether_it_was_read_and_says_nothing_of_a_note()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", new[]
        {
            Fixtures.Comment("a note"),
            Fixtures.Message(2, "not yet"),
            Fixtures.Message(3, "already", deliveredAt: DateTimeOffset.Parse("2026-09-28T03:05:00+00:00"), deliveredTo: "somewhere:/checkouts/one"),
        });

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("Nathan (to the agent, not read yet):", h.Said, StringComparison.Ordinal);
        Assert.Contains("Nathan (to the agent, read 2026-09-28T03:05:00+00:00 by somewhere:/checkouts/one):", h.Said, StringComparison.Ordinal);
        Assert.Contains("] hatch:\n", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_the_header_the_edges_it_has_and_the_brief()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(
            parent: "AER-1", children: ["AER-13"], dependsOn: ["AER-11"], dependents: ["AER-14"],
            readyAt: "2026-10-01", dueAt: "2026-10-08"));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress
            parent:   AER-1
            children: AER-13
            depends:  AER-11
            blocks:   AER-14
            ready:    2026-10-01
            due:      2026-10-08

            The brief.

            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    private static async Task<string> ShownWith(
        string? description, string specification, string? descriptionBy, string? specificationBy, bool brief = false)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with
        {
            Description = description ?? "",
            Specification = specification,
            DescriptionWrittenByKind = descriptionBy,
            SpecificationWrittenByKind = specificationBy,
        });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        string[] args = brief ? ["AER-12", "--brief"] : ["AER-12"];
        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(args, default));
        return h.Said;
    }

    [Fact]
    public async Task Show_prints_a_persons_description_then_the_specification_hatch_wrote()
    {
        var said = await ShownWith("The brief.", "The plan.", "person", "key");

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress

            description (written by a person):
            The brief.

            specification (written by Hatch):
            The plan.

            """.ReplaceLineEndings("\n"),
            said);
    }

    [Fact]
    public async Task Show_names_no_writer_on_a_description_the_read_does_not_attribute()
    {
        var said = await ShownWith("The brief.", "The plan.", null, "key");

        Assert.Contains("\ndescription:\nThe brief.\n", said, StringComparison.Ordinal);
        Assert.DoesNotContain("written by a person", said, StringComparison.Ordinal);
        Assert.Contains("\nspecification (written by Hatch):\n", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_says_a_person_edited_a_specification_a_person_wrote_last()
    {
        var said = await ShownWith("The brief.", "The plan.", "person", "person");

        Assert.Contains("\nspecification (edited by a person):\nThe plan.\n", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_names_no_writer_on_a_specification_the_read_does_not_attribute()
    {
        var said = await ShownWith("The brief.", "The plan.", "person", null);

        Assert.Contains("\nspecification:\nThe plan.\n", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_says_there_is_no_description_on_one_line()
    {
        var said = await ShownWith("", "The plan.", null, "key");

        Assert.Contains("\ndescription: (none)\n\nspecification (written by Hatch):\nThe plan.\n", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_names_no_writer_over_an_empty_description()
    {
        var said = await ShownWith("", "The plan.", "person", "key");

        Assert.Contains("\ndescription: (none)\n\nspecification (written by Hatch):\nThe plan.\n", said, StringComparison.Ordinal);
        Assert.DoesNotContain("written by a person", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_an_issue_with_no_specification_as_it_always_has_whoever_wrote_it()
    {
        var said = await ShownWith("The brief.", "", "person", "key");

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress

            The brief.

            """.ReplaceLineEndings("\n"),
            said);
    }

    [Fact]
    public async Task Show_brief_prints_neither_text_for_an_issue_with_a_specification()
    {
        var said = await ShownWith("The brief.", "The plan.", "person", "key", brief: true);

        Assert.Equal("AER-12  [task]  A ticket\nstatus:   In Progress", said);
    }

    [Fact]
    public async Task Show_prints_what_the_issue_was_filed_from_and_what_was_filed_from_it_where_they_apply()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(filedFrom: "OPS-3", filed: ["AER-20", "OPS-4"]));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("filed from: OPS-3\n", h.Said, StringComparison.Ordinal);
        Assert.Contains("filed:    AER-20, OPS-4\n", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_neither_filed_line_for_an_issue_with_no_such_edges()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.DoesNotContain("filed", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_the_area_and_level_a_climb_filed_the_issue_for()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { ClimbLevel = new IssueClimbLevelDto(3, "Alerts", 2, "Proved") });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("filed for: Alerts, TRL 2 (Proved)\n", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_a_landing_without_a_confirmed_trunk_tip()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(landings: [Fixtures.Landing()]));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("landed:   main at aaaaaaa (example.com/o/r)", h.Said, StringComparison.Ordinal);
        Assert.DoesNotContain(", seen on", h.Said);
    }

    [Fact]
    public async Task Show_prints_a_landing_confirmed_on_the_trunk_tip()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(landings: [Fixtures.Landing(containedBy: new string('b', 40))]));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("landed:   main at aaaaaaa (example.com/o/r), seen on main at bbbbbbb", h.Said, StringComparison.Ordinal);
    }

    /// <summary>An edge an issue does not have is not a line saying it has none.</summary>
    [Fact]
    public async Task Show_leaves_out_every_line_the_issue_has_nothing_for()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        foreach (var absent in new[] { "parent:", "children:", "depends:", "blocks:", "ready:", "due:", "priority:", "pre-approval:", "local model:", "planning pick:", "coding pick:", "title level:", "stand-in:", "left whole:", "runner tags:", "dangerous:", "stories at once:", "runner:" })
            Assert.DoesNotContain(absent, h.Said);
    }

    // ---- show: the runner line ----

    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-22T12:00:00Z");

    private static IssueDto Held(string? chatter) =>
        AnIssue(parent: "AER-1") with
        {
            Claim = new IssueClaimDto("Rall-runner", "Dennis Duffy", Now - TimeSpan.FromMinutes(2), Now - TimeSpan.FromSeconds(10), chatter, null, 90, 600),
        };

    [Fact]
    public async Task Show_prints_a_runner_line_while_a_claim_is_held()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", Held("reading the board"));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("runner:   Rall-runner on Dennis Duffy, since 2m ago, heard 10s ago - reading the board", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_prints_no_runner_line_for_an_unheld_ticket()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("runner:", h.Said);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Show_says_what_a_ticket_marked_to_be_split_is_waiting_on(bool brief)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { SplitWaiting = "waiting to be split at: which half first?" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(brief ? ["AER-12", "--brief"] : ["AER-12"], default));

        Assert.Contains("split:        waiting to be split at: which half first?", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_drops_the_dash_when_the_claim_has_no_chatter()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", Held(null));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("runner:   Rall-runner on Dennis Duffy, since 2m ago, heard 10s ago", h.Said, StringComparison.Ordinal);
        Assert.DoesNotContain(" - ", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_the_runners_state_on_the_runner_line()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        var held = Held("reading the board");
        h.Wire.Json("GET", "/api/issues/AER-12", held with { Claim = held.Claim! with { HeartbeatAt = Now - TimeSpan.FromMinutes(4) } });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("heard 4m ago", h.Said);
        Assert.DoesNotContain("gone", h.Said);
    }

    [Fact]
    public async Task Brief_keeps_the_runner_line()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", Held("reading the board"));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default));

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress
            runner:   Rall-runner on Dennis Duffy, since 2m ago, heard 10s ago - reading the board
            parent:   AER-1
            """.ReplaceLineEndings("\n"),
            h.Said);
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path == "/api/issues/AER-12/comments");
    }

    [Fact]
    public async Task Brief_is_the_start_of_show_for_a_claimed_ticket()
    {
        using var full = new CliHarness(clock: new FrozenClock(Now));
        full.Wire.Json("GET", "/api/issues/AER-12", Held("reading the board"));
        full.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        full.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        using var brief = new CliHarness(clock: new FrozenClock(Now));
        brief.Wire.Json("GET", "/api/issues/AER-12", Held("reading the board"));
        brief.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        Assert.Equal(0, await new IssueCommands(full.Cli).ShowAsync(["AER-12"], default));
        Assert.Equal(0, await new IssueCommands(brief.Cli).ShowAsync(["AER-12", "--brief"], default));

        Assert.Contains("runner:", brief.Said);
        Assert.StartsWith(brief.Said + "\n\n", full.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_makes_no_request_beyond_the_ones_it_always_made()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", Held("reading the board"));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain(h.Wire.Calls, c => c.Path == "/api/runners");
        Assert.Equal(
            new[] { "/api/issues/AER-12", "/api/statuses", "/api/projects", "/api/issues/AER-12/comments" },
            h.Wire.Calls.Select(c => c.Path));
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_expedited()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Expedited = true, Priority = PriorityLevels.ExpeditedName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  expedited - this one goes first", h.Said);
    }

    [Fact]
    public async Task Show_names_the_ancestor_an_inherited_level_came_from()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Expedited = true, Priority = PriorityLevels.ExpeditedName, PriorityFrom = "HA-12" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  expedited - this one goes first (inherited from HA-12)", h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_emergency()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Expedited = true, Priority = PriorityLevels.EmergencyName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  emergency - top of the walk, before anything else", h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_low()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Priority = PriorityLevels.LowName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains(
            "priority:  low - reached after everything normal, and only while the session window is on pace",
            h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_economy()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Priority = PriorityLevels.EconomyName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  economy - worked only with usage that would otherwise go spare", h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_paused()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Priority = PriorityLevels.PausedName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  paused - set aside; the loop leaves it where it stands", h.Said);
    }

    [Theory]
    [InlineData(ProjectPriorities.Expedited, "priority:  project AER expedited - its tickets are taken before other projects'")]
    [InlineData(ProjectPriorities.Low, "priority:  project AER low - its tickets are taken after other projects'")]
    [InlineData(ProjectPriorities.Paused, "priority:  project AER paused - set aside; the loop leaves it where it stands")]
    public async Task Show_says_the_level_of_a_project_off_normal(string level, string line)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Priority = PriorityLevels.ExpeditedName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());
        h.Wire.Json("GET", "/api/projects", new[]
        {
            new ProjectDto(1, "AER", "Aerie", 0, DateTimeOffset.UnixEpoch, null, null, [], null, [], false, false, Priority: level),
        });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        var lines = h.Said.Split('\n').ToList();
        Assert.Equal(lines.FindIndex(l => l.StartsWith("priority:  expedited", StringComparison.Ordinal)) + 1, lines.IndexOf(line));
    }

    [Fact]
    public async Task Show_says_nothing_of_a_normal_project()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());
        h.Wire.Json("GET", "/api/projects", new[]
        {
            new ProjectDto(1, "AER", "Aerie", 0, DateTimeOffset.UnixEpoch, null, null, [], null, [], false, false),
        });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("project AER", h.Said);
    }

    [Fact]
    public async Task Show_names_the_ancestor_a_paused_level_came_from()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { Priority = PriorityLevels.PausedName, PriorityFrom = "HA-12" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("priority:  paused - set aside; the loop leaves it where it stands (inherited from HA-12)", h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_express()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { PreApproval = PreApprovalLevels.ExpressName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("pre-approval:  express - carried past a column marked to skip, with no session", h.Said);
    }

    [Fact]
    public async Task Show_says_when_the_issue_is_preapproved()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { PreApproval = PreApprovalLevels.PreApprovedName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("pre-approval:  preapproved - approved and closed by the loop once green", h.Said);
    }

    [Fact]
    public async Task Show_names_the_ancestor_a_preapproval_level_came_from()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { PreApproval = PreApprovalLevels.PreApprovedName, PreApprovalFrom = "HA-12" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("pre-approval:  preapproved - approved and closed by the loop once green (inherited from HA-12)", h.Said);
    }

    [Fact]
    public async Task Show_says_in_a_sentence_that_the_parent_is_outside_the_scope()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { ParentBeyondScope = true });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("parent:   in a project outside your scope", h.Said);
        Assert.DoesNotContain("children:", h.Said);
    }

    [Fact]
    public async Task Show_says_in_a_sentence_that_some_child_is_outside_the_scope_beside_the_ones_it_can_see()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(children: ["AER-13"]) with { ChildBeyondScope = true });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("children: AER-13", h.Said);
        Assert.Contains("children: some are in a project outside your scope", h.Said);
        Assert.DoesNotContain("parent:", h.Said);
    }

    [Fact]
    public async Task Show_says_in_a_sentence_that_something_it_waits_on_is_outside_the_scope()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { DependsOnKeys = ["AER-13"], DependsOnBeyondScope = true });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("depends:  AER-13", h.Said);
        Assert.Contains("depends:  some are in a project outside your scope", h.Said);
        Assert.DoesNotContain("parent:", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_scope_where_no_link_has_a_hidden_side()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(parent: "AER-1", children: ["AER-13"]));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("outside your scope", h.Said);
    }

    [Theory]
    [InlineData("prefer")]
    [InlineData("require")]
    public async Task Show_says_the_local_model_level_the_issue_holds(string level)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { LocalModel = level });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains($"local model:  {level}", h.Said);
        Assert.DoesNotContain("inherited", h.Said);
    }

    [Fact]
    public async Task Show_names_the_ancestor_a_local_model_level_came_from()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { LocalModel = LocalModelLevels.PreferName, LocalModelFrom = "HA-2405" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("local model:  prefer (inherited from HA-2405)", h.Said);
    }

    [Fact]
    public async Task Show_prints_both_picks_and_who_set_them()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with
        {
            PlanningModel = "opus", PlanningEffort = "high", PlanningPickBy = "Ada",
            CodingModel = "sonnet", CodingPickBy = "Claude",
        });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("planning pick:  opus, high effort (set by Ada)", h.Said);
        Assert.Contains("coding pick:    sonnet (set by Claude)", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_a_local_model_at_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { LocalModel = LocalModelLevels.NoneName });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("local model", h.Said);
    }

    [Theory]
    [InlineData("tidy", "a session may fix its wording, not change what it says")]
    [InlineData("rewrite", "a session may reword it freely")]
    [InlineData("locked", "a session may not change it")]
    public async Task Show_says_the_title_level_on_a_line_of_its_own_with_what_it_allows(string level, string allows)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { TitleLevel = level });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        var line = Assert.Single(h.Said.Split('\n'), l => l.StartsWith("title level:"));
        Assert.Equal($"title level:  {level} - {allows}", line.TrimEnd('\r'));
        Assert.DoesNotContain("inherited", line);
    }

    [Theory]
    [InlineData("feature")]
    [InlineData("bug")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task Show_says_the_category_under_the_title_level_and_nothing_where_the_board_sends_none(string? category)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { TitleLevel = "tidy", Category = category });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        var lines = h.Said.Split((char)10).Select(l => l.TrimEnd((char)13)).ToList();
        var level = lines.FindIndex(l => l.StartsWith("title level:"));
        if (category is null) Assert.DoesNotContain("category:", h.Said);
        else Assert.Equal($"category:     {category}", lines[level + 1]);
    }

    [Fact]
    public async Task Show_says_no_title_level_when_the_board_sends_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { TitleLevel = null });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("title level", h.Said);
    }

    [Fact]
    public async Task Show_says_the_title_is_a_stand_in_beside_the_title_level()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { TitleLevel = "tidy", TitleStandIn = true });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        var lines = h.Said.Split((char)10).Select(l => l.TrimEnd((char)13)).ToList();
        var level = lines.FindIndex(l => l.StartsWith("title level:"));
        Assert.True(level >= 0);
        Assert.Equal("stand-in:     the title is one the board made up - a session may replace it", lines[level + 1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task Show_says_nothing_of_a_stand_in_when_it_is_false_or_the_board_sends_none(bool? mark)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { TitleLevel = "tidy", TitleStandIn = mark });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("stand-in", h.Said);
    }

    [Theory]
    [InlineData("unknown_writer", "ghost", "the name \"ghost\" in its history is no person's and no key's today")]
    [InlineData("unknown_writer", "operator", "part of its history was written under \"operator\", the name Hatch gives a caller it cannot identify")]
    [InlineData("shared_name", "Nathan", "the name \"Nathan\" in its history is both a person's and a key's")]
    [InlineData("person_after_session", null, "a person edited the description after a session rewrote it")]
    [InlineData("broken_history", null, "its history does not join up")]
    [InlineData("a_newer_reason", null, "a_newer_reason")]
    public async Task Show_says_why_an_issue_was_left_whole_under_the_stand_in_line(string reason, string? name, string sentence)
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { TitleLevel = "tidy", TitleStandIn = true, LeftWholeReason = reason, LeftWholeName = name });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        var lines = h.Said.Split((char)10).Select(l => l.TrimEnd((char)13)).ToList();
        var standIn = lines.FindIndex(l => l.StartsWith("stand-in:"));
        Assert.True(standIn >= 0);
        Assert.Equal($"left whole:   {sentence}", lines[standIn + 1]);
    }

    [Fact]
    public async Task Show_says_why_an_issue_was_left_whole_with_no_stand_in()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { TitleLevel = "tidy", LeftWholeReason = "broken_history" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("left whole:   its history does not join up", h.Said);
        Assert.DoesNotContain("stand-in", h.Said);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Show_says_nothing_of_left_whole_when_there_is_no_reason_or_the_board_sends_none(string? reason)
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { TitleLevel = "tidy", LeftWholeReason = reason, LeftWholeName = null });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("left whole", h.Said);
    }

    [Fact]
    public async Task Show_says_a_single_own_runner_tag_with_no_sources()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with { RunnerTags = ["gpu"], RunnerTagsFrom = [] });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("runner tags:  gpu - only a runner advertising it is handed this ticket", h.Said);
        Assert.DoesNotContain("from the project", h.Said);
    }

    [Fact]
    public async Task Show_names_where_each_runner_tag_came_from_in_the_order_the_server_gave()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with
            {
                RunnerTags = ["gpu", "linux", "macos"],
                RunnerTagsFrom =
                [
                    new RunnerTagSourceDto(RunnerTagSourceKinds.Project, "AER", ["linux"]),
                    new RunnerTagSourceDto(RunnerTagSourceKinds.Issue, "HA-12", ["gpu"]),
                ],
            });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("runner tags:  gpu, linux and macos - only a runner advertising all of them is handed this ticket (linux from the project; gpu from HA-12)", h.Said);
    }

    [Fact]
    public async Task Show_says_a_runner_tag_held_only_by_inheritance()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/issues/AER-12",
            AnIssue() with
            {
                RunnerTags = ["gpu"],
                RunnerTagsFrom = [new RunnerTagSourceDto(RunnerTagSourceKinds.Issue, "HA-12", ["gpu"])],
            });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("runner tags:  gpu - only a runner advertising it is handed this ticket (gpu from HA-12)", h.Said);
    }

    [Fact]
    public async Task Show_says_the_reason_an_issue_is_flagged_dangerous()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Dangerous = "load tests the node", DangerousOwn = "load tests the node" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("dangerous:    load tests the node", h.Said);
        Assert.DoesNotContain("(from", h.Said);
    }

    [Fact]
    public async Task Show_names_the_ancestor_a_dangerous_flag_was_inherited_from()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Dangerous = "load tests the node", DangerousFrom = "HA-12" });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("dangerous:    load tests the node (from HA-12)", h.Said);
    }

    private static IssueDto WithOmittedRunners() => AnIssue() with
    {
        OmittedRunners =
        [
            new RunnerOmissionDto("Sisyphus", "too slow", "key-one", Now.AddMinutes(-5), null),
            new RunnerOmissionDto("Atlas", null, "key-two", Now.AddHours(-3), "AER-3"),
        ],
    };

    [Fact]
    public async Task Show_lists_the_omitted_runners_naming_the_ancestor_one_came_from()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", WithOmittedRunners());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("omitted runners:", h.Said);
        Assert.Contains("  Sisyphus - too slow - key-one, 5m ago\n", h.Said);
        Assert.Contains("  Atlas - no reason given - key-two, 3h ago (from AER-3)", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_omitted_runners_when_there_are_none()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("omitted runners", h.Said);
    }

    [Fact]
    public async Task Show_lists_the_todos_tied_to_the_issue_with_how_each_is_linked()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with
        {
            Todos =
            [
                new LinkedTodoDto("LLL-3", "Order the chairs", "open", "LLL", "Hall", ["pulled-in"]),
                new LinkedTodoDto("LLL-4", "Book the van", "done", "LLL", "Hall", ["filed", "waits"]),
            ],
        });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("todos:    LLL-3 (pulled in), LLL-4 (filed, waits)", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_todos_when_there_are_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("todos:", h.Said);
    }

    [Fact]
    public async Task Brief_keeps_the_omitted_runners()
    {
        using var h = new CliHarness(clock: new FrozenClock(Now));
        h.Wire.Json("GET", "/api/issues/AER-12", WithOmittedRunners());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default));

        Assert.Contains("omitted runners:", h.Said);
        Assert.Contains("  Sisyphus - too slow - key-one, 5m ago", h.Said);
        Assert.Contains("  Atlas - no reason given - key-two, 3h ago (from AER-3)", h.Said);
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path == "/api/issues/AER-12/comments");
    }

    [Fact]
    public async Task Show_says_how_many_stories_an_epic_may_run_at_once()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "epic", WipLimit = 3 });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("stories at once: 3", h.Said);
    }

    [Fact]
    public async Task Show_says_how_many_stories_a_reflection_may_run_at_once_the_same_as_an_epic()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "reflection", WipLimit = 3 });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("stories at once: 3", h.Said);
    }

    [Fact]
    public async Task Show_names_an_ambition_and_says_how_many_stories_it_may_run_at_once()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "ambition", WipLimit = 3 });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("[ambition]", h.Said);
        Assert.Contains("stories at once: 3", h.Said);
    }

    [Fact]
    public async Task Show_says_no_limit_on_an_epic_with_no_limit_set()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "epic", WipLimit = null });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("stories at once: no limit", h.Said);
    }

    [Fact]
    public async Task Show_says_how_many_children_a_work_ticket_with_children_may_run_at_once()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "work", WipLimit = 2, ChildKeys = ["AER-13"] });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("children at once: 2", h.Said);
    }

    [Fact]
    public async Task Show_says_no_limit_on_a_work_ticket_whose_only_child_is_out_of_scope()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "work", WipLimit = null, ChildBeyondScope = true });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.Contains("children at once: no limit", h.Said);
    }

    [Fact]
    public async Task Show_prints_no_such_line_for_a_work_ticket_with_no_children_even_holding_a_stranded_value()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "work", WipLimit = 3 });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("at once:", h.Said);
    }

    /// <summary>A value stranded on a retyped issue is not this type's to print.</summary>
    [Fact]
    public async Task Show_prints_no_such_line_for_a_story_even_holding_a_stranded_value()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with { Type = "story", WipLimit = 3 });
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default));

        Assert.DoesNotContain("stories at once:", h.Said);
    }

    /// <summary>
    /// The terminal reads the flag and writes it nowhere: the CLI authenticates
    /// with a key, and this is a person's write (docs/hatch.md, "The one edge
    /// that is deliberately cut"). An omission somebody would otherwise file a
    /// bug about, so it is a test.
    /// </summary>
    [Fact]
    public void There_is_no_expedite_verb()
    {
        Assert.DoesNotContain("expedite", Program.Commands, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Show_prints_the_comments_under_a_count_of_them()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", new[]
        {
            new CommentDto(1, "hatch", "First.", "", null, null, DateTimeOffset.UnixEpoch),
            new CommentDto(2, "somebody", "Second,\nover two lines.", "", null, null, DateTimeOffset.UnixEpoch),
        });

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("--- 2 comment(s) ---", h.Said);
        Assert.Contains("[1970-01-01T00:00:00+00:00] hatch:", h.Said);
        Assert.Contains("Second,\nover two lines.", h.Said);
    }

    /// <summary>
    /// The status name, not the id: a number is a fact about the database and
    /// the column's name is the fact the reader wanted.
    /// </summary>
    [Fact]
    public async Task Show_falls_back_to_the_status_id_when_no_column_matches_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", Array.Empty<StatusDto>());
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);
        Assert.Contains("status:   3", h.Said);
    }

    [Fact]
    public async Task Brief_prints_the_header_alone_with_no_fetch_of_the_comments()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", new[] { Fixtures.Comment("a note") });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default));

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress
            """.ReplaceLineEndings("\n"),
            h.Said);
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path == "/api/issues/AER-12/comments");
    }

    [Fact]
    public async Task Brief_with_no_comments_stubbed_prints_the_same_header_and_stops_there()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default));

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Brief_before_the_key_is_the_same_as_brief_after_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        var before = new CliHarness();
        before.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        before.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default);
        await new IssueCommands(before.Cli).ShowAsync(["--brief", "AER-12"], default);

        Assert.Equal(h.Said, before.Said);
        before.Dispose();
    }

    [Fact]
    public async Task Brief_on_a_ticket_with_nothing_else_prints_exactly_two_lines()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });

        await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--brief"], default);

        Assert.Equal(
            """
            AER-12  [task]  A ticket
            status:   In Progress
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Show_with_an_unknown_flag_is_refused_and_nothing_is_fetched()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "--verbose"], default));

        Assert.Contains("show takes one issue key, and optionally --brief", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Show_with_a_second_key_is_refused_and_nothing_is_fetched()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).ShowAsync(["AER-12", "AER-13"], default));

        Assert.Contains("show takes one issue key, and optionally --brief", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- comments ----

    [Fact]
    public async Task Comments_prints_exactly_the_thread_with_no_fetch_of_the_issue()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12/comments", new[]
        {
            new CommentDto(1, "hatch", "First.", "", null, null, DateTimeOffset.UnixEpoch),
            new CommentDto(2, "somebody", "Second,\nover two lines.", "", null, null, DateTimeOffset.UnixEpoch),
        });

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentsAsync(["AER-12"], default));

        Assert.Equal(
            "--- 2 comment(s) ---\n" +
            "[1970-01-01T00:00:00+00:00] hatch:\n" +
            "First.\n" +
            "\n" +
            "[1970-01-01T00:00:00+00:00] somebody:\n" +
            "Second,\nover two lines.\n",
            h.Said);
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path == "/api/issues/AER-12");
    }

    [Fact]
    public async Task Comments_prints_nothing_when_there_are_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentsAsync(["AER-12"], default));

        Assert.Equal("", h.Said);
    }

    // ---- start and move ----

    private static IssueDto Owned(string own, string effective) =>
        AnIssue() with { HumanWorkOwn = own, HumanWork = effective };

    private static Cli InSession(CliHarness h) => h.Cli with { SessionIssue = "AER-12" };

    [Fact]
    public async Task Start_outside_a_session_marks_local_then_moves_into_the_implementation_column()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("GET", "/api/issues/AER-12", Owned(HumanWorkValues.Inherit, HumanWorkValues.Agent));
        h.Wire.Json("PUT", "/api/issues/AER-12/human-work", AnIssue());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).StartAsync(["AER-12"], default));

        Assert.Equal(HumanWorkValues.Local, h.Wire.To("PUT", "/api/issues/AER-12/human-work").Single().Read<HumanWorkRequest>().Value);
        Assert.Equal(3, h.Wire.To("POST", "/api/issues/AER-12/move").Single().Read<IssueMoveRequest>().StatusId);
        var routes = h.Wire.Calls.Select(c => c.Route).ToList();
        Assert.True(routes.IndexOf("PUT /api/issues/AER-12/human-work") < routes.IndexOf("POST /api/issues/AER-12/move"));
        Assert.Equal("AER-12 marked local\nAER-12 -> In Progress", h.Said);
        Assert.DoesNotContain("runners will take", h.Said);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Start_refused_the_mark_says_the_sentence_and_moves_nothing(HttpStatusCode status)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("GET", "/api/issues/AER-12", Owned(HumanWorkValues.Inherit, HumanWorkValues.Agent));
        h.Wire.Reply("PUT", "/api/issues/AER-12/human-work", status, "AER-12 is held by a runner, and cannot be marked");

        Assert.Equal(1, await new IssueCommands(h.Cli).StartAsync(["AER-12"], default));

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Contains("AER-12 is held by a runner, and cannot be marked", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Theory]
    [InlineData(HumanWorkValues.Human)]
    [InlineData(HumanWorkValues.Local)]
    public async Task Start_on_a_ticket_already_human_or_local_only_moves(string own)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("GET", "/api/issues/AER-12", Owned(own, own));
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).StartAsync(["AER-12"], default));

        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-12/human-work"));
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Equal("AER-12 -> In Progress", h.Said);
    }

    [Fact]
    public async Task Start_inside_a_session_only_moves()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(InSession(h)).StartAsync(["AER-12"], default));

        Assert.Empty(h.Wire.To("GET", "/api/issues/AER-12"));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-12/human-work"));
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Equal("AER-12 -> In Progress", h.Said);
    }

    private static Cli InConversation(CliHarness h, Guid conversation, string temp) =>
        h.Cli with { Conversation = conversation, TempDirectory = temp };

    [Fact]
    public async Task Start_inside_a_conversation_only_moves_and_tells_the_loop_the_key()
    {
        using var h = new CliHarness();
        var temp = Directory.CreateTempSubdirectory("hatch-start-").FullName;
        var conversation = Guid.NewGuid();
        try
        {
            h.Wire.Json("GET", "/api/board", ABoard());
            h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
            h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

            Assert.Equal(0, await new IssueCommands(InConversation(h, conversation, temp)).StartAsync(["AER-12"], default));

            // Moved and nothing marked: a runner holds the ticket, and a mark would be refused.
            Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-12/human-work"));
            Assert.Equal(3, Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move")).Read<IssueMoveRequest>().StatusId);
            Assert.Equal("AER-12 -> In Progress", h.Said);

            // And said to the loop, in the conversation's own folder.
            Assert.Equal(["AER-12"], ConversationTickets.Read(ConversationTickets.Folder(temp, conversation)));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public async Task Start_inside_a_conversation_says_each_key_once_and_in_order()
    {
        using var h = new CliHarness();
        var temp = Directory.CreateTempSubdirectory("hatch-start-").FullName;
        var conversation = Guid.NewGuid();
        try
        {
            h.Wire.Json("GET", "/api/board", ABoard());
            h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
            h.Wire.Json("GET", "/api/issues/AER-13", AnIssue("AER-13"));
            h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());
            h.Wire.Json("POST", "/api/issues/AER-13/move", AnIssue("AER-13"));
            var cli = InConversation(h, conversation, temp);

            await new IssueCommands(cli).StartAsync(["AER-12"], default);
            await new IssueCommands(cli).StartAsync(["AER-13"], default);
            await new IssueCommands(cli).StartAsync(["AER-12"], default);

            Assert.Equal(["AER-12", "AER-13"], ConversationTickets.Read(ConversationTickets.Folder(temp, conversation)));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public async Task Start_inside_a_conversation_refuses_a_ticket_another_runner_holds()
    {
        using var h = new CliHarness();
        var temp = Directory.CreateTempSubdirectory("hatch-start-").FullName;
        var conversation = Guid.NewGuid();
        try
        {
            h.Wire.Json("GET", "/api/board", ABoard());
            h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with
            {
                Claim = new IssueClaimDto("Another-runner", "other:/checkout", Now - TimeSpan.FromMinutes(2), Now - TimeSpan.FromSeconds(10), null, null, 90, 600),
            });

            Assert.Equal(1, await new IssueCommands(InConversation(h, conversation, temp)).StartAsync(["AER-12"], default));

            Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
            Assert.Contains("AER-12 is held by Another-runner", h.Complained);
            Assert.Empty(ConversationTickets.Read(ConversationTickets.Folder(temp, conversation)));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public async Task Start_inside_a_conversation_moves_a_ticket_this_runners_own_loop_already_holds()
    {
        using var h = new CliHarness();
        var temp = Directory.CreateTempSubdirectory("hatch-start-").FullName;
        try
        {
            h.Wire.Json("GET", "/api/board", ABoard());
            h.Wire.Json("GET", "/api/issues/AER-12", AnIssue() with
            {
                Claim = new IssueClaimDto(h.Cli.RunnerName, "test:/checkout", Now - TimeSpan.FromMinutes(2), Now - TimeSpan.FromSeconds(10), null, null, 90, 600),
            });
            h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

            Assert.Equal(0, await new IssueCommands(InConversation(h, Guid.NewGuid(), temp)).StartAsync(["AER-12"], default));
            Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public async Task Start_on_a_board_with_no_implementation_column_says_so()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", new BoardDto([Fixtures.Status(2, "To Do"), Fixtures.Status(3, "In Progress")], []));

        Assert.Equal(1, await new IssueCommands(h.Cli).StartAsync(["AER-12"], default));

        Assert.Contains("no implementation column", h.Complained);
        Assert.Equal(["GET /api/board"], h.Wire.Calls.Select(c => c.Route));
    }

    [Fact]
    public async Task Local_marks_the_ticket_local()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", "/api/issues/AER-12/human-work", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).LocalAsync(["AER-12"], default));

        Assert.Equal(HumanWorkValues.Local, h.Wire.To("PUT", "/api/issues/AER-12/human-work").Single().Read<HumanWorkRequest>().Value);
        Assert.Equal("AER-12 marked local", h.Said);
    }

    [Theory]
    [InlineData("AER-12", "--clear")]
    [InlineData("--clear", "AER-12")]
    public async Task Local_clear_lifts_the_mark_with_the_flag_in_either_position(string first, string second)
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", "/api/issues/AER-12/human-work", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).LocalAsync([first, second], default));

        Assert.Equal(HumanWorkValues.Inherit, h.Wire.To("PUT", "/api/issues/AER-12/human-work").Single().Read<HumanWorkRequest>().Value);
        Assert.Equal("AER-12 local mark lifted", h.Said);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Local_refused_prints_the_sentence_on_standard_error(HttpStatusCode status)
    {
        using var h = new CliHarness();
        h.Wire.Reply("PUT", "/api/issues/AER-12/human-work", status, "AER-12 is held by a runner");

        Assert.Equal(1, await new IssueCommands(h.Cli).LocalAsync(["AER-12"], default));

        Assert.Contains("AER-12 is held by a runner", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Fact]
    public async Task Local_wants_exactly_one_key()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).LocalAsync([], default));
        Assert.Empty(h.Wire.Calls);
    }

    private const string RunnersWillTake = "runners will take AER-12";

    [Fact]
    public async Task Move_into_the_implementation_column_of_an_agent_ticket_says_runners_will_take_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "in progress"], default));

        Assert.Equal(3, h.Wire.To("POST", "/api/issues/AER-12/move").Single().Read<IssueMoveRequest>().StatusId);
        Assert.Contains("AER-12 -> in progress", h.Said);
        Assert.Contains(RunnersWillTake, h.Said);
        Assert.Contains("hatch start AER-12", h.Said);
    }

    [Fact]
    public async Task Move_says_nothing_extra_inside_a_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(InSession(h)).MoveAsync(["AER-12", "in progress"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Equal("AER-12 -> in progress", h.Said);
    }

    [Fact]
    public async Task Move_says_nothing_extra_for_another_column()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "todo"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Equal("AER-12 -> todo", h.Said);
    }

    [Theory]
    [InlineData(HumanWorkValues.Human)]
    [InlineData(HumanWorkValues.Local)]
    public async Task Move_says_nothing_extra_for_a_human_or_local_ticket(string effective)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", Owned(effective, effective));

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "in progress"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
        Assert.Equal("AER-12 -> in progress", h.Said);
    }

    [Fact]
    public async Task Move_finds_the_column_however_it_was_typed_and_says_where_it_went()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "TODO"], default));

        Assert.Equal(2, h.Wire.To("POST", "/api/issues/AER-12/move").Single().Read<IssueMoveRequest>().StatusId);
        Assert.Equal("AER-12 -> TODO", h.Said);
    }

    /// <summary>
    /// Refused in the tool rather than left to a careful prompt, because the
    /// rule is about the tool and not about who is holding it.
    /// </summary>
    [Fact]
    public async Task A_terminal_column_is_refused_and_nothing_is_written()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "done"], default));

        Assert.Contains("is a terminal column - only the operator moves a ticket there", h.Complained);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    /// <summary>
    /// And a deferred column on the same footing: shelving a ticket is a
    /// decision about whether the work is worth doing, which is the operator's
    /// to make and not a session's to make on the way past.
    /// </summary>
    [Fact]
    public async Task A_deferred_column_is_refused_and_nothing_is_written()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "shelved"], default));

        Assert.Contains("is a deferred column - only the operator shelves a ticket", h.Complained);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    /// <summary>
    /// And a protected column on the same footing: the CLI never knows
    /// whether its own caller is an owner or approver, and this tool runs
    /// unattended far more often than a person runs it directly.
    /// </summary>
    [Fact]
    public async Task A_protected_column_is_refused_and_nothing_is_written()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "approved"], default));

        Assert.Contains("is a protected column - only its approvers move a ticket there", h.Complained);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    // ---- a contribution moving into a column that merges pull requests ----

    private static BoardDto AMergingBoard(bool contribution, bool protectedMerge = false) =>
        new(
            [
                Fixtures.Status(2, "To Do"),
                Fixtures.Status(3, "In Progress"),
                Fixtures.Status(7, "Merging") with { MergesPullRequest = true, IsProtected = protectedMerge },
            ],
            [
                Fixtures.Card("AER-12") with
                {
                    Contribution = contribution
                        ? new ContributionDto(null, null, "octocat", "NONE", DateTimeOffset.UnixEpoch, "runner")
                        : null,
                },
            ]);

    [Fact]
    public async Task A_contribution_into_a_merging_column_is_refused_in_one_line_and_nothing_is_written()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: true));

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "merging"], default));

        Assert.Contains("AER-12 is a contribution", h.Complained);
        Assert.Contains("--contribution", h.Complained);
        Assert.Single(h.Complained.TrimEnd().Split('\n'));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    [Theory]
    [InlineData("AER-12", "merging", "--contribution")]
    [InlineData("--contribution", "AER-12", "merging")]
    public async Task The_contribution_flag_moves_it_from_any_position(string a, string b, string c)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: true));
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync([a, b, c], default));

        Assert.Equal(7, h.Wire.To("POST", "/api/issues/AER-12/move").Single().Read<IssueMoveRequest>().StatusId);
        Assert.Equal("AER-12 -> merging", h.Said);
    }

    [Fact]
    public async Task An_issue_that_is_not_a_contribution_moves_into_a_merging_column_with_no_flag()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: false));
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "merging"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    [Fact]
    public async Task A_contribution_into_a_column_that_does_not_merge_needs_no_flag()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: true));
        h.Wire.Json("POST", "/api/issues/AER-12/move", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "in progress"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    [Fact]
    public async Task A_protected_merging_column_is_refused_as_protected_even_with_the_flag()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: true, protectedMerge: true));

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "merging", "--contribution"], default));

        Assert.Contains("is a protected column - only its approvers move a ticket there", h.Complained);
        Assert.DoesNotContain("contribution", h.Complained);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    [Fact]
    public async Task A_protected_merging_column_is_refused_as_protected_not_as_a_contribution()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", AMergingBoard(contribution: true, protectedMerge: true));

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "merging"], default));

        Assert.Contains("is a protected column - only its approvers move a ticket there", h.Complained);
        Assert.DoesNotContain("is a contribution", h.Complained);
    }

    [Fact]
    public async Task Moving_to_a_column_nobody_has_names_the_ones_there_are()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "elsewhere"], default));
        Assert.Contains("no column called \"elsewhere\" - there is To Do, In Progress, Done, Shelved", h.Complained);
    }

    [Fact]
    public async Task Moving_to_a_name_two_columns_answer_to_moves_nothing_and_names_both()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", new BoardDto(
            [Fixtures.Status(2, "To-Do"), Fixtures.Status(3, "ToDo"), Fixtures.Status(4, "Done", terminal: true)],
            []));

        Assert.Equal(1, await new IssueCommands(h.Cli).MoveAsync(["AER-12", "todo"], default));

        Assert.Contains("\"todo\" could be any of To-Do, ToDo", h.Complained);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-12/move"));
    }

    // ---- comment ----

    [Fact]
    public async Task A_comment_is_posted_whole_and_the_author_is_read_back()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/AER-12/comments",
            new CommentDto(7, "hatch", "sha abc123", "", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentAsync(["AER-12", "sha abc123"], default));

        var sent = h.Wire.To("POST", "/api/issues/AER-12/comments").Single().Read<CommentCreateRequest>();
        Assert.Equal("sha abc123", sent.Body);
        Assert.Null(sent.Kind);
        Assert.Equal("commented on AER-12 as hatch", h.Said);
    }

    [Fact]
    public async Task A_draft_sends_the_draft_kind_and_says_it_went_back_to_its_person()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/LLL-1/comments",
            new CommentDto(7, "mary-agent", "watered them", "draft", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentAsync(["LLL-1", "watered them", "--draft"], default));

        var sent = h.Wire.To("POST", "/api/issues/LLL-1/comments").Single().Read<CommentCreateRequest>();
        Assert.Equal("watered them", sent.Body);
        Assert.Equal("draft", sent.Kind);
        Assert.Equal("commented on LLL-1 as mary-agent - it went back to its person", h.Said);
    }

    [Fact]
    public async Task Draft_may_come_before_the_body_too()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/LLL-1/comments",
            new CommentDto(7, "mary-agent", "watered them", "draft", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentAsync(["--draft", "LLL-1", "watered them"], default));

        Assert.Equal("draft", h.Wire.To("POST", "/api/issues/LLL-1/comments").Single().Read<CommentCreateRequest>().Kind);
    }

    [Fact]
    public async Task A_dash_body_is_read_from_standard_input_with_or_without_draft()
    {
        using var h = new CliHarness(replies: ["the body", "over two lines"]);
        h.Wire.Json("POST", "/api/issues/AER-12/comments",
            new CommentDto(7, "hatch", "the body\nover two lines", "", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentAsync(["AER-12", "-"], default));

        Assert.Equal("the body\nover two lines", h.Wire.To("POST", "/api/issues/AER-12/comments").Single().Read<CommentCreateRequest>().Body);
    }

    [Fact]
    public async Task A_draft_the_server_refuses_prints_its_own_sentence()
    {
        using var h = new CliHarness();
        h.Wire.Reply("POST", "/api/issues/AER-12/comments", HttpStatusCode.BadRequest,
            "a draft is an answer to a todo - a board issue takes a plain comment");

        var refused = await Assert.ThrowsAsync<HatchException>(
            () => new IssueCommands(h.Cli).CommentAsync(["AER-12", "watered them", "--draft"], default));

        Assert.Contains("a draft is an answer to a todo - a board issue takes a plain comment", refused.Message);
    }

    // ---- show, on a todo ----

    private static IssueDto ATodo(
        string key = "LLL-1", string state = "open", AskedByDto? askedBy = null, SourceDto? source = null,
        string? dueAt = null, AssigneeDto? assignee = null, GivenDto? given = null, string description = "") =>
        Fixtures.Issue(key, type: "todo", title: "Water the plants", description: description) with
        {
            State = state,
            AskedBy = askedBy,
            Source = source,
            DueAt = dueAt,
            Assignee = assignee,
            Given = given,
        };

    [Fact]
    public async Task Show_on_an_open_todo_prints_only_the_fields_a_todo_has()
    {
        using var h = new CliHarness(clock: new FrozenClock(DateTimeOffset.UnixEpoch.AddHours(6)));
        h.Wire.Json("GET", "/api/issues/LLL-1", ATodo(
            askedBy: new AskedByDto("Joe", Guid.NewGuid()),
            source: new SourceDto("meeting", null, null, "the staff meeting"),
            dueAt: "2026-12-10",
            assignee: new AssigneeDto("key", Guid.NewGuid(), "mary-agent"),
            given: new GivenDto(new AssigneeDto("person", Guid.NewGuid(), "Mary"), DateTimeOffset.UnixEpoch.AddHours(3), null),
            description: "Use the green can."));
        h.Wire.Json("GET", "/api/issues/LLL-1/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["LLL-1"], default));

        Assert.Equal(
            """
            LLL-1  [todo]  Water the plants
            state:    open
            asked by: Joe
            source:   meeting (the staff meeting)
            due:      2026-12-10
            has it:   mary-agent
            given:    Mary, 3h ago

            notes:
            Use the green can.

            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Show_on_a_done_todo_shows_its_state_and_leaves_out_what_it_has_none_of()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/LLL-1", ATodo(state: "done"));
        h.Wire.Json("GET", "/api/issues/LLL-1/comments", Array.Empty<CommentDto>());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["LLL-1"], default));

        Assert.Equal(
            """
            LLL-1  [todo]  Water the plants
            state:    done
            has it:   nobody

            notes:
            (none)

            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Show_on_a_todo_prints_its_comments_with_a_draft_marked()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/LLL-1", ATodo());
        h.Wire.Json("GET", "/api/issues/LLL-1/comments", new[]
        {
            new CommentDto(1, "mary-agent", "watered them", "draft", null, null, DateTimeOffset.UnixEpoch),
        });

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["LLL-1"], default));

        Assert.Contains("mary-agent (draft):", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_brief_on_a_todo_stops_before_the_notes_and_asks_for_no_comments()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/LLL-1", ATodo());

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["LLL-1", "--brief"], default));

        Assert.Equal(
            """
            LLL-1  [todo]  Water the plants
            state:    open
            has it:   nobody
            """.ReplaceLineEndings("\n"),
            h.Said);
        Assert.Empty(h.Wire.To("GET", "/api/issues/LLL-1/comments"));
    }

    [Fact]
    public async Task Show_on_a_todo_does_not_fail_when_the_server_refuses_the_comments_and_prints_what_it_could_read()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/LLL-1", ATodo());
        h.Wire.Reply("GET", "/api/issues/LLL-1/comments", HttpStatusCode.Forbidden, "no");

        Assert.Equal(0, await new IssueCommands(h.Cli).ShowAsync(["LLL-1"], default));

        Assert.Contains("LLL-1  [todo]  Water the plants", h.Said, StringComparison.Ordinal);
        Assert.Contains("its comments could not be read", h.Complained, StringComparison.Ordinal);
    }

    // ---- pr ----

    /// <summary>
    /// The URL alone, so <c>open "$(hatch pr AER-12)"</c> is the whole of "show
    /// me the review".
    /// </summary>
    [Fact]
    public async Task Pr_with_no_url_reads_the_one_that_is_set_and_prints_nothing_else()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(pr: "https://example.invalid/pull/1"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12"], default));
        Assert.Equal("https://example.invalid/pull/1", h.Said);
    }

    [Fact]
    public async Task Pr_on_an_issue_pointing_at_nothing_is_two_rather_than_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());

        Assert.Equal(2, await new IssueCommands(h.Cli).PrAsync(["AER-12"], default));
        Assert.Contains("AER-12 points at no pull request", h.Complained);
    }

    [Fact]
    public async Task Pr_with_a_url_patches_the_issue_and_reads_it_back()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("PATCH", "/api/issues/AER-12", AnIssue(pr: "https://example.invalid/pull/2"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", "https://example.invalid/pull/2"], default));

        var sent = h.Wire.To("PATCH", "/api/issues/AER-12").Single().Read<IssuePatchRequest>();
        Assert.Equal("https://example.invalid/pull/2", sent.PullRequestUrl);
        Assert.Null(sent.Title);
        Assert.Equal("https://example.invalid/pull/2", h.Said);
    }

    private const string PrUrl = "https://example.invalid/pull/2";

    /// <summary>A three-deep chain, a distinctive description on each, and the columns that name their statuses.</summary>
    private static void StubChain(CliHarness h, bool parent = true, bool root = true)
    {
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress"), Fixtures.Status(1, "To Do") });
        h.Wire.Json("PATCH", "/api/issues/AER-12", Fixtures.Issue(
            "AER-12", "task", "The task", "task brief", parentKey: "AER-11", pullRequestUrl: PrUrl, statusId: 3));
        if (parent)
            h.Wire.Json("GET", "/api/issues/AER-11", Fixtures.Issue(
                "AER-11", "story", "The story", "story brief", parentKey: "AER-10", statusId: 1));
        if (root)
            h.Wire.Json("GET", "/api/issues/AER-10", Fixtures.Issue(
                "AER-10", "epic", "The epic", "epic brief", statusId: 3));
    }

    [Fact]
    public async Task Pr_with_a_url_writes_the_chain_into_the_pull_requests_body_once()
    {
        using var h = new CliHarness();
        StubChain(h);

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        var edit = Assert.Single(h.Forge.BodyEdits);
        Assert.Equal(PrUrl, edit.Url);
        Assert.True(PullRequestEnvelopeReader.TryRead(edit.Body, out var envelope, out _));
        Assert.Equal(["AER-12", "AER-11", "AER-10"], envelope!.Chain.Select(i => i.Key));
        Assert.Equal("https://hatch.example", envelope.Instance);
        Assert.Equal("AER", envelope.Project);
        Assert.Equal(["In Progress", "To Do", "In Progress"], envelope.Chain.Select(i => i.Status));
        Assert.Equal(["task brief", "story brief", "epic brief"], envelope.Chain.Select(i => i.Description));
        Assert.Equal(["AER-11", "AER-10", null], envelope.Chain.Select(i => i.ParentKey));
        Assert.All(envelope.Chain, i => Assert.EndsWith($"/issues/{i.Key}", i.Url));
        Assert.Equal(PrUrl, h.Said);
        Assert.Empty(h.Complained);
    }

    [Fact]
    public async Task Pr_with_a_url_writes_each_issues_specification_where_it_has_one_and_its_description_where_it_has_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("PATCH", "/api/issues/AER-12", Fixtures.Issue(
            "AER-12", "task", "The task", "task brief", parentKey: "AER-11", pullRequestUrl: PrUrl, statusId: 3,
            specification: "task specification"));
        h.Wire.Json("GET", "/api/issues/AER-11", Fixtures.Issue(
            "AER-11", "story", "The story", "story brief", parentKey: "AER-10", statusId: 3, specification: "  \n "));
        h.Wire.Json("GET", "/api/issues/AER-10", Fixtures.Issue(
            "AER-10", "epic", "The epic", "epic brief", statusId: 3));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        Assert.True(PullRequestEnvelopeReader.TryRead(Assert.Single(h.Forge.BodyEdits).Body, out var envelope, out _));
        Assert.Equal(PullRequestEnvelope.CurrentVersion, envelope!.Version);
        Assert.Equal(["task specification", "story brief", "epic brief"], envelope.Chain.Select(i => i.Description));
    }

    [Fact]
    public async Task Pr_with_a_url_a_second_time_leaves_one_envelope_and_the_rest_of_the_body_alone()
    {
        using var h = new CliHarness();
        StubChain(h);
        const string seed = "intro\n\nnotes\n";
        h.Forge.Bodies[PrUrl] = seed;

        await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default);
        var first = h.Forge.Bodies[PrUrl];
        await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default);

        var body = h.Forge.Bodies[PrUrl];
        Assert.Equal(1, Occurrences(body, PullRequestEnvelopeMarkers.Start));
        Assert.Equal(1, Occurrences(body, PullRequestEnvelopeMarkers.End));
        Assert.Equal(first, body);
        Assert.Single(h.Forge.BodyEdits);

        // The writer separates the block from what was there by one blank line, outside the markers.
        var start = body.IndexOf(PullRequestEnvelopeMarkers.Start, StringComparison.Ordinal);
        var end = body.IndexOf(PullRequestEnvelopeMarkers.End, StringComparison.Ordinal) + PullRequestEnvelopeMarkers.End.Length;
        Assert.Equal(seed + "\n\n", body[..start] + body[end..]);
    }

    private static int Occurrences(string text, string needle) =>
        (text.Length - text.Replace(needle, "", StringComparison.Ordinal).Length) / needle.Length;

    [Fact]
    public async Task Pr_with_a_url_where_the_forge_cannot_be_read_says_one_line_and_still_records_the_url()
    {
        using var h = new CliHarness();
        StubChain(h);
        h.Forge.BodyAnswer = new PullRequestBodyAnswer(null, "gh is not installed");

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        Assert.Equal("hatch: AER-12 - its pull request's body was not updated with the envelope - gh is not installed", h.Complained);
        Assert.Equal(PrUrl, h.Wire.To("PATCH", "/api/issues/AER-12").Single().Read<IssuePatchRequest>().PullRequestUrl);
        Assert.Equal(PrUrl, h.Said);
        Assert.Empty(h.Forge.BodyEdits);
    }

    [Fact]
    public async Task Pr_with_a_url_where_the_forge_cannot_be_written_says_one_line_and_still_records_the_url()
    {
        using var h = new CliHarness();
        StubChain(h);
        h.Forge.EditAnswer = new BodyEditAnswer(false, "must have admin rights");

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        Assert.Equal("hatch: AER-12 - its pull request's body was not updated with the envelope - must have admin rights", h.Complained);
        Assert.Equal(PrUrl, h.Said);
    }

    [Fact]
    public async Task Pr_with_a_url_whose_parent_cannot_be_read_says_one_line_and_still_records_the_url()
    {
        using var h = new CliHarness();
        StubChain(h, parent: false);

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        Assert.Equal(1, h.Complained.Split('\n').Length);
        Assert.StartsWith("hatch: AER-12 - its pull request's body was not updated with the envelope - ", h.Complained);
        Assert.Equal(PrUrl, h.Said);
        Assert.Empty(h.Forge.BodyEdits);
    }

    [Fact]
    public async Task Pr_in_a_cycle_of_parents_stops_at_the_key_it_has_seen()
    {
        using var h = new CliHarness();
        StubChain(h, root: false);
        h.Wire.Json("GET", "/api/issues/AER-10", Fixtures.Issue("AER-10", "epic", "The epic", parentKey: "AER-12"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", PrUrl], default));

        Assert.True(PullRequestEnvelopeReader.TryRead(Assert.Single(h.Forge.BodyEdits).Body, out var envelope, out _));
        Assert.Equal(["AER-12", "AER-11", "AER-10"], envelope!.Chain.Select(i => i.Key));
    }

    [Theory]
    [InlineData("AER-12")]
    [InlineData("AER-12", "--clear")]
    [InlineData("AER-12", "--none", "why")]
    public async Task Pr_read_clear_and_none_do_not_touch_the_forge(params string[] args)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(pr: PrUrl));
        h.Wire.Json("PATCH", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("PUT", "/api/issues/AER-12/no-code", AnIssue(noCode: "why"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(args, default));

        Assert.Empty(h.Forge.BodyReads);
        Assert.Empty(h.Forge.BodyEdits);
    }

    [Fact]
    public async Task Clear_is_spelled_out_loud_and_sends_the_empty_string_the_api_reads_as_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("PATCH", "/api/issues/AER-12", AnIssue());

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", "--clear"], default));

        Assert.Equal("", h.Wire.To("PATCH", "/api/issues/AER-12").Single().Read<IssuePatchRequest>().PullRequestUrl);
        Assert.Equal("AER-12 points at no pull request", h.Said);
    }

    /// <summary>
    /// An empty argument at a prompt is easy to pass by accident and impossible
    /// to see afterwards, so it is the mistake rather than a silent clear.
    /// </summary>
    [Fact]
    public async Task An_empty_url_is_refused_rather_than_taken_as_the_clear()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).PrAsync(["AER-12", ""], default));
        Assert.Contains("give a url, or --clear to take AER-12 off the one it has", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Pr_none_puts_the_reason_and_says_what_was_recorded()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", "/api/issues/AER-12/no-code", AnIssue(noCode: "an investigation"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12", "--none", "  an investigation "], default));

        Assert.Equal("an investigation", h.Wire.To("PUT", "/api/issues/AER-12/no-code").Single().Read<NoCodeRequest>().Reason);
        Assert.Equal("AER-12: finished with no code - an investigation", h.Said);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Pr_none_with_an_empty_reason_is_refused_without_a_request(string reason)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).PrAsync(["AER-12", "--none", reason], default));
        Assert.Contains("--none needs a reason - say what this increment produced instead of code", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Pr_none_with_a_reason_over_the_limit_is_refused_without_a_request()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).PrAsync(["AER-12", "--none", new string('x', NoCodeRequest.MaxLength + 1)], default));
        Assert.Contains($"the limit is {NoCodeRequest.MaxLength}", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("AER-12", "--none")]
    [InlineData("AER-12", "why", "--none")]
    [InlineData("AER-12", "--none", "why", "more")]
    [InlineData("AER-12", "--clear", "why")]
    public async Task Pr_none_in_any_other_shape_is_a_usage_refusal_without_a_request(params string[] args)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).PrAsync(args, default));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Pr_none_refused_by_the_server_surfaces_its_sentence()
    {
        using var h = new CliHarness();
        h.Wire.Reply("PUT", "/api/issues/AER-12/no-code", HttpStatusCode.Conflict,
            "AER-12 has a pull request recorded - it did not finish with no code");

        var refused = await Assert.ThrowsAsync<HatchException>(
            () => new IssueCommands(h.Cli).PrAsync(["AER-12", "--none", "why"], default));

        Assert.Equal(409, (int)refused.Status!.Value);
        Assert.Contains("AER-12 has a pull request recorded - it did not finish with no code", refused.Message);
    }

    [Fact]
    public async Task Pr_on_a_declared_issue_with_no_url_reads_back_the_declaration()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(noCode: "an investigation"));

        Assert.Equal(0, await new IssueCommands(h.Cli).PrAsync(["AER-12"], default));
        Assert.Equal("AER-12: finished with no code - an investigation", h.Said);
    }

    [Fact]
    public async Task Show_prints_the_declaration_of_an_issue_finished_with_no_code()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(noCode: "an investigation"));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("no code:      an investigation", h.Said);
    }

    [Fact]
    public async Task Show_prints_a_line_for_each_trunk_the_issue_fixes_with_the_sha_cut_short()
    {
        using var h = new CliHarness();
        var since = DateTimeOffset.Parse("2026-11-11T12:00:00+00:00");
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(trunkFix:
        [
            new TrunkFixDto("forge.example/o/r", "main", "3f2a1b9c0d4e5f60718293a4b5c6d7e8f9012345", since, ["api", "CI"]),
            new TrunkFixDto("forge.example/o/s", "release", "abc", since, []),
        ]));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("trunk fix:    main at 3f2a1b9 - failing: api, CI", h.Said);
        Assert.Contains("trunk fix:    release at abc", h.Said);
        Assert.DoesNotContain("release at abc -", h.Said);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Show_prints_no_trunk_fix_line_for_an_issue_that_fixes_no_trunk(bool empty)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(trunkFix: empty ? [] : null));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.DoesNotContain("trunk fix:", h.Said);
    }

    [Fact]
    public async Task Show_prints_where_a_contribution_came_from_who_by_and_when_it_was_filed()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(contribution: new ContributionDto(
            "https://forge.example/o/r/pull/7", "feature/thing", "octocat", "FIRST_TIME_CONTRIBUTOR",
            DateTimeOffset.Parse("2026-11-11T12:34:56+00:00"), "runner-1",
            "https://hatch.example", "OTH", "OTH-4")));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains(
            "contribution: from https://hatch.example OTH-4, by octocat (FIRST_TIME_CONTRIBUTOR), branch feature/thing, filed 2026-11-11 12:34 UTC by runner-1",
            h.Said);
    }

    [Fact]
    public async Task Show_leaves_out_the_clauses_a_contribution_holds_nothing_for()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(contribution: new ContributionDto(
            "https://forge.example/o/r/pull/7", null, "octocat", "NONE",
            DateTimeOffset.Parse("2026-11-11T12:34:56+00:00"), "runner-1")));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("contribution: by octocat (NONE), filed 2026-11-11 12:34 UTC by runner-1", h.Said);
        Assert.DoesNotContain("branch", h.Said.Split('\n').Single(l => l.StartsWith("contribution:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Show_says_who_a_contribution_was_pre_approved_for()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue(contribution: new ContributionDto(
            "https://forge.example/o/r/pull/7", null, "octocat", "MEMBER",
            DateTimeOffset.Parse("2026-11-11T12:34:56+00:00"), "runner-1", PreApprovedFor: "Octavia")));
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.Contains("contribution: by octocat (MEMBER), filed 2026-11-11 12:34 UTC by runner-1, pre-approved for Octavia", h.Said);
    }

    [Fact]
    public async Task Show_says_nothing_of_a_contribution_where_there_is_no_record()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12", AnIssue());
        h.Wire.Json("GET", "/api/statuses", new[] { Fixtures.Status(3, "In Progress") });
        h.Wire.Json("GET", "/api/issues/AER-12/comments", Array.Empty<CommentDto>());

        await new IssueCommands(h.Cli).ShowAsync(["AER-12"], default);

        Assert.DoesNotContain("contribution:", h.Said);
    }

    // ---- verdict ----

    [Fact]
    public async Task Verdict_pass_posts_the_word_alone()
    {
        using var h = new CliHarness();
        h.Wire.Reply("POST", "/api/issues/AER-12/verdicts", HttpStatusCode.NoContent);

        Assert.Equal(0, await new IssueCommands(h.Cli).VerdictAsync(["AER-12", "pass"], default));

        var sent = h.Wire.To("POST", "/api/issues/AER-12/verdicts").Single().Read<VerdictCreateRequest>();
        Assert.Equal("pass", sent.Verdict);
        Assert.Null(sent.Findings);
        Assert.Equal("recorded pass on AER-12", h.Said);
    }

    [Fact]
    public async Task Verdict_fail_with_findings_posts_both()
    {
        using var h = new CliHarness();
        h.Wire.Reply("POST", "/api/issues/AER-12/verdicts", HttpStatusCode.NoContent);

        Assert.Equal(0, await new IssueCommands(h.Cli).VerdictAsync(["AER-12", "fail", "the build is red"], default));

        var sent = h.Wire.To("POST", "/api/issues/AER-12/verdicts").Single().Read<VerdictCreateRequest>();
        Assert.Equal("fail", sent.Verdict);
        Assert.Equal("the build is red", sent.Findings);
        Assert.Equal("recorded fail on AER-12", h.Said);
    }

    [Fact]
    public async Task A_word_that_is_not_pass_or_fail_is_refused_before_any_request()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new IssueCommands(h.Cli).VerdictAsync(["AER-12", "maybe"], default));
        Assert.Contains("\"maybe\" is not a verdict - it is \"pass\" or \"fail\"", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- the shape they share ----

    [Fact]
    public async Task A_missing_issue_is_the_404_the_server_wrote()
    {
        using var h = new CliHarness();
        h.Wire.Reply("GET", "/api/issues/AER-99", HttpStatusCode.NotFound);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => new IssueCommands(h.Cli).ShowAsync(["AER-99"], default));

        Assert.Contains("404 - no such issue or route", thrown.Message);
    }

    [Theory]
    [InlineData("show", 0)]
    [InlineData("comments", 0)]
    [InlineData("start", 0)]
    [InlineData("local", 0)]
    [InlineData("move", 1)]
    [InlineData("comment", 1)]
    [InlineData("pr", 0)]
    public async Task Each_of_them_prints_its_own_usage_for_dash_h(string command, int _)
    {
        using var h = new CliHarness();
        var commands = new IssueCommands(h.Cli);

        var code = command switch
        {
            "show" => await commands.ShowAsync(["-h"], default),
            "comments" => await commands.CommentsAsync(["-h"], default),
            "start" => await commands.StartAsync(["--help"], default),
            "local" => await commands.LocalAsync(["-h"], default),
            "move" => await commands.MoveAsync(["-h"], default),
            "comment" => await commands.CommentAsync(["-h"], default),
            _ => await commands.PrAsync(["--help"], default),
        };

        Assert.Equal(0, code);
        Assert.StartsWith($"usage: hatch {command}", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    /// <summary>
    /// A body that happens to read <c>--help</c> is a body somebody meant to
    /// post, which is why the usage check is the first argument only.
    /// </summary>
    [Fact]
    public async Task A_comment_body_that_looks_like_a_flag_is_still_a_comment()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/AER-12/comments",
            new CommentDto(1, "hatch", "--help", "", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new IssueCommands(h.Cli).CommentAsync(["AER-12", "--help"], default));
        Assert.Equal("--help", h.Wire.To("POST", "/api/issues/AER-12/comments").Single()
            .Read<CommentCreateRequest>().Body);
    }
}
