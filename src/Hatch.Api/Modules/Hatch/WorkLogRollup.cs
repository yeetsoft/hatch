using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a subtree has cost: the work log, added up through the hierarchy.
///
/// Its own file rather than a method on <see cref="Rollup"/>, and the reason is
/// that the rule is the opposite one. A status rollup counts <em>leaves</em>,
/// because a parent sitting in review whose tasks are all in todo has not done
/// the tasks' work and counting its own column would be counting it twice.
/// Spend is not like that: a session run against an epic is money no child
/// holds, so the total is plain addition - this issue's own entries plus every
/// descendant's, at any depth.
///
/// Two rules that look alike and are not is exactly the kind of thing that gets
/// quietly unified by a later refactor, so they sit in two files and each says
/// why.
///
/// The same rows fold two more ways here - along a time axis instead of the
/// hierarchy, for the leaderboard's graph, and ranked rather than added, for its
/// table - and all three share their row projection and their arithmetic on
/// purpose: a bucket's headline figure, a ranked range's and an epic's are one
/// piece of code and cannot come to mean different things. A fourth, by the
/// playbook a session ran under, groups rather than buckets and adds up the same
/// way.
/// </summary>
public static class WorkLogRollup
{
    /// <summary>camelCase, matching the wire - the same options the model breakdown column is written with.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// What goes in <see cref="EfHatchWorkLogEntry.Reads"/>, or null when nothing
    /// was posted.
    /// </summary>
    /// <remarks>
    /// Both caps are enforced here, clipped rather than refused, the way a long
    /// summary is: heaviest first (count descending, then path ascending so two
    /// writes of the same reads store the same bytes), at most
    /// <see cref="EfHatchWorkLogEntry.MaxReads"/> of them, each path cut to
    /// <see cref="EfHatchWorkLogEntry.MaxReadPathLength"/>. Here rather than on
    /// the controller because the leaderboard folds read the same column and must
    /// agree with the write path about what it means.
    /// </remarks>
    internal static string? WriteReads(IReadOnlyList<WorkLogReadDto> reads)
    {
        var kept = reads
            .Where(r => !string.IsNullOrEmpty(r.Path))
            .OrderByDescending(r => r.Count)
            .ThenBy(r => r.Path, StringComparer.Ordinal)
            .Take(EfHatchWorkLogEntry.MaxReads)
            .Select(r => new WorkLogReadDto(
                r.Path.Length > EfHatchWorkLogEntry.MaxReadPathLength
                    ? r.Path[..EfHatchWorkLogEntry.MaxReadPathLength]
                    : r.Path,
                r.Count))
            .ToList();

        return kept.Count > 0 ? JsonSerializer.Serialize(kept, Json) : null;
    }

