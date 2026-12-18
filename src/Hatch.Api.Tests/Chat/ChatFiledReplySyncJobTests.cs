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

    private static async Task<Theatre> FiledAsync(string text = "HA bug The page will not load")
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

    [Fact]
    public async Task AMoveToAnotherBoundProject_ShowsTheNewKey()
    {
        var t = await FiledAsync();
        await ChangeAsync(t, i => (i.ProjectId, i.Number) = (t.Demo, 7));

        await TickAsync(t);

        var edit = Assert.Single(Edits(t));
        Assert.Equal("DEMO-7 The page will not load", edit.Content.Title);
        Assert.Equal("Project: DEMO (DEMO) · Type: bug", edit.Content.Lines[0]);
    }

    [Fact]
    public async Task AMoveToAnUnboundProject_MakesNoCall_AndIsFollowedAgainOnceItIsBound()
    {
        var t = await FiledAsync();
        var shown = await ShownAsync(t);
        var elsewhere = await new ChatOutboxSeed(t.Db, Now).ProjectAsync("ELSE");
        await ChangeAsync(t, i => (i.ProjectId, i.Number) = (elsewhere, 1));

        await TickAsync(t);

        Assert.Empty(Edits(t));
        Assert.Equal(shown, await ShownAsync(t));

        t.Db.ChatWorkspaceProjects.Add(new EfHatchChatWorkspaceProject { WorkspaceId = t.Workspace, ProjectId = elsewhere });
        await t.Db.SaveChangesAsync();

        await TickAsync(t);

        Assert.Equal("ELSE-1 The page will not load", Assert.Single(Edits(t)).Content.Title);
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
        await t.Filer.HandleAsync(t.Workspace, Mention("bug The page will not load"), default);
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
        await ChangeAsync(t, i => i.Retitle("The page never loads"));
        t.Time.Advance(ChatFiledReplySyncJob.FollowFor + TimeSpan.FromMinutes(1));

        await TickAsync(t);

        Assert.Empty(Edits(t));
    }

    [Fact]
    public async Task ACommandsAsk_IsNeverEdited()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(
            t.Workspace, new ChatCommand("U1", Channel, "bug The page will not load", "https://reply.example/secret"), default);
        var ask = await t.Db.ChatFilingReplies.SingleAsync();
        await t.Filer.FileFromAskAsync(
            t.Workspace, new ChatPress("U1", Channel, "", ChatFixAction.WriteAsk(t.Ha, ask.Id), null, "https://reply.example/secret"),
            t.Ha, default, ask.Id);
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);

        Assert.Empty(t.Provider.Sends);
    }

    [Fact]
    public async Task AWorkspaceOnHold_IsNotCalled()
    {
        var t = await FiledAsync();
        await SetWorkspaceAsync(t, w => w.HoldUntil = Now + TimeSpan.FromHours(1));
        await ChangeAsync(t, i => i.Retitle("The page never loads"));

        await TickAsync(t);

        Assert.Empty(Edits(t));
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
        await t.Filer.HandleAsync(t.Workspace, Mention("HA bug The save button is grey", "1.6"), default);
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
            await t.Filer.HandleAsync(t.Workspace, Mention($"bug Fault number {n}", $"2.{n + 10}"), default);
        foreach (var issue in await t.Db.Issues.ToListAsync()) issue.Type = "task";
        await t.Db.SaveChangesAsync();

        await TickAsync(t);
        Assert.Equal(ChatFiledReplySyncJob.MaxCallsPerTick, Edits(t).Count);

        await TickAsync(t);
        Assert.Equal(total, Edits(t).Count);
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
