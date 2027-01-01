using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The questions waiting on a person, read as a tree: each under the chain of
/// issues that encloses it, so an operator answering a batch can see which
/// epic and story the decision belongs to without walking parents one request
/// at a time.
///
/// What is waiting is <see cref="Questions.WaitingAsync"/>'s answer, read and never
/// restated here, less the questions on a parked issue (<see cref="PriorityTree.IsParked"/>),
/// which wait on nobody until it comes back - but for the ones a session parked and nobody has seen, and the
/// ones whose day to look again has come (<see cref="ParkedOnBallot"/>). The tree is only the issues on the way up from a question,
/// so a read scoped to a handful of questions loads a handful of issues, not
/// the tracker the way <see cref="Rollup"/> does.
/// </summary>
public static class Ballot
{
    /// <summary>The longest an excerpt runs before it is cut, full stop not counted.</summary>
    private const int ExcerptLength = 300;

    /// <summary>The most non-blank lines of a description an excerpt takes.</summary>
    private const int ExcerptLines = 3;

    private sealed record Row(
        long Id, long? ParentId, string ProjectKey, int Number, string Type, string Title, string Description, string Specification, bool IsTerminal);

    /// <param name="projectIds">Narrows to the questions asked in these projects; empty is every project.</param>
    public static async Task<BallotDto> BuildAsync(
        HatchContext db, IActorDirectory actors, TimeProvider time, List<int> projectIds, CancellationToken ct)
    {
        var source = (await Questions.WaitingAsync(db, ct)).NotForSplit();
        if (projectIds.Count > 0) source = source.Where(c => projectIds.Contains(c.Issue!.ProjectId));

        var leafIds = await source.Select(c => c.IssueId).Distinct().ToListAsync(ct);
        var listed = await ParkedOnBallot.ReadAsync(db, time.GetUtcNow(), ct);
        if (leafIds.Count == 0 && listed.Count == 0) return new BallotDto([], []);

        var priorities = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var parked = leafIds.Where(priorities.IsParked).ToList();
        if (parked.Count > 0)
        {
            leafIds = leafIds.Except(parked).ToList();
            source = source.Where(c => !parked.Contains(c.IssueId));
        }

        // Added back after the parked ones are gone: the splits nobody has seen, and the days that have come.
        var cards = ParkedOnBallot.Cards(listed, priorities.IsParked);
        if (cards.Count > 0)
        {
            var cardQuestionIds = cards.Keys.ToList();
            var parkedSource = db.Comments.AsNoTracking().Where(c => cardQuestionIds.Contains(c.Id));
            if (projectIds.Count > 0) parkedSource = parkedSource.Where(c => projectIds.Contains(c.Issue!.ProjectId));

            var shown = await parkedSource.Select(c => new { c.Id, c.IssueId }).ToListAsync(ct);
            cards = shown.ToDictionary(c => c.Id, c => cards[c.Id]);
            leafIds = leafIds.Union(shown.Select(c => c.IssueId)).ToList();
            source = source.Union(parkedSource);
        }

        if (leafIds.Count == 0) return new BallotDto([], []);

        var questions = await Questions.ProjectAsync(db, source, ct, time: time, actors: actors);
        if (questions.Count == 0) return new BallotDto([], []);

        // A level at a time, upward: the ids not yet loaded are the parents the
        // last level named. There are no cycles, so this ends at the roots.
        var rows = new Dictionary<long, Row>();
        var level = leafIds;
        while (level.Count > 0)
        {
            var loaded = await db.Issues.AsNoTracking()
                .Where(i => level.Contains(i.Id))
                .Select(i => new Row(
                    i.Id, i.ParentId, i.Project!.Key, i.Number, i.Type, i.Title, i.Description, i.Specification, i.Status!.IsTerminal))
                .ToListAsync(ct);

            foreach (var row in loaded) rows[row.Id] = row;

            level = loaded
                .Where(r => r.ParentId is not null && !rows.ContainsKey(r.ParentId.Value))
                .Select(r => r.ParentId!.Value)
                .Distinct()
                .ToList();
        }

        var idByKey = rows.Values.ToDictionary(r => IssueKey.Format(r.ProjectKey, r.Number), r => r.Id);
        questions = await WithParkedTimeAsync(db, priorities, questions, idByKey, time.GetUtcNow(), ct);
        var questionsByIssue = questions
            .GroupBy(q => idByKey[q.IssueKey])
            .ToDictionary(g => g.Key, g => g.ToList());
        var childrenByParent = rows.Values
            .Where(r => r.ParentId is not null)
            .GroupBy(r => r.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());

        // From the two texts the rows above already carry, so pictures cost no statement.
        var pictures = rows.Values.ToDictionary(r => r.Id, r => TicketPictures.Of(r.Specification, r.Description));

        // Ordering only, never on the wire: the question that has waited
        // longest anywhere beneath a node decides where the node sits.
        var oldest = new Dictionary<long, (DateTimeOffset At, long Id)>();
        (DateTimeOffset At, long Id) OldestBeneath(long id)
        {
            if (oldest.TryGetValue(id, out var known)) return known;

            var best = (At: DateTimeOffset.MaxValue, Id: long.MaxValue);
            if (questionsByIssue.TryGetValue(id, out var own))
                best = (own[0].AskedAt, own[0].Id);

            foreach (var child in childrenByParent.GetValueOrDefault(id, []))
            {
                var candidate = OldestBeneath(child);
                if (candidate.CompareTo(best) < 0) best = candidate;
            }

            return oldest[id] = best;
        }

        BallotNodeDto Node(Row row) => new(
            IssueKey.Format(row.ProjectKey, row.Number),
            row.ProjectKey,
            row.Type,
            row.Title,
            Excerpt(IssueTexts.Chosen(row.Description, row.Specification)),
            row.IsTerminal,
            Ordered(childrenByParent.GetValueOrDefault(row.Id, [])).Select(id => Node(rows[id])).ToList(),
            questionsByIssue.GetValueOrDefault(row.Id, []),
            pictures[row.Id]);

        IEnumerable<long> Ordered(IEnumerable<long> ids) => ids.OrderBy(OldestBeneath);

        var roots = Ordered(rows.Values.Where(r => r.ParentId is null).Select(r => r.Id));
        return new BallotDto(
            roots.Select(id => Node(rows[id])).ToList(),
            await OrderedAsync(db, actors, priorities, questions, idByKey, pictures, cards, ct));
    }

