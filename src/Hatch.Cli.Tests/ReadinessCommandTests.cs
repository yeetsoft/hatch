namespace Hatch.Cli.Tests;

/// <summary><c>readiness</c>: each area's TRL and what stops the next level.</summary>
public sealed class ReadinessCommandTests : RepoFixture
{
    private const string Route = "/api/readiness";

    private static ReadinessAreaDto AnArea(
        long id, long? parentId, string name, int? level, string? levelName, ReadinessStopDto? stops = null,
        string? note = null, string? noteBy = null, DateTimeOffset? noteAt = null) =>
        new(id, 3, parentId, name, null, level, levelName, null, stops, [], Note: note, NoteBy: noteBy, NoteAt: noteAt);

    private static readonly ReadinessProjectDto Hatch = new(3, "HA", "Hatch",
    [
        AnArea(1, null, "Alerts", 4, "Works in the lab", new ReadinessStopDto(5, "Works in a relevant setting",
        [
            new ReadinessBlockerDto(12, "Page the on-call", "does_not_hold"),
            new ReadinessBlockerDto(14, "Quiet hours", "not_checked"),
        ])),
        AnArea(2, 1, "Email alerts", 9, "Proven in operation"),
        AnArea(3, null, "Operations", null, null),
        AnArea(4, 3, "Stations", 2, "Concept"),
    ]);

    private const string Block =
        """
        HA Alerts  TRL 4  Works in the lab
          next TRL 5  Works in a relevant setting: #12 does_not_hold Page the on-call; #14 not_checked Quiet hours
          HA Email alerts  TRL 9  Proven in operation
            at TRL 9
        Operations
          HA Stations  TRL 2  Concept
            nothing is written above TRL 2
        """;

    private static ReadinessDto ARead(params ReadinessProjectDto[] projects) =>
        new(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "week", [], [], projects);

