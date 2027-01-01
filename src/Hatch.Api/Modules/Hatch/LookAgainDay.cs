using Hatch.Api.Common;
using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules for the day a person means to look at a parked ticket again, in one place: reading the text of a
/// day, refusing one already past, and the write that holds it. <see cref="IssueLookAgainController"/> sets a
/// day on its own, and <see cref="IssueSplitWriteController"/> sets one in the same call that parks a ticket, so
/// the two cannot come to read or write it differently.
/// </summary>
internal static class LookAgainDay
{
    /// <summary>
    /// Reads <paramref name="text"/> as a day. A blank or null text is no day: <paramref name="day"/> is null and
    /// <paramref name="refusal"/> is null too. A text that is not a date, or carries a time, is refused in a sentence.
    /// </summary>
    public static bool TryRead(string? text, out DateTimeOffset? day, out string? refusal)
    {
        day = null;
        refusal = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        if (!IssueMoment.TryParse(text, out var moment))
        {
            refusal = $"\"{text}\" is not a day to look again - write it as a date, like 2026-09-12";
            return false;
        }

        if (moment.HasTime)
        {
            refusal = $"\"{text}\" has a time of day - a day to look again is a date, like 2026-09-12";
            return false;
        }

        day = moment.At;
        return true;
    }

    /// <summary>A sentence where <paramref name="day"/> is before today (the UTC date), or null where it is not.</summary>
    public static string? BeforeToday(DateTimeOffset day, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        return day < today ? $"{IssueMoment.Format(day, false)} is before today, so it is not a day to look again" : null;
    }

    /// <summary>
    /// Stages the day on <paramref name="issue"/>: the <c>look_again_changed</c> event with where it came from and
    /// where it went, the day itself, and <c>UpdatedAt</c>. Nothing is saved.
    /// </summary>
    public static void Stage(EfHatchIssue issue, DateTimeOffset? to, string actor, DateTimeOffset now)
    {
        issue.Events.Add(IssueMoves.Event(
            actor, EfHatchIssueEvent.LookAgainChanged,
            new { from = IssueMoment.Format(issue.LookAgainOn, false), to = IssueMoment.Format(to, false) }, now));
        issue.LookAgainOn = to;
        issue.UpdatedAt = now;
    }
}
