using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What every area route shares: the writes, their rules, and the reads. An area belongs
/// to a project, sits at the top level or under one other area, and holds capabilities
/// at levels 1 to 9: see <see cref="EfHatchArea"/> and <see cref="ReadinessScale"/>.
/// </summary>
/// <remarks>
/// The rules live here, in code, as <see cref="CapabilityWrites"/> holds a capability's:
/// no unique index (Postgres checks one per statement, so a renumber inside one save
/// would trip it). A name is unique in its project however it is cased and wherever the
/// area sits; <see cref="EfHatchArea.Position"/> runs 1 to n among siblings; an area goes
/// one level deep. Each write leaves an event on the project, naming the area. A key adds an
/// area and renames one, where no goal is in the way; every other write is a person's, and the
/// controller refuses a key there before it asks anything of this class. A key's refusals in
/// <see cref="AddAsync"/> and <see cref="EditAsync"/> come before any check or write, so a
/// refused call writes nothing.
/// </remarks>
internal static class AreaWrites
{
    /// <summary>Between a parent's name and its child's, as an area is named everywhere off the chart.</summary>
    internal const string Separator = " › ";

    internal static string FullName(string? parentName, string name) =>
        parentName is null ? name : parentName + Separator + name;

    internal static ObjectResult Forbidden(string why) => CapabilityWrites.Forbidden(why);

    // ---- the rules ----

    /// <summary>Trims the name, or refuses it: one line, 1 to 60 characters.</summary>
    private static BadRequestObjectResult? CheckName(string? raw, out string name)
    {
        name = (raw ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > EfHatchArea.MaxNameLength || name.Contains('\r') || name.Contains('\n'))
            return new($"a name is one line of 1 to {EfHatchArea.MaxNameLength} characters");
        return null;
    }

    /// <summary>The summary trimmed, null where blank, or a refusal where it is too long.</summary>
    private static BadRequestObjectResult? CheckSummary(string? raw, out string? summary)
    {
        summary = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        return summary is { Length: > EfHatchArea.MaxSummaryLength }
            ? new($"a summary is at most {EfHatchArea.MaxSummaryLength} characters")
            : null;
    }

    /// <summary>The note trimmed, or a refusal where it is blank or too long.</summary>
    private static BadRequestObjectResult? CheckNote(string? raw, out string note)
    {
        note = (raw ?? string.Empty).Trim();
        return note.Length == 0 || note.Length > EfHatchArea.MaxNoteLength
            ? new($"a note is 1 to {EfHatchArea.MaxNoteLength} characters")
            : null;
    }

    private static async Task<BadRequestObjectResult?> NameFreeAsync(HatchContext db, int projectId, string name, long exceptId, CancellationToken ct)
    {
        var lowered = name.ToLower();
        return await db.Areas.AsNoTracking().AnyAsync(a => a.ProjectId == projectId && a.Id != exceptId && a.Name.ToLower() == lowered, ct)
            ? new($"an area named \"{name}\" is already in this project")
            : null;
    }

    private static BadRequestObjectResult NotOfProject(long id) => new($"area {id} is not an area of this project");

    /// <summary>
    /// The area to put another under: in the project, and itself at the top level. Refuses a
    /// parent in another project, one that is itself under another, and the area itself.
    /// </summary>
    private static async Task<(BadRequestObjectResult? Refusal, EfHatchArea? Parent)> ParentAsync(
        HatchContext db, int projectId, long parentId, EfHatchArea? moving, CancellationToken ct)
    {
        if (moving is not null && parentId == moving.Id) return (new("an area cannot go under itself"), null);

        var parent = await db.Areas.FirstOrDefaultAsync(a => a.Id == parentId && a.ProjectId == projectId, ct);
        if (parent is null) return (NotOfProject(parentId), null);

        if (parent.ParentId is not null)
            return (new($"{parent.Name} is itself under another area, and an area goes one level deep"), null);

        if (moving is not null && await db.Areas.AsNoTracking().AnyAsync(a => a.ParentId == moving.Id, ct))
            return (new($"{moving.Name} has areas under it, so it cannot go under another"), null);

        return (null, parent);
    }

    /// <summary>The areas that share a parent, tracked, in order.</summary>
    private static async Task<List<EfHatchArea>> SiblingsAsync(HatchContext db, int projectId, long? parentId, CancellationToken ct) =>
        await db.Areas.Where(a => a.ProjectId == projectId && a.ParentId == parentId)
            .OrderBy(a => a.Position).ThenBy(a => a.Id).ToListAsync(ct);

