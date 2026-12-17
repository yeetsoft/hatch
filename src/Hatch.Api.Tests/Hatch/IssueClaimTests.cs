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
public class IssueClaimTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The transient id <see cref="Dispatch"/> gives a repo-sourced project's first file row - never on the table.</summary>
    private const int FileRowId = -1_000_000_000;

    private static PlaybookFileRow FileRow(int from, int to, int? quietLimitSeconds = null, int? maxRunSeconds = null) =>
        new(from, to, [], "any", "do the thing", "sonnet", "high", null, null, [], false, quietLimitSeconds, maxRunSeconds);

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

    private static Task<ActionResult<ClaimPreemptedDto>> BeatAsync(
        Harness h, string issue, Guid token, RunnerUsageWindowDto[]? usage, DateTimeOffset? readAt,
        string? source = null, string? probeOff = null) =>
        h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, null, usage, readAt, source, probeOff), default);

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

    private const string SharedWhere = "somewhere:/checkouts/shared";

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

    private static EfApiKey KeyOf(string name, Guid? owner = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
        OwnerPersonId = owner,
    };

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

    private static async Task SeedRowAsync(
        Harness h, string issue, string sessionId, DateTimeOffset? createdAt = null, string? outcome = null)
    {
        var db = h.Connect();
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = (await h.RowAsync(issue)).Id,
            SessionId = sessionId,
            StartedAt = Now,
            EndedAt = Now,
            DurationMs = 1,
            CreatedAt = createdAt ?? Now,
            Outcome = outcome,
        });
        await db.SaveChangesAsync();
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

    private static async Task WorkLogRowAsync(Harness h, string issue, long tokens, bool isError)
    {
        var db = h.Connect();
        var at = h.Time.GetUtcNow();
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = (await h.RowAsync(issue)).Id,
            SessionId = Guid.NewGuid().ToString("N"),
            StartedAt = at,
            EndedAt = at,
            DurationMs = 0,
            CreatedAt = at,
            InputTokens = tokens,
            IsError = isError,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> ReleasePayloadAsync(Harness h, string issue) =>
        (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;

    private static async Task<int> LetGoCountAsync(Harness h, string issue) =>
        await LetGo.ForIssueAsync(h.Connect(), (await h.RowAsync(issue)).Id, default);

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

    // ---- Three sessions that spent nothing pause the session (HA-2455) ----

    private const string PauseWhere = "host-one:/work/tree";

    private static async Task<(Harness H, int SessionId)> PausableAsync(
        int pauseAfter = 3, int pauseMinutes = 60)
    {
        var h = await NewAsync();
        h.Rule = TestClaims.With(runnerPauseAfter: pauseAfter, runnerPauseMinutes: pauseMinutes);
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("runner-one");
        return (h, await h.AddSessionAsync(h.Caller.Key.Id, PauseWhere, Now));
    }

    /// <summary>One claim, a work-log row of the given kind (none for null tokens), and a release.</summary>
    private static async Task DropAsync(
        Harness h, string issue, string where = PauseWhere, long? tokens = 0, bool isError = true,
        string? outcome = ClaimOutcomes.Dropped)
    {
        var token = await h.TakeAsync(issue, where);
        if (tokens is { } spent) await WorkLogRowAsync(h, issue, spent, isError);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, outcome, default));
        h.Time.Advance(TimeSpan.FromSeconds(1));
    }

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

    [Theory]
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

    private const string Declared = "nothing to change";

    private sealed record ReviewColumns(int Review, int Done, int Shelved);

    private static async Task<ReviewColumns> AddReviewColumnsAsync(Harness h)
    {
        var review = new EfHatchStatus { Name = "review", SortOrder = 40 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 50, IsTerminal = true };
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 60, IsDeferred = true };
        var db = h.Connect();
        db.AddRange(review, done, shelved);
        await db.SaveChangesAsync();
        return new ReviewColumns(review.Id, done.Id, shelved.Id);
    }

    /// <summary>The row's column and declaration, written straight - a move or a declare is not what is under test.</summary>
    private static async Task StandAsync(Harness h, string key, int statusId, bool declared)
    {
        var id = (await h.RowAsync(key)).Id;
        await h.Connect().Issues.Where(i => i.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.StatusId, statusId)
            .SetProperty(i => i.NoCode, declared ? Declared : null)
            .SetProperty(i => i.NoCodeAt, declared ? Now : null));
    }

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

    // ---- The harness ----

    private sealed class Harness : IAsyncDisposable
    {
        public required string ConnectionString { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }
        public required int DoingStatusId { get; init; }
        public required int PlaybookId { get; init; }

        private readonly List<HatchContext> open = [];
        private int next = 1;

        /// <summary>The rule this harness's controllers are built against - overridable per test, for the lapse window above all.</summary>
        public IssueClaims Rule { get; set; } = TestClaims.With();

        /// <summary>
        /// Who <see cref="Dispatch"/>'s scan may ask about - empty by default,
        /// since these tests are not about assignment or a <c>--mine</c> pass.
        /// </summary>
        public StubActorDirectory Actors { get; } = new();

        /// <summary>
        /// The runner horizon <see cref="Preemption"/>'s rule 5 is judged
        /// against - short enough that a test crosses it by advancing
        /// <see cref="Time"/> rather than waiting out the shipped default.
        /// </summary>
        public const int RunnerGoneAfterSeconds = 60;

        public Runners RunnersRule { get; } =
            new(Options.Create(new HatchOptions { RunnerGoneAfterSeconds = RunnerGoneAfterSeconds }), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());

        /// <summary>
        /// A controller on a context of its own, because that is what an HTTP
        /// request is. It matters more here than anywhere else in these tests:
        /// the claim's writes run outside the change tracker, so a controller
        /// handed a context that already materialised the row would read a
        /// version of it the database stopped having - and a suite that shared
        /// one would be testing the tracker rather than the SQL.
        ///
        /// <para><see cref="Preemption"/> and the <see cref="Dispatch"/> it
        /// decides alongside share that same context, the way DI hands them
        /// the same scoped one in a real request - not a connection of their
        /// own.</para>
        /// </summary>
        public IssueClaimController Claims
        {
            get => ClaimsOn(Connect());
        }

        /// <summary>
        /// The same controller on a context the caller supplies - the one a
        /// <see cref="ReadCounter"/> hands over, so a test can count what a
        /// heartbeat sends.
        /// </summary>
        public IssueClaimController ClaimsOn(HatchContext db)
        {
            var dispatch = new Dispatch(db, Actors, Rule, Time);
            var preemption = new Preemption(db, dispatch, Rule, RunnersRule, Time, Keys);
            return new IssueClaimController(db, Actors, Rule, Caller, Time, preemption, RunnersRule, dispatch, new RunnerSessions(RunnersRule), Keys, new RunnerStateLog(RunnersRule),
                global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time));
        }

        /// <summary>
        /// <paramref name="count"/> more normal issues in one write, then
        /// <c>VACUUM (ANALYZE)</c> so the planner has the same statistics on
        /// every run, as <see cref="ReadCostSeed"/> does.
        /// </summary>
        public async Task FillAsync(int count)
        {
            var db = Connect();
            for (var i = 0; i < count; i++)
            {
                var number = next++;
                db.Issues.Add(new EfHatchIssue
                {
                    ProjectId = ProjectId,
                    Number = number,
                    Type = "story",
                    Title = "filler",
                    StatusId = StatusId,
                    Rank = 1024 * number,
                    CreatedBy = "operator",
                    CreatedAt = Now,
                    UpdatedAt = Now,
                });
            }

            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("VACUUM (ANALYZE)");
        }

        public IssueThreadController Thread => new(Connect(), Caller, Time);

        /// <summary>A controller on a connection of its own, for the one test that lifts a pause mid-sequence - see <see cref="Claims"/>.</summary>
        public RunnersController Runners
        {
            get
            {
                var db = Connect();
                var dispatch = new Dispatch(db, Actors, Rule, Time);
                return new RunnersController(
                    db, RunnersRule, Rule, Caller, Actors, Time, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()),
                    new StubSiteSettings(), Keys, new RunnerSessions(RunnersRule), dispatch, new StubHatchRevision(), new StubRunnerBuilds(),
                    new RunnerStateLog(RunnersRule), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time), NullLogger<RunnersController>.Instance);
            }
        }

        /// <summary>The keys the account's reading is mapped to an owner through.</summary>
        public StubAuthService Keys { get; } = new();

        public UtilizationController Utilization => new(Connect(), Actors, Time, Keys, RunnersRule, new RunnerSessions(RunnersRule));

        /// <summary>A connection of its own, disposed with the harness.</summary>
        public HatchContext Connect()
        {
            var db = new HatchContext(
                new DbContextOptionsBuilder<HatchContext>().UseNpgsql(ConnectionString).Options);

            open.Add(db);
            return db;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }

        /// <summary>An issue, placed directly - the create path is not under test here.</summary>
        public async Task<string> FileAsync(
            string? parent = null, int? priority = null, string title = "a thing to do",
            bool express = false, string type = "story", bool? onePr = null,
            int? projectId = null, string projectKey = "AER")
        {
            var number = next++;
            var db = Connect();

            long? parentId = null;
            if (parent is not null)
            {
                IssueKey.TryParse(parent, out var parentProject, out var parentNumber);
                parentId = (await db.Issues.AsNoTracking().WithKey(parentProject, parentNumber).FirstAsync()).Id;
            }

            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = projectId ?? ProjectId,
                Number = number,
                Type = type,
                OnePullRequest = onePr,
                Title = title,
                StatusId = StatusId,
                ParentId = parentId,
                Rank = 1024 * number,
                Priority = priority,
                PreApproval = express ? PreApprovalLevels.Express : null,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            });

            await db.SaveChangesAsync();
            return IssueKey.Format(projectKey, number);
        }

        /// <summary>The project's level, written straight onto the row - see <see cref="ProjectPriorities"/>.</summary>
        public async Task SetProjectLevelAsync(int projectId, string level)
        {
            var db = Connect();
            await db.Projects.Where(p => p.Id == projectId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Priority, level));
        }

        /// <summary>
        /// This issue's own place in board order - the rank
        /// <see cref="Preemption"/>'s rule 3 reads through the dispatcher's
        /// scan - moved without refiling it.
        /// </summary>
        public async Task RerankAsync(string key, long rank)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var db = Connect();
            await db.Issues.WithKey(projectKey, number).ExecuteUpdateAsync(s => s.SetProperty(i => i.Rank, rank));
        }

        /// <summary>
        /// A runner row, written straight to the table the way
        /// <c>RunnersControllerTests.cs</c> does - these tests are about what a
        /// claim heartbeat does with a row, not about how one is created.
        /// </summary>
        public async Task AddRunnerAsync(
            string name, DateTimeOffset lastSeenAt, Guid? forPersonId = null,
            DateTimeOffset? usageReadAt = null, RunnerUsageWindowDto[]? usage = null,
            string? where = null, DateTimeOffset? firstSeenAt = null, string? remotes = null)
        {
            var db = Connect();
            db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name,
                Where = where ?? name,
                Kind = EfHatchRunner.LoopKind,
                FirstSeenAt = firstSeenAt ?? lastSeenAt,
                LastSeenAt = lastSeenAt,
                State = EfHatchRunner.Running,
                ForPersonId = forPersonId,
                UsageReadAt = usageReadAt,
                Usage = usage is null ? null : JsonSerializer.Serialize(usage),
                Remotes = remotes,
            });
            await db.SaveChangesAsync();
        }

        private int nextRepoOrder;

        /// <summary>A remote bound to the shared project, written straight to the table - RunnersControllerTests's own pattern.</summary>
        public async Task BindRepositoryAsync(string remote)
        {
            var db = Connect();
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = ProjectId,
                Remote = remote,
                Canonical = canonical!,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// A runner session, written straight to the table like
        /// <see cref="AddRunnerAsync"/> - these tests are about what a claim
        /// heartbeat does with one, not about how a loop opens it.
        /// </summary>
        public async Task<int> AddSessionAsync(
            Guid apiKeyId, string where, DateTimeOffset lastSeenAt, DateTimeOffset? endedAt = null,
            RunnerUsageWindowDto[]? usage = null, DateTimeOffset? usageReadAt = null,
            bool standing = false, DateTimeOffset? startedAt = null)
        {
            var db = Connect();
            var session = new EfHatchRunnerSession
            {
                ApiKeyId = apiKeyId,
                Where = where,
                Kind = EfHatchRunner.LoopKind,
                State = EfHatchRunner.Running,
                StartedAt = startedAt ?? lastSeenAt,
                LastSeenAt = lastSeenAt,
                EndedAt = endedAt,
                Standing = standing ? true : null,
                UsageReadAt = usageReadAt,
                Usage = usage is null ? null : JsonSerializer.Serialize(usage),
            };
            db.RunnerSessions.Add(session);
            await db.SaveChangesAsync();
            return session.Id;
        }

        public Task<EfHatchRunnerSession> SessionAsync(int id) =>
            Connect().RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == id);

        public Task<EfHatchRunner> RunnerAsync(string name) =>
            Connect().LegacyRunners.AsNoTracking().SingleAsync(r => r.Name == name);

        public async Task<Guid> TakeAsync(string key, string runner = "somewhere:/checkouts/one", int? playbookId = null) =>
            Value(await Claims.TakeClaim(key, new ClaimRequest(runner, playbookId), default)).Token;

        public async Task<int> AddProjectAsync(string key)
        {
            var db = Connect();
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            db.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>
        /// Makes a project repo-sourced, binds one repository to it, and has a
        /// runner report that repository's <c>.hatch/playbooks.yaml</c> as
        /// carrying <paramref name="rows"/> - the shape <see cref="DispatchTests"/>
        /// builds, so a row's transient id is the one <c>GET work/{key}</c> hands out.
        /// </summary>
        public async Task RepoSourceWithRowsAsync(params PlaybookFileRow[] rows) =>
            await RepoSourceWithRowsAsync(ProjectId, "https://example.com/o/r", rows);

        public async Task RepoSourceWithRowsAsync(int projectId, string remote, params PlaybookFileRow[] rows)
        {
            var db = Connect();
            var (canonical, _) = RemoteIdentity.Canonical(remote);

            var project = await db.Projects.SingleAsync(p => p.Id == projectId);
            project.RepoSourced = true;
            db.Add(new EfHatchProjectRepository
            {
                ProjectId = projectId,
                Remote = remote,
                Canonical = canonical!,
                BaseBranch = "main",
                SortOrder = 0,
                CreatedAt = Now,
            });
            db.PlaybookFiles.Add(new EfHatchPlaybookFile
            {
                Remote = remote,
                Canonical = canonical!,
                Trunk = "main",
                Sha = new string('a', 40),
                State = EfHatchPlaybookFile.ParsedState,
                Rows = EfHatchPlaybookFile.WriteRows(rows),
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });
            await db.SaveChangesAsync();
        }

        /// <summary>A second playbook, distinct from <see cref="PlaybookId"/> - for a test about one overwriting the other.</summary>
        public async Task<int> AddPlaybookAsync(int? quietLimitSeconds = null, int? maxRunSeconds = null)
        {
            var db = Connect();
            var playbook = new EfHatchPlaybook
            {
                FromStatusId = StatusId,
                ToStatusId = DoingStatusId,
                Types = "",
                Shape = "any",
                Prompt = "do the other thing",
                Model = "sonnet",
                Effort = "medium",
                QuietLimitSeconds = quietLimitSeconds,
                MaxRunSeconds = maxRunSeconds,
                CreatedAt = Time.GetUtcNow(),
                UpdatedAt = Time.GetUtcNow(),
            };
            db.Playbooks.Add(playbook);
            await db.SaveChangesAsync();
            return playbook.Id;
        }

        /// <summary>
        /// Paused, written straight to the row - a person setting a ticket
        /// aside takes effect between increments, not mid-one, so these tests
        /// are about what a live heartbeat does once the level changes under
        /// it, not about the route that sets it (<see cref="IssueExpediteControllerTests"/>).
        /// </summary>
        public async Task PauseAsync(string key)
        {
            var db = Connect();
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.Priority = PriorityLevels.Paused;
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// The row as the database has it, read past the change tracker -
        /// which every write here runs outside of.
        /// </summary>
        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var db = Connect();
            return await db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind.StartsWith("claim_"))
                .Reverse()
                .ToList();

        /// <summary>Every event on the issue, oldest first - unlike <see cref="EventsAsync"/>, not narrowed to the claim's own kinds.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAllAsync(string key) =>
            Value(await Thread.GetEvents(key, default)).Reverse().ToList();

        public async Task<IReadOnlyList<string>> EventKindsAsync(string key) =>
            (await EventsAsync(key)).Select(e => e.Kind).ToList();

        public async Task<IReadOnlyList<CommentDto>> CommentsAsync(string key) =>
            Value(await Thread.GetComments(key, default));

        /// <summary>A question asked in prose - no options, and never a stall question however long it waits.</summary>
        public async Task<long> AskProseAsync(string key, DateTimeOffset at, string body)
        {
            var issue = await RowAsync(key);
            var db = Connect();

            var comment = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "hatch-agent",
                Body = body,
                Kind = EfHatchComment.Question,
                CreatedAt = at,
            };
            db.Comments.Add(comment);
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id,
                Actor = "hatch-agent",
                Kind = EfHatchIssueEvent.Asked,
                At = at,
            });

            await db.SaveChangesAsync();
            return comment.Id;
        }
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
            ActivityStopped = _ =>
            {
                if (ReferenceEquals(ScanTally.Current, probe.Tally)) Interlocked.Increment(ref sent);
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

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the claim's writes are conditional UPDATEs, which EF's in-memory " +
            "provider cannot execute. Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();

        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        db.AddRange(project, status, doing);
        await db.SaveChangesAsync();

        // A playbook covering every type, so a Dispatch.ScanAsync scan reads
        // an issue filed straight into "todo" as actionable rather than
        // folding it with "no playbook covers this" - Preemption's own rule 1
        // and rule 3 both walk a scan, not a bare row.
        var playbook = new EfHatchPlaybook
        {
            FromStatusId = status.Id,
            ToStatusId = doing.Id,
            Types = "",
            Shape = "any",
            Prompt = "do the thing",
            Model = "sonnet",
            Effort = "medium",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        db.Playbooks.Add(playbook);
        await db.SaveChangesAsync();

        return new Harness
        {
            ConnectionString = connectionString,
            Time = new FakeTimeProvider(Now),
            Caller = new StubCallerIdentity
            {
                Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
            },
            ProjectId = project.Id,
            StatusId = status.Id,
            DoingStatusId = doing.Id,
            PlaybookId = playbook.Id,
        };
    }

    /// <summary>Whoever the test says is calling: a person, or a key wearing one's clothes.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        /// <summary>Local mode's third lane: the person at the machine, or a runner that named itself. Null is every install with a wall.</summary>
        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    /// <summary>A key wearing a caller's clothes - what a dispatcher's requests arrive as.</summary>
    private static EfApiKey AKey() => new()
    {
        Name = "hatch",
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
    };

    private static (string? From, string? To) Payload(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from").GetString(), payload.GetProperty("to").GetString());
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static string? Conflict<T>(ActionResult<T> result) =>
        Sentence(Assert.IsType<ConflictObjectResult>(result.Result).Value);

    private static string? Conflict(IActionResult result) =>
        Sentence(Assert.IsType<ConflictObjectResult>(result).Value);

    private static string? Sentence(object? value) => value is ClaimRefusedDto r ? r.Error : value?.ToString();

    private static string ConflictReason<T>(ActionResult<T> result) =>
        Assert.IsType<ClaimRefusedDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value).Reason;

    private static string ConflictReason(IActionResult result) =>
        Assert.IsType<ClaimRefusedDto>(Assert.IsType<ConflictObjectResult>(result).Value).Reason;

    private static string? BadRequest<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString();

    private static string? BadRequest(IActionResult result) =>
        Assert.IsType<BadRequestObjectResult>(result).Value?.ToString();

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
