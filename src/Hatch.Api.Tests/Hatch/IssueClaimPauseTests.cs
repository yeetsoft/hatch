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
/// The claim tests of a session that is paused: three that spent nothing pause
/// it, and a paused session gets no work.
/// </summary>
public class IssueClaimPauseTests : IssueClaimTestBase
{
    // ---- Three sessions that spent nothing pause the session (HA-2455) ----

    [SkippableFact]
    public async Task ThreeTicketsThatSpentNothing_PauseTheSession()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;

        var last = "";
        DateTimeOffset at = default;
        for (var i = 0; i < 3; i++)
        {
            last = await h.FileAsync();
            at = h.Time.GetUtcNow();
            await DropAsync(h, last);
            if (i == 1) Assert.Equal(2, (await h.SessionAsync(id)).PauseStreak);
        }

        var session = await h.SessionAsync(id);
        Assert.Equal(at.AddMinutes(60), session.AgentDownUntil);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Equal(
            $"3 sessions in a row ended in error without spending a token, the last on {last}", session.AgentDownLine);
        Assert.True(session.AgentDownLine!.Length <= EfHatchRunner.MaxAgentDownLineLength);
        Assert.Equal(0, session.PauseStreak);
    }

    [SkippableFact]
    public async Task TheReleaseThatSetsThePause_OpensTheFailureRowInTheSameSave()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;

        for (var i = 0; i < 2; i++)
        {
            await DropAsync(h, await h.FileAsync());
            Assert.Empty(await h.Connect().RunnerFailures.AsNoTracking().ToListAsync());
        }

        var at = h.Time.GetUtcNow();
        await DropAsync(h, await h.FileAsync());

        var session = await h.SessionAsync(id);
        var row = Assert.Single(await h.Connect().RunnerFailures.AsNoTracking().ToListAsync());
        Assert.Equal((h.Caller.Key!.Id, PauseWhere, "board-paused", session.AgentDownLine), (row.ApiKeyId, row.Where, row.Kind, row.Why));
        Assert.Equal((at, at, (DateTimeOffset?)null), (row.BeganAt, row.LastReportedAt, row.EndedAt));
    }

    [SkippableFact]
    public async Task OneTicketThatSpentNothingThreeTimes_PausesTheSession()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        var issue = await h.FileAsync();
        for (var i = 0; i < 3; i++) await DropAsync(h, issue);

        var session = await h.SessionAsync(id);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Contains(issue, session.AgentDownLine);
    }

    [SkippableFact]
    public async Task TwoReleasesThatSpentNothing_DoNotPause()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        for (var i = 0; i < 2; i++) await DropAsync(h, await h.FileAsync());

        var session = await h.SessionAsync(id);
        Assert.Null(session.AgentDownUntil);
        Assert.Null(session.AgentDownKind);
        Assert.Null(session.AgentDownLine);
        Assert.Equal(2, session.PauseStreak);
    }

    [SkippableFact]
    public async Task AReleaseThatSpentTokens_SetsTheCountToZero()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync());
        await DropAsync(h, await h.FileAsync());
        await DropAsync(h, await h.FileAsync(), tokens: 500);
        Assert.Equal(0, (await h.SessionAsync(id)).PauseStreak);

        await DropAsync(h, await h.FileAsync());
        await DropAsync(h, await h.FileAsync());
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task AReleaseWithNoWorkLogRow_LeavesTheCountAlone()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync());
        await DropAsync(h, await h.FileAsync(), tokens: null);
        Assert.Equal(1, (await h.SessionAsync(id)).PauseStreak);
    }

    /// <summary>The pause trusts the work log over the runner's word (HA-3439): an outcome of any kind, or none, counts.</summary>
    [SkippableTheory]
    [InlineData(null)]
    [InlineData(ClaimOutcomes.Worked)]
    [InlineData(ClaimOutcomes.UsageLimited)]
    [InlineData(ClaimOutcomes.Unstarted)]
    [InlineData(ClaimOutcomes.Abandoned)]
    [InlineData(ClaimOutcomes.Unservable)]
    [InlineData(ClaimOutcomes.Recused)]
    public async Task ThreeReleasesThatSpentNothing_PauseTheSession_WhateverOutcomeTheyCarry(string? outcome)
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;

        for (var i = 0; i < 2; i++)
        {
            await DropAsync(h, await h.FileAsync(), outcome: outcome);
            Assert.Equal(i + 1, (await h.SessionAsync(id)).PauseStreak);
        }

        var last = await h.FileAsync();
        await DropAsync(h, last, outcome: outcome);

        var session = await h.SessionAsync(id);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Contains(last, session.AgentDownLine);
        Assert.Equal(0, session.PauseStreak);

        var next = await h.FileAsync();
        var refusal = Conflict(await h.Claims.TakeClaim(next, new ClaimRequest(PauseWhere), default));
        Assert.Contains("the board paused this runner", refusal);
        Assert.Null((await h.RowAsync(next)).ClaimToken);
    }

    [SkippableFact]
    public async Task APreemptedRelease_LeavesTheCountAlone()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync());
        for (var i = 0; i < 3; i++)
            await DropAsync(h, await h.FileAsync(), tokens: 0, outcome: ClaimOutcomes.Preempted);

        var session = await h.SessionAsync(id);
        Assert.Equal(1, session.PauseStreak);
        Assert.Null(session.AgentDownUntil);
    }

    [SkippableTheory]
    [InlineData(null)]
    [InlineData(ClaimOutcomes.Worked)]
    [InlineData(ClaimOutcomes.UsageLimited)]
    public async Task AReleaseWhoseRowsSpentTokens_SetsTheCountToZero_WhateverOutcomeItCarries(string? outcome)
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync());
        await DropAsync(h, await h.FileAsync(), outcome: outcome);
        Assert.Equal(2, (await h.SessionAsync(id)).PauseStreak);

        await DropAsync(h, await h.FileAsync(), tokens: 500, outcome: outcome);
        Assert.Equal(0, (await h.SessionAsync(id)).PauseStreak);
    }

    [SkippableFact]
    public async Task ANoOutcomeReleaseWithNoWorkLogRow_LeavesTheCountAlone()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync(), outcome: null);
        await DropAsync(h, await h.FileAsync(), tokens: null, outcome: null);
        Assert.Equal(1, (await h.SessionAsync(id)).PauseStreak);
    }

    [SkippableFact]
    public async Task ANoOutcomeReleaseThatSpentNothing_CountsForThePauseButNotForTheLetGoCount()
    {
        var (h, id) = await PausableAsync();
        await using var _h = h;
        var issue = await h.FileAsync();
        await DropAsync(h, issue, outcome: null);

        Assert.Equal(1, (await h.SessionAsync(id)).PauseStreak);
        Assert.False(
            (await ReleasePayloadAsync(h, issue)).TryGetProperty("spentNothing", out _));
        Assert.Equal(0, await LetGoCountAsync(h, issue));
    }

    // ---- A dropped release that made a split counts as worked (HA-4256) ----

    [SkippableFact]
    public async Task ADroppedReleaseThatMadeASplit_IsRecordedWorked_AndResetsThePauseStreak()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await DropAsync(h, await h.FileAsync());
        Assert.Equal(1, (await h.SessionAsync(id)).PauseStreak);

        var issue = await h.FileAsync();
        await DropWithSplitAsync(h, issue);

        Assert.Equal(0, (await h.SessionAsync(id)).PauseStreak);
        var payload = await ReleasePayloadAsync(h, issue);
        Assert.Equal(ClaimOutcomes.Worked, payload.GetProperty("outcome").GetString());
        Assert.False(payload.TryGetProperty("spentNothing", out var ignored));
        Assert.Equal(0, await LetGoCountAsync(h, issue));
    }

    [SkippableFact]
    public async Task ADroppedReleaseWithNoSplit_StaysDropped()
    {
        var (h, _) = await PausableAsync();
        await using var _h = h;
        var issue = await h.FileAsync();

        await DropAsync(h, issue);

        Assert.Equal(ClaimOutcomes.Dropped, (await ReleasePayloadAsync(h, issue)).GetProperty("outcome").GetString());
    }

    [SkippableFact]
    public async Task TwoSessionsUnderOneKey_OnlyTheOneThatFailedIsPaused()
    {
        var (h, failing) = await PausableAsync();
        await using var _ = h;
        var other = await h.AddSessionAsync(h.Caller.Key!.Id, "host-two:/work/other", Now);

        for (var i = 0; i < 3; i++) await DropAsync(h, await h.FileAsync());

        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await h.SessionAsync(failing)).AgentDownKind);
        var untouched = await h.SessionAsync(other);
        Assert.Null(untouched.AgentDownUntil);
        Assert.Null(untouched.AgentDownKind);
        Assert.Equal(0, untouched.PauseStreak);
    }

    [SkippableFact]
    public async Task AReleaseAtACheckoutWithNoLiveSession_CountsNothing()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        for (var i = 0; i < 3; i++) await DropAsync(h, await h.FileAsync(), where: "host-three:/work/none");

        var session = await h.SessionAsync(id);
        Assert.Equal(0, session.PauseStreak);
        Assert.Null(session.AgentDownUntil);
    }

    [SkippableFact]
    public async Task ARunnerPauseAfterOfZero_NeverPauses()
    {
        var (h, id) = await PausableAsync(pauseAfter: 0);
        await using var _ = h;
        for (var i = 0; i < 5; i++) await DropAsync(h, await h.FileAsync());

        var session = await h.SessionAsync(id);
        Assert.Null(session.AgentDownUntil);
        Assert.Equal(0, session.PauseStreak);
    }

    [SkippableFact]
    public async Task ARunnerPauseAfterOfOne_PausesOnTheFirst_ForTheConfiguredMinutes()
    {
        var (h, id) = await PausableAsync(pauseAfter: 1, pauseMinutes: 5);
        await using var _ = h;
        var at = h.Time.GetUtcNow();
        await DropAsync(h, await h.FileAsync());
        Assert.Equal(at.AddMinutes(5), (await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task LiftingAPause_AndThreeMoreFailures_PausesTheSessionAgain()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        for (var i = 0; i < 3; i++) await DropAsync(h, await h.FileAsync());
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await h.SessionAsync(id)).AgentDownKind);

        var runner = h.Caller.Key!;
        h.Keys.Keys.Add(runner);
        h.Caller.Key = null;
        var lifted = await h.Runners.DeleteRunnerSessionPause(runner.Name, id, default);
        h.Caller.Key = runner;

        Assert.IsType<NoContentResult>(lifted);
        var cleared = await h.SessionAsync(id);
        Assert.Null(cleared.AgentDownUntil);
        Assert.Equal(0, cleared.PauseStreak);

        for (var i = 0; i < 3; i++) await DropAsync(h, await h.FileAsync());
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await h.SessionAsync(id)).AgentDownKind);
    }

    [Theory]
    [InlineData(-1, 0, 3, 60)]
    [InlineData(0, -5, 0, 60)]
    [InlineData(2, 15, 2, 15)]
    [InlineData(5, 1, 5, 1)]
    public void TheRunnerPauseSettings_AreGuardedInOnePlace(int after, int minutes, int wantAfter, int wantMinutes)
    {
        var rule = TestClaims.With(runnerPauseAfter: after, runnerPauseMinutes: minutes);
        Assert.Equal(wantAfter, rule.RunnerPauseAfter);
        Assert.Equal(wantMinutes, rule.RunnerPauseMinutes);
    }

    [Fact]
    public void TheRunnerPauseDefaults_AreThreeAndSixtyMinutes()
    {
        var options = new HatchOptions();
        Assert.Equal(3, options.RunnerPauseAfter);
        Assert.Equal(60, options.RunnerPauseMinutes);
    }

    // ---- A paused session gets no work (HA-2456) ----

    private static RunnerInstructionDto Told(Harness h, EfHatchRunnerSession session) =>
        RunnerSessions.Instruct(session, null, "runner-one", "runner-one", [], now: h.Time.GetUtcNow());

    /// <summary>A session the board has already paused, written straight - the pause is not what is under test.</summary>
    private static async Task PauseSessionAsync(
        Harness h, int id, string kind = RunnerAgentDownKinds.BoardPaused, int minutes = 60)
    {
        var until = h.Time.GetUtcNow().AddMinutes(minutes);
        await h.Connect().RunnerSessions.Where(s => s.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.AgentDownUntil, until)
            .SetProperty(r => r.AgentDownKind, kind)
            .SetProperty(r => r.AgentDownLine, "three in a row"));
    }

    /// <summary>
    /// The epic's first check: a session that never said it was down, three
    /// tickets that spent nothing, then no work until the pause has passed.
    /// </summary>
    [SkippableFact]
    public async Task ThreeSessionsThatSpentNothing_PauseTheSessionAndRefuseItsNextClaim()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        Assert.Equal(RunnerStates.Running, Told(h, await h.SessionAsync(id)).State);

        string issue = "";
        for (var round = 1; round <= 3; round++)
        {
            issue = await h.FileAsync();
            var token = await h.TakeAsync(issue, PauseWhere);

            var at = h.Time.GetUtcNow();
            var posted = await new IssueWorkLogController(h.Connect(), h.Time, h.Caller).PostEntry(
                issue,
                new WorkLogEntryRequest(
                    $"session-{round}", at, at.AddSeconds(2), 2000, null, null, IsError: true, Turns: 0, CostUsd: null, Models: []),
                default);
            Assert.IsNotType<ObjectResult>(posted.Result);
            Value(await h.Thread.AddComment(issue, new CommentCreateRequest($"round {round}: ended in error"), default));

            Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));
            h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Null((await h.RowAsync(issue)).StalledAt);

        var session = await h.SessionAsync(id);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Equal(RunnerStates.Running, session.State);

        var told = Told(h, session);
        Assert.Equal(RunnerStates.Paused, told.State);

        var next = await h.FileAsync();
        var events = (await h.EventsAllAsync(next)).Count;
        var refusal = Conflict(await h.Claims.TakeClaim(next, new ClaimRequest(PauseWhere), default));
        Assert.Contains("the board paused this runner", refusal);
        Assert.Contains("Runners page", refusal);
        Assert.Contains("3 sessions in a row", refusal);
        Assert.Equal(events, (await h.EventsAllAsync(next)).Count);
        Assert.Null((await h.RowAsync(next)).ClaimToken);

        h.Time.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(RunnerStates.Running, Told(h, await h.SessionAsync(id)).State);
        Assert.NotNull(Value(await h.Claims.TakeClaim(next, new ClaimRequest(PauseWhere), default)));
    }

    [SkippableFact]
    public async Task APausedSession_StillBeatsAndReleasesAClaimItAlreadyHolds()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, PauseWhere);

        await PauseSessionAsync(h, id);

        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still here"), default)).Result);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));
    }

    [SkippableFact]
    public async Task ASessionAtAnotherCheckoutUnderTheSameKey_ClaimsAsBefore()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await h.AddSessionAsync(h.Caller.Key!.Id, "host-two:/work/other", Now);
        await PauseSessionAsync(h, id);

        var issue = await h.FileAsync();
        Assert.NotNull(Value(await h.Claims.TakeClaim(issue, new ClaimRequest("host-two:/work/other"), default)));
    }

    [SkippableTheory]
    [InlineData(RunnerAgentDownKinds.NotStarting)]
    [InlineData(RunnerAgentDownKinds.SignedOut)]
    public async Task APauseTheRunnerSetItself_ChangesNothing(string kind)
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        await PauseSessionAsync(h, id, kind);

        Assert.Equal(RunnerStates.Running, Told(h, await h.SessionAsync(id)).State);

        var issue = await h.FileAsync();
        Assert.NotNull(Value(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default)));
    }

    [SkippableFact]
    public async Task ACallerWithNoKey_ClaimsAsBefore()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        Assert.NotNull(Value(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default)));
    }
}