    private static void WireProjects(CliHarness h) =>
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(3, "HA"), AProject(4, "PYC") });

    private static ProjectDto AProject(int id, string key) =>
        new(id, key, key, 0, DateTimeOffset.UtcNow, null, null, [], null, [], false, false);

    private static Task<int> Readiness(CliHarness h, params string[] args) =>
        new ReadinessCommand(h.Cli).RunAsync(args, default);

    [Fact]
    public async Task A_note_prints_under_its_area_with_who_and_the_day()
    {
        using var h = new CliHarness();
        var at = new DateTimeOffset(2026, 12, 13, 9, 30, 0, TimeSpan.Zero);
        h.Wire.Json("GET", Route, ARead(new ReadinessProjectDto(3, "HA", "Hatch",
        [
            AnArea(1, null, "Alerts", 4, "Works in the lab", note: "Invite-only\nfor now.", noteBy: "ada", noteAt: at),
            AnArea(2, null, "Operations", null, null, note: "kept, not drawn", noteBy: "ada", noteAt: at),
        ])));

        Assert.Equal(0, await Readiness(h));

        Assert.Equal(
            "HA Alerts  TRL 4  Works in the lab\n  nothing is written above TRL 4\n  ada, 13 Dec 2026: Invite-only for now.\nOperations",
            h.Said);
    }

    private static readonly DateTimeOffset Asked = new(2026, 12, 13, 9, 30, 0, TimeSpan.Zero);

    private static ReadinessProposalDto AProposal(long id, string title, int level, string levelName) =>
        new(id, title, level == 1 ? "outside" : "person", "ada", 1, Asked, new PitchAgentsDto(0, 0, 0), level, levelName);

    [Fact]
    public void Proposals_EndTheProjectsBlockWithOneLine_TheirCountByLevel_AndTheFirstFiveTitles()
    {
        ReadinessProposalDto[] proposals =
        [
            .. Enumerable.Range(1, 4).Select(n => AProposal(n, $"own {n}", 2, "Sketched")),
            .. Enumerable.Range(5, 5).Select(n => AProposal(n, $"outside {n}", 1, "Heard")),
        ];

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [], Proposals = proposals, ProposalsMore = 0 }]);

        Assert.Equal(
            ["HA has no areas", "HA proposals  9: 4 at Level 2 Sketched, 5 at Level 1 Heard  - own 1; own 2; own 3; own 4; outside 5"],
            lines);
    }

    [Fact]
    public void Proposals_PastWhatIsListed_AreCounted_AndALevelWithNoneIsLeftOut()
    {
        var lines = ReadinessCommand.Draw(
        [
            Hatch with { Areas = [AnArea(1, null, "Alerts", 2, "Concept")], Proposals = [AProposal(1, "one", 2, "Sketched")], ProposalsMore = 3 },
        ]);

        Assert.Equal("HA proposals  4: 1 at Level 2 Sketched, 3 more not listed  - one", lines[^1]);
    }

    [Fact]
    public void AControlCharacterInATitle_PrintsAsASpace()
    {
        var lines = ReadinessCommand.Draw(
        [
            Hatch with { Areas = [], Proposals = [AProposal(1, "red\u001b[31m\nnext\tline", 1, "Heard")], ProposalsMore = 0 },
        ]);

        Assert.Equal("HA proposals  1: 1 at Level 1 Heard  - red [31m next line", lines[^1]);
    }

    [Fact]
    public void AProjectWithNoProposals_PrintsNoLineForThem()
    {
        var none = ReadinessCommand.Draw([Hatch with { Areas = [], Proposals = [], ProposalsMore = 0 }]);
        var absent = ReadinessCommand.Draw([Hatch with { Areas = [] }]);

        Assert.Equal(["HA has no areas"], none);
        Assert.Equal(["HA has no areas"], absent);
    }

    private static ReadinessStartedPitchDto AStart(string title, string key, string? reason) =>
        new(1, title, key, "yes", reason, Asked);

    [Fact]
    public void What_agents_started_ends_the_block_the_allowance_then_a_line_for_each_pitch()
    {
        var lines = ReadinessCommand.Draw(
        [
            Hatch with
            {
                Areas = [], Proposals = [AProposal(1, "one", 2, "Sketched")], ProposalsMore = 0,
                Allowance = new(5, 2, "Sam"),
                StartedByAgents = [AStart("Quiet hours", "ci", "asked for twice"), AStart("Loud hours", "ci", null)],
            },
        ]);

        Assert.StartsWith("HA proposals  ", lines[^4]);
        Assert.Equal(
            [
                "HA allowance  2 of 5 a day used in the last 24 hours",
                "HA started  Quiet hours  - ci: asked for twice",
                "HA started  Loud hours  - ci",
            ],
            lines.Skip(lines.Count - 3));
    }

    [Fact]
    public void An_allowance_whose_setter_is_no_owner_says_it_holds_nothing()
    {
        var lines = ReadinessCommand.Draw([Hatch with { Areas = [], Allowance = new(2, 0, HoldsNothing: true), StartedByAgents = [] }]);

        Assert.Equal(
            "HA allowance  0 of 2 a day used in the last 24 hours; holds nothing until an owner sets it again", lines[^1]);
    }

    [Fact]
    public void An_allowance_of_zero_with_nothing_started_in_the_day_prints_no_line_for_it()
    {
        var none = ReadinessCommand.Draw([Hatch with { Areas = [], Allowance = new(0, 0), StartedByAgents = [] }]);
        Assert.DoesNotContain(none, l => l.Contains("allowance") || l.Contains("started"));

        // Lowered to zero after a start, the day still says what it used.
        var lowered = ReadinessCommand.Draw([Hatch with { Areas = [], Allowance = new(0, 1, "Sam"), StartedByAgents = [] }]);
        Assert.Equal("HA allowance  1 of 0 a day used in the last 24 hours", lowered[^1]);
    }

    [Fact]
    public void A_control_character_in_a_started_pitchs_words_prints_as_a_space()
    {
        var lines = ReadinessCommand.Draw(
        [
            Hatch with { Areas = [], Allowance = new(1, 1, "Sam"), StartedByAgents = [AStart("red\u001b[31m\ntitle", "c\ti", "one\r\ntwo")] },
        ]);

        Assert.Equal("HA started  red [31m title  - c i: one  two", lines[^1]);
    }

    [Fact]
    public void A_climb_prints_one_line_after_the_goal_and_before_the_shaping()
    {
        var area = AnArea(1, null, "Alerts", 2, "Concept") with
        {
            Goal = new ReadinessGoalDto(4, "Works in the lab", null, false, false, false, []),
            Climb = new ReadinessClimbDto("climbing", Open: true, Level: 3, IssueKey: "HA-9"),
            Shaping = new ReadinessShapingDto("waiting", 1, null, "ada", Asked),
        };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [area] }]);

        Assert.Equal(
            [
                "HA Alerts  TRL 2  Concept",
                "  nothing is written above TRL 2",
                "  goal TRL 4  Works in the lab",
                "  climb  TRL 3  HA-9",
                "  shaping  waiting, first  asked by ada 13 Dec 2026",
            ],
            lines);
    }

    [Theory]
    [InlineData("work", "climb  Level 3  work already on the board: HA-4, HA-7")]
    [InlineData("unfiled", "climb  Level 3  not filed yet")]
    [InlineData("turn", "climb  waiting, second in line")]
    [InlineData("reason", "climb  waiting  Level 3 needs shaping first: write a capability there.")]
    [InlineData("left", "climb  at rest  still open: HA-3, HA-5")]
    [InlineData("rest", null)]
    [InlineData("ending", null)]
    public void A_climb_says_what_it_is_doing_in_the_projects_words(string which, string? line)
    {
        var climb = which switch
        {
            "work" => new ReadinessClimbDto("climbing", Open: true, Level: 3, WorkKeys: ["HA-4", "HA-7"]),
            "unfiled" => new ReadinessClimbDto("climbing", Open: true, Level: 3),
            "turn" => new ReadinessClimbDto("waiting", Open: true, Place: 2),
            "reason" => new ReadinessClimbDto("waiting", Open: true, Reason: "Level 3 needs shaping first: write a capability there."),
            // A cleared goal has none, and its climb's tickets are still said.
            "left" => new ReadinessClimbDto("at_rest", LeftOpen: ["HA-3", "HA-5"]),
            "ending" => new ReadinessClimbDto("at_rest", Open: true),
            _ => new ReadinessClimbDto("at_rest"),
        };
        var area = AnArea(1, 7, "Alerts", 2, "Concept") with { Climb = climb };
        var ladder = new ReadinessLadderDto(1, [], []);

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [area], Ladder = ladder }]);

        string[] expected = ["  HA Alerts  Level 2  Concept", "    nothing is written above Level 2"];
        Assert.Equal(line is null ? expected : [.. expected, "    " + line], lines);
    }

    [Fact]
    public void A_shaping_prints_after_the_goal_and_before_the_note_waiting_or_under_way_and_under_a_heading()
    {
        var waiting = AnArea(1, null, "Alerts", 4, "Works in the lab", note: "Soon.", noteBy: "ada", noteAt: Asked) with
        {
            Goal = new ReadinessGoalDto(5, "Works in a relevant setting", null, false, false, false, []),
            Shaping = new ReadinessShapingDto("waiting", 3, null, "ada", Asked),
        };
        var underWay = AnArea(2, 1, "Email", 0, "Not yet at level 1") with
        {
            Shaping = new ReadinessShapingDto("under_way", null, "HA-41", "a person", Asked),
        };
        var heading = AnArea(3, null, "Operations", null, null) with
        {
            Shaping = new ReadinessShapingDto("waiting", 1, null, "grace\nh", Asked),
        };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [waiting, underWay, heading] }]);

        Assert.Equal(
            [
                "HA Alerts  TRL 4  Works in the lab",
                "  nothing is written above TRL 4",
                "  goal TRL 5  Works in a relevant setting",
                "  shaping  waiting, third  asked by ada 13 Dec 2026",
                "  ada, 13 Dec 2026: Soon.",
                "  HA Email  TRL 0  Not yet at level 1",
                "    nothing is written above TRL 0",
                "    shaping  under way  HA-41  asked by a person 13 Dec 2026",
                "Operations",
                "  shaping  waiting, first  asked by grace h 13 Dec 2026",
            ],
            lines);
    }

    [Fact]
    public void An_areas_cost_prints_after_its_shaping_and_before_its_note_and_under_a_heading()
    {
        var cost = new ReadinessAreaCostDto(12.4m, 1, [new(3, 4.1m, 0), new(4, 8.1m, 1), new(null, 0.2m, 0)]);
        var area = AnArea(1, null, "Alerts", 4, "Works in the lab", note: "Soon.", noteBy: "ada", noteAt: Asked) with
        {
            Shaping = new ReadinessShapingDto("waiting", 3, null, "ada", Asked),
            Cost = cost,
        };
        var heading = AnArea(2, null, "Operations", null, null) with { Cost = new ReadinessAreaCostDto(0.5m, 0, [new(null, 0.5m, 0)]) };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [area, heading] }]);

        Assert.Equal(
            [
                "HA Alerts  TRL 4  Works in the lab",
                "  nothing is written above TRL 4",
                "  shaping  waiting, third  asked by ada 13 Dec 2026",
                "  cost $12.4: TRL 3 $4.1, TRL 4 $8.1, no level $0.2, 1 unpriced",
                "  ada, 13 Dec 2026: Soon.",
                "Operations",
                "  cost $0.5: no level $0.5",
            ],
            lines);
    }

    [Fact]
    public void An_area_nothing_has_cost_prints_no_cost_line()
    {
        var none = AnArea(1, null, "Alerts", 2, "Concept");
        var empty = AnArea(2, null, "Email", 2, "Concept") with { Cost = new ReadinessAreaCostDto(0, 0, []) };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [none, empty] }]);

        Assert.DoesNotContain(lines, l => l.Contains("cost"));
    }

    [Fact]
    public void An_area_with_only_unpriced_sessions_prints_them_after_a_zero_total()
    {
        var area = AnArea(1, null, "Alerts", 2, "Concept") with { Cost = new ReadinessAreaCostDto(0, 2, [new(null, 0, 2)]) };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [area] }]);

        Assert.Equal("  cost $0: no level $0, 2 unpriced", lines[^1]);
    }

    [Fact]
    public void A_project_prints_its_total_then_what_a_level_usually_costs_before_its_proposals()
    {
        var project = Hatch with
        {
            Areas = [AnArea(1, null, "Alerts", 2, "Concept")],
            Proposals = [AProposal(1, "one", 2, "Sketched")],
            Cost = new ReadinessCostDto(310.55m, 0),
            LevelCosts = [new(3, 4.1m, 5), new(4, 9.8m, 1)],
        };

        var lines = ReadinessCommand.Draw([project], levelCostDays: 90);

        Assert.Equal(
            [
                "HA cost $310.55, each issue once",
                "HA a level usually costs: TRL 3 $4.1 over 5 areas, TRL 4 $9.8 over 1 area, in the last 90 days",
            ],
            lines.Skip(2).Take(2));
        Assert.StartsWith("HA proposals", lines[^1]);

        var laddered = ReadinessCommand.Draw([project with { Ladder = new ReadinessLadderDto(1, [], []) }], levelCostDays: 90);
        Assert.Contains("HA a level usually costs: Level 3 $4.1 over 5 areas, Level 4 $9.8 over 1 area, in the last 90 days", laddered);
    }

    [Fact]
    public void A_project_prints_the_unpriced_sessions_in_its_total_and_leaves_out_what_it_has_not_got()
    {
        var areas = new[] { AnArea(1, null, "Alerts", 2, "Concept") };

        var unpriced = ReadinessCommand.Draw([Hatch with { Areas = areas, Cost = new ReadinessCostDto(1.5m, 2), LevelCosts = [] }]);
        var none = ReadinessCommand.Draw([Hatch with { Areas = areas, Cost = new ReadinessCostDto(0, 0), LevelCosts = [] }]);
        var costOnly = ReadinessCommand.Draw([Hatch with { Areas = areas, Cost = new ReadinessCostDto(1.5m, 0), LevelCosts = null }]);
        var noWindow = ReadinessCommand.Draw([Hatch with { Areas = areas, LevelCosts = [new(3, 4.1m, 1)] }]);

        Assert.Equal("HA cost $1.5, 2 unpriced, each issue once", unpriced[^1]);
        Assert.Equal(3, unpriced.Count);
        Assert.Equal(2, none.Count);
        Assert.Equal("HA cost $1.5, each issue once", Assert.Single(costOnly, l => l.Contains("cost")));
        Assert.Equal("HA a level usually costs: TRL 3 $4.1 over 1 area", noWindow[^1]);
    }

    [Fact]
    public async Task The_read_says_the_window_of_what_a_level_usually_costs()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ARead(Hatch with { Areas = [], LevelCosts = [new(3, 4.1m, 5)] }) with { LevelCostDays = 90 });

        Assert.Equal(0, await Readiness(h));

        Assert.Contains("HA a level usually costs: TRL 3 $4.1 over 5 areas, in the last 90 days", h.Said);
    }

    [Fact]
    public void A_project_starts_with_its_shaping_pace_where_asks_wait_or_the_limit_is_not_the_default()
    {
        static string First(ReadinessProjectShapingDto pace) =>
            ReadinessCommand.Draw([Hatch with { Areas = [], Shaping = pace }])[0];

        var next = new DateTimeOffset(2026, 12, 25, 13, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal("HA shaping  limit 5 a day  3 waiting  next may be filed after 2026-12-25 12:00 UTC", First(new(5, 3, next)));
        Assert.Equal("HA shaping  limit 5 a day  1 waiting", First(new(5, 1, null)));
        Assert.Equal("HA shaping  limit 2 a day  0 waiting", First(new(2, 0, null)));
        Assert.Equal("HA has no areas", First(new(5, 0, null)));
    }

    [Fact]
    public async Task Each_area_prints_its_level_and_what_stops_the_next_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ARead(Hatch));

        Assert.Equal(0, await Readiness(h));

        Assert.Equal(Block.ReplaceLineEndings("\n"), h.Said);
        Assert.Equal("", Assert.Single(h.Wire.To("GET", Route)).Query);
        Assert.Empty(h.Wire.To("GET", "/api/projects"));
    }

    private static ReadinessCapabilityDto ACapability(long id, int level, string name, bool draft) =>
        new(id, name, "", "", level, "not_checked", "not_started", false, null, null, null, null, [], Draft: draft);

    [Fact]
    public void Drafts_print_on_a_line_of_their_own_by_level_then_id()
    {
        var area = AnArea(1, null, "Alerts", 4, "Works in the lab") with
        {
            Capabilities =
            [
                ACapability(32, 9, "Quiet\nhours", draft: true),
                ACapability(33, 8, "Digest mail", draft: true),
                ACapability(30, 8, "Rate limits", draft: false),
                ACapability(31, 8, "Page the on-call", draft: true),
            ],
        };

        var lines = ReadinessCommand.Draw([Hatch with { Areas = [area] }]);

        Assert.Equal("  drafts: TRL 8 #31 Page the on-call; TRL 8 #33 Digest mail; TRL 9 #32 Quiet hours", lines[2]);
        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public void An_area_with_no_draft_prints_no_drafts_line()
    {
        var area = AnArea(1, null, "Alerts", 4, "Works in the lab") with { Capabilities = [ACapability(30, 8, "Rate limits", draft: false)] };

        Assert.DoesNotContain(ReadinessCommand.Draw([Hatch with { Areas = [area] }]), line => line.Contains("drafts"));
    }

    private static ReadinessGoalDto AGoal(
        int level, string name, DateOnly? by = null, bool met = false, bool past = false, bool nothing = false, params ReadinessGapDto[] gap) =>
        new(level, name, by, met, past, nothing, gap);

    private static string Drawn(ReadinessGoalDto goal, int level = 4, string levelName = "Works in the lab") =>
        string.Join("\n", ReadinessCommand.Draw([Hatch with { Areas = [AnArea(1, null, "Alerts", level, levelName) with { Goal = goal }] }]));

    [Fact]
    public void An_unmet_goal_prints_its_day_and_each_capability_in_the_gap()
    {
        var goal = AGoal(7, "Shown in operation", new DateOnly(2027, 6, 30),
            gap: [new ReadinessGapDto(12, "Rate limits", 6, "does_not_hold", "building"), new ReadinessGapDto(14, "Quiet\nhours", 7, "not_checked", "not_started")]);

        Assert.Equal(
            """
            HA Alerts  TRL 4  Works in the lab
              nothing is written above TRL 4
              goal TRL 7  Shown in operation  by 2027-06-30
                TRL 6  #12 does_not_hold building  Rate limits
                TRL 7  #14 not_checked not_started  Quiet hours
            """.ReplaceLineEndings("\n"),
            Drawn(goal));
    }

    [Fact]
    public void A_goal_past_its_date_says_so_and_nothing_written_gets_its_own_line()
    {
        var goal = AGoal(7, "Shown in operation", new DateOnly(2027, 6, 30), past: true, nothing: true,
            gap: [new ReadinessGapDto(12, "Rate limits", 6, "does_not_hold", "building")]);

        Assert.Equal(
            """
            HA Alerts  TRL 4  Works in the lab
              nothing is written above TRL 4
              goal TRL 7  Shown in operation  by 2027-06-30  past its date
                TRL 6  #12 does_not_hold building  Rate limits
                nothing is written at TRL 7 or above, so the goal cannot be met
            """.ReplaceLineEndings("\n"),
            Drawn(goal));
    }

    [Fact]
    public void A_met_goal_says_met_and_a_goal_with_no_day_leaves_out_by()
    {
        Assert.EndsWith("\n  goal TRL 4  Works in the lab  by 2027-06-30  met", Drawn(AGoal(4, "Works in the lab", new DateOnly(2027, 6, 30), met: true)));
        Assert.EndsWith("\n  goal TRL 6  Shown", Drawn(AGoal(6, "Shown")));
    }

    [Fact]
    public void A_goal_under_an_area_is_indented_with_it()
    {
        var child = AnArea(2, 1, "Email", 2, "Concept") with { Goal = AGoal(3, "Three", gap: [new ReadinessGapDto(9, "Quiet", 3, "not_checked", "planned")]) };

        Assert.Equal(
            "  HA Email  TRL 2  Concept\n    nothing is written above TRL 2\n    goal TRL 3  Three\n      TRL 3  #9 not_checked planned  Quiet",
            string.Join("\n", ReadinessCommand.Draw([Hatch with { Areas = [child] }])));
    }

    [Fact]
    public void A_laddered_project_says_Level_and_a_plain_one_in_the_same_draw_says_TRL()
    {
        var goal = AGoal(5, "Featured", nothing: true, gap: [new ReadinessGapDto(12, "Rate limits", 4, "does_not_hold", "building")]);
        var laddered = new ReadinessProjectDto(4, "PYC", "Pages",
        [
            AnArea(1, null, "Posts", 3, "Shipped", new ReadinessStopDto(4, "Listed",
                [new ReadinessBlockerDto(12, "Rate limits", "does_not_hold")])) with { Goal = goal },
            AnArea(2, null, "Feed", 9, "Proven in operation"),
            AnArea(3, null, "Search", 3, "Shipped"),
        ], new ReadinessLadderDto(1, [], []));
        var plain = Hatch with { Areas = [AnArea(1, null, "Alerts", 9, "Proven in operation") with { Goal = AGoal(9, "Proven in operation", met: true) }] };

        Assert.Equal(
            """
            PYC Posts  Level 3  Shipped
              next Level 4  Listed: #12 does_not_hold Rate limits
              goal Level 5  Featured
                Level 4  #12 does_not_hold building  Rate limits
                nothing is written at Level 5 or above, so the goal cannot be met
            PYC Feed  Level 9  Proven in operation
              at Level 9
            PYC Search  Level 3  Shipped
              nothing is written above Level 3
            HA Alerts  TRL 9  Proven in operation
              at TRL 9
              goal TRL 9  Proven in operation  met
            """.ReplaceLineEndings("\n"),
            string.Join("\n", ReadinessCommand.Draw([laddered, plain])));
    }

    [Fact]
    public async Task With_no_flag_every_project_is_printed_in_the_order_read()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ARead(
            Hatch with { Areas = [AnArea(1, null, "Alerts", 2, "Concept")] },
            new ReadinessProjectDto(4, "PYC", "Other", [])));

        Assert.Equal(0, await Readiness(h));

        Assert.Equal("HA Alerts  TRL 2  Concept\n  nothing is written above TRL 2\nPYC has no areas", h.Said);
    }

    [Fact]
    public async Task With_project_only_that_one_is_read()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", Route, ARead(Hatch));

        Assert.Equal(0, await Readiness(h, "--project", "ha"));

        Assert.Equal("?projectId=3", Assert.Single(h.Wire.To("GET", Route)).Query);
        Assert.Equal(Block.ReplaceLineEndings("\n"), h.Said);
    }

    [Fact]
    public async Task A_key_that_sees_no_project_is_told_so()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ARead());

        Assert.Equal(0, await Readiness(h));

        Assert.Equal("this key can see no project", h.Said);
    }

    [Theory]
    [InlineData("--project takes a key", "--project")]
    [InlineData("--project takes a key", "--project", " ")]
    [InlineData("there is no project NOPE", "--project", "NOPE")]
    [InlineData("--since takes a date or a time", "--since")]
    [InlineData("--since takes a date or a time", "--since", "lately")]
    [InlineData("readiness does not take \"list\"", "list")]
    public async Task A_bad_argument_is_refused_before_the_read(string said, params string[] args)
    {
        using var h = new CliHarness();
        WireProjects(h);

        Assert.Equal(1, await Readiness(h, args));

        Assert.Contains(said, h.Complained);
        Assert.Empty(h.Wire.To("GET", Route));
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public async Task Help_prints_the_usage(string flag)
    {
        using var h = new CliHarness();

        Assert.Equal(0, await Readiness(h, flag));

        Assert.Contains("hatch readiness --project", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task With_since_an_area_that_moved_says_what_it_stood_at()
    {
        using var h = new CliHarness();
        var moved = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        h.Wire.Json("GET", Route, ARead(Hatch with
        {
            Areas =
            [
                AnArea(1, null, "Alerts", 5, "Works in a relevant setting") with { LevelThen = 4, MovedAt = moved },
                AnArea(2, null, "Email", 5, "Works in a relevant setting") with { LevelThen = 5 },
                AnArea(3, null, "Operations", null, null),
            ],
        }));

        Assert.Equal(0, await Readiness(h, "--since", "2026-12-01"));

        Assert.Equal("?since=2026-12-01T00%3A00%3A00.0000000%2B00%3A00", Assert.Single(h.Wire.To("GET", Route)).Query);
        Assert.Contains("HA Alerts  TRL 5  Works in a relevant setting  from 4\n", h.Said + "\n");
        Assert.DoesNotContain("HA Email  TRL 5  Works in a relevant setting  from", h.Said);
        Assert.DoesNotContain("Operations  from", h.Said);
    }

    [Fact]
    public async Task With_both_flags_both_are_sent()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", Route, ARead(Hatch));

        Assert.Equal(0, await Readiness(h, "--since", "2026-12-01T09:30:00Z", "--project", "HA"));

        Assert.Equal("?projectId=3&since=2026-12-01T09%3A30%3A00.0000000%2B00%3A00", Assert.Single(h.Wire.To("GET", Route)).Query);
    }

    [Fact]
    public void Without_since_a_moved_area_is_drawn_as_it_always_was()
    {
        var lines = ReadinessCommand.Draw(
        [
            new ReadinessProjectDto(3, "HA", "Hatch",
            [
                AnArea(1, null, "Alerts", 5, "Works in a relevant setting") with { LevelThen = 4, MovedAt = DateTimeOffset.UnixEpoch },
            ]),
        ]);

        Assert.Equal("HA Alerts  TRL 5  Works in a relevant setting", lines[0]);
    }

    [Fact]
    public void Draw_folds_a_name_onto_its_line()
    {
        var lines = ReadinessCommand.Draw(
        [
            new ReadinessProjectDto(3, "HA", "Hatch",
            [
                AnArea(1, null, "Two\nwords", null, null),
                AnArea(2, 1, "Email\r\nalerts", 0, "Not yet at level 1", new ReadinessStopDto(1, "Basic principles",
                    [new ReadinessBlockerDto(7, "Two\nlines", "cannot_tell")])),
            ]),
        ]);

        Assert.Equal(
            [
                "Two words",
                "  HA Email alerts  TRL 0  Not yet at level 1",
                "    next TRL 1  Basic principles: #7 cannot_tell Two lines",
            ],
            lines);
    }

    [Fact]
    public void AnAreaStoppedAfterAGap_PrintsTheLevelItStopsAt_AsGiven()
    {
        var lines = ReadinessCommand.Draw(
        [
            new ReadinessProjectDto(3, "HA", "Hatch",
            [
                AnArea(1, null, "Billing", 4, "Prototype", new ReadinessStopDto(9, "Operations",
                    [new ReadinessBlockerDto(7, "Draft", "not_checked")])),
            ]),
        ]);

        Assert.Contains("  next TRL 9  Operations: #7 not_checked Draft", lines);
    }
}