    /// <summary>
    /// Each question with the time its issue was paused since it was asked, so a wait can be counted without
    /// it. <see cref="QuestionDto.AskedAt"/> is left as it was. One read however many questions there are.
    /// </summary>
    private static async Task<List<QuestionDto>> WithParkedTimeAsync(
        HatchContext db, PriorityTree tree, List<QuestionDto> questions, Dictionary<string, long> idByKey,
        DateTimeOffset now, CancellationToken ct)
    {
        var pauses = await PauseTrail.ForAsync(
            db, tree, questions.Select(q => idByKey[q.IssueKey]).Distinct().ToList(), ct, questions.Min(q => q.AskedAt));

        return questions
            .Select(q => q with { ParkedSeconds = (long)pauses.Between(idByKey[q.IssueKey], q.AskedAt, now).TotalSeconds })
            .ToList();
    }

    /// <summary>
    /// The questions as one list, in the order to answer them: the one holding
    /// the most work first, then the strictest level, then the oldest asked.
    /// The parked cards follow, the oldest first - by the day a person chose,
    /// else by when a session split the ticket - and then the look-backs,
    /// oldest first - the work already went ahead on those.
    /// </summary>
    private static async Task<List<BallotQuestionDto>> OrderedAsync(
        HatchContext db, IActorDirectory actors, PriorityTree priorities, List<QuestionDto> questions,
        Dictionary<string, long> idByKey,
        Dictionary<long, IReadOnlyList<PictureDto>> pictures, Dictionary<long, ParkedOnBallot.Card> cards,
        CancellationToken ct)
    {
        // What a question holds is WaitingGraph's answer, read once for the house: the same code the
        // waiting list counts by, so the two cannot disagree. It follows `depends` and reads past the
        // reader's scope, so a count can include tickets the reader cannot see - as a number, never a name.
        var graph = await WaitingGraph.LoadAsync(db, ct);
        var holds = questions
            .Select(q => idByKey[q.IssueKey])
            .Distinct()
            .ToDictionary(id => id, id => graph.Held(id, question: true).Count);

        // A marked question is drawn and ordered as one, whether or not a key's answer also makes it a look back.
        bool LooksBack(QuestionDto q) => q.LookBack && !cards.ContainsKey(q.Id);

        var lookBackIds = questions.Where(LooksBack).Select(q => idByKey[q.IssueKey]).Distinct().ToList();
        var standing = await LookBackStandingAsync(db, lookBackIds, ct);
        var described = await SplitUnseen.DescribeAsync(
            db, cards.Values.Where(c => c.Split is not null).Select(c => c.Split!).ToList(), ct);
        var lookAgains = await LookAgainAsync(db, actors, priorities, graph, cards, ct);

        BallotQuestionDto Entry(QuestionDto q)
        {
            var id = idByKey[q.IssueKey];
            if (cards.ContainsKey(q.Id))
                return new BallotQuestionDto(
                    q, holds[id], pictures[id],
                    Split: described.GetValueOrDefault(q.Id), LookAgain: lookAgains.GetValueOrDefault(q.Id));
            if (!q.LookBack) return new BallotQuestionDto(q, holds[id], pictures[id]);

            var (status, closedAt, merged, landings) = standing[id];
            return new BallotQuestionDto(
                q,
                holds[id],
                pictures[id],
                Questions.WentAheadOn(q),
                status,
                closedAt,
                merged,
                landings);
        }

        // Those that hold work, then the parked cards, then the look-backs.
        bool Holding(QuestionDto q) => !q.LookBack && !cards.ContainsKey(q.Id);

        return questions
            .OrderBy(q => cards.ContainsKey(q.Id) ? 1 : LooksBack(q) ? 2 : 0)
            .ThenBy(q => cards.TryGetValue(q.Id, out var card) ? card.At : DateTimeOffset.MinValue)
            .ThenBy(q => Holding(q) ? -holds[idByKey[q.IssueKey]] : 0)
            .ThenBy(q => Holding(q) ? QuestionLevels.Rank(q.Level) : 0)
            .ThenBy(q => q.AskedAt)
            .ThenBy(q => q.Id)
            .Select(Entry)
            .ToList();
    }

