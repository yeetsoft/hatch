using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The column a button of a run moves a ticket into, for each kind of item that moves one. The move bar of an
/// issue page is a column picker with no column per action, so these are the columns the loop's own hops already
/// land in: one function for all four, so a person who wants another column changes one line.
/// </summary>
public static class RunMoves
{
    /// <summary>
    /// The column to move a ticket standing in <paramref name="from"/> into, or null where there is none to offer.
    /// <list type="bullet">
    /// <item>Review: the column after the review column - the approve hop (<c>Dispatch</c>) - and only from the review column itself.</item>
    /// <item>Close: the terminal column to its right - the close hop (<c>Columns.Closes</c>).</item>
    /// <item>Ambition: the implementation column, from any column left of it - where an ambition's stage moves it.</item>
    /// <item>Human work, done: the same column a close lands in. No page marks human work done by a move, so this is decided here.</item>
    /// </list>
    /// </summary>
    public static EfHatchStatus? TargetFor(string kind, List<EfHatchStatus> statuses, EfHatchStatus from)
    {
        if (from.IsTerminal || from.IsDeferred) return null;

        switch (kind)
        {
            case WaitingKinds.Review:
                return Columns.AwaitingReview(statuses)?.Id == from.Id ? Columns.Advance(statuses, from) : null;

            case WaitingKinds.Close:
            case WaitingKinds.HumanWork:
                return Columns.Closes(statuses, from);

            case WaitingKinds.Ambition:
                if (Columns.Implementation(statuses) is not { } implementation) return null;

                var board = Columns.Board(statuses);
                var at = board.FindIndex(s => s.Id == from.Id);
                var to = board.FindIndex(s => s.Id == implementation.Id);
                return at >= 0 && to >= 0 && at < to ? implementation : null;

            default:
                return null;
        }
    }
}
