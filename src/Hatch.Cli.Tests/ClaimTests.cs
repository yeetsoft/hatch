using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>Taking the lease, saying so while it runs, and letting go of it.</summary>
public sealed class ClaimTests
{
    private static readonly Guid Token = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task A_claim_names_the_runner_and_comes_back_with_a_token()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token, ttlSeconds: 300));

        var (claim, refused) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(refused);
        Assert.NotNull(claim);
        Assert.Equal(Token, claim.Token);
        Assert.Equal(300, claim.TtlSeconds);
        Assert.Equal("test:/checkout", h.Wire.To("POST", "/api/issues/AER-1/claim")[0].Read<ClaimRequest>().Runner);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_ticket_somebody_else_holds_is_an_answer_and_not_a_fault()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.Conflict,
            "\"hatch is working this from other:/tree, last heard from 8 seconds ago\"");

        var (claim, refused) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(claim);
        Assert.NotNull(refused);
        Assert.True(refused.Held);
        Assert.Contains("other:/tree", refused.Sentence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_board_that_will_not_answer_is_not_a_ticket_somebody_holds()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.InternalServerError, "boom");

        var (claim, refused) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(claim);
        Assert.NotNull(refused);
        Assert.False(refused.Held);
    }

    [Fact]
    public async Task A_2xx_body_that_is_not_a_claim_is_a_HatchException_and_not_a_crash()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, "not json at all");

        await Assert.ThrowsAsync<HatchException>(
            () => Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat));
    }

    [Fact]
    public async Task The_interval_is_a_fifth_of_the_lease_and_never_a_busy_loop()
    {
        // With no gone figure, thirty seconds stands in for it.
        Assert.Equal(TimeSpan.FromSeconds(30), Claim.Interval(300));
        Assert.Equal(TimeSpan.FromSeconds(24), Claim.Interval(120));

        // A third of the gone limit, so one missed beat stays inside it.
        Assert.Equal(TimeSpan.FromSeconds(30), Claim.Interval(300, 90));
        Assert.Equal(TimeSpan.FromSeconds(20), Claim.Interval(300, 60));
        Assert.Equal(TimeSpan.FromSeconds(24), Claim.Interval(120, 900));

        // A TTL short enough to make a fifth of it a busy loop is a
        // misconfiguration, and not one to amplify.
        Assert.Equal(TimeSpan.FromSeconds(5), Claim.Interval(4));
        Assert.Equal(TimeSpan.FromSeconds(30), Claim.Interval(0));

        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_release_presents_the_token_and_happens_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync();
        await claim.ReleaseAsync();
        await claim.DisposeAsync();

        var released = h.Wire.To("DELETE", "/api/issues/AER-1/claim");
        Assert.Single(released);
        Assert.Contains(Token.ToString(), released[0].Query, StringComparison.Ordinal);

        // No outcome was named, matching every release before this ticket - and
        // no other caller of this overload should have to change to keep that.
        Assert.DoesNotContain("outcome", released[0].Query, StringComparison.Ordinal);
    }

    /// <summary>HA-118: the claim's own verdict on how the increment went, named on the release.</summary>
    [Fact]
    public async Task A_release_names_the_outcome_when_it_is_given_one()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(Token.ToString(), released.Query, StringComparison.Ordinal);
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ClaimOutcomes.Dropped)]
    [InlineData(ClaimOutcomes.Worked)]
    [InlineData(ClaimOutcomes.Abandoned)]
    public async Task A_release_on_any_outcome_removes_the_session_record(string? outcome)
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        var path = SessionRecord.PathFor(h.Root, h.Temp);
        new SessionRecord(1, 1, "AER-1", Token, DateTimeOffset.UnixEpoch, "https://hatch.example").Write(path);
        claim!.RecordPath = path;

        await claim.ReleaseAsync(outcome);

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_release_with_a_failure_sends_its_kind_and_why()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(
            ClaimOutcomes.Unstarted, null, "s-1", new ReleaseFailure(RunnerFailureKinds.AgentSignedOut, "Not logged in\n  run /login"));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=unstarted", released.Query, StringComparison.Ordinal);
        Assert.Contains("&failure=agent-signed-out", released.Query, StringComparison.Ordinal);
        Assert.Contains($"&failureWhy={Uri.EscapeDataString("Not logged in run /login")}", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_with_no_outcome_is_not_sent()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(null, null, null, new ReleaseFailure(RunnerFailureKinds.Forge, "no"));

        Assert.DoesNotContain("failure", Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim")).Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_the_board_never_answers_still_removes_the_session_record()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.InternalServerError);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        var path = SessionRecord.PathFor(h.Root, h.Temp);
        new SessionRecord(1, 1, "AER-1", Token, DateTimeOffset.UnixEpoch, "https://hatch.example").Write(path);
        claim!.RecordPath = path;

        await claim.ReleaseAsync(ClaimOutcomes.Worked);

        Assert.False(File.Exists(path));
    }

    /// <summary>A Hatch too old to know the value 400s it; the lease is still given back, by the plain release.</summary>
    [Fact]
    public async Task An_unservable_release_a_hatch_400s_is_asked_again_without_an_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.BadRequest);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Unservable);

        var released = h.Wire.To("DELETE", "/api/issues/AER-1/claim");
        Assert.Equal(2, released.Count);
        Assert.Contains("outcome=unservable", released[0].Query, StringComparison.Ordinal);
        Assert.Contains(Token.ToString(), released[1].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("outcome", released[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unservable_release_a_hatch_accepts_is_sent_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Unservable);

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    /// <summary>A Hatch too old to know the value 400s it; the lease is still given back, by the plain release.</summary>
    [Fact]
    public async Task An_unstarted_release_a_hatch_400s_is_asked_again_without_an_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.BadRequest);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Unstarted);

        var released = h.Wire.To("DELETE", "/api/issues/AER-1/claim");
        Assert.Equal(2, released.Count);
        Assert.Contains("outcome=unstarted", released[0].Query, StringComparison.Ordinal);
        Assert.Contains(Token.ToString(), released[1].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("outcome", released[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_usage_limited_release_carries_the_outcome_and_the_session()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.UsageLimited, sessionId: "s-1");

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=usage-limited", released.Query, StringComparison.Ordinal);
        Assert.Contains("sessionId=s-1", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_usage_limited_release_a_hatch_400s_is_asked_again_without_an_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.BadRequest);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.UsageLimited, sessionId: "s-1");

        var released = h.Wire.To("DELETE", "/api/issues/AER-1/claim");
        Assert.Equal(2, released.Count);
        Assert.Contains("outcome=usage-limited", released[0].Query, StringComparison.Ordinal);
        Assert.Contains(Token.ToString(), released[1].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("outcome", released[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unstarted_release_a_hatch_accepts_is_sent_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Unstarted);

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_dropped_release_answered_400_is_not_retried()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.BadRequest);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped);

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_release_names_worked_the_same_way()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Worked);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_heartbeat_carries_the_line_only_when_it_has_changed()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        claim!.Chatter.Line = "⏺ Bash  make test-api";

        await Harness.Eventually(
            () => Beats(h).Count(b => b.Chatter is not null) >= 1, "the line to reach the board");
        await Harness.Eventually(
            () => Beats(h).Count >= 4, "several more heartbeats");

        await claim.ReleaseAsync();

        var carried = Beats(h).Where(b => b.Chatter is not null).ToList();

        // Once, and never again while it says the same thing - so the time the
        // card draws is when the line was printed rather than when a heartbeat
        // happened to fire.
        Assert.Single(carried);
        Assert.Equal("⏺ Bash  make test-api", carried[0].Chatter);
    }

    [Fact]
    public async Task The_heartbeat_carries_the_usage_reading_only_when_it_has_moved()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        claim!.Readout = new ReadoutState();
        var readAt = new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero);
        claim.Readout.SetUsage([new UsageWindow("session", "Session", 0.42, null)], readAt, "probe");

        await Harness.Eventually(
            () => Beats(h).Count(b => b.UsageReadAt is not null) >= 1, "the reading to reach the board");
        await Harness.Eventually(
            () => Beats(h).Count >= 4, "several more heartbeats");

        var carried = Beats(h).Where(b => b.UsageReadAt is not null).ToList();

        // Once, and not again while the reading has not moved: the board has it.
        Assert.Single(carried);
        Assert.Equal(readAt, carried[0].UsageReadAt);
        var window = Assert.Single(carried[0].Usage!);
        Assert.Equal("session", window.Window);
        Assert.Equal(42, window.Percent);
        // HA-2561: the beat says the reading came from a probe, only when it moved.
        Assert.Equal("probe", carried[0].UsageSource);
        Assert.Null(Beats(h).First(b => b.UsageReadAt is null).UsageSource);

        // A newer reading is carried again.
        claim.Readout.SetUsage([new UsageWindow("session", "Session", 0.55, null)], readAt.AddMinutes(2), "probe");
        await Harness.Eventually(
            () => Beats(h).Count(b => b.UsageReadAt is not null) >= 2, "the newer reading to reach the board");

        await claim.ReleaseAsync();

        Assert.Equal(55, Beats(h).Last(b => b.UsageReadAt is not null).Usage![0].Percent);
    }

    /// <summary>
    /// HA-2561: <c>usageProbeOff</c> rides every beat, not only the ones
    /// whose reading moved - the latch can change with no new reading to
    /// report.
    /// </summary>
    [Fact]
    public async Task UsageProbeOff_rides_every_heartbeat_whether_or_not_the_reading_moved()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        claim!.Readout = new ReadoutState();
        claim.Readout.SetProbeOff("the CLI took /usage as a model turn rather than a local command");

        await Harness.Eventually(() => Beats(h).Count >= 2, "a heartbeat with no moved reading to carry it");
        await claim.ReleaseAsync();

        Assert.All(Beats(h), b => Assert.Equal("the CLI took /usage as a model turn rather than a local command", b.UsageProbeOff));
    }

    [Fact]
    public async Task A_line_printed_again_is_carried_again_though_its_text_is_the_same()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        // A clipped Bash line reads the same on every call of the same kind, and
        // each call is the run speaking: the board's quiet window moves on a word
        // said, and a run that keeps making the same call has not gone quiet.
        const string Clipped = "⏺ Bash  cd \"/a/long/checkout/path\" && scripts/run-ui-tests.sh wait";
        claim!.Chatter.Line = Clipped;
        await Harness.Eventually(() => Beats(h).Count(b => b.Chatter == Clipped) >= 1, "the first print");

        claim.Chatter.Line = Clipped;
        await Harness.Eventually(() => Beats(h).Count(b => b.Chatter == Clipped) >= 2, "the second print");

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_line_cleared_is_not_a_word_said()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        claim!.Chatter.Line = "first";
        await Harness.Eventually(() => Beats(h).Any(b => b.Chatter == "first"), "the first line");

        claim.Chatter.Line = "";
        var before = Beats(h).Count;
        await Harness.Eventually(() => Beats(h).Count >= before + 3, "several more heartbeats");

        await claim.ReleaseAsync();

        Assert.Single(Beats(h).Where(b => b.Chatter is not null));
    }

    [Fact]
    public async Task A_new_line_is_carried_and_the_token_is_on_every_beat()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        claim!.Chatter.Line = "first";
        await Harness.Eventually(() => Beats(h).Any(b => b.Chatter == "first"), "the first line");

        claim.Chatter.Line = "second";
        await Harness.Eventually(() => Beats(h).Any(b => b.Chatter == "second"), "the second line");

        await claim.ReleaseAsync();

        Assert.All(Beats(h), b => Assert.Equal(Token, b.Token));
    }

    [Fact]
    public async Task A_refused_heartbeat_is_a_lost_lease_and_says_so_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim was taken over\"");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        var stopped = 0;
        claim!.OnLost = _ => Interlocked.Increment(ref stopped);

        await Harness.Eventually(() => claim.Lost is not null, "the lease to be reported lost");
        Assert.Equal("this claim was taken over", claim.Lost);

        // And then it stops asking. A lease that is over is over, and a runner
        // that kept knocking would be one more request a minute about a ticket
        // somebody else is working.
        var beats = h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat");
        await Task.Delay(Harness.Beat * 6);
        Assert.Equal(beats, h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat"));
        Assert.Equal(1, stopped);

        await claim.ReleaseAsync();
    }

    // ---- HA-1636: the refusal's own reason ----

    [Fact]
    public async Task A_quiet_refusal_names_its_reason_and_is_not_lost_to_others()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim has gone quiet for 15 minutes","reason":"quiet"}""");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await Harness.Eventually(() => claim!.Lost is not null, "the lease to be reported lost");
        Assert.Equal("this claim has gone quiet for 15 minutes", claim!.Lost);
        Assert.Equal(ClaimLostReasons.Quiet, claim.LostReason);
        Assert.False(claim.LostToOthers);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_run_time_refusal_names_its_reason_and_is_not_lost_to_others()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim has run past its playbook's limit","reason":"run-time"}""");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await Harness.Eventually(() => claim!.Lost is not null, "the lease to be reported lost");
        Assert.Equal("this claim has run past its playbook's limit", claim!.Lost);
        Assert.Equal(ClaimLostReasons.RunTime, claim.LostReason);
        Assert.False(claim.LostToOthers);

        await claim.ReleaseAsync();
    }

    [Theory]
    [InlineData(ClaimLostReasons.Taken)]
    [InlineData(ClaimLostReasons.Expired)]
    [InlineData(ClaimLostReasons.Cleared)]
    public async Task A_refusal_named_anything_but_quiet_is_lost_to_others(string reason)
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            $$"""{"error":"this claim was taken over","reason":"{{reason}}"}""");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await Harness.Eventually(() => claim!.Lost is not null, "the lease to be reported lost");
        Assert.Equal(reason, claim!.LostReason);
        Assert.True(claim.LostToOthers);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task A_legacy_bare_string_refusal_has_no_reason_and_still_reads_as_lost_to_others()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim was taken over\"");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await Harness.Eventually(() => claim!.Lost is not null, "the lease to be reported lost");
        Assert.Equal("this claim was taken over", claim!.Lost);
        Assert.Null(claim.LostReason);
        Assert.True(claim.LostToOthers);

        await claim.ReleaseAsync();
    }

    /// <summary>The handler must already see the reason: written before the Signal fires it.</summary>
    [Fact]
    public async Task OnLost_sees_the_reason_already_set_when_it_fires()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            """{"error":"this claim has gone quiet for 15 minutes","reason":"quiet"}""");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        string? seen = null;
        claim!.OnLost = _ => seen = claim.LostReason;

        await Harness.Eventually(() => seen is not null, "the handler to fire with the reason already set");
        Assert.Equal(ClaimLostReasons.Quiet, seen);

        await claim.ReleaseAsync();
    }

    /// <summary>The stall-lapse give-up names no server, so it names no reason either.</summary>
    [Fact]
    public async Task A_stallLapse_give_up_leaves_the_reason_null_and_still_reads_as_lost_to_others()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(
            h.Client, "AER-1", "test:/checkout", default, Harness.Beat, stallLapse: TimeSpan.FromMilliseconds(80));

        await Harness.Eventually(() => claim!.Lost is not null, "the claim to give up on its own");
        Assert.Null(claim!.LostReason);
        Assert.True(claim.LostToOthers);

        await claim.ReleaseAsync();
    }

    // ---- HA-1636: TakenAt, StallLapse, Chatter.SaidAt ----

    [Fact]
    public async Task TakenAt_is_the_clock_at_the_take_and_StallLapse_echoes_the_take()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK,
            Fixtures.Taken(Token, stallLapseSeconds: 900));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var before = clock.GetUtcNow();
        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Equal(before, claim!.TakenAt);
        Assert.Equal(TimeSpan.FromSeconds(900), claim.StallLapse);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task The_take_answer_s_MaxRunSeconds_feeds_RunLimit_and_zero_is_null()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK,
            Fixtures.Taken(Token, maxRunSeconds: 3600));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Equal(TimeSpan.FromSeconds(3600), claim!.RunLimit);

        await claim.ReleaseAsync();

        using var h2 = new Harness();
        h2.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h2.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim2, _) = await Claim.TakeAsync(h2.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(claim2!.RunLimit);

        await claim2.ReleaseAsync();
    }

    [Fact]
    public async Task UseRunLimit_sets_RunLimit_when_positive_and_ignores_zero_and_negative()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(claim!.RunLimit);

        claim.UseRunLimit(0);
        Assert.Null(claim.RunLimit);
        claim.UseRunLimit(-5);
        Assert.Null(claim.RunLimit);

        claim.UseRunLimit(3600);
        Assert.Equal(TimeSpan.FromSeconds(3600), claim.RunLimit);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task Chatter_SaidAt_is_null_until_a_line_is_set_and_then_tracks_the_clock()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.Null(claim!.Chatter.SaidAt);

        var whenSaid = clock.GetUtcNow();
        claim.Chatter.Line = "x";
        Assert.Equal(whenSaid, claim.Chatter.SaidAt);

        clock.Advance(TimeSpan.FromSeconds(5));
        var whenSaidAgain = clock.GetUtcNow();
        claim.Chatter.Line = "y";
        Assert.Equal(whenSaidAgain, claim.Chatter.SaidAt);

        await claim.ReleaseAsync();
    }

    // ---- HA-1636: Answer.Reason and ReleaseAsync's reason ----

    [Fact]
    public async Task A_release_sends_both_outcome_and_reason_when_given_both()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped, ClaimLostReasons.Quiet);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
        Assert.Contains("reason=quiet", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_sends_reason_run_time_when_given_it()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped, ClaimLostReasons.RunTime);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
        Assert.Contains("reason=run-time", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_sends_neither_outcome_nor_reason_when_the_reason_is_given_with_no_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(null, ClaimLostReasons.Quiet);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain("outcome", released.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("reason", released.Query, StringComparison.Ordinal);
    }

    // ---- HA-2460: the session id on a release, and the error reason's retry ----

    [Fact]
    public async Task A_release_sends_the_session_id_when_given_one()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped, ClaimLostReasons.Error, "s 1");

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
        Assert.Contains("reason=error", released.Query, StringComparison.Ordinal);
        Assert.Contains("sessionId=s%201", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_sends_no_session_id_when_given_none()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped, ClaimLostReasons.Error);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain("sessionId", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_sends_no_session_id_when_it_has_no_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(null, null, "s-1");

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain("outcome", released.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("sessionId", released.Query, StringComparison.Ordinal);
    }

    /// <summary>A Hatch that takes "dropped" but has never heard of the "error" reason is asked again with the reason alone dropped.</summary>
    [Fact]
    public async Task An_error_release_a_hatch_400s_is_asked_again_keeping_the_outcome()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.BadRequest);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await claim!.ReleaseAsync(ClaimOutcomes.Dropped, ClaimLostReasons.Error, "s-1");

        var released = h.Wire.To("DELETE", "/api/issues/AER-1/claim");
        Assert.Equal(2, released.Count);
        Assert.Contains("reason=error", released[0].Query, StringComparison.Ordinal);
        Assert.Contains("outcome=dropped", released[1].Query, StringComparison.Ordinal);
        Assert.Contains("sessionId=s-1", released[1].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("reason", released[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public void An_Answers_Sentence_and_Reason_read_an_object_body()
    {
        var answer = new Answer(HttpStatusCode.Conflict,
            """{"error":"this claim has gone quiet for 15 minutes","reason":"quiet"}""");

        Assert.Equal("this claim has gone quiet for 15 minutes", answer.Sentence);
        Assert.Equal("quiet", answer.Reason);
    }

    [Fact]
    public void An_Answers_Sentence_and_Reason_read_a_bare_string_body_unchanged()
    {
        var answer = new Answer(HttpStatusCode.Conflict, "\"this claim was taken over\"");

        Assert.Equal("this claim was taken over", answer.Sentence);
        Assert.Null(answer.Reason);
    }

    [Fact]
    public void An_Answers_Sentence_falls_back_to_the_code_on_an_empty_body()
    {
        var answer = new Answer(HttpStatusCode.Conflict, "");

        Assert.Equal("409", answer.Sentence);
        Assert.Null(answer.Reason);
    }

    /// <summary>
    /// HA-405: a handler attached after the background heartbeat has already
    /// recorded a lost lease still gets called, exactly once, with the sentence
    /// already known - closing the race where <c>OnLost</c> was still null the
    /// moment the heartbeat tried to call it.
    /// </summary>
    [Fact]
    public async Task A_handler_attached_after_the_lease_is_already_lost_still_gets_it_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.Conflict,
            "\"this claim was taken over\"");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        // No OnLost attached yet: the lease is lost with nobody listening.
        await Harness.Eventually(() => claim!.Lost is not null, "the lease to be reported lost");

        var stopped = 0;
        string? sentence = null;
        claim!.OnLost = s => { Interlocked.Increment(ref stopped); sentence = s; };

        Assert.Equal(1, stopped);
        Assert.Equal("this claim was taken over", sentence);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-405: the same shape for <c>Preempted</c>/<c>OnPreempted</c> - a
    /// handler attached after the notice already arrived still gets it once.
    /// </summary>
    [Fact]
    public async Task A_handler_attached_after_the_notice_is_already_recorded_still_gets_it_once()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK, Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        // No OnPreempted attached yet: the notice arrives with nobody listening.
        await Harness.Eventually(() => claim!.Preempted is not null, "the preemption to be reported");

        var notifications = 0;
        ClaimPreemptedDto? notified = null;
        claim!.OnPreempted = p => { Interlocked.Increment(ref notifications); notified = p; };

        Assert.Equal(1, notifications);
        Assert.Equal("AER-9", notified!.Key);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// HA-169: a <c>200</c> with a preemption notice is not a lost lease - the
    /// lease is still good, so the heartbeat keeps beating past it, unlike the
    /// lost-lease test right above this one.
    /// </summary>
    [Fact]
    public async Task A_preemption_notice_is_not_a_lost_lease_and_the_heartbeat_keeps_going()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK, Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        ClaimPreemptedDto? notified = null;
        claim!.OnPreempted = p => notified = p;

        await Harness.Eventually(() => claim.Preempted is not null, "the preemption to be reported");
        Assert.Equal("AER-9", claim.Preempted!.Key);
        Assert.Equal("Trunk is down", claim.Preempted!.Title);
        Assert.NotNull(notified);
        Assert.Equal("AER-9", notified!.Key);
        Assert.Null(claim.Lost);

        // Unlike a lost lease: the lease is still good, and the put-down needs
        // it, so the heartbeat keeps going rather than stopping.
        var beats = h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat");
        await Harness.Eventually(
            () => h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat") > beats, "more heartbeats after the notice");

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task Any_other_failure_is_weather_and_the_next_tick_tries_again()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.RequestTimeout, "slow");
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        await Harness.Eventually(
            () => h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat") >= 4, "four heartbeats");

        // A timeout, a 500 and an origin that did not answer are all reasons to
        // ask again in a minute, and none of them is a reason to end an
        // increment that is doing fine.
        Assert.Null(claim!.Lost);

        await claim.ReleaseAsync();
    }

    // ---- HA-1633: the claim follows the playbook's quiet limit ----

    [Fact]
    public async Task UseQuietLimit_sets_StallLapse_when_positive_and_ignores_zero_and_negative()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token, stallLapseSeconds: 300));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        claim!.UseQuietLimit(0);
        Assert.Equal(TimeSpan.FromSeconds(300), claim.StallLapse);
        claim.UseQuietLimit(-5);
        Assert.Equal(TimeSpan.FromSeconds(300), claim.StallLapse);

        claim.UseQuietLimit(1500);
        Assert.Equal(TimeSpan.FromSeconds(1500), claim.StallLapse);

        await claim.ReleaseAsync();
    }

    /// <summary>A playbook's longer quiet limit stretches how long the heartbeat waits out an unreachable server.</summary>
    [Fact]
    public async Task A_heartbeat_gives_up_after_the_quiet_limit_the_claim_was_given_not_the_takes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token, stallLapseSeconds: 300));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);
        claim!.UseQuietLimit(1500);

        // Past the take's 300s, short of the playbook's 1500s: still holding.
        for (var i = 0; i < 4; i++)
        {
            await Task.Delay(20);
            clock.Advance(TimeSpan.FromSeconds(100));
        }
        await Task.Delay(50);
        Assert.Null(claim.Lost);

        // Past 1500s: gives up, naming the window it used.
        for (var i = 0; i < 400 && claim.Lost is null; i++)
        {
            await Task.Delay(5);
            clock.Advance(TimeSpan.FromSeconds(100));
        }
        Assert.NotNull(claim.Lost);
        Assert.Contains("over 1500s", claim.Lost, StringComparison.Ordinal);

        await claim.ReleaseAsync();
    }

    // ---- HA-116: giving up on a longer outage ----

    /// <summary>
    /// A heartbeat that keeps failing for longer than <c>stallLapse</c>
    /// altogether gives up on its own, exactly as an explicit <c>409</c> does -
    /// checked before each attempt, so it does not wait for a beat already past
    /// the window to fail on its own account first.
    /// </summary>
    [Fact]
    public async Task A_heartbeat_that_keeps_failing_past_stallLapse_gives_up_and_stops_beating()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(
            h.Client, "AER-1", "test:/checkout", default, Harness.Beat, stallLapse: TimeSpan.FromMilliseconds(80));

        var stopped = 0;
        claim!.OnLost = _ => Interlocked.Increment(ref stopped);

        await Harness.Eventually(() => claim.Lost is not null, "the claim to give up on its own");
        Assert.Contains("no answer from Hatch", claim.Lost, StringComparison.Ordinal);

        // And then it stops asking, exactly as it does for a 409 - a lease this
        // runner has already stopped believing it holds is not one to keep
        // knocking about.
        var beats = h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat");
        await Task.Delay(Harness.Beat * 6);
        Assert.Equal(beats, h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat"));
        Assert.Equal(1, stopped);

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// A beat that lands resets the give-up clock - an outage shorter than
    /// <c>stallLapse</c>, even with several failures inside it, never trips the
    /// give-up as long as at least one beat lands within any <c>stallLapse</c>
    /// -sized window.
    /// </summary>
    [Fact]
    public async Task A_heartbeat_that_succeeds_resets_the_give_up_clock()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        // Two failures, then a success, on repeat - each success lands well
        // inside stallLapse, so the give-up clock keeps resetting and the
        // outage, however long it runs on, never actually elapses.
        for (var i = 0; i < 8; i++)
        {
            h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
            h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
            h.Wire.Once("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        }

        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(
            h.Client, "AER-1", "test:/checkout", default, Harness.Beat, stallLapse: TimeSpan.FromSeconds(2));

        // Advances the fake clock in a bounded loop rather than waiting on
        // real time, so the 24 heartbeats this proves never race a real
        // Task.Delay against a real timeout - no CI scheduling jitter to
        // trip on.
        for (var i = 0; i < 200 && h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat") < 24; i++)
        {
            await Task.Delay(5);
            clock.Advance(Harness.Beat);
        }
        Assert.True(h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat") >= 24);

        Assert.Null(claim!.Lost);

        await claim.ReleaseAsync();
    }

    /// <summary><c>0</c> - lapsing off, install-wide - never gives up this way, however long beats keep failing.</summary>
    [Fact]
    public async Task A_stallLapse_of_zero_never_gives_up_however_long_beats_keep_failing()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        // Explicit zero, well past what a real stallLapse would have given up
        // at by now.
        var (claim, _) = await Claim.TakeAsync(
            h.Client, "AER-1", "test:/checkout", default, Harness.Beat, stallLapse: TimeSpan.Zero);

        await Harness.Eventually(
            () => h.Wire.Count("POST", "/api/issues/AER-1/claim/heartbeat") >= 10, "several failed heartbeats");

        Assert.Null(claim!.Lost);

        await claim.ReleaseAsync();
    }

    /// <summary>HA-582: a playbook matched after the take rides the same heartbeat route, carrying only the id.</summary>
    [Fact]
    public async Task AttachPlaybookAsync_sends_the_id_on_the_heartbeat_route_and_returns_true_on_204()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        // The background heartbeat is running throughout too, so the call this
        // proves is picked out by its PlaybookId rather than its position.
        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        var attached = await claim!.AttachPlaybookAsync(7, default);

        Assert.True(attached);
        var sent = Assert.Single(Beats(h), b => b.PlaybookId == 7);
        Assert.Equal(Token, sent.Token);
        Assert.Null(sent.Chatter);

        await claim.ReleaseAsync();
    }

    [Fact]
    public async Task AttachPlaybookAsync_returns_false_rather_than_throwing_on_a_refusal()
    {
        using var h = new Harness();
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        var (claim, _) = await Claim.TakeAsync(h.Client, "AER-1", "test:/checkout", default, Harness.Beat);

        Assert.False(await claim!.AttachPlaybookAsync(7, default));

        await claim.ReleaseAsync();
    }

    /// <summary>
    /// The release is best-effort, and it is not the caller's ninety seconds to
    /// spend: against an origin that never answers, it gives up within its own
    /// ~10s budget rather than the retry window <see cref="HatchClient.Send"/>
    /// would otherwise spend on a <c>DELETE</c>.
    /// </summary>
    [Fact]
    public async Task A_release_against_a_dead_origin_gives_up_within_its_own_budget()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var settings = new Settings { Base = "https://hatch.example", Key = "hatch_ak_test", HeartbeatSeconds = 0 };
        using var wire = new DeadAfterTake(Fixtures.Taken(Token));
        using var client = new HatchClient(settings, wire, clock);

        var (claim, _) = await Claim.TakeAsync(client, "AER-1", "test:/checkout", default, Harness.Beat);
        Assert.NotNull(claim);

        var releasing = claim!.ReleaseAsync();

        // Advances the fake clock past the release's own budget - real
        // milliseconds spent polling so the ten seconds this proves never
        // hangs on never have to be spent for real.
        await ClockDriver.DriveAsync(clock, releasing, TimeSpan.FromSeconds(3));

        await releasing.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(releasing.IsCompletedSuccessfully);
        Assert.True(wire.DeleteAttempts > 1, "the release should have retried at least once before giving up");
    }

    /// <summary>An origin that answers the claim once, and then is never there again.</summary>
    private sealed class DeadAfterTake(string takenBody) : HttpMessageHandler
    {
        public int DeleteAttempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/claim"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(takenBody, Encoding.UTF8, "application/json"),
                });

            DeleteAttempts++;
            throw new HttpRequestException("connection refused");
        }
    }

    private static List<ClaimHeartbeatRequest> Beats(Harness h) =>
        h.Wire.To("POST", "/api/issues/AER-1/claim/heartbeat")
            .Select(c => c.Read<ClaimHeartbeatRequest>())
            .ToList();
}
