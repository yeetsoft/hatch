using System.Text.Json;
using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one write that sets an issue's own human work: the <c>human_work_changed</c>
/// event and the flag. <see cref="IssueHumanWorkController"/> makes it for a
/// person's request and <see cref="QuestionAnswers"/> for an answer that sets it,
/// so the two cannot come to write it differently.
/// </summary>
internal static class HumanWorkWrites
{
    /// <summary>
    /// Stages the change on <paramref name="issue"/> - the event and the flag - and
    /// returns whether anything changed. Setting what the issue already holds
    /// stages nothing and does not move <c>UpdatedAt</c>. The caller saves.
    /// </summary>
    public static bool Stage(EfHatchIssue issue, bool? value, string actor, DateTimeOffset now)
    {
        if (value == issue.HumanWork) return false;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.HumanWorkChanged,
            Payload = JsonSerializer.Serialize(new
            {
                from = HumanWorkValues.Name(issue.HumanWork),
                to = HumanWorkValues.Name(value),
            }),
            At = now,
        });

        issue.HumanWork = value;
        issue.UpdatedAt = now;
        return true;
    }
}
