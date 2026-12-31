using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A message posted to a channel whose room files every message, filed as a mention would be and
/// silent where there is nothing to file. In memory, with <see cref="FakeChatProvider"/>; nothing calls
/// Slack. Which messages reach a handler at all is <see cref="SlackChatProviderListenTests"/> and
/// <see cref="ChatListenServiceTests"/>.
/// </summary>
public class ChatChannelMessageFilerTests
{
    private const string Channel = ChatMentionFilerTests.Channel;

    [Fact]
    public async Task ATopLevelMessage_FilesOneTicket_AndIsAnsweredInItsThread()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load\nIt spins."), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal("It spins.", issue.Description);
        Assert.Equal("Ada", issue.CreatedBy);

        var (_, channel, thread, _) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal(Channel, channel);
        Assert.Equal("1.5", thread);
        Assert.Contains(t.Provider.Reactions, r => r.Name == ChatMentionFiler.FiledReaction);
    }

    [Fact]
    public async Task ARoomWithTheSwitchOff_FilesNothing()
    {
        var t = await NewAsync(files: false);

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load"), default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task AChannelThatIsNoRoom_FilesNothing()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load") with { ChannelId = "C404" }, default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task AReplyInAThread_FilesNothing()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load") with { ThreadId = "1.1" }, default);

        await AssertSilentAsync(t);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("help")]
    [InlineData("bug")]
    public async Task AMessageWithNothingToFile_IsNotAnswered(string text)
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted(text), default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task WithNoProjectBound_NothingIsSaid()
    {
        var t = await NewAsync();
        t.Db.ChatWorkspaceProjects.RemoveRange(t.Db.ChatWorkspaceProjects);
        await t.Db.SaveChangesAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load"), default);

        await AssertSilentAsync(t);
    }

    [Fact]
    public async Task ARoomThatNamesNoOneProject_AsksWithButtons()
    {
        var t = await NewAsync(secondProject: true);

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("Which project is it for?", content.Title);
        Assert.Equal(2, content.Actions!.Count);
    }

    [Fact]
    public async Task AMessageSentTwice_FilesOneTicket()
    {
        var t = await NewAsync();

        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load"), default);
        await t.Handler.HandleAsync(t.Workspace, Posted("type: bug\nThe page will not load"), default);

        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Single(t.Provider.ThreadPosts);
    }

    private static ChatMessagePosted Posted(string text) => new("U1", Channel, "1.5", "1.5", text, [], "channel");

    private static async Task AssertSilentAsync(Theatre t)
    {
        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Empty(t.Provider.ThreadPosts);
        Assert.Empty(t.Provider.Reactions);
    }

    private static async Task<Theatre> NewAsync(bool files = true, bool secondProject = false)
    {
        var t = await ChatMentionFilerTests.NewAsync(secondProject);
        (await t.Db.ChatRooms.SingleAsync()).FilesMessages = files;
        await t.Db.SaveChangesAsync();

        return new Theatre(t.Db, t.Provider, new ChatChannelMessageFiler(t.Db, t.Filer), t.Workspace);
    }

    private sealed record Theatre(HatchContext Db, FakeChatProvider Provider, ChatChannelMessageFiler Handler, int Workspace);
}
