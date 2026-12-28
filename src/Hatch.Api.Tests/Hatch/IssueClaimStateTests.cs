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
/// The claim tests from one ticket claimed again and again to the record of a
/// runner's state changes: the repeat pause, the review column's declaration
/// and the sweep.
/// </summary>
public class IssueClaimStateTests : IssueClaimTestBase
{
    // ---- One ticket claimed again and again pauses the session (HA-3440) ----

    private const string SecondCheckout = "host-two:/work/other";

    /// <summary>A session whose only way to be paused is the repeated claim: the spent-nothing pause is off.</summary>
    private static async Task<(Harness H, int SessionId)> RepeatingAsync(int pauseClaims = 20)
    {
        var h = await NewAsync();
        h.Rule = TestClaims.With(runnerPauseAfter: 0, runnerPauseClaims: pauseClaims);
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("runner-one");
        return (h, await h.AddSessionAsync(h.Caller.Key.Id, PauseWhere, Now));
    }

    /// <summary>Claims and releases one ticket this many times, with no work-log row, a second apart.</summary>
    private static async Task ReclaimAsync(Harness h, string issue, int times, string where = PauseWhere)
    {
        for (var i = 0; i < times; i++) await DropAsync(h, issue, where, tokens: null);
    }

    private static async Task InsertEventAsync(Harness h, string issue, string kind, string? payload = null)
    {
        var row = await h.RowAsync(issue);
        var db = h.Connect();
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = row.Id, Actor = "ann", Kind = kind, Payload = payload, At = h.Time.GetUtcNow(),
        });
        await db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromSeconds(1));
    }

    [SkippableFact]
    public async Task TheTwentiethClaimOfOneTicketInAnHour_IsRefusedAndPausesTheSession()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 19);
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);

        var events = (await h.EventsAllAsync(issue)).Count;
        var at = h.Time.GetUtcNow();
        var refusal = Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default));

        var line = $"20 claims on {issue} in the last hour, and it has not moved";
        Assert.Contains("the board paused this runner", refusal);
        Assert.Contains(line, refusal);

        var session = await h.SessionAsync(id);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Equal(line, session.AgentDownLine);
        Assert.Equal(at.AddMinutes(60), session.AgentDownUntil);

        var failure = Assert.Single(await h.Connect().RunnerFailures.AsNoTracking().ToListAsync());
        Assert.Equal(RunnerFailureKinds.BoardPaused, failure.Kind);
        Assert.Equal(line, failure.Why);

        Assert.Null((await h.RowAsync(issue)).ClaimToken);
        Assert.Equal(events, (await h.EventsAllAsync(issue)).Count);
    }

    [SkippableTheory]
    [InlineData(EfHatchIssueEvent.StatusChanged, """{"from":"To Do","to":"In Progress"}""")]
    [InlineData(EfHatchIssueEvent.PullRequestStateChanged, """{"from":{"headSha":"a"},"to":{"headSha":"b"}}""")]
    [InlineData(EfHatchIssueEvent.BuildCheckChanged, """{"to":{"sha":"b"}}""")]
    public async Task MovementBetweenClaims_StartsTheCountAgain(string kind, string payload)
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 10);
        await InsertEventAsync(h, issue, kind, payload);
        await ReclaimAsync(h, issue, 19);
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);

        Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default));
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await h.SessionAsync(id)).AgentDownKind);
    }

    [SkippableFact]
    public async Task ClaimsMoreThanAnHourOld_DoNotCount()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 19);
        h.Time.Advance(TimeSpan.FromMinutes(61));
        await ReclaimAsync(h, issue, 1);
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task TheCount_SlidesWithTheHour()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        // 10, then 9 half an hour on, then the first 10 age out before 10 more.
        await ReclaimAsync(h, issue, 10);
        h.Time.Advance(TimeSpan.FromMinutes(31));
        await ReclaimAsync(h, issue, 9);
        h.Time.Advance(TimeSpan.FromMinutes(31));
        await ReclaimAsync(h, issue, 10);

        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task TwoCheckoutsTakingTurns_AreEachCountedOnTheirOwn()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var other = await h.AddSessionAsync(h.Caller.Key!.Id, SecondCheckout, Now);
        var issue = await h.FileAsync();

        for (var i = 0; i < 25; i++)
        {
            await ReclaimAsync(h, issue, 1, PauseWhere);
            await ReclaimAsync(h, issue, 1, SecondCheckout);
        }

        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
        Assert.Null((await h.SessionAsync(other)).AgentDownUntil);
        Assert.Empty(await h.Connect().RunnerFailures.AsNoTracking().ToListAsync());
    }

    [SkippableFact]
    public async Task ZeroRunnerPauseClaims_TurnsTheRuleOff()
    {
        var (h, id) = await RepeatingAsync(pauseClaims: 0);
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 25);
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task LiftingTheRepeatedClaimPause_TakesTheNextClaimAndRestartsTheCount()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 19);
        Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default));

        await h.Connect().RunnerSessions.Where(s => s.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.AgentDownUntil, (DateTimeOffset?)null)
            .SetProperty(r => r.AgentDownKind, (string?)null)
            .SetProperty(r => r.AgentDownLine, (string?)null));
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.NotNull(Value(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default)));
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [SkippableFact]
    public async Task AfterALift_ClaimsAreCountedFromTheNextOne()
    {
        var (h, id) = await RepeatingAsync();
        await using var _ = h;
        var issue = await h.FileAsync();

        await ReclaimAsync(h, issue, 19);
        Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest(PauseWhere), default));

        await h.Connect().RunnerSessions.Where(s => s.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.AgentDownUntil, (DateTimeOffset?)null)
            .SetProperty(r => r.AgentDownKind, (string?)null)
            .SetProperty(r => r.AgentDownLine, (string?)null));
        h.Time.Advance(TimeSpan.FromSeconds(1));

        await ReclaimAsync(h, issue, 19);
        Assert.Null((await h.SessionAsync(id)).AgentDownUntil);
    }

    [Theory]
    [InlineData(-1, 20)]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    public void TheRunnerPauseClaimsSetting_IsGuardedInOnePlace(int setting, int want) =>
        Assert.Equal(want, TestClaims.With(runnerPauseClaims: setting).RunnerPauseClaims);

    [Fact]
    public void TheRunnerPauseClaimsDefault_IsTwenty() =>
        Assert.Equal(20, new HatchOptions().RunnerPauseClaims);

    // ---- A no-code declaration is the review column's (HA-2198) ----
    //
    // The take and the release are conditional UPDATEs, so this lives here and
    // not beside ClearOnMove's tests. The harness has no review column, so each
    // test adds its own after "doing": review (40), done (50, terminal) and
    // shelved (60, deferred). "todo" and "doing" then stand left of review.

    private static async Task<IReadOnlyList<IssueEventDto>> NoCodeEventsAsync(Harness h, string key) =>
        (await h.EventsAllAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.NoCodeChanged).ToList();

    private static async Task AssertDeclaredAsync(Harness h, string key, int events = 0)
    {
        var row = await h.RowAsync(key);
        Assert.Equal(Declared, row.NoCode);
        Assert.NotNull(row.NoCodeAt);
        Assert.Equal(events, (await NoCodeEventsAsync(h, key)).Count);
    }

    private static async Task AssertWithdrawnAsync(Harness h, string key, string standing)
    {
        var row = await h.RowAsync(key);
        Assert.Null(row.NoCode);
        Assert.Null(row.NoCodeAt);

        var e = Assert.Single(await NoCodeEventsAsync(h, key));
        var payload = e.Payload!.Value;
        Assert.Equal(Declared, payload.GetProperty("from").GetString());
        Assert.Null(payload.GetProperty("to").GetString());
        Assert.Equal(standing, payload.GetProperty("standing").GetString());
    }

    [SkippableFact]
    public async Task ADeclarationInDoing_IsWithdrawnWhenTheClaimIsReleased()
    {
        await using var h = await NewAsync();
        await AddReviewColumnsAsync(h);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await StandAsync(h, issue, h.DoingStatusId, declared: true);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, null, null, default));

        await AssertWithdrawnAsync(h, issue, "doing");
    }

    [SkippableFact]
    public async Task ADeclarationInTodo_IsWithdrawnWhenTheClaimIsTaken()
    {
        await using var h = await NewAsync();
        await AddReviewColumnsAsync(h);
        var issue = await h.FileAsync();
        await StandAsync(h, issue, h.StatusId, declared: true);

        Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));

        await AssertWithdrawnAsync(h, issue, "todo");
    }

    [SkippableFact]
    public async Task ADeclarationMadeInReview_SurvivesTheClaimThatEnds_HoweverItGotThere()
    {
        // Claimed in doing, declared there, then moved into review.
        // Claimed, moved into review, then declared. Either way the state at
        // release is a declaration in review.
        foreach (var declaredBeforeTheMove in new[] { true, false })
        {
            await using var h = await NewAsync();
            var columns = await AddReviewColumnsAsync(h);
            var issue = await h.FileAsync();
            var token = await h.TakeAsync(issue);

            if (declaredBeforeTheMove) await StandAsync(h, issue, h.DoingStatusId, declared: true);
            await StandAsync(h, issue, columns.Review, declared: true);

            Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, null, null, default));

            await AssertDeclaredAsync(h, issue);
        }
    }

    [SkippableFact]
    public async Task ADeclarationInReviewDoneOrAShelf_SurvivesAClaimAndItsRelease()
    {
        foreach (var column in new Func<ReviewColumns, int>[] { c => c.Review, c => c.Done, c => c.Shelved })
        {
            await using var h = await NewAsync();
            var issue = await h.FileAsync();
            var columns = await AddReviewColumnsAsync(h);
            await StandAsync(h, issue, column(columns), declared: true);

            var token = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default)).Token;
            await AssertDeclaredAsync(h, issue);

            Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, null, null, default));
            await AssertDeclaredAsync(h, issue);
        }
    }

    [SkippableFact]
    public async Task AnOperatorsTokenlessClear_WithdrawsADeclarationInDoing()
    {
        await using var h = await NewAsync();
        await AddReviewColumnsAsync(h);
        var issue = await h.FileAsync();
        await h.TakeAsync(issue);
        await StandAsync(h, issue, h.DoingStatusId, declared: true);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, null, null, default));

        await AssertWithdrawnAsync(h, issue, "doing");
    }

    [SkippableFact]
    public async Task ARefusedTake_AndAReleaseWithAWrongToken_LeaveTheDeclaration()
    {
        await using var h = await NewAsync();
        await AddReviewColumnsAsync(h);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await StandAsync(h, issue, h.DoingStatusId, declared: true);

        Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));
        await AssertDeclaredAsync(h, issue);

        Conflict(await h.Claims.ReleaseClaim(issue, Guid.NewGuid(), null, null, default));
        await AssertDeclaredAsync(h, issue);

        // The claim that is still held is the one that ends it.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, null, null, default));
        await AssertWithdrawnAsync(h, issue, "doing");
    }

    // ---- A session the sweep ended, while its claim is still renewed ----

    /// <summary>A key that is on the runners list, with a live session at <see cref="SharedWhere"/>, holding a claim there.</summary>
    private static async Task<(int Session, string Issue, Guid Token)> WorkingAsync(Harness h, string name = "loop-key")
    {
        h.Caller.Person = null;
        h.Caller.Key = KeyOf(name);
        h.Keys.Keys.Add(h.Caller.Key);
        var session = await h.AddSessionAsync(h.Caller.Key.Id, SharedWhere, Now);
        var issue = await h.FileAsync();
        return (session, issue, await h.TakeAsync(issue, SharedWhere));
    }

    private static async Task SweepAsync(Harness h) =>
        Assert.IsNotType<ObjectResult>((await h.Runners.GetRunners(default)).Result);

    [SkippableFact]
    public async Task ASessionTheSweepEnded_ReadsLiveAgainOnTheNextClaimHeartbeat()
    {
        await using var h = await NewAsync();
        var (session, issue, token) = await WorkingAsync(h);

        // A beat missed past the limit, then somebody reads the runner list.
        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);
        Assert.NotNull((await h.SessionAsync(session)).EndedAt);

        var beatAt = h.Time.GetUtcNow();
        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, null, null)).Result);

        var revived = await h.SessionAsync(session);
        Assert.Null(revived.EndedAt);
        Assert.Equal(beatAt, revived.LastSeenAt);
        Assert.True(new RunnerSessions(h.RunnersRule).IsLive(revived, beatAt));

        // And the next read of the list leaves it live.
        await SweepAsync(h);
        Assert.Null((await h.SessionAsync(session)).EndedAt);
    }

    /// <summary>
    /// A runner that vanished leaves its session open until a read of the list sweeps it. The claim beat
    /// must still reach that row: it is bounded by nothing on <c>LastSeenAt</c>, so a stale-but-open session
    /// is set live again, and <c>ReviveAsync</c> (which only finds ended rows) is not needed.
    /// </summary>
    [SkippableFact]
    public async Task AStaleButOpenSession_IsSetLiveAgainByAClaimBeat()
    {
        await using var h = await NewAsync();
        var (session, issue, token) = await WorkingAsync(h);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds * 3));
        var before = await h.SessionAsync(session);
        Assert.Null(before.EndedAt);
        Assert.False(new RunnerSessions(h.RunnersRule).IsLive(before, h.Time.GetUtcNow()));

        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, null, null)).Result);

        var after = await h.SessionAsync(session);
        Assert.Null(after.EndedAt);
        Assert.Equal(h.Time.GetUtcNow(), after.LastSeenAt);
        Assert.True(new RunnerSessions(h.RunnersRule).IsLive(after, h.Time.GetUtcNow()));
    }

    [SkippableFact]
    public async Task ASessionTheRunnerEndedItself_IsNotRevivedByALaterHeartbeat()
    {
        await using var h = await NewAsync();
        var (session, issue, token) = await WorkingAsync(h);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsType<NoContentResult>(await h.Runners.EndSession(session, default));
        var endedAt = (await h.SessionAsync(session)).EndedAt;
        Assert.NotNull(endedAt);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds * 2));
        await BeatAsync(h, issue, token, null, null);

        var after = await h.SessionAsync(session);
        Assert.Equal(endedAt, after.EndedAt);
        Assert.Equal(Now, after.LastSeenAt);
    }

    [SkippableFact]
    public async Task ANewerLiveSessionAtTheSameWhere_BlocksRevival()
    {
        await using var h = await NewAsync();
        var (old, issue, token) = await WorkingAsync(h);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);
        var fresh = await h.AddSessionAsync(h.Caller.Key!.Id, SharedWhere, h.Time.GetUtcNow());

        h.Time.Advance(TimeSpan.FromSeconds(5));
        await BeatAsync(h, issue, token, null, null);

        Assert.NotNull((await h.SessionAsync(old)).EndedAt);
        Assert.Equal(h.Time.GetUtcNow(), (await h.SessionAsync(fresh)).LastSeenAt);
    }

    [SkippableFact]
    public async Task OnlyTheNewestEndedSession_IsRevived()
    {
        await using var h = await NewAsync();
        var (newest, issue, token) = await WorkingAsync(h);
        var earlier = await h.AddSessionAsync(
            h.Caller.Key!.Id, SharedWhere, Now.AddHours(-3), endedAt: Now.AddHours(-1));

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);
        await BeatAsync(h, issue, token, null, null);

        Assert.Null((await h.SessionAsync(newest)).EndedAt);
        Assert.NotNull((await h.SessionAsync(earlier)).EndedAt);
    }

    [SkippableFact]
    public async Task AnotherKeysSession_IsNeverTouched()
    {
        await using var h = await NewAsync();
        var (_, issue, token) = await WorkingAsync(h);
        var other = KeyOf("other-loop");
        h.Keys.Keys.Add(other);
        var theirs = await h.AddSessionAsync(other.Id, SharedWhere, Now);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);
        await BeatAsync(h, issue, token, null, null);

        var untouched = await h.SessionAsync(theirs);
        Assert.NotNull(untouched.EndedAt);
        Assert.Equal(Now, untouched.LastSeenAt);
    }

    [SkippableFact]
    public async Task AHeartbeatWithARefusedToken_RevivesNothing()
    {
        await using var h = await NewAsync();
        var (session, issue, _) = await WorkingAsync(h);

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);

        Conflict((await BeatAsync(h, issue, Guid.NewGuid(), null, null)).Result!);

        Assert.NotNull((await h.SessionAsync(session)).EndedAt);
    }

    // ---- The record of a runner's state changes (HA-2685) ----

    /// <summary>A first row for the runner, running from <see cref="Now"/> - what the loop's own beat wrote before the claim.</summary>
    private static async Task SeedStateAsync(Harness h, string runner)
    {
        var db = h.Connect();
        db.RunnerStates.Add(new EfHatchRunnerState { Runner = runner, At = Now, State = RunnerStateRule.Running });
        await db.SaveChangesAsync();
    }

    private static async Task<List<EfHatchRunnerState>> StatesAsync(Harness h, string runner) =>
        await h.Connect().RunnerStates.AsNoTracking().Where(s => s.Runner == runner).OrderBy(s => s.At).ThenBy(s => s.Id).ToListAsync();

    [SkippableFact]
    public async Task AClaimBeatAfterALongSilence_WritesGoneFromTheLimit_BeforeItBumpsTheBeat()
    {
        await using var h = await NewAsync();
        var (session, issue, token) = await WorkingAsync(h);
        await SeedStateAsync(h, "loop-key");

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, null, null)).Result);

        var rows = await StatesAsync(h, "loop-key");
        Assert.Equal(["running", "gone"], rows.Select(r => r.State));
        Assert.Equal(Now.AddSeconds(Harness.RunnerGoneAfterSeconds), rows[1].At);
        Assert.Equal(h.Time.GetUtcNow(), (await h.SessionAsync(session)).LastSeenAt);
    }

    [SkippableFact]
    public async Task ALongIncrement_WhoseClaimBeatsStayInsideTheLimit_LeavesNoGoneRow()
    {
        await using var h = await NewAsync();
        var (_, issue, token) = await WorkingAsync(h);
        await SeedStateAsync(h, "loop-key");

        // Five times the limit in all, a beat every half of it.
        for (var i = 0; i < 10; i++)
        {
            h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds / 2));
            Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, null, null)).Result);
        }

        Assert.Single(await StatesAsync(h, "loop-key"));
    }

    [SkippableFact]
    public async Task ASessionTheSweepEnded_RevivedByAClaimBeat_ReadsGoneFromTheLimit_AndNothingMore()
    {
        await using var h = await NewAsync();
        var (session, issue, token) = await WorkingAsync(h);
        await SeedStateAsync(h, "loop-key");

        h.Time.Advance(TimeSpan.FromSeconds(Harness.RunnerGoneAfterSeconds + 1));
        await SweepAsync(h);
        Assert.NotNull((await h.SessionAsync(session)).EndedAt);

        Assert.IsType<NoContentResult>((await BeatAsync(h, issue, token, null, null)).Result);

        Assert.Null((await h.SessionAsync(session)).EndedAt);
        var rows = await StatesAsync(h, "loop-key");
        Assert.Equal(["running", "gone"], rows.Select(r => r.State));
        Assert.Equal(Now.AddSeconds(Harness.RunnerGoneAfterSeconds), rows[1].At);
    }

    [SkippableFact]
    public async Task TheBoardPausingASession_WritesOneAgentDownRow_AfterTheSaveThatCarriesIt()
    {
        var (h, id) = await PausableAsync();
        await using var _ = h;
        h.Keys.Keys.Add(h.Caller.Key!);
        await SeedStateAsync(h, "runner-one");

        DateTimeOffset at = default;
        for (var i = 0; i < 3; i++)
        {
            at = h.Time.GetUtcNow();
            await DropAsync(h, await h.FileAsync());
        }

        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await h.SessionAsync(id)).AgentDownKind);
        var rows = await StatesAsync(h, "runner-one");
        Assert.Equal(["running", "agent-down"], rows.Select(r => r.State));
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, rows[1].Kind);
        Assert.Equal(at, rows[1].At);
    }
}
