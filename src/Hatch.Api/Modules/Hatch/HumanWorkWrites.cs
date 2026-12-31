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
    /// <paramref name="local"/> is the mark beside <paramref name="value"/> true:
    /// it is kept in step here, so setting any other name clears it.
    /// <paramref name="questionId"/> is the question whose settling made the change, where one did; it is written
    /// on the event so a later overturn of that question can find the mark.
    /// </summary>
    public static bool Stage(
        EfHatchIssue issue, bool? value, string actor, DateTimeOffset now, bool local = false, long? questionId = null)
    {
        local &= value == true;
        if (value == issue.HumanWork && local == (issue.HumanWorkLocal == true)) return false;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.HumanWorkChanged,
            Payload = questionId is { } asked
                ? JsonSerializer.Serialize(new
                {
                    from = HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true),
                    to = HumanWorkValues.Name(value, local),
                    questionId = asked,
                })
                : JsonSerializer.Serialize(new
                {
                    from = HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true),
                    to = HumanWorkValues.Name(value, local),
                }),
            At = now,
        });

        issue.HumanWork = value;
        issue.HumanWorkLocal = local ? true : null;
        issue.UpdatedAt = now;
        return true;
    }
}
