using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether a question's ticket is parked, and how long it has been parked since the question was asked.
/// The question clock does not run while its ticket is parked - see <see cref="QuestionSettling.Forecast"/>.
/// Shared by <see cref="QuestionSettleRead"/> and <see cref="Questions.ProjectAsync"/>, so the sweep, a
/// question's chat message and a page can never disagree about it.
/// </summary>
/// <remarks>
/// <para>Parked is paused: by the ticket's own priority, by the nearest ancestor that sets one, or by its
/// project's. A finished or deferred ticket's question never settles whatever its priority, so the column
/// is not asked about here.</para>
///
/// <para>The paused time is <see cref="PauseTrail"/>'s, which the board's age clock reads too.</para>
/// </remarks>
public static class QuestionParking
{
    /// <summary>One question to read.</summary>
    /// <param name="ProjectPriority">The level of the ticket's own project - one of <see cref="ProjectPriorities.All"/>.</param>
    public sealed record Asked(long QuestionId, long IssueId, DateTimeOffset AskedAt, string ProjectPriority);

    /// <summary>What is read of one question.</summary>
    /// <param name="Parked">Whether the ticket is parked at the time asked about.</param>
    /// <param name="Paused">How long it was parked between the question being asked and that time.</param>
    public sealed record Parking(bool Parked, TimeSpan Paused);

    /// <summary>
    /// Each of <paramref name="asked"/> at <paramref name="now"/>, by question id. Nothing is read where there
    /// are none. With no <paramref name="actors"/>, a level set across a project line is not read.
    /// </summary>
    public static async Task<Dictionary<long, Parking>> ReadAsync(
        HatchContext db, IActorDirectory? actors, IReadOnlyCollection<Asked> asked, DateTimeOffset now, CancellationToken ct)
    {
        if (asked.Count == 0) return [];

        var ids = asked.Select(a => a.IssueId).Distinct().ToList();
        var statuses = await db.Statuses.AsNoTracking().ToListAsync(ct);
        var chains = await AncestorChains.ForAsync(db, actors, ids, statuses, ct);
        var pauses = await PauseTrail.ForAsync(db, chains.Tree, ids, ct, since: asked.Min(a => a.AskedAt));

        return asked.ToDictionary(
            a => a.QuestionId,
            a => new Parking(
                chains.Effective(a.IssueId).Level == PriorityLevels.Paused || a.ProjectPriority == ProjectPriorities.Paused,
                pauses.Between(a.IssueId, a.AskedAt, now)));
    }
}
