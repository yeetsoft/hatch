using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which tickets are parked, since when and by whom - what <c>parked</c> is on a card and on an issue.
/// A ticket is parked when it is paused (<see cref="PriorityTree.Pause"/>: the project's, its own or an
/// ancestor's) and stands in a column the board draws that is not a done column. One test and one
/// reading for the board, the cards and the issue, so they cannot disagree about it.
/// </summary>
/// <remarks>
/// A ticket that is not parked reads nothing. Parked tickets cost three statements for the whole batch at
/// most: the priority changes of the tickets whose level it is, the question those tickets wait for, and the
/// paused projects' own rows. Who set a
/// level is resolved through the actor directory, which a read already holds.
/// </remarks>
internal static class ParkedRead
{
    /// <summary>One parked ticket as read: the key of the ancestor is still here, for <see cref="Shown"/> to hide from a reader who may not see it.</summary>
    internal sealed record Raw(
        string Pause, string? FromKey, DateTimeOffset Since, string? By,
        string? WaitsForBody = null, string? WaitsForIssueKey = null, bool WaitsFor = false,
        DateTimeOffset? LookAgainOn = null,
        DateTimeOffset? WaitsForAnsweredAt = null, string? WaitsForAnsweredBy = null, string? WaitsForAnsweredBody = null);

    /// <summary>What the read needs of a ticket: its id, its column and when it was filed.</summary>
    internal readonly record struct Subject(long Id, int StatusId, DateTimeOffset CreatedAt);

    /// <summary>The ids of the columns a parked ticket may stand in: drawn, and not done.</summary>
    internal static HashSet<int> Standing(IEnumerable<EfHatchStatus> statuses) =>
        statuses.Where(s => !s.IsTerminal && !s.IsDeferred).Select(s => s.Id).ToHashSet();

