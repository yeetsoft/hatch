namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether the board may start a direct message to a person who may be away. The one rule every sender
/// asks, so "only what cannot wait reaches them" is written once.
/// </summary>
public static class AwayRule
{
    /// <summary>
    /// True when the message cannot wait, or the person is not away at <paramref name="now"/>. A null
    /// <paramref name="awayUntil"/> is a person who is not away, and a time that is now or past is one who is back.
    /// </summary>
    public static bool MayReach(DateTimeOffset? awayUntil, DateTimeOffset now, bool cannotWait = false) =>
        cannotWait || awayUntil is not { } until || until <= now;
}
