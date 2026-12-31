using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One question that settled without the person while they were away.</summary>
/// <param name="Keepable">Whether <em>Keep all</em> may still answer it: a look back, not overturned.</param>
public sealed record AwayReturnDecided(
    long QuestionId, string IssueKey, string IssueTitle, string WentAheadOn, string DecidedBy, bool Keepable);

/// <summary>One ticket that reached a terminal column while the person was away.</summary>
public sealed record AwayReturnLanded(string IssueKey, string IssueTitle);

/// <summary>
/// One thing that still waits once the person is back: a question or a stuck ticket (<paramref name="Key"/>
/// set, <paramref name="Url"/> left for the content to fill in from it), or a failing runner
/// (<paramref name="Key"/> null, <paramref name="Url"/> its own page).
/// </summary>
public sealed record AwayReturnWaiting(string? Key, string Sentence, string? Url = null);

/// <summary>What <see cref="AwayReturnJob"/>'s message says - see docs/hatch-in-slack.md, "While you are away".</summary>
public sealed record AwayReturnRead(
    IReadOnlyList<AwayReturnDecided> Decided, IReadOnlyList<AwayReturnLanded> Landed, IReadOnlyList<AwayReturnWaiting> StillWaits);

/// <summary>
/// What a person missed while away: read-only, for <see cref="AwayReturnJob"/> to build the one message a
/// return sends. <see cref="ReadAsync"/> takes no lock and writes nothing.
/// </summary>
public sealed class AwayReturnReader(HatchContext db, Waiting waiting, IAuthService keys, ChatLinks links)
{
    public async Task<AwayReturnRead> ReadAsync(
        Guid personId, string personName, DateTimeOffset from, DateTimeOffset to,
        IReadOnlyList<int> projectIds, CancellationToken ct)
    {
        if (projectIds.Count == 0) return new AwayReturnRead([], [], []);

        return new AwayReturnRead(
            await DecidedAsync(personName, from, to, projectIds, ct),
            await LandedAsync(from, to, projectIds, ct),
            await StillWaitsAsync(personId, projectIds, ct));
    }

    /// <summary>
    /// Every question on these projects that settled by the clock with no answer in the window, or whose
    /// first answer in the window was a key's or another person's - the away person's own answers are left
    /// out, by name against the roster. One entry per question.
    /// </summary>
    private async Task<List<AwayReturnDecided>> DecidedAsync(
        string personName, DateTimeOffset from, DateTimeOffset to, IReadOnlyList<int> projectIds, CancellationToken ct)
    {
        var candidates = await db.Comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question && c.AskedAgainId == null && projectIds.Contains(c.Issue!.ProjectId))
            .Select(c => new
            {
                c.Id,
                c.Level,
                c.Options,
                c.SettledAt,
                c.SettledOn,
                c.OverturnedAt,
                ProjectKey = c.Issue!.Project!.Key,
                c.Issue.Number,
                c.Issue.Title,
                IsTerminal = c.Issue.Status!.IsTerminal,
            })
            .ToListAsync(ct);
        if (candidates.Count == 0) return [];

        var ids = candidates.Select(c => c.Id).ToList();
        var answers = (await db.Comments.AsNoTracking()
                .Where(a => a.AnswersId != null && ids.Contains(a.AnswersId.Value))
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
                .Select(a => new { QuestionId = a.AnswersId!.Value, a.Author, a.AuthorKind, a.Body, a.CreatedAt })
                .ToListAsync(ct))
            .ToLookup(a => a.QuestionId);

