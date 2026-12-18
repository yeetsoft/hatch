using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's picks on an issue: a model tier and an effort for planning moves,
/// and the same for coding moves.
/// </summary>
/// <remarks>
/// Stored and shown only. Nothing a session runs on reads a pick until
/// dispatch does (HA-3579). Its own controller for one verb, like
/// <see cref="IssuePlaybookController"/>, because it carries no class-level key
/// attribute: a key may read a pick through <see cref="IssueDto"/> and may not
/// write one, with the same guard the override route uses.
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssuePicksController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller, TimeProvider time)
    : ControllerBase
{
    /// <summary>The sentence a refused model is told.</summary>
    internal static string InvalidModel(string model) =>
        $"a pick is a model tier, one of {string.Join(", ", ModelLadder.Picks)} - not a pinned id or \"{model}\"";

    /// <summary>
    /// Set, change or clear any of the four fields. Null leaves a field alone
    /// and <c>""</c> - or whitespace - clears it. Every present value is judged
    /// before anything is written, so a refused request writes nothing.
    /// </summary>
    [HttpPatch("{key}/picks")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PatchIssuePicks(
        string key, IssuePicksRequest request, CancellationToken ct)
    {
        if (await PlaybookWrites.Refusal(caller, Request, ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var planningModel = Clean(request.PlanningModel);
        var planningEffort = Clean(request.PlanningEffort);
        var codingModel = Clean(request.CodingModel);
        var codingEffort = Clean(request.CodingEffort);

        foreach (var model in new[] { planningModel, codingModel })
        {
            if (model is not null && !ModelLadder.Picks.Contains(model))
                return BadRequest(InvalidModel(model));
        }

        foreach (var effort in new[] { planningEffort, codingEffort })
        {
            if (effort is not null && PlaybookFile.InvalidEffort(effort) is { } effortError)
                return BadRequest(effortError);
        }

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var events = new List<EfHatchIssueEvent>();

        var planning = Side(
            request.PlanningModel, planningModel, issue.PlanningModel,
            request.PlanningEffort, planningEffort, issue.PlanningEffort);
        if (planning is not null)
        {
            events.Add(Event(actor, EfHatchIssueEvent.PlanningPickChanged, planning, now));
            if (request.PlanningModel is not null) issue.PlanningModel = planningModel;
            if (request.PlanningEffort is not null) issue.PlanningEffort = planningEffort;
            issue.PlanningPickBy = actor;
        }

        var coding = Side(
            request.CodingModel, codingModel, issue.CodingModel,
            request.CodingEffort, codingEffort, issue.CodingEffort);
        if (coding is not null)
        {
            events.Add(Event(actor, EfHatchIssueEvent.CodingPickChanged, coding, now));
            if (request.CodingModel is not null) issue.CodingModel = codingModel;
            if (request.CodingEffort is not null) issue.CodingEffort = codingEffort;
            issue.CodingPickBy = actor;
        }

        // A write that changes nothing writes no event and leaves UpdatedAt alone.
        if (events.Count > 0)
        {
            foreach (var e in events) issue.Events.Add(e);
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    /// <summary>
    /// The payload for one side - <c>{ model: {from,to}, effort: {from,to} }</c>
    /// for the fields that changed - or null when neither changed.
    /// </summary>
    private static Dictionary<string, object>? Side(
        string? sentModel, string? model, string? currentModel,
        string? sentEffort, string? effort, string? currentEffort)
    {
        var payload = new Dictionary<string, object>();
        if (sentModel is not null && model != currentModel) payload["model"] = new { from = currentModel, to = model };
        if (sentEffort is not null && effort != currentEffort) payload["effort"] = new { from = currentEffort, to = effort };
        return payload.Count == 0 ? null : payload;
    }

    /// <summary>
    /// A sent value trimmed, with a blank one read as the null the column holds
    /// for "no pick". Whether the field was sent at all is read from the
    /// request, not from this.
    /// </summary>
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };
}
