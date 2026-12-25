using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch readiness</c>: the level each area stands at, and what stops it reaching the next one.
/// </summary>
/// <remarks>
/// Read only. The server works the levels out from the capabilities' verdicts; this only draws them.
/// </remarks>
public sealed class ReadinessCommand(Cli cli)
{
    public static readonly string[] ReadinessUsage =
    [
        "usage: hatch readiness [--project <key>] [--since <date>]",
        "",
        "  hatch readiness                every project the key can see: each area's TRL and",
        "                                 what stops the next level, an area under another indented",
        "  hatch readiness --project HA   ...one project, named by its key",
        "  hatch readiness --since 2026-12-01",
        "                                 ...and beside an area whose level moved after that day,",
        "                                 the level it stood at then: from 4",
        "",
        "  An area with drafts - capabilities a key placed above the goal, or with no goal set,",
        "  that do not hold - lists them on a line of their own.",
        "",
        "  An area with a goal set shows it under the next level: the goal, its day and whether it",
        "  is met or past its date, then each capability that does not hold between the area and it.",
        "",
        "  A project with a ladder shows its own level names, and says Level where the others say TRL.",
        "  Where pitches wait in it, it ends with one line: how many, how many at each level, and",
        "  the first five titles.",
        "",
        "  An area asked for its next levels says so: waiting, with its place in line, or under way,",
        "  with its ticket, then who asked and the day. A project where asks wait, or whose daily",
        "  limit is not the usual one, starts with a line for the limit and the count.",
        "",
        "  In a project with a ladder, a climb line says what an area's climb to its goal is doing:",
        "  the level being worked and its ticket, its place in line or why it waits, or at rest with",
        "  the tickets the last climb left open. An area at rest with nothing open has none.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, ReadinessUsage);

        string? projectKey = null;
        DateTimeOffset? since = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--project")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return Usage.Refuse(cli.Say, "--project takes a key", ReadinessUsage);
                projectKey = args[++i].Trim();
                continue;
            }

            if (arg == "--since")
            {
                if (i + 1 >= args.Length
                    || !DateTimeOffset.TryParse(args[i + 1], CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                    return Usage.Refuse(cli.Say, "--since takes a date or a time, such as 2026-12-01 or 2026-12-01T09:00:00Z", ReadinessUsage);
                since = parsed;
                i++;
                continue;
            }

            return Usage.Refuse(cli.Say, $"readiness does not take \"{arg}\"", ReadinessUsage);
        }

        // Only a named project is resolved: resolving none refuses a key that sees
        // several, and with no flag this prints every one of them.
        int? projectId = null;
        if (projectKey is not null)
        {
            if (await ProjectChoice.ResolveAsync(cli, projectKey, ct) is not { } project) return 1;
            projectId = project.Id;
        }

        var read = await cli.Board.ReadinessAsync(projectId, since, ct);
        cli.Say.Lines(Draw(read?.Projects ?? [], since is not null));
        return 0;
    }

    /// <summary>
    /// Each project's areas as the server ordered them: the area's level, then what stops the
    /// next one. An area under another is indented two spaces. A heading has no level, so it
    /// is its name alone. Where <paramref name="since"/> was asked for, an area that moved after it
    /// says what it stood at: <c>from 4</c>. An area being shaped says where that stands after its goal. An area
    /// with a note prints it last: who, the day (UTC), the text. A project's block starts with its shaping pace
    /// where asks wait or the daily limit is not the default, and ends with one line for its proposals where it
    /// has any.
    /// </summary>
    public static IReadOnlyList<string> Draw(IReadOnlyList<ReadinessProjectDto> projects, bool since = false)
    {
        if (projects.Count == 0) return ["this key can see no project"];

        var lines = new List<string>();
        foreach (var project in projects)
        {
            if (project.Shaping is { } pace && (pace.Waiting > 0 || pace.DailyLimit != ReadinessProjectShapingDto.DefaultDailyLimit))
                lines.Add(Pace(project.Key, pace));
            if (project.Areas.Count == 0) lines.Add($"{project.Key} has no areas");
            var label = project.Ladder is null ? "TRL" : "Level";

            foreach (var area in project.Areas)
            {
                var indent = area.ParentId is null ? "" : "  ";
                if (area.Level is not { } level)
                {
                    lines.Add($"{indent}{Folded(area.Name)}");
                    if (area.Shaping is { } headingShaping) lines.Add($"{indent}  {Shaping(headingShaping)}");
                    continue;
                }

                var from = since && area.MovedAt is not null && area.LevelThen is { } then ? $"  from {then}" : "";
                lines.Add($"{indent}{project.Key} {Folded(area.Name)}  {label} {level}  {area.LevelName}{from}");
                lines.Add($"{indent}  {Next(level, area.Stops, label)}");
                if (Drafts(area.Capabilities, label) is { } drafts) lines.Add($"{indent}  {drafts}");
                if (area.Goal is { } goal) lines.AddRange(Goal(goal, indent, label));
                // Outside the goal's: a cleared goal has none, and its climb may have left tickets open.
                if (area.Climb is { } climb && Climb(climb, label) is { } climbs) lines.Add($"{indent}  {climbs}");
                if (area.Shaping is { } shaping) lines.Add($"{indent}  {Shaping(shaping)}");

                // A heading keeps any note it had and does not print it.
                if (area.Note is { } note && area.NoteAt is { } noteAt)
                    lines.Add($"{indent}  {Folded(area.NoteBy ?? "someone")}, {Day(noteAt)}: {Folded(note)}");
            }

            if (Proposals(project) is { } proposals) lines.Add(proposals);
        }

        return lines;
    }

