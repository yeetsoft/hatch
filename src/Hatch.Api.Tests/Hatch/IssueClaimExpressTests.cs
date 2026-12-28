using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The claim tests from express protecting nothing to who let go of what: the
/// usage reading on a beat, the holder of a touch, and election.
/// </summary>
public class IssueClaimExpressTests : IssueClaimTestBase
{
    // ---- Express protects nothing, and marks nothing (HA-241) ----
    //
    // Rule 2 reads effective level alone - Express is not read anywhere in
    // Preemption.cs - so a held issue below emergency is exactly as exposed
    // with the flag set as without it, and does not jump the board's own
    // order by carrying it.

    [SkippableFact]
    public async Task AnExpressHeldIssue_IsPreemptedExactlyAsANonExpressOneWouldBe()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync(express: true);
        var token = await h.TakeAsync(victim);

        // Last in board order and held below emergency: told, the flag giving
        // it no immunity rule 2 does not already grant emergency work itself.
        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task AnExpressHeldIssue_NotLastInBoardOrder_IsNotToldAheadOfItsTurn()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var earlier = await h.FileAsync(express: true);
        var later = await h.FileAsync();
        var earlierToken = await h.TakeAsync(earlier, "somewhere:/checkouts/one");
        var laterToken = await h.TakeAsync(later, "elsewhere:/checkouts/two");

