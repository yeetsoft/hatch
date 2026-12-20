using System.Globalization;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What the feed makes of a project right now - the first check that holds, in this order.</summary>
public enum FeedVerdictKind
{
    /// <summary>The feed is off.</summary>
    Off,

    /// <summary>Enough ideas are waiting.</summary>
    AtFloor,

    /// <summary>A brainstorm stands left of the review column.</summary>
    Open,

    /// <summary>The board has filed as many brainstorms as the day allows.</summary>
    LimitReached,

    /// <summary>No playbook row would run a brainstorm.</summary>
    NoRow,

    /// <summary>A brainstorm should be filed now.</summary>
    Due,
}

/// <summary>A project's feed setting, as <see cref="FeedVerdict.Judge"/> reads it.</summary>
public sealed record FeedSetting(string ProjectKey, int? Floor, int BatchSize, int DailyLimit);

/// <summary>A brainstorm the verdict needs to name or count: its key, and when it was filed.</summary>
public sealed record FeedBrainstorm(string Key, DateTimeOffset FiledAt);

/// <summary>
/// Whether a project's feed should file a brainstorm: the kind, one sentence
/// saying the count against the floor, how many ideas to ask for (only where
/// <see cref="FeedVerdictKind.Due"/>), the brainstorm standing open (where
/// <see cref="FeedVerdictKind.Open"/>) and the earliest instant the daily
/// limit lets another be filed (where <see cref="FeedVerdictKind.LimitReached"/>),
/// the count of waiting ideas the sentence was written from, and how many of
/// those are pitches, which wait on the Pitches page.
///
/// <see cref="Judge"/> is pure and synchronous - no <see cref="HatchContext"/>,
/// no clock read - because reading the board is <see cref="FeedStanding"/>'s job
/// and this rule is tested without one, as <see cref="ReflectionCadence"/> is.
/// </summary>
public sealed record FeedVerdict(
    FeedVerdictKind Kind,
    string Sentence,
    int Asked = 0,
    string? OpenKey = null,
    DateTimeOffset? NextMayFileAt = null,
    int Count = 0,
    int Pitches = 0)
{
    /// <summary>How long a filed brainstorm counts against the daily limit.</summary>
    public static readonly TimeSpan Day = TimeSpan.FromHours(24);

    /// <summary>
    /// The first check that holds, in order: the feed is off; enough ideas wait;
    /// a brainstorm stands open; the day's limit is filed; no row would run one;
    /// otherwise one is due. <paramref name="boardFiledBrainstorms"/> are the
    /// brainstorms the board itself filed - those older than a day are ignored
    /// here, so the caller may pass more than it needs. <paramref name="count"/> is
    /// every idea waiting, epics and pitches together; <paramref name="pitches"/> is
    /// how many of them are pitches, so the sentence can say how many wait on the
    /// Pitches page.
    /// </summary>
    public static FeedVerdict Judge(
        FeedSetting setting,
        int count,
        int pitches,
        FeedBrainstorm? open,
        IReadOnlyCollection<FeedBrainstorm> boardFiledBrainstorms,
        bool rowCovers,
        DateTimeOffset now)
    {
        if (setting.Floor is not { } floor)
            return new FeedVerdict(FeedVerdictKind.Off, $"{setting.ProjectKey}: the feed is off.", Count: count, Pitches: pitches);

        var onPage = pitches > 0 ? $", {pitches} of them on the Pitches page" : "";
        var counted = $"{setting.ProjectKey}: {count} {(count == 1 ? "idea" : "ideas")} waiting against a floor of {floor}{onPage}.";

        if (count >= floor)
            return new FeedVerdict(FeedVerdictKind.AtFloor, counted, Count: count, Pitches: pitches);

        if (open is not null)
            return new FeedVerdict(FeedVerdictKind.Open, $"{counted} {open.Key} is brainstorming.", OpenKey: open.Key, Count: count, Pitches: pitches);

        var cutoff = now - Day;
        var filedInDay = boardFiledBrainstorms.Where(b => b.FiledAt > cutoff).OrderBy(b => b.FiledAt).ToList();
        if (filedInDay.Count >= setting.DailyLimit)
        {
            var next = filedInDay[filedInDay.Count - setting.DailyLimit].FiledAt + Day;
            return new FeedVerdict(
                FeedVerdictKind.LimitReached,
                $"{counted} The day's limit is filed; the next may file after {Stamp(next)}.",
                NextMayFileAt: next,
                Count: count, Pitches: pitches);
        }

        if (!rowCovers)
            return new FeedVerdict(FeedVerdictKind.NoRow, $"{counted} No playbook row would run a brainstorm.", Count: count, Pitches: pitches);

        var asked = Math.Max(setting.BatchSize, floor - count);
        return new FeedVerdict(FeedVerdictKind.Due, $"{counted} A brainstorm for {asked} ideas is due.", Asked: asked, Count: count, Pitches: pitches);
    }

    /// <summary>
    /// The title and Specification a brainstorm is filed with, asking for
    /// <paramref name="asked"/> ideas: the brief quoted line by line, then the
    /// ask. A blank brief says none is set.
    /// </summary>
    public static (string Title, string Specification) Describe(int asked, DateTimeOffset now, string brief)
    {
        var title = string.Create(CultureInfo.InvariantCulture, $"Brainstorm: {asked} ideas on {now.UtcDateTime:yyyy-MM-dd}");

        var quoted = string.IsNullOrWhiteSpace(brief)
            ? "No brief is set for this project."
            : string.Join("\n", brief.Trim().ReplaceLineEndings("\n").Split('\n').Select(line => line.Length == 0 ? ">" : $"> {line}"));

        var specification = string.Create(CultureInfo.InvariantCulture, $"The project's brief:\n\n{quoted}\n\nAsk for {asked} ideas.");
        return (title, specification);
    }

    internal static string Stamp(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
}
