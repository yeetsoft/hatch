using Hatch.Api.Modules.Hatch;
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

    private sealed record World(Theatre T, ChatCommandHandler Handler, ChatFixPressHandler Press)
    {
        public Task Type(string text, string member = "U1", string channel = Channel) =>
            Handler.HandleAsync(T.Workspace, new ChatCommand(member, channel, text, ReplyUrl), default);

        public Task PressAsk(string action, string member = "U1") =>
            Press.HandleAsync(T.Workspace, new ChatPress(member, Channel, "ephemeral-ts", action, null, PressUrl), default);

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
        return new World(t, handler, new ChatFixPressHandler(fixes, t.Provider, links, NullLogger<ChatFixPressHandler>.Instance));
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
        Assert.Equal(("bug", "The export page will not load", "Ada"), (issue.Type, issue.Title, issue.CreatedBy));
        Assert.Equal(w.T.Backlog, issue.StatusId);

        var (url, content) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Equal("HA-1 The export page will not load", content.Title);
        Assert.Equal("https://hatch.example/issues/HA-1", content.TitleLink!.Url);
        Assert.Equal(
            "created 🪲 bug *<https://hatch.example/issues/HA-1|HA-1> The export page will not load*",
            Plain(content).Split('\n')[0]);
        Assert.Contains("Type: bug", content.Lines[0]);
        Assert.Null(content.Actions);
        Assert.Contains("use Hatch", string.Join("\n", content.Lines));
        Assert.False(w.T.Provider.ReplaceOriginals.Single());
    }

    [Fact]
    public async Task ACommand_LeavesNoTrailOfAThread_AndSaysNothingInAnyChannel()
    {
        var w = await NewWorldAsync();

        await w.Type("bug The export page will not load");

        Assert.Empty(w.T.Db.ChatFiledThreads);
        Assert.Empty(w.T.Db.ChatFilingReplies);
        Assert.Empty(w.T.Provider.Reactions);
        Assert.Empty(w.T.Provider.ThreadPosts);
        Assert.Empty(w.T.Provider.Sends);
    }

    [Fact]
    public async Task ACommandSaying_Cancel_IsATitle_NotACancel()
    {
        var w = await NewWorldAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "bug First", []), default);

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
        await w.T.Filer.HandleAsync(w.T.Workspace, new ChatMention("U1", Channel, "1.5", "1.5", "bug The page will not load", []), default);

        await w.Type(typed);

        Assert.Equal(1, await w.T.Db.Issues.CountAsync());
        var (url, content) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Equal("HA-1 The page will not load", content.Title);
        Assert.Equal(("HA-1", "https://hatch.example/issues/HA-1"), (content.TitleLink!.Label, content.TitleLink.Url));
        Assert.Equal(["Column: Backlog"], content.Lines);
        Assert.Equal(
            "🪲 bug *<https://hatch.example/issues/HA-1|HA-1> The page will not load*\nColumn: Backlog",
            Plain(content));
        Assert.Null(content.Actions);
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

        foreach (var typed in new[] { "", "help", "HA-7", "ZZ-1", "bug The export page will not load", "DEMO bug A title", "bug" })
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
        await w.Type("bug The page will not load");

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

        await w.Type("bug The export page will not load");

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
        await w.Type("bug The export page will not load\nIt spins.");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal((w.T.Demo, "bug", "The export page will not load", "It spins.", "Ada"), (issue.ProjectId, issue.Type, issue.Title, issue.Description, issue.CreatedBy));

        var (url, content) = w.T.Provider.Replies.Last();
        Assert.Equal(PressUrl, url);
        Assert.True(w.T.Provider.ReplaceOriginals.Last());
        Assert.Equal("DEMO-1 The export page will not load", content.Title);
        Assert.Null(content.Actions);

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
        await w.Type("bug The export page will not load");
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
        await w.Type("bug The export page will not load");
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
        await w.Type("bug The export page will not load", channel: "C-elsewhere");
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();

        await w.PressAsk(ChatFixAction.WriteAsk(w.T.Demo, row.Id));

        Assert.Empty(w.T.Db.Issues);
    }

    [Fact]
    public async Task AnAskThatCannotBeSent_LeavesNoRowAndNoWords()
    {
        var w = await NewWorldAsync(secondProject: true);
        w.T.Provider.ReplyScript = (_, _) => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "no route");

        await w.Type("bug The export page will not load");

        Assert.Empty(w.T.Db.ChatFilingReplies);
        Assert.Empty(w.T.Db.Issues);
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

    [Theory]
    [InlineData("hatch.fix:ask:5:0")]
    [InlineData("hatch.fix:ask:5:")]
    [InlineData("hatch.fix:ask:5:x")]
    [InlineData("hatch.fix:ask:x:9")]
    [InlineData("hatch.fix:ask:5:9:1")]
    [InlineData("hatch.fix:project:5:9")]
    [InlineData("hatch.fix:type:bug:9")]
    [InlineData("hatch.fix:ask:5:99999999999999999999")]
    public void AnythingElseOfThreeParts_ReadsAsNull(string actionId) => Assert.Null(ChatFixAction.Read(actionId));
}
