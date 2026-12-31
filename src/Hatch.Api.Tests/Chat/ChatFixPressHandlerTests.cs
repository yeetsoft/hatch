using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A press on a button under the reply that filed a ticket: it sets the type, moves the project, or
/// files the ticket the reply asked about, and edits the reply in place. A refusal changes nothing and
/// tells the presser alone. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatFixPressHandlerTests
{
    private const string ReplyUrl = "https://reply.example/secret";
    private const string Reply = "ts-thread-1";

    private sealed record World(Theatre T, ChatFixPressHandler Handler)
    {
        public Task Press(string action, string member = "U1", string message = Reply) =>
            Handler.HandleAsync(T.Workspace, new ChatPress(member, Channel, message, action, null, ReplyUrl), default);
    }

    private static ChatMention Mention(string text, string member = "U1") => new(member, Channel, "1.5", "1.5", text, []);

    /// <summary>A room with two projects and a ticket already filed in HA, its reply the one the buttons are on.</summary>
    private static async Task<World> FiledAsync(
        string text = "HA type: bug\nThe page will not load", bool wallOn = false, string? typeEmoji = null,
        Func<string, ChatReactOutcome>? reactScript = null)
    {
        var t = await NewAsync(secondProject: true, typeEmoji: typeEmoji);
        t.Provider.ReactScript = reactScript;
        await t.Filer.HandleAsync(t.Workspace, Mention(text), default);
        return Around(t, wallOn);
    }

    private static World Around(Theatre t, bool wallOn = false)
    {
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example" }));
        var fixes = new ChatFilingFixes(
            t.Db, t.Filer, t.Provider, links, Options.Create(new AuthOptions { Enabled = wallOn }), t.Time,
            NullLogger<ChatFilingFixes>.Instance);
        return new World(t, new ChatFixPressHandler(fixes, t.Provider, links, NullLogger<ChatFixPressHandler>.Instance));
    }

    private static Task<EfHatchIssue> IssueAsync(World w) => w.T.Db.Issues.AsNoTracking().SingleAsync(i => i.Number >= 1 && i.Title == "The page will not load");

    // ---- the type ----

    [Fact]
    public async Task ATypeButton_OnABugCategoryTicket_KeepsTheCategory_AndTheLineStillNamesIt()
    {
        var w = await FiledAsync("HA bug The page will not load");
        Assert.Equal(("work", Categories.Bug), ((await IssueAsync(w)).Type, (await IssueAsync(w)).Category));

        await w.Press(ChatFixAction.WriteType("story"));

        var issue = await IssueAsync(w);
        Assert.Equal(("story", Categories.Bug), (issue.Type, issue.Category));
        Assert.Empty(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.CategoryChanged).ToListAsync());
        Assert.EndsWith("Type: story · Category: bug", w.T.Provider.Sends.Last().Content.Lines[0]);
    }

    [Fact]
    public async Task ATypeButton_SetsTheType_WritesTheEventAsTheLinkedPerson_AndEditsTheReplyInPlace()
    {
        var w = await FiledAsync();

        await w.Press(ChatFixAction.WriteType("story"));

        var issue = await IssueAsync(w);
        Assert.Equal("story", issue.Type);
        var e = await w.T.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Retyped);
        Assert.Equal("Ada", e.Actor);
        Assert.Equal("""{"from":"bug","to":"story"}""", e.Payload);

        var edit = w.T.Provider.Sends.Last();
        Assert.Equal(("update", Channel, Reply), (edit.Kind, edit.ChannelId, edit.MessageId));
        Assert.Contains("Type: story", edit.Content.Lines[0]);
        Assert.Equal(["story"], edit.Content.Actions!.Where(a => a.Primary).Select(a => a.Label));
        Assert.Empty(w.T.Provider.Replies);
    }

    [Fact]
    public async Task AMemberWithNoLink_IsNotRefused_AndTheEventNamesThemBySlackName()
    {
        var w = await FiledAsync(wallOn: true);
        w.T.Provider.Members[FakeChatProvider.AcmeToken] = [new ChatMember("U9", "Grace Hopper", "grace")];

        await w.Press(ChatFixAction.WriteType("task"), member: "U9");

        Assert.Equal("task", (await IssueAsync(w)).Type);
        Assert.Equal("grace", (await w.T.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Retyped)).Actor);
    }

    [Fact]
    public async Task APressForTheTypeItAlreadyHas_DoesNothing()
    {
        var w = await FiledAsync();
        var sends = w.T.Provider.Sends.Count;

        await w.Press(ChatFixAction.WriteType("bug"));

        Assert.Empty(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Retyped).ToListAsync());
        Assert.Equal(sends, w.T.Provider.Sends.Count);
        Assert.Empty(w.T.Provider.Replies);
    }

    // ---- the type's emoji ----

    [Fact]
    public async Task ATypePress_TakesTheOldEmojiOffTheFiledMessage_AndPutsTheNewOneOn()
    {
        var w = await FiledAsync("HA task The page will not load");

        await w.Press(ChatFixAction.WriteType("bug"));

        Assert.Equal([(FakeChatProvider.AcmeToken, Channel, "1.5", "wrench")], w.T.Provider.Unreactions);
        Assert.Equal([ChatMentionFiler.FiledReaction, "wrench", "beetle"], w.T.Provider.Reactions.Select(r => r.Name));
        Assert.All(w.T.Provider.Reactions, r => Assert.Equal("1.5", r.MessageId));
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("bug", "beetle"), (row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task ATypePress_NeverTakesTheFiledTickOff()
    {
        var w = await FiledAsync("HA task The page will not load");

        await w.Press(ChatFixAction.WriteType("bug"));
        await w.Press(ChatFixAction.WriteType("story"));

        Assert.DoesNotContain(ChatMentionFiler.FiledReaction, w.T.Provider.Unreactions.Select(r => r.Name));
    }

    [Fact]
    public async Task AWorkspacesOwnEmoji_IsSwapped_AndTheStandardOneStandsInWhereTheServiceKnowsNotTheNewOne()
    {
        var w = await FiledAsync("HA task The page will not load", typeEmoji: "issue-{type}",
            reactScript: n => n == "issue-bug" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Done);

        await w.Press(ChatFixAction.WriteType("bug"));

        Assert.Equal(["issue-task"], w.T.Provider.Unreactions.Select(r => r.Name));
        Assert.Equal([ChatMentionFiler.FiledReaction, "issue-task", "issue-bug", "beetle"], w.T.Provider.Reactions.Select(r => r.Name));
        Assert.Equal("beetle", (await w.T.Db.ChatFilingReplies.SingleAsync()).ReactedName);
    }

    [Fact]
    public async Task ASecondPress_TakesOffWhatTheFirstRecorded()
    {
        var w = await FiledAsync("HA task The page will not load", typeEmoji: "issue-{type}",
            reactScript: n => n == "issue-bug" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Done);

        await w.Press(ChatFixAction.WriteType("bug"));
        await w.Press(ChatFixAction.WriteType("story"));

        // The fallback's name, not the pattern's, is what came off.
        Assert.Equal(["issue-task", "beetle"], w.T.Provider.Unreactions.Select(r => r.Name));
        Assert.Equal("issue-story", w.T.Provider.Reactions.Last().Name);
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("story", "issue-story"), (row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task APressForTheTypeItAlreadyHas_MakesNoReactionCall()
    {
        var w = await FiledAsync("HA task The page will not load");
        var reactions = w.T.Provider.Reactions.Count;

        await w.Press(ChatFixAction.WriteType("task"));

        Assert.Empty(w.T.Provider.Unreactions);
        Assert.Equal(reactions, w.T.Provider.Reactions.Count);
    }

    [Fact]
    public async Task WhereTheServiceRefusesTheRemovalOrTheAddition_TheTicketIsStillRetyped_AndTheReplyEdited()
    {
        var w = await FiledAsync("HA task The page will not load");
        w.T.Provider.UnreactScript = _ => ChatReactOutcome.Refused;
        w.T.Provider.ReactScript = _ => ChatReactOutcome.Refused;

        await w.Press(ChatFixAction.WriteType("bug"));

        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Contains("Type: bug", w.T.Provider.Sends.Last().Content.Lines[0]);
        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("bug", "beetle"), (row.ReactedType, row.ReactedName));
        Assert.NotNull(row.Shown);

        // The next press changes only from the type this one recorded: beetle comes off, never wrench again.
        await w.Press(ChatFixAction.WriteType("story"));
        Assert.Equal(["wrench", "beetle"], w.T.Provider.Unreactions.Select(r => r.Name));
    }

    [Fact]
    public async Task ARowThatKeptNoFiledMessage_ChangesNoReaction()
    {
        var w = await FiledAsync("HA task The page will not load");
        var kept = await w.T.Db.ChatFilingReplies.SingleAsync();
        kept.FiledMessageId = null;
        await w.T.Db.SaveChangesAsync();
        var reactions = w.T.Provider.Reactions.Count;

        await w.Press(ChatFixAction.WriteType("bug"));

        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Empty(w.T.Provider.Unreactions);
        Assert.Equal(reactions, w.T.Provider.Reactions.Count);
    }

    [Fact]
    public async Task AProjectPress_ChangesNoReaction()
    {
        var w = await FiledAsync("HA task The page will not load");
        var reactions = w.T.Provider.Reactions.Count;

        await w.Press(ChatFixAction.WriteProject(w.T.Demo));

        Assert.Empty(w.T.Provider.Unreactions);
        Assert.Equal(reactions, w.T.Provider.Reactions.Count);
    }

    // ---- the project ----

    [Fact]
    public async Task AProjectButton_MovesTheTicket_Rekeys_AndEditsTheReply()
    {
        var w = await FiledAsync();

        await w.Press(ChatFixAction.WriteProject(w.T.Demo));

        var issue = await IssueAsync(w);
        Assert.Equal((w.T.Demo, 1), (issue.ProjectId, issue.Number));
        var e = await w.T.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.ProjectChanged);
        Assert.Equal("Ada", e.Actor);
        Assert.Equal("""{"from":"HA-1","to":"DEMO-1","descendants":0}""", e.Payload);
        Assert.Equal(2, (await w.T.Db.Projects.SingleAsync(p => p.Id == w.T.Demo)).NextIssueNumber);

        var edit = w.T.Provider.Sends.Last();
        Assert.Equal("DEMO-1 The page will not load", edit.Content.Title);
        Assert.Equal("Project: DEMO (DEMO) · Type: bug · Category: bug", edit.Content.Lines[0]);
        Assert.Equal($"hatch.fix:project:{w.T.Ha}", edit.Content.Actions!.Last().Id);
    }

    [Fact]
    public async Task AMove_TakesTheTicketsOwnScreenshotsAlong()
    {
        var w = await FiledAsync();
        var shot = new EfHatchAttachment
        {
            Id = Guid.NewGuid(), Bytes = [1], ContentType = "image/png", FileName = "a.png", Size = 1, ProjectId = w.T.Ha, CreatedAt = Now,
        };
        var other = new EfHatchAttachment
        {
            Id = Guid.NewGuid(), Bytes = [1], ContentType = "image/png", FileName = "b.png", Size = 1, ProjectId = w.T.Ha, CreatedAt = Now,
        };
        w.T.Db.Attachments.AddRange(shot, other);
        (await w.T.Db.Issues.SingleAsync()).Description = $"![image](/api/images/{shot.Id})";
        await w.T.Db.SaveChangesAsync();

        await w.Press(ChatFixAction.WriteProject(w.T.Demo));

        Assert.Equal(w.T.Demo, (await w.T.Db.Attachments.SingleAsync(a => a.Id == shot.Id)).ProjectId);
        Assert.Equal(w.T.Ha, (await w.T.Db.Attachments.SingleAsync(a => a.Id == other.Id)).ProjectId);
    }

    [Fact]
    public async Task AMove_WhoseNumberIsTakenByAnother_ReadsTheProjectAgain()
    {
        var w = await FiledAsync();
        var saves = 0;
        w.T.Db.SavingChanges += (_, _) =>
        {
            if (saves++ == 0) throw new DbUpdateException("somebody took the number");
        };

        await w.Press(ChatFixAction.WriteProject(w.T.Demo));

        // The clash, the move, and what the reply now shows.
        Assert.Equal(3, saves);
        Assert.Equal(w.T.Demo, (await IssueAsync(w)).ProjectId);
        Assert.Single(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged).ToListAsync());
    }

    [Fact]
    public async Task APressForTheProjectItAlreadyHas_OrOneNotBound_DoesNothing()
    {
        var w = await FiledAsync();
        var elsewhere = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");

        await w.Press(ChatFixAction.WriteProject(w.T.Ha));
        await w.Press(ChatFixAction.WriteProject(elsewhere));

        Assert.Equal(w.T.Ha, (await IssueAsync(w)).ProjectId);
        Assert.Empty(await w.T.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged).ToListAsync());
        Assert.Equal("That project is not bound to this workspace", Assert.Single(w.T.Provider.Replies).Content.Title);
    }

    // ---- refusals ----

    [Fact]
    public async Task ATicketThatHasLeftItsColumn_ChangesNothing_AndTheSenderIsToldAlone()
    {
        var w = await FiledAsync();
        (await w.T.Db.Issues.SingleAsync()).StatusId = w.T.Leftmost;
        await w.T.Db.SaveChangesAsync();
        var sends = w.T.Provider.Sends.Count;

        await w.Press(ChatFixAction.WriteType("task"));

        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Equal(sends, w.T.Provider.Sends.Count);
        var (url, told) = Assert.Single(w.T.Provider.Replies);
        Assert.Equal(ReplyUrl, url);
        Assert.Contains("Hatch", told.Body);
        Assert.Equal(new ChatLink("HA-1", "https://hatch.example/issues/HA-1"), Assert.Single(told.Links));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATicketWithAParentOrChildren_ChangesNothing(bool asParent)
    {
        var w = await FiledAsync();
        var issue = await w.T.Db.Issues.SingleAsync();
        var other = new EfHatchIssue
        {
            ProjectId = w.T.Ha, Number = 99, Type = "story", Title = "Other", Description = "", StatusId = w.T.Backlog, Rank = 1,
            CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now,
        };
        if (asParent) other.ParentId = issue.Id;
        else issue.Parent = other;
        w.T.Db.Issues.Add(other);
        await w.T.Db.SaveChangesAsync();

        await w.Press(ChatFixAction.WriteProject(w.T.Demo));

        Assert.Equal(w.T.Ha, (await w.T.Db.Issues.AsNoTracking().SingleAsync(i => i.Title == "The page will not load")).ProjectId);
        Assert.Equal("This ticket can only be changed in Hatch now", Assert.Single(w.T.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task ALinkedPersonWhoCannotSeeTheProject_OrTheTarget_IsRefused()
    {
        var w = await FiledAsync(wallOn: true);
        var person = (await w.T.Db.ChatLinks.SingleAsync()).PersonId;
        w.T.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = person, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = Now });
        w.T.Db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = person, ProjectId = w.T.Ha });
        await w.T.Db.SaveChangesAsync();

        // Sees the ticket's project, not the target.
        await w.Press(ChatFixAction.WriteProject(w.T.Demo));
        Assert.Equal(w.T.Ha, (await IssueAsync(w)).ProjectId);
        Assert.Equal("Your Hatch account cannot see this project", Assert.Single(w.T.Provider.Replies).Content.Title);

        // Sees neither: not even the type changes.
        w.T.Db.PersonScopeProjects.RemoveRange(w.T.Db.PersonScopeProjects);
        await w.T.Db.SaveChangesAsync();
        await w.Press(ChatFixAction.WriteType("task"));
        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Equal(2, w.T.Provider.Replies.Count);
    }

    [Fact]
    public async Task AMessageThatIsNotOurReply_IsToldItCannotBeChanged()
    {
        var w = await FiledAsync();

        await w.Press(ChatFixAction.WriteType("task"), message: "9.9");

        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Equal("I cannot change this ticket from here", Assert.Single(w.T.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task APressCannotNameAnotherTicket_ItIsFoundByTheMessageItIsOn()
    {
        var w = await FiledAsync();
        await w.T.Filer.HandleAsync(w.T.Workspace, Mention("HA type: bug\nSecond") with { MessageId = "1.6", ThreadId = "1.6" }, default);

        // The second reply's buttons change the second ticket, and the first reply's the first.
        await w.Press(ChatFixAction.WriteType("task"), message: "ts-thread-2");

        Assert.Equal("task", (await w.T.Db.Issues.SingleAsync(i => i.Title == "Second")).Type);
        Assert.Equal("bug", (await w.T.Db.Issues.SingleAsync(i => i.Title == "The page will not load")).Type);
    }

    // ---- the ask ----

    private static async Task<World> AskedAsync()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(t.Workspace, Mention("type: bug\nThe page will not load\nIt spins."), default);
        return Around(t);
    }

    [Fact]
    public async Task AnAsksButton_FilesTheTicketAsTheAsker_AndTheAskBecomesTheFiledReply()
    {
        var w = await AskedAsync();
        Assert.Empty(await w.T.Db.Issues.ToListAsync());

        // Anybody in the channel may press: the ticket is still the asker's.
        await w.Press(ChatFixAction.WriteAsk(w.T.Demo), member: "U2");

        var issue = await w.T.Db.Issues.SingleAsync();
        Assert.Equal((w.T.Demo, "bug", "The page will not load", "It spins.", "Ada"), (issue.ProjectId, issue.Type, issue.Title, issue.Description, issue.CreatedBy));
        Assert.Equal(w.T.Backlog, issue.StatusId);

        var edit = w.T.Provider.Sends.Single();
        Assert.Equal(("update", Channel, Reply), (edit.Kind, edit.ChannelId, edit.MessageId));
        Assert.Equal("DEMO-1 The page will not load", edit.Content.Title);
        Assert.Contains(edit.Content.Actions!, a => a.Id == "hatch.fix:type:story");
        Assert.Single(w.T.Provider.ThreadPosts);

        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(issue.Id, row.IssueId);
        Assert.Null(row.Mention);
        Assert.Equal(
            [(FakeChatProvider.AcmeToken, Channel, "1.5", ChatMentionFiler.FiledReaction), (FakeChatProvider.AcmeToken, Channel, "1.5", "beetle")],
            w.T.Provider.Reactions);
        Assert.Equal(w.T.Backlog, row.StatusId);
        Assert.Empty(w.T.Provider.Replies);

        // The filed reply now corrects like any other.
        await w.Press(ChatFixAction.WriteType("task"), member: "U2");
        Assert.Equal("task", (await w.T.Db.Issues.SingleAsync()).Type);
    }

    [Fact]
    public async Task APressOnAnAskAlreadyFiled_FilesNothingMore_AndTheSenderIsToldAlone()
    {
        var w = await AskedAsync();
        await w.Press(ChatFixAction.WriteAsk(w.T.Demo));

        await w.Press(ChatFixAction.WriteAsk(w.T.Ha));

        Assert.Single(await w.T.Db.Issues.ToListAsync());
        Assert.Equal("This question is no longer open", Assert.Single(w.T.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task AnAskOlderThanADay_IsClosed_AndItsWordsAreGone()
    {
        var w = await AskedAsync();
        w.T.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromMinutes(1));

        await w.Press(ChatFixAction.WriteAsk(w.T.Demo));

        Assert.Empty(await w.T.Db.Issues.ToListAsync());
        Assert.Empty(await w.T.Db.ChatFilingReplies.ToListAsync());
        Assert.Equal("This question is no longer open", Assert.Single(w.T.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task AnotherAsk_DropsTheWordsOfAnyThatHaveExpired()
    {
        var w = await AskedAsync();
        w.T.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromMinutes(1));

        await w.T.Filer.HandleAsync(w.T.Workspace, Mention("task Later") with { MessageId = "2.1", ThreadId = "2.1" }, default);

        var row = await w.T.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal("ts-thread-2", row.MessageId);
    }

    [Fact]
    public async Task AnAskForAProjectThatIsNotBound_FilesNothing_AndSaysSo()
    {
        var w = await AskedAsync();
        var elsewhere = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");

        await w.Press(ChatFixAction.WriteAsk(elsewhere));

        Assert.Empty(await w.T.Db.Issues.ToListAsync());
        Assert.StartsWith("That project is no longer bound", w.T.Provider.ThreadPosts.Last().Content.Title);
    }

    // ---- what the reply shows afterwards ----

    private static Task TickAsync(World w) =>
        new ChatFiledReplySyncJob(
            w.T.Db, w.T.Filer, w.T.Provider, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example" })),
            w.T.Time, NullLogger<ChatFiledReplySyncJob>.Instance).RunAsync(default);

    [Fact]
    public async Task APressAfterARetitle_LeavesTheGuessNoteOff()
    {
        var w = await FiledAsync("HA new task for the OP in this thread\nThe export button does nothing on Safari");
        (await w.T.Db.Issues.SingleAsync()).Retitle("Export button does nothing on Safari");
        await w.T.Db.SaveChangesAsync();

        await w.Press(ChatFixAction.WriteType("bug"));

        var edit = w.T.Provider.Sends.Last();
        Assert.Equal("HA-1 Export button does nothing on Safari", edit.Content.Title);
        Assert.DoesNotContain(ChatFiledReply.TitleGuessed, edit.Content.Lines);
    }

    [Fact]
    public async Task ATickAfterAPress_MakesNoCall()
    {
        var w = await FiledAsync();
        await w.Press(ChatFixAction.WriteProject(w.T.Demo));
        var sends = w.T.Provider.Sends.Count;

        await TickAsync(w);

        Assert.Equal(sends, w.T.Provider.Sends.Count);
    }

    [Fact]
    public async Task APressOnATicketMovedToAnUnboundProject_ChangesIt_AndMakesNoCall()
    {
        var w = await FiledAsync();
        var elsewhere = await new ChatOutboxSeed(w.T.Db, Now).ProjectAsync("ELSE");
        var issue = await w.T.Db.Issues.SingleAsync();
        (issue.ProjectId, issue.Number) = (elsewhere, 1);
        await w.T.Db.SaveChangesAsync();
        var sends = w.T.Provider.Sends.Count;

        await w.Press(ChatFixAction.WriteType("story"));

        Assert.Equal("story", (await IssueAsync(w)).Type);
        Assert.Equal(sends, w.T.Provider.Sends.Count);
    }

    [Fact]
    public async Task APressWhoseEditFailed_IsEditedByTheNextTick()
    {
        var w = await FiledAsync();
        w.T.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "not now");
        await w.Press(ChatFixAction.WriteType("story"));
        w.T.Provider.Script = null;
        var sends = w.T.Provider.Sends.Count;

        await TickAsync(w);

        Assert.Equal(sends + 1, w.T.Provider.Sends.Count);
        Assert.Contains("Type: story", w.T.Provider.Sends.Last().Content.Lines[0]);
    }

    // ---- each handler ignores the other's ----

    [Fact]
    public async Task AnAnswerPress_IsIgnored_AndAFixPressIsNotAnAnswer()
    {
        var w = await FiledAsync();
        var sends = w.T.Provider.Sends.Count;

        await w.Press(ChatPressAction.Write(7, 0));
        await w.Press("hatch.fix:type:nonsense");
        await w.Press("hatch.fix:project:abc");
        await w.Press("something.else");

        Assert.Equal("bug", (await IssueAsync(w)).Type);
        Assert.Equal(sends, w.T.Provider.Sends.Count);
        Assert.Empty(w.T.Provider.Replies);
        Assert.Null(ChatPressAction.Read(ChatFixAction.WriteType("bug")));
        Assert.Null(ChatPressAction.Read(ChatFixAction.WriteProject(3)));
    }

    // ---- the codec ----

    [Fact]
    public void TheCodec_RoundTripsWhatItWrites()
    {
        Assert.Equal(new ChatFixTarget(ChatFixKind.Type, "task", 0), ChatFixAction.Read(ChatFixAction.WriteType("task")));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Project, null, 12), ChatFixAction.Read(ChatFixAction.WriteProject(12)));
        Assert.Equal(new ChatFixTarget(ChatFixKind.Ask, null, 12), ChatFixAction.Read(ChatFixAction.WriteAsk(12)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChatFixAction.WriteType("ambition"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hatch.answer:1:0")]
    [InlineData("hatch.fix:")]
    [InlineData("hatch.fix:type:")]
    [InlineData("hatch.fix:type:ambition")]
    [InlineData("hatch.fix:project:")]
    [InlineData("hatch.fix:project:-1")]
    [InlineData("hatch.fix:project:١٢")]
    [InlineData("hatch.fix:project:99999999999")]
    [InlineData("hatch.fix:undo:1")]
    [InlineData("hatch.fix:ask:x")]
    public void AnythingElse_ReadsAsNull(string? actionId) => Assert.Null(ChatFixAction.Read(actionId));
}
