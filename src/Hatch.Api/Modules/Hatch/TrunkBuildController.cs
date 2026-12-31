using System.Linq.Expressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the build on the tip of a repository's trunk came to - see
/// <see cref="EfHatchTrunkBuild"/> for what a verdict is and why there is one
/// per repository per trunk.
///
/// A key may write one, for the reason it may write a branch's build check: the
/// caller is a runner, and a verdict only a person could enter would be one
/// nobody ever entered. Reading is open for the same reason the runner needs it
/// back: the poll asks for every stored verdict once a poll, to avoid reading a
/// trunk that has already concluded.
/// </summary>
[ApiController]
[Route("api/trunk-builds")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class TrunkBuildController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, TrunkBuildMessages? messages = null) : ControllerBase
{
    /// <summary>Every trunk verdict the board holds, ordered by canonical then trunk - what the poll reads once a poll.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TrunkBuildDto>>> GetTrunkBuilds(CancellationToken ct)
    {
        var rows = await db.TrunkBuilds.AsNoTracking()
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .OrderBy(t => t.Canonical).ThenBy(t => t.Trunk)
            .ToListAsync(ct);

        var winners = await ProjectRepositoryBinding.WinnersAsync(
            db, rows.Select(r => r.Canonical).Distinct().ToList(), ct);

        return rows.Select(t => TrunkBuildProjection.Project(
            t, winners.TryGetValue(t.Canonical, out var w) ? w.Key : null)).ToList();
    }

    /// <summary>
    /// Replaces the verdict for this repository's trunk, and says what it now
    /// holds. Takes the same validation <see cref="BuildCheckController.PutBuildCheck"/>
    /// does: canonicalisation, lengths, failing names required on <c>failed</c>,
    /// and a link stored only when it is absolute <c>http(s)</c>.
    /// </summary>
    /// <remarks>
    /// A verdict writes no event of its own - there is no issue to write one on -
    /// and no question: a failing trunk is a person's row in the attention panel
    /// (HA-95), not a stall a session can be asked about. What it does write is
    /// <see cref="EfHatchIssueEvent.TrunkFixChanged"/>, as actor <c>Hatch</c>, on
    /// the issue it lets go: on <c>passed</c>, so the next failure offers the
    /// button again, and on <c>failed</c> for a sha first heard after the named
    /// issue reached a terminal column. A merged fix stays named while the sha
    /// that follows it is still building. Every failing verdict adds its check
    /// names to <see cref="EfHatchTrunkBuild.OutageChecks"/>; a pass moves them to
    /// <see cref="EfHatchTrunkBuild.EndedChecks"/> with its sha and the time, which is what
    /// a branch that failed only as the trunk did is judged against.
    /// </remarks>
    [HttpPut]
    public async Task<ActionResult<TrunkBuildDto>> PutTrunkBuild(TrunkBuildRequest request, CancellationToken ct)
    {
        var remote = request.Remote?.Trim() ?? "";
        var (canonical, error) = RemoteIdentity.Canonical(remote);
        if (canonical is null) return BadRequest(error);
        if (remote.Length > EfHatchTrunkBuild.MaxRemoteLength || canonical.Length > EfHatchTrunkBuild.MaxRemoteLength)
            return BadRequest($"a remote is at most {EfHatchTrunkBuild.MaxRemoteLength} characters");

        var verdict = request.Verdict?.Trim() ?? "";
        if (!BuildVerdicts.All.Contains(verdict))
            return BadRequest($"a verdict is one of {string.Join(", ", BuildVerdicts.All)}");

        var trunk = request.Trunk?.Trim() ?? "";
        if (trunk.Length == 0) return BadRequest("a verdict names the trunk it is about");
        if (trunk.Length > EfHatchTrunkBuild.MaxRefLength)
            return BadRequest($"a trunk is at most {EfHatchTrunkBuild.MaxRefLength} characters");

        var sha = request.Sha?.Trim() ?? "";
        if (sha.Length == 0) return BadRequest("a verdict names the sha it is about");
        if (sha.Length > EfHatchTrunkBuild.MaxShaLength)
            return BadRequest($"a sha is at most {EfHatchTrunkBuild.MaxShaLength} characters");

        // Failing checks on a verdict that is not failed or pending are ignored
        // rather than refused - the same rule the branch's build check takes.
        List<FailingCheckDto> failing = [];
        if (verdict is BuildVerdicts.Failed or BuildVerdicts.Pending)
        {
            var named = request.Failing ?? [];
            if (named.Count > EfHatchTrunkBuild.MaxFailing)
                return BadRequest($"a verdict names at most {EfHatchTrunkBuild.MaxFailing} failing checks");
            if (named.Any(f => f is null))
                return BadRequest("a failed verdict names the checks that failed");
            if (verdict == BuildVerdicts.Failed && named.Count == 0)
                return BadRequest("a failed verdict names the checks that failed");
            if (named.Any(f => (f.Name?.Trim() ?? "").Length is 0 or > EfHatchTrunkBuild.MaxCheckNameLength
                    || f.Name!.Contains('\n') || f.Name.Contains('\r')))
                return BadRequest($"a check's name is 1 to {EfHatchTrunkBuild.MaxCheckNameLength} characters with no line break in it");
            if (named.Any(f => f.Url is { Length: > EfHatchTrunkBuild.MaxCheckUrlLength }))
                return BadRequest($"a check's url is at most {EfHatchTrunkBuild.MaxCheckUrlLength} characters");

            failing = Failing(named);
        }

        var runner = request.Runner?.Trim() ?? "";
        if (runner.Length == 0) return BadRequest("a verdict names the runner that took it");
        if (runner.Length > ClaimRequest.MaxRunnerLength)
            return BadRequest($"a runner is at most {ClaimRequest.MaxRunnerLength} characters");

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        var row = await db.TrunkBuilds
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Include(t => t.FixIssue).ThenInclude(i => i!.Status)
            .FirstOrDefaultAsync(t => t.Canonical == canonical && t.Trunk == trunk, ct);

        // A row only a project outside the caller's scope binds reads as missing
        // above. Storing one would collide with it on the unique index, and the
        // failure would say the repository exists - so answer as a fresh row
        // does and store nothing.
        long? hiddenId = null;
        if (row is null)
            hiddenId = await db.TrunkBuilds.IgnoreQueryFilters()
                .Where(f => f.Canonical == canonical && f.Trunk == trunk)
                .Select(f => (long?)f.Id).FirstOrDefaultAsync(ct);

        var sameSha = row is not null && row.Sha == sha;

        if (row is null)
        {
            row = new EfHatchTrunkBuild
            {
                Id = hiddenId ?? 0,
                Remote = remote,
                Canonical = canonical,
                Trunk = trunk,
                Sha = sha,
                ShaSince = now,
                Verdict = verdict,
                CheckedAt = now,
                Runner = runner,
                CheckedBy = actor,
            };
            if (hiddenId is null) db.TrunkBuilds.Add(row);
        }

        if (!sameSha)
        {
            row.ShaSince = now;
            row.RerunCount = 0;
        }

        row.Remote = remote;
        row.Sha = sha;
        row.Verdict = verdict;
        row.Failing = EfHatchBuildCheck.WriteFailing(failing);
        row.CheckedAt = now;
        row.Runner = runner;
        row.CheckedBy = actor;

        // Every check that fails while the outage lasts, across shas. A pending
        // verdict with no failed check says nothing, so the outage stands as it was.
        if (TrunkBuildFailing.Is(verdict, row.Failing))
            row.OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(
                EfHatchTrunkBuild.ReadOutageChecks(row.OutageChecks).Concat(failing.Select(f => f.Name)));

        if (verdict == BuildVerdicts.Passed)
        {
            // The outage is over: the next failure offers the button again. What it
            // failed is kept, with the sha that passed and when, so a branch that failed
            // only as the trunk did can be judged; a pass with no outage keeps what was.
            var ended = EfHatchTrunkBuild.ReadOutageChecks(row.OutageChecks);
            if (ended.Count > 0)
            {
                row.EndedChecks = EfHatchTrunkBuild.WriteOutageChecks(ended);
                row.EndedSha = sha;
                row.EndedAt = now;
            }

            row.OutageChecks = null;
            row.ElectionClosed = false;
            TrunkFixes.LetGo(db, row, TrunkFixReasons.Passed, TrunkFixes.HatchActor, now);
            row.RerunCount = 0;
        }
        else if (verdict == BuildVerdicts.Failed
                 && row.FixIssue is { Status.IsTerminal: true, ClosedAt: { } closedAt }
                 && row.ShaSince > closedAt)
        {
            // The fix shipped before this sha was first heard, and the sha fails
            // all the same: that fix was not the one for this failure.
            TrunkFixes.LetGo(db, row, TrunkFixReasons.ClosedBeforeSha, TrunkFixes.HatchActor, now);
        }

        if (request.Reran) row.RerunCount++;

        // The rooms hear of it in the same save as the verdict. A hidden row
        // stores nothing, so it says nothing either.
        if (hiddenId is null && messages is not null) await messages.SaidAsync(row, ct);

        await db.SaveChangesAsync(ct);

        // That lookup ignores the scope, so it would name the hidden project.
        var winner = hiddenId is null ? await ProjectRepositoryBinding.WinnerAsync(db, canonical, ct) : null;
        return TrunkBuildProjection.Project(row, winner?.Key);
    }

    /// <summary>The names, trimmed, deduplicated and sorted, each with its link only where it is a web address a page may draw.</summary>
    private static List<FailingCheckDto> Failing(IReadOnlyList<FailingCheckDto>? failing) =>
        (failing ?? [])
            .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Name))
            .Select(f => new FailingCheckDto(f.Name.Trim(), SafeUrl(f.Url)))
            .GroupBy(f => f.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A key writes these and the panel draws them as links, so a value that is
    /// not an absolute http or https address is stored as nothing rather than as
    /// something a browser would run.
    /// </summary>
    private static string? SafeUrl(string? url)
    {
        var trimmed = url?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > EfHatchTrunkBuild.MaxCheckUrlLength) return null;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
               && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            ? trimmed
            : null;
    }
}

