using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules and the one write for an issue's picks. <see cref="IssuePicksController"/>
/// makes the write for an existing issue and <see cref="IssuesController"/> for one
/// being filed, so the two cannot come to judge a pick differently.
/// </summary>
/// <remarks>
/// A person may set, raise, lower or clear a pick. A key may only set a pick where
/// there is none or lower one. A project allows that by default, and an owner can
/// turn it off. A key never raises: a session that could raise its own budget
/// would be a loop with no end.
/// </remarks>
internal static class PickWrites
{
    private const string KeyRule = "a key may only set a pick where there is none or lower one - ";

    /// <summary>The sentence a refused model is told.</summary>
    public static string InvalidModel(string model) =>
        $"a pick is a model tier, one of {string.Join(", ", ModelLadder.Picks)} - not a pinned id or \"{model}\"";

    /// <summary>What a key is told where the project's setting is off.</summary>
    public static string OffSentence(string projectKey) =>
        $"keys may not set picks on {projectKey} - an owner turns that on from the Projects page";

    /// <summary>The <c>403</c> for a key in a project whose setting is off.</summary>
    public static ObjectResult Off(string projectKey) => Forbidden(OffSentence(projectKey));

    /// <summary>Why a value in the request is not one anybody may send, or null. A blank value is a clear, and fine here.</summary>
    public static string? Invalid(IssuePicksRequest request)
    {
        foreach (var model in new[] { Clean(request.PlanningModel), Clean(request.CodingModel) })
        {
            if (model is not null && !ModelLadder.Picks.Contains(model)) return InvalidModel(model);
        }

        foreach (var effort in new[] { Clean(request.PlanningEffort), Clean(request.CodingEffort) })
        {
            if (effort is not null && PlaybookFile.InvalidEffort(effort) is { } effortError) return effortError;
        }

        return null;
    }

    /// <summary>
    /// The <c>403</c> for a request that would clear or raise a pick, or null where
    /// every field sent sets one that was empty, lowers one or repeats it.
    /// <paramref name="issue"/> is null for an issue being filed, which holds no
    /// pick yet. Call after <see cref="Invalid"/>.
    /// </summary>
    public static ObjectResult? KeyRefusal(IssuePicksRequest request, EfHatchIssue? issue)
    {
        var fields = new (string Name, string? Sent, string? Held, Func<string?, int?> Rank)[]
        {
            ("planningModel", request.PlanningModel, issue?.PlanningModel, ModelLadder.TierOf),
            ("planningEffort", request.PlanningEffort, issue?.PlanningEffort, ModelLadder.EffortRank),
            ("codingModel", request.CodingModel, issue?.CodingModel, ModelLadder.TierOf),
            ("codingEffort", request.CodingEffort, issue?.CodingEffort, ModelLadder.EffortRank),
        };

        foreach (var (name, sent, held, rank) in fields)
        {
            if (sent is null) continue;

            var value = Clean(sent);
            if (value is null) return Forbidden($"{KeyRule}clearing {name} is a person's call");
            if (rank(value) > rank(held))
                return Forbidden($"{KeyRule}{name} would go up from {held} to {value}, which is a person's call");
        }

        return null;
    }

    /// <summary>
    /// Stages the request on <paramref name="issue"/>: the fields, one event per
    /// side that changed, and who picked. A request that changes nothing stages
    /// nothing and does not move <c>UpdatedAt</c>. Returns whether anything
    /// changed. The caller has judged the request, and saves.
    /// </summary>
    public static bool Stage(EfHatchIssue issue, IssuePicksRequest request, string actor, DateTimeOffset now)
    {
        var planningModel = Clean(request.PlanningModel);
        var planningEffort = Clean(request.PlanningEffort);
        var codingModel = Clean(request.CodingModel);
        var codingEffort = Clean(request.CodingEffort);
        var changed = false;

        var planning = Side(
            request.PlanningModel, planningModel, issue.PlanningModel,
            request.PlanningEffort, planningEffort, issue.PlanningEffort);
        if (planning is not null)
        {
            issue.Events.Add(Event(actor, EfHatchIssueEvent.PlanningPickChanged, planning, now));
            if (request.PlanningModel is not null) issue.PlanningModel = planningModel;
            if (request.PlanningEffort is not null) issue.PlanningEffort = planningEffort;
            issue.PlanningPickBy = actor;
            changed = true;
        }

        var coding = Side(
            request.CodingModel, codingModel, issue.CodingModel,
            request.CodingEffort, codingEffort, issue.CodingEffort);
        if (coding is not null)
        {
            issue.Events.Add(Event(actor, EfHatchIssueEvent.CodingPickChanged, coding, now));
            if (request.CodingModel is not null) issue.CodingModel = codingModel;
            if (request.CodingEffort is not null) issue.CodingEffort = codingEffort;
            issue.CodingPickBy = actor;
            changed = true;
        }

        if (changed) issue.UpdatedAt = now;
        return changed;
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

    private static ObjectResult Forbidden(string sentence) => new(sentence) { StatusCode = StatusCodes.Status403Forbidden };

    private static EfHatchIssueEvent Event(string actor, string kind, object payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload),
        At = at,
    };
}
