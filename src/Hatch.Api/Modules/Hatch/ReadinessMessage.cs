using System.Globalization;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the readiness page says in a chat room, composed from the read the page is made from, for one
/// project. Pure, like <see cref="ReportMessage"/>: the read is handed in, so there is no database call and
/// no clock. Whether there is anything to post, and which projects to post, is the route's to say.
/// </summary>
/// <remarks>
/// <para>The content holds no Slack syntax: <see cref="SlackChatProvider"/> escapes when it sends.</para>
///
/// <para>The words are the page's own, said in one line each. The lead line is <c>leadParts</c> in
/// <c>readiness.ts</c> without the words for when it was read; an area's sentence is <c>sentenceOf</c> in
/// <c>readinessSentence.ts</c>; a goal's empty and unwritten sentences are <c>gapSentence</c> and
/// <c>nothingWrittenSentence</c> in <c>readinessGoal.ts</c>; what moved is <c>movedLines</c> in
/// <c>readinessPrint.ts</c>. <c>readinessWords.fixture.json</c> is read by the tests of both ends, so
/// the two cannot drift apart. The days are the reader's, from one offset.</para>
///
/// <para>A project with a ladder says <c>Level</c> where the others say <c>TRL</c>, and its rows add the
/// level's name, which the ladder may have given.</para>
/// </remarks>
public static class ReadinessMessage
{
    /// <summary>The id of the button that opens the page. A press of it is acknowledged and ignored.</summary>
    public const string OpenId = "hatch.readiness.open";

    /// <summary>The words on the button, and on the link that stands in for it where there are no buttons.</summary>
    public const string OpenLabel = "Open Readiness";

    /// <summary>The top of the scale, and the length of the bar.</summary>
    public const int TopLevel = 9;

    /// <summary>The most keys a goal's line names before it counts the rest.</summary>
    private const int MostKeys = 6;

    /// <summary>The most capabilities a sentence names; any more are counted. As <c>NAMED</c> in <c>readinessSentence.ts</c>.</summary>
    private const int Named = 2;

    private const string Filled = "▰";
    private const string Empty = "▱";

    /// <summary>Four no-break spaces: a line a chat room does not trim. An area under another starts with one, its sentence with two.</summary>
    private const string Indent = "\u00A0\u00A0\u00A0\u00A0";

    /// <summary>The months as the page's en-GB <c>toLocaleDateString</c> writes them: September is <c>Sept</c>, the rest three letters.</summary>
    private static readonly string[] PageMonths = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sept", "Oct", "Nov", "Dec"];

    /// <summary>
    /// The project without the areas in <paramref name="leaveOut"/> and every area under one of them, as
    /// <c>narrowRead</c> does for the page. A heading whose areas are all left out stays.
    /// </summary>
    public static ReadinessProjectDto Narrow(ReadinessProjectDto project, IReadOnlyCollection<long> leaveOut)
    {
        if (leaveOut.Count == 0) return project;

        var left = leaveOut.ToHashSet();

        return project with { Areas = project.Areas.Where(a => !left.Contains(a.Id) && (a.ParentId is not { } parent || !left.Contains(parent))).ToList() };
    }

    /// <summary>Whether any area of the project has a level: a project of headings alone has nothing to say.</summary>
    public static bool HasSomething(ReadinessProjectDto project) => project.Areas.Any(a => a.Level is not null);

