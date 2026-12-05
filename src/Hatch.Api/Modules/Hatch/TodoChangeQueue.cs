using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Takes a queue of changes in the order they were sent, hands each to the handler for its kind, and answers each one. Each
/// change is saved on its own: one that is refused, or that fails, leaves every change before it written and does not stop
/// the ones after it.
/// </summary>
/// <remarks>
/// The queue knows no kind. A kind is an <see cref="ITodoChangeKind"/> registered beside the others, found here by the
/// <c>kind</c> a change carries, so adding one changes nothing in how a queue is taken.
/// </remarks>
public sealed class TodoChangeQueue(
    IEnumerable<ITodoChangeKind> handlers, HatchContext db, IServiceProvider services, ILogger<TodoChangeQueue> logger)
{
    /// <summary>What a change that threw is answered with. The change is the sender's to send again, and it was not written.</summary>
    public const string CouldNotBeWritten = "that change could not be written - send it again";

    private readonly Dictionary<string, ITodoChangeKind> kinds = handlers.ToDictionary(h => h.Kind, StringComparer.Ordinal);

    public async Task<IReadOnlyList<TodoChangeResult>> RunAsync(
        IReadOnlyList<TodoChange> changes, ControllerContext context, CancellationToken ct)
    {
        var run = new TodoChangeRun(services, context);
        var results = new List<TodoChangeResult>(changes.Count);

        foreach (var change in changes)
        {
            if (run.IsRepeat(change.Id))
            {
                results.Add(Refused(change, "an earlier change in this request has this id - each change has an id of its own"));
                continue;
            }

            if (change.Kind is null)
            {
                results.Add(Refused(change, "a change needs a kind"));
                continue;
            }

            if (!kinds.TryGetValue(change.Kind, out var kind))
            {
                results.Add(Refused(change, $"there is no kind of change called \"{change.Kind}\" - it is {KindNames()}"));
                continue;
            }

            TodoChangeOutcome outcome;
            try
            {
                outcome = await kind.ApplyAsync(change, run, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogError(e, "The {Kind} change {ChangeId} could not be written", change.Kind, change.Id);
                outcome = TodoChangeOutcome.Refuse(CouldNotBeWritten);
            }
            finally
            {
                // A failed save leaves its rows tracked, and the next change would try to save them again.
                db.ChangeTracker.Clear();
            }

            if (kind.MakesATodo) run.Made(change.Id, outcome.IsWritten ? outcome.Key : null);

            results.Add(outcome.IsWritten
                ? new TodoChangeResult(change.Id, Written, Key: outcome.Key)
                : Refused(change, outcome.Reason!));
        }

        return results;
    }

    private const string Written = "written";
    private const string Refusal = "refused";

    private static TodoChangeResult Refused(TodoChange change, string reason) => new(change.Id, Refusal, Reason: reason);

    private string KindNames() => string.Join(", ", kinds.Keys.Order(StringComparer.Ordinal).Select(k => $"\"{k}\""));
}
