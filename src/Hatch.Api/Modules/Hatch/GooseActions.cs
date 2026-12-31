using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the board did by itself that a person may want to look at: the pauses
/// it set on runners and the human-work questions it asked about tickets, read
/// for <c>GET /api/goose/actions</c>. Nothing here is stored for the purpose -
/// it is read off the rows the pause and the question already leave.
/// </summary>
internal static class GooseActions
{
    public const string Pause = "pause";
    public const string Question = "question";
    public const string Standing = "standing";
    public const string Ended = "ended";
    public const string Open = "open";
    public const string Answered = "answered";

    /// <summary>A question the board settled itself, above <c>hold</c>, that nobody has answered.</summary>
    public const string Settled = "settled";

    /// <summary>
    /// Pauses and questions, newest first, a pause before a question at the same instant. A standing pause or open
    /// question is always in; an ended, answered or settled one is in while its end, answer or settling is within
    /// <see cref="GooseSettings.KeepDays"/> of <paramref name="now"/> (zero keeps all).
    /// </summary>
    /// <param name="reach">Which runners the caller may see, from <see cref="RunnerReach.OfAsync"/>.</param>
    public static async Task<IReadOnlyList<GooseActionDto>> ReadAsync(
        HatchContext db, IAuthService keys, (bool All, Guid? PersonId) reach, HatchOptions options,
        DateTimeOffset now, CancellationToken ct)
    {
        var days = GooseSettings.KeepDays(options);
        var cutoff = days > 0 ? now.AddDays(-days) : (DateTimeOffset?)null;

        var rows = new List<(DateTimeOffset At, int Rank, long Id, GooseActionDto Dto)>();
        rows.AddRange(await PausesAsync(db, keys, reach, now, cutoff, ct));
        rows.AddRange(await QuestionsAsync(db, cutoff, ct));

        return rows
            .OrderByDescending(r => r.At)
            .ThenBy(r => r.Rank)
            .ThenByDescending(r => r.Id)
            .Select(r => r.Dto)
            .ToList();
    }

    private static async Task<List<(DateTimeOffset, int, long, GooseActionDto)>> PausesAsync(
        HatchContext db, IAuthService keys, (bool All, Guid? PersonId) reach, DateTimeOffset now,
        DateTimeOffset? cutoff, CancellationToken ct)
    {
        var failures = await db.RunnerFailures.AsNoTracking()
            .Where(f => f.Kind == RunnerFailureKinds.BoardPaused)
            .ToListAsync(ct);
        if (failures.Count == 0) return [];

        var byId = (await keys.ListApiKeysAsync(ct)).ToDictionary(k => k.Id);
        var sessions = await db.RunnerSessions.AsNoTracking()
            .Where(s => s.AgentDownKind == RunnerAgentDownKinds.BoardPaused)
            .ToListAsync(ct);

        var made = new List<(DateTimeOffset, int, long, GooseActionDto)>();
        foreach (var f in failures)
        {
            if (!byId.TryGetValue(f.ApiKeyId, out var key)) continue;
            if (!(reach.All || key.OwnerPersonId == reach.PersonId)) continue;

            var standing = f.EndedAt is null && sessions.Any(s =>
                s.ApiKeyId == f.ApiKeyId && (s.Where ?? "") == f.Where && RunnerSessions.BoardPausedAt(s, now));
            DateTimeOffset? endedAt = standing ? null : f.EndedAt ?? f.LastReportedAt;
            if (endedAt is { } end && cutoff is { } since && end < since) continue;

            var line = string.IsNullOrWhiteSpace(f.Why) ? RunnerFailureWords.Sentence(f.Kind) : f.Why;
            made.Add((f.BeganAt, 0, f.Id, new GooseActionDto(
                Pause, f.BeganAt, standing ? Standing : Ended, line, key.Name, f.Where, endedAt,
                null, null, null, null, null)));
        }

        return made;
    }

    private static async Task<List<(DateTimeOffset, int, long, GooseActionDto)>> QuestionsAsync(
        HatchContext db, DateTimeOffset? cutoff, CancellationToken ct)
    {
        // The comment query filter already leaves out a ticket in a project the caller cannot see.
        var asked = db.Comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question && c.OnAnswer == EfHatchComment.OnAnswerHumanWork
                && c.AskedAgainId == null);

        // Open, or answered or settled since the cutoff. Any answer that late means the latest one is. A settled
        // question that is back at hold is open again, so it is kept whatever its settling date; the level is read
        // whole below.
        if (cutoff is { } since)
            asked = asked.Where(c =>
                !c.AnsweredBy.Any(a => a.Kind == EfHatchComment.Answer)
                    ? c.SettledAt == null || c.SettledAt >= since || c.Level == null || c.Level == QuestionLevels.HoldName
                    : c.AnsweredBy.Any(a => a.Kind == EfHatchComment.Answer && a.CreatedAt >= since));

        var questions = await asked
            .Select(c => new
            {
                c.Id,
                c.Body,
                c.CreatedAt,
                c.Level,
                c.SettledAt,
                c.SettledOn,
                ProjectKey = c.Issue!.Project!.Key,
                c.Issue.Number,
                c.Issue.Title,
            })
            .ToListAsync(ct);
        if (questions.Count == 0) return [];

        var ids = questions.Select(q => q.Id).ToList();
        var answers = (await db.Comments.AsNoTracking()
                .Where(a => a.Kind == EfHatchComment.Answer && a.AnswersId != null && ids.Contains(a.AnswersId.Value))
                .Select(a => new { AnswersId = a.AnswersId!.Value, a.Id, a.Body, a.Author, a.CreatedAt })
                .ToListAsync(ct))
            .GroupBy(a => a.AnswersId)
            // Oldest first, so the latest is the last - as Questions.StandingAsync reads it.
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).Last());

        var made = new List<(DateTimeOffset, int, long, GooseActionDto)>();
        foreach (var q in questions)
        {
            answers.TryGetValue(q.Id, out var answer);

            // The board's settle stands only above hold: a level lowered since is a person's, and it is open again.
            var settled = answer is null && q.SettledAt is { } settledAt
                && QuestionLevels.Normalise(q.Level) != QuestionLevels.HoldName;
            if (settled && cutoff is { } oldest && q.SettledAt < oldest) continue;

            var body = q.Body.Trim();
            var line = body.Split('\n', 2)[0].Trim();
            made.Add((q.CreatedAt, 1, q.Id, new GooseActionDto(
                Question, q.CreatedAt, settled ? Settled : answer is null ? Open : Answered, line, null, null, null,
                IssueKey.Format(q.ProjectKey, q.Number), q.Title,
                HumanWorkAsks.QuotedRunners(q.Body),
                settled ? q.SettledOn : answer?.Body,
                settled ? DecisionsReport.BoardName : answer?.Author)));
        }

        return made;
    }
}