    /// <summary>
    /// The message for one project of <paramref name="read"/>, already narrowed. Where no area has a level
    /// it has a title, the headings and the link, and nothing else.
    /// </summary>
    /// <param name="read">The read, with the one project the message is about. <c>Since</c> is the instant the movement is read from.</param>
    /// <param name="writtenFor"><c>team</c> for the board's own words and the keys; any other word is the client's.</param>
    /// <param name="zone">The zone whose days the message uses.</param>
    /// <param name="url">Where the page opens, or null where Hatch has no address to give.</param>
    public static ChatMessageContent Compose(ReadinessDto read, string writtenFor, TimeZoneInfo zone, string? url)
    {
        if (read.Projects.Count != 1) throw new ArgumentException("The message is about one project.", nameof(read));

        var project = read.Projects[0];
        var areas = project.Areas;
        var team = writtenFor == "team";
        var offset = ReportMessage.OffsetAt(zone, read.ReadAt);
        var today = AmbitionProgress.DayOf(read.ReadAt, offset);
        var byId = areas.ToDictionary(a => a.Id);
        var laddered = project.Ladder is not null;
        var label = laddered ? "Level" : "TRL";

        var title = $"{project.Name} readiness · {today.ToString("d MMMM", CultureInfo.InvariantCulture)}";

        IReadOnlyList<ChatLink> links = url is null ? [] : [new ChatLink(OpenLabel, url)];
        IReadOnlyList<ChatAction>? actions = url is null ? null : [new ChatAction(OpenId, OpenLabel, Primary: true, Url: url)];

        var lead = LeadParts(areas, read.Since, offset, today, laddered);
        var body = lead.Count == 0 ? null : string.Join(" · ", lead);

        var rows = areas.Select(a => Row(a, team, laddered, label)).ToList();
        var goals = areas.Where(a => a.Goal is not null).Select(a => GoalLine(a, byId, team, label)).ToList();
        var moved = MovedLines(areas, byId, offset, today);
        var sinceDate = AmbitionProgress.DayOf(read.Since, offset);
        var sinceWords = sinceDate.ToString(sinceDate.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);

        var counted = rows.Count(r => r.Counted);

        ChatMessageContent Build(int sentences, int shownRows, int shownGoals, int shownMoved)
        {
            var lines = new List<string>();
            var rank = 0;
            for (var i = 0; i < shownRows; i++)
            {
                lines.Add(rows[i].Line);
                if (rows[i].Sentence is { } sentence)
                {
                    if (rank < sentences) lines.Add(sentence);
                    rank++;
                }
            }

            var leftRows = rows.Skip(shownRows).Count(r => r.Counted);
            if (leftRows > 0)
                lines.Add(rows.Take(shownRows).Any(r => r.Counted) ? $"and {leftRows} more {Noun(leftRows, "area")}" : $"{counted} {Noun(counted, "area")} in all");

            lines.AddRange(goals.Take(shownGoals));
            var leftGoals = goals.Count - shownGoals;
            if (leftGoals > 0)
                lines.Add(shownGoals > 0 ? $"and {leftGoals} more {Noun(leftGoals, "goal")}" : $"{goals.Count} {Noun(goals.Count, "goal")} in all");

            lines.Add(moved.Count == 0 ? $"No area moved since {sinceWords}" : $"Moved since {sinceWords}");
            lines.AddRange(moved.Take(shownMoved));
            var leftMoved = moved.Count - shownMoved;
            if (leftMoved > 0)
                lines.Add(shownMoved > 0 ? $"and {leftMoved} more moved" : $"{moved.Count} moved in all");

            return new ChatMessageContent(title, body, lines, links, actions);
        }

        // Whole first. Past the bound the team's sentences give way from the last, then the area lines, then
        // the goals, and only last the moved lines: the title, the lead, the line saying whether anything
        // moved and the link are what the message is for, and stay.
        var (sentencesShown, rowsShown, goalsShown, movedShown) = (team ? rows.Count(r => r.Sentence is not null) : 0, rows.Count, goals.Count, moved.Count);
        var content = Build(sentencesShown, rowsShown, goalsShown, movedShown);
        while (!Fits(content))
        {
            if (sentencesShown > 0)
            {
                sentencesShown--;
            }
            else if (rowsShown > 0)
            {
                rowsShown--;
                while (rowsShown > 0 && rows[rowsShown - 1].Heading) rowsShown--;
            }
            else if (goalsShown > 0)
            {
                goalsShown--;
            }
            else if (movedShown > 0)
            {
                movedShown--;
            }
            else
            {
                break;
            }

            content = Build(sentencesShown, rowsShown, goalsShown, movedShown);
        }

        return content;
    }

    /// <summary>One area's line, its sentence where the reader is the team and it has one, and whether it counts as an area.</summary>
    private sealed record AreaRow(string Line, string? Sentence, bool Heading, bool Counted);

    /// <summary>Whether the text <see cref="SlackChatProvider.Format"/> would write for the whole message is within what a block holds.</summary>
    private static bool Fits(ChatMessageContent content) =>
        SlackChatProvider.Format(content, int.MaxValue).Length <= SlackChatProvider.MaxBlockTextLength;

