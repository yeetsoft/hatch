using Hatch.Api.Common;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One change a pass asks of the notebook: <c>open</c>, <c>update</c> or <c>close</c>.</summary>
/// <param name="Op">The kind, in lower case.</param>
/// <param name="Id">The thread, for <c>update</c> and <c>close</c>.</param>
/// <param name="Ticket">A board ticket's key, for <c>open</c>. Exactly one of this and <paramref name="Thing"/>.</param>
/// <param name="Thing">A free-standing thing, for <c>open</c>.</param>
public record PartOp(
    string Op, long? Id = null, string? Ticket = null, string? Thing = null,
    string? Watching = null, string? Expects = null, DateTimeOffset? LookAt = null);

/// <summary>
/// The part's notebook, and the rules that keep it small and a person's word
/// final. A pass's changes are applied whole or not at all: one that breaks a
/// rule is refused with a sentence and stages nothing.
/// </summary>
/// <remarks>
/// <para>Nothing here saves. A refusal leaves the context as it found it; a
/// pass that is let through is staged for the caller to save with whatever else
/// it writes.</para>
/// <para>Reads tickets with <c>BoardsOnly()</c> on the context's own filters
/// and no <c>IgnoreQueryFilters()</c>: the notebook is the unbounded caller's,
/// and the routes that reach it say so.</para>
/// </remarks>
public sealed class PartNotebook(HatchContext db)
{
    public const int MaxOpenThreads = 30;
    public const int MaxDaysAhead = 14;

    /// <summary>How long a deleted free-standing thing keeps the part from opening it again.</summary>
    public static readonly TimeSpan ThingBlock = TimeSpan.FromDays(14);

    public const string OpenOp = "open";
    public const string UpdateOp = "update";
    public const string CloseOp = "close";

    /// <summary>The sentence a time out of bounds is refused with, for a pass and for a person alike.</summary>
    public static string? LookAtRefusal(DateTimeOffset lookAt, DateTimeOffset now) =>
        lookAt <= now ? "lookAt must be after now"
        : lookAt > now.AddDays(MaxDaysAhead) ? $"lookAt must be within {MaxDaysAhead} days"
        : null;

    /// <summary>
    /// The threads still open, the soonest to look at first, with their tickets:
    /// the rows, and each as a pass is given it. A pass's text and what is kept
    /// of the notebook after its answer are both read here.
    /// </summary>
    public static async Task<(List<EfHatchPartThread> Threads, List<PartNote> Notes)> ReadOpenAsync(
        HatchContext db, long partId, CancellationToken ct)
    {
        var threads = await db.PartThreads.AsNoTracking()
            .Include(t => t.Issue).ThenInclude(i => i!.Project)
            .Where(t => t.PartId == partId && t.ClosedAt == null && t.DeletedAt == null)
            .OrderBy(t => t.LookAt).ThenBy(t => t.Id)
            .ToListAsync(ct);

        var notes = threads
            .Select(t => new PartNote(
                t.Id,
                t.Issue is { Project: { } p } issue ? IssueKey.Format(p.Key, issue.Number) : t.Thing ?? "",
                t.Watching, t.Expects, t.LookAt, t.CorrectedAt is not null))
            .ToList();

        return (threads, notes);
    }

    /// <summary>
    /// Applies <paramref name="ops"/> in order. Returns a sentence saying why not, or
    /// null once they are staged.
    /// </summary>
    public async Task<string?> ApplyAsync(EfHatchPart part, IReadOnlyList<PartOp> ops, DateTimeOffset now, CancellationToken ct = default)
    {
        if (ops.Count == 0) return null;

        var threads = await db.PartThreads.Where(t => t.PartId == part.Id).ToListAsync(ct);
        var byId = threads.ToDictionary(t => t.Id);

        // What each thread would read as once the set is through. Nothing on an
        // entity changes until every operation has passed, so a refusal stages nothing.
        var state = threads.ToDictionary(t => t.Id, t => new Sim(t));
        var opened = new List<EfHatchPartThread>();
        var openKeys = threads.Where(t => t.ClosedAt is null && t.DeletedAt is null)
            .Select(KeyOf).ToHashSet(StringComparer.Ordinal);

        foreach (var op in ops)
        {
            switch (op.Op)
            {
                case OpenOp:
                {
                    var refusal = await OpenAsync(part, op, threads, openKeys, opened, now, ct);
                    if (refusal is not null) return refusal;
                    break;
                }
                case UpdateOp:
                {
                    var refusal = Update(op, byId, state, now);
                    if (refusal is not null) return refusal;
                    break;
                }
                case CloseOp:
                {
                    if (op.Id is not { } id || !byId.ContainsKey(id)) return $"there is no thread {op.Id}";
                    var sim = state[id];
                    if (sim.Dropped || sim.Closed) break;
                    sim.Closed = true;
                    openKeys.Remove(KeyOf(byId[id]));
                    break;
                }
                default:
                    return $"'{op.Op}' is not an operation: use open, update or close";
            }
        }

        var open = state.Values.Count(s => !s.Dropped && !s.Closed) + opened.Count;
        if (open > MaxOpenThreads)
            return $"the notebook holds at most {MaxOpenThreads} open threads: close one before opening another";

        foreach (var (id, sim) in state)
        {
            var row = byId[id];
            if (sim.Dropped) continue;

            if (sim.Watching != row.Watching || sim.Expects != row.Expects || sim.LookAt != row.LookAt)
            {
                row.Watching = sim.Watching;
                row.Expects = sim.Expects;
                row.LookAt = sim.LookAt;
                row.UpdatedAt = now;
            }

            if (sim.Closed && row.ClosedAt is null)
            {
                row.ClosedAt = now;
                row.UpdatedAt = now;
            }
        }

        db.PartThreads.AddRange(opened);
        return null;
    }

