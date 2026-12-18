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
/// The claim tests from a runner's failure on a release to the cheap question
/// ahead of the scan: failures, quiet windows, run caps and preemption.
/// </summary>
public class IssueClaimRunnerFailureTests : IssueClaimTestBase
{
    // ---- The runner failure on a release ----

    private const string FailureRunner = "host-one:/work/tree";

    private static async Task<EfHatchRunnerFailure> OpenFailureAsync(Harness h, string kind, string where = FailureRunner)
    {
        var db = h.Connect();
        var row = new EfHatchRunnerFailure
        {
            ApiKeyId = h.Caller.Key!.Id, Where = where, Kind = kind, Why = "earlier", BeganAt = Now, LastReportedAt = Now,
        };
        db.RunnerFailures.Add(row);
        await db.SaveChangesAsync();
        return row;
    }

    private static Harness AsRunnerKey(Harness h)
    {
        h.Caller.Key = new EfApiKey { Id = Guid.NewGuid(), Name = "runner-one", Prefix = "hatch_ak_x", Hash = [1], CreatedAt = Now };
        return h;
    }

    private static Task<List<EfHatchRunnerFailureIssue>> LinksAsync(Harness h) =>
        h.Connect().RunnerFailureIssues.AsNoTracking().ToListAsync();

    [SkippableFact]
    public async Task AReleaseNamingAFailure_RecordsItOnTheEvent_AndLinksTheOpenRowOnce()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        var row = await OpenFailureAsync(h, RunnerFailureKinds.Signing);

