using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a person changed since the issue was last broken down, for a session sent
/// to break it down again - see <see cref="WorkDto.SinceBreakdown"/>. The record
/// it is read from is kept by <see cref="IssueTextWriters"/>.
/// </summary>
public static class SinceBreakdown
{
    /// <summary>
    /// The earlier texts of <paramref name="issue"/>, or null where it holds no
    /// Specification, has no record, or neither text differs. The entity must
    /// carry both of its texts. One statement, for this one issue.
    /// </summary>
    public static async Task<WorkSinceBreakdownDto?> ReadAsync(HatchContext db, EfHatchIssue issue, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(issue.Specification)) return null;

        var recorded = await db.IssueBreakdowns.AsNoTracking()
            .Where(b => b.IssueId == issue.Id)
            .Select(b => new { b.Description, b.Specification, b.ChangedByPerson })
            .FirstOrDefaultAsync(ct);
        if (recorded is null) return null;

        return Compare(
            recorded.Description, recorded.Specification, recorded.ChangedByPerson,
            issue.Description, issue.Specification);
    }

    /// <summary>
    /// Texts are compared exactly, character for character, so one changed and
    /// then changed back is not different. The recorded Specification is given
    /// only where a person changed it: a session's own later notes are not news
    /// to a session.
    /// </summary>
    internal static WorkSinceBreakdownDto? Compare(
        string recordedDescription, string recordedSpecification, bool changedByPerson,
        string description, string specification)
    {
        var descriptionWas = string.Equals(recordedDescription, description, StringComparison.Ordinal)
            ? null
            : recordedDescription;
        var specificationWas = !changedByPerson || string.Equals(recordedSpecification, specification, StringComparison.Ordinal)
            ? null
            : recordedSpecification;

        return descriptionWas is null && specificationWas is null
            ? null
            : new WorkSinceBreakdownDto(descriptionWas, specificationWas);
    }
}