/// <summary>
/// When a trunk counts as failing: the verdict is failed, or it is still pending
/// but a check has already failed. Written once, for the query and for memory, so
/// the attention panel and the chat message cannot disagree about it.
/// </summary>
public static class TrunkBuildFailing
{
    /// <summary>The rule as a query.</summary>
    public static readonly Expression<Func<EfHatchTrunkBuild, bool>> Where = t =>
        t.Verdict == BuildVerdicts.Failed || (t.Verdict == BuildVerdicts.Pending && t.Failing != null);

    /// <summary>The same rule for a verdict and failing column already in memory.</summary>
    public static bool Is(string verdict, string? failing) =>
        verdict == BuildVerdicts.Failed || (verdict == BuildVerdicts.Pending && failing != null);
}

/// <summary>
/// The stored trunk verdict, as a client reads it. The fix issue and its project
/// must be loaded; <c>bugIssueKey</c> answers the same key as <c>fixIssueKey</c>,
/// for a runner built before the rename.
/// </summary>
public static class TrunkBuildProjection
{
    public static TrunkBuildDto Project(EfHatchTrunkBuild t, string? projectKey) => new(
        t.Id, t.Remote, t.Canonical, t.Trunk, t.Sha, t.ShaSince, t.Verdict,
        EfHatchBuildCheck.ReadFailing(t.Failing), t.CheckedAt, t.Runner, t.CheckedBy,
        TrunkOutages.FixKey(t),
        projectKey, t.RerunCount,
        TrunkOutages.FixKey(t),
        t.OutageChecks is null ? null : EfHatchTrunkBuild.ReadOutageChecks(t.OutageChecks),
        t.FailingSince);
}
