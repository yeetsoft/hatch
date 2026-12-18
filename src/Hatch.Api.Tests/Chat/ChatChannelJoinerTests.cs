using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Which channels the app joins for a workspace that asks for every public one, and which it leaves
/// alone. In memory, with <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatChannelJoinerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private const string Token = FakeChatProvider.AcmeToken;

    // ---- the sweep ----

    [Fact]
    public async Task ASweep_JoinsEachPublicChannelTheAppIsNotIn_AndNoOther_WithAPauseBetween()
    {
        var t = await NewAsync();
        t.Channels(
            Public("C1"), Public("C2", member: true), new ChatChannel("G3", "secret", IsPrivate: true, IsMember: false),
            new ChatChannel("C4", "old", IsPrivate: false, IsMember: false, IsArchived: true), Public("C5"), Public("C6"));
        await t.RemovedAsync("C5");

        await t.SweepAsync();

        Assert.Equal([(Token, "C1"), (Token, "C6")], t.Provider.Joins);
        // Between one join and the next, not before the first or after the last.
        Assert.Equal(1, t.Pauses);
        Assert.Empty(t.Provider.Sends);
        Assert.Empty(t.Provider.Posts);
    }

    [Fact]
    public async Task ASweep_OfAWorkspaceThatHasNotAsked_DoesNothing()
    {
        var t = await NewAsync(on: false);
        t.Channels(Public("C1"));

        await t.SweepAsync();

        Assert.Empty(t.Provider.Joins);
    }

    [Theory]
    [InlineData(ChatSendOutcome.Throttled)]
    [InlineData(ChatSendOutcome.Unreachable)]
    [InlineData(ChatSendOutcome.WorkspaceRefused)]
    public async Task AJoinThatFailsForEveryChannel_EndsTheSweep(ChatSendOutcome outcome)
    {
        var t = await NewAsync();
        t.Channels(Public("C1"), Public("C2"));
        t.Provider.JoinScript = _ => ChatSendResult.Failed(outcome, "no");

        await t.SweepAsync();

        Assert.Equal([(Token, "C1")], t.Provider.Joins);
    }

    [Fact]
    public async Task AChannelThatRefuses_IsPassedOver()
    {
        var t = await NewAsync();
        t.Channels(Public("C1"), Public("C2"));
        t.Provider.JoinScript = id => id == "C1" ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no") : ChatSendResult.Sent(null);

        await t.SweepAsync();

        Assert.Equal([(Token, "C1"), (Token, "C2")], t.Provider.Joins);
    }

    [Fact]
    public async Task TurningItOff_StopsASweepThatIsRunning()
    {
        var t = await NewAsync();
        t.Channels(Public("C1"), Public("C2"), Public("C3"));

        await t.SweepAsync(() => t.SetAsync(on: false));

        Assert.Equal([(Token, "C1")], t.Provider.Joins);
    }

    [Fact]
    public async Task ARemovalThatArrivesDuringASweep_IsHeeded()
    {
        var t = await NewAsync();
        t.Channels(Public("C1"), Public("C2"));

        await t.SweepAsync(beforeFirstJoin: () => t.RemovedAsync("C2"));

        Assert.Equal([(Token, "C1")], t.Provider.Joins);
    }

    // ---- one channel at a time ----

    [Fact]
    public async Task AChannelOpened_IsJoined()
    {
        var t = await NewAsync();

        await t.HandleAsync(ChatChannelEventKind.Opened, "C9");

        Assert.Equal([(Token, "C9")], t.Provider.Joins);
    }

    [Fact]
    public async Task AChannelOpened_IsLeftAlone_WhereTheSettingIsOff_OrTheAppWasRemoved()
    {
        var off = await NewAsync(on: false);
        await off.HandleAsync(ChatChannelEventKind.Opened, "C9");
        Assert.Empty(off.Provider.Joins);

        var removed = await NewAsync();
        await removed.RemovedAsync("C9");
        await removed.HandleAsync(ChatChannelEventKind.Opened, "C9");
        Assert.Empty(removed.Provider.Joins);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemoval_IsRememberedOnce_WhetherOrNotTheSettingIsOn(bool on)
    {
        var t = await NewAsync(on);
        t.Channels(Public("C1"));

        // Slack can say one removal two ways.
        await t.HandleAsync(ChatChannelEventKind.AppRemoved, "C1");
        await t.HandleAsync(ChatChannelEventKind.AppRemoved, "C1");

        var row = Assert.Single(await t.LeftAsync());
        Assert.Equal(("C1", Now), (row.ChannelId, row.RemovedAt));
        Assert.Empty(t.Provider.Joins);
    }

    [Fact]
    public async Task ALeaveOfAnArchivedChannel_IsNotRemembered()
    {
        var t = await NewAsync();
        t.Channels(new ChatChannel("C1", "done", IsPrivate: false, IsMember: false, IsArchived: true));

        await t.HandleAsync(ChatChannelEventKind.AppRemoved, "C1");

        Assert.Empty(await t.LeftAsync());
    }

    [Fact]
    public async Task InvitingTheAppBack_ForgetsTheRemoval()
    {
        var t = await NewAsync();
        await t.RemovedAsync("C1");
        await t.RemovedAsync("C2");

        await t.HandleAsync(ChatChannelEventKind.AppAdded, "C1");
        await t.HandleAsync(ChatChannelEventKind.AppAdded, "C3");

        Assert.Equal(["C2"], (await t.LeftAsync()).Select(l => l.ChannelId));
    }

    [Fact]
    public async Task AnEventForAWorkspaceThatIsGone_DoesNothing()
    {
        var t = await NewAsync();

        foreach (var kind in Enum.GetValues<ChatChannelEventKind>())
            await t.Joiner.HandleAsync(404, new ChatChannelEvent(kind, "C1"), default);

        Assert.Empty(t.Provider.Joins);
        Assert.Empty(await t.LeftAsync());
    }

    private static ChatChannel Public(string id, bool member = false) => new(id, id.ToLowerInvariant(), IsPrivate: false, IsMember: member);

    private static async Task<Theatre> NewAsync(bool on = true)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        Assert.True(protector.TrySeal(Token, SecretStores.ChatWorkspace("fake", "TACME"), out var sealedToken));

        var db = new HatchContext(options);
        var row = new EfHatchChatWorkspace
        {
            Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = sealedToken, JoinPublicChannels = on,
            CreatedAt = Now, UpdatedAt = Now,
        };
        db.ChatWorkspaces.Add(row);
        await db.SaveChangesAsync();

        var provider = new FakeChatProvider();
        return new Theatre
        {
            Options = options,
            Db = db,
            Provider = provider,
            Workspace = row.Id,
            Joiner = new ChatChannelJoiner(db, provider, protector, new FakeTimeProvider(Now), NullLogger<ChatChannelJoiner>.Instance),
        };
    }

    private sealed class Theatre
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeChatProvider Provider { get; init; }
        public required ChatChannelJoiner Joiner { get; init; }
        public required int Workspace { get; init; }

        public int Pauses { get; private set; }

        public void Channels(params ChatChannel[] channels) => Provider.Channels[Token] = [.. channels];

        /// <summary>A sweep, with something done at each pause, or as the first join is asked for.</summary>
        public Task SweepAsync(Func<Task>? atPause = null, Func<Task>? beforeFirstJoin = null)
        {
            if (beforeFirstJoin is not null)
                Provider.JoinScript = _ =>
                {
                    Provider.JoinScript = null;
                    beforeFirstJoin().GetAwaiter().GetResult();
                    return ChatSendResult.Sent(null);
                };

            return Joiner.SweepAsync(
                Workspace,
                async _ =>
                {
                    Pauses++;
                    if (atPause is not null) await atPause();
                },
                default);
        }

        public Task HandleAsync(ChatChannelEventKind kind, string channelId) =>
            Joiner.HandleAsync(Workspace, new ChatChannelEvent(kind, channelId), default);

        public async Task SetAsync(bool on)
        {
            await using var other = new HatchContext(Options);
            (await other.ChatWorkspaces.SingleAsync()).JoinPublicChannels = on;
            await other.SaveChangesAsync();
        }

        public async Task RemovedAsync(string channelId)
        {
            await using var other = new HatchContext(Options);
            other.ChatLeftChannels.Add(new EfHatchChatLeftChannel { WorkspaceId = Workspace, ChannelId = channelId, RemovedAt = Now });
            await other.SaveChangesAsync();
        }

        public Task<List<EfHatchChatLeftChannel>> LeftAsync() => Db.ChatLeftChannels.AsNoTracking().ToListAsync();
    }
}
