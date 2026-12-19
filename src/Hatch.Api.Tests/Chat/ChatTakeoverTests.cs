using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A runner's owner hands a runner to their assistant, and takes it back, from buttons in the Slack
/// thread (HA-3608). What the words say is pure, so it is read without a database; what the buttons do
/// and what the thread shows as the takeover moves runs on Postgres, where the takeover's own updates
/// can run. Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
public class ChatTakeoverTests
{
    // ---- the words ----

    [Fact]
    public void AnOfferWithATicketInFlight_OffersAfterNowAndNotNow()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Offer, "Nimbus", "DEMO-18", 14, null);

        Assert.Equal(
            "I can make this change if you hand me Nimbus. It stops taking tickets while this conversation holds it.\nNimbus is working DEMO-18, 14 minutes so far.",
            Said(content));
        Assert.Equal(["Take over after DEMO-18", "Take over now", "Not now"], content.Actions!.Select(a => a.Label));
        Assert.Equal(["hatch.takeover:7:after", "hatch.takeover:7:now", "hatch.takeover:7:dismiss"], content.Actions!.Select(a => a.Id));
        Assert.True(content.Actions![0].Primary);
    }

    [Fact]
    public void AnOfferWithNothingInFlight_OffersTakeOverAndNotNow()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Offer, "Nimbus", null, 0, null);

        Assert.DoesNotContain("is working", Said(content));
        Assert.Equal(["Take over", "Not now"], content.Actions!.Select(a => a.Label));
    }

    [Fact]
    public void AnOfferOneMinuteIn_SaysMinuteInTheSingular()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Offer, "Nimbus", "DEMO-18", 1, null);

        Assert.Contains("DEMO-18, 1 minute so far.", Said(content));
    }

    [Fact]
    public void AnOfferWherePressesCannotComeBack_PointsToTheHatchPage()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Offer, "Nimbus", null, 0, null, hatchUrl: "https://hatch.example/assistant/x");

        var span = Assert.Single(Assert.Single(content.InPlaceOfActions!));
        Assert.Equal("https://hatch.example/assistant/x", span.Url);
    }

    [Fact]
    public void WaitingForATicket_OffersNowAndCancel()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Asked, "Nimbus", "DEMO-18", 14, EfHatchRunnerTakeover.After);

        Assert.Equal("Waiting for DEMO-18 to finish on Nimbus, 14 minutes so far", Said(content));
        Assert.Equal(["Take over now", "Cancel"], content.Actions!.Select(a => a.Label));
    }

    [Fact]
    public void SettingATicketAside_OffersOnlyCancel()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Asked, "Nimbus", "DEMO-18", 14, EfHatchRunnerTakeover.Now);

        Assert.Equal("Setting DEMO-18 aside on Nimbus", Said(content));
        Assert.Equal(["Cancel"], content.Actions!.Select(a => a.Label));
    }

    [Fact]
    public void WaitingForAnIdleRunner_OffersOnlyCancel()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Asked, "Nimbus", null, 0, EfHatchRunnerTakeover.After);

        Assert.Equal("Waiting for Nimbus to stand down", Said(content));
        Assert.Equal(["Cancel"], content.Actions!.Select(a => a.Label));
    }

    [Theory]
    [InlineData(EfHatchRunnerTakeover.After, "Nimbus is yours. Its loop is stopped. Taken over after DEMO-18 finished.")]
    [InlineData(EfHatchRunnerTakeover.Now, "Nimbus is yours. Its loop is stopped. DEMO-18 was set aside.")]
    public void AHeldRunner_IsSaidToBeYours_WithGiveBack(string when, string words)
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Held, "Nimbus", "DEMO-18", 0, when);

        Assert.Equal(words, Said(content));
        Assert.True(content.Rich![0][0].Bold);
        Assert.Equal(["Give back"], content.Actions!.Select(a => a.Label));
    }

    [Fact]
    public void AHeldRunnerThatWasIdle_SaysOnlyThatItsLoopIsStopped()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Held, "Nimbus", null, 0, EfHatchRunnerTakeover.After);

        Assert.Equal("Nimbus is yours. Its loop is stopped.", Said(content));
    }

    [Fact]
    public void AReturningRunner_HasNoButtons()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Returning, "Nimbus", "DEMO-18", 0, null);

        Assert.Equal("Giving Nimbus back", Said(content));
        Assert.Null(content.Actions);
    }

    [Fact]
    public void ANotNow_SaysTheConversationReadsOnly()
    {
        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Dismissed, "Nimbus", null, 0, null);

        Assert.Equal("Not now. This conversation carries on, reading only.", Said(content));
        Assert.Null(content.Actions);
    }

    [Theory]
    [InlineData(null, "Nimbus is back with the board. Nothing was left uncommitted.")]
    [InlineData("Given back.", "Nimbus is back with the board. Nothing was left uncommitted.")]
    [InlineData("Stashed 2 files on ha-1-x\n- src/a.cs\n- src/b.cs", "Nimbus is back with the board. Stashed 2 files on ha-1-x\nsrc/a.cs\nsrc/b.cs")]
    [InlineData("Given back after 30 quiet minutes.", "Nimbus is back with the board. Given back after 30 quiet minutes.")]
    public void AGivenBackRunner_SaysWhatWasStashedAndWhere(string? reported, string words)
    {
        var ending = ChatTakeoverContent.Ending("Nimbus", EfHatchRunnerTakeover.Given, reported);

        var content = ChatTakeoverContent.For(7, ChatTakeoverState.Ended, "Nimbus", null, 0, null, ending);

        Assert.Equal(words, Said(content));
        Assert.Null(content.Actions);
    }

    [Fact]
    public void ACancelledTakeover_AndAGoneRunner_SaySo()
    {
        var cancelled = ChatTakeoverContent.Ending("Nimbus", EfHatchRunnerTakeover.Cancelled, null);
        var gone = ChatTakeoverContent.Ending("Nimbus", EfHatchRunnerTakeover.Gone, null);

        Assert.Equal(
            "Takeover cancelled. Nimbus carries on with its loop.",
            Said(ChatTakeoverContent.For(7, ChatTakeoverState.Ended, "Nimbus", null, 0, null, cancelled)));
        Assert.Equal(
            "The runner stopped answering, so the takeover ended.",
            Said(ChatTakeoverContent.For(7, ChatTakeoverState.Ended, "Nimbus", null, 0, null, gone)));
    }

    [Fact]
    public void ALongReport_IsCutToAFewShortLines()
    {
        var report = string.Join('\n', Enumerable.Range(0, 20).Select(i => new string('x', 400) + i));

        var ending = ChatTakeoverContent.Ending("Nimbus", EfHatchRunnerTakeover.Given, report);

        Assert.Equal(ChatTakeoverContent.MaxEndingLines, ending.Lines.Count);
        Assert.All(ending.Lines, l => Assert.True(l.Length <= ChatTakeoverContent.MaxEndingLineLength));
    }

    [Fact]
    public void WhatIsWritten_IsRead()
    {
        foreach (var verb in new[] { "after", "now", "dismiss", "cancel", "giveback" })
            Assert.Equal(new ChatTakeoverTarget(42, verb), ChatTakeoverAction.Read(ChatTakeoverAction.Write(42, verb)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hatch.runner:42:3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("hatch.takeover:")]
    [InlineData("hatch.takeover:42")]
    [InlineData("hatch.takeover:42:")]
    [InlineData("hatch.takeover:42:eject")]
    [InlineData("hatch.takeover:x:now")]
    [InlineData("hatch.takeover:0:now")]
    [InlineData("hatch.takeover:-1:now")]
    [InlineData("hatch.takeover:٤٢:now")]
    [InlineData("hatch.takeover:42:now:more")]
    public void AnythingElse_ReadsAsNull(string? id) => Assert.Null(ChatTakeoverAction.Read(id));

    [Theory]
    [InlineData(0, "now")]
    [InlineData(-1, "now")]
    [InlineData(1, "eject")]
    public void ABadIdIsRefusedAtTheWriting(long row, string verb) =>
        Assert.ThrowsAny<ArgumentException>(() => ChatTakeoverAction.Write(row, verb));

    // ---- the offer ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AnOffer_IsPostedOnce_WithTheTicketInFlight()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync(minutes: 14);
        await r.OfferAsync();

        await r.TickAsync();
        await r.TickAsync();
        await r.TickAsync();

        var post = Assert.Single(r.Provider.ThreadPosts);
        Assert.Equal((DirectConversationWorld.Channel, Rig.Thread), (post.ChannelId, post.ThreadId));
        Assert.Contains($"{r.Ticket}, 14 minutes so far", Said(post.Content));
        Assert.Equal(["Take over after " + r.Ticket, "Take over now", "Not now"], post.Content.Actions!.Select(a => a.Label));
        Assert.Empty(r.Edits);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnOfferForAnIdleRunner_OffersTakeOver()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();

        await r.TickAsync();

        Assert.Equal(["Take over", "Not now"], Assert.Single(r.Provider.ThreadPosts).Content.Actions!.Select(a => a.Label));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnOfferLongAgo_IsLeftAlone()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        r.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromMinutes(1));

        await r.BeatAndRelayAsync();

        Assert.Empty(r.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AWorkspaceThatCannotBeWrittenTo_IsLeftAlone()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();

        await r.TickAsync(tokenless: true);

        Assert.Empty(r.Provider.ThreadPosts);
    }

    // ---- the press ----

    [SkippableFact(Timeout = 120_000)]
    public async Task TheOwnersPress_StartsATakeover_AndReplacesTheMessage()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync(minutes: 14);
        await r.OfferAsync();
        await r.TickAsync();
        var row = await r.RowAsync();

        await r.PressAsync(row.Id, ChatTakeoverAction.After);

        var takeover = Assert.Single(await r.TakeoversAsync());
        Assert.Equal((r.Key.Id, EfHatchRunnerTakeover.After, r.Ticket), (takeover.ApiKeyId, takeover.When, takeover.AskedKey));
        var (url, reply) = Assert.Single(r.Provider.Replies);
        Assert.Equal("https://chat.example.test/reply", url);
        Assert.True(Assert.Single(r.Provider.ReplaceOriginals));
        Assert.Equal($"Waiting for {r.Ticket} to finish on Nimbus, 14 minutes so far", Said(reply));
        Assert.Equal(["Take over now", "Cancel"], reply.Actions!.Select(a => a.Label));

        row = await r.RowAsync();
        Assert.Equal((takeover.Id, "U1"), (row.TakeoverId, row.PressedBy));

        // The relay has nothing more to say, and posts nothing of its own.
        await r.TickAsync();
        await r.TickAsync();
        Assert.Single(r.Provider.ThreadPosts);
        Assert.Empty(r.Edits);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressOnAnIdleRunner_TakesItOver_AndTheMessageSaysItIsHeld()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After);

        await r.StandDownAsync();
        await r.TickAsync();

        var edit = Assert.Single(r.Edits);
        Assert.Equal("ts-thread-1", edit.MessageId);
        Assert.Equal("Nimbus is yours. Its loop is stopped.", Said(edit.Content));
        Assert.Equal(["Give back"], edit.Content.Actions!.Select(a => a.Label));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressFromSomebodyElse_DoesNothing_AndSaysWhyOnlyToThem()
    {
        var r = await Rig.NewAsync(wall: true);
        await r.W.OtherLinkAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var row = await r.RowAsync();

        await r.PressAsync(row.Id, ChatTakeoverAction.After, member: "U3");

        Assert.Empty(await r.TakeoversAsync());
        var (_, reply) = Assert.Single(r.Provider.Replies);
        Assert.False(Assert.Single(r.Provider.ReplaceOriginals));
        Assert.Equal("This runner is not yours", reply.Title);
        var after = await r.RowAsync();
        Assert.Null(after.PressedBy);
        Assert.Null(after.TakeoverId);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressFromAMemberWithNoConfirmedLink_DoesNothing_AndSaysWhyOnlyToThem()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();

        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After, member: "U9");

        Assert.Empty(await r.TakeoversAsync());
        var (_, reply) = Assert.Single(r.Provider.Replies);
        Assert.False(Assert.Single(r.Provider.ReplaceOriginals));
        Assert.Equal("Your Hatch account is not linked", reply.Title);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressOnAMessageThatIsNotTheRows_IsRefused()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();

        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After, messageId: "ts-other");
        await r.PressAsync(999, ChatTakeoverAction.After);

        Assert.Empty(await r.TakeoversAsync());
        Assert.Equal(2, r.Provider.Replies.Count);
        Assert.All(r.Provider.Replies, reply => Assert.Equal("This message is no longer current", reply.Content.Title));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressWhoseRunnerRefuses_SaysTheBoardsOwnWords()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        await r.W.SwitchOffAsync(r.Key.Id);

        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After);

        Assert.Empty(await r.TakeoversAsync());
        var (_, reply) = Assert.Single(r.Provider.Replies);
        Assert.False(Assert.Single(r.Provider.ReplaceOriginals));
        Assert.Equal("Conversations are switched off for Nimbus.", reply.Body);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TwoPresses_StartOneTakeover()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;

        await r.PressAsync(id, ChatTakeoverAction.After);
        await r.PressAsync(id, ChatTakeoverAction.After);

        Assert.Single(await r.TakeoversAsync());
        Assert.Equal(2, r.Provider.Replies.Count);
        Assert.All(r.Provider.ReplaceOriginals, replaced => Assert.True(replaced));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task NotNow_ChangesNothingButTheMessage()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;

        await r.PressAsync(id, ChatTakeoverAction.Dismiss);
        await r.TickAsync();
        await r.TickAsync();

        Assert.Empty(await r.TakeoversAsync());
        var (_, reply) = Assert.Single(r.Provider.Replies);
        Assert.Equal("Not now. This conversation carries on, reading only.", Said(reply));
        var row = await r.RowAsync();
        Assert.True(row.Dismissed);
        Assert.True(row.Closed);
        Assert.Empty(r.Edits);

        // It cannot then be taken from the same message.
        await r.PressAsync(id, ChatTakeoverAction.After);
        Assert.Empty(await r.TakeoversAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TakeOverNow_HurriesAWaitingTakeover()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync(minutes: 3);
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;
        await r.PressAsync(id, ChatTakeoverAction.After);

        await r.PressAsync(id, ChatTakeoverAction.Now);

        Assert.Equal(EfHatchRunnerTakeover.Now, Assert.Single(await r.TakeoversAsync()).When);
        Assert.Equal($"Setting {r.Ticket} aside on Nimbus", Said(r.Provider.Replies[^1].Content));
        Assert.Equal(["Cancel"], r.Provider.Replies[^1].Content.Actions!.Select(a => a.Label));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TakeOverNowFromTheOffer_SetsTheTicketAside()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync();
        await r.OfferAsync();
        await r.TickAsync();

        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.Now);

        Assert.Equal(EfHatchRunnerTakeover.Now, Assert.Single(await r.TakeoversAsync()).When);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task Cancel_CallsOffATakeoverNotYetHeld()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;
        await r.PressAsync(id, ChatTakeoverAction.After);

        await r.PressAsync(id, ChatTakeoverAction.Cancel);

        var takeover = Assert.Single(await r.TakeoversAsync());
        Assert.Equal((EfHatchRunnerTakeover.Cancelled, true), (takeover.EndWhy, takeover.EndedAt is not null));
        Assert.Equal("Takeover cancelled. Nimbus carries on with its loop.", Said(r.Provider.Replies[^1].Content));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task Cancel_OnAHeldTakeover_PointsToGiveBack()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;
        await r.PressAsync(id, ChatTakeoverAction.After);
        await r.StandDownAsync();

        await r.PressAsync(id, ChatTakeoverAction.Cancel);

        Assert.Null(Assert.Single(await r.TakeoversAsync()).EndingAt);
        Assert.Equal("It is already held", r.Provider.Replies[^1].Content.Title);
        Assert.False(r.Provider.ReplaceOriginals[^1]);
    }

    // ---- giving back ----

    [SkippableFact(Timeout = 120_000)]
    public async Task GiveBack_SaysWhatWasStashedAndWhere()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;
        await r.PressAsync(id, ChatTakeoverAction.After);
        await r.StandDownAsync();
        await r.TickAsync();

        await r.PressAsync(id, ChatTakeoverAction.GiveBack);
        Assert.Equal("Giving Nimbus back", Said(r.Provider.Replies[^1].Content));
        Assert.Null(r.Provider.Replies[^1].Content.Actions);

        await r.ReturnedAsync("Stashed 2 files on ha-1-x");
        await r.TickAsync();

        var edit = r.Edits[^1];
        Assert.Equal("Nimbus is back with the board. Stashed 2 files on ha-1-x", Said(edit.Content));
        Assert.Null(edit.Content.Actions);

        // Said and over: nothing more is sent.
        var sent = r.Provider.Sends.Count;
        await r.TickAsync();
        await r.TickAsync();
        Assert.Equal(sent, r.Provider.Sends.Count);
        Assert.True((await r.RowAsync()).Closed);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task GiveBackFromSomebodyElse_ChangesNothing()
    {
        var r = await Rig.NewAsync(wall: true);
        await r.W.OtherLinkAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var id = (await r.RowAsync()).Id;
        await r.PressAsync(id, ChatTakeoverAction.After);
        await r.StandDownAsync();

        await r.PressAsync(id, ChatTakeoverAction.GiveBack, member: "U3");

        Assert.Null(Assert.Single(await r.TakeoversAsync()).EndingAt);
        Assert.Equal("This runner is not yours", r.Provider.Replies[^1].Content.Title);
        Assert.False(r.Provider.ReplaceOriginals[^1]);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AQuietGiveBack_EditsTheMessageToSaySo()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After);
        await r.StandDownAsync();
        await r.TickAsync();

        r.Time.Advance(RunnerTakeovers.Quiet + TimeSpan.FromMinutes(1));
        await r.BeatAndRelayAsync();
        await r.ReturnedAsync(null);
        await r.TickAsync();

        Assert.Equal("Nimbus is back with the board. Given back after 30 quiet minutes.", Said(r.Edits[^1].Content));
    }

    // ---- the page and the thread tell one story ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakeoverStartedOnThePage_PostsInTheThread_AndAGiveBackThereEditsIt()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync(minutes: 5);

        await r.PageAsksAsync(EfHatchRunnerTakeover.After);
        await r.TickAsync();

        var post = Assert.Single(r.Provider.ThreadPosts);
        Assert.Equal($"Waiting for {r.Ticket} to finish on Nimbus, 5 minutes so far", Said(post.Content));
        Assert.Null((await r.RowAsync()).OfferEventId);

        await r.ReleaseTicketAsync();
        await r.StandDownAsync();
        await r.TickAsync();
        Assert.Equal(["Give back"], r.Edits[^1].Content.Actions!.Select(a => a.Label));

        await r.PageGivesBackAsync();
        await r.ReturnedAsync(null);
        await r.TickAsync();

        Assert.Equal("Nimbus is back with the board. Nothing was left uncommitted.", Said(r.Edits[^1].Content));
        Assert.Single(r.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakeoverStartedOnThePage_TakesTheOfferNobodyPressed()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync();
        await r.OfferAsync();
        await r.TickAsync();
        var offer = await r.RowAsync();

        await r.PageAsksAsync(EfHatchRunnerTakeover.Now);
        await r.TickAsync();

        var takeover = Assert.Single(await r.TakeoversAsync());
        Assert.Single(r.Provider.ThreadPosts);
        var bound = await r.RowAsync();
        Assert.Equal((offer.Id, takeover.Id), (bound.Id, bound.TakeoverId));
        Assert.Equal($"Setting {r.Ticket} aside on Nimbus", Said(r.Edits[^1].Content));
        Assert.Equal(["Cancel"], r.Edits[^1].Content.Actions!.Select(a => a.Label));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APageHurry_ShowsInTheThread()
    {
        var r = await Rig.NewAsync();
        await r.HoldTicketAsync();
        await r.PageAsksAsync(EfHatchRunnerTakeover.After);
        await r.TickAsync();

        await r.PageAsksAsync(EfHatchRunnerTakeover.Now);
        await r.TickAsync();

        Assert.Equal($"Setting {r.Ticket} aside on Nimbus", Said(r.Edits[^1].Content));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARunnerThatStopsAnswering_EndsTheTakeoverInTheThread()
    {
        var r = await Rig.NewAsync();
        await r.OfferAsync();
        await r.TickAsync();
        await r.PressAsync((await r.RowAsync()).Id, ChatTakeoverAction.After);
        await r.StandDownAsync();
        await r.TickAsync();

        // Nobody beats: the loop is gone.
        r.Time.Advance(TimeSpan.FromHours(1));
        await r.RelayAsync();

        Assert.Equal("The runner stopped answering, so the takeover ended.", Said(r.Edits[^1].Content));
        Assert.Null(r.Edits[^1].Content.Actions);
    }

    // ---- what it stands on ----

    private static string Said(ChatMessageContent content) =>
        string.Join("\n", content.Rich!.Select(line => string.Concat(line.Select(span => span.Text))));

    /// <summary>
    /// A direct message thread with a conversation on Ann's runner <c>Nimbus</c>, a relay and a press
    /// built from the same pieces the module registers, and the takeover's own routes as the loop and the
    /// page call them. A fresh read each time, as every tick and every press has its own scope.
    /// </summary>
    private sealed class Rig
    {
        public const string Thread = "1.0";

        private IOptions<AuthOptions> auth = null!;
        private Runners runners = null!;
        private ChatLinks links = null!;

        public DirectConversationWorld W { get; private set; } = null!;
        public EfApiKey Key { get; private set; } = null!;
        public Guid ConversationId { get; private set; }
        public string Ticket { get; private set; } = "";
        public FakeChatProvider Provider => W.Provider;
        public Microsoft.Extensions.Time.Testing.FakeTimeProvider Time => W.Time;
        public HatchContext Db => W.Db;
        public List<SendCall> Edits => [.. Provider.Sends.Where(s => s.Kind == "update")];

        public static async Task<Rig> NewAsync(bool wall = false)
        {
            var r = new Rig { W = await DirectConversationWorld.NewAsync(database: true, wall: wall) };
            r.auth = Options.Create(new AuthOptions { Enabled = wall });
            r.runners = new Runners(Options.Create(new HatchOptions()), r.auth, new StubHatchRevision());
            r.links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = DirectConversationWorld.Origin }));

            r.Key = await r.W.RunnerAsync("Nimbus");
            foreach (var session in await r.Db.RunnerSessions.Where(s => s.ApiKeyId == r.Key.Id).ToListAsync()) session.Takeovers = true;

            var conversation = new EfHatchConversation
            {
                Id = Guid.NewGuid(), PersonId = r.W.Ann.Id, ApiKeyId = r.Key.Id, Machine = "box",
                CreatedAt = r.Time.GetUtcNow(), UpdatedAt = r.Time.GetUtcNow(),
            };
            r.ConversationId = conversation.Id;
            r.Db.Conversations.Add(conversation);
            r.Db.ChatConversations.Add(new EfHatchChatConversation
            {
                WorkspaceId = r.W.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = Thread, MemberId = "U1",
                ConversationId = conversation.Id, CreatedAt = r.Time.GetUtcNow(),
            });
            await r.Db.SaveChangesAsync();
            return r;
        }

        private RunnerTakeovers Takeovers => new(Db, new RunnerSessions(runners), Time);

        /// <summary>The agent offering inside an open turn.</summary>
        public Task OfferAsync() => Takeovers.AppendAsync(ConversationId, EfHatchConversationEvent.Offer, "Offered to take over", default);

        /// <summary>A ticket the runner has held for <paramref name="minutes"/>, as its loop's claim.</summary>
        public async Task HoldTicketAsync(int minutes = 0)
        {
            var status = await Db.Statuses.FirstAsync();
            var project = await Db.Projects.SingleAsync(p => p.Id == W.Project);
            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 18, Type = "task", Title = "held", StatusId = status.Id, Rank = 18,
                CreatedBy = "operator", CreatedAt = Time.GetUtcNow(), UpdatedAt = Time.GetUtcNow(),
                ClaimToken = Guid.NewGuid(), ClaimedBy = "Nimbus", ClaimRunner = "box",
                ClaimedAt = Time.GetUtcNow().AddMinutes(-minutes), ClaimHeartbeatAt = Time.GetUtcNow(),
                // A claim nobody has spoken for in five minutes reads as stalled.
                ClaimChatter = "working", ClaimChatterAt = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
            Ticket = $"{project.Key}-18";
        }

        public async Task ReleaseTicketAsync()
        {
            var issue = await Db.Issues.SingleAsync(i => i.ProjectId == W.Project && i.Number == 18);
            (issue.ClaimToken, issue.ClaimedBy, issue.ClaimRunner, issue.ClaimedAt, issue.ClaimHeartbeatAt, issue.ClaimChatterAt) = (null, null, null, null, null, null);
            await Db.SaveChangesAsync();
        }

        /// <summary>One tick, five seconds on, with the runner heard from.</summary>
        public async Task TickAsync(bool tokenless = false)
        {
            Time.Advance(ChatDelivery.Interval);
            await BeatAndRelayAsync(tokenless);
        }

        public async Task BeatAndRelayAsync(bool tokenless = false)
        {
            await W.BeatAsync();
            await RelayAsync(tokenless);
        }

        /// <summary>One tick as it is, with nobody heard from.</summary>
        public Task RelayAsync(bool tokenless = false)
        {
            Db.ChangeTracker.Clear();
            return NewRelay().RunAsync(
                _ => Task.FromResult<string?>(tokenless ? null : FakeChatProvider.AcmeToken), _ => { },
                ChatConversationRelayJob.MaxCallsPerTick, default);
        }

        private ChatTakeoverRelay NewRelay() =>
            new(Db, Provider, links, W.Conversations, runners, TestClaims.With(), Takeovers, Time, NullLogger<ChatTakeoverRelay>.Instance);

        public ChatPress Pressed(long rowId, string verb, string member, string messageId) =>
            new(member, DirectConversationWorld.Channel, messageId, ChatTakeoverAction.Write(rowId, verb), null, "https://chat.example.test/reply");

        public Task PressAsync(long rowId, string verb, string member = "U1", string messageId = "ts-thread-1")
        {
            Db.ChangeTracker.Clear();
            var takeovers = Takeovers;
            var press = new ChatTakeoverPress(
                Db, W.AppDb, W.Conversations, new TakeoverAsks(Db, Time, runners, TestClaims.With(), takeovers), takeovers, NewRelay(),
                auth, Provider, Time, NullLogger<ChatTakeoverPress>.Instance);
            return press.HandleAsync(W.Workspace, Pressed(rowId, verb, member, messageId), default);
        }

        public async Task<EfHatchChatTakeoverMessage> RowAsync()
        {
            Db.ChangeTracker.Clear();
            return await Db.ChatTakeoverMessages.AsNoTracking()
                .Where(m => m.ChatConversation!.WorkspaceId == W.Workspace)
                .OrderByDescending(m => m.Id)
                .FirstAsync();
        }

        public async Task<List<EfHatchRunnerTakeover>> TakeoversAsync()
        {
            Db.ChangeTracker.Clear();
            return await Db.RunnerTakeovers.AsNoTracking().Where(t => t.ApiKeyId == Key.Id).OrderBy(t => t.AskedAt).ToListAsync();
        }

        private ConversationTurnsController Loop()
        {
            Db.ChangeTracker.Clear();
            return new ConversationTurnsController(Db, new StubCallerIdentity { ApiKey = Key }, Time, Takeovers);
        }

        /// <summary>The loop saying it has stood down.</summary>
        public async Task StandDownAsync()
        {
            var open = (await TakeoversAsync()).Single(t => t.EndedAt is null).Id;
            Assert.Equal(204, ConversationTakeoverTests.Code(await Loop().Standing(open, new("box"), default)));
        }

        /// <summary>The loop saying it has gone back to its own work, with what it left.</summary>
        public async Task ReturnedAsync(string? report)
        {
            var takeover = (await TakeoversAsync()).Last().Id;
            Assert.Equal(204, ConversationTakeoverTests.Code(await Loop().Returned(takeover, new("box", report), default)));
        }

        private ConversationTakeoverController Page()
        {
            Db.ChangeTracker.Clear();
            return new ConversationTakeoverController(
                Db, new StubCallerIdentity { Person = W.Ann }, auth, W.Keys, Time, runners, TestClaims.With(), Takeovers);
        }

        /// <summary>The page's button, as the runner's owner.</summary>
        public async Task PageAsksAsync(string when) =>
            Assert.Equal(204, ConversationTakeoverTests.Code(await Page().Take(ConversationId, new ConversationTakeoverRequest(when), default)));

        public async Task PageGivesBackAsync() => Assert.Equal(204, ConversationTakeoverTests.Code(await Page().Give(ConversationId, default)));
    }
}
