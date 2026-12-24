using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The latest value of each name on some areas, beside the values 7 and 28 days before it. The one
/// place that is worked out, for the readiness read and for anything that asks it of one area.
/// </summary>
/// <remarks>
/// One statement, whose cost grows with areas and names and never with the days kept: at most three
/// rows of <c>AreaNumbers</c> come back for each area and name. The earlier values are read on their
/// exact days, since the nearest one before would make a trend out of a gap.
/// </remarks>
internal static class AreaNumberReads
{
    private const int Week = 7;
    private const int FourWeeks = 28;

    /// <summary>
    /// Each area's numbers, by name in ordinal order; an area with none has no entry. Scope is carried
    /// by the query filter on the table.
    /// </summary>
    /// <param name="projectIds">The projects the areas belong to.</param>
    /// <param name="areaIds">The areas asked of.</param>
    internal static async Task<ILookup<long, ReadinessNumberDto>> LatestAsync(
        HatchContext db, int[] projectIds, long[] areaIds, CancellationToken ct)
    {
        // The in-memory provider the controller tests run on takes no raw SQL: every value of the areas, by LINQ.
        List<EfHatchAreaNumber> rows = areaIds.Length == 0
            ? []
            : db.Database.IsRelational()
                ? await db.AreaNumbers.FromSqlRaw(LatestSql, projectIds, areaIds).AsNoTracking().ToListAsync(ct)
                : await db.AreaNumbers.AsNoTracking().Where(n => areaIds.Contains(n.AreaId)).ToListAsync(ct);

        return rows
            .GroupBy(n => (n.AreaId, n.Name))
            .OrderBy(g => g.Key.Name, StringComparer.Ordinal)
            .ToLookup(g => g.Key.AreaId, g =>
            {
                var latest = g.MaxBy(n => n.Day)!;

                decimal? Before(int days) =>
                    g.FirstOrDefault(n => n.Day.DayNumber == latest.Day.DayNumber - days) is { } row
                        ? AreaNumberWrites.Plain(row.Value)
                        : null;

                return new ReadinessNumberDto(
                    g.Key.Name, latest.Day, AreaNumberWrites.Plain(latest.Value), Before(Week), Before(FourWeeks));
            });
    }

    private const string Table = HatchContext.Schema + ".\"AreaNumbers\"";

    // {0} is the projects, {1} the areas. A project's names are walked one probe of (ProjectId, Name) each,
    // so no name is found by reading its days. Each area and name then takes one backward probe of
    // (AreaId, Name, Day) for its newest day, and reads that day and the two before it by the same index.
    // The text starts with SELECT so that EF can put the table's query filter around it.
    private static readonly string LatestSql = $$"""
        SELECT r.* FROM (
            WITH RECURSIVE names(pid, name) AS (
                SELECT p.id, (SELECT x."Name" FROM {{Table}} AS x WHERE x."ProjectId" = p.id ORDER BY x."Name" LIMIT 1)
                FROM unnest({0}::integer[]) AS p(id)
                UNION ALL
                SELECT w.pid, (SELECT x."Name" FROM {{Table}} AS x WHERE x."ProjectId" = w.pid AND x."Name" > w.name ORDER BY x."Name" LIMIT 1)
                FROM names AS w WHERE w.name IS NOT NULL
            )
            SELECT v.*
            FROM names AS w
            JOIN {{HatchContext.Schema}}."Areas" AS a ON a."ProjectId" = w.pid AND a."Id" = ANY({1}::bigint[])
            CROSS JOIN LATERAL (
                SELECT y."Day" FROM {{Table}} AS y WHERE y."AreaId" = a."Id" AND y."Name" = w.name ORDER BY y."Day" DESC LIMIT 1
            ) AS l
            JOIN {{Table}} AS v
                ON v."AreaId" = a."Id" AND v."Name" = w.name AND v."Day" IN (l."Day", l."Day" - {{Week}}, l."Day" - {{FourWeeks}})
        ) AS r
        """;
}
