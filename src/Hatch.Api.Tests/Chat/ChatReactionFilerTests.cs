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
        Message(t, "1.5", "U9", "type: bug\nThe page will not load\nIt spins.", thread: "1.5");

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
        Message(t, "1.5", "U9", "type: bug\nThe page will not load", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("Ada", issue.CreatedBy);
    }

    [Fact]
    public async Task AMessageAlreadyMarkedDone_IsNotFiledAgain_WhoeverReacts_AndHoweverOften()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "type: bug\nThe page will not load", thread: "1.5", reactions: [ChatMentionFiler.FiledReaction]);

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

    [Fact]
    public async Task ATypeEmoji_FilesThatType_WhateverTheWordsSay_InTheReactorsName_WithNoFilingEmoji()
    {
        var t = await NewAsync(filingEmoji: null, typeEmoji: "issue-{type}");
        Message(t, "1.5", "U9", "task The page will not load\nIt spins.", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "issue-bug"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal("It spins.", issue.Description);
        Assert.Equal("Ada", issue.CreatedBy);
        var (_, _, thread, _) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal("1.5", thread);
        Assert.Equal(
            [(FakeChatProvider.AcmeToken, Channel, "1.5", ChatMentionFiler.FiledReaction), (FakeChatProvider.AcmeToken, Channel, "1.5", "issue-bug")],
            t.Provider.Reactions);
    }

    [Theory]
    [InlineData("issue-bug", null)]
    [InlineData("beetle", "issue-{type}")]
    [InlineData("issue-todo", "issue-{type}")]
    [InlineData("thumbsup", "issue-{type}")]
    public async Task AReactionThatIsNeitherTheFilingEmojiNorATypeEmoji_FilesNothing(string name, string? pattern)
    {
        var t = await NewAsync(filingEmoji: null, typeEmoji: pattern);
        Message(t, "1.5", "U9", "task The page will not load", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", name), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Empty(t.Provider.ThreadPosts);
        Assert.Empty(t.Provider.Reactions);
    }

    [Theory]
    [InlineData("ticket")]
    [InlineData("issue-bug")]
    public async Task AMessageAlreadyMarkedDone_IsNotFiledByATypeEmoji_AnyMoreThanByTheFilingEmoji(string name)
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");
        Message(t, "1.5", "U9", "task The page will not load", thread: "1.5", reactions: [ChatMentionFiler.FiledReaction]);

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", name), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Empty(t.Provider.Reactions);
    }

    [Fact]
    public async Task WithSeveralProjectsAndNoneNamed_ThePressFilesTheReactionsType()
    {
        var t = await NewAsync(secondProject: true, filingEmoji: null, typeEmoji: "issue-{type}");
        Message(t, "1.5", "U9", "task The page will not load", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "issue-bug"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var ask = await t.Db.ChatFilingReplies.SingleAsync();
        var press = new ChatPress("U1", ask.ChannelId, ask.MessageId, "hatch.fix:project:" + t.Ha, null, "https://chat.example.test/reply");
        Assert.True(await t.Filer.FileFromAskAsync(t.Workspace, press, t.Ha, default));

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
    }

    [Fact]
    public async Task TheFilingEmoji_StillFilesTheTypeFromTheWords_WhileAPatternIsSet()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");
        Message(t, "1.5", "U9", "story A list of runners", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "ticket"), default);

        Assert.Equal("story", (await t.Db.Issues.SingleAsync()).Type);
    }

    [Fact]
    public async Task AReactionNamedNeitherTheFilingEmojiNorAType_FilesNothing_EvenIfTheListenerLetItThrough()
    {
        var t = await NewAsync();
        Message(t, "1.5", "U9", "type: bug\nThe page will not load", thread: "1.5");

        await t.Reactions.HandleAsync(t.Workspace, new ChatReactionAdded("U1", Channel, "1.5", "rocket"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
    }

    private static void Message(Theatre t, string ts, string author, string text, string thread, IReadOnlyList<string>? reactions = null) =>
        t.Provider.MessagesByKey[$"{Channel}:{ts}"] = ChatMessageRead.Of(author, text, [], [], thread, reactions ?? []);

    private static async Task<Theatre> NewAsync(bool secondProject = false, string? filingEmoji = "ticket", string? typeEmoji = null)
    {
        var t = await ChatMentionFilerTests.NewAsync(secondProject: secondProject, typeEmoji: typeEmoji, filingEmoji: filingEmoji);
        var reactions = new ChatReactionFiler(t.Provider, t.Filer, NullLogger<ChatReactionFiler>.Instance);

        return new Theatre(t.Db, t.Provider, t.Filer, reactions, t.Workspace, t.Ha);
    }

    private sealed record Theatre(HatchContext Db, FakeChatProvider Provider, ChatMentionFiler Filer, ChatReactionFiler Reactions, int Workspace, int Ha);
}
