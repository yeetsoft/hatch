using System.Globalization;
using System.Text;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The words of what a climb files, an epic or an ambition: its title and Specification. Pure, as <see cref="GoalSlot"/> is, so a
/// test reads it without a database.
/// </summary>
internal static class ClimbSpecification
{
    /// <summary>One capability the epic serves.</summary>
    internal sealed record Line(int Level, string Name, string Statement);

    /// <summary>The area and the level filed, by the ladder's name for it, cut to what a title holds.</summary>
    internal static string Title(string areaName, int level, LadderDto ladder)
    {
        var title = $"{areaName} to {Of(ladder, level)?.Name ?? $"TRL {level}"}";
        return title.Length <= EfHatchIssue.MaxTitleLength ? title : title[..EfHatchIssue.MaxTitleLength].TrimEnd();
    }

    /// <summary>
    /// Names the area, the level filed and the goal, then gives the area's summary, the level's meaning (the
    /// ladder's, else the house's) and brief, and the capabilities served, by level. A blank summary or brief
    /// is left out, as is the list where the epic serves none.
    ///
    /// An ambition gives <paramref name="gap"/> in place of that list: every capability up to the level that does
    /// not hold, said as <see cref="GoalSlot.AppendGap"/> says it.
    ///
    /// <paramref name="pitch"/> is what <see cref="PitchSpecification.For"/> says of the pitch the area was made
    /// from, fenced there where it came from outside. It goes last.
    /// </summary>
    internal static string Specification(
        string areaName, string? summary, int level, int goal, LadderDto ladder, IReadOnlyList<Line> served,
        IReadOnlyList<GoalSlot.Line>? gap = null, string? pitch = null)
    {
        var own = Of(ladder, level);
        var text = new StringBuilder();

        text.Append("Bring ").Append(areaName).Append(" to ").Append(Named(ladder, level))
            .Append(", on the way to its goal of ").Append(Named(ladder, goal)).Append(".\n");

        if (!string.IsNullOrWhiteSpace(summary)) text.Append("\nThe area: ").Append(summary.Trim()).Append('\n');
        text.Append("\nWhat the level means: ").Append(own?.Meaning ?? ReadinessScale.Levels[level].Meaning).Append('\n');
        if (!string.IsNullOrWhiteSpace(own?.Brief)) text.Append('\n').Append(own.Brief.Trim()).Append('\n');

        if (gap is not null)
        {
            text.Append('\n');
            GoalSlot.AppendGap(text, gap);
        }
        else if (served.Count > 0)
        {
            text.Append("\nCapabilities this serves:\n");
            foreach (var line in served.OrderBy(l => l.Level))
                text.Append("- TRL ").Append(line.Level).Append(": ").Append(line.Name).Append(": ").Append(line.Statement).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(pitch)) text.Append("\nThe pitch this area was made from:\n\n").Append(pitch).Append('\n');

        return text.ToString();
    }

    private static LadderLevelDto? Of(LadderDto ladder, int level) =>
        ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture));

    private static string Named(LadderDto ladder, int level) =>
        $"TRL {level} ({Of(ladder, level)?.Name ?? ReadinessScale.Levels[level].Name})";
}
