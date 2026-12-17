using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The one read a session handed a brainstorm makes: each field of it, the
/// asked count's two sources, each decision flag, and the limits on how far back
/// it reaches.
/// </summary>
public class IssueBrainstormControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ItCarriesTheBrief_TheDraftingColumn_AndTheKeysAlreadyFiled()
    {
        var h = await NewAsync();
        h.Project.FeedBrief = "Ideas for the reading side.";
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        await h.AddAsync("epic", "Second", filedFrom: brainstorm);
        await h.AddAsync("epic", "First", filedFrom: brainstorm);
        await h.AddAsync("epic", "By hand");

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal("Ideas for the reading side.", read.Brief);
        Assert.Equal(["AER-2", "AER-3"], read.Filed);
        Assert.Equal(h.Draft.Id, read.FileInto!.Id);
        Assert.Equal("Breakdown", read.FileInto.Name);
    }

    [Fact]
    public async Task TheDraftingColumn_IsTheFirstOneOnTheBoardThatIsNotTerminal_NotADeferredOneSortedBeforeIt()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchStatus { Name = "Shelf", SortOrder = 1, IsDeferred = true });
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal("Breakdown", read.FileInto!.Name);
    }

    [Fact]
    public async Task ABrainstormAPersonFiledByHand_AsksForTheProjectsBatchSize()
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");

        Assert.Equal(7, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Fact]
    public async Task TheAskedNumberOnTheCreatedEvent_WinsOverTheBatchSize()
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas", created: """{"type":"brainstorm","title":"Ideas","asked":4}""");

        Assert.Equal(4, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Theory]
    [InlineData("""{"type":"brainstorm"}""")]
    [InlineData("""{"asked":"four"}""")]
    [InlineData("""{"asked":0}""")]
    [InlineData("""{"asked":-2}""")]
    [InlineData("""{"asked":2.5}""")]
    [InlineData("""{"asked":null}""")]
    [InlineData("[3]")]
    [InlineData("3")]
    [InlineData("not json")]
    [InlineData("")]
    public async Task ACreatedPayloadThatDoesNotSayHowManyIdeas_MeansTheBatchSize(string payload)
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas", created: payload);

        Assert.Equal(7, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Fact]
    public async Task TheOpenEpics_AreTheProjectsTopLevelEpics_NotFinishedNotSetAside_NotItsChildren()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var open = await h.AddAsync("epic", "Open one");
        await h.AddAsync("epic", "Finished", status: h.Done);
        await h.AddAsync("epic", "Shelved", status: h.Shelf);
        var child = await h.AddAsync("epic", "Sub-epic", parent: open);
        await h.AddAsync("story", "A story", parent: open);
        await h.AddAsync("story", "A loose story");
        var inReview = await h.AddAsync("epic", "In review", status: h.Review);

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal(
            [("AER-2", "Open one", "Breakdown"), ("AER-" + inReview.Number, "In review", "Review")],
            read.OpenEpics.Select(e => (e.Key, e.Title, e.Column)));
        Assert.DoesNotContain(read.OpenEpics, e => e.Key == "AER-" + child.Number);
    }

    [Fact]
    public async Task OnlyTheProjectsOwnEpics_AreOpenEpics()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        h.Db.Add(new EfHatchIssue { ProjectId = other.Id, Number = 1, Type = "epic", Title = "Not ours", CreatedBy = "Nathan", StatusId = h.Draft.Id, Rank = 1, CreatedAt = Now, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        Assert.Empty((await h.ReadAsync(brainstorm)).OpenEpics);
    }

    [Fact]
    public async Task ADecision_ShowsWhetherAPersonPreApprovedMarkedOrDeferredTheEpic()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var approved = await h.AddAsync("epic", "Approved", filedFrom: earlier, preApproval: PreApprovalLevels.PreApproved);
        var designed = await h.AddAsync("epic", "Designed", filedFrom: earlier, design: true);
        var shelved = await h.AddAsync("epic", "Shelved", filedFrom: earlier, status: h.Shelf);
        var untouched = await h.AddAsync("epic", "Untouched", filedFrom: earlier);
        var express = await h.AddAsync("epic", "Express", filedFrom: earlier, preApproval: PreApprovalLevels.Express);
        var now = await h.AddAsync("brainstorm", "Now");

        var read = await h.ReadAsync(now);

        var decision = Assert.Single(read.Decisions);
        Assert.Equal(earlier.Key(), decision.Key);
        BrainstormDecisionEpicDto Of(EfHatchIssue i) => decision.Epics.Single(e => e.Key == i.Key());
        Assert.Equal((true, false, false), (Of(approved).PreApproved, Of(approved).MarkedForDesign, Of(approved).Deferred));
        Assert.Equal((false, true, false), (Of(designed).PreApproved, Of(designed).MarkedForDesign, Of(designed).Deferred));
        Assert.Equal((false, false, true), (Of(shelved).PreApproved, Of(shelved).MarkedForDesign, Of(shelved).Deferred));
        Assert.Equal((false, false, false), (Of(untouched).PreApproved, Of(untouched).MarkedForDesign, Of(untouched).Deferred));
        Assert.False(Of(express).PreApproved);
        Assert.Equal("Shelf", Of(shelved).Column);
        Assert.Equal("Approved", Of(approved).Title);
    }

    [Fact]
    public async Task ADecision_CarriesThePersonsNewestComment_AndNeverAKeysOrAQuestion()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        var quiet = await h.AddAsync("epic", "Nobody said", filedFrom: earlier);
        await h.CommentAsync(epic, "Too broad.", ActorKind.Person);
        await h.CommentAsync(epic, "Narrow it to one screen.", ActorKind.Person);
        await h.CommentAsync(epic, "Filed by the runner.", ActorKind.Key);
        await h.CommentAsync(epic, "Which screen?", ActorKind.Person, kind: EfHatchComment.Question);
        await h.CommentAsync(quiet, "A key's note.", ActorKind.Key);
        await h.CommentAsync(quiet, "The board's note.", null);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal("Narrow it to one screen.", decision.Epics.Single(e => e.Key == epic.Key()).PersonComment);
        Assert.Null(decision.Epics.Single(e => e.Key == quiet.Key()).PersonComment);
    }

    [Fact]
    public async Task ThePersonsComment_BeatsALaterKeysComment()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        await h.CommentAsync(epic, "Yes, but smaller.", ActorKind.Person);
        await h.CommentAsync(epic, "Noted by a runner.", ActorKind.Key);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal("Yes, but smaller.", Assert.Single(decision.Epics).PersonComment);
    }

    [Fact]
    public async Task OnlyTheLastThreeEarlierBrainstorms_AreRead_NewestFirst_AndNeverALaterOne()
    {
        var h = await NewAsync();
        var oldest = await h.AddAsync("brainstorm", "One");
        await h.AddAsync("epic", "From one", filedFrom: oldest);
        var two = await h.AddAsync("brainstorm", "Two");
        var three = await h.AddAsync("brainstorm", "Three");
        var four = await h.AddAsync("brainstorm", "Four");
        var now = await h.AddAsync("brainstorm", "Now");
        var later = await h.AddAsync("brainstorm", "Later");
        await h.AddAsync("epic", "From later", filedFrom: later);

        var read = await h.ReadAsync(now);

        Assert.Equal([four.Key(), three.Key(), two.Key()], read.Decisions.Select(d => d.Key));
        Assert.All(read.Decisions, d => Assert.Empty(d.Epics));
    }

    [Fact]
    public async Task AnEarlierBrainstormsEpics_AreOnlyItsTopLevelOnes()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        await h.AddAsync("epic", "A sub-epic", filedFrom: earlier, parent: epic);
        await h.AddAsync("story", "A story", filedFrom: earlier);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal([epic.Key()], decision.Epics.Select(e => e.Key));
    }

    [Fact]
    public async Task AnIssueThatIsNotABrainstorm_Is400WithASentence()
    {
        var h = await NewAsync();
        var epic = await h.AddAsync("epic", "An epic");

        var result = await h.Controller.GetBrainstorm(epic.Key(), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal($"{epic.Key()} is not a brainstorm", bad.Value);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller.GetBrainstorm("AER-404", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.GetBrainstorm("nonsense", default)).Result);
    }

    [Fact]
    public void ItIsOpenToAKeyAndToAPerson_AndItWritesNothing()
    {
        var guard = typeof(IssueBrainstormController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
        Assert.Equal(PersonRole.User, guard.Minimum);
        Assert.Equal(
            ["HttpGetAttribute"],
            typeof(IssueBrainstormController).GetMethods()
                .Where(m => m.DeclaringType == typeof(IssueBrainstormController))
                .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), inherit: false))
                .Select(a => a.GetType().Name));
    }

    [Fact]
    public async Task ReadingItWritesNoRowAndNoEvent()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var events = await h.Db.IssueEvents.CountAsync();
        var comments = await h.Db.Comments.CountAsync();

        await h.ReadAsync(brainstorm);

        Assert.Equal(events, await h.Db.IssueEvents.CountAsync());
        Assert.Equal(comments, await h.Db.Comments.CountAsync());
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        var draft = new EfHatchStatus { Name = "Breakdown", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "Review", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 30, IsTerminal = true };
        var shelf = new EfHatchStatus { Name = "Shelf", SortOrder = 40, IsDeferred = true };
        db.AddRange(draft, review, done, shelf);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            Project = project,
            Draft = draft,
            Review = review,
            Done = done,
            Shelf = shelf,
            Controller = new IssueBrainstormController(db),
        };
    }

    private sealed class Harness
    {
        private int _number;

        public required HatchContext Db { get; init; }

        public required EfHatchProject Project { get; init; }

        public required EfHatchStatus Draft { get; init; }

        public required EfHatchStatus Review { get; init; }

        public required EfHatchStatus Done { get; init; }

        public required EfHatchStatus Shelf { get; init; }

        public required IssueBrainstormController Controller { get; init; }

        public async Task<EfHatchIssue> AddAsync(
            string type, string title, EfHatchIssue? filedFrom = null, EfHatchIssue? parent = null,
            EfHatchStatus? status = null, int? preApproval = null, bool design = false, string? created = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = Project.Id,
                Number = ++_number,
                Type = type,
                Title = title,
                CreatedBy = "Nathan",
                StatusId = (status ?? Draft).Id,
                Rank = _number,
                FiledFromId = filedFrom?.Id,
                ParentId = parent?.Id,
                PreApproval = preApproval,
                Design = design,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            if (created is not null)
                issue.Events.Add(new EfHatchIssueEvent { Actor = "the board", Kind = EfHatchIssueEvent.Created, Payload = created, At = Now });
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task CommentAsync(EfHatchIssue issue, string body, string? authorKind, string kind = EfHatchComment.Note)
        {
            Db.Add(new EfHatchComment { IssueId = issue.Id, Author = "someone", Body = body, AuthorKind = authorKind, Kind = kind, CreatedAt = Now });
            await Db.SaveChangesAsync();
        }

        public async Task<BrainstormDto> ReadAsync(EfHatchIssue issue)
        {
            var result = await Controller.GetBrainstorm(issue.Key(), default);
            return result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");
        }
    }
}

internal static class BrainstormTestIssueExtensions
{
    public static string Key(this EfHatchIssue issue) => $"AER-{issue.Number}";
}
