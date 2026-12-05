namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One kind of change a queue can carry: a handler for the <see cref="Kind"/> it names. A new kind is a new class
/// registered beside the others, and the queue does not change to take it.
/// </summary>
/// <remarks>
/// A kind writes through the route that already makes that write, never beside it, so what it refuses and what it logs
/// cannot drift from the route's. It answers with a <see cref="TodoChangeOutcome"/> and does not throw for a change it
/// refuses; the queue answers one that does throw as a change that could not be written, and goes on to the next.
/// </remarks>
public interface ITodoChangeKind
{
    /// <summary>The <c>kind</c> a change carries to be handled here.</summary>
    string Kind { get; }

    /// <summary>
    /// True for a kind that makes a todo, so a later change from the same sender, in this request or a later one, may name the todo by the id of the change that
    /// made it. Its written outcome carries the new todo's key.
    /// </summary>
    bool MakesATodo => false;

    Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct);
}
