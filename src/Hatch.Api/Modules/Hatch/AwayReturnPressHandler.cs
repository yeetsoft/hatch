using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A press of <em>Keep all</em> on a return message - see docs/hatch-in-slack.md, "While you are away".
/// Answers every decision the message listed that is still open to a press, in the presser's own name, the
/// way a single Keep does, then edits the message to say how many it kept.
/// </summary>
/// <remarks>
/// <para>As <see cref="QuestionPresses"/>: the listener resolves this in a fresh scope with no HTTP context,
/// so query filters hide nothing, and nothing here logs the press's reply address.</para>
///
/// <para>Each decision takes the same advisory lock <see cref="QuestionPresses.AnswerForAsync"/> takes
/// before it answers a question, so the two can never race the same one: a question a press has already
/// answered since the message was sent is read back as no longer a look back, and is left alone.</para>
/// </remarks>
public sealed class AwayReturnPressHandler(
    HatchContext db, ChatLinkRoster roster, QuestionAnswers answers, ChatOutbox outbox,
    IOptions<AuthOptions> auth, TimeProvider time, ILogger<AwayReturnPressHandler> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatKeepAllAction.Read(press.ActionId) is not { } subject) return;
        if (!await OursAsync(subject, workspaceId, press, ct)) return;

        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (link is null || AwayReturnJob.PersonIdOf(subject) != link.PersonId) return;

        var names = await roster.NamesAsync([link.PersonId], ct);
        if (!names.TryGetValue(link.PersonId, out var name)) return;

        var by = new AnsweringActor(name, ActorKind.Person, await roster.MaySetHumanWorkAsync(link.PersonId, ct));

        var pending = await db.AwayReturnDecisions.Where(d => d.Subject == subject && d.KeptAt == null).ToListAsync(ct);

        var kept = 0;
        foreach (var decision in pending)
        {
            try
            {
                if (await KeepOneAsync(decision, link.PersonId, by, ct)) kept++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Keeping a decision from a return message's Keep all failed");
            }

            db.ChangeTracker.Clear();
        }

        var total = await db.AwayReturnDecisions.AsNoTracking().CountAsync(d => d.Subject == subject, ct);

        var row = await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking()
            .FirstOrDefaultAsync(m => m.Kind == ChatOutbox.KindName(ChatMessageKind.Direct) && m.Subject == subject, ct);
        if (row is not null && ChatMessageContent.Read(row.Content) is { } said)
        {
            await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [], AwayReturnContent.Kept(said, kept, total), ct);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Whether this is a message Hatch sent as this return message's own, to the presser's channel - the same
    /// shape <see cref="QuestionPresses"/> checks a ticket's own direct message by.
    /// </summary>
    private Task<bool> OursAsync(string subject, int workspaceId, ChatPress press, CancellationToken ct)
    {
        var kind = ChatOutbox.KindName(ChatMessageKind.Direct);
        return db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking().AnyAsync(m =>
            m.Kind == kind && m.Subject == subject && m.WorkspaceId == workspaceId && m.ExternalId == press.MessageId
            && m.Link!.ConfirmedAt != null && m.Link!.MemberId == press.MemberId && m.Link!.ConversationId == press.ChannelId, ct);
    }

    /// <summary>
    /// One decision: still a look back, not overturned, and on a project the person still sees. Takes the
    /// question's own lock, writes the answer in the person's name, and marks the row kept - all one save.
    /// </summary>
    private async Task<bool> KeepOneAsync(EfHatchAwayReturnDecision decision, Guid personId, AnsweringActor by, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({QuestionPresses.LockClass}, {unchecked((int)decision.QuestionId)})", ct);

        var question = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => c.Id == decision.QuestionId && c.Kind == EfHatchComment.Question && c.AskedAgainId == null)
            .Select(c => new
            {
                c.IssueId, c.Options, c.Level, c.SettledAt, c.SettledOn, c.OverturnedAt,
                ProjectId = c.Issue!.ProjectId, IsTerminal = c.Issue!.Status!.IsTerminal,
            })
            .FirstOrDefaultAsync(ct);
        if (question is null || question.OverturnedAt is not null) return false;
        if (!await PersonScope.SeesAsync(db, auth, personId, question.ProjectId, ct)) return false;

        var given = await db.Comments.AsNoTracking()
            .Where(a => a.AnswersId == decision.QuestionId)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.AuthorKind, a.Body })
            .ToListAsync(ct);
        if (!Questions.IsLookBack(question.Level, question.IsTerminal, given.Select(g => g.AuthorKind).ToList(), question.SettledAt is not null))
            return false;

        var programAnswer = given.FirstOrDefault(g => g.AuthorKind == ActorKind.Key);
        var label = programAnswer is not null
            ? Questions.FirstLine(programAnswer.Body)
            : question.SettledOn ?? Questions.ReadOptions(question.Options)?.FirstOrDefault(o => o.Recommended)?.Label;
        if (string.IsNullOrEmpty(label)) return false;

        var written = await answers.WriteWithEffectAsync(question.IssueId, decision.QuestionId, label, by, AnswerVia.Slack, ct);
        if (written is null) return false;

        decision.KeptAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return true;
    }
}
