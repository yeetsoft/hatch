using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A message that mentions the app, read as a ticket, and the ticket it files: in the room's project,
/// in the name of who wrote it, answered in the thread and marked done on the message. In memory, with
/// <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatMentionFilerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private const string Origin = "https://hatch.example";
    private const string Channel = "C1";

    // ---- reading the text ----

    [Theory]
    [InlineData("bug The page will not load", "bug", "The page will not load")]
    [InlineData("Bug: the page will not load", "bug", "The page will not load")]
    [InlineData("story - a list of runners", "story", "A list of runners")]
    [InlineData(":beetle: The page will not load", "bug", "The page will not load")]
    [InlineData("🪲 The page will not load", "bug", "The page will not load")]
    [InlineData(":issue-epic: Billing", "epic", "Billing")]
    [InlineData("The page will not load", "task", "The page will not load")]
    public void TheTypeIsTheFirstWord_OrItsEmoji_ElseATask(string text, string type, string title)
    {
        var read = ChatFilingText.Read(text, ["HA"], "issue-{type}");

        Assert.Equal(type, read.Type);
        Assert.Equal(title, read.Title);
        Assert.Equal("HA", read.ProjectKey);
    }

    [Theory]
    [InlineData("DEMO bug Login fails", "DEMO", "bug")]
    [InlineData("bug demo: Login fails", "DEMO", "bug")]
    [InlineData("ha Login fails", "HA", "task")]
    [InlineData("Login fails", null, "task")]
    public void ARoomWithSeveralProjects_TakesTheKeyFromTheFront_InEitherOrder(string text, string? key, string type)
    {
        var read = ChatFilingText.Read(text, ["DEMO", "HA"], null);

        Assert.Equal(key, read.ProjectKey);
        Assert.Equal(type, read.Type);
        Assert.Equal("Login fails", read.Title);
    }

    [Fact]
    public void TheFirstLineIsTheTitle_AndTheRestTheDescription()
    {
        var read = ChatFilingText.Read("bug The page will not load\nIt spins.\n\nThen it stops.", ["HA"], null);

        Assert.Equal("The page will not load", read.Title);
        Assert.Equal("It spins.\n\nThen it stops.", read.Description);
    }

    [Fact]
    public void ATitleTooLong_IsCut_AndTheWholeOfItIsTheDescription()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 100));

        var read = ChatFilingText.Read("bug " + words, ["HA"], null);

        Assert.True(read.Title.Length <= EfHatchIssue.MaxTitleLength);
        Assert.EndsWith("…", read.Title);
        Assert.Equal(words, read.Description);
    }

    [Fact]
    public void ATypeAlone_HasNoTitle()
    {
        Assert.Equal("", ChatFilingText.Read("bug", ["HA"], null).Title);
    }

    // ---- filing ----

    [Fact]
    public async Task AMention_FilesATicket_RepliesInTheThread_AndMarksTheMessage()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load\nIt spins."), default);

        var issue = await t.Db.Issues.SingleAsync(i => i.Number == 1);
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal("It spins.", issue.Description);
        Assert.Equal("Ada", issue.CreatedBy);
        Assert.Equal("Ada", issue.DescriptionWrittenBy);
        Assert.Equal(ActorKind.Person, issue.DescriptionWrittenByKind);
        Assert.Equal(t.Backlog, issue.StatusId);
        Assert.Single(await t.Db.IssueEvents.Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Created && e.Actor == "Ada").ToListAsync());

        var (token, channel, thread, content) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal(FakeChatProvider.AcmeToken, token);
        Assert.Equal(Channel, channel);
        Assert.Equal("1.5", thread);
        Assert.Equal("created 🪲 bug *<https://hatch.example/issues/HA-1|HA-1> The page will not load*", SlackChatProvider.Format(content));

        Assert.Equal((FakeChatProvider.AcmeToken, Channel, "1.5", ChatMentionFiler.FiledReaction), Assert.Single(t.Provider.Reactions));
    }

    [Fact]
    public async Task AWorkspaceWithItsOwnEmoji_RepliesWithIt()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");

        await t.Filer.HandleAsync(t.Workspace, Said("story A list of runners"), default);

        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("created :issue-story: *<https://hatch.example/issues/HA-1|HA-1> A list of runners*", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task AMemberWithNoLink_FilesInTheirOwnName_AndOthersMentionedAreNamed()
    {
        var t = await NewAsync();
        t.Provider.Members[FakeChatProvider.AcmeToken] = [new ChatMember("U9", "Grace Hopper", "grace"), new ChatMember("U2", "Linus", null)];

        await t.Filer.HandleAsync(t.Workspace, Said("Ask @U2 about it", member: "U9", members: ["U2"]), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("grace", issue.CreatedBy);
        Assert.Equal("Ask @Linus about it", issue.Title);
        Assert.Equal("task", issue.Type);
    }

    [Fact]
    public async Task AMemberTheServiceCannotName_IsSomebody()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("Ask about it", member: "U404"), default);

        Assert.Equal(ChatMentionFiler.Somebody, (await t.Db.Issues.SingleAsync()).CreatedBy);
    }

    [Fact]
    public async Task ARoomWithSeveralProjects_AsksWhichOne_AndFilesNothing()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("Which project is it for?", content.Title);
        Assert.Contains("DEMO or HA", content.Body);
        Assert.Empty(t.Provider.Reactions);
    }

    [Fact]
    public async Task ARoomWithSeveralProjects_FilesInTheOneNamed()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("DEMO bug The page will not load"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(t.Demo, issue.ProjectId);
        Assert.Contains("DEMO-1", SlackChatProvider.Format(Assert.Single(t.Provider.ThreadPosts).Content));
    }

    [Fact]
    public async Task AChannelThatIsNoRoom_IsToldSo_AndFilesNothing()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load") with { ChannelId = "C404" }, default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Equal("This channel is not one of Hatch's rooms.", Assert.Single(t.Provider.ThreadPosts).Content.Title);
        Assert.Empty(t.Provider.Reactions);
    }

    [Fact]
    public async Task AMentionWithNoTitle_AsksForOne_AndFilesNothing()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Equal("What should the ticket say?", Assert.Single(t.Provider.ThreadPosts).Content.Title);
    }

    [Fact]
    public async Task WithNoColumnMarkedForFiling_TheTicketGoesLeftmost()
    {
        var t = await NewAsync(agentFiles: false);

        await t.Filer.HandleAsync(t.Workspace, Said("A thing"), default);

        Assert.Equal(t.Leftmost, (await t.Db.Issues.SingleAsync()).StatusId);
    }

    [Fact]
    public async Task TheNextTicket_TakesTheNextNumber()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("One"), default);
        await t.Filer.HandleAsync(t.Workspace, Said("Two"), default);

        Assert.Equal([1, 2], await t.Db.Issues.OrderBy(i => i.Number).Select(i => i.Number).ToListAsync());
    }

    private static ChatMention Said(string text, string member = "U1", IReadOnlyList<string>? members = null) =>
        new(member, Channel, "1.5", "1.5", text, members ?? []);

    private static async Task<Theatre> NewAsync(bool secondProject = false, bool agentFiles = true, string? typeEmoji = null)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var appDb = RosterSeed.NewAppDb();
        var seed = new ChatOutboxSeed(db, Now);

        var ha = await seed.ProjectAsync("HA");
        var demo = secondProject ? await seed.ProjectAsync("DEMO") : 0;
        var workspace = secondProject ? await seed.WorkspaceAsync("TACME", ha, demo) : await seed.WorkspaceAsync("TACME", ha);
        await seed.RoomAsync(workspace, Channel, changelog: true);

        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;
        row.TypeEmoji = typeEmoji;

        var leftmost = new EfHatchStatus { Name = "Ideas", SortOrder = 5 };
        var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 10, AgentFiles = agentFiles };
        db.Statuses.AddRange(leftmost, backlog);
        await db.SaveChangesAsync();

        var person = new EfPerson { Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        appDb.People.Add(person);
        await appDb.SaveChangesAsync();
        await seed.LinkAsync(workspace, person.Id, "U1");

        var provider = new FakeChatProvider();
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin }));
        var filer = new ChatMentionFiler(
            db, provider, protector, RosterSeed.For(db, appDb), links, new RankService(db), new FakeTimeProvider(Now),
            NullLogger<ChatMentionFiler>.Instance);

        return new Theatre(db, provider, filer, workspace, demo, leftmost.Id, backlog.Id);
    }

    private sealed record Theatre(
        HatchContext Db, FakeChatProvider Provider, ChatMentionFiler Filer, int Workspace, int Demo, int Leftmost, int Backlog);
}
