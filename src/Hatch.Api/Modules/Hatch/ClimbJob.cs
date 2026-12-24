using System.Globalization;
using Hatch.Api.Ef;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Moves every open climb on: ends the ones that are over, records why the ones that wait do, gives places to the
/// ones waiting for one, and files the epic for the next level of each placed climb, after writing the standard
/// capabilities that level needs. <see cref="ClimbStanding.ReadAsync"/> reads and <see cref="ClimbVerdict.Judge"/>
/// decides; this job writes what that says.
///
/// Filed by the board as actor and written directly, for the reason <see cref="ReflectionCadenceJob"/> gives.
/// The <see cref="EfHatchAreaClimbIssue"/> row is what says a climb has filed: one per climb and level, held by
/// a unique index, so a second firing files nothing.
/// </summary>
public class ClimbJob(
    HatchContext db, Dispatch dispatch, IssueClaims claims, IActorDirectory actors, RankService ranks, TimeProvider time, ChatLinkRoster roster,
    ILogger<ClimbJob> logger) : IAppJob
{
    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    /// <summary>How many areas of one project climb at once.</summary>
    private const int Places = 3;

    public string Name => "Climbs";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        var projectIds = await db.Projects.AsNoTracking().BoardsOnly()
            .Where(p => db.AreaClimbs.Any(c => c.ProjectId == p.Id && c.EndedAt == null))
            .Select(p => p.Id)
            .ToListAsync(ct);

        foreach (var projectId in projectIds)
        {
            var standing = await ClimbStanding.ReadAsync(db, dispatch, projectId, Places, ct);
            var now = time.GetUtcNow();

            // Endings, waits and places are saved on their own, so a climb keeps its place where nothing is filed.
            foreach (var row in standing.Climbs)
            {
                if (row.Judgement.End is { } why)
                {
                    AreaWrites.EndClimb(db, row.Area, row.Climb, ReflectionCadenceJob.Actor, why, now);
                    continue;
                }

                if (row.Judgement.NewlyPlaced) row.Climb.PlacedAt = now;
                KeepWait(row, now);
            }

            await db.SaveChangesAsync(ct);

            foreach (var climbId in standing.Climbs.Where(r => r.Judgement.Due is not null).Select(r => r.Climb.Id).ToList())
                await FileAsync(projectId, climbId, ct);
        }
    }

    /// <summary>
    /// Stores why a climb waits, or that it does not. A waiting climb gives up its place, and each new reason is
    /// written to the area's history once.
    /// </summary>
    private void KeepWait(ClimbStandingRow row, DateTimeOffset now)
    {
        var climb = row.Climb;
        if (row.Judgement.Waiting is not { } wait)
        {
            climb.Waiting = null;
            climb.WaitingWhy = null;
            return;
        }

        climb.PlacedAt = null;
        if (climb.Waiting == wait.Sentence) return;

        AreaWrites.Record(db, row.Area, ReflectionCadenceJob.Actor, EfHatchProjectEvent.ClimbWaiting,
            new { climbId = climb.Id, level = wait.Level, why = wait.Why, reason = wait.Sentence }, now);
        climb.Waiting = wait.Sentence;
        climb.WaitingWhy = wait.Why;
    }

    /// <summary>Files one climb's due level, reading again and retrying where a write beat this one.</summary>
    private async Task FileAsync(int projectId, Guid climbId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await TryFileAsync(projectId, climbId, ct);
                return;
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                // The transaction rolled back as it was disposed. The next attempt drops what was staged.
            }
            catch (DbUpdateException e)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(e, "Climb {ClimbId} could not file its level after {Attempts} attempts - left for the next firing", climbId, MintAttempts);
                return;
            }
        }
    }

    private async Task TryFileAsync(int projectId, Guid climbId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        var standing = await ClimbStanding.ReadAsync(db, dispatch, projectId, Places, ct);
        if (standing.EpicRow is not { } playbook) return;
        if (standing.Climbs.FirstOrDefault(r => r.Climb.Id == climbId) is not { Level: { } areaLevel, Judgement.Due: { } level } row) return;

        var project = await db.Projects.FirstAsync(p => p.Id == projectId, ct);

        var now = time.GetUtcNow();

        // A new gate for each filing: it counts what it admits by issue id, and every probe is 0.
        var probe = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 0, Type = "epic", Title = "", StatusId = 0, Rank = 0,
            CreatedBy = "", CreatedAt = default, UpdatedAt = default,
        };
        var gate = new WipGate(db, actors, claims, now, dispatch);
        if ((await gate.AdmitAsync(probe, playbook.FromStatusId, "epic", null, false, ct)).Kind == WipVerdictKind.Refused) return;

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        await WriteStandardsAsync(project.Id, row.Area.Id, areaLevel, level, standing.Ladder, now, ct);

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var served = await ServedAsync(row.Area.Id, level, statuses, ct);
        var servedIds = served.Select(s => s.Id).Order().ToList();

        var own = standing.Ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture));
        var design = own?.Design == true;

        int? preApproval = null;
        if (own?.PreApproved == true && row.Climb.RaisedBy is { } raiser)
        {
            // A job has no request, so the actor directory never lists the local person.
            var local = raiser == LocalCaller.PersonId && await roster.IsLiveAsync(raiser, ct) ? raiser : (Guid?)null;
            var authority = await SetterAuthority.ReadAsync(db, actors, statuses, ct, alsoLive: local);
            if (authority.HonoursPreApproval(PreApprovalLevels.PreApproved, raiser, project.Id))
                preApproval = PreApprovalLevels.PreApproved;
        }

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id,
            Number = project.NextIssueNumber,
            Type = "epic",
            Title = ClimbSpecification.Title(row.Area.Name, level, standing.Ladder),
            TitleStandIn = false,
            // The goal is set: a judgement is only made of an area with one.
            Specification = ClimbSpecification.Specification(
                row.Area.Name, row.Area.Summary, level, row.Area.GoalLevel!.Value, standing.Ladder, served.Select(s => s.Line).ToList()),
            StatusId = playbook.FromStatusId,
            ParentId = null,
            Rank = await ranks.BottomAsync(playbook.FromStatusId, ct),
            Design = design,
            DesignedAt = design ? now : null,
            PreApproval = preApproval,
            PreApprovalSetBy = preApproval is null ? null : row.Climb.RaisedBy,
            CreatedBy = ReflectionCadenceJob.Actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.Created, new { type = issue.Type, title = issue.Title }, now));
        if (design)
            issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.DesignChanged, new { from = false, to = true }, now));
        if (servedIds.Count > 0)
            issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.ServesChanged, new { from = Array.Empty<long>(), to = servedIds }, now));

        project.NextIssueNumber++;
        db.Issues.Add(issue);
        IssueTextWriters.RecordFiled(db, issue);
        await db.SaveChangesAsync(ct);

        var key = IssueKey.Format(project.Key, issue.Number);

        foreach (var capabilityId in servedIds)
            db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capabilityId, IssueId = issue.Id, Actor = ReflectionCadenceJob.Actor, At = now });

        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climbId, IssueId = issue.Id, ProjectId = project.Id, AreaId = row.Area.Id, Level = level, FiledAt = now,
        });
        AreaWrites.Record(db, row.Area, ReflectionCadenceJob.Actor, EfHatchProjectEvent.LevelFiled, new { climbId, level, issueKey = key }, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        logger.LogInformation("Climb {ClimbId} filed TRL {Level} of area {AreaId} as {IssueKey}", climbId, level, row.Area.Id, key);
    }

    /// <summary>
    /// Writes the ladder's standard capabilities for each level above the area's own up to the one filed, each
    /// once: one the area already holds at that level, by short name or statement, is left alone. Each is a
    /// draft, placed by a key, so writing it cannot lift the area's level.
    /// </summary>
    private async Task WriteStandardsAsync(
        int projectId, long areaId, int areaLevel, int filed, LadderDto ladder, DateTimeOffset now, CancellationToken ct)
    {
        var held = (await db.Capabilities.AsNoTracking()
                .Where(c => c.AreaId == areaId && c.Level != null)
                .Select(c => new { Level = c.Level!.Value, c.Name, c.Statement })
                .ToListAsync(ct))
            .Select(c => (c.Level, ShortName: CapabilityShortName.Of(c.Name, c.Statement), c.Statement))
            .ToList();

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        for (var level = areaLevel + 1; level <= filed; level++)
        {
            var standards = ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture))?.Capabilities ?? [];
            foreach (var standard in standards)
            {
                if (standard.Statement.Length == 0) continue;

                var shortName = CapabilityShortName.Of(standard.Name, standard.Statement);
                if (held.Any(h => h.Level == level && (Same(h.ShortName, shortName) || Same(h.Statement, standard.Statement)))) continue;

                await CapabilityWrites.InsertAsync(
                    db, projectId, ambition: null, rows: [], placed: null, standard.Statement, standard.HowToTell ?? "", standard.Name,
                    areaId, level, ReflectionCadenceJob.Actor, byKey: true, now, ct);
                held.Add((level, shortName, standard.Statement));
            }
        }
    }

    /// <summary>The area's capabilities up to the level filed that do not hold and have nothing behind them, by level.</summary>
    private async Task<List<(long Id, ClimbSpecification.Line Line)>> ServedAsync(
        long areaId, int filed, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        var own = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId == areaId && c.Level != null && c.Level <= filed)
            .Select(c => new { c.Id, c.IssueId, Level = c.Level!.Value, c.Name, c.Statement })
            .ToListAsync(ct);
        var ids = own.Select(c => c.Id).ToList();

        var newest = await CapabilityWrites.NewestVerdictsAsync(db, ids, ct);
        var serving = (await db.CapabilityLinks.AsNoTracking()
                .Where(l => ids.Contains(l.CapabilityId))
                .Select(l => new { l.CapabilityId, l.Issue!.StatusId })
                .ToListAsync(ct))
            .ToLookup(l => l.CapabilityId, l => l.StatusId);

        return own
            .Where(c => ReadinessScale.IsWritable(c.Level))
            .Where(c =>
            {
                var holds = newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds;
                return !holds && !ReadinessReads.HasWorkBehind(c.IssueId is not null, CapabilityStage.Of(statuses, holds, serving[c.Id].ToList()));
            })
            .OrderBy(c => c.Level).ThenBy(c => c.Id)
            .Select(c => (c.Id, new ClimbSpecification.Line(c.Level, CapabilityShortName.Of(c.Name, c.Statement), c.Statement)))
            .ToList();
    }
}
