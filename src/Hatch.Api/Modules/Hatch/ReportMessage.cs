using System.Globalization;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the progress report says in a chat room, composed from the read the report page and the PDF are
/// made from. Pure, like <see cref="AmbitionReport"/>: the rows are handed in, so there is no database
/// call and no clock. The route that posts it, and decides whether there is anything to post, is another
/// story's.
/// </summary>
/// <remarks>
/// <para>The content holds no Slack syntax: <see cref="SlackChatProvider"/> escapes when it sends. Nothing
/// that came from a title or a note is touched here.</para>
///
/// <para>The words are the page's own, said in one line each. <see cref="AmbitionLine"/> mirrors the
/// lane's chip, its line under the chip, <c>finishedWords</c> and the dotted line's tooltip
/// (<c>ambitionForecast.ts</c>, <c>ambitionLanes.ts</c>); the days are the reader's, from one offset.</para>
/// </remarks>
public static class ReportMessage
{
    /// <summary>The id of the button that opens the report. A press of it is acknowledged and ignored.</summary>
    public const string OpenId = "hatch.report.open";

    /// <summary>The words on the button, and on the link that stands in for it where there are no buttons.</summary>
    public const string OpenLabel = "Open the report";

    /// <summary>The longest bar, in characters.</summary>
    public const int BarLength = 10;

    private const string Filled = "▰";
    private const string Empty = "▱";

    /// <summary>A project the message is about: the key its notes are filed under, and the name it is called by.</summary>
    public sealed record Project(string Key, string Name);

    /// <summary>
    /// The minutes <paramref name="zone"/> is east of UTC at <paramref name="at"/>. One number for every
    /// day the message says, the one the route reads the report with, so a day in a line and a day in the
    /// reason beside it cannot disagree.
    /// </summary>
    public static int OffsetAt(TimeZoneInfo zone, DateTimeOffset at) => (int)zone.GetUtcOffset(at).TotalMinutes;

    /// <summary>
    /// The message for <paramref name="read"/>. Where there are no rows it has a title and the link and
    /// nothing else: whether that is worth posting is the route's to say.
    /// </summary>
    /// <param name="read">What the report read, rows in board order.</param>
    /// <param name="projects">The scope's own projects, or every project where none was chosen.</param>
    /// <param name="writtenFor"><c>team</c> for the board's own words and the key after each ambition; any other word is the client's.</param>
    /// <param name="zone">The zone whose days the message uses.</param>
    /// <param name="reportUrl">Where the report opens, or null where Hatch has no address to give.</param>
    public static ChatMessageContent Compose(
        AmbitionReportRead read, IReadOnlyList<Project> projects, string writtenFor, TimeZoneInfo zone, string? reportUrl)
    {
        var team = writtenFor == "team";
        var offset = OffsetAt(zone, read.End);
        var today = AmbitionProgress.DayOf(read.Report.ReadAt, offset);
        var sinceStart = read.Covering == AmbitionReportRead.SinceStart;
        var rows = read.Report.Ambitions;

        var (first, last) = AmbitionReport.Days(read.Start, read.End, offset);
        var period = AmbitionReport.PeriodWords(sinceStart, read.Start, read.End, offset);
        var named = sinceStart ? "since each ambition started" : AmbitionReport.PeriodName(first, last, today);
        var title = $"{ScopeName(read, projects)} progress report · {named}";

        IReadOnlyList<ChatLink> links = reportUrl is null ? [] : [new ChatLink(OpenLabel, reportUrl)];
        IReadOnlyList<ChatAction>? actions = reportUrl is null ? null : [new ChatAction(OpenId, OpenLabel, Primary: true, Url: reportUrl)];

        if (rows.Count == 0) return new ChatMessageContent(title, null, [], links, actions);

        var body = AmbitionReport.SummaryOpening(rows, read.Report.Totals, period, team);
        var ambitions = rows.Select(r => AmbitionLine(r, team, offset, today)).ToList();
        var epics = rows
            .SelectMany(r => r.Progress.Period.Epics.Select(e => (Epic: e, Ambition: r.Progress.Title)))
            .OrderByDescending(x => x.Epic.ClosedAt)
            .ThenBy(x => x.Epic.Key, StringComparer.Ordinal)
            .Select(x => $"• {x.Epic.Title} ({x.Ambition})")
            .ToList();
        var stories = rows.Sum(r => r.Progress.Period.Stories.Count);
        var notes = Notes(rows, projects);

        ChatMessageContent Build(int shownAmbitions, int shownEpics) => new(
            title, body, Lines(ambitions, shownAmbitions, epics, shownEpics, stories, period, notes), links, actions);

        // Whole first. Past the bound the epics give way from the last, then the ambitions: the title, the
        // summary, the count of stories, the notes and the link are what the message is for, and stay.
        var (ambitionsShown, epicsShown) = (ambitions.Count, epics.Count);
        var content = Build(ambitionsShown, epicsShown);
        while (!Fits(content) && (epicsShown > 0 || ambitionsShown > 0))
        {
            if (epicsShown > 0) epicsShown--;
            else ambitionsShown--;

            content = Build(ambitionsShown, epicsShown);
        }

        return content;
    }