    private async Task<string?> OpenAsync(
        EfHatchPart part, PartOp op, List<EfHatchPartThread> threads, HashSet<string> openKeys, List<EfHatchPartThread> opened,
        DateTimeOffset now, CancellationToken ct)
    {
        var ticket = op.Ticket?.Trim();
        var thing = op.Thing?.Trim();
        var hasTicket = !string.IsNullOrEmpty(ticket);
        var hasThing = !string.IsNullOrEmpty(thing);

        if (hasTicket == hasThing) return "open names exactly one of a ticket and a thing";

        var watching = op.Watching?.Trim();
        var expects = op.Expects?.Trim();
        if (string.IsNullOrEmpty(watching) || string.IsNullOrEmpty(expects)) return "open needs both what it is watching and what it expects";
        if (watching.Length > EfHatchPartThread.MaxWatchingLength) return $"watching is at most {EfHatchPartThread.MaxWatchingLength} characters";
        if (expects.Length > EfHatchPartThread.MaxExpectsLength) return $"expects is at most {EfHatchPartThread.MaxExpectsLength} characters";

        if (op.LookAt is not { } lookAt) return "open needs a lookAt";
        if (LookAtRefusal(lookAt, now) is { } late) return late;

        var row = new EfHatchPartThread
        {
            PartId = part.Id, Watching = watching, Expects = expects,
            LookAt = lookAt, CreatedAt = now, UpdatedAt = now,
        };

        string key;
        if (hasTicket)
        {
            if (!IssueKey.TryParse(ticket, out var projectKey, out var number)) return $"'{ticket}' is not a ticket key";

            var issueId = await db.Issues.BoardsOnly().WithKey(projectKey, number).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
            if (issueId is not { } id) return $"there is no ticket {ticket} on the board";

            var deletedAt = threads.Where(t => t.IssueId == id && t.DeletedAt is not null).Select(t => t.DeletedAt).Max();
            if (deletedAt is { } gone
                && !await db.IssueEvents.AnyAsync(e => e.IssueId == id && e.Kind == EfHatchIssueEvent.StatusChanged && e.At > gone, ct))
                return $"a person deleted the thread on {ticket}: it is not opened again until {ticket} changes status";

            row.IssueId = id;
            key = $"i:{id}";
        }
        else
        {
            if (thing!.Length > EfHatchPartThread.MaxThingLength) return $"thing is at most {EfHatchPartThread.MaxThingLength} characters";

            var blockedSince = now - ThingBlock;
            if (threads.Any(t => t.DeletedAt is { } d && d > blockedSince
                    && string.Equals(t.Thing, thing, StringComparison.OrdinalIgnoreCase)))
                return $"a person deleted the thread on '{thing}' within the last {ThingBlock.Days} days: it is not opened again yet";

            row.Thing = thing;
            key = "t:" + thing.ToLowerInvariant();
        }

        if (!openKeys.Add(key)) return hasTicket ? $"{ticket} is already in the notebook: update it" : $"'{thing}' is already in the notebook: update it";

        opened.Add(row);
        return null;
    }

    private static string? Update(PartOp op, Dictionary<long, EfHatchPartThread> byId, Dictionary<long, Sim> state, DateTimeOffset now)
    {
        if (op.Id is not { } id || !byId.TryGetValue(id, out var row)) return $"there is no thread {op.Id}";

        // A person may delete or the part may close one mid-pass: not a refusal.
        var sim = state[id];
        if (sim.Dropped || sim.Closed) return null;

        var watching = op.Watching?.Trim();
        var expects = op.Expects?.Trim();
        if (watching is not null && watching.Length == 0) return "watching cannot be empty";
        if (expects is not null && expects.Length == 0) return "expects cannot be empty";
        if (watching?.Length > EfHatchPartThread.MaxWatchingLength) return $"watching is at most {EfHatchPartThread.MaxWatchingLength} characters";
        if (expects?.Length > EfHatchPartThread.MaxExpectsLength) return $"expects is at most {EfHatchPartThread.MaxExpectsLength} characters";

        if (row.CorrectedAt is not null
            && ((watching is not null && watching != sim.Watching) || (expects is not null && expects != sim.Expects)))
            return $"a person corrected thread {id}: its words stand, and only lookAt or close may change";

        if (op.LookAt is { } lookAt)
        {
            if (LookAtRefusal(lookAt, now) is { } refusal) return refusal;
            sim.LookAt = lookAt;
        }

        if (watching is not null) sim.Watching = watching;
        if (expects is not null) sim.Expects = expects;
        return null;
    }

    private static string KeyOf(EfHatchPartThread t) =>
        t.IssueId is { } id ? $"i:{id}" : "t:" + t.Thing!.ToLowerInvariant();

    private sealed class Sim(EfHatchPartThread row)
    {
        public string Watching = row.Watching;
        public string Expects = row.Expects;
        public DateTimeOffset LookAt = row.LookAt;
        public bool Closed = row.ClosedAt is not null;
        public bool Dropped = row.DeletedAt is not null;
    }
}
