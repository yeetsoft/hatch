using System.Globalization;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where each area of a caller's projects stands on the readiness scale. Evidence only: every
/// level is worked out from the capabilities' newest verdicts by <see cref="AreaLevel"/> and
/// stored nowhere, so a verdict that turns a capability away lowers its area on the next read.
/// </summary>
/// <remarks>
/// A fixed number of statements however many areas and capabilities there are: the projects, their
/// areas, their newest numbers, the capabilities placed in them, the newest verdicts, when each capability
/// that does not hold stopped holding, the epics serving them, the columns, the shaping asks still waiting,
/// filed in the last day or with a ticket still open, every area's level history and the
/// projects' ladders. A project with a ladder adds <see cref="ClimbStanding.ReadAsync"/>'s and one for the
/// issues the last climbs left open. Where the page's foot is asked for, a project with a ladder adds three more, whether or
/// not any pitch waits: the waiting pitches, the keys' latest calls on them counted, and the pitches a key's yes started
/// in the last seven days. Where such a project's allowance has a setter, <see cref="ProjectAgentAllowance.OwnersAsync"/>
/// adds three: the member rows and the two scope tables. Scope is carried by the query filters
/// on each table, so none is applied here. A capability is read in the <em>area's</em> project: its
/// own project column is null on a row an older build wrote.
/// </remarks>
internal static class ReadinessReads
{
    /// <summary>The most proposals one project's read lists; the rest are counted.</summary>
    internal const int ProposalsListed = 200;

    /// <summary>How far back the read lists the pitches a key's yes started.</summary>
    private static readonly TimeSpan StartsListed = TimeSpan.FromDays(7);

    /// <summary>
    /// The read for the projects in scope, or the one named. The caller has already checked that a
    /// named project is one it can see. <paramref name="foot"/>, where given, adds each laddered project's waiting
    /// pitches, its agent allowance and the pitches a key started on it, and names the allowance's owner:
    /// only the page's and the command line's read asks, never the file or the post.
    /// </summary>
    internal static async Task<ReadinessDto> ReadAsync(
        HatchContext db, IActorDirectory actors, TimeProvider time, int? projectId, DateTimeOffset since, string basis, ChatLinkRoster? foot, CancellationToken ct,
        bool withCost = false, int proposalsListed = ProposalsListed) =>
        (await StandAsync(db, actors, time, projectId, since, basis, foot, ct, withCost, proposalsListed)).Read;

