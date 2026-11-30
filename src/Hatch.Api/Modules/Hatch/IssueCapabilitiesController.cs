using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// An ambition's capabilities: rows with a statement and a how-to-tell line,
/// read in order and written one at a time. Every route answers 400 on an
/// issue that is not an ambition.
/// </summary>
/// <remarks>
/// <see cref="EfHatchCapability.Position"/> runs 1 to n with no gaps, and
/// every write here leaves it so - there is no unique index to lean on, so the
/// tests do. A write that changes nothing writes no event and moves no
/// <c>UpdatedAt</c>, as <see cref="IssueDreamsController"/> does. A key may
/// read anywhere but write only left of the implementation column: see
/// <see cref="GateAsync"/>. A verdict is the exception: <c>POST .../verdicts</c>
/// never gates, so a key may record one in any column.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/capabilities")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueCapabilitiesController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CapabilityDto[]>> GetCapabilities(string key, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;

        return await ReadAsync(issue.Id, ct);
    }

    [HttpPost]
    public async Task<ActionResult<CapabilityDto>> PostCapability(string key, CapabilityCreateRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await GateAsync(issue, ct) is { } gated) return gated;

        if (Blank(request.Statement, request.HowToTell) is { } blank) return blank;
        var statement = request.Statement.Trim();
        var howToTell = request.HowToTell.Trim();
        if (TooLong(statement, howToTell) is { } tooLong) return tooLong;
        var name = NameOrNull(request.Name);
        if (BadName(name) is { } badName) return badName;

        var rows = await RowsAsync(issue.Id, ct);
        var position = request.Position ?? rows.Count + 1;
        if (position < 1 || position > rows.Count + 1)
            return BadRequest($"position {position} is outside 1 to {rows.Count + 1} - {key} holds {rows.Count}");

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        // The row first, so its id is there for the event: two saves, one transaction.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        foreach (var row in rows.Where(r => r.Position >= position).OrderByDescending(r => r.Position))
        {
            row.Position++;
        }

        var added = new EfHatchCapability
        {
            IssueId = issue.Id,
            Position = position,
            Statement = statement,
            HowToTell = howToTell,
            Name = name,
            CreatedBy = actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Capabilities.Add(added);
        await db.SaveChangesAsync(ct);

        issue.Events.Add(Event(actor, EfHatchIssueEvent.CapabilityAdded, new { id = added.Id, position, statement, howToTell, name }, now));
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return CreatedAtAction(nameof(GetCapabilities), new { key }, Map(added, null, []));
    }

    [HttpPatch("{id:long}")]
    public async Task<ActionResult<CapabilityDto>> PatchCapability(string key, long id, CapabilityPatchRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await GateAsync(issue, ct) is { } gated) return gated;

        if (await CapabilityAsync(issue.Id, id, ct) is not { } row) return NotFound();

        if (request.Statement is not null && Blank(request.Statement) is { } blankStatement) return blankStatement;
        if (request.HowToTell is not null && Blank(request.HowToTell) is { } blankHowToTell) return blankHowToTell;

        var statement = request.Statement?.Trim() ?? row.Statement;
        var howToTell = request.HowToTell?.Trim() ?? row.HowToTell;
        if (TooLong(statement, howToTell) is { } tooLong) return tooLong;

        // Left out keeps the name; "" or blank clears it.
        var name = request.Name is null ? row.Name : NameOrNull(request.Name);
        if (BadName(name) is { } badName) return badName;

        var wordsChanged = statement != row.Statement || howToTell != row.HowToTell;
        var nameChanged = name != row.Name;
        if (!wordsChanged && !nameChanged)
            return await MapOneAsync(row, ct);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        // A name alone is no change to what the ambition promises: its own kind, which
        // AmbitionChanges.Kinds leaves out, so it opens no change and sends no session.
        issue.Events.Add(wordsChanged
            ? Event(
                actor,
                EfHatchIssueEvent.CapabilityEdited,
                new
                {
                    id = row.Id,
                    position = row.Position,
                    from = new { statement = row.Statement, howToTell = row.HowToTell, name = row.Name },
                    to = new { statement, howToTell, name },
                },
                now)
            : Event(
                actor,
                EfHatchIssueEvent.CapabilityNamed,
                new { id = row.Id, position = row.Position, from = row.Name, to = name },
                now));

        row.Statement = statement;
        row.HowToTell = howToTell;
        row.Name = name;
        row.UpdatedAt = now;
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return await MapOneAsync(row, ct);
    }

    /// <summary>
    /// Puts the capabilities in the order the body names. The body must name
    /// every capability once and nothing else; a body that names the order
    /// already there writes nothing.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<CapabilityDto[]>> PutOrder(string key, CapabilityOrderRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await GateAsync(issue, ct) is { } gated) return gated;

        var rows = await RowsAsync(issue.Id, ct);
        var wanted = request.Ids;
        var held = rows.Select(r => r.Id).ToHashSet();

        if (wanted.Distinct().Count() != wanted.Count)
            return BadRequest("the order names a capability twice");
        if (wanted.Where(id => !held.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } foreign)
            return BadRequest($"capability {foreign} is not one of {key}'s");
        if (wanted.Count != rows.Count)
            return BadRequest($"the order names {wanted.Count} of {key}'s {rows.Count} capabilities - it must name every one");

        var before = rows.Select(r => r.Id).ToList();
        if (!before.SequenceEqual(wanted))
        {
            var now = time.GetUtcNow();
            var actor = await caller.ActorNameAsync(ct);
            var byId = rows.ToDictionary(r => r.Id);

            for (var i = 0; i < wanted.Count; i++)
            {
                var row = byId[wanted[i]];
                if (row.Position == i + 1) continue;
                row.Position = i + 1;
                row.UpdatedAt = now;
            }

            issue.Events.Add(Event(actor, EfHatchIssueEvent.CapabilityMoved, new { from = before, to = wanted }, now));
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await ReadAsync(issue.Id, ct);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> DeleteCapability(string key, long id, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await GateAsync(issue, ct) is { } gated) return gated;

        var rows = await RowsAsync(issue.Id, ct);
        if (rows.FirstOrDefault(r => r.Id == id) is not { } row) return NotFound();

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        foreach (var later in rows.Where(r => r.Position > row.Position).OrderBy(r => r.Position))
        {
            later.Position--;
            later.UpdatedAt = now;
        }

        db.Capabilities.Remove(row);
        issue.Events.Add(Event(
            actor, EfHatchIssueEvent.CapabilityRemoved,
            new { id = row.Id, position = row.Position, statement = row.Statement, howToTell = row.HowToTell, name = row.Name }, now));
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    [HttpGet("{id:long}/verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto[]>> GetVerdicts(string key, long id, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityAsync(issue.Id, id, ct) is null) return NotFound();

        var rows = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => v.CapabilityId == id)
            .OrderByDescending(v => v.Id)
            .ToListAsync(ct);

        return rows.Select(MapVerdict).ToArray();
    }

    /// <summary>Never gated: see the class remarks.</summary>
    [HttpPost("{id:long}/verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto>> PostVerdict(string key, long id, CapabilityVerdictRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityAsync(issue.Id, id, ct) is not { } capability) return NotFound();

        var verdict = (request.Verdict ?? string.Empty).Trim();
        var lookedAt = (request.LookedAt ?? string.Empty).Trim();
        var sha = (request.Sha ?? string.Empty).Trim();

        if (verdict is not (EfHatchCapabilityVerdict.Holds or EfHatchCapabilityVerdict.DoesNotHold or EfHatchCapabilityVerdict.CannotTell))
            return BadRequest(
                $"a verdict is one of {EfHatchCapabilityVerdict.Holds}, {EfHatchCapabilityVerdict.DoesNotHold} and {EfHatchCapabilityVerdict.CannotTell}");
        if (string.IsNullOrEmpty(lookedAt)) return BadRequest("lookedAt may not be blank");
        if (string.IsNullOrEmpty(sha)) return BadRequest("sha may not be blank");
        if (lookedAt.Length > EfHatchCapabilityVerdict.MaxLookedAtLength)
            return BadRequest($"lookedAt is at most {EfHatchCapabilityVerdict.MaxLookedAtLength} characters");
        if (sha.Length > EfHatchCapabilityVerdict.MaxShaLength)
            return BadRequest($"sha is at most {EfHatchCapabilityVerdict.MaxShaLength} characters");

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
        db.CapabilityVerdicts.Add(added);

        issue.Events.Add(Event(
            actor,
            EfHatchIssueEvent.CapabilityJudged,
            new { id = capability.Id, position = capability.Position, verdict, sha, author = actor },
            now));
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetVerdicts), new { key, id }, MapVerdict(added));
    }

    /// <summary>
    /// A key, not a person, and only once the ambition has reached the
    /// implementation column, passed it, or been deferred. What an ambition
    /// asks for is settled before work on it starts; after that, changing it
    /// is a person's call. Reads are never gated. A person is never refused
    /// here. Checked in the action rather than left to <c>RoleGate</c>, for
    /// <see cref="IssuesController"/>'s reason: this route has to go on
    /// accepting a key.
    /// </summary>
    private async Task<ObjectResult?> GateAsync(EfHatchIssue issue, CancellationToken ct)
    {
        if (!await caller.IsProgramAsync(ct)) return null;

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        if (statuses.Any(s => s.Id == issue.StatusId && s.IsDeferred))
            return Forbidden("writing a capability on a deferred ambition is a person's call, not an agent's");

        return Columns.AtOrPastImplementation(statuses, issue.StatusId)
            ? Forbidden("writing a capability past the implementation column is a person's call, not an agent's")
            : null;
    }

    private static ObjectResult Forbidden(string why) => new(why) { StatusCode = StatusCodes.Status403Forbidden };

    private static BadRequestObjectResult? NotAnAmbition(EfHatchIssue issue, string key) =>
        issue.Type == "ambition" ? null : new($"only an ambition takes capabilities - {key} is a {issue.Type}");

    private BadRequestObjectResult? Blank(params string[] lines) =>
        lines.Any(string.IsNullOrWhiteSpace) ? new("a capability needs a statement and a how-to-tell line, and neither may be blank") : null;

    private BadRequestObjectResult? TooLong(string statement, string howToTell)
    {
        if (statement.Length > EfHatchCapability.MaxStatementLength)
            return new($"a statement is at most {EfHatchCapability.MaxStatementLength} characters");
        if (howToTell.Length > EfHatchCapability.MaxHowToTellLength)
            return new($"a how-to-tell line is at most {EfHatchCapability.MaxHowToTellLength} characters");
        return null;
    }

    /// <summary>The name trimmed, or null where it is left out or blank.</summary>
    private static string? NameOrNull(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    private static BadRequestObjectResult? BadName(string? name) =>
        name is not null && (name.Length > EfHatchCapability.MaxNameLength || name.Contains('\r') || name.Contains('\n'))
            ? new($"a name is one line of at most {EfHatchCapability.MaxNameLength} characters")
            : null;

    private async Task<List<EfHatchCapability>> RowsAsync(long issueId, CancellationToken ct) =>
        await db.Capabilities.Where(c => c.IssueId == issueId).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync(ct);

    private async Task<EfHatchCapability?> CapabilityAsync(long issueId, long id, CancellationToken ct) =>
        await db.Capabilities.FirstOrDefaultAsync(c => c.Id == id && c.IssueId == issueId, ct);

    private async Task<CapabilityDto[]> ReadAsync(long issueId, CancellationToken ct)
    {
        var rows = await db.Capabilities.AsNoTracking().Where(c => c.IssueId == issueId).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var newest = await NewestVerdictsAsync(db, ids, ct);
        var servedBy = await ServedByAsync(ids, ct);
        return rows.Select(r => Map(r, newest.GetValueOrDefault(r.Id), servedBy.GetValueOrDefault(r.Id, []))).ToArray();
    }

    private async Task<CapabilityDto> MapOneAsync(EfHatchCapability row, CancellationToken ct)
    {
        var newest = await NewestVerdictsAsync(db, [row.Id], ct);
        var servedBy = await ServedByAsync([row.Id], ct);
        return Map(row, newest.GetValueOrDefault(row.Id), servedBy.GetValueOrDefault(row.Id, []));
    }

    /// <summary>
    /// The keys of the epics linked to each capability id given, in key order -
    /// one grouped query, as <see cref="IssueProjection"/> reads filed keys.
    /// </summary>
    private async Task<Dictionary<long, IReadOnlyList<string>>> ServedByAsync(IEnumerable<long> capabilityIds, CancellationToken ct)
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

    private static CapabilityDto Map(EfHatchCapability c, EfHatchCapabilityVerdict? newest, IReadOnlyList<string> servedBy) =>
        new(c.Id, c.Position, c.Statement, c.HowToTell, c.Name, CapabilityShortName.Of(c.Name, c.Statement), c.CreatedBy, c.CreatedAt, c.UpdatedAt,
            newest?.Verdict ?? EfHatchCapabilityVerdict.NotChecked, newest is null ? null : MapVerdict(newest), servedBy);

    private static CapabilityVerdictDto MapVerdict(EfHatchCapabilityVerdict v) =>
        new(v.Id, v.CapabilityId, v.Verdict, v.LookedAt, v.Sha, v.Author, v.CreatedAt);

    private async Task<EfHatchIssue?> LoadAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
    }

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };
}
