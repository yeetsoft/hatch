using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The write that holds a ticket or resumes it: the one body the hold route and a press of <em>Try again</em> in a chat
/// run both call, so a door cannot resume a ticket differently from another.
/// </summary>
/// <remarks>
/// What belongs to a request alone - the program refusal, the lookup - stays with the route; a press has checked its own
/// person and role. Resuming clears the stall mark along with <see cref="EfHatchIssue.Held"/>, so nothing is left
/// behind for the dispatcher to fold on, even where nothing ever held the ticket and a plain stall just needs resuming.
/// </remarks>
public static class IssueHolds
{
    /// <summary>
    /// Sets <see cref="EfHatchIssue.Held"/> on <paramref name="issue"/> (loaded tracked) to <paramref name="held"/>, and
    /// saves. Setting the value the issue already holds writes nothing and does not move <c>UpdatedAt</c>, except that
    /// a resume still clears a stall mark. Returns whether anything was written.
    /// </summary>
    public static async Task<bool> SetAsync(
        HatchContext db, EfHatchIssue issue, bool held, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!Stage(issue, held, actor, now)) return false;

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// <see cref="SetAsync"/> without the save, for a caller that writes more in the same one. Returns whether
    /// anything was changed.
    /// </summary>
    public static bool Stage(EfHatchIssue issue, bool held, string actor, DateTimeOffset now)
    {
        var changesHeld = held != issue.Held;
        var clearsStall = !held && (issue.StalledAt is not null || issue.StalledWhy is not null);

        // Setting the value the issue already holds writes nothing and does
        // not move UpdatedAt, the same as every other edit in Hatch - except
        // that "nothing to do" here also has to account for a stall mark that
        // still needs clearing even though Held itself is not changing.
        if (!changesHeld && !clearsStall) return false;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = held ? EfHatchIssueEvent.Held : EfHatchIssueEvent.Resumed,
            Payload = JsonSerializer.Serialize(new { from = issue.Held, to = held }),
            At = now,
        });

        issue.Held = held;
        if (!held)
        {
            issue.StalledAt = null;
            issue.StalledWhy = null;
        }

        issue.UpdatedAt = now;
        return true;
    }
}
