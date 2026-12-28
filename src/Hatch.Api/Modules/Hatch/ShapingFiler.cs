using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What <see cref="ShapingFiler.FileDueAsync"/> did with one waiting ask.</summary>
public enum ShapingFilingKind
{
    /// <summary>A ticket was filed for it.</summary>
    Filed,

    /// <summary>The area has nothing left to shape, and the ask was dropped.</summary>
    Withdrawn,
}

/// <summary>One waiting ask the filer acted on: the ask, its area, what became of it, and the ticket's key where one was filed.</summary>
public sealed record ShapingFiling(long ShapingId, long AreaId, ShapingFilingKind Kind, string? IssueKey);

/// <summary>
/// The one path that files a <c>shaping</c> ticket, shared by the ask that has room to file at
/// once and <see cref="ShapingJob"/>, which files what waited. Filed by the board as actor and
/// written directly, for the reason <see cref="ReflectionCadenceJob"/> gives.
/// </summary>
public static class ShapingFiler
{
    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    /// <summary>
    /// Takes the project's turn at its shaping asks, which the ask, the filing and the withdrawal each
    /// take before reading what they decide on: what two of them decide is a rule over many rows, which
    /// no index can hold. The turn is a lock on the project's row, the one <see cref="AreaNumberWrites"/>
    /// takes. Returns the transaction this call began, for the caller to commit, or null where one is
    /// already open (its owner commits) or the database has none to begin.
    /// </summary>
    internal static async Task<IDbContextTransaction?> TakeTurnAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Projects\" WHERE \"Id\" = {projectId} FOR NO KEY UPDATE", ct);
        }

        return transaction;
    }

    /// <summary>
    /// Files as many of the project's waiting asks as the day's limit allows, the oldest ask first and
    /// then in the order the areas stand on the chart. An area that has since become a heading, or
    /// reached the top of the scale, has its ask dropped instead, and that does not count against
    /// the limit. Filings for one project take turns (<see cref="TakeTurnAsync"/>), so two at once do
    /// not pass the limit between them. A ticket and the stamp on its ask are one save, so an ask another
    /// firing took first (<see cref="EfHatchAreaShaping.FiledAt"/> is a concurrency token) files nothing
    /// twice. Where no playbook row would run a shaping, nothing is filed.
    /// </summary>
    public static async Task<IReadOnlyList<ShapingFiling>> FileDueAsync(
        HatchContext db, RankService ranks, EfHatchProject project, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await TakeTurnAsync(db, project.Id, ct);

        // Read again inside the turn: a stale NextIssueNumber would be taken for another firing's ticket.
        await db.Entry(project).ReloadAsync(ct);

        var read = await ShapingStanding.ReadAsync(db, project, now, ct);
        var done = new List<ShapingFiling>();
        if (read.Waiting.Count == 0 || read.Row is not { } playbook || read.Verdict.MayFile == 0) return done;

        var areas = await db.Areas.AsNoTracking().Where(a => a.ProjectId == project.Id).ToListAsync(ct);
        var ordered = FilingOrder(read.Waiting.Select(s => (s.Id, s.AreaId, s.RequestedAt)), areas);

        var filed = 0;
        foreach (var shapingId in ordered)
        {
            if (filed >= read.Verdict.MayFile) break;

            var result = await FileOneAsync(db, ranks, project.Id, shapingId, playbook.FromStatusId, now, ct);
            if (result is null) continue;

            done.Add(result);
            if (result.Kind == ShapingFilingKind.Filed) filed++;
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return done;
    }

    private static async Task<ShapingFiling?> FileOneAsync(
        HatchContext db, RankService ranks, int projectId, long shapingId, int fromStatusId, DateTimeOffset now, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MintAttempts; attempt++)
        {
            // What the database holds now: another firing may have filed or withdrawn it since the read.
            var ask = await db.AreaShapings.FirstOrDefaultAsync(s => s.Id == shapingId && s.IssueId == null, ct);
            if (ask is null) return null;

            var area = await db.Areas.FirstOrDefaultAsync(a => a.Id == ask.AreaId, ct);
            if (area is null) return null;

            var standing = await AreaWrites.StandingAsync(db, area.Id, ct);
            var from = Math.Max(area.GoalLevel ?? 0, standing ?? 0);

            if (standing is null || from >= ReadinessScale.MaxLevel)
            {
                AreaWrites.Record(db, area, ReflectionCadenceJob.Actor, EfHatchProjectEvent.ShapingWithdrawn,
                    new { shapingId = ask.Id, why = "nothing_left" }, now);
                db.AreaShapings.Remove(ask);
                await db.SaveChangesAsync(ct);
                return new ShapingFiling(ask.Id, area.Id, ShapingFilingKind.Withdrawn, null);
            }

            var parentName = area.ParentId is { } parentId
                ? await db.Areas.AsNoTracking().Where(a => a.Id == parentId).Select(a => a.Name).FirstOrDefaultAsync(ct)
                : null;

            var current = await db.Projects.FirstAsync(p => p.Id == projectId, ct);
            var number = current.NextIssueNumber;
            var key = $"{current.Key}-{number}";
            var title = $"{area.Name}: next levels";

            var issue = new EfHatchIssue
            {
                ProjectId = current.Id,
                Number = number,
                Type = "shaping",
                Title = title,
                TitleStandIn = false,
                Specification = Describe(AreaWrites.FullName(parentName, area.Name), from, ask),
                StatusId = fromStatusId,
                ParentId = null,
                Rank = await ranks.BottomAsync(fromStatusId, ct),
                CreatedBy = ReflectionCadenceJob.Actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = ReflectionCadenceJob.Actor,
                Kind = EfHatchIssueEvent.Created,
                Payload = JsonSerializer.Serialize(new { type = issue.Type, title }),
                At = now,
            });

            current.NextIssueNumber++;
            db.Issues.Add(issue);
            IssueTextWriters.RecordFiled(db, issue);

            // The ask takes its ticket in the same save, and the stamp is what a second filing of the row trips over.
            ask.Issue = issue;
            ask.FiledAt = now;
            AreaWrites.Record(db, area, ReflectionCadenceJob.Actor, EfHatchProjectEvent.ShapingFiled,
                new { shapingId = ask.Id, issueKey = key, askedBy = ask.RequestedBy }, now);

            try
            {
                await db.SaveChangesAsync(ct);
                return new ShapingFiling(ask.Id, area.Id, ShapingFilingKind.Filed, key);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another firing took it, and its ticket rolled back with this save.
                db.ChangeTracker.Clear();
                return null;
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// The Specification a shaping is filed with: which area (with its parent where it has one), where the
    /// drafts start, and who asked and when. A person's name is written as given; an email is never named.
    /// </summary>
    private static string Describe(string areaName, int from, EfHatchAreaShaping ask)
    {
        return string.Create(CultureInfo.InvariantCulture,
            $"Shape the next levels of {areaName}. The drafts start above level {from}.\n\nAsked by {AskedBy(ask.RequestedBy)} on {FeedVerdict.Stamp(ask.RequestedAt)}.");
    }

    /// <summary>Who asked, as it may be shown: the name as given, or <c>a person</c> where the name is an email.</summary>
    internal static string AskedBy(string requestedBy) => requestedBy.Contains('@') ? "a person" : requestedBy;

    /// <summary>
    /// One project's waiting asks, by id, in the order they are filed: the oldest ask first, then by where
    /// the area stands on the chart (<see cref="ReadinessReads.Ordered"/>), then by id. The filer and the
    /// readiness read share it, so the place a person is shown is the place the ask is filed from.
    /// </summary>
    internal static List<long> FilingOrder(
        IEnumerable<(long Id, long AreaId, DateTimeOffset RequestedAt)> waiting, IEnumerable<EfHatchArea> areas)
    {
        var order = ReadinessReads.Ordered(areas).Select((area, at) => (area.Id, at)).ToDictionary(a => a.Id, a => a.at);

        return waiting
            .OrderBy(s => s.RequestedAt)
            .ThenBy(s => order.GetValueOrDefault(s.AreaId, int.MaxValue))
            .ThenBy(s => s.Id)
            .Select(s => s.Id)
            .ToList();
    }
}
