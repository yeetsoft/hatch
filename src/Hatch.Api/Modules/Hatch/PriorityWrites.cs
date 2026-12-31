using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one write that sets an issue's own priority: the <c>priority_changed</c> event, the level and who set it.
/// <see cref="IssueExpediteController"/> makes it for a person's request and the part's <see cref="SetPriority"/>
/// for a person's press, so the two cannot come to write it differently.
/// </summary>
/// <remarks>
/// The actor and the setter are taken as arguments, never read from the ambient caller: a press is made as the
/// person it names, who is not whoever the request's own caller is.
/// </remarks>
internal static class PriorityWrites
{
    /// <summary>
    /// Stages the change on <paramref name="issue"/> and returns whether anything changed. Setting what the issue
    /// already holds stages nothing and does not move <c>UpdatedAt</c>. The caller saves.
    /// </summary>
    /// <param name="setBy">Who set it, for the walk that carries a level across a project line
    /// (<see cref="SetterAuthority"/>). Back to inherit, nobody set it, so it is ignored there.</param>
    public static bool Stage(EfHatchIssue issue, int? level, Guid? setBy, string actor, DateTimeOffset now)
    {
        if (level == issue.Priority) return false;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.PriorityChanged,

            // Both sides by name, so the trail says which way it went rather than only that somebody touched it.
            // Spelled out rather than handed a record, for the reason every other payload in this module is -
            // see AssigneeController.Side.
            Payload = JsonSerializer.Serialize(new
            {
                from = PriorityLevels.OwnName(issue.Priority),
                to = PriorityLevels.OwnName(level),
            }),
            At = now,
        });

        issue.Priority = level;
        issue.PrioritySetBy = level is null ? null : setBy;

        // A person who moved this ticket's priority has seen it, so a session's split is no longer news.
        issue.SplitUnseenAt = null;
        issue.PrioritySetBySplit = false;

        // A new pause is not the old one: an earlier question is never shown for it. Lifting a pause leaves it.
        if (level == PriorityLevels.Paused)
        {
            issue.WaitsForQuestionId = null;
            issue.WaitsForQuestion = null;
        }

        issue.UpdatedAt = now;
        return true;
    }
}
