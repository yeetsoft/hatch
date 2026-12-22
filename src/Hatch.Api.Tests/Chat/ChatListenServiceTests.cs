using System.Security.Cryptography;
using System.Threading.Channels;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// <see cref="ChatListenService"/>: which connections a tick opens and closes,
/// what a refusal costs, what is written on the workspace row, and what a press
/// does to the reading. The provider is <see cref="FakeChatProvider"/>, the lock
/// is a fake, and every wait is seen and released by the test, so nothing here
/// depends on how long anything takes. <see cref="ChatListenLockDatabaseTests"/>
/// holds the real lock.
/// </summary>
public class ChatListenServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly ChatPress Press = new("U1", "C1", "1700000000.000100", "approve", "HA-1", "https://hooks.example/reply-address-1");

    [Fact]
    public async Task OneConnection_IsOpenedPerWorkspaceWithAToken_AndNoneWithout()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var globex = await h.AddAsync("TGLOBEX", FakeChatProvider.GlobexAppToken);
        var bare = await h.AddAsync("TBARE", appToken: null);

        await h.Service.TickAsync(default);
        await h.UntilAsync(async () => (await h.RowAsync(acme)).ListeningSince is not null && (await h.RowAsync(globex)).ListeningSince is not null);

        Assert.Equal(
            new[] { FakeChatProvider.AcmeAppToken, FakeChatProvider.GlobexAppToken }.Order(),
            h.Provider.ListenCalls.Order());
        Assert.Equal(Now, (await h.RowAsync(acme)).ListeningSince);
        Assert.Null((await h.RowAsync(bare)).ListeningSince);
    }

    [Fact]
    public async Task AnotherTick_OpensNothingMore()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);

        await h.Service.TickAsync(default);
        await h.Service.TickAsync(default);

        Assert.Single(h.Provider.ListenCalls);
        Assert.Equal(1, h.Provider.Listening);
    }

    [Fact]
    public async Task ATokenSet_IsFollowedInOneTick()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", appToken: null);
        await h.Service.TickAsync(default);
        Assert.Empty(h.Provider.ListenCalls);

        await h.SetTokenAsync(acme, FakeChatProvider.AcmeAppToken);
        await h.Service.TickAsync(default);
        await h.UntilAsync(async () => (await h.RowAsync(acme)).ListeningSince is not null);

        Assert.Equal([FakeChatProvider.AcmeAppToken], h.Provider.ListenCalls);
    }

    [Fact]
    public async Task ATokenReplaced_ClosesTheOldConnection_AndOpensTheNewOne()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);

        await h.SetTokenAsync(acme, FakeChatProvider.AcmeNewAppToken);
        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Provider.ListenCalls.Contains(FakeChatProvider.AcmeNewAppToken) && h.Provider.Listening == 1);

        Assert.Equal([FakeChatProvider.AcmeAppToken, FakeChatProvider.AcmeNewAppToken], h.Provider.ListenCalls);
        await h.UntilAsync(async () => (await h.RowAsync(acme)).ListeningSince is not null);
    }

    [Fact]
    public async Task ATokenRemoved_ClosesTheConnection_AndClearsTheThreeColumns()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("no") }]);
        await h.Service.TickAsync(default);
        await h.UntilAsync(async () => (await h.RowAsync(acme)).ListenFailingSince is not null);

        await h.SetTokenAsync(acme, appToken: null);
        await h.Service.TickAsync(default);

        var row = await h.RowAsync(acme);
        Assert.Null(row.ListeningSince);
        Assert.Null(row.ListenFailingSince);
        Assert.Null(row.ListenLastRefusal);
        Assert.Equal(0, h.Provider.Listening);
        Assert.Single(h.Provider.ListenCalls);
    }

    [Fact]
    public async Task AWorkspaceRemoved_ClosesItsConnection()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);

        await h.RemoveAsync(acme);
        await h.Service.TickAsync(default);

        Assert.Equal(0, h.Provider.Listening);
        Assert.False(h.Log.Any(LogLevel.Error));
        Assert.False(h.Log.Any(LogLevel.Warning));
    }

    [Fact]
    public async Task AWorkspaceRemovedWhileTheConnectionWaits_EndsTheConnection_WithoutAnError()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([new ListenScript { End = ChatListenEnd.Reopen("the service closed it") }]);
        await h.Service.TickAsync(default);
        var wait = await h.NextWaitAsync();

        await h.RemoveAsync(acme);
        wait.Release();
        await h.UntilAsync(() => h.Provider.ListenCalls.Count == 2 && h.Provider.Listening == 0);

        Assert.False(h.Log.Any(LogLevel.Error));
        Assert.False(h.Log.Any(LogLevel.Warning));
    }

    [Fact]
    public async Task Refusals_BackOffByTheSendersSchedule()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new(Enumerable.Repeat(
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("the service said no") }, 4));

        await h.Service.TickAsync(default);

        foreach (var failures in new[] { 1, 2, 3, 4 })
        {
            var wait = await h.NextWaitAsync();
            Assert.Equal(ChatDelivery.Backoff(failures), wait.Span);
            wait.Release();
        }
    }

    [Fact]
    public async Task AThrottle_IsWaitedOutForAsLongAsItAsked()
    {
        await using var h = new Harness();
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("slow down", TimeSpan.FromSeconds(77)) },
        ]);

        await h.Service.TickAsync(default);

        Assert.Equal(TimeSpan.FromSeconds(77), (await h.NextWaitAsync()).Span);
    }

    [Fact]
    public async Task ADisabledLink_WaitsTheLongest()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.LinkDisabled("socket mode is off for this app") },
        ]);

        await h.Service.TickAsync(default);

        var wait = await h.NextWaitAsync();
        Assert.Equal(ChatDelivery.Backoff(20), wait.Span);
        Assert.Equal(TimeSpan.FromMinutes(10), wait.Span);
        Assert.Equal("socket mode is off for this app", (await h.RowAsync(acme)).ListenLastRefusal);
    }

    [Fact]
    public async Task TheFailureRun_StartsAtTheFirstRefusal_SurvivesLaterOnes_AndClearsOnceOpen()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("first sentence") },
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("second sentence") },
        ]);

        await h.Service.TickAsync(default);
        var first = await h.NextWaitAsync();
        var row = await h.RowAsync(acme);
        Assert.Equal(Now, row.ListenFailingSince);
        Assert.Equal("first sentence", row.ListenLastRefusal);
        Assert.Null(row.ListeningSince);

        h.Time.Advance(TimeSpan.FromMinutes(3));
        first.Release();
        var second = await h.NextWaitAsync();
        row = await h.RowAsync(acme);
        Assert.Equal(Now, row.ListenFailingSince);
        Assert.Equal("second sentence", row.ListenLastRefusal);

        h.Time.Advance(TimeSpan.FromMinutes(3));
        second.Release();
        await h.UntilAsync(async () => (await h.RowAsync(acme)).ListeningSince is not null);

        row = await h.RowAsync(acme);
        Assert.Equal(Now.AddMinutes(6), row.ListeningSince);
        Assert.Null(row.ListenFailingSince);
        Assert.Null(row.ListenLastRefusal);
    }

    [Fact]
    public async Task AConnectionThatWasWorkingAndEnded_IsReopenedAfterAPause_WithNoFailure()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { End = ChatListenEnd.Reopen("the service asked for a new connection") },
            new ListenScript { End = ChatListenEnd.Reopen("again") },
        ]);

        await h.Service.TickAsync(default);
        for (var i = 0; i < 2; i++)
        {
            var wait = await h.NextWaitAsync();
            Assert.Equal(ChatListen.ReopenPause, wait.Span);
            var row = await h.RowAsync(acme);
            Assert.Null(row.ListenFailingSince);
            Assert.Null(row.ListenLastRefusal);
            wait.Release();
        }

        await h.UntilAsync(() => h.Provider.ListenCalls.Count == 3);
        Assert.Null((await h.RowAsync(acme)).ListenFailingSince);
    }

    [Fact]
    public async Task AReopenThatNeverOpened_CountsAsARefusal()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.Reopen("ended before it was ready") },
        ]);

        await h.Service.TickAsync(default);

        Assert.Equal(ChatDelivery.Backoff(1), (await h.NextWaitAsync()).Span);
        var row = await h.RowAsync(acme);
        Assert.Equal(Now, row.ListenFailingSince);
        Assert.Equal("ended before it was ready", row.ListenLastRefusal);
    }

    [Fact]
    public async Task ARefusalSentence_IsCutAsTheSenderCutsOne()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var long500 = new string('x', EfHatchChatWorkspace.MaxRefusalLength + 50);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused(long500) },
        ]);

        await h.Service.TickAsync(default);
        await h.NextWaitAsync();

        var stored = (await h.RowAsync(acme)).ListenLastRefusal!;
        Assert.Equal(EfHatchChatWorkspace.MaxRefusalLength, stored.Length);
        Assert.EndsWith("…", stored);
    }

    [Fact]
    public async Task ATokenThatCannotBeOpened_IsRecordedAsAFailure_AndNeverSentToTheProvider()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", appToken: null);
        var other = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        Assert.True(other.TrySeal(FakeChatProvider.AcmeAppToken, SecretStores.ChatWorkspaceAppToken("fake", "TACME"), out var sealedUnderAnotherKey));
        await h.SetSealedAsync(acme, sealedUnderAnotherKey);

        await h.Service.TickAsync(default);

        var wait = await h.NextWaitAsync();
        Assert.Equal(ChatDelivery.Backoff(1), wait.Span);
        var row = await h.RowAsync(acme);
        Assert.Equal(ChatListen.UnreadableToken, row.ListenLastRefusal);
        Assert.Equal(Now, row.ListenFailingSince);
        Assert.Empty(h.Provider.ListenCalls);
    }

    [Fact]
    public async Task APress_ReachesEveryHandler_EachTimeInAFreshScope()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Presses = [Press, Press with { MessageId = "second" }] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count == 4);

        var seen = h.Handled.ToArray();
        Assert.Equal(2, seen.Select(s => s.Press.MessageId).Distinct().Count());
        Assert.Equal(["first", "second"], seen.Select(s => s.Handler).Distinct().Order());
        Assert.All(seen, s => Assert.Equal(acme, s.Workspace));
        // A scope per press, shared by that press's handlers and by no other press.
        var byPress = seen.GroupBy(s => s.Press.MessageId).Select(g => g.Select(s => s.Scope).Distinct().Count()).ToArray();
        Assert.All(byPress, count => Assert.Equal(1, count));
        Assert.Equal(2, seen.Select(s => s.Scope).Distinct().Count());
    }

    [Fact]
    public async Task AMention_ReachesTheMentionHandlers_AndNoPressHandler()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var mention = new ChatMention("U1", "C1", "1.1", "1.1", "bug The page will not load", []);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Mentions = [mention], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Mentioned.Count == 1 && h.Handled.Count == 2);

        Assert.Equal((acme, mention), Assert.Single(h.Mentioned));
        Assert.All(h.Handled, s => Assert.Equal(Press, s.Press));
    }

    [Fact]
    public async Task ACommand_ReachesTheCommandHandlers_AndNoOther()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var command = new ChatCommand("U1", "C1", "DEMO-12", "https://hooks.example/commands/1");
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Commands = [command], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Commanded.Count == 1 && h.Handled.Count == 2);

        Assert.Equal((acme, command), Assert.Single(h.Commanded));
        Assert.Empty(h.Mentioned);
        Assert.Empty(h.Messaged);
        Assert.All(h.Handled, s => Assert.Equal(Press, s.Press));
    }

    [Fact]
    public async Task APastedLink_ReachesTheLinkHandlers_WithTheWorkspace_AndNoOther()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var link = new ChatLinkShared("C1", "1.5", ["https://hatch.example/issues/DEMO-12"]);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Links = [link], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Linked.Count == 1 && h.Handled.Count == 2);

        Assert.Equal((acme, link), Assert.Single(h.Linked));
        Assert.Empty(h.Commanded);
        Assert.Empty(h.Mentioned);
        Assert.Empty(h.Messaged);
        Assert.All(h.Handled, s => Assert.Equal(Press, s.Press));
    }

    [Fact]
    public async Task AThreadReply_ReachesTheMessageHandlers_AndNoOther()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var message = new ChatMessagePosted("U1", "C1", "1.9", "1.1", "details in thread", []);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Messages = [message], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Messaged.Count == 1 && h.Handled.Count == 2);

        Assert.Equal((acme, message), Assert.Single(h.Messaged));
        Assert.Empty(h.Mentioned);
        Assert.All(h.Handled, s => Assert.Equal(Press, s.Press));
    }

    [Fact]
    public async Task APostToAChannel_IsQueuedOnlyWhereItsRoomFilesMessages_AndAReplyAlways()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.AddRoomAsync(acme, "C1", filesMessages: true);
        await h.AddRoomAsync(acme, "C2", filesMessages: false);
        var filing = new ChatMessagePosted("U1", "C1", "1.1", "1.1", "in a filing channel", []);
        var off = new ChatMessagePosted("U1", "C2", "1.2", "1.2", "switched off", []);
        var noRoom = new ChatMessagePosted("U1", "C3", "1.3", "1.3", "no room", []);
        var reply = new ChatMessagePosted("U1", "C3", "1.9", "1.3", "a reply", []);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Messages = [off, noRoom, filing, reply], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count == 2);

        Assert.Equal([(acme, filing), (acme, reply)], h.Messaged);
    }

    [Fact]
    public async Task ADirectMessage_IsQueuedWithNoRoom()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var direct = new ChatMessagePosted("U1", "D1", "1.1", "1.1", "to the app", [], "im");
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Messages = [direct], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count == 2);

        Assert.Equal([(acme, direct)], h.Messaged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGroupPostSentAsAMessageAndAsAMention_IsQueuedOnce_InEitherOrder(bool messageFirst)
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);
        await h.UntilAsync(() => h.Provider.MentionedCallbacks.ContainsKey(FakeChatProvider.AcmeAppToken));
        var messaged = h.Provider.MessagedCallbacks[FakeChatProvider.AcmeAppToken];
        var mentioned = h.Provider.MentionedCallbacks[FakeChatProvider.AcmeAppToken];
        var message = new ChatMessagePosted("U1", "G1", "1.1", "1.1", "hi", [], "mpim");
        var mention = new ChatMention("U1", "G1", "1.1", "1.1", "hi", []);

        if (messageFirst)
        {
            messaged(message);
            mentioned(mention);
        }
        else
        {
            mentioned(mention);
            messaged(message);
        }

        // Read after both, in order: once it has arrived, nothing of the pair is still waiting.
        messaged(new ChatMessagePosted("U1", "G1", "1.9", "1.1", "a reply", [], "mpim"));
        await h.UntilAsync(() => h.Messaged.Any(m => m.Message.MessageId == "1.9"));

        Assert.Equal(1, h.Mentioned.Count + h.Messaged.Count(m => m.Message.MessageId == "1.1"));
    }

    [Fact]
    public async Task AMentionSentTwice_IsQueuedOnce()
    {
        await using var h = new Harness();
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var mention = new ChatMention("U1", "C1", "1.1", "1.1", "bug The page will not load", []);
        var next = mention with { MessageId = "1.2", ThreadId = "1.2" };
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Mentions = [mention, mention, next] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Mentioned.Any(m => m.Mention.MessageId == "1.2"));

        Assert.Equal(["1.1", "1.2"], h.Mentioned.Select(m => m.Mention.MessageId));
    }

    [Fact]
    public async Task ASwitchedRoom_IsPickedUpWithNoReconnect()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.AddRoomAsync(acme, "C1", filesMessages: false);
        await h.OpenAsync(acme);
        await h.UntilAsync(() => h.Provider.MessagedCallbacks.ContainsKey(FakeChatProvider.AcmeAppToken));
        var messaged = h.Provider.MessagedCallbacks[FakeChatProvider.AcmeAppToken];

        messaged(new ChatMessagePosted("U1", "C1", "1.1", "1.1", "before", []));
        await h.SetFilesMessagesAsync("C1", true);
        await h.Service.TickAsync(default);
        messaged(new ChatMessagePosted("U1", "C1", "1.2", "1.2", "switched on", []));
        await h.UntilAsync(() => h.Messaged.Count == 1);

        await h.SetFilesMessagesAsync("C1", false);
        await h.Service.TickAsync(default);
        messaged(new ChatMessagePosted("U1", "C1", "1.3", "1.3", "switched off", []));
        messaged(new ChatMessagePosted("U1", "C1", "1.9", "1.2", "a reply", []));
        await h.UntilAsync(() => h.Messaged.Count == 2);

        // No reconnect: the one listen call from OpenAsync is still the only one.
        Assert.Equal([FakeChatProvider.AcmeAppToken], h.Provider.ListenCalls);
        Assert.Equal(["1.2", "1.9"], h.Messaged.Select(m => m.Message.MessageId));
    }

    [Fact]
    public async Task AReactionNamedTheFilingEmoji_ReachesTheReactionHandlers_AndAnyOther_IsNotQueued()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken, filingEmoji: "ticket");
        var matching = new ChatReactionAdded("U1", "C1", "1.1", "ticket");
        var other = new ChatReactionAdded("U1", "C1", "1.2", "thumbsup");
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Reactions = [matching, other], Presses = [Press] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count == 2);

        Assert.Equal((acme, matching), Assert.Single(h.Reacted));
    }

    [Fact]
    public async Task AChangedFilingEmoji_IsPickedUpWithNoReconnect()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken, filingEmoji: "ticket");
        await h.OpenAsync(acme);

        await h.UpdateAsync(acme, row => row.FilingEmoji = "rocket");
        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Provider.ReactedCallbacks.ContainsKey(FakeChatProvider.AcmeAppToken));

        h.Provider.ReactedCallbacks[FakeChatProvider.AcmeAppToken](new ChatReactionAdded("U1", "C1", "1.1", "ticket"));
        h.Provider.ReactedCallbacks[FakeChatProvider.AcmeAppToken](new ChatReactionAdded("U1", "C1", "1.2", "rocket"));
        await h.UntilAsync(() => h.Reacted.Count == 1);

        // No reconnect: the one listen call from OpenAsync is still the only one.
        Assert.Equal([FakeChatProvider.AcmeAppToken], h.Provider.ListenCalls);
        Assert.Equal("rocket", Assert.Single(h.Reacted).Reaction.Name);
    }

    [Fact]
    public async Task AReactionNamedATypeEmoji_ReachesTheReactionHandlers_AndTheStandardOnesAreNot()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken, typeEmoji: "issue-{type}");
        var matching = new ChatReactionAdded("U1", "C1", "1.1", "issue-bug");
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript
        {
            Reactions =
            [
                matching,
                new ChatReactionAdded("U1", "C1", "1.2", "issue-todo"),
                new ChatReactionAdded("U1", "C1", "1.3", "beetle"),
                new ChatReactionAdded("U1", "C1", "1.4", "thumbsup"),
            ],
            Presses = [Press],
        };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count == 2);

        Assert.Equal((acme, matching), Assert.Single(h.Reacted));
    }

    [Fact]
    public async Task AChangedTypeEmoji_IsPickedUpWithNoReconnect()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken, typeEmoji: "issue-{type}");
        await h.OpenAsync(acme);

        await h.UpdateAsync(acme, row => row.TypeEmoji = "kind-{type}");
        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Provider.ReactedCallbacks.ContainsKey(FakeChatProvider.AcmeAppToken));

        h.Provider.ReactedCallbacks[FakeChatProvider.AcmeAppToken](new ChatReactionAdded("U1", "C1", "1.1", "issue-bug"));
        h.Provider.ReactedCallbacks[FakeChatProvider.AcmeAppToken](new ChatReactionAdded("U1", "C1", "1.2", "kind-bug"));
        await h.UntilAsync(() => h.Reacted.Count == 1);

        Assert.Equal([FakeChatProvider.AcmeAppToken], h.Provider.ListenCalls);
        Assert.Equal("kind-bug", Assert.Single(h.Reacted).Reaction.Name);
    }

    [Fact]
    public async Task AHandlerThatThrows_DoesNotStopTheNextHandler_OrTheNextPress()
    {
        await using var h = new Harness { ThrowOn = "first" };
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Presses = [Press, Press with { MessageId = "second" }] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Count(s => s.Handler == "second") == 2);

        Assert.Equal(1, h.Provider.Listening);
        Assert.True(h.Log.Any(LogLevel.Warning));
    }

    [Fact]
    public async Task AHandlerThatHangsPastItsTimeout_DoesNotStopTheNextPress()
    {
        await using var h = new Harness { HangOn = "first" };
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Presses = [Press, Press with { MessageId = "second" }] };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Handled.Any(s => s.Handler == "first"));
        await h.AdvanceUntilAsync(() => h.Handled.Count(s => s.Handler == "second") == 2, ChatListen.HandlerTimeout);

        Assert.Contains(h.Handled, s => s.Handler == "second" && s.Press.MessageId == "second");
        Assert.Equal(1, h.Provider.Listening);
    }

    [Fact]
    public async Task APress_NeverWaitsForAHandler_ToBeRead()
    {
        await using var h = new Harness { HangOn = "first" };
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var presses = Enumerable.Range(0, ChatListen.PressQueue + 50).Select(i => Press with { MessageId = $"m{i}" }).ToArray();
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { Presses = presses };

        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Log.Count(LogLevel.Warning, "was dropped") >= 49);

        // The reading finished while the first press was still in a handler's hands.
        var dropped = h.Log.Count(LogLevel.Warning, "was dropped");
        Assert.InRange(dropped, 49, 50);
    }

    [Fact]
    public async Task ALostLock_StopsEveryConnection_UntilItIsTakenAgain()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var globex = await h.AddAsync("TGLOBEX", FakeChatProvider.GlobexAppToken);
        await h.OpenAsync(acme, globex);

        h.Lock.Holds[0].Lost = true;
        h.Lock.Available = false;
        await h.Service.TickAsync(default);

        Assert.Equal(0, h.Provider.Listening);
        Assert.True(h.Lock.Holds[0].Disposed);

        h.Lock.Available = true;
        await h.Service.TickAsync(default);
        await h.UntilAsync(() => h.Provider.Listening == 2);
        Assert.Equal(2, h.Lock.Holds.Count);
    }

    [Fact]
    public async Task WithoutTheLock_NothingConnects()
    {
        await using var h = new Harness();
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Lock.Available = false;

        await h.Service.TickAsync(default);
        await h.Service.TickAsync(default);

        Assert.Empty(h.Provider.ListenCalls);
        Assert.Equal(2, h.Lock.Asked);
    }

    [Fact]
    public async Task TakingTheLock_ClearsWhatADeadInstanceLeftSet()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", appToken: null);
        await h.UpdateAsync(acme, row => row.ListeningSince = Now.AddHours(-3));

        await h.Service.TickAsync(default);

        Assert.Null((await h.RowAsync(acme)).ListeningSince);
    }

    [Fact]
    public async Task ATickThatFails_IsLoggedAndTriedAgain()
    {
        await using var h = new Harness();
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Lock.Throws = new InvalidOperationException("the database is away");

        await h.Service.TickAsync(default);
        Assert.Empty(h.Provider.ListenCalls);
        Assert.True(h.Log.Any(LogLevel.Warning));

        h.Lock.Throws = null;
        await h.OpenAnyAsync();
        Assert.Single(h.Provider.ListenCalls);
    }

    [Fact]
    public async Task Shutdown_ClosesTheConnections_ClearsListening_AndReleasesTheLock()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);

        await h.Service.StopAsync(default);

        Assert.Equal(0, h.Provider.Listening);
        Assert.Null((await h.RowAsync(acme)).ListeningSince);
        Assert.True(h.Lock.Holds[0].Disposed);
    }

    [Fact]
    public async Task Shutdown_ReturnsInsideItsBudget_EvenWithAConnectionThatIgnoresTheStop()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { IgnoresCancellation = true };
        await h.OpenAsync(acme);

        var stopping = h.Service.StopAsync(default);
        await h.AdvanceUntilAsync(() => stopping.IsCompleted, ChatListen.StopBudget);

        await stopping;
        Assert.True(h.Lock.Holds[0].Disposed);
    }

    /// <summary>
    /// Under WebApplicationFactory the host is stopped twice at once - by the
    /// factory's dispose and by the entry point's RunAsync, which the first
    /// wakes - so every hosted service's StopAsync runs twice, concurrently.
    /// Stopped twice, the listener released its one hold twice, and the unlock
    /// in flight on a connection the other call was closing never came back.
    /// </summary>
    [Fact]
    public async Task Shutdown_AskedTwiceAtOnce_ReleasesTheLockOnce_AndTheSecondWaitsForTheFirst()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);
        var hold = h.Lock.Holds[0];
        hold.DisposeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = h.Service.StopAsync(default);
        await h.UntilAsync(() => hold.DisposeCalls == 1);

        var second = h.Service.StopAsync(default);
        await Task.Delay(100);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);

        hold.DisposeGate.SetResult();
        await first;
        await second;
        Assert.Equal(1, hold.DisposeCalls);
    }

    [Fact]
    public async Task Shutdown_ReturnsInsideItsBudget_EvenWithAHoldThatNeverReleases()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        await h.OpenAsync(acme);
        h.Lock.Holds[0].DisposeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var stopping = h.Service.StopAsync(default);
        await h.AdvanceUntilAsync(() => stopping.IsCompleted, ChatListen.StopBudget);

        await stopping;
        Assert.Equal(1, h.Lock.Holds[0].DisposeCalls);
        Assert.Equal(1, h.Log.Count(LogLevel.Warning, "chat listen lock"));
    }

    [Fact]
    public async Task NoLogLine_AndNoStoredRefusal_HoldsATokenOrAnAddress()
    {
        await using var h = new Harness { ThrowOn = "first" };
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Provider.ListenQueues[FakeChatProvider.AcmeAppToken] = new([
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("invalid_auth") },
            new ListenScript { CallOpened = false, End = ChatListenEnd.LinkDisabled("socket mode is off") },
            new ListenScript { CallOpened = false, End = ChatListenEnd.Refused("ratelimited", TimeSpan.FromSeconds(30)) },
            new ListenScript { Presses = [Press], End = ChatListenEnd.Reopen("refreshing") },
        ]);

        await h.Service.TickAsync(default);
        for (var i = 0; i < 4; i++) (await h.NextWaitAsync()).Release();
        await h.UntilAsync(() => h.Handled.Count(s => s.Handler == "second") == 1);

        Assert.DoesNotContain(FakeChatProvider.AcmeAppToken, h.Log.Text());
        Assert.DoesNotContain("xapp-", h.Log.Text());
        Assert.DoesNotContain("hooks.example", h.Log.Text());
        Assert.DoesNotContain("reply-address", h.Log.Text());
        var row = await h.RowAsync(acme);
        Assert.DoesNotContain("xapp-", row.ListenLastRefusal ?? "");
        Assert.DoesNotContain("https://", row.ListenLastRefusal ?? "");
    }

    [Fact]
    public async Task AHostWithNoPostgres_StartsWithTheServiceRegistered_AndNothingConnects()
    {
        var h = new Harness();
        await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        h.Lock.Throws = new InvalidOperationException("nothing should ask for the lock here");

        using var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IChatListenLock>(h.Lock);
                services.AddSingleton<IChatProvider>(h.Provider);
                services.AddSingleton(h.Protector);
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
                services.AddSingleton<TimeProvider>(h.Time);
                services.AddLogging();
                services.AddScoped(_ => h.NewContext());
                services.AddHostedService<ChatListenService>();
            })
            .Build();

        await host.StartAsync();
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await host.StopAsync();

        Assert.Contains(host.Services.GetServices<IHostedService>(), s => s is ChatListenService);
        Assert.Equal(0, h.Lock.Asked);
        Assert.Empty(h.Provider.ListenCalls);
        await h.DisposeAsync();
    }

    [Fact]
    public void TheHatchModule_RegistersTheListener_AndItsLock()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddHatchModule(configuration);

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(ChatListenService));
        Assert.Contains(services, d => d.ServiceType == typeof(IChatListenLock) && d.ImplementationType == typeof(PostgresChatListenLock));
    }

    // ---- joining every public channel ----

    private static readonly (string, string)[] BothJoined =
        [(FakeChatProvider.AcmeToken, "C1"), (FakeChatProvider.AcmeToken, "C2")];

    /// <summary>A workspace with two public channels to join.</summary>
    private static async Task<int> JoinableAsync(Harness h, bool on)
    {
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        Assert.True(h.Protector.TrySeal(
            FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace("fake", "TACME"), out var sealedToken));
        await h.UpdateAsync(acme, row =>
        {
            row.Token = sealedToken;
            row.JoinPublicChannels = on;
        });
        h.Provider.Channels[FakeChatProvider.AcmeToken] =
        [
            new ChatChannel("C1", "one", IsPrivate: false, IsMember: false),
            new ChatChannel("C2", "two", IsPrivate: false, IsMember: false),
        ];
        return acme;
    }

    /// <summary>One sweep of the two channels: the join, the pause, the join.</summary>
    private static async Task SweptAsync(Harness h, int joins, bool tick = false)
    {
        var pause = tick ? await h.TickForNextWaitAsync() : await h.NextWaitAsync();
        Assert.Equal(ChatListen.JoinPause, pause.Span);
        Assert.Equal(joins - 1, h.Provider.Joins.Count);

        pause.Release();
        await h.UntilAsync(() => h.Provider.Joins.Count == joins);
    }

    [Fact]
    public async Task AWorkspaceThatJoins_IsSweptOnceItsConnectionIsOpen_AndAgainAnHourOn()
    {
        await using var h = new Harness();
        var acme = await JoinableAsync(h, on: true);
        await h.OpenAsync(acme);

        await h.Service.TickAsync(default);
        await SweptAsync(h, joins: 2);
        Assert.Equal(BothJoined, h.Provider.Joins);

        h.Time.Advance(ChatListen.SweepInterval - TimeSpan.FromMinutes(1));
        await h.Service.TickAsync(default);
        Assert.Equal(2, h.Provider.Joins.Count);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await SweptAsync(h, joins: 4, tick: true);
    }

    [Fact]
    public async Task TurningItOn_SweepsAtTheNextTick_EvenInsideTheHour()
    {
        await using var h = new Harness();
        var acme = await JoinableAsync(h, on: false);
        await h.OpenAsync(acme);
        await h.Service.TickAsync(default);
        Assert.Empty(h.Provider.Joins);

        await h.UpdateAsync(acme, row => row.JoinPublicChannels = true);
        await h.Service.TickAsync(default);
        await SweptAsync(h, joins: 2);

        await h.UpdateAsync(acme, row => row.JoinPublicChannels = false);
        await h.Service.TickAsync(default);
        await h.UpdateAsync(acme, row => row.JoinPublicChannels = true);
        await SweptAsync(h, joins: 4, tick: true);
    }

    [Fact]
    public async Task AConnectionThatIsNotOpen_IsNotSwept()
    {
        await using var h = new Harness();
        await JoinableAsync(h, on: true);
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { CallOpened = false };

        await h.OpenAnyAsync();
        await h.Service.TickAsync(default);
        await h.Service.StopAsync(default);

        Assert.Empty(h.Provider.Joins);
    }

    [Fact]
    public async Task ASweepWaitingToJoinTheNext_StopsWithTheService()
    {
        await using var h = new Harness();
        var acme = await JoinableAsync(h, on: true);
        await h.OpenAsync(acme);
        await h.Service.TickAsync(default);
        await h.NextWaitAsync();

        await h.Service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Single(h.Provider.Joins);
    }

    [Fact]
    public async Task AChannelChange_GoesToTheChannelHandlers()
    {
        await using var h = new Harness();
        var acme = await h.AddAsync("TACME", FakeChatProvider.AcmeAppToken);
        var opened = new ChatChannelEvent(ChatChannelEventKind.Opened, "C9");
        h.Provider.Listens[FakeChatProvider.AcmeAppToken] = new ListenScript { ChannelEvents = [opened] };

        await h.OpenAsync(acme);
        await h.UntilAsync(() => !h.Changed.IsEmpty);

        Assert.Equal((acme, opened), Assert.Single(h.Changed));
    }

    /// <summary>One service on one in-memory database, with the lock, the provider and the handlers faked.</summary>
    internal sealed class Harness : IAsyncDisposable
    {
        private readonly DbContextOptions<HatchContext> options =
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        private readonly Channel<Wait> waits = Channel.CreateUnbounded<Wait>();
        private readonly ServiceProvider services;

        public Harness()
        {
            Protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));

            var collection = new ServiceCollection();
            collection.AddSingleton<IChatProvider>(Provider);
            collection.AddScoped(_ => NewContext());
            collection.AddScoped<ScopeMarker>();
            collection.AddScoped<IChatPressHandler>(sp => new RecordingHandler("first", this, sp.GetRequiredService<ScopeMarker>()));
            collection.AddScoped<IChatPressHandler>(sp => new RecordingHandler("second", this, sp.GetRequiredService<ScopeMarker>()));
            collection.AddScoped<IChatMentionHandler>(_ => new RecordingMentionHandler(this));
            collection.AddScoped<IChatMessageHandler>(_ => new RecordingMessageHandler(this));
            collection.AddScoped<IChatReactionHandler>(_ => new RecordingReactionHandler(this));
            collection.AddScoped<IChatChannelHandler>(_ => new RecordingChannelHandler(this));
            collection.AddScoped<IChatCommandHandler>(_ => new RecordingCommandHandler(this));
            collection.AddScoped<IChatLinkHandler>(_ => new RecordingLinkHandler(this));
            collection.AddSingleton(Protector);
            collection.AddSingleton<TimeProvider>(Time);
            collection.AddLogging();
            collection.AddScoped<ChatChannelJoiner>();
            services = collection.BuildServiceProvider();

            Service = new ChatListenService(
                services.GetRequiredService<IServiceScopeFactory>(), Lock, Protector,
                new ConfigurationBuilder().Build(), Time, Log)
            {
                Waiter = (span, ct) =>
                {
                    var wait = new Wait(span);
                    waits.Writer.TryWrite(wait);
                    return wait.Done.Task.WaitAsync(ct);
                },
            };
        }

        public FakeTimeProvider Time { get; } = new(Now);
        public FakeChatProvider Provider { get; } = new();
        public FakeListenLock Lock { get; } = new();
        public SecretProtector Protector { get; }
        public CapturingLog Log { get; } = new();
        public ChatListenService Service { get; }
        public System.Collections.Concurrent.ConcurrentQueue<Handled> Handled { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatMention Mention)> Mentioned { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatMessagePosted Message)> Messaged { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatReactionAdded Reaction)> Reacted { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatChannelEvent Channel)> Changed { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatCommand Command)> Commanded { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<(int Workspace, ChatLinkShared Link)> Linked { get; } = new();

        /// <summary>The handler named <c>first</c> or <c>second</c> that throws, when set.</summary>
        public string? ThrowOn { get; init; }

        /// <summary>The handler named <c>first</c> or <c>second</c> that never returns and never looks at its token, when set.</summary>
        public string? HangOn { get; init; }

        public HatchContext NewContext() => new(options);

        public async Task<int> AddAsync(string externalId, string? appToken, string? filingEmoji = null, string? typeEmoji = null)
        {
            await using var db = NewContext();
            var row = new EfHatchChatWorkspace
            {
                Provider = "fake", ExternalId = externalId, Name = externalId, Token = "sealed", FilingEmoji = filingEmoji, TypeEmoji = typeEmoji,
                CreatedAt = Now, UpdatedAt = Now,
            };
            db.ChatWorkspaces.Add(row);
            await db.SaveChangesAsync();
            if (appToken is not null) await SetTokenAsync(row.Id, appToken);
            return row.Id;
        }

        public async Task AddRoomAsync(int workspace, string channel, bool filesMessages)
        {
            await using var db = NewContext();
            db.ChatRooms.Add(new EfHatchChatRoom
            {
                WorkspaceId = workspace, ExternalId = channel, Name = channel, FilesMessages = filesMessages,
                CreatedAt = Now, UpdatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        public async Task SetFilesMessagesAsync(string channel, bool filesMessages)
        {
            await using var db = NewContext();
            (await db.ChatRooms.SingleAsync(r => r.ExternalId == channel)).FilesMessages = filesMessages;
            await db.SaveChangesAsync();
        }

        public async Task SetTokenAsync(int id, string? appToken)
        {
            if (appToken is null)
            {
                await SetSealedAsync(id, null);
                return;
            }

            await using var db = NewContext();
            var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == id);
            Assert.True(Protector.TrySeal(appToken, SecretStores.ChatWorkspaceAppToken(row.Provider, row.ExternalId), out var sealedToken));
            await SetSealedAsync(id, sealedToken);
        }

        public Task SetSealedAsync(int id, string? sealedToken) => UpdateAsync(id, row => row.AppToken = sealedToken);

        public async Task UpdateAsync(int id, Action<EfHatchChatWorkspace> change)
        {
            await using var db = NewContext();
            var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == id);
            change(row);
            await db.SaveChangesAsync();
        }

        public async Task RemoveAsync(int id)
        {
            await using var db = NewContext();
            db.ChatWorkspaces.Remove(await db.ChatWorkspaces.SingleAsync(w => w.Id == id));
            await db.SaveChangesAsync();
        }

        public async Task<EfHatchChatWorkspace> RowAsync(int id)
        {
            await using var db = NewContext();
            return await db.ChatWorkspaces.AsNoTracking().SingleAsync(w => w.Id == id);
        }

        /// <summary>A tick, then until every given workspace says it is listening.</summary>
        public async Task OpenAsync(params int[] workspaces)
        {
            await Service.TickAsync(default);
            await UntilAsync(async () =>
            {
                foreach (var id in workspaces)
                    if ((await RowAsync(id)).ListeningSince is null) return false;
                return true;
            });
        }

        public async Task OpenAnyAsync()
        {
            await Service.TickAsync(default);
            await UntilAsync(() => Provider.Listening > 0);
        }

        /// <summary>The next wait a connection makes, seen before it is released.</summary>
        public async Task<Wait> NextWaitAsync() =>
            await waits.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        /// <summary>Ticks until a connection makes its next wait: a tick while the last sweep's task is unfinished starts nothing.</summary>
        public async Task<Wait> TickForNextWaitAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                await Service.TickAsync(default);
                using var slice = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
                try
                {
                    return await waits.Reader.ReadAsync(slice.Token);
                }
                catch (OperationCanceledException) when (DateTime.UtcNow < deadline)
                {
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException("No sweep started.\n" + Log.Text());
                }
            }
        }

        public Task UntilAsync(Func<bool> condition) => UntilAsync(() => Task.FromResult(condition()));

        public async Task UntilAsync(Func<Task<bool>> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!await condition())
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition never came true.\n" + Log.Text());
                await Task.Delay(5);
            }
        }

        /// <summary>
        /// Moves the clock by <paramref name="step"/> until the condition holds: a
        /// timer is only created once the code under test gets to it, so one
        /// advance can come early, and the next does not hurt.
        /// </summary>
        public async Task AdvanceUntilAsync(Func<bool> condition, TimeSpan step)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition never came true.\n" + Log.Text());
                Time.Advance(step);
                await Task.Delay(10);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(default);
            await services.DisposeAsync();
        }
    }

    /// <summary>One wait a connection made: how long, and a way to let it end.</summary>
    internal sealed class Wait(TimeSpan span)
    {
        public TimeSpan Span { get; } = span;

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => Done.TrySetResult();
    }

    internal sealed record Handled(string Handler, int Workspace, ChatPress Press, Guid Scope);

    /// <summary>One per scope, so two handlers in one press share it and a second press does not.</summary>
    internal sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    internal sealed class RecordingMentionHandler(Harness h) : IChatMentionHandler
    {
        public Task HandleAsync(int workspaceId, ChatMention mention, CancellationToken ct)
        {
            h.Mentioned.Enqueue((workspaceId, mention));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingCommandHandler(Harness h) : IChatCommandHandler
    {
        public Task HandleAsync(int workspaceId, ChatCommand command, CancellationToken ct)
        {
            h.Commanded.Enqueue((workspaceId, command));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingLinkHandler(Harness h) : IChatLinkHandler
    {
        public Task HandleAsync(int workspaceId, ChatLinkShared linked, CancellationToken ct)
        {
            h.Linked.Enqueue((workspaceId, linked));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingMessageHandler(Harness h) : IChatMessageHandler
    {
        public Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
        {
            h.Messaged.Enqueue((workspaceId, message));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingReactionHandler(Harness h) : IChatReactionHandler
    {
        public Task HandleAsync(int workspaceId, ChatReactionAdded reaction, CancellationToken ct)
        {
            h.Reacted.Enqueue((workspaceId, reaction));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingChannelHandler(Harness h) : IChatChannelHandler
    {
        public Task HandleAsync(int workspaceId, ChatChannelEvent channel, CancellationToken ct)
        {
            h.Changed.Enqueue((workspaceId, channel));
            return Task.CompletedTask;
        }
    }

    internal sealed class RecordingHandler(string name, Harness h, ScopeMarker scope) : IChatPressHandler
    {
        public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
        {
            h.Handled.Enqueue(new Handled(name, workspaceId, press, scope.Id));

            if (h.ThrowOn == name) throw new InvalidOperationException("the handler failed");

            // The handler's own task, not the token, is what is waited on: a handler that does not heed its token.
            if (h.HangOn == name && press.MessageId != "second") await new TaskCompletionSource().Task;
        }
    }

    /// <summary>A lock with no database: one holder at a time, a hold that can be lost, and a count of who asked.</summary>
    internal sealed class FakeListenLock : IChatListenLock
    {
        public bool Available { get; set; } = true;
        public Exception? Throws { get; set; }
        public int Asked { get; private set; }
        public List<FakeHold> Holds { get; } = [];

        public Task<IChatListenHold?> TryAcquireAsync(CancellationToken ct)
        {
            Asked++;
            if (Throws is not null) throw Throws;
            if (!Available) return Task.FromResult<IChatListenHold?>(null);

            var hold = new FakeHold();
            Holds.Add(hold);
            return Task.FromResult<IChatListenHold?>(hold);
        }
    }

    /// <summary>A hold with no session behind it. It counts how often it is disposed, and its dispose can be held at a gate: a release that is slow, or never comes.</summary>
    internal sealed class FakeHold : IChatListenHold
    {
        private int disposeCalls;

        public bool Lost { get; set; }

        /// <summary>How many times the dispose was asked for. One, however often the service is stopped.</summary>
        public int DisposeCalls => Volatile.Read(ref disposeCalls);

        public bool Disposed => DisposeCalls > 0;

        /// <summary>When set, a dispose waits here before it returns.</summary>
        public TaskCompletionSource? DisposeGate { get; set; }

        public Task<bool> StillHeldAsync(CancellationToken ct) => Task.FromResult(!Lost);

        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref disposeCalls);
            if (DisposeGate is not null) await DisposeGate.Task;
        }
    }

    /// <summary>Every line logged to the service, with its level and any exception.</summary>
    internal sealed class CapturingLog : ILogger<ChatListenService>
    {
        private readonly List<(LogLevel Level, string Text)> lines = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (lines) lines.Add((logLevel, $"{formatter(state, exception)} {exception}"));
        }

        public bool Any(LogLevel level) => Count(level, "") > 0;

        public int Count(LogLevel level, string containing)
        {
            lock (lines) return lines.Count(l => l.Level == level && l.Text.Contains(containing));
        }

        public string Text()
        {
            lock (lines) return string.Join(Environment.NewLine, lines.Select(l => $"[{l.Level}] {l.Text}"));
        }
    }
}
