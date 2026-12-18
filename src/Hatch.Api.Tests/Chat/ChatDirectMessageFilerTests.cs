using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A message sent to the app directly, or a group direct message that mentions it, filed and answered
/// as a mention is. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack. Which messages
/// reach a handler at all is <see cref="SlackChatProviderListenTests"/> and
/// <see cref="ChatListenServiceTests"/>.
/// </summary>
public class ChatDirectMessageFilerTests
{
    private const string Direct = "D1";

    [Theory]
    [InlineData("im")]
    [InlineData("mpim")]
    public async Task ADirectMessage_FilesOneTicket_AndIsAnsweredInItsThread(string channelType)
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("bug The export page will not load") with { ChannelType = channelType }, default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.NotNull(issue.ChatProvider);
        Assert.Null(issue.ChatChannelName);
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The export page will not load", issue.Title);
        Assert.Equal("Ada", issue.CreatedBy);

        var (_, channel, thread, _) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal(Direct, channel);
        Assert.Equal("1.5", thread);
        Assert.Contains(t.Provider.Reactions, r => r.Name == ChatMentionFiler.FiledReaction);
    }

    [Fact]
    public async Task WithSeveralProjects_ItAsksWithButtons_AndThePressFiles()
    {
        var t = await NewAsync(secondProject: true);

        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("Which project is it for?", content.Title);
        Assert.Equal(2, content.Actions!.Count);

        var ask = await t.Db.ChatFilingReplies.SingleAsync();
        var press = new ChatPress("U1", ask.ChannelId, ask.MessageId, "hatch.fix:project:" + t.Ha, null, "https://chat.example.test/reply");
        Assert.True(await t.Filer.FileFromAskAsync(t.Workspace, press, t.Ha, default));

        Assert.Equal("The page will not load", (await t.Db.Issues.SingleAsync()).Title);
    }

    [Theory]
    [InlineData("help")]
    [InlineData("hello")]
    public async Task HelpAndHello_GetTheHelpAMentionGets(string text)
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted(text), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Equal("I file tickets.", Assert.Single(t.Provider.ThreadPosts).Content.Title);
    }

    [Theory]
    [InlineData("channel")]
    [InlineData("group")]
    [InlineData(null)]
    public async Task AnyOtherConversation_FilesNothing(string? channelType)
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load") with { ChannelType = channelType }, default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task AReplyInAThread_FilesNothing()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load") with { ThreadId = "1.1" }, default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task AReplyAfterAFiling_IsAppended_AndFilesNoSecondTicket()
    {
        var t = await NewAsync();
        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load"), default);
        var reply = new ChatMessagePosted("U1", Direct, "1.6", "1.5", "It spins.", [], "im");

        await t.Filer.HandleAsync(t.Workspace, reply, default);
        await t.Handler.HandleAsync(t.Workspace, reply, default);

        Assert.Equal("It spins.", (await t.Db.Issues.SingleAsync()).Description);
        Assert.Single(t.Provider.ThreadPosts);
    }

    [Fact]
    public async Task AMessageSentTwice_FilesOneTicket()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load"), default);
        await t.Handler.HandleAsync(t.Workspace, Posted("bug The page will not load"), default);

        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Single(t.Provider.ThreadPosts);
    }

    private static ChatMessagePosted Posted(string text) => new("U1", Direct, "1.5", "1.5", text, [], "im");

    private static async Task AssertSilentAsync(Theatre t)
    {
        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Empty(t.Provider.ThreadPosts);
        Assert.Empty(t.Provider.Reactions);
    }

    private static async Task<Theatre> NewAsync(bool secondProject = false)
    {
        var t = await ChatMentionFilerTests.NewAsync(secondProject);

        return new Theatre(t.Db, t.Provider, t.Filer, new ChatDirectMessageFiler(t.Db, t.Filer), t.Workspace, t.Ha);
    }

    private sealed record Theatre(
        HatchContext Db, FakeChatProvider Provider, ChatMentionFiler Filer, ChatDirectMessageFiler Handler, int Workspace, int Ha);
}
