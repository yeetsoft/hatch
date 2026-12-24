using System.Globalization;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The area and level a climb filed an issue for, read from <see cref="EfHatchAreaClimbIssue"/> at the time of
/// the read: the area's name and the ladder's words are whatever they are now, and nothing is kept on the issue.
/// The row outlives its climb's end, so lowering or clearing a goal changes nothing here.
/// </summary>
internal static class IssueClimbLevels
{
    /// <summary>The area and level, or null for an issue no climb filed.</summary>
    /// <remarks>One statement for any issue, and one more for the ladder only where a climb filed it.</remarks>
    public static async Task<IssueClimbLevelDto?> ReadAsync(HatchContext db, long issueId, int projectId, CancellationToken ct)
    {
        var row = await db.AreaClimbIssues.AsNoTracking()
            .Where(i => i.IssueId == issueId)
            .Join(db.Areas, i => i.AreaId, a => a.Id, (i, a) => new { i.AreaId, a.Name, i.Level })
            .FirstOrDefaultAsync(ct);

        if (row is null) return null;

        var own = await OwnAsync(db, projectId, row.Level, ct);
        return new IssueClimbLevelDto(row.AreaId, row.Name, row.Level, own?.Name ?? ReadinessScale.Levels[row.Level].Name);
    }

    /// <summary>
    /// <paramref name="climb"/> with what its level means and its brief, for the session working the issue. The
    /// words are those <see cref="ClimbSpecification.Specification"/> files with.
    /// </summary>
    public static async Task<WorkClimbLevelDto> ForWorkAsync(HatchContext db, IssueClimbLevelDto climb, int projectId, CancellationToken ct)
    {
        var own = await OwnAsync(db, projectId, climb.Level, ct);
        return new WorkClimbLevelDto(
            climb.AreaId, climb.AreaName, climb.Level, climb.LevelName,
            own?.Meaning ?? ReadinessScale.Levels[climb.Level].Meaning,
            string.IsNullOrWhiteSpace(own?.Brief) ? null : own.Brief.Trim());
    }

    /// <summary>What the project's ladder says of the level, or null where it says nothing.</summary>
    private static async Task<LadderLevelDto?> OwnAsync(HatchContext db, int projectId, int level, CancellationToken ct)
    {
        var ladder = LadderWrites.Read(await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == projectId, ct));
        return ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture));
    }
}
