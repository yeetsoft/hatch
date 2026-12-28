using System.Globalization;
using System.Text;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What the board makes of a project's unread pitches right now - the first check that holds, in this order.</summary>
public enum ScreeningVerdictKind
{
    /// <summary>The project does not screen pitches from outside, and none of its own is unread.</summary>
    Off,

    /// <summary>No pitch is unread.</summary>
    Clear,

    /// <summary>A screening stands left of the review column.</summary>
    Open,

    /// <summary>The board has filed as many screenings as the day allows.</summary>
    LimitReached,

    /// <summary>No playbook row would run a screening.</summary>
    NoRow,

    /// <summary>A screening should be filed now.</summary>
    Due,
}

/// <summary>A screening that stands open: its key, and how many pitches it was handed.</summary>
public sealed record ScreeningOpen(string Key, int Pitches);

/// <summary>
/// Whether the board should file a screening for a project: the kind, one sentence
/// saying where the project stands, the count of pitches unread, the count handed
/// out twice and never read, the size of the batch a screening would be given
/// (only where <see cref="ScreeningVerdictKind.Due"/>), the screening standing open
/// (where <see cref="ScreeningVerdictKind.Open"/>) and the earliest instant the
/// daily limit lets another be filed (where <see cref="ScreeningVerdictKind.LimitReached"/>).
///
/// <see cref="Judge"/> is pure and synchronous - no <see cref="HatchContext"/>, no
/// clock read - because reading the board is <see cref="ScreeningStanding"/>'s job
/// and this rule is tested without one, as <see cref="FeedVerdict"/> is.
/// </summary>
public sealed record ScreeningVerdict(
    ScreeningVerdictKind Kind,
    string Sentence,
    int Unread = 0,
    int Stuck = 0,
    int Batch = 0,
    string? OpenKey = null,
    DateTimeOffset? NextMayFileAt = null)
{
    /// <summary>The most screenings the board files for one project in <see cref="FeedVerdict.Day"/>.</summary>
    public const int DailyLimit = 6;

    /// <summary>The longest a pitch's source runs in the Specification; it is a stranger's string.</summary>
    public const int SourceChars = 80;

    /// <summary>
    /// The first check that holds, in order: the setting is off and nothing is
    /// unread; nothing is unread; a screening stands open; the day's limit is filed; no row would run one;
    /// otherwise one is due. <paramref name="boardFiled"/> are the instants the
    /// board filed its screenings - those older than a day are ignored here, so the
    /// caller may pass more than it needs. A screening a person filed is never in it.
    /// </summary>
    public static ScreeningVerdict Judge(
        string projectKey,
        bool on,
        int own,
        int outside,
        int stuck,
        int batch,
        ScreeningOpen? open,
        IReadOnlyCollection<DateTimeOffset> boardFiled,
        bool rowCovers,
        DateTimeOffset now)
    {
        var unread = own + outside;

        // The setting governs pitches from outside only: the project's own are screened either way.
        if (!on && unread <= 0)
            return new ScreeningVerdict(ScreeningVerdictKind.Off, $"{projectKey}: pitches from outside are not screened.");

        if (unread <= 0)
            return new ScreeningVerdict(ScreeningVerdictKind.Clear, $"{projectKey}: no pitch is unread.", Stuck: stuck);

        var counted = own <= 0 ? $"{projectKey}: {Pitches(outside)} from outside unread."
            : outside <= 0 ? $"{projectKey}: {Pitches(own)} of its own unread."
            : string.Create(CultureInfo.InvariantCulture, $"{projectKey}: {Pitches(unread)} unread: {own} of its own and {outside} from outside.");
        var twice = stuck > 0
            ? $" {Pitches(stuck)} {(stuck == 1 ? "was" : "were")} handed out twice and never read."
            : "";

        if (open is not null)
            return new ScreeningVerdict(
                ScreeningVerdictKind.Open, $"{counted} {open.Key} is reading {open.Pitches}.{twice}",
                unread, stuck, OpenKey: open.Key);

        var cutoff = now - FeedVerdict.Day;
        var filedInDay = boardFiled.Where(at => at > cutoff).OrderBy(at => at).ToList();
        if (filedInDay.Count >= DailyLimit)
        {
            var next = filedInDay[filedInDay.Count - DailyLimit] + FeedVerdict.Day;
            return new ScreeningVerdict(
                ScreeningVerdictKind.LimitReached,
                $"{counted} The day's limit is filed; the next may file after {FeedVerdict.Stamp(next)}.{twice}",
                unread, stuck, NextMayFileAt: next);
        }

        if (!rowCovers)
            return new ScreeningVerdict(ScreeningVerdictKind.NoRow, $"{counted} No playbook row would run a screening.{twice}", unread, stuck);

        return new ScreeningVerdict(
            ScreeningVerdictKind.Due, $"{counted} A screening for {Math.Min(batch, unread)} is due.{twice}",
            unread, stuck, Batch: batch);
    }

    /// <summary>
    /// The title and Specification a screening is filed with: the pitches' ids,
    /// whether each is own or outside, and their sources, one to a line, and
    /// none of their text - the read carries that.
    /// A source is cut to one line of at most <see cref="SourceChars"/> characters.
    /// </summary>
    public static (string Title, string Specification) Describe(
        string projectKey, IReadOnlyList<(long Id, string Source, string SourceKind)> pitches, DateTimeOffset now)
    {
        var title = string.Create(CultureInfo.InvariantCulture, $"Screening: {Pitches(pitches.Count)} on {now.UtcDateTime:yyyy-MM-dd}");

        var text = new StringBuilder();
        text.Append(string.Create(CultureInfo.InvariantCulture,
            $"Judge the {Pitches(pitches.Count)} of {projectKey} listed here. Each id, whether it is own or outside, and where it came from is below; the text of a pitch is in the screening's read."));
        text.Append("\n\n");
        text.Append(string.Join("\n", pitches.Select(p => string.Create(CultureInfo.InvariantCulture, $"- {p.Id} ({ScreeningBatch.Origin(p.SourceKind)}): {OneLine(p.Source)}"))));

        return (title, text.ToString());
    }

    private static string Pitches(int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "pitch" : "pitches")}");

    /// <summary>Whitespace runs, line breaks included, become one space; then the string is cut.</summary>
    private static string OneLine(string source)
    {
        var line = string.Join(' ', source.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (line.Length <= SourceChars) return line;

        // Never cut a surrogate pair in half.
        var end = char.IsHighSurrogate(line[SourceChars - 1]) ? SourceChars - 1 : SourceChars;
        return line[..end];
    }
}
