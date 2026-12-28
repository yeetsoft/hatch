using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers a press on a button of a part's proposal: does the thing, says no, or puts back what the part did alone, as
/// the person the press came from, and edits the message to say what happened. A press of another kind is left to its
/// own handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// <para>The message must be this proposal's own: a direct message row for <c>proposal:{id}</c> in the listener's
/// workspace, with the message the press is on and the member and conversation it was sent to. Else the press is dropped
/// without a word, since it came from a button this proposal never drew.</para>
/// <para>The presser is the listener workspace's confirmed link for the member - never the press's own claim of a
/// workspace. With none, they are told to link their account. <see cref="PartProposals"/> decides whether they may do it;
/// a person who may not, or whose press a rule of the write refuses, is told so in a reply only they see, and the
/// buttons stay. Every other end is an edit of the message, queued through <see cref="ChatOutbox"/> and saved, which the sender makes in place.</para>
/// <para>A reply that cannot be sent is logged, with the type of the failure alone: the reply address is a credential.</para>
/// </remarks>
public sealed class PartProposalPress(
    HatchContext db, PartProposals proposals, PartProposalMessages messages, ChatOutbox outbox, ChatLinkRoster roster,
    IChatProvider provider, ChatLinks links, ILogger<PartProposalPress> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatProposalAction.Read(press.ActionId) is not { } target) return;

        var subject = PartProposalMessages.SubjectOf(target.ProposalId);
        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var ours = await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking().AnyAsync(m =>
            m.Kind == direct && m.Subject == subject && m.WorkspaceId == workspaceId && m.ExternalId == press.MessageId
            && m.Link!.MemberId == press.MemberId && m.Link!.ConversationId == press.ChannelId, ct);
        if (!ours) return;

        // The workspace is the listener's, never the press's: a member id means nothing outside it.
        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        var name = link is null ? null : (await roster.NamesAsync([link.PersonId], ct)).GetValueOrDefault(link.PersonId);
        if (link is null || name is null)
        {
            await ReplyAsync(workspaceId, press, new ChatMessageContent(
                "Link your Slack account to do this from here",
                "Hatch does not know which person you are in this Slack workspace. Link your account in Settings, then press the button again.",
                [], [new ChatLink("Settings", links.Settings())]), ct);
            return;
        }

        var result = target.Verb switch
        {
            ChatProposalVerb.Do => await proposals.PressAsync(target.ProposalId, link.PersonId, name, PartProposals.Do, ct),
            ChatProposalVerb.No => await proposals.PressAsync(target.ProposalId, link.PersonId, name, PartProposals.No, ct),
            _ => await proposals.UndoAsync(target.ProposalId, link.PersonId, name, ct),
        };

        switch (result.Case)
        {
            case PartPressCase.NotFound:
                await ReplyAsync(workspaceId, press, Say("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead."), ct);
                return;

            case PartPressCase.NotAllowed:
                // Only the presser sees it, and the message is left as it is: the buttons stay.
                await ReplyAsync(workspaceId, press, Say("You may not do this", Capitalized(result.Why)), ct);
                return;

            case PartPressCase.Refused:
                // The same: the proposal is still open, for whoever can get past the rule, or for later.
                await ReplyAsync(workspaceId, press, Say("Nothing was done", Capitalized(result.Why)), ct);
                return;
        }

        if (result.Proposal is not { } row) return;

        // An undo that put nothing back says why in the message, and the buttons go: nothing more to press here.
        var content = target.Verb == ChatProposalVerb.Undo && result.Case != PartPressCase.Done && row.State == EfHatchPartProposal.DoneAlone
            ? messages.BuildNotUndone(row, result.Why ?? "it could not be put back")
            : messages.Build(row);

        await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [], content, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task ReplyAsync(int workspaceId, ChatPress press, ChatMessageContent reply, CancellationToken ct)
    {
        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, reply, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning(
                    "A reply to a button press in chat workspace {WorkspaceId} was not sent: {Sentence}", workspaceId, result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning(
                "A reply to a button press in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }

    private static ChatMessageContent Say(string title, string? body) => new(title, body, [], []);

    private static string? Capitalized(string? sentence) =>
        string.IsNullOrEmpty(sentence) ? sentence : char.ToUpperInvariant(sentence[0]) + sentence[1..];
}
