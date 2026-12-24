using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the part's proposals say in chat, and who is told. A person is given an open proposal as a direct message
/// with the action's button and <b>No</b>; the message is edited as the proposal ends, by any route, and its buttons
/// go. What the part did alone is told to the admin who set the level, with <b>Undo</b>, at <c>do-and-report</c> only:
/// what it did at <c>do</c> is on the page and sends nothing. What the part says about a ticket is a reply in that
/// ticket's thread, where there is one: the first message about the ticket to that person, whether it was a proposal or
/// the stuck check's - see docs/hatch-in-slack.md, "Proposals".
/// </summary>
/// <remarks>
/// <para><see cref="Build"/> is made from the proposal's kind and state alone. The words of an agent reach a
/// message only as the proposal's <see cref="EfHatchPartProposal.Reason"/>, cut to two sentences, and a button is
/// never one an agent wrote.</para>
/// <para><see cref="SweepAsync"/> runs in the part's own look, after proposals have been expired, so it never runs
/// while the part is off. It adds and changes rows and saves them, and a failure in it is its own: it is logged, what
/// it added is let go, and the look goes on.</para>
/// <para><b>Told once.</b> A proposal is its own subject, <c>proposal:{id}</c>, and the stuck check's
/// <c>ticket:{id}</c> is never written here, so a ticket told here is still told there - there as a reply, in the
/// thread of the proposal message that came first (<see cref="ThreadRootsAsync"/>). A proposal with nobody to
/// tell - no person, or a person with no confirmed link in a workspace its project is bound to - is remembered as
/// told to nobody: it waits on the part's page, and is not sent as a new message later. An edit that Slack refuses
/// is not sent as a new message either.</para>
/// </remarks>
public sealed class PartProposalMessages(
    HatchContext db, ChatLinkRoster roster, ChatOutbox outbox, ChatLinks links, ILogger<PartProposalMessages> logger)
{
    /// <summary>How long after a proposal ends its message is still edited to match it.</summary>
    public static readonly TimeSpan EditFor = TimeSpan.FromDays(7);

    /// <summary>How long after its pass ended a saying is still told.</summary>
    public static readonly TimeSpan SayFor = TimeSpan.FromDays(3);

    /// <summary>The longest a reason runs in a message before it is cut.</summary>
    public const int MaxReasonLength = 400;

    private const string ProposalPrefix = "proposal:";
    private const string SayPrefix = "say:";
    private const string TicketPrefix = "ticket:";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The subject a proposal's message is remembered under.</summary>
    public static string SubjectOf(long proposalId) => $"{ProposalPrefix}{proposalId}";

    /// <summary>The subject of the <paramref name="n"/>th thing a pass said.</summary>
    public static string SaySubjectOf(long passId, int n) => $"{SayPrefix}{passId}:{n}";

    /// <summary>The proposal a subject names, or null where it is not a proposal's.</summary>
    public static long? ProposalIdOf(string subject) =>
        subject.StartsWith(ProposalPrefix, StringComparison.Ordinal)
        && subject[ProposalPrefix.Length..] is { Length: > 0 } rest && rest.All(c => c is >= '0' and <= '9')
        && long.TryParse(rest, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    // ---- What a message says ----

    /// <summary>
    /// The message for a proposal in the state it is in. The row's ticket and its project are loaded. Open, it has the
    /// action's button and <b>No</b>; done alone, <b>Undo</b>; ended, no buttons and one line saying how, and by whom
    /// and when. The words come from the state: <see cref="EfHatchPartProposal.EndedWhy"/> is quoted only for a
    /// proposal that went stale.
    /// </summary>
    public ChatMessageContent Build(EfHatchPartProposal row)
    {
        var action = PartActions.Find(row.Kind);

        // A proposal with no ticket is told by its kind: the subject it names, and where that is looked at, if anywhere.
        var (key, ticketTitle) = row.Issue is { Project: { } project } issue
            ? (IssueKey.Format(project.Key, issue.Number), OneLine(issue.Title))
            : (row.Subject ?? "", "");
        var title = action?.Sentence(key, ticketTitle, row.Args, row.Basis) ?? $"{row.Kind} on {key}";
        var link = LinkOf(row, action, key);
        var url = link?.Url;

        var lines = new List<string>();
        if (TwoSentences(row.Reason) is { Length: > 0 } reason) lines.Add(reason);

        var by = row.EndedBy is { Length: > 0 } name ? OneLine(name) : "someone";
        var at = row.EndedAt is { } ended ? $" at {ChatText.When(ended)}" : "";

        IReadOnlyList<ChatAction>? actions = null;
        IReadOnlyList<IReadOnlyList<ChatSpan>>? inPlaceOfActions = null;

        switch (row.State)
        {
            case EfHatchPartProposal.Open:
                actions =
                [
                    new ChatAction(ChatProposalAction.Write(row.Id, ChatProposalVerb.Do), action?.Words ?? "Do it", Primary: true),
                    new ChatAction(ChatProposalAction.Write(row.Id, ChatProposalVerb.No), "No"),
                ];
                inPlaceOfActions = [FromHatch("Do it from ", row, key, link)];
                break;

            case EfHatchPartProposal.DoneAlone:
                lines.Add($"Done on its own{at}. Undo puts it back.");
                actions = [new ChatAction(ChatProposalAction.Write(row.Id, ChatProposalVerb.Undo), "Undo")];
                inPlaceOfActions = [FromHatch("Put it back from ", row, key, link)];
                break;

            case EfHatchPartProposal.Pressed:
                lines.Add($"Done by {by}{at}.");
                break;

            case EfHatchPartProposal.Declined:
                lines.Add($"{by} said no{at}.");
                break;

            case EfHatchPartProposal.Expired:
                lines.Add("Ran out after three days with no answer.");
                break;

            case EfHatchPartProposal.Stale:
                lines.Add(row.EndedWhy is { Length: > 0 } why ? $"Not done: {Trimmed(OneLine(why))}." : "Not done: the ticket changed.");
                break;

            case EfHatchPartProposal.Undone:
                lines.Add($"Put back by {by}{at}.");
                break;
        }

        return new ChatMessageContent(
            title, null, lines, [],
            actions, TitleLink: link, InPlaceOfActions: inPlaceOfActions);
    }

    /// <summary>Where a proposal's message links to: its ticket, or what its kind says, or nowhere.</summary>
    private ChatLink? LinkOf(EfHatchPartProposal row, PartAction? action, string key) =>
        row.Issue is not null
            ? links.Issue(key) is { } url ? new ChatLink(key, url) : null
            : action?.LinkFor(links, key);

    /// <summary>"Do it from the ticket: AER-1", or, for a proposal with none, "Do it from Hatch" and where it looks, if anywhere.</summary>
    private static IReadOnlyList<ChatSpan> FromHatch(string lead, EfHatchPartProposal row, string key, ChatLink? link) =>
        row.Issue is not null ? Ticket(lead + "the ticket: ", key, link?.Url)
        : link is { } there ? [new ChatSpan(lead + "Hatch: "), new ChatSpan(there.Label, Url: there.Url)]
        : [new ChatSpan(lead + "Hatch")];

    /// <summary>
    /// What a message says after a press of <b>Undo</b> that put nothing back: the proposal as it stands, the buttons
    /// taken off, and the one line saying why. <paramref name="why"/> is code's own sentence, never an agent's.
    /// </summary>
    public ChatMessageContent BuildNotUndone(EfHatchPartProposal row, string why)
    {
        var built = Build(row);
        var sentence = Trimmed(OneLine(why.StartsWith(NothingDone, StringComparison.Ordinal) ? why[NothingDone.Length..] : why));
        var key = row.Issue is { Project: { } project } issue ? IssueKey.Format(project.Key, issue.Number) : row.Subject ?? "";

        return built with
        {
            Lines = [.. built.Lines, $"Not put back: {sentence}."],
            Actions = null,
            InPlaceOfActions = [FromHatch("Look at ", row, key, LinkOf(row, PartActions.Find(row.Kind), key))],
        };
    }

    private const string NothingDone = "nothing was done: ";

    /// <summary>The message for a thing the part said about a ticket: the ticket as its title, and the words.</summary>
    public ChatMessageContent BuildSay(string key, string ticketTitle, string text)
    {
        var url = links.Issue(key);
        return new ChatMessageContent(
            $"{key} {OneLine(ticketTitle)}", OneLine(text), [], [], TitleLink: url is null ? null : new ChatLink(key, url));
    }

    /// <summary>The first two sentences of a reason, on one line, and no more than <see cref="MaxReasonLength"/> characters.</summary>
    internal static string TwoSentences(string reason)
    {
        var text = OneLine(reason);
        var ends = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('.' or '!' or '?') || (i + 1 < text.Length && text[i + 1] != ' ')) continue;
            if (++ends == 2)
            {
                text = text[..(i + 1)];
                break;
            }
        }

        return text.Length <= MaxReasonLength ? text : text[..(MaxReasonLength - 1)].TrimEnd() + "…";
    }

    private static string Trimmed(string sentence) => sentence.TrimEnd('.', ' ');

    private static string OneLine(string text) => TicketMessages.OneLine(text);

    private static IReadOnlyList<ChatSpan> Ticket(string lead, string key, string? url) =>
        url is null ? [new ChatSpan(lead + key)] : [new ChatSpan(lead), new ChatSpan(key, Url: url)];

    // ---- Who is told ----

    /// <summary>
    /// Queues what is due and saves it: each open proposal and each one the part did alone, told for the first time;
    /// each message whose proposal has ended in the last <see cref="EditFor"/>, edited to say so; and each thing a pass
    /// said about a ticket that has a thread to go under, told for the first time. Never throws: a failure is logged and
    /// what it queued is let go.
    /// </summary>
    public async Task SweepAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await TellProposalsAsync(now, ct);
            await db.SaveChangesAsync(ct);

            await TellSaysAsync(now, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The part's proposals could not be told in chat - the next look tries again");

            // What was queued goes with the failure, so the look's own saves are not held up by it.
            foreach (var entry in db.ChangeTracker.Entries()
                .Where(e => e.Entity is EfHatchChatMessage or EfHatchChatSubject && e.State != EntityState.Unchanged).ToList())
                entry.State = EntityState.Detached;
        }
    }

    private async Task TellProposalsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var since = now - EditFor;
        var rows = await db.PartProposals.IgnoreQueryFilters().AsNoTracking()
            .Include(p => p.Issue).ThenInclude(i => i!.Project)
            .Where(p => p.State == EfHatchPartProposal.Open || p.EndedAt >= since)
            // What the part did at `do` is never told, whatever the level is now; a null level is an older row, still told.
            .Where(p => p.ActedAtLevel != EfHatchPartLevel.Do)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        rows = rows.Where(r => r.Issue is null ? r.Subject is not null : r.Issue.Project is not null).ToList();
        if (rows.Count == 0) return;

        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var subjects = rows.Select(r => SubjectOf(r.Id)).ToList();
        var known = (await db.ChatSubjects.AsNoTracking()
            .Where(s => s.Kind == direct && subjects.Contains(s.Subject)).Select(s => s.Subject).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var stored = (await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking()
            .Where(m => m.Kind == direct && subjects.Contains(m.Subject) && m.DroppedAt == null)
            .Select(m => new { m.Subject, m.Content }).ToListAsync(ct))
            .ToLookup(m => m.Subject, m => m.Content, StringComparer.Ordinal);

        var fresh = rows.Where(r => !known.Contains(SubjectOf(r.Id))
            && (r.State == EfHatchPartProposal.Open || r.State == EfHatchPartProposal.DoneAlone)).ToList();
        var projectIds = fresh.Count == 0 ? new Dictionary<long, int>() : await ProjectIdsAsync(fresh, ct);
        var picker = fresh.Count == 0 ? null : await LinkPickerAsync(projectIds.Values.Distinct().ToList(), ct);
        var roots = fresh.Count == 0 ? [] : await ThreadRootsAsync(db, fresh.Select(r => r.IssueId).OfType<long>().Distinct().ToList(), ct);

        // A ticket and a link a message was queued top-level for in this sweep. Its row has no id until saved, so a second
        // proposal on the pair waits for the next look, which finds the saved row and sends it as a reply.
        var queuedTopLevel = new HashSet<(long IssueId, int LinkId)>();

        foreach (var row in rows)
        {
            var subject = SubjectOf(row.Id);
            try
            {
                var content = Build(row);

                if (known.Contains(subject))
                {
                    // An edit only where it would change something: the outbox leaves equal content alone, but asks the
                    // database to find that out. Never an edit of a proposal that is still open and was told as it is.
                    // A proposal the part did alone is edited by the press that undoes it, and by nothing else.
                    if (row.State is not (EfHatchPartProposal.Open or EfHatchPartProposal.DoneAlone) && stored[subject].Any(c => c != content.Write()))
                        await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [], content, ct);
                    continue;
                }

                if (row.State is not (EfHatchPartProposal.Open or EfHatchPartProposal.DoneAlone)) continue;

                // Open, it is the owner's; done alone, the admin's who set the level. Either is a reply in the thread of the
                // first message about the ticket to that person, where there is one.
                var person = row.State == EfHatchPartProposal.Open ? row.ForPersonId : row.ActedForId;
                var link = person is { } who && projectIds.TryGetValue(row.Id, out var projectId) ? picker!.For(who, projectId) : null;
                if (link is null)
                {
                    await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [], content, ct);
                    continue;
                }

                // A proposal with no ticket is never a reply: it has no thread to go under.
                long? parent = row.IssueId is { } threaded && roots.TryGetValue((threaded, link.Id), out var root) ? root : null;
                if (parent is null && row.IssueId is { } first && !queuedTopLevel.Add((first, link.Id))) continue;

                await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [link.Id], content, ct, parent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The message about proposal {ProposalId} could not be made", row.Id);
            }
        }
    }

    /// <summary>The project each row is about, by the row's id: its ticket's, or the one its kind says a subject belongs to. A row with none is not here.</summary>
    private async Task<Dictionary<long, int>> ProjectIdsAsync(IReadOnlyList<EfHatchPartProposal> rows, CancellationToken ct)
    {
        var found = new Dictionary<long, int>();
        var byKey = new Dictionary<long, string>();
        foreach (var row in rows)
        {
            if (row.Issue is { } issue) found[row.Id] = issue.ProjectId;
            else if (row.Subject is { } subject && PartActions.Find(row.Kind)?.ProjectKeyOf(subject, row.Basis) is { } key) byKey[row.Id] = key;
        }

        if (byKey.Count == 0) return found;

        var keys = byKey.Values.Distinct().ToList();
        var ids = await db.Projects.IgnoreQueryFilters().AsNoTracking().Where(p => p.Kind == ProjectKinds.Board && keys.Contains(p.Key)).ToDictionaryAsync(p => p.Key, p => p.Id, ct);
        foreach (var (rowId, key) in byKey)
            if (ids.TryGetValue(key, out var id)) found[rowId] = id;

        return found;
    }

    private async Task TellSaysAsync(DateTimeOffset now, CancellationToken ct)
    {
        var passes = await db.PartPasses.AsNoTracking()
            .Where(p => p.EndedAt >= now - SayFor && p.Say != null && p.Say != "[]")
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Say })
            .ToListAsync(ct);
        if (passes.Count == 0) return;

        var said = new List<(long PassId, int N, PartSay Say)>();
        foreach (var pass in passes)
        {
            foreach (var (say, n) in ReadSays(pass.Say!).Select((s, n) => (s, n)))
                if (say.Ticket is not null) said.Add((pass.Id, n, say));
        }

        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var subjects = said.Select(s => SaySubjectOf(s.PassId, s.N)).ToList();
        var known = (await db.ChatSubjects.AsNoTracking()
            .Where(s => s.Kind == direct && subjects.Contains(s.Subject)).Select(s => s.Subject).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var due = said.Where(s => !known.Contains(SaySubjectOf(s.PassId, s.N))).ToList();
        if (due.Count == 0) return;

        var issues = new Dictionary<string, (long Id, string Title)?>(StringComparer.Ordinal);
        foreach (var key in due.Select(s => s.Say.Ticket!).Distinct(StringComparer.Ordinal))
        {
            var found = IssueKey.TryParse(key, out var projectKey, out var number)
                ? await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking().WithKey(projectKey, number)
                    .Select(i => new { i.Id, i.Title }).FirstOrDefaultAsync(ct)
                : null;
            issues[key] = found is null ? null : (found.Id, found.Title);
        }

        var ids = issues.Values.OfType<(long Id, string Title)>().Select(i => i.Id).Distinct().ToList();
        var threads = await ThreadsAsync(ids, ct);

        foreach (var (passId, n, say) in due)
        {
            try
            {
                if (issues[say.Ticket!] is not { } issue || !threads.TryGetValue(issue.Id, out var parent)) continue;

                // Normalised as the ticket's own key is spelt, so a model's casing is not a second ticket.
                var key = say.Ticket!.ToUpperInvariant();
                await outbox.QueueToLinksAsync(
                    ChatMessageKind.Direct, SaySubjectOf(passId, n), [parent.LinkId], BuildSay(key, issue.Title, say.Text), ct, parent.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "A saying of pass {PassId} could not be made", passId);
            }
        }
    }

    private static List<PartSay> ReadSays(string text)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<PartSay>>(text, Json) ?? []).Where(s => s is not null).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>A message a reply can go under: its row, the ticket it is about and the link it is to.</summary>
    private sealed record Anchor(long Id, long IssueId, int LinkId);

    /// <summary>
    /// Each ticket's one message a saying can go under: the stuck check's direct message (<c>ticket:{id}</c>), else the
    /// ticket's proposal message. Each is the oldest of its kind that has not been given up on.
    /// </summary>
    private async Task<Dictionary<long, Anchor>> ThreadsAsync(IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        var found = new Dictionary<long, Anchor>();
        if (issueIds.Count == 0) return found;

        foreach (var post in await ProposalMessagesAsync(db, issueIds, ct)) found.TryAdd(post.IssueId, post);

        // The ticket's own message wins over a proposal's.
        foreach (var own in (await TicketMessagesAsync(db, issueIds, ct)).GroupBy(t => t.IssueId).Select(g => g.First()))
            found[own.IssueId] = own;

        return found;
    }

    /// <summary>
    /// The message that is a ticket's thread for a person: the id of the oldest direct message to that link about the
    /// ticket that is top-level and has not been given up on - the stuck check's (<c>ticket:{id}</c>), else a proposal's.
    /// It is always top-level, so a reply never goes under a reply, and its link is the person's, which a reply must share.
    /// </summary>
    internal static async Task<Dictionary<(long IssueId, int LinkId), long>> ThreadRootsAsync(
        HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        var roots = new Dictionary<(long IssueId, int LinkId), long>();
        if (issueIds.Count == 0) return roots;

        // Oldest first, and the ticket's own before any proposal's: the first added stays.
        foreach (var own in await TicketMessagesAsync(db, issueIds, ct)) roots.TryAdd((own.IssueId, own.LinkId), own.Id);
        foreach (var post in await ProposalMessagesAsync(db, issueIds, ct)) roots.TryAdd((post.IssueId, post.LinkId), post.Id);
        return roots;
    }

    /// <summary>The top-level direct messages about these tickets' proposals that have not been given up on, oldest first.</summary>
    private static async Task<List<Anchor>> ProposalMessagesAsync(HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        var found = new List<Anchor>();
        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var proposals = (await db.PartProposals.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.IssueId != null && issueIds.Contains(p.IssueId.Value)).Select(p => new { p.Id, IssueId = p.IssueId!.Value }).ToListAsync(ct))
            .ToDictionary(p => SubjectOf(p.Id), p => p.IssueId, StringComparer.Ordinal);
        if (proposals.Count == 0) return found;

        var subjects = proposals.Keys.ToList();
        var posts = await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking()
            .Where(m => m.Kind == direct && subjects.Contains(m.Subject) && m.ParentId == null && m.LinkId != null && m.DroppedAt == null)
            .OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.Subject, LinkId = m.LinkId!.Value })
            .ToListAsync(ct);

        foreach (var post in posts) found.Add(new Anchor(post.Id, proposals[post.Subject], post.LinkId));
        return found;
    }

    /// <summary>
    /// The stuck check's top-level direct messages about these tickets that have not been given up on, oldest first. A
    /// stuck message that is itself a reply is no thread's root.
    /// </summary>
    private static async Task<List<Anchor>> TicketMessagesAsync(HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var subjects = issueIds.Select(id => $"{TicketPrefix}{id}").ToList();
        var rows = await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking()
            .Where(m => m.Kind == direct && subjects.Contains(m.Subject) && m.ParentId == null && m.LinkId != null && m.DroppedAt == null)
            .OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.Subject, LinkId = m.LinkId!.Value })
            .ToListAsync(ct);

        return rows
            .Where(r => long.TryParse(r.Subject.AsSpan(TicketPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _))
            .Select(r => new Anchor(r.Id, long.Parse(r.Subject.AsSpan(TicketPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture), r.LinkId))
            .ToList();
    }

    /// <summary>Chooses a person's link in a workspace a project is bound to, reading each workspace's links once.</summary>
    private sealed class LinkPicker(
        IReadOnlyDictionary<int, List<int>> bindings, IReadOnlyDictionary<int, List<EfHatchChatLink>> confirmed)
    {
        /// <summary>
        /// The oldest confirmed link of the person, with <see cref="EfHatchChatLink.StuckTickets"/> on, in a workspace the
        /// project is bound to - the one <see cref="StuckOwnerMessages"/> chooses for an owner - or null.
        /// </summary>
        public EfHatchChatLink? For(Guid person, int projectId) =>
            !bindings.TryGetValue(projectId, out var workspaces)
                ? null
                : workspaces.SelectMany(w => confirmed[w])
                    .Where(l => l.PersonId == person && l.StuckTickets)
                    .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id)
                    .FirstOrDefault();
    }

    private async Task<LinkPicker> LinkPickerAsync(IReadOnlyCollection<int> projects, CancellationToken ct)
    {
        var bindings = (await db.ChatWorkspaceProjects.IgnoreQueryFilters().BoardsOnly()
            .Where(w => projects.Contains(w.ProjectId))
            .Select(w => new { w.ProjectId, w.WorkspaceId })
            .ToListAsync(ct)).GroupBy(w => w.ProjectId).ToDictionary(g => g.Key, g => g.Select(w => w.WorkspaceId).Distinct().ToList());

        // ConfirmedAsync is the one read for who may be written to: it drops the links of people who are gone.
        var confirmed = new Dictionary<int, List<EfHatchChatLink>>();
        foreach (var workspaceId in bindings.Values.SelectMany(w => w).Distinct().OrderBy(w => w))
            confirmed[workspaceId] = await roster.ConfirmedAsync(workspaceId, ct);

        return new LinkPicker(bindings, confirmed);
    }
}
