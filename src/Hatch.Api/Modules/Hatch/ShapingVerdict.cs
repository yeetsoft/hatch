namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How many waiting shapings the board may file for a project now: the number, one sentence
/// saying why, how many wait, and where none may be filed, the earliest instant the daily
/// limit lets another go.
///
/// <see cref="Judge"/> is pure and synchronous - no <see cref="HatchContext"/>, no clock read -
/// because reading the board is <see cref="ShapingStanding"/>'s job and this rule is tested
/// without one, as <see cref="ScreeningVerdict"/> is.
/// </summary>
public sealed record ShapingVerdict(int MayFile, string Sentence, int Waiting = 0, DateTimeOffset? NextMayFileAt = null)
{
    /// <summary>
    /// How many of the <paramref name="waiting"/> asks may be filed now: the day's limit less
    /// what the board has filed in the last day, and no more than wait.
    /// <paramref name="boardFiled"/> are the instants the board filed its shapings - those older
    /// than a day are ignored here, so the caller may pass more than it needs. A shaping a person
    /// filed by hand has no row and is never in it.
    /// </summary>
    public static ShapingVerdict Judge(
        string projectKey, int dailyLimit, IReadOnlyCollection<DateTimeOffset> boardFiled, int waiting, DateTimeOffset now)
    {
        if (waiting <= 0)
            return new ShapingVerdict(0, $"{projectKey}: no shaping is waiting.");

        var counted = $"{projectKey}: {waiting} {(waiting == 1 ? "shaping" : "shapings")} waiting.";

        var cutoff = now - FeedVerdict.Day;
        var filedInDay = boardFiled.Where(at => at > cutoff).OrderBy(at => at).ToList();
        if (filedInDay.Count >= dailyLimit)
        {
            // The oldest in-day instant, or - where the limit was lowered under what is filed - the one
            // whose leaving brings the count under it.
            var next = filedInDay[filedInDay.Count - dailyLimit] + FeedVerdict.Day;
            return new ShapingVerdict(
                0, $"{counted} The day's limit of {dailyLimit} is filed; the next may file after {FeedVerdict.Stamp(next)}.",
                waiting, next);
        }

        var may = Math.Min(waiting, dailyLimit - filedInDay.Count);
        return new ShapingVerdict(may, $"{counted} {may} may be filed now.", waiting);
    }
}
