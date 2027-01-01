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
/// <see cref="ParkedOnBallot"/> finds them, with the parked tickets whose day has come; this says what a card
/// says of a split and takes the mark off. Neither <see cref="Questions.WaitingAsync"/> nor anything that reads it knows of
/// them, so a split nobody has seen holds no limit and lights nothing but the Ballot's own row.
/// </remarks>
public static class SplitUnseen
{
    /// <summary>
    /// What each card says of its split, by question id. The ticket it was split from is named only where the
    /// reader can see it, and the key the history holds is never sent for it.
    /// </summary>
    public static async Task<Dictionary<long, BallotSplitDto>> DescribeAsync(
        HatchContext db, IReadOnlyCollection<ParkedOnBallot.Listed> splits, CancellationToken ct)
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