    /// <summary>
    /// The lead line's parts, as <c>leadParts</c> says them without when the read was taken: <c>11 areas on
    /// the 1 to 9 TRL scale</c>, <c>median TRL 5.5</c>, <c>3 goals, 1 past its date</c>, <c>1 moved up and 1 fell
    /// since 7 Dec</c>. A part that would count nothing is left out. A laddered project reads <c>on the 1 to 9
    /// scale</c> and <c>median Level 5.5</c>.
    /// </summary>
    private static List<string> LeadParts(IReadOnlyList<ReadinessAreaDto> areas, DateTimeOffset since, int offset, DateOnly today, bool laddered)
    {
        var levels = areas.Where(a => a.Level is not null).Select(a => a.Level!.Value).Order().ToList();
        var parts = new List<string>();

        if (levels.Count > 0) parts.Add($"{levels.Count} {Noun(levels.Count, "area")} on the 1 to {TopLevel} {(laddered ? "scale" : "TRL scale")}");

        if (levels.Count > 0)
        {
            var mid = levels.Count / 2;
            var median = levels.Count % 2 == 1 ? levels[mid] : (levels[mid - 1] + levels[mid]) / 2.0;
            parts.Add($"median {(laddered ? "Level" : "TRL")} {(median % 1 == 0 ? ((int)median).ToString(CultureInfo.InvariantCulture) : median.ToString("F1", CultureInfo.InvariantCulture))}");
        }

        var set = areas.Count(a => a.Goal is not null);
        var past = areas.Count(a => a.Goal is { PastDate: true });
        if (set > 0) parts.Add($"{set} {Noun(set, "goal")}" + (past > 0 ? $", {past} past its date" : ""));

        var up = areas.Count(a => MovementOf(a) is { Up: true });
        var down = areas.Count(a => MovementOf(a) is { Up: false });
        List<string> moved = [.. up > 0 ? [$"{up} moved up"] : Array.Empty<string>(), .. down > 0 ? [$"{down} fell"] : Array.Empty<string>()];
        if (moved.Count > 0) parts.Add($"{string.Join(" and ", moved)} since {AmbitionReport.ShortDay(AmbitionProgress.DayOf(since, offset), today)}");

        return parts;
    }

    /// <summary>How an area moved, or null where it did not and for a heading. As <c>movementOf</c>.</summary>
    private static (bool Up, int From)? MovementOf(ReadinessAreaDto area) =>
        area.Level is { } level && area.LevelThen is { } then && area.MovedAt is not null && level != then ? (level > then, then) : null;

    private static AreaRow Row(ReadinessAreaDto area, bool team, bool laddered, string label)
    {
        var indent = area.ParentId is null ? "" : Indent;

        if (area.Level is not { } level) return new AreaRow(indent + area.Name, null, Heading: true, Counted: false);

        var name = laddered && area.LevelName is { Length: > 0 } own ? $" {own}" : "";
        var parts = new List<string> { $"{Bar(level)} {area.Name}", $"{label} {level}{name}" };
        if ((area.StageName ?? area.LevelStage) is { Length: > 0 } stage) parts.Add(stage);

        if (area.Goal is { } goal)
        {
            parts.Add($"goal {goal.Level}" + (goal.By is { } by ? $" by {PageDay(by)}" : ""));
            if (goal.Met) parts.Add("met");
            else if (goal.PastDate) parts.Add("past its date");
        }

        if (MovementOf(area) is { } moved) parts.Add($"{(moved.Up ? "▲" : "▼")} from {moved.From}");

        return new AreaRow(indent + string.Join(" · ", parts), team ? indent + Indent + Sentence(area, label) : null, Heading: false, Counted: true);
    }

    /// <summary>Nine characters, one filled for each level the area stands at.</summary>
    internal static string Bar(int level)
    {
        var filled = Math.Clamp(level, 0, TopLevel);

        return string.Concat(Enumerable.Repeat(Filled, filled)) + string.Concat(Enumerable.Repeat(Empty, TopLevel - filled));
    }

    /// <summary>A day as the page's goals and sentences write it: <c>15 Jan</c>, and <c>5 Sept</c> where the rest write <c>Sep</c>.</summary>
    internal static string PageDay(DateOnly day) => $"{day.Day.ToString(CultureInfo.InvariantCulture)} {PageMonths[day.Month - 1]}";

    /// <summary>
    /// The sentence under an area's row, as <c>sentenceOf</c> writes it: what stops the next level, naming
    /// two capabilities, or the first and a count of the rest.
    /// </summary>
    private static string Sentence(ReadinessAreaDto area, string label)
    {
        var level = area.Level!.Value;

        if (area.Stops is not { } stops)
        {
            if (area.Capabilities.Count == 0) return "Nothing is written yet.";
            return level >= TopLevel ? "Nothing is left to prove." : $"Nothing is written above {label} {level}.";
        }

        var byId = area.Capabilities.ToDictionary(c => c.Id);
        var blockers = stops.Blockers;
        var named = blockers.Count > Named ? blockers.Take(1) : blockers;

        var text = $"To {label} {stops.Level}: " + string.Join(
            "; ", named.Select(b => $"{b.ShortName} {Phrase(b, byId.GetValueOrDefault(b.CapabilityId))}"));

        if (blockers.Count > Named) text += $", and {blockers.Count - 1} more";

        text += ".";

        return area.Goal?.Board is { } board ? $"{text} On the board as {board.Key}." : text;
    }

