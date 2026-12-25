using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's own saved views of the Steer list, and which of them it opens with. Kept on the person, so a view saved
/// at a desk is there on a phone. Every write answers the fresh list.
/// </summary>
/// <remarks>
/// Its own controller, with no class-level attribute, for <see cref="MeHomeController"/>'s reason: a view is a person's
/// own, never an agent's. The checks run person, then principal, then the body, so a key never learns which words are
/// valid.
/// </remarks>
[ApiController]
[Route("api/me/readiness-views")]
public class MeReadinessViewsController(
    HatchContext db,
    ICallerIdentity caller,
    IActorDirectory directory,
    TimeProvider time) : ControllerBase
{
    private const string TakenName = "you already have a view with that name";

    /// <summary>The caller's saved views and the choice the list opens with.</summary>
    [HttpGet]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ReadinessViewListDto>> GetViews(CancellationToken ct)
    {
        var (personId, refusal) = await PersonAsync(ct);
        if (refusal is not null) return refusal;

        return await ListAsync(personId, ct);
    }

    /// <summary>Saves a new view.</summary>
    [HttpPost]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ReadinessViewListDto>> PostView([FromBody] PostReadinessViewRequest body, CancellationToken ct)
    {
        var (personId, refusal) = await PersonAsync(ct);
        if (refusal is not null) return refusal;

        var name = body?.Name?.Trim() ?? "";
        if (ReadinessViewQuery.NameRefusal(name) is { } badName) return BadRequest(badName);

        var (query, badQuery) = ReadinessViewQuery.Normalise(body?.Query);
        if (badQuery is not null) return BadRequest(badQuery);

        var key = name.ToLowerInvariant();
        if (await db.PersonReadinessViews.AnyAsync(v => v.PersonId == personId && v.NameKey == key, ct))
            return Conflict(TakenName);

        if (await db.PersonReadinessViews.CountAsync(v => v.PersonId == personId, ct) >= ReadinessViewQuery.MostViews)
            return BadRequest($"a person may keep at most {ReadinessViewQuery.MostViews} views");

        var id = Guid.NewGuid();
        var now = time.GetUtcNow();
        db.PersonReadinessViews.Add(new EfHatchPersonReadinessView
        {
            Id = id, PersonId = personId, Name = name, NameKey = key, Query = query, CreatedAt = now, UpdatedAt = now,
        });

        return await SaveNamedAsync(personId, id, key, ct);
    }

    /// <summary>Renames a view, changes what it holds, or both.</summary>
    [HttpPatch("{id:guid}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ReadinessViewListDto>> PatchView(
        Guid id, [FromBody] PatchReadinessViewRequest body, CancellationToken ct)
    {
        var (personId, refusal) = await PersonAsync(ct);
        if (refusal is not null) return refusal;

        var row = await db.PersonReadinessViews.FirstOrDefaultAsync(v => v.Id == id && v.PersonId == personId, ct);
        if (row is null) return NotFound();

        if (body is null || (body.Name is null && body.Query is null))
            return BadRequest("a change to a view names a name, a query or both");

        if (body.Name is not null)
        {
            var name = body.Name.Trim();
            if (ReadinessViewQuery.NameRefusal(name) is { } badName) return BadRequest(badName);

            var taken = name.ToLowerInvariant();
            if (await db.PersonReadinessViews.AnyAsync(v => v.PersonId == personId && v.NameKey == taken && v.Id != id, ct))
                return Conflict(TakenName);

            row.Name = name;
            row.NameKey = taken;
        }

        if (body.Query is not null)
        {
            var (query, badQuery) = ReadinessViewQuery.Normalise(body.Query);
            if (badQuery is not null) return BadRequest(badQuery);

            row.Query = query;
        }

        row.UpdatedAt = time.GetUtcNow();

        return await SaveNamedAsync(personId, id, row.NameKey, ct);
    }

    /// <summary>Removes a view. Where the list opens with it, that choice goes in the same save.</summary>
    [HttpDelete("{id:guid}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ReadinessViewListDto>> DeleteView(Guid id, CancellationToken ct)
    {
        var (personId, refusal) = await PersonAsync(ct);
        if (refusal is not null) return refusal;

        var row = await db.PersonReadinessViews.FirstOrDefaultAsync(v => v.Id == id && v.PersonId == personId, ct);
        if (row is null) return NotFound();

        db.PersonReadinessViews.Remove(row);

        var opens = await db.PersonReadinessOpens.FirstOrDefaultAsync(o => o.PersonId == personId, ct);
        if (opens?.Open == ReadinessViewQuery.Saved(id)) db.PersonReadinessOpens.Remove(opens);

        await db.SaveChangesAsync(ct);

        return await ListAsync(personId, ct);
    }

    /// <summary>Chooses the view the list opens with, or none.</summary>
    [HttpPut("opens")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ReadinessViewListDto>> PutOpens(
        [FromBody] PutReadinessViewOpensRequest body, CancellationToken ct)
    {
        var (personId, refusal) = await PersonAsync(ct);
        if (refusal is not null) return refusal;

        if (body is null) return BadRequest("say what the list opens with in open, or null for none");

        var open = body.Open;
        if (open is not null)
        {
            if (ReadinessViewQuery.OpensRefusal(open) is { } badOpen) return BadRequest(badOpen);

            if (ReadinessViewQuery.SavedId(open) is { } id)
            {
                if (!await db.PersonReadinessViews.AnyAsync(v => v.Id == id && v.PersonId == personId, ct))
                    return BadRequest("that saved view is not one of yours");

                open = ReadinessViewQuery.Saved(id);
            }
        }

        var row = await db.PersonReadinessOpens.FirstOrDefaultAsync(o => o.PersonId == personId, ct);
        if (open is null)
        {
            if (row is not null) db.PersonReadinessOpens.Remove(row);
        }
        else if (row is null)
            db.PersonReadinessOpens.Add(new EfHatchPersonReadinessOpens { PersonId = personId, Open = open, UpdatedAt = time.GetUtcNow() });
        else
        {
            row.Open = open;
            row.UpdatedAt = time.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);

        return await ListAsync(personId, ct);
    }

    private async Task<ReadinessViewListDto> ListAsync(Guid personId, CancellationToken ct)
    {
        var rows = await db.PersonReadinessViews.AsNoTracking()
            .Where(v => v.PersonId == personId)
            .OrderBy(v => v.CreatedAt).ThenBy(v => v.NameKey)
            .ToListAsync(ct);
        var opens = await db.PersonReadinessOpens.AsNoTracking()
            .Where(o => o.PersonId == personId)
            .Select(o => o.Open)
            .FirstOrDefaultAsync(ct);

        return new ReadinessViewListDto(rows.Select(v => new ReadinessViewDto(v.Id, v.Name, v.Query)).ToList(), opens);
    }

    /// <summary>Saves a view's name, answering the taken-name sentence where another save of it landed first.</summary>
    private async Task<ActionResult<ReadinessViewListDto>> SaveNamedAsync(Guid personId, Guid id, string key, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.PersonReadinessViews.AnyAsync(v => v.PersonId == personId && v.NameKey == key && v.Id != id, ct))
                return Conflict(TakenName);

            throw;
        }

        return await ListAsync(personId, ct);
    }

    // ---- The one narrowing ----

    /// <summary>
    /// The person calling, or the refusal. A key is refused here as well as by the attribute, for
    /// <see cref="MeHomeController"/>'s reason: the role gate is dormant wherever the wall is off.
    /// </summary>
    private async Task<(Guid PersonId, ObjectResult? Refusal)> PersonAsync(CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return (default, Forbidden("saved views are a person's own, not an agent's"));

        return await directory.PrincipalAsync(ct) is { } principal
            ? (principal.Id, null)
            : (default, Forbidden("saving a view needs somebody signed in"));
    }

    private static ObjectResult Forbidden(string sentence) =>
        new(sentence) { StatusCode = StatusCodes.Status403Forbidden };
}
