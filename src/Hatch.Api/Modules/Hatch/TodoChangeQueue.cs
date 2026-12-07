using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch.TodoChangeKinds;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Takes a queue of changes in the order they were sent, hands each to the handler for its kind, and answers each one. Each
/// change is saved on its own: one that is refused, or that fails, leaves every change before it written and does not stop
/// the ones after it. A change the same sender has sent before is not written again.
/// </summary>
/// <remarks>
/// <para>The queue knows no kind. A kind is an <see cref="ITodoChangeKind"/> registered beside the others, found here by the
/// <c>kind</c> a change carries, so adding one changes nothing in how a queue is taken.</para>
///
/// <para>A written change leaves a <see cref="EfHatchTodoChange"/>, named by the sender and the change's id, and it is saved in
/// the same transaction as the change itself, so there is never one without the other. A change that held fields back is kept with
/// its answer, so sent again it is answered <c>clash</c> again and not judged a second time. A change that is refused or throws
/// rolls back and leaves no record: sent again, it is judged again. On Postgres a lock named for the sender and the id is
/// held across the read of the record and the write, so two requests that carry one change run one after the other, and the
/// second finds the first's record. The in-memory provider has neither transactions nor locks.</para>
/// </remarks>
public sealed class TodoChangeQueue(
    IEnumerable<ITodoChangeKind> handlers, HatchContext db, IServiceProvider services, IActorDirectory actors, TimeProvider time,
    ILogger<TodoChangeQueue> logger)
{
    /// <summary>What a change that threw is answered with. The change is the sender's to send again, and it was not written.</summary>
    public const string CouldNotBeWritten = "that change could not be written - send it again";

    /// <summary>The first half of the advisory lock's key; the second is a hash of the sender and the change's id.</summary>
    private const int LockClass = 0x746463;

    private readonly Dictionary<string, ITodoChangeKind> kinds = handlers.ToDictionary(h => h.Kind, StringComparer.Ordinal);

    /// <summary>
    /// One answer for each change, in the order sent. Null where nobody is sending: the route lets in nobody it cannot name, so
    /// this is the backstop.
    /// </summary>
    public async Task<IReadOnlyList<TodoChangeResult>?> RunAsync(
        IReadOnlyList<TodoChange> changes, ControllerContext context, CancellationToken ct)
    {
        if (await actors.MeAsync(ct) is not { } sender) return null;

        var run = new TodoChangeRun(services, context);
        await NameEarlierMakesAsync(changes, sender, run, ct);

        // A key may comment on a todo it holds and do nothing else here. Judged before a kind is run, and before the todo
        // is read: the other kinds call single routes that answer a key 404, and a key is told why instead, in the
        // kind's own sentence, so a todo the key does not have is answered the same and nothing leaks.
        var isKey = sender.Kind == ActorKind.Key;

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

            if (isKey && !kind.AcceptsKey)
            {
                results.Add(Refused(change, kind.KeyRefusal(change)));
                continue;
            }

            results.Add(await WriteOnceAsync(change, kind, sender, run, ct));
        }

        return results;
    }

    /// <summary>
    /// Writes one change, or answers that this sender's earlier send of it already did. The kind and its record are one
    /// transaction; a change that is not written leaves nothing behind.
    /// </summary>
    private async Task<TodoChangeResult> WriteOnceAsync(
        TodoChange change, ITodoChangeKind kind, Actor sender, TodoChangeRun run, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        try
        {
            if (db.Database.IsNpgsql())
            {
                // Released with the transaction, committed or not, so a change that fails leaves nothing held.
                var name = $"{sender.Kind}:{sender.Id}:{change.Id}";
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, hashtext({name}))", ct);
            }

            if (await RecordOfAsync(sender, change.Id, ct) is { } earlier) return Repeated(change, kind, earlier, run);

            var (happenedAt, timeProblem) = await TryHappenedAtAsync(change, run, ct);
            if (timeProblem is not null)
            {
                await RollBackAsync(transaction, ct);
                return Refused(change, timeProblem);
            }

            db.HappenedAt = happenedAt;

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

            if (!outcome.IsWritten)
            {
                // A refusal undoes anything the route had written before it refused.
                await RollBackAsync(transaction, ct);
                if (kind.MakesATodo) run.Made(change.Id, null);
                return Refused(change, outcome.Reason!);
            }

            try
            {
                db.TodoChanges.Add(new EfHatchTodoChange
                {
                    SenderKind = sender.Kind,
                    SenderId = sender.Id,
                    ChangeId = change.Id,
                    Kind = change.Kind!,
                    Key = outcome.Key!,
                    ReceivedAt = time.GetUtcNow(),
                    HappenedAt = happenedAt,
                    Answer = outcome.Held is { Count: > 0 } held ? JsonSerializer.Serialize(held, Answers) : outcome.Note?.ToJsonString(),
                });
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException e)
            {
                // The backstop where no lock is taken: another request wrote the record first, so this write is undone and
                // that one stands.
                await RollBackAsync(transaction, ct);
                if (await RecordOfAsync(sender, change.Id, ct) is { } first) return Repeated(change, kind, first, run);

                logger.LogError(e, "The {Kind} change {ChangeId} could not be recorded", change.Kind, change.Id);
                if (kind.MakesATodo) run.Made(change.Id, null);
                return Refused(change, CouldNotBeWritten);
            }

            if (kind.MakesATodo) run.Made(change.Id, outcome.Key);
            if (outcome.Again) return new TodoChangeResult(change.Id, AlreadyWritten, Key: outcome.Key);
            if (outcome.KeptSeconds is { } kept) return new TodoChangeResult(change.Id, Written, Key: outcome.Key, KeptSeconds: kept);
            return outcome.Held is { Count: > 0 } clashed
                ? new TodoChangeResult(change.Id, Clash, Key: outcome.Key, Held: clashed)
                : new TodoChangeResult(change.Id, Written, Key: outcome.Key);
        }
        finally
        {
            // A failed save leaves its rows tracked, and the next change would try to save them again.
            db.ChangeTracker.Clear();
            db.HappenedAt = null;
        }
    }

    /// <summary>
    /// What this change's own <c>happenedAt</c> comes to, clamped: null where it names none or a time at or after the
    /// server's own clock, which covers it already; the time a todo it names was made, where it names an earlier one; and
    /// otherwise the time as given. <c>make</c> and <c>today</c> name no <c>todo</c>, so neither clamps against one. A
    /// sentence, with no time, for a value that is not a time at all, or that names a time on a change whose <c>todo</c> is
    /// not one - a board issue reached by an untimed <c>edit</c> or <c>comment</c> stays as it is.
    /// </summary>
    private async Task<(DateTimeOffset? HappenedAt, string? Problem)> TryHappenedAtAsync(
        TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        if (!change.TryTime("happenedAt", out var named, out var problem)) return (null, problem);
        if (named is not { } at) return (null, null);
        if (at >= time.GetUtcNow()) return (null, null);

        if (change.Has("todo") && change.TryText("todo", out var todoName, out _)
            && run.Resolve(todoName).Key is { } key && IssueKey.TryParse(key, out var projectKey, out var number))
        {
            var todo = await db.Issues.AsNoTracking().WithKey(projectKey, number)
                .Select(i => new { i.Type, i.CreatedAt }).FirstOrDefaultAsync(ct);

            if (todo is not null)
            {
                if (todo.Type != EfHatchIssue.Todo) return (null, ActionOutcome.NoSuchTodo);
                if (at < todo.CreatedAt) at = todo.CreatedAt;
            }
        }

        return (at, null);
    }

    private async Task RollBackAsync(IDbContextTransaction? transaction, CancellationToken ct)
    {
        if (transaction is not null) await transaction.RollbackAsync(ct);
        db.ChangeTracker.Clear();
    }

    private Task<EfHatchTodoChange?> RecordOfAsync(Actor sender, Guid changeId, CancellationToken ct) =>
        db.TodoChanges.AsNoTracking()
            .FirstOrDefaultAsync(c => c.SenderKind == sender.Kind && c.SenderId == sender.Id && c.ChangeId == changeId, ct);

    /// <summary>
    /// The answer to a change that was written before: the key the first answer carried, and where it held fields back, the same
    /// <c>clash</c>, rebuilt from the record. The sender may have lost the first answer, and the change is not judged a second time.
    /// </summary>
    private static TodoChangeResult Repeated(TodoChange change, ITodoChangeKind kind, EfHatchTodoChange earlier, TodoChangeRun run)
    {
        if (kind.MakesATodo && earlier.Kind == kind.Kind) run.Made(change.Id, earlier.Key);
        if (earlier.Answer is { Length: > 0 } answer && answer[0] == '['
            && JsonSerializer.Deserialize<List<HeldField>>(answer, Answers) is { Count: > 0 } held)
        {
            return new TodoChangeResult(change.Id, Clash, Key: earlier.Key, Held: held);
        }

        if (earlier.Kind == TimeTodoChange.Name && earlier.Answer is { Length: > 0 } kept && kept[0] == '{'
            && JsonSerializer.Deserialize<JsonElement>(kept) is { ValueKind: JsonValueKind.Object } note
            && note.TryGetProperty("keptSeconds", out var seconds) && seconds.TryGetInt64(out var keptSeconds))
        {
            return new TodoChangeResult(change.Id, AlreadyWritten, Key: earlier.Key, KeptSeconds: keptSeconds);
        }

        return new TodoChangeResult(change.Id, AlreadyWritten, Key: earlier.Key);
    }

    /// <summary>
    /// Lets a change name a todo that an earlier request made, by the id of the change that made it. Every text in the queue that
    /// reads as an id is looked up at once, among this sender's makes, and handed to the run before the first change is applied.
    /// </summary>
    private async Task NameEarlierMakesAsync(IReadOnlyList<TodoChange> changes, Actor sender, TodoChangeRun run, CancellationToken ct)
    {
        var named = new HashSet<Guid>();
        foreach (var change in changes) CollectIds(change.Body, change.Id, named);
        if (named.Count == 0) return;

        var ids = named.ToList();
        var earlier = await db.TodoChanges.AsNoTracking()
            .Where(c => c.SenderKind == sender.Kind && c.SenderId == sender.Id && c.Kind == MakeTodoChange.Name && ids.Contains(c.ChangeId))
            .Select(c => new { c.ChangeId, c.Key })
            .ToListAsync(ct);

        foreach (var make in earlier) run.Known(make.ChangeId, make.Key);
    }

    /// <summary>Every text in a change's body that reads as an id and is not the change's own.</summary>
    private static void CollectIds(JsonElement element, Guid own, HashSet<Guid> into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                if (Guid.TryParse(element.GetString(), out var id) && id != own) into.Add(id);
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) CollectIds(property.Value, own, into);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CollectIds(item, own, into);
                break;
        }
    }

    private const string Written = "written";
    private const string AlreadyWritten = "already_written";
    private const string Clash = "clash";

    /// <summary>The held fields as they are kept on the record, the way they are sent. Internal so a <c>pick</c> may read them.</summary>
    internal static readonly JsonSerializerOptions Answers = new(JsonSerializerDefaults.Web);
    private const string Refusal = "refused";

    /// <summary>What a key is told for any change but a comment.</summary>
    internal const string KeyMayOnlyComment = "a key may only comment on a todo it has";

    private static TodoChangeResult Refused(TodoChange change, string reason) => new(change.Id, Refusal, Reason: reason);

    private string KindNames() => string.Join(", ", kinds.Keys.Order(StringComparer.Ordinal).Select(k => $"\"{k}\""));
}
