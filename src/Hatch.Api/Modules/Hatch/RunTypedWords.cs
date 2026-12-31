using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What <see cref="RunTypedWords.SendAsync"/> came to.</summary>
public abstract record TypedOutcome
{
    /// <summary>Nothing was written; <paramref name="Reply"/> is told to the presser alone.</summary>
    public sealed record Refused(ChatMessageContent Reply) : TypedOutcome;

    /// <summary>The words were written, and the item's row is changed to match: not saved, since the press's transaction does that.</summary>
    /// <param name="OfferEdit">What the offer's message becomes.</param>
    /// <param name="ItemEdit">What the item's own message becomes, or null where it is left as it is.</param>
    /// <param name="Advances">Whether the run goes on to its next item.</param>
    /// <param name="Finished">Whether the item counts as finished by its own button, so what it frees is counted.</param>
    public sealed record Written(ChatMessageContent OfferEdit, ChatMessageContent? ItemEdit, bool Advances, bool Finished) : TypedOutcome;
}

/// <summary>
/// Writes a person's reply in a run's thread onto the ticket of the item it was said about, when they press the button
/// that quotes it: as their answer where the item is a question, and as a plain comment otherwise. Both are in the
/// person's own name. The words are the stored offer, whole, never the press's.
/// </summary>
/// <remarks>
/// <see cref="QuestionAnswers.WriteWithEffectAsync"/> checks nothing, so what the issue page's routes check is checked
/// here first: the ticket is there, and the person sees its project now. A question that already has an answer is left
/// alone. The caller holds a transaction and the item's lock where the database has them, and commits.
/// </remarks>
public sealed class RunTypedWords(
    HatchContext db, QuestionAnswers answers, ChatLinkRoster roster, IOptions<AuthOptions> auth, ChatLinks links, TimeProvider time)
{
    public async Task<TypedOutcome> SendAsync(EfHatchChatWaitingRunItem item, Guid personId, CancellationToken ct)
    {
        var words = item.OfferText!;
        var key = item.IssueKey;
        if (key is null || !IssueKey.TryParse(key, out var projectKey, out var number))
            return Refuse("This reply has nowhere to go", "The item names no ticket, so nothing was written.");

        var names = await roster.NamesAsync([personId], ct);
        if (!names.TryGetValue(personId, out var name))
            return Refuse("Hatch does not know who you are", "Your link to Hatch no longer names a person. Link your account in Settings, then press the button again.");

        var issue = await db.Issues.AsNoTracking().WithKey(projectKey, number)
            .Select(i => new { i.Id, i.ProjectId }).FirstOrDefaultAsync(ct);
        if (issue is null)
            return Refuse("This ticket is gone", $"There is no {key} any more, and nothing was written.");

        // The projects the person sees now, not at the start of the run.
        if (!await PersonScope.SeesAsync(db, auth, personId, issue.ProjectId, ct))
            return Refuse("You cannot see this project", $"{key} is in a project you no longer see, so nothing was written.");

        var now = time.GetUtcNow();
        var said = $"Sent as your answer on {key}.";

        if (item.Kind is WaitingKinds.QuestionOptions or WaitingKinds.QuestionProse)
        {
            if (!long.TryParse(item.Basis, NumberStyles.None, CultureInfo.InvariantCulture, out var questionId))
                return Refuse("This button no longer works", "Hatch cannot act on it any more. Answer the question from Hatch instead.");

            if (await QuestionAskedAgain.ForAsync(
                    db, issue.Id, questionId, ct, sees: project => PersonScope.SeesAsync(db, auth, personId, project, ct)) is { } gone)
            {
                item.State = EfHatchChatWaitingRunItem.Cleared;
                item.FinishedAt = now;
                item.OfferText = null;
                await db.SaveChangesAsync(ct);

                var where = QuestionAskedAgain.Sentence(gone.Key);
                return new TypedOutcome.Written(
                    ChatWaitingRunContent.Settled(links, "☑️", $"Not sent. {where}.", key),
                    ChatWaitingRunContent.Settled(links, "☑️", $"{where}.", key), Advances: true, Finished: false);
            }

            if (await db.Comments.AsNoTracking().AnyAsync(a => a.AnswersId == questionId, ct))
            {
                item.State = EfHatchChatWaitingRunItem.Cleared;
                item.FinishedAt = now;
                item.OfferText = null;
                await db.SaveChangesAsync(ct);

                return new TypedOutcome.Written(
                    ChatWaitingRunContent.Settled(links, "☑️", $"Not sent: {key} was already answered.", key),
                    ChatWaitingRunContent.Settled(links, "☑️", $"Already answered on {key}.", key), Advances: true, Finished: false);
            }

            var by = new AnsweringActor(name, ActorKind.Person, await roster.MaySetHumanWorkAsync(personId, ct));
            var written = await answers.WriteWithEffectAsync(issue.Id, questionId, words, by, AnswerVia.Slack, ct);
            if (written is null)
                return Refuse("This button no longer works", "That question is no longer on the ticket, so nothing was written.");

            item.State = EfHatchChatWaitingRunItem.Done;
            item.FinishedAt = now;
            item.OfferText = null;
            await db.SaveChangesAsync(ct);

            return new TypedOutcome.Written(
                ChatWaitingRunContent.Settled(links, "✅", said, key),
                ChatWaitingRunContent.Settled(links, "✅", $"Answered {key} in your words.", key), Advances: true, Finished: true);
        }

        // Anything else: a plain comment in the person's name, and nothing else on the ticket changes.
        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = name, AuthorKind = ActorKind.Person, Body = words, Kind = EfHatchComment.Note, CreatedAt = now,
        });
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id, Actor = name, Kind = EfHatchIssueEvent.Commented, Payload = null, At = now,
        });
        item.OfferText = null;

        // Human work stays as it was: Done is its own button's job, and the run does not go on.
        if (item.Kind == WaitingKinds.HumanWork)
        {
            await db.SaveChangesAsync(ct);
            return new TypedOutcome.Written(
                ChatWaitingRunContent.Settled(links, "✅", $"Sent as a comment on {key}.", key), null, Advances: false, Finished: false);
        }

        // Any other kind is passed over as Later passes it, and the next is sent.
        item.State = EfHatchChatWaitingRunItem.Passed;
        item.FinishedAt = now;
        await db.SaveChangesAsync(ct);

        return new TypedOutcome.Written(
            ChatWaitingRunContent.Settled(links, "✅", $"Sent as a comment on {key}.", key),
            ChatWaitingRunContent.Settled(links, "⏭️", "Left for later, with your comment.", key), Advances: true, Finished: false);
    }

    private static TypedOutcome Refuse(string title, string body) =>
        new TypedOutcome.Refused(new ChatMessageContent(title, body, [], []));
}
