using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Which way a press on a question's button went. Only <see cref="Answered"/> and <see cref="ClockStopped"/> write anything.</summary>
public enum PressCase
{
    /// <summary>Not a button this story draws, or not parseable. A later button is not an error, and gets no reply.</summary>
    Ignored,

    /// <summary>The question was answered, as the linked person.</summary>
    Answered,

    /// <summary>The question's clock is stopped, by this press or an earlier one. Gets no reply: the message says so.</summary>
    ClockStopped,

    /// <summary>No confirmed link for the member in this workspace, or the link's person is gone.</summary>
    NoLink,

    /// <summary>The person cannot see the question's project.</summary>
    CannotSee,

    /// <summary>The question already has an answer, a person's or a key's.</summary>
    AlreadyAnswered,

    /// <summary>A look back with no answer: the issue has closed and an answer now would be an overturn.</summary>
    WorkWentAhead,

    /// <summary>The message is not one Hatch sent: no queued row for this question, or for its ticket to this person, matches it.</summary>
    NotOurs,

    /// <summary>The option is not on the question, or accept recommended was pressed on one that recommends nothing.</summary>
    NoSuchOption,

    /// <summary>The question was set aside and is asked again elsewhere.</summary>
    AskedAgain,
}

/// <summary>
/// What a press came to, with what a reply would need. Never the press's reply address.
/// </summary>
/// <param name="IssueKey">The issue's key, once the question was found and the message was ours.</param>
/// <param name="QuestionId">The question's id, when the action named one.</param>
/// <param name="AnsweredBy">For <see cref="PressCase.AlreadyAnswered"/>: who gave the latest answer.</param>
/// <param name="AnsweredByKind">For <see cref="PressCase.AlreadyAnswered"/>: an <see cref="ActorKind"/>.</param>
/// <param name="AnswerBody">For <see cref="PressCase.AlreadyAnswered"/>: what the latest answer said. For <see cref="PressCase.Answered"/>: the label of the option that was picked.</param>
/// <param name="LookBack">For <see cref="PressCase.AlreadyAnswered"/>: true when the question's message would say a program answered.</param>
/// <param name="Effect">For <see cref="PressCase.Answered"/>: what the answer did besides saying so.</param>
/// <param name="AskedAgainKey">For <see cref="PressCase.AskedAgain"/>: the ticket it is asked on now, or null where the presser may not see it.</param>
public sealed record PressOutcome(
    PressCase Case,
    string? IssueKey = null,
    long? QuestionId = null,
    string? AnsweredBy = null,
    string? AnsweredByKind = null,
    string? AnswerBody = null,
    bool LookBack = false,
    AnswerEffect Effect = AnswerEffect.None,
    string? AskedAgainKey = null);

