using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A month of a person's ended work sessions as a CSV body - Date, Time, Hours, Purpose, the
/// four columns of the spreadsheet they replace.
///
/// Pure, the way <see cref="ConsumptionCsv"/> is: no database, no clock, no byte-order mark. The
/// controller adds the mark; this returns a string a test reads directly. The hours come from
/// <see cref="WorkSessions.HoursOf"/>, so the file and the app never disagree on a figure.
/// </summary>
public static class WorkSessionCsv
{
    /// <summary>The longest a purpose is written, cut mark included.</summary>
    public const int MaxPurposeLength = 300;

    /// <summary>The columns, in the order every row lists them.</summary>
    public static readonly string[] Header = ["Date", "Time", "Hours", "Purpose"];

    /// <summary>The cut mark: a single ellipsis, U+2026.</summary>
    private const char Ellipsis = (char)0x2026;

    /// <summary>One leading mark of a line: a heading, a bullet or a number, each followed by a space.</summary>
    private static readonly Regex LeadingMark = new(
        @"^(?:#{1,6}|[-*+]|[0-9]+[.)]) ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// The header record, then one per ended session, oldest first (start, then id), each ending
    /// <c>\r\n</c> per RFC 4180. A running session is left out. The sessions carry their entries.
    /// Date and time are read at <paramref name="offsetMinutes"/> east of UTC.
    /// </summary>
    public static string Write(IReadOnlyList<EfHatchWorkSession> sessions, string step, int offsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(offsetMinutes);
        var text = new StringBuilder();

        text.Append(Record(Header));
        foreach (var s in sessions.Where(s => s.EndedAt is not null).OrderBy(s => s.StartedAt).ThenBy(s => s.Id))
        {
            var local = s.StartedAt.ToOffset(offset);
            var seconds = Math.Max(0, (long)Math.Floor((s.EndedAt!.Value - s.StartedAt).TotalSeconds));

            text.Append(Record([
                local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                local.ToString("HH:mm", CultureInfo.InvariantCulture),
                WorkSessions.HoursOf(seconds, step).ToString("0.##", CultureInfo.InvariantCulture),
                PurposeOf(s),
            ]));
        }

        return text.ToString();
    }

    /// <summary>
    /// What the Purpose column says of <paramref name="session"/>: its own purpose where it has one,
    /// otherwise the first line of each note joined with <c>; </c>, then any ticket key the notes
    /// name that those lines do not. Cut at <see cref="MaxPurposeLength"/>, then made safe against
    /// a spreadsheet reading it as a formula, so the field can be one character longer. Todo lines
    /// and Focus are never read. Empty where there is neither purpose nor note.
    /// </summary>
    public static string PurposeOf(EfHatchWorkSession session) => Guard(Cut(Compose(session)));

    private static string Compose(EfHatchWorkSession session)
    {
        if (!string.IsNullOrWhiteSpace(session.Purpose)) return session.Purpose;

        var notes = session.Entries
            .Where(e => e.Kind == WorkSessionEntryKind.Note)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => e.Text ?? "")
            .ToList();

        var lines = notes.Select(FirstLine).Where(l => l.Length > 0).ToList();
        var joined = string.Join("; ", lines);

        var held = WorkSessions.KeysIn(joined).ToHashSet();
        var missing = WorkSessions.KeysIn(string.Join("\n", notes)).Distinct().Where(k => !held.Contains(k)).ToList();
        if (missing.Count == 0) return joined;

        var keys = string.Join(", ", missing);
        return joined.Length == 0 ? keys : $"{joined} - {keys}";
    }

    /// <summary>The first non-blank line of a note, trimmed and without one leading mark; empty if nothing is left.</summary>
    private static string FirstLine(string note)
    {
        foreach (var raw in note.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            return LeadingMark.Replace(line, "", 1).Trim();
        }

        return "";
    }

    /// <summary>The first 299 characters and the cut mark, never leaving half a surrogate pair, where it is longer than the most.</summary>
    private static string Cut(string purpose)
    {
        if (purpose.Length <= MaxPurposeLength) return purpose;

        var keep = MaxPurposeLength - 1;
        if (char.IsHighSurrogate(purpose[keep - 1])) keep--;
        return purpose[..keep] + Ellipsis;
    }

    /// <summary>A leading <c>'</c> on a field a spreadsheet would read as a formula.</summary>
    internal static string Guard(string field) =>
        field.Length > 0 && field[0] is '=' or '+' or '-' or '@' ? "'" + field : field;

    private static string Record(IEnumerable<string> fields) => string.Join(',', fields.Select(Quote)) + "\r\n";

    private static string Quote(string field) =>
        field.IndexOfAny(['"', ',', '\r', '\n']) < 0 ? field : $"\"{field.Replace("\"", "\"\"")}\"";
}