    /// <summary>
    /// Whether the text <see cref="SlackChatProvider.Format"/> would write for the whole message, the link
    /// line counted, is within what a block holds. Measured on the text, not on the pieces, so what the
    /// provider adds is counted too.
    /// </summary>
    private static bool Fits(ChatMessageContent content) =>
        SlackChatProvider.Format(content, int.MaxValue).Length <= SlackChatProvider.MaxBlockTextLength;

    private static List<string> Lines(
        IReadOnlyList<string> ambitions, int shownAmbitions, IReadOnlyList<string> epics, int shownEpics,
        int stories, string period, IReadOnlyList<string> notes)
    {
        var lines = new List<string>(ambitions.Take(shownAmbitions));

        var leftOut = ambitions.Count - shownAmbitions;
        if (leftOut > 0)
            lines.Add(shownAmbitions > 0 ? $"and {leftOut} more {Noun(leftOut, "ambition")}" : $"{ambitions.Count} {Noun(ambitions.Count, "ambition")} in all");

        if (epics.Count > 0 || stories > 0)
        {
            lines.Add($"Landed {period}");
            lines.AddRange(epics.Take(shownEpics));

            var epicsLeft = epics.Count - shownEpics;
            if (epicsLeft > 0)
                lines.Add(shownEpics > 0 ? $"and {epicsLeft} more {Noun(epicsLeft, "epic")}" : $"{epics.Count} {Noun(epics.Count, "epic")} landed");

            if (stories > 0)
                lines.Add(epics.Count > 0
                    ? $"And {stories} {Noun(stories, "story")} inside them and inside epics still in flight."
                    : $"{stories} {Noun(stories, "story")} landed inside epics still in flight.");
        }

        lines.AddRange(notes);

        return lines;
    }

