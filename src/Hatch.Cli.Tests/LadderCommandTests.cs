using System.Net;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary><c>ladder</c>: print a project's ladder, propose a change to it, list the proposals.</summary>
public sealed class LadderCommandTests : IDisposable
{
    private const string LadderRoute = "/api/projects/4/ladder";
    private const string ProposalsRoute = "/api/projects/4/ladder/proposals";
    private const string Yaml = "stages:\n  concept: Idea\nlevels:\n  3:\n    name: Works\n";

    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-ladder-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static ProjectDto AProject(int id, string key) =>
        new(id, key, key, 0, DateTimeOffset.UtcNow, null, null, [], null, [], false, false);

    private static void WireProjects(CliHarness h, params ProjectDto[] projects) =>
        h.Wire.Json("GET", "/api/projects", projects.Length == 0 ? new List<ProjectDto> { AProject(4, "PYC") } : projects.ToList());

    private static ProjectLadderDto ALadder(int version = 3) =>
        new(version,
            new Dictionary<string, string> { ["concept"] = "Idea" },
            new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Works") },
            Yaml, new DateTimeOffset(2026, 12, 13, 23, 30, 0, TimeSpan.Zero), "ada");

    private static LadderProposalDto AProposal(
        long id, string state, bool outOfDate = false, string? issue = "PYC-2590", string reason = "Name the stages") =>
        new(id, 4, reason, issue, null, "ada", state, new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero),
            null, null, 3, outOfDate, new LadderDto(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>()),
            Yaml, null, null);

    private static Task<int> Ladder(CliHarness h, params string[] args) =>
        new LadderCommand(h.Cli).RunAsync(args, default);

    private string AFile(string text)
    {
        var path = Path.Combine(_temp, "ladder.yaml");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public async Task The_bare_form_prints_who_changed_it_and_then_the_yaml()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder());

        Assert.Equal(0, await Ladder(h, "--project", "PYC"));

        // The sentence is on standard error, so `> ladder.yaml` holds the YAML alone.
        Assert.Equal("PYC ladder, version 3, last changed by ada on 13 Dec 2026", h.Complained);
        Assert.Equal(Yaml.TrimEnd('\n'), h.Said);
    }

    [Fact]
    public async Task A_project_with_no_ladder_reads_the_house_scale()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, new ProjectLadderDto(0, new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>(), "", null, null));

        Assert.Equal(0, await Ladder(h, "--project", "PYC"));

        Assert.Equal("PYC has no ladder, and reads the house scale", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Fact]
    public async Task A_ladder_an_owner_cleared_reads_the_house_scale_too()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, new ProjectLadderDto(5, new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>(), "", DateTimeOffset.UnixEpoch, "ada"));

        Assert.Equal(0, await Ladder(h));

        Assert.Equal("PYC has no ladder, and reads the house scale", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Fact]
    public async Task With_two_projects_and_no_flag_it_asks_for_one()
    {
        using var h = new CliHarness();
        WireProjects(h, AProject(3, "HA"), AProject(4, "PYC"));

        Assert.Equal(1, await Ladder(h));

        Assert.Contains("pass --project KEY (HA, PYC)", h.Complained);
        Assert.Empty(h.Wire.To("GET", LadderRoute));
    }

    [Fact]
    public async Task A_proposal_from_a_file_sends_the_yaml_the_reason_the_ticket_and_the_version_read()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder(3));
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.Created, JsonSerializer.Serialize(AProposal(12, "pending"), Fixtures.Json));

        var code = await Ladder(h, "propose", "--project", "PYC", "--reason", "Name the stages", "--issue", "PYC-2590", AFile(Yaml));

        Assert.Equal(0, code);
        Assert.Equal("proposal 12 filed on PYC; an owner approves or rejects it in the project dialog", h.Said);
        var sent = Assert.Single(h.Wire.To("POST", ProposalsRoute)).Read<LadderProposalRequest>();
        Assert.Equal(new LadderProposalRequest("Name the stages", "PYC-2590", 3, null, null, Yaml), sent);
    }

    [Fact]
    public async Task A_proposal_from_standard_input_sends_what_was_piped()
    {
        using var h = new CliHarness(replies: ["stages:", "  concept: Idea"]);
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder(7));
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.Created, JsonSerializer.Serialize(AProposal(13, "pending"), Fixtures.Json));

        Assert.Equal(0, await Ladder(h, "propose", "--reason", "From a pipe", "-"));

        var sent = Assert.Single(h.Wire.To("POST", ProposalsRoute)).Read<LadderProposalRequest>();
        Assert.Equal("stages:\n  concept: Idea", sent.Yaml);
        Assert.Equal(7, sent.BasedOn);
        Assert.Null(sent.IssueKey);
    }

    [Fact]
    public async Task A_curly_quote_and_an_en_dash_arrive_as_written()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder());
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.Created, JsonSerializer.Serialize(AProposal(12, "pending"), Fixtures.Json));
        var text = "levels:\n  3:\n    brief: \u201CQuoted\u201D \u2013 and dashed\n";

        Assert.Equal(0, await Ladder(h, "propose", "--reason", "Words", AFile(text)));

        Assert.Equal(text, Assert.Single(h.Wire.To("POST", ProposalsRoute)).Read<LadderProposalRequest>().Yaml);
    }

    [Fact]
    public async Task A_400_with_two_faults_prints_both_and_exits_non_zero()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder());
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.BadRequest, """{"faults":["level 3 has no name","level 4 files an unknown thing"]}""");

        Assert.Equal(1, await Ladder(h, "propose", "--reason", "Why", AFile(Yaml)));

        Assert.Equal("hatch: level 3 has no name\nhatch: level 4 files an unknown thing", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Fact]
    public async Task A_bare_400_prints_its_sentence()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder());
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.BadRequest, "\"it changes nothing - the ladder already reads this way\"");

        Assert.Equal(1, await Ladder(h, "propose", "--reason", "Why", AFile(Yaml)));

        Assert.Equal("hatch: it changes nothing - the ladder already reads this way", h.Complained);
    }

    [Fact]
    public async Task A_409_says_the_ladder_changed_and_to_read_it_again()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", LadderRoute, ALadder());
        h.Wire.Reply("POST", ProposalsRoute, HttpStatusCode.Conflict, "\"stale\"");

        Assert.Equal(1, await Ladder(h, "propose", "--reason", "Why", AFile(Yaml)));

        Assert.Equal("hatch: the ladder changed while it was being proposed - read it again with hatch ladder", h.Complained);
    }

    [Fact]
    public async Task Without_a_reason_or_a_file_nothing_is_sent()
    {
        using var h = new CliHarness();
        WireProjects(h);

        Assert.Equal(1, await Ladder(h, "propose", AFile(Yaml)));
        Assert.Contains("a proposal needs --reason", h.Complained);

        Assert.Equal(1, await Ladder(h, "propose", "--reason", "Why"));
        Assert.Contains("a proposal needs a file", h.Complained);

        Assert.Empty(h.Wire.To("POST", ProposalsRoute));
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_said_and_nothing_is_sent()
    {
        using var h = new CliHarness();
        WireProjects(h);

        Assert.Equal(1, await Ladder(h, "propose", "--reason", "Why", Path.Combine(_temp, "missing.yaml")));

        Assert.Contains("hatch: the ladder could not be read - ", h.Complained);
        Assert.Empty(h.Wire.To("POST", ProposalsRoute));
    }

    [Fact]
    public async Task Proposals_list_each_with_its_state_whether_it_is_out_of_date_and_its_reason()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", ProposalsRoute, new List<LadderProposalDto>
        {
            AProposal(12, "pending", outOfDate: true, reason: "Name\nthe stages"),
            AProposal(13, "pending", issue: null),
        });

        Assert.Equal(0, await Ladder(h, "proposals", "--project", "PYC"));

        Assert.Equal(
            "#12  pending  out of date  ada  2026-12-23  PYC-2590  Name the stages\n#13  pending  ada  2026-12-23  -  Name the stages",
            h.Said);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("all")]
    public async Task Proposals_ask_for_the_state_named(string state)
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", ProposalsRoute, new List<LadderProposalDto> { AProposal(12, state == "all" ? "approved" : state) });

        Assert.Equal(0, await Ladder(h, "proposals", "--state", state));

        Assert.Equal($"?state={state}", Assert.Single(h.Wire.To("GET", ProposalsRoute)).Query);
        Assert.StartsWith("#12  ", h.Said);
    }

    [Fact]
    public async Task No_proposals_says_which_state_there_are_none_in()
    {
        using var h = new CliHarness();
        WireProjects(h);
        h.Wire.Json("GET", ProposalsRoute, new List<LadderProposalDto>());

        Assert.Equal(0, await Ladder(h, "proposals"));

        Assert.Equal("PYC has no pending ladder proposals", h.Said);
    }

    [Fact]
    public async Task A_state_that_is_not_one_is_refused_before_anything_is_asked()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Ladder(h, "proposals", "--state", "stale"));

        Assert.Contains("--state is pending, approved, rejected or all", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Help_names_the_three_forms_and_no_write()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await Ladder(h, "-h"));

        Assert.Contains("hatch ladder propose", h.Said);
        Assert.Contains("hatch ladder proposals", h.Said);
        Assert.Contains("An owner writes a ladder and approves or rejects a proposal in the browser", h.Said);
        Assert.DoesNotContain("--yes", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}
