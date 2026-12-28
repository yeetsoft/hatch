using System.Globalization;
using System.Text;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The words of the ambition that puts an area's goal on the board: its Specification. Pure, so a test can read it
/// without a database. <see cref="AreaSlotController"/> hands it what the readiness read already said.
/// </summary>
internal static class GoalSlot
{
    /// <summary>One capability in the gap: its level and short name, and the work already behind it, or null where it has none.</summary>
    /// <param name="Behind">What stands behind it - <c>driven by HA-9</c> or <c>served by HA-12, HA-14</c> - or null for one the ambition takes on.</param>
    internal sealed record Line(int Level, string Name, string? Behind);

    /// <summary>The ambition's title: the area and the level the goal aims at.</summary>
    internal static string Title(string areaName, int level) => $"{areaName} to TRL {level}";

    /// <summary>The goal's day as a due date, or null where the goal has none.</summary>
    internal static string? Due(DateOnly? by) => by?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>What a capability has behind it, in a phrase: the ambition driving it, else the epics serving it. Null where neither.</summary>
    internal static string? BehindOf(string? ambitionKey, IReadOnlyList<string> servingKeys) =>
        ambitionKey is not null ? $"driven by {ambitionKey}"
        : servingKeys.Count > 0 ? $"served by {string.Join(", ", servingKeys)}"
        : null;

    /// <summary>
    /// Names the area, the goal and its day; lists the gap one line to a capability, by level; and says which of them this
    /// ambition takes on and which it leaves with the work already behind them.
    /// </summary>
    /// <param name="gap">Every capability in the gap, in gap order.</param>
    internal static string Specification(string areaName, int level, string levelName, DateOnly? by, IReadOnlyList<Line> gap)
    {
        var text = new StringBuilder();
        text.Append("Bring ").Append(areaName).Append(" to TRL ").Append(level).Append(" (").Append(levelName).Append(')');
        if (Due(by) is { } day) text.Append(" by ").Append(day);
        text.Append(".\n\n");

        AppendGap(text, gap);

        return text.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// The gap, one line to a capability by level, then which of them the ambition takes on and which it leaves.
    /// A climb's ambition says it in these words too.
    /// </summary>
    internal static void AppendGap(StringBuilder text, IReadOnlyList<Line> gap)
    {
        text.Append("The gap, by level:\n");
        foreach (var line in gap.OrderBy(l => l.Level))
        {
            text.Append("- TRL ").Append(line.Level).Append(": ").Append(line.Name);
            if (line.Behind is { } behind) text.Append(" (").Append(behind).Append(')');
            text.Append('\n');
        }

        var staying = gap.Where(l => l.Behind is not null).ToList();
        text.Append("\nThis ambition takes on ").Append(gap.Count - staying.Count).Append(" of the ").Append(gap.Count)
            .Append(": the ones with nothing behind them.");
        if (staying.Count > 0)
        {
            text.Append(" The rest stay where they are:\n");
            foreach (var line in staying.OrderBy(l => l.Level))
                text.Append("- ").Append(line.Name).Append(": ").Append(line.Behind).Append('\n');
        }
        else
        {
            text.Append('\n');
        }
    }
}
