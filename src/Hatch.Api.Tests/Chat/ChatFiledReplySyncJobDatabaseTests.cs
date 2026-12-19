using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of the reply follower the database owns: its query on a real provider. Skips without a
/// Postgres; run it with <c>make test-api-db</c>.
/// </summary>
public class ChatFiledReplySyncJobDatabaseTests
{
    private static readonly DateTimeOffset Now = ChatOutboxTests.Now;

    [SkippableFact]
    public async Task AChangedTicketsReply_IsEditedOnce_AndACommandsAskIsLeft()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

        var seed = new ChatOutboxSeed(db, Now);
        var project = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", project);
        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;

        var status = new EfHatchStatus { Name = "Backlog", SortOrder = 10 };
        db.Statuses.Add(status);
        await db.SaveChangesAsync();
        var issue = new EfHatchIssue
        {
            ProjectId = project, Number = 1, Type = "bug", Title = "The page will not load", Description = "",
            StatusId = status.Id, Rank = 1, CreatedBy = "Ada", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        // The reply filed from a message kept its type emoji as a task's, and the issue is a bug since.
        foreach (var messageId in new[] { "1.1", $"{ChatMentionFiler.CommandAskPrefix}abc" })
        {
            var filed = messageId == "1.1";
            db.ChatFilingReplies.Add(new EfHatchChatFilingReply
            {
                WorkspaceId = workspace, ChannelId = "C1", MessageId = messageId, IssueId = issue.Id, StatusId = status.Id,
                Shown = ChatFiledReply.Signature("AER-1", "bug", "The page", false), CreatedAt = Now,
                FiledMessageId = filed ? "1.0" : null, ReactedType = filed ? "task" : null, ReactedName = filed ? "wrench" : null,
            });
        }
        await db.SaveChangesAsync();

        var provider = new FakeChatProvider();
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var time = new FakeTimeProvider(Now);
        var filer = new ChatMentionFiler(
            db, provider, protector, RosterSeed.For(db, RosterSeed.NewAppDb()), links, new RankService(db), time,
            NullLogger<ChatMentionFiler>.Instance);
        var job = new ChatFiledReplySyncJob(db, filer, provider, links, time, NullLogger<ChatFiledReplySyncJob>.Instance);

        await job.RunAsync(default);
        await job.RunAsync(default);

        var edit = Assert.Single(provider.Sends);
        Assert.Equal(("update", "1.1", "AER-1 The page will not load"), (edit.Kind, edit.MessageId, edit.Content.Title));
        Assert.Equal([(FakeChatProvider.AcmeToken, "C1", "1.0", "wrench")], provider.Unreactions);
        Assert.Equal([(FakeChatProvider.AcmeToken, "C1", "1.0", "beetle")], provider.Reactions);
    }
}
