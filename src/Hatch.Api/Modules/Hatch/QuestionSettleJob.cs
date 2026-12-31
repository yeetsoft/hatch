using System.Text.Json;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Once a minute, settles the questions that have waited past their project's time: moves each to the
/// project's question-clock level, stamps <see cref="EfHatchComment.SettledAt"/> and <see cref="EfHatchComment.SettledOn"/>, writes one
/// <see cref="EfHatchIssueEvent.QuestionLevelChanged"/> event with the board as the actor, and queues the
/// question's chat message again at its new level. Where the question carries a stored action and the board
/// settles on the option that holds it, the action is done in the same save (<see cref="EfHatchComment.OnAnswer"/>). What counts as settling is
/// <see cref="QuestionSettling.Decide"/>; this reads the facts, and writes. It then puts right the chat message
/// of each open question whose clock no longer says what the message does, as when its ticket was parked
/// or came back.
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
    ChatOutbox? chatOutbox = null, ChatLinks? links = null, IActorDirectory? actors = null) : IAppJob
{
    public string Name => "QuestionSettle";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        Dictionary<int, int> shortest = [];
        await GuardAsync("Reading the question clocks", async () => shortest = await ShortestWaitsAsync(ct), ct);

        // No project has a clock: nothing settles, and no message names a time.
        if (shortest.Count == 0) return;

        // Apart, so a failure to settle never stops a message being put right, nor the other way round.
        await GuardAsync("Settling the waiting questions", () => SweepAsync(shortest, ct), ct);
        await GuardAsync("Keeping the question messages current", () => KeepCurrentAsync(shortest.Keys.ToList(), ct), ct);
    }

    private async Task GuardAsync(string what, Func<Task> run, CancellationToken ct)
    {
        try
        {
            await run();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "{What} failed - the next sweep tries again", what);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// The projects that have a clock, each with the smallest of its waits: the earliest a question of theirs
    /// can settle. A parked ticket only ever lengthens a wait.
    /// </summary>
    private async Task<Dictionary<int, int>> ShortestWaitsAsync(CancellationToken ct)
    {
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
        return clocks
            .Select(c => (c.Id, Wait: new[]
            {
                c.QuestionClockEasyMinutes, c.QuestionClockHardMinutes,
                c.QuestionClockAwayEasyMinutes, c.QuestionClockAwayHardMinutes,
            }.Where(m => m is not null).Min()))
            .Where(c => c.Wait is not null)
            .ToDictionary(c => c.Id, c => c.Wait!.Value);
    }

    private async Task SweepAsync(Dictionary<int, int> shortest, CancellationToken ct)
    {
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
                && !c.Issue.Status!.IsTerminal && !c.Issue.Status.IsDeferred)
            .StillOpen(db.Comments)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.CreatedAt, c.Issue!.ProjectId })
            .ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (now - candidate.CreatedAt < TimeSpan.FromMinutes(shortest[candidate.ProjectId])) continue;

            try
            {
                if (await QuestionSettleRead.ReadAsync(db, now, candidate.Id, ct, actors) is { } read
                    && QuestionSettling.Decide(read.Facts, read.Clock, now) is not null)
                {
                    await SettleAsync(candidate.Id, ct);
                }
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

    /// <summary>Settles one question on its own, or finds it no longer settles and writes nothing.</summary>
    private async Task SettleAsync(long id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await QuestionRowLock.AcquireAsync(db, id, ct);

        var now = time.GetUtcNow();
        if (await QuestionSettleRead.ReadAsync(db, now, id, ct, actors) is not { } read) return;
        if (QuestionSettling.Decide(read.Facts, read.Clock, now) is not { } settling) return;

        var row = await db.Comments.FirstAsync(c => c.Id == id, ct);
        row.Level = settling.Level;
        row.SettledAt = now;
        row.SettledWaitMinutes = settling.WaitMinutes;
        row.SettledOn = settling.Option;

        // The stored action decides what settling does, as it does for an answer: no word of the question is read.
        // The board settles the question and does not answer it, so it stays a decision to look back on.
        var humanWork = false;
        if (row.OnAnswer == EfHatchComment.OnAnswerHumanWork
            && row.OnAnswerOption is { } place
            && Questions.ReadOptions(row.Options) is { } offered
            && place >= 0 && place < offered.Count
            && string.Equals(settling.Option, offered[place].Label, StringComparison.Ordinal))
        {
            var issue = await db.Issues.FirstAsync(i => i.Id == read.IssueId, ct);
            humanWork = HumanWorkWrites.Stage(issue, true, DecisionsReport.BoardName, now, questionId: id);
        }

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
                settle: QuestionSettleNotes.Settled(settling, now, humanWork));
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{id}", read.ProjectId, content, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Queues again the message of each open question whose clock could be running, as it reads now. Parking a
    /// ticket or bringing it back writes nothing on a question, so this is what notices. The outbox leaves a
    /// message that reads the same alone.
    /// </summary>
    private async Task KeepCurrentAsync(List<int> projectIds, CancellationToken ct)
    {
        if (chatOutbox is null || links is null) return;

        var open = await db.Comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question
                && c.SettledAt == null
                && c.ClockStoppedAt == null
                && c.PersonLevelAt == null
                && c.Undo != null
                && (c.Level == null || c.Level == QuestionLevels.HoldName)
                && projectIds.Contains(c.Issue!.ProjectId)
                && !c.Issue.Status!.IsTerminal && !c.Issue.Status.IsDeferred)
            .StillOpen(db.Comments)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => c.Id)
            .ToListAsync(ct);
        if (open.Count == 0) return;

        var kind = ChatOutbox.KindName(ChatMessageKind.Question);
        var subjects = open.Select(id => $"comment:{id}").ToList();
        var said = (await db.ChatMessages.AsNoTracking()
            .Where(m => m.Kind == kind && subjects.Contains(m.Subject) && m.DroppedAt == null)
            .Select(m => m.Subject)
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        foreach (var id in open.Where(id => said.Contains($"comment:{id}")))
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await RequeueAsync(id, chatOutbox, links, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Keeping the message about question {QuestionId} current failed", id);
            }

            db.ChangeTracker.Clear();
        }
    }

    /// <summary>One open question's message, under its row lock so an answer written meanwhile is not undone.</summary>
    private async Task RequeueAsync(long id, ChatOutbox outbox, ChatLinks chatLinks, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await QuestionRowLock.AcquireAsync(db, id, ct);

        if (await QuestionSettleRead.ReadAsync(db, time.GetUtcNow(), id, ct, actors) is not { } read) return;
        if (QuestionSettling.Forecast(read.Facts, read.Clock) is not { } forecast) return;

        var content = QuestionChatContent.Build(
            chatLinks, id, IssueKey.Format(read.ProjectKey, read.Number), read.IssueTitle, read.Body,
            Questions.ReadOptions(read.Options), QuestionLevels.HoldName,
            // Worded as of the asking, as the first message was, so midnight alone never rewrites a time.
            settle: QuestionSettleNotes.Open(forecast, read.Facts.CreatedAt));
        await outbox.QueueAsync(ChatMessageKind.Question, $"comment:{id}", read.ProjectId, content, ct);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }
}