    /// <summary>
    /// One ambition on one line: <c>▰▰▰▰▰▰▰▰▱▱ Weave · 7 of 9 · likely 25 – 30 Jan · 12 days sooner</c>. The
    /// count sits right after the title so a notification, which shows no bar, still says how far along.
    /// </summary>
    private static string AmbitionLine(AmbitionReportRowDto row, bool team, int offset, DateOnly today)
    {
        var progress = row.Progress;
        var (holds, total) = (row.Capabilities.Holds, row.Capabilities.Total);
        var name = team ? $"{progress.Title} ({progress.Key})" : progress.Title;

        var parts = new List<string> { $"{Bar(holds, total)} {name}", $"{holds} of {total}" };

        if (row.FinishedOn is { } finished)
        {
            parts.Add($"finished {AmbitionReport.ShortDay(finished, today)}");
        }
        else if (progress.Now.Reason == "complete")
        {
            parts.Add("complete");
        }
        else if (progress.Now.Likely is not { } likely)
        {
            parts.Add("too early to say");
            if (progress.Now.Needs is > 0 and var needs) parts.Add(team ? $"needs {needs} to hold" : $"needs {needs} delivered");
        }
        else
        {
            var range = AmbitionReport.ShortRange(
                AmbitionProgress.DayOf(likely.From, offset), AmbitionProgress.DayOf(likely.To, offset), today);

            parts.Add($"likely {range}");
            parts.Add(Moved(row));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>How far the likely finish moved, as the chip says it in lower case, then the row's reason after a comma.</summary>
    private static string Moved(AmbitionReportRowDto row)
    {
        var moved = row.Progress.Moved;
        var days = Math.Abs(moved?.Days ?? 0);

        var words = moved?.Kind switch
        {
            "sooner" => $"{days} {Noun(days, "day")} sooner",
            "later" => $"{days} {Noun(days, "day")} later",
            "steady" => "steady",
            _ => "first forecast",
        };

        return row.Reason is { Length: > 0 } why ? $"{words}, {why}" : words;
    }

    /// <summary>
    /// Ten characters, filled by delivered over total rounded to the nearest, half up. At least one once
    /// one is delivered and ten only when all are, so a bar never says nothing has happened or that
    /// everything has when it has not; none with no capabilities.
    /// </summary>
    internal static string Bar(int holds, int total)
    {
        if (total <= 0) return string.Concat(Enumerable.Repeat(Empty, BarLength));

        // Whole numbers throughout: ten times the share, plus a half, floored.
        var filled = (2 * BarLength * holds + total) / (2 * total);
        if (holds > 0) filled = Math.Max(filled, 1);
        if (holds < total) filled = Math.Min(filled, BarLength - 1);
        filled = Math.Clamp(filled, 0, BarLength);

        return string.Concat(Enumerable.Repeat(Filled, filled)) + string.Concat(Enumerable.Repeat(Empty, BarLength - filled));
    }

    /// <summary>
    /// The project notes the rows carry, one per distinct project, in the order of <paramref name="projects"/>.
    /// With more than one project in the message each says which it is on.
    /// </summary>
    private static List<string> Notes(IReadOnlyList<AmbitionReportRowDto> rows, IReadOnlyList<Project> projects)
    {
        var noted = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
            if (row.Progress.ProjectNote is { Note: var note } && !string.IsNullOrWhiteSpace(note))
                noted.TryAdd(row.Progress.ProjectKey, note);

        var order = projects.Select(p => p.Key).Concat(noted.Keys).Distinct(StringComparer.Ordinal);
        var names = projects.ToDictionary(p => p.Key, p => p.Name, StringComparer.Ordinal);

        return order
            .Where(noted.ContainsKey)
            .Select(key => projects.Count > 1
                ? $"A note from the team on {names.GetValueOrDefault(key, key)}: {noted[key]}"
                : $"A note from the team: {noted[key]}")
            .ToList();
    }

    /// <summary>The scope's name as the page's masthead gives it: one project by name, several listed, none chosen "Every project".</summary>
    private static string ScopeName(AmbitionReportRead read, IReadOnlyList<Project> projects)
    {
        if (projects.Count == 1) return projects[0].Name;
        if (read.ProjectIds.Count == 0 || projects.Count == 0) return "Every project";

        return NamesOf(projects);
    }

    /// <summary>One project by name, several listed with "and" before the last. Needs at least one.</summary>
    internal static string NamesOf(IReadOnlyList<Project> projects)
    {
        if (projects.Count == 1) return projects[0].Name;

        var names = projects.Select(p => p.Name).ToList();

        return $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
    }

    private static string Noun(int n, string one) => n == 1 ? one : one == "story" ? "stories" : one + "s";
}
