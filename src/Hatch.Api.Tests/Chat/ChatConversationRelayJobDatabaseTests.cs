using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of the thread relay the database owns: its queries on a real provider, the index that takes
/// a repeated chat message once, and what goes with a conversation. Skips without a Postgres; run it
/// with <c>make test-api-db</c>.
/// </summary>
public class ChatConversationRelayJobDatabaseTests
{
    private static readonly DateTimeOffset Now = ChatOutboxTests.Now;

    [SkippableFact]
    public async Task ATurnIsAnswered_OneChatMessageIsOneRow_AndTheRowsGoWithTheConversation()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options;
        await using var db = new HatchContext(options);

        var seed = new ChatOutboxSeed(db, Now);
        var project = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", project);
        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;

        var conversation = new EfHatchConversation { Id = Guid.NewGuid(), ApiKeyId = Guid.NewGuid(), CreatedAt = Now, UpdatedAt = Now };
        var thread = new EfHatchChatConversation
        {
            WorkspaceId = workspace, ChannelId = "C1", ThreadId = "1.0", MemberId = "U1", ConversationId = conversation.Id, CreatedAt = Now,
        };
        var status = new EfHatchStatus { Name = "Backlog", SortOrder = 10 };
        db.AddRange(conversation, thread, status);
        await db.SaveChangesAsync();

        var issue = new EfHatchIssue
        {
            ProjectId = project, Number = 1, Type = "bug", Title = "The page will not load", Description = "",
            StatusId = status.Id, Rank = 1, CreatedBy = "Ada", CreatedAt = Now, UpdatedAt = Now,
        };
        var turn = new EfHatchConversationTurn
        {
            Id = Guid.NewGuid(), ConversationId = conversation.Id, Prompt = "go", State = EfHatchConversationTurn.Ended,
            Outcome = EfHatchConversationTurn.Done, CreatedAt = Now, EndedAt = Now.AddSeconds(2),
        };
        db.AddRange(issue, turn);
        await db.SaveChangesAsync();
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id, Actor = "Nimbus", Kind = EfHatchIssueEvent.Created, At = Now.AddSeconds(1), ConversationId = conversation.Id,
        });
        foreach (var (kind, body) in new[] { (EfHatchConversationEvent.User, "go"), (EfHatchConversationEvent.Text, "Filed.") })
            db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = conversation.Id, TurnId = turn.Id, Kind = kind, Body = body, At = Now,
            });
        await db.SaveChangesAsync();

        var auth = Options.Create(new AuthOptions { Enabled = false });
        var time = new FakeTimeProvider(Now.AddMinutes(1));
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, auth, time, NullLogger<AuthService>.Instance);
        var runners = new Runners(Options.Create(new HatchOptions()), auth, new StubHatchRevision());
        var claims = TestClaims.With();
        var provider = new FakeChatProvider();
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var filer = new ChatMentionFiler(
            db, provider, protector, RosterSeed.For(db, RosterSeed.NewAppDb()), links, new RankService(db), time,
            NullLogger<ChatMentionFiler>.Instance);
        var job = new ChatConversationRelayJob(
            db, filer, provider, links, new ConversationService(db, auth, keys, new RunnerSessions(runners), time, runners, claims),
            runners, claims, new StubSiteSettings(), time,
            new ChatTakeoverRelay(
                db, provider, links, new ConversationService(db, auth, keys, new RunnerSessions(runners), time, runners, claims), runners, claims,
                new RunnerTakeovers(db, new RunnerSessions(runners), time), time, NullLogger<ChatTakeoverRelay>.Instance),
            NullLogger<ChatConversationRelayJob>.Instance);

        await job.RunAsync(default);
        time.Advance(ChatDelivery.Interval);
        await job.RunAsync(default);

        // Page-sent: the prompt, then the answer with its receipt and footer, each posted once.
        Assert.Equal(2, provider.ThreadPosts.Count);
        Assert.Empty(provider.Sends);
        Assert.Equal("Filed.", provider.ThreadPosts[1].Content.Body);
        Assert.Contains("AER-1", SlackChatProvider.Format(provider.ThreadPosts[1].Content));
        Assert.True((await db.ChatConversationAnswers.AsNoTracking().SingleAsync()).Closed);

        await using (var other = new HatchContext(options))
        {
            EfHatchChatConversationAnswer Waiting(string source) =>
                new() { ChatConversationId = thread.Id, SourceMessageId = source, CreatedAt = Now };

            other.ChatConversationAnswers.Add(Waiting("m-1"));
            await other.SaveChangesAsync();
            other.ChatConversationAnswers.Add(Waiting("m-1"));
            await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        }

        await db.Conversations.Where(c => c.Id == conversation.Id).ExecuteDeleteAsync();
        Assert.False(await db.ChatConversations.AnyAsync());
        Assert.False(await db.ChatConversationAnswers.AnyAsync());
    }
}
