using System.Security.Cryptography;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Common;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Hatch.GooseStuckCheckTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// One message for each ticket: the direct message a stuck ticket's owner got is built from the ticket's item in
/// the waiting list, edited as its reasons change, and ended and edited back as it stops and starts waiting.
/// Driven through <see cref="GooseStuckCheck"/>, the way a sweep runs it.
/// </summary>
public class TicketMessagesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(60);
    private const string FindingSentence = "AER-1 has not moved in a day";

    private static string Direct => ChatOutbox.KindName(ChatMessageKind.Direct);
    private static string Blocker => ChatOutbox.KindName(ChatMessageKind.Blocker);

    [Fact]
    public async Task AFindingAStuckTicketAndAQuestion_AreOneMessage_WithEveryReasonAndTheButtons()
    {
        var w = await ToldAsync(finding: true);

        var message = Assert.Single(await w.MessagesAsync());
        var content = Read(message);
        Assert.Equal("AER-1 Export", content.Title);
        Assert.Equal("Pick an option for the question on AER-1.", content.Lines[0]);
        Assert.Contains("Which way?", content.Lines);
        Assert.Contains(FindingSentence, content.Lines);
        Assert.Contains(content.Lines, l => l.Contains("unanswered question"));
        Assert.Contains("Holds 1 ticket, frees 1", content.Lines);
        Assert.Equal(["left (recommended)", "right"], content.Actions!.Select(a => a.Label));
        Assert.Null(content.Body);
    }

    [Fact]
    public async Task AReasonAddedOrGone_EditsTheSameMessage_AndNothingIsSent()
    {
        var w = await ToldAsync();
        var id = Assert.Single(await w.MessagesAsync()).Id;

        var finding = await w.AddFindingAsync();
        await w.H.SweepAsync();

        var message = Assert.Single(await w.MessagesAsync());
        Assert.Equal((id, 2), (message.Id, message.Revision));
        Assert.Contains(FindingSentence, Read(message).Lines);

        finding.ClosedAt = w.H.Time.GetUtcNow();
        await w.H.Db.SaveChangesAsync();
        await w.H.SweepAsync();

        message = Assert.Single(await w.MessagesAsync());
        Assert.Equal((id, 3), (message.Id, message.Revision));
        Assert.DoesNotContain(FindingSentence, Read(message).Lines);
    }

    [Fact]
    public async Task ASweepThatChangesNothing_EditsNothing()
    {
        var w = await ToldAsync(finding: true);

        for (var i = 0; i < 3; i++)
        {
            w.H.Time.Advance(TimeSpan.FromMinutes(1));
            await w.H.SweepAsync();
        }

        Assert.Equal(1, Assert.Single(await w.MessagesAsync()).Revision);
    }

    [Fact]
    public async Task AnAnswerGivenElsewhere_TakesTheButtonsOff_AndSaysHowItEnded_Once()
    {
        var w = await ToldAsync();
        w.H.Time.Advance(TimeSpan.FromMinutes(5));
        await w.AnswerAsync("left", "Sam");
        w.H.Time.Advance(TimeSpan.FromMinutes(1));

        await w.H.SweepAsync();

        var content = Read(Assert.Single(await w.MessagesAsync()));
        Assert.Null(content.Actions);
        Assert.Null(content.InPlaceOfActions);
        Assert.Equal("AER-1 Export", content.Title);
        Assert.Equal(["Ended: answered by Sam at 2026-12-17 13:05 UTC."], content.Lines);

        w.H.Time.Advance(TimeSpan.FromHours(1));
        await w.H.SweepAsync();
        Assert.Equal(2, Assert.Single(await w.MessagesAsync()).Revision);
    }

    [Fact]
    public async Task AMove_IsHowItEnded()
    {
        var w = await ToldAsync();
        w.H.Time.Advance(TimeSpan.FromMinutes(5));
        var done = await w.H.Db.Statuses.SingleAsync(s => s.Id == w.H.Done);
        var from = await w.H.Db.Statuses.SingleAsync(s => s.Id == w.H.InProgress);
        w.Issue.StatusId = done.Id;
        w.H.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = w.Issue.Id, Actor = "Sam", Kind = EfHatchIssueEvent.StatusChanged, At = w.H.Time.GetUtcNow(),
            Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, done)),
        });
        await w.H.Db.SaveChangesAsync();

        await w.H.SweepAsync();

        Assert.Equal(["Ended: moved to done by Sam at 2026-12-17 13:05 UTC."], Read(Assert.Single(await w.MessagesAsync())).Lines);
    }

    [Fact]
    public async Task AnEndWithNoEventToName_SaysNothingWaits_AtTheSweepsTime()
    {
        var w = await ToldAsync();
        w.H.Time.Advance(TimeSpan.FromMinutes(5));
        w.H.Db.Comments.Remove(w.Question);
        await w.H.Db.SaveChangesAsync();

        await w.H.SweepAsync();

        Assert.Equal(
            ["Ended: nothing waits on a person now, at 2026-12-17 13:05 UTC."],
            Read(Assert.Single(await w.MessagesAsync())).Lines);
    }

    [Fact]
    public async Task ATicketThatWaitsAgain_HasTheSameMessageEditedBack_AndASecondSticking_SendsNothingNew()
    {
        var w = await ToldAsync();
        var id = Assert.Single(await w.MessagesAsync()).Id;
        await w.AnswerAsync("left", "Sam");
        await w.H.SweepAsync();

        await w.H.AskAsync(w.Issue);
        await w.H.SweepAsync();

        var message = Assert.Single(await w.MessagesAsync());
        Assert.Equal((id, 3), (message.Id, message.Revision));
        Assert.Equal("Answer the question on AER-1.", Read(message).Lines[0]);

        w.H.Time.Advance(Bound);
        var observation = await w.H.SweepAsync();

        Assert.DoesNotContain("told", observation.Looked);
        Assert.Equal(id, Assert.Single(await w.MessagesAsync()).Id);
        Assert.Single(await w.H.Db.ChatSubjects.Where(s => s.Kind == Direct).ToListAsync());
    }

    [Fact]
    public async Task AnEditSlackRefuses_IsNeverSentAgainAsANewMessage()
    {
        var w = await ToldAsync();
        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var workspace = await w.H.Db.ChatWorkspaces.SingleAsync();
        Assert.True(protector.TrySeal(
            FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId), out var sealedToken));
        workspace.Token = sealedToken;
        await w.H.Db.SaveChangesAsync();

        var provider = new FakeChatProvider();
        var job = new ChatSendJob(
            w.H.Db, provider, protector, new ChatSendJobTests.InProcessSendLock(), w.H.Time, new ChatSendJobTests.CapturingLogger());
        await job.RunAsync(default);
        provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "cant_update_message");

        await w.AnswerAsync("left", "Sam");
        for (var i = 0; i < 4; i++)
        {
            await w.H.SweepAsync();
            await job.RunAsync(default);
            w.H.Time.Advance(TimeSpan.FromHours(12));
        }

        Assert.Single(provider.Sends, s => s.Kind == "post");
        Assert.Contains(provider.Sends, s => s.Kind != "post");
    }

    [Fact]
    public async Task AMessageSentBeforeThis_IsLeftAsItWas_AndNotSentAgain()
    {
        var w = await NewAsync();
        var old = new ChatMessageContent("AER-1 is stuck: Export", null, ["why"], []);
        await new ChatOutbox(w.H.Db, w.H.Time).QueueToLinksAsync(
            ChatMessageKind.Direct, StuckOwnerMessages.OldSubjectOf(w.Issue.Id), [w.LinkId], old, default);
        await w.H.Db.SaveChangesAsync();

        await SweepPastBoundAsync(w.H);
        await w.AnswerAsync("left", "Sam");
        await w.H.SweepAsync();

        var message = Assert.Single(await w.MessagesAsync());
        Assert.Equal((1, old.Write()), (message.Revision, message.Content));
    }

    [Fact]
    public async Task ABlockersPost_SaysItEnded_AndIsEditedBack_WithNoReasonsOrButtons()
    {
        var w = await NewAsync(owner: false);
        await w.Seed.RoomAsync(w.Workspace, "aer-blockers");
        await SweepPastBoundAsync(w.H);
        var first = Assert.Single(await w.PostsAsync()).Content;
        Assert.Null(ChatMessageContent.Read(first)!.Actions);

        w.H.Time.Advance(TimeSpan.FromMinutes(5));
        await w.AnswerAsync("left", "Sam");
        await w.H.SweepAsync();

        var post = Assert.Single(await w.PostsAsync());
        var ended = Read(post);
        Assert.Equal(2, post.Revision);
        Assert.Equal("Ended: answered by Sam at 2026-12-17 13:05 UTC.", ended.Lines[^1]);
        Assert.Equal(ChatMessageContent.Read(first)!.Lines, ended.Lines.SkipLast(1));

        w.H.Time.Advance(TimeSpan.FromMinutes(5));
        await w.H.SweepAsync();
        Assert.Equal(2, Assert.Single(await w.PostsAsync()).Revision);

        await w.H.AskAsync(w.Issue);
        await w.H.SweepAsync();

        post = Assert.Single(await w.PostsAsync());
        Assert.Equal((3, first), (post.Revision, post.Content));
    }

    [Fact]
    public async Task WithTheBoundAtZero_NothingIsEdited()
    {
        var w = await ToldAsync();
        await w.AnswerAsync("left", "Sam");
        w.H.UseBound(0);

        await w.H.SweepAsync();

        Assert.Equal(1, Assert.Single(await w.MessagesAsync()).Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APersonWhoHasLeft_OrNoLongerSeesTheProject_HasTheMessageLeftAlone(bool left)
    {
        var w = await ToldAsync();
        if (left)
        {
            w.H.AppDb.People.Remove(await w.H.AppDb.People.SingleAsync(p => p.Id == w.Person));
            await w.H.AppDb.SaveChangesAsync();
        }
        else
        {
            w.H.Auth.Enabled = true;
            w.H.Db.PersonScopes.Add(new EfHatchPersonScope
            {
                PersonId = w.Person, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = Now,
            });
            await w.H.Db.SaveChangesAsync();
        }

        await w.AddFindingAsync();

        await w.H.SweepAsync();

        Assert.Equal(1, Assert.Single(await w.MessagesAsync()).Revision);
    }

    [Fact]
    public async Task APressInTheMessage_AnswersAsThePerson()
    {
        var w = await ToldAsync();
        var press = await w.DeliveredPressAsync();

        var outcome = await w.Presses().AnswerAsync(w.Workspace, press, default);

        Assert.Equal(PressCase.Answered, outcome.Case);
        var answer = await w.H.Db.Comments.SingleAsync(c => c.Kind == EfHatchComment.Answer);
        Assert.Equal(("Ada", ActorKind.Person, "right"), (answer.Author, answer.AuthorKind, answer.Body));

        await w.H.SweepAsync();
        Assert.Null(Read(Assert.Single(await w.MessagesAsync())).Actions);

        var again = await w.Presses().AnswerAsync(w.Workspace, press, default);
        Assert.Equal(PressCase.AlreadyAnswered, again.Case);
    }

    public enum Stranger { AnotherPerson, AnotherTicketsMessage, AnotherMessage, AnotherChannel }

    [Theory]
    [InlineData(Stranger.AnotherPerson)]
    [InlineData(Stranger.AnotherTicketsMessage)]
    [InlineData(Stranger.AnotherMessage)]
    [InlineData(Stranger.AnotherChannel)]
    public async Task APressThatIsNotOnTheirOwnMessageForThisTicket_WritesNothing(Stranger stranger)
    {
        var w = await ToldAsync();
        var press = await w.DeliveredPressAsync();

        switch (stranger)
        {
            case Stranger.AnotherPerson:
                await w.Seed.LinkAsync(w.Workspace, await w.AddPersonAsync("Grace"), memberId: "U2");
                press = press with { MemberId = "U2" };
                break;
            case Stranger.AnotherTicketsMessage:
                (await w.H.Db.ChatMessages.SingleAsync()).Subject = StuckOwnerMessages.SubjectOf(w.Issue.Id + 100);
                await w.H.Db.SaveChangesAsync();
                break;
            case Stranger.AnotherMessage:
                press = press with { MessageId = "1700000000.999999" };
                break;
            case Stranger.AnotherChannel:
                press = press with { ChannelId = "C1" };
                break;
        }

        var outcome = await w.Presses().AnswerAsync(w.Workspace, press, default);

        Assert.Equal(PressCase.NotOurs, outcome.Case);
        Assert.False(await w.H.Db.Comments.AnyAsync(c => c.Kind == EfHatchComment.Answer));
    }

    // ---- helpers ----

    internal sealed class World
    {
        public required Harness H { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int Workspace { get; init; }
        public required Guid Person { get; init; }
        public required int LinkId { get; init; }
        public required EfHatchIssue Issue { get; init; }
        public required EfHatchComment Question { get; init; }

        public async Task<Guid> AddPersonAsync(string name)
        {
            var id = Guid.NewGuid();
            H.AppDb.People.Add(new EfPerson { Id = id, Name = name, Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
            await H.AppDb.SaveChangesAsync();
            return id;
        }

        public async Task<EfHatchGooseFinding> AddFindingAsync()
        {
            var finding = new EfHatchGooseFinding
            {
                Check = "train-ready", Subject = "AER", Token = "AER-1", ProjectId = H.ProjectId,
                BeganAt = Now, OpenedAt = Now, Sentence = FindingSentence,
            };
            H.Db.GooseFindings.Add(finding);
            await H.Db.SaveChangesAsync();
            return finding;
        }

        /// <summary>An answer as the Ballot and the API write one.</summary>
        public async Task AnswerAsync(string body, string by) =>
            await new QuestionAnswers(H.Db, H.Time, new ChatOutbox(H.Db, H.Time), H.Links).WriteAsync(
                Issue.Id, Question.Id, body, new AnsweringActor(by, ActorKind.Person), null, default);

        public QuestionPresses Presses()
        {
            var answers = new QuestionAnswers(H.Db, H.Time, new ChatOutbox(H.Db, H.Time), H.Links);
            return new QuestionPresses(H.Db, RosterSeed.For(H.Db, H.AppDb), answers, Options.Create(H.Auth));
        }

        /// <summary>The message delivered, and a press on its second button as Slack sends it.</summary>
        public async Task<ChatPress> DeliveredPressAsync()
        {
            var row = Assert.Single(await MessagesAsync());
            row.ExternalId = "1700000000.000900";
            row.SentRevision = row.Revision;
            await H.Db.SaveChangesAsync();

            var button = Read(row).Actions![1];
            return new ChatPress("U1", "D-U1", row.ExternalId, button.Id, null, "https://hooks.example/reply-address");
        }

        public Task<List<EfHatchChatMessage>> MessagesAsync() =>
            H.Db.ChatMessages.Where(m => m.Kind == Direct).OrderBy(m => m.Id).ToListAsync();

        public Task<List<EfHatchChatMessage>> PostsAsync() =>
            H.Db.ChatMessages.Where(m => m.Kind == Blocker).OrderBy(m => m.Id).ToListAsync();
    }

    /// <summary>
    /// A task stuck on an open question with options, and, unless <paramref name="owner"/> is false, an only owner
    /// with a link.
    /// </summary>
    internal static async Task<World> NewAsync(bool owner = true, DbContextOptions<HatchContext>? options = null)
    {
        var h = new Harness(options: options);
        var (issue, question) = await h.SeedStuckQuestionAsync();
        issue.Title = "Export";
        question.Options = Questions.WriteOptions([new QuestionOptionDto("left", Recommended: true), new("right")]);
        await h.Db.SaveChangesAsync();

        var seed = new ChatOutboxSeed(h.Db, Now);
        var workspace = await seed.WorkspaceAsync("TACME", h.ProjectId);

        var person = Guid.NewGuid();
        h.AppDb.People.Add(new EfPerson { Id = person, Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
        await h.AppDb.SaveChangesAsync();

        var link = 0;
        if (owner)
        {
            h.Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = h.ProjectId, PersonId = person, Role = ProjectMemberRole.Owner, CreatedAt = Now,
            });
            await h.Db.SaveChangesAsync();
            link = await seed.LinkAsync(workspace, person);
        }

        return new World
        {
            H = h, Seed = seed, Workspace = workspace, Person = person, LinkId = link, Issue = issue, Question = question,
        };
    }

    /// <summary>That ticket past the bound and its owner told, with a finding on it first where asked.</summary>
    private static async Task<World> ToldAsync(bool finding = false)
    {
        var w = await NewAsync();
        if (finding) await w.AddFindingAsync();
        await SweepPastBoundAsync(w.H);
        return w;
    }

    internal static async Task SweepPastBoundAsync(Harness h)
    {
        await h.SweepAsync();
        h.Time.Advance(Bound);
        await h.SweepAsync();
    }

    internal static ChatMessageContent Read(EfHatchChatMessage message) => ChatMessageContent.Read(message.Content)!;
}
