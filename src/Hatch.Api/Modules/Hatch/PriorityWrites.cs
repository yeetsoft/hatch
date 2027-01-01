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
    /// <param name="bySplit">A pause a session made by splitting, which crosses a project line with no setter
    /// (<see cref="EfHatchIssue.PrioritySetBySplit"/>).</param>
    public static bool Stage(EfHatchIssue issue, int? level, Guid? setBy, string actor, DateTimeOffset now, bool bySplit = false)
    {
        if (level == issue.Priority) return false;

        if (LookAgainClear(issue, level, actor, now) is { } cleared) issue.Events.Add(cleared);

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.PriorityChanged,

            Payload = JsonSerializer.Serialize(Payload(issue, level, setBy, bySplit)),
            At = now,
        });

        issue.Priority = level;
        issue.PrioritySetBy = level is null ? null : setBy;

        // A person who moved this ticket's priority has seen it, so a session's split is no longer news.
        issue.SplitUnseenAt = null;
        issue.PrioritySetBySplit = bySplit;

        // A new pause is not the old one: an earlier question is never shown for it. Lifting a pause leaves it.
        if (level == PriorityLevels.Paused)
        {
            issue.WaitsForQuestionId = null;
            issue.WaitsForQuestion = null;

            // A parked ticket is not one to split: the mark ends with the pause, the ticket's own.
            SplitRequests.EndAndRecord(issue, SplitRequests.Parked, actor, now);
        }

        issue.UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// The payload of the <c>priority_changed</c> event for the change of <paramref name="issue"/> to
    /// <paramref name="level"/>. Call it before the level is written. Both sides by name, so the trail says which
    /// way it went. Beside them, who set each side, where anybody did: <c>by</c> and <c>bySplit</c> for the new
    /// level, <c>wasBy</c> and <c>wasBySplit</c> for the one it replaces. A lift clears the setter on the row, so
    /// this is all a later read of a past pause has to judge it by (<see cref="PauseTrail"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, object> Payload(EfHatchIssue issue, int? level, Guid? setBy, bool bySplit = false)
    {
        var payload = new Dictionary<string, object>
        {
            ["from"] = PriorityLevels.OwnName(issue.Priority),
            ["to"] = PriorityLevels.OwnName(level),
        };

        if (level is not null && setBy is { } by) payload["by"] = by;
        if (bySplit) payload["bySplit"] = true;
        if (issue.Priority is not null && issue.PrioritySetBy is { } wasBy) payload["wasBy"] = wasBy;
        if (issue.PrioritySetBySplit) payload["wasBySplit"] = true;

        return payload;
    }

    /// <summary>
    /// The day to look again goes with the pause it was set for. Call it before the level is written, as the
    /// level changes from what <paramref name="issue"/> holds to <paramref name="level"/>: lifting a pause that
    /// had a day clears it and returns the <c>look_again_changed</c> event for the caller to add, as
    /// <paramref name="actor"/> and at <paramref name="now"/>; a new pause starts with none, quietly, as it
    /// does with no question. Shared by <see cref="Stage"/> and the edit in <see cref="IssuesController"/>, which
    /// writes a level without it, so a lift by either clears the day.
    /// </summary>
    public static EfHatchIssueEvent? LookAgainClear(EfHatchIssue issue, int? level, string actor, DateTimeOffset now)
    {
        if (issue.LookAgainOn is not { } day) return null;

        issue.LookAgainOn = null;
        if (level == PriorityLevels.Paused || issue.Priority != PriorityLevels.Paused) return null;

        return IssueMoves.Event(
            actor, EfHatchIssueEvent.LookAgainChanged,
            new { from = IssueMoment.Format(day, false), to = (string?)null }, now);
    }
}
