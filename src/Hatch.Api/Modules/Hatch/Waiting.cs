using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// About how long each kind of waiting takes a person, in minutes. One class, not settings: the order of the
/// waiting list divides by these, so a number a person could edit would reorder everybody's list.
/// </summary>
public static class WaitingMinutes
{
    public const int QuestionOptions = 1;
    public const int QuestionProse = 3;
    public const int Close = 1;
    public const int Stalled = 3;
    public const int Review = 10;
    public const int Ambition = 5;
    public const int Proposal = 5;

    /// <summary>For a human work ticket whose note gives no minutes.</summary>
    public const int HumanWork = 30;

    public const int Attention = 5;
    public const int Stuck = 5;

    public static int For(string kind) => kind switch
    {
        WaitingKinds.QuestionOptions => QuestionOptions,
        WaitingKinds.QuestionProse => QuestionProse,
        WaitingKinds.Close => Close,
        WaitingKinds.Stalled => Stalled,
        WaitingKinds.Review => Review,
        WaitingKinds.Ambition => Ambition,
        WaitingKinds.Proposal => Proposal,
        WaitingKinds.HumanWork => HumanWork,
        WaitingKinds.Stuck => Stuck,
        _ => Attention,
    };
}

/// <summary>
/// Everything that waits on a person, as one ranked list - what <c>GET /api/waiting</c> answers. Each row comes
/// from the read that already says it (the attention read, the stuck list, the ambitions read, the open playbook
/// proposals), folded by ticket and ordered by what it holds for the time it takes.
/// </summary>
/// <remarks>
/// A row restates no rule of its own: what waits, and why, is the source's. What this class adds is the fold, the
/// leave-outs, the order, and who can clear each item.
/// </remarks>
public sealed class Waiting(
    HatchContext db, IActorDirectory actors, TimeProvider time, Dispatch dispatch, AttentionRead attention,
    StuckList stuck, ICallerIdentity caller, IAuthService keys)
{
    /// <summary>The lists on <see cref="AttentionDto"/> this read takes rows from.</summary>
    internal static readonly IReadOnlyList<string> Sources =
    [
        nameof(AttentionDto.Questions), nameof(AttentionDto.NoCodeHeld), nameof(AttentionDto.LandingHeld),
        nameof(AttentionDto.Stalled), nameof(AttentionDto.Reviews), nameof(AttentionDto.HumanWork),
        nameof(AttentionDto.Findings), nameof(AttentionDto.RunnerFailures), nameof(AttentionDto.Goose),
        nameof(AttentionDto.Backup), nameof(AttentionDto.TrainStalled), nameof(AttentionDto.TrunkBuilds),
    ];

    /// <summary>
    /// What the attention read lists that no person has to do, each with the one line saying who clears it. A
    /// list on <see cref="AttentionDto"/> is in <see cref="Sources"/> or here, and a test fails for one that is
    /// neither, so a new kind of waiting cannot be forgotten.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> LoopsOwn = new Dictionary<string, string>
    {
        [nameof(AttentionDto.ParkedOnBallot)] = "A count of parked questions the Ballot shows, a split nobody has seen or a day that has come: the Ballot row counts them, and this list leaves parked work out.",
        [nameof(AttentionDto.Conflicts)] = "The loop rebases a branch that conflicts with the trunk.",
        [nameof(AttentionDto.FailingBuilds)] = "The loop fixes a build that fails on a branch in review.",
        [nameof(AttentionDto.ReviewsHeldBack)] = "A count of reviews the loop is mending, whose rows are conflicts and failing builds.",
        [nameof(AttentionDto.ExhaustedRunners)] = "A runner out of usage comes back by itself when its limit resets.",
        [nameof(AttentionDto.ApprovedWaiting)] = "The merge train merges an approved pull request once it is current and green.",
        [nameof(AttentionDto.WaitingOnARunner)] = "A runner that declares what the move needs takes it, and a person cannot do it.",
        [nameof(AttentionDto.RunnerCapacity)] = "How many runners can take a project's steps: the loop's own capacity, not a person's act.",
        [nameof(AttentionDto.StandingTrains)] = "A standing merge train is the loop's work to run, and adds to no count.",
        [nameof(AttentionDto.InReviewWithoutPullRequest)] = "A count of tickets in review that no runner has opened a pull request for yet.",
        [nameof(AttentionDto.StallResumeSeconds)] = "A number: how long the board waits before it resumes a stalled ticket itself.",
        [nameof(AttentionDto.Deadlocked)] = "A ring of tickets that wait on each other; each one is a row of the stuck list.",
        [nameof(AttentionDto.ContributionsHeld)] = "Weighed, and a person's act, but a contribution held for review has no kind in the table yet.",
        [nameof(AttentionDto.ApprovedHeld)] = "Weighed, and a person's act, but an approved pull request held back has no kind in the table yet.",
        [nameof(AttentionDto.HeldAtProjectLine)] = "Weighed, and a person's act, but a level held at a project line has no kind in the table yet.",
        [nameof(AttentionDto.UnelectedDrivers)] = "Weighed, and a person's act, but a runner acting on a train it was not elected to drive has no kind in the table yet.",
        [nameof(AttentionDto.Part)] = "The part's state, which the page and the attention panel show; a stopped part is a person's act, but has no kind in the table yet.",
    };

    /// <summary>One reason something waits, as its source says it.</summary>
    private sealed record Row(
        string Kind, string? Key, string? ProjectKey, string? Title, string Do, string Why, DateTimeOffset? Since,
        string ClearedBy, Guid? OnlyFor = null, int? Minutes = null, string? With = null, long? FindingId = null);

    /// <summary>One item: the row that made it, and the other reasons its ticket waits.</summary>
    private sealed class Item(Row row, List<Row> also, long? id)
    {
        public Row Row { get; } = row;
        public List<Row> Also { get; set; } = also;
        public int Minutes { get; set; } = row.Minutes ?? WaitingMinutes.For(row.Kind);
        public int Level { get; set; }
        public List<WaitingTicketDto>? Tickets { get; set; }
        public long? Id { get; } = id;
        public string? ProjectKey { get; } = row.ProjectKey ?? (IssueKey.TryParse(row.Key, out var project, out _) ? project : null);
        public string Heading { get; set; } = row.Title ?? row.Key ?? "";
        public DateTimeOffset Since { get; set; }
        public HashSet<long> Held { get; set; } = [];
        public int Frees { get; set; }
    }

    /// <param name="forMe">Keeps the items the caller can clear. For a key that is its owner.</param>
    /// <param name="projectIds">Keeps the items of these projects, and drops what names none. Empty is every project.</param>
    public Task<WaitingDto> ReadAsync(bool forMe, IReadOnlyList<int> projectIds, CancellationToken ct) =>
        ReadCoreAsync(forMe, projectIds, null, ct);

    /// <summary>
    /// What <c>for=me</c> would answer for a named person, for a reader with no request behind it - a chat
    /// listener. The projects it keeps to are the context's own scope, which the caller sets to the person's
    /// (<see cref="PersonScope"/>) in a scope of its own, so every filter and every "why" word is narrowed as for
    /// the person's own request.
    /// </summary>
    /// <param name="personId">The person.</param>
    /// <param name="person">
    /// The person's row, or null for none. With none, the wall-off local person - <see cref="LocalCaller.PersonId"/> -
    /// may clear everything, and any other id clears nothing.
    /// </param>
    public Task<WaitingDto> ReadForAsync(Guid personId, EfPerson? person, CancellationToken ct) =>
        ReadCoreAsync(true, [], new Named(personId, person), ct);

    /// <summary>The person a read is made for, in place of the caller.</summary>
    private sealed record Named(Guid Id, EfPerson? Person);

    private async Task<WaitingDto> ReadCoreAsync(bool forMe, IReadOnlyList<int> projectIds, Named? named, CancellationToken ct)
    {
        // One load for the whole request, handed to the attention read as GET /api/attention hands it.
        var load = await dispatch.SharedLoadAsync(ScanCaller.Attention, ct);
        var read = await attention.ReadAsync(load, ct, named is null ? null : named.Person);
        var tree = load.Tree;

        var idByKey = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var id in tree.OrderedIds)
            if (tree.KeyOf(id) is { } key) idByKey[key] = id;

        var rows = new List<Row>();
        rows.AddRange(QuestionRows(read));
        rows.AddRange(CloseRows(read));
        rows.AddRange(StalledRows(read));
        rows.AddRange(ReviewRows(read));
        rows.AddRange(await AmbitionRowsAsync(load, ct));
        rows.AddRange(await ProposalRowsAsync(tree, ct));
        rows.AddRange(HumanWorkRows(read));
        rows.AddRange(AttentionRows(read));
        rows.AddRange(await RunnerRowsAsync(read, ct));

        // Every stuck ticket is a reason, read house-wide: a stuck row joins the ticket's item when it has one.
        rows.AddRange(await StuckRowsAsync(ct));

        // A ticket the shared load has not heard of yet, or one left out, is no item.
        var first = Columns.Board(load.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList()).FirstOrDefault()?.Id;
        bool LeftOut(long id) =>
            tree.IsPaused(id)
            || (first is { } firstId && tree.TryGetFamily(id, out var family) && family.StatusId == firstId)
            || tree.HumanWorkNames(id).Effective == HumanWorkValues.Local;

        // The board also marks a ticket stuck for a look-back it has not been told is answered. The work already
        // went ahead on it, so a ticket stuck for no other reason waits on nobody.
        var lookBacks = read.Questions.Where(q => q.LookBack && !Questions.HoldsMerge(q)).Select(q => q.IssueKey).ToHashSet(StringComparer.Ordinal);

        var items = new List<Item>();
        foreach (var group in rows.Where(r => r.Key is not null).GroupBy(r => r.Key!, StringComparer.Ordinal))
        {
            if (!idByKey.TryGetValue(group.Key, out var id) || LeftOut(id)) continue;
            if (lookBacks.Contains(group.Key) && group.All(r => r.Kind == WaitingKinds.Stuck)) continue;

            // The first kind in WaitingKinds order is the item; a stable sort keeps the source's order among equals.
            var byKind = group.OrderBy(r => KindOrder(r.Kind)).ToList();
            items.Add(new Item(byKind[0], byKind.Skip(1).ToList(), id));
        }

        items.AddRange(rows.Where(r => r.Key is null).Select(r => new Item(r, [], null)));

        // The ticket's own title, and the last time it moved for a row that carries no time. A ticket the reader's
        // scope does not reach is no item: the guard that keeps another project's key out of a narrowed list.
        var ticketIds = items.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToList();
        var tickets = ticketIds.Count == 0
            ? []
            : await db.Issues.AsNoTracking()
                .Where(i => ticketIds.Contains(i.Id))
                .Select(i => new { i.Id, i.Title, i.UpdatedAt })
                .ToDictionaryAsync(i => i.Id, ct);

        items.RemoveAll(i => i.Id is { } id && !tickets.ContainsKey(id));

        var now = time.GetUtcNow();
        foreach (var item in items)
        {
            if (item.Id is { } id)
            {
                item.Heading = tickets[id].Title;
                item.Since = item.Row.Since ?? tickets[id].UpdatedAt;
            }
            else
            {
                item.Since = item.Row.Since ?? now;
            }
        }

        // What each holds, once, from the same graph the Ballot counts by. What it frees is what no other item
        // in the list holds, so it is counted over the whole list and not the narrowed one: an item says the
        // same thing to everybody who sees it.
        var graph = await WaitingGraph.LoadAsync(db, ct);
        foreach (var item in items.Where(i => i.Id is not null))
            item.Held = graph.Held(item.Id!.Value, item.Row.Kind is WaitingKinds.QuestionOptions or WaitingKinds.QuestionProse);

        foreach (var item in items) item.Level = item.Id is { } levelId ? tree.Effective(levelId).Level : PriorityLevels.Normal;

        // Human work tickets of one project that carry the same Done with words are done in one sitting: one item,
        // before what each holds is counted, so a ticket two of them hold is held once.
        var boardOrder = (read.HumanWork ?? []).Select((h, at) => (h.Key, at)).ToDictionary(h => h.Key, h => h.at, StringComparer.Ordinal);
        await LeaveOutPausedTimeAsync(tree, items, now, ct);
        items = Grouped(items, boardOrder);

        var holders = new Dictionary<long, int>();
        foreach (var item in items.Where(i => i.Id is not null))
            foreach (var held in item.Held) holders[held] = holders.GetValueOrDefault(held) + 1;

        foreach (var item in items) item.Frees = item.Held.Count(held => holders[held] == 1);

        var projects = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Key, p => p.Id, StringComparer.Ordinal, ct);

        IEnumerable<Item> kept = items;
        if (projectIds.Count > 0)
            kept = kept.Where(i => i.ProjectKey is { } key && projects.TryGetValue(key, out var projectId) && projectIds.Contains(projectId));

        if (forMe)
        {
            var may = await MayClearAsync(projects, named, ct);
            kept = kept.Where(i => may(i.Row, i.ProjectKey));
        }

        // Most held for the least time first, then the stricter priority, the longer wait, and the key.
        double Rate(Item i) => (double)i.Held.Count / i.Minutes;
        int Level(Item i) => i.Level;

        var ordered = kept
            .OrderByDescending(Rate)
            .ThenByDescending(Level)
            .ThenBy(i => i.Since)
            .ThenBy(i => i.Row.Key ?? i.Heading, StringComparer.Ordinal)
            .ThenBy(i => i.Row.Kind, StringComparer.Ordinal)
            .ThenBy(i => i.Heading, StringComparer.Ordinal)
            .Select(i => new WaitingItemDto(
                i.Row.Kind, i.Row.Key, i.ProjectKey, i.Heading, i.Row.Do, i.Row.Why, i.Since, i.Minutes,
                i.Held.Count, i.Frees, i.Row.ClearedBy,
                i.Also.Select(r => new WaitingReasonDto(r.Kind, r.Why)).ToList(), i.Tickets,
                i.Row.Kind == WaitingKinds.GooseFinding ? i.Row.FindingId : null))
            .ToList();

        return new WaitingDto(ordered);
    }

    /// <summary>
    /// Moves each ticket item's start of waiting forward by the time its ticket was paused since then, so what
    /// was parked is not counted as waited. One read for the whole list (<see cref="PauseTrail.ForAsync"/>), and
    /// none where no item is about a ticket.
    /// </summary>
    private async Task LeaveOutPausedTimeAsync(PriorityTree tree, List<Item> items, DateTimeOffset now, CancellationToken ct)
    {
        var tickets = items.Where(i => i.Id is not null).ToList();
        if (tickets.Count == 0) return;

        var pauses = await PauseTrail.ForAsync(
            db, tree, tickets.Select(i => i.Id!.Value).ToList(), ct, tickets.Min(i => i.Since));
        foreach (var item in tickets) item.Since += pauses.Between(item.Id!.Value, item.Since, now);
    }

    /// <summary>
    /// <paramref name="items"/> with the human work items of one project and the same <c>With</c> words, in any
    /// case, made one. The group is first ticket in board order for its key, the words for its title, and a
    /// sentence naming each ticket; what it holds is the union of what they hold, its minutes their sum, its wait
    /// from the earliest and its priority the highest. An item of any other kind, and a human work item whose note
    /// has no words, stays itself.
    /// </summary>
    private static List<Item> Grouped(List<Item> items, IReadOnlyDictionary<string, int> boardOrder)
    {
        int At(Item i) => boardOrder.GetValueOrDefault(i.Row.Key ?? "", int.MaxValue);

        var result = new List<Item>(items.Count);
        var groups = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item.Row is { Kind: WaitingKinds.HumanWork, With: { } with } && item.ProjectKey is { } project)
            {
                var id = $"{project}|{with}";
                if (groups.TryGetValue(id, out var group)) { group.Add(item); continue; }

                groups[id] = [item];
            }

            result.Add(item);
        }

        foreach (var group in groups.Values.Where(g => g.Count > 1))
        {
            var members = group.OrderBy(At).ThenBy(i => i.Row.Key, StringComparer.Ordinal).ToList();
            var first = members[0];
            var words = first.Row.With!;
            var tickets = members
                .Select(m => new WaitingTicketDto(m.Row.Key!, m.Heading, m.Row.Do, m.Minutes, m.Since))
                .ToList();

            var row = first.Row with { Do = $"{words}: {string.Join(", ", tickets.Select(t => t.Key))}." };
            var one = new Item(row, [], first.Id)
            {
                Heading = words,
                Since = members.Min(m => m.Since),
                Held = members.SelectMany(m => m.Held).ToHashSet(),
                Level = members.Max(m => m.Level),
                Minutes = members.Sum(m => m.Minutes),
                Tickets = tickets,
                Also = members.SelectMany(m => m.Also).DistinctBy(r => (r.Kind, r.Why)).ToList(),
            };

            result[result.IndexOf(first)] = one;
            foreach (var other in members.Skip(1)) result.Remove(other);
        }

        return result;
    }

    private static readonly Dictionary<string, int> KindOrders =
        WaitingKinds.All.Select((kind, at) => (kind, at)).ToDictionary(k => k.kind, k => k.at);

    private static int KindOrder(string kind) => KindOrders.GetValueOrDefault(kind, int.MaxValue);

    // ---- The rows ----

    private static IEnumerable<Row> QuestionRows(AttentionDto read)
    {
        // A look-back is a question the work already went ahead on: nothing waits on it. The exception is one
        // the board settled at build: the work was built and stands in review, but its merge waits on a person.
        foreach (var q in read.Questions.Where(q => !q.LookBack || Questions.HoldsMerge(q)))
        {
            var options = q.Options is { Count: > 0 };
            var settled = Questions.HoldsMerge(q);
            yield return new Row(
                options ? WaitingKinds.QuestionOptions : WaitingKinds.QuestionProse, q.IssueKey, null, q.IssueTitle,
                settled ? $"Keep or overturn the board's decision on {q.IssueKey}."
                    : options ? $"Pick an option for the question on {q.IssueKey}." : $"Answer the question on {q.IssueKey}.",
                FirstLine(q.Body), settled ? q.SettledAt : q.AskedAt, WaitingClearers.Person);
        }
    }

    private static IEnumerable<Row> CloseRows(AttentionDto read)
    {
        foreach (var n in read.NoCodeHeld ?? [])
            yield return new Row(WaitingKinds.Close, n.Key, null, n.Title, $"Close {n.Key}, or send it back.", n.Reason, null, WaitingClearers.Approver);

        foreach (var l in read.LandingHeld ?? [])
            yield return new Row(WaitingKinds.Close, l.Key, null, l.Title, $"Close {l.Key}, or send it back.", l.Sentence, null, WaitingClearers.Approver);
    }

    private static IEnumerable<Row> StalledRows(AttentionDto read)
    {
        foreach (var s in (read.Stalled ?? []).Where(s => s.Kind == StalledKinds.Person))
            yield return new Row(
                WaitingKinds.Stalled, s.Key, null, s.Title, $"Resume {s.Key}, or take it off the board.",
                s.Sentence ?? s.StalledWhy ?? (s.Held ? "It is held until somebody releases it." : "The board will not resume it."),
                s.StalledAt, WaitingClearers.Person);
    }

    private static IEnumerable<Row> ReviewRows(AttentionDto read)
    {
        foreach (var r in read.Reviews)
            yield return new Row(
                WaitingKinds.Review, r.Key, null, r.Title, $"Review the pull request for {r.Key} and approve it, or send it back.",
                r.HeldSentence ?? "Its pull request waits for a person to review it.", null, WaitingClearers.Approver);
    }

    private async Task<IEnumerable<Row>> AmbitionRowsAsync(ScanLoad load, CancellationToken ct)
    {
        var ready = await new AmbitionReads(db, actors, time).ReadyAsync(load.Statuses, load.Playbooks, ct);

        return ready.Select(a =>
        {
            var key = IssueKey.Format(a.ProjectKey, a.Number);
            return new Row(
                WaitingKinds.Ambition, key, a.ProjectKey, a.Title, $"Start the ambition {key}.",
                "It has capabilities, and nothing runs until a person starts it.", null, WaitingClearers.Approver);
        });
    }

    private async Task<IEnumerable<Row>> ProposalRowsAsync(PriorityTree tree, CancellationToken ct)
    {
        // The proposals' own query filter keeps each to the reader's projects, and a proposal that names no ticket
        // to a reader whose scope is not narrowed.
        var pending = await db.PlaybookProposals.AsNoTracking()
            .Where(p => p.State == EfHatchPlaybookProposal.Pending)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Reason, p.CreatedAt, p.IssueId })
            .ToListAsync(ct);

        return pending.Select(p =>
        {
            var key = p.IssueId is { } issueId ? tree.KeyOf(issueId) : null;
            return new Row(
                WaitingKinds.Proposal, key, null, key is null ? $"Playbook proposal {p.Id}" : null,
                "Apply the playbook proposal on the Playbooks page, or reject it.", FirstLine(p.Reason), p.CreatedAt,
                key is null ? WaitingClearers.Admin : WaitingClearers.Person);
        });
    }

    private static IEnumerable<Row> HumanWorkRows(AttentionDto read)
    {
        foreach (var h in read.HumanWork ?? [])
            yield return new Row(
                WaitingKinds.HumanWork, h.Key, null, h.Title,
                h.Note?.Do is { Length: > 0 } doing ? doing : $"{h.Title} - nobody has written what to do.",
                "It is human work, so no runner takes it.", null, WaitingClearers.Person,
                Minutes: h.Note?.Minutes, With: h.Note?.With);
    }

    /// <summary>The goose's findings, the goose itself, the backups, a stopped train and a failing trunk.</summary>
    private static IEnumerable<Row> AttentionRows(AttentionDto read)
    {
        // A finding with a bug filed is already on the board as work; it waits on no person.
        foreach (var f in (read.Findings ?? []).Where(f => f.BugIssueKey is null))
            yield return new Row(
                WaitingKinds.GooseFinding, f.IssueKey, f.ProjectKey, f.IssueKey is null ? $"Goose finding: {f.Check}" : null,
                "File a bug for the finding, or fix what it names.", f.Sentence, f.BeganAt, WaitingClearers.Person,
                FindingId: f.Id);

        if (read.Goose is { Stopped: true } goose)
            yield return new Row(
                WaitingKinds.GooseStopped, null, null, "The goose", "Restart the goose.",
                goose.LastSweepAt is { } at
                    ? $"Its last sweep was at {at:u}, and it sweeps every {goose.IntervalSeconds} seconds."
                    : $"No sweep is stored, and it sweeps every {goose.IntervalSeconds} seconds.",
                goose.LastSweepAt, WaitingClearers.Admin);

        if (read.Backup is { } backup)
            yield return new Row(
                WaitingKinds.Backup, null, null, "Backups", "Run a backup, or fix what stops it.", backup.Sentence,
                backup.LastSuccessfulAt, WaitingClearers.Person);

        foreach (var t in read.TrainStalled ?? [])
            yield return new Row(
                WaitingKinds.TrainStalled, t.HeadKey, t.ProjectKey, null, $"Restart the merge train of {t.ProjectKey}.",
                t.Reason is { Length: > 0 } reason ? FirstLine(reason) : "Every runner that could drive it has passed it over.",
                t.At, WaitingClearers.Admin);

        foreach (var t in (read.TrunkBuilds ?? []).Where(t => t.FixIssueKey is null))
            yield return new Row(
                WaitingKinds.TrunkFailing, null, t.ProjectKey, $"The {t.Trunk} trunk of {t.Canonical}",
                $"File a fix for the failing {t.Trunk} trunk of {t.Canonical}.",
                t.Failing.Count > 0
                    ? $"{string.Join(", ", t.Failing.Select(c => c.Name))} fails at {Short(t.Sha)} and nobody is fixing it."
                    : $"It fails at {Short(t.Sha)} and nobody is fixing it.",
                t.FailingSince ?? t.ShaSince, WaitingClearers.Person);
    }

    private async Task<IEnumerable<Row>> RunnerRowsAsync(AttentionDto read, CancellationToken ct)
    {
        var failures = read.RunnerFailures ?? [];
        if (failures.Count == 0) return [];

        // A failing runner is its owner's to fix, and an admin's where it has none - as the attention read sends it.
        var owners = new Dictionary<string, Guid?>(StringComparer.Ordinal);
        foreach (var runner in await Runner.JoinAsync(db, keys, ct)) owners.TryAdd(runner.Name, runner.OwnerPersonId);

        return failures.Select(f =>
        {
            var owner = owners.GetValueOrDefault(f.Name);
            return new Row(
                WaitingKinds.RunnerFailing, null, null, $"The runner {f.Name}", $"Fix the runner {f.Name}.",
                string.IsNullOrWhiteSpace(f.Why) ? f.Kind : $"{f.Kind}: {FirstLine(f.Why)}", f.BeganAt,
                owner is null ? WaitingClearers.Admin : WaitingClearers.Person, owner);
        });
    }

    private async Task<IEnumerable<Row>> StuckRowsAsync(CancellationToken ct)
    {
        // A house-wide scan: a ticket in a project this reader cannot see is not listed.
        if (await stuck.ReadAsync(ct) is not { } read) return [];

        return read.Rows
            .Where(r => db.CanSeeProject(r.ProjectId))
            .Select(r => new Row(WaitingKinds.Stuck, r.Key, null, r.Title, $"Unstick {r.Key}.", r.Reason, r.Began, WaitingClearers.Person));
    }

    // ---- Who can clear it ----

    /// <summary>
    /// What the person may clear: the caller, else the owner of the key the caller holds. A person's own role and
    /// project memberships are read once. <see cref="ProjectAccess"/> answers for the caller and never for a key,
    /// so the roles are asked here and judged by the rule it applies, <see cref="SetterAuthority.Approves"/>.
    /// </summary>
    private async Task<Func<Row, string?, bool>> MayClearAsync(Dictionary<string, int> projects, Named? named, CancellationToken ct)
    {
        // The wall-off local person has no row and may clear all; a named person with none otherwise clears nothing.
        if (named is { Person: null }) return (_, _) => named.Id == LocalCaller.PersonId;

        var person = named?.Person ?? await caller.PersonAsync(ct) ?? (await caller.ApiKeyAsync(ct))?.Owner;
        if (person is null) return (_, _) => false;

        var roles = (await db.ProjectMembers.AsNoTracking()
                .Where(m => m.PersonId == person.Id)
                .Select(m => new { m.ProjectId, m.Role })
                .ToListAsync(ct))
            .GroupBy(m => m.ProjectId)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Role).ToHashSet());

        bool Holds(string? projectKey, string role) =>
            projectKey is not null && projects.TryGetValue(projectKey, out var id) && roles.TryGetValue(id, out var held) && held.Contains(role);

        var admin = person.Role >= PersonRole.Admin;

        return (row, projectKey) => row.ClearedBy switch
        {
            WaitingClearers.Approver => SetterAuthority.Approves(Holds(projectKey, ProjectMemberRole.Owner), Holds(projectKey, ProjectMemberRole.Approver)),
            // A stopped train is restarted by an admin or the project's owner, as its route says.
            WaitingClearers.Admin => admin || (row.Kind == WaitingKinds.TrainStalled && Holds(projectKey, ProjectMemberRole.Owner)),
            _ => row.OnlyFor is not { } only || only == person.Id,
        };
    }

    // ---- Words ----

    /// <summary>The first line that says anything, cut to a sentence's length.</summary>
    private static string FirstLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 160 ? line[..160].TrimEnd() + "." : line;
    }

    private static string Short(string sha) => sha.Length > 8 ? sha[..8] : sha;
}