    /// <summary>
    /// The stored reads, or nothing at all. A column that will not parse reads as
    /// empty rather than throwing the whole log away, as the model breakdown does.
    /// </summary>
    internal static IReadOnlyList<WorkLogReadDto> ReadReads(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<WorkLogReadDto>>(stored, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// One issue's totals, with or without everything beneath it.
    /// </summary>
    /// <remarks>
    /// "Below this issue" is <see cref="Rollup.DescendantIdsAsync"/>, called and
    /// not redefined: two definitions of descendant is the divergence nobody
    /// notices until a filter and a meter disagree about the same epic.
    ///
    /// One aggregate query over <c>IssueId IN (self ∪ descendants)</c>, so a
    /// deep epic costs one round trip rather than one per story. An issue with
    /// nothing beneath it and nothing on it totals zero rather than erroring -
    /// which is most issues, most of the time.
    /// </remarks>
    public static async Task<WorkLogTotalsDto> TotalsAsync(
        HatchContext db, long issueId, bool includeDescendants, CancellationToken ct)
    {
        var ids = await ScopeAsync(db, issueId, includeDescendants, ct);

        return Fold(await Project(db.WorkLog.Where(w => ids.Contains(w.IssueId))).ToListAsync(ct));
    }

    /// <summary>
    /// Spend over time: an unbroken oldest-first run of equal buckets spanning
    /// an aligned window, optionally narrowed to one issue and everything
    /// beneath it.
    /// </summary>
    /// <remarks>
    /// The window comes in already aligned, from <see cref="Align"/>, because the
    /// endpoint has to know how many buckets it is asking for before it agrees to
    /// scan anything.
    ///
    /// A session belongs to the bucket its <c>EndedAt</c> falls in - the instant
    /// the spend was known, and already the column the issue page orders by - so
    /// it is counted exactly once and the buckets sum to
    /// <see cref="WorkLogHistoryDto.Totals"/> by construction rather than by a
    /// check. An empty bucket is a zero and never an omission: an hour in which
    /// nothing ran cost nothing, which is a measurement.
    ///
    /// One summed read, which answers a row per bucket that holds a session -
    /// never a row per session - plus two single-row reads for the bounds, which
    /// deliberately ignore the range, so a page can tell "nothing has ever run"
    /// from "nothing ran in the range you asked for". The database does the
    /// adding (see <see cref="WorkLogSums"/>); this fills the empty buckets in
    /// with a zero and adds the buckets into the headline, which is exact for
    /// every field in it. <see cref="SeriesFoldedAsync"/> is the same answer
    /// folded in memory, kept as what the database is checked against.
    /// </remarks>
    /// <param name="projectIds">
    /// Narrows to sessions whose issue is in any of these projects; null or
    /// empty is no filter. Composes with <paramref name="ancestorId"/> by
    /// intersection, and narrows the totals, the buckets and the
    /// <c>first</c>/<c>last</c> bounds alike.
    /// </param>
    /// <param name="outcome">
    /// Narrows to sessions that ended this way, or to those with no outcome
    /// when it is <see cref="NoOutcome"/>; null is no filter. It narrows the
    /// buckets and the totals but not the <c>first</c>/<c>last</c> bounds,
    /// which describe the log and ignore the range - read exactly as
    /// <see cref="SessionsAsync"/> states it.
    /// </param>
    public static async Task<WorkLogHistoryDto> SeriesAsync(
        HatchContext db,
        WorkLogWindow window,
        WorkLogBucketSize bucket,
        long? ancestorId,
        IReadOnlyList<int>? projectIds,
        string? outcome,
        CancellationToken ct)
    {
        var to = window.From + window.Length * window.Buckets;

        // Null is no IssueId filter at all - the whole log, which is the
        // ordinary case here and never the case in TotalsAsync. Resolved once
        // and shared with the bound reads below, so an ancestor costs one tree
        // walk rather than three.
        var scope = ancestorId is { } id ? await ScopeAsync(db, id, includeDescendants: true, ct) : null;

        // The range filter is what guarantees every bucket index lands inside.
        var byBucket = await WorkLogSums.ByBucketAsync(
            ByOutcome(Scoped(db, scope, projectIds), outcome)
                .AsNoTracking()
                .Where(w => w.EndedAt >= window.From && w.EndedAt < to),
            window.From,
            window.Length,
            ct);

        var buckets = new List<WorkLogBucketDto>((int)window.Buckets);
        for (var i = 0; i < window.Buckets; i++)
        {
            var start = window.From + window.Length * i;
            buckets.Add(new WorkLogBucketDto(
                start,
                start + window.Length,
                byBucket.GetValueOrDefault(i) ?? WorkLogSums.None));
        }

        return new WorkLogHistoryDto(
            window.From,
            to,
            Name(bucket),
            WorkLogSums.Add(byBucket.Values),
            await FirstEndedAsync(db, scope, projectIds, ascending: true, ct),
            await FirstEndedAsync(db, scope, projectIds, ascending: false, ct),
            buckets);
    }

    /// <summary>
    /// <see cref="SeriesAsync"/>, folded in memory: every session in the range
    /// is read and added up here. The answer it must agree with to the digit,
    /// and what the database's is checked against on a real Postgres.
    /// </summary>
    internal static async Task<WorkLogHistoryDto> SeriesFoldedAsync(
        HatchContext db,
        WorkLogWindow window,
        WorkLogBucketSize bucket,
        long? ancestorId,
        IReadOnlyList<int>? projectIds,
        string? outcome,
        CancellationToken ct)
    {
        var to = window.From + window.Length * window.Buckets;

        // Null is no IssueId filter at all - the whole log, which is the
        // ordinary case here and never the case in TotalsAsync. Resolved once
        // and shared with the bound reads below, so an ancestor costs one tree
        // walk rather than three.
        var scope = ancestorId is { } id ? await ScopeAsync(db, id, includeDescendants: true, ct) : null;

        var rows = await Project(ByOutcome(Scoped(db, scope, projectIds), outcome)
                .Where(w => w.EndedAt >= window.From && w.EndedAt < to))
            .ToListAsync(ct);

        var byBucket = rows
            // The range filter above is what guarantees this index lands inside.
            .GroupBy(r => (int)((r.EndedAt - window.From).Ticks / window.Length.Ticks))
            .ToDictionary(g => g.Key, g => g.ToList());

        var buckets = new List<WorkLogBucketDto>((int)window.Buckets);
        for (var i = 0; i < window.Buckets; i++)
        {
            var start = window.From + window.Length * i;
            buckets.Add(new WorkLogBucketDto(
                start,
                start + window.Length,
                Fold(byBucket.GetValueOrDefault(i) ?? NoRows)));
        }

        return new WorkLogHistoryDto(
            window.From,
            to,
            Name(bucket),
            Fold(rows),
            await FirstEndedAsync(db, scope, projectIds, ascending: true, ct),
            await FirstEndedAsync(db, scope, projectIds, ascending: false, ct),
            buckets);
    }

    /// <summary>
    /// The sessions in a range, ranked - with the range's own totals, which
    /// cover every row the filter holds rather than the ones that came back.
    /// </summary>
    /// <remarks>
    /// The range is used as given. There is no grid to align to on this read,
    /// which is the one way it differs from <see cref="SeriesAsync"/>; a session
    /// is in it when <c>from &lt;= EndedAt &lt; to</c>, the same half-open rule,
    /// so a session on a boundary lands the same way in the table and in the
    /// graph.
    ///
    /// The totals cover every row in the filter and are worked out <em>before</em>
    /// the cap. That is what makes a capped table's total honest: a hundred rows
    /// drawn under a total of five hundred sessions is a cap, and the page says
    /// so, but the number itself is never a sample.
    ///
    /// Four reads, and none returns a row per session in the range: the totals
    /// (one row, summed by the database), the page (already sorted and cut to
    /// <paramref name="limit"/>), the top reads (see below) and the two bounds.
    /// A <paramref name="top"/> adds one more, the heaviest sessions by tokens -
    /// its own read in every sort, so the totals, the top reads and the bounds
    /// are still worked out once.
    /// The page's order is the one <see cref="SessionsFoldedAsync"/> sorts by,
    /// which stays as the in-memory answer it is checked against: the sort
    /// column descending with a row that has none last, then <c>EndedAt</c>
    /// descending, then id descending.
    ///
    /// The top reads are folded by Postgres - the entries' <c>Reads</c> lists
    /// are unnested and summed there, see <see cref="WorkLogSums.TopReadsAsync"/>
    /// - and so the long 27-column row, and the column of reads with it, is never
    /// read for the whole range. The in-memory provider has no jsonb, so there
    /// the <c>Reads</c> column alone is read and folded by
    /// <see cref="FoldReads"/>.
    /// </remarks>
    /// <param name="projectIds">
    /// Narrows to sessions whose issue is in any of these projects; null or
    /// empty is no filter. Composes with <paramref name="ancestorId"/> by
    /// intersection, and narrows the totals and the <c>first</c>/<c>last</c>
    /// bounds alike.
    /// </param>
    /// <param name="outcome">
    /// Narrows to sessions that ended this way, or to those with no outcome
    /// when it is <see cref="NoOutcome"/>; null is no filter. It narrows the
    /// rows and the totals but not the <c>first</c>/<c>last</c> bounds, which
    /// describe the log and ignore the range.
    /// </param>
    /// <param name="top">
    /// How many of the heaviest sessions by total tokens to answer in
    /// <see cref="WorkLogSessionsDto.Top"/>, whatever <paramref name="sort"/> is;
    /// null leaves it null. Ties break as the page's do.
    /// </param>
    public static async Task<WorkLogSessionsDto> SessionsAsync(
        HatchContext db,
        DateTimeOffset from,
        DateTimeOffset to,
        long? ancestorId,
        IReadOnlyList<int>? projectIds,
        WorkLogSort sort,
        int limit,
        string? outcome,
        int? top,
        CancellationToken ct)
    {
        // One tree walk, shared with the two bound reads below - as SeriesAsync
        // does it.
        var scope = ancestorId is { } id ? await ScopeAsync(db, id, includeDescendants: true, ct) : null;

        var entries = ByOutcome(Scoped(db, scope, projectIds), outcome)
            .AsNoTracking()
            .Where(w => w.EndedAt >= from && w.EndedAt < to);

        var totals = await WorkLogSums.TotalsAsync(entries, ct);

        // The sort column descending, a row without one last: -1 is below any
        // real value, as it is in SessionsFoldedAsync.
        var ranked = sort switch
        {
            WorkLogSort.Cost => entries.OrderByDescending(w => w.CostUsd ?? -1m),
            WorkLogSort.Ended => entries.OrderByDescending(w => w.EndedAt),
            WorkLogSort.Requests => entries.OrderByDescending(w => w.Requests ?? -1),
            WorkLogSort.PeakContext => entries.OrderByDescending(w => w.PeakContextTokens ?? -1),
            _ => entries.OrderByDescending(w =>
                w.InputTokens + w.OutputTokens + w.CacheCreationTokens + w.CacheReadTokens),
        };

        var page = await AsRows(ranked
            // Every sort is descending, and both tiebreaks are too - so two
            // reads of one filter come back in one order.
            .ThenByDescending(w => w.EndedAt)
            .ThenByDescending(w => w.Id)
            .Take(limit))
            .ToListAsync(ct);

        // Asked for, the top is its own read in every sort - the headline
        // descending, whatever the table is sorted by - so the page never ranks
        // a capped sample. Same order, same shape as a tokens page.
        var topRows = top is { } n
            ? await AsRows(entries
                .OrderByDescending(w =>
                    w.InputTokens + w.OutputTokens + w.CacheCreationTokens + w.CacheReadTokens)
                .ThenByDescending(w => w.EndedAt)
                .ThenByDescending(w => w.Id)
                .Take(n))
                .ToListAsync(ct)
            : null;

        var topReads = db.Database.IsNpgsql()
            ? await WorkLogSums.TopReadsAsync(db, entries, ct)
            : FoldReads(await entries.Select(w => w.Reads).ToListAsync(ct));

        return new WorkLogSessionsDto(
            from,
            to,
            Name(sort),
            totals,
            await FirstEndedAsync(db, scope, projectIds, ascending: true, ct),
            await FirstEndedAsync(db, scope, projectIds, ascending: false, ct),
            page.ConvertAll(Dto),
            topReads,
            topRows?.ConvertAll(Dto));
    }

    /// <summary>
    /// A page of sessions as the rows the table draws: the same columns for the
    /// table and for the top, and no <c>Reads</c> - the top reads are their own
    /// read.
    /// </summary>
    private static IQueryable<SessionRow> AsRows(IQueryable<EfHatchWorkLogEntry> page) =>
        page.Select(w => new SessionRow(
            w.Id,
            w.SessionId,
            w.Issue!.Project!.Key,
            w.Issue!.Number,
            w.Issue!.Title,
            w.StartedAt,
            w.EndedAt,
            w.DurationMs,
            w.Title,
            w.Described,
            w.IsError,
            w.Turns,
            w.CostUsd,
            w.InputTokens,
            w.OutputTokens,
            w.CacheCreationTokens,
            w.CacheReadTokens,
            w.Requests,
            w.PeakContextTokens,
            w.PromptChars,
            w.Agent,
            w.DispatchModel,
            w.ModelPlacement,
            w.ModelDigest,
            null,
            w.Outcome,
            w.Reason));

    /// <summary>
    /// <see cref="SessionsAsync"/>, folded in memory: every session in the range
    /// is read with all its columns, then sorted, cut, summed and its reads
    /// folded here. The answer the database's must agree with, ties and all, and
    /// what it is checked against on a real Postgres.
    /// </summary>
    internal static async Task<WorkLogSessionsDto> SessionsFoldedAsync(
        HatchContext db,
        DateTimeOffset from,
        DateTimeOffset to,
        long? ancestorId,
        IReadOnlyList<int>? projectIds,
        WorkLogSort sort,
        int limit,
        string? outcome,
        int? top,
        CancellationToken ct)
    {
        // One tree walk, shared with the two bound reads below - as SeriesAsync
        // does it.
        var scope = ancestorId is { } id ? await ScopeAsync(db, id, includeDescendants: true, ct) : null;

        var rows = await ByOutcome(Scoped(db, scope, projectIds), outcome)
            .AsNoTracking()
            .Where(w => w.EndedAt >= from && w.EndedAt < to)
            .Select(w => new SessionRow(
                w.Id,
                w.SessionId,
                w.Issue!.Project!.Key,
                w.Issue!.Number,
                w.Issue!.Title,
                w.StartedAt,
                w.EndedAt,
                w.DurationMs,
                w.Title,
                w.Described,
                w.IsError,
                w.Turns,
                w.CostUsd,
                w.InputTokens,
                w.OutputTokens,
                w.CacheCreationTokens,
                w.CacheReadTokens,
                w.Requests,
                w.PeakContextTokens,
                w.PromptChars,
                w.Agent,
                w.DispatchModel,
                w.ModelPlacement,
                w.ModelDigest,
                w.Reads,
                w.Outcome,
                w.Reason))
            .ToListAsync(ct);

        var ranked = sort switch
        {
            WorkLogSort.Cost => rows.OrderByDescending(r => r.CostUsd ?? -1m),
            WorkLogSort.Ended => rows.OrderByDescending(r => r.EndedAt),
            WorkLogSort.Requests => rows.OrderByDescending(r => r.Requests ?? -1),
            WorkLogSort.PeakContext => rows.OrderByDescending(r => r.PeakContextTokens ?? -1),
            _ => rows.OrderByDescending(Tokens),
        };

        var ordered = ranked
            // Every sort is descending, and both tiebreaks are too - so two
            // reads of one filter come back in one order.
            .ThenByDescending(r => r.EndedAt)
            .ThenByDescending(r => r.Id)
            .Take(limit)
            .Select(Dto)
            .ToList();

        return new WorkLogSessionsDto(
            from,
            to,
            Name(sort),
            Fold(rows.ConvertAll(Meter)),
            await FirstEndedAsync(db, scope, projectIds, ascending: true, ct),
            await FirstEndedAsync(db, scope, projectIds, ascending: false, ct),
            ordered,
            FoldReads(rows.Select(r => r.Reads)),
            top is { } n
                ? rows.OrderByDescending(Tokens)
                    .ThenByDescending(r => r.EndedAt)
                    .ThenByDescending(r => r.Id)
                    .Take(n)
                    .Select(Dto)
                    .ToList()
                : null);
    }

    /// <summary>
    /// The sessions in a range, folded by the playbook they ran under - one row
    /// per distinct playbook, transition, issue type, model, effort, outcome and
    /// reason.
    /// </summary>
    /// <remarks>
    /// The range is used as given and is half-open, the same rule
    /// <see cref="SessionsAsync"/> states. <paramref name="projectIds"/> narrows
    /// to these projects' issues, null or empty is no filter; an id that
    /// matches none answers no rows rather than a refusal, the convention the
    /// issue search already uses.
    ///
    /// The status names are the board's <em>current</em> ones, looked up by the
    /// stored id. The label never re-reads the playbook, so a deleted or
    /// reworded playbook leaves its sessions labelled by the transition they
    /// ran - and a column since deleted is a null name beside an id that stays.
    ///
    /// <paramref name="outcome"/> narrows the sessions folded, and the totals
    /// with them, as <see cref="SessionsAsync"/> states it.
    ///
    /// This one stays a fold in C# over its range, and it is not an oversight.
    /// The medians in each row need every value of the group, which no sum
    /// answers, and it is asked for under one filter, so its rows are the range
    /// narrowed once rather than the log. The leaderboard's other two reads are
    /// summed by the database.
    /// </remarks>
    /// <param name="ancestorId">
    /// One issue and everything beneath it, that issue included - resolved and
    /// scoped exactly as <see cref="SeriesAsync"/> and <see cref="SessionsAsync"/>
    /// read it, so the graph, the table and this fold can never describe
    /// different populations. Null is no filter.
    /// </param>
    public static async Task<WorkLogByPlaybookDto> ByPlaybookAsync(
        HatchContext db, DateTimeOffset from, DateTimeOffset to, long? ancestorId,
        IReadOnlyList<int>? projectIds, string? outcome, CancellationToken ct)
    {
        var scope = ancestorId is { } id ? await ScopeAsync(db, id, includeDescendants: true, ct) : null;

        var entries = ByOutcome(Scoped(db, scope, projectIds), outcome).AsNoTracking()
            .Where(w => w.EndedAt >= from && w.EndedAt < to);

        var rows = await entries
            .Select(w => new ByPlaybookRow(
                w.PlaybookKey,
                w.PlaybookFromStatusId,
                w.PlaybookToStatusId,
                w.IssueType,
                w.PlaybookModel,
                w.PlaybookEffort,
                w.Outcome,
                w.Reason,
                w.IsError,
                w.Described,
                w.Turns,
                w.InputTokens,
                w.OutputTokens,
                w.CacheCreationTokens,
                w.CacheReadTokens,
                w.CostUsd,
                w.PeakContextTokens,
                w.PromptChars,
                w.Reads,
                w.ModelFrom))
            .ToListAsync(ct);

        var names = (await db.Statuses.AsNoTracking().ToListAsync(ct)).ToDictionary(s => s.Id, s => s.Name);

        return new WorkLogByPlaybookDto(
            from,
            to,
            FoldByPlaybook(rows)
                .Select(r => r with
                {
                    FromStatusName = r.FromStatusId is { } f ? names.GetValueOrDefault(f) : null,
                    ToStatusName = r.ToStatusId is { } t ? names.GetValueOrDefault(t) : null,
                })
                .ToList(),
            FoldReads(rows.Select(r => r.Reads)));
    }

    /// <summary>
    /// The requested range, floored onto the bucket grid and counted - without
    /// touching the work log, because the count is what decides whether the log
    /// is scanned at all.
    /// </summary>
    /// <remarks>
    /// The grid is <c>k * Length - shift</c>, where the shift is
    /// <paramref name="offsetMinutes"/> for a daily bucket and zero for an
    /// hourly one. Hourly ignores the offset deliberately: every whole-hour zone
    /// lands on the same grid anyway, and a half-hour zone gets a label half an
    /// hour off rather than a wrong answer about which hour a session ran in.
    ///
    /// A day is 24 hours exactly. <paramref name="offsetMinutes"/> is a fixed
    /// offset and not a zone, so there is no DST seam to reason about - the same
    /// simplification <c>Dispatch.DayNumber</c> makes, for the same
    /// reason.
    ///
    /// <c>from == to</c> is one bucket rather than none, which is what keeps an
    /// empty range from answering with nothing at all.
    /// </remarks>
    public static WorkLogWindow Align(
        DateTimeOffset from, DateTimeOffset to, WorkLogBucketSize bucket, int offsetMinutes)
    {
        var length = bucket == WorkLogBucketSize.Day ? TimeSpan.FromHours(24) : TimeSpan.FromHours(1);
        var shift = bucket == WorkLogBucketSize.Day ? offsetMinutes * TimeSpan.TicksPerMinute : 0L;

        // Floored rather than divided: C# truncates toward zero, which would put
        // an instant before the epoch in the bucket above the one it belongs to.
        var start = FloorDiv(from.UtcTicks + shift, length.Ticks) * length.Ticks - shift;

        // How many whole buckets reach `to`, rounded up - so the far end is the
        // grid boundary at or after it, and the requested range is snapped
        // outward on both sides. Computed in ticks, so a decade of hourly
        // buckets is a large number rather than an overflow.
        var buckets = Math.Max(1, FloorDiv(to.UtcTicks - start + length.Ticks - 1, length.Ticks));

        return new WorkLogWindow(new DateTimeOffset(start, TimeSpan.Zero), buckets, length);
    }

    /// <summary>The range up to which a bucket size chosen rather than named is hourly.</summary>
    private static readonly TimeSpan HourlyUpTo = TimeSpan.FromHours(48);

    /// <summary>
    /// The bucket size a range earns when nobody named one: hourly up to
    /// <see cref="HourlyUpTo"/>, daily past it - decided from the range as
    /// requested rather than as snapped, so the choice is a function of what
    /// the caller typed. Shared between <see cref="WorkLogController.GetHistory"/>,
    /// which falls back to it only when its own <c>bucket</c> parameter is
    /// absent, and <see cref="ReportsController.GetConsumption"/>, which has no
    /// such parameter and always calls it.
    /// </summary>
    public static WorkLogBucketSize ChooseBucketSize(DateTimeOffset start, DateTimeOffset end) =>
        end - start <= HourlyUpTo ? WorkLogBucketSize.Hour : WorkLogBucketSize.Day;

    /// <summary>The wire form of a bucket size, which is its lowercase name.</summary>
    public static string Name(WorkLogBucketSize bucket) => bucket == WorkLogBucketSize.Day ? "day" : "hour";

    /// <summary>The wire form of a sort, which is its lowercase name.</summary>
    public static string Name(WorkLogSort sort) => sort switch
    {
        WorkLogSort.Cost => "cost",
        WorkLogSort.Ended => "ended",
        WorkLogSort.Requests => "requests",
        WorkLogSort.PeakContext => "peakContext",
        _ => "tokens",
    };

    // ---- The pieces both folds are made of ----

    /// <summary>
    /// The issue ids a total covers: itself, and everything beneath it when
    /// asked.
    /// </summary>
    private static async Task<List<long>> ScopeAsync(
        HatchContext db, long issueId, bool includeDescendants, CancellationToken ct)
    {
        var ids = new List<long> { issueId };
        if (includeDescendants) ids.AddRange(await Rollup.DescendantIdsAsync(db, issueId, ct));
        return ids;
    }

    /// <summary>
    /// One session, as either fold reads it. <c>EndedAt</c> is here for the
    /// series and is ignored by <see cref="TotalsAsync"/>.
    /// </summary>
    private readonly record struct Row(
        DateTimeOffset EndedAt,
        bool IsError,
        long InputTokens,
        long OutputTokens,
        long CacheCreationTokens,
        long CacheReadTokens,
        decimal? CostUsd,
        long DurationMs);

    /// <summary>Shared, because an empty bucket is the common case and each one would otherwise allocate a list to say so.</summary>
    private static readonly List<Row> NoRows = [];

    /// <summary>
    /// One session as the leaderboard reads it: everything <see cref="Row"/>
    /// carries, plus what a table draws and a fold has no use for.
    /// </summary>
    /// <remarks>
    /// Two shapes rather than one because the arithmetic is shared and the
    /// reading is not. <see cref="Meter"/> maps this down to <see cref="Row"/>
    /// so the ranking's totals are folded by exactly the code an epic's meter
    /// is, rather than by a second addition that agrees until it does not.
    /// </remarks>
    private readonly record struct SessionRow(
        long Id,
        string SessionId,
        string ProjectKey,
        int Number,
        string IssueTitle,
        DateTimeOffset StartedAt,
        DateTimeOffset EndedAt,
        long DurationMs,
        string? Title,
        bool Described,
        bool IsError,
        int Turns,
        decimal? CostUsd,
        long InputTokens,
        long OutputTokens,
        long CacheCreationTokens,
        long CacheReadTokens,
        int? Requests,
        long? PeakContextTokens,
        int? PromptChars,
        string? Agent,
        string? DispatchModel,
        string? ModelPlacement,
        string? ModelDigest,
        string? Reads,
        string? Outcome,
        string? Reason);

    /// <summary>The headline, added the one way it is added - see <see cref="Fold"/>.</summary>
    private static long Tokens(SessionRow r) =>
        r.InputTokens + r.OutputTokens + r.CacheCreationTokens + r.CacheReadTokens;

    /// <summary>What the fold needs of a session, and nothing else.</summary>
    private static Row Meter(SessionRow r) => new(
        r.EndedAt, r.IsError, r.InputTokens, r.OutputTokens, r.CacheCreationTokens, r.CacheReadTokens, r.CostUsd,
        r.DurationMs);

    private static WorkLogSessionDto Dto(SessionRow r) => new(
        r.Id,
        r.SessionId,
        IssueKey.Format(r.ProjectKey, r.Number),
        r.IssueTitle,
        r.StartedAt,
        r.EndedAt,
        r.DurationMs,
        r.Title,
        r.Described,
        r.IsError,
        r.Turns,
        r.CostUsd,
        r.InputTokens,
        r.OutputTokens,
        r.CacheCreationTokens,
        r.CacheReadTokens,
        Tokens(r),
        r.Requests,
        r.PeakContextTokens,
        r.PromptChars,
        r.Agent,
        r.DispatchModel,
        r.ModelPlacement,
        r.ModelDigest,
        r.Outcome,
        r.Reason);

    /// <summary>
    /// The log, narrowed to a set of issues - or the whole of it when there is
    /// none - then narrowed again to a set of projects, the same navigation
    /// <see cref="ByPlaybookAsync"/> filters on. Null or empty is no project
    /// filter.
    /// </summary>
    private static IQueryable<EfHatchWorkLogEntry> Scoped(
        HatchContext db, List<long>? scope, IReadOnlyList<int>? projectIds)
    {
        var q = scope is null ? db.WorkLog : db.WorkLog.Where(w => scope.Contains(w.IssueId));
        if (projectIds is { Count: > 0 }) q = q.Where(w => projectIds.Contains(w.Issue!.ProjectId));
        return q;
    }

    /// <summary>
    /// The filter word for sessions with no outcome. Not an outcome itself, so
    /// it is not in <see cref="ClaimOutcomes"/>.
    /// </summary>
    public const string NoOutcome = "none";

    /// <summary>Null is no filter, <see cref="NoOutcome"/> is the sessions with none, anything else is an exact match.</summary>
    private static IQueryable<EfHatchWorkLogEntry> ByOutcome(IQueryable<EfHatchWorkLogEntry> q, string? outcome) =>
        outcome switch
        {
            null => q,
            NoOutcome => q.Where(w => w.Outcome == null),
            _ => q.Where(w => w.Outcome == outcome),
        };

    private static IQueryable<Row> Project(IQueryable<EfHatchWorkLogEntry> entries) =>
        entries.AsNoTracking()
            .Select(w => new Row(
                w.EndedAt,
                w.IsError,
                w.InputTokens,
                w.OutputTokens,
                w.CacheCreationTokens,
                w.CacheReadTokens,
                w.CostUsd,
                w.DurationMs));

    /// <summary>
    /// The arithmetic, in one place so a bucket's headline and a subtree's
    /// headline cannot drift apart.
    /// </summary>
    /// <remarks>
    /// Summed in memory, and kept for what still wants it: an issue's own
    /// meter (<see cref="TotalsAsync"/>, one issue's rows), and the folded
    /// answers <see cref="SeriesFoldedAsync"/> and <see cref="SessionsFoldedAsync"/>
    /// that the database's sums are checked against. The leaderboard's totals
    /// and buckets are summed by the database, in <see cref="WorkLogSums"/>, and
    /// must come to what this does to the digit.
    /// </remarks>
    private static WorkLogTotalsDto Fold(IReadOnlyCollection<Row> rows)
    {
        var input = rows.Sum(r => r.InputTokens);
        var output = rows.Sum(r => r.OutputTokens);
        var cacheCreation = rows.Sum(r => r.CacheCreationTokens);
        var cacheRead = rows.Sum(r => r.CacheReadTokens);

        return new WorkLogTotalsDto(
            rows.Count,
            rows.Count(r => r.IsError),
            input,
            output,
            cacheCreation,
            cacheRead,
            // The headline, added up here so it has one definition - the same
            // reason WorkLogEntryDto carries its own rather than leaving it to
            // the client.
            input + output + cacheCreation + cacheRead,
            // An errored session's spend counts. It ran, and it was billed for
            // running. An unpriced one is counted, not zero: it adds nothing to
            // the sum and is reported beside it, so the total reads as a floor.
            rows.Sum(r => r.CostUsd ?? 0m),
            rows.Count(r => r.CostUsd is null),
            rows.Sum(r => r.DurationMs));
    }

    /// <summary>
    /// One session as the by-playbook fold reads it: the nine fields it groups on,
    /// and the figures it adds up.
    /// </summary>
    internal readonly record struct ByPlaybookRow(
        string? PlaybookKey,
        int? PlaybookFromStatusId,
        int? PlaybookToStatusId,
        string? IssueType,
        string? PlaybookModel,
        string? PlaybookEffort,
        string? Outcome,
        string? Reason,
        bool IsError,
        bool Described,
        int Turns,
        long InputTokens,
        long OutputTokens,
        long CacheCreationTokens,
        long CacheReadTokens,
        decimal? CostUsd,
        long? PeakContextTokens,
        int? PromptChars,
        string? Reads,
        string? ModelFrom = null);

    /// <summary>
    /// Folds sessions into one row per distinct playbook, transition, issue
    /// type, model, effort, outcome, reason and model source. Pure: no database, so it is tested directly.
    /// </summary>
    /// <remarks>
    /// A plain <c>GroupBy</c> on the nine-tuple already treats an all-null tuple as
    /// one group, so every row an older runner wrote folds into a single
    /// "unknown" row with no special case. The status names are left null for
    /// the caller to resolve - they come from the board, not from the rows.
    ///
    /// Rows come back heaviest first (total tokens, descending), then by the
    /// grouping fields so two reads of one window agree on their order. The
    /// arithmetic is <see cref="Fold"/>'s: an errored session's spend counts, and
    /// an unpriced one adds nothing and is counted beside the sum.
    /// </remarks>
    internal static IReadOnlyList<WorkLogByPlaybookRowDto> FoldByPlaybook(IReadOnlyList<ByPlaybookRow> rows) =>
        rows
            .GroupBy(r => (r.PlaybookKey, r.PlaybookFromStatusId, r.PlaybookToStatusId, r.IssueType,
                r.PlaybookModel, r.PlaybookEffort, r.Outcome, r.Reason, r.ModelFrom))
            .Select(g =>
            {
                var input = g.Sum(r => r.InputTokens);
                var output = g.Sum(r => r.OutputTokens);
                var cacheCreation = g.Sum(r => r.CacheCreationTokens);
                var cacheRead = g.Sum(r => r.CacheReadTokens);
                var peaks = g.Where(r => r.PeakContextTokens is not null).Select(r => r.PeakContextTokens!.Value).ToList();
                var prompts = g.Where(r => r.PromptChars is not null).Select(r => (double)r.PromptChars!.Value).ToList();

                return new WorkLogByPlaybookRowDto(
                    g.Key.PlaybookKey,
                    g.Key.PlaybookFromStatusId,
                    null,
                    g.Key.PlaybookToStatusId,
                    null,
                    g.Key.IssueType,
                    g.Key.PlaybookModel,
                    g.Key.PlaybookEffort,
                    g.Key.Outcome,
                    g.Key.Reason,
                    g.Count(),
                    g.Count(r => r.IsError),
                    g.Count(r => !r.Described),
                    g.Sum(r => r.Turns),
                    input,
                    output,
                    cacheCreation,
                    cacheRead,
                    input + output + cacheCreation + cacheRead,
                    g.Sum(r => r.CostUsd ?? 0m),
                    g.Count(r => r.CostUsd is null),
                    Median(peaks.ConvertAll(p => (double)p)),
                    peaks.Count == 0 ? null : peaks.Max(),
                    Median(prompts),
                    g.Key.ModelFrom);
            })
            .OrderByDescending(r => r.TotalTokens)
            .ThenBy(r => r.PlaybookKey, StringComparer.Ordinal)
            .ThenBy(r => r.FromStatusId)
            .ThenBy(r => r.ToStatusId)
            .ThenBy(r => r.IssueType, StringComparer.Ordinal)
            .ThenBy(r => r.Model, StringComparer.Ordinal)
            .ThenBy(r => r.Effort, StringComparer.Ordinal)
            .ThenBy(r => r.Outcome, StringComparer.Ordinal)
            .ThenBy(r => r.Reason, StringComparer.Ordinal)
            .ThenBy(r => r.ModelFrom, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A ranked read endpoint answers at most this many paths - a different cap
    /// than <see cref="EfHatchWorkLogEntry.MaxReads"/>, which bounds what one
    /// entry stores rather than what an endpoint's answer ranks.
    /// </summary>
    public const int MaxTopReads = 50;

    /// <summary>
    /// Every path read across a population of sessions, summed and ranked.
    /// Pure: no database, so it is tested directly.
    /// </summary>
    /// <remarks>
    /// Each row's stored reads column is read with <see cref="ReadReads"/>,
    /// which already answers an empty list for a row that carries none - so a
    /// population with no reads at all folds to an empty list rather than a
    /// special case here. Ranked heaviest-count-first, then path ascending so
    /// two folds of the same population agree on their order, and capped at
    /// <see cref="MaxTopReads"/>.
    /// </remarks>
    internal static IReadOnlyList<WorkLogReadDto> FoldReads(IEnumerable<string?> stored)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var row in stored)
        foreach (var read in ReadReads(row))
            counts[read.Path] = counts.GetValueOrDefault(read.Path) + read.Count;

        return counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(MaxTopReads)
            .Select(kv => new WorkLogReadDto(kv.Key, (int)kv.Value))
            .ToList();
    }

    /// <summary>The middle value, or the mean of the two middle ones; null for no values.</summary>
    private static double? Median(List<double> values)
    {
        if (values.Count == 0) return null;

        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    /// <summary>
    /// The earliest or latest session in the filtered log, ignoring the range -
    /// or null when that population is empty.
    /// </summary>
    /// <remarks>
    /// The scope and the <paramref name="projectIds"/> are applied and the
    /// range is not, deliberately: a graph narrowed to an epic wants the
    /// epic's span rather than the house's, and a page needs the span to
    /// choose a range at all.
    /// </remarks>
    private static async Task<DateTimeOffset?> FirstEndedAsync(
        HatchContext db, List<long>? scope, IReadOnlyList<int>? projectIds, bool ascending, CancellationToken ct)
    {
        var query = Scoped(db, scope, projectIds).AsNoTracking();
        var ordered = ascending ? query.OrderBy(w => w.EndedAt) : query.OrderByDescending(w => w.EndedAt);

        // Projected to a nullable rather than read as a row, so an empty log is
        // null rather than a default instant - the form the module already uses
        // for "the id, or nothing".
        return await ordered.Select(w => (DateTimeOffset?)w.EndedAt).FirstOrDefaultAsync(ct);
    }

    /// <summary>Integer division that floors, which <c>/</c> does not for a negative numerator.</summary>
    private static long FloorDiv(long value, long divisor)
    {
        var quotient = Math.DivRem(value, divisor, out var remainder);
        return remainder < 0 ? quotient - 1 : quotient;
    }
}

/// <summary>
/// What "ranked" means on a read of the sessions.
/// </summary>
/// <remarks>
/// Every one of them is descending. A leaderboard of the cheapest sessions is a
/// page nobody asked for, and the oldest-first reading of a log is the issue
/// page's job.
/// </remarks>
public enum WorkLogSort
{
    /// <summary>The four token counts added up - the headline figure.</summary>
    Tokens,

    /// <summary>Notional USD, which is the headline the day the account is billed per token.</summary>
    Cost,

    /// <summary>When the session ended: most recent first.</summary>
    Ended,

    /// <summary>How many requests the session made. Null rows sort last.</summary>
    Requests,

    /// <summary>The largest context any one request carried. Null rows sort last.</summary>
    PeakContext,
}

/// <summary>How long one bucket of the work log's time axis is.</summary>
public enum WorkLogBucketSize
{
    /// <summary>One hour, on the hour in UTC.</summary>
    Hour,

    /// <summary>Twenty-four hours, from midnight at the caller's offset.</summary>
    Day,
}

/// <summary>
/// A range snapped onto the bucket grid: where it starts, how many buckets it
/// is, and how long one of them lasts.
/// </summary>
/// <remarks>
/// The far end is deliberately not a field. It is
/// <c>From + Length * Buckets</c>, computed by <see cref="WorkLogRollup.SeriesAsync"/>
/// - which is only ever reached once the caller has refused an unreasonable
/// count, and that ordering is what keeps the multiplication in range.
/// </remarks>
public readonly record struct WorkLogWindow(DateTimeOffset From, long Buckets, TimeSpan Length);
