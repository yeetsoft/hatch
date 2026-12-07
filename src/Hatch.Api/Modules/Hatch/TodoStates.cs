using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The three states a todo is in - <c>open</c>, <c>done</c> or <c>dropped</c> - and the column each one
/// stands for. A todo has no state of its own: its column says it, through the two flags every column
/// carries, so renaming or reordering a column changes nothing and ticking a flag changes the state of
/// every todo standing there.
/// </summary>
/// <remarks>
/// The read and the pick are made to agree. <see cref="Of"/> reads a deferred column as dropped, a
/// terminal one that is not deferred as done, and anything else as open. <see cref="ColumnFor"/> picks
/// done among the terminal columns that are not deferred and dropped among the deferred ones that are not
/// terminal - so a state a write picked always reads back as itself, even where an operator ticked both
/// flags on one column (which reads as dropped, and is never picked).
/// </remarks>
public static class TodoStates
{
    public const string Open = "open";
    public const string Done = "done";
    public const string Dropped = "dropped";

    /// <summary>Every state, in the order a client is told them.</summary>
    public static readonly IReadOnlyList<string> All = [Open, Done, Dropped];

    /// <summary>The state a todo standing in <paramref name="status"/> is in.</summary>
    public static string Of(EfHatchStatus status) =>
        status.IsDeferred ? Dropped : status.IsTerminal ? Done : Open;

    /// <summary>Whether <paramref name="todo"/> stands in a column that reads as done or dropped. A todo whose column is gone reads as open.</summary>
    public static async Task<bool> IsClosedAsync(HatchContext db, EfHatchIssue todo, CancellationToken ct)
    {
        var column = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == todo.StatusId, ct);
        return column is not null && Of(column) != Open;
    }

    /// <summary>Whether <paramref name="state"/> is one of the three, spelt exactly.</summary>
    public static bool IsKnown(string? state) => state is Open or Done or Dropped;

    /// <summary>
    /// The column a todo is put in to be in <paramref name="state"/>: the leftmost of the columns that read as
    /// it, in the order given - the order the board draws them. Null when the board has none.
    /// </summary>
    public static EfHatchStatus? ColumnFor(IEnumerable<EfHatchStatus> orderedStatuses, string state) =>
        orderedStatuses.FirstOrDefault(s => Of(s) == state && (state != Dropped || !s.IsTerminal));

    /// <summary>What a refused write says when the board has no column for the state.</summary>
    public static string NoColumn(string state) => state switch
    {
        Open => "the board has no column a todo can be open in - one that is neither done nor deferred",
        Done => "the board has no done column - one that is terminal and not deferred - to close a todo in",
        _ => "the board has no deferred column to drop a todo into",
    };
}
