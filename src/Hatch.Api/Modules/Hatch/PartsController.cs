using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The board's part: how it is set, the notebook of what it is watching, and
/// the record of its looks and passes - see <see cref="EfHatchPart"/>,
/// <see cref="PartNotebook"/> and <see cref="PartJob"/>. A part reads every
/// project, so a caller whose scope is narrower is told there is nothing here.
/// Only an admin sets it; only a person asks it to look or writes to its notebook.
/// </summary>
[ApiController]
[Route("api/parts/board")]
public class PartsController(
    HatchContext db, IAuthService keys, ICallerIdentity caller, TimeProvider time, RunnerSessions sessions, GooseWatch watch)
    : ControllerBase
{
    /// <summary>How many days back an action's record goes.</summary>
    public const int RecordDays = 30;

    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>Why a pass that was open when the runner was changed ended.</summary>
    public const string RunnerChangedWhy = "the part's runner was changed";

    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<PartDto>> GetPart(CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var part = await db.Parts.AsNoTracking().FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part is null) return Ok(Map(null, null) with { State = PartWatch.Off() });

        var runner = part.ApiKeyId is { } id ? (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == id) : null;
        var dto = Map(part, runner?.Name) with { RunnerTakes = await RunnerTakesAsync(runner, ct) };
        return Ok(await WithRecordAsync(dto, part.Id, ct));
    }

    /// <summary>Replaces the settings, and makes the row the first time.</summary>
    [HttpPut]
    [RequireAdmin]
    public async Task<ActionResult<PartDto>> PutPart(PartWriteRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var glance = Trimmed(request.GlanceModel);
        var look = Trimmed(request.LookModel);
        var gap = request.GapMinutes ?? EfHatchPart.DefaultGapMinutes;
        var passes = request.PassesPerDay ?? EfHatchPart.DefaultPassesPerDay;

        if (glance?.Length > EfHatchPart.MaxModelLength || look?.Length > EfHatchPart.MaxModelLength)
            return BadRequest($"a model name is at most {EfHatchPart.MaxModelLength} characters");
        if (gap is < EfHatchPart.MinGapMinutes or > EfHatchPart.MaxGapMinutes)
            return BadRequest($"gapMinutes is {EfHatchPart.MinGapMinutes} to {EfHatchPart.MaxGapMinutes}");
        if (passes is < EfHatchPart.MinPassesPerDay or > EfHatchPart.MaxPassesPerDay)
            return BadRequest($"passesPerDay is {EfHatchPart.MinPassesPerDay} to {EfHatchPart.MaxPassesPerDay}");

        EfApiKey? runner = null;
        if (Trimmed(request.Runner) is { } name)
        {
            runner = (await keys.ListApiKeysAsync(ct))
                .FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal) && k.IsLive(time.GetUtcNow()));
            if (runner is null) return BadRequest($"there is no runner called {name}");
            if (glance is null || look is null) return BadRequest("a runner needs both a glanceModel and a lookModel");
        }

        var part = await db.Parts.FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part is null)
        {
            part = new EfHatchPart { Name = EfHatchPart.Board };
            db.Parts.Add(part);
        }

        // A pass made for one runner is not left for another, or for none.
        if (part.Id != 0 && (runner is null || runner.Id != part.ApiKeyId))
        {
            await PartPassEnds.LoseAsync(
                db, db.PartPasses.Where(p => p.PartId == part.Id), time.GetUtcNow(), RunnerChangedWhy, ct);
        }

        // On since the runner last changed to one: the same runner saved again keeps its floor.
        if (runner is null) part.OnSince = null;
        else if (runner.Id != part.ApiKeyId) part.OnSince = time.GetUtcNow();

        part.ApiKeyId = runner?.Id;
        part.GlanceModel = glance;
        part.LookModel = look;
        part.GapMinutes = gap;
        part.PassesPerDay = passes;
        await db.SaveChangesAsync(ct);

        var dto = Map(part, runner?.Name) with { RunnerTakes = await RunnerTakesAsync(runner, ct) };
        return Ok(await WithRecordAsync(dto, part.Id, ct));
    }

    /// <summary>A person asks for a look. The part's next one makes a pass, the gap notwithstanding.</summary>
    [HttpPost("look")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> AskForLook(CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var part = await db.Parts.FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part?.ApiKeyId is null) return Conflict("the part is off: an admin names its runner first");

        var now = time.GetUtcNow();
        var dayAgo = now.AddDays(-1);
        if (await db.PartPasses.CountAsync(p => p.PartId == part.Id && p.CreatedAt > dayAgo, ct) >= part.PassesPerDay)
            return Conflict($"the part has made all {part.PassesPerDay} of its passes in the last 24 hours");

        part.AskedAt = now;
        part.AskedBy = await caller.ActorNameAsync(ct);
        await db.SaveChangesAsync(ct);

        return Accepted();
    }

    /// <summary>
    /// Each kind of action the part may propose: what it is, how far the part may go with it on its own, and
    /// what came of it in the last 30 days. A kind no admin has set reads <c>propose</c>.
    /// </summary>
    [HttpGet("actions")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PartActionDto>>> ListActions(CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        return Ok(await ActionsAsync(ct));
    }

    private async Task<List<PartActionDto>> ActionsAsync(CancellationToken ct)
    {
        var levels = await db.PartLevels.AsNoTracking().ToDictionaryAsync(l => l.Kind, ct);
        var cutoff = time.GetUtcNow().AddDays(-RecordDays);
        var ended = await db.PartProposals.AsNoTracking()
            .Where(p => p.EndedAt >= cutoff)
            .GroupBy(p => new { p.Kind, p.State })
            .Select(g => new { g.Key.Kind, g.Key.State, Count = g.Count() })
            .ToListAsync(ct);

        int Of(string kind, string state) => ended.Where(e => e.Kind == kind && e.State == state).Sum(e => e.Count);

        return PartActions.All.Select(a =>
        {
            levels.TryGetValue(a.Kind, out var level);
            return new PartActionDto(
                a.Kind, a.Words, a.Undoable, level?.Level ?? EfHatchPartLevel.Propose, level?.SetBy, level?.SetAt,
                new PartActionCountsDto(
                    Of(a.Kind, EfHatchPartProposal.Pressed), Of(a.Kind, EfHatchPartProposal.Declined),
                    Of(a.Kind, EfHatchPartProposal.Expired) + Of(a.Kind, EfHatchPartProposal.Stale),
                    Of(a.Kind, EfHatchPartProposal.DoneAlone),
                    Of(a.Kind, EfHatchPartProposal.Undone)));
        }).ToList();
    }

    /// <summary>
    /// Sets how far the part may go with a kind of action. Only an admin: a key never sets a level, so the part
    /// cannot widen its own. A kind with no undo is held at <c>propose</c> or below.
    /// </summary>
    [HttpPut("actions/{kind}/level")]
    [RequireAdmin]
    public async Task<ActionResult<PartActionDto>> PutLevel(string kind, PartLevelRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();
        if (PartActions.Find(kind) is not { } action) return NotFound();

        var level = request.Level?.Trim();
        if (PartActions.LevelRefusal(action, level) is { } refusal) return BadRequest(refusal);

        var row = await db.PartLevels.FirstOrDefaultAsync(l => l.Kind == kind, ct);
        if (row is null)
        {
            row = new EfHatchPartLevel { Kind = kind, Level = level!, SetBy = "" };
            db.PartLevels.Add(row);
        }

        row.Level = level!;
        row.SetBy = await caller.ActorNameAsync(ct);
        row.SetById = await caller.PersonIdAsync(ct) ?? (await caller.LocalAsync(ct))?.Id;
        row.SetAt = time.GetUtcNow();

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Conflict("another admin set this level at the same moment: read it and try again");
        }

        return Ok((await ActionsAsync(ct)).Single(a => a.Kind == kind));
    }

    /// <summary>Passes newest first, without their texts - those are at <c>api/parts/passes/{id}</c>.</summary>
    [HttpGet("passes")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PartPassRowDto>>> ListPasses([FromQuery] int? limit, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var rows = await PartPassRows.Of(db.PartPasses.AsNoTracking()
                .Where(p => p.Part!.Name == EfHatchPart.Board)
                .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
                .Take(Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit)))
            .ToListAsync(ct);

        return Ok(rows.Select(PartPassRows.Map).ToList());
    }

    /// <summary>The runs of looks that made no pass, newest first.</summary>
    [HttpGet("looks")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PartLookDto>>> ListLooks([FromQuery] int? limit, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var rows = await db.PartLooks.AsNoTracking()
            .Where(l => l.Part!.Name == EfHatchPart.Board)
            .OrderByDescending(l => l.LastAt).ThenByDescending(l => l.Id)
            .Take(Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit))
            .Select(l => new PartLookDto(l.Id, l.FirstAt, l.LastAt, l.Looks))
            .ToListAsync(ct);

        return Ok(rows);
    }

    /// <summary>Open threads, soonest to look first; <paramref name="all"/> adds closed ones. Never a deleted one.</summary>
    [HttpGet("threads")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PartThreadDto>>> ListThreads([FromQuery] bool? all, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var rows = db.PartThreads.AsNoTracking()
            .Include(t => t.Issue).ThenInclude(i => i!.Project)
            .Where(t => t.DeletedAt == null);
        if (all != true) rows = rows.Where(t => t.ClosedAt == null);

        var list = await rows.OrderBy(t => t.ClosedAt != null).ThenBy(t => t.LookAt).ThenBy(t => t.Id).ToListAsync(ct);
        return Ok(list.Select(MapThread).ToList());
    }

    /// <summary>A person's correction. Their words stand: the part cannot reword them.</summary>
    [HttpPatch("threads/{id:long}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<PartThreadDto>> PatchThread(long id, PartThreadPatchRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var row = await db.PartThreads.Include(t => t.Issue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct);
        if (row is null) return NotFound();
        if (row.ClosedAt is not null) return Conflict("the thread is closed");

        var watching = request.Watching?.Trim();
        var expects = request.Expects?.Trim();
        if (watching is not null && watching.Length is 0 or > EfHatchPartThread.MaxWatchingLength)
            return BadRequest($"watching is 1 to {EfHatchPartThread.MaxWatchingLength} characters");
        if (expects is not null && expects.Length is 0 or > EfHatchPartThread.MaxExpectsLength)
            return BadRequest($"expects is 1 to {EfHatchPartThread.MaxExpectsLength} characters");

        var now = time.GetUtcNow();
        if (request.LookAt is { } lookAt && PartNotebook.LookAtRefusal(lookAt, now) is { } refusal) return BadRequest(refusal);

        if (watching is not null) row.Watching = watching;
        if (expects is not null) row.Expects = expects;
        if (request.LookAt is { } at) row.LookAt = at;

        row.CorrectedBy = await caller.ActorNameAsync(ct);
        row.CorrectedAt = now;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return Ok(MapThread(row));
    }

    /// <summary>Deletes a thread, closed or open, by marking it. The part is kept from opening it again for a while.</summary>
    [HttpDelete("threads/{id:long}")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> DeleteThread(long id, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var row = await db.PartThreads.FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct);
        if (row is null) return NotFound();

        var now = time.GetUtcNow();
        row.DeletedAt = now;
        row.DeletedBy = await caller.ActorNameAsync(ct);
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    /// <summary>
    /// Whether the part's runner takes passes: one live session that can is enough. A revoked key
    /// has no live session, as a conversation reads it. Null where there is no runner.
    /// </summary>
    private async Task<PartRunnerDto?> RunnerTakesAsync(EfApiKey? runner, CancellationToken ct)
    {
        if (runner is null) return null;

        var now = time.GetUtcNow();
        var rows = await db.RunnerSessions.AsNoTracking()
            .Where(s => s.ApiKeyId == runner.Id).OrderBy(s => s.Id).ToListAsync(ct);
        var live = runner.IsLive(now) ? rows.Where(s => sessions.IsLive(s, now)).ToList() : [];

        if (live.Any(s => s.Passes == true)) return new("takes");
        if (live.Select(s => s.PassesWhy).FirstOrDefault(w => !string.IsNullOrEmpty(w)) is { } why) return new("cannot", why);
        return new(live.Count > 0 ? "too-old" : "away");
    }

    /// <summary>The settings with what the part has done: its last pass, its open one and when it last looked.</summary>
    private async Task<PartDto> WithRecordAsync(PartDto dto, long partId, CancellationToken ct)
    {
        var passes = db.PartPasses.AsNoTracking().Where(p => p.PartId == partId);

        var last = await PartPassRows.Of(passes.Where(p => p.EndedAt != null)
                .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id))
            .FirstOrDefaultAsync(ct);
        var open = await PartPassRows.Of(passes.Where(p => p.EndedAt == null)).FirstOrDefaultAsync(ct);

        // A look that made a pass is in no row, so the newest pass counts too.
        var looked = await db.PartLooks.Where(l => l.PartId == partId).MaxAsync(l => (DateTimeOffset?)l.LastAt, ct);
        var made = await passes.MaxAsync(p => (DateTimeOffset?)p.CreatedAt, ct);

        return dto with
        {
            LastPass = last is null ? null : PartPassRows.Map(last),
            OpenPass = open is null ? null : PartPassRows.Map(open),
            LastLookAt = looked > made || made is null ? looked : made,
            State = await PartWatch.JudgeAsync(db, keys, watch, time.GetUtcNow(), ct),
        };
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static PartDto Map(EfHatchPart? part, string? runner) => new(
        EfHatchPart.Board, runner, part?.GlanceModel, part?.LookModel,
        part?.GapMinutes ?? EfHatchPart.DefaultGapMinutes, part?.PassesPerDay ?? EfHatchPart.DefaultPassesPerDay,
        part?.AskedAt, part?.AskedBy);

    private static PartThreadDto MapThread(EfHatchPartThread t) => new(
        t.Id, t.Issue is { Project: { } p } issue ? IssueKey.Format(p.Key, issue.Number) : null, t.Thing,
        t.Watching, t.Expects, t.LookAt, t.CorrectedBy, t.CorrectedAt, t.ClosedAt);
}
