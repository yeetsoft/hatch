using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>work</c>: what it claims, what it refuses, and the one door every way out
/// of it goes through.
/// </summary>
public sealed class WorkCommandTests
{
    private const string Queue = "/api/work/queue";

    /// <summary>The one read the start-up check of the forge makes, quietly, to learn each repository's identity. It reads no work and claims nothing.</summary>
    private const string ProjectsRead = "/api/projects";

    /// <summary>Everything an increment reads and writes after the session ends.</summary>
    private static void Bookkeeping(Harness h, string key)
    {
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_dry_run_claims_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        var code = await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default);

        Assert.Equal(0, code);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.Contains("/claim", StringComparison.Ordinal)));
        Assert.Empty(h.Sessions.Spawned);

        // It is a prompt and a print, and the prompt is the whole of it.
        Assert.Contains(h.Say.Said, l => l.Contains("## The ticket", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.StartsWith("# AER-1 In Progress -> In Review", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_dry_run_names_its_runner_on_the_next_read()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default);

        Assert.Contains(
            "runner=test%3A%2Fcheckout",
            h.Wire.To("GET", "/api/work/next").Single().Query,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_idle_report_names_its_runner_on_the_queue_it_rereads()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());

        await h.Runtime.Idle().ReportAsync(null, null, 0, default);

        Assert.Contains("runner=test%3A%2Fcheckout", h.Wire.To("GET", Queue).Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_one_off_heartbeat_carries_the_machine()
    {
        var machine = new MachineFacts("linux", "x64", "2.1.5", true, "runner", DateTimeOffset.UnixEpoch, "ghcr.io/o/r:1", 24L << 30, 2, "cuda");
        using var h = new Harness(machine: machine);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0]
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(machine.Os, beat.Os);
        Assert.Equal(machine.Arch, beat.Arch);
        Assert.Equal(machine.AgentVersion, beat.AgentVersion);
        Assert.Equal(machine.Container, beat.Container);
        Assert.Equal(machine.Username, beat.Username);
        Assert.Equal(machine.ProcessStartedAt, beat.ProcessStartedAt);
        Assert.Equal(machine.Image, beat.Image);
        Assert.Equal(machine.AcceleratorMemoryBytes, beat.AcceleratorMemoryBytes);
        Assert.Equal(machine.AcceleratorDeviceCount, beat.AcceleratorDeviceCount);
        Assert.Equal(machine.AcceleratorBackend, beat.AcceleratorBackend);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_one_off_heartbeat_and_the_named_read_carry_the_tags(bool tagged)
    {
        string[] tags = tagged ? ["gpu", "linux"] : [];
        using var h = new Harness(tags: tags);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0]
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.Tags);

        var call = h.Wire.To("GET", "/api/work/AER-1")[0];
        Assert.Contains("remote=", call.Query);
        if (tagged)
        {
            Assert.Contains("tag=gpu", call.Query);
            Assert.Contains("tag=linux", call.Query);
        }
        else
        {
            Assert.DoesNotContain("tag=", call.Query);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_one_off_heartbeat_carries_has(bool has)
    {
        string[] dependencies = has ? ["dotnet@10.0.100", "pwsh"] : [];
        using var h = new Harness();
        var runtime = h.Runtime with { Has = dependencies };
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0]
            .Read<RunnerHeartbeatRequest>();
        Assert.NotNull(beat.Has);
        Assert.Equal(dependencies, beat.Has);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_next_read_carries_the_tags(bool tagged)
    {
        using var h = new Harness(tags: tagged ? ["gpu", "c++"] : null);
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        var call = h.Wire.To("GET", "/api/work/next")[0];
        Assert.Contains("remote=", call.Query);
        if (tagged)
        {
            Assert.Contains("tag=gpu", call.Query);
            Assert.Contains($"tag={Uri.EscapeDataString("c++")}", call.Query);
        }
        else
        {
            Assert.DoesNotContain("tag=", call.Query);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_one_off_heartbeat_and_the_named_read_carry_the_dangerous_refusal(bool refuses)
    {
        using var h = new Harness(refusesDangerous: refuses);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0]
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(refuses, beat.RefusesDangerous);

        var call = h.Wire.To("GET", "/api/work/AER-1")[0];
        if (refuses) Assert.Contains("dangerous=false", call.Query);
        else Assert.DoesNotContain("dangerous=", call.Query);
    }

    [Theory]
    [InlineData(Signing.Works, null, "signing=works")]
    [InlineData(Signing.Off, null, "signing=off")]
    [InlineData(Signing.Fails, "no secret key & more", "signing=fails&signingWhy=no%20secret%20key%20%26%20more")]
    public async Task The_named_read_carries_what_this_machine_signs_asked_before_the_read(Signing state, string? why, string expected)
    {
        using var h = new Harness();
        h.CanSign = new SigningCheck(state, why);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        // The board reads the answer afresh at each read, so it is there only if the probe came first.
        var call = h.Wire.To("GET", "/api/work/AER-1")[0];
        Assert.Contains(expected, call.Query);
        if (state != Signing.Fails) Assert.DoesNotContain("signingWhy=", call.Query);
    }

    [Fact]
    public async Task A_named_dry_run_asks_before_it_reads()
    {
        using var h = new Harness();
        h.CanSign = new SigningCheck(Signing.Works);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        Assert.NotEmpty(h.SigningAsked);
        Assert.Contains("signing=works", h.Wire.To("GET", "/api/work/AER-1")[0].Query);
    }

    [Fact]
    public async Task A_dry_run_on_a_trunk_landing_project_prints_the_readme_paragraph()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", landing: Landings.Trunk));
        h.Workspace.EntryFor[h.Root] = new BranchEntry
        {
            Path = h.Root, Kind = BranchKind.None, Cut = "aer-1-x", Trunk = "main", TrunkLanding = true, AsksReadme = true,
        };

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var prompt = string.Join('\n', h.Say.Said);
        Assert.Contains("hatch readme --file", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unnamed_dry_run_asks_before_it_reads_the_next_issue()
    {
        using var h = new Harness();
        h.CanSign = new SigningCheck(Signing.Fails, "no agent");
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.NotEmpty(h.SigningAsked);
        Assert.Contains("signing=fails&signingWhy=no%20agent", h.Wire.To("GET", "/api/work/next")[0].Query);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_next_read_carries_the_dangerous_refusal(bool refuses)
    {
        using var h = new Harness(refusesDangerous: refuses);
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        var call = h.Wire.To("GET", "/api/work/next")[0];
        if (refuses) Assert.Contains("dangerous=false", call.Query);
        else Assert.DoesNotContain("dangerous=", call.Query);
    }

    [Fact]
    public async Task The_next_read_carries_the_projects_and_no_heartbeat_does()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(
            0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run", "--project", "FIL", "--project", "aer"], default));

        var query = h.Wire.To("GET", "/api/work/next")[0].Query;
        Assert.Contains("project=FIL", query);
        Assert.Contains("project=AER", query);
        Assert.DoesNotContain(
            h.Wire.Calls.Where(c => c.Path == "/api/runners/sessions"),
            c => c.Read<RunnerHeartbeatRequest>().Projects is not null);
    }

    [Fact]
    public async Task A_one_off_run_bound_to_a_project_never_writes_it_to_the_runner_row()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-9") });
        h.Wire.Reply("POST", "/api/issues/AER-9/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Json("GET", "/api/work/AER-9", Fixtures.Work("AER-9"));
        h.Wire.Reply("POST", "/api/issues/AER-9/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-9");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--project", "FIL"], default));

        Assert.Contains("project=FIL", h.Wire.To("GET", Queue)[0].Query);
        var beats = h.Wire.Calls.Where(c => c.Path == "/api/runners/sessions").ToList();
        Assert.NotEmpty(beats);
        Assert.All(beats, c => Assert.Null(c.Read<RunnerHeartbeatRequest>().Projects));
    }

    [Fact]
    public async Task A_one_off_run_s_beat_carries_this_machine_and_no_totals()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-9") });
        h.Wire.Reply("POST", "/api/issues/AER-9/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Json("GET", "/api/work/AER-9", Fixtures.Work("AER-9"));
        h.Wire.Reply("POST", "/api/issues/AER-9/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-9");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync([], default));

        var beats = h.Wire.Calls.Where(c => c.Path == "/api/runners/sessions").ToList();
        Assert.NotEmpty(beats);
        Assert.All(beats, c =>
        {
            var beat = c.Read<RunnerHeartbeatRequest>();
            Assert.Equal(Checkout.Host(), beat.Host);
            Assert.Null(beat.Runs);
            Assert.Null(beat.Spent);
        });
    }

    [Theory]
    [InlineData("fil1x9z")]
    [InlineData("")]
    public async Task A_malformed_project_is_refused_before_anything_is_sent(string bad)
    {
        using var h = new Harness();

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["--dry-run", "--project", bad], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("names a project, like AER", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_project_flag_survives_the_board_being_rebuilt_for_a_repo_override()
    {
        using var h = new Harness();
        var tree = Tree(h, "bound", "https://example.test/bound.git");
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(
            0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run", "--repo", tree, "--project", "FIL"], default));

        Assert.Contains("project=FIL", h.Wire.To("GET", "/api/work/next")[0].Query);
    }

    [Fact]
    public async Task A_dry_run_on_a_hop_prints_no_prompt()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1", hop: true));

        var code = await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default);

        Assert.Equal(0, code);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.Contains("/claim", StringComparison.Ordinal)));
        Assert.Empty(h.Sessions.Spawned);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("## The ticket", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.StartsWith("# AER-1 In Progress -> In Review", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("express: carried across with no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_dry_run_on_an_epic_hop_names_the_epic_kind()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1", hop: true, hopKind: HopKinds.Epic));

        var code = await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default);

        Assert.Equal(0, code);
        Assert.Contains(h.Say.Said, l => l.Contains("epic: carried across with no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_dry_run_on_an_under_hop_names_the_epic()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/next",
            Fixtures.Work("AER-1", hop: true, hopKind: HopKinds.Under, hopUnder: "HA-86"));

        var code = await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default);

        Assert.Equal(0, code);
        Assert.Contains(h.Say.Said, l => l.Contains("under HA-86: carried across with no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_named_hop_exits_0_takes_no_claim_and_spawns_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", hop: true));
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        var code = await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default);

        Assert.Equal(0, code);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Single(h.Wire.To("POST", "/api/work/AER-1/hop"));
        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("express, no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_named_hop_under_a_running_epic_names_it()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", hop: true, hopKind: HopKinds.Under, hopUnder: "HA-86"));
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        var code = await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default);

        Assert.Equal(0, code);
        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("under HA-86, no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_no_key_a_hop_exits_0_takes_no_claim_and_spawns_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-9", hop: true) });
        h.Wire.Json("POST", "/api/work/AER-9/hop", Fixtures.Issue("AER-9"));

        var code = await new WorkCommand(h.Runtime).RunAsync([], default);

        Assert.Equal(0, code);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Single(h.Wire.To("POST", "/api/work/AER-9/hop"));
    }

    [Fact]
    public async Task A_ticket_another_runner_holds_refuses_and_spawns_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", blocked: "hatch is working this from other:/tree, last heard from 8 seconds ago"));

        var code = await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default);

        Assert.Equal(2, code);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Complained, l => l.Contains("other:/tree", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_blocked_ticket_prints_the_question_it_is_blocked_by()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1", blocked: "a question is open here",
            questions: [Fixtures.Question(7, body: "Which way?")]));

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("Which way?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_ticket_folded_for_its_tag_prints_the_servers_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        const string sentence = "AER-7 is worked only by a runner advertising macos and xcode - this runner advertises linux";
        h.Wire.Json("GET", "/api/work/AER-7", Fixtures.Work("AER-7", blocked: sentence));

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync(["AER-7"], default));

        Assert.Contains(h.Say.Complained, l => l == $"hatch: AER-7 - {sentence}");
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_race_between_the_read_and_the_take_is_reported_and_nothing_is_spawned()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.Conflict,
            "\"hatch is working this from other:/tree, last heard from just now\"");

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Complained, l => l.Contains("other:/tree", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_named_tickets_primary_matching_no_checkout_here_refuses_before_it_claims()
    {
        using var h = new Harness();
        var repos = new[] { Fixtures.Repository("https://example.test/elsewhere.git", primary: true, matchedRemote: null) };
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1", repositories: repos,
            blocked: "bound to https://example.test/elsewhere.git, and this runner has no checkout of it"));

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Complained, l => l.Contains(
            "bound to https://example.test/elsewhere.git, and this runner has no checkout of it", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(
            "run it inside a checkout of https://example.test/elsewhere.git, name one with --repo, or give a --workspace to clone into",
            StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("changed under us", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_server_that_says_clear_with_an_unmatched_primary_is_a_real_race()
    {
        using var h = new Harness();
        var repos = new[] { Fixtures.Repository("https://example.test/elsewhere.git", primary: true, matchedRemote: null) };
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: repos));

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Complained, l => l.Contains("changed under us", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_named_ticket_is_claimed_before_it_is_spawned_at_and_released_after()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var order = h.Wire.Calls.Select(c => c.Route).ToList();
        var claimed = order.IndexOf("POST /api/issues/AER-1/claim");
        var released = order.IndexOf("DELETE /api/issues/AER-1/claim");

        Assert.True(claimed >= 0, "the ticket was claimed");
        Assert.True(released > claimed, "the claim was let go of after it was taken");
        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));

        // The matched playbook is read before the claim is taken (see
        // WorkCommand.cs), so the take names it - HA-553.
        Assert.Equal(1, h.Wire.To("POST", "/api/issues/AER-1/claim")[0].Read<ClaimRequest>().PlaybookId);
    }

    /// <summary>The playbook's limit reaches the spawned session, the same as any other dispatch - HA-453.</summary>
    [Fact]
    public async Task A_spawned_session_carries_the_playbooks_denied_tools()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/AER-1",
            Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash", "WebFetch"]) });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Equal(["Bash", "WebFetch"], Assert.Single(h.Sessions.Spawned).DeniedTools);
    }

    /// <summary>
    /// A playbook that denies nothing leaves the spawned session's own argv
    /// untouched, same as before this field existed - HA-453.
    /// </summary>
    [Fact]
    public async Task A_spawned_session_carries_no_denied_tools_when_the_playbook_names_none()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(Assert.Single(h.Sessions.Spawned).DeniedTools);
    }

    // ---- A stalled local attempt steps off the ticket (HA-2412) ----

    private static void LocalNamedTicket(Harness h, string level)
    {
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", model: "qwen3-coder", modelIsLocal: true, localModel: level));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        h.Wire.Json("PUT", "/api/issues/AER-1/omitted-runners/" + Uri.EscapeDataString(h.Runtime.RunnerName), Fixtures.Issue("AER-1"));
        Bookkeeping(h, "AER-1");
    }

    private static IReadOnlyList<Call> Omissions(Harness h) =>
        h.Wire.Calls.Where(c => c.Method == "PUT" && c.Path.Contains("/omitted-runners/", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task A_stalled_local_attempt_under_prefer_steps_off_through_hatch_work_too()
    {
        using var h = new Harness();
        LocalNamedTicket(h, LocalModelLevels.PreferName);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var omitted = Assert.Single(Omissions(h));
        Assert.Contains("qwen3-coder", omitted.Body, StringComparison.Ordinal);
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("This attempt ran locally on qwen3-coder.", comment.Body, StringComparison.Ordinal);
        Assert.Contains("has stepped off this ticket", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stalled_local_attempt_under_require_stays_on_the_ticket_through_hatch_work()
    {
        using var h = new Harness();
        LocalNamedTicket(h, LocalModelLevels.RequireName);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(Omissions(h));
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.DoesNotContain("stepped off", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_model_flag_is_not_the_local_model_and_steps_nothing_off()
    {
        using var h = new Harness();
        LocalNamedTicket(h, LocalModelLevels.PreferName);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--model", "sonnet"], default));

        Assert.Empty(Omissions(h));
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.DoesNotContain("stepped off", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_fails_still_gives_the_ticket_back()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        Bookkeeping(h, "AER-1");

        h.Sessions.Behaviour = (_, _, _) => throw new InvalidOperationException("the CLI fell over");

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("the CLI fell over", comment.Body);
        Assert.Contains("hatch: AER-1", h.Say.Complained.Last());
    }

    /// <summary>
    /// HA-169: a preemption reaches <c>hatch work</c> too, and not only the
    /// loop - the board can preempt any live claim. Mirrors
    /// <c>LifecycleTests.A_preemption_pushes_the_branch_and_writes_one_comment_instead_of_the_tidy_one</c>,
    /// proving the fix to <c>WorkCommand.cs</c>'s own <c>LeaveAsync</c> call
    /// site actually exercises the push and the one comment.
    /// </summary>
    [Fact]
    public async Task A_preemption_pushes_and_writes_one_comment_through_hatch_work_too()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK,
            Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        Bookkeeping(h, "AER-1");

        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Contains(h.Workspace.Calls, c => c.StartsWith("push ", StringComparison.Ordinal));

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments);
        Assert.Contains("preempted by [AER-9](https://hatch.example/issues/AER-9) - Trunk is down", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(comments, c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal));
    }

    /// <summary>The nothing-to-push mirror, the same reason the loop's own test has one.</summary>
    [Fact]
    public async Task A_preemption_with_nothing_to_push_still_writes_one_comment_through_hatch_work()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK,
            Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        Bookkeeping(h, "AER-1");

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var comment = Assert.Single(
            h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()));
        Assert.Contains("nothing to push", comment.Body, StringComparison.Ordinal);
    }

    /// <summary>
    /// HA-1990's mirror of <see cref="A_preemption_pushes_and_writes_one_comment_through_hatch_work_too"/> -
    /// a model refusal takes the same push-then-one-comment path through
    /// <c>hatch work</c> too. Nothing to assert about narrowing: this door
    /// has no beat, and never calls <see cref="ModelNarrowing.Narrow"/>.
    /// </summary>
    [Fact]
    public async Task A_model_refusal_pushes_and_writes_one_comment_through_hatch_work_too()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(model: "fable") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        Bookkeeping(h, "AER-1");

        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, null) } };
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        Assert.Contains(h.Workspace.Calls, c => c.StartsWith("push ", StringComparison.Ordinal));

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments);
        Assert.Contains("fable", comment.Body, StringComparison.Ordinal);
        Assert.Contains("no longer offers", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.Contains("fake-agent --resume fake-session-1", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(comments, c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_no_CLI_to_spawn_it_refuses_before_it_reads_the_board()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Sessions.Missing = "hatch: no claude CLI on PATH.";

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("no claude CLI on PATH", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);

        // Nothing was read and nothing was claimed - an increment that cannot
        // start should not take a ticket off the board to find that out.
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path != ProjectsRead);
    }

    [Fact]
    public async Task An_unknown_agent_refuses_before_it_reads_the_board()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));

        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Agent = "nope" } };

        Assert.Equal(1, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("nope", StringComparison.Ordinal) && l.Contains("grok", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    /// <summary>The id resolves to the Grok adapter, dry run or not - --dry-run never asks CanSpawn anything, claude included.</summary>
    [Fact]
    public async Task A_dry_run_with_agent_grok_names_the_grok_adapter()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--agent", "grok", "--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# agent grok");
    }

    /// <summary>
    /// HA-917's acceptance scenario, run for real rather than dry: a setting read
    /// from the lowest layer, an id resolved to the Grok adapter, and the board
    /// left untouched - all before any claim is taken.
    /// </summary>
    [Fact]
    public async Task Agent_grok_with_no_CLI_installed_refuses_before_it_reads_the_board()
    {
        using var h = new Harness();
        var missing = Path.Combine(h.Temp, "nowhere", "grok");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { GrokBin = missing } };

        Assert.Equal(1, await new WorkCommand(runtime).RunAsync(["--agent", "grok", "AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains($"HATCH_GROK_BIN is not there: {missing}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path != ProjectsRead);
    }

    /// <summary>
    /// The same refusal for the third agent: the id resolves to the Codex
    /// adapter, which says its own binary is not there, and the board is never
    /// read. The "no codex CLI on PATH" sentence depends on the machine's
    /// <c>PATH</c>, so <c>CodexAdapterTests</c> pins it instead.
    /// </summary>
    [Fact]
    public async Task Agent_codex_with_no_CLI_installed_refuses_before_it_reads_the_board()
    {
        using var h = new Harness();
        var missing = Path.Combine(h.Temp, "nowhere", "codex");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { CodexBin = missing } };

        Assert.Equal(1, await new WorkCommand(runtime).RunAsync(["--agent", "codex", "AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains($"HATCH_CODEX_BIN is not there: {missing}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path != ProjectsRead);
    }

    /// <summary>Ollama has no binary setting of its own - it spawns through the same codex harness, so the missing-CodexBin refusal is the one it hits.</summary>
    [Fact]
    public async Task Agent_ollama_with_no_CLI_installed_refuses_before_it_reads_the_board()
    {
        using var h = new Harness();
        var missing = Path.Combine(h.Temp, "nowhere", "codex");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { CodexBin = missing } };

        Assert.Equal(1, await new WorkCommand(runtime).RunAsync(["--agent", "ollama", "AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains($"HATCH_CODEX_BIN is not there: {missing}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path != ProjectsRead);
    }

    [Fact]
    public async Task A_dry_run_prints_its_prompt_with_no_CLI_installed()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));
        h.Sessions.Missing = "hatch: no claude CLI on PATH.";

        // It spawns nothing, so it never asks. A machine with no CLI on it can
        // still read what one would have been told.
        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("## The ticket", StringComparison.Ordinal));
        Assert.Empty(h.Say.Complained);
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task An_interrupt_lets_go_of_the_ticket_before_it_exits()
    {
        using var h = new Harness();
        using var interrupting = new CancellationTokenSource();

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var running = new WorkCommand(h.Runtime).RunAsync(["AER-1"], interrupting.Token);
        await h.Sessions.StartedWithin();

        // Ctrl-C. The token is cancelled, the session is killed, and the release
        // happens on the way out of the block the claim was taken in.
        await interrupting.CancelAsync();
        await running;

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task An_attached_session_holds_the_lease_for_as_long_as_it_runs()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["-i", "AER-1"], default));

        Assert.Single(h.Sessions.Attached);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    /// <summary>
    /// An attached session (`work &lt;key&gt; -i`) carries the same limit a
    /// spawned one does - the criterion the original pass at this ticket
    /// missed - HA-453.
    /// </summary>
    [Fact]
    public async Task An_attached_session_carries_the_playbooks_denied_tools_and_prints_them()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/AER-1",
            Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash", "WebFetch"]) });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["-i", "AER-1"], default));

        Assert.Equal(["Bash", "WebFetch"], Assert.Single(h.Sessions.Attached).DeniedTools);
        Assert.Contains(h.Say.Said, l => l == "hatch:   tools: denied Bash, WebFetch");
    }

    [Fact]
    public async Task An_attached_session_with_no_denied_tools_carries_none_and_prints_all()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["-i", "AER-1"], default));

        Assert.Empty(Assert.Single(h.Sessions.Attached).DeniedTools);
        Assert.Contains(h.Say.Said, l => l == "hatch:   tools: all");
    }

    [Fact]
    public async Task A_dry_run_prints_the_playbooks_denied_tools()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/next",
            Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash", "WebFetch"]) });

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# tools: denied Bash, WebFetch");
    }

    [Fact]
    public async Task A_dry_run_prints_the_checks_pass_fail_destinations()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/next",
            Fixtures.Work("AER-1", isCheck: true, failStatusName: "To Do"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# check: pass -> In Review, fail -> To Do");
    }

    [Fact]
    public async Task A_dry_run_names_the_playbook_and_whose_it_was()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/next",
            Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(projectKey: "AER") with { Source = "project" } });

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# playbook: AER's own");
    }

    [Fact]
    public async Task A_dry_run_names_a_board_wide_playbook()
    {
        using var h = new Harness();
        h.Wire.Json(
            "GET", "/api/work/next",
            Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook() });

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# playbook: board-wide");
    }

    [Fact]
    public async Task A_dry_run_with_no_denied_tools_prints_all()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l == "# tools: all");
        Assert.Contains(h.Say.Said, l => l == "# agent claude");
    }

    [Fact]
    public async Task A_dry_run_prints_the_messages_and_marks_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1", messages: [Fixtures.Message(7)]));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("## Said to you since the last session", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("use the other table", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path.Contains("/messages/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_attached_session_is_handed_the_messages_in_its_prompt_and_they_are_marked_but_it_has_no_hooks()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", messages: [Fixtures.Message(7)]));
        h.Wire.Json("POST", "/api/issues/AER-1/messages/deliver", new[] { Fixtures.Message(7) });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["-i", "AER-1"], default));

        var attached = Assert.Single(h.Sessions.Attached);
        Assert.Null(attached.HookSettings);
        Assert.Contains("use the other table", attached.Prompt, StringComparison.Ordinal);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/messages/deliver"));
    }

    [Fact]
    public async Task With_no_key_it_claims_through_the_same_walk_the_loop_uses()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-9") });
        h.Wire.Reply("POST", "/api/issues/AER-9/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Json("GET", "/api/work/AER-9", Fixtures.Work("AER-9"));
        h.Wire.Reply("POST", "/api/issues/AER-9/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-9");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync([], default));
        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-9/claim"));
    }

    [Fact]
    public async Task With_no_key_a_busy_board_refuses_the_way_the_loop_reports_it()
    {
        using var h = new Harness();
        var rows = Enumerable.Range(1, 5).Select(n => Fixtures.Row($"AER-{n}")).ToArray();

        h.Wire.Json("GET", Queue, rows);
        foreach (var row in rows)
            h.Wire.Reply("POST", $"/api/issues/{row.Issue.Key}/claim", HttpStatusCode.Conflict,
                "\"hatch is working this from other:/tree, last heard from 8 seconds ago\"");

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("being worked by another runner", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_no_key_a_board_whose_clear_rows_are_all_pinned_elsewhere_is_skipped()
    {
        using var h = new Harness();
        var families = new ModelFamilies([
            ModelFamilies.Default.Rows[0], new ModelFamily("fake-agent", "^fake-[a-z0-9-]+$", "fake-1")]);

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", model: "fake-1") });

        var code = await new WorkCommand(h.Runtime with { Families = families }).RunAsync([], default);

        Assert.Equal(2, code);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Said, l => l.Contains("skipped - one this agent cannot take", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains(
            "AER-1  pinned to fake-1, a fake-agent model - this runner's agent is claude", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_key_and_an_epic_together_is_a_refusal()
    {
        using var h = new Harness();

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--under", "AER-9"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("not both", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_key_and_mine_together_is_a_refusal()
    {
        using var h = new Harness();

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--mine"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("not both", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task With_no_key_mine_is_sent_on_the_queue_read()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-9") });
        h.Wire.Reply("POST", "/api/issues/AER-9/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Json("GET", "/api/work/AER-9", Fixtures.Work("AER-9"));
        h.Wire.Reply("POST", "/api/issues/AER-9/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-9");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--mine"], default));
        Assert.Contains("mine=true", h.Wire.To("GET", Queue)[0].Query, StringComparison.Ordinal);
    }

    /// <summary>
    /// A 400 from a --mine pass whose key belongs to nobody prints the server's
    /// sentence and refuses, exactly the same shape any other refusal here
    /// takes - nothing about it needed the Pick.Refused/Pass.Fatal machinery
    /// go-to-work needs to keep a whole night running past one.
    /// </summary>
    [Fact]
    public async Task Mine_refused_by_the_board_prints_the_sentence_and_exits_1()
    {
        using var h = new Harness();
        h.Wire.Reply("GET", Queue, HttpStatusCode.BadRequest,
            "\"this key belongs to nobody, so it has no tickets of its own\"");

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["--mine"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("this key belongs to nobody", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task An_empty_board_says_which_of_the_three_empties_it_is()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));
        Assert.Contains(h.Say.Said, l => l.Contains("nothing on the board is an agent's to move", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("what is left is in a terminal column", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_saving_usage_says_so_in_place_of_nothing_to_move()
    {
        using var h = new Harness();
        const string sentence = "saving usage: 84% of the session window used, past the 80% heavy rows wait under";
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", sentence, blockedKind: BlockedKinds.Usage) });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));
        Assert.Contains(h.Say.Said, l => l.Contains(sentence, StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("nothing on the board is an agent's to move", StringComparison.Ordinal));
    }

    // ---- --abort-merge ----

    [Fact]
    public async Task Abort_merge_clears_a_merge_in_the_way_and_the_increment_runs()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        h.Workspace.PrepareAnswers.Enqueue(Reset.Merging);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Ready);
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.Aborted, OwnMarker: false, Discarded: 0, null, null);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--abort-merge"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Equal(
            [$"prepare {h.Root}", $"abort-merge {h.Root}", $"prepare {h.Root}"],
            h.Workspace.Calls.Where(c => c.StartsWith("prepare ", StringComparison.Ordinal) || c.StartsWith("abort-merge ", StringComparison.Ordinal)));
        Assert.Contains(
            h.Say.Said,
            l => l.Contains("--abort-merge: aborted a merge hatch did not start", StringComparison.Ordinal) &&
                 l.Contains("0 uncommitted file(s) discarded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Abort_merge_that_still_refuses_refuses_the_run()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        h.Workspace.Answer = Reset.Merging;
        h.Workspace.AbortMergeAnswer =
            new ForcedAbort(AbortOutcome.Refused, OwnMarker: true, Discarded: 1, "reset --hard", "fatal: could not reset");

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--abort-merge"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Complained, l => l.Contains("--abort-merge", StringComparison.Ordinal) && l.Contains("reset --hard refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_the_flag_a_merge_in_the_way_still_refuses_the_run()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        h.Workspace.Answer = Reset.Merging;
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 1);

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("abort-merge ", StringComparison.Ordinal));

        // Keys are off by default in the harness - no wait at all, the same
        // door go-to-work's own fall-through goes through.
        Assert.Contains(h.Say.Said, l => l.Contains("A MERGE IS IN THE WAY", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("no key in 30s", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pressing_a_during_the_wait_aborts_the_merge_and_the_increment_runs()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        var controls = new Controls(keysOn: true);
        var runtime = h.Runtime with { Controls = controls };

        h.Workspace.PrepareAnswers.Enqueue(Reset.Merging);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Ready);
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 2);
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.Aborted, OwnMarker: false, Discarded: 2, null, null);

        var running = new WorkCommand(runtime).RunAsync(["AER-1"], default);

        await Harness.Eventually(
            () => controls.Snapshot().Confirming == Confirming.AbortMerge,
            "the merge-blocked wait armed");

        controls.Press('a');

        Assert.Equal(0, await running);

        Assert.Single(h.Sessions.Spawned);
        Assert.Equal(
            [$"prepare {h.Root}", $"abort-merge {h.Root}", $"prepare {h.Root}"],
            h.Workspace.Calls.Where(c => c.StartsWith("prepare ", StringComparison.Ordinal) || c.StartsWith("abort-merge ", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Said, l => l.Contains("A MERGE IS IN THE WAY", StringComparison.Ordinal));
        Assert.Contains(
            h.Say.Said,
            l => l.Contains("aborted a merge hatch did not start", StringComparison.Ordinal) &&
                 l.Contains("2 uncommitted file(s) discarded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_press_during_the_wait_refuses_after_30_seconds()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var controls = new Controls(keysOn: true);
        var runtime = h.Runtime with { Clock = clock, Controls = controls };

        h.Workspace.Answer = Reset.Merging;
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: true, Why: "fatal: no merge to abort", Uncommitted: 0);

        var running = new WorkCommand(runtime).RunAsync(["AER-1"], default);

        await Harness.Eventually(
            () => controls.Snapshot().Confirming == Confirming.AbortMerge,
            "the merge-blocked wait armed");

        clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(1, await running);

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("abort-merge ", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("no key in 30s", StringComparison.Ordinal));
    }

    // ---- --repo: checkouts a person names, rather than the one standing in ----

    private static string Tree(Harness h, string name, string origin)
    {
        var path = Path.Combine(h.Temp, name);
        Directory.CreateDirectory(path);
        Git(path, "init", "--quiet");
        Git(path, "remote", "add", "origin", origin);
        return path;
    }

    private static void Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        process.WaitForExit();
    }

    /// <summary>
    /// The runner is its key's and <c>--repo</c> does not choose another: the
    /// claim goes out for the checkout the override named, on a board built
    /// over the same key, and the name the run started with is untouched.
    /// </summary>
    [Fact]
    public async Task A_repo_override_claims_for_the_new_checkout_and_keeps_the_runners_name()
    {
        using var h = new Harness();
        var tree = Tree(h, "overridden", "https://example.test/overridden.git");

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--repo", tree], default));

        var claim = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim")).Read<ClaimRequest>();
        Assert.Equal(Checkout.Where(Checkout.Host(), h.Root), claim.Runner);
        Assert.NotEqual(h.Runtime.Where, claim.Runner);
        Assert.Equal("test:/checkout", h.Runtime.RunnerName);
    }

    [Fact]
    public async Task Repo_given_on_the_command_line_ignores_whatever_HATCH_REPOS_produced()
    {
        using var h = new Harness();
        var fromSettings = new CheckoutEntry(
            Path.Combine(h.Temp, "from-settings"), "https://example.test/from-settings.git", Standing: false);
        var runtime = h.Runtime with { Checkouts = [h.Runtime.Checkouts[0], fromSettings] };

        var fromFlag = Tree(h, "from-flag", "https://example.test/from-flag.git");

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1", "--repo", fromFlag], default));

        var call = h.Wire.To("GET", "/api/work/AER-1")[0];
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/from-flag.git")}", call.Query);
        Assert.DoesNotContain("from-settings.git", call.Query);
    }

    [Fact]
    public async Task A_missing_repo_path_refuses_before_any_claim()
    {
        using var h = new Harness();
        var missing = Path.Combine(h.Temp, "does-not-exist");

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--repo", missing], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(missing, StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task Started_outside_a_checkout_with_repo_is_named_after_the_first_checkout_and_sends_no_standing()
    {
        using var h = new Harness();
        var elsewhere = Tree(h, "elsewhere", "https://example.test/elsewhere.git");
        var runtime = h.Runtime with { Checkouts = [] };
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1", "--repo", elsewhere], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0].Read<RunnerHeartbeatRequest>();
        Assert.Equal(runtime.Adapter.Id, beat.Agent);
        Assert.Single(h.Sessions.Spawned);

        var call = h.Wire.To("GET", "/api/work/AER-1")[0];
        Assert.DoesNotContain("standing=true", call.Query);
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/elsewhere.git")}", call.Query);
    }

    [Fact]
    public async Task The_heartbeat_carries_this_runners_build_identity()
    {
        using var h = new Harness();
        var builtAt = DateTimeOffset.Parse("2026-01-02T03:04:05Z");
        var runtime = h.Runtime with
        {
            CliRevision = new FakeCliRevision("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127, builtAt),
        };
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0].Read<RunnerHeartbeatRequest>();
        Assert.Equal("b465267d5809bc0c672d250a1e7cc81b8714ed92", beat.Revision);
        Assert.Equal(4127, beat.Sequence);
        Assert.Equal(builtAt, beat.BuiltAt);
    }

    [Fact]
    public async Task Inside_a_checkout_of_its_own_source_the_heartbeat_carries_the_newest_commit_touching_it()
    {
        using var h = new Harness();
        Directory.CreateDirectory(Path.Combine(h.Runtime.Root, "src", "Hatch.Cli"));
        h.SourceRevision.Info = new SourceRevisionInfo("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0].Read<RunnerHeartbeatRequest>();
        Assert.Equal("b465267d5809bc0c672d250a1e7cc81b8714ed92", beat.SourceRevision);
        Assert.Equal(4127, beat.SourceSequence);
    }

    [Fact]
    public async Task Outside_a_checkout_of_its_own_source_the_heartbeat_sends_neither_field()
    {
        using var h = new Harness();
        h.SourceRevision.Info = new SourceRevisionInfo("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0].Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.SourceRevision);
        Assert.Null(beat.SourceSequence);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(null, null)]
    public async Task The_heartbeat_carries_the_launchers_version_only_under_a_launcher(int? launcher, int? sent)
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
        var runtime = launcher is { } version
            ? h.Runtime with
            {
                Launcher = LauncherLink.From(new Dictionary<string, string?>
                {
                    [Launcher.VersionVariable] = version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }),
            }
            : h.Runtime;

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        var beat = h.Wire.To("POST", "/api/runners/sessions")[0].Read<RunnerHeartbeatRequest>();
        Assert.Equal(sent, beat.LauncherVersion);
    }

    [Fact]
    public async Task A_jammed_board_counts_the_reasons_and_names_the_questions_waiting()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row("AER-1", "a question is open"),
            Fixtures.Row("AER-2", "a question is open"),
            Fixtures.Row("AER-3", "AER-2 has not merged"),
        });
        h.Wire.Json("GET", "/api/questions", new[] { Fixtures.Question(1), Fixtures.Question(2) });

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("3 issue(s) were on the dispatcher's path", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("2  a question is open", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("2 question(s) are waiting on you", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_full_WIP_section_is_one_digest_line_however_many_rows_it_folds()
    {
        using var h = new Harness();
        const string sentence =
            "the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it - nothing more is pulled in until something leaves";

        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row("AER-1", sentence),
            Fixtures.Row("AER-2", sentence),
            Fixtures.Row("AER-3", sentence),
            Fixtures.Row("AER-4", "AER-2 has not merged"),
        });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("4 issue(s) were on the dispatcher's path", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains($"3  {sentence}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEpicAtItsOwnLimit_IsOneDigestLineTooHoweverManyRowsItFolds()
    {
        using var h = new Harness();
        const string sentence =
            "AER-1 is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section - "
            + "nothing more of it is pulled in until one leaves";

        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row("AER-2", sentence),
            Fixtures.Row("AER-3", sentence),
            Fixtures.Row("AER-4", sentence),
            Fixtures.Row("AER-5", "AER-2 has not merged"),
        });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        Assert.Equal(2, await new WorkCommand(h.Runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("4 issue(s) were on the dispatcher's path", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains($"3  {sentence}", StringComparison.Ordinal));
    }

    // ---- Digest.Above: the one row that outranks the ticket about to be spawned (HA-369) ----

    [Fact]
    public void A_row_above_the_spawned_priority_is_returned()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.EmergencyName) };

        Assert.Equal(["AER-1"], Digest.Above(queue, PriorityLevels.NormalName).Select(q => q.Issue.Key));
    }

    [Fact]
    public void A_row_at_the_same_priority_as_the_spawned_ticket_is_not_returned()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.NormalName) };

        Assert.Empty(Digest.Above(queue, PriorityLevels.NormalName));
    }

    [Fact]
    public void A_row_below_the_spawned_priority_is_not_returned()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.LowName) };

        Assert.Empty(Digest.Above(queue, PriorityLevels.NormalName));
    }

    [Fact]
    public void A_row_in_an_expedited_project_is_above_a_normal_spawn()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", projectPriority: ProjectPriorities.Expedited) };

        Assert.Equal(["AER-1"], Digest.Above(queue, PriorityLevels.NormalName).Select(q => q.Issue.Key));
    }

    [Fact]
    public void A_normal_row_is_below_a_spawn_in_an_expedited_project()
    {
        var queue = new[]
        {
            Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.ExpeditedName),
            Fixtures.Row("AER-2", "Blocked", projectPriority: ProjectPriorities.Expedited),
            Fixtures.Row("AER-3", "Blocked", priority: PriorityLevels.EmergencyName),
        };

        // A normal row of an expedited project is level with the spawn, and an
        // expedited issue in a normal project is below it.
        Assert.Equal(["AER-3"], Digest.Above(queue, PriorityLevels.NormalName, ProjectPriorities.Expedited).Select(q => q.Issue.Key));
    }

    [Fact]
    public void A_normal_row_is_above_a_spawn_in_a_low_project()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked") };

        Assert.Equal(["AER-1"], Digest.Above(queue, PriorityLevels.NormalName, ProjectPriorities.Low).Select(q => q.Issue.Key));
    }

    [Fact]
    public void A_row_in_a_low_project_is_not_above_a_normal_spawn()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.ExpeditedName, projectPriority: ProjectPriorities.Low) };

        // Every normal project's row, economy included, is taken before a low project's.
        Assert.Empty(Digest.Above(queue, PriorityLevels.EconomyName, ProjectPriorities.Normal));
    }

    [Fact]
    public void A_low_projects_row_is_not_above_a_spawn_in_a_low_project_at_its_own_level_or_below()
    {
        var queue = new[]
        {
            Fixtures.Row("AER-1", "Blocked", projectPriority: ProjectPriorities.Low),
            Fixtures.Row("AER-2", "Blocked", priority: PriorityLevels.LowName, projectPriority: ProjectPriorities.Low),
            Fixtures.Row("AER-3", "Blocked", priority: PriorityLevels.ExpeditedName, projectPriority: ProjectPriorities.Low),
        };

        Assert.Equal(["AER-3"], Digest.Above(queue, PriorityLevels.NormalName, ProjectPriorities.Low).Select(q => q.Issue.Key));
    }

    [Fact]
    public void A_row_in_a_paused_project_is_never_above_a_spawn_in_a_low_project()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.EmergencyName, projectPriority: ProjectPriorities.Paused) };

        Assert.Empty(Digest.Above(queue, PriorityLevels.EconomyName, ProjectPriorities.Low));
    }

    [Fact]
    public void A_row_in_a_paused_project_is_never_above()
    {
        var queue = new[] { Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.EmergencyName, projectPriority: ProjectPriorities.Paused) };

        Assert.Empty(Digest.Above(queue, PriorityLevels.EconomyName));
    }

    [Fact]
    public void A_clear_row_is_never_returned_regardless_of_priority()
    {
        var queue = new[] { Fixtures.Row("AER-1", blocked: null, priority: PriorityLevels.EmergencyName) };

        Assert.Empty(Digest.Above(queue, PriorityLevels.NormalName));
    }

    [Fact]
    public void Queue_order_is_preserved_among_the_rows_above_returns()
    {
        var queue = new[]
        {
            Fixtures.Row("AER-1", "Blocked", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-2", "Blocked", priority: PriorityLevels.LowName),
            Fixtures.Row("AER-3", "Blocked", priority: PriorityLevels.ExpeditedName),
            Fixtures.Row("AER-4", "Blocked", priority: PriorityLevels.EmergencyName),
        };

        Assert.Equal(
            ["AER-1", "AER-3", "AER-4"],
            Digest.Above(queue, PriorityLevels.NormalName).Select(q => q.Issue.Key));
    }

    // ---- --workspace: cloning what the board binds (HA-19) ----

    [Fact]
    public async Task A_named_tickets_clone_happens_after_the_claim_and_before_it_is_spawned_at()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };

        var repo = Fixtures.Repository(
            "https://example.test/owner/repo.git", canonical: "example.test/owner/repo", primary: true, matchedRemote: null);

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");

        // The claim already made, at the moment the clone is asked for - the
        // one thing that tells the order apart from the reverse of it.
        var claimedByThen = false;
        h.Clone.Watching = () => claimedByThen = h.Wire.Count("POST", "/api/issues/AER-1/claim") == 1;

        Assert.Equal(0, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        var expected = Checkouts.PathFor(workspace, "example.test/owner/repo");
        var cloned = Assert.Single(h.Clone.Requested);
        Assert.Equal("https://example.test/owner/repo.git", cloned.Remote);
        Assert.Equal(expected, cloned.Path);

        Assert.True(claimedByThen, "the clone happened after the claim, not before it");
        var spawned = Assert.Single(h.Sessions.Spawned);
        Assert.Equal(expected, spawned.Root);
    }

    [Fact]
    public async Task A_failed_clone_releases_the_lease_and_comments_the_ticket_rather_than_spawning()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };
        h.Clone.Error = "fatal: repository not found";

        var repo = Fixtures.Repository(
            "https://example.test/owner/gone.git", canonical: "example.test/owner/gone", primary: true, matchedRemote: null);

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "noted", "comment", null, null, DateTimeOffset.UnixEpoch));

        Assert.Equal(2, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        var body = comment.Read<CommentCreateRequest>().Body;
        Assert.Contains("could not clone", body, StringComparison.Ordinal);
        Assert.Contains("fatal: repository not found", body, StringComparison.Ordinal);
        Assert.Contains(h.Say.Complained, l => l.Contains("could not clone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_clone_that_throws_still_releases_the_lease_and_the_command_exits_1()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };

        var repo = Fixtures.Repository(
            "https://example.test/owner/repo.git", canonical: "example.test/owner/repo", primary: true, matchedRemote: null);

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        runtime = runtime with { MakeClone = (_, _) => new ThrowingClone() };

        Assert.Equal(1, await new WorkCommand(runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("git could not start", comment.Body);
    }

    private sealed class ThrowingClone : IClone
    {
        public string? Run() => throw new InvalidOperationException("git could not start");
    }

    [Fact]
    public async Task A_dry_run_does_not_clone_even_with_a_workspace_and_an_unmatched_primary()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };

        var repo = Fixtures.Repository(
            "https://example.test/owner/repo.git", canonical: "example.test/owner/repo", primary: true, matchedRemote: null);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));

        Assert.Equal(2, await new WorkCommand(runtime).RunAsync(["--dry-run", "AER-1"], default));

        Assert.Empty(h.Clone.Requested);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.Contains("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Complained, l => l.Contains(
            "https://example.test/owner/repo.git has no checkout here yet, and a dry run clones nothing",
            StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("changed under us", StringComparison.Ordinal));
    }

    // ---- the workspace lock ----

    private static Runtime Locked(Harness h, string workspace, bool defaulted) =>
        h.Runtime with { Settings = h.Runtime.Settings.WithWorkspace(workspace, defaulted) };

    private static void OneTicket(Harness h)
    {
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
    }

    [Fact]
    public async Task A_configured_workspace_held_elsewhere_refuses_the_increment()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "chosen-workspace");
        using var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(workspace, StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("elsewhere-checkout", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("hatch config --here --workspace", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_defaulted_workspace_held_elsewhere_is_served_around()
    {
        using var h = new Harness();
        OneTicket(h);
        var workspace = Path.Combine(h.Temp, "default-workspace");
        using var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(0, await new WorkCommand(Locked(h, workspace, defaulted: true)).RunAsync(["AER-1"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("this run will not clone", StringComparison.Ordinal));

        // Both reads of the ticket, the one that claims and the one that follows it.
        var reads = h.Wire.To("GET", "/api/work/AER-1");
        Assert.NotEmpty(reads);
        Assert.All(reads, r => Assert.DoesNotContain("clones=true", r.Query));
    }

    [Fact]
    public async Task A_stale_workspace_lock_is_cleared_and_the_increment_runs()
    {
        using var h = new Harness();
        OneTicket(h);
        var workspace = Path.Combine(h.Temp, "clones");
        Directory.CreateDirectory(workspace);

        // A pid no process can have: the lock a crashed run left behind.
        var stale = WorkspaceLock.PathFor(workspace, h.Temp);
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "pid"), int.MaxValue.ToString());

        Assert.Equal(0, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["AER-1"], default));

        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_finished_increment_releases_the_workspace_lock()
    {
        using var h = new Harness();
        OneTicket(h);
        var workspace = Path.Combine(h.Temp, "clones");

        Assert.Equal(0, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["AER-1"], default));

        using var again = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task A_failed_clone_releases_the_workspace_lock()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        h.Clone.Error = "fatal: repository not found";

        var repo = Fixtures.Repository(
            "https://example.test/owner/gone.git", canonical: "example.test/owner/gone", primary: true, matchedRemote: null);

        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        Assert.Equal(2, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["AER-1"], default));

        using var again = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task A_refused_run_leaves_the_holders_lock_alone()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "chosen-workspace");
        var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["AER-1"], default));

        Assert.True(Directory.Exists(WorkspaceLock.PathFor(workspace, h.Temp)), "a run that never held the lock removed it");

        held.Dispose();
        using var again = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task A_dry_run_takes_no_workspace_lock()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));
        var workspace = Path.Combine(h.Temp, "chosen-workspace");
        var lockPath = WorkspaceLock.PathFor(workspace, h.Temp);

        // Held elsewhere, and still a dry run goes through: it asks for nothing.
        using (var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _))
        {
            Assert.NotNull(held);
            var before = File.ReadAllText(Path.Combine(lockPath, "pid"));

            Assert.Equal(0, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["--dry-run"], default));

            Assert.DoesNotContain(h.Say.Complained, l => l.Contains("hatch config --here --workspace", StringComparison.Ordinal));
            Assert.True(Directory.Exists(lockPath));
            Assert.Equal(before, File.ReadAllText(Path.Combine(lockPath, "pid")));
        }

        // Not held: it leaves nothing behind either.
        Assert.False(Directory.Exists(lockPath));
        Assert.Equal(0, await new WorkCommand(Locked(h, workspace, defaulted: false)).RunAsync(["--dry-run"], default));
        Assert.False(Directory.Exists(lockPath));
    }

    [Fact]
    public async Task No_workspace_takes_no_lock()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(Directory.GetDirectories(h.Temp, "hatch-workspace-*"));
    }

    // ---- HA-245: a branch on origin nobody can find a pull request for ----

    /// <summary>The wiring one named increment needs: a dispatch in progress, a post-run read in review, and the branch and pull request the guard is judged by.</summary>
    private static void UnpublishedBoard(
        Harness h, string key = "AER-1", bool branchOnOrigin = true, string? pullRequest = null, int letGo = 0,
        string? landing = null, IReadOnlyList<LandingDto>? landings = null, bool waiting = false)
    {
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);

        h.Wire.Once(
            "GET", $"/api/work/{key}", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work(key, from: "In Progress", to: "In Review", letGo: letGo, landing: landing), Fixtures.Json));
        h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, from: "In Review", to: "In Review", inReview: true));

        h.Wire.Json("GET", $"/api/issues/{key}", Fixtures.Issue(key, pullRequestUrl: pullRequest, landings: landings) with
        {
            WaitingPullRequest = waiting
                ? new WaitingPullRequestDto("AER-1 Pr: a thing", "body", "aer-1-thing", new string('b', 40), null, "a runner", "gh is signed out", DateTimeOffset.UnixEpoch)
                : null,
        });
        h.Wire.Json("POST", $"/api/issues/{key}/comments", Fixtures.Comment());
        h.Wire.Json("PUT", $"/api/issues/{key}/merge-check", Fixtures.MergeCheck());
        Bookkeeping(h, key);

        if (branchOnOrigin)
            h.Workspace.FoundFor[h.Root] =
                new Verdict(MergeVerdicts.Clean, "main", new string('a', 40), "aer-1-thing", new string('b', 40), []);
    }

    private static List<CommentCreateRequest> UnpublishedComments(Harness h, string key = "AER-1") =>
        h.Wire.To("POST", $"/api/issues/{key}/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();

    [Fact]
    public async Task Hatch_work_notes_a_branch_on_origin_with_no_pull_request_and_releases_dropped()
    {
        using var h = new Harness();
        UnpublishedBoard(h);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var written = UnpublishedComments(h);
        Assert.Single(written);
        Assert.DoesNotContain(written, c => c.Kind == "question");

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_escalates_to_a_question_the_second_time_in_a_row()
    {
        using var h = new Harness();
        UnpublishedBoard(h, letGo: 1);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var written = UnpublishedComments(h);
        Assert.Equal(2, written.Count);
        Assert.Equal("question", written[1].Kind);
        Assert.Contains(written[1].Options!, o => o.Label == Unpublished.Recorded);
        Assert.Contains(written[1].Options!, o => o.Label == Unpublished.NotNeeded);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_counts_a_waiting_pull_request_as_published()
    {
        using var h = new Harness();
        UnpublishedBoard(h, waiting: true);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_never_fires_the_guard_once_a_pull_request_is_recorded()
    {
        using var h = new Harness();
        UnpublishedBoard(h, pullRequest: "https://forge.example/pulls/1");

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_notes_a_trunk_landing_ticket_with_no_landing_recorded_and_releases_dropped()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var written = UnpublishedComments(h);
        Assert.Single(written);
        Assert.DoesNotContain(written, c => c.Kind == "question");
        Assert.Contains("no landing recorded", written[0].Body, StringComparison.Ordinal);
        Assert.Contains("hatch landed", written[0].Body, StringComparison.Ordinal);
        Assert.DoesNotContain("pull request", written[0].Body, StringComparison.Ordinal);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_escalates_to_a_question_the_second_time_in_a_row_on_a_trunk_landing_ticket()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk, letGo: 1);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var written = UnpublishedComments(h);
        Assert.Equal(2, written.Count);
        Assert.Equal("question", written[1].Kind);
        Assert.Contains(written[1].Options!, o => o.Label == Unpublished.Landed);
        Assert.Contains(written[1].Options!, o => o.Label == Unpublished.LandingNotNeeded);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_never_fires_the_guard_once_a_trunk_landing_ticket_has_a_landing_recorded()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk, landings: [Fixtures.Landing()]);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hatch_work_never_flags_a_trunk_landing_ticket_with_a_landing_recorded_even_with_a_branch_on_origin()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: true, landing: Landings.Trunk, landings: [Fixtures.Landing()]);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    // ---- Signing (HA-2653) ----

    private static void NamedTicket(Harness h, bool allowsUnsigned)
    {
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", allowsUnsignedCommits: allowsUnsigned));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        Bookkeeping(h, "AER-1");
    }

    [Fact]
    public async Task A_named_ticket_is_refused_where_only_signed_commits_are_allowed_and_git_cannot_sign()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Fails, "error: gpg failed to sign the data: no secret key") };
        NamedTicket(h, allowsUnsigned: false);

        var code = await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default);

        Assert.Equal(78, code);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Sessions.Attached);
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("enter", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l =>
            l.Contains("only signed commits", StringComparison.Ordinal) && l.Contains("no secret key", StringComparison.Ordinal));
        Assert.False(h.Runtime.Unsigned.On);
    }

    [Fact]
    public async Task A_named_ticket_is_refused_the_same_way_where_git_is_not_set_to_sign()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Off) };
        NamedTicket(h, allowsUnsigned: false);

        Assert.Equal(78, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Complained, l => l.Contains("not set to sign", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_named_ticket_goes_ahead_unsigned_where_the_project_allows_it()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Fails, "locked") };
        NamedTicket(h, allowsUnsigned: true);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        var spawned = Assert.Single(h.Sessions.Spawned);
        Assert.True(spawned.Unsigned);
        Assert.Contains("Commits here are unsigned", spawned.Prompt, StringComparison.Ordinal);
        Assert.False(h.Runtime.Unsigned.On);
        Assert.Contains(h.Say.Complained, l => l.Contains("git cannot sign commits here (locked)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_dry_run_prints_the_signing_paragraph_the_session_would_be_given()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Fails, "locked") };
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("Commits here are unsigned", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.SigningAsked, a => a.Path == h.Runtime.Root);
    }

    [Fact]
    public async Task A_dry_run_where_git_is_not_set_to_sign_prints_nothing_about_it()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Off) };
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["--dry-run"], default));

        Assert.DoesNotContain(h.Say.Said, l => l.Contains("unsigned", StringComparison.OrdinalIgnoreCase));
    }
}
