using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// One increment, and the two things that must still be true when its lease goes
/// underneath it: the meter reading goes up, and nothing else does.
/// </summary>
public sealed class IncrementTests
{
    private static async Task<(Claim Claim, Harness Harness)> HoldingAsync(Harness h, string key, Guid token)
    {
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, key, "test:/checkout", default, Harness.Beat);
        return (claim!, h);
    }

    /// <summary>
    /// The same as <see cref="HoldingAsync"/>, but with a <c>stallLapseSeconds</c>
    /// on the take - what starts the quiet watcher in <see cref="Increment.SpawnAsync"/>.
    /// </summary>
    private static async Task<Claim> HoldingWithLapseAsync(Harness h, string key, Guid token, int stallLapseSeconds)
    {
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK,
            Fixtures.Taken(token, stallLapseSeconds: stallLapseSeconds));
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, key, "test:/checkout", default, Harness.Beat);
        return claim!;
    }

    /// <summary>
    /// The same as <see cref="HoldingAsync"/>, but with a <c>maxRunSeconds</c>
    /// on the take, with <c>stallLapseSeconds</c> alongside it so the two
    /// watchers can be told apart in a test - what starts the run-time
    /// watcher in <see cref="Increment.SpawnAsync"/>.
    /// </summary>
    private static async Task<Claim> HoldingWithRunLimitAsync(
        Harness h, string key, Guid token, int maxRunSeconds, int stallLapseSeconds = 0)
    {
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK,
            Fixtures.Taken(token, stallLapseSeconds: stallLapseSeconds, maxRunSeconds: maxRunSeconds));
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, key, "test:/checkout", default, Harness.Beat);
        return claim!;
    }

    [Fact]
    public async Task An_increment_posts_its_bill_and_asks_the_board_where_the_ticket_ended_up()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.Equal("In Progress -> In Review", report.Outcome);
        Assert.Equal("s-1", report.SessionId);
        Assert.Equal(1.5m, report.Cost);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("s-1", billed.SessionId);
        Assert.Equal("Did a thing", billed.Title);
        Assert.Equal("In detail.", billed.Summary);
        Assert.Equal(12, billed.Turns);
        Assert.NotEqual(default, billed.StartedAt);

        // The board read carries the runner's own token, so its own lease does
        // not fold its own dispatch.
        Assert.Contains($"heldToken={token}", h.Wire.To("GET", "/api/work/AER-1")[0].Query,
            StringComparison.OrdinalIgnoreCase);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-850: the seam <see cref="IAgentAdapter"/> draws is real, not merely
    /// typed - a second adapter with its own id, its own resume wording and
    /// its own stream format runs an increment end to end, through the same
    /// claim/spawn/work-log path the first test above does, without a single
    /// piece of what is said, spawned or posted carrying Claude's own
    /// vocabulary.
    /// </summary>
    [Fact]
    public async Task A_second_adapter_runs_an_increment_without_claudes_own_vocabulary()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(0, ""));
        };

        var adapter = new FakeAdapter();
        var report = await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.Equal("fake-session-1", report.SessionId);

        Assert.NotNull(adapter.WrittenHooks);
        Assert.Equal(adapter.WrittenHooks!.Opaque, h.Sessions.Spawned[0].HookSettings);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("fake-session-1", billed.SessionId);
        Assert.Equal("Did a fake thing", billed.Title);
        Assert.Equal("In fake detail.", billed.Summary);
        Assert.Equal(7, billed.Turns);
        Assert.Equal("fake-agent", billed.Agent);

        Assert.True(h.Say.Mentions("fake-agent"));

        var billedBody = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Body;
        Assert.All(h.Say.Said, line => Assert.DoesNotContain("claude", line, StringComparison.OrdinalIgnoreCase));
        Assert.All(h.Sessions.Spawned, s => Assert.DoesNotContain("claude", s.Prompt, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("claude", billedBody, StringComparison.OrdinalIgnoreCase);

        await claim.ReleaseAsync();
    }

    /// <summary>The wire an increment under a fake adapter needs, and the one request it spawned.</summary>
    private static async Task<SessionRequest> RunFakeAsync(Harness h, FakeAdapter adapter)
    {
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(0, ""));
        };

        await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);
        await claim.ReleaseAsync();

        return h.Sessions.Spawned[0];
    }

    [Fact]
    public async Task A_running_session_leaves_a_record_with_its_pid_and_claim_and_the_release_removes_it()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var started = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        h.Sessions.Child = (4242, started);

        var path = SessionRecord.PathFor(h.Root, h.Temp);
        SessionRecord? first = null;
        SessionRecord? streamed = null;
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            first = SessionRecord.Read(path);
            onLine?.Invoke(Fixtures.Init("s-9"));
            streamed = SessionRecord.Read(path);
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        // Written the moment the child was running, before the stream said anything.
        Assert.NotNull(first);
        Assert.Equal(4242, first.Pid);
        Assert.Equal(started, first.StartedAt);
        Assert.Equal("AER-1", first.Key);
        Assert.Equal(token, first.Token);
        Assert.Equal("https://hatch.example", first.Base);
        Assert.Null(first.SessionId);

        // ...and written again once it had said the session's id.
        Assert.Equal("s-9", streamed?.SessionId);
        Assert.True(File.Exists(path));

        await claim.ReleaseAsync(ClaimOutcomes.Worked);

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_runner_that_reports_no_child_leaves_no_record()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(File.Exists(SessionRecord.PathFor(h.Root, h.Temp)));
        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_reader_that_mints_a_session_id_hands_it_to_the_spawn()
    {
        using var h = new Harness();
        var adapter = new FakeAdapter { OnReader = f => f.SessionId = "minted-1" };

        var request = await RunFakeAsync(h, adapter);

        Assert.Equal("minted-1", request.SessionId);
    }

    [Fact]
    public async Task The_claude_path_spawns_with_no_session_id_of_its_own_choosing()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Null(h.Sessions.Spawned[0].SessionId);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_hooks_write_that_failed_is_complained_of_where_the_agent_has_a_door_for_them()
    {
        using var h = new Harness();

        await RunFakeAsync(h, new FakeAdapter { HooksFail = true, CanHook = true });

        Assert.Contains(h.Say.Complained, line => line.Contains("could not write the hooks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_agent_with_no_hooks_door_is_not_complained_of_for_having_none()
    {
        using var h = new Harness();

        await RunFakeAsync(h, new FakeAdapter { HooksFail = true, CanHook = false });

        Assert.DoesNotContain(h.Say.Complained, line => line.Contains("could not write the hooks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_usage_limit_under_a_second_adapter_names_that_agent_not_claude()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var adapter = new FakeAdapter { Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session") };
        var report = await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);
        Assert.Equal(ClaimOutcomes.UsageLimited, report.ReleaseOutcome);
        Assert.Contains(h.Say.Said, l => l.Contains("out of Fake Agent usage", StringComparison.Ordinal));
        Assert.All(h.Say.Said, l => Assert.DoesNotContain("Claude", l, StringComparison.OrdinalIgnoreCase));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A session the account refused for its model is released unservable and
    /// writes nothing onto the ticket: no stall comment, no mark, no question.
    /// </summary>
    private static async Task<IncrementReport> RefusedAsync(Harness h, FakeAdapter adapter)
    {
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "fable", "high", quiet: false, claim, default);

        await claim.ReleaseAsync(report.ReleaseOutcome);
        return report;
    }

    [Fact]
    public async Task A_refused_model_is_unservable_and_leaves_the_ticket_clean()
    {
        using var h = new Harness();
        var adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised("Fable 5.1", null) };

        var report = await RefusedAsync(h, adapter);

        Assert.True(report.Unservable);
        Assert.False(report.UsageLimited);
        Assert.Equal("fable", report.UnservableModel);
        Assert.Null(report.UnservableUntil);
        Assert.Equal(ClaimOutcomes.Unservable, report.ReleaseOutcome);
        Assert.Equal("fable is not one this runner can spawn", report.Outcome);
        Assert.False(report.LetGo);
        Assert.Contains(h.Say.Said, l => l.Contains("fable was refused, not spawnable on this account", StringComparison.Ordinal));

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/questions"));

        // Nothing else was written to the ticket either - no mark, no move.
        string[] allowed =
        [
            "/api/issues/AER-1/claim/heartbeat", "/api/issues/AER-1/work-log",
            "/api/work/AER-1", "/api/issues/AER-1", "/api/issues/AER-1/questions", "/api/issues/AER-1/claim",
        ];
        Assert.All(h.Wire.Calls, c => Assert.Contains(c.Path, allowed));
        Assert.Contains("outcome=unservable", Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim")).Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_that_names_its_reset_carries_it()
    {
        using var h = new Harness();
        var resetAt = DateTimeOffset.UtcNow.AddDays(2);
        var adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised("Fable 5.1", resetAt) };

        var report = await RefusedAsync(h, adapter);

        Assert.True(report.Unservable);
        Assert.Equal(resetAt.ToUnixTimeSeconds(), report.UnservableUntil!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task A_refusal_that_names_no_reset_reads_the_models_weekly_window()
    {
        using var h = new Harness();
        var resetAt = DateTimeOffset.UtcNow.AddDays(3);
        var adapter = new FakeAdapter
        {
            ModelRefused = new ModelRefusal.Recognised(null, null),
            StreamUsage =
            [
                new UsageWindow("weekly", "Weekly", 0.4, DateTimeOffset.UtcNow.AddDays(1)),
                new UsageWindow("weeklyModel", "Weekly (Opus)", 0.1, DateTimeOffset.UtcNow.AddDays(5)),
                new UsageWindow("weeklyModel", "Weekly (Fable)", 1.0, resetAt),
            ],
        };

        var report = await RefusedAsync(h, adapter);

        Assert.True(report.Unservable);
        Assert.Equal(resetAt.ToUnixTimeSeconds(), report.UnservableUntil!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task A_usage_limit_wins_over_a_model_refusal()
    {
        using var h = new Harness();
        var adapter = new FakeAdapter
        {
            Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session"),
            ModelRefused = new ModelRefusal.Recognised("Fable 5.1", null),
        };

        var report = await RefusedAsync(h, adapter);

        Assert.True(report.UsageLimited);
        Assert.False(report.Unservable);
        Assert.Equal(ClaimOutcomes.UsageLimited, report.ReleaseOutcome);
    }

    /// <summary>
    /// HA-841: a board-wide playbook carries no file facts into the work-log row.
    /// </summary>
    [Fact]
    public async Task An_increment_bills_a_board_sourced_playbook_with_no_file_facts()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("board", billed.PlaybookSource);
        Assert.Null(billed.PlaybookFileTrunk);
        Assert.Null(billed.PlaybookFileSha);
        Assert.Null(billed.PlaybookFileHash);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-841: a file-sourced playbook carries its repository's trunk, sha and hash into the work-log row.
    /// </summary>
    [Fact]
    public async Task An_increment_bills_a_file_sourced_playbook_with_its_file_facts()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var playbookFile = new PlaybookFileReferenceDto(".hatch/playbooks.yaml", "canonical", "main", "abcdef0123456789", "deadbeef");
        var work = Fixtures.Work("AER-1", playbookFile: playbookFile) with
        {
            Playbook = Fixtures.Playbook(projectKey: "AER") with { Source = "file" },
        };

        await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("file", billed.PlaybookSource);
        Assert.Equal("main", billed.PlaybookFileTrunk);
        Assert.Equal("abcdef0123456789", billed.PlaybookFileSha);
        Assert.Equal("deadbeef", billed.PlaybookFileHash);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-841: a board-wide row under a repo-sourced project still carries no file facts -
    /// the guard is on the row's own source, not on whether a file reference happens to be present.
    /// </summary>
    [Fact]
    public async Task An_increment_bills_a_board_sourced_row_with_no_file_facts_even_under_a_repo_sourced_project()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var playbookFile = new PlaybookFileReferenceDto(".hatch/playbooks.yaml", "canonical", "main", "abcdef0123456789", "deadbeef");
        var work = Fixtures.Work("AER-1", playbookFile: playbookFile) with
        {
            Playbook = Fixtures.Playbook(),
        };

        await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("board", billed.PlaybookSource);
        Assert.Null(billed.PlaybookFileTrunk);
        Assert.Null(billed.PlaybookFileSha);
        Assert.Null(billed.PlaybookFileHash);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1146: the row names the playbook, its transition, the issue's type and the
    /// model and effort the session ran on - all read off the dispatch, none looked up.
    /// </summary>
    [Fact]
    public async Task An_increment_bills_a_board_row_with_its_key_transition_type_model_and_effort()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var work = Fixtures.Work("AER-1");

        await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal("1", billed.PlaybookKey);
        Assert.Equal(3, billed.PlaybookFromStatusId);
        Assert.Equal(4, billed.PlaybookToStatusId);
        Assert.Equal(work.Issue.Type, billed.IssueType);
        Assert.Equal("opus", billed.PlaybookModel);
        Assert.Equal("high", billed.PlaybookEffort);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1146: a file row has no id worth keying on, so it is keyed by the types and shape
    /// the file gave it, in the file's own order, with <c>*</c> for a row naming no types.
    /// </summary>
    [Theory]
    [InlineData(new[] { "task", "bug" }, "task,bug:any")]
    [InlineData(new string[0], "*:any")]
    public async Task An_increment_keys_a_file_sourced_playbook_by_its_types_and_shape(string[] types, string expected)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var playbookFile = new PlaybookFileReferenceDto(".hatch/playbooks.yaml", "canonical", "main", "abcdef0123456789", "deadbeef");
        var work = Fixtures.Work("AER-1", playbookFile: playbookFile) with
        {
            Playbook = Fixtures.Playbook(projectKey: "AER") with { Source = "file", Types = types, Shape = "any" },
        };

        await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal(expected, billed.PlaybookKey);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-2413: the work log names the model dispatch chose, where it ran, and a local model's
    /// digest from the list read before the session. A fallback ran the ordinary model, so it has none.
    /// </summary>
    [Theory]
    [InlineData("local", "gemma3:4b", true, false, "sha256:aaa", "local", "sha256:aaa")]
    [InlineData("fallback", "sonnet", false, true, "sha256:aaa", "fallback", null)]
    [InlineData("cloud", "sonnet", false, false, "sha256:aaa", "cloud", null)]
    public async Task An_increment_bills_what_model_ran_where_and_its_digest(
        string _, string model, bool isLocal, bool fellBack, string listed,
        string expectedPlacement, string? expectedDigest)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(0, ""));
        };

        var adapter = new FakeAdapter();
        adapter.Digests[model] = listed;
        var work = Fixtures.Work("AER-1") with { Model = model, ModelIsLocal = isLocal, ModelFellBack = fellBack };

        await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            work, h.Root, model, "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal(model, billed.DispatchModel);
        Assert.Equal(expectedPlacement, billed.ModelPlacement);
        Assert.Equal(expectedDigest, billed.ModelDigest);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1146: the model and effort billed are the ones the session was spawned with, which
    /// differ from the playbook's exactly when the operator overrode them; an empty one is null.
    /// </summary>
    [Theory]
    [InlineData("sonnet", "low", "sonnet", "low")]
    [InlineData("", "", null, null)]
    public async Task An_increment_bills_the_model_and_effort_it_ran_on_not_the_playbooks(
        string model, string effort, string? expectedModel, string? expectedEffort)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, model, effort, quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal(expectedModel, billed.PlaybookModel);
        Assert.Equal(expectedEffort, billed.PlaybookEffort);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-3580: each half of the row says what set it - the dispatch's answer where
    /// the session ran on the value it named, and the runner's flag where it did not.
    /// The fixture's row names opus and high.
    /// </summary>
    [Theory]
    [InlineData(ModelSources.Row, ModelSources.Row, "opus", "high", ModelSources.Row, ModelSources.Row, false)]
    [InlineData(ModelSources.Override, ModelSources.Row, "opus", "high", ModelSources.Override, ModelSources.Row, false)]
    [InlineData(ModelSources.Trunk, ModelSources.Trunk, "opus", "high", ModelSources.Trunk, ModelSources.Trunk, false)]
    [InlineData(ModelSources.Local, ModelSources.Row, "opus", "high", ModelSources.Local, ModelSources.Row, false)]
    [InlineData(ModelSources.Pick, ModelSources.Row, "opus", "high", ModelSources.Pick, ModelSources.Row, true)]
    [InlineData(ModelSources.Row, ModelSources.Pick, "opus", "high", ModelSources.Row, ModelSources.Pick, true)]
    [InlineData(ModelSources.Pick, ModelSources.Row, "sonnet", "high", ModelSources.Flag, ModelSources.Row, false)]
    [InlineData(ModelSources.Row, ModelSources.Override, "opus", "low", ModelSources.Row, ModelSources.Flag, false)]
    public async Task An_increment_bills_what_set_its_model_and_effort(
        string modelFrom, string effortFrom, string ranModel, string ranEffort,
        string expectedModelFrom, string expectedEffortFrom, bool keepsPick)
    {
        var choice = new WorkModelChoiceDto(modelFrom, effortFrom, "fable", "max", PickSides.Coding, "Bo Perigee");

        var billed = await BilledAsync(choice, ranModel, ranEffort);

        Assert.Equal(expectedModelFrom, billed.ModelFrom);
        Assert.Equal(expectedEffortFrom, billed.EffortFrom);
        Assert.Equal("fable", billed.RowModel);
        Assert.Equal("max", billed.RowEffort);
        Assert.Equal(keepsPick ? PickSides.Coding : null, billed.PickSide);
        Assert.Equal(keepsPick ? "Bo Perigee" : null, billed.PickBy);
    }

    [Fact]
    public async Task An_increment_whose_dispatch_named_no_source_bills_none()
    {
        var billed = await BilledAsync(null, "opus", "high");

        Assert.Null(billed.ModelFrom);
        Assert.Null(billed.EffortFrom);
        Assert.Null(billed.RowModel);
        Assert.Null(billed.RowEffort);
        Assert.Null(billed.PickSide);
        Assert.Null(billed.PickBy);
    }

    private static async Task<WorkLogEntryRequest> BilledAsync(WorkModelChoiceDto? choice, string model, string effort)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", modelChoice: choice), h.Root, model, effort, quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        await claim.ReleaseAsync();
        return billed;
    }

    /// <summary>
    /// HA-245: <see cref="IncrementReport.EndedInReview"/> is the board's own
    /// read of whether the ticket is sitting in the review column right now,
    /// taken in the same call <see cref="IncrementReport.Ended"/> is - not the
    /// playbook's stale target.
    /// </summary>
    [Fact]
    public async Task EndedInReview_is_set_from_the_boards_own_read_after_the_session()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review", inReview: true));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.EndedInReview);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_posted_row_carries_requests_peak_context_and_prompt_chars()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1");

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 5, cacheRead: 5));
            onLine?.Invoke(Fixtures.AssistantUsage("msg-2", input: 100, output: 1, cacheCreate: 50, cacheRead: 50));
            onLine?.Invoke(Fixtures.ToolUse("Read", new { file_path = "src/a.cs" }));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal(2, billed.Requests);
        Assert.Equal(200, billed.PeakContextTokens);
        Assert.Equal(Prompt.Compose(work).Length, billed.PromptChars);
        Assert.Equal([("src/a.cs", 1)], billed.Reads!.Select(r => (r.Path, r.Count)));

        await claim.ReleaseAsync();
    }

    // ---- HA-222: the clamp ----

    [Fact]
    public async Task Crossing_the_playbooks_budget_writes_the_clamp_file_once()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: 1) };
        string? clamp = null;

        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            clamp = Path.Combine(Path.GetDirectoryName(request.HookSettings)!, "clamp.json");

            // 600,000 + 500,000 = 1,100,000 tokens, past the one-million budget.
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 600_000, output: 500_000));
            Assert.True(File.Exists(clamp));
            var fact = System.Text.Json.JsonDocument.Parse(File.ReadAllText(clamp)).RootElement;
            Assert.Equal(1_100_000, fact.GetProperty("tokens").GetInt64());
            Assert.Equal(1, fact.GetProperty("requests").GetInt64());

            // A further line past the cross does not write it again.
            onLine?.Invoke(Fixtures.AssistantUsage("msg-2", input: 10, output: 10));
            Assert.Equal(1_100_000, System.Text.Json.JsonDocument.Parse(File.ReadAllText(clamp)).RootElement.GetProperty("tokens").GetInt64());

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.NotNull(clamp);
        await claim.ReleaseAsync();
    }

    // ---- HA-223: the budget file, for a --quiet session's own hook to read ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_playbook_with_a_budget_gets_the_budget_file_before_the_quiet_streamed_split(bool quiet)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: 2) };
        string? budgetPath = null;

        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            budgetPath = Path.Combine(Path.GetDirectoryName(request.HookSettings)!, "budget");
            Assert.True(File.Exists(budgetPath));
            Assert.Equal("2000000", File.ReadAllText(budgetPath));

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```")));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet, claim, default);

        Assert.NotNull(budgetPath);
        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_playbook_with_no_budget_never_gets_a_budget_file()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: null) };
        string? budgetPath = null;

        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            budgetPath = Path.Combine(Path.GetDirectoryName(request.HookSettings)!, "budget");
            Assert.False(File.Exists(budgetPath));

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.NotNull(budgetPath);
        await claim.ReleaseAsync();
    }

    // ---- HA-222: the clamp ----

    [Theory]
    [InlineData(null)]
    [InlineData(10)]
    public async Task A_run_that_never_reaches_its_budget_or_has_none_never_writes_the_clamp_file(int? budget)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: budget) };
        string? clamp = null;

        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            clamp = Path.Combine(Path.GetDirectoryName(request.HookSettings)!, "clamp.json");

            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20));
            Assert.False(File.Exists(clamp));

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.NotNull(clamp);
        Assert.False(File.Exists(clamp));
        await claim.ReleaseAsync();
    }

    // ---- HA-335: the hard limit ----

    [Fact]
    public async Task Crossing_the_hard_limit_stops_the_streamed_session_and_reports_it()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: 5) };
        CancellationToken ct = default;

        h.Sessions.Behaviour = (_, onLine, sessionCt) =>
        {
            ct = sessionCt;

            // 7,000,000 + 500,000 = 7,500,000 tokens, exactly the hard limit a
            // 5M-token budget carries (budget * 3 / 2).
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            Assert.True(ct.IsCancellationRequested);
            Assert.Contains(h.Say.Said, l => l.Contains("the hard limit was hit at 7.5M tokens; stopping the session", StringComparison.Ordinal));

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.HardLimited);
        Assert.Equal(7_500_000, report.HardLimitedAtTokens);
        Assert.Equal(1, report.HardLimitedAtRequests);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_hard_stop_fires_once_not_on_every_further_line_past_the_cross()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: 5) };

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            Assert.Equal(1, h.Say.Said.Count(l => l.Contains("the hard limit was hit", StringComparison.Ordinal)));

            // A further line past the cross neither fires the line again nor
            // moves the recorded fact.
            onLine?.Invoke(Fixtures.AssistantUsage("msg-2", input: 10, output: 10));
            Assert.Equal(1, h.Say.Said.Count(l => l.Contains("the hard limit was hit", StringComparison.Ordinal)));

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Equal(7_500_000, report.HardLimitedAtTokens);
        await claim.ReleaseAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(10)]
    public async Task A_run_that_never_reaches_15x_its_budget_or_has_none_never_sets_HardLimited(int? budget)
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1") with { Playbook = Fixtures.Playbook(budget: budget) };

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.HardLimited);
        Assert.Null(report.HardLimitedAtTokens);

        await claim.ReleaseAsync();
    }

    [Fact]
    public void HardLimited_reads_as_its_own_sentence_whether_or_not_anything_was_filed()
    {
        var withoutFiling = new IncrementReport { Key = "AER-1", From = "In Progress", To = "In Review", HardLimitedAtTokens = 7_500_000 };
        Assert.Equal("the hard limit was hit at 7.5M tokens, its continuation could not be filed", withoutFiling.Outcome);

        var withFiling = new IncrementReport
        {
            Key = "AER-1", From = "In Progress", To = "In Review", HardLimitedAtTokens = 7_500_000, Filed = ["AER-2"],
        };
        Assert.Equal("the hard limit was hit at 7.5M tokens, filed 1 under it", withFiling.Outcome);
    }

    [Fact]
    public async Task A_hard_limited_report_does_not_enter_the_stall_flagging_path_even_on_a_second_stall_in_a_row()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        var work = Fixtures.Work("AER-1", letGo: 1) with { Playbook = Fixtures.Playbook(budget: 5) };

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1, children: []));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Stalled);
        Assert.True(report.HardLimited);

        // The clamp's own comment still goes up - this task leaves that alone -
        // but the stall-flagging path that a second stall in a row would
        // otherwise take does not: no question, and no comment about the
        // ticket being left where it was found.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/questions"));
        Assert.DoesNotContain(h.Wire.To("POST", "/api/issues/AER-1/comments"),
            c => c.Body.Contains("in a row to leave this ticket here", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_quiet_run_posts_null_requests_and_peak_context_but_a_known_prompt_length()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        var work = Fixtures.Work("AER-1");

        h.Sessions.Behaviour = (_, _, _) =>
            Task.FromResult(new SessionResult(0, Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```")));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: true, claim, default);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Null(billed.Requests);
        Assert.Null(billed.PeakContextTokens);
        Assert.Equal(Prompt.Compose(work).Length, billed.PromptChars);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-116: a minute of Hatch not answering costs nothing. Two blips on the
    /// post-session read - a 503 and a 502 - are ridden out inside
    /// <see cref="HatchClient.Send"/> itself, so the increment never even sees
    /// a failure: it reads as moved, with no stall comment and no flag, exactly
    /// as if the outage had never happened.
    /// </summary>
    [Fact]
    public async Task A_post_session_read_that_fails_twice_then_answers_still_reads_as_moved()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Once("GET", "/api/work/AER-1", HttpStatusCode.ServiceUnavailable);
        h.Wire.Once("GET", "/api/work/AER-1", HttpStatusCode.BadGateway);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        // Advances the fake clock past the backoff the two blips cost - real
        // milliseconds spent polling so the call's own seconds never have to
        // be.
        await ClockDriver.DriveAsync(clock, running, TimeSpan.FromSeconds(15));

        var report = await running;

        Assert.True(report.Moved);
        Assert.Equal("In Progress -> In Review", report.Outcome);
        Assert.Null(report.Flag);
        Assert.Equal(3, h.Wire.Count("GET", "/api/work/AER-1"));

        // A stall comment here would flag another runner's increment as ours,
        // exactly as it does today for a read that answers on the first try -
        // there is nothing here for anybody to see.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-118: the first increment in a row to leave a ticket where it found
    /// it is let go quietly - one comment, no question - rather than flagged.
    /// Most of the time whatever happened is weather, and a retry a few
    /// minutes later just works, so the ticket goes straight back onto the
    /// board rather than costing a person a trip to answer a question about it.
    /// </summary>
    [Fact]
    public async Task A_ticket_that_did_not_move_is_let_go_the_first_time()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Stalled);
        Assert.True(report.LetGo);
        Assert.Equal("let go", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);

        // It ran to the end and moved nothing: no reason of its own to give.
        Assert.Null(report.ReleaseReason);

        // One comment naming the session, and no question: the ticket is free
        // for the very next pass to try again.
        var written = h.Wire.To("POST", "/api/issues/AER-1/comments");
        Assert.Single(written);
        Assert.Contains("let it go", written[0].Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
        Assert.Contains("the session ended without moving it", written[0].Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", written[0].Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
        Assert.Null(written[0].Read<CommentCreateRequest>().Kind);

        await claim.ReleaseAsync();
    }

    // ---- HA-3178: a pinned .NET SDK is met before a development session ----

    /// <summary>
    /// An increment on a checkout whose <c>global.json</c> pins an SDK, with <c>dotnet --version</c>
    /// answering <paramref name="answers"/> in turn. Returns what the board was told and how many times
    /// the muxer was asked.
    /// </summary>
    private static async Task<(IReadOnlyList<string> Comments, int Probes, int Spawns, List<string> Installs)> PinnedAsync(
        WorkDto work, IReadOnlyList<ProbeResult> answers, (bool Ok, string Line) install, bool pinned = true,
        (string Id, string? Why)? before = null, Action<IncrementReport, (string Id, string? Why)?>? after = null,
        (string Id, string? Why)? declaredBefore = null)
    {
        using var h = new Harness();
        if (pinned) File.WriteAllText(Path.Combine(h.Root, "global.json"), """{ "sdk": { "version": "10.0.100" } }""");

        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        var probes = 0;
        var installs = new List<string>();
        var pins = new GlobalJson(h.Say)
        {
            DotnetVersion = (_, _) => Task.FromResult(answers[Math.Min(probes++, answers.Count - 1)]),
            Install = (argument, _) =>
            {
                installs.Add(argument);
                return Task.FromResult(install);
            },
            InstallDirectory = () => "/toolchains/dotnet",
            AfterInstall = () => { },
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", work);
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        if (before is { } held) h.Runtime.Installs.Record(InstallSlot.Pin, held.Id, held.Why);
        if (declaredBefore is { } declared) h.Runtime.Installs.Record(InstallSlot.Declared, declared.Id, declared.Why);

        var report = await (h.Runtime with { Pins = pins }).Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default);

        after?.Invoke(report, h.Runtime.InstallAnswer());

        await claim.ReleaseAsync(report.ReleaseOutcome);

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments")
            .Select(call => call.Read<CommentCreateRequest>().Body).ToList();
        return (comments, probes, h.Sessions.Spawned.Count, installs);
    }

    private static WorkDto Implementation() =>
        Fixtures.Work("AER-1", from: "To Do", to: "In Progress", failStatusName: "In Progress");

    private static ProbeResult Fails() => new(true, 145, "A compatible .NET SDK was not found.");

    private static ProbeResult Answers() => new(true, 0, "10.0.100");

    [Fact]
    public async Task An_implementation_step_with_an_unmet_pin_installs_it_says_so_on_the_ticket_and_spawns()
    {
        var (comments, probes, spawns, installs) = await PinnedAsync(
            Implementation(), [Fails(), Answers()], (true, "hatch: installed dotnet 10.0.100"));

        Assert.Equal(["dotnet@10.0.100"], installs);
        Assert.Equal(2, probes);
        Assert.Equal(1, spawns);
        Assert.Contains(
            "Installed .NET SDK 10.0.100 to /toolchains/dotnet, which this repository's global.json pins.", comments);
    }

    [Fact]
    public async Task A_failed_install_is_one_comment_in_the_failed_install_shape_and_the_session_still_starts()
    {
        var (comments, _, spawns, _) = await PinnedAsync(
            Implementation(), [Fails()], (false, "hatch: could not install dotnet 10.0.100 - the download answered 404"));

        Assert.Equal(1, spawns);
        Assert.Single(comments, "hatch: could not install dotnet 10.0.100 - the download answered 404");
    }

    [Fact]
    public async Task A_step_that_does_not_build_probes_nothing()
    {
        var breakdown = Fixtures.Work("AER-1", from: "Backlog", to: "To Do", failStatusName: "In Progress");

        var (comments, probes, spawns, installs) = await PinnedAsync(
            breakdown, [Fails()], (true, "hatch: installed dotnet 10.0.100"));

        Assert.Equal(0, probes);
        Assert.Empty(installs);
        Assert.Equal(1, spawns);
        Assert.DoesNotContain(comments, body => body.Contains(".NET SDK", StringComparison.Ordinal) || body.Contains("dotnet", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_review_step_that_is_not_conflict_or_build_work_probes_nothing()
    {
        var merge = Fixtures.Work("AER-1", from: "In Review", to: "Done", failStatusName: "In Progress");

        var (_, probes, _, installs) = await PinnedAsync(merge, [Fails()], (true, "hatch: installed dotnet 10.0.100"));

        Assert.Equal(0, probes);
        Assert.Empty(installs);
    }

    [Fact]
    public async Task A_checkout_with_no_pin_is_not_asked()
    {
        var (comments, probes, spawns, _) = await PinnedAsync(
            Implementation(), [Fails()], (true, "hatch: installed dotnet 10.0.100"), pinned: false);

        Assert.Equal(0, probes);
        Assert.Equal(1, spawns);
        Assert.DoesNotContain(comments, body => body.Contains(".NET SDK", StringComparison.Ordinal));
    }

    // ---- HA-3189: a failed install is reported ----

    private const string NoSdk = "hatch: could not install dotnet 10.0.100 - the download answered 404";

    [Fact]
    public async Task An_unmet_pin_is_recorded_for_the_beat_named_on_the_release_and_the_session_still_starts()
    {
        IncrementReport? report = null;
        (string Id, string? Why)? answer = null;

        var (_, _, spawns, _) = await PinnedAsync(
            Implementation(), [Fails()], (false, NoSdk), after: (r, a) => (report, answer) = (r, a));

        Assert.Equal(1, spawns);
        Assert.Equal(("dotnet", NoSdk), answer);
        Assert.Equal(new ReleaseFailure(RunnerFailureKinds.Install, $"dotnet: {NoSdk}"), report!.ReleaseFailure);
        Assert.Equal("Could not install dotnet 10.0.100", report.InstallLine);
    }

    [Fact]
    public async Task A_pin_that_is_installed_clears_the_failure()
    {
        IncrementReport? report = null;
        (string Id, string? Why)? answer = null;

        await PinnedAsync(
            Implementation(), [Fails(), Answers()], (true, "hatch: installed dotnet 10.0.100"),
            before: ("dotnet", NoSdk), after: (r, a) => (report, answer) = (r, a));

        Assert.Equal(("dotnet", (string?)null), answer);
        Assert.Null(report!.ReleaseFailure);
        Assert.Equal("Installed dotnet 10.0.100", report.InstallLine);
    }

    [Fact]
    public async Task A_pin_already_met_clears_the_failure_and_says_nothing_in_the_banner()
    {
        IncrementReport? report = null;
        (string Id, string? Why)? answer = null;

        await PinnedAsync(
            Implementation(), [Answers()], (false, NoSdk),
            before: ("dotnet", NoSdk), after: (r, a) => (report, answer) = (r, a));

        Assert.Equal(("dotnet", (string?)null), answer);
        Assert.Null(report!.InstallLine);
    }

    [Fact]
    public async Task A_checkout_with_no_pin_leaves_a_standing_failure_alone()
    {
        (string Id, string? Why)? answer = null;

        await PinnedAsync(
            Implementation(), [Fails()], (false, NoSdk), pinned: false,
            before: ("dotnet", NoSdk), after: (_, a) => answer = a);

        Assert.Equal(("dotnet", NoSdk), answer);
    }

    [Fact]
    public async Task A_second_increment_on_the_same_unmet_pin_still_reports_it_failing()
    {
        using var h = new Harness();
        File.WriteAllText(Path.Combine(h.Root, "global.json"), """{ "sdk": { "version": "10.0.100" } }""");
        var pins = new GlobalJson(h.Say)
        {
            DotnetVersion = (_, _) => Task.FromResult(Fails()),
            Install = (_, _) => Task.FromResult((false, NoSdk)),
            AfterInstall = () => { },
        };
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Implementation());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));
        var increment = (h.Runtime with { Pins = pins }).Increment();

        await increment.RunAsync(Implementation(), h.Root, "opus", "high", quiet: false, claim, default);

        // Another project's met pin ended it meanwhile; this one is still unmet.
        h.Runtime.Installs.Record(InstallSlot.Pin, "dotnet", null);
        var again = await increment.RunAsync(Implementation(), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Equal(("dotnet", NoSdk), h.Runtime.InstallAnswer());
        Assert.Null(again.InstallLine);
        await claim.ReleaseAsync();
    }

    // ---- HA-3191: the declared side's failure outlives the pin side's fine ----

    [Fact]
    public async Task A_declared_install_failure_for_dotnet_stays_failing_through_a_run_whose_pin_is_met()
    {
        (string Id, string? Why)? answer = null;

        await PinnedAsync(
            Implementation(), [Answers()], (true, "hatch: installed dotnet 10.0.100"),
            declaredBefore: ("dotnet", NoSdk), after: (_, a) => answer = a);

        Assert.Equal(("dotnet", NoSdk), answer);
    }

    // ---- HA-2287: what the CLI said when a session never started ----

    private const string LimitSentence = "You've hit your limit · resets 3pm";
    private const string RefusalSentence = "API Error: Fable 5.1 requires usage credits. Switch to another model to continue.";

    /// <summary>
    /// An increment whose session writes nothing to stdout and exits 0, with
    /// <paramref name="stderr"/> as everything it said, on a ticket that stays
    /// where it was found. <paramref name="letGo"/> is how many in a row went
    /// before it.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> NeverStartedAsync(
        IReadOnlyList<string> stderr, int letGo = 0, FakeAdapter? adapter = null, string model = "opus",
        bool quiet = false, int exitCode = 0)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(exitCode, "", Stderr: stderr));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: letGo));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        var runtime = adapter is null ? h.Runtime : h.Runtime with { Adapter = adapter };
        var report = await runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: letGo), h.Root, model, "high", quiet, claim, default);

        await claim.ReleaseAsync(report.ReleaseOutcome);
        return (report, h);
    }

    private static string CommentBody(Harness h) =>
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments")).Read<CommentCreateRequest>().Body;

    [Fact]
    public async Task A_session_that_never_started_is_released_unstarted_with_one_comment_carrying_what_the_cli_said()
    {
        var (report, h) = await NeverStartedAsync(["boom"]);
        using var _ = h;

        Assert.False(report.Started);
        Assert.Equal("boom", report.Kept);
        Assert.Equal("boom", report.KeptLast);
        Assert.True(report.Unstarted);
        Assert.Equal(ClaimOutcomes.Unstarted, report.ReleaseOutcome);
        Assert.Equal(new ReleaseFailure(RunnerFailureKinds.AgentNotStarting, "boom"), report.ReleaseFailure);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);

        var body = CommentBody(h);
        Assert.Contains("could not start its agent on this runner and left AER-1 untouched", body, StringComparison.Ordinal);
        Assert.Contains("```\nboom\n```", body, StringComparison.Ordinal);
        Assert.EndsWith("It exited 0.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("let it go", body, StringComparison.Ordinal);
        Assert.DoesNotContain("resume", body, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Equal("the agent never started - the CLI said \"boom\"", report.Outcome);
    }

    [Fact]
    public async Task A_session_that_never_started_is_not_flagged_however_many_let_go_before_it()
    {
        var (report, h) = await NeverStartedAsync(["first", "boom"], letGo: 1);
        using var _ = h;

        Assert.True(report.Unstarted);
        Assert.Equal(ClaimOutcomes.Unstarted, report.ReleaseOutcome);
        Assert.Null(report.Flag);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains("```\nfirst\nboom\n```", CommentBody(h), StringComparison.Ordinal);
        Assert.EndsWith(" - the CLI said \"boom\"", report.Outcome, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_comment_for_a_session_that_never_started_says_how_it_exited()
    {
        var (report, h) = await NeverStartedAsync(["boom"], exitCode: 1);
        using var _ = h;

        Assert.True(report.Unstarted);
        Assert.EndsWith("It exited 1.", CommentBody(h), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_never_started_and_said_nothing_has_no_fence()
    {
        var (report, h) = await NeverStartedAsync([]);
        using var _ = h;

        Assert.True(report.Unstarted);
        Assert.Equal(new ReleaseFailure(RunnerFailureKinds.AgentNotStarting, "the agent started no session"), report.ReleaseFailure);
        Assert.Equal("the agent never started", report.Outcome);
        Assert.DoesNotContain("```", CommentBody(h), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quiet_session_that_never_started_is_not_unstarted_and_keeps_the_let_go()
    {
        var (report, h) = await NeverStartedAsync(["boom"], quiet: true);
        using var _ = h;

        Assert.False(report.Unstarted);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.Error, report.ReleaseReason);
        Assert.Contains("the session ended before it started", CommentBody(h), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_usage_limit_on_stderr_is_recognised_as_when_it_is_in_a_result_event()
    {
        var (report, h) = await NeverStartedAsync([LimitSentence]);
        using var _ = h;

        Assert.False(report.Started);
        Assert.True(report.UsageLimited);
        Assert.False(report.Unstarted);
        Assert.Equal(ClaimOutcomes.UsageLimited, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
    }

    [Fact]
    public async Task A_model_refusal_on_stderr_is_released_unservable()
    {
        var (report, h) = await NeverStartedAsync([RefusalSentence], model: "fable");
        using var _ = h;

        Assert.True(report.Unservable);
        Assert.False(report.Unstarted);
        Assert.Equal(ClaimOutcomes.Unservable, report.ReleaseOutcome);
    }

    [Fact]
    public async Task What_a_session_that_never_started_said_is_what_the_recogniser_is_asked_about_on_exit_zero()
    {
        var adapter = new FakeAdapter();
        var (_, h) = await NeverStartedAsync(["boom"], adapter: adapter);
        using var _ = h;

        Assert.Equal("boom", adapter.LimitAskedAbout);
    }

    [Fact]
    public async Task What_the_cli_said_is_scrubbed_before_it_reaches_a_comment()
    {
        var stderr = new List<string> { "using hatch_ak_abc123 to call home" };
        stderr.AddRange(Enumerable.Range(1, 41).Select(i => $"line {i}"));
        stderr.Add(new string('x', 2000));

        var (report, h) = await NeverStartedAsync(stderr);
        using var _ = h;

        var body = CommentBody(h);
        Assert.DoesNotContain("hatch_ak_abc123", body, StringComparison.Ordinal);
        Assert.DoesNotContain("line 1\n", body, StringComparison.Ordinal);
        Assert.Contains("line 3", body, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 201), body, StringComparison.Ordinal);
        Assert.Equal(40, report.Kept.Split('\n').Length);
    }

    [Fact]
    public async Task A_session_that_started_keeps_nothing_extra_whatever_its_stderr_said()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            return Task.FromResult(new SessionResult(0, "", Stderr: ["warning: something"]));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Started);
        Assert.Equal("", report.Kept);
        Assert.Equal("", report.KeptLast);
        Assert.DoesNotContain("warning: something", CommentBody(h), StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_second_stall_in_a_row_of_a_quiet_run_that_never_started_carries_what_the_cli_said_and_the_tally_quotes_its_last_line()
    {
        var (report, h) = await NeverStartedAsync(["first", "boom"], letGo: 1, quiet: true);
        using var _ = h;

        Assert.Equal("flagged", report.Flag);
        Assert.Contains("The CLI said:\n\n```\nfirst\nboom\n```", CommentBody(h), StringComparison.Ordinal);
        Assert.EndsWith(" - the CLI said \"boom\"", report.Outcome, StringComparison.Ordinal);
    }

    // ---- HA-2290: a signed-out agent pauses the runner at once ----

    private const string ClaudeSignedOutSentence = "Failed to authenticate: OAuth session expired and could not be refreshed";

    /// <summary>
    /// An increment whose session started - a result event arrived - and that
    /// result was an error naming <paramref name="text"/>, on a ticket that
    /// stays where it was found.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> AuthFailedMidStreamAsync(
        string text, int letGo = 0, FakeAdapter? adapter = null)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke($"FAKE-ERROR-RESULT fake-session-1|{text}");
            return Task.FromResult(new SessionResult(1, "", Stderr: []));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: letGo));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        var report = await (h.Runtime with { Adapter = adapter ?? new FakeAdapter() }).Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: letGo), h.Root, "opus", "high", quiet: false, claim, default);

        await claim.ReleaseAsync(report.ReleaseOutcome);
        return (report, h);
    }

    [Fact]
    public async Task A_result_event_naming_a_sign_in_failure_pauses_the_ticket_at_once_with_one_comment()
    {
        var (report, h) = await AuthFailedMidStreamAsync(ClaudeSignedOutSentence);
        using var _ = h;

        Assert.True(report.AuthFailed);
        Assert.False(report.Unstarted);
        Assert.Equal(ClaimOutcomes.Unstarted, report.ReleaseOutcome);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);
        Assert.Equal(ClaudeSignedOutSentence, report.AuthFailedLine);
        Assert.Equal(new ReleaseFailure(RunnerFailureKinds.AgentSignedOut, ClaudeSignedOutSentence), report.ReleaseFailure);

        var body = CommentBody(h);
        Assert.Contains("signed out", body, StringComparison.Ordinal);
        Assert.Contains("needs signing in again", body, StringComparison.Ordinal);
        Assert.Contains(ClaudeSignedOutSentence, body, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    [Fact]
    public async Task A_sign_in_failure_on_stderr_with_no_stream_event_pauses_the_ticket_the_same_way()
    {
        var (report, h) = await NeverStartedAsync(["Not logged in"], exitCode: 1);
        using var _ = h;

        Assert.True(report.AuthFailed);
        Assert.False(report.Unstarted);
        Assert.Equal(ClaimOutcomes.Unstarted, report.ReleaseOutcome);
        Assert.False(report.LetGo);

        var body = CommentBody(h);
        Assert.Contains("signed out", body, StringComparison.Ordinal);
        Assert.Contains("needs signing in again", body, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    [Fact]
    public async Task A_usage_limit_wins_over_a_sign_in_failure()
    {
        var adapter = new FakeAdapter { Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session") };
        var (report, h) = await NeverStartedAsync(["Not logged in"], adapter: adapter);
        using var _ = h;

        Assert.True(report.UsageLimited);
        Assert.False(report.AuthFailed);
        Assert.Equal(ClaimOutcomes.UsageLimited, report.ReleaseOutcome);
    }

    [Fact]
    public async Task A_model_refusal_wins_over_a_sign_in_failure()
    {
        var adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised("Fable 5.1", null) };
        var (report, h) = await NeverStartedAsync(["Not logged in"], adapter: adapter, model: "fable");
        using var _ = h;

        Assert.True(report.Unservable);
        Assert.False(report.AuthFailed);
    }

    private static RunnerOmissionDto Omitting(string runner, string? reason = "needs a GPU") =>
        new(runner, reason, runner, DateTimeOffset.UnixEpoch, null);

    /// <summary>
    /// What a session that ran <c>hatch recuse</c> leaves behind, and the wire a
    /// test of it needs: the issue read after the session carries
    /// <paramref name="after"/>, and nothing moved. Comments and stalls are
    /// mocked so a wrongly written one is seen, not a 404.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> RecusedAsync(
        int letGo, IReadOnlyList<RunnerOmissionDto> after, IssueDto? dispatched = null, bool readFails = false,
        string endedIn = "In Progress")
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: endedIn));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));
        if (readFails) h.Wire.Reply("GET", "/api/issues/AER-1", HttpStatusCode.InternalServerError);
        else h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1") with { OmittedRunnersOwn = after });

        var work = Fixtures.Work("AER-1", letGo: letGo, issue: dispatched);
        var report = await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default, runnerName: "rall");

        await claim.ReleaseAsync();
        return (report, h);
    }

    /// <summary>
    /// A session that ran <c>hatch recuse</c> ends as a recusal - said, not
    /// commented, not stalled - and the claim is released <c>recused</c>.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_session_that_recused_ends_the_increment_without_a_stall(int letGo)
    {
        var (report, h) = await RecusedAsync(letGo, [Omitting("rall")]);
        using var _ = h;

        Assert.Equal(ClaimOutcomes.Recused, report.ReleaseOutcome);
        Assert.Equal("recused", report.Flag);
        Assert.True(report.Recused);
        Assert.False(report.LetGo);
        Assert.Contains("recused itself (needs a GPU)", report.Outcome, StringComparison.Ordinal);

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains(h.Say.Said, l => l.Contains("rall recused itself (needs a GPU), going on to the next", StringComparison.Ordinal));
        Assert.Equal(0, report.ExitCode);
    }

    /// <summary>A name the dispatch already carried is somebody's earlier call, not this session's.</summary>
    [Fact]
    public async Task A_runner_already_omitted_at_dispatch_is_not_a_recusal()
    {
        var already = Fixtures.Issue("AER-1") with { OmittedRunnersOwn = [Omitting("rall")] };
        var (report, h) = await RecusedAsync(0, [Omitting("rall")], dispatched: already);
        using var _ = h;

        Assert.False(report.Recused);
        Assert.True(report.LetGo);
        Assert.Equal("let go", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
    }

    [Fact]
    public async Task Another_runner_newly_omitted_is_not_a_recusal()
    {
        var (report, h) = await RecusedAsync(0, [Omitting("somebody-else")]);
        using var _ = h;

        Assert.False(report.Recused);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
    }

    /// <summary>A read that fails is not a recusal: the stall is judged exactly as before, with one complaint.</summary>
    [Fact]
    public async Task A_failed_read_after_the_session_is_not_a_recusal()
    {
        var (report, h) = await RecusedAsync(0, [], readFails: true);
        using var _ = h;

        Assert.False(report.Recused);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.NotEmpty(h.Say.Complained);
    }

    /// <summary>A session that recused but also moved the ticket did work: the end-of-increment verdict wins.</summary>
    [Fact]
    public async Task A_recused_session_that_moved_the_ticket_still_worked()
    {
        var (report, h) = await RecusedAsync(0, [Omitting("rall")], endedIn: "In Review");
        using var _ = h;

        Assert.True(report.Moved);
        Assert.True(report.Recused);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    private static IssueEventDto SplitOff(long id, string actor, object payload) =>
        new(id, actor, "split_off", JsonSerializer.SerializeToElement(payload), DateTimeOffset.UnixEpoch);

    private static IssueEventDto Made(long id, string actor = "rall", string to = "AER-40") =>
        SplitOff(id, actor, new { role = "made", from = "AER-1", to });

    /// <summary>
    /// A session that ran <c>hatch split</c>: the ticket's history reads <paramref name="before"/>
    /// at dispatch and <paramref name="after"/> once it ends, and the new epic says what it took.
    /// Comments and stalls are mocked so a wrongly written one is seen, not a 404.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> SplitAsync(
        IReadOnlyList<IssueEventDto> before, IReadOnlyList<IssueEventDto> after,
        string endedIn = "In Progress", int letGo = 0, string? said = null)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: endedIn));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));
        h.Wire.Once("GET", "/api/issues/AER-1/events", HttpStatusCode.OK,
            JsonSerializer.Serialize(before, Fixtures.Json));
        h.Wire.Json("GET", "/api/issues/AER-1/events", after);
        h.Wire.Json("GET", "/api/issues/AER-40/events",
            new[] { SplitOff(90, "rall", new { role = "new", from = "AER-1", to = "AER-40", setAside = 2 }) });

        if (said is not null)
        {
            h.Sessions.Behaviour = (_, onLine, _) =>
            {
                onLine?.Invoke(Fixtures.Init());
                onLine?.Invoke(Fixtures.Result(said: said));
                return Task.FromResult(new SessionResult(0, ""));
            };
        }

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: letGo), h.Root, "opus", "high", quiet: false, claim, default, runnerName: "rall");

        await claim.ReleaseAsync();
        return (report, h);
    }

    [Theory]
    [InlineData("In Progress", 0)]
    [InlineData("In Progress", 1)]
    [InlineData("In Review", 0)]
    public async Task A_session_that_split_worked_whether_or_not_its_ticket_moved(string endedIn, int letGo)
    {
        var (report, h) = await SplitAsync([], [Made(10)], endedIn, letGo);
        using var _ = h;

        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Contains("split, 2 set aside in AER-40", report.Outcome, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.All(h.Wire.To("GET", "/api/issues/AER-1/events"), c => Assert.Equal("?kind=split_off", c.Query));
    }

    [Fact]
    public async Task A_session_that_split_and_wrote_no_work_log_is_still_not_stalled()
    {
        var (report, h) = await SplitAsync([], [Made(10)], said: "no fence here");
        using var _ = h;

        Assert.False(report.Stalled);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Contains("it split, 2 set aside in AER-40", report.Outcome, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    private static IssueEventDto Declined(long id, string actor = "rall") =>
        new(id, actor, "split_declined", null, DateTimeOffset.UnixEpoch);

    /// <summary>
    /// A session sent to split a marked ticket, which stays in its column whatever it does. What the board holds
    /// at dispatch and afterwards is read by kind, the first read of a kind being the dispatch's.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> MarkedAsync(
        IReadOnlyList<IssueEventDto> splitsAfter, IReadOnlyList<IssueEventDto> declinesAfter)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        var work = Fixtures.Work("AER-1", from: "Backlog", to: "Backlog", kind: WorkKinds.Split);
        var reads = new Dictionary<string, int>();

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", work);
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));
        h.Wire.Serve("GET", "/api/issues/AER-1/events", call =>
        {
            var seen = reads[call.Query] = reads.GetValueOrDefault(call.Query) + 1;
            IReadOnlyList<IssueEventDto> events = seen == 1 ? []
                : call.Query == "?kind=split_declined" ? declinesAfter : splitsAfter;
            return JsonSerializer.Serialize(events, Fixtures.Json);
        });
        h.Wire.Json("GET", "/api/issues/AER-40/events",
            new[] { SplitOff(90, "rall", new { role = "new", from = "AER-1", to = "AER-40", setAside = 2 }) });

        var report = await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default, runnerName: "rall");

        await claim.ReleaseAsync();
        return (report, h);
    }

    [Fact]
    public async Task A_session_that_declined_to_split_worked_and_left_the_ticket_in_its_column()
    {
        var (report, h) = await MarkedAsync([], [Declined(10)]);
        using var _ = h;

        Assert.True(report.MarkedToSplit);
        Assert.True(report.Declined);
        Assert.False(report.Moved);
        Assert.False(report.Stalled);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.StartsWith("declined to split it", report.Outcome, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    [Fact]
    public async Task A_session_that_split_a_marked_ticket_worked_and_says_it_split_it()
    {
        var (report, h) = await MarkedAsync([Made(10)], []);
        using var _ = h;

        Assert.False(report.Declined);
        Assert.True(report.Split);
        Assert.False(report.Stalled);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Equal("split it, 2 set aside in AER-40", report.Outcome);
    }

    [Fact]
    public async Task A_marked_session_that_neither_split_nor_declined_is_a_stall()
    {
        var (report, h) = await MarkedAsync([], []);
        using var _ = h;

        Assert.False(report.Declined);
        Assert.True(report.Stalled);
        Assert.NotEqual(ClaimOutcomes.Worked, report.ReleaseOutcome);
    }

    [Fact]
    public async Task A_decline_another_name_made_is_not_this_runners()
    {
        var (report, h) = await MarkedAsync([], [Declined(10, actor: "someone-else")]);
        using var _ = h;

        Assert.False(report.Declined);
        Assert.True(report.Stalled);
    }

    [Fact]
    public async Task A_split_by_an_unmarked_session_still_says_split_and_not_split_it()
    {
        var (report, h) = await SplitAsync([], [Made(10)]);
        using var _ = h;

        Assert.False(report.MarkedToSplit);
        Assert.Equal("split, 2 set aside in AER-40", report.Outcome);
    }

    /// <summary>
    /// A cut writes the event with the criteria that moved, and for a claimed key a <c>made</c> event of the same
    /// instant naming the new epic - or the half itself, where the ticket was cut alone.
    /// </summary>
    [Theory]
    [InlineData("AER-40", "In Progress", 1)]
    [InlineData("AER-40", "In Review", 2)]
    [InlineData("AER-52", "In Progress", 1)]
    [InlineData("AER-52", "In Review", 2)]
    public async Task A_session_that_cut_its_ticket_worked_and_counts_the_criteria(string epic, string endedIn, int moved)
    {
        var criteria = Enumerable.Range(1, moved).Select(n => new { number = n, text = "one" }).ToArray();
        var cut = SplitOff(11, "rall", new { role = epic == "AER-52" ? "original" : "cut", from = "AER-1", to = "AER-52", criteria });

        var (report, h) = await SplitAsync([], [Made(10, to: epic), cut], endedIn, letGo: 1);
        using var _ = h;

        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.False(report.Stalled);
        var said = moved == 1 ? "split, 1 criterion set aside in AER-52" : "split, 2 criteria set aside in AER-52";
        Assert.Contains(said, report.Outcome, StringComparison.Ordinal);
        Assert.Equal(new SplitMade("AER-52", moved, Criteria: true), Assert.Single(report.Splits));
        if (endedIn != "In Progress") Assert.Contains($"-> {endedIn}", report.Outcome, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    /// <summary>A split already on the ticket, or another runner's, is not this session's work.</summary>
    [Theory]
    [InlineData(true, "rall")]
    [InlineData(false, "somebody-else")]
    public async Task An_older_or_another_actors_split_is_not_counted(bool alreadyThere, string actor)
    {
        var made = Made(10, actor);
        var (report, h) = await SplitAsync(alreadyThere ? [made] : [], [made]);
        using var _ = h;

        Assert.False(report.Split);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
    }

    /// <summary>The second increment in a row to do the same is flagged exactly as every stall used to be.</summary>
    [Fact]
    public async Task A_ticket_that_did_not_move_a_second_time_in_a_row_is_flagged_where_a_person_will_see_it()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Equal("flagged", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);

        // A comment naming the session and mentioning this is the second
        // increment in a row, and the mark that actually stops the next pass
        // spending the same money the same way.
        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("second increment in a row", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        var marked = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains("without moving it", marked.Read<StallRequest>().Why, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1183: a plain increment's own board-read verdict already knows the
    /// ticket moved, and a session that wrote no work-log title does not get
    /// to override that any more - the move stands, the claim is released as
    /// worked, and the missing fence is left for the work-log row to mark,
    /// not for a stall comment.
    /// </summary>
    [Fact]
    public async Task A_session_with_no_work_log_title_is_not_a_stall_when_the_board_shows_it_moved()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "no fence here"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1, from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.False(report.Stalled);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);

        // No stall mark and no let-go comment - the missing fence is the
        // work-log row's to show, not a reason to ask a person to look.
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1183: the same as above, when the board shows a child filed
    /// instead of a move - filing is progress whether or not the session
    /// said so.
    /// </summary>
    [Fact]
    public async Task A_session_with_no_work_log_title_is_not_a_stall_when_the_board_shows_a_child_filed()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "no fence here"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", letGo: 1, children: [Fixtures.Card("AER-2")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.Stalled);
        Assert.Single(report.Filed);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);

        // The missing fence still shows up in the console/tally outcome text,
        // since the ticket never moved and so has no "X -> Y" of its own to
        // report instead.
        Assert.Equal("the session wrote no work-log, and it filed 1 under it", report.Outcome);

        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1183: a result event that came back <c>is_error</c> gets the same
    /// treatment as a missing title - the board's own move still stands.
    /// </summary>
    [Fact]
    public async Task A_titled_result_that_errored_is_not_a_stall_when_the_board_shows_it_moved()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```", error: true));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1, from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.False(report.Stalled);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);

        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1183: the half of the acceptance criterion the three tests above
    /// don't cover - a session that wrote no work-log title, and genuinely
    /// neither moved the ticket nor filed a child under it, still stalls
    /// exactly as it always has.
    /// </summary>
    [Fact]
    public async Task A_session_with_no_work_log_title_that_neither_moved_nor_filed_is_still_a_stall()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "no fence here"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Stalled);
        Assert.False(report.Moved);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);

        // Nothing here distinguishes a missing fence from any other plain
        // stall - the board shows no move and no filed child, which is the
        // whole of what a stall ever needed.
        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        var body = written.Read<CommentCreateRequest>().Body;
        Assert.Contains("left this issue where it found it", body, StringComparison.Ordinal);

        var marked = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains("without moving it", marked.Read<StallRequest>().Why, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-127: a ticket that did not move but gained children it did not have
    /// at dispatch is not a stall - it is progress, measured against the
    /// dispatch's own children. Neither let-go nor flagged, and no comment at
    /// all: the new keys speak for themselves.
    /// </summary>
    [Fact]
    public async Task A_ticket_that_did_not_move_but_filed_children_is_not_a_stall()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", children: [Fixtures.Card("AER-2"), Fixtures.Card("AER-3")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Equal(["AER-2", "AER-3"], report.Filed);
        Assert.Equal("filed 2 under it", report.Outcome);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);

        // Neither a stall comment nor a question - filing is progress, and
        // nothing here needs a person's eye.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    private static CapabilityDto Capability(long id, long? verdict) =>
        new(id, (int)id, "It holds.", "Look.", null, "It holds.", "hatch", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            verdict is null ? "not_checked" : "holds",
            verdict is null ? null : new CapabilityVerdictDto(verdict.Value, id, "holds", "the trunk", "abc123", "hatch", DateTimeOffset.UnixEpoch),
            []);

    /// <summary>An ambition under a pass: the row's from and to column are one.</summary>
    private static WorkDto PassWork(int letGo = 0) =>
        Fixtures.Work("AER-1", issue: Fixtures.Issue("AER-1", type: "ambition"), letGo: letGo) with
        {
            ToStatus = Fixtures.Status(3, "In Progress"),
        };

    /// <summary>
    /// Wires a pass: the board's capabilities before the session and after it, the
    /// ambition where it was, and nothing said by the session but its work-log.
    /// </summary>
    private static async Task<(IncrementReport Report, Harness H)> PassAsync(
        long?[] before, long?[] after, int letGo = 0,
        Func<Harness, Task<Claim>>? hold = null,
        FakeTimeProvider? clock = null,
        FakeAdapter? adapter = null,
        Func<WorkDto, WorkDto>? shape = null,
        Action<Harness>? configure = null)
    {
        var h = clock is null ? new Harness() : new Harness(clock: clock);
        var claim = hold is null ? (await HoldingAsync(h, "AER-1", Guid.NewGuid())).Claim : await hold(h);
        var work = shape?.Invoke(PassWork(letGo)) ?? PassWork(letGo);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", PassWork(letGo));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Reply("PUT", "/api/issues/AER-1/stall", HttpStatusCode.OK, "{}");

        // The first read is the dispatch's, then the board answers with the second from then on.
        h.Wire.Once("GET", "/api/issues/AER-1/capabilities", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(before.Select((v, i) => Capability(i + 1, v)).ToList(), Fixtures.Json));
        h.Wire.Json("GET", "/api/issues/AER-1/capabilities", after.Select((v, i) => Capability(i + 1, v)).ToList());

        configure?.Invoke(h);

        var runtime = adapter is null ? h.Runtime : h.Runtime with { Adapter = adapter };
        var running = runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);

        // A fake clock does not move by itself: advance it past the watcher's
        // own deadline rather than waiting out the real seconds.
        for (var i = 0; clock is not null && i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(10));
        await claim.ReleaseAsync();
        return (report, h);
    }

    /// <summary>
    /// HA-2525: a pass that records a verdict and moves nothing did the work the
    /// row asks. Released worked, no let-go comment, and not a stall.
    /// </summary>
    [Fact]
    public async Task A_pass_that_judged_a_capability_and_moved_nothing_worked()
    {
        var (report, h) = await PassAsync(before: [null, 7, null], after: [null, 9, 10]);
        using var _ = h;

        Assert.Equal([2, 3], report.Judged);
        Assert.Empty(report.Filed);
        Assert.Equal("judged 2 capabilities, carved nothing", report.Outcome);
        Assert.False(report.Moved);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    // ---- HA-3163: a pass cut short does not hold its ambition ----

    /// <summary>
    /// What every cut-short pass shares: the verdicts it recorded still show,
    /// it is not released worked (the board counts only worked rows as a pass),
    /// and it writes no stall mark and no comment.
    /// </summary>
    private static void AssertCutShort(IncrementReport report, Harness h, bool commentOk = false, string? outcome = null)
    {
        Assert.Equal([2, 3], report.Judged);
        Assert.Empty(report.Filed);
        Assert.Equal(outcome, report.ReleaseOutcome);
        Assert.NotEqual(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        if (!commentOk) Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
    }

    [Fact]
    public async Task A_pass_that_judged_and_ran_out_of_usage_is_not_released_worked()
    {
        var (report, h) = await PassAsync(
            before: [null, 7, null], after: [null, 9, 10],
            adapter: new FakeAdapter { Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session") },
            configure: h => h.Sessions.Behaviour = (_, onLine, _) =>
            {
                onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
                return Task.FromResult(new SessionResult(0, ""));
            });
        using var _ = h;

        Assert.True(report.UsageLimited);
        AssertCutShort(report, h, outcome: ClaimOutcomes.UsageLimited);
    }

    [Fact]
    public async Task A_pass_that_judged_and_lost_its_lease_is_not_released_worked()
    {
        var (report, h) = await PassAsync(
            before: [null, 7, null], after: [null, 9, 10],
            configure: h =>
            {
                h.Wire.Replace("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict, "\"this claim was taken over\"");
                h.Sessions.Behaviour = FakeSessions.UntilStopped();
            });
        using var _ = h;

        Assert.True(report.LostLease);
        AssertCutShort(report, h);
    }

    [Fact]
    public async Task A_pass_that_judged_and_went_quiet_is_not_released_worked()
    {
        var (report, h) = await PassAsync(
            before: [null, 7, null], after: [null, 9, 10],
            hold: h => HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2),
            clock: new FakeTimeProvider(DateTimeOffset.UtcNow),
            configure: h => h.Sessions.Behaviour = FakeSessions.UntilStopped());
        using var _ = h;

        Assert.True(report.QuietStopped);
        AssertCutShort(report, h);
    }

    [Fact]
    public async Task A_pass_that_judged_and_crossed_the_hard_limit_is_not_released_worked()
    {
        var (report, h) = await PassAsync(
            before: [null, 7, null], after: [null, 9, 10],
            shape: work => work with { Playbook = Fixtures.Playbook(budget: 5) },
            configure: h => h.Sessions.Behaviour = (_, onLine, _) =>
            {
                onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
                onLine?.Invoke(Fixtures.Result(said: "```work-log\nJudged some\n\nIn detail.\n```"));
                return Task.FromResult(new SessionResult(0, ""));
            });
        using var _ = h;

        Assert.True(report.HardLimited);
        AssertCutShort(report, h, commentOk: true);
    }

    /// <summary>Criterion 4: carving an epic is work, however the session ended.</summary>
    [Fact]
    public async Task A_pass_that_carved_an_epic_and_ran_out_of_usage_is_still_worked()
    {
        var (report, h) = await PassAsync(
            before: [null, 7, null], after: [null, 9, 10],
            adapter: new FakeAdapter { Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session") },
            configure: h =>
            {
                h.Wire.Replace("GET", "/api/work/AER-1", HttpStatusCode.OK,
                    System.Text.Json.JsonSerializer.Serialize(PassWork() with { Children = [Fixtures.Card("AER-2")] }, Fixtures.Json));
                h.Sessions.Behaviour = (_, onLine, _) =>
                {
                    onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
                    return Task.FromResult(new SessionResult(0, ""));
                };
            });
        using var _ = h;

        Assert.True(report.UsageLimited);
        Assert.Equal(["AER-2"], report.Filed);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
    }

    [Fact]
    public async Task A_pass_that_judged_a_capability_says_nothing_of_itself_when_it_ran_to_its_end()
    {
        // Criterion 3: the full run, untouched by the guard.
        var (report, h) = await PassAsync(before: [null, 7, null], after: [null, 9, 10]);
        using var _ = h;

        Assert.False(report.UsageLimited || report.LostLease || report.QuietStopped || report.HardLimited);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
    }

    [Fact]
    public async Task A_pass_that_judged_one_capability_says_so_in_the_singular()
    {
        var (report, h) = await PassAsync(before: [null], after: [4]);
        using var _ = h;

        Assert.Equal("judged 1 capability, carved nothing", report.Outcome);
    }

    [Fact]
    public async Task A_second_pass_that_judged_is_not_flagged_for_the_one_before_it()
    {
        var (report, h) = await PassAsync(before: [3], after: [8], letGo: 1);
        using var _ = h;

        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
    }

    [Fact]
    public async Task A_pass_that_recorded_no_verdict_and_moved_nothing_is_still_a_stall()
    {
        var (report, h) = await PassAsync(before: [null, 7], after: [null, 7]);
        using var _ = h;

        Assert.Empty(report.Judged);
        Assert.True(report.Stalled);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("left AER-1 where it found it and let it go", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
    }

    /// <summary>An ambition dispatched to answer a question on one of its children: moves nothing, and answers or declines.</summary>
    private static WorkDto AnswerWork(bool answering = true) =>
        PassWork() with
        {
            Kind = WorkKinds.Answer,
            Answering = answering
                ? new WorkQuestionDto("AER-2", "A child", 41, "Which?", null, "build", "agent", DateTimeOffset.UnixEpoch)
                : null,
        };

    private static async Task<(IncrementReport Report, Harness H)> AnswerAsync(bool answering)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", AnswerWork(answering));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Reply("PUT", "/api/issues/AER-1/stall", HttpStatusCode.OK, "{}");
        h.Wire.Json("GET", "/api/issues/AER-1/capabilities", new List<CapabilityDto>());

        var report = await h.Runtime.Increment().RunAsync(
            AnswerWork(answering), h.Root, "opus", "high", quiet: false, claim, default);
        await claim.ReleaseAsync();
        return (report, h);
    }

    [Fact]
    public async Task An_answering_increment_that_moves_and_files_nothing_is_released_worked()
    {
        var (report, h) = await AnswerAsync(answering: true);
        using var _ = h;

        Assert.False(report.Moved);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Equal("answered or declined the question on AER-2", report.Outcome);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("GET", "/api/issues/AER-1/capabilities"));
    }

    [Fact]
    public async Task An_answering_increments_work_log_row_names_the_question()
    {
        var (_, h) = await AnswerAsync(answering: true);
        using var _h = h;

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Equal(41, billed.QuestionId);
    }

    [Fact]
    public async Task The_same_dispatch_with_no_question_still_stalls_and_names_none()
    {
        var (report, h) = await AnswerAsync(answering: false);
        using var _ = h;

        Assert.True(report.Stalled);
        Assert.NotEqual(ClaimOutcomes.Worked, report.ReleaseOutcome);

        var billed = h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>();
        Assert.Null(billed.QuestionId);
    }

    /// <summary>A marked issue on the design row: it starts and ends in the same column.</summary>
    private static WorkDto DesignWork(bool designed) =>
        Fixtures.Work("AER-1", from: "Backlog", to: "Backlog", issue: Fixtures.Issue("AER-1", type: "story") with
        {
            DesignDoneAt = designed ? DateTimeOffset.UnixEpoch : null,
        }) with
        {
            Playbook = Fixtures.Playbook() with { Designs = true },
        };

    private static async Task<(IncrementReport Report, Harness H)> DesignAsync(bool recorded)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", DesignWork(designed: recorded));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Reply("PUT", "/api/issues/AER-1/stall", HttpStatusCode.OK, "{}");

        var report = await h.Runtime.Increment().RunAsync(
            DesignWork(designed: false), h.Root, "opus", "high", quiet: false, claim, default);
        await claim.ReleaseAsync();
        return (report, h);
    }

    [Fact]
    public async Task A_design_increment_that_records_designed_and_stays_in_its_column_is_released_worked()
    {
        var (report, h) = await DesignAsync(recorded: true);
        using var _ = h;

        Assert.True(report.Designed);
        Assert.False(report.Moved);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.StartsWith("designed it", report.Outcome, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
    }

    [Fact]
    public async Task A_design_increment_that_changes_nothing_is_still_a_stall()
    {
        var (report, h) = await DesignAsync(recorded: false);
        using var _ = h;

        Assert.False(report.Designed);
        Assert.True(report.Stalled);
        Assert.NotEqual(ClaimOutcomes.Worked, report.ReleaseOutcome);
    }

    /// <summary>An ambition dispatched to work out a change, naming two epics: moves nothing, and records an outcome on each.</summary>
    private static WorkDto ChangeWork(bool changing = true) =>
        PassWork() with
        {
            Changing = changing
                ? new WorkChangeDto(
                    91, [],
                    [
                        new WorkChangeEpicDto("AER-5", "Card payments", "In Progress", [1]),
                        new WorkChangeEpicDto("AER-6", "Old ledger", "Backlog", []),
                    ])
                : null,
        };

    private static ChangeDto ChangeWith(params string[] outcomes) =>
        new(
            91, DateTimeOffset.UnixEpoch, false, null, [],
            outcomes.Select(e => new ChangeOutcomeDto(
                91, 91, e, "A title", "In Progress", "carries_on", "Why.", "agent", DateTimeOffset.UnixEpoch, null)).ToList());

    private static async Task<(IncrementReport Report, Harness H)> ChangeAsync(
        bool changing, IReadOnlyList<ChangeDto>? changes = null, bool changesFail = false)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", ChangeWork(changing));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Reply("PUT", "/api/issues/AER-1/stall", HttpStatusCode.OK, "{}");
        h.Wire.Json("GET", "/api/issues/AER-1/capabilities", new List<CapabilityDto>());
        if (changesFail) h.Wire.Reply("GET", "/api/issues/AER-1/changes", HttpStatusCode.InternalServerError, "boom");
        else h.Wire.Json("GET", "/api/issues/AER-1/changes", changes ?? []);

        var report = await h.Runtime.Increment().RunAsync(
            ChangeWork(changing), h.Root, "opus", "high", quiet: false, claim, default);
        await claim.ReleaseAsync();
        return (report, h);
    }

    [Fact]
    public async Task A_change_increment_with_an_outcome_on_every_epic_is_released_worked()
    {
        var (report, h) = await ChangeAsync(changing: true, [ChangeWith("AER-5", "AER-6")]);
        using var _ = h;

        Assert.True(report.ChangeWorkedOut);
        Assert.Empty(report.ChangeMissing);
        Assert.False(report.Moved);
        Assert.False(report.Stalled);
        Assert.False(report.LetGo);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Equal("change 91 worked out, outcomes recorded on 2 epics", report.Outcome);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Empty(h.Wire.To("GET", "/api/issues/AER-1/capabilities"));
    }

    [Fact]
    public async Task A_change_increment_missing_one_epics_outcome_is_a_stall_that_names_the_epic()
    {
        var (report, h) = await ChangeAsync(changing: true, [ChangeWith("AER-5")]);
        using var _ = h;

        Assert.False(report.ChangeWorkedOut);
        Assert.Equal(["AER-6"], report.ChangeMissing);
        Assert.True(report.Stalled);
        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Contains("change 91 still has no outcome for AER-6", report.Outcome, StringComparison.Ordinal);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("left AER-1 where it found it and let it go", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_increment_that_could_not_read_the_change_is_neither_worked_nor_a_stall()
    {
        var (report, h) = await ChangeAsync(changing: true, changesFail: true);
        using var _ = h;

        Assert.False(report.ChangeWorkedOut);
        Assert.Empty(report.ChangeMissing);
        Assert.False(report.Stalled);
        Assert.Contains("not known", report.Flag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_increment_whose_change_is_gone_from_the_board_is_not_a_stall_either()
    {
        var (report, h) = await ChangeAsync(changing: true, [ChangeWith("AER-5", "AER-6") with { Id = 92 }]);
        using var _ = h;

        Assert.False(report.ChangeWorkedOut);
        Assert.False(report.Stalled);
        Assert.Contains("not known", report.Flag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_increments_work_log_row_names_the_change_and_a_passs_row_names_none()
    {
        var (_, h) = await ChangeAsync(changing: true, [ChangeWith("AER-5", "AER-6")]);
        using var _h = h;
        Assert.Equal(91, h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>().ChangeEventId);

        var (_, pass) = await ChangeAsync(changing: false);
        using var _p = pass;
        Assert.Null(pass.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>().ChangeEventId);
    }

    [Fact]
    public async Task A_pass_whose_capabilities_could_not_be_read_afterwards_is_not_called_a_stall_on_that_account()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", PassWork());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Reply("PUT", "/api/issues/AER-1/stall", HttpStatusCode.OK, "{}");
        h.Wire.Reply("GET", "/api/issues/AER-1/capabilities", HttpStatusCode.InternalServerError, "boom");

        var report = await h.Runtime.Increment().RunAsync(
            PassWork(), h.Root, "opus", "high", quiet: false, claim, default);

        // Nothing was known to have been judged, so the column decides, as it always did.
        Assert.Empty(report.Judged);
        Assert.True(report.Stalled);
        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-224: a session that writes <see cref="SessionHooks.Clamp"/> - whichever
    /// hook or callback did it - is read back onto the report once the session
    /// ends, the ticket is told about it in one comment, and the outcome reads
    /// as clamped rather than a plain "filed N under it".
    /// </summary>
    [Fact]
    public async Task A_clamped_session_that_filed_work_but_did_not_move_reports_clamped_and_comments_once()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            var clamp = Path.Combine(Path.GetDirectoryName(request.HookSettings)!, "clamp.json");
            File.WriteAllText(clamp, """{"tokens":820000,"requests":37}""");

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", children: [Fixtures.Card("AER-2"), Fixtures.Card("AER-3")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Clamped);
        Assert.Equal(820_000, report.ClampedAtTokens);
        Assert.Equal(37, report.ClampedAtRequests);
        Assert.Equal(["AER-2", "AER-3"], report.Filed);
        Assert.Equal("clamped at 820k tokens, filed 2 under it", report.Outcome);
        Assert.False(report.Stalled);

        var written = h.Wire.To("POST", "/api/issues/AER-1/comments");
        Assert.Single(written);
        var body = written[0].Read<CommentCreateRequest>().Body;
        Assert.Contains("820k", body, StringComparison.Ordinal);
        Assert.Contains("37", body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-224, HA-127's own regression anchor: filed work with no clamp still
    /// reads exactly as it did before the clamp existed.
    /// </summary>
    [Fact]
    public async Task A_ticket_that_filed_work_without_a_clamp_reads_as_it_always_did()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", children: [Fixtures.Card("AER-2"), Fixtures.Card("AER-3")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.Clamped);
        Assert.Equal(["AER-2", "AER-3"], report.Filed);
        Assert.Equal("filed 2 under it", report.Outcome);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>A child present at dispatch and gone by the after-read is not filed - only new keys count.</summary>
    [Fact]
    public async Task A_child_that_disappeared_does_not_count_as_filed()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0, children: []));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0, children: [Fixtures.Card("AER-2")]), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Empty(report.Filed);
        Assert.True(report.Stalled);
        Assert.True(report.LetGo);

        await claim.ReleaseAsync();
    }

    /// <summary>A ticket that moved and also filed children reads its arrow, not the filed phrase - Moved wins.</summary>
    [Fact]
    public async Task A_ticket_that_moved_and_filed_children_reads_the_arrow()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", from: "In Review", children: [Fixtures.Card("AER-2")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.Single(report.Filed);
        Assert.Equal("In Progress -> In Review", report.Outcome);

        await claim.ReleaseAsync();
    }

    /// <summary>A conflict increment is still judged by its branch - filing a new child changes nothing there.</summary>
    [Fact]
    public async Task A_conflict_increment_that_still_conflicts_is_stalled_even_if_it_filed_a_child()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        var trunk = new string('a', 40);
        var tip = new string('b', 40);
        var verdict = new Verdict(MergeVerdicts.Conflicted, "main", trunk, "aer-1-thing", tip, ["a.txt"]);
        var found = new Rechecked([new Checked("/checkouts/repo0", verdict)], Unknown: false, Reported: true);
        var conflict = new ConflictRun(found, _ => Task.FromResult(found));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", from: "In Review", children: [Fixtures.Card("AER-2")]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.ConflictWork("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default, conflict: conflict);

        Assert.True(report.Stalled);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_ticket_already_waiting_on_a_question_gets_the_comment_and_not_a_second_question()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        // The question is already open before the increment starts, so the
        // session did not ask it - it is the second increment in a row to
        // leave the ticket where it was, which is what puts this on the
        // flagged path rather than a quiet let-go.
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1, questions: [Fixtures.Question(42)]));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", new[] { Fixtures.Question(42) });
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1, questions: [Fixtures.Question(42)]), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Equal("waiting on a question", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        // The session raised no question of its own this time - the one open
        // is the same one that was already there.
        Assert.Equal(0, report.Asked);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// The session asked its own question on the way out: that already does
    /// everything a stall comment would, so nothing further is written and the
    /// claim reads as having worked rather than been dropped.
    /// </summary>
    [Fact]
    public async Task A_session_that_asked_its_own_question_is_not_let_go_or_flagged()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", new[] { Fixtures.Question(42) });

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Equal(1, report.Asked);
        Assert.False(report.LetGo);
        Assert.Null(report.Flag);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>An erroring session's let-go comment quotes its own result text.</summary>
    [Fact]
    public async Task An_erroring_sessions_let_go_comment_quotes_its_result_text()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(error: true, said: "the build failed on main"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.LetGo);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.Error, report.ReleaseReason);

        var body = h.Wire.To("POST", "/api/issues/AER-1/comments")[0].Read<CommentCreateRequest>().Body;
        Assert.Contains("the session ended with an error", body, StringComparison.Ordinal);
        Assert.Contains("the build failed on main", body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_usage_limit_writes_no_stall_comment_and_asks_nothing()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);
        Assert.True(report.UsageLimitResetKnown);
        Assert.False(report.Moved);
        Assert.Null(report.Flag);
        Assert.Equal(0, report.Asked);
        Assert.Equal(ClaimOutcomes.UsageLimited, report.ReleaseOutcome);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains(h.Say.Said, l => l.Contains("out of Claude usage", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>A limited session that still moved the ticket did work, and says so: worked, not usage-limited.</summary>
    [Fact]
    public async Task A_usage_limit_after_the_ticket_moved_is_released_worked()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);
        Assert.True(report.Moved);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);

        await claim.ReleaseAsync();
    }

    /// <summary>HA-1457: the plain parsed sentence, with nothing else to win, names the parsed branch.</summary>
    [Fact]
    public async Task A_plain_parsed_sentence_prints_the_parsed_branch()
    {
        using var h = new Harness(clock: new FrozenClock(DateTimeOffset.Parse("2026-09-28T22:00:00+00:00")));
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.UsageLimitPassed);
        Assert.Contains(h.Say.Said, l =>
            l.Contains("exhausted-wait set by recognised limit (parsed)", StringComparison.Ordinal) &&
            l.Contains("window=session", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1108: the stream's own <c>rate_limit_event</c> carries the account's
    /// own reset instant, epoch seconds with nothing to parse - and when its
    /// window matches the one the sentence named, it wins over the sentence's
    /// own (zone-parsed) reading. A LiveZoneClock, the same as HA-1107's probe
    /// test, so the runner's own zone is something other than UTC and the
    /// conversion has something to prove.
    /// </summary>
    [Fact]
    public async Task A_weekly_sentence_takes_a_seven_day_events_instant()
    {
        var offset = TimeSpan.FromHours(-4);
        using var h = new Harness(clock: new LiveZoneClock(offset));
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        var streamResetAt = DateTimeOffset.UtcNow.AddDays(3);

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.RateLimitEvent(("seven_day", 1.0, streamResetAt.ToUnixTimeSeconds())));
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your weekly limit · resets Dec 25, 2026 at 11:40pm (UTC)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);
        Assert.Equal("weekly", report.UsageLimitWindow);
        Assert.Equal(streamResetAt.ToUnixTimeSeconds(), report.UsageLimitResetAt!.Value.ToUnixTimeSeconds());
        Assert.Equal(offset, report.UsageLimitResetAt!.Value.Offset);
        Assert.True(report.UsageLimitResetKnown);
        Assert.False(report.UsageLimitPassed);

        // HA-1457: the stream's own window won, and the line says so.
        Assert.Contains(h.Say.Said, l => l.Contains("exhausted-wait set by recognised limit (stream)", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// The same weekly sentence as above, but the stream's latest event only
    /// carries a <c>five_hour</c> window - "session" once <see cref="StreamRender"/>
    /// renames it - which does not match the sentence's "weekly". With no
    /// window of its own to correct from, the sentence's own reading stands
    /// unchanged.
    /// </summary>
    [Fact]
    public async Task A_weekly_sentence_does_not_take_a_five_hour_only_events_instant()
    {
        using var h = new Harness(clock: new LiveZoneClock(TimeSpan.FromHours(-4)));
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        var streamResetAt = DateTimeOffset.UtcNow.AddHours(2);

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.RateLimitEvent(("five_hour", 1.0, streamResetAt.ToUnixTimeSeconds())));
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your weekly limit · resets Dec 25, 2026 at 11:40pm (UTC)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);
        Assert.Equal("weekly", report.UsageLimitWindow);
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 23, 40, 0, TimeSpan.Zero), report.UsageLimitResetAt);
        Assert.True(report.UsageLimitResetKnown);
        Assert.False(report.UsageLimitPassed);

        await claim.ReleaseAsync();
    }

    /// <summary>HA-1457: the sentence's own reset already passed - the line names the passed-retry branch.</summary>
    [Fact]
    public async Task A_reset_that_has_already_passed_prints_the_passed_retry_branch()
    {
        using var h = new Harness(clock: new FrozenClock(DateTimeOffset.Parse("2026-09-28T22:00:00+00:00")));
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 5:00pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimitPassed);
        Assert.Contains(h.Say.Said, l => l.Contains("exhausted-wait set by recognised limit (passed-retry)", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task An_ordinary_error_still_stalls_rather_than_reading_as_a_usage_limit()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(error: true, said: "the build failed on main"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.UsageLimited);
        Assert.True(report.Stalled);
        Assert.Equal("let go", report.Flag);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_quoted_limit_sentence_in_an_ordinary_successful_run_is_not_mistaken_for_one()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            // Talking about this very feature, not reporting a real limit -
            // and the run ends cleanly, exit 0, with no result event lost.
            onLine?.Invoke(
                """{"type":"assistant","message":{"content":[{"type":"text","text":"The sample sentence is You've hit your session limit · resets 7:40pm (America/New_York)"}]}}""");
            return Task.FromResult(new SessionResult(0, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", to: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.UsageLimited);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_crash_with_no_result_event_still_reads_a_real_limit_off_the_assistants_last_words()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            // The stream is cut off before a "result" event ever arrives -
            // the one place a limit hit mid-stream still shows up.
            onLine?.Invoke(
                """{"type":"assistant","message":{"content":[{"type":"text","text":"You've hit your session limit · resets 7:40pm (America/New_York)"}]}}""");
            return Task.FromResult(new SessionResult(1, ""));
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.UsageLimited);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_refused_heartbeat_stops_the_session_and_writes_nothing_past_the_work_log()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim was taken over\"");
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.LostLease);
        Assert.Contains("the claim was taken", report.Flag!, StringComparison.Ordinal);

        // The session was stopped rather than left spending money on a ticket
        // this runner no longer holds.
        Assert.Equal(143, report.ExitCode);

        // A stall comment here would flag another runner's increment as ours,
        // and the ticket did not move because we stopped.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        // The meter reading goes up either way: money was spent on that ticket,
        // and a bill is not a claim to have done the work. (This run was killed
        // before it could report, so there is nothing to post - and that too is
        // said out loud rather than posted as a row of zeros.)
        Assert.Contains(h.Say.Complained, l => l.Contains("no work log entry", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-169: a preemption notice is not a lost lease - the runner still owns
    /// the ticket, so the board read still carries its token, and the work log
    /// is still posted, the direct opposite of the lost-lease test above.
    /// </summary>
    [Fact]
    public async Task A_preemption_notice_puts_the_ticket_down_without_losing_the_lease()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK,
            Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nGot most of the way\n\nAnd then stopped.\n```"));

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }

            return new SessionResult(0, "");
        };

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Preempted);
        Assert.Equal("AER-9", report.PreemptedKey);
        Assert.Equal("Trunk is down", report.PreemptedTitle);
        Assert.False(report.LostLease);
        Assert.True(report.Stalled);
        Assert.Equal(ClaimOutcomes.Preempted, report.ReleaseOutcome);
        Assert.Equal(143, report.ExitCode);

        // This runner still owns the ticket, unlike a lost lease: the board
        // read carries its token.
        Assert.Contains("heldToken", h.Wire.To("GET", "/api/work/AER-1")[0].Query,
            StringComparison.OrdinalIgnoreCase);

        // Money was spent either way, the same as every other path through here.
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/work-log"));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-3701: a conversation's takeover asked for now. The claim is put down from outside, with no
    /// heartbeat in it, and the increment reads it as a preemption that names no ticket.
    /// </summary>
    [Fact]
    public async Task A_claim_put_down_by_a_conversation_ends_the_increment_as_a_preemption_naming_it()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = FakeSessions.UntilStopped(() => Assert.True(claim.PutDown("a conversation took the runner")));

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Preempted);
        Assert.True(report.PreemptedByConversation);
        Assert.Equal("", report.PreemptedKey);
        Assert.False(report.LostLease);
        Assert.Equal(ClaimOutcomes.Preempted, report.ReleaseOutcome);
        Assert.Equal("a conversation took this runner", report.Outcome);

        // Said once: a second put-down finds the notice already raised.
        Assert.False(claim.PutDown("again"));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_run_that_reported_its_bill_before_the_lease_went_still_posts_it()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim has expired\"");
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nGot most of the way\n\nAnd then stopped.\n```"));

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }

            return new SessionResult(0, "");
        };

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.LostLease);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        Assert.Equal("Got most of the way",
            h.Wire.To("POST", "/api/issues/AER-1/work-log")[0].Read<WorkLogEntryRequest>().Title);

        // The board read after a lost lease presents no token: this runner is no
        // longer the holder, and asking as one would be a lie about a lease.
        Assert.DoesNotContain("heldToken", h.Wire.To("GET", "/api/work/AER-1")[0].Query,
            StringComparison.OrdinalIgnoreCase);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-1637: the claim's own quiet window, raced a beat early by the runner
    /// itself rather than waited out on the board's own heartbeat refusal. A
    /// silent session is stopped, and the first time in a row this happens to a
    /// ticket it is let go of quietly - the same ladder any other stall climbs.
    /// </summary>
    [Fact]
    public async Task A_silent_session_is_stopped_for_quiet_and_let_go_the_first_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        // Advances the fake clock past the watcher's own deadline rather than
        // waiting out the real seconds, the same pattern the lost-lease tests
        // above use for the retry backoff.
        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);
        Assert.False(report.LostLease);
        Assert.True(report.LetGo);
        Assert.Equal(143, report.ExitCode);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.Quiet, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        var body = written.Read<CommentCreateRequest>().Body;
        Assert.Contains("without a word", body, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-3555: the same stop as above, but the session had already spent
    /// tokens by the time the quiet watcher stopped it - no result event
    /// ever arrives, and the row the stream counted still reaches the board.
    /// </summary>
    [Fact]
    public async Task A_session_stopped_for_quiet_after_spending_tokens_still_gets_a_work_log_row()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 30, cacheRead: 40));

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }

            return new SessionResult(0, "");
        };

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);

        var posted = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        var row = posted.Read<WorkLogEntryRequest>();
        Assert.Equal("s-1", row.SessionId);
        Assert.False(row.IsError);
        Assert.Null(row.CostUsd);
        Assert.True(row.DurationMs > 0);
        var model = Assert.Single(row.Models!);
        Assert.Equal(10, model.InputTokens);
        Assert.Equal(20, model.OutputTokens);
        Assert.Equal(30, model.CacheCreationTokens);
        Assert.Equal(40, model.CacheReadTokens);
        Assert.Null(model.CostUsd);

        await claim.ReleaseAsync();
    }

    /// <summary>The second time in a row, a quiet stop is flagged exactly like any other stall.</summary>
    [Fact]
    public async Task A_silent_session_stopped_for_quiet_a_second_time_in_a_row_is_flagged()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);
        Assert.False(report.LetGo);
        Assert.Equal("flagged", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.Quiet, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("without a word", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        var marked = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains("without a word", marked.Read<StallRequest>().Why, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>A session that keeps speaking inside every half of the quiet window is never stopped for it.</summary>
    [Fact]
    public async Task A_session_that_speaks_every_half_window_is_never_stopped_for_quiet()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(0.8), clock, ct);
                onLine?.Invoke(Fixtures.ToolUse("Bash", $"step {i}"));
            }

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return new SessionResult(0, "");
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 400 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(report.QuietStopped);
        Assert.True(report.Moved);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// One tool call longer than the quiet window, inside the agent's own tool
    /// timeout, printing nothing: the runner says it is still running, so the
    /// session is not stopped for quiet and finishes.
    /// </summary>
    [Fact]
    public async Task One_long_tool_call_keeps_the_claim_talking_and_the_session_is_not_stopped_for_quiet()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-ui", "t1"));
            await Task.Delay(TimeSpan.FromSeconds(6), clock, ct);
            onLine?.Invoke(Fixtures.ToolResult("t1", "SECRET-OUTPUT"));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return new SessionResult(0, "");
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(10) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        var seen = new List<string>();
        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
            if (claim.Chatter.Line is { } line && (seen.Count == 0 || seen[^1] != line)) seen.Add(line);
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(report.QuietStopped);
        Assert.True(report.Moved);
        Assert.Contains(seen, l => l.StartsWith("still running: Bash  make test-ui, 0m", StringComparison.Ordinal));
        Assert.DoesNotContain(seen, l => l.Contains("SECRET", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>A call that opened and returned is not a call in flight: the quiet that follows is stopped exactly as today.</summary>
    [Fact]
    public async Task A_session_between_tool_calls_gets_no_still_running_chatter_and_is_stopped_for_quiet()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-api", "t1"));
            onLine?.Invoke(Fixtures.ToolResult("t1"));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
            }

            return new SessionResult(143, "");
        };

        var task = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        var seen = new List<string>();
        for (var i = 0; i < 200 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
            if (claim.Chatter.Line is { } line && (seen.Count == 0 || seen[^1] != line)) seen.Add(line);
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);
        Assert.DoesNotContain(seen, l => l.StartsWith("still running", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>A call still open past the agent's tool timeout is hung: the chatter ends, and the window runs out one lapse after the last line.</summary>
    [Fact]
    public async Task A_tool_call_open_past_the_ceiling_stops_the_chatter_and_the_session_is_stopped_for_quiet()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-ui", "t1"));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), clock, ct);
            }
            catch (OperationCanceledException)
            {
            }

            return new SessionResult(143, "");
        };

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(4) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);

        // It talked for as long as the call was inside the ceiling, and was
        // stopped only after the ceiling had passed.
        Assert.True(clock.GetUtcNow() - start > TimeSpan.FromSeconds(4));
        Assert.StartsWith("still running: Bash  make test-ui", claim.Chatter.Line!, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A call still open past the agent's tool timeout, on a claim carrying a
    /// run cap, keeps the chatter going past the ceiling - it is the run cap
    /// that bounds the call here, not the ceiling - so the session is stopped
    /// for run time, never for quiet.
    /// </summary>
    [Fact]
    public async Task A_tool_call_open_past_the_ceiling_on_a_capped_claim_keeps_talking_until_the_run_cap_stops_it()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 12, stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-ui", "t1"));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), clock, ct);
            }
            catch (OperationCanceledException)
            {
            }

            return new SessionResult(143, "");
        };

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(4) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.False(report.QuietStopped);

        // The clock passed the ceiling while the call was still being
        // carried as still-running, not dropped the moment it reached it.
        Assert.True(clock.GetUtcNow() - start > TimeSpan.FromSeconds(4));
        Assert.StartsWith("still running: Bash  make test-ui", claim.Chatter.Line!, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A session whose turn has ended and is woken again by background work,
    /// after longer than the quiet window but inside the agent's tool timeout:
    /// the runner says it is waiting, so the session is not stopped for quiet
    /// and finishes in its next turn.
    /// </summary>
    [Fact]
    public async Task One_long_wait_keeps_the_claim_talking_and_the_session_is_not_stopped_for_quiet()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: ""));
            await Task.Delay(TimeSpan.FromSeconds(6), clock, ct);
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return new SessionResult(0, "");
        };

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(10) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        var seen = new List<string>();
        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
            if (claim.Chatter.Line is { } line && (seen.Count == 0 || seen[^1] != line)) seen.Add(line);
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(report.QuietStopped);
        Assert.True(report.Moved);
        Assert.Contains(seen, l => l.StartsWith("waiting on background work, 0m", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    /// <summary>A wait still going past the agent's tool timeout is hung: the chatter ends, and the window runs out one lapse after the last line.</summary>
    [Fact]
    public async Task A_wait_past_the_ceiling_stops_the_chatter_and_the_session_is_stopped_for_quiet()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: ""));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), clock, ct);
            }
            catch (OperationCanceledException)
            {
            }

            return new SessionResult(143, "");
        };

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(4) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);

        // It talked for as long as the wait was inside the ceiling, and was
        // stopped only after the ceiling had passed.
        Assert.True(clock.GetUtcNow() - start > TimeSpan.FromSeconds(4));
        Assert.StartsWith("waiting on background work", claim.Chatter.Line!, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A wait past the agent's tool timeout, on a claim carrying a run cap,
    /// keeps the chatter going past the ceiling - the run cap bounds it here -
    /// so the session is stopped for run time, never for quiet.
    /// </summary>
    [Fact]
    public async Task A_wait_past_the_ceiling_on_a_capped_claim_keeps_talking_until_the_run_cap_stops_it()
    {
        var start = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(start);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 12, stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: ""));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), clock, ct);
            }
            catch (OperationCanceledException)
            {
            }

            return new SessionResult(143, "");
        };

        var running = h.Runtime with { ToolCeiling = TimeSpan.FromSeconds(4) };
        var task = running.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 400 && !task.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        var report = await task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.False(report.QuietStopped);

        // The clock passed the ceiling while the wait was still being carried.
        Assert.True(clock.GetUtcNow() - start > TimeSpan.FromSeconds(4));
        Assert.StartsWith("waiting on background work", claim.Chatter.Line!, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A heartbeat refused with <c>reason: "quiet"</c> is read the same way a
    /// locally fired watcher is - here with no local watcher at all
    /// (<c>stallLapseSeconds</c> defaults to 0, so none is even started), which
    /// is the server's own quiet-claim rule catching it on its own.
    /// </summary>
    [Fact]
    public async Task A_heartbeat_refused_for_quiet_with_no_local_watcher_reads_the_same_way()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim has gone quiet","reason":"quiet"}""");
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.QuietStopped);
        Assert.False(report.LostLease);
        Assert.True(report.LetGo);
        Assert.Equal(143, report.ExitCode);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.Quiet, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("without a word", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A takeover always wins over a quiet stop, whether or not a local watcher
    /// is running alongside it: the board's own heartbeat refusal is somebody
    /// else holding the ticket now, and nothing quiet-related is written on an
    /// increment that is no longer this runner's to write on.
    /// </summary>
    [Fact]
    public async Task A_takeover_wins_over_a_quiet_watcher_running_alongside_it()
    {
        using var h = new Harness();
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 300);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim was taken over","reason":"taken"}""");
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.LostLease);
        Assert.False(report.QuietStopped);
        Assert.Contains("the claim was taken", report.Flag!, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    /// <summary>A quiet stop that still moved the ticket releases worked, with no reason - the same as any other stall that moved it.</summary>
    [Fact]
    public async Task A_quiet_stop_after_the_ticket_already_moved_releases_worked_with_no_reason()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithLapseAsync(h, "AER-1", Guid.NewGuid(), stallLapseSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.QuietStopped);
        Assert.True(report.Moved);
        Assert.False(report.Stalled);
        Assert.Equal(ClaimOutcomes.Worked, report.ReleaseOutcome);
        Assert.Null(report.ReleaseReason);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        await claim.ReleaseAsync();
    }

    // ---- HA-2143: the claim's own run-time cap, raced the same way the quiet window is ----

    /// <summary>
    /// A chattering session never goes quiet, so only the run-time watcher can
    /// stop it - at the playbook's own cap, timed from the take. The first time
    /// in a row this happens to a ticket it is let go of quietly, the same
    /// ladder a quiet stop climbs.
    /// </summary>
    [Fact]
    public async Task A_chattering_session_is_stopped_for_run_time_and_let_go_the_first_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 2, stallLapseSeconds: 600);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.Chattering();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.False(report.QuietStopped);
        Assert.False(report.LostLease);
        Assert.True(report.LetGo);
        Assert.Equal(143, report.ExitCode);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.RunTime, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("this playbook's run limit is 2s", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>A quiet run is capped the same way: the run-time watcher covers both paths.</summary>
    [Fact]
    public async Task A_chattering_quiet_run_is_capped_the_same_way()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.Chattering();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: true, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.Equal(ClaimLostReasons.RunTime, report.ReleaseReason);

        await claim.ReleaseAsync();
    }

    /// <summary>A check increment is capped the same way too.</summary>
    [Fact]
    public async Task A_chattering_check_increment_is_capped_the_same_way()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0, isCheck: true));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.Chattering();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0, isCheck: true), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.Equal(ClaimLostReasons.RunTime, report.ReleaseReason);

        await claim.ReleaseAsync();
    }

    /// <summary>No cap - zero on the take - starts no watcher at all, and a chattering session just runs to completion.</summary>
    [Fact]
    public async Task No_run_limit_starts_no_watcher_and_the_session_runs_to_completion()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.False(report.RunTimeStopped);
        Assert.True(report.Moved);

        await claim.ReleaseAsync();
    }

    /// <summary>The second time in a row, a run-time stop is flagged exactly like any other stall.</summary>
    [Fact]
    public async Task A_chattering_session_stopped_for_run_time_a_second_time_in_a_row_is_flagged()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        var claim = await HoldingWithRunLimitAsync(h, "AER-1", Guid.NewGuid(), maxRunSeconds: 2);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 1));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = FakeSessions.Chattering();

        var running = h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 1), h.Root, "opus", "high", quiet: false, claim, default);

        for (var i = 0; i < 200 && !running.IsCompleted; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var report = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(report.RunTimeStopped);
        Assert.False(report.LetGo);
        Assert.Equal("flagged", report.Flag);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.RunTime, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("this playbook's run limit is 2s", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        var marked = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Contains("this playbook's run limit is 2s", marked.Read<StallRequest>().Why, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A heartbeat refused with <c>reason: "run-time"</c> is read the same way a
    /// locally fired watcher is - here with no local watcher at all (no cap on
    /// the take), which is the server's own run-time rule catching it on its own.
    /// </summary>
    [Fact]
    public async Task A_heartbeat_refused_for_run_time_with_no_local_watcher_reads_the_same_way()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim has run past its playbook's limit","reason":"run-time"}""");
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", letGo: 0));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", "/api/issues/AER-1/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", letGo: 0), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.RunTimeStopped);
        Assert.False(report.QuietStopped);
        Assert.False(report.LostLease);
        Assert.True(report.LetGo);
        Assert.Equal(143, report.ExitCode);
        Assert.Equal(ClaimOutcomes.Dropped, report.ReleaseOutcome);
        Assert.Equal(ClaimLostReasons.RunTime, report.ReleaseReason);

        var written = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("this playbook's run limit is", written.Read<CommentCreateRequest>().Body, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    private const string ReleaseNotePath = "/api/issues/AER-1/release-note";
    private const string WorkLogPath = "/api/issues/AER-1/work-log";
    private const string NoteAndLog = "```release-note\nShipped it.\n```\n```work-log\nDid a thing\n```";

    private static void SaysNoteAndLog(Harness h) =>
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: NoteAndLog));
            return Task.FromResult(new SessionResult(0, ""));
        };

    private static void StubTheBoard(Harness h)
    {
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", WorkLogPath, Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
    }

    [Fact]
    public async Task The_release_note_is_posted_under_the_claim_before_the_work_log_row()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        StubTheBoard(h);
        h.Wire.Json("PUT", ReleaseNotePath, Fixtures.Issue("AER-1"));
        SaysNoteAndLog(h);

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        var put = Assert.Single(h.Wire.To("PUT", ReleaseNotePath));
        Assert.Equal("Shipped it.", put.Read<ReleaseNoteRequest>().Note);
        Assert.Contains($"heldToken={token}", put.Query, StringComparison.OrdinalIgnoreCase);

        var calls = h.Wire.Calls.ToList();
        Assert.True(
            calls.FindIndex(c => c.Route == $"PUT {ReleaseNotePath}") < calls.FindIndex(c => c.Route == $"POST {WorkLogPath}"));
        Assert.True(h.Say.Mentions("release note"));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_release_note_block_naming_an_issue_is_put_to_that_issue_under_the_tasks_claim()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        var (claim, _) = await HoldingAsync(h, "AER-1", token);
        StubTheBoard(h);
        h.Wire.Json("PUT", "/api/issues/AER-2/release-note", Fixtures.Issue("AER-2"));
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: "```release-note AER-2\nShipped it.\n```\n```work-log\nDid a thing\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1", releaseNoteFor: "AER-2"), h.Root, "opus", "high", quiet: false, claim, default);

        var put = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-2/release-note"));
        Assert.Equal("Shipped it.", put.Read<ReleaseNoteRequest>().Note);
        Assert.Contains($"heldToken={token}", put.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(h.Wire.To("PUT", ReleaseNotePath));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_session_that_wrote_no_release_note_posts_none()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        StubTheBoard(h);

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Empty(h.Wire.To("PUT", ReleaseNotePath));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_release_note_is_not_posted_after_the_lease_went()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim has expired\"");
        h.Wire.Json("POST", WorkLogPath, Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("PUT", ReleaseNotePath, Fixtures.Issue("AER-1"));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(said: NoteAndLog));

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }

            return new SessionResult(0, "");
        };

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.LostLease);
        Assert.Single(h.Wire.To("POST", WorkLogPath));
        Assert.Empty(h.Wire.To("PUT", ReleaseNotePath));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_refused_release_note_does_not_fail_the_increment()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        StubTheBoard(h);
        h.Wire.Reply("PUT", ReleaseNotePath, HttpStatusCode.Conflict, "\"this issue is not claimed\"");
        SaysNoteAndLog(h);

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(report.Moved);
        Assert.Single(h.Wire.To("POST", WorkLogPath));
        Assert.Contains(h.Say.Complained, l => l.Contains("release note", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_line_the_session_is_inside_of_reaches_the_board()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        List<string?> Carried() => h.Wire.To("POST", "/api/issues/AER-1/claim/heartbeat")
            .Select(c => c.Read<ClaimHeartbeatRequest>().Chatter)
            .Where(c => c is not null)
            .ToList();

        static bool Says(List<string?> lines) =>
            lines.Any(c => c!.Contains("make test-api", StringComparison.Ordinal));

        h.Sessions.Behaviour = async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-api"));

            // Inside the tool use until a heartbeat has carried it, rather than
            // for a span long enough that one usually has - Harness.Eventually's
            // rule, which this test is the one place that was not keeping. The
            // beat is 25ms and the old wait was eight of them, so a loaded
            // machine that missed the window failed a test about whether the
            // line reaches the board at all. Bounded and not asserted here: the
            // assertion after the run is what judges it, and a failure there
            // reads as the missing line rather than as a crashed session.
            var waited = Stopwatch.StartNew();
            try
            {
                while (!Says(Carried()) && waited.ElapsedMilliseconds < 5_000)
                {
                    await Task.Delay(Harness.Beat, ct);
                }
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }

            onLine?.Invoke(Fixtures.Result());
            return new SessionResult(0, "");
        };

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Contains(Carried(), c => c!.Contains("make test-api", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_run_that_never_said_what_it_spent_posts_no_row_of_zeros()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            return Task.FromResult(new SessionResult(1, ""));
        };

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        Assert.Contains(h.Say.Complained, l => l.Contains("no work log entry", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }
    // ---- Hearing a message sent while it works ----

    private static async Task<(IncrementReport Report, Claim Claim)> RunWithAsync(Harness h, WorkDto work)
    {
        var (claim, _) = await HoldingAsync(h, work.Issue.Key, Guid.NewGuid());
        h.Wire.Reply("POST", $"/api/issues/{work.Issue.Key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", $"/api/issues/{work.Issue.Key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/work/{work.Issue.Key}", Fixtures.Work(work.Issue.Key, from: "In Review"));
        h.Wire.Json("GET", $"/api/issues/{work.Issue.Key}/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(work, h.Root, "opus", "high", quiet: false, claim, default);
        return (report, claim);
    }

    [Fact]
    public async Task The_spawned_session_is_given_a_settings_file_outside_the_checkout_with_both_hooks()
    {
        using var h = new Harness();
        string? path = null, text = null;
        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            path = request.HookSettings;
            text = path is null ? null : File.ReadAllText(path);
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        var (_, claim) = await RunWithAsync(h, Fixtures.Work("AER-1"));

        Assert.NotNull(path);
        Assert.False(path!.StartsWith(h.Root, StringComparison.Ordinal), "the settings file is inside the checkout");
        Assert.StartsWith(h.Temp, path, StringComparison.Ordinal);

        var hooks = System.Text.Json.JsonDocument.Parse(text!).RootElement.GetProperty("hooks");
        var step = hooks.GetProperty("PostToolUse")[0];
        Assert.Equal("*", step.GetProperty("matcher").GetString());
        var stepHook = step.GetProperty("hooks")[0];
        Assert.Equal("command", stepHook.GetProperty("type").GetString());
        Assert.Equal(10, stepHook.GetProperty("timeout").GetInt32());
        Assert.Contains("inbox \"AER-1\" --hook post-tool-use --stamp ", stepHook.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.Contains(Path.Combine(Path.GetDirectoryName(path)!, "inbox.stamp"), stepHook.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.Contains(Path.Combine(Path.GetDirectoryName(path)!, "clamp.json"), stepHook.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.Contains(Path.Combine(Path.GetDirectoryName(path)!, "budget"), stepHook.GetProperty("command").GetString(), StringComparison.Ordinal);

        var stop = hooks.GetProperty("Stop")[0].GetProperty("hooks")[0];
        Assert.Equal(10, stop.GetProperty("timeout").GetInt32());
        Assert.Contains("inbox \"AER-1\" --hook stop", stop.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.EndsWith(
            $"--clamp \"{Path.Combine(Path.GetDirectoryName(path)!, "clamp.json")}\" --budget \"{Path.Combine(Path.GetDirectoryName(path)!, "budget")}\"",
            stop.GetProperty("command").GetString(), StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_hooks_directory_is_gone_after_the_run_and_the_checkout_was_never_written_to()
    {
        using var h = new Harness();
        string? directory = null;
        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            directory = Path.GetDirectoryName(request.HookSettings);
            Assert.True(Directory.Exists(directory));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };
        var before = Directory.GetFileSystemEntries(h.Root, "*", SearchOption.AllDirectories).Order().ToList();

        var (_, claim) = await RunWithAsync(h, Fixtures.Work("AER-1"));

        Assert.NotNull(directory);
        Assert.False(Directory.Exists(directory));
        Assert.Equal(before, Directory.GetFileSystemEntries(h.Root, "*", SearchOption.AllDirectories).Order().ToList());

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_hooks_directory_is_gone_when_the_session_is_stopped_too()
    {
        using var h = new Harness();
        string? directory = null;
        h.Sessions.Behaviour = (request, onLine, ct) =>
        {
            directory = Path.GetDirectoryName(request.HookSettings);
            return FakeSessions.UntilStopped()(request, onLine, ct);
        };
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict, "\"taken\"");
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.NotNull(directory);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task Unread_messages_are_marked_by_id_before_the_session_is_spawned()
    {
        using var h = new Harness();
        var spawnedAfter = -1;
        h.Wire.Json("POST", "/api/issues/AER-1/messages/deliver", new[] { Fixtures.Message(7), Fixtures.Message(9) });
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            spawnedAfter = h.Wire.Count("POST", "/api/issues/AER-1/messages/deliver");
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        var (_, claim) = await RunWithAsync(
            h, Fixtures.Work("AER-1", messages: [Fixtures.Message(7), Fixtures.Message(9)]));

        Assert.Equal(1, spawnedAfter);
        var marked = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/messages/deliver")).Read<MessageDeliverRequest>();
        Assert.Equal([7L, 9L], marked.Ids);

        // And they were said in the prompt the session was handed.
        Assert.Contains("use the other table", h.Sessions.Spawned[0].Prompt, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_dispatch_with_no_messages_marks_nothing()
    {
        using var h = new Harness();

        var (_, claim) = await RunWithAsync(h, Fixtures.Work("AER-1", messages: []));

        Assert.Equal(0, h.Wire.Count("POST", "/api/issues/AER-1/messages/deliver"));
        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_failure_to_mark_them_does_not_stop_the_spawn()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/messages/deliver", HttpStatusCode.InternalServerError, "boom");

        var (report, claim) = await RunWithAsync(h, Fixtures.Work("AER-1", messages: [Fixtures.Message(7)]));

        Assert.Single(h.Sessions.Spawned);
        Assert.True(report.Moved);
        Assert.Contains(h.Say.Complained, l => l.Contains("could not mark", StringComparison.Ordinal));
        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_quiet_run_is_wired_the_same_way()
    {
        using var h = new Harness();
        h.Sessions.Behaviour = (request, _, _) =>
        {
            Assert.NotNull(request.HookSettings);
            return Task.FromResult(new SessionResult(0, ""));
        };
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await h.Runtime.Increment().RunAsync(Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: true, claim, default);

        Assert.Single(h.Sessions.Spawned);
        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_quiet_run_that_crashed_without_a_final_object_still_reads_the_limit_off_its_raw_output()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        // Killed before it ever printed its one closing object - quiet mode's
        // only account of the run is whatever made it to stdout regardless.
        h.Sessions.Behaviour = (_, _, _) =>
            Task.FromResult(new SessionResult(1, "You've hit your session limit · resets 7:40pm (America/New_York)"));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: true, claim, default);

        Assert.True(report.UsageLimited);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_quiet_run_whose_output_is_a_stream_reads_every_line_and_keeps_the_later_facts()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        // The leading line is only there to make this read as JSON; the fake
        // reader draws nothing for it, the way a real stream has plenty of
        // events that draw nothing. Handed over whole, the blob starts with no
        // FAKE-RESULT and the fake reader answers with nothing at all.
        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(0,
            "{\"type\":\"ignored\"}\n" +
            "FAKE-RESULT fake-session-1|First|first detail|3|1.0|10000\n" +
            "\n" +
            "FAKE-RESULT fake-session-2|Second|second detail|5|2.0|20000"));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var report = await (h.Runtime with { Adapter = new FakeAdapter() }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: true, claim, default);

        Assert.Equal("fake-session-2", report.SessionId);
        Assert.Contains(h.Say.Said, l => l.Contains("done in 3 turns", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("done in 5 turns", StringComparison.Ordinal));

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task An_output_last_message_file_wins_over_the_streams_last_text_on_a_crash()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        var lastMessage = Path.Combine(h.Temp, "last-message.txt");
        File.WriteAllText(lastMessage, "the CLI's own final answer\n");

        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(1, "stream cut off mid-sent"));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var adapter = new FakeAdapter { OutputLastMessageFile = lastMessage };
        await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: true, claim, default);

        Assert.Equal("the CLI's own final answer", adapter.LimitAskedAbout);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_missing_output_last_message_file_leaves_the_streams_last_text_standing()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(1, "stream cut off mid-sent"));

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var adapter = new FakeAdapter { OutputLastMessageFile = Path.Combine(h.Temp, "never-written.txt") };
        await (h.Runtime with { Adapter = adapter }).Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: true, claim, default);

        Assert.Equal("stream cut off mid-sent", adapter.LimitAskedAbout);

        await claim.ReleaseAsync();
    }

    // ---- The keyboard's k (HA-133): a skip is not an interrupt ----

    [Fact]
    public async Task A_cancellation_of_ct_alone_with_the_callers_token_untouched_reads_as_a_skip()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        using var skip = new CancellationTokenSource();

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            // The keyboard's k, confirmed - cancels the increment's own token
            // only, never the caller's, which is the whole distinction this
            // ticket draws.
            skip.Cancel();
            return Task.FromResult(new SessionResult(0, ""));
        };

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, skip.Token, callerCt: CancellationToken.None);

        Assert.True(report.Skipped);
        Assert.False(report.Interrupted);
        Assert.Equal("skipped from the keyboard", report.Outcome);
        Assert.NotEqual(default, report.EndedAt);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-3555: a session skipped from the keyboard has already spent tokens
    /// by the time it is stopped, and cancelling the increment's own token
    /// must not also cancel the row the stream counted - the same short
    /// budget <see cref="Claim.ReleaseAsync"/> gives its own release.
    /// </summary>
    [Fact]
    public async Task A_session_spending_tokens_before_a_skip_still_gets_a_work_log_row()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        using var skip = new CancellationTokenSource();

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 30, cacheRead: 40));
            // The keyboard's k - cancels the increment's own token with no
            // result event ever arriving.
            skip.Cancel();
            return Task.FromResult(new SessionResult(143, ""));
        };

        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, skip.Token, callerCt: CancellationToken.None);

        Assert.True(report.Skipped);

        var posted = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        var row = posted.Read<WorkLogEntryRequest>();
        Assert.Equal("s-1", row.SessionId);
        Assert.False(row.IsError);
        Assert.Null(row.CostUsd);
        Assert.NotEqual(default, row.StartedAt);
        Assert.NotEqual(default, row.EndedAt);
        var model = Assert.Single(row.Models!);
        Assert.Equal(10, model.InputTokens);
        Assert.Equal(20, model.OutputTokens);
        Assert.Equal(30, model.CacheCreationTokens);
        Assert.Equal(40, model.CacheReadTokens);
        Assert.Null(model.CostUsd);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-3555: a work-log fence written before a session is stopped is not
    /// lost with the result event that never arrived - <see
    /// cref="RunFacts.WorkLogFrom"/> is read for the stopped row the same way
    /// it is for a finished one.
    /// </summary>
    [Fact]
    public async Task A_work_log_block_written_before_a_skip_keeps_its_title_on_the_stopped_row()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        using var skip = new CancellationTokenSource();

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantText("```work-log\nDid a thing\n\nIn detail.\n```"));
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 10, output: 20));
            // One more call after the fence, which is exactly what a finished
            // run's own title survives too - the fence still wins.
            onLine?.Invoke(Fixtures.AssistantText("pushing the branch"));
            skip.Cancel();
            return Task.FromResult(new SessionResult(143, ""));
        };

        await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, skip.Token, callerCt: CancellationToken.None);

        var posted = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        var row = posted.Read<WorkLogEntryRequest>();
        Assert.Equal("Did a thing", row.Title);
        Assert.Equal("In detail.", row.Summary);

        await claim.ReleaseAsync();
    }

    /// <summary>The existing Ctrl-C behaviour, unchanged: both tokens cancelled (or no callerCt at all) still reads as interrupted.</summary>
    [Fact]
    public async Task A_cancellation_of_both_tokens_still_reads_as_interrupted_and_not_a_skip()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        using var stopped = new CancellationTokenSource();

        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            stopped.Cancel();
            return Task.FromResult(new SessionResult(0, ""));
        };

        // No callerCt given - defaults to ct itself, so the two can never
        // disagree, exactly as every call site before this ticket.
        var report = await h.Runtime.Increment().RunAsync(
            Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, stopped.Token);

        Assert.True(report.Interrupted);
        Assert.False(report.Skipped);

        await claim.ReleaseAsync();
    }

    // ---- SetIncrementRunning (HA-133) ----

    [Fact]
    public async Task SetIncrementRunning_RoundTripsFalseTrueFalseAroundTheSpawn()
    {
        using var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());
        var controls = new Controls(keysOn: true);

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.False(controls.Snapshot().Confirming == Confirming.Skip);

        var runningDuringSpawn = false;
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            runningDuringSpawn = controls.Press('k').Log is null && controls.Snapshot().Confirming == Confirming.Skip;
            controls.Press('x'); // takes the confirmation back - leaves Confirming.None behind
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        var increment = new Increment(
            h.Board, h.Sessions, new ClaudeAdapter(),
            new Settings { Base = "https://hatch.example", Key = "hatch_ak_test" }, h.Say,
            [new CheckoutEntry(h.Root, "https://example.test/repo.git", Standing: true)], h.Runtime.Readout, h.Temp, controls,
            h.Workspace.For, h.Board);

        await increment.RunAsync(Fixtures.Work("AER-1"), h.Root, "opus", "high", quiet: false, claim, default);

        Assert.True(runningDuringSpawn, "k did not arm the skip confirmation while the session was spawning");

        await claim.ReleaseAsync();
    }

    [Fact]
    public void The_hooks_run_this_binary_where_it_is_hatch_and_the_bare_word_otherwise()
    {
        Assert.Equal("/opt/hatch/hatch", SessionHooks.Binary("/opt/hatch/hatch"));
        Assert.Equal("hatch", SessionHooks.Binary("/usr/share/dotnet/dotnet"));
        Assert.Equal("hatch", SessionHooks.Binary(null));
    }

    [Fact]
    public void The_session_settings_carry_rtks_bash_hook_where_rtk_is_on_path()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hatch-rtk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "temp");
        try
        {
            var file = Path.Combine(dir, OperatingSystem.IsWindows() ? "rtk.exe" : "rtk");
            File.WriteAllText(file, "");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var rtk = SessionHooks.Rtk(null, dir);
            Assert.Equal(Path.Combine(dir, OperatingSystem.IsWindows() ? "rtk.exe" : "rtk"), rtk);

            using var hooks = SessionHooks.Write(temp, "AR-8", "hatch", rtk);
            Assert.NotNull(hooks);

            using var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(hooks.Settings));
            var pre = settings.RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0];
            Assert.Equal("Bash", pre.GetProperty("matcher").GetString());
            Assert.Equal($"\"{rtk}\" hook claude", pre.GetProperty("hooks")[0].GetProperty("command").GetString());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void The_session_settings_are_unchanged_where_rtk_is_absent_or_off()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hatch-rtk-{Guid.NewGuid():N}");
        var empty = Path.Combine(dir, "empty");
        Directory.CreateDirectory(empty);
        try
        {
            var file = Path.Combine(dir, OperatingSystem.IsWindows() ? "rtk.exe" : "rtk");
            File.WriteAllText(file, "");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            Assert.Null(SessionHooks.Rtk("off", dir));
            Assert.Null(SessionHooks.Rtk(" OFF ", dir));
            Assert.Null(SessionHooks.Rtk(null, empty));

            using var without = SessionHooks.Write(dir, "AR-8", "hatch", rtk: null);
            using var bare = SessionHooks.Write(dir, "AR-8", "hatch");
            Assert.NotNull(without);
            Assert.NotNull(bare);

            var a = File.ReadAllText(without.Settings).Replace(without.Directory.Replace("\\", "\\\\"), "<dir>");
            var b = File.ReadAllText(bare.Settings).Replace(bare.Directory.Replace("\\", "\\\\"), "<dir>");
            Assert.DoesNotContain("PreToolUse", a);
            Assert.Equal(a, b);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- The spawn-time playbook-file read (HA-809) ----

    private const string PlaybookPath = ".hatch/playbooks.yaml";
    private static readonly string JudgedSha = new('a', 40);
    private static readonly string TrunkTip = new('b', 40);
    private static readonly byte[] PlaybookBytes = "playbooks: []"u8.ToArray();
    private static readonly string PlaybookHash = Convert.ToHexStringLower(SHA256.HashData(PlaybookBytes));

    private static async Task<(IncrementReport Report, Harness H)> RunPlaybookCheckAsync(
        PlaybookFileReferenceDto? reference, Action<Harness>? arrange = null)
    {
        var h = new Harness();
        var (claim, _) = await HoldingAsync(h, "AER-1", Guid.NewGuid());

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("PUT", "/api/playbook-files", Fixtures.PlaybookFile());

        arrange?.Invoke(h);

        var repositories = new[] { new Checkouts.RepositoryLine(h.Root, "git@example.test:o/r.git", true, null) };
        var work = Fixtures.Work("AER-1", playbookFile: reference);

        var report = await h.Runtime.Increment().RunAsync(
            work, h.Root, "opus", "high", quiet: false, claim, default,
            repositories: repositories, runnerName: h.Runtime.RunnerName);

        await claim.ReleaseAsync();
        return (report, h);
    }

    [Fact]
    public async Task The_spawn_time_read_matches_hash_and_spawns_as_today()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash),
            arrange: h =>
            {
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                h.Workspace.BlobsFor[(h.Root, "main", PlaybookPath)] = new BlobRead(BlobOutcome.Found, PlaybookBytes, null);
            });
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.True(report.Moved);
        Assert.Single(h.Sessions.Spawned);
        Assert.Contains($"heads {h.Root}", h.Workspace.Calls);
        Assert.Contains($"fetch {h.Root}", h.Workspace.Calls);
        Assert.Contains($"read-blob {h.Root} main {PlaybookPath}", h.Workspace.Calls);
    }

    [Fact]
    public async Task The_spawn_time_read_refuses_a_moved_file_without_counting_a_stall()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: "stale-hash"),
            arrange: h =>
            {
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                h.Workspace.BlobsFor[(h.Root, "main", PlaybookPath)] = new BlobRead(BlobOutcome.Found, PlaybookBytes, null);
            });
        using var _h = h;

        Assert.True(report.PlaybookStale);
        Assert.Contains(PlaybookPath, report.Flag);
        Assert.Contains("main", report.Flag);
        Assert.Contains(JudgedSha, report.Flag);
        Assert.Contains(TrunkTip, report.Flag);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        var put = Assert.Single(h.Wire.To("PUT", "/api/playbook-files"));
        var request = put.Read<PlaybookFileRequest>();
        Assert.Equal("git@example.test:o/r.git", request.Remote);
        Assert.Equal("main", request.Trunk);
        Assert.Equal(TrunkTip, request.Sha);
        Assert.Equal(Convert.ToBase64String(PlaybookBytes), request.Content);
        Assert.Null(request.Url);
        Assert.Equal(h.Runtime.RunnerName, request.Runner);
    }

    [Fact]
    public async Task The_spawn_time_read_compares_hashes_not_shas_so_a_moved_trunk_with_the_same_bytes_still_spawns()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash),
            arrange: h =>
            {
                // TrunkTip differs from JudgedSha, but the bytes behind it do not.
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                h.Workspace.BlobsFor[(h.Root, "main", PlaybookPath)] = new BlobRead(BlobOutcome.Found, PlaybookBytes, null);
            });
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("PUT", "/api/playbook-files"));
    }

    [Fact]
    public async Task The_spawn_time_read_refuses_when_the_file_is_missing_where_the_reference_expected_content()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash),
            arrange: h =>
            {
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                // BlobsFor left unset: FakeWorkspace.ReadBlob defaults to BlobOutcome.Absent.
            });
        using var _h = h;

        Assert.True(report.PlaybookStale);
        Assert.Contains("is missing", report.Flag);
        Assert.Empty(h.Sessions.Spawned);

        var put = Assert.Single(h.Wire.To("PUT", "/api/playbook-files"));
        Assert.Null(put.Read<PlaybookFileRequest>().Content);
    }

    [Fact]
    public async Task The_spawn_time_read_spawns_anyway_when_origin_does_not_answer_the_heads_call()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash));
        // HeadsFor left unset: FakeWorkspace.Heads() defaults to null.
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("PUT", "/api/playbook-files"));
        Assert.True(h.Say.Mentions("origin did not answer"));
    }

    [Fact]
    public async Task The_spawn_time_read_spawns_anyway_when_the_fetch_fails()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash),
            arrange: h =>
            {
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                h.Workspace.FetchAnswer = false;
            });
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("PUT", "/api/playbook-files"));
        Assert.True(h.Say.Mentions("could not fetch"));
    }

    [Fact]
    public async Task The_spawn_time_read_spawns_anyway_when_the_blob_read_fails()
    {
        var (report, h) = await RunPlaybookCheckAsync(
            Fixtures.PlaybookFileReference(path: PlaybookPath, trunk: "main", sha: JudgedSha, hash: PlaybookHash),
            arrange: h =>
            {
                h.Workspace.HeadsFor[h.Root] = new RemoteHeads("main", new Dictionary<string, string> { ["main"] = TrunkTip });
                h.Workspace.BlobsFor[(h.Root, "main", PlaybookPath)] = new BlobRead(BlobOutcome.Failed, null, "git exited 128");
            });
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("PUT", "/api/playbook-files"));
        Assert.True(h.Say.Mentions("could not read"));
    }

    [Fact]
    public async Task The_spawn_time_read_is_skipped_entirely_for_a_table_sourced_project()
    {
        var (report, h) = await RunPlaybookCheckAsync(reference: null);
        using var _h = h;

        Assert.False(report.PlaybookStale);
        Assert.Single(h.Sessions.Spawned);
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("heads ", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("fetch ", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("read-blob ", StringComparison.Ordinal));
    }
}
