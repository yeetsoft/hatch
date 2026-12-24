namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's write of who works an issue: the one body the human work route and a press of <em>Make it human work</em>
/// in a chat run both call. The route keeps what is a request's alone - the key's two narrow writes and the claim
/// check - and a press has checked its own person and role.
/// </summary>
public static class IssueHumanWork
{
    /// <summary>
    /// Sets the override on <paramref name="issue"/> (loaded tracked) to <paramref name="value"/> - one of
    /// <see cref="HumanWorkValues"/>, already known to parse - and saves. Setting the value the issue already holds
    /// writes nothing and does not move <c>UpdatedAt</c>. Returns whether anything was written.
    /// </summary>
    public static async Task<bool> SetAsync(
        HatchContext db, EfHatchIssue issue, string value, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!HumanWorkValues.TryParse(value, out var parsed, out var local)) return false;

        return await SetAsync(db, issue, parsed, local, actor, now, ct);
    }

    /// <summary>The same for a value already read: <paramref name="local"/> is the mark beside <paramref name="value"/> true.</summary>
    public static async Task<bool> SetAsync(
        HatchContext db, EfHatchIssue issue, bool? value, bool local, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!HumanWorkWrites.Stage(issue, value, actor, now, local)) return false;

        await db.SaveChangesAsync(ct);
        return true;
    }
}
