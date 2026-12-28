using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A pasted link to a ticket gets a card with its title, type and column. In memory, with
/// <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatLinkCardsTests
{
    private const string Home = "https://hatch.example";
    private const string Message = "1700000000.000100";

    private sealed record World(Theatre T, ChatLinkCards Cards)
    {
        public Task Paste(params string[] urls) =>
            Cards.HandleAsync(T.Workspace, new ChatLinkShared(Channel, Message, urls), default);

        /// <summary>The cards drawn by the one call made.</summary>
        public IReadOnlyDictionary<string, ChatMessageContent> Drawn => Assert.Single(T.Provider.Unfurls).Cards;
    }

    private static async Task<World> NewWorldAsync(string? typeEmoji = null)
    {
        var t = await NewAsync(secondProject: true, typeEmoji: typeEmoji);
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Home }));
        t.Db.Issues.Add(Issue(t.Demo, 12, "bug", "The export page will not load", t.Backlog));
        t.Db.Issues.Add(Issue(t.Ha, 3, "story", "A list of runners", t.Leftmost));
        await t.Db.SaveChangesAsync();
        return new World(t, new ChatLinkCards(t.Db, t.Filer, t.Provider, links, new ChatLinkCardsReplied(t.Time), NullLogger<ChatLinkCards>.Instance));
    }

    private static EfHatchIssue Issue(int project, int number, string type, string title, int status) => new()
    {
        ProjectId = project, Number = number, Type = type, Title = title, Description = "", StatusId = status,
        Rank = number, CreatedBy = "Ada", CreatedAt = Now, UpdatedAt = Now,
    };

    private static string Plain(ChatMessageContent content) => SlackChatProvider.Format(content);

    [Fact]
    public async Task ALinkInAnotherAppsMessage_MakesTheSameSingleUnfurlCall()
    {
        var w = await NewWorldAsync();
        var url = $"{Home}/issues/DEMO-12";

        await w.Cards.HandleAsync(w.T.Workspace, new ChatLinkShared(Channel, Message, [url], Message, ByApp: true), default);

        var call = Assert.Single(w.T.Provider.Unfurls);
        Assert.Equal((FakeChatProvider.AcmeToken, Channel, Message), (call.Token, call.ChannelId, call.MessageId));
        Assert.Equal(url, Assert.Single(call.Cards).Key);
    }

    // ---- a reply where Slack will not draw the cards ----

    private const string Thread = "1700000000.000001";

    private static Task AppPostsAsync(World w, string message, string? thread, params string[] urls) =>
        w.Cards.HandleAsync(w.T.Workspace, new ChatLinkShared(Channel, message, urls, thread, ByApp: true), default);

    [Fact]
    public async Task AnAppsMessage_RefusedAsNotShared_GetsOneReply_WithACardForEachTicket()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;

        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12", $"{Home}/issues/HA-3", $"{Home}/issues/DEMO-12?tab=1");

        var post = Assert.Single(w.T.Provider.ThreadPosts);
        Assert.Equal((FakeChatProvider.AcmeToken, Channel, Message), (post.Token, post.ChannelId, post.ThreadId));
        Assert.Equal("Linked tickets", post.Content.Title);
        Assert.Equal(
            "*Linked tickets*\n" +
            "🪲 bug <https://hatch.example/issues/DEMO-12|DEMO-12> The export page will not load - Backlog\n" +
            "📘 story <https://hatch.example/issues/HA-3|HA-3> A list of runners - Ideas",
            Plain(post.Content));
    }

    [Fact]
    public async Task AnAppsMessage_InAThread_IsAnsweredUnderTheThread()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;

        await AppPostsAsync(w, Message, Thread, $"{Home}/issues/DEMO-12");

        var post = Assert.Single(w.T.Provider.ThreadPosts);
        Assert.Equal(Thread, post.ThreadId);
        // One ticket is the card a pasted link gets.
        Assert.Equal("DEMO-12 The export page will not load", post.Content.Title);
        Assert.Contains("Column: Backlog", post.Content.Lines);
    }

    [Theory]
    [InlineData(ChatUnfurlOutcome.Refused)]
    [InlineData(ChatUnfurlOutcome.Drawn)]
    public async Task AnAppsMessage_NotRefusedAsNotShared_GetsNoReply(ChatUnfurlOutcome outcome)
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = outcome;

        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");

        Assert.Empty(w.T.Provider.ThreadPosts);
    }

    [Fact]
    public async Task APersonsLink_RefusedAsNotShared_GetsNoReply()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;

        await w.Paste($"{Home}/issues/DEMO-12");

        Assert.Single(w.T.Provider.Unfurls);
        Assert.Empty(w.T.Provider.ThreadPosts);
    }

    [Fact]
    public async Task TheSameAppsMessageHeardTwice_GetsOneReply()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;

        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");
        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");

        Assert.Single(w.T.Provider.ThreadPosts);
        Assert.Single(w.T.Provider.Unfurls);
    }

    [Fact]
    public async Task APastedLinksEvent_ForAMessageAlreadyRepliedTo_MakesNoUnfurlCall()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;
        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");
        w.T.Provider.Unfurls.Clear();

        await w.Paste($"{Home}/issues/DEMO-12");

        Assert.Empty(w.T.Provider.Unfurls);
        Assert.Single(w.T.Provider.ThreadPosts);
    }

    [Fact]
    public async Task AReplyThatFails_IsNotTriedAgain()
    {
        var w = await NewWorldAsync();
        w.T.Provider.UnfurlOutcome = ChatUnfurlOutcome.NotShared;
        w.T.Provider.ThreadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "Slack refused");

        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");
        await AppPostsAsync(w, Message, null, $"{Home}/issues/DEMO-12");

        Assert.Single(w.T.Provider.ThreadPosts);
    }

    // ---- 1: a card for a ticket ----

    [Fact]
    public async Task ALinkToATicket_ShowsItsTitleTypeAndColumn_UnderTheMessage()
    {
        var w = await NewWorldAsync();
        var url = $"{Home}/issues/DEMO-12";

        await w.Paste(url);

        var call = Assert.Single(w.T.Provider.Unfurls);
        Assert.Equal((FakeChatProvider.AcmeToken, Channel, Message), (call.Token, call.ChannelId, call.MessageId));
        var card = Assert.Single(call.Cards);
        Assert.Equal(url, card.Key);
        Assert.Equal("DEMO-12 The export page will not load", card.Value.Title);
        Assert.Equal(("DEMO-12", $"{Home}/issues/DEMO-12"), (card.Value.TitleLink!.Label, card.Value.TitleLink.Url));
        Assert.Equal(
            "🪲 bug *<https://hatch.example/issues/DEMO-12|DEMO-12> The export page will not load*\nColumn: Backlog",
            Plain(card.Value));
    }

    [Fact]
    public async Task TheWorkspacesTypeEmoji_AppliesToTheCard()
    {
        var w = await NewWorldAsync(typeEmoji: "issue-{type}");

        await w.Paste($"{Home}/issues/DEMO-12");

        Assert.StartsWith(":issue-bug:", Plain(Assert.Single(w.Drawn).Value));
    }

    // ---- 2: several links ----

    [Fact]
    public async Task SeveralLinks_MakeOneCall_WithOneCardForEachTicket()
    {
        var w = await NewWorldAsync();
        var one = $"{Home}/issues/DEMO-12";
        var two = $"{Home}/issues/HA-3";

        await w.Paste(one, two, one);

        Assert.Equal([one, two], w.Drawn.Keys.Order());
        Assert.Equal("DEMO-12 The export page will not load", w.Drawn[one].Title);
        Assert.Equal("HA-3 A list of runners", w.Drawn[two].Title);
        Assert.Contains("Column: Ideas", w.Drawn[two].Lines);
    }

    [Fact]
    public async Task NoMoreThanTwentyCards_AreDrawnForOneMessage()
    {
        var w = await NewWorldAsync();
        for (var n = 100; n < 130; n++) w.T.Db.Issues.Add(Issue(w.T.Ha, n, "task", $"Task {n}", w.T.Backlog));
        await w.T.Db.SaveChangesAsync();

        await w.Paste(Enumerable.Range(100, 30).Select(n => $"{Home}/issues/HA-{n}").ToArray());

        Assert.Equal(ChatLinkCards.MaxCards, w.Drawn.Count);
        Assert.Equal(20, ChatLinkCards.MaxCards);
        Assert.Contains($"{Home}/issues/HA-100", w.Drawn.Keys);
        Assert.DoesNotContain($"{Home}/issues/HA-120", w.Drawn.Keys);
    }

    // ---- 3: a query or a # part ----

    [Theory]
    [InlineData("?tab=1")]
    [InlineData("#c-4")]
    [InlineData("?a=1#b")]
    public async Task ALinkWithAQueryOrAFragment_StillGetsItsCard_UnderTheAddressAsSent(string tail)
    {
        var w = await NewWorldAsync();
        var url = $"{Home}/issues/DEMO-12{tail}";

        await w.Paste(url);

        Assert.Equal(url, Assert.Single(w.Drawn).Key);
    }

    [Fact]
    public async Task ALowerCaseKey_IsReadAsUpperCase()
    {
        var w = await NewWorldAsync();

        await w.Paste($"{Home}/issues/demo-12");

        Assert.Equal("DEMO-12 The export page will not load", Assert.Single(w.Drawn).Value.Title);
    }

    // ---- 4: no card, and nothing said ----

    [Theory]
    [InlineData("https://hatch.example/board")]
    [InlineData("https://hatch.example/issues/DEMO-12/edit")]
    [InlineData("https://hatch.example/issues/DEMO-12/")]
    [InlineData("https://other.example/issues/DEMO-12")]
    [InlineData("http://hatch.example/issues/DEMO-12")]
    [InlineData("https://hatch.example/issues/DEMO-99")]
    [InlineData("not a link")]
    public async Task ALinkThatIsNoTicketHere_CallsNothing(string url)
    {
        var w = await NewWorldAsync();

        await w.Paste(url);

        Assert.Empty(w.T.Provider.Unfurls);
        AssertNothingSaid(w);
    }

    [Fact]
    public async Task AHiddenTicket_AnUnboundProject_ANonBoardType_AndAMissingOne_CallNothing()
    {
        var w = await NewWorldAsync();
        var other = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");
        w.T.Db.Issues.Add(Issue(other, 1, "task", "Not for this workspace", w.T.Backlog));
        w.T.Db.Issues.Add(Issue(w.T.Ha, 7, EfHatchIssue.Todo, "A private todo", w.T.Backlog));
        await w.T.Db.SaveChangesAsync();

        await w.Paste($"{Home}/issues/ELSE-1", $"{Home}/issues/HA-7", $"{Home}/issues/HA-99");

        Assert.Empty(w.T.Provider.Unfurls);
        AssertNothingSaid(w);
    }

    [Fact]
    public async Task InAMix_OnlyTheTicketsThatCanBeShownGetACard()
    {
        var w = await NewWorldAsync();
        var other = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");
        w.T.Db.Issues.Add(Issue(other, 1, "task", "Not for this workspace", w.T.Backlog));
        await w.T.Db.SaveChangesAsync();
        var shown = $"{Home}/issues/DEMO-12";

        await w.Paste($"{Home}/issues/ELSE-1", shown, $"{Home}/issues/HA-99", $"{Home}/issues/DEMO-13");

        Assert.Equal(shown, Assert.Single(w.Drawn).Key);
    }

    [Fact]
    public async Task AKeyOfOneProject_WithTheNumberOfAnotherProjectsTicket_IsNoTicket()
    {
        var w = await NewWorldAsync();

        // DEMO-3 does not exist; HA-3 and DEMO-12 do. Matching the key and the number apart would find one.
        await w.Paste($"{Home}/issues/DEMO-3", $"{Home}/issues/HA-12");

        Assert.Empty(w.T.Provider.Unfurls);
    }

    [Fact]
    public async Task ATokenThatCannotBeOpened_CallsNothing()
    {
        var w = await NewWorldAsync();
        (await w.T.Db.ChatWorkspaces.SingleAsync()).Token = "not a sealed token";
        await w.T.Db.SaveChangesAsync();

        await w.Paste($"{Home}/issues/DEMO-12");

        Assert.Empty(w.T.Provider.Unfurls);
    }

    [Fact]
    public async Task NothingIsStored()
    {
        var w = await NewWorldAsync();
        var issues = await w.T.Db.Issues.CountAsync();

        await w.Paste($"{Home}/issues/DEMO-12");

        Assert.Equal(issues, await w.T.Db.Issues.CountAsync());
        Assert.Empty(w.T.Db.ChatFiledThreads);
        Assert.Empty(w.T.Db.ChatFilingReplies);
    }

    private static void AssertNothingSaid(World w)
    {
        Assert.Empty(w.T.Provider.Sends);
        Assert.Empty(w.T.Provider.Posts);
        Assert.Empty(w.T.Provider.ThreadPosts);
        Assert.Empty(w.T.Provider.Replies);
        Assert.Empty(w.T.Provider.Reactions);
    }
}
