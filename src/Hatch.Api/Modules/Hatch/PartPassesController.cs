using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One pass of the part's, read whole - see <see cref="EfHatchPartPass"/>. Its
/// texts hold what was seen in every project, so a caller whose scope is
/// narrower is told there is nothing here.
/// </summary>
[ApiController]
[Route("api/parts/passes")]
public class PartPassesController(HatchContext db) : ControllerBase
{
    /// <summary>Everything about one pass, its texts exactly as stored.</summary>
    [HttpGet("{id:long}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<PartPassDetailDto>> GetPass(long id, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var pass = await db.PartPasses.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (pass is null) return NotFound();

        var row = PartPassRows.Map(new PartPassRow(
            pass.Id, pass.CreatedAt, pass.WokeBy, pass.Stage, pass.TakenAt, pass.EndedAt, pass.Outcome, pass.Why,
            pass.GlanceModel, pass.GlanceTokens, pass.GlanceCost, pass.LookModel, pass.LookTokens, pass.LookCost));

        return Ok(new PartPassDetailDto(
            row, pass.Head, pass.GlanceText, pass.GlanceAnswer, pass.LookText, pass.LookAnswer,
            pass.NotebookBefore, pass.NotebookAfter, pass.Say, pass.Proposals, pass.Read,
            JsonSerializer.Deserialize<List<string>>(pass.Seen) ?? [], pass.SeenEventId));
    }
}

/// <summary>A pass's row as the database is asked for it: every column but the texts.</summary>
internal sealed record PartPassRow(
    long Id, DateTimeOffset CreatedAt, string WokeBy, string Stage, DateTimeOffset? TakenAt, DateTimeOffset? EndedAt,
    string? Outcome, string? Why, string? GlanceModel, long GlanceTokens, decimal GlanceCost,
    string? LookModel, long LookTokens, decimal LookCost);

/// <summary>The one projection every list of passes is read through, so none of them loads a text.</summary>
internal static class PartPassRows
{
    public static IQueryable<PartPassRow> Of(IQueryable<EfHatchPartPass> passes) => passes.Select(p => new PartPassRow(
        p.Id, p.CreatedAt, p.WokeBy, p.Stage, p.TakenAt, p.EndedAt, p.Outcome, p.Why,
        p.GlanceModel, p.GlanceTokens, p.GlanceCost, p.LookModel, p.LookTokens, p.LookCost));

    public static PartPassRowDto Map(PartPassRow p) => new(
        p.Id, p.CreatedAt, PartWake.Read(p.WokeBy).Select(w => new PartWakeDto(w.Kind, w.Sentence)).ToList(),
        p.Stage, p.TakenAt, p.EndedAt, p.Outcome, p.Why,
        p.GlanceModel, p.GlanceTokens, p.GlanceCost, p.LookModel, p.LookTokens, p.LookCost);
}
