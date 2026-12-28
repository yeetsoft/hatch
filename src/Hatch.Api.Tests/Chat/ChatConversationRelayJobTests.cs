using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A conversation with a chat thread is answered in it: one message edited as the answer grows, more
/// where it is long, then what the turn changed and why nothing is coming. In memory, with
/// <see cref="FakeChatProvider"/>; the rows are made by hand and nothing calls Slack.
/// </summary>
public class ChatConversationRelayJobTests
{
    private const string Origin = "https://hatch.example";

    // ---- one message, edited ----

    [Fact]
    public async Task AnAnswer_IsPostedOnce_ThenEdited()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Hello");
        await w.TickAsync();

        await w.TextAsync(turn, " there");
        await w.TickAsync();

        var post = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal((World.Channel, World.Thread), (post.ChannelId, post.ThreadId));
        Assert.Equal("Hello", Said(post.Content));
        var edit = Assert.Single(w.Edits);
        Assert.Equal(("ts-thread-1", "Hello there"), (edit.MessageId, Said(edit.Content)));
    }

    [Fact]
    public async Task NothingIsEdited_InsideFiveSeconds_NorWhereNothingChanged()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Hello");
        await w.TickAsync();

        await w.TextAsync(turn, " there");
        await w.TickAsync(TimeSpan.FromSeconds(4));
        Assert.Empty(w.Edits);

        await w.TickAsync(TimeSpan.FromSeconds(1));
        await w.TickAsync();
        await w.TickAsync();

        Assert.Single(w.Edits);
    }

    [Fact]
    public async Task ALongAnswer_CarriesOnInMoreMessages_AndAFullOneIsNotEditedAgain()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        // Fourteen paragraphs of five hundred characters, the blank line between them counted.
        var paragraphs = Enumerable.Range(0, 14).Select(i => new string((char)('a' + i), 498)).ToList();
        var whole = string.Join("\n\n", paragraphs);

        await w.TextAsync(turn, whole[..2600]);
        await w.TickAsync();
        Assert.Equal(2, w.Provider.ThreadPosts.Count);

        await w.TextAsync(turn, whole[2600..5200]);
        await w.TickAsync();
        Assert.Equal(3, w.Provider.ThreadPosts.Count);
        // Both are full by now.
        int EditsOf(string id) => w.Edits.Count(e => e.MessageId == id);
        var (firstEdits, secondEdits) = (EditsOf("ts-thread-1"), EditsOf("ts-thread-2"));

        await w.TextAsync(turn, whole[5200..]);
        await w.TickAsync();
        await w.EndAsync(turn);
        await w.TickAsync();

        Assert.Equal(3, w.Provider.ThreadPosts.Count);
        Assert.Equal((firstEdits, secondEdits), (EditsOf("ts-thread-1"), EditsOf("ts-thread-2")));
        var shown = w.Messages().Select(c => c.Body!).ToList();
        Assert.Equal(whole.Replace("\n", ""), string.Concat(shown).Replace("\n", ""));
        Assert.All(shown, body => Assert.True(body.Length <= ChatConversationRelayJob.MaxChunkLength));
    }

    [Theory]
    [InlineData("aaaa bbbb cccc", 10, "aaaa bbbb|cccc")]
    [InlineData("aaaaaa\n\nbb cc dd", 12, "aaaaaa|bb cc dd")]
    [InlineData("aaaaaaaaaaaa", 5, "aaaaa|aaaaa|aa")]
    [InlineData("<<<<", 8, "<<|<<")]
    public void TheSplit_IsAtABreakWhereThereIsOne_AndCountsWhatEscapingAdds(string text, int max, string parts) =>
        Assert.Equal(parts.Split('|'), ChatConversationRelayJob.Split(text, max));

    [Fact]
    public async Task Fragments_JoinAsOnThePage_WithAParagraphOnlyWhereSomethingWasDone()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "I will lo");
        await w.TextAsync(turn, "ok.\n");
        await w.ActivityAsync(turn, "Reading the board");
        await w.TextAsync(turn, "Done.");

        await w.TickAsync();

        Assert.Equal("I will look.\n\nDone.\n_Reading the board_", Slack(w.Provider.ThreadPosts[0].Content));
    }

    [Fact]
    public async Task TheNewestActivity_ShowsWhileTheTurnIsOpen_AndGoesWhenItEnds()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.ActivityAsync(turn, "Reading HA-1");
        await w.TickAsync();
        await w.ActivityAsync(turn, "Filing a task");
        await w.TickAsync();
        await w.TextAsync(turn, "Filed it.");
        await w.EndAsync(turn);
        await w.TickAsync();

        Assert.Equal("_Reading HA-1_", Slack(w.Provider.ThreadPosts[0].Content));
        Assert.Equal("_Filing a task_", Slack(w.Edits[0].Content));
        Assert.DoesNotContain("Filing a task", Slack(w.Messages()[0]));
        Assert.StartsWith("Filed it.\n", Slack(w.Messages()[0]));
    }

    [Fact]
    public async Task AThreadWithNoConversationYet_IsLeftAlone_WhateverTheTurnsOfOthers()
    {
        var w = await World.NewAsync();
        var waiting = new EfHatchChatConversation
        {
            WorkspaceId = w.Workspace, ChannelId = World.Channel, ThreadId = "2.0", MemberId = "U1",
            CreatedAt = w.Time.GetUtcNow(), PendingText = "hello", PendingSince = w.Time.GetUtcNow(),
        };
        w.Db.ChatConversations.Add(waiting);
        await w.Db.SaveChangesAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Hello");

        await w.TickAsync();

        // The thread that has a conversation is answered; the one that has none gets nothing, and the tick does not fail.
        var post = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(World.Thread, post.ThreadId);
        Assert.Empty(await w.Db.ChatConversationAnswers.AsNoTracking().Where(a => a.ChatConversationId == waiting.Id).ToListAsync());
    }

    // ---- the end of an answer ----

    [Fact]
    public async Task TheFooter_EndsTheFirstAnswerOnly()
    {
        var w = await World.NewAsync();
        var first = await w.SlackTurnAsync();
        await w.TextAsync(first, "One");
        await w.EndAsync(first);
        await w.TickAsync();

        var second = await w.SlackTurnAsync();
        await w.TextAsync(second, "Two");
        await w.EndAsync(second);
        await w.TickAsync();

        var messages = w.Messages();
        Assert.Equal(
            $"One\n_{ChatConversationRelayJob.CarryOn}_\n<{Origin}/assistant/{w.ConversationId}|Open in Hatch>",
            Slack(messages[0]));
        Assert.Equal("Two", Slack(messages[1]));
    }

    [Fact]
    public async Task WithNoPublicAddress_ThereIsNoLink()
    {
        var w = await World.NewAsync(origin: null);
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "One");
        await w.EndAsync(turn);

        await w.TickAsync();

        Assert.Equal($"One\n_{ChatConversationRelayJob.CarryOn}_", Slack(w.Messages()[0]));
    }

    [Fact]
    public async Task AReceipt_IsDrawnForEachChange_AndNotForAProjectTheWorkspaceDoesNotHave()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        var mine = await w.IssueAsync(w.Ha, 1, "task", "Mine");
        var other = await w.IssueAsync(await w.ProjectAsync("SEC"), 1, "bug", "Secret");
        await w.EventAsync(mine, EfHatchIssueEvent.Created);
        await w.EventAsync(other, EfHatchIssueEvent.Created);
        await w.EventAsync(mine, EfHatchIssueEvent.StatusChanged);
        await w.TextAsync(turn, "Done.");
        await w.EndAsync(turn);

        await w.TickAsync();

        var text = Slack(w.Messages()[0]);
        Assert.StartsWith(
            $"Done.\nfiled 🔧 task <{Origin}/issues/HA-1|HA-1> Mine\nmoved 🔧 task <{Origin}/issues/HA-1|HA-1> Mine\n", text);
        Assert.DoesNotContain("SEC-1", text);
        Assert.DoesNotContain("Secret", text);
    }

    [Fact]
    public async Task AtMostTenReceipts_AndOnesTooLongForTheLastMessage_GoInOneMore()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        for (var n = 1; n <= 11; n++)
            await w.EventAsync(await w.IssueAsync(w.Ha, n, "task", new string('t', 200)), EfHatchIssueEvent.Created);
        await w.TextAsync(turn, new string('a', 2400));
        await w.EndAsync(turn);

        await w.TickAsync();

        var messages = w.Messages();
        Assert.Equal(2, messages.Count);
        Assert.Equal(new string('a', 2400), Slack(messages[0]));
        Assert.Contains("HA-10>", Slack(messages[1]));
        Assert.DoesNotContain("HA-11>", Slack(messages[1]));
        Assert.EndsWith("Open in Hatch>", Slack(messages[1]));
    }

    [Theory]
    [InlineData(EfHatchConversationEvent.Error, "It broke\nand a trace", "It broke")]
    [InlineData(EfHatchConversationEvent.Stopped, "stopped", "stopped")]
    [InlineData(EfHatchConversationEvent.Cut, "the runner stopped answering", "the runner stopped answering")]
    public async Task ATurnThatDidNotFinish_EndsWithItsOwnLine(string kind, string body, string line)
    {
        var w = await World.NewAsync(origin: null);
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Half");
        await w.LineAsync(turn, kind, body);
        await w.EndAsync(turn, EfHatchConversationTurn.Failed);

        await w.TickAsync();

        Assert.Equal($"Half\n_{line}_\n_{ChatConversationRelayJob.CarryOn}_", Slack(w.Messages()[0]));
    }

    [Fact]
    public async Task ALineWrittenJustAfterTheTurnEnded_IsStillShown_ThenTheAnswerIsClosed()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Half");
        await w.EndAsync(turn, EfHatchConversationTurn.Failed);
        await w.TickAsync(TimeSpan.Zero);
        Assert.False((await w.AnswerAsync(turn)).Closed);

        await w.LineAsync(turn, EfHatchConversationEvent.Error, "It broke");
        await w.TickAsync();

        Assert.Contains("_It broke_", Slack(w.Messages()[0]));
        Assert.True((await w.AnswerAsync(turn)).Closed);
    }

    // ---- what went wrong with the service ----

    [Fact]
    public async Task AThrottle_StopsTheWorkspaceForTheTick()
    {
        var w = await World.NewAsync();
        await w.TextAsync(await w.SlackTurnAsync(), "One");
        await w.TextAsync(await w.SlackTurnAsync(await w.ThreadAsync("2.0")), "Two");
        w.Provider.ThreadScript = _ => ChatSendResult.Throttled(null, "slow down");

        await w.TickAsync();
        Assert.Single(w.Provider.ThreadPosts);

        w.Provider.ThreadScript = null;
        await w.TickAsync();
        Assert.Equal(3, w.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task ARefusedThread_IsClosed_AndNotAskedAgain()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "One");
        w.Provider.ThreadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no such channel");

        await w.TickAsync();
        await w.TextAsync(turn, " more");
        await w.TickAsync();

        Assert.Single(w.Provider.ThreadPosts);
        Assert.True((await w.AnswerAsync(turn)).Closed);
    }

    [Fact]
    public async Task AWorkspaceOnHold_IsLeft_AndAnsweredAfter()
    {
        var w = await World.NewAsync();
        await w.TextAsync(await w.SlackTurnAsync(), "One");
        var workspace = await w.Db.ChatWorkspaces.SingleAsync();
        workspace.HoldUntil = w.Time.GetUtcNow().AddMinutes(10);
        await w.Db.SaveChangesAsync();

        await w.TickAsync();
        Assert.Empty(w.Provider.ThreadPosts);

        await w.TickAsync(TimeSpan.FromMinutes(11));
        Assert.Single(w.Provider.ThreadPosts);
    }

    // ---- where a message came from ----

    [Fact]
    public async Task APageSentTurn_QuotesItsPromptOnce_BeforeTheAnswer()
    {
        var w = await World.NewAsync();
        var turn = await w.PageTurnAsync("What is <next>?\nand after");
        await w.TickAsync();
        await w.TextAsync(turn, "HA-1.");
        await w.TickAsync();
        await w.EndAsync(turn);
        await w.TickAsync();

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal("&gt; What is &lt;next&gt;? and after", Slack(w.Provider.ThreadPosts[0].Content));
        Assert.DoesNotContain(w.Edits, e => e.MessageId == "ts-thread-1");
        Assert.StartsWith("HA-1.", Slack(w.Messages()[1]));
    }

    [Fact]
    public async Task AChatSentTurn_IsNeverQuoted_HoweverLateTheTick()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync(said: "Hello?");
        await w.TextAsync(turn, "Hi.");

        await w.TickAsync(TimeSpan.FromHours(1));

        Assert.Equal("Hi.", Said(Assert.Single(w.Provider.ThreadPosts).Content));
        Assert.Equal("m-1", (await w.AnswerAsync(turn)).SourceMessageId);
    }

    [Fact]
    public async Task AWaitingRow_IsNotTakenByATurnSentBeforeIt_NorLongAfterIt()
    {
        var w = await World.NewAsync();
        await w.WaitingRowAsync();
        w.Time.Advance(TimeSpan.FromMinutes(2));
        var late = await w.PageTurnAsync("late");
        await w.EndAsync(late);
        var earlier = await w.PageTurnAsync("earlier");
        w.Time.Advance(TimeSpan.FromSeconds(1));
        await w.WaitingRowAsync();

        await w.TickAsync();

        Assert.Null((await w.AnswerAsync(late)).SourceMessageId);
        Assert.Null((await w.AnswerAsync(earlier)).SourceMessageId);
        Assert.Equal(2, await w.Db.ChatConversationAnswers.CountAsync(a => a.TurnId == null));
    }

    // ---- why nothing is coming ----

    [Fact]
    public async Task AQueuedTurnOnARunnerThatIsNotRunning_SaysSo_InItalics()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync(state: EfHatchConversationTurn.Queued);

        await w.TickAsync(beat: false, after: TimeSpan.FromHours(1));

        Assert.Equal("_Nimbus offers no conversations._", Slack(Assert.Single(w.Provider.ThreadPosts).Content));
        Assert.False((await w.AnswerAsync(turn)).Closed);
    }

    [Fact]
    public async Task ARunnerThatWentQuietMidAnswer_IsSaidToBeCutOff()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.TextAsync(turn, "Half");

        await w.TickAsync(beat: false, after: TimeSpan.FromHours(1));

        Assert.Equal(
            "Half\n_The answer was cut off. Nimbus stopped answering 1 hour ago. It carries on when Nimbus is back._",
            Slack(w.Provider.ThreadPosts[0].Content));
    }

    [Fact]
    public async Task AFailedTurnWithNothingSaid_EndsWithTheNotice()
    {
        var w = await World.NewAsync(origin: null);
        var turn = await w.SlackTurnAsync();
        await w.SessionAsync(s => s.ExhaustedUntil = w.Time.GetUtcNow().AddHours(1));
        await w.LineAsync(turn, EfHatchConversationEvent.Error, "exit 1");
        await w.EndAsync(turn, EfHatchConversationTurn.Failed);

        await w.TickAsync();

        var text = Slack(w.Messages()[0]);
        Assert.StartsWith("_Nimbus is out of usage until ", text);
        Assert.DoesNotContain("exit 1", text);
    }

    [Fact]
    public async Task APausedRunnerThatIsAnswering_ShowsWhatItIsDoing()
    {
        var w = await World.NewAsync();
        var turn = await w.SlackTurnAsync();
        await w.SessionAsync(s => s.State = RunnerStates.Paused);
        await w.TickAsync();
        Assert.Equal("_Nimbus is paused, and still answers here._", Slack(w.Provider.ThreadPosts[0].Content));

        await w.ActivityAsync(turn, "Reading HA-1");
        await w.TickAsync();

        Assert.Equal("_Reading HA-1_", Slack(w.Messages()[0]));
    }

    private static ConversationRunnerView View(
        string state = "idle", bool live = true, bool paused = false, DateTimeOffset? exhausted = null,
        string? agentDown = null, bool revoked = false, string? why = null) =>
        new("Nimbus", state, "box", null, null, why, null, live, paused, exhausted, agentDown, revoked, Guid.Empty);

    private static readonly DateTimeOffset Noon = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static string? Notice(ConversationRunnerView view, bool cutOff = false) =>
        AssistantNoticeWords.For(view, cutOff, Noon, TimeZoneInfo.Utc);

    [Fact]
    public void EachNotice_IsThePagesSentence_InThePagesOrder()
    {
        Assert.Null(Notice(View()));
        Assert.Equal(
            "Nimbus’s key is revoked. It cannot answer, and this conversation stays as it is.",
            Notice(View(state: "off", revoked: true, live: false), cutOff: true));
        Assert.Equal(
            "Nimbus offers no conversations. switched off on the Runners page",
            Notice(View(state: "off", why: "switched off on the Runners page", exhausted: Noon.AddHours(1))));
        Assert.Equal(
            "Nimbus is out of usage until 2:00pm. Its account has none left, so it cannot answer.",
            Notice(View(exhausted: Noon.AddHours(2), agentDown: RunnerAgentDownKinds.SignedOut)));
        Assert.Equal(
            "Nimbus cannot answer. Its agent is signed out.",
            Notice(View(agentDown: RunnerAgentDownKinds.SignedOut), cutOff: true));
        Assert.Equal("Nimbus cannot answer. Its agent will not start.", Notice(View(agentDown: RunnerAgentDownKinds.NotStarting)));
        Assert.Equal(
            "The answer was cut off. Nimbus stopped answering. It carries on when Nimbus is back.",
            Notice(View(state: "off", live: false), cutOff: true));
        Assert.Equal("Nimbus offers no conversations.", Notice(View(state: "off", live: false, paused: true)));
        Assert.Equal("Nimbus is paused, and still answers here.", Notice(View(paused: true)));
    }

    [Theory]
    [InlineData(1, "1:00pm")]
    [InlineData(25, "Saturday at 1:00pm")]
    [InlineData(24 * 8 + 1, "Dec 26 at 1:00pm")]
    public void AUsageLimitsEnd_IsToldAsThePageTellsIt(int hours, string words) =>
        Assert.Equal(words, AssistantNoticeWords.ResetClockWords(Noon.AddHours(hours), Noon, TimeZoneInfo.Utc));

    // ---- the harness ----

    private static string Slack(ChatMessageContent content) => SlackChatProvider.Format(content);

    private static string Said(ChatMessageContent content) => content.Body ?? "";

    private sealed class World
    {
        public const string Channel = "C1";
        public const string Thread = "1.0";

        private readonly IOptions<AuthOptions> auth = Options.Create(new AuthOptions { Enabled = false });
        private Theatre theatre = null!;
        private AuthService keys = null!;
        private Runners runners = null!;
        private ChatLinks links = null!;
        private long threadRow;
        private Guid keyId;
        private int sources;
        private readonly Dictionary<long, Guid> conversations = [];

        public HatchContext Db => theatre.Db;
        public FakeChatProvider Provider => theatre.Provider;
        public Microsoft.Extensions.Time.Testing.FakeTimeProvider Time => theatre.Time;
        public int Ha => theatre.Ha;
        public int Workspace => theatre.Workspace;
        public Guid ConversationId => conversations[threadRow];
        public List<SendCall> Edits => [.. Provider.Sends.Where(s => s.Kind == "update")];

        public static async Task<World> NewAsync(string? origin = Origin)
        {
            var w = new World { theatre = await ChatMentionFilerTests.NewAsync(secondProject: true) };
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            w.keys = new AuthService(coreDb, w.auth, w.Time, NullLogger<AuthService>.Instance);
            w.runners = new Runners(Options.Create(new HatchOptions()), w.auth, new StubHatchRevision());
            w.links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = origin ?? "" }));
            w.keyId = (await w.keys.CreateApiKeyAsync("Nimbus", null, default))!.Key.Id;
            w.Db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = w.keyId, Kind = "loop", State = "running", StartedAt = w.Time.GetUtcNow(),
                LastSeenAt = w.Time.GetUtcNow(), Conversations = true, Where = "box",
            });
            await w.Db.SaveChangesAsync();
            w.threadRow = await w.ThreadAsync(Thread);
            return w;
        }

        public async Task<long> ThreadAsync(string threadId)
        {
            var conversation = new EfHatchConversation
            {
                Id = Guid.NewGuid(), ApiKeyId = keyId, Machine = "box", CreatedAt = Time.GetUtcNow(), UpdatedAt = Time.GetUtcNow(),
            };
            var thread = new EfHatchChatConversation
            {
                WorkspaceId = theatre.Workspace, ChannelId = Channel, ThreadId = threadId, MemberId = "U1",
                ConversationId = conversation.Id, CreatedAt = Time.GetUtcNow(),
            };
            Db.AddRange(conversation, thread);
            await Db.SaveChangesAsync();
            conversations[thread.Id] = conversation.Id;
            return thread.Id;
        }

        /// <summary>A row as the handler of a chat message makes it, before the turn.</summary>
        public async Task WaitingRowAsync(long? thread = null)
        {
            Db.ChatConversationAnswers.Add(new EfHatchChatConversationAnswer
            {
                ChatConversationId = thread ?? threadRow, SourceMessageId = $"m-{++sources}", CreatedAt = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
        }

        public async Task<Guid> SlackTurnAsync(
            long? thread = null, string said = "go", string state = EfHatchConversationTurn.Claimed)
        {
            await WaitingRowAsync(thread);
            return await PageTurnAsync(said, thread, state);
        }

        public async Task<Guid> PageTurnAsync(
            string said, long? thread = null, string state = EfHatchConversationTurn.Claimed)
        {
            Time.Advance(TimeSpan.FromMilliseconds(1));
            var turn = new EfHatchConversationTurn
            {
                Id = Guid.NewGuid(), ConversationId = conversations[thread ?? threadRow], Prompt = said, State = state,
                CreatedAt = Time.GetUtcNow(), ClaimedAt = state == EfHatchConversationTurn.Claimed ? Time.GetUtcNow() : null,
            };
            Db.ConversationTurns.Add(turn);
            await Db.SaveChangesAsync();
            await LineAsync(turn.Id, EfHatchConversationEvent.User, said);
            return turn.Id;
        }

        public async Task LineAsync(Guid turn, string kind, string body)
        {
            var conversation = (await Db.ConversationTurns.AsNoTracking().SingleAsync(t => t.Id == turn)).ConversationId;
            Db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = conversation, TurnId = turn, Kind = kind, Body = body, At = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
        }

        public Task TextAsync(Guid turn, string body) => LineAsync(turn, EfHatchConversationEvent.Text, body);

        public Task ActivityAsync(Guid turn, string body) => LineAsync(turn, EfHatchConversationEvent.Activity, body);

        public async Task EndAsync(Guid turn, string outcome = EfHatchConversationTurn.Done)
        {
            Time.Advance(TimeSpan.FromMilliseconds(1));
            var row = await Db.ConversationTurns.SingleAsync(t => t.Id == turn);
            (row.State, row.Outcome, row.EndedAt) = (EfHatchConversationTurn.Ended, outcome, Time.GetUtcNow());
            await Db.SaveChangesAsync();
        }

        public async Task SessionAsync(Action<EfHatchRunnerSession> set)
        {
            set(await Db.RunnerSessions.SingleAsync());
            await Db.SaveChangesAsync();
        }

        /// <summary>One tick, five seconds on unless said, with the runner still heard from unless said.</summary>
        public async Task TickAsync(TimeSpan? after = null, bool beat = true)
        {
            Time.Advance(after ?? ChatDelivery.Interval);
            if (beat) await SessionAsync(s => s.LastSeenAt = Time.GetUtcNow());

            var sessions = new RunnerSessions(runners);
            var claims = TestClaims.With();
            var service = new ConversationService(Db, auth, keys, sessions, Time, runners, claims);
            await new ChatConversationRelayJob(
                Db, theatre.Filer, Provider, links, service, runners, claims, new StubSiteSettings(timeZone: "UTC"), Time,
                new ChatTakeoverRelay(
                    Db, Provider, links, service, runners, claims, new RunnerTakeovers(Db, sessions, Time), Time,
                    NullLogger<ChatTakeoverRelay>.Instance),
                NullLogger<ChatConversationRelayJob>.Instance).RunAsync(default);
        }

        /// <summary>What each thread message says now, in the order they were posted.</summary>
        public List<ChatMessageContent> Messages() =>
            Provider.ThreadPosts
                .Select((p, i) => Edits.LastOrDefault(e => e.MessageId == $"ts-thread-{i + 1}")?.Content ?? p.Content)
                .ToList();

        public Task<EfHatchChatConversationAnswer> AnswerAsync(Guid turn) =>
            Db.ChatConversationAnswers.AsNoTracking().SingleAsync(a => a.TurnId == turn);

        public Task<int> ProjectAsync(string key) => new ChatOutboxSeed(Db, Time.GetUtcNow()).ProjectAsync(key);

        public async Task<long> IssueAsync(int project, int number, string type, string title)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project, Number = number, Type = type, Title = title, Description = "", StatusId = theatre.Backlog,
                Rank = number, CreatedBy = "Nimbus", CreatedAt = Time.GetUtcNow(), UpdatedAt = Time.GetUtcNow(),
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue.Id;
        }

        /// <summary>A change the board stamped with the first thread's conversation, now.</summary>
        public async Task EventAsync(long issue, string kind)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue, Actor = "Nimbus", Kind = kind, At = Time.GetUtcNow(), ConversationId = ConversationId,
            });
            await Db.SaveChangesAsync();
        }
    }
}
