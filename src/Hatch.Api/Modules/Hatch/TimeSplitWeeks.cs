using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The hours work waited on a person, week by week: the last
/// <see cref="Count"/> weeks, each from Monday 00:00 UTC to the next, the one
/// not over last. A ticket counts in the week it finished, as in the time split
/// report, and the figures are that report's.
/// </summary>
/// <remarks>
/// <para>One time split read over every week at once is several seconds on a
/// busy board, so a finished week's figures are kept per project
/// (<see cref="EfHatchWaitWeek"/>), an hour after it is over, and read back
/// from then on. The read starts at the earliest week some project has no row
/// for, and at this Monday when every finished week is kept.</para>
/// <para>The read skips the WIP report: it decides only between waiting on the
/// WIP limit, a build, a train and a runner, and waiting on a person is judged
/// before all of them.</para>
/// <para>A project's row is the same whoever asked, since the time split judges
/// a ticket's wait from the whole house.</para>
/// </remarks>
internal static class TimeSplitWeeks
{
    /// <summary>How many weeks the answer covers, the current one among them.</summary>
    public const int Count = 12;

    /// <summary>
    /// The version of how a kept week is worked out. Raise it when what is
    /// counted changes, and every kept week is worked out again.
    /// </summary>
    public const int Rule = 1;

    /// <summary>How long after a week is over before its figures are kept, for what is still being written.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromHours(1);

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>The Monday 00:00 UTC that the week holding <paramref name="at"/> began on.</summary>
    internal static DateTimeOffset MondayOf(DateTimeOffset at)
    {
        var day = at.UtcDateTime.Date;
        return new DateTimeOffset(day.AddDays(-(((int)day.DayOfWeek + 6) % 7)), TimeSpan.Zero);
    }

    private sealed record Figures(int Tickets, int Waited, long PersonSeconds, long SpanSeconds);

    private static readonly Figures None = new(0, 0, 0, 0);

    internal static async Task<WaitWeeksDto> ReadAsync(
        HatchContext db, IActorDirectory actors, Dispatch dispatch, RunnerStateLog stateLog, IAuthService keys,
        DateTimeOffset now, IReadOnlyList<int>? projectIds, CancellationToken ct)
    {
        var thisMonday = MondayOf(now);
        var weeks = Enumerable.Range(0, Count).Select(i => thisMonday.AddDays(-7 * (Count - 1 - i))).ToList();

        // The projects the answer counts: the caller's own filter does the scope.
        var projects = db.Projects.AsNoTracking().Where(p => p.Kind == ProjectKinds.Board);
        if (projectIds is { Count: > 0 })
        {
            var narrowed = projectIds.ToList();
            projects = projects.Where(p => narrowed.Contains(p.Id));
        }

        var ids = await projects.Select(p => p.Id).ToListAsync(ct);

        var first = weeks[0];
        var kept = (await db.WaitWeeks
                .Where(w => ids.Contains(w.ProjectId) && w.WeekStart >= first)
                .ToListAsync(ct))
            .ToDictionary(w => (w.ProjectId, w.WeekStart));

        bool Stands((int, DateTimeOffset) at) => kept.TryGetValue(at, out var row) && row.Rule == Rule;

        var figures = new Dictionary<(int ProjectId, DateTimeOffset WeekStart), Figures>();
        foreach (var (at, row) in kept)
        {
            if (row.Rule == Rule) figures[at] = new Figures(row.Tickets, row.Waited, row.PersonSeconds, row.SpanSeconds);
        }

        if (ids.Count > 0)
        {
            var missing = weeks.Where(start => start < thisMonday && ids.Any(id => !Stands((id, start)))).ToList();
            var from = missing.Count > 0 ? missing[0] : thisMonday;

            var statuses = await db.Statuses.AsNoTracking()
                .OrderBy(s => s.SortOrder)
                .ThenBy(s => s.Id)
                .ToListAsync(ct);
            var result = await TimeSplitRead.ReadAsync(
                db, actors, dispatch, stateLog, keys, statuses, now, from, now, projectIds, type: null, withWip: false, ct);

            var read = result.Tickets
                .GroupBy(t => (t.ProjectId, MondayOf(t.SpanEnd)))
                .ToDictionary(
                    g => g.Key,
                    g => new Figures(
                        g.Count(),
                        g.Count(t => t.Seconds[TimeSplitReport.Person] > 0),
                        g.Sum(t => t.Seconds[TimeSplitReport.Person]),
                        g.Sum(t => t.Seconds.Values.Sum())));

            var written = new List<EfHatchWaitWeek>();
            foreach (var start in weeks.Where(start => start >= from))
            {
                foreach (var id in ids)
                {
                    // A kept week stands, however the board reads it now.
                    if (Stands((id, start))) continue;

                    var worked = read.GetValueOrDefault((id, start), None);
                    figures[(id, start)] = worked;
                    if (now < start + Week + Settle) continue;

                    if (!kept.TryGetValue((id, start), out var row))
                    {
                        row = new EfHatchWaitWeek { ProjectId = id, WeekStart = start };
                        db.WaitWeeks.Add(row);
                    }

                    row.Tickets = worked.Tickets;
                    row.Waited = worked.Waited;
                    row.PersonSeconds = worked.PersonSeconds;
                    row.SpanSeconds = worked.SpanSeconds;
                    row.Rule = Rule;
                    written.Add(row);
                }
            }

            await KeepAsync(db, written, ct);
        }

        var firstPass = await FirstPassAsync(db, ct);

        return new WaitWeeksDto(weeks.Select(start =>
        {
            var of = ids.Select(id => figures.GetValueOrDefault((id, start), None)).ToList();
            var person = of.Sum(f => f.PersonSeconds);
            var span = of.Sum(f => f.SpanSeconds);
            var to = start + Week;

            return new WaitWeekDto(
                start, to, to <= now, Math.Round(person / 3600.0, 2),
                of.Sum(f => f.Tickets), of.Sum(f => f.Waited), span == 0 ? 0 : (double)person / span,
                firstPass >= start && firstPass < to);
        }).ToList());
    }

    private static async Task KeepAsync(HatchContext db, List<EfHatchWaitWeek> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another read kept these weeks in between. Its figures are the same ones, and what it left out is kept next time.
            foreach (var row in rows) db.Entry(row).State = EntityState.Detached;
        }
    }

    /// <summary>When the part made its first pass: null where it made none, or the caller does not see the whole board.</summary>
    private static async Task<DateTimeOffset?> FirstPassAsync(HatchContext db, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return null;

        var part = await db.Parts.AsNoTracking()
            .Where(p => p.Name == EfHatchPart.Board)
            .Select(p => new { p.Id, p.FirstPassAt })
            .FirstOrDefaultAsync(ct);
        if (part is null) return null;

        return part.FirstPassAt ?? await db.PartPasses
            .Where(p => p.PartId == part.Id)
            .MinAsync(p => (DateTimeOffset?)p.CreatedAt, ct);
    }
}
