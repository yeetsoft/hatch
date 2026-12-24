using System.Text.Json;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Once a minute, settles the questions that have waited past their project's time: moves each to the
/// project's question-clock level, stamps <see cref="EfHatchComment.SettledAt"/> and <see cref="EfHatchComment.SettledOn"/>, writes one
/// <see cref="EfHatchIssueEvent.QuestionLevelChanged"/> event with the board as the actor, and queues the
/// question's chat message again at its new level. What counts as settling is
/// <see cref="QuestionSettling.Decide"/>; this reads the facts, and writes.
/// </summary>
/// <remarks>
/// <para>A job has no request, so it reads every project's questions and no list is left out of what it
/// sees (docs/hatch.md, "How scope is enforced"). It takes no <c>IgnoreQueryFilters</c> of its own;
/// <see cref="QuestionDanger"/>'s ancestor walk does, so a question's own scoped read comes to the
/// same dangerous answer this sweep does.</para>
///
/// <para>Each question is settled alone, in a transaction. On Postgres the transaction first locks the
/// question's own row, so another sweep, a person changing the level, and an answer being written each wait
/// for it; the facts are then read again under the lock and checked again, so whichever got there second
/// finds the question already settled or already answered and does nothing. The in-memory provider the
/// tests use has neither transaction nor lock, and nothing there races.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does: a failure is a log line and the next minute
/// tries again. One question that fails does not stop the others.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class QuestionSettleJob(
    HatchContext db, TimeProvider time, ILogger<QuestionSettleJob> logger,
    ChatOutbox? chatOutbox = null, ChatLinks? links = null) : IAppJob
{
    public string Name => "QuestionSettle";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await SweepAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Settling the waiting questions failed - the next sweep tries again");
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        // Projects that have a clock. The smallest wait of each is the earliest a question of theirs can settle.
        var clocks = await db.Projects.AsNoTracking()
            .Where(p => p.QuestionClockLevel != null)
            .Select(p => new
            {
                p.Id, p.QuestionClockEasyMinutes, p.QuestionClockHardMinutes,
                p.QuestionClockAwayEasyMinutes, p.QuestionClockAwayHardMinutes,
            })
            .ToListAsync(ct);

        // The least of all four waits, so a question waiting on the away pair is not filtered out early:
        // each candidate is checked whole, against the pair in force, by ReadAsync.
        var shortest = clocks
            .Select(c => (c.Id, Wait: new[]
            {
                c.QuestionClockEasyMinutes, c.QuestionClockHardMinutes,
                c.QuestionClockAwayEasyMinutes, c.QuestionClockAwayHardMinutes,
            }.Where(m => m is not null).Min()))
            .Where(c => c.Wait is not null)
            .ToDictionary(c => c.Id, c => c.Wait!.Value);
        if (shortest.Count == 0) return;

        var now = time.GetUtcNow();
        var projectIds = shortest.Keys.ToList();
        var earliest = now - TimeSpan.FromMinutes(shortest.Values.Min());

        // A coarse read: unanswered, still at hold, with a grade to wait as, on a ticket that is live. Each
        // question is checked whole, again, by QuestionSettling.Decide.
        var candidates = await db.Comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question
                && c.SettledAt == null
                && c.ClockStoppedAt == null
                && c.PersonLevelAt == null
                && c.Undo != null
                && (c.Level == null || c.Level == QuestionLevels.HoldName)
                && c.CreatedAt <= earliest
                && projectIds.Contains(c.Issue!.ProjectId)
                && !c.Issue.Status!.IsTerminal && !c.Issue.Status.IsDeferred
                && !db.Comments.Any(a => a.AnswersId == c.Id))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.CreatedAt, c.Issue!.ProjectId })
            .ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (now - candidate.CreatedAt < TimeSpan.FromMinutes(shortest[candidate.ProjectId])) continue;

            try
            {
                if (await ReadAsync(candidate.Id, now, ct) is { Settling: not null }) await SettleAsync(candidate.Id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Settling question {QuestionId} failed - the next sweep tries again", candidate.Id);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>One question as the rule sees it, and what the rule says of it.</summary>
    private sealed record Read(
        long IssueId, int ProjectId, string ProjectKey, int Number, string IssueTitle, string Body, string? Options,
        QuestionSettling.Settling? Settling);

    /// <summary>
    /// The question read afresh, with the rule applied, or null where there is no such question. Untracked, so
    /// it can be called again under the row lock and see what was written meanwhile.
    /// </summary>
    private async Task<Read?> ReadAsync(long id, DateTimeOffset now, CancellationToken ct)
    {
        var q = await db.Comments.AsNoTracking()
            .Where(c => c.Id == id && c.Kind == EfHatchComment.Question)
            .Select(c => new
            {
                c.IssueId,
                c.Body,
                c.Level,
                c.Undo,
                c.Options,
                c.CreatedAt,
                c.SettledAt,
                c.ClockStoppedAt,
                c.PersonLevelAt,
                Answered = db.Comments.Any(a => a.AnswersId == c.Id),
                Terminal = c.Issue!.Status!.IsTerminal,
                Deferred = c.Issue.Status.IsDeferred,
                ProjectId = c.Issue.ProjectId,
                ProjectKey = c.Issue.Project!.Key,
                c.Issue.Number,
                IssueTitle = c.Issue.Title,
                Easy = c.Issue.Project.QuestionClockEasyMinutes,
                Hard = c.Issue.Project.QuestionClockHardMinutes,
                AwayEasy = c.Issue.Project.QuestionClockAwayEasyMinutes,
                AwayHard = c.Issue.Project.QuestionClockAwayHardMinutes,
                ClockLevel = c.Issue.Project.QuestionClockLevel,
            })
            .FirstOrDefaultAsync(ct);
        if (q is null) return null;

        var dangerous = (await QuestionDanger.AmongAsync(db, [q.IssueId], ct)).Contains(q.IssueId);

        // Read against now each time, so the owners coming back changes the very next sweep and nothing is stored.
        var ownersAway = (q.AwayEasy is not null || q.AwayHard is not null)
            && (await QuestionOwnersAway.ProjectsAsync(db, [q.ProjectId], now, ct)).Contains(q.ProjectId);
        var settling = QuestionSettling.Decide(
            new QuestionSettling.Facts(
                q.Level, q.Undo, q.Options, q.CreatedAt, q.Answered, q.SettledAt, q.Terminal, q.Deferred, dangerous,
                q.ClockStoppedAt is not null, q.PersonLevelAt),
            QuestionSettling.ClockFor(q.Easy, q.Hard, q.AwayEasy, q.AwayHard, q.ClockLevel, ownersAway),
            now);

        return new Read(q.IssueId, q.ProjectId, q.ProjectKey, q.Number, q.IssueTitle, q.Body, q.Options, settling);
    }

    /// <summary>Settles one question on its own, or finds it no longer settles and writes nothing.</summary>
    private async Task SettleAsync(long id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (db.Database.IsNpgsql())
        {
            // Held to the end of the transaction. An answer's insert, a level change and another sweep's
            // lock on this row each wait here, then read what this wrote.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Comments\" WHERE \"Id\" = {id} FOR UPDATE", ct);
        }

        var now = time.GetUtcNow();
        if (await ReadAsync(id, now, ct) is not { Settling: { } settling } read) return;

        var row = await db.Comments.FirstAsync(c => c.Id == id, ct);
        row.Level = settling.Level;
        row.SettledAt = now;
        row.SettledWaitMinutes = settling.WaitMinutes;
        row.SettledOn = settling.Option;

        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = read.IssueId,
            Actor = DecisionsReport.BoardName,
            Kind = EfHatchIssueEvent.QuestionLevelChanged,
            Payload = JsonSerializer.Serialize(new
            {
                questionId = id,
                from = QuestionLevels.HoldName,
                to = settling.Level,
                settled = true,
                grade = settling.Grade,
                waitMinutes = settling.WaitMinutes,
                option = settling.Option,
                needsPerson = settling.NeededPerson,
            }),
            At = now,
        });

        if (chatOutbox is not null && links is not null)
        {
            var content = QuestionChatContent.Build(
                links, id, IssueKey.Format(read.ProjectKey, read.Number), read.IssueTitle, read.Body,
                Questions.ReadOptions(read.Options), settling.Level,
                settledOn: settling.Option, neededPerson: settling.NeededPerson);
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{id}", read.ProjectId, content, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        db.ChangeTracker.Clear();
    }
}
