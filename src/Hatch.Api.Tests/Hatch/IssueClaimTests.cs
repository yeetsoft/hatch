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
/// The lease on an issue: taking one, refreshing it, letting go of it, and
/// every way each of those is refused.
///
/// <para><b>These run against a real Postgres, and skip without one.</b> Every
/// write here is a single conditional <c>UPDATE</c> - the guarantee is the
/// <c>WHERE</c> clause, not anything C# does around it - and EF's in-memory
/// provider refuses <c>ExecuteUpdateAsync</c> outright. A harness that could
/// run these would be a harness testing something other than what ships, which
/// is the one failure mode this lane exists to prevent. Point
/// <c>HATCH_TEST_DATABASE_URL</c> at a scratch database, or run
/// <c>make test-api-db</c>, which does it for you.</para>
/// </summary>
public class IssueClaimTests : IssueClaimTestBase
{
    // ---- Taking one ----

    [SkippableFact]
    public async Task AnUnclaimedIssue_IsClaimed()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));

        Assert.NotEqual(Guid.Empty, taken.Token);
        Assert.Equal("Nathan", taken.ClaimedBy);
        Assert.Equal(Now, taken.ClaimedAt);

        // The TTL rides back rather than being configured on both sides: the
        // server is what honours it, so the server is what says what it is.
        Assert.Equal(TestClaims.Ttl, taken.TtlSeconds);
    }

    /// <summary>HA-553: which playbook a claim was taken under rides with it, informationally.</summary>
    [SkippableFact]
    public async Task ATakeNamingAPlaybook_StoresAndReadsItBack()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        Value(await h.Claims.TakeClaim(
            issue, new ClaimRequest("somewhere:/checkouts/one", h.PlaybookId), default));

        Assert.Equal(h.PlaybookId, (await h.RowAsync(issue)).ClaimPlaybookId);
    }

    private static async Task<List<EfHatchRunnerIdleReason>> IdleReasonsAsync(Harness h, string runner) =>
        await h.Connect().RunnerIdleReasons.AsNoTracking().Where(r => r.Runner == runner).OrderBy(r => r.Id).ToListAsync();

    [SkippableFact]
    public async Task ATakeByAKey_EndsTheReasonItWasIdle_Once()
    {
        await using var h = await NewAsync();
        var key = AKey();
        h.Caller.Key = key;
        var seed = h.Connect();
        seed.RunnerIdleReasons.Add(new EfHatchRunnerIdleReason { Runner = key.Name, At = Now.AddMinutes(-5), Why = RunnerLanes.IdleWip });
        await seed.SaveChangesAsync();

        await h.TakeAsync(await h.FileAsync());

        var rows = await IdleReasonsAsync(h, key.Name);
        Assert.Equal([RunnerLanes.IdleWip, null], rows.Select(r => r.Why));
        Assert.Equal(h.Time.GetUtcNow(), rows[1].At);
    }

    [SkippableFact]
    public async Task ATakeByAKeyThatWasNotIdle_WritesNoReasonRow()
    {
        await using var h = await NewAsync();
        h.Caller.Key = AKey();

        await h.TakeAsync(await h.FileAsync());

        Assert.Empty(await IdleReasonsAsync(h, "hatch"));
    }

    /// <summary>A take naming no playbook at all is exactly as it was before this ticket - the column stays blank.</summary>
    [SkippableFact]
    public async Task ATakeNamingNoPlaybook_LeavesTheColumnBlank()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.TakeAsync(issue);

        Assert.Null((await h.RowAsync(issue)).ClaimPlaybookId);
    }

    /// <summary>A playbook id naming no row is refused rather than silently stored.</summary>
    [SkippableFact]
    public async Task ATakeNamingAPlaybookThatDoesNotExist_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var noSuchPlaybook = h.PlaybookId + 1000;

        Assert.Equal(
            $"there is no playbook {noSuchPlaybook}",
            BadRequest(await h.Claims.TakeClaim(
                issue, new ClaimRequest("somewhere:/checkouts/one", noSuchPlaybook), default)));

        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    /// <summary>HA-1631: a repo-sourced file row's transient id is never on the table, so naming it is refused until the server resolves it.</summary>
    [SkippableFact]
    public async Task ATakeNamingAFileRowOfAProjectThatIsNotRepoSourced_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.Equal(
            $"there is no playbook {FileRowId}",
            BadRequest(await h.Claims.TakeClaim(
                issue, new ClaimRequest("somewhere:/checkouts/one", FileRowId), default)));

        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    /// <summary>HA-1631: the window a take writes is the named playbook's own.</summary>
    [SkippableFact]
    public async Task ATakeNamingAPlaybookWithAWindow_StoresItAndIsJudgedAtIt()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);

        await h.TakeAsync(issue, playbookId: playbook);

        var row = await h.RowAsync(issue);
        Assert.Equal(playbook, row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
        Assert.False(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(20)));
        Assert.True(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(26)));
    }

    [SkippableFact]
    public async Task ATakeNamingAPlaybookWithNoWindow_StoresNullSoTheGlobalApplies()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.TakeAsync(issue, playbookId: h.PlaybookId);

        var row = await h.RowAsync(issue);
        Assert.Equal(h.PlaybookId, row.ClaimPlaybookId);
        Assert.Null(row.ClaimQuietLimitSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatAttachingAPlaybookWithAWindow_MovesTheWindowFromThatBeat()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);
        Assert.Null((await h.RowAsync(issue)).ClaimQuietLimitSeconds);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, playbook), default);

        var row = await h.RowAsync(issue);
        Assert.Equal(playbook, row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
        Assert.False(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(20)));
        Assert.True(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(26)));
    }

    [SkippableFact]
    public async Task AHeartbeatNamingNoPlaybook_LeavesTheWindowAlone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still here"), default);

        var row = await h.RowAsync(issue);
        Assert.Equal(playbook, row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingAPlaybookWithNoWindow_ResetsALongerOneToTheGlobal()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still here", h.PlaybookId), default);

        var row = await h.RowAsync(issue);
        Assert.Equal(h.PlaybookId, row.ClaimPlaybookId);
        Assert.Null(row.ClaimQuietLimitSeconds);
    }

    /// <summary>The same three arms of the write keyed on chatter: absent, cleared, and a line.</summary>
    [SkippableTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a line")]
    public async Task AHeartbeatAttachingAPlaybookWithAWindow_WritesItWhateverTheChatterDoes(string? chatter)
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, chatter, playbook), default);

        var row = await h.RowAsync(issue);
        Assert.Equal(playbook, row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
    }

    /// <summary>The column is copied at take time, not joined: the playbook going away does not move the window.</summary>
    [SkippableFact]
    public async Task DeletingThePlaybookMidClaim_DoesNotMoveTheWindow()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        await h.Connect().Playbooks.Where(p => p.Id == playbook).ExecuteDeleteAsync();
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);

        Assert.Equal(1500, (await h.RowAsync(issue)).ClaimQuietLimitSeconds);
    }

    [SkippableFact]
    public async Task AReleaseOfAClaimTakenUnderAWindow_ClearsIt()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(quietLimitSeconds: 1500);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Null(row.ClaimQuietLimitSeconds);
    }

    /// <summary>A file row has no table id to store, so its window rides alone.</summary>
    [SkippableFact]
    public async Task ATakeNamingARepoSourcedFileRow_SetsTheWindowAndStoresNoId()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId, quietLimitSeconds: 1500));

        Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", FileRowId), default));

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
        Assert.False(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(20)));
        Assert.True(h.Rule.IsQuiet(ClaimSnapshot.Of(row), Now.AddMinutes(26)));
    }

    [SkippableFact]
    public async Task ATakeNamingARepoSourcedFileRowWithNoWindow_StoresNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId));

        Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", FileRowId), default));

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Null(row.ClaimQuietLimitSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingARepoSourcedFileRow_SetsTheWindowAndClearsTheStoredId()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId, quietLimitSeconds: 1500));
        var token = await h.TakeAsync(issue, playbookId: h.PlaybookId);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, FileRowId), default);

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Equal(1500, row.ClaimQuietLimitSeconds);
    }

    [SkippableFact]
    public async Task ANegativeIdBeyondTheFile_IsRefusedOnTakeAndHeartbeat()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId));
        var beyond = FileRowId + 1;

        Assert.Equal(
            $"there is no playbook {beyond}",
            BadRequest(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", beyond), default)));

        var token = await h.TakeAsync(issue);
        Assert.Equal(
            $"there is no playbook {beyond}",
            BadRequest(await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, beyond), default)));
    }

    /// <summary>Each project resolves its own file: a row that exists under another project's repository is not this issue's to name.</summary>
    [SkippableFact]
    public async Task AFileRowOfAnotherProjectsRepository_IsRefusedOnTakeAndHeartbeat()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        // This project's own file names no rows; the second project's names one.
        await h.RepoSourceWithRowsAsync();
        await h.RepoSourceWithRowsAsync(
            await h.AddProjectAsync("OTH"), "https://example.com/o/other", FileRow(h.StatusId, h.DoingStatusId, quietLimitSeconds: 1500));

        Assert.Equal(
            $"there is no playbook {FileRowId}",
            BadRequest(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", FileRowId), default)));

        var token = await h.TakeAsync(issue);
        Assert.Equal(
            $"there is no playbook {FileRowId}",
            BadRequest(await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, FileRowId), default)));
        Assert.Null((await h.RowAsync(issue)).ClaimQuietLimitSeconds);
    }

    // ---- The run cap ----

    [SkippableFact]
    public async Task ATakeNamingAPlaybookWithACap_StoresItAndAnswersIt()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 3600);

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", playbook), default));

        Assert.Equal(3600, taken.MaxRunSeconds);
        var row = await h.RowAsync(issue);
        Assert.Equal(playbook, row.ClaimPlaybookId);
        Assert.Equal(3600, row.ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task ATakeNamingAPlaybookWithNoCap_StoresNullAndAnswersZero()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", h.PlaybookId), default));

        Assert.Equal(0, taken.MaxRunSeconds);
        Assert.Null((await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task ATakeNamingNoPlaybook_StoresNoCapAndAnswersZero()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default));

        Assert.Equal(0, taken.MaxRunSeconds);
        Assert.Null((await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    /// <summary>A file row has no table id to store, so its cap rides alone, as its window does.</summary>
    [SkippableFact]
    public async Task ATakeNamingARepoSourcedFileRowWithACap_SetsTheCapAndStoresNoId()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId, maxRunSeconds: 3600));

        var taken = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one", FileRowId), default));

        Assert.Equal(3600, taken.MaxRunSeconds);
        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Equal(3600, row.ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatAttachingAPlaybookWithACap_OverwritesAPriorOne()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var first = await h.AddPlaybookAsync(maxRunSeconds: 7200);
        var token = await h.TakeAsync(issue, playbookId: first);
        Assert.Equal(7200, (await h.RowAsync(issue)).ClaimMaxRunSeconds);
        var second = await h.AddPlaybookAsync(maxRunSeconds: 3600);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, second), default);
        Assert.Equal(3600, (await h.RowAsync(issue)).ClaimMaxRunSeconds);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, h.PlaybookId), default);
        Assert.Null((await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    /// <summary>The same three arms of the write keyed on chatter: absent, cleared, and a line.</summary>
    [SkippableTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a line")]
    public async Task AHeartbeatAttachingAPlaybookWithACap_WritesItWhateverTheChatterDoes(string? chatter)
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 3600);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, chatter, playbook), default);

        Assert.Equal(3600, (await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingARepoSourcedFileRowWithACap_SetsTheCapAndClearsTheStoredId()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.RepoSourceWithRowsAsync(FileRow(h.StatusId, h.DoingStatusId, maxRunSeconds: 3600));
        var token = await h.TakeAsync(issue, playbookId: h.PlaybookId);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, FileRowId), default);

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimPlaybookId);
        Assert.Equal(3600, row.ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingNoPlaybook_LeavesTheCapAlone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 3600);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still here"), default);

        Assert.Equal(3600, (await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    [SkippableFact]
    public async Task ATakeoverOfALapsedLease_NeverInheritsItsCap()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 3600);
        await h.TakeAsync(issue, "somewhere:/checkouts/one", playbookId: playbook);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));
        var second = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Equal(0, second.MaxRunSeconds);
        Assert.Null((await h.RowAsync(issue)).ClaimMaxRunSeconds);
    }

    /// <summary>Beats once a minute with a line each time, so neither the lease nor the quiet window is what ends it.</summary>
    private static async Task ChatterPastAsync(Harness h, string issue, Guid token, TimeSpan span)
    {
        for (var elapsed = TimeSpan.Zero; elapsed < span; elapsed += TimeSpan.FromMinutes(1))
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            Assert.IsType<NoContentResult>(
                (await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still going"), default)).Result);
        }
    }

    [SkippableFact]
    public async Task AClaimOverItsCap_IsRefusedOnHeartbeatWithTheRunTimeReason()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 3600);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        // Chatter all the way: it is neither the lease nor the quiet window.
        await ChatterPastAsync(h, issue, token, TimeSpan.FromMinutes(59));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.IsType<NoContentResult>(
            (await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "at the cap"), default)).Result);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "past it"), default);
        Assert.Equal("this claim ran past its 60-minute limit", Conflict(refused));
        Assert.Equal(ClaimLostReasons.RunTime, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task ACapNotInWholeMinutes_IsNamedInSeconds()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 90);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        h.Time.Advance(TimeSpan.FromSeconds(91));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("this claim ran past its 90-second limit", Conflict(refused));
        Assert.Equal(ClaimLostReasons.RunTime, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AOneMinuteCap_IsNamedInTheSingular()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 60);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        h.Time.Advance(TimeSpan.FromSeconds(61));

        Assert.Equal(
            "this claim ran past its 1-minute limit",
            Conflict(await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)));
    }

    /// <summary>Over the cap and quiet at once is the cap's to say: no chatter would have saved the claim from it.</summary>
    [SkippableFact]
    public async Task AClaimBothOverItsCapAndQuiet_IsToldRunTime()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 600);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        h.Time.Advance(TimeSpan.FromMinutes(11));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("this claim ran past its 10-minute limit", Conflict(refused));
        Assert.Equal(ClaimLostReasons.RunTime, ConflictReason(refused));
    }

    /// <summary>A release is never refused for the cap: the holder's own token clears, as it does a quiet claim.</summary>
    [SkippableFact]
    public async Task AReleaseOfAClaimOverItsCap_StillClears()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var playbook = await h.AddPlaybookAsync(maxRunSeconds: 600);
        var token = await h.TakeAsync(issue, playbookId: playbook);

        h.Time.Advance(TimeSpan.FromMinutes(11));

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));
        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AClaimedIssue_RefusesASecondClaimAndSaysWhoHasIt()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromSeconds(30));
        var refusal = Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Equal("Nathan is working this from somewhere:/checkouts/one, last heard from 30 seconds ago", refusal);
    }

    [SkippableFact]
    public async Task TheSameRunnerAskingTwice_IsRefusedToo()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        // Re-claiming is not a thing a runner does - it heartbeats. A take that
        // quietly succeeded for the same runner would hide the case the whole
        // feature exists to catch, which is two checkouts on one box under one
        // credential.
        Assert.NotNull(Conflict(await h.Claims.TakeClaim(issue, new ClaimRequest("somewhere:/checkouts/one"), default)));
    }

    [SkippableFact]
    public async Task AClaimOlderThanTheTtl_IsClaimableAgain()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var first = await h.TakeAsync(issue, "somewhere:/checkouts/one", playbookId: h.PlaybookId);

        // No job ran and nobody cleared anything. The clock moved.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        // A takeover naming no playbook overwrites the lapsed lease's own -
        // the column reflects this take, not the one it replaced (HA-553).
        var second = Value(await h.Claims.TakeClaim(issue, new ClaimRequest("elsewhere:/checkouts/two"), default));
        Assert.NotEqual(first, second.Token);
        var row = await h.RowAsync(issue);
        Assert.Equal("elsewhere:/checkouts/two", row.ClaimRunner);
        Assert.Null(row.ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task ATakeoverOfALapsedLease_WritesWhoStoppedAnsweringBeforeWhoHoldsItNow()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));
        await h.TakeAsync(issue, "elsewhere:/checkouts/two");

        Assert.Equal(
            [EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimLapsed, EfHatchIssueEvent.ClaimTaken],
            await h.EventKindsAsync(issue));

        var lapsed = (await h.EventsAsync(issue))[1];
        Assert.Equal("Nathan at somewhere:/checkouts/one", lapsed.Payload!.Value.GetProperty("from").GetString());
        Assert.Equal(Now, lapsed.Payload!.Value.GetProperty("heardAt").GetDateTimeOffset());
    }

    [SkippableFact]
    public async Task AFreshTake_WritesNoLapse()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        Assert.Equal([EfHatchIssueEvent.ClaimTaken], await h.EventKindsAsync(issue));
    }

    [SkippableFact]
    public async Task ATakeAfterAnOrdinaryRelease_WritesNoLapse()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, "somewhere:/checkouts/one");
        await h.Claims.ReleaseClaim(issue, token, default);

        await h.TakeAsync(issue, "elsewhere:/checkouts/two");

        Assert.Equal(
            [EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased, EfHatchIssueEvent.ClaimTaken],
            await h.EventKindsAsync(issue));
    }

    [SkippableFact]
    public async Task TwoTakesAgainstOnePreClaimState_ResolveToOneClaim()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var id = (await h.RowAsync(issue)).Id;

        // Two connections, and both read the row before either wrote - which is
        // the interleaving the whole design is about. Nothing in the read
        // decides this; the predicate on the write does.
        var one = h.Connect();
        var two = h.Connect();

        var claims = TestClaims.With();
        Assert.False(claims.IsLive(ClaimSnapshot.Of(await one.Issues.FirstAsync(i => i.Id == id)), Now));
        Assert.False(claims.IsLive(ClaimSnapshot.Of(await two.Issues.FirstAsync(i => i.Id == id)), Now));

        var mine = Guid.NewGuid();
        Assert.True(await claims.TryTakeAsync(one, id, mine, "Nathan", "somewhere:/checkouts/one", null, null, null, Now, default));
        Assert.False(await claims.TryTakeAsync(two, id, Guid.NewGuid(), "Nathan", "elsewhere:/checkouts/two", null, null, null, Now, default));

        // Exactly one claim, and it is the first one's - the loser wrote
        // nothing at all rather than overwriting a lease it lost.
        var row = await h.RowAsync(issue);
        Assert.Equal(mine, row.ClaimToken);
        Assert.Equal("somewhere:/checkouts/one", row.ClaimRunner);
    }

    // ---- One runner per line of the tree ----

    [SkippableFact]
    public async Task ATakeOnTheChildOfAClaimedIssue_IsRefusedNamingTheParent_AndWritesNothing()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync();
        var child = await h.FileAsync(parent);
        await h.TakeAsync(parent, "somewhere:/checkouts/one");

        var refusal = Conflict(await h.Claims.TakeClaim(child, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Equal(
            $"Nathan is working {parent}, above this, from somewhere:/checkouts/one, last heard from just now",
            refusal);
        Assert.Null((await h.RowAsync(child)).ClaimToken);
        Assert.Empty(await h.EventKindsAsync(child));
    }

    [SkippableFact]
    public async Task ATakeOnTheParentOfAClaimedChild_IsRefused()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync();
        var child = await h.FileAsync(parent);
        await h.TakeAsync(child, "somewhere:/checkouts/one");

        var refusal = Conflict(await h.Claims.TakeClaim(parent, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Equal(
            $"Nathan is working {child}, below this, from somewhere:/checkouts/one, last heard from just now",
            refusal);
        Assert.Null((await h.RowAsync(parent)).ClaimToken);
        Assert.Empty(await h.EventKindsAsync(parent));
    }

    [SkippableFact]
    public async Task ATakeOnASibling_Succeeds()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync();
        var one = await h.FileAsync(parent);
        var two = await h.FileAsync(parent);
        await h.TakeAsync(one, "somewhere:/checkouts/one");

        Value(await h.Claims.TakeClaim(two, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.NotNull((await h.RowAsync(two)).ClaimToken);
    }

    /// <summary>The lineage a shared branch adds: two tasks under a parent that shares push to one branch, so only one is worked at a time.</summary>
    [SkippableTheory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task ATakeOnASiblingSharingTheParentsBranch_IsRefusedNamingIt_AndWritesNothing(string type)
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync(type: type, onePr: true);
        var one = await h.FileAsync(parent, type: "task");
        var two = await h.FileAsync(parent, type: "task");
        await h.TakeAsync(one, "somewhere:/checkouts/one");

        var refusal = Conflict(await h.Claims.TakeClaim(two, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.Equal(
            $"Nathan is working {one}, sharing its parent's branch, from somewhere:/checkouts/one, last heard from just now",
            refusal);
        Assert.Null((await h.RowAsync(two)).ClaimToken);
        Assert.Empty(await h.EventKindsAsync(two));
    }

    [SkippableTheory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task ATakeOnASiblingWhereTheParentDoesNotShare_Succeeds(string type)
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync(type: type, onePr: false);
        var one = await h.FileAsync(parent, type: "task");
        var two = await h.FileAsync(parent, type: "task");
        await h.TakeAsync(one, "somewhere:/checkouts/one");

        Value(await h.Claims.TakeClaim(two, new ClaimRequest("elsewhere:/checkouts/two"), default));

        Assert.NotNull((await h.RowAsync(two)).ClaimToken);
    }

    [SkippableFact]
    public async Task ARelativesExpiredClaim_DoesNotRefuseATake()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync();
        var child = await h.FileAsync(parent);
        await h.TakeAsync(parent, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        Value(await h.Claims.TakeClaim(child, new ClaimRequest("elsewhere:/checkouts/two"), default));
        Assert.NotNull((await h.RowAsync(child)).ClaimToken);
    }

    [SkippableFact]
    public async Task TwoTakesOnAParentAndItsChild_NeverBothKeepAClaim()
    {
        await using var h = await NewAsync();
        var parent = await h.FileAsync();
        var child = await h.FileAsync(parent);
        var parentId = (await h.RowAsync(parent)).Id;
        var childId = (await h.RowAsync(child)).Id;

        // Both takes decided against the pre-claim state, so each one's write
        // lands on a row of its own and neither WHERE can see the other. This
        // is what the check after the write is for.
        var one = h.Connect();
        var two = h.Connect();
        var claims = TestClaims.With();

        var mine = Guid.NewGuid();
        var theirs = Guid.NewGuid();
        Assert.True(await claims.TryTakeAsync(one, parentId, mine, "Nathan", "somewhere:/checkouts/one", null, null, null, Now, default));
        Assert.True(await claims.TryTakeAsync(two, childId, theirs, "Nathan", "elsewhere:/checkouts/two", null, null, null, Now, default));

        // One thread cannot make both look before either lets go, so this
        // ordering ends with exactly one claim: the first check sees the
        // second's claim and releases its own, and the second then sees
        // nothing and keeps its own. The assertion is the guarantee - at most
        // one, never both - not the ordering.
        var first = await claims.ConfirmLineAsync(one, new StubActorDirectory(), parentId, mine, Now, default);
        var second = await claims.ConfirmLineAsync(two, new StubActorDirectory(), childId, theirs, Now, default);

        Assert.NotNull(first);
        Assert.Null(second);

        var held = new[] { await h.RowAsync(parent), await h.RowAsync(child) }.Count(r => r.ClaimToken is not null);
        Assert.Equal(1, held);
    }

    [SkippableFact]
    public async Task AClaimWithoutARunner_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.Equal(
            "a claim names the runner holding it",
            BadRequest(await h.Claims.TakeClaim(issue, new ClaimRequest("   "), default)));
    }

    [SkippableFact]
    public async Task AClaimOnNothing_IsNotFound()
    {
        await using var h = await NewAsync();

        Assert.IsType<NotFoundResult>(
            (await h.Claims.TakeClaim("AER-404", new ClaimRequest("somewhere:/checkouts/one"), default)).Result);
    }

    // ---- Heartbeats ----

    [SkippableFact]
    public async Task AHeartbeatWithTheCurrentToken_RefreshesTheLease()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl - 1));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);

        // Refreshed, so the lease outlives the TTL it was taken under - and
        // ClaimedAt stays where it was, because "how long has this been
        // running" is a question about the take.
        var row = await h.RowAsync(issue);
        Assert.Equal(Now.AddSeconds(TestClaims.Ttl - 1), row.ClaimHeartbeatAt);
        Assert.Equal(Now, row.ClaimedAt);
    }

    [SkippableFact]
    public async Task AHeartbeatOnAnIssuePausedMidIncrement_StillRefreshesTheLease()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.PauseAsync(issue);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl - 1));
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default)).Result);

        // A pause takes effect between increments, not mid-one: the heartbeat
        // answers exactly as it would for an issue nobody touched, and the
        // runner is never told to stand down.
        var row = await h.RowAsync(issue);
        Assert.Equal(Now.AddSeconds(TestClaims.Ttl - 1), row.ClaimHeartbeatAt);
    }

    [SkippableFact]
    public async Task AHeartbeatWithSomebodyElsesToken_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromSeconds(30));
        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(Guid.NewGuid(), null), default);
        Assert.Equal(
            "Nathan is working this from somewhere:/checkouts/one, last heard from 30 seconds ago",
            Conflict(refused));
        Assert.Equal(ClaimLostReasons.Taken, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AHeartbeatAfterAPersonClearedTheClaim_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, default));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("this claim was cleared", Conflict(refused));
        Assert.Equal(ClaimLostReasons.Cleared, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AHeartbeatAgainstAnExpiredClaimOfOnesOwn_IsRefused()
    {
        await using var h = await NewAsync();

        // Lapsing off, so this is purely the TTL's own expiry and not the
        // quiet clause landing on the same claim by coincidence of two
        // windows that default to the same five minutes - see
        // AQuietClaim_IsRefusedOnHeartbeatWithTheQuietReason for that one.
        h.Rule = TestClaims.With(stallLapseMinutes: 0);
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The token is still on the row - nobody took it over - and the lease is
        // over anyway. A late heartbeat does not resurrect one.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        var refused = await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("this claim has expired", Conflict(refused));
        Assert.Equal(ClaimLostReasons.Expired, ConflictReason(refused));
    }

    [SkippableFact]
    public async Task AHeartbeat_CarriesReplacesAndClearsALine()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // A new lease carries nothing: it does not inherit the last one's last
        // words.
        Assert.Null((await h.RowAsync(issue)).ClaimChatter);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "running the tests"), default);
        Assert.Equal("running the tests", (await h.RowAsync(issue)).ClaimChatter);
        Assert.Equal(Now.AddSeconds(10), (await h.RowAsync(issue)).ClaimChatterAt);

        // Absent leaves it alone.
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);
        Assert.Equal("running the tests", (await h.RowAsync(issue)).ClaimChatter);

        // And "" clears it.
        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, ""), default);
        Assert.Null((await h.RowAsync(issue)).ClaimChatter);
        Assert.Null((await h.RowAsync(issue)).ClaimChatterAt);
    }

    [SkippableFact]
    public async Task AnOverlongLine_IsTruncatedRatherThanRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // Killing a live lease because a terminal printed something wide would
        // be the wrong trade, and the field is cosmetic. The first line only,
        // for the same reason.
        var wide = new string('x', EfHatchIssue.MaxClaimChatterLength + 40) + "\nand a second line";
        Assert.IsType<NoContentResult>((await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, wide), default)).Result);

        Assert.Equal(
            new string('x', EfHatchIssue.MaxClaimChatterLength),
            (await h.RowAsync(issue)).ClaimChatter);
    }

    [SkippableFact]
    public async Task AHeartbeat_WritesNoEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, "still here"), default);

        // A heartbeat is not a decision, and the trail would be a row a minute
        // for every running increment.
        Assert.Equal([EfHatchIssueEvent.ClaimTaken], await h.EventKindsAsync(issue));
    }

    /// <summary>HA-582: a claim taken with no playbook can still have one attached after the fact.</summary>
    [SkippableFact]
    public async Task AHeartbeatNamingAPlaybook_AttachesItToAClaimTakenWithNone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        Assert.Null((await h.RowAsync(issue)).ClaimPlaybookId);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, h.PlaybookId), default);

        Assert.Equal(h.PlaybookId, (await h.RowAsync(issue)).ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingNone_LeavesAnAlreadyAttachedIdAlone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, playbookId: h.PlaybookId);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null), default);

        Assert.Equal(h.PlaybookId, (await h.RowAsync(issue)).ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task ASecondHeartbeatNamingADifferentPlaybook_OverwritesTheFirst()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, playbookId: h.PlaybookId);
        var other = await h.AddPlaybookAsync();

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, other), default);

        Assert.Equal(other, (await h.RowAsync(issue)).ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task AHeartbeatNamingAPlaybookThatDoesNotExist_IsRefused()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        var noSuchPlaybook = h.PlaybookId + 1000;

        Assert.Equal(
            $"there is no playbook {noSuchPlaybook}",
            BadRequest(await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, noSuchPlaybook), default)));

        Assert.Null((await h.RowAsync(issue)).ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task AHeartbeatCarryingAPlaybook_StillWritesNoEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, h.PlaybookId), default);

        Assert.Equal([EfHatchIssueEvent.ClaimTaken], await h.EventKindsAsync(issue));
    }

    // ---- Letting go ----

    [SkippableFact]
    public async Task AReleaseWithTheCurrentToken_ClearsTheClaim()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue, playbookId: h.PlaybookId);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));

        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimToken);
        Assert.Null(row.ClaimedBy);
        Assert.Null(row.ClaimRunner);
        Assert.Null(row.ClaimHeartbeatAt);
        Assert.Null(row.ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task AReleaseWithAStaleToken_IsRefusedAndClearsNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var held = await h.TakeAsync(issue, "somewhere:/checkouts/one");

        h.Time.Advance(TimeSpan.FromSeconds(30));
        var refused = await h.Claims.ReleaseClaim(issue, Guid.NewGuid(), default);
        Assert.Equal(
            "Nathan is working this from somewhere:/checkouts/one, last heard from 30 seconds ago",
            Conflict(refused));
        Assert.Equal(ClaimLostReasons.Taken, ConflictReason(refused));

        Assert.Equal(held, (await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task AReleaseWithAMatchingTokenAfterExpiry_StillTidiesUp()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        // The row is still the holder's - nobody took it over - so letting go
        // of a lease that expired underneath you is not an error.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));
        Assert.Null((await h.RowAsync(issue)).ClaimToken);
    }

    [SkippableFact]
    public async Task ReleasingTwice_IsNotAnError()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        await h.Claims.ReleaseClaim(issue, token, default);

        // A DELETE says what should not exist afterwards, and it does not.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));
        Assert.Equal(
            [EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased],
            await h.EventKindsAsync(issue));
    }

    [SkippableFact]
    public async Task ATokenlessRelease_IsThePersonsAndNotTheKeys()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.TakeAsync(issue, playbookId: h.PlaybookId);

        // An agent that could clear another runner's claim could take a ticket
        // off it mid-increment, which is the exact failure the claim exists to
        // prevent, reintroduced through its own back door.
        h.Caller.Key = AKey();

        var refused = Assert.IsType<ObjectResult>(await h.Claims.ReleaseClaim(issue, null, default));
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal("clearing another runner's claim is the operator's, not an agent's", refused.Value);

        // And the person may. The operator's clobber clears the playbook id
        // the same as every other claim column - HA-553.
        h.Caller.Key = null;
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, default));
        var row = await h.RowAsync(issue);
        Assert.Null(row.ClaimToken);
        Assert.Null(row.ClaimPlaybookId);
    }

    [SkippableFact]
    public async Task AKeyMayStillReleaseItsOwnClaim()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        h.Caller.Key = AKey();

        // The narrowing is the tokenless lane and only it: a mutex only an
        // operator could operate would mutex nothing.
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, default));
    }

    [SkippableFact]
    public async Task ReleasingAnUnclaimedIssue_WritesNothing()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, Guid.NewGuid(), default));
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, null, default));
        Assert.Empty(await h.EventKindsAsync(issue));
    }

    // ---- The trail ----

    [SkippableFact]
    public async Task TakingReleasingAndClearing_EachWriteAnEventNamingTheActor()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        var token = await h.TakeAsync(issue, "somewhere:/checkouts/one");
        await h.Claims.ReleaseClaim(issue, token, default);
        await h.TakeAsync(issue, "elsewhere:/checkouts/two");
        await h.Claims.ReleaseClaim(issue, null, default);

        var events = await h.EventsAsync(issue);
        Assert.Equal(
            [
                EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased,
                EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimCleared,
            ],
            events.Select(e => e.Kind));

        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));

        // The from/to shape ParentChanged and DependencyAdded take, so the
        // page's event line needs no new case. A runner letting go and a person
        // prising a ticket loose are told apart by the kind.
        Assert.Equal((null, "Nathan at somewhere:/checkouts/one"), Payload(events[0]));
        Assert.Equal(("Nathan at somewhere:/checkouts/one", null), Payload(events[1]));
        Assert.Equal(("Nathan at elsewhere:/checkouts/two", null), Payload(events[3]));
    }

    /// <summary>
    /// The trail names the key rather than "operator" on both ends of a
    /// lease - criterion 4's "its events name the runner", which is the whole
    /// reason a key's own name lands on both claim events.
    /// </summary>
    [SkippableFact]
    public async Task AKeysTakeAndRelease_AreNamedAfterIt()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();

        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "host:/src", Prefix = "hatch_ak_x", Hash = [1], CreatedAt = Now };

        var token = await h.TakeAsync(issue, "host:/src");
        await h.Claims.ReleaseClaim(issue, token, default);

        var events = await h.EventsAsync(issue);
        Assert.All(events, e => Assert.Equal("host:/src", e.Actor));
    }

    // ---- The outcome on a release ----

    [SkippableFact]
    public async Task AReleaseWithAnOutcome_RecordsItOnTheEvent()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));

        var released = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased);
        Assert.Equal(ClaimOutcomes.Dropped, released.Payload!.Value.GetProperty("outcome").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithTheRunTimeReason_RecordsItBesideTheOutcome()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.RunTime, default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal(ClaimOutcomes.Dropped, payload.GetProperty("outcome").GetString());
        Assert.Equal(ClaimLostReasons.RunTime, payload.GetProperty("reason").GetString());
    }

    [SkippableFact]
    public async Task AReleaseWithTheErrorReason_RecordsItBesideTheOutcome()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.Error, null, default));

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal(ClaimOutcomes.Dropped, payload.GetProperty("outcome").GetString());
        Assert.Equal(ClaimLostReasons.Error, payload.GetProperty("reason").GetString());
    }

    [SkippableFact]
    public async Task AReleaseNamingASession_StampsThatRowAndOnlyThatRow()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var other = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");
        await SeedRowAsync(h, issue, "s-2");
        await SeedRowAsync(h, other, "s-1");

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, ClaimLostReasons.RunTime, "s-1", default));

        var rows = await h.Connect().WorkLog.AsNoTracking().ToListAsync();
        var stamped = Assert.Single(rows, w => w.Outcome is not null);
        Assert.Equal("s-1", stamped.SessionId);
        Assert.Equal((await h.RowAsync(issue)).Id, stamped.IssueId);
        Assert.Equal(ClaimOutcomes.Dropped, stamped.Outcome);
        Assert.Equal(ClaimLostReasons.RunTime, stamped.Reason);

        var payload = (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;
        Assert.Equal("s-1", payload.GetProperty("sessionId").GetString());
    }

    [SkippableFact]
    public async Task AReleaseNamingASessionWithNoRow_WritesTheEventAlone()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = await h.TakeAsync(issue);
        await SeedRowAsync(h, issue, "s-1");

        Assert.IsType<NoContentResult>(
            await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Worked, null, "s-nope", default));

        var row = await h.Connect().WorkLog.AsNoTracking().SingleAsync();
        Assert.Null(row.Outcome);
        Assert.Null(row.Reason);
        Assert.Single((await h.EventsAsync(issue)), e => e.Kind == EfHatchIssueEvent.ClaimReleased);
    }

    // ---- Counting scans (HA-2792) ----

    /// <summary>
    /// The statement counter agrees with the commands the Npgsql driver sent
    /// for one <c>next</c> scan. The driver's own command activities are the
    /// witness: this is the driver's count, not the server's, because the
    /// scratch database has no <c>pg_stat_statements</c>. Both are filtered on
    /// the test's own tally, so a scan in another test class never lands here.
    /// </summary>
    [SkippableFact]
    public async Task TheStatementCounter_AgreesWithTheCommandsTheDriverSentForOneNextScan()
    {
        await using var h = await NewAsync();
        await h.FileAsync();

        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(h.ConnectionString).AddInterceptors(StatementCounter.Instance).Options);
        var dispatch = new Dispatch(db, h.Actors, h.Rule, h.Time);

        using var probe = new ScanMeterProbe();
        var sent = 0;
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                // Opening a fresh connection is an activity too, and carries no command text.
                if (activity.GetTagItem("db.query.text") is not null && ReferenceEquals(ScanTally.Current, probe.Tally)) Interlocked.Increment(ref sent);
            },
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var scan = await dispatch.ScanAsync(ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(scan.Failure);
        Assert.True(probe.Tally.Statements > 1, "a scan reads the board in more than one statement");
        Assert.Equal(sent, probe.Tally.Statements);
        Assert.Equal(1, probe.Tally.Scans);
        Assert.Equal(1, probe.Scans["next"]);
    }
}