    /// <summary>
    /// The parked tickets among <paramref name="subjects"/>, by id. A ticket that is not parked has no entry.
    /// </summary>
    public static async Task<Dictionary<long, Raw>> ForAsync(
        HatchContext db, IActorDirectory actors, PriorityTree tree, IReadOnlyList<EfHatchStatus> statuses,
        IEnumerable<Subject> subjects, CancellationToken ct,
        IReadOnlyDictionary<int, (string Level, string? By, DateTimeOffset? At)>? knownProjects = null)
    {
        var standing = Standing(statuses);
        Func<long, bool>? projectPaused = knownProjects is null ? null
            : id => knownProjects.TryGetValue(tree.ProjectOf(id), out var p) && p.Level == ProjectPriorities.Paused;
        var parked = new List<(Subject Subject, PriorityTree.PauseSource Pause)>();
        foreach (var subject in subjects)
            if (standing.Contains(subject.StatusId) && tree.Pause(subject.Id, projectPaused) is { } pause)
                parked.Add((subject, pause));

        var result = new Dictionary<long, Raw>(parked.Count);
        if (parked.Count == 0) return result;

        // The priority changes of the tickets whose level pauses another, whatever project they are in: a
        // parent the reader cannot see still parks a card they can. Only the time and the name leave.
        var sources = parked.Where(p => p.Pause.IssueId is not null).Select(p => p.Pause.IssueId!.Value).Distinct().ToList();
        var trail = sources.Count == 0
            ? Enumerable.Empty<PauseHistory.Change>().ToLookup(c => c.IssueId)
            : await PauseTrail.ReadAsync(db, sources, ct);

        // The question each of those tickets waits for: its words and the ticket it is asked on. Read past the
        // reader's scope as the trail is, and hidden by Shown where the reader may not see the ticket it is on.
        var questionRows = sources.Count == 0
            ? []
            : await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(i => sources.Contains(i.Id) && i.WaitsForQuestionId != null)
                .Select(i => new
                {
                    i.Id,
                    i.WaitsForQuestion!.Body,
                    i.WaitsForQuestion!.IssueId,
                    i.LookAgainOn,
                    Answer = i.WaitsForQuestion!.AnsweredBy
                        .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
                        .Select(a => new { a.CreatedAt, a.Author, a.Body }).FirstOrDefault(),
                })
                .ToListAsync(ct);
        var questions = questionRows.ToDictionary(q => q.Id, q => (q.Body, Key: tree.KeyOf(q.IssueId), q.LookAgainOn, q.Answer));

        var projectIds = parked.Where(p => p.Pause.IssueId is null).Select(p => tree.ProjectOf(p.Subject.Id)).Distinct().ToList();
        var projects = projectIds.Count == 0
            ? []
            : knownProjects is not null
                ? knownProjects.ToDictionary(p => p.Key, p => (p.Value.By, p.Value.At))
                : await db.Projects.BoardsOnly().AsNoTracking()
                .Where(p => projectIds.Contains(p.Id))
                .Select(p => new { p.Id, p.PriorityBy, p.PriorityAt })
                .ToDictionaryAsync(p => p.Id, p => (p.PriorityBy, p.PriorityAt), ct);

        foreach (var (subject, pause) in parked)
        {
            DateTimeOffset since;
            string? by;
            string? fromKey = null;
            var waits = false;
            string? waitsBody = null, waitsKey = null;
            DateTimeOffset? answeredAt = null, lookAgain = null;
            string? answeredBy = null, answeredBody = null;

            if (pause.IssueId is not { } source)
            {
                var (priorityBy, priorityAt) = projects.GetValueOrDefault(tree.ProjectOf(subject.Id));
                since = priorityAt ?? subject.CreatedAt;
                by = priorityBy;
            }
            else
            {
                // The newest change to paused, else the ticket was filed paused and was parked when it was filed.
                var began = trail[source]
                    .Where(c => c.To == PriorityLevels.Paused)
                    .OrderBy(c => c.At).ThenBy(c => c.EventId)
                    .LastOrDefault();
                since = began?.At ?? (source == subject.Id ? subject.CreatedAt : tree.Health(source)?.CreatedAt ?? subject.CreatedAt);

                var setter = tree.PrioritySetter(source);
                by = setter is { } person && await actors.ResolveAsync(ActorKind.Person, person, ct) is { } actor
                    ? actor.Name
                    : began?.By;
                if (pause.Kind == ParkedPauses.Ancestor) fromKey = tree.KeyOf(source);
                if (questions.TryGetValue(source, out var question))
                {
                    (waits, waitsBody, waitsKey, lookAgain) = (true, question.Body, question.Key, question.LookAgainOn);
                    if (question.Answer is not null)
                        (answeredAt, answeredBy, answeredBody) = (question.Answer.CreatedAt, question.Answer.Author, question.Answer.Body);
                }
            }

            // Never before the ticket was filed: an ancestor's pause may be older than the ticket.
            if (since < subject.CreatedAt) since = subject.CreatedAt;
            result[subject.Id] = new Raw(
                pause.Kind, fromKey, since, string.IsNullOrWhiteSpace(by) ? null : by, waitsBody, waitsKey, waits,
                lookAgain, answeredAt, answeredBy, answeredBody);
        }

        return result;
    }

    /// <summary>
    /// What this reader is told of a parked ticket. An ancestor the reader may not see is still named as the
    /// pause, with no key and no name: what leaves is that it is paused, never whose it is. The same goes for
    /// the question it waits for: where the reader may not see the ticket the question is asked on, only that
    /// it waits leaves - no key, no words.
    /// </summary>
    public static ParkedDto? Shown(Raw? raw, Disclosure disclosed)
    {
        if (raw is null) return null;
        var waitsFor = WaitsForShown(raw, disclosed);
        var day = IssueMoment.Format(raw.LookAgainOn, false);
        if (raw.Pause != ParkedPauses.Ancestor) return new ParkedDto(raw.Pause, null, raw.Since, raw.By, waitsFor, day);

        var from = disclosed.Key(DisclosedValues.Parked, raw.FromKey);
        var hidden = from is null && raw.FromKey is not null;
        return new ParkedDto(raw.Pause, from, raw.Since, hidden ? null : raw.By, waitsFor, hidden ? null : day);
    }

    private static ParkedWaitsForDto? WaitsForShown(Raw raw, Disclosure disclosed)
    {
        if (!raw.WaitsFor) return null;
        var key = disclosed.Key(DisclosedValues.WaitsFor, raw.WaitsForIssueKey);
        var answered = raw.WaitsForAnsweredAt is { } at
            ? new ParkedAnsweredDto(at, key is null ? null : raw.WaitsForAnsweredBy, key is null ? null : raw.WaitsForAnsweredBody)
            : null;
        return key is null ? new ParkedWaitsForDto(null, null, answered) : new ParkedWaitsForDto(key, raw.WaitsForBody, answered);
    }
}