    /// <summary>
    /// What <see cref="ReadAsync"/> reads, with what it worked out on the way that the page does not carry: each area's level
    /// history, and why each waiting climb waits. The same statements as <see cref="ReadAsync"/>, however it is called.
    /// </summary>
    /// <param name="proposalsListed">The most waiting pitches each project lists; the rest are counted.</param>
    /// <param name="everyPitch">
    /// True to read the waiting pitches of a project with no ladder too. They come back in <see cref="Stood.LadderlessPitches"/>,
    /// never in the project's own <c>Proposals</c>, so the page, the file and the post read as before.
    /// </param>
    internal static async Task<Stood> StandAsync(
        HatchContext db, IActorDirectory actors, TimeProvider time, int? projectId, DateTimeOffset since, string basis, ChatLinkRoster? foot, CancellationToken ct,
        bool withCost = false, int proposalsListed = ProposalsListed, bool everyPitch = false)
    {
        var readAt = time.GetUtcNow();

        var projects = await db.Projects.AsNoTracking().BoardsOnly()
            .Where(p => projectId == null || p.Id == projectId)
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name, p.ShapingDailyLimit, p.AgentAllowancePerDay, p.AgentAllowanceSetBy })
            .ToListAsync(ct);
        var projectIds = projects.Select(p => p.Id).ToList();

        var areas = await db.Areas.AsNoTracking().Where(a => projectIds.Contains(a.ProjectId)).ToListAsync(ct);
        var numbers = await AreaNumberReads.LatestAsync(db, [.. projectIds], [.. areas.Select(a => a.Id)], ct);
        var goalOf = areas.ToDictionary(a => a.Id, a => a.GoalLevel);

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && c.Level != null && projectIds.Contains(c.Area!.ProjectId))
            .Select(c => new
            {
                c.Id,
                AreaId = c.AreaId!.Value,
                Level = c.Level!.Value,
                c.PlacedByKey,
                c.Name,
                c.Statement,
                c.HowToTell,
                AmbitionProjectKey = c.Issue!.Project!.Key,
                AmbitionNumber = (int?)c.Issue!.Number,
                AmbitionTitle = c.Issue!.Title,
                AmbitionId = c.IssueId,
                AmbitionProjectId = (int?)c.Issue!.ProjectId,
                AmbitionStatusId = (int?)c.Issue!.StatusId,
                AmbitionCreatedBy = c.Issue!.CreatedBy,
                AmbitionStartedAt = c.Issue!.StartedAt,
            })
            .ToListAsync(ct);
        capabilities = capabilities.Where(c => ReadinessScale.IsWritable(c.Level)).ToList();

        var ids = capabilities.Select(c => c.Id).ToList();
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, ids, ct);

        bool Holds(long id) => newest.GetValueOrDefault(id)?.Verdict == EfHatchCapabilityVerdict.Holds;

        var stoppedHolding = await StoppedHoldingAsync(db, ids.Where(id => !Holds(id)).ToList(), ct);
        var serving = await ServingAsync(db, ids, ct);
        var cost = withCost ? await CostsAsync(db, areas.Select(a => a.Id).ToList(), capabilities.Select(c => (c.Id, c.AreaId)).ToList(), serving, ct) : null;
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        // Only the asks that can still say something: waiting, filed inside the day the limit counts, or with a
        // ticket still open. So the rows read do not grow with every shaping ever filed.
        var openColumns = ShapingStanding.OpenColumnIds(statuses);
        var dayAgo = readAt - FeedVerdict.Day;
        var shapings = await db.AreaShapings.AsNoTracking()
            .Where(s => projectIds.Contains(s.ProjectId)
                && (s.IssueId == null || s.FiledAt > dayAgo || openColumns.Contains(s.Issue!.StatusId)))
            .Select(s => new
            {
                s.Id,
                s.ProjectId,
                s.AreaId,
                s.RequestedBy,
                s.RequestedAt,
                s.IssueId,
                s.FiledAt,
                StatusId = (int?)s.Issue!.StatusId,
                Number = (int?)s.Issue!.Number,
                ProjectKey = s.Issue!.Project!.Key,
            })
            .ToListAsync(ct);

        // Each waiting ask's place in its project's filing order, 1 first.
        var places = shapings
            .Where(s => s.IssueId is null)
            .GroupBy(s => s.ProjectId)
            .SelectMany(g => ShapingFiler
                .FilingOrder(g.Select(s => (s.Id, s.AreaId, s.RequestedAt)), areas.Where(a => a.ProjectId == g.Key))
                .Select((id, at) => (Id: id, Place: at + 1)))
            .ToDictionary(p => p.Id, p => p.Place);
        var shapingsOf = shapings.ToLookup(s => s.AreaId);

        // A waiting ask shows over one under way, because withdrawing acts on it first.
        ReadinessShapingDto? ShapingOf(long areaId)
        {
            var waiting = shapingsOf[areaId].Where(s => s.IssueId is null).OrderBy(s => places[s.Id]).FirstOrDefault();
            if (waiting is not null)
                return new ReadinessShapingDto("waiting", places[waiting.Id], null, ShapingFiler.AskedBy(waiting.RequestedBy), waiting.RequestedAt);

            var filed = shapingsOf[areaId]
                .Where(s => s.StatusId is { } status && openColumns.Contains(status))
                .OrderByDescending(s => s.FiledAt).ThenByDescending(s => s.Id)
                .FirstOrDefault();

            return filed is null
                ? null
                : new ReadinessShapingDto(
                    "under_way", null, IssueKey.Format(filed.ProjectKey, filed.Number!.Value), ShapingFiler.AskedBy(filed.RequestedBy), filed.RequestedAt);
        }

        ReadinessProjectShapingDto PaceOf(int id, string key, int dailyLimit)
        {
            var own = shapings.Where(s => s.ProjectId == id).ToList();
            var waiting = own.Count(s => s.IssueId is null);
            var verdict = ShapingVerdict.Judge(key, dailyLimit, own.Where(s => s.FiledAt is not null).Select(s => s.FiledAt!.Value).ToList(), waiting, readAt);
            var filedInDay = own.Count(s => s.FiledAt is { } at && at > dayAgo);
            return new ReadinessProjectShapingDto(dailyLimit, waiting, verdict.NextMayFileAt, filedInDay);
        }

        // Waiting on a person is asked of the open epics serving a capability that does not hold, so the
        // priority tree is read only when there is such an epic: a read with nothing to ask sends no more
        // statements than it did before. Open is as CapabilityStage.Of counts it: a column neither
        // terminal nor deferred.
        //
        // One caveat. The capability bar (AmbitionReads.OpenEpicsAsync) counts only open epics directly
        // under the capability's own ambition that serve its position; ServingAsync counts any epic linked
        // to the capability. They differ only for an epic linked across ambitions. Stage and WaitsOnPerson
        // here share one set of open epics, so the bar may differ from this read in that one case.
        var closed = statuses.Where(s => s.IsTerminal || s.IsDeferred).Select(s => s.Id).ToHashSet();
        List<Epic> OpenOf(long id) => (serving.GetValueOrDefault(id) ?? []).Where(e => !closed.Contains(e.StatusId)).ToList();

        var tree = capabilities.Any(c => !Holds(c.Id) && OpenOf(c.Id).Count > 0)
            ? await PriorityTree.ForReaderAsync(db, actors, ct)
            : null;

        var read = capabilities
            .OrderBy(c => c.Level).ThenBy(c => c.Id)
            .Select(c =>
            {
                var holds = Holds(c.Id);
                var epics = serving.GetValueOrDefault(c.Id) ?? [];
                var open = OpenOf(c.Id);
                var waits = tree is not null && !holds && open.Count > 0
                    && open.All(e => AmbitionReads.WaitingWhy(tree, e.Id, e.Held) is not null);

                var ambition = c.AmbitionId is { } ambitionId && c.AmbitionNumber is { } number
                    ? new AmbitionRef(ambitionId, c.AmbitionProjectId!.Value, c.AmbitionStatusId!.Value, number,
                        Dispatch.NothingToShape(c.AmbitionCreatedBy!, c.AmbitionStartedAt))
                    : null;

                // A draft is worked out on each read and stored nowhere: a key placed it, above its area's goal
                // or in an area with none, and it does not hold.
                var draft = c.PlacedByKey && !holds && (goalOf[c.AreaId] is not { } goal || c.Level > goal);

                return (AreaId: c.AreaId, PlacedByKey: c.PlacedByKey, Capability: new ReadinessCapabilityDto(
                    c.Id, CapabilityShortName.Of(c.Name, c.Statement), c.Statement, c.HowToTell, c.Level,
                    newest.GetValueOrDefault(c.Id)?.Verdict ?? EfHatchCapabilityVerdict.NotChecked,
                    CapabilityStage.Of(statuses, holds, epics.Select(e => e.StatusId).ToList()), waits,
                    newest.TryGetValue(c.Id, out var v) ? CapabilityWrites.MapVerdict(v) : null,
                    stoppedHolding.TryGetValue(c.Id, out var at) ? at : null,
                    c.AmbitionNumber is { } n ? IssueKey.Format(c.AmbitionProjectKey, n) : null,
                    c.AmbitionNumber is null ? null : c.AmbitionTitle,
                    epics.Select(e => new ReadinessServedByDto(e.Key, e.Title)).ToList(), c.Name, draft), Holds: holds, Ambition: ambition);
            })
            .ToLookup(r => r.AreaId);

        // Every level change of every area read, in the order each area's history runs: one statement however many areas.
        var history = (await db.AreaLevels.AsNoTracking()
                .Where(l => projectIds.Contains(l.ProjectId))
                .OrderBy(l => l.AreaId).ThenBy(l => l.At).ThenBy(l => l.Id)
                .Select(l => new { l.AreaId, l.Level, l.At })
                .ToListAsync(ct))
            .ToLookup(l => l.AreaId, l => (l.Level, l.At));

        var ladders = await LaddersAsync(db, projectIds, ct);

        // Only a project with a ladder climbs, so only those are asked: a read with none sends nothing for climbs.
        var laddered = ladders.Keys.Order().ToList();
        var climbing = await ClimbStanding.ReadAsync(db, laddered, ct);
        var leftOpen = await LeftOpenAsync(db, laddered, statuses, ct);
        var proposals = foot is null ? [] : await ProposalsAsync(db, ladders, everyPitch ? projectIds : [.. ladders.Keys], proposalsListed, ct);
        var starts = foot is null || laddered.Count == 0 ? null : await StartsAsync(db, laddered, readAt, ct);
        var owners = foot is null
            ? []
            : await ProjectAgentAllowance.OwnersAsync(
                db, actors, foot, statuses,
                [.. projects.Where(p => ladders.ContainsKey(p.Id) && p.AgentAllowanceSetBy is not null).Select(p => (p.Id, p.AgentAllowanceSetBy!.Value))],
                ct);
        var areaOfPitch = areas.Where(a => a.PitchId is not null).ToLookup(a => a.PitchId!.Value);
        var standingOf = climbing.Values.SelectMany(r => r.Climbs).ToDictionary(r => r.Area.Id);
        var turnPlaces = climbing.Values
            .SelectMany(r => r.Climbs
                .Where(c => c.Judgement.Waiting?.Why == ClimbWait.Turn)
                .Select((c, at) => (c.Area.Id, Place: at + 1)))
            .ToDictionary(p => p.Id, p => p.Place);

        ReadinessClimbDto ClimbOf(EfHatchArea area)
        {
            if (!standingOf.TryGetValue(area.Id, out var row))
                return new ReadinessClimbDto("at_rest", LeftOpen: leftOpen[area.Id].Any() ? leftOpen[area.Id].ToList() : null);

            var judged = row.Judgement;
            if (judged.End is not null) return new ReadinessClimbDto("at_rest", Open: true);
            if (judged.Waiting is { } wait)
                return wait.Why == ClimbWait.Turn
                    ? new ReadinessClimbDto("waiting", Open: true, Place: turnPlaces[area.Id])
                    : new ReadinessClimbDto("waiting", Open: true, Reason: wait.Sentence);

            var level = judged.Working ?? judged.Due;
            var key = level is { } at ? row.OpenKeys.GetValueOrDefault(at) : null;

            return new ReadinessClimbDto(
                "climbing", Open: true, Level: level, IssueKey: key,
                WorkKeys: key is null && level is { } due ? WorkOnBoard(area, row.Level!.Value, due, climbing[area.ProjectId].Ladder) : null);
        }

        // Why an ambition level has nothing filed: every capability up to it that does not hold has work behind it, and
        // no standard is still to be written, which is when the job files none. Null where the job has something to file.
        IReadOnlyList<string>? WorkOnBoard(EfHatchArea area, int areaLevel, int due, LadderDto ladder)
        {
            if (ladder.Levels.GetValueOrDefault(due.ToString(CultureInfo.InvariantCulture))?.Files != LadderFiles.Ambition) return null;

            var own = read[area.Id].Select(r => r.Capability).ToList();
            var held = own.Select(c => (c.Level, c.ShortName, c.Statement)).ToList();
            for (var level = areaLevel + 1; level <= due; level++)
            {
                var standards = ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture))?.Capabilities ?? [];
                if (standards.Any(s => s.Statement.Length > 0 && !ClimbJob.IsHeld(held, level, s))) return null;
            }

            var unheld = read[area.Id].Where(r => !r.Holds && r.Capability.Level <= due).Select(r => r.Capability).ToList();
            if (unheld.Any(c => !HasWorkBehind(c))) return null;

            var keys = unheld
                .SelectMany(c => c.AmbitionKey is { } ambition ? [ambition] : c.ServedBy.Select(e => e.Key))
                .Distinct()
                .ToList();
            return keys.Count == 0 ? null : keys;
        }

        var hasChildren = areas.Where(a => a.ParentId is not null).Select(a => a.ParentId!.Value).ToHashSet();

        int? LevelOf(EfHatchArea area) =>
            AreaLevel.OfAreaDrafts(read[area.Id].Select(r => (r.Capability.Level, r.Holds, r.PlacedByKey)).ToList(), hasChildren.Contains(area.Id));

        // The ambitions driving a capability in some goal's gap: the only ones whose stage is asked. A read where
        // none does sends no statement for them.
        var driving = areas
            .Where(a => a.GoalLevel is not null && LevelOf(a) is not null)
            .SelectMany(a => GapOf(a.GoalLevel!.Value, LevelOf(a)!.Value, read[a.Id].Select(r => (r.Capability, r.Holds, r.Ambition)).ToList()))
            .Where(r => r.Ambition is not null)
            .Select(r => r.Ambition!)
            .DistinctBy(a => a.Id)
            .ToList();
        var stages = await AmbitionStagesAsync(db, driving, statuses, projectIds, ct);

        ReadinessAreaDto Map(EfHatchArea area)
        {
            var ladder = ladders.GetValueOrDefault(area.ProjectId);
            var own = read[area.Id].ToList();
            var capabilitiesOf = own.Select(r => r.Capability).ToList();
            var standing = own.Select(r => (r.Capability.Level, r.Holds)).ToList();

            // A note is stale once the level moved after it was saved; the rows are the ones already read.
            var noteStale = area.NoteAt is { } noteAt && history[area.Id].Any(h => h.At > noteAt);

            // An area with areas under it and nothing of its own is a heading: it has no level.
            if (LevelOf(area) is not { } level)
                return new(area.Id, area.ProjectId, area.ParentId, area.Name, area.Summary, null, null, null, null, capabilitiesOf,
                    Note: area.Note, NoteBy: area.NoteBy, NoteAt: area.NoteAt, NoteStale: noteStale, Numbers: numbers[area.Id].ToList(),
                    Shaping: ShapingOf(area.Id), Cost: cost?.OfArea(area.Id));

            var stoppedAt = AreaLevel.StoppedAt(standing);
            var (then, movedAt) = Moved(history[area.Id].Select(h => (h.Level, h.At)).ToList(), level, since);

            var stops = stoppedAt is { } first
                ? new ReadinessStopDto(
                    first, LevelName(ladder, first),
                    own.Where(r => !r.Holds && r.Capability.Level == first)
                        .Select(r => new ReadinessBlockerDto(r.Capability.Id, r.Capability.ShortName, r.Capability.State, r.Capability.Draft))
                        .ToList())
                : null;

            var stage = ReadinessScale.StageOf(level);

            return new(area.Id, area.ProjectId, area.ParentId, area.Name, area.Summary,
                level, LevelName(ladder, level), stage, stops, capabilitiesOf,
                then, movedAt, GoalOf(area, level, own.Select(r => (r.Capability, r.Holds, r.Ambition)).ToList(), readAt, stages, ladder),
                area.Note, area.NoteBy, area.NoteAt, noteStale, numbers[area.Id].ToList(), StageName(ladder, stage), ShapingOf(area.Id),
                ladder is null ? null : ClimbOf(area), cost?.OfArea(area.Id));
        }

        var dtos = projects.Select(p =>
        {
            var listed = ladders.ContainsKey(p.Id) ? proposals.GetValueOrDefault(p.Id) : null;

            ReadinessAllowanceDto? allowance = null;
            List<ReadinessStartedPitchDto>? started = null;
            if (starts is not null && ladders.ContainsKey(p.Id))
            {
                var own = starts[p.Id].ToList();
                var holds = owners.TryGetValue(p.Id, out var owner);
                allowance = new ReadinessAllowanceDto(
                    p.AgentAllowancePerDay,
                    // The count a key's yes is held to.
                    own.Count(s => s.At > readAt - ProjectAgentAllowance.Window),
                    holds ? ShapingFiler.AskedBy(owner.Name) : null,
                    !holds && p.AgentAllowanceSetBy is not null);
                started = own
                    .Select(s =>
                    {
                        var area = areaOfPitch[s.PitchId].FirstOrDefault();
                        return new ReadinessStartedPitchDto(s.PitchId, s.Title, s.Actor, s.Call, s.Reason, s.At, area?.Id, area?.Name);
                    })
                    .ToList();
            }

            return new ReadinessProjectDto(
                p.Id, p.Key, p.Name, Ordered(areas.Where(a => a.ProjectId == p.Id)).Select(Map).ToList(), ladders.GetValueOrDefault(p.Id),
                PaceOf(p.Id, p.Key, p.ShapingDailyLimit), listed?.Listed, listed?.More,
                cost?.OfProject(areas.Where(a => a.ProjectId == p.Id).Select(a => a.Id)),
                cost is null ? null : ReadinessLevelCosts.Usual(
                    areas.Where(a => a.ProjectId == p.Id).Select(a =>
                        ((IReadOnlyList<(int Level, DateTimeOffset At)>)history[a.Id].Select(h => (h.Level, h.At)).ToList(),
                            cost.OfArea(a.Id).ByLevel)),
                    readAt),
                allowance, started);
        }).ToList();

        var dto = new ReadinessDto(readAt, since, basis, ReadinessScale.Levels, ReadinessScale.Stages, dtos,
            cost is null ? null : ReadinessLevelCosts.Days);

        return new Stood(
            dto, history,
            standingOf.Where(s => s.Value.Judgement.Waiting is not null).ToDictionary(s => s.Key, s => s.Value.Judgement.Waiting!.Why),
            climbing,
            proposals.Where(p => !ladders.ContainsKey(p.Key)).ToDictionary(p => p.Key, p => p.Value.Listed));
    }

    /// <summary>A read, and what it worked out that the page does not carry.</summary>
    /// <param name="History">Each area's level changes, oldest first, by area id.</param>
    /// <param name="WaitWhy">Why each waiting climb waits, one of the <see cref="ClimbWait"/> words, by area id.</param>
    /// <param name="Standing">Each laddered project's climbs as <see cref="ClimbStanding"/> read them, by project id.</param>
    /// <param name="LadderlessPitches">
    /// The waiting pitches of each project with no ladder, by project id, where the read asked for every pitch; empty
    /// otherwise. Their level is 0 and their level name empty: no ladder names one, and the list does not send either.
    /// </param>
    internal sealed record Stood(
        ReadinessDto Read, ILookup<long, (int Level, DateTimeOffset At)> History, IReadOnlyDictionary<long, string> WaitWhy,
        IReadOnlyDictionary<int, ClimbStandingRead> Standing,
        IReadOnlyDictionary<int, IReadOnlyList<ReadinessProposalDto>> LadderlessPitches);

    /// <summary>
    /// The issues each area's newest climb left open, by area id: only where that climb ended by lowering or clearing its
    /// goal, and only an issue in a column neither terminal nor deferred, by level then number. One statement for every
    /// project, and none where no project is given.
    /// </summary>
    private static async Task<ILookup<long, string>> LeftOpenAsync(
        HatchContext db, List<int> projectIds, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        if (projectIds.Count == 0) return Enumerable.Empty<(long, string)>().ToLookup(r => r.Item1, r => r.Item2);

        var open = statuses.Where(s => !s.IsTerminal && !s.IsDeferred).Select(s => s.Id).ToList();
        var rows = await (
                from filed in db.AreaClimbIssues.AsNoTracking()
                join climb in db.AreaClimbs on filed.ClimbId equals climb.Id
                join issue in db.Issues on filed.IssueId equals issue.Id
                where projectIds.Contains(filed.ProjectId)
                      && (climb.EndedWhy == EfHatchAreaClimb.Lowered || climb.EndedWhy == EfHatchAreaClimb.Cleared)
                      && !db.AreaClimbs.Any(n => n.AreaId == climb.AreaId && n.StartedAt > climb.StartedAt)
                      && open.Contains(issue.StatusId)
                orderby filed.Level, issue.Number
                select new { filed.AreaId, ProjectKey = issue.Project!.Key, issue.Number })
            .ToListAsync(ct);

        return rows.ToLookup(r => r.AreaId, r => IssueKey.Format(r.ProjectKey, r.Number));
    }

    /// <summary>The ladder of each project given that has one with something in it, by project id. One statement.</summary>
    private static async Task<Dictionary<int, ReadinessLadderDto>> LaddersAsync(HatchContext db, List<int> projectIds, CancellationToken ct)
    {
        var rows = await db.ProjectLadders.AsNoTracking().Where(l => projectIds.Contains(l.ProjectId)).ToListAsync(ct);

        return rows
            .Select(row => (row.ProjectId, row.Version, Ladder: LadderWrites.Read(row)))
            .Where(r => !LadderDto.IsEmpty(r.Ladder))
            .ToDictionary(r => r.ProjectId, r => LadderOf(r.Version, r.Ladder));
    }

    /// <summary>A normalised ladder with every stage and level filled: the house words stand where it is blank.</summary>
    private static ReadinessLadderDto LadderOf(int version, LadderDto ladder) =>
        new(
            version,
            ReadinessScale.Stages
                .Select(s => new ReadinessLadderStageDto(s.Name, ladder.Stages.GetValueOrDefault(s.Name.ToLowerInvariant()) ?? s.Name))
                .ToList(),
            ReadinessScale.Levels
                .Where(l => ReadinessScale.IsWritable(l.Level))
                .Select(l =>
                {
                    var own = ladder.Levels.GetValueOrDefault(l.Level.ToString(CultureInfo.InvariantCulture));
                    return new ReadinessLadderLevelDto(
                        l.Level, own?.Name ?? l.Name, own?.Meaning ?? l.Meaning, own?.Name is not null, own?.Meaning is not null,
                        own?.Files ?? LadderFiles.None, own?.Design == true, own?.PreApproved == true);
                })
                .ToList());

    /// <summary>
    /// The waiting pitches of each project given, by project id: an entry for every one of them, empty where
    /// none waits. The project's own come first, then those from outside; within each, the agents' pick first (yes plus
    /// yes with design, less no), then the older. Two statements however many wait, neither reading a body, and none
    /// where no project is given. A project with no entry in <paramref name="ladders"/> reads level 0 with no name:
    /// only the server sees that, the list leaves both out.
    /// </summary>
    private static async Task<Dictionary<int, Proposals>> ProposalsAsync(
        HatchContext db, Dictionary<int, ReadinessLadderDto> ladders, List<int> given, int listedAtMost, CancellationToken ct)
    {
        if (given.Count == 0) return [];

        var projectIds = given.Order().ToList();
        var waiting = await db.Pitches.AsNoTracking()
            .Where(p => p.State == PitchStates.Waiting && projectIds.Contains(p.ProjectId))
            .Select(p => new { p.Id, p.ProjectId, p.Title, p.SourceKind, p.Source, p.Asked, p.CreatedAt })
            .ToListAsync(ct);
        var calls = (await db.PitchVerdicts.AsNoTracking().LatestByKey()
                .Where(v => v.Pitch!.State == PitchStates.Waiting && projectIds.Contains(v.Pitch!.ProjectId))
                .GroupBy(v => new { v.PitchId, v.Call })
                .Select(g => new { g.Key.PitchId, g.Key.Call, Count = g.Count() })
                .ToListAsync(ct))
            .ToLookup(c => c.PitchId);

        PitchAgentsDto AgentsOf(long id)
        {
            int Counted(string call) => calls[id].Where(c => c.Call == call).Sum(c => c.Count);
            return new PitchAgentsDto(Counted(PitchCalls.Yes), Counted(PitchCalls.YesDesign), Counted(PitchCalls.No));
        }

        var rows = waiting.Select(p => (Pitch: p, Agents: AgentsOf(p.Id))).ToLookup(r => r.Pitch.ProjectId);

        return projectIds.ToDictionary(
            id => id,
            id =>
            {
                var listed = rows[id]
                    .OrderBy(r => r.Pitch.SourceKind == PitchSourceKinds.Outside)
                    .ThenByDescending(r => r.Agents.Yes + r.Agents.YesDesign - r.Agents.No)
                    .ThenBy(r => r.Pitch.CreatedAt).ThenBy(r => r.Pitch.Id)
                    .Take(listedAtMost)
                    .Select(r =>
                    {
                        var laddered = ladders.TryGetValue(id, out var ladder);
                        var level = !laddered ? 0 : r.Pitch.SourceKind == PitchSourceKinds.Outside ? 1 : 2;
                        var source = r.Pitch.SourceKind is PitchSourceKinds.Person or PitchSourceKinds.Key
                            ? ShapingFiler.AskedBy(r.Pitch.Source)
                            : r.Pitch.Source;

                        return new ReadinessProposalDto(
                            r.Pitch.Id, r.Pitch.Title, r.Pitch.SourceKind, source, r.Pitch.Asked, r.Pitch.CreatedAt, r.Agents,
                            level, laddered ? LevelName(ladder, level) : "");
                    })
                    .ToList();

                return new Proposals(listed, rows[id].Count() - listed.Count);
            });
    }

    /// <summary>
    /// The pitches a key's yes started in the projects given in the last seven days, by project id, newest first. One
    /// statement however many, reading no body.
    /// </summary>
    private static async Task<ILookup<int, Start>> StartsAsync(HatchContext db, List<int> projectIds, DateTimeOffset readAt, CancellationToken ct)
    {
        var from = readAt - StartsListed;
        var rows = await db.PitchVerdicts.AsNoTracking()
            .Where(v => v.Started && v.At > from && projectIds.Contains(v.Pitch!.ProjectId))
            .OrderByDescending(v => v.At).ThenByDescending(v => v.Id)
            .Select(v => new Start(v.Pitch!.ProjectId, v.PitchId, v.Pitch!.Title, v.Actor, v.Call, v.Reason, v.At))
            .ToListAsync(ct);

        return rows.ToLookup(r => r.ProjectId);
    }

    /// <summary>A level's name in a project: its ladder's, else the house name. Level 0 is no ladder's to name.</summary>
    private static string LevelName(ReadinessLadderDto? ladder, int level) =>
        ladder?.Levels.FirstOrDefault(l => l.Level == level)?.Name ?? ReadinessScale.Levels[level].Name;

    /// <summary>A house stage's name in a project: its ladder's, else the house word.</summary>
    private static string StageName(ReadinessLadderDto? ladder, string stage) =>
        ladder?.Stages.First(s => s.Stage == stage).Name ?? stage;

    /// <summary>One ambition driving a capability: what its stage needs of the row.</summary>
    private sealed record AmbitionRef(long Id, int ProjectId, int StatusId, int Number, bool NothingToShape);

    /// <summary>
    /// The area's own capabilities that do not hold, above its level and up to the goal, in the order
    /// <paramref name="own"/> already has. The one place the gap is decided.
    /// </summary>
    private static List<(ReadinessCapabilityDto Capability, bool Holds, AmbitionRef? Ambition)> GapOf(
        int goal, int level, IReadOnlyList<(ReadinessCapabilityDto Capability, bool Holds, AmbitionRef? Ambition)> own) =>
        own.Where(r => !r.Holds && r.Capability.Level > level && r.Capability.Level <= goal).ToList();

    /// <summary>
    /// A gap capability has work behind it where an ambition drives it or an open epic serves it. One rule, here:
    /// <see cref="AreaSlotController"/> takes on exactly the capabilities this says are not.
    /// </summary>
    internal static bool HasWorkBehind(ReadinessCapabilityDto capability) =>
        HasWorkBehind(capability.AmbitionKey is not null, capability.Stage);

    /// <summary><see cref="HasWorkBehind(ReadinessCapabilityDto)"/> for a reader that holds no read DTO.</summary>
    internal static bool HasWorkBehind(bool drivenByAmbition, string stage) =>
        drivenByAmbition || stage != CapabilityStage.NotStarted;

    /// <summary>
    /// The area's goal and the gap to it, or null where it has none. Past its date is <c>By</c> before the read's UTC day
    /// and the goal unmet: the day itself is not past. The gap is the area's own capabilities that do not hold, above
    /// its level and up to the goal, in the order <paramref name="own"/> already has. Reads no row of its own.
    /// </summary>
    /// <param name="stages">The stage of each ambition driving a capability in some gap, by id.</param>
    private static ReadinessGoalDto? GoalOf(
        EfHatchArea area, int level, IReadOnlyList<(ReadinessCapabilityDto Capability, bool Holds, AmbitionRef? Ambition)> own,
        DateTimeOffset readAt, IReadOnlyDictionary<long, string> stages, ReadinessLadderDto? ladder)
    {
        if (area.GoalLevel is not { } goal) return null;

        var met = level >= goal;
        var pastDate = !met && area.GoalBy is { } by && by < DateOnly.FromDateTime(readAt.UtcDateTime);
        var rows = GapOf(goal, level, own);
        var gap = rows
            .Select(r => new ReadinessGapDto(
                r.Capability.Id, r.Capability.ShortName, r.Capability.Level, r.Capability.State, r.Capability.Stage, HasWorkBehind(r.Capability)))
            .ToList();

        // The ambition driving most of the gap; a tie goes to the lowest number. Derived here on each read, stored nowhere.
        var board = rows
            .Where(r => r.Ambition is not null)
            .GroupBy(r => r.Ambition!.Id)
            .Select(g => (First: g.First(), Count: g.Count()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.First.Ambition!.Number).ThenBy(g => g.First.Ambition!.Id)
            .Select(g => new ReadinessGoalBoardDto(
                g.First.Capability.AmbitionKey!, g.First.Capability.AmbitionTitle ?? "", stages.GetValueOrDefault(g.First.Ambition!.Id, "")))
            .FirstOrDefault();

        return new ReadinessGoalDto(
            goal, LevelName(ladder, goal), area.GoalBy, met, pastDate,
            !own.Any(r => r.Capability.Level >= goal && !r.Capability.Draft), gap, board);
    }

    /// <summary>
    /// The stage of each ambition given, as <see cref="AmbitionStage.Of"/> tells it for a board that has spent no
    /// budget: its capabilities counted, the ones that hold among them, and the column that shapes ambitions in its
    /// project. Three statements, and none where no ambition is given.
    /// </summary>
    private static async Task<Dictionary<long, string>> AmbitionStagesAsync(
        HatchContext db, List<AmbitionRef> ambitions, List<EfHatchStatus> statuses, List<int> projectIds, CancellationToken ct)
    {
        if (ambitions.Count == 0) return [];

        var ids = ambitions.Select(a => a.Id).ToList();
        var own = await db.Capabilities.AsNoTracking()
            .Where(c => c.IssueId != null && ids.Contains(c.IssueId.Value))
            .Select(c => new { c.Id, IssueId = c.IssueId!.Value })
            .ToListAsync(ct);
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, own.Select(c => c.Id), ct);
        var playbooks = await db.Playbooks.AsNoTracking()
            .Where(p => p.ProjectId == null || projectIds.Contains(p.ProjectId.Value))
            .ToListAsync(ct);
        var byId = statuses.ToDictionary(s => s.Id);

        return ambitions.ToDictionary(
            a => a.Id,
            a =>
            {
                var mine = own.Where(c => c.IssueId == a.Id).ToList();
                var holds = mine.Count(c => newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds);
                var shaping = Dispatch.MatchShapingPress(playbooks, a.ProjectId);

                return AmbitionStage.Of(
                    byId[a.StatusId], statuses, mine.Count, holds,
                    shaping is null ? null : byId.GetValueOrDefault(shaping.FromStatusId)?.Id,
                    budgetSpent: false, passFold: null, nothingToShape: a.NothingToShape).Stage;
            });
    }

    /// <summary>
    /// The level an area stood at on <paramref name="since"/> and when it last moved off it. The level then is
    /// the last row at or before <paramref name="since"/>, else the first row (the area came after); the area has
    /// moved where its newest row is after <paramref name="since"/> and the level then is not the level now, so
    /// a rise and a fall back answer null. No rows - nothing recorded yet - answers null for both.
    /// </summary>
    internal static (int? Then, DateTimeOffset? MovedAt) Moved(IReadOnlyList<(int Level, DateTimeOffset At)> rows, int now, DateTimeOffset since)
    {
        if (rows.Count == 0) return (null, null);

        var held = -1;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].At <= since) held = i;

        var then = rows[Math.Max(held, 0)];
        var newest = rows[^1];

        return (then.Level, newest.At > since && then.Level != now ? newest.At : null);
    }

    /// <summary>A project's areas as <see cref="AreaWrites.ReadAsync"/> orders them: each top-level area, then those under it.</summary>
    internal static IEnumerable<EfHatchArea> Ordered(IEnumerable<EfHatchArea> rows)
    {
        var all = rows.ToList();
        var children = all.Where(r => r.ParentId is not null).ToLookup(r => r.ParentId!.Value);

        static IEnumerable<EfHatchArea> Siblings(IEnumerable<EfHatchArea> s) => s.OrderBy(r => r.Position).ThenBy(r => r.Id);

        foreach (var top in Siblings(all.Where(r => r.ParentId is null)))
        {
            yield return top;
            foreach (var child in Siblings(children[top.Id])) yield return child;
        }
    }

    /// <summary>
    /// When each capability given stopped holding: the instant of its first verdict after its newest
    /// holding one. A capability that never held has no such verdict and is absent. One query, and
    /// none at all where every capability holds.
    /// </summary>
    private static async Task<Dictionary<long, DateTimeOffset>> StoppedHoldingAsync(HatchContext db, List<long> capabilityIds, CancellationToken ct)
    {
        if (capabilityIds.Count == 0) return [];

        // A capability that never held has a null newest holding id, which no verdict is above.
        var after = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => capabilityIds.Contains(v.CapabilityId))
            .Where(v => v.Id > db.CapabilityVerdicts
                .Where(h => h.CapabilityId == v.CapabilityId && h.Verdict == EfHatchCapabilityVerdict.Holds)
                .Max(h => (long?)h.Id))
            .Select(v => new { v.CapabilityId, v.Id, v.CreatedAt })
            .ToListAsync(ct);

        return after
            .GroupBy(v => v.CapabilityId)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.Id).First().CreatedAt);
    }

    /// <summary>
    /// What each area's work has cost, from the sets of issues <see cref="CostsAsync"/> counted for it and the level it
    /// read for those a climb filed.
    /// </summary>
    private sealed class AreaCosts(
        Dictionary<long, HashSet<long>> sets, Dictionary<long, Dictionary<long, int>> levels,
        Dictionary<long, (decimal Spent, int Unpriced)> byIssue)
    {
        private ReadinessCostDto Sum(IEnumerable<long> ids)
        {
            var spent = 0m;
            var unpriced = 0;
            foreach (var id in ids)
            {
                if (!byIssue.TryGetValue(id, out var row)) continue;
                spent += row.Spent;
                unpriced += row.Unpriced;
            }

            return new ReadinessCostDto(spent, unpriced);
        }

        /// <summary>
        /// One area's own work, and the same split by level: ascending, then the part with no level. Only an issue with
        /// a session makes an entry. An area nothing counts toward reads zero and no entry.
        /// </summary>
        internal ReadinessAreaCostDto OfArea(long areaId)
        {
            var set = sets.GetValueOrDefault(areaId) ?? [];
            var total = Sum(set);
            var levelOf = levels.GetValueOrDefault(areaId) ?? [];

            var byLevel = set
                .Where(byIssue.ContainsKey)
                .GroupBy(id => levelOf.TryGetValue(id, out var level) ? level : (int?)null)
                .OrderBy(g => g.Key is null).ThenBy(g => g.Key)
                .Select(g =>
                {
                    var sum = Sum(g);
                    return new ReadinessLevelCostDto(g.Key, sum.SpentUsd, sum.UnpricedSessions);
                })
                .ToList();

            return new ReadinessAreaCostDto(total.SpentUsd, total.UnpricedSessions, byLevel);
        }

        /// <summary>A project's work: the areas' issues joined, so one two areas count is counted once.</summary>
        internal ReadinessCostDto OfProject(IEnumerable<long> areaIds) =>
            Sum(areaIds.SelectMany(id => sets.GetValueOrDefault(id) ?? []).ToHashSet());
    }

    /// <summary>
    /// What each area's work has cost. An area counts every issue a climb filed for it and every epic serving one of its
    /// capabilities, each with everything beneath it at any depth, joined by id so each issue is counted once. Nothing
    /// rolls up from an area under it. An issue's level is that of the nearest issue, itself or above it, that a climb
    /// filed for that area, and it has none where there is no such issue. The tree and the work log are read through no
    /// query filter and on boards only, as <see cref="AmbitionBudget.SpentAsync"/> reads them: a session in a project the
    /// reader cannot see still counts, and only totals leave. Three statements however many areas, and none where no area
    /// has an issue to count from.
    /// </summary>
    private static async Task<AreaCosts> CostsAsync(
        HatchContext db, List<long> areaIds, List<(long Id, long AreaId)> capabilities,
        Dictionary<long, List<Epic>> serving, CancellationToken ct)
    {
        var roots = new Dictionary<long, HashSet<long>>();
        var filed = areaIds.Count == 0
            ? []
            : await db.AreaClimbIssues.AsNoTracking()
                .Where(f => areaIds.Contains(f.AreaId))
                .Select(f => new { f.AreaId, f.IssueId, f.Level })
                .ToListAsync(ct);
        foreach (var f in filed) Of(f.AreaId).Add(f.IssueId);

        foreach (var (id, areaId) in capabilities)
            foreach (var epic in serving.GetValueOrDefault(id) ?? [])
                Of(areaId).Add(epic.Id);

        HashSet<long> Of(long areaId) => roots.TryGetValue(areaId, out var set) ? set : roots[areaId] = [];

        if (roots.Values.All(r => r.Count == 0)) return new AreaCosts([], [], []);

        var descend = await AmbitionBudget.DescendantsAsync(db, ct);
        var sets = roots.ToDictionary(r => r.Key, r => r.Value.SelectMany(root => descend(root)).Concat(r.Value).ToHashSet());
        var ids = sets.Values.SelectMany(s => s).Distinct().ToList();

        // Each filed issue writes its level over itself and everything beneath it, the largest subtree first, so the
        // nearest filed issue above any one issue has the smallest and writes last.
        var levels = filed.GroupBy(f => f.AreaId).ToDictionary(
            area => area.Key,
            area =>
            {
                var levelOf = new Dictionary<long, int>();
                foreach (var (level, subtree) in area
                             .Select(f => (f.Level, Subtree: descend(f.IssueId).Append(f.IssueId).ToList()))
                             .OrderByDescending(f => f.Subtree.Count))
                    foreach (var id in subtree)
                        levelOf[id] = level;
                return levelOf;
            });

        var rows = await db.WorkLog.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(w => ids.Contains(w.IssueId))
            .GroupBy(w => w.IssueId)
            .Select(g => new { IssueId = g.Key, Spent = g.Sum(w => w.CostUsd ?? 0m), Unpriced = g.Count(w => w.CostUsd == null) })
            .ToListAsync(ct);

        return new AreaCosts(sets, levels, rows.ToDictionary(r => r.IssueId, r => (r.Spent, r.Unpriced)));
    }

    /// <summary>One project's proposals: those listed, and how many more wait.</summary>
    private sealed record Proposals(IReadOnlyList<ReadinessProposalDto> Listed, int More);

    /// <summary>One start on the allowance, as <see cref="StartsAsync"/> reads it.</summary>
    private sealed record Start(int ProjectId, long PitchId, string Title, string Actor, string Call, string? Reason, DateTimeOffset At);

    private sealed record Epic(long Id, string Key, string Title, int StatusId, bool Held);

    /// <summary>The epics serving each capability given, in key order: the key, title and column of each.</summary>
    private static async Task<Dictionary<long, List<Epic>>> ServingAsync(HatchContext db, List<long> capabilityIds, CancellationToken ct)
    {
        if (capabilityIds.Count == 0) return [];

        var rows = await db.CapabilityLinks.AsNoTracking()
            .Where(l => capabilityIds.Contains(l.CapabilityId))
            .OrderBy(l => l.Issue!.Project!.Key).ThenBy(l => l.Issue!.Number)
            .Select(l => new { l.CapabilityId, l.Issue!.Id, ProjectKey = l.Issue!.Project!.Key, l.Issue!.Number, l.Issue!.Title, l.Issue!.StatusId, l.Issue!.Held })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.CapabilityId)
            .ToDictionary(g => g.Key, g => g.Select(r => new Epic(r.Id, IssueKey.Format(r.ProjectKey, r.Number), r.Title, r.StatusId, r.Held)).ToList());
    }
}