        var result = new List<AwayReturnDecided>();
        foreach (var c in candidates)
        {
            var given = answers[c.Id].ToList();
            var first = given.FirstOrDefault();

            string wentAheadOn;
            string decidedBy;

            if (first is null)
            {
                if (c.SettledAt is not { } settledAt || settledAt < from || settledAt > to) continue;

                wentAheadOn = c.SettledOn ?? Questions.ReadOptions(c.Options)?.FirstOrDefault(o => o.Recommended)?.Label ?? "";
                decidedBy = "the question clock";
            }
            else
            {
                if (first.CreatedAt < from || first.CreatedAt > to) continue;
                if (first.AuthorKind != ActorKind.Key && string.Equals(first.Author, personName, StringComparison.Ordinal))
                    continue;

                wentAheadOn = Questions.FirstLine(first.Body);
                decidedBy = first.AuthorKind == ActorKind.Key ? "a session" : first.Author;
            }

            if (wentAheadOn.Length == 0) continue;

            var lookBack = Questions.IsLookBack(
                c.Level, c.IsTerminal, given.Select(g => g.AuthorKind).ToList(), c.SettledAt is not null);

            result.Add(new AwayReturnDecided(
                c.Id, IssueKey.Format(c.ProjectKey, c.Number), c.Title, wentAheadOn, decidedBy, lookBack && c.OverturnedAt is null));
        }

        return result.OrderBy(d => d.IssueKey, StringComparer.Ordinal).ThenBy(d => d.QuestionId).ToList();
    }

    /// <summary>
    /// Every issue on these projects, now terminal, that closed in the window through a merge or a landing on
    /// the trunk - never one a person closed by hand with no code behind it.
    /// </summary>
    private async Task<List<AwayReturnLanded>> LandedAsync(
        DateTimeOffset from, DateTimeOffset to, IReadOnlyList<int> projectIds, CancellationToken ct)
    {
        var closed = await db.Issues.AsNoTracking()
            .Where(i => projectIds.Contains(i.ProjectId) && i.Status!.IsTerminal
                && i.ClosedAt != null && i.ClosedAt >= from && i.ClosedAt <= to)
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.Title })
            .ToListAsync(ct);
        if (closed.Count == 0) return [];

        var ids = closed.Select(c => c.Id).ToList();

        var merged = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged && e.At >= from && e.At <= to)
                .Select(e => new { e.IssueId, e.Payload })
                .ToListAsync(ct))
            .Where(e => Ballot.MarkedMerged(e.Payload))
            .Select(e => e.IssueId)
            .ToHashSet();

        var landed = await db.Landings.AsNoTracking()
            .Where(l => ids.Contains(l.IssueId) && l.RecordedAt >= from && l.RecordedAt <= to)
            .Select(l => l.IssueId)
            .ToListAsync(ct);
        merged.UnionWith(landed);

        return closed.Where(c => merged.Contains(c.Id))
            .Select(c => new AwayReturnLanded(IssueKey.Format(c.ProjectKey, c.Number), c.Title))
            .OrderBy(l => l.IssueKey, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Every question still holding and every stuck ticket on these projects, and every open failure of a
    /// runner this person owns, whatever project it last failed in.
    /// </summary>
    private async Task<List<AwayReturnWaiting>> StillWaitsAsync(
        Guid personId, IReadOnlyList<int> projectIds, CancellationToken ct)
    {
        var read = await waiting.ReadAsync(false, projectIds, ct);
        var result = read.Items
            .Where(i => i.Kind is WaitingKinds.QuestionOptions or WaitingKinds.QuestionProse or WaitingKinds.Stuck)
            .Select(i => new AwayReturnWaiting(i.Key, i.Do))
            .ToList();

        var owners = (await Runner.JoinAsync(db, keys, ct))
            .Where(r => r.Key is not null)
            .ToDictionary(r => r.Key!.Id, r => (r.Name, r.OwnerPersonId));

        var failing = await db.RunnerFailures.AsNoTracking()
            .Where(f => f.EndedAt == null)
            .Select(f => f.ApiKeyId)
            .Distinct()
            .ToListAsync(ct);

        result.AddRange(failing
            .Where(id => owners.TryGetValue(id, out var owner) && owner.OwnerPersonId == personId)
            .Select(id => new AwayReturnWaiting(null, $"Fix the runner {owners[id].Name}.", links.Runner(owners[id].Name))));

        return result;
    }
}
