using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a name came to: the key of the todo it names, or a sentence for why it names none.</summary>
public readonly record struct TodoName(string? Key, string? Refusal);

/// <summary>
/// What one request's queue knows while it runs: which ids it has seen, which todos its changes have made, and how to build the
/// controllers whose routes the kinds write through. One per request, and gone with it.
/// </summary>
public sealed class TodoChangeRun(IServiceProvider services, ControllerContext context)
{
    /// <summary>The change id of each make so far, to the key it wrote, or to nothing where the making was refused.</summary>
    private readonly Dictionary<Guid, string?> made = [];

    private readonly HashSet<Guid> seen = [];

    /// <summary>Notes an id, and says whether an earlier change in this request already used it.</summary>
    internal bool IsRepeat(Guid id) => !seen.Add(id);

    /// <summary>Notes what a change that makes a todo came to, so a later change may name it.</summary>
    internal void Made(Guid id, string? key) => made.TryAdd(id, key);

    /// <summary>
    /// Notes a todo this sender's change made in an earlier request, so a later change may name it by that change's id. A make in
    /// this request whose id has a record is a repeat and carries the same key, so the two never clash.
    /// </summary>
    internal void Known(Guid id, string key) => made.TryAdd(id, key);

    /// <summary>
    /// What a name for a todo came to. A key is passed on as typed, and the route it reaches says what it says of one that is not
    /// there. An id is the id of a change of the sender's that made a todo, in this request or an earlier one: its key, or the
    /// sentence that it was never made.
    /// </summary>
    public TodoName Resolve(string? name)
    {
        var typed = name?.Trim();
        if (string.IsNullOrEmpty(typed)) return new(null, "a todo is named by its key, or by the id of the change that made it");

        if (!Guid.TryParse(typed, out var id)) return new(typed, null);

        if (!made.TryGetValue(id, out var key)) return new(null, "no change of yours that makes a todo has that id");
        return key is null ? new(null, "that todo was never made") : new(key, null);
    }

    /// <summary>
    /// A controller as <see cref="ListsController.GetTodos"/> builds an <see cref="IssuesController"/>: from the services of the
    /// request and with the context of the request that is being answered, so that the caller, the scope and the lists the caller is
    /// let through to are the single route's own.
    /// </summary>
    public T Controller<T>() where T : ControllerBase
    {
        var controller = ActivatorUtilities.CreateInstance<T>(services);
        controller.ControllerContext = context;
        return controller;
    }

    /// <summary>The first half of the advisory lock a todo is judged under; the second is a hash of its key. Not the queue's own class.</summary>
    private const int TodoLockClass = 0x74646f;

    /// <summary>
    /// Holds a todo for the rest of the change's transaction, so two changes that check one field of it are judged one after the
    /// other. Taken after the lock on the change's own id and never before it, so two locks cannot be taken in opposite orders.
    /// Where there are no locks, as in memory, nothing is held.
    /// </summary>
    internal async Task LockTodoAsync(string canonicalKey, CancellationToken ct)
    {
        var db = Service<HatchContext>();
        if (!db.Database.IsNpgsql()) return;

        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({TodoLockClass}, hashtext({canonicalKey}))", ct);
    }

    /// <summary>A service of the request, for the kind that has to read before it writes.</summary>
    public T Service<T>() where T : notnull => services.GetRequiredService<T>();
}
