using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a card sits in its column, as a number.
///
/// Ordering by a sparse integer is what makes a drag one UPDATE instead of a
/// rewritten column: the ranks start 1024 apart, and a card dropped between two
/// takes the midpoint. Lexorank strings were considered and rejected for this
/// board (docs/hatch.md, "Ordering") - string midpoint arithmetic has sharp
/// edges around exhausted alphabets, and a column here holds tens of cards, so
/// the case those strings exist to avoid is a single cheap UPDATE.
/// </summary>
/// <remarks>
/// The client never sends a rank. It says "after this card, before that one"
/// and this decides the number, which keeps every client dumb in the same way -
/// the board, a script, and Claude all move a card by naming its neighbours.
/// </remarks>
public class RankService(HatchContext db)
{
    /// <summary>
    /// The space left between two neighbouring cards. Large enough that a
    /// column is halved ten times before the gaps close, small enough that
    /// nothing here goes near the ends of a <c>long</c>.
    /// </summary>
    public const long Gap = 1024;

    /// <summary>
    /// The rank for a card landing in <paramref name="statusId"/> between two
    /// neighbours - either of which may be absent, meaning the top or the
    /// bottom of the column.
    ///
    /// Mutates tracked entities when the column has to be renumbered and never
    /// saves: the caller's single <c>SaveChangesAsync</c> commits the renumber
    /// and the placed card together, so a column cannot be left half-rewritten.
    /// </summary>
    /// <param name="movingIssueId">
    /// The card being placed, when it is already in this column - excluded from
    /// the neighbour maths and from a renumber, so a card is never asked to sit
    /// between two positions it is itself occupying.
    /// </param>
    public async Task<long> PlaceAsync(
        int statusId, long? movingIssueId, long? afterIssueId, long? beforeIssueId, CancellationToken ct)
    {
        // The whole column, hidden projects' cards included: a column is shared
        // by every project, so a rank placed against only the visible cards
        // could land on a hidden card's rank, and a renumber would reorder the
        // two sets against each other. What leaves is a rank, never a row.
        //
        // Only the id and the rank of each card. A terminal column holds every
        // issue ever closed there, and reading those whole - text, search
        // vectors and all, tracked - to find one number is what ran the api
        // out of memory on a busy board.
        var slots = await Ordered(InColumn(statusId, movingIssueId))
            .Select(i => new Slot(i.Id, i.Rank))
            .ToListAsync(ct);

        var rank = Midpoint(slots, InsertionIndex(slots, afterIssueId, beforeIssueId));
        if (rank is not null) return rank.Value;

        // The gaps in this column have closed, which happens roughly once per
        // ten halvings of the same gap. Only now are the cards read whole and
        // tracked, so the rewrite is saved by the caller's one SaveChanges with
        // the card that caused it, and a card this request already tracks is
        // renumbered in place rather than shadowed by a second copy. Read
        // again, not reused: what the column holds is judged from this read.
        var column = await Ordered(InColumn(statusId, movingIssueId)).ToListAsync(ct);
        Renumber(column);

        var renumbered = column.Select(i => new Slot(i.Id, i.Rank)).ToList();
        return Midpoint(renumbered, InsertionIndex(renumbered, afterIssueId, beforeIssueId))
            ?? throw new InvalidOperationException("a renumbered column still had no midpoint");
    }

    /// <summary>
    /// The rank for a card appended to the bottom of a column - what a freshly
    /// created issue takes: a gap below the bottom card, or zero in an empty
    /// column.
    /// </summary>
    /// <remarks>
    /// One statement, the largest rank, which the <c>(StatusId, Rank)</c> index
    /// answers without reading a card. The bottom always has room below it, so
    /// unlike <see cref="PlaceAsync"/> this never renumbers. What the database
    /// holds is the answer: a card this request has moved here but not yet
    /// saved is not counted, which is why <see cref="ColumnBottoms"/> counts on
    /// for a request that appends more than once.
    /// </remarks>
    public async Task<long> BottomAsync(int statusId, CancellationToken ct)
    {
        var bottom = await InColumn(statusId, null).MaxAsync(i => (long?)i.Rank, ct);
        return bottom is { } b ? b + Gap : 0;
    }

    /// <summary>The cards in a column, every project's, less the one being placed.</summary>
    private IQueryable<EfHatchIssue> InColumn(int statusId, long? movingIssueId) =>
        db.Issues.IgnoreQueryFilters()
            .Where(i => i.StatusId == statusId && (movingIssueId == null || i.Id != movingIssueId));

    /// <summary>The order the column shows: by rank, the id breaking a tie.</summary>
    private static IQueryable<EfHatchIssue> Ordered(IQueryable<EfHatchIssue> cards) =>
        cards.OrderBy(i => i.Rank).ThenBy(i => i.Id);

    /// <summary>A card's place in its column: all <see cref="PlaceAsync"/> needs to know of it.</summary>
    private readonly record struct Slot(long Id, long Rank);

    /// <summary>
    /// Where in the ordered column the card lands. The client sends both
    /// neighbours when it has both, and this trusts whichever it was given -
    /// deriving the position from one of them rather than requiring the pair to
    /// agree, because a board that refetched a moment late would otherwise turn
    /// a stale neighbour into a refused drop.
    /// </summary>
    private static int InsertionIndex(List<Slot> column, long? afterIssueId, long? beforeIssueId)
    {
        if (beforeIssueId is { } before)
        {
            var at = column.FindIndex(i => i.Id == before);
            if (at >= 0) return at;
        }

        if (afterIssueId is { } after)
        {
            var at = column.FindIndex(i => i.Id == after);
            if (at >= 0) return at + 1;
        }

        // No neighbours, or neighbours that have since moved out of this
        // column: the bottom is the honest place for a card whose requested
        // position no longer exists.
        return column.Count;
    }

    /// <summary>
    /// A rank strictly between the cards on either side of
    /// <paramref name="index"/>, or null when the two are adjacent integers and
    /// there is nothing left between them.
    /// </summary>
    private static long? Midpoint(List<Slot> column, int index)
    {
        var below = index > 0 ? column[index - 1].Rank : (long?)null;
        var above = index < column.Count ? column[index].Rank : (long?)null;

        return (below, above) switch
        {
            (null, null) => 0,              // the first card in an empty column
            (null, { } a) => a - Gap,       // the new top; negatives are fine
            ({ } b, null) => b + Gap,       // the new bottom
            // Computed as an offset rather than as (b + a) / 2 so the sum
            // cannot overflow and so truncation cannot land on a neighbour.
            ({ } b, { } a) => a - b > 1 ? b + (a - b) / 2 : null,
        };
    }

    /// <summary>Rewrites the column to 0, 1024, 2048… keeping the order it already had.</summary>
    private static void Renumber(List<EfHatchIssue> column)
    {
        for (var i = 0; i < column.Count; i++) column[i].Rank = i * Gap;
    }
}
