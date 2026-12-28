using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What every capability route shares: the writes, their rules, and the reads
/// and mapping. A capability belongs to a project and an ambition may drive it,
/// so three controllers write the same rows - <see cref="IssueCapabilitiesController"/>
/// through an ambition, <see cref="ProjectCapabilitiesController"/> with none, and
/// <see cref="CapabilitiesController"/> by id - and each calls here.
/// </summary>
/// <remarks>
/// A write takes the row and its ambition, or null for a capability no ambition
/// drives. Each writes a <see cref="EfHatchProjectEvent"/>; with an ambition it
/// also writes the issue event the ambition's change reading needs, exactly as it
/// always has. The key gate is the caller's to apply, and only where an ambition
/// drives the row: <see cref="GateAsync"/>. The area's goal is checked here, in each write, since it reads
/// the row's own placement and the one asked for (<see cref="GateEndsAsync"/>). A reorder is not here: it changes no
/// capability and writes no project history.
/// </remarks>
internal static class CapabilityWrites
{
    /// <summary>
    /// The project a capability belongs to: its own, or - on a row an older build
    /// inserted with none - its ambition's. Reads the row's <c>Issue</c> only when
    /// it has to, so a caller that loaded neither passes the ambition.
    /// </summary>
    internal static int ProjectOf(EfHatchCapability row, EfHatchIssue? ambition) =>
        row.ProjectId ?? ambition?.ProjectId ?? row.Issue?.ProjectId
        ?? throw new InvalidOperationException($"capability {row.Id} belongs to no project");

    /// <summary>The position, which reads null where no ambition drives the row, whatever the column holds.</summary>
    internal static int? PositionOf(EfHatchCapability row) => row.IssueId is null ? null : row.Position;

    // ---- the gate and the validation ----

    /// <summary>
    /// A key, not a person, and only once the ambition has reached the
    /// implementation column, passed it, or been deferred. What an ambition
    /// asks for is settled before work on it starts; after that, changing it
    /// is a person's call. Reads are never gated. A person is never refused
    /// here. Checked in the action rather than left to <c>RoleGate</c>, for
    /// <see cref="IssuesController"/>'s reason: these routes have to go on
    /// accepting a key. A capability no ambition drives is never gated.
    /// </summary>
    internal static async Task<ObjectResult?> GateAsync(HatchContext db, ICallerIdentity caller, EfHatchIssue issue, CancellationToken ct)
    {
        if (!await caller.IsProgramAsync(ct)) return null;

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        if (statuses.Any(s => s.Id == issue.StatusId && s.IsDeferred))
            return Forbidden("writing a capability on a deferred ambition is a person's call, not an agent's");

        return Columns.AtOrPastImplementation(statuses, issue.StatusId)
            ? Forbidden("writing a capability past the implementation column is a person's call, not an agent's")
            : null;
    }

    /// <summary>
    /// A key, and a write that touches an (area, level) at or below that area's goal: whatever it asks
    /// of the row, a person decides. An end is where the row stands, or is put - a move touches both, and
    /// is refused out of the goal's range as it is into it. An area with no goal has no such level, and a
    /// capability in no area is never gated. Checked once the placement is known to be good, so a bad area
    /// is a 400 first. A person is never refused, and a verdict is not gated by it.
    /// </summary>
    private static async Task<ObjectResult?> GateEndsAsync(
        HatchContext db, ICallerIdentity caller, IEnumerable<(long? AreaId, int? Level)> ends, CancellationToken ct)
    {
        var touched = ends
            .Where(e => e.AreaId is not null && e.Level is not null)
            .Select(e => (AreaId: e.AreaId!.Value, Level: e.Level!.Value))
            .Distinct()
            .ToList();
        if (touched.Count == 0 || !await caller.IsProgramAsync(ct)) return null;

        var ids = touched.Select(e => e.AreaId).Distinct().ToList();
        var areas = (await db.Areas.AsNoTracking()
                .Where(a => ids.Contains(a.Id) && a.GoalLevel != null)
                .Select(a => new { a.Id, a.Name, a.ProjectId, Goal = a.GoalLevel!.Value })
                .ToListAsync(ct))
            .ToDictionary(a => a.Id);

        foreach (var (areaId, level) in touched)
        {
            if (!areas.TryGetValue(areaId, out var area) || level > area.Goal) continue;

            // The word the project's readers use for a level: its own ladder's, or the house TRL.
            var ladder = await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == area.ProjectId, ct);
            var label = ladder is not null && !LadderDto.IsEmpty(LadderWrites.Read(ladder)) ? "Level" : "TRL";

            return Forbidden($"{label} {level} is within {area.Name}'s goal of {label} {area.Goal}, so writing there is a person's call, not an agent's");
        }

