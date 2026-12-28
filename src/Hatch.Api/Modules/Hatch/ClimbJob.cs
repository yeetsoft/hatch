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
/// ones waiting for one, and files the epic or the ambition for the next level of each placed climb, after writing the
/// standard capabilities that level needs. It also starts a pre-approved ambition a climb filed once its design is done. <see cref="ClimbStanding.ReadAsync"/> reads and <see cref="ClimbVerdict.Judge"/>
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

    /// <summary>The <c>via</c> of a mark set on an owner's agent allowance, in an issue's history.</summary>
    private const string AllowanceVia = "allowance";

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
            var standing = (await ClimbStanding.ReadAsync(db, [projectId], ct))[projectId];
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

        await StartDesignedAsync(ct);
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

        var standing = (await ClimbStanding.ReadAsync(db, [projectId], ct))[projectId];
        if (standing.Climbs.FirstOrDefault(r => r.Climb.Id == climbId) is not { Level: { } areaLevel, Judgement.Due: { } level } row) return;

        var own = standing.Ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture));
        var ambition = own?.Files == LadderFiles.Ambition;
        var type = ambition ? "ambition" : "epic";
        if (!ambition && standing.EpicRow is null) return;

        var project = await db.Projects.FirstAsync(p => p.Id == projectId, ct);
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        var now = time.GetUtcNow();
        var design = own?.Design == true;

        int? preApproval = null;
        if (own?.PreApproved == true && row.Climb.RaisedBy is { } raiser && await HonoursAsync(raiser, project.Id, statuses, ct))
            preApproval = PreApprovalLevels.PreApproved;

        // Where it lands. An epic starts where its row says. An ambition is already running where it is
        // pre-approved and nothing is to be designed, waits where one is designed where that is asked, and is
        // else a draft in the leftmost column.
        var running = ambition && !design && preApproval is not null ? Columns.Implementation(statuses) : null;
        var column = !ambition
            ? standing.EpicRow!.FromStatusId
            : running?.Id
              ?? (design ? (await dispatch.DesigningColumnAsync(project, statuses, ct))?.Id : null)
              ?? statuses[0].Id;

        // A new gate for each filing: it counts what it admits by issue id, and every probe is 0.
        var probe = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 0, Type = type, Title = "", StatusId = 0, Rank = 0,
            CreatedBy = "", CreatedAt = default, UpdatedAt = default,
        };
        var gate = new WipGate(db, actors, claims, now, dispatch);
        if ((await gate.AdmitAsync(probe, column, type, null, false, ct)).Kind == WipVerdictKind.Refused) return;

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        await WriteStandardsAsync(project.Id, row.Area.Id, areaLevel, level, standing.Ladder, now, ct);

        var gap = await GapAsync(row.Area.Id, level, statuses, ct);
        var served = gap.Where(g => g.Behind is null).ToList();
        var servedIds = served.Select(s => s.Id).Order().ToList();

        // An ambition with nothing to take on is not filed: the climb waits for the work already there.
        if (ambition && served.Count == 0) return;

        // The pitch the area was made from, where it was made from one. A brainstorm's pitch files this from
        // that brainstorm, as the epic a yes files is.
        var pitch = row.Area.PitchId is { } pitchId
            ? await db.Pitches.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pitchId, ct)
            : null;
        var brainstorm = pitch?.SourceKind == PitchSourceKinds.Brainstorm
            ? (await IssuesController.ResolveFiledFromAsync(db, pitch.Source, null, ct)).Issue
            : null;

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id,
            Number = project.NextIssueNumber,
            Type = type,
            Title = ClimbSpecification.Title(row.Area.Name, level, standing.Ladder),
            TitleStandIn = false,
            // The goal is set: a judgement is only made of an area with one.
            Specification = ClimbSpecification.Specification(
                row.Area.Name, row.Area.Summary, level, row.Area.GoalLevel!.Value, standing.Ladder, served.Select(s => s.Line).ToList(),
                ambition ? gap.Select(g => new GoalSlot.Line(g.Line.Level, g.Line.Name, g.Behind)).ToList() : null,
                pitch is null ? null : PitchSpecification.For(pitch.SourceKind, pitch.Source, pitch.Id, pitch.Body, pitch.Asked)),
            StatusId = column,
            ParentId = null,
            FiledFromId = brainstorm?.Id,
            Rank = await ranks.BottomAsync(column, ct),
            Design = design,
            DesignedAt = design ? now : null,
            PreApproval = preApproval,
            PreApprovalSetBy = preApproval is null ? null : row.Climb.RaisedBy,
            CreatedBy = ReflectionCadenceJob.Actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.Created, new { type = issue.Type, title = issue.Title }, now));

        // Raised by a key on an owner's allowance: each mark set here says whose it was, and by which key.
        var allowanceKey = row.Climb.AllowanceKey;
        if (preApproval is not null && allowanceKey is not null)
        {
            issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.PreApprovalChanged, new
            {
                from = PreApprovalLevels.InheritName,
                to = PreApprovalLevels.PreApprovedName,
                member = row.Climb.RaisedByName,
                via = AllowanceVia,
                key = allowanceKey,
            }, now));
        }
        if (design)
        {
            issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.DesignChanged,
                allowanceKey is null
                    ? new { from = false, to = true }
                    : (object)new { from = false, to = true, member = row.Climb.RaisedByName, via = AllowanceVia, key = allowanceKey },
                now));
        }
        if (!ambition && servedIds.Count > 0)
            issue.Events.Add(IssueMoves.Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.ServesChanged, new { from = Array.Empty<long>(), to = servedIds }, now));

        // Filed running: a start in the name of the person who raised the goal, as their own press would record it.
        Starts.Record(issue, crossed: running is not null, row.Climb.RaisedBy, now);

        project.NextIssueNumber++;
        db.Issues.Add(issue);
        IssueTextWriters.RecordFiled(db, issue);
        await db.SaveChangesAsync(ct);

        var key = IssueKey.Format(project.Key, issue.Number);

        if (ambition)
        {
            var rows = (await db.Capabilities.Where(c => servedIds.Contains(c.Id) && c.IssueId == null).ToListAsync(ct))
                .OrderBy(c => c.Level).ThenBy(c => c.Id)
                .ToList();
            CapabilityWrites.Join(issue, rows, ReflectionCadenceJob.Actor, now);
        }
        else
        {
            foreach (var capabilityId in servedIds)
                db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capabilityId, IssueId = issue.Id, Actor = ReflectionCadenceJob.Actor, At = now });
        }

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

        for (var level = areaLevel + 1; level <= filed; level++)
        {
            var standards = ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture))?.Capabilities ?? [];
            foreach (var standard in standards)
            {
                if (standard.Statement.Length == 0) continue;

                if (IsHeld(held, level, standard)) continue;

                var shortName = CapabilityShortName.Of(standard.Name, standard.Statement);

                await CapabilityWrites.InsertAsync(
                    db, projectId, ambition: null, rows: [], placed: null, standard.Statement, standard.HowToTell ?? "", standard.Name,
                    areaId, level, ReflectionCadenceJob.Actor, byKey: true, now, ct);
                held.Add((level, shortName, standard.Statement));
            }
        }
    }

    /// <summary>
    /// Whether the area already holds this standard capability at this level, by short name or statement, ignoring case.
    /// One it does not is still to be written.
    /// </summary>
    internal static bool IsHeld(
        IEnumerable<(int Level, string ShortName, string Statement)> held, int level, LadderCapabilityDto standard)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        var shortName = CapabilityShortName.Of(standard.Name, standard.Statement);
        return held.Any(h => h.Level == level && (Same(h.ShortName, shortName) || Same(h.Statement, standard.Statement)));
    }

    /// <summary>One capability up to the level filed that does not hold, and the work already behind it, or null where it has none.</summary>
    private sealed record Gap(long Id, ClimbSpecification.Line Line, string? Behind);

    /// <summary>
    /// The area's capabilities up to the level filed that do not hold, by level. What is filed takes on the ones with
    /// nothing behind them.
    /// </summary>
    private async Task<List<Gap>> GapAsync(long areaId, int filed, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        var own = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId == areaId && c.Level != null && c.Level <= filed)
            .Select(c => new
            {
                c.Id, c.IssueId, Level = c.Level!.Value, c.Name, c.Statement,
                AmbitionProjectKey = c.Issue!.Project!.Key,
                AmbitionNumber = (int?)c.Issue!.Number,
            })
            .ToListAsync(ct);
        var ids = own.Select(c => c.Id).ToList();

        var newest = await CapabilityWrites.NewestVerdictsAsync(db, ids, ct);
        var serving = (await db.CapabilityLinks.AsNoTracking()
                .Where(l => ids.Contains(l.CapabilityId))
                .Select(l => new { l.CapabilityId, l.Issue!.StatusId })
                .ToListAsync(ct))
            .ToLookup(l => l.CapabilityId, l => l.StatusId);
        var servedBy = await CapabilityWrites.ServedByAsync(db, ids, ct);

        return own
            .Where(c => ReadinessScale.IsWritable(c.Level))
            .Where(c => newest.GetValueOrDefault(c.Id)?.Verdict != EfHatchCapabilityVerdict.Holds)
            .OrderBy(c => c.Level).ThenBy(c => c.Id)
            .Select(c => new Gap(
                c.Id,
                new ClimbSpecification.Line(c.Level, CapabilityShortName.Of(c.Name, c.Statement), c.Statement),
                ReadinessReads.HasWorkBehind(c.IssueId is not null, CapabilityStage.Of(statuses, holds: false, serving[c.Id].ToList()))
                    ? GoalSlot.BehindOf(
                        c.AmbitionNumber is { } number ? IssueKey.Format(c.AmbitionProjectKey, number) : null,
                        servedBy.GetValueOrDefault(c.Id, []))
                    : null))
            .ToList();
    }

    /// <summary>Whether <paramref name="raiser"/> may pre-approve in the project now: a role can be taken away.</summary>
    private async Task<bool> HonoursAsync(Guid raiser, int projectId, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        // A job has no request, so the actor directory never lists the local person.
        var local = raiser == LocalCaller.PersonId && await roster.IsLiveAsync(raiser, ct) ? raiser : (Guid?)null;
        var authority = await SetterAuthority.ReadAsync(db, actors, statuses, ct, alsoLive: local);
        return authority.HonoursPreApproval(PreApprovalLevels.PreApproved, raiser, projectId);
    }

    /// <summary>
    /// Starts each ambition a climb filed that was waiting on its design: pre-approved, designed, never started and
    /// reading <c>ready</c>. Looked for on its own, since the climb that filed it may have ended.
    /// </summary>
    private async Task StartDesignedAsync(CancellationToken ct)
    {
        var waiting = await db.Issues.AsNoTracking()
            .Where(i => i.Type == "ambition" && i.Design && i.DesignDoneAt != null && i.StartedAt == null
                        && i.PreApproval == PreApprovalLevels.PreApproved && i.PreApprovalSetBy != null
                        && db.AreaClimbIssues.Any(f => f.IssueId == i.Id))
            .OrderBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(ct);

        foreach (var issueId in waiting)
        {
            try
            {
                await TryStartAsync(issueId, ct);
            }
            catch (DbUpdateException e)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(e, "Ambition {IssueId} could not be started - left for the next firing", issueId);
            }
        }
    }

    /// <summary>Moves one into the implementation column, by the route every move takes, where nothing holds it.</summary>
    private async Task TryStartAsync(long issueId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        if (Columns.Implementation(statuses) is not { } implementation) return;

        // A session still holds it: the move waits for that one to end.
        if (await db.Issues.Where(claims.Live(time.GetUtcNow())).AnyAsync(i => i.Id == issueId, ct)) return;

        var issue = await db.Issues.Include(i => i.Project).FirstAsync(i => i.Id == issueId, ct);
        var from = statuses.First(s => s.Id == issue.StatusId);
        var capabilities = await db.Capabilities.CountAsync(c => c.IssueId == issueId, ct);

        // No column shapes it (Dispatch.NothingToShape), and holds and budget are not read before the column is.
        var stage = AmbitionStage.Of(from, statuses, capabilities, holds: 0, shapingStatusId: null, budgetSpent: false, passFold: null).Stage;
        if (stage != AmbitionStage.Ready) return;

        var setter = issue.PreApprovalSetBy!.Value;
        if (!await HonoursAsync(setter, issue.ProjectId, statuses, ct)) return;

        // A refused move writes nothing, so the next firing asks again.
        await new IssueMoves(db, actors, claims, ranks, time, chat: null, dispatch).MoveAsync(
            issue, implementation, issue.StatusId, MovingPerson.Of(ReflectionCadenceJob.Actor, setter, approves: true),
            wipOverride: false, after: null, before: null, ct);
    }
}
