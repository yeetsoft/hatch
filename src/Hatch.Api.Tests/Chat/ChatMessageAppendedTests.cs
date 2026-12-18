using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using static Hatch.Api.Tests.Chat.ChatMentionFilerTests;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A reply in a thread just after a ticket was filed from it: appended to the description as the
/// filer's edit, and nothing else changed by any other reply. In memory, with
/// <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatMessageAppendedTests
{
    private const string Filing = "bug The page will not load\nIt spins.";

    [Fact]
    public async Task TheFilersReply_IsAppendedToTheDescription_AsTheirEdit()
    {
        var t = await FiledAsync();
        var posts = t.Provider.ThreadPosts.Count;
        var reactions = t.Provider.Reactions.Count;
        t.Time.Advance(TimeSpan.FromMinutes(2));

        await t.Filer.HandleAsync(t.Workspace, Reply("Only on Safari.", "1.6"), default);

        var issue = await IssueAsync(t);
        Assert.Equal("It spins.\n\nOnly on Safari.", issue.Description);
        Assert.Equal("Ada", issue.DescriptionWrittenBy);
        Assert.Equal(ActorKind.Person, issue.DescriptionWrittenByKind);
        Assert.Equal(Now.AddMinutes(2), issue.UpdatedAt);

        var edit = await t.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Redescribed);
        Assert.Equal("Ada", edit.Actor);
        Assert.Equal("""{"from":"It spins.","to":"It spins.\n\nOnly on Safari."}""", edit.Payload);

        // Nothing is said or reacted in chat.
        Assert.Equal(posts, t.Provider.ThreadPosts.Count);
        Assert.Equal(reactions, t.Provider.Reactions.Count);
    }

    [Fact]
    public async Task TwoReplies_AreAppendedInOrder()
    {
        var t = await FiledAsync();

        await t.Filer.HandleAsync(t.Workspace, Reply("First.", "1.6"), default);
        await t.Filer.HandleAsync(t.Workspace, Reply("Second.", "1.7"), default);

        Assert.Equal("It spins.\n\nFirst.\n\nSecond.", (await IssueAsync(t)).Description);
    }

    [Fact]
    public async Task AReplyToATicketWithNoDescription_IsTheDescription()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Mention("bug The page will not load"), default);

        await t.Filer.HandleAsync(t.Workspace, Reply("details in thread", "1.6"), default);

        Assert.Equal("details in thread", (await IssueAsync(t)).Description);
    }

    [Fact]
    public async Task AMemberNamedInAReply_IsNamed()
    {
        var t = await FiledAsync();
        t.Provider.Members[FakeChatProvider.AcmeToken] = [new ChatMember("U2", "Linus", null)];

        await t.Filer.HandleAsync(t.Workspace, Reply("Ask @U2.", "1.6", members: ["U2"]), default);

        Assert.EndsWith("Ask @Linus.", (await IssueAsync(t)).Description);
    }

    [Theory]
    [InlineData("U2", Channel, "1.5", "1.6")]
    [InlineData("U1", "C2", "1.5", "1.6")]
    [InlineData("U1", Channel, "1.1", "1.6")]
    // The mention itself, as a message event.
    [InlineData("U1", Channel, "1.5", "1.5")]
    // Posted before the mention, and heard after it.
    [InlineData("U1", Channel, "1.5", "1.4")]
    public async Task AnotherMember_Channel_Thread_OrAnEarlierMessage_ChangesNothing(
        string member, string channel, string thread, string id)
    {
        var t = await FiledAsync();

        await t.Filer.HandleAsync(t.Workspace, new ChatMessagePosted(member, channel, id, thread, "Unwanted.", []), default);

        await AssertUnchangedAsync(t);
    }

    [Fact]
    public async Task AReplyAtTenMinutes_IsAppended_AndOneAfterIsNot()
    {
        var t = await FiledAsync();

        t.Time.Advance(ChatMentionFiler.FollowUpWindow);
        await t.Filer.HandleAsync(t.Workspace, Reply("In time.", "1.6"), default);
        t.Time.Advance(TimeSpan.FromSeconds(1));
        await t.Filer.HandleAsync(t.Workspace, Reply("Too late.", "1.7"), default);

        Assert.Equal("It spins.\n\nIn time.", (await IssueAsync(t)).Description);
    }

    [Fact]
    public async Task ATicketThatLeftItsFilingColumn_IsUnchanged()
    {
        var t = await FiledAsync();
        var issue = await t.Db.Issues.SingleAsync();
        issue.StatusId = t.Leftmost;
        await t.Db.SaveChangesAsync();

        await t.Filer.HandleAsync(t.Workspace, Reply("Unwanted.", "1.6"), default);

        await AssertUnchangedAsync(t);
    }

    [Fact]
    public async Task AReplyHeardTwice_IsAppendedOnce()
    {
        var t = await FiledAsync();

        await t.Filer.HandleAsync(t.Workspace, Reply("Once.", "1.6"), default);
        await t.Filer.HandleAsync(t.Workspace, Reply("Once.", "1.6"), default);

        Assert.Equal("It spins.\n\nOnce.", (await IssueAsync(t)).Description);
        Assert.Single(await t.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Redescribed).ToListAsync());
    }

    [Fact]
    public async Task AReplyTheDescriptionHasNoRoomFor_ChangesNothing()
    {
        var t = await FiledAsync();

        await t.Filer.HandleAsync(t.Workspace, Reply(new string('a', EfHatchIssue.MaxDescriptionLength), "1.6"), default);

        await AssertUnchangedAsync(t);
    }

    [Fact]
    public async Task AReplyInAThreadNothingWasFiledFrom_AsksTheServiceNothing()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Reply("Unwanted.", "1.6"), default);

        Assert.Empty(t.Provider.MemberLookups);
        Assert.Empty(await t.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task TwoPeopleFilingInOneThread_EachAppendToTheirOwn()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Mention("bug First", "U1", "1.5"), default);
        await t.Filer.HandleAsync(t.Workspace, Mention("bug Second", "U2", "1.55"), default);

        await t.Filer.HandleAsync(t.Workspace, Reply("Mine.", "1.6", "U1"), default);
        await t.Filer.HandleAsync(t.Workspace, Reply("Theirs.", "1.7", "U2"), default);

        Assert.Equal(["Mine.", "Theirs."], await t.Db.Issues.OrderBy(i => i.Number).Select(i => i.Description).ToListAsync());
    }

    [Fact]
    public async Task ASecondTicketFromOneThread_TakesTheRepliesOver()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Mention("bug First", "U1", "1.5"), default);
        t.Time.Advance(TimeSpan.FromMinutes(8));
        await t.Filer.HandleAsync(t.Workspace, Mention("bug Second", "U1", "1.8"), default);
        t.Time.Advance(TimeSpan.FromMinutes(8));

        await t.Filer.HandleAsync(t.Workspace, Reply("More.", "1.9"), default);

        Assert.Equal(["", "More."], await t.Db.Issues.OrderBy(i => i.Number).Select(i => i.Description).ToListAsync());
        Assert.Single(await t.Db.ChatFiledThreads.ToListAsync());
    }

    private static ChatMention Mention(string text, string member = "U1", string id = "1.5") =>
        new(member, Channel, id, "1.5", text, []);

    private static ChatMessagePosted Reply(string text, string id, string member = "U1", IReadOnlyList<string>? members = null) =>
        new(member, Channel, id, "1.5", text, members ?? []);

    private static async Task<Theatre> FiledAsync()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Mention(Filing), default);
        return t;
    }

    private static Task<EfHatchIssue> IssueAsync(Theatre t) => t.Db.Issues.AsNoTracking().SingleAsync();

    private static async Task AssertUnchangedAsync(Theatre t)
    {
        Assert.Equal("It spins.", (await IssueAsync(t)).Description);
        Assert.Empty(await t.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Redescribed).ToListAsync());
        Assert.Equal("1.5", (await t.Db.ChatFiledThreads.AsNoTracking().SingleAsync()).LastMessageId);
    }
}