        // Express does not mark its own row as the one to preempt: the later,
        // non-express claim is still last in board order and is the one told.
        var told = Value(await h.Claims.Heartbeat(later, new ClaimHeartbeatRequest(laterToken, null), default));
        Assert.Equal(emergency, told.Key);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(earlier, new ClaimHeartbeatRequest(earlierToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task WithNormalLowAndEconomyClaims_TheEconomyOneIsToldFirstAndTheLowOneSecond()
    {
        await using var h = await NewAsync();
        var emergencyA = await h.FileAsync(priority: PriorityLevels.Emergency);
        await h.FileAsync(priority: PriorityLevels.Emergency);
        var normal = await h.FileAsync();
        var low = await h.FileAsync(priority: PriorityLevels.Low);
        var economy = await h.FileAsync(priority: PriorityLevels.Economy);
        var normalToken = await h.TakeAsync(normal, "somewhere:/checkouts/one");
        var lowToken = await h.TakeAsync(low, "elsewhere:/checkouts/two");
        var economyToken = await h.TakeAsync(economy, "anywhere:/checkouts/three");

        // Economy sits last in the walk, low second-to-last - so economy is
        // told first and low second, with two unclaimed emergency issues
        // giving two runners a turn to be told before normal's.
        var toldEconomy = Value(await h.Claims.Heartbeat(economy, new ClaimHeartbeatRequest(economyToken, null), default));
        Assert.Equal(emergencyA, toldEconomy.Key);

        var toldLow = Value(await h.Claims.Heartbeat(low, new ClaimHeartbeatRequest(lowToken, null), default));
        Assert.Equal(emergencyA, toldLow.Key);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(normal, new ClaimHeartbeatRequest(normalToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task FewerRunnersToldThanEmergencyIssues_TellsExactlyThatMany()
    {
        await using var h = await NewAsync();
        var emergencyA = await h.FileAsync(priority: PriorityLevels.Emergency);
        await h.FileAsync(priority: PriorityLevels.Emergency);
        var best = await h.FileAsync();
        var middle = await h.FileAsync();
        var worst = await h.FileAsync();

        var bestToken = await h.TakeAsync(best, "checkouts/best");
        var middleToken = await h.TakeAsync(middle, "checkouts/middle");
        var worstToken = await h.TakeAsync(worst, "checkouts/worst");

        // Worst first - it is last in board order, so it is told first; the
        // middle one then becomes last among what is left, and is told in
        // turn.
        var first = Value(await h.Claims.Heartbeat(worst, new ClaimHeartbeatRequest(worstToken, null), default));
        Assert.Equal(emergencyA, first.Key);

        var second = Value(await h.Claims.Heartbeat(middle, new ClaimHeartbeatRequest(middleToken, null), default));
        Assert.Equal(emergencyA, second.Key);

        // The best of the three is never told: by the time it would be last
        // among the untold, two runners have already been told, which is as
        // many as there are unclaimed emergency issues.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(best, new ClaimHeartbeatRequest(bestToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task ALiveRunnerHoldingNothing_BlocksPreemptionUntilItAges()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        await h.AddRunnerAsync("checkouts/free", Now);

        // A free runner takes the emergency ticket on its own next pass, so
        // preempting while one exists would spend a session for nothing.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);

        // Once that row ages past its own horizon it no longer reads as live,
        // and the same heartbeat is told.
        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task ALiveSessionHoldingNothing_BlocksPreemptionUntilItAges()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        var other = KeyOf("other-loop");
        h.Keys.Keys.Add(other);
        await h.AddSessionAsync(other.Id, "checkouts/free", Now);

        // A loop on the current CLI beats a session, not a runner row, and is
        // as free as a row holding nothing would be.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task ALiveSessionHoldingAClaimAtItsWhere_IsNotFree()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var victimToken = await h.TakeAsync(victim, "checkouts/victim");

        var other = KeyOf("other-loop");
        h.Keys.Keys.Add(other);
        await h.AddSessionAsync(other.Id, "checkouts/second", Now);
        h.Caller.Person = null;
        h.Caller.Key = other;
        var second = await h.FileAsync();
        var secondToken = await h.TakeAsync(second, "checkouts/second");

        // Both loops are working, so nothing is free; rule 3 tells whichever
        // claim is last, and rule 4 stops at one - which of the two is not
        // assumed here.
        var results = new[]
        {
            await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(victimToken, null), default),
            await h.Claims.Heartbeat(second, new ClaimHeartbeatRequest(secondToken, null), default),
        };

        var told = results.Where(r => r.Value is not null).ToList();
        Assert.Single(told);
        Assert.Equal(emergency, told[0].Value!.Key);
    }

    [SkippableFact]
    public async Task AClaimOnAHeldTakeoversMachine_IsNeverAVictim()
    {
        await using var h = await NewAsync();
        await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var key = KeyOf("taken-loop");
        h.Keys.Keys.Add(key);
        h.Caller.Person = null;
        h.Caller.Key = key;
        var token = await h.TakeAsync(victim, "checkouts/victim");
        await h.AddSessionAsync(key.Id, "checkouts/victim", Now);
        await AddTakeoverAsync(h, key.Id, heldAt: Now);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    [SkippableFact]
    public async Task ALoopUnderAnOpenTakeover_IsNotFree()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        var other = KeyOf("other-loop");
        h.Keys.Keys.Add(other);
        await h.AddSessionAsync(other.Id, "checkouts/free", Now);
        await h.AddRunnerAsync("checkouts/free", Now);
        await AddTakeoverAsync(h, other.Id, heldAt: null);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    /// <summary>An open takeover of the hostless machine these sessions run on, by a conversation of its own.</summary>
    private static async Task AddTakeoverAsync(Harness h, Guid apiKeyId, DateTimeOffset? heldAt)
    {
        var db = h.Connect();
        var conversation = new EfHatchConversation { Id = Guid.NewGuid(), ApiKeyId = apiKeyId, CreatedAt = Now, UpdatedAt = Now };
        db.Conversations.Add(conversation);
        db.RunnerTakeovers.Add(new EfHatchRunnerTakeover
        {
            Id = Guid.NewGuid(), ApiKeyId = apiKeyId, ConversationId = conversation.Id, Host = "",
            When = EfHatchRunnerTakeover.After, AskedAt = Now, HeldAt = heldAt,
        });
        await db.SaveChangesAsync();
    }

    [SkippableFact]
    public async Task AnEndedSession_DoesNotBlockPreemption()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        var other = KeyOf("other-loop");
        h.Keys.Keys.Add(other);
        await h.AddSessionAsync(other.Id, "checkouts/free", Now, endedAt: Now);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task ASessionWhoseKeyIsGone_DoesNotBlockPreemption_AndDoesNotThrow()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        await h.AddSessionAsync(Guid.NewGuid(), "checkouts/free", Now);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task ABeatRowAtTheHoldersCheckout_UnderAnotherName_IsWorking_NotFree()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "checkouts/victim");
        await h.AddRunnerAsync("old-name", Now, where: "checkouts/victim");

        // The claim's own heartbeat bumps the row at its checkout whatever the
        // row is named, so that row is the victim's loop and not a free one.
        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, told.Key);
    }

    [SkippableFact]
    public async Task TheSameRunnerHeartbeatingTwice_IsToldOnce()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim, "somewhere:/checkouts/one");

        var first = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));
        Assert.Equal(emergency, first.Key);

        // Its own next beat, still holding the ticket: the event the first
        // beat wrote is the record that it was already told, so this one
        // finds nobody left to tell it a second time.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);

        Assert.Single(await h.EventsAsync(victim), e => e.Kind == EfHatchIssueEvent.ClaimPreempted);
        Assert.Single(await h.CommentsAsync(emergency), c => c.Kind == EfHatchComment.Note);
    }

    [SkippableFact]
    public async Task AnEmergencyIssueThatIsItselfClaimed_TellsNobody()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        await h.TakeAsync(emergency, "checkouts/emergency-runner");
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    [SkippableFact]
    public async Task AnEmergencyIssueFoldedForAnUnrelatedReason_TellsNobody()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        await h.AskProseAsync(emergency, Now, "what should this be called?");
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        // Not actionable - waiting on a person, not on an agent - so rule 1
        // never holds, the same as an emergency issue already claimed.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    [SkippableFact]
    public async Task APreemptedHeartbeat_IsStillAPlainSuccessAnOlderHatchReads()
    {
        await using var h = await NewAsync();
        await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        var result = await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default);

        // Claim.cs:213 reads only answer.Ok - true of any 2xx, whatever shape
        // the body takes. Here that is a value with no Result wrapping it,
        // the same success shape TakeClaim already answers with.
        Assert.Null(result.Result);
        Assert.NotNull(result.Value);
    }

    // ---- A usage reading on the beat ----

    private const string Runner = "somewhere:/checkouts/one";

    private static RunnerUsageWindowDto[] Session(int percent) => [new("session", "Session", percent)];

    /// <summary>The one window's percent a row holds - the column is jsonb, so its text is not the text written.</summary>
    private static int PercentOf(EfHatchRunner row) =>
        JsonSerializer.Deserialize<List<RunnerUsageWindowDto>>(row.Usage!)!.Single().Percent;

    [SkippableFact]
    public async Task ABeatSendingASource_StoresItWithItsProbeOffOnTheRunnerRow()
    {
        await using var h = await NewAsync();
        await h.AddRunnerAsync(Runner, Now, usageReadAt: Now.AddMinutes(-3), usage: Session(7));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, Session(20), Now.AddMinutes(-2), "stream", "not signed in");
        var stored = await h.RunnerAsync(Runner);
        Assert.Equal("stream", stored.UsageSource);
        Assert.Equal("not signed in", stored.UsageProbeOff);

        // A reading with no source leaves both alone.
        await BeatAsync(h, issue, token, Session(30), Now.AddMinutes(-1));
        var kept = await h.RunnerAsync(Runner);
        Assert.Equal(30, PercentOf(kept));
        Assert.Equal("stream", kept.UsageSource);
        Assert.Equal("not signed in", kept.UsageProbeOff);

        // A source with a null reason clears the reason.
        await BeatAsync(h, issue, token, Session(40), Now, "probe");
        var cleared = await h.RunnerAsync(Runner);
        Assert.Equal("probe", cleared.UsageSource);
        Assert.Null(cleared.UsageProbeOff);
    }

    [SkippableFact]
    public async Task ABeatSendingASource_StoresItWithItsProbeOffOnTheLiveSession()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var sessionId = await h.AddSessionAsync(h.Caller.Key.Id, Runner, Now);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, Session(20), Now.AddMinutes(-2), "stream", "not signed in");
        var stored = await h.SessionAsync(sessionId);
        Assert.Equal("stream", stored.UsageSource);
        Assert.Equal("not signed in", stored.UsageProbeOff);

        await BeatAsync(h, issue, token, Session(30), Now.AddMinutes(-1));
        var kept = await h.SessionAsync(sessionId);
        Assert.Equal("stream", kept.UsageSource);
        Assert.Equal("not signed in", kept.UsageProbeOff);

        await BeatAsync(h, issue, token, Session(40), Now, "probe");
        var cleared = await h.SessionAsync(sessionId);
        Assert.Equal("probe", cleared.UsageSource);
        Assert.Null(cleared.UsageProbeOff);
    }

    [SkippableFact]
    public async Task ABeatSendingASourceWithNoReading_StoresNothing()
    {
        await using var h = await NewAsync();
        await h.AddRunnerAsync(Runner, Now);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, null, null, "stream", "off");

        var row = await h.RunnerAsync(Runner);
        Assert.Null(row.UsageSource);
        Assert.Null(row.UsageProbeOff);
    }

    [SkippableFact]
    public async Task ABeatWithAReading_IsWhatUtilizationAnswersForTheRunnersPerson()
    {
        await using var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.AddRunnerAsync(Runner, Now, forPersonId: nathan.Id);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);
        var readAt = Now.AddMinutes(-1);

        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, Session(42), readAt)).Result);

        var reading = Value(await h.Utilization.Get(default));
        Assert.Equal(UtilizationStates.Ok, reading.State);
        Assert.Equal(readAt, reading.ReadAt);
        Assert.Equal(42, Assert.Single(reading.Limits).Percent);
    }

    [SkippableFact]
    public async Task ABeatsPercentAbove100_IsStoredAs100()
    {
        await using var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.AddRunnerAsync(Runner, Now, forPersonId: nathan.Id);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, Session(140), Now);

        Assert.Equal(100, Assert.Single(Value(await h.Utilization.Get(default)).Limits).Percent);
    }

    [SkippableFact]
    public async Task ABeatsReading_LeavesAnotherPersonsRunnerAlone()
    {
        await using var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        var alice = h.Actors.AddPerson("Alice");
        var aliceReadAt = Now.AddMinutes(-2);
        await h.AddRunnerAsync(Runner, Now, forPersonId: nathan.Id);
        await h.AddRunnerAsync(
            "elsewhere:/checkouts/two", Now, forPersonId: alice.Id, usageReadAt: aliceReadAt, usage: Session(7));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, Session(42), Now);

        var theirs = await h.RunnerAsync("elsewhere:/checkouts/two");
        Assert.Equal(aliceReadAt, theirs.UsageReadAt);
        Assert.Equal(7, PercentOf(theirs));

        h.Actors.Principal = alice;
        Assert.Equal(7, Assert.Single(Value(await h.Utilization.Get(default)).Limits).Percent);
    }

    // ---- A touch names the holder by ClaimedBy, not by Where ----

    private static EfApiKey LiveLoopKey() => new()
    {
        Name = "live-loop",
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
    };

    private static EfApiKey ElderKey() => new()
    {
        Name = "elder",
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
    };

    [SkippableFact]
    public async Task ABeat_BumpsOnlyTheRowNamedByClaimedBy()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = LiveLoopKey();
        var ghostSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("ghost", ghostSeenAt, where: SharedWhere);
        await h.AddRunnerAsync("live-loop", Now, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await BeatAsync(h, issue, token, null, null);

        Assert.Equal(Now.AddSeconds(10), (await h.RunnerAsync("live-loop")).LastSeenAt);
        Assert.Equal(ghostSeenAt, (await h.RunnerAsync("ghost")).LastSeenAt);
    }

    [SkippableFact]
    public async Task AReleaseWithTheToken_BumpsOnlyTheRowNamedByClaimedBy()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = LiveLoopKey();
        var ghostSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("ghost", ghostSeenAt, where: SharedWhere);
        await h.AddRunnerAsync("live-loop", Now, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.Claims.ReleaseClaim(issue, token, default);

        Assert.Equal(Now.AddSeconds(10), (await h.RunnerAsync("live-loop")).LastSeenAt);
        Assert.Equal(ghostSeenAt, (await h.RunnerAsync("ghost")).LastSeenAt);
    }

    private const string OtherWhere = "somewhere:/checkouts/other";

    [SkippableFact]
    public async Task ABeat_LeavesTheKeysRowAtAnotherCheckoutAlone()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = LiveLoopKey();
        var quietSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("live-loop", quietSeenAt, where: OtherWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await BeatAsync(h, issue, token, null, null);

        Assert.Equal(quietSeenAt, (await h.RunnerAsync("live-loop")).LastSeenAt);
    }

    [SkippableFact]
    public async Task AReleaseWithTheToken_LeavesTheKeysRowAtAnotherCheckoutAlone()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = LiveLoopKey();
        var quietSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("live-loop", quietSeenAt, where: OtherWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.Claims.ReleaseClaim(issue, token, default);

        Assert.Equal(quietSeenAt, (await h.RunnerAsync("live-loop")).LastSeenAt);
    }

    [SkippableFact]
    public async Task ABeatWhoseClaimedByNamesNoRow_TouchesNothing()
    {
        await using var h = await NewAsync();
        var seenAt = Now.AddHours(-1);
        await h.AddRunnerAsync(Runner, seenAt, where: Runner);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await BeatAsync(h, issue, token, null, null);

        Assert.Equal(seenAt, (await h.RunnerAsync(Runner)).LastSeenAt);
    }

    // ---- A beat writes to exactly one place: the caller's own record ----

    [SkippableFact]
    public async Task UnderAKey_ABeatMovesTheLiveSessionAndItsUsage_AndNoOldNameRow()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var oldSeenAt = Now.AddHours(-1);
        var sessionId = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        await h.AddRunnerAsync("old", oldSeenAt, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        // Every fifty seconds for three minutes: well past the gone window.
        var readAt = Now;
        for (var i = 0; i < 4; i++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(50));
            readAt = h.Time.GetUtcNow();
            Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, Session(10 + i), readAt)).Result);

            var live = await h.SessionAsync(sessionId);
            Assert.Equal(readAt, live.LastSeenAt);
            Assert.True(live.LastSeenAt >= h.RunnersRule.Cutoff(readAt));
        }

        var session = await h.SessionAsync(sessionId);
        Assert.Equal(readAt, session.UsageReadAt);
        Assert.Equal(13, JsonSerializer.Deserialize<List<RunnerUsageWindowDto>>(session.Usage!)!.Single().Percent);

        var old = await h.RunnerAsync("old");
        Assert.Equal(oldSeenAt, old.LastSeenAt);
        Assert.Null(old.Usage);
        Assert.Null(old.UsageReadAt);
    }

    /// <summary>
    /// HA-2536: the claim heartbeat's own writer, same as the loop's
    /// heartbeat - a beat resending the identical reading must not move
    /// <c>UsageReceivedAt</c>.
    /// </summary>
    [SkippableFact]
    public async Task UnderAKey_ABeatResendingTheIdenticalReading_LeavesUsageReceivedAtAtTheFirstBeat()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var sessionId = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(50));
        var readAt = h.Time.GetUtcNow();
        await BeatAsync(h, issue, token, Session(10), readAt);
        var firstReceivedAt = (await h.SessionAsync(sessionId)).UsageReceivedAt;

        h.Time.Advance(TimeSpan.FromSeconds(50));
        await BeatAsync(h, issue, token, Session(10), readAt);

        Assert.Equal(firstReceivedAt, (await h.SessionAsync(sessionId)).UsageReceivedAt);
    }

    [SkippableFact]
    public async Task UnderAKey_AnEndedSessionAtTheCheckout_IsLeftAlone()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var endedSeenAt = Now.AddHours(-2);
        var ended = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, endedSeenAt, endedAt: endedSeenAt);
        var live = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await BeatAsync(h, issue, token, Session(5), h.Time.GetUtcNow());

        Assert.Equal(Now.AddSeconds(10), (await h.SessionAsync(live)).LastSeenAt);
        var history = await h.SessionAsync(ended);
        Assert.Equal(endedSeenAt, history.LastSeenAt);
        Assert.Null(history.Usage);
    }

    [SkippableFact]
    public async Task AnOlderCliUnderADifferentlyNamedKey_KeepsTheRowThatWasLiveAtTheClaim_AndNoOther()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var oldSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("current", Now, where: SharedWhere);
        await h.AddRunnerAsync("old", oldSeenAt, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        var readAt = Now;
        for (var i = 0; i < 4; i++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(50));
            readAt = h.Time.GetUtcNow();
            await BeatAsync(h, issue, token, Session(20), readAt);

            Assert.True((await h.RunnerAsync("current")).LastSeenAt >= h.RunnersRule.Cutoff(readAt));
        }

        var current = await h.RunnerAsync("current");
        Assert.Equal(readAt, current.UsageReadAt);
        Assert.Equal(20, PercentOf(current));

        var old = await h.RunnerAsync("old");
        Assert.Equal(oldSeenAt, old.LastSeenAt);
        Assert.Null(old.Usage);
    }

    [SkippableFact]
    public async Task AnOlderCliWithNoRowLiveAtTheClaim_TouchesNothing_AndTheBeatStillSucceeds()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var oldSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync("old", oldSeenAt, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, Session(20), h.Time.GetUtcNow())).Result);

        var old = await h.RunnerAsync("old");
        Assert.Equal(oldSeenAt, old.LastSeenAt);
        Assert.Null(old.Usage);
    }

    [SkippableFact]
    public async Task AReleaseWithTheToken_MovesTheLiveSession_AndNoOldNameRow()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key");
        var oldSeenAt = Now.AddHours(-1);
        var sessionId = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        await h.AddRunnerAsync("old", oldSeenAt, where: SharedWhere);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.Claims.ReleaseClaim(issue, token, default);

        Assert.Equal(Now.AddSeconds(10), (await h.SessionAsync(sessionId)).LastSeenAt);
        Assert.Equal(oldSeenAt, (await h.RunnerAsync("old")).LastSeenAt);
    }

    [SkippableFact]
    public async Task ALoopThatOnlyHeartbeatsItsClaim_StaysTheMergeTrainsDriver()
    {
        await using var h = await NewAsync();
        h.Caller.Person = null;
        var first = KeyOf("first-loop");
        var second = KeyOf("second-loop");
        h.Keys.Keys.Add(first);
        h.Keys.Keys.Add(second);
        h.Caller.Key = first;

        // The second loop is the elder, so it would win the moment the first
        // dropped out; neither beats a session of its own again.
        await h.AddSessionAsync(second.Id, "other:/checkout", Now, standing: true, startedAt: Now.AddHours(-2));
        await h.AddSessionAsync(first.Id, SharedWhere, Now, standing: true, startedAt: Now.AddHours(-1));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        for (var i = 0; i < 4; i++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(50));
            await BeatAsync(h, issue, token, null, null);
        }

        var drivers = await h.RunnersRule.DriversAsync(h.Connect(), h.Keys, h.Time.GetUtcNow(), default);

        Assert.Equal(["AER"], drivers["first-loop"]);
        Assert.False(drivers.ContainsKey("second-loop"));
    }

    [SkippableFact]
    public async Task ASessionsReading_IsWhatUtilizationAnswersForTheKeysOwner_AndNobodyElse()
    {
        await using var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        var alice = h.Actors.AddPerson("Alice");
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("loop-key", owner: nathan.Id);
        h.Keys.Keys.Add(h.Caller.Key);
        var aliceKey = KeyOf("alice-key", owner: alice.Id);
        h.Keys.Keys.Add(aliceKey);
        await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        await h.AddSessionAsync(
            aliceKey.Id, "elsewhere:/checkout", Now, usage: Session(7), usageReadAt: Now.AddMinutes(-2));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);
        var readAt = Now.AddMinutes(-1);

        await BeatAsync(h, issue, token, Session(42), readAt);

        h.Actors.Principal = nathan;
        var mine = Value(await h.Utilization.Get(default));
        Assert.Equal(readAt, mine.ReadAt);
        Assert.Equal(42, Assert.Single(mine.Limits).Percent);

        h.Actors.Principal = alice;
        Assert.Equal(7, Assert.Single(Value(await h.Utilization.Get(default)).Limits).Percent);
    }

    [SkippableFact]
    public async Task ABeatWithNoUsableReading_LeavesTheRowsReadingAsSeeded()
    {
        await using var h = await NewAsync();
        var seededAt = Now.AddMinutes(-3);
        await h.AddRunnerAsync(Runner, Now, usageReadAt: seededAt, usage: Session(7));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        // Absent, empty, and windows with no read time - the last must not
        // null out the timestamp the row already holds.
        await BeatAsync(h, issue, token, null, Now);
        await BeatAsync(h, issue, token, [], Now);
        await BeatAsync(h, issue, token, Session(90), null);

        var row = await h.RunnerAsync(Runner);
        Assert.Equal(seededAt, row.UsageReadAt);
        Assert.Equal(7, PercentOf(row));
    }

    [SkippableTheory]
    [InlineData(-1, 7)]  // older than the row's own: the row keeps its reading
    [InlineData(0, 90)]  // equal: replaced
    [InlineData(1, 90)]  // newer: replaced
    public async Task ABeatsReading_IsGuardedAgainstOneOlderThanTheRows(int minutesFromRows, int expectedPercent)
    {
        await using var h = await NewAsync();
        var rowsReadAt = Now.AddMinutes(-3);
        await h.AddRunnerAsync(Runner, Now, usageReadAt: rowsReadAt, usage: Session(7));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        await BeatAsync(h, issue, token, Session(90), rowsReadAt.AddMinutes(minutesFromRows));

        var row = await h.RunnerAsync(Runner);
        Assert.Equal(expectedPercent, PercentOf(row));
        Assert.Equal(rowsReadAt.AddMinutes(Math.Max(minutesFromRows, 0)), row.UsageReadAt);
    }

    [SkippableFact]
    public async Task ARefusedBeat_WritesNoReading()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 0);
        var seededAt = Now.AddMinutes(-3);
        await h.AddRunnerAsync(Runner, Now, usageReadAt: seededAt, usage: Session(7));
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        // A wrong token, then the right one after the lease has expired.
        Conflict(await BeatAsync(h, issue, Guid.NewGuid(), Session(90), Now));
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));
        Conflict(await BeatAsync(h, issue, token, Session(90), Now.AddMinutes(10)));

        var row = await h.RunnerAsync(Runner);
        Assert.Equal(seededAt, row.UsageReadAt);
        Assert.Equal(7, PercentOf(row));
    }

    [SkippableFact]
    public async Task ABeatWhoseRunnerHasNoRow_WritesNothingAndSucceeds()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, Session(42), Now)).Result);
    }

    // ---- Election reads the touched row, not the shared Where ----

    [SkippableFact]
    public async Task OfTwoRowsSharingAWhere_TheClaimsHolderIsElectedNotTheOlderGhost()
    {
        await using var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        h.Caller.Person = null;
        h.Caller.Key = LiveLoopKey();
        var ghostSeenAt = Now.AddHours(-1);
        await h.AddRunnerAsync(
            "ghost", ghostSeenAt, where: SharedWhere, firstSeenAt: Now.AddDays(-1), remotes: "example.com/o/r");
        await h.AddRunnerAsync("live-loop", Now, where: SharedWhere, remotes: "example.com/o/r");
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, SharedWhere);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await BeatAsync(h, issue, token, null, null);

        var drivers = await h.RunnersRule.DriversAsync(h.Connect(), new StubAuthService(), h.Time.GetUtcNow(), default);

        Assert.Equal(["AER"], drivers["live-loop"]);
        Assert.True(!drivers.TryGetValue("ghost", out var ghostDrives) || ghostDrives.Count == 0);
    }

    [SkippableFact]
    public async Task ALongRunningHolder_StaysElectedPastTheHorizonWhileAYoungerRowBeatsNormally()
    {
        await using var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        h.Caller.Person = null;
        h.Caller.Key = ElderKey();
        // Elder's row sits at the checkout the claim is taken at: a claim
        // heartbeat bumps the holder's row at that checkout and no other (a
        // row at another checkout is covered by the "LeavesTheKeysRowAtAnother
        // CheckoutAlone" tests).
        await h.AddRunnerAsync("elder", Now, where: Runner, firstSeenAt: Now.AddDays(-1), remotes: "example.com/o/r");
        await h.AddRunnerAsync("younger", Now, remotes: "example.com/o/r");
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, Runner);

        for (var i = 0; i < 5; i++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(30));
            await BeatAsync(h, issue, token, null, null);
            await h.Connect().LegacyRunners.Where(r => r.Name == "younger")
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.LastSeenAt, h.Time.GetUtcNow()), default);

            var drivers = await h.RunnersRule.DriversAsync(
                h.Connect(), new StubAuthService(), h.Time.GetUtcNow(), default);

            Assert.Equal(["AER"], drivers["elder"]);
            Assert.Empty(drivers["younger"]);
        }
    }

    // ---- Who let go of what ----
    //
    // LetGo.ByAsync's prefilter reads the release payload, a jsonb column:
    // `LIKE` is not an operator Postgres has for it, and a cast to text would
    // match nothing, since it prints `"key": "value"`. LetGoTests covers the
    // fold; these cover the read, which EF's in-memory provider cannot.

    private static async Task<long> OnlyIssueIdAsync(Harness h) =>
        (await h.Connect().Issues.AsNoTracking().SingleAsync()).Id;

    private static async Task DropAsync(Harness h, string issue, string runner) =>
        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, await h.TakeAsync(issue, runner), ClaimOutcomes.Dropped, default));

    [SkippableFact]
    public async Task ADropByARunner_IsFoldedForThatRunnerAndNoOther()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await DropAsync(h, issue, "host:/a");
        var id = await OnlyIssueIdAsync(h);

        var byA = await LetGo.ByAsync(h.Connect(), "host:/a", default);
        var byB = await LetGo.ByAsync(h.Connect(), "host:/b", default);

        Assert.Equal(id, Assert.Single(byA).Key);
        Assert.Equal("host:/a", byA[id].Runner);
        Assert.Empty(byB);
    }

    [SkippableFact]
    public async Task ANewerDropByAnotherRunner_MovesTheRecordToThem()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await DropAsync(h, issue, "host:/a");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await DropAsync(h, issue, "host:/b");
        var id = await OnlyIssueIdAsync(h);

        Assert.Empty(await LetGo.ByAsync(h.Connect(), "host:/a", default));
        Assert.Equal(id, Assert.Single(await LetGo.ByAsync(h.Connect(), "host:/b", default)).Key);
    }

    [SkippableFact]
    public async Task AStatusChangeSinceTheDrop_ClearsTheRecord()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await DropAsync(h, issue, "host:/a");
        var id = await OnlyIssueIdAsync(h);

        var db = h.Connect();
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = id, Actor = "ann", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddMinutes(5),
        });
        await db.SaveChangesAsync();

        Assert.Empty(await LetGo.ByAsync(h.Connect(), "host:/a", default));
    }

    [SkippableFact]
    public async Task ARunnerNameNeedingEscapes_IsStillFound()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        const string runner = "host:/a \"b\"";
        await DropAsync(h, issue, runner);
        var id = await OnlyIssueIdAsync(h);

        Assert.Equal(id, Assert.Single(await LetGo.ByAsync(h.Connect(), runner, default)).Key);
    }

    // ---- A session that spent nothing is not a drop ----
    //
    // The rule itself is SpentNothingTests'; these cover the release that asks
    // it, and the replay of a night that used to hold a ticket for a person.

    [SkippableFact]
    public async Task ADropAfterASessionThatSpentNothing_IsMarkedAndNotCounted()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, "host-one:/work/tree");
        await WorkLogRowAsync(h, issue, tokens: 0, isError: true);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        var payload = await ReleasePayloadAsync(h, issue);
        Assert.Equal(ClaimOutcomes.Dropped, payload.GetProperty("outcome").GetString());
        Assert.Equal("host-one:/work/tree", payload.GetProperty("runner").GetString());
        Assert.True(payload.GetProperty("spentNothing").GetBoolean());
        Assert.Equal(0, await LetGoCountAsync(h, issue));
        Assert.Empty(await LetGo.ByAsync(h.Connect(), "host-one:/work/tree", default));
    }

    [SkippableFact]
    public async Task ADropAfterASessionThatSpentNothing_StillCarriesAReasonTheRunnerSent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await WorkLogRowAsync(h, issue, tokens: 0, isError: true);

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.Quiet, default));

        var payload = await ReleasePayloadAsync(h, issue);
        Assert.Equal(ClaimLostReasons.Quiet, payload.GetProperty("reason").GetString());
        Assert.True(payload.GetProperty("spentNothing").GetBoolean());
    }

    [SkippableFact]
    public async Task ADropWithNoWorkLogRow_IsCountedAsItAlwaysWas()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, "host-one:/work/tree");

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        Assert.False((await ReleasePayloadAsync(h, issue)).TryGetProperty("spentNothing", out _));
        Assert.Equal(1, await LetGoCountAsync(h, issue));
        Assert.Single(await LetGo.ByAsync(h.Connect(), "host-one:/work/tree", default));
    }

    [SkippableFact]
    public async Task ADropAfterARowThatSpentTokens_IsCountedAsItAlwaysWas()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await WorkLogRowAsync(h, issue, tokens: 5000, isError: true);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        Assert.False((await ReleasePayloadAsync(h, issue)).TryGetProperty("spentNothing", out _));
        Assert.Equal(1, await LetGoCountAsync(h, issue));
    }

    [SkippableFact]
    public async Task ADropAfterARowThatIsNotAnError_IsCountedAsItAlwaysWas()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await WorkLogRowAsync(h, issue, tokens: 0, isError: false);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        Assert.False((await ReleasePayloadAsync(h, issue)).TryGetProperty("spentNothing", out _));
        Assert.Equal(1, await LetGoCountAsync(h, issue));
    }

    [SkippableTheory]
    [InlineData(ClaimOutcomes.Worked)]
    [InlineData(ClaimOutcomes.Recused)]
    [InlineData(ClaimOutcomes.Unservable)]
    [InlineData(ClaimOutcomes.Abandoned)]
    [InlineData(ClaimOutcomes.Unstarted)]
    [InlineData(ClaimOutcomes.UsageLimited)]
    [InlineData(ClaimOutcomes.Preempted)]
    [InlineData(null)]
    public async Task AReleaseWithAnyOtherOutcome_IsNeverMarked(string? outcome)
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await WorkLogRowAsync(h, issue, tokens: 0, isError: true);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, outcome, default));

        Assert.False((await ReleasePayloadAsync(h, issue)).TryGetProperty("spentNothing", out _));
    }

    [SkippableFact]
    public async Task ARowFromAnEarlierClaim_IsNotThisClaims()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var first = await h.TakeAsync(issue);
        await WorkLogRowAsync(h, issue, tokens: 0, isError: true);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, first, ClaimOutcomes.Worked, default));
        h.Time.Advance(TimeSpan.FromMinutes(10));

        var second = await h.TakeAsync(issue);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, second, ClaimOutcomes.Dropped, default));

        var released = (await h.EventsAsync(issue)).Last(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.False(released.Payload!.Value.TryGetProperty("spentNothing", out _));
        Assert.Equal(1, await LetGoCountAsync(h, issue));
    }

    [SkippableFact]
    public async Task ADropAfterTwoRows_IsMarkedOnlyWhenBothSpentNothing()
    {
        await using var h = await NewAsync();
        var both = await h.FileAsync();
        var bothToken = await h.TakeAsync(both);
        await WorkLogRowAsync(h, both, tokens: 0, isError: true);
        await WorkLogRowAsync(h, both, tokens: 0, isError: true);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(both, bothToken, ClaimOutcomes.Dropped, default));

        var one = await h.FileAsync();
        var oneToken = await h.TakeAsync(one);
        await WorkLogRowAsync(h, one, tokens: 0, isError: true);
        await WorkLogRowAsync(h, one, tokens: 42, isError: true);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(one, oneToken, ClaimOutcomes.Dropped, default));

        Assert.True((await ReleasePayloadAsync(h, both)).GetProperty("spentNothing").GetBoolean());
        Assert.False((await ReleasePayloadAsync(h, one)).TryGetProperty("spentNothing", out _));
    }

    /// <summary>
    /// The calls HA-2433's history holds for one runner, three times over: a
    /// claim, a work-log row with no tokens that ended in error, a comment, a
    /// stall mark (second and third rounds), and a release with "dropped". The
    /// ticket used to end held for a person; it ends with a clean record.
    /// </summary>
    [SkippableFact]
    public async Task ThreeSessionsThatSpentNothing_LeaveNoStallMarkAndNoLetGo()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var runner = "host-one:/work/tree";
        h.Caller.Key = new EfApiKey { Name = "runner-one", Prefix = "hatch_ak_x", Hash = [1], CreatedAt = Now };

        var comments = new List<string>();
        for (var round = 1; round <= 3; round++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(20));
            var token = await h.TakeAsync(issue, runner);

            var at = h.Time.GetUtcNow();
            var posted = await new IssueWorkLogController(h.Connect(), h.Time, h.Caller).PostEntry(
                issue,
                new WorkLogEntryRequest(
                    $"session-{round}", at, at.AddSeconds(2), 2000, null, null, IsError: true, Turns: 0, CostUsd: null, Models: []),
                default);
            Assert.IsNotType<ObjectResult>(posted.Result);

            var comment = $"round {round}: the session ended in error";
            comments.Add(comment);
            Value(await h.Thread.AddComment(issue, new CommentCreateRequest(comment), default));

            if (round > 1)
            {
                var stall = new IssueStallController(h.Connect(), h.Actors, h.Rule, h.Caller, h.Time);
                Assert.NotNull(Value(await stall.PutStall(issue, new StallRequest("ended in error"), default)));
            }

            Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));
        }

        var row = await h.RowAsync(issue);
        Assert.Null(row.StalledAt);
        Assert.Null(row.StalledWhy);
        Assert.Equal(0, await LetGoCountAsync(h, issue));
        Assert.Empty(await LetGo.ByAsync(h.Connect(), runner, default));

        var events = await h.EventsAllAsync(issue);
        Assert.Equal(2, events.Count(e => e.Kind == EfHatchIssueEvent.StallDeclined));
        Assert.DoesNotContain(events, e => e.Kind == EfHatchIssueEvent.Stalled);
        Assert.All(
            events.Where(e => e.Kind == EfHatchIssueEvent.ClaimReleased),
            e => Assert.True(e.Payload!.Value.GetProperty("spentNothing").GetBoolean()));

        // The runner's own words are untouched.
        Assert.Equal(comments, (await h.CommentsAsync(issue)).Select(c => c.Body).ToList());
    }
}