    /// <summary>
    /// A project's waiting pitches on one line, or null where it has none: how many wait, how many of those listed
    /// stand at each level (the higher first), and the first five titles. A title is somebody else's text, so every
    /// control character in it becomes a space.
    /// </summary>
    private static string? Proposals(ReadinessProjectDto project)
    {
        if (project.Proposals is not { Count: > 0 } listed) return null;

        var more = project.ProposalsMore ?? 0;
        var levels = listed
            .GroupBy(p => (p.Level, p.LevelName))
            .OrderByDescending(g => g.Key.Level)
            .Select(g => $"{g.Count()} at Level {g.Key.Level} {Folded(g.Key.LevelName)}");
        var notListed = more > 0 ? $", {more} more not listed" : "";
        var titles = listed.Take(5).Select(p => string.Concat(p.Title.Select(c => char.IsControl(c) ? ' ' : c)));

        return $"{project.Key} proposals  {listed.Count + more}: {string.Join(", ", levels)}{notListed}  - {string.Join("; ", titles)}";
    }

    /// <summary>
    /// The goal line, then each capability still between the area and it, then - where nothing is written at the
    /// goal's level or above - the line that says so. <c>met</c> or <c>past its date</c> ends the first line.
    /// </summary>
    private static IEnumerable<string> Goal(ReadinessGoalDto goal, string indent, string label)
    {
        var by = goal.By is { } day ? $"  by {day:yyyy-MM-dd}" : "";
        var state = goal.Met ? "  met" : goal.PastDate ? "  past its date" : "";
        yield return $"{indent}  goal {label} {goal.Level}  {goal.LevelName}{by}{state}";

        foreach (var gap in goal.Gap)
            yield return $"{indent}    {label} {gap.Level}  #{gap.CapabilityId} {gap.State} {gap.Stage}  {Folded(gap.ShortName)}";

        if (goal.NothingWritten)
            yield return $"{indent}    nothing is written at {label} {goal.Level} or above, so the goal cannot be met";
    }

    /// <summary>
    /// Where one area's climb stands, or null where there is nothing to say: at rest with nothing left open.
    /// </summary>
    private static string? Climb(ReadinessClimbDto climb, string label) => climb switch
    {
        { State: "climbing", Level: { } level, IssueKey: { } key } => $"climb  {label} {level}  {key}",
        { State: "climbing", Level: { } level, WorkKeys: { Count: > 0 } work } =>
            $"climb  {label} {level}  work already on the board: {string.Join(", ", work)}",
        { State: "climbing", Level: { } level } => $"climb  {label} {level}  not filed yet",
        { State: "waiting", Place: { } place } => $"climb  waiting, {Increment.Ordinal(place)} in line",
        { State: "waiting", Reason: { } reason } => $"climb  waiting  {Folded(reason)}",
        { State: "at_rest", LeftOpen: { Count: > 0 } left } => $"climb  at rest  still open: {string.Join(", ", left)}",
        _ => null,
    };

    /// <summary>Where one area's shaping stands: its place in line or its ticket, then who asked and the day.</summary>
    private static string Shaping(ReadinessShapingDto shaping)
    {
        var where = shaping.State == "under_way"
            ? $"under way  {shaping.IssueKey}"
            : shaping.Place is { } place ? $"waiting, {Increment.Ordinal(place)}" : "waiting";
        return $"shaping  {where}  asked by {Folded(shaping.AskedBy)} {Day(shaping.AskedAt)}";
    }

    /// <summary>A project's shaping pace, and when the next ask may be filed where the day's limit is filed.</summary>
    private static string Pace(string key, ReadinessProjectShapingDto pace)
    {
        var next = pace.NextMayFileAt is { } at
            ? $"  next may be filed after {at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC"
            : "";
        return $"{key} shaping  limit {pace.DailyLimit} a day  {pace.Waiting} waiting{next}";
    }

    /// <summary>The area's drafts on one line, by level then id, or null where it has none.</summary>
    private static string? Drafts(IReadOnlyList<ReadinessCapabilityDto> capabilities, string label)
    {
        var drafts = capabilities.Where(c => c.Draft).OrderBy(c => c.Level).ThenBy(c => c.Id)
            .Select(c => $"{label} {c.Level} #{c.Id} {Folded(c.ShortName)}")
            .ToList();
        return drafts.Count == 0 ? null : $"drafts: {string.Join("; ", drafts)}";
    }

    private static string Next(int level, ReadinessStopDto? stops, string label)
    {
        if (stops is null) return level == 9 ? $"at {label} 9" : $"nothing is written above {label} {level}";

        var blockers = stops.Blockers.Select(b => $"#{b.CapabilityId} {b.State} {Folded(b.ShortName)}");
        return $"next {label} {stops.Level}  {stops.LevelName}: {string.Join("; ", blockers)}";
    }

    /// <summary>The day a note was saved, in UTC so the same read prints the same on every machine: <c>13 Dec 2026</c>.</summary>
    private static string Day(DateTimeOffset at) =>
        at.UtcDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static string Folded(string text) => text.ReplaceLineEndings(" ");
}
