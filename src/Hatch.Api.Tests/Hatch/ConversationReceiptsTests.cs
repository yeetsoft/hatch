using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a conversation did to the board is drawn as receipts (HA-3706), read from the events the board stamped with the
/// conversation (HA-3705) and from nothing the agent said. In memory: the rules here are the query filters and the
/// shape of the read, not a database constraint.
/// </summary>
public class ConversationReceiptsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EachVerb_DrawsOneReceipt_InTheOrderTheBoardRecordedThem_WithTheTypeAndTitle()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var turn = h.Turn(conversation, 0, 10);
        var filed = h.Issue(h.Seen, "story", "A new story");
        var other = h.Issue(h.Seen, "bug", "A bug");

        h.Event(filed, EfHatchIssueEvent.Created, conversation, 1);
        h.Event(filed, EfHatchIssueEvent.Commented, conversation, 2);
        h.Event(other, EfHatchIssueEvent.Asked, conversation, 3);
        h.Event(other, EfHatchIssueEvent.Respecified, conversation, 4);
        h.Event(other, EfHatchIssueEvent.StatusChanged, conversation, 5);

        var receipts = await h.ReadAsync(conversation);

        Assert.Equal(
            ["Filed", "Commented on", "Asked a question on", "Wrote the Specification of", "Moved"],
            receipts.Select(r => r.Verb).ToArray());
        Assert.Equal(receipts.Select(r => r.Id).Order().ToArray(), receipts.Select(r => r.Id).ToArray());
        Assert.Equal(("SEE-1", "story", "A new story"), (receipts[0].IssueKey, receipts[0].Type, receipts[0].Title));
        Assert.Equal(("SEE-2", "bug", "A bug"), (receipts[2].IssueKey, receipts[2].Type, receipts[2].Title));
        Assert.All(receipts, r => Assert.Equal(turn, r.TurnId));
    }

    [Fact]
    public async Task AQuestion_GivesOneReceipt_AndAMessageOrARetitleGivesNone()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        h.Turn(conversation, 0, 10);
        var issue = h.Issue(h.Seen, "task", "Ask me");

        h.Event(issue, EfHatchIssueEvent.Asked, conversation, 1);
        h.Event(issue, "messaged", conversation, 2);
        h.Event(issue, EfHatchIssueEvent.Retitled, conversation, 3);
        h.Event(issue, EfHatchIssueEvent.Redescribed, conversation, 4);

        var receipt = Assert.Single(await h.ReadAsync(conversation));
        Assert.Equal("Asked a question on", receipt.Verb);
    }

    [Fact]
    public async Task ARetitledIssue_ShowsItsTitleToday_NotWhenItWasTouched()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var issue = h.Issue(h.Seen, "task", "Old name");
        h.Event(issue, EfHatchIssueEvent.Created, conversation, 1);

        await h.RetitleAsync(issue, "New name");

        Assert.Equal("New name", Assert.Single(await h.ReadAsync(conversation)).Title);
    }

    [Fact]
    public async Task AnIssueInAProjectTheReaderCannotSee_IsAbsent()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var mine = h.Issue(h.Seen, "task", "Mine");
        var hidden = h.Issue(h.Hidden, "task", "Not mine");
        h.Event(hidden, EfHatchIssueEvent.Created, conversation, 1);
        h.Event(mine, EfHatchIssueEvent.Created, conversation, 2);

        var receipt = Assert.Single(await h.ReadAsync(conversation, visible: h.Seen));
        Assert.Equal("Mine", receipt.Title);

        // The same read, as someone who sees both, draws both: it was the filter, not a missing row.
        Assert.Equal(2, (await h.ReadAsync(conversation)).Count);
    }

    [Fact]
    public async Task ADeletedIssue_IsAbsent()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var kept = h.Issue(h.Seen, "task", "Kept");
        var gone = h.Issue(h.Seen, "task", "Gone");
        h.Event(gone, EfHatchIssueEvent.Created, conversation, 1);
        h.Event(kept, EfHatchIssueEvent.Created, conversation, 2);

        await h.DeleteAsync(gone);

        Assert.Equal("Kept", Assert.Single(await h.ReadAsync(conversation)).Title);
    }

    [Fact]
    public async Task AnotherPersonsConversation_Is404()
    {
        var h = new Harness();
        var theirs = h.Conversation(h.Bob);
        h.Issue(h.Seen, "task", "x");

        var result = await h.People().Receipts(theirs, default);
        Assert.IsType<NotFoundResult>(result.Result);

        Assert.IsType<NotFoundResult>((await h.People().Receipts(Guid.NewGuid(), default)).Result);
    }

    [Fact]
    public async Task AnEventWithNoConversation_OrAnotherOne_NeverAppears()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var elsewhere = h.Conversation(h.Bob);
        var issue = h.Issue(h.Seen, "task", "Touched");

        h.Event(issue, EfHatchIssueEvent.Created, null, 1);
        h.Event(issue, EfHatchIssueEvent.Commented, elsewhere, 2);
        h.Event(issue, EfHatchIssueEvent.Commented, conversation, 3);

        var receipt = Assert.Single(await h.ReadAsync(conversation));
        Assert.Equal("Commented on", receipt.Verb);
    }

    [Fact]
    public async Task EachReceipt_BelongsToTheTurnOpenWhenItHappened_AndAnOpenTurnHoldsToNow()
    {
        var h = new Harness();
        var conversation = h.Conversation();
        var first = h.Turn(conversation, 0, 10);
        var second = h.Turn(conversation, 20, null);
        var issue = h.Issue(h.Seen, "task", "Touched");

        h.Event(issue, EfHatchIssueEvent.Commented, conversation, 5);
        h.Event(issue, EfHatchIssueEvent.Commented, conversation, 15);
        h.Event(issue, EfHatchIssueEvent.Commented, conversation, 25);

        var receipts = await h.ReadAsync(conversation);

        Assert.Equal([first, null, second], receipts.Select(r => r.TurnId).ToArray());
    }

    private sealed class Harness
    {
        private readonly DbContextOptions<HatchContext> options =
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        private readonly FakeTimeProvider time = new(Now.AddHours(1));
        private readonly IOptions<AuthOptions> auth = Options.Create(new AuthOptions { Enabled = true });
        private readonly AuthService keys;
        private readonly Runners rule;
        private readonly StubCallerIdentity caller = new();

        public EfPerson Ann { get; } = Person("Ann");

        public EfPerson Bob { get; } = Person("Bob");

        public EfHatchProject Seen { get; }

        public EfHatchProject Hidden { get; }

        private readonly int statusId;

        public Harness()
        {
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            keys = new AuthService(coreDb, auth, time, NullLogger<AuthService>.Instance);
            rule = new Runners(Options.Create(new HatchOptions()), auth, new StubHatchRevision());
            caller.Person = Ann;

            using var db = new HatchContext(options);
            Seen = new EfHatchProject { Key = "SEE", Name = "Seen", CreatedAt = Now };
            Hidden = new EfHatchProject { Key = "HID", Name = "Hidden", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
            db.AddRange(Seen, Hidden, status);
            db.SaveChanges();
            statusId = status.Id;
        }

        private static EfPerson Person(string name) =>
            new() { Id = Guid.NewGuid(), Name = name, Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };

        /// <summary>A conversation of <paramref name="owner"/> (Ann by default), on a key nobody else holds.</summary>
        public Guid Conversation(EfPerson? owner = null)
        {
            using var db = new HatchContext(options);
            var conversation = new EfHatchConversation
            {
                Id = Guid.NewGuid(), PersonId = (owner ?? Ann).Id, ApiKeyId = Guid.NewGuid(), CreatedAt = Now, UpdatedAt = Now,
            };
            db.Add(conversation);
            db.SaveChanges();
            return conversation.Id;
        }

        /// <summary>A turn open from <paramref name="from"/> minutes after <see cref="Now"/> to <paramref name="to"/>, or still open.</summary>
        public Guid Turn(Guid conversation, int from, int? to)
        {
            using var db = new HatchContext(options);
            var turn = new EfHatchConversationTurn
            {
                Id = Guid.NewGuid(), ConversationId = conversation, Prompt = "go",
                State = to is null ? EfHatchConversationTurn.Claimed : EfHatchConversationTurn.Ended,
                CreatedAt = Now.AddMinutes(from), EndedAt = to is { } m ? Now.AddMinutes(m) : null,
            };
            db.Add(turn);
            db.SaveChanges();
            return turn.Id;
        }

        private int number;

        public long Issue(EfHatchProject project, string type, string title)
        {
            using var db = new HatchContext(options);
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, StatusId = statusId, Rank = number,
                CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Add(issue);
            db.SaveChanges();
            return issue.Id;
        }

        public void Event(long issueId, string kind, Guid? conversation, int minute)
        {
            using var db = new HatchContext(options);
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId, Actor = "Nimbus", Kind = kind, At = Now.AddMinutes(minute), ConversationId = conversation,
            });
            db.SaveChanges();
        }

        public async Task RetitleAsync(long issueId, string title)
        {
            await using var db = new HatchContext(options);
            (await db.Issues.SingleAsync(i => i.Id == issueId)).Title = title;
            await db.SaveChangesAsync();
        }

        public async Task DeleteAsync(long issueId)
        {
            await using var db = new HatchContext(options);
            db.Issues.Remove(await db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == issueId));
            await db.SaveChangesAsync();
        }

        /// <summary>The caller's controller, reading as someone who sees <paramref name="visible"/> only, or everything.</summary>
        public ConversationsController People(EfHatchProject? visible = null)
        {
            var scope = new RequestScope
            {
                Current = visible is null
                    ? VisibleProjects.Everything
                    : new VisibleProjects(false, new HashSet<int> { visible.Id }),
            };
            var db = new HatchContext(options, scope);
            return new ConversationsController(
                db, caller, auth, keys, new RunnerSessions(rule), time, rule, TestClaims.With(),
                new RunnerTakeovers(db, new RunnerSessions(rule), time));
        }

        public async Task<IReadOnlyList<ConversationReceiptDto>> ReadAsync(Guid conversation, EfHatchProject? visible = null)
        {
            var result = await People(visible).Receipts(conversation, default);
            return Assert.IsAssignableFrom<IReadOnlyList<ConversationReceiptDto>>(result.Value);
        }
    }
}
