using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Numbers on areas: posting one at a time or up to 1,000 on one project's areas, removing a name, and
/// reading one area's history. See <see cref="EfHatchAreaNumber"/> and <see cref="AreaNumberWrites"/>.
/// </summary>
/// <remarks>
/// Open to a key as well as a person, unlike every write in <see cref="AreasController"/>,
/// which is why these are not there: whoever holds a number posts it, and that is often a
/// program. A post writes no event; the row says who posted it and when. A removal writes one
/// project event, since nothing can undo it. An area or project the caller cannot see answers 404.
/// </remarks>
[ApiController]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class AreaNumbersController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// The area's values, oldest day first and then by name. <c>name</c> narrows to one name,
    /// <c>from</c> and <c>to</c> to days, both inclusive. A day that does not read, or a
    /// <c>from</c> after <c>to</c>, answers <c>400</c> with one sentence.
    /// </summary>
    [HttpGet("api/areas/{id:long}/numbers")]
    public async Task<ActionResult<List<AreaNumberDto>>> GetNumbers(
        long id, [FromQuery] string? name, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        if (!await db.Areas.AnyAsync(a => a.Id == id, ct)) return NotFound();

        DateOnly first = DateOnly.MinValue, last = DateOnly.MaxValue;
        if (from is not null && !AreaNumberWrites.TryReadDay(from, out first)) return BadRequest(AreaNumberWrites.NotADay);
        if (to is not null && !AreaNumberWrites.TryReadDay(to, out last)) return BadRequest(AreaNumberWrites.NotADay);
        if (from is not null && to is not null && first > last) return BadRequest("from is after to");

        var rows = db.AreaNumbers.AsNoTracking().Where(n => n.AreaId == id);
        if (name is not null) rows = rows.Where(n => n.Name == name);
        if (from is not null) rows = rows.Where(n => n.Day >= first);
        if (to is not null) rows = rows.Where(n => n.Day <= last);

        // Names are ordered here, by ordinal as the readiness read orders them, not by the database's collation.
        return (await rows.ToListAsync(ct))
            .OrderBy(n => n.Day).ThenBy(n => n.Name, StringComparer.Ordinal)
            .Select(AreaNumberWrites.Map)
            .ToList();
    }

    /// <summary>
    /// Stores what <c>name</c> read on <c>day</c> for the area, replacing what was there, and
    /// answers the row as stored. A rule broken answers <c>400</c> with one sentence.
    /// </summary>
    [HttpPut("api/areas/{id:long}/numbers/{name}/{day}")]
    public async Task<ActionResult<AreaNumberDto>> PutNumber(long id, string name, string day, AreaNumberRequest request, CancellationToken ct)
    {
        if (await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();

        if (AreaNumberWrites.Check(name, day, request.Value, time, out var read) is { } bad) return BadRequest(bad);

        var number = new AreaNumberWrites.Number(area.Id, name, read.Day, read.Value);
        var (refused, _) = await AreaNumberWrites.WriteAsync(db, caller, time, area.ProjectId, [number], ct);
        if (refused is not null) return BadRequest(refused);

        var stored = await db.AreaNumbers.AsNoTracking()
            .SingleAsync(n => n.AreaId == area.Id && n.Name == name && n.Day == read.Day, ct);
        return AreaNumberWrites.Map(stored);
    }

    /// <summary>
    /// Stores a batch of numbers on the project's areas, all or none. A bad entry answers
    /// <c>400</c> naming every bad entry's position; a batch of the wrong size, or one that
    /// would take the project past its names, answers <c>400</c> with one sentence.
    /// </summary>
    [HttpPost("api/projects/{id:int}/numbers")]
    public async Task<ActionResult<AreaNumberBatchDto>> PostNumbers(int id, AreaNumberBatchRequest request, CancellationToken ct)
    {
        if (!await db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct)) return NotFound();

        if (request.Numbers is not { Count: >= 1 and <= AreaNumberWrites.MaxBatch } entries)
            return BadRequest($"a batch holds 1 to {AreaNumberWrites.MaxBatch} numbers");

        var (bad, numbers) = await AreaNumberWrites.ReadBatchAsync(db, time, id, entries, ct);
        if (bad.Count > 0) return BadRequest(new AreaNumbersRefusedDto(bad));

        var (refused, written) = await AreaNumberWrites.WriteAsync(db, caller, time, id, numbers, ct);
        if (refused is not null) return BadRequest(refused);

        return written;
    }

    /// <summary>
    /// Removes every value of <c>name</c> in the project, on every area, and answers how many went. A name the
    /// project does not hold answers <c>{ removed: 0 }</c> and writes no event.
    /// </summary>
    [HttpDelete("api/projects/{id:int}/numbers/{name}")]
    public async Task<ActionResult<AreaNumbersRemovedDto>> DeleteNumbers(int id, string name, CancellationToken ct)
    {
        if (!await db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct)) return NotFound();

        // No check against the name pattern: a name that cannot exist holds nothing, so it removes nothing.
        return new AreaNumbersRemovedDto(await AreaNumberWrites.RemoveAsync(db, caller, time, id, name, ct));
    }
}
