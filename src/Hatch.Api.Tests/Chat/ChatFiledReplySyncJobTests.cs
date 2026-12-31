using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The reply to a ticket filed from chat follows the ticket's title, type and key, and calls the chat
/// service for nothing else. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatFiledReplySyncJobTests
{
    private const string Reply = "ts-thread-1";

    private static ChatMention Mention(string text, string id = "1.5") => new("U1", Channel, id, id, text, []);

    private static async Task<Theatre> FiledAsync(string text = "HA type: bug\nThe page will not load")
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(t.Workspace, Mention(text), default);
        return t;
    }

    private static Task TickAsync(Theatre t) =>
        new ChatFiledReplySyncJob(
            t.Db, t.Filer, t.Provider, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example" })),
            t.Time, NullLogger<ChatFiledReplySyncJob>.Instance).RunAsync(default);

    private static async Task ChangeAsync(Theatre t, Action<EfHatchIssue> change)
    {
        change(await t.Db.Issues.SingleAsync());
        await t.Db.SaveChangesAsync();
    }

    private static List<SendCall> Edits(Theatre t) => [.. t.Provider.Sends.Where(s => s.Kind == "update")];

    /// <summary>What the service has been asked about reactions so far, to compare after a tick.</summary>
    private static (int Reactions, int Unreactions) ReactionCalls(Theatre t) =>
        (t.Provider.Reactions.Count, t.Provider.Unreactions.Count);

    private static async Task<string?> ShownAsync(Theatre t) =>
        (await t.Db.ChatFilingReplies.AsNoTracking().SingleAsync()).Shown;

    private static async Task SetWorkspaceAsync(Theatre t, Action<EfHatchChatWorkspace> set)
    {
        set(await t.Db.ChatWorkspaces.SingleAsync());
        await t.Db.SaveChangesAsync();
    }

    // ---- what is followed ----

    [Fact]
    public async Task ARetitle_EditsTheReplyInPlace_AndOnce()
    {
        var t = await FiledAsync();
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);
        await TickAsync(t);

        var edit = Assert.Single(Edits(t));
        Assert.Equal((Channel, Reply), (edit.ChannelId, edit.MessageId));
        Assert.Equal("HA-1 The page never loads", edit.Content.Title);
        Assert.StartsWith(ChatMentionFiler.FiledPrefix, edit.Content.TitlePrefix);
        Assert.Equal(new ChatLink("HA-1", "https://hatch.example/issues/HA-1"), edit.Content.TitleLink);
    }

    [Fact]
    public async Task ARetype_EditsTheReply()
    {
        var t = await FiledAsync();
        await ChangeAsync(t, i => i.Type = "task");

        await TickAsync(t);

        var edit = Assert.Single(Edits(t));
        Assert.Contains("Type: task", edit.Content.Lines[0]);
        Assert.EndsWith("task", edit.Content.TitlePrefix);
    }

    // ---- the type's emoji on the filed message ----

    [Fact]
    public async Task ARetype_SwapsTheEmojiOnTheFiledMessage_Once()
    {
        var t = await FiledAsync();
        var reactions = t.Provider.Reactions.Count;
        await ChangeAsync(t, i => i.Type = "task");

        await TickAsync(t);
        await TickAsync(t);

        Assert.Equal([(FakeChatProvider.AcmeToken, Channel, "1.5", "beetle")], t.Provider.Unreactions);
        Assert.Equal([(FakeChatProvider.AcmeToken, Channel, "1.5", "wrench")], t.Provider.Reactions.Skip(reactions));
        var row = await t.Db.ChatFilingReplies.AsNoTracking().SingleAsync();
        Assert.Equal(("task", "wrench"), (row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task ARetitle_MakesNoReactionCall()
    {
        var t = await FiledAsync();
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);

        Assert.Single(Edits(t));
        Assert.Equal(before, ReactionCalls(t));
    }

    [Fact]
    public async Task ARetypeAfterATypePress_MakesNoReactionCall()
    {
        var t = await FiledAsync();
        // A press changed the type and left the row as it does.
        var row = await t.Db.ChatFilingReplies.SingleAsync();
        (row.ReactedType, row.ReactedName) = ("task", "wrench");
        await t.Db.SaveChangesAsync();
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => i.Type = "task");

        await TickAsync(t);

        Assert.Equal(before, ReactionCalls(t));
    }

    [Fact]
    public async Task ARefusedRemoval_IsNotTriedAgain_AndTheReplyIsStillEdited()
    {
        var t = await FiledAsync();
        t.Provider.UnreactScript = _ => ChatReactOutcome.Refused;
        await ChangeAsync(t, i => i.Type = "task");

        await TickAsync(t);
        await TickAsync(t);

        Assert.Single(Edits(t));
        Assert.Single(t.Provider.Unreactions);
        Assert.Equal("task", (await t.Db.ChatFilingReplies.AsNoTracking().SingleAsync()).ReactedType);
    }

    [Fact]
    public async Task ARetypeWithAThrottledEdit_MakesNoReactionCall_AndIsTriedAgain()
    {
        var t = await FiledAsync();
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => i.Type = "task");

        t.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Throttled, "not now");
        await TickAsync(t);
        Assert.Equal(before, ReactionCalls(t));
        Assert.Equal("bug", (await t.Db.ChatFilingReplies.AsNoTracking().SingleAsync()).ReactedType);

        t.Provider.Script = null;
        await TickAsync(t);

        Assert.Equal(2, Edits(t).Count);
        Assert.Equal([(FakeChatProvider.AcmeToken, Channel, "1.5", "beetle")], t.Provider.Unreactions);
        Assert.Equal("wrench", t.Provider.Reactions[^1].Name);
        Assert.Equal("task", (await t.Db.ChatFilingReplies.AsNoTracking().SingleAsync()).ReactedType);
    }

    [Fact]
    public async Task ARowFiledBeforeTheEmojiWasKept_MakesNoReactionCall()
    {
        var t = await FiledAsync();
        (await t.Db.ChatFilingReplies.SingleAsync()).FiledMessageId = null;
        await t.Db.SaveChangesAsync();
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => i.Type = "task");

        await TickAsync(t);

        Assert.Single(Edits(t));
        Assert.Equal(before, ReactionCalls(t));
    }

    [Fact]
    public async Task AMoveToAnotherBoundProject_ShowsTheNewKey()
    {
        var t = await FiledAsync();
        await ChangeAsync(t, i => (i.ProjectId, i.Number) = (t.Demo, 7));

        await TickAsync(t);

        var edit = Assert.Single(Edits(t));
        Assert.Equal("DEMO-7 The page will not load", edit.Content.Title);
        Assert.Equal("Project: DEMO (DEMO) · Type: bug · Category: bug", edit.Content.Lines[0]);
    }

    [Fact]
    public async Task AMoveToAnUnboundProject_MakesNoCall_AndIsFollowedAgainOnceItIsBound()
    {
        var t = await FiledAsync();
        var shown = await ShownAsync(t);
        var before = ReactionCalls(t);
        var elsewhere = await new ChatOutboxSeed(t.Db, Now).ProjectAsync("ELSE");
        await ChangeAsync(t, i => (i.ProjectId, i.Number, i.Type) = (elsewhere, 1, "task"));

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.Equal(before, ReactionCalls(t));
        Assert.Equal(shown, await ShownAsync(t));

        t.Db.ChatWorkspaceProjects.Add(new EfHatchChatWorkspaceProject { WorkspaceId = t.Workspace, ProjectId = elsewhere });
        await t.Db.SaveChangesAsync();

        await TickAsync(t);

        Assert.Equal("ELSE-1 The page will not load", Assert.Single(Edits(t)).Content.Title);
        Assert.Single(t.Provider.Unreactions);
    }

    [Fact]
    public async Task ARetitle_DropsTheGuessNote()
    {
        var t = await FiledAsync("HA new task for the OP in this thread\nThe export button does nothing on Safari");
        await TickAsync(t);
        Assert.Empty(Edits(t));

        await ChangeAsync(t, i => i.Retitle("Export button does nothing on Safari"));
        await TickAsync(t);

        Assert.DoesNotContain(ChatFiledReply.TitleGuessed, Assert.Single(Edits(t)).Content.Lines);
    }

    [Fact]
    public async Task ARetype_OfAGuessedTitle_KeepsTheGuessNote()
    {
        var t = await FiledAsync("HA new task for the OP in this thread\nThe export button does nothing on Safari");
        await ChangeAsync(t, i => i.Type = "bug");

        await TickAsync(t);

        Assert.Contains(ChatFiledReply.TitleGuessed, Assert.Single(Edits(t)).Content.Lines);
    }

    [Fact]
    public async Task ACategoryTheTicketGainedLater_IsSaidOnTheLine_AndOnce()
    {
        var t = await FiledAsync("HA The page will not load");
        Assert.DoesNotContain("Category", (await ShownAsync(t))!);
        await ChangeAsync(t, i => i.Category = Categories.Feature);

        await TickAsync(t);
        await TickAsync(t);

        var edit = Assert.Single(Edits(t));
        Assert.EndsWith("Type: work · Category: feature", edit.Content.Lines[0]);
    }

    [Fact]
    public void ATicketWithNoCategory_SignsAsItAlwaysDid_AndOneWithACategoryAddsItsName()
    {
        Assert.Equal("""["HA-1","work","The page",false]""", ChatFiledReply.Signature("HA-1", "work", "The page", false));
        Assert.Equal("""["HA-1","work","The page",false]""", ChatFiledReply.Signature("HA-1", "work", "The page", false, Categories.None));
        Assert.Equal("""["HA-1","work","The page",false,"bug"]""", ChatFiledReply.Signature("HA-1", "work", "The page", false, Categories.Bug));
    }

    [Fact]
    public async Task AFiledTicketWithNoCategory_SaysNone_AndAFiledBugCategoryTicketSaysIt()
    {
        var plain = await FiledAsync("HA The page will not load");
        var bug = await FiledAsync("HA bug The page will not load");

        Assert.EndsWith("Type: work", Assert.Single(plain.Provider.ThreadPosts).Content.Lines[0]);
        Assert.EndsWith("Type: work · Category: bug", Assert.Single(bug.Provider.ThreadPosts).Content.Lines[0]);
        Assert.Equal(ChatFiledReply.Signature("HA-1", "work", "The page will not load", false, Categories.Bug), await ShownAsync(bug));
    }

    // ---- what makes no call ----

    [Fact]
    public async Task ATicketUnchangedSinceItWasFiled_MakesNoCall()
    {
        var t = await FiledAsync();

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.NotNull(await ShownAsync(t));
    }

    [Fact]
    public async Task ATicketFiledFromAnAsk_RecordsWhatItShows()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(t.Workspace, Mention("type: bug\nThe page will not load"), default);
        await t.Filer.FileFromAskAsync(
            t.Workspace, new ChatPress("U1", Channel, Reply, ChatFixAction.WriteAsk(t.Ha), null, "https://reply.example/secret"), t.Ha, default);
        var edits = Edits(t).Count;

        Assert.NotNull(await ShownAsync(t));
        await TickAsync(t);

        Assert.Equal(edits, Edits(t).Count);
    }

    [Fact]
    public async Task AReplyWithNothingRecorded_IsFilledWithNoCall()
    {
        var t = await FiledAsync();
        var shown = await ShownAsync(t);
        (await t.Db.ChatFilingReplies.SingleAsync()).Shown = null;
        await t.Db.SaveChangesAsync();

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.Equal(shown, await ShownAsync(t));
    }

    [Fact]
    public async Task AReplyOverFourteenDaysOld_IsLeft()
    {
        var t = await FiledAsync();
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => { i.Retitle("The page never loads"); i.Type = "task"; });
        t.Time.Advance(ChatFiledReplySyncJob.FollowFor + TimeSpan.FromMinutes(1));

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.Equal(before, ReactionCalls(t));
    }

    [Fact]
    public async Task ACommandsAsk_IsNeverEdited()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(
            t.Workspace, new ChatCommand("U1", Channel, "type: bug\nThe page will not load", "https://reply.example/secret"), default);
        var ask = await t.Db.ChatFilingReplies.SingleAsync();
        await t.Filer.FileFromAskAsync(
            t.Workspace, new ChatPress("U1", Channel, "", ChatFixAction.WriteAsk(t.Ha, ask.Id), null, "https://reply.example/secret"),
            t.Ha, default, ask.Id);
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => { i.Retitle("The page never loads"); i.Type = "task"; });

        await TickAsync(t);

        Assert.Empty(t.Provider.Sends);
        Assert.Equal(before, ReactionCalls(t));
    }

    [Fact]
    public async Task AWorkspaceOnHold_IsNotCalled()
    {
        var t = await FiledAsync();
        await SetWorkspaceAsync(t, w => w.HoldUntil = Now + TimeSpan.FromHours(1));
        var before = ReactionCalls(t);
        await ChangeAsync(t, i => { i.Retitle("The page never loads"); i.Type = "task"; });

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.Equal(before, ReactionCalls(t));
    }

    // ---- what the service answers ----

    [Fact]
    public async Task AGoneMessage_IsNotAskedAgain()
    {
        var t = await FiledAsync();
        t.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "the message is gone");
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);
        await TickAsync(t);

        Assert.Single(Edits(t));
    }

    [Theory]
    [InlineData(ChatSendOutcome.Throttled)]
    [InlineData(ChatSendOutcome.Unreachable)]
    [InlineData(ChatSendOutcome.WorkspaceRefused)]
    public async Task AFailureThatIsNotTheMessages_StopsTheWorkspaceForTheTick_AndIsTriedAgain(ChatSendOutcome outcome)
    {
        var t = await FiledAsync();
        await t.Filer.HandleAsync(t.Workspace, Mention("HA type: bug\nThe save button is grey", "1.6"), default);
        foreach (var issue in await t.Db.Issues.ToListAsync()) issue.Type = "task";
        await t.Db.SaveChangesAsync();

        t.Provider.Script = _ => ChatSendResult.Failed(outcome, "not now");
        await TickAsync(t);
        Assert.Single(Edits(t));

        t.Provider.Script = null;
        await TickAsync(t);
        await TickAsync(t);

        Assert.Equal(3, Edits(t).Count);
    }

    [Fact]
    public async Task ATickMakesNoMoreThanItsShareOfCalls_AndTheNextTakesTheRest()
    {
        var t = await NewAsync();
        var total = ChatFiledReplySyncJob.MaxCallsPerTick + 1;
        for (var n = 0; n < total; n++)
            await t.Filer.HandleAsync(t.Workspace, Mention($"type: bug\nFault number {n}", $"2.{n + 10}"), default);
        foreach (var issue in await t.Db.Issues.ToListAsync()) issue.Retitle($"{issue.Title} again");
        await t.Db.SaveChangesAsync();

        await TickAsync(t);
        Assert.Equal(ChatFiledReplySyncJob.MaxCallsPerTick, Edits(t).Count);

        await TickAsync(t);
        Assert.Equal(total, Edits(t).Count);
    }

    [Fact]
    public async Task AReactionCallsCountTowardsTheTicksShare()
    {
        var t = await NewAsync();
        var total = ChatFiledReplySyncJob.MaxCallsPerTick + 1;
        for (var n = 0; n < total; n++)
            await t.Filer.HandleAsync(t.Workspace, Mention($"type: bug\nFault number {n}", $"2.{n + 10}"), default);
        var before = ReactionCalls(t);
        foreach (var issue in await t.Db.Issues.ToListAsync()) issue.Type = "task";
        await t.Db.SaveChangesAsync();

        await TickAsync(t);

        // A reply may run over the share by its own calls: an edit, a take-off and a put-on here.
        var made = Edits(t).Count + (t.Provider.Reactions.Count - before.Reactions) + t.Provider.Unreactions.Count;
        Assert.InRange(made, ChatFiledReplySyncJob.MaxCallsPerTick, ChatFiledReplySyncJob.MaxCallsPerTick + 3);
        Assert.True(Edits(t).Count < total);

        for (var tick = 0; tick < total; tick++) await TickAsync(t);

        Assert.Equal(total, Edits(t).Count);
        Assert.All(await t.Db.ChatFilingReplies.AsNoTracking().ToListAsync(), r => Assert.Equal("task", r.ReactedType));
    }

    // ---- the buttons ----

    [Theory]
    [InlineData(null, false)]
    [InlineData("sealed-app-token", true)]
    public async Task TheEditedReply_HasButtons_OnlyWhereAPressIsHeard(string? appToken, bool buttons)
    {
        var t = await FiledAsync();
        await SetWorkspaceAsync(t, w => w.AppToken = appToken);
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);

        Assert.Equal(buttons, Assert.Single(Edits(t)).Content.Actions is { Count: > 0 });
    }
}
