using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a press or an undo came to. Only <see cref="Done"/> and <see cref="Declined"/> changed anything.</summary>
public enum PartPressCase
{
    /// <summary>The action was done, or put back, as the person.</summary>
    Done,

    /// <summary>The person said no. The same kind is not proposed on the ticket while it stays in the column it was in.</summary>
    Declined,

    /// <summary>There is no such proposal.</summary>
    NotFound,

    /// <summary>The person may not do it. The proposal is left as it was.</summary>
    NotAllowed,

    /// <summary>A rule of the write itself refused it, as it refuses a person there. Nothing was done, and the proposal is left open.</summary>
    Refused,

    /// <summary>The proposal had already ended, or somebody else got there first. Nothing was done.</summary>
    NotOpen,

    /// <summary>The ticket changed since it was proposed, so nothing was done and the proposal ended as <see cref="EfHatchPartProposal.Stale"/>.</summary>
    Stale,
}

/// <param name="Case">Which way it went.</param>
/// <param name="Why">A sentence saying why nothing was done, or null where something was.</param>
/// <param name="Proposal">The proposal as it stands, with its ticket loaded, or null where there is none.</param>
public sealed record PartPressResult(PartPressCase Case, string? Why, EfHatchPartProposal? Proposal);

/// <summary>
/// The rules a part's proposal lives by, in one place so the routes stay thin: what a pass's proposals become,
/// what a press does, and when an open one ends. Nothing here knows Slack or a page.
/// </summary>
/// <remarks>
/// <para>A proposal ends in one stored state, and the only way out of <see cref="EfHatchPartProposal.Open"/> is one
/// conditional <c>UPDATE ... WHERE State = 'open'</c>, so two presses do it once: the second finds nothing to
/// claim. The claim and the action's own change are saved in one transaction.</para>
/// <para>A ticket is read past the query filters, as <see cref="QuestionPresses"/> reads one: who may act on it is
/// decided here, for the person named, by <see cref="PartAction.MayAsync"/>. The routes that reach this are the
/// unbounded caller's.</para>
/// </remarks>
public sealed class PartProposals(
    HatchContext db, ChatLinkRoster roster, IOptions<AuthOptions> auth, TimeProvider time, IssueMoves moves,
    IActorDirectory actors, ChatOutbox? chatOutbox = null, ChatLinks? links = null, IAuthService? keys = null,
    RunnerStateLog? stateLog = null, FindingBugFiler? filer = null)
{
    /// <summary>The most open proposals one person is given.</summary>
    public const int MostOpenPerPerson = 3;

    public const string Do = "do";
    public const string No = "no";

    /// <summary>The rows of a query that ended in the last <paramref name="days"/> days, by this clock.</summary>
    public IQueryable<EfHatchPartProposal> EndedSince(IQueryable<EfHatchPartProposal> query, int days)
    {
        var cutoff = time.GetUtcNow().AddDays(-days);
        return query.Where(p => p.EndedAt >= cutoff);
    }

    private PartActionHost Host => new(db, roster, auth, moves, actors, chatOutbox, links, keys, stateLog, filer, time);

    /// <summary>
    /// Turns the proposals of a pass that has just ended into rows, in the caller's transaction, and saves them.
    /// Returns a sentence naming those it dropped, or null where it dropped none.
    /// </summary>
    /// <remarks>
    /// By the kind's level: <c>say</c> stores nothing, <c>propose</c> stores an open proposal, and <c>do-and-report</c>
    /// and <c>do</c> do it now as <see cref="PartActions.ActorFor"/> the admin who set the level - but only where that
    /// admin may still do it and no rule of the write refuses it, else a proposal is stored. A proposal is dropped where
    /// its ticket is not there, is already as asked, is one the kind may not be proposed on, is already proposed, was
    /// answered no in the column it is still in, or where its person has <see cref="MostOpenPerPerson"/> open already.
    /// </remarks>
    public async Task<string?> PlanAsync(
        long passId, IReadOnlyList<PartProposal> proposed, DateTimeOffset now, CancellationToken ct)
    {
        if (proposed.Count == 0) return null;

        var levels = await db.PartLevels.AsNoTracking().ToDictionaryAsync(l => l.Kind, ct);
        // What each proposal is about, by the subject as it was named and the arguments it came with: a finding with
        // no project is filed where the arguments say.
        var targets = new Dictionary<(string Subject, string Args), PartTarget?>();
        foreach (var item in proposed)
        {
            var asked = (item.Ticket, item.With?.GetRawText() ?? "{}");
            if (!targets.ContainsKey(asked)) targets[asked] = await PartSubjects.ResolveAsync(Host, asked.Item1, asked.Item2, ct);
        }

        var projects = targets.Values.Where(t => t?.ProjectId is not null).Select(t => t!.ProjectId!.Value).Distinct().ToList();
        var (owners, names) = await StuckOwnerMessages.LiveOwnersAsync(db, roster, projects, ct);

        var open = await db.PartProposals.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.State == EfHatchPartProposal.Open)
            .Select(p => new { p.IssueId, p.Subject, p.Kind, p.ForPersonId })
            .ToListAsync(ct);
        var held = open.GroupBy(p => p.ForPersonId).ToDictionary(g => g.Key ?? Guid.Empty, g => g.Count());

        var dropped = new List<string>();
        var added = new List<EfHatchPartProposal>();
        foreach (var item in proposed)
        {
            var label = $"{item.Kind} on {item.Ticket}";
            var action = PartActions.Find(item.Kind);
            var level = levels.TryGetValue(item.Kind, out var set) ? set.Level : EfHatchPartLevel.Propose;
            if (action is null || level == EfHatchPartLevel.Say) continue;

            var args = item.With?.GetRawText() ?? "{}";
            if (targets[(item.Ticket, args)] is not { } target)
            {
                dropped.Add($"{label}: there is no such {SubjectWord(item.Ticket)}");
                continue;
            }

            if (await action.AlreadySoAsync(Host, target, args, ct))
            {
                dropped.Add($"{label}: {AlreadyAsAsked(target)}");
                continue;
            }

            if (await action.ProposableAsync(Host, target, args, ct) is { } no)
            {
                dropped.Add($"{label}: {no}");
                continue;
            }

            // A ticket is told apart by its id, and anything else by the subject as it was named.
            var issueId = target.Issue?.Id;
            var subject = target.Issue is null ? target.Subject : null;
            bool Same(long? otherIssue, string? otherSubject, string otherKind) =>
                otherKind == item.Kind && otherIssue == issueId && otherSubject == subject;

            if (open.Any(p => Same(p.IssueId, p.Subject, p.Kind)) || added.Any(p => Same(p.IssueId, p.Subject, p.Kind)))
            {
                dropped.Add($"{label}: already proposed");
                continue;
            }

            // A person's no is remembered for as long as what it was about stays as it was: the ticket's column, or for
            // a subject with no column, what the proposal read of it.
            var basis = await action.BasisAsync(Host, target, ct);
            var statusAtProposal = target.Issue?.StatusId ?? 0;
            var said = await db.PartProposals.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.Kind == item.Kind && p.IssueId == issueId && p.Subject == subject
                    && p.StatusIdAtProposal == statusAtProposal
                    && (p.State == EfHatchPartProposal.Declined || p.State == EfHatchPartProposal.Undone))
                .Select(p => p.Basis).ToListAsync(ct);
            if (said.Any(b => target.Issue is not null || b == basis))
            {
                dropped.Add($"{label}: a person said no while it was " + (target.Issue is not null ? "in this column" : "as it is"));
                continue;
            }

            var row = new EfHatchPartProposal
            {
                PassId = passId, Kind = item.Kind, IssueId = issueId, Subject = subject, Reason = item.Reason, CreatedAt = now,
                StatusIdAtProposal = statusAtProposal, Args = args, Basis = basis,
            };

            // A move saves itself, so an action that moves lands just before its proposal's row is added below; the
            // pass's own transaction holds the two together. One a rule refuses is proposed to a person instead.
            if (level is EfHatchPartLevel.DoAndReport or EfHatchPartLevel.Do && action.Undoable
                && levels[item.Kind].SetById is { } admin && await action.MayAsync(Host, admin, target, ct)
                && await action.DoAsync(Host, target, args, admin, PartActions.ActorFor(levels[item.Kind].SetBy), now, ct) is null)
            {
                row.State = EfHatchPartProposal.DoneAlone;
                row.ActedAtLevel = level;
                row.EndedAt = now;
                row.EndedBy = levels[item.Kind].SetBy;
                row.ActedForId = admin;
                added.Add(row);
                continue;
            }

            // Its person is the project's only live owner; where there is not exactly one, whoever may do it.
            var person = target.ProjectId is { } owned && owners.GetValueOrDefault(owned) is { Count: 1 } only ? only[0] : (Guid?)null;
            if (person is { } chosen && !await action.SeesAsync(Host, chosen, target, ct))
            {
                dropped.Add($"{label}: {names.GetValueOrDefault(chosen, "the owner")} cannot see the project");
                continue;
            }

            var count = held.GetValueOrDefault(person ?? Guid.Empty);
            if (count >= MostOpenPerPerson)
            {
                var whose = person is { } id ? names.GetValueOrDefault(id, "the owner") : "nobody in particular";
                dropped.Add($"{label}: {whose} already has {MostOpenPerPerson} open proposals");
                continue;
            }

            held[person ?? Guid.Empty] = count + 1;
            row.ForPersonId = person;
            added.Add(row);
        }

        if (added.Count > 0)
        {
            db.PartProposals.AddRange(added);
            await db.SaveChangesAsync(ct);
        }

        return dropped.Count == 0 ? null : "dropped: " + string.Join("; ", dropped);
    }

    /// <summary>
    /// A person's answer: <see cref="Do"/> does it as them, <see cref="No"/> ends it for as long as the ticket stays in
    /// its column. Nothing changes where the person may not do it, or the ticket is no longer as it was.
    /// </summary>
    public async Task<PartPressResult> PressAsync(long id, Guid personId, string personName, string choice, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        // A kind that does its work before the claim holds no transaction: its write holds its own connection and saves
        // more than once, which a transaction here could not carry. Every other press reads and writes in one.
        var early = choice == Do && await ReadAsync(id, ct) is { } first && PartActions.Find(first.Kind) is { DoesBeforeClaim: true };
        await using var transaction = early ? null : await BeginAsync(ct);

        var row = await ReadAsync(id, ct);
        if (row is null) return new(PartPressCase.NotFound, "there is no such proposal", null);
        if (row.State != EfHatchPartProposal.Open) return new(PartPressCase.NotOpen, Said(row), row);

        var action = PartActions.Find(row.Kind);
        if (action is null || await TrackedAsync(row, ct) is not { } target) return new(PartPressCase.NotFound, "there is no such action", row);

        if (!await action.MayAsync(Host, personId, target, ct)) return new(PartPressCase.NotAllowed, NotAllowed(action), row);

        if (choice == No)
        {
            return await ClaimAsync(row, EfHatchPartProposal.Open, EfHatchPartProposal.Declined, personId, personName, null, now, ct)
                ? await Done(transaction, PartPressCase.Declined, id, ct)
                : new(PartPressCase.NotOpen, Said(await ReadAsync(id, ct)), await ReadAsync(id, ct));
        }

        var unfit = await action.AlreadySoAsync(Host, target, row.Args, ct) ? AlreadyAsAsked(target)
            : target.Issue is { } moved && moved.StatusId != row.StatusIdAtProposal ? "the ticket has moved to another column since it was proposed"
            : await action.StillFitsAsync(Host, target, row.Args, row.Basis, ct);
        if (unfit is not null)
        {
            // The end is kept, and committed, though the press did nothing. Where the claim fails, a press that
            // read the proposal while it was open has lost to one that ended it since: the ticket is as asked
            // because that press asked it, so this one answers as any second press does.
            if (!await ClaimAsync(row, EfHatchPartProposal.Open, EfHatchPartProposal.Stale, null, PartActions.ActorPrefix, unfit, now, ct))
                return new(PartPressCase.NotOpen, Said(await ReadAsync(id, ct)), await ReadAsync(id, ct));

            if (transaction is not null) await transaction.CommitAsync(ct);
            return new(PartPressCase.Stale, $"nothing was done: {unfit}", await ReadAsync(id, ct));
        }

        if (early)
        {
            // Done first, then claimed: where the claim is lost, the other press has the proposal and the one bug stays.
            if (await action.DoAsync(Host, target, row.Args, personId, personName, now, ct) is { } refused)
                return new(PartPressCase.Refused, $"nothing was done: {refused}", await ReadAsync(id, ct));

            if (!await ClaimAsync(row, EfHatchPartProposal.Open, EfHatchPartProposal.Pressed, personId, personName, null, now, ct))
            {
                var ended = await ReadAsync(id, ct);
                return new(PartPressCase.NotOpen, $"{Said(ended)}. What this press did before then stays, and is done once.", ended);
            }

            await db.SaveChangesAsync(ct);
            return await Done(null, PartPressCase.Done, id, ct);
        }

        // The second press waits on this row's lock, then finds it no longer open.
        if (!await ClaimAsync(row, EfHatchPartProposal.Open, EfHatchPartProposal.Pressed, personId, personName, null, now, ct))
            return new(PartPressCase.NotOpen, Said(await ReadAsync(id, ct)), await ReadAsync(id, ct));

        if (await action.DoAsync(Host, target, row.Args, personId, personName, now, ct) is { } refusal)
        {
            await GiveBackAsync(transaction, row, EfHatchPartProposal.Pressed, now, ct);
            return new(PartPressCase.Refused, $"nothing was done: {refusal}", await ReadAsync(id, ct));
        }

        await db.SaveChangesAsync(ct);
        return await Done(transaction, PartPressCase.Done, id, ct);
    }

    /// <summary>Puts back what the part did alone, as the person, where the ticket is still as the part left it.</summary>
    public async Task<PartPressResult> UndoAsync(long id, Guid personId, string personName, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await using var transaction = await BeginAsync(ct);

        var row = await ReadAsync(id, ct);
        if (row is null) return new(PartPressCase.NotFound, "there is no such proposal", null);
        if (row.State != EfHatchPartProposal.DoneAlone) return new(PartPressCase.NotOpen, Said(row) ?? "the part did not do this alone", row);

        var action = PartActions.Find(row.Kind);
        if (action is null || await TrackedAsync(row, ct) is not { } target) return new(PartPressCase.NotFound, "there is no such action", row);
        if (!action.Undoable) return new(PartPressCase.NotOpen, "it cannot be undone", row);

        if (!await action.MayAsync(Host, personId, target, ct)) return new(PartPressCase.NotAllowed, NotAllowed(action), row);

        if (!await ClaimAsync(row, EfHatchPartProposal.DoneAlone, EfHatchPartProposal.Undone, personId, personName, null, now, ct))
            return new(PartPressCase.NotOpen, Said(await ReadAsync(id, ct)), await ReadAsync(id, ct));

        if (await action.UndoAsync(Host, target, row.Args, row.Basis, personName, now, ct) is { } why)
        {
            await GiveBackAsync(transaction, row, EfHatchPartProposal.Undone, now, ct);
            return new(PartPressCase.Stale, $"nothing was done: {why}", row);
        }

        await db.SaveChangesAsync(ct);
        return await Done(transaction, PartPressCase.Done, id, ct);
    }

    /// <summary>
    /// Undoes a claim whose action then changed nothing: the claim goes with the transaction; with none (the
    /// in-memory provider) it is given back by hand. <paramref name="row"/> is as it was read before the claim.
    /// </summary>
    private async Task GiveBackAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction, EfHatchPartProposal row, string claimed,
        DateTimeOffset now, CancellationToken ct)
    {
        if (transaction is not null) await transaction.RollbackAsync(ct);
        else if (row.State == EfHatchPartProposal.Open)
            await ClaimAsync(row, claimed, row.State, row.ActedForId, null, null, null, ct);
        else await ClaimAsync(row, claimed, row.State, row.ActedForId, row.EndedBy, row.EndedWhy, row.EndedAt ?? now, ct);
    }

    /// <summary>
    /// Ends the open proposals that are three days old, or whose ticket already is as asked. Run in the part's own
    /// look, so a part that is off keeps its proposals; a press still checks that it fits.
    /// </summary>
    public async Task ExpireAsync(DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.PartProposals.IgnoreQueryFilters().AsNoTracking().Include(p => p.Issue).ThenInclude(i => i!.Project)
            .Where(p => p.State == EfHatchPartProposal.Open).ToListAsync(ct);

        foreach (var row in rows)
        {
            string? why = null;
            var to = EfHatchPartProposal.Expired;
            if (row.CreatedAt + EfHatchPartProposal.Lifetime <= now)
            {
                why = "three days passed with no answer";
            }
            else if (PartActions.Find(row.Kind) is { } action && await TrackedAsync(row, ct) is { } target
                && await action.AlreadySoAsync(Host, target, row.Args, ct))
            {
                (why, to) = (AlreadyAsAsked(target), EfHatchPartProposal.Stale);
            }

            if (why is not null) await ClaimAsync(row, EfHatchPartProposal.Open, to, null, PartActions.ActorPrefix, why, now, ct);
        }
    }

    /// <summary>The proposal as a route gives it. The row's ticket and its project are loaded.</summary>
    public static PartProposalDto Map(EfHatchPartProposal row)
    {
        var action = PartActions.Find(row.Kind);

        // A row with no ticket is told by what its basis kept, so a list of them reads no more rows.
        var key = row.Issue is { Project: { } project } ? IssueKey.Format(project.Key, row.Issue.Number) : null;
        var title = row.Issue?.Title ?? "";

        return new PartProposalDto(
            row.Id, row.Kind, action?.Words ?? row.Kind, key, title,
            action?.Sentence(key ?? row.Subject ?? "", title, row.Args, row.Basis) ?? row.Kind, row.Reason, row.ForPersonId, row.State, row.CreatedAt,
            row.State == EfHatchPartProposal.Open ? row.CreatedAt + EfHatchPartProposal.Lifetime : null,
            row.EndedAt, row.EndedBy, row.EndedWhy);
    }

    /// <summary>The proposal's ticket, tracked so an action can change it, past the query filters.</summary>
    private Task<PartTarget?> TrackedAsync(EfHatchPartProposal row, CancellationToken ct) =>
        SubjectOf(row) is { } subject ? PartSubjects.ResolveAsync(Host, subject, row.Args, ct) : Task.FromResult<PartTarget?>(null);

    /// <summary>What a row is about, as the answer named it: its ticket's key, or the subject it keeps. The row's ticket and project are loaded.</summary>
    internal static string? SubjectOf(EfHatchPartProposal row) =>
        row.Issue is { Project: { } project } issue ? IssueKey.Format(project.Key, issue.Number) : row.Subject;

    /// <summary>What a proposal's subject is, for a sentence saying there is none.</summary>
    private static string SubjectWord(string subject) =>
        PartSubjects.TryProject(subject, out _) ? "project"
        : PartSubjects.TryFinding(subject, out _) ? "finding"
        : PartSubjects.TryRunner(subject, out _, out _) ? "runner session"
        : "ticket";

    private static string AlreadyAsAsked(PartTarget target) => target.Issue is null ? "it already is as asked" : "the ticket already is as asked";

    private static string NotAllowed(PartAction action) => $"you may not do this: \"{action.Words}\" takes {action.Right}";

    private Task<EfHatchPartProposal?> ReadAsync(long id, CancellationToken ct) =>
        db.PartProposals.IgnoreQueryFilters().AsNoTracking()
            .Include(p => p.Issue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> BeginAsync(CancellationToken ct) =>
        db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

    private async Task<PartPressResult> Done(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction, PartPressCase which, long id, CancellationToken ct)
    {
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(which, null, await ReadAsync(id, ct));
    }

    /// <summary>What an ended proposal says of itself, for a second press.</summary>
    private static string? Said(EfHatchPartProposal? row) => row switch
    {
        null => null,
        { State: EfHatchPartProposal.Open } => null,
        { State: EfHatchPartProposal.DoneAlone } => "the part did this itself, so there is nothing to press",
        _ => $"nothing was done: it is {row.State}"
            + (row.EndedBy is { Length: > 0 } by ? $" ({by}" + (row.EndedWhy is { Length: > 0 } w ? $", {w})" : ")") : ""),
    };

    /// <summary>
    /// Moves a proposal out of <paramref name="from"/> where it still is there: true for the one call that did it.
    /// The condition is part of the <c>UPDATE</c>, so two callers cannot both win.
    /// </summary>
    private async Task<bool> ClaimAsync(
        EfHatchPartProposal row, string from, string to, Guid? by, string? name, string? why, DateTimeOffset? now, CancellationToken ct)
    {
        var id = row.Id;
        if (db.Database.IsRelational())
        {
            return await db.PartProposals.IgnoreQueryFilters().Where(p => p.Id == id && p.State == from)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.State, to)
                    .SetProperty(p => p.EndedAt, now)
                    .SetProperty(p => p.EndedBy, name)
                    .SetProperty(p => p.EndedWhy, why)
                    .SetProperty(p => p.ActedForId, p => by ?? p.ActedForId), ct) == 1;
        }

        // The in-memory provider refuses ExecuteUpdate, and has no second writer to race.
        var held = await db.PartProposals.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id && p.State == from, ct);
        if (held is null) return false;

        (held.State, held.EndedAt, held.EndedBy, held.EndedWhy, held.ActedForId) = (to, now, name, why, by ?? held.ActedForId);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