        return null;
    }

    /// <summary>
    /// A placement as sent: both set, or both null. The area must be one of the project's, the level
    /// 1 to 9.
    /// </summary>
    private static async Task<BadRequestObjectResult?> CheckPlacementAsync(HatchContext db, int projectId, long? areaId, int? level, CancellationToken ct)
    {
        if ((areaId is null) != (level is null))
            return new("areaId and level go together: set both, or send both as null");
        if (areaId is null) return null;

        if (!ReadinessScale.IsWritable(level!.Value))
            return new($"a level is a whole number from {ReadinessScale.MinLevel} to {ReadinessScale.MaxLevel}");
        if (!await db.Areas.AsNoTracking().AnyAsync(a => a.Id == areaId && a.ProjectId == projectId, ct))
            return new($"area {areaId} is not an area of this project");

        return null;
    }

    internal static ObjectResult Forbidden(string why) => new(why) { StatusCode = StatusCodes.Status403Forbidden };

    internal static BadRequestObjectResult? NotAnAmbition(EfHatchIssue issue, string key) =>
        issue.Type == "ambition" ? null : new($"only an ambition takes capabilities - {key} is a {issue.Type}");

    internal static BadRequestObjectResult? Blank(params string[] lines) =>
        lines.Any(string.IsNullOrWhiteSpace) ? new("a capability needs a statement and a how-to-tell line, and neither may be blank") : null;

    internal static BadRequestObjectResult? TooLong(string statement, string howToTell)
    {
        if (statement.Length > EfHatchCapability.MaxStatementLength)
            return new($"a statement is at most {EfHatchCapability.MaxStatementLength} characters");
        if (howToTell.Length > EfHatchCapability.MaxHowToTellLength)
            return new($"a how-to-tell line is at most {EfHatchCapability.MaxHowToTellLength} characters");
        return null;
    }

    /// <summary>The name trimmed, or null where it is left out or blank.</summary>
    internal static string? NameOrNull(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    internal static BadRequestObjectResult? BadName(string? name) =>
        name is not null && (name.Length > EfHatchCapability.MaxNameLength || name.Contains('\r') || name.Contains('\n'))
            ? new($"a name is one line of at most {EfHatchCapability.MaxNameLength} characters")
            : null;

    // ---- the writes ----

    /// <summary>
    /// Adds a capability to a project. With an ambition it goes at
    /// <paramref name="position"/> (the end where null) and the ambition's rows
    /// shift; with none it has no position.
    /// </summary>
    internal static async Task<(ObjectResult? Refusal, EfHatchCapability? Row)> AddAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time,
        int projectId, EfHatchIssue? ambition, string? ambitionKey, CapabilityCreateRequest request, int? position, CancellationToken ct)
    {
        if (Blank(request.Statement, request.HowToTell) is { } blank) return (blank, null);
        var statement = request.Statement.Trim();
        var howToTell = request.HowToTell.Trim();
        if (TooLong(statement, howToTell) is { } tooLong) return (tooLong, null);
        var name = NameOrNull(request.Name);
        if (BadName(name) is { } badName) return (badName, null);
        if (await CheckPlacementAsync(db, projectId, request.AreaId, request.Level, ct) is { } badPlacement) return (badPlacement, null);
        if (await GateEndsAsync(db, caller, [(request.AreaId, request.Level)], ct) is { } gatedPlacement) return (gatedPlacement, null);

        var rows = ambition is null ? [] : await RowsAsync(db, ambition.Id, ct);
        int? placed = null;
        if (ambition is not null)
        {
            placed = position ?? rows.Count + 1;
            if (placed < 1 || placed > rows.Count + 1)
                return (new BadRequestObjectResult($"position {placed} is outside 1 to {rows.Count + 1} - {ambitionKey} holds {rows.Count}"), null);
        }

        var actor = await caller.ActorNameAsync(ct);
        var byKey = await caller.IsProgramAsync(ct);

        var added = await InsertAsync(
            db, projectId, ambition, rows, placed, statement, howToTell, name, request.AreaId, request.Level,
            actor, byKey, time.GetUtcNow(), ct);

        return (null, added);
    }

    /// <summary>
    /// The write <see cref="AddAsync"/> makes once its checks have passed, for a writer that is not a caller:
    /// the row, its project event (and the ambition's), and the area's level history. The climb job calls this
    /// with no ambition, so it has no rows and no position. It begins a transaction only where none is open, and
    /// commits only its own.
    /// </summary>
    internal static async Task<EfHatchCapability> InsertAsync(
        HatchContext db, int projectId, EfHatchIssue? ambition, IReadOnlyList<EfHatchCapability> rows, int? placed,
        string statement, string howToTell, string? name, long? areaId, int? level,
        string actor, bool byKey, DateTimeOffset now, CancellationToken ct)
    {
        // The row first, so its id is there for the events: two saves, one transaction.
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        foreach (var row in rows.Where(r => r.Position >= placed).OrderByDescending(r => r.Position))
        {
            row.Position++;
        }

        var added = new EfHatchCapability
        {
            ProjectId = projectId,
            IssueId = ambition?.Id,
            Position = placed,
            Statement = statement,
            HowToTell = howToTell,
            Name = name,
            AreaId = areaId,
            Level = level,
            PlacedByKey = byKey,
            CreatedBy = actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Capabilities.Add(added);
        await db.SaveChangesAsync(ct);

        var payload = new { id = added.Id, position = placed, statement, howToTell, name };
        // Placement is the project's alone: the ambition's own event reads as it always did.
        RecordProject(db, projectId, added.Id, added.AreaId, actor, EfHatchProjectEvent.CapabilityAdded,
            added.AreaId is null ? payload : new { id = added.Id, position = placed, statement, howToTell, name, areaId = added.AreaId, level = added.Level }, now);
        if (ambition is not null)
        {
            ambition.Events.Add(IssueEvent(actor, EfHatchIssueEvent.CapabilityAdded, payload, now));
            ambition.UpdatedAt = now;
        }

        // The ledger reads what is saved: the capability is, and the events ride the save after it.
        if (added.AreaId is { } placedIn)
            await AreaLevelLedger.RecordAsync(db, [placedIn], AreaLevelCause.Placed, added.Id, now, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return added;
    }

    /// <summary>
    /// Puts loose capabilities on an ambition that has none, in the order given, with one issue event each. The
    /// ambition is tracked and saved already; the caller saves. Putting a gap on the board and a climb filing an
    /// ambition both write this.
    /// </summary>
    internal static void Join(EfHatchIssue ambition, IReadOnlyList<EfHatchCapability> rows, string actor, DateTimeOffset now)
    {
        var position = 1;
        foreach (var row in rows)
        {
            row.IssueId = ambition.Id;
            row.Position = position++;
            row.UpdatedAt = now;
            ambition.Events.Add(IssueEvent(actor, EfHatchIssueEvent.CapabilityAdded,
                new { id = row.Id, position = row.Position, statement = row.Statement, howToTell = row.HowToTell, name = row.Name }, now));
        }
        ambition.UpdatedAt = now;
    }

    /// <summary>
    /// Edits a capability's words or its name. <c>Changed</c> is false where the
    /// request changes nothing: that writes no event and moves no <c>UpdatedAt</c>.
    /// </summary>
    internal static async Task<(ObjectResult? Refusal, bool Changed)> EditAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time,
        EfHatchCapability row, EfHatchIssue? ambition, CapabilityPatchRequest request, CancellationToken ct)
    {
        if (request.Statement is not null && Blank(request.Statement) is { } blankStatement) return (blankStatement, false);
        if (request.HowToTell is not null && Blank(request.HowToTell) is { } blankHowToTell) return (blankHowToTell, false);

        var statement = request.Statement?.Trim() ?? row.Statement;
        var howToTell = request.HowToTell?.Trim() ?? row.HowToTell;
        if (TooLong(statement, howToTell) is { } tooLong) return (tooLong, false);

        // Left out keeps the name; "" or blank clears it.
        var name = request.Name is null ? row.Name : NameOrNull(request.Name);
        if (BadName(name) is { } badName) return (badName, false);

        // Left out keeps the placement; sent, it is both set or both null, null taking it out.
        var projectId = ProjectOf(row, ambition);
        var areaId = row.AreaId;
        var level = row.Level;
        if (request.PlacementSent)
        {
            if (await CheckPlacementAsync(db, projectId, request.AreaId, request.Level, ct) is { } badPlacement) return (badPlacement, false);
            areaId = request.AreaId;
            level = request.Level;
        }

        // A key is refused wherever the row stands now, and wherever it is put: words included.
        if (await GateEndsAsync(db, caller, [(row.AreaId, row.Level), (areaId, level)], ct) is { } gatedEnds) return (gatedEnds, false);

        var wordsChanged = statement != row.Statement || howToTell != row.HowToTell;
        var nameChanged = name != row.Name;
        var placementChanged = areaId != row.AreaId || level != row.Level;

        // Who placed it last: whoever sends a placement, even the one already there. A person re-sending
        // a key's draft takes it over, which can move the area's level though the placement did not move.
        var byKey = await caller.IsProgramAsync(ct);
        var flagChanged = request.PlacementSent && row.PlacedByKey != byKey;
        if (!wordsChanged && !nameChanged && !placementChanged && !flagChanged) return (null, false);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var position = PositionOf(row);

        // A placement saves, then records the levels it moved, then saves again: one transaction.
        var wasIn = row.AreaId;
        await using var transaction = (placementChanged || flagChanged) && db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (wordsChanged || nameChanged)
        {
            // A name alone is no change to what the ambition promises: its own kind, which
            // AmbitionChanges.Kinds leaves out, so it opens no change and sends no session.
            var kind = wordsChanged ? EfHatchIssueEvent.CapabilityEdited : EfHatchIssueEvent.CapabilityNamed;
            object payload = wordsChanged
                ? new
                {
                    id = row.Id,
                    position,
                    from = new { statement = row.Statement, howToTell = row.HowToTell, name = row.Name },
                    to = new { statement, howToTell, name },
                }
                : new { id = row.Id, position, from = row.Name, to = name };

            RecordProject(db, projectId, row.Id, row.AreaId, actor, kind, payload, now);
            if (ambition is not null)
            {
                ambition.Events.Add(IssueEvent(actor, kind, payload, now));
                ambition.UpdatedAt = now;
            }
        }

        // A placement is the project's alone: no issue event, so the ambition opens no change
        // and keeps its own UpdatedAt. The event names the area after, or the one left on a take-out.
        if (placementChanged)
        {
            RecordProject(db, projectId, row.Id, areaId ?? row.AreaId, actor, EfHatchProjectEvent.CapabilityPlaced, new
            {
                id = row.Id,
                from = new { areaId = row.AreaId, level = row.Level },
                to = new { areaId, level },
            }, now);
        }

        row.Statement = statement;
        row.HowToTell = howToTell;
        row.Name = name;
        row.AreaId = areaId;
        row.Level = level;
        if (request.PlacementSent) row.PlacedByKey = byKey;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        if (placementChanged || flagChanged)
        {
            // An area the capability left is Removed, one it came to is Placed; one it stayed in at another level is Placed.
            if (wasIn is { } left && left != areaId)
                await AreaLevelLedger.RecordAsync(db, [left], AreaLevelCause.Removed, row.Id, now, ct);
            if (areaId is { } entered)
                await AreaLevelLedger.RecordAsync(db, [entered], AreaLevelCause.Placed, row.Id, now, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }

        return (null, true);
    }

    /// <summary>
    /// Removes a capability, and closes the gap in its ambition's order where an ambition drives it. Refused,
    /// and nothing written, where a key asks it of a row at or below its area's goal.
    /// </summary>
    internal static async Task<ObjectResult?> DeleteAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time,
        EfHatchCapability row, EfHatchIssue? ambition, CancellationToken ct)
    {
        if (await GateEndsAsync(db, caller, [(row.AreaId, row.Level)], ct) is { } gatedEnd) return gatedEnd;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var position = PositionOf(row);
        var projectId = ProjectOf(row, ambition);

        await using var transaction = row.AreaId is not null && db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (ambition is not null)
        {
            var rows = await RowsAsync(db, ambition.Id, ct);
            foreach (var later in rows.Where(r => r.Position > row.Position).OrderBy(r => r.Position))
            {
                later.Position--;
                later.UpdatedAt = now;
            }
        }

        var payload = new { id = row.Id, position, statement = row.Statement, howToTell = row.HowToTell, name = row.Name };
        db.Capabilities.Remove(row);
        RecordProject(db, projectId, row.Id, row.AreaId, actor, EfHatchProjectEvent.CapabilityRemoved, payload, now);
        if (ambition is not null)
        {
            ambition.Events.Add(IssueEvent(actor, EfHatchIssueEvent.CapabilityRemoved, payload, now));
            ambition.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        if (row.AreaId is { } leftArea)
        {
            await AreaLevelLedger.RecordAsync(db, [leftArea], AreaLevelCause.Removed, row.Id, now, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }

        return null;
    }

    /// <summary>Records a verdict on a capability. Never gated: a key may record one in any column.</summary>
    internal static async Task<(ObjectResult? Refusal, EfHatchCapabilityVerdict? Verdict)> JudgeAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time,
        EfHatchCapability capability, EfHatchIssue? ambition, CapabilityVerdictRequest request, CancellationToken ct)
    {
        var verdict = (request.Verdict ?? string.Empty).Trim();
        var lookedAt = (request.LookedAt ?? string.Empty).Trim();
        var sha = (request.Sha ?? string.Empty).Trim();

        if (verdict is not (EfHatchCapabilityVerdict.Holds or EfHatchCapabilityVerdict.DoesNotHold or EfHatchCapabilityVerdict.CannotTell))
            return (new BadRequestObjectResult(
                $"a verdict is one of {EfHatchCapabilityVerdict.Holds}, {EfHatchCapabilityVerdict.DoesNotHold} and {EfHatchCapabilityVerdict.CannotTell}"), null);
        if (string.IsNullOrEmpty(lookedAt)) return (new BadRequestObjectResult("lookedAt may not be blank"), null);
        if (string.IsNullOrEmpty(sha)) return (new BadRequestObjectResult("sha may not be blank"), null);
        if (lookedAt.Length > EfHatchCapabilityVerdict.MaxLookedAtLength)
            return (new BadRequestObjectResult($"lookedAt is at most {EfHatchCapabilityVerdict.MaxLookedAtLength} characters"), null);
        if (sha.Length > EfHatchCapabilityVerdict.MaxShaLength)
            return (new BadRequestObjectResult($"sha is at most {EfHatchCapabilityVerdict.MaxShaLength} characters"), null);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        var added = new EfHatchCapabilityVerdict
        {
            CapabilityId = capability.Id,
            Verdict = verdict,
            LookedAt = lookedAt,
            Sha = sha,
            Author = actor,
            CreatedAt = now,
        };
        await using var transaction = capability.AreaId is not null && db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        db.CapabilityVerdicts.Add(added);

        var payload = new { id = capability.Id, position = PositionOf(capability), verdict, sha, author = actor };
        RecordProject(db, ProjectOf(capability, ambition), capability.Id, capability.AreaId, actor, EfHatchProjectEvent.CapabilityJudged, payload, now);
        if (ambition is not null)
        {
            ambition.Events.Add(IssueEvent(actor, EfHatchIssueEvent.CapabilityJudged, payload, now));
            ambition.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        // The ledger reads the saved verdict: a row is written only where it moved the area's level.
        if (capability.AreaId is { } judgedIn)
        {
            await AreaLevelLedger.RecordAsync(db, [judgedIn], AreaLevelCause.Verdict, capability.Id, now, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }

        return (null, added);
    }

    private static void RecordProject(HatchContext db, int projectId, long capabilityId, long? areaId, string actor, string kind, object payload, DateTimeOffset at) =>
        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = projectId,
            CapabilityId = capabilityId,
            AreaId = areaId,
            Actor = actor,
            Kind = kind,
            Payload = JsonSerializer.Serialize(payload),
            At = at,
        });

    internal static EfHatchIssueEvent IssueEvent(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };

    // ---- the reads ----

    /// <summary>An ambition's capabilities, tracked, in order. A row an ambition no longer drives is not among them.</summary>
    internal static async Task<List<EfHatchCapability>> RowsAsync(HatchContext db, long issueId, CancellationToken ct) =>
        await db.Capabilities.Where(c => c.IssueId == issueId).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync(ct);

    /// <summary>The capabilities of a project, whichever way the row says so: its own column, or - on a row an older build wrote - its ambition's.</summary>
    internal static IQueryable<EfHatchCapability> OfProject(HatchContext db, int projectId) =>
        db.Capabilities.Where(c => c.ProjectId == projectId || (c.ProjectId == null && c.Issue!.ProjectId == projectId));

    /// <summary>
    /// Reads and maps the rows given: one pass for the rows with their ambition's
    /// key, then one each for the newest verdicts and the epics serving them.
    /// Driven rows come first, by ambition key then position; loose rows follow,
    /// by id.
    /// </summary>
    internal static async Task<CapabilityDto[]> ReadAsync(HatchContext db, IQueryable<EfHatchCapability> rows, CancellationToken ct)
    {
        var found = await rows.AsNoTracking()
            .Select(c => new
            {
                Row = c,
                AmbitionProjectKey = c.Issue!.Project!.Key,
                AmbitionNumber = (int?)c.Issue!.Number,
                AmbitionProjectId = (int?)c.Issue!.ProjectId,
                AreaName = c.Area!.Name,
                AreaParentName = c.Area!.Parent!.Name,
            })
            .ToListAsync(ct);

        var ordered = found
            .OrderBy(f => f.Row.IssueId is null ? 1 : 0)
            .ThenBy(f => f.Row.IssueId is null ? "" : f.AmbitionProjectKey, StringComparer.Ordinal)
            .ThenBy(f => f.Row.IssueId is null ? 0 : f.AmbitionNumber ?? 0)
            .ThenBy(f => f.Row.IssueId is null ? 0 : f.Row.Position ?? 0)
            .ThenBy(f => f.Row.Id)
            .ToList();

        var ids = ordered.Select(f => f.Row.Id).ToList();
        var newest = await NewestVerdictsAsync(db, ids, ct);
        var servedBy = await ServedByAsync(db, ids, ct);

        return ordered.Select(f => Map(
            f.Row,
            f.Row.ProjectId ?? f.AmbitionProjectId ?? 0,
            f.Row.IssueId is null || f.AmbitionNumber is null ? null : IssueKey.Format(f.AmbitionProjectKey, f.AmbitionNumber.Value),
            newest.GetValueOrDefault(f.Row.Id),
            servedBy.GetValueOrDefault(f.Row.Id, []),
            f.Row.AreaId is null || f.AreaName is null ? null : AreaWrites.FullName(f.AreaParentName, f.AreaName))).ToArray();
    }

    internal static async Task<CapabilityDto> ReadOneAsync(HatchContext db, long id, CancellationToken ct) =>
        (await ReadAsync(db, db.Capabilities.Where(c => c.Id == id), ct)).Single();

    /// <summary>
    /// The keys of the epics linked to each capability id given, in key order -
    /// one grouped query, as <see cref="IssueProjection"/> reads filed keys.
    /// </summary>
    internal static async Task<Dictionary<long, IReadOnlyList<string>>> ServedByAsync(HatchContext db, IEnumerable<long> capabilityIds, CancellationToken ct)
    {
        var ids = capabilityIds.ToList();
        if (ids.Count == 0) return [];

        var rows = await db.CapabilityLinks.AsNoTracking()
            .Where(l => ids.Contains(l.CapabilityId))
            .OrderBy(l => l.Issue!.Project!.Key).ThenBy(l => l.Issue!.Number)
            .Select(l => new { l.CapabilityId, ProjectKey = l.Issue!.Project!.Key, l.Issue!.Number })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.CapabilityId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToList());
    }

    /// <summary>
    /// The newest verdict for each capability id given, keyed by capability id -
    /// a capability with none is absent. One query for the whole list: a row has
    /// no later row for the same capability.
    /// </summary>
    internal static async Task<Dictionary<long, EfHatchCapabilityVerdict>> NewestVerdictsAsync(HatchContext db, IEnumerable<long> capabilityIds, CancellationToken ct)
    {
        var ids = capabilityIds.ToList();
        if (ids.Count == 0) return [];

        var newest = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => ids.Contains(v.CapabilityId))
            .Where(v => !db.CapabilityVerdicts.Any(w => w.CapabilityId == v.CapabilityId && w.Id > v.Id))
            .ToListAsync(ct);

        return newest.ToDictionary(v => v.CapabilityId);
    }

    internal static CapabilityDto Map(
        EfHatchCapability c, int projectId, string? ambitionKey, EfHatchCapabilityVerdict? newest, IReadOnlyList<string> servedBy, string? areaName = null) =>
        new(c.Id, PositionOf(c), c.Statement, c.HowToTell, c.Name, CapabilityShortName.Of(c.Name, c.Statement), c.CreatedBy, c.CreatedAt, c.UpdatedAt,
            newest?.Verdict ?? EfHatchCapabilityVerdict.NotChecked, newest is null ? null : MapVerdict(newest), servedBy, projectId, ambitionKey,
            c.AreaId, areaName, c.Level);

    internal static CapabilityVerdictDto MapVerdict(EfHatchCapabilityVerdict v) =>
        new(v.Id, v.CapabilityId, v.Verdict, v.LookedAt, v.Sha, v.Author, v.CreatedAt);

    internal static ProjectEventDto MapEvent(EfHatchProjectEvent e) =>
        new(e.Id, e.ProjectId, e.AreaId, e.CapabilityId, e.Actor, e.Kind,
            IssueEventPayload.Parse(e.Payload), e.At);
}