    /// <summary>
    /// What each card whose day has come says, by question id: the ticket with the day, how long it has been
    /// parked and how many open tickets are beneath it. Reads nothing where no day has come.
    /// </summary>
    private static async Task<Dictionary<long, BallotLookAgainDto>> LookAgainAsync(
        HatchContext db, IActorDirectory actors, PriorityTree priorities, WaitingGraph graph,
        Dictionary<long, ParkedOnBallot.Card> cards, CancellationToken ct)
    {
        var due = cards
            .Where(c => c.Value.LookAgain is not null)
            .Select(c => (QuestionId: c.Key, Row: c.Value.LookAgain!))
            .ToList();
        if (due.Count == 0) return [];

        var parked = await ParkedRead.ForAsync(
            db, actors, priorities, priorities.Statuses,
            due.Select(d => new ParkedRead.Subject(d.Row.IssueId, d.Row.StatusId, d.Row.CreatedAt)), ct);

        var result = new Dictionary<long, BallotLookAgainDto>();
        foreach (var (questionId, row) in due)
        {
            if (!parked.TryGetValue(row.IssueId, out var raw) || priorities.KeyOf(row.IssueId) is not { } key) continue;

            result[questionId] = new BallotLookAgainDto(
                key, IssueMoment.Format(row.Day, false)!, raw.Since, graph.OpenBeneath(row.IssueId, question: false).Count);
        }

        return result;
    }

    /// <summary>
    /// What has happened to each issue a look-back is on: its column and
    /// closing time, whether the merged route carried it, and its landings.
    /// Three queries however many look-backs there are.
    /// </summary>
    private static async Task<Dictionary<long, (string Status, DateTimeOffset? ClosedAt, bool Merged, IReadOnlyList<BallotLandingDto> Landings)>>
        LookBackStandingAsync(HatchContext db, List<long> issueIds, CancellationToken ct)
    {
        if (issueIds.Count == 0) return [];

        var issues = await db.Issues.AsNoTracking()
            .Where(i => issueIds.Contains(i.Id))
            .Select(i => new { i.Id, Status = i.Status!.Name, i.ClosedAt })
            .ToListAsync(ct);

        // Parsed here rather than filtered in SQL: a handful of rows, and a
        // JSON containment filter would have to branch on the provider.
        var changes = await db.IssueEvents.AsNoTracking()
            .Where(e => issueIds.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged)
            .Select(e => new { e.IssueId, e.Payload })
            .ToListAsync(ct);
        var merged = changes.Where(e => MarkedMerged(e.Payload)).Select(e => e.IssueId).ToHashSet();

        var landings = await db.Landings.AsNoTracking()
            .Where(l => issueIds.Contains(l.IssueId))
            .OrderBy(l => l.Canonical)
            .Select(l => new { l.IssueId, l.Canonical, l.Sha })
            .ToListAsync(ct);
        var landedOn = landings
            .GroupBy(l => l.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<BallotLandingDto>)g.Select(l => new BallotLandingDto(l.Canonical, l.Sha)).ToList());

        return issues.ToDictionary(
            i => i.Id,
            i => (i.Status, i.ClosedAt, merged.Contains(i.Id), landedOn.GetValueOrDefault(i.Id, [])));
    }

    /// <summary>
    /// Whether a status change's payload carries <c>merged: true</c> and no <c>with</c>: the ticket's own merge,
    /// and not one it was carried in on with its story. A payload that will not parse says no.
    /// </summary>
    internal static bool MarkedMergedAlone(string? payload)
    {
        if (!MarkedMerged(payload)) return false;

        using var doc = JsonDocument.Parse(payload!);
        return !doc.RootElement.TryGetProperty("with", out _);
    }

    /// <summary>
    /// Whether a status change's payload carries <c>merged: true</c>. A payload that will not parse says no.
    /// Internal: <see cref="AwayReturnReader"/> reuses it, so the two cannot come to call different changes a merge.
    /// </summary>
    internal static bool MarkedMerged(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("merged", out var flag)
                && flag.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first three non-blank lines, joined with a newline, and cut to 300
    /// characters with a full stop where it was cut. A character count and
    /// nothing else: markdown is left as written, never rendered or stripped.
    /// </summary>
    internal static string Excerpt(string description)
    {
        var lines = description
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Take(ExcerptLines);

        var text = string.Join('\n', lines);
        return text.Length > ExcerptLength ? text[..ExcerptLength] + "." : text;
    }
}