    // ---- the writes ----

    /// <summary>
    /// Adds an area under <c>ParentId</c> (the top level where null), at <c>Position</c> among its siblings or last.
    /// A key sends no position, and adds under no area that has a goal: it refuses both, 403, before anything else.
    /// <paramref name="pitchId"/> is the pitch a yes makes the area from. It joins the caller's transaction where one is open.
    /// </summary>
    internal static async Task<(ObjectResult? Refusal, EfHatchArea? Row)> AddAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, int projectId, AreaCreateRequest request, bool byKey, CancellationToken ct,
        long? pitchId = null)
    {
        if (byKey)
        {
            if (request.Position is not null)
                return (Forbidden("an agent adds an area last among its siblings, so it sends no position"), null);

            if (request.ParentId is { } under
                && await db.Areas.AsNoTracking().Where(a => a.Id == under && a.ProjectId == projectId && a.GoalLevel != null)
                    .Select(a => a.Name).FirstOrDefaultAsync(ct) is { } goalName)
                return (Forbidden($"{goalName} has a goal, so an agent adds no area under it"), null);
        }

        if (CheckName(request.Name, out var name) is { } badName) return (badName, null);
        if (CheckSummary(request.Summary, out var summary) is { } badSummary) return (badSummary, null);
        if (await NameFreeAsync(db, projectId, name, 0, ct) is { } taken) return (taken, null);

        if (request.ParentId is { } parentId && (await ParentAsync(db, projectId, parentId, null, ct)).Refusal is { } badParent)
            return (badParent, null);

        var siblings = await SiblingsAsync(db, projectId, request.ParentId, ct);
        var position = request.Position ?? siblings.Count + 1;
        if (position < 1 || position > siblings.Count + 1)
            return (new BadRequestObjectResult($"position {position} is outside 1 to {siblings.Count + 1}"), null);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        // The row first, so its id is there for the event: two saves, one transaction.
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct) : null;

        foreach (var later in siblings.Where(s => s.Position >= position).OrderByDescending(s => s.Position))
        {
            later.Position++;
            later.UpdatedAt = now;
        }

        var added = new EfHatchArea
        {
            ProjectId = projectId,
            ParentId = request.ParentId,
            Position = position,
            Name = name,
            Summary = summary,
            PitchId = pitchId,
            CreatedBy = actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Areas.Add(added);
        await db.SaveChangesAsync(ct);

        // pitchId is in the payload only where there is one, so every other area's event reads as it did.
        object payload = pitchId is null
            ? new { id = added.Id, name, summary, parentId = added.ParentId, position }
            : new { id = added.Id, name, summary, parentId = added.ParentId, position, pitchId };
        Record(db, added, actor, EfHatchProjectEvent.AreaAdded, payload, now);

        // A new area stands at 0. Its parent, where it has one, may have just become a heading.
        await AreaLevelLedger.RecordAsync(db, [added.Id], AreaLevelCause.Added, null, now, ct);
        if (added.ParentId is { } parent)
            await AreaLevelLedger.RecordAsync(db, [parent], AreaLevelCause.Regrouped, null, now, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return (null, added);
    }

    /// <summary>
    /// Renames an area, changes its summary, or moves it under another (or to the top level),
    /// last among its new siblings. A request that changes nothing writes nothing. A key moves nothing, and
    /// edits nothing on an area that has a goal: it refuses both, 403, before anything else.
    /// </summary>
    internal static async Task<(ObjectResult? Refusal, bool Changed)> EditAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, AreaPatchRequest request, bool byKey, CancellationToken ct)
    {
        if (byKey)
        {
            if (request.ParentSent)
                return (Forbidden("moving an area is a person's call, not an agent's"), false);
            if (area.GoalLevel is not null)
                return (Forbidden($"{area.Name} has a goal, and its name and summary are part of what the goal ordered"), false);
        }

        var name = area.Name;
        if (request.Name is not null && CheckName(request.Name, out name) is { } badName) return (badName, false);

        // Left out keeps the summary; "" or blank clears it.
        var summary = area.Summary;
        if (request.Summary is not null && CheckSummary(request.Summary, out summary) is { } badSummary) return (badSummary, false);

        var renamed = name != area.Name || summary != area.Summary;
        if (name != area.Name && await NameFreeAsync(db, area.ProjectId, name, area.Id, ct) is { } taken) return (taken, false);

        var moved = request.ParentSent && request.ParentId != area.ParentId;
        var oldParent = area.ParentId;
        if (moved && request.ParentId is { } parentId && (await ParentAsync(db, area.ProjectId, parentId, area, ct)).Refusal is { } badParent)
            return (badParent, false);

        if (!renamed && !moved) return (null, false);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        // A move saves, then records the levels of the parents it changed, then saves again: one transaction.
        await using var transaction = moved && db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (renamed)
        {
            Record(db, area, actor, EfHatchProjectEvent.AreaRenamed, new
            {
                id = area.Id,
                from = new { name = area.Name, summary = area.Summary },
                to = new { name, summary },
            }, now);
            area.Name = name;
            area.Summary = summary;
        }

        if (moved)
        {
            var fromParent = area.ParentId;
            var fromPosition = area.Position;

            // Close the gap it leaves, and go last among the new siblings.
            foreach (var later in (await SiblingsAsync(db, area.ProjectId, fromParent, ct)).Where(s => s.Position > fromPosition))
            {
                later.Position--;
                later.UpdatedAt = now;
            }

            var toPosition = await db.Areas.CountAsync(a => a.ProjectId == area.ProjectId && a.ParentId == request.ParentId, ct) + 1;
            area.ParentId = request.ParentId;
            area.Position = toPosition;

            Record(db, area, actor, EfHatchProjectEvent.AreaMoved, new
            {
                id = area.Id,
                from = new { parentId = fromParent, position = fromPosition },
                to = new { parentId = request.ParentId, position = toPosition },
            }, now);
        }

        area.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        if (moved)
        {
            // Either parent may have just become a heading, or stopped being one.
            await AreaLevelLedger.RecordAsync(db, new[] { oldParent, request.ParentId }.OfType<long>(), AreaLevelCause.Regrouped, null, now, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }

        return (null, true);
    }

    /// <summary>
    /// Puts the areas that share <c>ParentId</c> in the order the body names: every one, once.
    /// A body naming the order already there writes nothing.
    /// </summary>
    internal static async Task<ObjectResult?> OrderAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, int projectId, AreaOrderRequest request, CancellationToken ct)
    {
        string under = "the top level";
        if (request.ParentId is { } parentId)
        {
            var parent = await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == parentId && a.ProjectId == projectId, ct);
            if (parent is null) return NotOfProject(parentId);
            under = parent.Name;
        }

        var rows = await SiblingsAsync(db, projectId, request.ParentId, ct);
        var wanted = request.Ids ?? [];
        var held = rows.Select(r => r.Id).ToHashSet();

        if (wanted.Distinct().Count() != wanted.Count)
            return new BadRequestObjectResult("the order names an area twice");
        if (wanted.Where(id => !held.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } foreign)
            return new BadRequestObjectResult($"area {foreign} is not one of those under {under}");
        if (wanted.Count != rows.Count)
            return new BadRequestObjectResult($"the order names {wanted.Count} of the {rows.Count} areas under {under} - it must name every one");

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var byId = rows.ToDictionary(r => r.Id);
        var wrote = false;

        for (var i = 0; i < wanted.Count; i++)
        {
            var row = byId[wanted[i]];
            if (row.Position == i + 1) continue;

            Record(db, row, actor, EfHatchProjectEvent.AreaMoved, new
            {
                id = row.Id,
                from = new { parentId = row.ParentId, position = row.Position },
                to = new { parentId = row.ParentId, position = i + 1 },
            }, now);
            row.Position = i + 1;
            row.UpdatedAt = now;
            wrote = true;
        }

        if (wrote) await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// Sets the area's note and stamps who and when. Every save restamps, the text unchanged or not:
    /// that is how a person confirms an old note. A note never moves a level.
    /// </summary>
    internal static async Task<ObjectResult?> SetNoteAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, AreaNoteRequest request, CancellationToken ct)
    {
        if (CheckNote(request.Text, out var note) is { } bad) return bad;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        Record(db, area, actor, EfHatchProjectEvent.NoteSet, new { id = area.Id, from = area.Note, to = note }, now);
        area.Note = note;
        area.NoteBy = actor;
        area.NoteAt = now;
        area.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Clears the area's note. An area with none succeeds and writes no event.</summary>
    internal static async Task<ObjectResult?> ClearNoteAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, CancellationToken ct)
    {
        if (area.Note is null) return null;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        Record(db, area, actor, EfHatchProjectEvent.NoteCleared, new { id = area.Id, from = area.Note, to = (string?)null }, now);
        area.Note = null;
        area.NoteBy = null;
        area.NoteAt = null;
        area.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Removes an area that holds no capability and has no area under it, closing the gap it leaves; refuses with a count otherwise.</summary>
    internal static async Task<ObjectResult?> DeleteAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, CancellationToken ct)
    {
        var held = await db.Capabilities.AsNoTracking().CountAsync(c => c.AreaId == area.Id, ct);
        if (held > 0)
            return new ConflictObjectResult($"{area.Name} still has {held} capabilit{(held == 1 ? "y" : "ies")} in it");

        var under = await db.Areas.AsNoTracking().CountAsync(a => a.ParentId == area.Id, ct);
        if (under > 0)
            return new ConflictObjectResult($"{area.Name} still has {under} area{(under == 1 ? "" : "s")} under it");

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        foreach (var later in (await SiblingsAsync(db, area.ProjectId, area.ParentId, ct)).Where(s => s.Position > area.Position))
        {
            later.Position--;
            later.UpdatedAt = now;
        }

        Record(db, area, actor, EfHatchProjectEvent.AreaRemoved,
            new { id = area.Id, name = area.Name, summary = area.Summary, parentId = area.ParentId, position = area.Position }, now);
        db.Areas.Remove(area);
        await db.SaveChangesAsync(ct);

        // The parent may have lost its last area, and stands as an area again. Its own rows went with the area.
        if (area.ParentId is { } parent)
        {
            await AreaLevelLedger.RecordAsync(db, [parent], AreaLevelCause.Regrouped, null, now, ct);
            await db.SaveChangesAsync(ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);

        return null;
    }

    /// <summary>The refusal for a level outside the scale, or null. The same sentence for every area, so a batch asks it once.</summary>
    internal static BadRequestObjectResult? GoalLevelRefusal(int level) =>
        ReadinessScale.IsWritable(level) ? null : new BadRequestObjectResult($"a goal is a level from {ReadinessScale.MinLevel} to {ReadinessScale.MaxLevel}");

    /// <summary>The refusal for a goal at <paramref name="level"/> on an area standing at <paramref name="standing"/>, or null.</summary>
    private static BadRequestObjectResult? GoalRefusal(EfHatchArea area, int? standing, int level)
    {
        if (standing is not { } now)
            return new BadRequestObjectResult($"{area.Name} is a heading - it has no level, so it takes no goal");
        if (now >= ReadinessScale.MaxLevel)
            return new BadRequestObjectResult($"{area.Name} stands at TRL {ReadinessScale.MaxLevel}, so there is nothing left to aim at");
        if (level <= now)
            return new BadRequestObjectResult($"{area.Name} stands at TRL {now}, so a goal is a level above {now}");

        return null;
    }

    /// <summary>
    /// Sets the area's goal: a level above the one it stands at, and the day it is for, if any. Refuses with a 400 a
    /// level outside 1 to 9, a heading, an area already at 9, or a level at or below the area's own. The level rule
    /// applies to every call, so a met goal can be neither re-sent nor given a new date alone. In the same save, a
    /// project with a ladder has the area's climb opened where a goal is set or raised on an area with none open, kept
    /// where raised on one that is climbing, and ended <c>lowered</c> where the level goes down: see
    /// <see cref="EfHatchAreaClimb"/>. The same goal again sets nothing, and may open a climb: see
    /// <see cref="ResendAsync"/>.
    /// </summary>
    internal static async Task<ObjectResult?> SetGoalAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, AreaGoalRequest request, ClimbRaiser raiser, CancellationToken ct)
    {
        if (GoalLevelRefusal(request.Level) is { } badLevel) return badLevel;

        var standing = await StandingAsync(db, area.Id, ct);
        if (GoalRefusal(area, standing, request.Level) is { } refused) return refused;

        if (area.GoalLevel == request.Level && area.GoalBy == request.By)
        {
            await ResendAsync(db, caller, time, area, request.Level, raiser, ct);
            return null;
        }

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var open = await OpenClimbAsync(db, area.Id, ct);
        var ladder = NeedsLadder(area, request.Level, open) && await HasLadderAsync(db, area.ProjectId, ct);

        StageGoal(db, area, actor, request.Level, request.By, raiser, open, ladder, now);
        await db.SaveChangesAsync(ct);

        return null;
    }

    /// <summary>Clears the area's goal, and ends its open climb <c>cleared</c>. An area with none writes nothing.</summary>
    internal static async Task<ObjectResult?> ClearGoalAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, ClimbRaiser raiser, CancellationToken ct)
    {
        if (area.GoalLevel is null) return null;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        StageClear(db, area, actor, await OpenClimbAsync(db, area.Id, ct), now);
        await db.SaveChangesAsync(ct);

        return null;
    }

    /// <summary>
    /// Sets one goal on each of the visible <paramref name="areas"/> named in <paramref name="ids"/>, for the batch
    /// route. Each area follows <see cref="SetGoalAsync"/>'s rules; one that refuses is named in the answer and stages
    /// nothing, and an id with no area in <paramref name="areas"/> is a failure. The levels, open climbs and ladders
    /// are read for all the areas together, and everything is saved once.
    /// </summary>
    internal static async Task<AreaGoalsResultDto> SetGoalsAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, IReadOnlyList<long> ids, IReadOnlyList<EfHatchArea> areas,
        int level, DateOnly? by, ClimbRaiser raiser, CancellationToken ct)
    {
        var byId = areas.ToDictionary(a => a.Id);
        var standings = await StandingsAsync(db, byId.Keys, ct);
        var climbs = await OpenClimbsAsync(db, byId.Keys, ct);
        var ladders = await LaddersAsync(db, areas.Select(a => a.ProjectId).Distinct().ToList(), ct);
        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        var changed = new List<long>();
        var unchanged = new List<long>();
        var failures = new List<AreaGoalFailureDto>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var area)) { failures.Add(NoSuchArea(id)); continue; }
            if (GoalRefusal(area, standings.GetValueOrDefault(id), level) is { } refused)
            {
                failures.Add(new AreaGoalFailureDto(id, RefusalWords(refused)));
                continue;
            }
            if (area.GoalLevel == level && area.GoalBy == by) { unchanged.Add(id); continue; }

            var open = climbs.GetValueOrDefault(id);
            StageGoal(db, area, actor, level, by, raiser, open, ladders.Contains(area.ProjectId) && NeedsLadder(area, level, open), now);
            changed.Add(id);
        }

        if (changed.Count > 0) await db.SaveChangesAsync(ct);

        return new AreaGoalsResultDto(changed, unchanged, failures);
    }

    /// <summary>
    /// Clears the goal of each visible area named, as <see cref="ClearGoalAsync"/> does one: an area with none is
    /// unchanged, and an id with no area in <paramref name="areas"/> is a failure. Saved once.
    /// </summary>
    internal static async Task<AreaGoalsResultDto> ClearGoalsAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, IReadOnlyList<long> ids, IReadOnlyList<EfHatchArea> areas, CancellationToken ct)
    {
        var byId = areas.ToDictionary(a => a.Id);
        var climbs = await OpenClimbsAsync(db, byId.Where(p => p.Value.GoalLevel is not null).Select(p => p.Key).ToList(), ct);
        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        var changed = new List<long>();
        var unchanged = new List<long>();
        var failures = new List<AreaGoalFailureDto>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var area)) { failures.Add(NoSuchArea(id)); continue; }
            if (area.GoalLevel is null) { unchanged.Add(id); continue; }

            StageClear(db, area, actor, climbs.GetValueOrDefault(id), now);
            changed.Add(id);
        }

        if (changed.Count > 0) await db.SaveChangesAsync(ct);

        return new AreaGoalsResultDto(changed, unchanged, failures);
    }

    private static AreaGoalFailureDto NoSuchArea(long id) => new(id, $"there is no area {id}");

    private static string RefusalWords(BadRequestObjectResult refused) => refused.Value as string ?? "refused";

    /// <summary>
    /// Writes the goal onto the area, with its event and its climb, to the context for the caller's one save. The
    /// level rule has been checked, and the area is not already at this goal.
    /// </summary>
    private static void StageGoal(
        HatchContext db, EfHatchArea area, string actor, int level, DateOnly? by, ClimbRaiser raiser,
        EfHatchAreaClimb? open, bool hasLadder, DateTimeOffset now)
    {
        var from = area.GoalLevel is { } was ? new { level = was, by = area.GoalBy } : null;
        var to = new { level = (int?)level, by };
        // Set by a key on an owner's allowance, the history says whose it was; the actor already names the key.
        Record(db, area, actor, EfHatchProjectEvent.GoalSet,
            raiser.AllowanceKey is null
                ? new { id = area.Id, from, to }
                : (object)new { id = area.Id, from, to, onAllowanceOf = raiser.Name },
            now);
        KeepClimb(db, area, actor, level, raiser, open, hasLadder, now);
        area.GoalLevel = level;
        area.GoalBy = by;
        area.UpdatedAt = now;
    }

    /// <summary>Clears the goal the area holds, and ends its open climb, to the context for the caller's one save.</summary>
    private static void StageClear(HatchContext db, EfHatchArea area, string actor, EfHatchAreaClimb? open, DateTimeOffset now)
    {
        Record(db, area, actor, EfHatchProjectEvent.GoalCleared, new
        {
            id = area.Id,
            from = new { level = area.GoalLevel, by = area.GoalBy },
            to = (object?)null,
        }, now);
        if (open is not null) EndClimb(db, area, open, actor, EfHatchAreaClimb.Cleared, now);
        area.GoalLevel = null;
        area.GoalBy = null;
        area.UpdatedAt = now;
    }

    private static bool Raised(EfHatchArea area, int level) => area.GoalLevel is not { } was || level > was;

    /// <summary>Whether <see cref="KeepClimb"/> would open a climb if the project has a ladder, so a read of the ladder is wanted.</summary>
    private static bool NeedsLadder(EfHatchArea area, int level, EfHatchAreaClimb? open) => open is null && Raised(area, level);

    /// <summary>
    /// Opens, keeps or ends the area's climb for a goal about to be written at <paramref name="level"/>, adding rows and
    /// events to the context for the caller's one save. The area still holds the goal it had.
    /// </summary>
    private static void KeepClimb(
        HatchContext db, EfHatchArea area, string actor, int level, ClimbRaiser raiser, EfHatchAreaClimb? open, bool hasLadder, DateTimeOffset now)
    {
        var raised = Raised(area, level);

        if (open is not null)
        {
            // Raised, or the same level with a new day: it goes on. Lowered: it ends.
            if (!raised && level < area.GoalLevel) EndClimb(db, area, open, actor, EfHatchAreaClimb.Lowered, now);

            // Whoever raised last is who a pre-approval comes from.
            if (raised) (open.RaisedBy, open.RaisedByName, open.AllowanceKey) = (raiser.Id, raiser.Name, raiser.AllowanceKey);
            return;
        }

        if (!raised || !hasLadder) return;

        StartClimb(db, area, actor, level, raiser, now);
    }

    /// <summary>
    /// The same goal sent again, in a project with a ladder: it opens a climb where none is open, and starts one that
    /// waits on closed work afresh, so its level files again. Anything else writes nothing.
    /// </summary>
    private static async Task ResendAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, EfHatchArea area, int level, ClimbRaiser raiser, CancellationToken ct)
    {
        if (!await HasLadderAsync(db, area.ProjectId, ct)) return;

        var open = await OpenClimbAsync(db, area.Id, ct);
        if (open is not null && open.WaitingWhy != ClimbWait.Closed) return;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        // The old climb's end is saved before the new row: one climb is open at a time. Two saves, one transaction.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (open is not null)
        {
            EndClimb(db, area, open, actor, EfHatchAreaClimb.Restarted, now);
            await db.SaveChangesAsync(ct);
        }

        StartClimb(db, area, actor, level, raiser, now);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    private static void StartClimb(HatchContext db, EfHatchArea area, string actor, int goal, ClimbRaiser raiser, DateTimeOffset now)
    {
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(),
            ProjectId = area.ProjectId,
            AreaId = area.Id,
            RaisedBy = raiser.Id,
            RaisedByName = raiser.Name,
            AllowanceKey = raiser.AllowanceKey,
            StartedAt = now,
        };
        db.AreaClimbs.Add(climb);
        Record(db, area, actor, EfHatchProjectEvent.ClimbStarted, new { climbId = climb.Id, goal, raisedBy = raiser.Name }, now);
    }

    private static Task<EfHatchAreaClimb?> OpenClimbAsync(HatchContext db, long areaId, CancellationToken ct) =>
        db.AreaClimbs.FirstOrDefaultAsync(c => c.AreaId == areaId && c.EndedAt == null, ct);

    /// <summary>The open climb of each area that has one, tracked, in one read.</summary>
    private static async Task<Dictionary<long, EfHatchAreaClimb>> OpenClimbsAsync(HatchContext db, ICollection<long> areaIds, CancellationToken ct)
    {
        if (areaIds.Count == 0) return [];

        var open = await db.AreaClimbs.Where(c => areaIds.Contains(c.AreaId) && c.EndedAt == null).ToListAsync(ct);

        return open.GroupBy(c => c.AreaId).ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>The ids of the projects, among those given, that have a ladder: see <see cref="HasLadderAsync"/>. One read.</summary>
    private static async Task<HashSet<int>> LaddersAsync(HatchContext db, IReadOnlyCollection<int> projectIds, CancellationToken ct)
    {
        if (projectIds.Count == 0) return [];

        var rows = await db.ProjectLadders.AsNoTracking().Where(l => projectIds.Contains(l.ProjectId)).ToListAsync(ct);

        return rows.Where(r => !LadderDto.IsEmpty(LadderWrites.Read(r))).Select(r => r.ProjectId).ToHashSet();
    }

    internal static void EndClimb(HatchContext db, EfHatchArea area, EfHatchAreaClimb climb, string actor, string why, DateTimeOffset now)
    {
        climb.EndedAt = now;
        climb.EndedWhy = why;
        Record(db, area, actor, EfHatchProjectEvent.ClimbEnded, new { climbId = climb.Id, why }, now);
    }

    /// <summary>Whether the project has a ladder: a row that is not empty, as <c>ReadinessReads</c> counts one.</summary>
    internal static async Task<bool> HasLadderAsync(HatchContext db, int projectId, CancellationToken ct) =>
        await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == projectId, ct) is { } row
        && !LadderDto.IsEmpty(LadderWrites.Read(row));

    /// <summary>
    /// The area's level now, worked out as <see cref="AreaLevelLedger"/> does: its own capabilities with a level, the
    /// newest verdict of each, and whether it has areas under it. Null for a heading.
    /// </summary>
    internal static async Task<int?> StandingAsync(HatchContext db, long areaId, CancellationToken ct) =>
        (await StandingsAsync(db, [areaId], ct)).GetValueOrDefault(areaId);

    /// <summary>
    /// <see cref="StandingAsync"/> for many areas at once, in four reads however many are named. An area with no
    /// level, a heading, holds null.
    /// </summary>
    internal static async Task<Dictionary<long, int?>> StandingsAsync(HatchContext db, ICollection<long> areaIds, CancellationToken ct)
    {
        if (areaIds.Count == 0) return [];

        var parents = (await db.Areas.AsNoTracking()
            .Where(a => a.ParentId != null && areaIds.Contains(a.ParentId.Value))
            .Select(a => a.ParentId!.Value)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();
        var own = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && areaIds.Contains(c.AreaId.Value) && c.Level != null)
            .Select(c => new { c.Id, AreaId = c.AreaId!.Value, Level = c.Level!.Value, c.PlacedByKey })
            .ToListAsync(ct);
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, own.Select(c => c.Id), ct);
        var byArea = own.ToLookup(c => c.AreaId);

        return areaIds.ToDictionary(id => id, id => AreaLevel.OfAreaDrafts(
            byArea[id].Select(c => (c.Level, Holds: newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds, Draft: c.PlacedByKey)).ToList(),
            parents.Contains(id)));
    }

    internal static void Record(HatchContext db, EfHatchArea area, string actor, string kind, object payload, DateTimeOffset at) =>
        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = area.ProjectId,
            AreaId = area.Id,
            Actor = actor,
            Kind = kind,
            Payload = JsonSerializer.Serialize(payload),
            At = at,
        });

    // ---- the reads ----

    /// <summary>
    /// What happened to the area, newest first: its events, and one <c>level_changed</c> for each row of its
    /// level history. <paramref name="take"/> keeps the newest that many of the two together; null keeps all.
    /// </summary>
    internal static async Task<ProjectEventDto[]> EventsAsync(HatchContext db, long areaId, int? take, CancellationToken ct)
    {
        var rows = db.ProjectEvents.AsNoTracking()
            .Where(e => e.AreaId == areaId)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id);
        var events = await (take is { } most ? rows.Take(most) : rows).ToListAsync(ct);

        // Every level row, however few are wanted: what a row was from is what the row before it says.
        var levels = await db.AreaLevels.AsNoTracking()
            .Where(l => l.AreaId == areaId)
            .OrderBy(l => l.At).ThenBy(l => l.Id)
            .ToListAsync(ct);

        // Each row says what the level was from it, and the row before says what it was before: the first has no before.
        var changed = levels.Select((l, i) => new ProjectEventDto(
            -l.Id, l.ProjectId, l.AreaId, l.CapabilityId, "board", EfHatchProjectEvent.LevelChanged,
            IssueEventPayload.Parse(JsonSerializer.Serialize(new { from = i == 0 ? (int?)null : levels[i - 1].Level, to = l.Level, cause = l.Cause })),
            l.At));

        var merged = events.Select(CapabilityWrites.MapEvent).Concat(changed)
            .OrderByDescending(e => e.At).ThenByDescending(e => Math.Abs(e.Id)); // a level row's id is negated, so by size, not sign

        return (take is { } newest ? merged.Take(newest) : merged).ToArray();
    }

    /// <summary>
    /// A project's areas in order: each top-level area, then the areas under it, each
    /// carrying how many capabilities it holds at each level. Each area counts only its own.
    /// </summary>
    internal static async Task<AreaDto[]> ReadAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var rows = await db.Areas.AsNoTracking().Where(a => a.ProjectId == projectId).ToListAsync(ct);

        var counts = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && c.Area!.ProjectId == projectId)
            .GroupBy(c => new { c.AreaId, c.Level })
            .Select(g => new { g.Key.AreaId, g.Key.Level, Count = g.Count() })
            .ToListAsync(ct);

        var byLevel = new Dictionary<long, int[]>();
        foreach (var c in counts)
        {
            if (c.AreaId is not { } areaId || c.Level is not { } level || !ReadinessScale.IsWritable(level)) continue;
            if (!byLevel.TryGetValue(areaId, out var row)) byLevel[areaId] = row = new int[ReadinessScale.MaxLevel];
            row[level - 1] = c.Count;
        }

        var names = rows.ToDictionary(r => r.Id, r => r.Name);
        var children = rows.Where(r => r.ParentId is not null).ToLookup(r => r.ParentId!.Value);

        IEnumerable<EfHatchArea> Ordered(IEnumerable<EfHatchArea> siblings) => siblings.OrderBy(r => r.Position).ThenBy(r => r.Id);

        var ordered = new List<EfHatchArea>();
        foreach (var top in Ordered(rows.Where(r => r.ParentId is null)))
        {
            ordered.Add(top);
            ordered.AddRange(Ordered(children[top.Id]));
        }

        return ordered.Select(r => Map(r, r.ParentId is { } p ? names.GetValueOrDefault(p) : null, byLevel.GetValueOrDefault(r.Id) ?? new int[ReadinessScale.MaxLevel])).ToArray();
    }

    internal static async Task<AreaDto> ReadOneAsync(HatchContext db, long id, CancellationToken ct)
    {
        var projectId = await db.Areas.AsNoTracking().Where(a => a.Id == id).Select(a => a.ProjectId).SingleAsync(ct);
        return (await ReadAsync(db, projectId, ct)).Single(a => a.Id == id);
    }

    internal static AreaDto Map(EfHatchArea a, string? parentName, int[] capabilitiesByLevel) =>
        new(a.Id, a.ProjectId, a.ParentId, a.Position, a.Name, FullName(parentName, a.Name), a.Summary,
            a.GoalLevel, a.GoalBy, capabilitiesByLevel, a.CreatedBy, a.CreatedAt, a.UpdatedAt,
            a.Note, a.NoteBy, a.NoteAt, a.PitchId);
}

/// <summary>Who a climb is raised by: a person's id, or null for a key, and the name to keep beside it.</summary>
/// <param name="AllowanceKey">
/// The key that raised it on that person's agent allowance, or null where the person raised it themselves.
/// </param>
internal readonly record struct ClimbRaiser(Guid? Id, string Name, string? AllowanceKey = null);
