using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A message somebody reacts to with the workspace's filing emoji, turned into the mention
/// <see cref="ChatMentionFiler.HandleAsync(int, ChatMention, CancellationToken)"/> expects and filed the
/// same way. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack. The reaction's own name
/// is already matched before this runs (<see cref="ChatListenServiceTests"/> covers that filter).
/// </summary>
public class ChatReactionFilerTests
{
    private const string Channel = ChatMentionFilerTests.Channel;

    [Fact]
    public async Task TheReactedMessage_FilesOneTicket_RepliesInItsThread_AndMarksItDone()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "bug The page will not load\nIt spins.", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        var issue = await t.Db.Issues.SingleAsync(i => i.Number == 1);
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal("It spins.", issue.Description);
        Assert.NotNull(issue.ChatProvider);
        Assert.Equal(Channel, issue.ChatChannelName);

        var (token, channel, thread, _) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal(FakeChatProvider.AcmeToken, token);
        Assert.Equal(Channel, channel);
        Assert.Equal("1.5", thread);

        Assert.Equal(
            [(FakeChatProvider.AcmeToken, Channel, "1.5", ChatMentionFiler.FiledReaction), (FakeChatProvider.AcmeToken, Channel, "1.5", "beetle")],
            t.Provider.Reactions);
    }

    [Fact]
    public async Task TheTitleTypeAndDescription_ComeFromTheMessageItself()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "story A list of runners\nOne a column.", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("story", issue.Type);
        Assert.Equal("A list of runners", issue.Title);
        Assert.Equal("One a column.", issue.Description);
    }

    [Fact]
    public async Task TheTicketIsFiledInTheNameOfTheReactor_NotTheMessagesAuthor()
    {
        var t = await NewAsync();
        // U9 wrote the message; U1, linked to Ada, is the one who reacted.
        Message(t, "1.5", "U9", "bug The page will not load", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("Ada", issue.CreatedBy);
    }

    [Fact]
    public async Task AMessageAlreadyMarkedDone_IsNotFiledAgain_WhoeverReacts_AndHoweverOften()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "bug The page will not load", thread: "1.5", reactions: [ChatMentionFiler.FiledReaction]);

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);
        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U2", Channel, "1.5", "ticket"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Empty(t.Provider.ThreadPosts);
        Assert.Empty(t.Provider.Reactions);
    }

    [Fact]
    public async Task AMessageThatCannotBeRead_FilesNothing()
    {
        var t = await NewAsync();
        // No script for "C1:1.5": the fake refuses it.

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AMessageWithNoWords_FilesNothing()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
    }

    private static void Message(Theatre t, string ts, string author, string text, string thread, IReadOnlyList<string>? reactions = null) =>
        t.Provider.MessagesByKey[$"{Channel}:{ts}"] = ChatMessageRead.Of(author, text, [], [], thread, reactions ?? []);

    private static async Task<Theatre> NewAsync()
    {
        var t = await ChatMentionFilerTests.NewAsync();
        var reactions = new ChatReactionFiler(t.Provider, t.Filer, NullLogger<ChatReactionFiler>.Instance);

        return new Theatre(t.Db, t.Provider, t.Filer, reactions, t.Workspace);
    }

    private sealed record Theatre(HatchContext Db, FakeChatProvider Provider, ChatMentionFiler Filer, ChatReactionFiler Reactions, int Workspace);
}