    /// <summary>What one blocker's capability is doing, as a phrase that follows its name. As <c>phraseOf</c>, by <c>lookOf</c>'s order.</summary>
    private static string Phrase(ReadinessBlockerDto blocker, ReadinessCapabilityDto? cap)
    {
        if (cap is not null && cap.State != "holds")
        {
            if (cap.StoppedHoldingAt is { } stopped) return $"stopped holding on {PageDay(DateOnly.FromDateTime(stopped.UtcDateTime))}";
            if (cap.WaitsOnPerson) return "waits on a person";

            switch (cap.Stage)
            {
                case "planned": return "is planned";
                case "building": return "is being built";
                case "in_review": return "is in review";
            }
        }

        return blocker.State switch
        {
            "cannot_tell" => "could not be told",
            "not_checked" => blocker.Draft ? "is a draft" : "has not been checked",
            _ => "does not hold yet",
        };
    }

    /// <summary>
    /// One goal on one line: <c>Alerts › Email alerts to TRL 8: 3 capabilities in the gap, 2 with work
    /// behind them</c>. The team's adds the keys of the work behind them.
    /// </summary>
    private static string GoalLine(ReadinessAreaDto area, IReadOnlyDictionary<long, ReadinessAreaDto> byId, bool team, string label)
    {
        var goal = area.Goal!;
        var head = $"{FullName(area, byId)} to {label} {goal.Level}: ";

        if (goal.Met) return head + "met";

        if (goal.Gap.Count == 0)
        {
            if (goal.NothingWritten)
                return head + $"Nothing is written at {label} {goal.Level}{(goal.Level >= TopLevel ? "" : " or above")}. A goal cannot be met until something is.";

            return head + $"No capability between {label} {area.Level} and {goal.Level} is waiting to hold.";
        }

        var covered = goal.Gap.Where(g => g.Covered).ToList();
        var line = $"{head}{goal.Gap.Count} {Noun(goal.Gap.Count, "capability")} in the gap, {covered.Count} with work behind {(covered.Count == 1 ? "it" : "them")}";

        return team ? line + Keys(area, covered) : line;
    }

    /// <summary>
    /// <c> (AER-1, AER-4)</c>: for each covered capability in the gap, in order, the ambition that drives it,
    /// then the epics that serve it where it is past not started. Each once; past six, the rest are counted.
    /// Empty where there is none.
    /// </summary>
    private static string Keys(ReadinessAreaDto area, IReadOnlyList<ReadinessGapDto> covered)
    {
        var byId = area.Capabilities.ToDictionary(c => c.Id);
        var keys = new List<string>();

        foreach (var gap in covered)
        {
            if (!byId.TryGetValue(gap.CapabilityId, out var cap)) continue;

            if (cap.AmbitionKey is { } ambition) keys.Add(ambition);
            if (gap.Stage != "not_started") keys.AddRange(cap.ServedBy.Select(e => e.Key));
        }

        keys = keys.Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count == 0) return "";

        return keys.Count > MostKeys
            ? $" ({string.Join(", ", keys.Take(MostKeys))}, … and {keys.Count - MostKeys} more)"
            : $" ({string.Join(", ", keys)})";
    }

    /// <summary>An area named for outside the chart: <c>Alerts › Email alerts</c>. As <c>fullName</c>.</summary>
    private static string FullName(ReadinessAreaDto area, IReadOnlyDictionary<long, ReadinessAreaDto> byId) =>
        area.ParentId is { } id && byId.TryGetValue(id, out var parent) ? $"{parent.Name} › {area.Name}" : area.Name;

    /// <summary>A line for each area whose level changed, in the order given: <c>Email Ingest rose from 5 to 6 on 20 Dec</c>. As <c>movedLines</c>.</summary>
    private static List<string> MovedLines(IReadOnlyList<ReadinessAreaDto> areas, IReadOnlyDictionary<long, ReadinessAreaDto> byId, int offset, DateOnly today)
    {
        var lines = new List<string>();

        foreach (var area in areas)
        {
            if (MovementOf(area) is not { } moved || area.MovedAt is not { } at || area.Level is not { } level) continue;

            lines.Add($"{FullName(area, byId)} {(moved.Up ? "rose" : "fell")} from {moved.From} to {level} on {AmbitionReport.ShortDay(AmbitionProgress.DayOf(at, offset), today)}");
        }

        return lines;
    }

    private static string Noun(int n, string one) => n == 1 ? one : one == "capability" ? "capabilities" : one + "s";
}
