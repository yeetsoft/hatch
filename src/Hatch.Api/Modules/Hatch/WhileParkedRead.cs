using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The pause one ticket has come back from, for the first session sent to it since - see
/// <see cref="WorkDto.WhileParked"/>. Nothing is stored: the pause is worked out from the priority changes, and
/// whether a session has had it already from the ticket's own claims, which the dispatch has in hand.
/// </summary>
/// <remarks>
/// A ticket never paused costs the two statements <see cref="PauseTrail.StretchesAsync"/> makes and no more.
/// </remarks>
internal static class WhileParkedRead
{
    /// <summary>A pause shorter than this is not worth saying, unless it waited for a question.</summary>
    private static readonly TimeSpan WorthSaying = TimeSpan.FromHours(24);

    /// <summary>
    /// The last pause that has ended, or null where there is none, where a claim has been taken since it
    /// ended, or where it was short and waited for nothing.
    /// </summary>
    /// <param name="reader">The dispatch's tree, with the caller's scope laid over it.</param>
    /// <param name="claimed">The dispatch's claim gate: its clock, and the token this caller holds.</param>
    public static async Task<WorkWhileParkedDto?> ForAsync(
        HatchContext db, IActorDirectory actors, TimeProvider time, PriorityTree reader, EfHatchIssue issue,
        ClaimGate claimed, IEnumerable<(string Kind, DateTimeOffset At)> events, CancellationToken ct)
    {
        var stretches = await PauseTrail.StretchesAsync(db, reader, [issue.Id], issue.CreatedAt, claimed.Now, ct);
        // A stretch that runs to now is a pause still on.
        var pause = stretches.GetValueOrDefault(issue.Id)?.LastOrDefault(s => s.To < claimed.Now);
        if (pause is null) return null;

        // The loop claims before it reads, so this dispatch's own claim is not an earlier session's.
        var own = claimed.HeldToken is { } held && held == issue.ClaimToken ? issue.ClaimedAt : null;
        if (events.Any(e => e.Kind == EfHatchIssueEvent.ClaimTaken && e.At >= pause.To && e.At != own)) return null;

        // The ticket's own question, or the nearest one above it. Read past the reader's scope, as the parked
        // card does; what the reader is told of it is decided below.
        var chain = reader.PriorityChain(issue.Id).Select(link => link.Id).ToList();
        var waits = (await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(i => chain.Contains(i.Id) && i.WaitsForQuestionId != null)
                .Select(i => new { i.Id, QuestionId = i.WaitsForQuestionId!.Value })
                .ToListAsync(ct))
            .OrderBy(w => chain.IndexOf(w.Id))
            .FirstOrDefault();

        if (waits is null)
            return pause.To - pause.From < WorthSaying ? null : new WorkWhileParkedDto(pause.From, pause.To);

        // Through the reader's own comments, so a question they cannot see comes back as none.
        var question = (await Questions.ProjectAsync(
                db, db.Comments.AsNoTracking().Where(c => c.Id == waits.QuestionId), ct, time: time, actors: actors))
            .FirstOrDefault();

        return new WorkWhileParkedDto(pause.From, pause.To, true, question);
    }
}
