using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The <c>/hatch</c> command: it files a ticket, shows one, or says how to use it, and whatever it
/// says is for the typist alone. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatCommandHandlerTests
{
    private const string ReplyUrl = "https://reply.example/secret-command-address";
    private const string PressUrl = "https://reply.example/secret-press-address";

    private sealed record World(Theatre T, ChatCommandHandler Handler, ChatFixPressHandler Press, ChatSharePressHandler Share)
    {
        public Task Type(string text, string member = "U1", string channel = Channel) =>
            Handler.HandleAsync(T.Workspace, new ChatCommand(member, channel, text, ReplyUrl), default);

        public Task PressAsk(string action, string member = "U1") =>
            Press.HandleAsync(T.Workspace, new ChatPress(member, Channel, "ephemeral-ts", action, null, PressUrl), default);

        public Task PressShare(string action, string member = "U1", string messageId = "ephemeral-ts") =>
            Share.HandleAsync(T.Workspace, new ChatPress(member, Channel, messageId, action, null, PressUrl), default);

        /// <summary>What was said to the typist, the only place a command may answer.</summary>
        public ChatMessageContent Said => T.Provider.Replies.Last().Content;
    }

    private static async Task<World> NewWorldAsync(bool secondProject = false)
    {
        var t = await NewAsync(secondProject);
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example" }));
        var handler = new ChatCommandHandler(t.Db, t.Filer, t.Provider, links, NullLogger<ChatCommandHandler>.Instance);
        var fixes = new ChatFilingFixes(
            t.Db, t.Filer, t.Provider, links, Options.Create(new AuthOptions { Enabled = false }), t.Time,
            NullLogger<ChatFilingFixes>.Instance);
        var cardsReplied = new ChatLinkCardsReplied(t.Time);
        return new World(
            t, handler, new ChatFixPressHandler(fixes, t.Provider, links, NullLogger<ChatFixPressHandler>.Instance),
            new ChatSharePressHandler(t.Db, t.Filer, t.Provider, links, cardsReplied, NullLogger<ChatSharePressHandler>.Instance));
    }

    /// <summary>A ticket in a project no workspace is bound to, and one of a type the board does not show, in the bound one.</summary>
    private static async Task<(string Elsewhere, string Todo)> HiddenAsync(World w)
    {
        var other = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");
        w.T.Db.Issues.Add(Issue(other, 1, "task", "Not for this workspace", w.T.Backlog));
        w.T.Db.Issues.Add(Issue(w.T.Ha, 7, EfHatchIssue.Todo, "A private todo", w.T.Backlog));
        await w.T.Db.SaveChangesAsync();
        return ("ELSE-1", "HA-7");
    }

    private static EfHatchIssue Issue(int project, int number, string type, string title, int status) => new()
    {
        ProjectId = project, Number = number, Type = type, Title = title, Description = "", StatusId = status,
        Rank = number, CreatedBy = "Ada", CreatedAt = Now, UpdatedAt = Now,
    };

    private static string Plain(ChatMessageContent content) => SlackChatProvider.Format(content);

    // ---- 1: filing ----

    [Fact]
    public async Task ACommand_FilesTheTicket_AndSaysSoToTheTypistAlone_WithTheKeyALink()
    {
        var w = await NewWorldAsync();

        await w.Type("bug The export page will not load");

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal(("work", "The export page will not load", "Ada"), (issue.Type, issue.Title, issue.CreatedBy));
        Assert.Equal(Categories.Bug, issue.Category);
        Assert.Equal(w.T.Backlog, issue.StatusId);

        var (url, content) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Equal("HA-1 The export page will not load", content.Title);
        Assert.Equal("https://hatch.example/issues/HA-1", content.TitleLink!.Url);
        Assert.Equal(
            "created 🧩 work *<https://hatch.example/issues/HA-1|HA-1> The export page will not load*",
            Plain(content).Split('\n')[0]);
        Assert.Contains("Type: work · Category: bug", content.Lines[0]);
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(["work", "epic", "story", "task", "bug"], content.Actions!.Take(5).Select(a => a.Label));
        Assert.Equal(
            [
                $"hatch.fix:type:work:{row.Id}", $"hatch.fix:type:epic:{row.Id}", $"hatch.fix:type:story:{row.Id}",
                $"hatch.fix:type:task:{row.Id}", $"hatch.fix:type:bug:{row.Id}",
            ],
            content.Actions!.Take(5).Select(a => a.Id));
        var share = Assert.Single(content.Actions!, a => a.Id.StartsWith(ChatShareAction.Prefix, StringComparison.Ordinal));
        Assert.Equal(($"hatch.share:{issue.Id}", "Post in channel"), (share.Id, share.Label));
        Assert.DoesNotContain("use Hatch", string.Join("\n", content.Lines));
        Assert.False(w.T.Provider.ReplaceOriginals.Single());
    }

    [Fact]
    public async Task ACommand_OffersTheOtherProject_AsAButton_CarryingItsRow()
    {
        var w = await NewWorldAsync(secondProject: true);

        await w.Type("DEMO type: bug\nThe export page will not load");

        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        var project = Assert.Single(w.Said.Actions!, a => a.Id.StartsWith("hatch.fix:project:", StringComparison.Ordinal));
        Assert.Equal($"hatch.fix:project:{w.T.Ha}:{row.Id}", project.Id);
        Assert.Equal("HA", project.Label);
    }

    [Fact]
    public async Task ACommand_LeavesNoTrailOfAThread_AndSaysNothingInAnyChannel()
    {
        var w = await NewWorldAsync();

        await w.Type("type: bug\nThe export page will not load");

        Assert.Empty(w.T.Db.ChatFiledThreads);
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal((await w.T.Db.Issues.SingleAsync()).Id, row.IssueId);
        Assert.Equal("U1", row.MemberId);
        Assert.StartsWith("command-", row.MessageId);
        Assert.Equal((null, null), (row.Mention, row.FiledMessageId));
        Assert.Equal(Now, row.CreatedAt);
        Assert.Empty(w.T.Provider.Reactions);
        Assert.Empty(w.T.Provider.ThreadPosts);
        Assert.Empty(w.T.Provider.Sends);
    }

    [Fact]
    public async Task ACommandSaying_Cancel_IsATitle_NotACancel()
    {
        var w = await NewWorldAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "type: bug\nFirst", []), default);

        await w.Type("cancel");

        Assert.Equal(["Cancel", "First"], (await w.T.Db.Issues.OrderBy(i => i.Id).Select(i => i.Title).ToListAsync()).Order());
    }

    // ---- 2 and 3: a key on its own shows a ticket ----

    [Theory]
    [InlineData("HA-1")]
    [InlineData("ha-1")]
    [InlineData("Ha-1")]
    [InlineData("  HA-1  ")]
    public async Task AKeyOnItsOwn_ShowsTheTicket_InAnyCase_AndFilesNothing(string typed)
    {
        var w = await NewWorldAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "type: bug\nThe page will not load", []), default);

        await w.Type(typed);

        var issue = await w.T.Db.Issues.SingleAsync();
        var (url, content) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Equal("HA-1 The page will not load", content.Title);
        Assert.Equal(("HA-1", "https://hatch.example/issues/HA-1"), (content.TitleLink!.Label, content.TitleLink.Url));
        Assert.Equal(["Column: Backlog"], content.Lines);
        Assert.Equal(
            "🪲 bug *<https://hatch.example/issues/HA-1|HA-1> The page will not load*\nColumn: Backlog",
            Plain(content));
        var share = Assert.Single(content.Actions!);
        Assert.Equal(($"hatch.share:{issue.Id}", "Post in channel"), (share.Id, share.Label));
    }

    [Fact]
    public async Task AKeyFollowedByWords_FilesATicket()
    {
        var w = await NewWorldAsync();

        await w.Type("HA-12 is broken");

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal("HA-12 is broken", issue.Title);
        Assert.Equal("created", Plain(w.Said).Split(' ')[0]);
    }

    // ---- 4: no such ticket ----

    [Fact]
    public async Task AKeyThatDoesNotExist_AnUnboundProject_AndANonBoardType_AnswerInTheSameWords()
    {
        var w = await NewWorldAsync();
        var (elsewhere, todo) = await HiddenAsync(w);

        await w.Type("HA-99");
        await w.Type(elsewhere);
        await w.Type(todo.ToLowerInvariant());

        Assert.Equal(
            ["There is no ticket HA-99 here.", "There is no ticket ELSE-1 here.", "There is no ticket HA-7 here."],
            w.T.Provider.Replies.Select(r => r.Content.Title));
        Assert.All(w.T.Provider.Replies, r => Assert.Null(r.Content.Body));
        Assert.Empty(w.T.Provider.Replies.SelectMany(r => r.Content.Lines));
        Assert.Equal(2, await w.T.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task AKeyOfNoProject_IsEchoedUpperCased()
    {
        var w = await NewWorldAsync();

        await w.Type("nope-5");

        Assert.Equal("There is no ticket NOPE-5 here.", w.Said.Title);
    }

    // ---- 5: help ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("help")]
    [InlineData("HELP")]
    [InlineData(" Help ")]
    public async Task NoWords_OrHelp_SaysHowToUseIt_AndFilesNothing(string typed)
    {
        var w = await NewWorldAsync();

        await w.Type(typed);

        Assert.Equal(ChatCommandHandler.HelpTitle, w.Said.Title);
        var all = string.Join("\n", w.Said.Lines);
        Assert.Contains("/hatch bug", all);
        Assert.Contains("/hatch DEMO-12", all);
        Assert.Empty(w.T.Db.Issues);
    }

    [Fact]
    public async Task HelpFollowedByWords_IsATitle()
    {
        var w = await NewWorldAsync();

        await w.Type("help with the export page");

        Assert.Equal("Help with the export page", (await w.T.Db.Issues.SingleAsync()).Title);
    }

    // ---- 6: private, wherever it is typed ----

    [Fact]
    public async Task EveryAnswer_GoesToTheReplyAddress_AndNoneIsPostedAnywhere_InAChannelTheAppIsNotIn()
    {
        var w = await NewWorldAsync(secondProject: true);
        await HiddenAsync(w);

        foreach (var typed in new[] { "", "help", "HA-7", "ZZ-1", "type: bug\nThe export page will not load", "DEMO type: bug\nA title", "bug" })
            await w.Type(typed, channel: "C-not-joined");

        Assert.Equal(7, w.T.Provider.Replies.Count);
        Assert.All(w.T.Provider.Replies, r => Assert.Equal(ReplyUrl, r.Url));
        Assert.Empty(w.T.Provider.ThreadPosts);
        Assert.Empty(w.T.Provider.Sends);
        Assert.Empty(w.T.Provider.Reactions);
    }

    [Fact]
    public async Task AThrowingReply_IsDropped_NoRetry_AndTheTicketIsStillFiled()
    {
        var w = await NewWorldAsync();
        w.T.Provider.ReplyScript = (url, _) => throw new HttpRequestException("failed at " + url);

        await w.Type("help");
        await w.Type("type: bug\nThe page will not load");

        // The ticket is filed even though nobody could be told.
        Assert.Equal(1, await w.T.Db.Issues.CountAsync());
        Assert.Equal(2, w.T.Provider.Replies.Count);
    }

    [Fact]
    public async Task ATypedTitleWithNoWords_IsToldHowToTypeIt_PrivatelyAndInTheCommandsTerms()
    {
        var w = await NewWorldAsync();

        await w.Type("bug");

        Assert.Equal("What should the ticket say?", w.Said.Title);
        Assert.Contains("/hatch bug The page will not load", w.Said.Body);
        Assert.DoesNotContain("Mention me", w.Said.Body);
    }

    // ---- 7: asking which project ----

    [Fact]
    public async Task WithNoProjectToChoose_ItAsksPrivately_WithAButtonForEach_AndFilesNothingYet()
    {
        var w = await NewWorldAsync(secondProject: true);

        await w.Type("type: bug\nThe export page will not load");

        Assert.Empty(w.T.Db.Issues);
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.StartsWith("command-", row.MessageId);
        Assert.NotNull(row.Mention);

        var ask = w.Said;
        Assert.Equal(ChatFiledReply.WhichProject, ask.Title);
        Assert.Contains("/hatch DEMO bug", ask.Body);
        Assert.Equal(
            [$"hatch.fix:ask:{w.T.Demo}:{row.Id}", $"hatch.fix:ask:{w.T.Ha}:{row.Id}"],
            ask.Actions!.Select(a => a.Id));
        Assert.Empty(w.T.Provider.ThreadPosts);
    }

    [Fact]
    public async Task PressingAProject_FilesTheTicket_AndTheAnswerReplacesTheQuestion()
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type("type: bug\nThe export page will not load\nIt spins.");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal((w.T.Demo, "bug", "The export page will not load", "It spins.", "Ada"), (issue.ProjectId, issue.Type, issue.Title, issue.Description, issue.CreatedBy));

        var (url, content) = w.T.Provider.Replies.Last();
        Assert.Equal(PressUrl, url);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
        Assert.Equal("DEMO-1 The export page will not load", content.Title);
        Assert.Equal(5, content.Actions!.Count(a => a.Id.StartsWith("hatch.fix:type:", StringComparison.Ordinal)));
        Assert.Contains(content.Actions!, a => a.Id == $"hatch.share:{issue.Id}");

        var kept = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal((issue.Id, null), (kept.IssueId, kept.Mention));
        Assert.Equal((null, null, null), (kept.FiledMessageId, kept.ReactedType, kept.ReactedName));
        Assert.Empty(w.T.Db.ChatFiledThreads);
        Assert.Empty(w.T.Provider.ThreadPosts);
        Assert.Empty(w.T.Provider.Reactions);
        Assert.Empty(w.T.Provider.Sends);
    }

    [Fact]
    public async Task AnotherPersonsPress_OnTheAsk_IsRefused_AndTheAskStaysOpenForTheTypist()
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type("type: bug\nThe export page will not load");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id), member: "U2");

        Assert.Empty(w.T.Db.Issues);
        Assert.Equal("This question is no longer open", w.Said.Title);
        Assert.NotNull((await w.T.Db.ChatFilingReplies.SingleAsync()).Mention);

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Ha, row.Id));

        Assert.Equal(w.T.Ha, (await w.T.Db.Issues.SingleAsync()).ProjectId);
    }

    [Fact]
    public async Task AnAskPressedTwice_FilesOnce()
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type("type: bug\nThe export page will not load");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));
        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Ha, row.Id));

        Assert.Equal(1, await w.T.Db.Issues.CountAsync());
        Assert.Equal("This question is no longer open", w.Said.Title);
    }

    [Fact]
    public async Task AnAskInAnotherChannel_IsNotFoundByAPressFromThisOne()
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type("type: bug\nThe export page will not load", channel: "C-elsewhere");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));

        Assert.Empty(w.T.Db.Issues);
    }

    [Fact]
    public async Task AnAskThatCannotBeSent_LeavesNoRowAndNoWords()
    {
        var w = await NewWorldAsync(secondProject: true);
        w.T.Provider.ReplyScript = (_, _) => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "no route");

        await w.Type("type: bug\nThe export page will not load");

        Assert.Empty(w.T.Db.ChatFilingReplies);
        Assert.Empty(w.T.Db.Issues);
    }

    // ---- search: tickets by their title ----

    [Theory]
    [InlineData("search")]
    [InlineData("SEARCH   ")]
    [InlineData("search !! ?")]
    [InlineData("Search ...")]
    public async Task Search_WithNoWords_SaysHowToUseIt_AndFilesNothing(string typed)
    {
        var w = await NewWorldAsync();

        await w.Type(typed);

        Assert.StartsWith("Type /hatch search", w.Said.Title);
        Assert.Contains("/hatch search export page", w.Said.Title);
        Assert.Equal(0, await w.T.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task Search_NeedsNoLinkedAccount()
    {
        var w = await NewWorldAsync();

        await w.Type("search", member: "U9");

        Assert.StartsWith("Type /hatch search", w.Said.Title);
    }

    [Fact]
    public async Task Help_ListsSearch_AndHowToFileATitleThatStartsWithIt()
    {
        var w = await NewWorldAsync();

        await w.Type("help");

        var all = string.Join("\n", w.Said.Lines);
        Assert.Contains("/hatch search export page", all);
        Assert.Contains("/hatch bug Search box is broken", all);
    }

    // ---- mine: the typist's own open tickets ----

    private sealed record Columns(int Open, int Closed, int Deferred);

    private static async Task<Columns> ColumnsAsync(World w)
    {
        var open = new EfHatchStatus { Name = "In Progress", SortOrder = 20 };
        var closed = new EfHatchStatus { Name = "Done", SortOrder = 90, IsTerminal = true };
        var deferred = new EfHatchStatus { Name = "Parked", SortOrder = 95, IsDeferred = true };
        w.T.Db.Statuses.AddRange(open, closed, deferred);
        await w.T.Db.SaveChangesAsync();
        return new Columns(open.Id, closed.Id, deferred.Id);
    }

    private static Task<Guid> AdaAsync(World w) =>
        w.T.Db.ChatLinks.Where(l => l.MemberId == "U1").Select(l => l.PersonId).SingleAsync();

    private static EfHatchIssue Mine(int project, int number, string title, int status, Guid? person, string type = "task")
    {
        var issue = Issue(project, number, type, title, status);
        issue.AssigneePersonId = person;
        return issue;
    }

    [Fact]
    public async Task Mine_ListsTheLinkedPersonsOpenTickets_NewestFirst_AndLeavesTheRestOut()
    {
        var w = await NewWorldAsync();
        var c = await ColumnsAsync(w);
        var ada = await AdaAsync(w);
        var (elsewhere, _) = await HiddenAsync(w);
        var other = await w.T.Db.Issues.Where(i => i.Project!.Key == "ELSE").SingleAsync();
        other.AssigneePersonId = ada;
        var todo = await w.T.Db.Issues.SingleAsync(i => i.Type == EfHatchIssue.Todo);
        todo.AssigneePersonId = ada;
        w.T.Db.Issues.AddRange(
            Mine(w.T.Ha, 1, "The first", w.T.Backlog, ada, "bug"),
            Mine(w.T.Ha, 2, "A closed one", c.Closed, ada),
            Mine(w.T.Ha, 3, "A parked one", c.Deferred, ada),
            Mine(w.T.Ha, 4, "Somebody else's", c.Open, Guid.NewGuid()),
            Mine(w.T.Ha, 5, "Nobody's", c.Open, null),
            Mine(w.T.Ha, 6, "The second", c.Open, ada));
        await w.T.Db.SaveChangesAsync();

        await w.Type("mine");

        var (url, content) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Equal(ChatCommandHandler.MineTitle, content.Title);
        var task = ChatTypeEmoji.For("task", null);
        var bug = ChatTypeEmoji.For("bug", null);
        Assert.Equal(
            $"*Your open tickets*\n{task} <https://hatch.example/issues/HA-6|HA-6> The second - In Progress\n" +
            $"{bug} <https://hatch.example/issues/HA-1|HA-1> The first - Backlog",
            Plain(content));
        Assert.DoesNotContain(elsewhere, Plain(content));
        Assert.Equal(6, await w.T.Db.Issues.CountAsync(i => i.Project!.Key == "HA" && i.Type != EfHatchIssue.Todo));
    }

    [Theory]
    [InlineData("MINE")]
    [InlineData("Mine")]
    [InlineData("  mine  ")]
    public async Task Mine_InAnyCase_ListsTheTickets_AndFilesNothing(string typed)
    {
        var w = await NewWorldAsync();
        w.T.Db.Issues.Add(Mine(w.T.Ha, 1, "The first", w.T.Backlog, await AdaAsync(w)));
        await w.T.Db.SaveChangesAsync();

        await w.Type(typed);

        Assert.Equal(ChatCommandHandler.MineTitle, w.Said.Title);
        Assert.Contains("HA-1", Plain(w.Said));
        Assert.Equal(1, await w.T.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task Mine_WithNoOpenTickets_SaysSo()
    {
        var w = await NewWorldAsync();

        await w.Type("mine");

        Assert.Equal("You have no open tickets here.", w.Said.Title);
        Assert.Empty(w.Said.Lines);
    }

    [Fact]
    public async Task Mine_WithMoreThanTwenty_ListsTwenty_AndLinksSearchForTheRest()
    {
        var w = await NewWorldAsync();
        var ada = await AdaAsync(w);
        w.T.Db.Statuses.Add(new EfHatchStatus { Name = "Ready \"for\" QA \\ more", SortOrder = 30 });
        await w.T.Db.SaveChangesAsync();
        for (var n = 1; n <= 23; n++) w.T.Db.Issues.Add(Mine(w.T.Ha, n, $"Ticket {n}", w.T.Backlog, ada));
        await w.T.Db.SaveChangesAsync();

        await w.Type("mine");

        var rich = w.Said.Rich!;
        Assert.Equal(21, rich.Count);
        Assert.Equal("HA-23", rich[0][1].Text);
        Assert.Equal("HA-4", rich[19][1].Text);
        var last = rich[20];
        Assert.Equal("3 more - ", last[0].Text);
        Assert.Equal("See them all in Hatch", last[1].Text);
        var address = Uri.UnescapeDataString(last[1].Url!);
        Assert.StartsWith("https://hatch.example/search?q=", address);
        Assert.EndsWith("&mode=hql", address);
        Assert.Contains(
            "assignee = me and status in (\"Backlog\", \"Ideas\", \"Ready \\\"for\\\" QA \\\\ more\") and type in (", address);
        Assert.EndsWith("and project in (\"HA\") order by created desc&mode=hql", address);

        // The page must be able to read it, whatever a column is called.
        var query = address["https://hatch.example/search?q=".Length..^"&mode=hql".Length];
        var parsed = HqlSyntax.Parse(query);
        Assert.Null(parsed.Refusal);
        Assert.NotNull(parsed.Tree);
        Assert.Single(parsed.Order);
    }

    [Fact]
    public async Task Mine_WithTwentyExactly_HasNoMoreLine()
    {
        var w = await NewWorldAsync();
        var ada = await AdaAsync(w);
        for (var n = 1; n <= 20; n++) w.T.Db.Issues.Add(Mine(w.T.Ha, n, $"Ticket {n}", w.T.Backlog, ada));
        await w.T.Db.SaveChangesAsync();

        await w.Type("mine");

        Assert.Equal(20, w.Said.Rich!.Count);
    }

    [Fact]
    public async Task Mine_ForASlackAccountNotLinked_SaysSo_WithALinkToSettings_AndFilesNothing()
    {
        var w = await NewWorldAsync();

        await w.Type("mine", member: "U9");

        Assert.Equal("Your Slack account is not linked to Hatch", w.Said.Title);
        Assert.Equal(("Settings", "https://hatch.example/settings"), (w.Said.Links.Single().Label, w.Said.Links.Single().Url));
        Assert.Empty(w.T.Db.Issues);
    }

    [Fact]
    public async Task Mine_ForALinkNotYetConfirmed_IsNotLinked()
    {
        var w = await NewWorldAsync();
        var ada = await AdaAsync(w);
        w.T.Db.Issues.Add(Mine(w.T.Ha, 1, "The first", w.T.Backlog, ada));
        await w.T.Db.SaveChangesAsync();
        await new ChatOutboxSeed(w.T.Db, Now).LinkAsync(w.T.Workspace, ada, "U2", confirmed: false);

        await w.Type("mine", member: "U2");

        Assert.Equal("Your Slack account is not linked to Hatch", w.Said.Title);
        Assert.Equal(1, await w.T.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task MineFollowedByWords_FilesATicket()
    {
        var w = await NewWorldAsync();

        await w.Type("mine is broken");

        Assert.Equal("Mine is broken", (await w.T.Db.Issues.SingleAsync()).Title);
    }

    [Fact]
    public async Task TheHelpCard_NamesMine() =>
        Assert.Contains("/hatch mine", string.Join("\n", await HelpLinesAsync()));

    private static async Task<IReadOnlyList<string>> HelpLinesAsync()
    {
        var w = await NewWorldAsync();
        await w.Type("help");
        return w.Said.Lines;
    }

    [Fact]
    public async Task Mine_WithTwentyLongTitles_StillFitsTheMessage_AndKeepsItsLastLine()
    {
        var w = await NewWorldAsync();
        var ada = await AdaAsync(w);
        for (var n = 1; n <= 25; n++)
            w.T.Db.Issues.Add(Mine(w.T.Ha, n, (n == 3 ? "Q&A <b> " : "") + new string('x', 300), w.T.Backlog, ada));
        await w.T.Db.SaveChangesAsync();

        await w.Type("mine");

        var text = Plain(w.Said);
        Assert.True(text.Length <= SlackChatProvider.MaxTextLength, $"{text.Length} characters");
        Assert.Equal(21, w.Said.Rich!.Count);
        Assert.Contains("…", text);
        Assert.EndsWith("|See them all in Hatch>", text.Split('\n')[^1].Replace("&mode=hql", ""), StringComparison.Ordinal);
        Assert.StartsWith("5 more - <https://hatch.example/search?q=", text.Split('\n')[^1]);
    }

    // ---- 8: correcting a ticket from its private answer ----

    private static async Task<(World W, EfHatchChatFilingReply Row)> FiledAsync(string text = "DEMO type: bug\nThe export page will not load")
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type(text);
        return (w, await w.T.Db.ChatFilingReplies.SingleAsync());
    }

    [Fact]
    public async Task PressingAType_RetypesTheTicket_AndReplacesTheAnswerAtThePressAddress()
    {
        var (w, row) = await FiledAsync();

        await w.PressAsk(ChatFixAction.WriteType("story", row.Id));

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal("story", issue.Type);
        var e = await w.T.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Retyped);
        Assert.Equal("Ada", e.Actor);
        var (url, content) = w.T.Provider.Replies.Last();
        Assert.Equal(PressUrl, url);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
        Assert.Contains("Type: story", content.Lines[0]);
        Assert.Equal($"hatch.fix:type:story:{row.Id}", content.Actions!.Single(a => a.Primary).Id);
        // Correcting the ticket keeps the "Post in channel" button: posting takes it off last.
        Assert.Contains(content.Actions!, a => a.Id == $"hatch.share:{issue.Id}");
        Assert.Empty(w.T.Provider.Sends);
        Assert.Empty(w.T.Provider.Reactions);
        Assert.Null((await w.T.Db.ChatFilingReplies.SingleAsync()).Shown);
    }

    [Fact]
    public async Task PressingAProject_MovesTheTicket_AndTheAnswerShowsTheNewKey()
    {
        var (w, row) = await FiledAsync();

        await w.PressAsk(ChatFixAction.WriteProject(w.T.Ha, row.Id));

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal(w.T.Ha, issue.ProjectId);
        Assert.Single(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged).ToListAsync());
        var (url, content) = w.T.Provider.Replies.Last();
        Assert.Equal(PressUrl, url);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
        Assert.Equal("HA-1 The export page will not load", content.Title);
        Assert.Equal("https://hatch.example/issues/HA-1", content.TitleLink!.Url);
        Assert.Contains($"hatch.fix:project:{w.T.Demo}:{row.Id}", content.Actions!.Select(a => a.Id));
        Assert.Contains(content.Actions!, a => a.Id == $"hatch.share:{issue.Id}");
    }

    [Fact]
    public async Task APressByAnybodyButTheTypist_ChangesNothing_AndSaysTheAnswerIsNotTheirs()
    {
        var (w, row) = await FiledAsync();

        await w.PressAsk(ChatFixAction.WriteType("story", row.Id), member: "U2");
        await w.PressAsk(ChatFixAction.WriteProject(w.T.Ha, row.Id), member: "U2");

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal(("bug", w.T.Demo), (issue.Type, issue.ProjectId));
        Assert.Empty(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Retyped || e.Kind == EfHatchIssueEvent.ProjectChanged).ToListAsync());
        Assert.Equal("This answer is not yours to change", w.Said.Title);
        Assert.False(w.T.Provider.ReplaceOriginals.Last());
    }

    [Fact]
    public async Task APressAfterADay_ChangesNothing_AndSaysTheButtonsExpired_WithALinkToTheTicket()
    {
        var (w, row) = await FiledAsync();
        w.T.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromSeconds(1));

        await w.PressAsk(ChatFixAction.WriteType("story", row.Id));

        Assert.Equal("bug", (await w.T.Db.Issues.SingleAsync()).Type);
        Assert.Equal("These buttons have expired", w.Said.Title);
        Assert.Equal("https://hatch.example/issues/DEMO-1", w.Said.Links.Single().Url);
        Assert.False(w.T.Provider.ReplaceOriginals.Last());
    }

    [Fact]
    public async Task APressJustInsideTheDay_StillWorks()
    {
        var (w, row) = await FiledAsync();
        w.T.Time.Advance(ChatMentionFiler.AskLifetime);

        await w.PressAsk(ChatFixAction.WriteType("story", row.Id));

        Assert.Equal("story", (await w.T.Db.Issues.SingleAsync()).Type);
    }

    [Fact]
    public async Task ATicketFiledFromTheQuestion_HasButtons_ThatRunADayFromTheAnswer_NotFromTheQuestion()
    {
        var w = await NewWorldAsync(secondProject: true);
        await w.Type("type: bug\nThe export page will not load");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        w.T.Time.Advance(TimeSpan.FromHours(20));
        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));

        var kept = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("U1", row.Id), (kept.MemberId, kept.Id));
        Assert.Equal(
            [
                $"hatch.fix:type:work:{row.Id}", $"hatch.fix:type:epic:{row.Id}", $"hatch.fix:type:story:{row.Id}",
                $"hatch.fix:type:task:{row.Id}", $"hatch.fix:type:bug:{row.Id}",
            ],
            w.Said.Actions!.Take(5).Select(a => a.Id));
        Assert.DoesNotContain("use Hatch", string.Join("\n", w.Said.Lines));

        w.T.Time.Advance(TimeSpan.FromHours(20));
        await w.PressAsk(ChatFixAction.WriteType("task", row.Id));

        Assert.Equal("task", (await w.T.Db.Issues.SingleAsync()).Type);
    }

    [Fact]
    public async Task AButtonNamingAThreadsReply_OrAnotherRoom_FindsNothing()
    {
        var w = await NewWorldAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "type: bug\nFirst", []), default);
        var threads = await w.T.Db.ChatFilingReplies.SingleAsync();
        await w.Type("type: bug\nSecond");
        var commands = await w.T.Db.ChatFilingReplies.SingleAsync(r => r.Id != threads.Id);

        await w.PressAsk(ChatFixAction.WriteType("story", threads.Id));
        Assert.Equal("I cannot change this ticket from here", w.Said.Title);

        await w.PressAsk(ChatFixAction.WriteType("story", commands.Id), member: "U1");
        Assert.Equal(1, await w.T.Db.Issues.CountAsync(i => i.Type == "story"));
    }

    // ---- 9: posting the private answer's card in the channel ----

    private static async Task<(World W, long IssueId)> LookedUpAsync()
    {
        var w = await NewWorldAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "type: bug\nThe page will not load", []), default);
        await w.Type("HA-1");
        return (w, (await w.T.Db.Issues.SingleAsync()).Id);
    }

    [Fact]
    public async Task PressingPostInChannel_PostsTheCard_WithWhoSharedIt_AndSaysSoPrivatelyWithNoButtonsLeft()
    {
        var (w, issueId) = await LookedUpAsync();

        await w.PressShare(ChatShareAction.Write(issueId));

        var post = Assert.Single(w.T.Provider.Sends, s => s.Kind == "post");
        Assert.Equal(Channel, post.ChannelId);
        Assert.Equal("HA-1 The page will not load", post.Content.Title);
        Assert.Equal(["Column: Backlog", "Shared by Ada"], post.Content.Lines);
        Assert.Null(post.Content.Actions);

        var (url, content) = w.T.Provider.Replies.Last();
        Assert.Equal(PressUrl, url);
        Assert.Equal("Posted in the channel", content.Title);
        Assert.Null(content.Actions);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
    }

    [Fact]
    public async Task PressedTwiceQuickly_PostsOnce_AndTheSecondPressJustSaysPosted()
    {
        var (w, issueId) = await LookedUpAsync();
        var action = ChatShareAction.Write(issueId);

        await w.PressShare(action);
        await w.PressShare(action);

        Assert.Single(w.T.Provider.Sends, s => s.Kind == "post");
        Assert.Equal(["Posted in the channel", "Posted in the channel"], w.T.Provider.Replies.TakeLast(2).Select(r => r.Content.Title));
        Assert.True(w.T.Provider.ReplaceOriginals.TakeLast(2).All(r => r));
    }

    [Fact]
    public async Task TheTicketChangedColumn_BetweenTheAnswerAndThePress_TheCardShowsTheNewColumn()
    {
        var (w, issueId) = await LookedUpAsync();
        var issue = await w.T.Db.Issues.SingleAsync();
        issue.StatusId = w.T.Leftmost;
        await w.T.Db.SaveChangesAsync();

        await w.PressShare(ChatShareAction.Write(issueId));

        var post = Assert.Single(w.T.Provider.Sends, s => s.Kind == "post");
        Assert.Equal(["Column: Ideas", "Shared by Ada"], post.Content.Lines);
    }

    [Fact]
    public async Task TheProjectWasUnboundBetweenThem_NothingIsPosted_AndTheButtonStays()
    {
        var (w, issueId) = await LookedUpAsync();
        w.T.Db.ChatWorkspaceProjects.RemoveRange(
            w.T.Db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == w.T.Workspace && p.ProjectId == w.T.Ha));
        await w.T.Db.SaveChangesAsync();

        await w.PressShare(ChatShareAction.Write(issueId));

        Assert.Empty(w.T.Provider.Sends);
        Assert.Equal("This ticket can no longer be shared", w.Said.Title);
        Assert.False(w.T.Provider.ReplaceOriginals.Last());
    }

    [Fact]
    public async Task ARefusedPost_IsToldPrivately_WithTheButtonLeftToTryAgain_AndASecondPressPostsIt()
    {
        var (w, issueId) = await LookedUpAsync();
        var action = ChatShareAction.Write(issueId);
        var refuse = true;
        var posted = 0;
        w.T.Provider.Script = call =>
        {
            if (call.Kind != "post") return ChatSendResult.Sent(null);
            if (refuse)
            {
                refuse = false;
                return ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "not_in_channel");
            }

            posted++;
            return ChatSendResult.Sent("ts-posted");
        };

        await w.PressShare(action);
        Assert.Equal("I cannot post there", w.Said.Title);
        Assert.False(w.T.Provider.ReplaceOriginals.Last());

        await w.PressShare(action);
        Assert.Equal("Posted in the channel", w.Said.Title);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
        Assert.Equal(1, posted);
    }

    [Theory]
    [InlineData("hatch.fix:type:bug")]
    [InlineData("hatch.answer:5")]
    public async Task AButtonOfAnotherKind_ReachesTheShareHandler_AndDoesNothing(string action)
    {
        var (w, _) = await LookedUpAsync();
        var repliesBefore = w.T.Provider.Replies.Count;

        await w.PressShare(action);

        Assert.Equal(repliesBefore, w.T.Provider.Replies.Count);
        Assert.Empty(w.T.Provider.Sends);
    }

    // ---- the buttons' form ----

    [Fact]
    public void AnAskButton_CarriesItsRowOnlyWhereACommandAsked()
    {
        Assert.Equal("hatch.fix:ask:5", ChatFixAction.WriteAsk(5));
        Assert.Equal("hatch.fix:ask:5:9", ChatFixAction.WriteAsk(5, 9));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Ask, null, 5), ChatFixAction.Read("hatch.fix:ask:5"));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Ask, null, 5, 9), ChatFixAction.Read("hatch.fix:ask:5:9"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChatFixAction.WriteAsk(5, -1));
    }

    [Fact]
    public void ATypeOrProjectButton_CarriesItsRowOnlyWhereACommandAnswered()
    {
        Assert.Equal("hatch.fix:type:bug", ChatFixAction.WriteType("bug"));
        Assert.Equal("hatch.fix:type:bug:9", ChatFixAction.WriteType("bug", 9));
        Assert.Equal("hatch.fix:project:5", ChatFixAction.WriteProject(5));
        Assert.Equal("hatch.fix:project:5:9", ChatFixAction.WriteProject(5, 9));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Type, "bug", 0), ChatFixAction.Read("hatch.fix:type:bug"));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Type, "work", 0), ChatFixAction.Read("hatch.fix:type:work"));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Type, "bug", 0, 9), ChatFixAction.Read("hatch.fix:type:bug:9"));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Project, null, 5), ChatFixAction.Read("hatch.fix:project:5"));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Project, null, 5, 9), ChatFixAction.Read("hatch.fix:project:5:9"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChatFixAction.WriteType("bug", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChatFixAction.WriteProject(5, -1));
    }

    [Theory]
    [InlineData("hatch.fix:ask:5:0")]
    [InlineData("hatch.fix:ask:5:")]
    [InlineData("hatch.fix:ask:5:x")]
    [InlineData("hatch.fix:ask:x:9")]
    [InlineData("hatch.fix:ask:5:9:1")]
    [InlineData("hatch.fix:ask:5:99999999999999999999")]
    [InlineData("hatch.fix:type:nope:9")]
    [InlineData("hatch.fix:type:bug:0")]
    [InlineData("hatch.fix:project:5:0")]
    [InlineData("hatch.fix:project:x:9")]
    [InlineData("hatch.fix:type:bug:9:1")]
    [InlineData("hatch.fix:other:5:9")]
    public void AnythingElseOfThreeParts_ReadsAsNull(string actionId) => Assert.Null(ChatFixAction.Read(actionId));
}
