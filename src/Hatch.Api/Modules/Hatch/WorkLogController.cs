using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The work log read across issues rather than about one: what the nights cost,
/// and on what.
///
/// A controller of its own because it is the first read of the log that is not
/// about a single ticket - <see cref="IssueWorkLogController"/> sits at
/// <c>api/issues/{key}/work-log</c> and answers for one issue. The
/// leaderboard's reads live here together, so they parse a range and an ancestor
/// filter once between them.
/// </summary>
/// <remarks>
/// No <c>ICallerIdentity</c> and no <c>NotAKey</c>: these are reads, and reads in
/// this module are open to an administrator and to a <c>hatch</c> key alike. The
/// third cut the write is given is about who may report a meter reading, which
/// has nothing to say here.
///
/// There is no Claude credential anywhere in this path either. A leaderboard on
/// an installation with no subscription token is the whole leaderboard rather
/// than a reduced one, because the work log is Hatch's own record and owes
/// nothing to an outside API.
/// </remarks>
[ApiController]
[Route("api/work-log")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class WorkLogController(HatchContext db, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// How many buckets one answer will draw, past which the request is a scan
    /// rather than a graph. Hourly that is 41 days; daily, 2.7 years.
    /// </summary>
    public const int MaxBuckets = 1000;

    /// <summary>What a caller who named no range gets: enough nights to see a shape.</summary>
    private static readonly TimeSpan DefaultRange = TimeSpan.FromDays(14);

    /// <summary>
    /// The most rows one answer will list, past which the request is an export
    /// rather than a leaderboard. The totals cover the whole filter either way,
    /// so a capped answer still adds up honestly.
    /// </summary>
    public const int MaxSessions = 500;

    /// <summary>What a caller who named no limit gets: more than the table draws, and far less than the cap.</summary>
    private const int DefaultSessions = 100;

    /// <summary>
    /// Spend over time: what the work log recorded across a range, in equal
    /// buckets.
    /// </summary>
    /// <remarks>
    /// Every parameter is optional and every absence has an answer rather than a
    /// refusal. The range defaults to the fourteen days ending now; the bucket
    /// size is chosen from the length of the range and <em>named back in the
    /// answer</em>, so a client labels its axis from what the server did rather
    /// than from what it asked for.
    ///
    /// Two things that look like errors and are not: an installation where
    /// nothing has ever run answers a full run of zeroed buckets, because that
    /// is the ordinary state on the first day; and a range reaching back before
    /// the first logged session answers with what exists.
    ///
    /// The bounds arrive as strings and are parsed with
    /// <see cref="IssueMoment.TryParse"/> rather than model-bound as
    /// <c>DateTimeOffset?</c>, so a value written without an offset is read as
    /// UTC instead of in whatever zone the server happens to sit in - the rule
    /// the module already states for ready and due dates.
    /// </remarks>
    /// <param name="offsetMinutes">
    /// Minutes east of UTC, so local is UTC plus this. It aligns daily buckets to
    /// the reader's midnight; an overnight run split across UTC midnight is two
    /// half-nights nobody worked.
    /// </param>
    /// <param name="ancestorKey">
    /// One issue and everything beneath it, <b>that issue included</b> - which is
    /// deliberately not how the same parameter reads on
    /// <c>GET /api/issues</c>. A planning session run against an epic is
    /// money no child holds, and a graph that dropped it would disagree with the
    /// meter on the issue page.
    /// </param>
    /// <param name="projectId">
    /// Narrows to sessions whose issue is in any of these projects; repeat it to
    /// name several. None names every project. An id naming no project
    /// contributes nothing and is not a refusal. ANDed with
    /// <paramref name="ancestorKey"/> when both are given.
    /// </param>
    /// <param name="outcome">
    /// One of <see cref="ClaimOutcomes"/>, or <c>none</c> for sessions with no
    /// outcome; case-insensitive, and blank is absent. Narrows the buckets and
    /// the totals, ANDed with the other filters, but not the <c>first</c>/<c>last</c>
    /// bounds - read exactly as <see cref="GetSessions"/> states it. Absent
    /// reads every session.
    /// </param>
    [HttpGet("history")]
    public async Task<ActionResult<WorkLogHistoryDto>> GetHistory(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? bucket,
        [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? ancestorKey = null,
        [FromQuery] List<int>? projectId = null,
        [FromQuery] string? outcome = null,
        CancellationToken ct = default)
    {
        if (offsetMinutes is < -1440 or > 1440)
            return BadRequest($"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}");

        if (Range(from, to, out var start, out var end) is { } badRange) return badRange;

        var (outcomeFilter, outcomeRefusal) = Outcome(outcome);
        if (outcomeRefusal is not null) return outcomeRefusal;

        var trimmed = bucket?.Trim();
        WorkLogBucketSize size;
        if (string.IsNullOrEmpty(trimmed))
        {
            size = WorkLogRollup.ChooseBucketSize(start, end);
        }
        else if (string.Equals(trimmed, "hour", StringComparison.OrdinalIgnoreCase))
        {
            size = WorkLogBucketSize.Hour;
        }
        else if (string.Equals(trimmed, "day", StringComparison.OrdinalIgnoreCase))
        {
            size = WorkLogBucketSize.Day;
        }
        else
        {
            return BadRequest($"a bucket is hour or day - not \"{bucket}\"");
        }

        var window = WorkLogRollup.Align(start, end, size, offsetMinutes);

        // After the size is chosen, so an automatically-chosen daily bucket over
        // a decade is refused too - and before anything has touched the work
        // log, which is the reason the check is here rather than inside the fold.
        if (window.Buckets > MaxBuckets)
            return BadRequest(
                $"{window.Buckets} buckets is more than the {MaxBuckets} this answers in " +
                "- ask for daily buckets, or a shorter range");

        var (ancestorId, refusal) = await AncestorAsync(ancestorKey, ct);
        if (refusal is not null) return refusal;

        var projectIds = (projectId ?? []).Distinct().ToList();

        return await WorkLogRollup.SeriesAsync(db, window, size, ancestorId, projectIds, outcomeFilter, ct);
    }

    /// <summary>
    /// The sessions in a range, ranked - and what that range cost in total.
    /// </summary>
    /// <remarks>
    /// The ranking and the table are one read: <c>top</c> adds the heaviest
    /// sessions by tokens to the answer beside the table at <c>sort</c>, rather
    /// than the same read being asked twice with a different sort and cap, or
    /// two endpoints that could come to disagree about what a session is.
    ///
    /// The range is used <em>as given</em>. That is the one place this differs
    /// from <see cref="GetHistory"/>, which snaps outward onto the bucket grid
    /// it draws on; there is no grid here, and there is deliberately no
    /// <c>offsetMinutes</c> either - it exists next door to put a daily bucket
    /// on the reader's midnight, and this read has nothing to align.
    ///
    /// <c>totals</c> covers the whole filter and not the page that came back, so
    /// a capped table adds up honestly. A caller tells the two apart by
    /// comparing <c>totals.sessions</c> with the length of <c>sessions</c>.
    /// </remarks>
    /// <param name="ancestorKey">
    /// One issue and everything beneath it, <b>that issue included</b> - read
    /// exactly as <see cref="GetHistory"/> reads it, so the ranking, the table
    /// and the graph can never describe different populations.
    /// </param>
    /// <param name="sort">
    /// <c>tokens</c>, <c>cost</c>, <c>ended</c>, <c>requests</c> or
    /// <c>peakContext</c>, and every one of them descending - a row with neither
    /// of the last two sorts last rather than first. Ties break on
    /// <c>EndedAt</c> then id, so two reads of one filter come back in one
    /// order.
    /// </param>
    /// <param name="limit">How many rows to list, 1 to <see cref="MaxSessions"/>.</param>
    /// <param name="projectId">
    /// Narrows to sessions whose issue is in any of these projects; repeat it to
    /// name several. None names every project. An id naming no project
    /// contributes nothing and is not a refusal. ANDed with
    /// <paramref name="ancestorKey"/> when both are given.
    /// </param>
    /// <param name="outcome">
    /// One of <see cref="ClaimOutcomes"/>, or <c>none</c> for sessions with no
    /// outcome; case-insensitive, and blank is absent. Narrows the rows and the
    /// totals, ANDed with the other filters. Absent reads every session.
    /// </param>
    /// <param name="top">
    /// How many of the heaviest sessions to answer in <c>top</c>, 1 to
    /// <see cref="MaxSessions"/>. Always descending by tokens whatever
    /// <paramref name="sort"/> and <paramref name="limit"/> are, ties broken as
    /// <paramref name="sort"/>'s are, and narrowed by the same filters. Absent
    /// leaves <c>top</c> null.
    /// </param>
    [HttpGet("sessions")]
    public async Task<ActionResult<WorkLogSessionsDto>> GetSessions(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? ancestorKey = null,
        [FromQuery] string? sort = null,
        [FromQuery] int limit = DefaultSessions,
        [FromQuery] List<int>? projectId = null,
        [FromQuery] string? outcome = null,
        [FromQuery] int? top = null,
        CancellationToken ct = default)
    {
        if (Range(from, to, out var start, out var end) is { } badRange) return badRange;

        var (outcomeFilter, outcomeRefusal) = Outcome(outcome);
        if (outcomeRefusal is not null) return outcomeRefusal;

        var trimmed = sort?.Trim();
        WorkLogSort ranking;
        if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "tokens", StringComparison.OrdinalIgnoreCase))
        {
            // The headline figure, and so the default - AERIE-735 decision 2.
            ranking = WorkLogSort.Tokens;
        }
        else if (string.Equals(trimmed, "cost", StringComparison.OrdinalIgnoreCase))
        {
            ranking = WorkLogSort.Cost;
        }
        else if (string.Equals(trimmed, "ended", StringComparison.OrdinalIgnoreCase))
        {
            ranking = WorkLogSort.Ended;
        }
        else if (string.Equals(trimmed, "requests", StringComparison.OrdinalIgnoreCase))
        {
            ranking = WorkLogSort.Requests;
        }
        else if (string.Equals(trimmed, "peakcontext", StringComparison.OrdinalIgnoreCase))
        {
            ranking = WorkLogSort.PeakContext;
        }
        else
        {
            return BadRequest($"a sort is tokens, cost, ended, requests or peakContext - not \"{sort}\"");
        }

        // Interpolated from the constant, so the sentence and the cap cannot
        // drift apart.
        if (limit is < 1 or > MaxSessions)
            return BadRequest($"a limit is between 1 and {MaxSessions} - not {limit}");

        if (top is < 1 or > MaxSessions)
            return BadRequest($"a top is between 1 and {MaxSessions} - not {top}");

        var (ancestorId, refusal) = await AncestorAsync(ancestorKey, ct);
        if (refusal is not null) return refusal;

        var projectIds = (projectId ?? []).Distinct().ToList();

        return await WorkLogRollup.SessionsAsync(
            db, start, end, ancestorId, projectIds, ranking, limit, outcomeFilter, top, ct);
    }

    /// <summary>
    /// The sessions in a range, folded by the playbook they ran under: one row
    /// per distinct playbook, transition, issue type, model, effort, outcome,
    /// reason and model source.
    /// </summary>
    /// <remarks>
    /// The range is used as given, half-open, as <see cref="GetSessions"/> reads
    /// it. Every group in the window is answered - there is no sort and no
    /// limit here. Rows come back heaviest first (total tokens, descending),
    /// ties broken on the grouping fields, so two reads agree.
    ///
    /// Sessions an older runner wrote carry none of the grouping fields and fold
    /// into one row with every field null. Status names are the board's current
    /// ones, null where the stored id no longer names a column.
    /// </remarks>
    /// <param name="ancestorKey">
    /// One issue and everything beneath it, that issue included - read exactly
    /// as <see cref="GetHistory"/> reads it, so the graph and this fold can
    /// never describe different populations.
    /// </param>
    /// <param name="projectId">
    /// Narrows to these projects' issues, repeatable; every project when absent
    /// or empty. An id naming no project contributes nothing and is not a
    /// refusal. ANDed with <paramref name="ancestorKey"/> when both are given.
    /// </param>
    /// <param name="outcome">
    /// One of <see cref="ClaimOutcomes"/>, or <c>none</c> for sessions with no
    /// outcome; case-insensitive, and blank is absent. Narrows the sessions
    /// folded and the totals with them. Absent folds every session.
    /// </param>
    [HttpGet("by-playbook")]
    public async Task<ActionResult<WorkLogByPlaybookDto>> GetByPlaybook(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? ancestorKey = null,
        [FromQuery] List<int>? projectId = null,
        [FromQuery] string? outcome = null,
        CancellationToken ct = default)
    {
        if (Range(from, to, out var start, out var end) is { } badRange) return badRange;

        var (outcomeFilter, outcomeRefusal) = Outcome(outcome);
        if (outcomeRefusal is not null) return outcomeRefusal;

        var (ancestorId, refusal) = await AncestorAsync(ancestorKey, ct);
        if (refusal is not null) return refusal;

        var projectIds = (projectId ?? []).Distinct().ToList();

        return await WorkLogRollup.ByPlaybookAsync(db, start, end, ancestorId, projectIds, outcomeFilter, ct);
    }

    /// <summary>
    /// The outcome filter a read asked for: <c>(null, null)</c> is none given,
    /// <c>(value, null)</c> is the lowercase word to filter on, and
    /// <c>(null, refusal)</c> is a word the log does not use.
    /// </summary>
    /// <remarks>
    /// A typo is refused rather than answered as if it matched nothing, as an
    /// unknown <c>ancestorKey</c> is. <c>none</c> is a filter word for sessions
    /// with no outcome, not an outcome, so it sits beside the filter in the rollup and not in
    /// <see cref="ClaimOutcomes"/>.
    /// </remarks>
    private (string? Value, BadRequestObjectResult? Refusal) Outcome(string? outcome)
    {
        var trimmed = outcome?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return (null, null);

        var lowered = trimmed.ToLowerInvariant();
        if (lowered == WorkLogRollup.NoOutcome || ClaimOutcomes.IsValid(lowered)) return (lowered, null);

        return (null, BadRequest(
            $"an outcome is dropped, worked, preempted, recused, unservable, abandoned, unstarted, usage-limited or none - not \"{outcome}\""));
    }

    /// <summary>
    /// The range both reads take, or the sentence refusing it.
    /// </summary>
    /// <remarks>
    /// Shared rather than written twice, and that is the point of the two reads
    /// sitting on one controller: two copies of "the last fourteen days" is how
    /// a ranking, a table and a graph come to describe different populations.
    ///
    /// The order matters and is the order <see cref="GetHistory"/> has always
    /// refused in - <c>to</c>, then <c>from</c>, then the inversion - so a
    /// request that is wrong twice still comes back with the sentence it did
    /// before.
    /// </remarks>
    private BadRequestObjectResult? Range(
        string? from, string? to, out DateTimeOffset start, out DateTimeOffset end)
    {
        var sentence = RangeBounds.Resolve(from, to, time.GetUtcNow(), DefaultRange, out start, out end);
        return sentence is null ? null : BadRequest(sentence);
    }

    /// <summary>
    /// One issue and everything beneath it: <c>(null, null)</c> is no filter at
    /// all, and <c>(null, refusal)</c> is a key naming no issue.
    /// </summary>
    /// <remarks>
    /// A typo is refused rather than answered as if it matched nothing: a graph
    /// of zeroes and an empty leaderboard are both worse answers than a sentence
    /// is.
    /// </remarks>
    private async Task<(long? Id, BadRequestObjectResult? Refusal)> AncestorAsync(
        string? ancestorKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ancestorKey)) return (null, null);

        if (!IssueKey.TryParse(ancestorKey, out var projectKey, out var number))
            return (null, BadRequest($"there is no {ancestorKey}"));

        var id = await db.Issues.AsNoTracking().WithKey(projectKey, number)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);

        return id is null ? (null, BadRequest($"there is no {ancestorKey}")) : (id, null);
    }
}
