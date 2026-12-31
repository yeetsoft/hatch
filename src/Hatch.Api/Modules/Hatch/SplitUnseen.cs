using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The splits a session made that no person has seen, and the question each waits for. A parked question is
/// off the Ballot, because a person who parks work knows. A session does not tell anybody, so a split it made
/// keeps its question there (<see cref="EfHatchIssue.SplitUnseenAt"/>) until a person answers it, leaves it
/// parked or changes the pause.
/// </summary>
/// <remarks>
/// The one place the rule is: <see cref="Ballot"/> lists these, <see cref="AttentionRead"/> counts them, and a
/// person's answer ends them. Neither <see cref="Questions.WaitingAsync"/> nor anything that reads it knows of
/// them, so a split nobody has seen holds no limit and lights nothing but the Ballot's own row.
/// </remarks>
public static class SplitUnseen
{
    /// <param name="IssueId">The marked ticket: the one the split made.</param>
    /// <param name="QuestionIssueId">The ticket the question is on: the marked one, or one that moved under it.</param>
    public sealed record Listed(long IssueId, long QuestionId, long QuestionIssueId, DateTimeOffset MarkedAt);

    /// <summary>
    /// Every marked ticket the reader can see whose question still wants a person: not set aside, answered by no
    /// one but a key, and neither ticket done or shelved. A question a key answered stays listed. Whether the
    /// ticket is parked is the caller's to judge, with <see cref="Parked"/>.
    /// </summary>
    public static async Task<List<Listed>> ReadAsync(HatchContext db, CancellationToken ct) =>
        await (
            from issue in db.Issues.AsNoTracking()
            where issue.SplitUnseenAt != null && !issue.Status!.IsTerminal && !issue.Status!.IsDeferred
            join question in db.Comments.AsNoTracking() on issue.WaitsForQuestionId equals (long?)question.Id
            where question.Kind == EfHatchComment.Question && question.AskedAgainId == null
                && !question.Issue!.Status!.IsTerminal && !question.Issue!.Status!.IsDeferred
                // A null kind is a person, as a row answered before the column existed is.
                && !db.Comments.Any(a => a.AnswersId == question.Id && a.AuthorKind != ActorKind.Key)
            select new Listed(issue.Id, question.Id, question.IssueId, issue.SplitUnseenAt!.Value))
            .ToListAsync(ct);

    /// <summary>
    /// The listed questions whose ticket is parked, by question: the ones only the mark keeps on the Ballot. One
    /// whose ticket is not parked waits on a person in the ordinary way, and is not here to be counted twice.
    /// </summary>
    public static Dictionary<long, Listed> Parked(IEnumerable<Listed> listed, Func<long, bool> isParked) =>
        listed
            .Where(l => isParked(l.QuestionIssueId))
            .GroupBy(l => l.QuestionId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.MarkedAt).ThenBy(l => l.IssueId).First());

    /// <summary>
    /// What each card says of its split, by question id. The ticket it was split from is named only where the
    /// reader can see it, and the key the history holds is never sent for it.
    /// </summary>
    public static async Task<Dictionary<long, BallotSplitDto>> DescribeAsync(
        HatchContext db, IReadOnlyCollection<Listed> splits, CancellationToken ct)
    {
        if (splits.Count == 0) return [];

        var ids = splits.Select(s => s.IssueId).Distinct().ToList();
        var marked = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.FiledFromId, i.CreatedBy })
            .ToDictionaryAsync(i => i.Id, ct);

        var fromIds = marked.Values.Where(i => i.FiledFromId is not null).Select(i => i.FiledFromId!.Value).Distinct().ToList();
        var from = await db.Issues.AsNoTracking()
            .Where(i => fromIds.Contains(i.Id))
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
            .ToDictionaryAsync(i => i.Id, i => IssueKey.Format(i.ProjectKey, i.Number), ct);

        var events = await db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.SplitOff)
            .OrderBy(e => e.Id)
            .Select(e => new { e.IssueId, e.Actor, e.Payload })
            .ToListAsync(ct);

        var made = new Dictionary<long, (string By, int SetAside)>();
        foreach (var e in events)
        {
            if (IssueEventPayload.Parse(e.Payload) is not { ValueKind: JsonValueKind.Object } payload) continue;
            if (!payload.TryGetProperty("role", out var role) || role.ValueKind != JsonValueKind.String || role.GetString() != "new") continue;

            made[e.IssueId] = (e.Actor, payload.TryGetProperty("setAside", out var kept) && kept.TryGetInt32(out var count) ? count : 0);
        }

        return splits.ToDictionary(
            s => s.QuestionId,
            s =>
            {
                var issue = marked[s.IssueId];
                var (by, setAside) = made.TryGetValue(s.IssueId, out var found) ? found : (issue.CreatedBy, 0);
                return new BallotSplitDto(
                    IssueKey.Format(issue.ProjectKey, issue.Number),
                    issue.FiledFromId is { } original ? from.GetValueOrDefault(original) : null,
                    by,
                    setAside);
            });
    }

    /// <summary>
    /// Takes the mark off every ticket waiting for the question <paramref name="questionId"/>, for a person's
    /// answer. Past the query filters, since the answerer need not see the ticket the split made. The caller saves.
    /// </summary>
    public static async Task ClearByAnswerAsync(HatchContext db, long questionId, CancellationToken ct)
    {
        var marked = await db.Issues.IgnoreQueryFilters()
            .Where(i => i.WaitsForQuestionId == questionId && i.SplitUnseenAt != null)
            .ToListAsync(ct);
        foreach (var issue in marked) issue.SplitUnseenAt = null;
    }
}
