using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's only owner is told, in a direct message, of each ticket the
/// <c>stuck</c> check has watched for the bound. Called by
/// <see cref="GooseStuckCheck"/> in two halves, so the roster's own save never
/// lands in the middle of the check's changes: <see cref="PlanAsync"/> reads
/// (and may save, through the roster), <see cref="QueueAsync"/> only adds rows.
/// </summary>
/// <remarks>
/// <para><b>Who.</b> The one person with the role <c>owner</c> on the project who
/// is still in Hatch; approvers do not count. They are told through a confirmed
/// link in a workspace the project is bound to - the oldest, by
/// <see cref="EfHatchChatLink.ConfirmedAt"/> then id. A project with two such
/// owners, none, or no such link is "nowhere to go": nothing is queued and
/// nothing is remembered, so a later story can still tell those tickets.</para>
/// <para><b>Once, ever.</b> <c>ChatSubjects</c> remembers, keyed by the issue's
/// id, and only <see cref="ChatOutbox.QueueToLinksAsync"/> writes it. A ticket
/// already there is never told again - not when it sticks again, not for a
/// second reason, not for a new owner - and the message is never edited.</para>
/// <para>It never calls <c>SaveChangesAsync</c>; the roster may, to drop a link
/// whose person is gone, so <see cref="PlanAsync"/> is called before the caller
/// changes anything it tracks.</para>
/// </remarks>
public class StuckOwnerMessages(
    HatchContext db, ChatLinkRoster roster, ChatOutbox outbox, ChatLinks links, ILogger<StuckOwnerMessages> logger)
{
    /// <summary>The sentence for a ticket the board cannot say more about.</summary>
    internal const string NoReason = "The board cannot move it";

    /// <summary>One ticket past the bound. A null <paramref name="Title"/> is read from the database.</summary>
    public sealed record StuckTicket(long IssueId, string Key, int ProjectId, string? Title, string Reason, DateTimeOffset Since);

    /// <summary>A ticket with somebody to tell: the one link, chosen.</summary>
    public sealed record Planned(long IssueId, string Key, string Title, string Reason, DateTimeOffset Since, int LinkId);

    /// <summary>What <see cref="PlanAsync"/> decided. <paramref name="NowhereToGo"/> counts tickets not yet told with nobody to send to.</summary>
    public sealed record Plan(IReadOnlyList<Planned> Send, int NowhereToGo)
    {
        public static Plan Empty { get; } = new([], 0);
    }

    /// <summary>The subject a ticket is remembered under.</summary>
    internal static string SubjectOf(long issueId) => $"stuck:{issueId}";

    /// <summary>
    /// Which of <paramref name="over"/> are to be told, and through which link.
    /// Reads, and may save through the roster; call it before the caller's own changes.
    /// </summary>
    public async Task<Plan> PlanAsync(IReadOnlyList<StuckTicket> over, CancellationToken ct)
    {
        if (over.Count == 0) return Plan.Empty;

        // 1. Once, ever: drop what is already remembered.
        var kind = ChatOutbox.KindName(ChatMessageKind.Direct);
        var subjects = over.Select(t => SubjectOf(t.IssueId)).ToList();
        var told = (await db.ChatSubjects.Where(s => s.Kind == kind && subjects.Contains(s.Subject))
            .Select(s => s.Subject).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var fresh = over.Where(t => !told.Contains(SubjectOf(t.IssueId))).ToList();
        if (fresh.Count == 0) return Plan.Empty;

        // 2. The only owner of each project. The query filter is for a request's
        // own scope, which a background sweep has none of.
        var projects = fresh.Select(t => t.ProjectId).Distinct().ToList();
        var owners = (await db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.Role == ProjectMemberRole.Owner && projects.Contains(m.ProjectId))
            .Select(m => new { m.ProjectId, m.PersonId })
            .ToListAsync(ct)).GroupBy(m => m.ProjectId).ToDictionary(g => g.Key, g => g.Select(m => m.PersonId).Distinct().ToList());

        var live = await roster.LiveAsync(owners.Values.SelectMany(p => p).ToList(), ct);
        var onlyOwner = new Dictionary<int, Guid>();
        foreach (var (projectId, people) in owners)
        {
            var stillHere = people.Where(live.Contains).ToList();
            if (stillHere.Count == 1) onlyOwner[projectId] = stillHere[0];
        }

        // 3. Their links, in the workspaces the project is bound to. Each
        // workspace is read once per sweep: ConfirmedAsync is the one read for who may be written to.
        var bindings = (await db.ChatWorkspaceProjects.IgnoreQueryFilters().BoardsOnly()
            .Where(w => onlyOwner.Keys.Contains(w.ProjectId))
            .Select(w => new { w.ProjectId, w.WorkspaceId })
            .ToListAsync(ct)).GroupBy(w => w.ProjectId).ToDictionary(g => g.Key, g => g.Select(w => w.WorkspaceId).Distinct().ToList());

        var confirmed = new Dictionary<int, List<EfHatchChatLink>>();
        foreach (var workspaceId in bindings.Values.SelectMany(w => w).Distinct().OrderBy(w => w))
            confirmed[workspaceId] = await roster.ConfirmedAsync(workspaceId, ct);

        var linkOf = new Dictionary<int, int>();
        foreach (var (projectId, person) in onlyOwner)
        {
            if (!bindings.TryGetValue(projectId, out var workspaces)) continue;

            var chosen = workspaces.SelectMany(w => confirmed[w])
                .Where(l => l.PersonId == person)
                .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id)
                .FirstOrDefault();
            if (chosen is not null) linkOf[projectId] = chosen.Id;
        }

        var tellable = fresh.Where(t => linkOf.ContainsKey(t.ProjectId)).ToList();

        // Titles the check did not have to hand (a step with no row).
        var missing = tellable.Where(t => t.Title is null).Select(t => t.IssueId).ToList();
        var titles = missing.Count == 0
            ? []
            : await db.Issues.IgnoreQueryFilters().BoardsOnly().Where(i => missing.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Title, ct);

        var send = tellable
            .Select(t => new Planned(
                t.IssueId, t.Key, t.Title ?? titles.GetValueOrDefault(t.IssueId, t.Key), t.Reason, t.Since, linkOf[t.ProjectId]))
            .ToList();

        return new Plan(send, fresh.Count - tellable.Count);
    }

    /// <summary>
    /// Queues one direct message for each planned ticket and returns how many were queued. A ticket whose message
    /// cannot be made is logged and left unremembered, and the rest go on. Adds rows; saves nothing.
    /// </summary>
    public async Task<int> QueueAsync(Plan plan, CancellationToken ct)
    {
        var queued = 0;
        foreach (var ticket in plan.Send)
        {
            try
            {
                // Built first: a throw here leaves no subject behind.
                var content = Build(ticket);
                await outbox.QueueToLinksAsync(ChatMessageKind.Direct, SubjectOf(ticket.IssueId), [ticket.LinkId], content, ct);
                queued++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The message about stuck ticket {Key} could not be made", ticket.Key);
            }
        }

        return queued;
    }

    /// <summary>
    /// The message, as plain text: the provider escapes what it sends, so nothing is escaped here.
    /// </summary>
    internal virtual ChatMessageContent Build(Planned ticket) =>
        new($"{ticket.Key} is stuck: {OneLine(ticket.Title)}", null,
            [OneLine(ticket.Reason), $"Since {ChatText.When(ticket.Since)}"], [],
            TitleLink: links.Issue(ticket.Key) is { } url ? new ChatLink(ticket.Key, url) : null);

    /// <summary>
    /// Why a ticket is stuck, in a sentence: a ready step no live runner can take names each runner and why;
    /// otherwise the queue's own sentence for the row.
    /// </summary>
    internal static string ReasonOf(ScanRow? row, Dispatch.ReadyStep? step, int liveRunnerCount)
    {
        if (liveRunnerCount > 0 && step is { Takers.Count: 0, Untaken.Count: > 0 })
            return "No live runner can take it - " + string.Join("; ", step.Untaken.Select(u => $"{u.Runner}: {u.Reason}"));

        return string.IsNullOrWhiteSpace(row?.Blocked) ? NoReason : row.Blocked;
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