        for (var round = 0; round < 2; round++)
        {
            var token = await h.TakeAsync(issue, FailureRunner);
            Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(
                issue, token, ClaimOutcomes.Dropped, null, null, RunnerFailureKinds.Signing, "git is not set to sign commits here", default));
        }

        var released = (await h.EventsAsync(issue)).Where(e => e.Kind == EfHatchIssueEvent.ClaimReleased).ToList();
        Assert.Equal(2, released.Count);
        foreach (var e in released)
        {
            Assert.Equal(ClaimOutcomes.Dropped, e.Payload!.Value.GetProperty("outcome").GetString());
            Assert.Equal(RunnerFailureKinds.Signing, e.Payload!.Value.GetProperty("failure").GetString());
            Assert.Equal("git is not set to sign commits here", e.Payload!.Value.GetProperty("failureWhy").GetString());
        }

        var link = Assert.Single(await LinksAsync(h));
        Assert.Equal((row.Id, (await h.RowAsync(issue)).Id), (link.FailureId, link.IssueId));
    }

    [SkippableFact]
    public async Task AFailureWhy_IsCutToTheRowsLength()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        var token = await h.TakeAsync(issue, FailureRunner);

        await h.Claims.ReleaseClaim(
            issue, token, ClaimOutcomes.Dropped, null, null, RunnerFailureKinds.Forge, "  " + new string('x', 500), default);

        var why = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased)
            .Payload!.Value.GetProperty("failureWhy").GetString();
        Assert.Equal(EfHatchRunnerFailure.MaxWhyLength, why!.Length);
    }

    [SkippableFact]
    public async Task AReleaseNamingNoFailure_WritesTheSamePayloadAsBefore_AndLinksNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        await OpenFailureAsync(h, RunnerFailureKinds.Signing);
        var token = await h.TakeAsync(issue, FailureRunner);

        await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default);

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("failure", out _));
        Assert.False(payload.TryGetProperty("failureWhy", out _));
        Assert.Empty(await LinksAsync(h));
    }

    [SkippableFact]
    public async Task AFailureTheBoardDoesNotKnow_IsDropped_AndTheReleaseGoesThrough()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        await OpenFailureAsync(h, RunnerFailureKinds.Signing);
        var token = await h.TakeAsync(issue, FailureRunner);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(
            issue, token, ClaimOutcomes.Dropped, null, null, "nonsense", "said so", default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal(ClaimOutcomes.Dropped, payload.GetProperty("outcome").GetString());
        Assert.False(payload.TryGetProperty("failure", out _));
        Assert.False(payload.TryGetProperty("failureWhy", out _));
        Assert.Empty(await LinksAsync(h));
    }

    [SkippableFact]
    public async Task AFailureWithNoOpenRow_WritesTheEventAlone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        // A row of another kind, and one at another checkout, are not the one.
        await OpenFailureAsync(h, RunnerFailureKinds.Forge);
        await OpenFailureAsync(h, RunnerFailureKinds.Signing, "host-two:/work/tree");
        var token = await h.TakeAsync(issue, FailureRunner);

        await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, null, null, RunnerFailureKinds.Signing, "no key", default);

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal(RunnerFailureKinds.Signing, payload.GetProperty("failure").GetString());
        Assert.Empty(await LinksAsync(h));
    }

    [SkippableFact]
    public async Task AFailureWithNoOutcome_IsNotRead()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        AsRunnerKey(h);
        await OpenFailureAsync(h, RunnerFailureKinds.Signing);
        var token = await h.TakeAsync(issue, FailureRunner);

        await h.Claims.ReleaseClaim(issue, token, null, null, null, RunnerFailureKinds.Signing, "no key", default);

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("failure", out _));
        Assert.Empty(await LinksAsync(h));
    }

    [SkippableFact]
    public async Task AReleaseNamingNoSession_StampsNothingAndWritesTheSamePayloadAsBefore()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        // Already stamped, so inference has nothing to pick up: this test
        // keeps asserting the pre-inference behaviour, not the new one.
        await SeedRowAsync(h, issue, "s-1", outcome: ClaimOutcomes.Worked);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));

        Assert.Equal(ClaimOutcomes.Worked, (await h.Connect().WorkLog.AsNoTracking().SingleAsync()).Outcome);
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("sessionId", out _));
    }

    [SkippableFact]
    public async Task AReleaseNamingNoSession_StampsTheOneUnstampedRowSinceTheClaim()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));

        var row = await h.Connect().WorkLog.AsNoTracking().SingleAsync();
        Assert.Equal(ClaimOutcomes.Worked, row.Outcome);
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal("s-1", payload.GetProperty("sessionId").GetString());
    }

    [SkippableFact]
    public async Task AReleaseNamingNoSessionWithTwoUnstampedRows_StampsNeither()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");
        await SeedRowAsync(h, issue, "s-2");

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));

        Assert.All(await h.Connect().WorkLog.AsNoTracking().ToListAsync(), row => Assert.Null(row.Outcome));
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("sessionId", out _));
    }

    [SkippableFact]
    public async Task AReleaseNamingNoSessionWithARowFromBeforeTheClaim_StampsNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await SeedRowAsync(h, issue, "s-1");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));

        Assert.Null((await h.Connect().WorkLog.AsNoTracking().SingleAsync()).Outcome);
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("sessionId", out _));
    }

    [SkippableFact]
    public async Task AReleaseNamingNoSessionWithAnAlreadyStampedRow_StampsNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1", outcome: ClaimOutcomes.Dropped);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, default));

        Assert.Equal(ClaimOutcomes.Dropped, (await h.Connect().WorkLog.AsNoTracking().SingleAsync()).Outcome);
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("sessionId", out _));
    }

    [SkippableFact]
    public async Task AReleaseNamingASessionButNoOutcome_StampsNothingAndCarriesNoSession()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, null, ClaimLostReasons.Quiet, "s-1", default));

        Assert.Null((await h.Connect().WorkLog.AsNoTracking().SingleAsync()).Outcome);
        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("sessionId", out _));
    }

    [SkippableFact]
    public async Task ATokenlessClearNamingASession_StampsNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, null, ClaimOutcomes.Dropped, null, "s-1", default));

        Assert.Null((await h.Connect().WorkLog.AsNoTracking().SingleAsync()).Outcome);
    }

    [SkippableFact]
    public async Task AReleaseWithAReason_RecordsItBesideTheOutcome()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.Quiet, default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal(ClaimOutcomes.Dropped, payload.GetProperty("outcome").GetString());
        Assert.Equal(ClaimLostReasons.Quiet, payload.GetProperty("reason").GetString());
        Assert.True(payload.TryGetProperty("runner", out _));
    }

    [SkippableFact]
    public async Task AReleaseWithNoReason_WritesTheSamePayloadAsBefore()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("reason", out _));
    }

    [SkippableFact]
    public async Task AReleaseWithABogusReason_IsRefusedAndClearsNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.Equal(
            "\"bogus\" is not a reason - it is \"quiet\", \"run-time\", \"error\", or nothing at all",
            BadRequest(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, "bogus", default)));

        Assert.Equal(
            "\"expired\" is not a reason - it is \"quiet\", \"run-time\", \"error\", or nothing at all",
            BadRequest(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.Expired, default)));

        Assert.Equal(token, (await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AReleaseWithAReasonAndNoOutcome_IsAcceptedAndWritesNoReason()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, null, ClaimLostReasons.Quiet, default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.False(payload.TryGetProperty("reason", out _));
    }

    [SkippableFact]
    public async Task AnOperatorsTokenlessClear_TakesNoReason()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue);

        // Named on a tokenless clear, and not refused for it - the same as
        // an outcome, which it is not read beside.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, "dropped", "quiet", default));

        var cleared = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimCleared);
        Assert.False(cleared.Payload!.Value.TryGetProperty("reason", out _));
    }

    [SkippableFact]
    public async Task AReleaseWithPreemptedOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The board's own decision, not a choice the increment made - see
        // WorkController.LetGoAsync, which skips over this outcome rather
        // than counting or resetting on it.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Preempted, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Preempted, released.Payload!.Value.GetProperty("outcome").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithRecusedOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The session's own hatch recuse, not a drop - LetGo.Count stops at
        // this outcome exactly as it stops at worked.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Recused, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Recused, released.Payload!.Value.GetProperty("outcome").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithAnOutcome_NamesTheRunnerThatHeldTheClaim()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var runner = $"runner-{Guid.NewGuid():N}";
        var token = await h.TakeAsync(issue, runner);

        await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default);

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(runner, released.Payload!.Value.GetProperty("runner").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithNoOutcome_NamesNoRunner()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.Claims.ReleaseClaim(issue, token, null, default);

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.False(released.Payload!.Value.TryGetProperty("runner", out _));
    }

    [SkippableFact]
    public async Task AReleaseWithNoOutcome_WritesThePayloadItAlwaysHas()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.Claims.ReleaseClaim(issue, token, null, default);

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.False(released.Payload!.Value.TryGetProperty("outcome", out _));
    }

    [SkippableFact]
    public async Task AReleaseWithUnservableOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The runner's model was refused, so the increment neither stalled nor
        // did work - LetGo steps over it, as over preempted.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Unservable, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Unservable, released.Payload!.Value.GetProperty("outcome").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithAbandonedOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The loop that ran the increment died and the next one in its checkout
        // let go of the claim for it - neither a drop nor work.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Abandoned, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Abandoned, released.Payload!.Value.GetProperty("outcome").GetString());
        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AReleaseWithUnstartedOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The agent never started on the runner - neither a drop nor work.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Unstarted, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Unstarted, released.Payload!.Value.GetProperty("outcome").GetString());
        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AReleaseWithUsageLimitedOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The runner's account ran out of usage - neither a drop nor work.
        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.UsageLimited, ClaimLostReasons.Error, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.UsageLimited, released.Payload!.Value.GetProperty("outcome").GetString());
        Assert.Equal(ClaimLostReasons.Error, released.Payload!.Value.GetProperty("reason").GetString());
        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AnOutcomeThatIsNeitherValue_Is400()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.Equal(
            "\"quit\" is not an outcome - it is \"dropped\", \"worked\", \"preempted\", \"recused\", \"unservable\", \"abandoned\", \"unstarted\", \"usage-limited\", or nothing at all",
            BadRequest(await h.Claims.ReleaseClaim(issue, token, "quit", default)));

        // Refused before anything was touched.
        Assert.NotNull((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AnOperatorsTokenlessClear_TakesNoOutcome()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue);

        // Named on a tokenless clear, and not refused for it - it is simply
        // not read, the way an operator's clobber names no increment at all.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, "dropped", default));

        var cleared = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimCleared);
        Assert.False(cleared.Payload!.Value.TryGetProperty("outcome", out _));
    }

    // ---- A silent claim ----

    [SkippableFact]
    public async Task AQuietClaim_IsRefusedOnHeartbeatWithTheQuietReason()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // Never a word - a --quiet session - so the clock runs from the take.
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("this claim has gone quiet for 5 minutes", Conflict(refused));
        Assert.Equal(ClaimLostReasons.Quiet, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AQuietClaim_IsTakeableByAnotherRunner()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        var second = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));
        Assert.Equal("elsewhere:/checkouts/two", (await h.RowAsync(issue)).ClaimRunner);
        Assert.NotEqual(Guid.Empty, second.Token);
    }

    [SkippableFact]
    public async Task AWordSaidJustBeforeTheWindow_KeepsTheClaimAlive()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still going"), default)).Result);

        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    // ---- A claim's own quiet window ----

    /// <summary>HA-1630: a column of 1500 seconds outlives the shipped five-minute global.</summary>
    [SkippableFact]
    public async Task AClaimsOwnQuietWindow_IsRefusedOnHeartbeatAt26MinutesButNotAt20()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SetQuietLimitAsync(h, issue, 1500);

        // TestClaims.Ttl is 300 seconds and a bare heartbeat carries no
        // chatter, so the clock steps in four-minute hops, each followed by a
        // chatter-less heartbeat, to keep the TTL - rather than the quiet
        // window this test is about - from deciding the outcome.
        for (var minutes = 4; minutes <= 24; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
        }

        h.Time.Advance(TimeSpan.FromMinutes(2));
        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal(ClaimLostReasons.Quiet, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AClaimsOwnQuietWindow_IsTakeableByAnotherRunnerAt26MinutesButNotAt20()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SetQuietLimitAsync(h, issue, 1500);

        for (var minutes = 4; minutes <= 20; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
        }

        // Still live at 20 minutes: a second runner is refused.
        Assert.NotNull(Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default)));

        h.Time.Advance(TimeSpan.FromMinutes(4));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);

        // Quiet at 26 minutes: the second runner's take succeeds.
        h.Time.Advance(TimeSpan.FromMinutes(2));
        var second = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));
        Assert.Equal("elsewhere:/checkouts/two", (await h.RowAsync(issue)).ClaimRunner);
        Assert.NotEqual(Guid.Empty, second.Token);
    }

    /// <summary>A null column, against the shipped five-minute global - the dispatcher's own fold.</summary>
    [SkippableFact]
    public async Task TheLineageFold_IsNotLiveAtSixMinutesWithNoColumnOfItsOwn()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var child = await h.FileAsync(parent: issue);
        var token = await h.TakeAsync(issue);

        h.Time.Advance(TimeSpan.FromMinutes(4));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);

        h.Time.Advance(TimeSpan.FromMinutes(2));
        var lineage = await h.Rule.LineageAsync(h.Connect(), new StubActorDirectory(), h.Time.GetUtcNow(), default);
        Assert.Null(lineage.Holder((await h.RowAsync(child)).Id, null));
    }

    /// <summary>A column of 1500 seconds, against a global switched off entirely - the column still applies.</summary>
    [SkippableFact]
    public async Task TheBoardsRead_IsNotLiveAt26MinutesWithAColumnEvenThoughTheGlobalIsOff()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SetQuietLimitAsync(h, issue, 1500);
        h.Rule = TestClaims.With(stallLapseMinutes: 0);

        for (var minutes = 4; minutes <= 24; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
        }

        h.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(h.Rule.Project(ClaimSnapshot.Of(await h.RowAsync(issue)), h.Time.GetUtcNow()));
    }

    /// <summary>No column at all, against a global switched off entirely - a global of zero still means never quiet.</summary>
    [SkippableFact]
    public async Task TheBoardsRead_IsStillLiveAt26MinutesWithNoColumnAndTheGlobalOff()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        h.Rule = TestClaims.With(stallLapseMinutes: 0);

        for (var minutes = 4; minutes <= 24; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
        }

        h.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.NotNull(h.Rule.Project(ClaimSnapshot.Of(await h.RowAsync(issue)), h.Time.GetUtcNow()));
    }

    /// <summary>A take over a lapsed claim does not inherit the old holder's window - HA-1631 is what writes a real value back.</summary>
    [SkippableFact]
    public async Task ATakeOverAQuietClaim_LeavesTheColumnBlank()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");
        await SetQuietLimitAsync(h, issue, 1500);

        h.Time.Advance(TimeSpan.FromMinutes(26));
        Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Null((await h.RowAsync(issue)).ClaimQuietLimitSeconds);
    }

    private static async Task SetQuietLimitAsync(Harness h, string key, int quietLimitSeconds)
    {
        var id = (await h.RowAsync(key)).Id;
        await h.Connect().Issues.Where(i => i.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ClaimQuietLimitSeconds, quietLimitSeconds));
    }

    // ---- A claim's own run cap ----

    /// <summary>
    /// A cap of 20 minutes, kept alive by a heartbeat and a line of chatter every
    /// four: exactly at the cap a second runner is refused, one microsecond past it
    /// the take succeeds - the SQL <c>Takeable</c> predicate, not the in-memory one.
    /// </summary>
    [SkippableFact]
    public async Task ACappedClaim_IsTakeableByAnotherRunnerOneMicrosecondPastTheCapHoweverFreshItsHeartbeat()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SetMaxRunAsync(h, issue, 1200);

        for (var minutes = 4; minutes <= 20; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still going"), default)).Result);
        }

        // Exactly at ClaimedAt + 1200 seconds the claim is still live.
        Assert.Equal(h.Time.GetUtcNow(), (await h.RowAsync(issue)).ClaimedAt!.Value.AddSeconds(1200));
        Assert.NotNull(Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default)));

        // Postgres keeps microseconds: a tick (100ns) would round away in the SQL.
        h.Time.Advance(TimeSpan.FromTicks(10));
        var second = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));
        Assert.Equal("elsewhere:/checkouts/two", (await h.RowAsync(issue)).ClaimRunner);
        Assert.NotEqual(Guid.Empty, second.Token);
    }

    /// <summary>The snapshot path every reader builds, and the scan's own SQL <c>Live</c> predicate, agree with it.</summary>
    [SkippableFact]
    public async Task ACappedClaim_IsDrawnAtTheCapAndNotOneMicrosecondPast_InTheProjectionAndTheLineage()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var child = await h.FileAsync(parent: issue);
        var token = await h.TakeAsync(issue);
        await SetMaxRunAsync(h, issue, 1200);

        for (var minutes = 4; minutes <= 20; minutes += 4)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still going"), default)).Result);
        }

        var childId = (await h.RowAsync(child)).Id;
        Assert.NotNull(h.Rule.Project(ClaimSnapshot.Of(await h.RowAsync(issue)), h.Time.GetUtcNow()));
        Assert.NotNull((await h.Rule.LineageAsync(h.Connect(), new StubActorDirectory(), h.Time.GetUtcNow(), default)).Holder(childId, null));

        // Postgres keeps microseconds: a tick (100ns) would round away in the SQL.
        h.Time.Advance(TimeSpan.FromTicks(10));
        Assert.Null(h.Rule.Project(ClaimSnapshot.Of(await h.RowAsync(issue)), h.Time.GetUtcNow()));
        Assert.Null((await h.Rule.LineageAsync(h.Connect(), new StubActorDirectory(), h.Time.GetUtcNow(), default)).Holder(childId, null));
    }

    [SkippableFact]
    public async Task AReleaseOfACappedClaim_ClearsTheCap()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SetMaxRunAsync(h, issue, 1200);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));

        Assert.Null((await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    private static async Task SetMaxRunAsync(Harness h, string key, int maxRunSeconds)
    {
        var id = (await h.RowAsync(key)).Id;
        await h.Connect().Issues.Where(i => i.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ClaimMaxRunSeconds, maxRunSeconds));
    }

    // ---- Taking a claim answers no question ----

    [SkippableFact]
    public async Task ATake_AnswersNoQuestionAtAll_HoweverOldOrShapedLikeTheFormerStallPair()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        // Written by hand, carrying exactly the labels the old stall question used to -
        // the type that named them is gone, so this proves the controller never
        // special-cased them, not merely that it stopped calling the thing that used
        // to write them.
        var db = h.Connect();
        var formerStallShape = new EfHatchComment
        {
            IssueId = (await h.RowAsync(issue)).Id,
            Author = "hatch-agent",
            Body = "an increment did nothing - what next?",
            Kind = EfHatchComment.Question,
            Options = Questions.WriteOptions([new QuestionOptionDto("leave it", ""), new QuestionOptionDto("try again", "")]),
            CreatedAt = Now,
        };
        db.Comments.Add(formerStallShape);
        await db.SaveChangesAsync();

        var prose = await h.AskProseAsync(issue, Now, "what should this be called?");

        h.Time.Advance(TimeSpan.FromDays(1));

        Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));

        Assert.DoesNotContain(await h.CommentsAsync(issue), c => c.Kind == EfHatchComment.Answer);
    }

    [SkippableFact]
    public async Task StallLapseMinutesOfZero_NeverRefusesAHeartbeatAsQuiet()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 0);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // Heartbeat well past what the default five-minute window would be,
        // each beat inside the TTL and none of them carrying a word - only the
        // TTL bounds how long between beats once lapsing is off.
        for (var i = 0; i < 5; i++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(4));
            Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);
        }
    }

    // ---- The window on the take ----

    [SkippableFact]
    public async Task TheTakesResponse_CarriesStallLapseSecondsAsMinutesTimesSixty()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 10);
        var issue = await h.FileAsync();

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));
        Assert.Equal(600, taken.StallLapseSeconds);
        Assert.Equal(Harness.RunnerGoneAfterSeconds, taken.RunnerGoneAfterSeconds);
    }

    [SkippableFact]
    public async Task TheTakesResponse_CarriesZeroWhenLapsingIsOff()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 0);
        var issue = await h.FileAsync();

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));
        Assert.Equal(0, taken.StallLapseSeconds);
    }

    /// <summary>HA-1632: the take says the claim's own window, not the board's.</summary>
    [SkippableFact]
    public async Task TheTakesResponse_CarriesThePlaybooksOwnWindow()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 10);
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", playbook), default));
        Assert.Equal(1500, taken.StallLapseSeconds);
    }

    [SkippableFact]
    public async Task TheTakesResponse_CarriesTheGlobalWhereThePlaybookHasNoWindowOrThereIsNoPlaybook()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 10);
        var plain = await h.FileAsync();
        var other = await h.FileAsync();

        Assert.Equal(600, Value(await h.Claims.TakeClaim(plain, new ClaimRequest("somewhere:/checkouts/one", h.PlaybookId), default)).StallLapseSeconds);
        Assert.Equal(600, Value(await h.Claims.TakeClaim(other, new ClaimRequest("somewhere:/checkouts/two"), default)).StallLapseSeconds);
    }

    [SkippableFact]
    public async Task TheTakesResponse_CarriesZeroWhereTheGlobalIsOffAndTheClaimHasNoWindow()
    {
        await using var h = await NewAsync();
        h.Rule = TestClaims.With(stallLapseMinutes: 0);
        var issue = await h.FileAsync();
        var plain = await h.FileAsync();

        Assert.Equal(0, Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", h.PlaybookId), default)).StallLapseSeconds);
        Assert.Equal(0, Value(await h.Claims.TakeClaim(plain, new ClaimRequest("somewhere:/checkouts/two"), default)).StallLapseSeconds);
    }

    [SkippableTheory]
    [InlineData(1500, "25 minutes")]
    [InlineData(60, "1 minute")]
    [InlineData(90, "90 seconds")]
    public async Task AQuietClaim_IsRefusedWithItsOwnWindowInWords(int window, string said)
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: window);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        h.Time.Advance(TimeSpan.FromSeconds(window + 1));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal($"this claim has gone quiet for {said}", Conflict(refused));
        Assert.Equal(ClaimLostReasons.Quiet, ConflictReason(refused));
    }

    // ---- Preemption ----
    //
    // The five rules a claim heartbeat decides against, lazily and from the
    // board as it stands - see Preemption.cs and docs/hatch.md, "The
    // dispatcher", "Preemption".

    [SkippableFact]
    public async Task AnActionableEmergencyIssue_TellsTheSoleHeldRunnerItIsPreempted()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency, title: "put out this fire");
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));

        Assert.Equal(emergency, told.Key);
        Assert.Equal("put out this fire", told.Title);
    }

    [SkippableFact]
    public async Task EmergencyWorkItself_IsNeverPreempted()
    {
        await using var h = await NewAsync();
        await h.FileAsync(priority: PriorityLevels.Emergency); // actionable and unclaimed - rule 1 holds
        var heartbeating = await h.FileAsync(priority: PriorityLevels.Emergency);
        var token = await h.TakeAsync(heartbeating);

        // Rule 2: emergency work is never preempted, however the rest of the
        // board looks.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(heartbeating, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    [SkippableFact]
    public async Task AnActionableIssueInheritingEmergency_IsNeverPreempted()
    {
        await using var h = await NewAsync();
        await h.FileAsync(priority: PriorityLevels.Emergency); // actionable and unclaimed - rule 1 holds
        var epic = await h.FileAsync(priority: PriorityLevels.Emergency, title: "the emergency epic");
        var heartbeating = await h.FileAsync(parent: epic); // own row normal, inherits from the epic
        var token = await h.TakeAsync(heartbeating);

        // Rule 2 reads the effective level: a task under an emergency epic is
        // never told, exactly as one that is emergency on its own row.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(heartbeating, new ClaimHeartbeatRequest(token, null), default)).Result);
    }

    // ---- The cheap question ahead of the scan ----
    //
    // A heartbeat scans the board only when an open issue stands at emergency
    // level, on its own row or an ancestor's - see Preemption.AnyOpenEmergencyAsync.

    private static async Task<IActionResult?> BeatAsync(Harness h, string key, Guid token) =>
        (await h.Claims.Heartbeat(key, new ClaimHeartbeatRequest(token, null), default)).Result;

    [SkippableFact]
    public async Task AnEmergencyOnAnOpenGrandparent_StillTellsTheRunner()
    {
        await using var h = await NewAsync();
        var grand = await h.FileAsync(priority: PriorityLevels.Emergency);
        var parent = await h.FileAsync(parent: grand);
        var child = await h.FileAsync(parent: parent);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));

        Assert.Contains(told.Key, new[] { grand, parent, child });
    }

    [SkippableFact]
    public async Task AnEmergencyOnAnOpenParent_StillTellsTheRunner()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync(priority: PriorityLevels.Emergency);
        var child = await h.FileAsync(parent: parent);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));

        Assert.Contains(told.Key, new[] { parent, child });
    }

    [SkippableFact]
    public async Task AnEmergencyOnATerminalParent_WithAnOpenChild_StillTellsTheRunner()
    {
        await using var h = await NewAsync();
        var columns = await AddReviewColumnsAsync(h);
        var parent = await h.FileAsync(priority: PriorityLevels.Emergency);
        var child = await h.FileAsync(parent: parent);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);
        await StandAsync(h, parent, columns.Done, declared: false);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));

        Assert.Equal(child, told.Key);
    }

    [SkippableFact]
    public async Task AnEmergencyOnATerminalGrandparent_WithAnOpenGrandchild_StillTellsTheRunner()
    {
        await using var h = await NewAsync();
        var columns = await AddReviewColumnsAsync(h);
        var grand = await h.FileAsync(priority: PriorityLevels.Emergency);
        var parent = await h.FileAsync(parent: grand);
        var child = await h.FileAsync(parent: parent);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);
        await StandAsync(h, grand, columns.Done, declared: false);
        await StandAsync(h, parent, columns.Done, declared: false);

        var told = Value(await h.Claims.Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default));

        Assert.Equal(child, told.Key);
    }

    [SkippableFact]
    public async Task AHeartbeatFromAnEmergencyIssue_IsJudgedAndToldNothing()
    {
        await using var h = await NewAsync();
        await h.FileAsync(priority: PriorityLevels.Emergency);
        var heartbeating = await h.FileAsync(priority: PriorityLevels.Emergency);
        var token = await h.TakeAsync(heartbeating);

        using var probe = new ScanMeterProbe();
        Assert.IsType<NoContentResult>(await BeatAsync(h, heartbeating, token));

        // Rule 2 is judged on a scan: the question said yes, then the rule said nothing.
        Assert.Equal(1, probe.Scans["claim-heartbeat"]);
    }

    [SkippableFact]
    public async Task WithNoEmergencyIssue_AHeartbeatStartsNoScan()
    {
        await using var h = await NewAsync();
        await h.FileAsync();
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        using var probe = new ScanMeterProbe();
        Assert.IsType<NoContentResult>(await BeatAsync(h, victim, token));

        Assert.DoesNotContain("claim-heartbeat", probe.Scans.Keys);
    }

    [SkippableTheory]
    [InlineData("done")]
    [InlineData("shelved")]
    [InlineData("done, with every child done")]
    public async Task AClosedOrShelvedEmergencyIssue_WithNothingOpenUnderIt_StartsNoScan(string where)
    {
        await using var h = await NewAsync();
        var columns = await AddReviewColumnsAsync(h);
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var victim = await h.FileAsync();
        var token = await h.TakeAsync(victim);

        await StandAsync(h, emergency, where == "shelved" ? columns.Shelved : columns.Done, declared: false);
        if (where.Contains("child"))
        {
            var child = await h.FileAsync(parent: emergency);
            var grandchild = await h.FileAsync(parent: child);
            await StandAsync(h, child, columns.Done, declared: false);
            await StandAsync(h, grandchild, columns.Done, declared: false);
        }

        using var probe = new ScanMeterProbe();
        Assert.IsType<NoContentResult>(await BeatAsync(h, victim, token));

        Assert.DoesNotContain("claim-heartbeat", probe.Scans.Keys);
    }

    /// <summary>
    /// The same heartbeat on a board of 50 issues and on one of 2,000, with no
    /// emergency issue on either: the same statements, and the same few
    /// <c>Issues</c> rows read by Postgres. The two boards are made one after
    /// the other because the test database is shared and emptied by each.
    /// </summary>
    [SkippableFact]
    public async Task WithNoEmergencyIssue_AHeartbeatCostsTheSameOnABoardOf50AndOf2000()
    {
        async Task<ReadCounter.Cost> CostAsync(int issues)
        {
            await using var h = await NewAsync();
            var victim = await h.FileAsync();
            var token = await h.TakeAsync(victim);
            await h.FillAsync(issues - 1);

            // A one-page table of 50 rows is rightly read end to end by the
            // planner, whatever indexes it has, so the measured connection
            // is told not to: what is pinned is that every statement has an
            // index to answer from, which is what a board of thousands uses.
            var measured = await ReadCounter.MeasureAsync(h.ConnectionString + ";Options=-c enable_seqscan=off", async db =>
                Assert.IsType<NoContentResult>(
                    (await h.ClaimsOn(db).Heartbeat(victim, new ClaimHeartbeatRequest(token, null), default)).Result));
            return measured.Cost;
        }

        var small = await CostAsync(50);
        var large = await CostAsync(2000);

        Assert.Equal(small.Statements, large.Statements);
        Assert.Equal(small.Read, large.Read);
        Assert.Equal(6, small.Statements);
        Assert.Equal("Issues=2;Projects=2;Statuses=1", small.Read);
    }

    [SkippableFact]
    public async Task OnlyTheLastHeldIssueInBoardOrder_IsTold()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var earlier = await h.FileAsync();
        var later = await h.FileAsync();
        var earlierToken = await h.TakeAsync(earlier, "somewhere:/checkouts/one");
        var laterToken = await h.TakeAsync(later, "elsewhere:/checkouts/two");

        // The one holding the board's later card is last in the dispatcher's
        // own order, and is the one told.
        var told = Value(await h.Claims.Heartbeat(later, new ClaimHeartbeatRequest(laterToken, null), default));
        Assert.Equal(emergency, told.Key);

        // The other hears nothing - not because it asked second, but because
        // it is not last.
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(earlier, new ClaimHeartbeatRequest(earlierToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task SwappingRank_SwapsWhichHeldIssueIsLast()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var one = await h.FileAsync();
        var two = await h.FileAsync();
        var oneToken = await h.TakeAsync(one, "somewhere:/checkouts/one");
        var twoToken = await h.TakeAsync(two, "elsewhere:/checkouts/two");

        // Same board, told the other way round: swap where the two cards sit
        // rather than who claimed which, so it is the order and not the
        // claim that decides.
        var oneRank = (await h.RowAsync(one)).Rank;
        var twoRank = (await h.RowAsync(two)).Rank;
        await h.RerankAsync(one, twoRank);
        await h.RerankAsync(two, oneRank);

        var told = Value(await h.Claims.Heartbeat(one, new ClaimHeartbeatRequest(oneToken, null), default));
        Assert.Equal(emergency, told.Key);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(two, new ClaimHeartbeatRequest(twoToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task AnEconomyClaim_IsPreemptedBeforeANormalOne()
    {
        await using var h = await NewAsync();
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);
        var normal = await h.FileAsync();
        var economy = await h.FileAsync(priority: PriorityLevels.Economy);
        var normalToken = await h.TakeAsync(normal, "somewhere:/checkouts/one");
        var economyToken = await h.TakeAsync(economy, "elsewhere:/checkouts/two");

        // Economy sits last in the dispatcher's own walk - after normal, not
        // merely below emergency - so it is the one told, with zero lines
        // changed in Preemption.cs.
        var told = Value(await h.Claims.Heartbeat(economy, new ClaimHeartbeatRequest(economyToken, null), default));
        Assert.Equal(emergency, told.Key);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(normal, new ClaimHeartbeatRequest(normalToken, null), default)).Result);
    }

    [SkippableFact]
    public async Task AClaimInALowProject_IsPreemptedBeforeOneInANormalProject()
    {
        await using var h = await NewAsync();
        var lowProject = await h.AddProjectAsync("LOW");
        await h.SetProjectLevelAsync(lowProject, ProjectPriorities.Low);
        var emergency = await h.FileAsync(priority: PriorityLevels.Emergency);

        // The low project's card is filed first, so it sits earlier on the
        // board; it is told all the same, because the walk puts a low
        // project's work after every normal project's.
        var low = await h.FileAsync(projectId: lowProject, projectKey: "LOW");
        var normal = await h.FileAsync();
        var lowToken = await h.TakeAsync(low, "somewhere:/checkouts/one");
        var normalToken = await h.TakeAsync(normal, "elsewhere:/checkouts/two");

        var told = Value(await h.Claims.Heartbeat(low, new ClaimHeartbeatRequest(lowToken, null), default));
        Assert.Equal(emergency, told.Key);

        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(normal, new ClaimHeartbeatRequest(normalToken, null), default)).Result);
    }
}