/// <summary>
/// Answers a question, or stops its clock, from a press on its button in chat,
/// as the person whose confirmed link the press came from. Every refusal writes
/// nothing and says which case it was; <see cref="QuestionPressHandler"/> and
/// <see cref="QuestionClockPressHandler"/> hand the outcome on.
/// </summary>
/// <remarks>
/// <para>The checks run in an order that matters. A press on a message Hatch did
/// not send learns nothing about the question, so that comes before anything
/// that says more about it. A person who cannot see the project learns nothing of
/// its answers, so that comes before the answer check.</para>
///
/// <para>The handler has no request behind it, so the context's query filters
/// hide no project. Every read of a question, its issue and its queued rows goes
/// past them on purpose, as <c>ChatOutbox.RoomsAsync</c> does: who may see the
/// project is decided here, by <see cref="PersonScope"/>, for the linked person,
/// and never by whose request the work happens to run in.</para>
///
/// <para>Two presses on one question at once: on Postgres the check and the write
/// run in one transaction behind a lock on the question, so the second waits,
/// reads the first's answer and is <see cref="PressCase.AlreadyAnswered"/>. The
/// same press delivered twice does the same. The in-memory provider has neither.
/// A Ballot answer takes no such lock, so it may still race a press; that is
/// outside this story.</para>
/// </remarks>
public sealed class QuestionPresses(
    HatchContext db, ChatLinkRoster roster, QuestionAnswers answers, IOptions<AuthOptions> auth,
    TimeProvider? time = null, ChatOutbox? chatOutbox = null, ChatLinks? links = null)
{
    /// <summary>
    /// The first half of the advisory lock's key; the second is the question's id. Internal: <see cref="AwayReturnPressHandler"/>
    /// takes the same lock before <em>Keep all</em> answers a question, so the two can never race each other.
    /// </summary>
    internal const int LockClass = 0x707265;

    /// <summary>
    /// Whether the press is on a direct message to the presser about <paramref name="subject"/>, which carries an
    /// open question's buttons: the ticket's own, or the question's message about an away owner. The link is the
    /// message's own, confirmed, and the press's channel is that person's conversation.
    /// </summary>
    private Task<bool> InTicketMessageAsync(string subject, int workspaceId, ChatPress press, CancellationToken ct)
    {
        var kind = ChatOutbox.KindName(ChatMessageKind.Direct);

        return db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking().AnyAsync(m =>
            m.Kind == kind && m.Subject == subject && m.WorkspaceId == workspaceId && m.ExternalId == press.MessageId
            && m.Link!.ConfirmedAt != null && m.Link!.MemberId == press.MemberId && m.Link!.ConversationId == press.ChannelId, ct);
    }

    public async Task<PressOutcome> AnswerAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(press);

        if (ChatPressAction.Read(press.ActionId) is not { } target) return new PressOutcome(PressCase.Ignored);
        var questionId = target.QuestionId;

        if (await LinkedAsync(workspaceId, press, ct) is not { } linked)
            return new PressOutcome(PressCase.NoLink, QuestionId: questionId);

        return await AnswerForAsync(
            target, linked.PersonId, linked.Name, issueId => OursAsync(issueId, questionId, workspaceId, press, ct), ct);
    }

    /// <summary>
    /// Stops a question's clock from a press on its <em>Stop the clock</em> button, as the linked person -
    /// see <see cref="QuestionClockStop"/>, which writes the event and edits the message. The checks before it
    /// only read, and open no transaction: the stop opens its own.
    /// </summary>
    public async Task<PressOutcome> StopClockAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(press);

        if (ChatClockAction.Read(press.ActionId) is not { } questionId) return new PressOutcome(PressCase.Ignored);

        if (await LinkedAsync(workspaceId, press, ct) is not { } linked)
            return new PressOutcome(PressCase.NoLink, QuestionId: questionId);

        // Read past the query filters, on purpose: see the remarks.
        var question = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => c.Id == questionId && c.Kind == EfHatchComment.Question)
            .Select(c => new
            {
                c.IssueId,
                c.Level,
                ProjectId = c.Issue!.ProjectId,
                ProjectKey = c.Issue!.Project!.Key,
                c.Issue!.Number,
                IsTerminal = c.Issue!.Status!.IsTerminal,
            })
            .FirstOrDefaultAsync(ct);
        if (question is null || !await OursAsync(question.IssueId, questionId, workspaceId, press, ct))
            return new PressOutcome(PressCase.NotOurs, QuestionId: questionId);

        var issueKey = IssueKey.Format(question.ProjectKey, question.Number);
        PressOutcome Outcome(PressCase which) => new(which, issueKey, questionId);

        if (!await PersonScope.SeesAsync(db, auth, linked.PersonId, question.ProjectId, ct)) return Outcome(PressCase.CannotSee);

        var stopped = await QuestionClockStop.StopAsync(
            db, question.IssueId, questionId, linked.Name, (time ?? TimeProvider.System).GetUtcNow(), chatOutbox, links, ct);

        if (stopped == QuestionClockStopOutcome.AskedAgain)
            return await AskedAgainAsync(issueKey, question.IssueId, questionId, linked.PersonId, ct) ?? Outcome(PressCase.NotOurs);

        return stopped switch
        {
            QuestionClockStopOutcome.Stopped or QuestionClockStopOutcome.AlreadyStopped => Outcome(PressCase.ClockStopped),
            QuestionClockStopOutcome.Answered =>
                await AlreadyAnsweredAsync(issueKey, questionId, question.Level, question.IsTerminal, ct) ?? Outcome(PressCase.NotOurs),
            QuestionClockStopOutcome.Settled => Outcome(PressCase.WorkWentAhead),
            _ => Outcome(PressCase.NotOurs),
        };
    }

    /// <summary>The person the press came from, by their confirmed link, or null where there is none to name.</summary>
    private async Task<(Guid PersonId, string Name)?> LinkedAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        // The workspace is the listener's, never the press's: a member id means
        // nothing outside the workspace it was read in.
        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .Select(l => new { l.PersonId })
            .FirstOrDefaultAsync(ct);
        if (link is null) return null;

        // Not IActorDirectory.ResolveAsync: with no request it cannot find the local person.
        var names = await roster.NamesAsync([link.PersonId], ct);

        return names.TryGetValue(link.PersonId, out var name) ? (link.PersonId, name) : null;
    }

    /// <summary>
    /// Whether Hatch sent the message pressed: a queued row for this question matches the room and message, or
    /// the press is on a direct message to the presser that carries its buttons - the ticket's own, or the
    /// question's about an away owner. A dropped row still counts: its message exists, and was sent.
    /// </summary>
    private async Task<bool> OursAsync(long issueId, long questionId, int workspaceId, ChatPress press, CancellationToken ct)
    {
        var subject = $"comment:{questionId}";
        var kind = ChatOutbox.KindName(ChatMessageKind.Question);
        return await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking().AnyAsync(m =>
            m.Kind == kind && m.Subject == subject && m.WorkspaceId == workspaceId
            && m.RoomId != null && m.ExternalId == press.MessageId && m.Room!.ExternalId == press.ChannelId, ct)
            || await InTicketMessageAsync(StuckOwnerMessages.SubjectOf(issueId), workspaceId, press, ct)
            || await InTicketMessageAsync(AwayQuestionJob.SubjectOf(questionId), workspaceId, press, ct);
    }

    /// <summary>The refusal that says where the question is asked now, or null where it was not set aside.</summary>
    private async Task<PressOutcome?> AskedAgainAsync(
        string issueKey, long issueId, long questionId, Guid personId, CancellationToken ct) =>
        await QuestionAskedAgain.ForAsync(
            db, issueId, questionId, ct, sees: project => PersonScope.SeesAsync(db, auth, personId, project, ct)) is { } gone
            ? new PressOutcome(PressCase.AskedAgain, issueKey, questionId, AskedAgainKey: gone.Key)
            : null;

    /// <summary>The refusal that says who answered, or null where nobody has.</summary>
    private async Task<PressOutcome?> AlreadyAnsweredAsync(
        string issueKey, long questionId, string? level, bool terminal, CancellationToken ct)
    {
        // Every answer, a key's included: not Questions.StandingAsync, which calls a key-answered question a look back.
        var given = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(a => a.AnswersId == questionId)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Author, a.AuthorKind, a.Body })
            .ToListAsync(ct);
        if (given.LastOrDefault() is not { } latest) return null;

        // The rule the message is built with, so the reply words the answer the same way.
        var lookBack = Questions.IsLookBack(level, terminal, given.Select(g => g.AuthorKind).ToList());
        return new PressOutcome(
            PressCase.AlreadyAnswered, issueKey, questionId, latest.Author, latest.AuthorKind, latest.Body, lookBack);
    }

    /// <summary>
    /// The answer, from the transaction down: the checks in their order and then the one shared write. The caller
    /// has found the linked person and named them, and says whether the message the press came from is Hatch's -
    /// <paramref name="ours"/> is asked, with the question's issue id, where a press on a message Hatch did not send
    /// is turned away, before anything says more about the question. A run in a direct message passes one that says
    /// yes, having checked its own row.
    /// </summary>
    /// <remarks>
    /// Opens a transaction, and commits it, only where none is open: a press of a run already holds one, taken for
    /// its own lock, and commits it itself.
    /// </remarks>
    public async Task<PressOutcome> AnswerForAsync(
        ChatPressTarget target, Guid personId, string personName, Func<long, Task<bool>> ours, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ours);

        var questionId = target.QuestionId;

        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        if (db.Database.IsNpgsql())
        {
            // Released with the transaction, committed or not, so a press that fails leaves nothing held.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({LockClass}, {unchecked((int)questionId)})", ct);
        }

        // Read past the query filters, on purpose: see the remarks.
        var question = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => c.Id == questionId && c.Kind == EfHatchComment.Question)
            .Select(c => new
            {
                c.IssueId,
                c.Options,
                c.Level,
                c.SettledAt,
                c.AskedAgainId,
                ProjectId = c.Issue!.ProjectId,
                ProjectKey = c.Issue!.Project!.Key,
                c.Issue!.Number,
                IsTerminal = c.Issue!.Status!.IsTerminal,
            })
            .FirstOrDefaultAsync(ct);
        if (question is null) return new PressOutcome(PressCase.NotOurs, QuestionId: questionId);

        if (!await ours(question.IssueId)) return new PressOutcome(PressCase.NotOurs, QuestionId: questionId);

        var issueKey = IssueKey.Format(question.ProjectKey, question.Number);
        PressOutcome Outcome(PressCase which) => new(which, issueKey, questionId);

        if (!await PersonScope.SeesAsync(db, auth, personId, question.ProjectId, ct)) return Outcome(PressCase.CannotSee);

        if (question.AskedAgainId is not null
            && await AskedAgainAsync(issueKey, question.IssueId, questionId, personId, ct) is { } elsewhere)
            return elsewhere;

        if (await AlreadyAnsweredAsync(issueKey, questionId, question.Level, question.IsTerminal, ct) is { } already)
            return already;

        if (Questions.IsLookBack(question.Level, question.IsTerminal, [], question.SettledAt is not null)) return Outcome(PressCase.WorkWentAhead);

        // The label comes from the stored list, never from the press.
        var options = Questions.ReadOptions(question.Options);
        string? label = null;
        if (options is not null)
        {
            if (target.Place is { } place)
            {
                if (place < options.Count) label = options[place].Label;
            }
            else if (options.Count(o => o.Recommended) == 1)
            {
                label = options.Single(o => o.Recommended).Label;
            }
        }

        if (label is null) return Outcome(PressCase.NoSuchOption);

        var by = new AnsweringActor(personName, ActorKind.Person, await roster.MaySetHumanWorkAsync(personId, ct));
        var written = await answers.WriteWithEffectAsync(question.IssueId, questionId, label, by, AnswerVia.Slack, ct);
        if (written is null) return Outcome(PressCase.NotOurs);

        if (transaction is not null) await transaction.CommitAsync(ct);

        return Outcome(PressCase.Answered) with { Effect = written.Effect, AnswerBody = label };
    }
}
