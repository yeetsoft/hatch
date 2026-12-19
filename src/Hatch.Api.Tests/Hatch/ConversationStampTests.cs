using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A turn of a conversation can write the board, and the board stamps what it writes (HA-3705). The stamp is a header
/// anyone can send, so the board keeps it only where the conversation's runner key is the calling key; anything else is
/// dropped and the call goes through unstamped, never refused.
/// </summary>
public class ConversationStampTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheKeysOwnConversation_StampsACreatedAndACommentedEvent_AndTheHistoryNamesThePerson()
    {
        var h = new Harness();
        var ada = h.Actors.AddPerson("Ada");
        var conversation = h.Conversation(h.Nimbus, ada.Id);

        var key = await h.WriteAsync(h.Nimbus, conversation.ToString());

        var events = await h.EventsAsync(key);
        var created = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.Created);
        var commented = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.Commented);
        Assert.All(new[] { created, commented }, e => Assert.Equal(("Nimbus", "Ada"), (e.Actor, e.For)));

        foreach (var row in await h.Rows(key))
            Assert.Equal((conversation, ada.Id), (row.ConversationId, row.ForPersonId));

        // The name rides out; the conversation's id never does.
        Assert.DoesNotContain(conversation.ToString(), JsonSerializer.Serialize(events), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task APersonsRename_ShowsInTheHistoryAtOnce_BecauseTheNameIsNotStored()
    {
        var h = new Harness();
        var ada = h.Actors.AddPerson("Ada");
        var key = await h.WriteAsync(h.Nimbus, h.Conversation(h.Nimbus, ada.Id).ToString());

        h.Actors.Live.Clear();
        h.Actors.AddPerson("Ada Lovelace", ada.Id);

        Assert.All(await h.EventsAsync(key), e => Assert.Equal("Ada Lovelace", e.For));
    }

    [Fact]
    public async Task AnotherKeysConversation_ARandomGuid_NoHeader_AndAJunkHeader_StampNothing_AndStillSucceed()
    {
        var h = new Harness();
        var ada = h.Actors.AddPerson("Ada");
        var theirs = h.Conversation(h.Other, ada.Id);

        foreach (var header in new[] { theirs.ToString(), Guid.NewGuid().ToString(), null, "not-a-guid", "" })
        {
            var key = await h.WriteAsync(h.Nimbus, header);

            Assert.All(await h.Rows(key), row => Assert.Equal((null, null), (row.ConversationId, row.ForPersonId)));
            Assert.All(await h.EventsAsync(key), e => Assert.Null(e.For));
        }
    }

    [Fact]
    public async Task ACallWithNoKey_StampsNothing_EvenWithAConversationsId()
    {
        var h = new Harness();
        var conversation = h.Conversation(h.Nimbus, h.Actors.AddPerson("Ada").Id);

        var key = await h.WriteAsync(null, conversation.ToString());

        Assert.All(await h.Rows(key), row => Assert.Equal((null, null), (row.ConversationId, row.ForPersonId)));
    }

    [Fact]
    public async Task WithTheWallOff_TheEventsCarryTheConversation_AndNoPerson()
    {
        var h = new Harness();
        var conversation = h.Conversation(h.Nimbus, person: null);

        var key = await h.WriteAsync(h.Nimbus, conversation.ToString());

        Assert.All(await h.Rows(key), row => Assert.Equal((conversation, (Guid?)null), (row.ConversationId, row.ForPersonId)));
        var events = await h.EventsAsync(key);
        Assert.All(events, e => Assert.Null(e.For));
        Assert.DoesNotContain(conversation.ToString(), JsonSerializer.Serialize(events), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AContextBuiltByHand_HasNoRequest_AndStampsNothing()
    {
        var h = new Harness();
        await using var db = h.Open(request: null);
        var issue = new EfHatchIssue { ProjectId = h.ProjectId, Number = 99, Type = "task", Title = "by hand", StatusId = await db.Statuses.Select(x => x.Id).FirstAsync(), Rank = 1, CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now };
        issue.Events.Add(new EfHatchIssueEvent { Actor = "x", Kind = EfHatchIssueEvent.Created, At = Now });
        db.Add(issue);
        await db.SaveChangesAsync();

        var row = await db.IssueEvents.AsNoTracking().SingleAsync();
        Assert.Equal((null, null), (row.ConversationId, row.ForPersonId));
    }

    private sealed class Harness
    {
        private readonly DbContextOptions<HatchContext> options =
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        private readonly FakeTimeProvider time = new(Now);

        public StubActorDirectory Actors { get; } = new();

        public EfApiKey Nimbus { get; } = new() { Id = Guid.NewGuid(), Name = "Nimbus", Prefix = "nimbus", Hash = [1], CreatedAt = Now };

        public EfApiKey Other { get; } = new() { Id = Guid.NewGuid(), Name = "Other", Prefix = "other", Hash = [2], CreatedAt = Now };

        public int ProjectId { get; }

        public Harness()
        {
            using var db = new HatchContext(options);
            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            db.Add(project);
            db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
            db.SaveChanges();
            ProjectId = project.Id;
        }

        public HatchContext Open(RequestScope? request) => new(options, request);

        /// <summary>A conversation on <paramref name="runner"/>'s key, for <paramref name="person"/> or no one.</summary>
        public Guid Conversation(EfApiKey runner, Guid? person)
        {
            using var db = new HatchContext(options);
            var conversation = new EfHatchConversation
            {
                Id = Guid.NewGuid(), PersonId = person, ApiKeyId = runner.Id, CreatedAt = Now, UpdatedAt = Now,
            };
            db.Add(conversation);
            db.SaveChanges();
            return conversation.Id;
        }

        /// <summary>
        /// One call as <paramref name="caller"/>, naming <paramref name="header"/>: the filter's rule, then a ticket filed and
        /// commented on through the real controllers. The ticket's key.
        /// </summary>
        public async Task<string> WriteAsync(EfApiKey? caller, string? header)
        {
            var scope = new RequestScope();
            await using var db = Open(scope);
            var identity = new StubCallerIdentity { ApiKey = caller };

            var http = new DefaultHttpContext();
            if (header is not null) http.Request.Headers[ConversationStamps.Header] = header;
            await ConversationStamps.ResolveAsync(http, identity, db, scope, default);

            var issues = new IssuesController(
                db, new RankService(db), Actors, TestClaims.With(), identity, time, new ProjectAccess(db, Actors));
            var created = Assert.IsType<CreatedAtActionResult>(
                (await issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default)).Result);
            var key = ((IssueDto)created.Value!).Key;

            var thread = new IssueThreadController(db, identity, time);
            var commented = await thread.AddComment(key, new CommentCreateRequest("hello"), default);
            Assert.True(commented.Result is null or CreatedAtActionResult or CreatedResult or OkObjectResult, "the comment was refused");
            return key;
        }

        public async Task<IReadOnlyList<EfHatchIssueEvent>> Rows(string key)
        {
            await using var db = Open(null);
            IssueKey.TryParse(key, out var projectKey, out var number);
            var id = await db.Issues.AsNoTracking().WithKey(projectKey, number).Select(i => i.Id).SingleAsync();
            return await db.IssueEvents.AsNoTracking().Where(e => e.IssueId == id).ToListAsync();
        }

        /// <summary>What a client reads of the history: the controller's own answer.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key)
        {
            await using var db = Open(new RequestScope());
            var thread = new IssueThreadController(db, new StubCallerIdentity(), time, actors: Actors);
            return (await thread.GetEvents(key, default)).Value!;
        }
    }
}
