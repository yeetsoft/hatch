using System.Globalization;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Posting a room's flow report now (HA-3749): the body and room it refuses, what the two velocity lines
/// say and that they equal the velocity route's, which tickets it lists as stuck and how many, the goose
/// being off, a quiet board, that it is queued once to that room, and that nothing in a title is read as
/// Slack markup. The gate (admin, person-only) is held by <see cref="ChatFlowReportKeyRefusalTests"/>;
/// here the controller is called directly on the in-memory provider, with the stuck read going through a
/// real service scope as it does in the host.
/// </summary>
public class ChatFlowReportPostTests
{
    private const string Origin = "https://hatch.example.test";

    private sealed class World
    {
        public required GooseStuckCheckTests.Harness G { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public required int Aer { get; init; }
        public required int Ops { get; init; }
        public int SaveCount { get; set; }

        /// <summary>The printer every controller this world makes draws its charts with.</summary>
        public StubReportPrinter Printer { get; } = new();

        /// <summary>What each child scope's request scope held when the stuck list was resolved from it.</summary>
        public List<VisibleProjects?> ScopesSeen { get; } = [];

        public HatchContext Db => G.Db;
        public DateTimeOffset Now => G.Time.GetUtcNow();

        public IServiceScopeFactory Scopes()
        {
            var services = new ServiceCollection();
            services.AddScoped<RequestScope>();
            services.AddScoped(sp => new HatchContext(G.DbOptions, sp.GetRequiredService<RequestScope>()));
            services.AddScoped(sp =>
            {
                ScopesSeen.Add(sp.GetRequiredService<RequestScope>().Current);
                return G.NewStuckList(sp.GetRequiredService<HatchContext>());
            });

            return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        }

        public FlowPoster Flow(string? origin = Origin, int? stuckMinutes = null) =>
            new(G.DbOptions, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = origin })), Scopes(),
                Options.Create(new HatchOptions { GooseStuckMinutes = stuckMinutes ?? 60 }));

        public ChatFlowReportController Controller(HatchContext? db = null, string? origin = Origin, int? stuckMinutes = null)
        {
            db ??= G.Db;
            var poster = new ReportPoster(
                db, G.DbOptions, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = origin })), new StubActorDirectory(), G.Time);

            return new ChatFlowReportController(
                db, new MeScopeTests.StubCaller(null, null, null), G.Time, new ChatOutbox(db, G.Time), poster, Flow(origin, stuckMinutes),
                new FlowChartFile(G.DbOptions, Printer), NullLogger<ChatFlowReportController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
        }

        /// <summary>The controller as a caller who sees only these projects has it.</summary>
        public ChatFlowReportController Scoped(params int[] visible) => Controller(ScopeSeed.Request(G.DbOptions, ScopeSeed.Only(visible)));

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null, bool all = false) =>
            Seed.RoomAsync(WorkspaceId, channel, all, all, all, all, allProjects, chosen);

        public ReportsController Reports() => new(G.Db, new StubActorDirectory(), TestClaims.With(), G.Time);

        /// <summary>An issue that shipped: closed into the done column at <paramref name="closedAt"/>, filed at <paramref name="created"/>.</summary>
        public async Task<EfHatchIssue> ShipAsync(
            int project, DateTimeOffset closedAt, string type = "task", DateTimeOffset? created = null, long? parentId = null)
        {
            var issue = Issue(project, type, "shipped", G.Done, created ?? Now.AddDays(-20), parentId);
            issue.ClosedAt = closedAt;
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();

            return issue;
        }

        public async Task MovedAsync(EfHatchIssue issue, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = at });
            await Db.SaveChangesAsync();
        }

        private int number = 1000;

        public EfHatchIssue Issue(int project, string type, string title, int status, DateTimeOffset created, long? parentId = null) => new()
        {
            ProjectId = project, Number = ++number, Type = type, Title = title, Description = "", StatusId = status, Rank = number,
            ParentId = parentId, CreatedBy = "test", CreatedAt = created, UpdatedAt = created,
        };

        /// <summary>A task in progress with an open question, in <paramref name="project"/>, first seen stuck <paramref name="ago"/> before now.</summary>
        public async Task<EfHatchIssue> StuckAsync(int project, TimeSpan ago, string title = "stuck one")
        {
            var issue = Issue(project, "task", title, G.InProgress, Now.AddDays(-20));
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            Db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = "runner", Body = "Which way?", Kind = EfHatchComment.Question, CreatedAt = Now });
            Db.GooseSightings.Add(new EfHatchGooseSighting
            {
                Check = "stuck", Subject = KeyOf(issue), Token = "stuck", ProjectId = project, BeganAt = Now - ago,
            });
            await Db.SaveChangesAsync();

            return issue;
        }

        public string KeyOf(EfHatchIssue issue) =>
            $"{(issue.ProjectId == Aer ? "AER" : "OPS")}-{issue.Number}";

        /// <summary>A task in the board's first column with an open question and a sighting well past the bound: never stuck.</summary>
        public async Task<EfHatchIssue> DraftAsync(int project, TimeSpan ago, string title = "draft one")
        {
            var issue = Issue(project, "task", title, G.Todo, Now.AddDays(-20));
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            Db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = "runner", Body = "Which way?", Kind = EfHatchComment.Question, CreatedAt = Now });
            Db.GooseSightings.Add(new EfHatchGooseSighting
            {
                Check = "stuck", Subject = KeyOf(issue), Token = "stuck", ProjectId = project, BeganAt = Now - ago,
            });
            await Db.SaveChangesAsync();

            return issue;
        }
    }

    /// <summary>A workspace bound to the goose harness's project and a second, and the clock at the harness's now.</summary>
    private static async Task<World> NewAsync()
    {
        var g = new GooseStuckCheckTests.Harness();
        var seed = new ChatOutboxSeed(g.Db, g.Time.GetUtcNow());
        var ops = await seed.ProjectAsync("OPS");
        var workspace = await seed.WorkspaceAsync("TACME", g.ProjectId, ops);
        var world = new World { G = g, Seed = seed, WorkspaceId = workspace, Aer = g.ProjectId, Ops = ops };
        g.Db.SavedChanges += (_, _) => world.SaveCount++;

        return world;
    }

    private static ChatFlowReportPostRequest Body(int? everyHours = 4, string? timeZone = "Europe/Berlin") => new(everyHours, timeZone);

    private static Task<List<EfHatchChatMessageFile>> FilesAsync(World w) => w.Db.ChatMessageFiles.AsNoTracking().ToListAsync();

    private static async Task<ChatReportPostedDto> PostedAsync(ChatFlowReportController c, int room, ChatFlowReportPostRequest body)
    {
        var result = await c.PostFlowReport(room, body, default);

        return result.Value ?? throw new InvalidOperationException($"expected an answer, got {result.Result?.GetType().Name}");
    }

    private static async Task<List<EfHatchChatMessage>> FlowsAsync(World w) =>
        await w.Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().Where(m => m.Kind == "flow").OrderBy(m => m.Id).ToListAsync();

    private static async Task<ChatMessageContent> PostedContentAsync(World w, int room, ChatFlowReportPostRequest? body = null, ChatFlowReportController? c = null)
    {
        var posted = await PostedAsync(c ?? w.Controller(), room, body ?? Body());
        Assert.True(posted.Queued, posted.Reason);

        return ChatMessageContent.Read((await FlowsAsync(w)).Last().Content)!;
    }

    // ---- What is queued ----

    [Fact]
    public async Task APost_QueuesOneFlowMessage_ToThatRoom_AsOneMessageAndOneSubject()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), room, Body());

        Assert.Equal(new ChatReportPostedDto(true), posted);
        Assert.Equal("""{"queued":true}""", JsonSerializer.Serialize(posted, JsonSerializerOptions.Web));
        Assert.Equal(1, w.SaveCount);

        var message = Assert.Single(await FlowsAsync(w));
        Assert.Equal((room, w.WorkspaceId), (message.RoomId, message.WorkspaceId));
        Assert.Null(message.LinkId);
        Assert.Null(message.ProjectId);
        Assert.Equal((1, 0), (message.Revision, message.SentRevision));
        Assert.Matches($@"^flow:now:{room}:[0-9a-f]{{32}}$", message.Subject);
        Assert.Equal(message.Subject, Assert.Single(await w.Db.ChatSubjects.AsNoTracking().Where(s => s.Kind == "flow").ToListAsync()).Subject);
        Assert.Empty(await w.Db.ChatMessages.IgnoreQueryFilters().Where(m => m.Kind != "flow").ToListAsync());

        // Thirteen o'clock in Berlin in December is twelve UTC, the harness's now; four hours back is nine.
        Assert.Equal("Flow · Hatch and OPS · 09:00 – 13:00", ChatMessageContent.Read(message.Content)!.Title);
    }

    [Fact]
    public async Task ASecondPost_IsAnotherMessage_AndNeverEditsTheFirst()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body());
        await PostedAsync(w.Controller(), room, Body(everyHours: 1));

        var both = await FlowsAsync(w);
        Assert.Equal(2, both.Count);
        Assert.NotEqual(both[0].Subject, both[1].Subject);
        Assert.All(both, m => Assert.Equal(1, m.Revision));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRoomsSwitches_DoNotDecideIt_AndOnlyThatRoomHearsIt(bool every)
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var asked = await w.RoomAsync("asked", all: every);
        await w.RoomAsync("other", all: true);

        Assert.True((await PostedAsync(w.Controller(), asked, Body())).Queued);
        Assert.Equal(asked, Assert.Single(await FlowsAsync(w)).RoomId);
    }

    [Fact]
    public async Task AnOmittedPeriod_IsFourHours()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room, Body(everyHours: null));

        Assert.Equal("Flow · Hatch and OPS · 09:00 – 13:00", content.Title);
        Assert.Contains(content.Lines, l => l.Contains("in the last 4 hours") && l.Contains("per 4 hours"));
    }

    [Fact]
    public async Task TheOutbox_RefusesAFlowReportToEveryoneButOneRoom_AndToAnyProject()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        var outbox = new ChatOutbox(w.Db, w.G.Time);
        var content = new ChatMessageContent("Flow", null, [], []);

        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueAsync(ChatMessageKind.Flow, "flow:1", w.Aer, content, default));
        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueForProjectsAsync(ChatMessageKind.Flow, "flow:2", [w.Aer], content, default));
        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueToRoomAsync(ChatMessageKind.Flow, "flow:3", room, content, default, projectId: w.Aer));
        Assert.Empty(await FlowsAsync(w));

        await outbox.QueueToRoomAsync(ChatMessageKind.Flow, "flow:4", room, content, default);
        await w.Db.SaveChangesAsync();
        Assert.Equal("flow", Assert.Single(await FlowsAsync(w)).Kind);
    }

    // ---- The body ----

    [Theory]
    [InlineData(0, "Europe/Berlin", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    [InlineData(5, "Europe/Berlin", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    [InlineData(48, "Europe/Berlin", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    [InlineData(4, null, "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(4, "", "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(4, "Mars/Olympus_Mons", "the server does not know a time zone called Mars/Olympus_Mons")]
    // Only the first that fails is said: everyHours, then the zone.
    [InlineData(7, "Mars/Olympus_Mons", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    public async Task EachBadField_IsABadRequest_ThatSaysWhatIsWrong_AndQueuesNothing(int everyHours, string? timeZone, string sentence)
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        var result = await w.Controller().PostFlowReport(room, new ChatFlowReportPostRequest(everyHours, timeZone), default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await FlowsAsync(w));
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(24)]
    public async Task EveryAllowedPeriod_IsAccepted(int everyHours)
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        Assert.True((await PostedAsync(w.Controller(), room, Body(everyHours))).Queued);
    }

    // ---- The room ----

    [Fact]
    public async Task ARoomThatCarriesNoProject_IsAConflict_AnUnknownOneNotFound_AndAHiddenOneNotFound()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Ops, TimeSpan.FromHours(3));
        var none = await w.RoomAsync("none", allProjects: false);
        var bare = await w.Seed.WorkspaceAsync("TBARE");
        var unbound = await w.Seed.RoomAsync(bare, "unbound");
        var hidden = await w.RoomAsync("hidden", allProjects: false, chosen: [w.Ops]);
        var scoped = w.Scoped(w.Aer);

        foreach (var room in new[] { none, unbound })
            Assert.Equal("This room carries no project.", Assert.IsType<ConflictObjectResult>((await w.Controller().PostFlowReport(room, Body(), default)).Result).Value);

        Assert.IsType<NotFoundResult>((await w.Controller().PostFlowReport(404, Body(), default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PostFlowReport(hidden, Body(), default)).Result);

        // In that order: unknown, then none, then hidden.
        Assert.IsType<NotFoundResult>((await scoped.PostFlowReport(404, Body(), default)).Result);
        Assert.IsType<ConflictObjectResult>((await scoped.PostFlowReport(none, Body(), default)).Result);
        Assert.Empty(await FlowsAsync(w));
    }

    [Fact]
    public async Task ACallerWhoSeesOneProject_PostsTheRoomsWholeReport_BlockersIncluded()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(2), "ours");
        await w.StuckAsync(w.Ops, TimeSpan.FromHours(3), "theirs");
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room, c: w.Scoped(w.Aer));

        Assert.Contains(content.Lines, l => l.Contains("ours"));
        Assert.Contains(content.Lines, l => l.Contains("theirs"));
        Assert.Contains("Cannot move without a person: 2", content.Lines);
        // The stuck list was resolved from a scope that sees every project.
        Assert.NotEmpty(w.ScopesSeen);
        Assert.All(w.ScopesSeen, seen => Assert.Same(VisibleProjects.Everything, seen));
    }

    // ---- The velocity lines ----

    private static string Mean(double mean) => mean == 0 ? "none" : mean.ToString("0.0", CultureInfo.InvariantCulture);

    [Fact]
    public async Task TheVelocityLines_EqualTheVelocityRoute_ForTheSameProjectsPeriodAndWeek()
    {
        var w = await NewAsync();
        // In the last four hours: two increments, one epic with a child (an epic, not an increment) and its child.
        await w.ShipAsync(w.Aer, w.Now.AddHours(-1));
        await w.ShipAsync(w.Ops, w.Now.AddHours(-3));
        var epic = await w.ShipAsync(w.Aer, w.Now.AddHours(-2), "epic");
        await w.ShipAsync(w.Aer, w.Now.AddHours(-2), parentId: epic.Id);
        // Earlier in the week, and one before it.
        await w.ShipAsync(w.Aer, w.Now.AddDays(-2));
        await w.ShipAsync(w.Ops, w.Now.AddDays(-5), "epic");
        await w.ShipAsync(w.Aer, w.Now.AddDays(-9));
        await w.MovedAsync(epic, w.Now.AddHours(-2));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        var read = (await w.Reports().GetVelocity(
            w.Now.AddDays(-7).ToString("O"), w.Now.ToString("O"), ["AER", "OPS"], 240, default)).Value!;
        var last = read.Buckets[^1];
        Assert.Equal(
            $"Increments shipped: {last.Increments} in the last 4 hours · {Mean(read.MeanPerBucket.Increments)} per 4 hours over the last 7 days",
            content.Lines[0]);
        Assert.Equal(
            $"Epics shipped: {last.Epics} in the last 4 hours · {Mean(read.MeanPerBucket.Epics)} per 4 hours over the last 7 days",
            content.Lines[1]);
        // Not a restatement of the route in the test: three increments and one epic shipped in the last period.
        Assert.Equal((3, 1), (last.Increments, last.Epics));
    }

    [Fact]
    public async Task AYoungBoard_IsClampedToItsFirstTicket_AsTheRouteIsAndTheMeanIsNotOverTheWholeWeek()
    {
        var w = await NewAsync();
        var created = w.Now.AddDays(-1);
        await w.ShipAsync(w.Aer, w.Now.AddHours(-1), created: created);
        await w.ShipAsync(w.Aer, w.Now.AddHours(-8), created: created);
        await w.ShipAsync(w.Aer, w.Now.AddHours(-20), created: created);
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-30), created: created), w.Now.AddHours(-30));
        var room = await w.RoomAsync("only", allProjects: false, chosen: [w.Aer]);

        var content = await PostedContentAsync(w, room, Body(6));

        var read = (await w.Reports().GetVelocity(
            w.Now.AddDays(-7).ToString("O"), w.Now.ToString("O"), ["AER"], 360, default)).Value!;
        Assert.Equal(created, read.From);
        Assert.Equal(
            $"Increments shipped: {read.Buckets[^1].Increments} in the last 6 hours · {Mean(read.MeanPerBucket.Increments)} per 6 hours over the last 7 days",
            content.Lines[0]);
        // Three over the day's four periods: 0.8, not three over a week's twenty-eight. The one closed before the board began is not counted.
        Assert.Equal("Increments shipped: 1 in the last 6 hours · 0.8 per 6 hours over the last 7 days", content.Lines[0]);
    }

    [Fact]
    public async Task OnlyTheRoomsProjects_AreCounted()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        await w.MovedAsync(await w.ShipAsync(w.Ops, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        await w.ShipAsync(w.Ops, w.Now.AddHours(-2));
        var ours = await w.RoomAsync("ours", allProjects: false, chosen: [w.Aer]);
        var theirs = await w.RoomAsync("theirs", allProjects: false, chosen: [w.Ops]);

        Assert.StartsWith("Increments shipped: 1 in the last 4 hours", (await PostedContentAsync(w, ours)).Lines[0]);
        Assert.StartsWith("Increments shipped: 2 in the last 4 hours", (await PostedContentAsync(w, theirs)).Lines[0]);
    }

    [Fact]
    public async Task ACountOfNothing_AndAMeanOfNothing_ReadNone()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(2));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        Assert.Equal("Increments shipped: none in the last 4 hours · none per 4 hours over the last 7 days", content.Lines[0]);
        Assert.Equal("Epics shipped: none in the last 4 hours · none per 4 hours over the last 7 days", content.Lines[1]);
    }

    // ---- What cannot move ----

    [Fact]
    public async Task TheStuckLines_AreTheGoosesList_ForTheRoomsProjects_LongestFirst_WithItsReasons()
    {
        var w = await NewAsync();
        var newer = await w.StuckAsync(w.Aer, TimeSpan.FromMinutes(75), "newer");
        var older = await w.StuckAsync(w.Aer, TimeSpan.FromHours(3) + TimeSpan.FromMinutes(10), "older");
        var under = await w.StuckAsync(w.Aer, TimeSpan.FromMinutes(20), "under the bound");
        var elsewhere = await w.StuckAsync(w.Ops, TimeSpan.FromHours(5), "in another project");
        var room = await w.RoomAsync("ours", allProjects: false, chosen: [w.Aer]);

        var content = await PostedContentAsync(w, room);

        var goose = await w.G.NewStuckList().ReadAsync(default);
        var reasons = goose!.Rows.ToDictionary(r => r.Key, r => r.Reason);
        Assert.Contains(w.KeyOf(elsewhere), reasons.Keys);

        Assert.Equal(
            [
                "Cannot move without a person: 2",
                $"• {w.KeyOf(older)} older · {reasons[w.KeyOf(older)]} · 3h 10m",
                $"• {w.KeyOf(newer)} newer · {reasons[w.KeyOf(newer)]} · 1h 15m",
            ],
            content.Lines.Skip(2).ToList());
        Assert.DoesNotContain(content.Lines, l => l.Contains(w.KeyOf(elsewhere)) || l.Contains(w.KeyOf(under)));
    }

    [Fact]
    public async Task ElevenStuck_ShowTenAndAndOneMore()
    {
        var w = await NewAsync();
        for (var i = 0; i < 11; i++) await w.StuckAsync(w.Aer, TimeSpan.FromHours(2) + TimeSpan.FromMinutes(i), $"stuck {i}");
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        Assert.Equal("Cannot move without a person: 11", content.Lines[2]);
        Assert.Equal(10, content.Lines.Count(l => l.StartsWith("• ", StringComparison.Ordinal)));
        Assert.Equal("and 1 more", content.Lines[^1]);
        // Longest stuck first: the one left out is the shortest.
        Assert.DoesNotContain(content.Lines, l => l.Contains("stuck 0 "));
        Assert.Contains(content.Lines, l => l.Contains("stuck 10 "));
    }

    [Fact]
    public async Task NothingStuck_SaysSo()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        Assert.Equal("Nothing is stuck.", Assert.Single(content.Lines.Skip(2)));
    }

    [Fact]
    public async Task AFirstColumnTicket_IsNotInTheFlowReport()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        await w.DraftAsync(w.Aer, TimeSpan.FromHours(5));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        Assert.Equal("Nothing is stuck.", Assert.Single(content.Lines.Skip(2)));
    }

    [Fact]
    public async Task AFirstColumnTicket_IsNotInTheFlowReport_AndALaterColumnTicketStillIs()
    {
        var w = await NewAsync();
        await w.DraftAsync(w.Aer, TimeSpan.FromHours(5), "draft one");
        var later = await w.StuckAsync(w.Aer, TimeSpan.FromHours(2), "later one");
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        var goose = await w.G.NewStuckList().ReadAsync(default);
        var reason = goose!.Rows.Single(r => r.Key == w.KeyOf(later)).Reason;

        Assert.Equal(
            ["Cannot move without a person: 1", $"• {w.KeyOf(later)} later one · {reason} · 2h 0m"],
            content.Lines.Skip(2).ToList());
        Assert.DoesNotContain(content.Lines, l => l.Contains("draft one"));
    }

    [Fact]
    public async Task AMessagePastTheBound_DropsStuckLinesFromTheEnd_AndKeepsTheRest()
    {
        var w = await NewAsync();
        for (var i = 0; i < 11; i++)
            await w.StuckAsync(w.Aer, TimeSpan.FromHours(2) + TimeSpan.FromMinutes(i), $"{new string('x', 380)} {i:00}");
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        Assert.True(SlackChatProvider.Format(content, int.MaxValue).Length <= SlackChatProvider.MaxBlockTextLength);
        var listed = content.Lines.Count(l => l.StartsWith("• ", StringComparison.Ordinal));
        Assert.InRange(listed, 1, 9);
        // The first listed are the longest stuck; the end gives way, and says how many.
        Assert.EndsWith($"and {11 - listed} more", content.Lines[^1]);
        Assert.Contains(content.Lines, l => l.Contains(" 10 ·"));
        Assert.StartsWith("Flow · ", content.Title);
        Assert.StartsWith("Increments shipped:", content.Lines[0]);
        Assert.StartsWith("Epics shipped:", content.Lines[1]);
        Assert.Equal("Cannot move without a person: 11", content.Lines[2]);
    }

    [Fact]
    public async Task AGooseBoundOfZero_SaysTheGooseIsNotCounting_AndReadsNoStuckList()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(5));
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room, c: w.Controller(stuckMinutes: 0));

        Assert.Equal("The goose is not counting stuck tickets.", Assert.Single(content.Lines.Skip(2)));
        Assert.Empty(w.ScopesSeen);
    }

    // ---- A quiet board ----

    [Fact]
    public async Task ABoardWithNoMoveInFortyEightHours_AndNothingStuck_QueuesNothing_AndSaysSo()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddDays(-3)), w.Now.AddHours(-49));
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), room, Body());

        Assert.False(posted.Queued);
        Assert.Equal("Nothing moved in this room's projects in the last 48 hours, and nothing is stuck.", posted.Reason);
        Assert.Equal(0, w.SaveCount);
        Assert.Empty(await FlowsAsync(w));
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task AMoveInTheLastFortyEightHours_Posts_AndSoDoesAStuckTicketWithNoMove()
    {
        var w = await NewAsync();
        var moved = await w.RoomAsync("moved", allProjects: false, chosen: [w.Aer]);
        var stuck = await w.RoomAsync("stuck", allProjects: false, chosen: [w.Ops]);
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddDays(-3)), w.Now.AddHours(-47));
        await w.StuckAsync(w.Ops, TimeSpan.FromHours(2));

        Assert.True((await PostedAsync(w.Controller(), moved, Body())).Queued);
        Assert.True((await PostedAsync(w.Controller(), stuck, Body())).Queued);
    }

    [Fact]
    public async Task AMoveInAProjectTheRoomDoesNotCarry_DoesNotCount()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Ops, w.Now.AddHours(-1)), w.Now.AddHours(-1));
        var room = await w.RoomAsync("ours", allProjects: false, chosen: [w.Aer]);

        Assert.False((await PostedAsync(w.Controller(), room, Body())).Queued);
    }

    [Fact]
    public async Task WithTheGooseOff_OnlyAMoveKeepsTheBoardFromBeingQuiet()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(5));
        var room = await w.RoomAsync();

        Assert.False((await PostedAsync(w.Controller(stuckMinutes: 0), room, Body())).Queued);

        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));

        Assert.True((await PostedAsync(w.Controller(stuckMinutes: 0), room, Body())).Queued);
    }

    // ---- The charts ----

    private static async Task<World> MovedBoardAsync()
    {
        var w = await NewAsync();
        await w.MovedAsync(await w.ShipAsync(w.Aer, w.Now.AddHours(-1)), w.Now.AddHours(-1));

        return w;
    }

    private static PrintedFlow FlowOf(StubReportPrinter printer) =>
        Assert.IsType<PrintedFlow>(Assert.Single(printer.HandedPictures).Job.Data);

    [Fact]
    public async Task APost_CarriesOnePicture_OfTheFourHourAndTwoDayCharts_EndingWhereThePostEnds()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        Assert.True((await PostedAsync(w.Controller(), room, Body())).Queued);

        // The message and its picture land in one save.
        Assert.Equal(1, w.SaveCount);
        var message = Assert.Single(await FlowsAsync(w));
        var file = Assert.Single(await FilesAsync(w));
        Assert.Equal((message.Id, w.WorkspaceId), (file.MessageId, file.WorkspaceId));
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"Flow charts {w.Now:yyyy-MM-dd}.png"), file.FileName);
        Assert.Equal(StubReportPrinter.Png, file.Bytes);
        Assert.Equal((null, null, 0, null), (file.PendingSince, file.DroppedAt, file.Attempts, file.LastRefusal));

        var (job, zone, width) = Assert.Single(w.Printer.HandedPictures);
        Assert.Equal(("/flow/print", "__hatchFlow", "Europe/Berlin", 1200), (job.PagePath, job.WindowProperty, zone, width));
        Assert.Empty(w.Printer.Handed);
        Assert.Empty(w.Printer.HandedJobs);

        var flow = FlowOf(w.Printer);
        Assert.Equal(["Last 4 hours", "Last 2 days"], flow.Charts.Select(c => c.Title));
        Assert.Equal(60, flow.OffsetMinutes);
        Assert.Equal(w.Now.ToString("o", CultureInfo.InvariantCulture), flow.Written);
        Assert.All(flow.Charts, c => Assert.Equal(w.Now, c.Answer.To));
        Assert.Equal(await w.Db.Statuses.CountAsync(), flow.Statuses.Count);
    }

    [Fact]
    public async Task IncludeWeek_AddsTheSevenDayChart_AfterTheOthers()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();

        Assert.True((await PostedAsync(w.Controller(), room, Body() with { IncludeWeek = true })).Queued);

        var flow = FlowOf(w.Printer);
        Assert.Equal(["Last 4 hours", "Last 2 days", "Last 7 days"], flow.Charts.Select(c => c.Title));
    }

    [Fact]
    public async Task EachChart_IsWhatTheCumulativeFlowRouteAnswers_ForTheRoomsProjects()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body() with { IncludeWeek = true });

        var flow = FlowOf(w.Printer);
        var windows = new[] { TimeSpan.FromHours(4), TimeSpan.FromDays(2), TimeSpan.FromDays(7) };
        for (var i = 0; i < windows.Length; i++)
        {
            var route = (await w.Reports().GetCumulativeFlow(
                (w.Now - windows[i]).ToString("o", CultureInfo.InvariantCulture), w.Now.ToString("o", CultureInfo.InvariantCulture),
                ["AER", "OPS"], default)).Value;

            Assert.Equal(JsonSerializer.Serialize(route, JsonSerializerOptions.Web), JsonSerializer.Serialize(flow.Charts[i].Answer, JsonSerializerOptions.Web));
        }
    }

    [Fact]
    public async Task ASentenceFromThePrinter_QueuesTheMessage_AndKeepsWhyThereIsNoPicture()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();
        w.Printer.Sentence = "no browser is installed";

        Assert.True((await PostedAsync(w.Controller(), room, Body())).Queued);

        Assert.Single(await FlowsAsync(w));
        var file = Assert.Single(await FilesAsync(w));
        Assert.Equal((null, null), (file.Bytes, file.FileName));
        Assert.Equal("the charts could not be drawn: no browser is installed", file.LastRefusal);
    }

    [Fact]
    public async Task APrinterThatThrows_QueuesTheMessage_AndSaysOnlyThatTheChartsCouldNotBeRead()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();
        w.Printer.Throws = new InvalidOperationException("Host=db;Password=secret");

        Assert.True((await PostedAsync(w.Controller(), room, Body())).Queued);

        Assert.Single(await FlowsAsync(w));
        var file = Assert.Single(await FilesAsync(w));
        Assert.Equal((null, null), (file.Bytes, file.FileName));
        Assert.Equal("the charts could not be drawn: the charts could not be read", file.LastRefusal);
    }

    [Fact]
    public async Task ARoomRemovedWhileItsChartsWereDrawing_IsNotFound_AndNothingIsQueued()
    {
        var w = await MovedBoardAsync();
        var room = await w.RoomAsync();
        w.Printer.While = async () =>
        {
            await using var admin = new HatchContext(w.G.DbOptions);
            admin.ChatRooms.Remove(await admin.ChatRooms.SingleAsync(r => r.Id == room));
            await admin.SaveChangesAsync();
        };

        var result = await w.Controller().PostFlowReport(room, Body(), default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(await FlowsAsync(w));
        Assert.Empty(await FilesAsync(w));
    }

    [Fact]
    public async Task AQuietBoard_DrawsNothing()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();

        Assert.False((await PostedAsync(w.Controller(), room, Body() with { IncludeWeek = true })).Queued);

        Assert.Empty(w.Printer.HandedPictures);
        Assert.Empty(await FilesAsync(w));
    }

    // ---- The link ----

    [Fact]
    public async Task TheLink_OpensTheCumulativeFlow_ForTheRoomsProjects_AsALinkAndAButton()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(2));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        var url = $"{Origin}/reports/cumulative-flow?project=AER&project=OPS";
        Assert.Equal(new ChatLink("Open the cumulative flow", url), Assert.Single(content.Links));
        Assert.Equal(new ChatAction("hatch.flow.open", "Open the cumulative flow", Primary: true, Url: url), Assert.Single(content.Actions!));
    }

    [Fact]
    public async Task WithNoPublicAddress_ThereIsNeitherLinkNorButton()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(2));
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room, c: w.Controller(origin: null));

        Assert.Empty(content.Links);
        Assert.Null(content.Actions);
    }

    // ---- Markup ----

    [Fact]
    public async Task NothingInATitle_IsReadAsSlackMarkup()
    {
        var w = await NewAsync();
        await w.StuckAsync(w.Aer, TimeSpan.FromHours(2), "<@U1> <!channel> & <https://example.test|click>");
        var room = await w.RoomAsync();

        var content = await PostedContentAsync(w, room);

        // It goes in as it was typed, and the provider escapes it.
        Assert.Contains(content.Lines, l => l.Contains("<@U1> <!channel> & <https://example.test|click>"));
        var text = SlackChatProvider.Format(content, int.MaxValue);
        Assert.DoesNotContain("<@U1>", text);
        Assert.DoesNotContain("<!channel>", text);
        Assert.DoesNotContain("<https://example.test|click>", text);
        Assert.Contains("&lt;@U1&gt; &lt;!channel&gt; &amp; &lt;https://example.test|click&gt;", text);
    }

    // ---- The message, alone ----

    private static VelocityDto Velocity(int last, int lastEpics, double mean, double meanEpics) => new(
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(7), 60,
        [new VelocityBucketDto(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1), last, lastEpics)],
        new VelocityCountsDto(last, lastEpics), new VelocityMeanDto(mean, meanEpics));

    private static readonly ReportMessage.Project[] Both = [new("A", "Alpha"), new("B", "Beta")];

    [Theory]
    [InlineData(1, "Increments shipped: 6 in the last hour · 4.2 per hour over the last 7 days")]
    [InlineData(2, "Increments shipped: 6 in the last 2 hours · 4.2 per 2 hours over the last 7 days")]
    [InlineData(24, "Increments shipped: 6 in the last day · 4.2 a day over the last 7 days")]
    public void ThePeriodIsSaidInWords(int everyHours, string line)
    {
        var content = FlowMessage.Compose(
            Both, everyHours, new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc, Velocity(6, 1, 4.24, 0.6), [], null);

        Assert.Equal(line, content.Lines[0]);
    }

    [Fact]
    public void ThePeriodNamesTheDayAtEachEnd_WhereItCrossesMidnight()
    {
        var end = new DateTimeOffset(2026, 12, 17, 1, 0, 0, TimeSpan.Zero);

        var content = FlowMessage.Compose(Both, 4, end, TimeZoneInfo.Utc, Velocity(0, 0, 0, 0), [], null);

        Assert.Equal("Flow · Alpha and Beta · Wed 16 Dec 21:00 – Thu 17 Dec 01:00", content.Title);
    }

    [Fact]
    public void ThreeProjects_AreListedWithAnd_AndOneByName()
    {
        var end = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        ReportMessage.Project[] three = [new("A", "Alpha"), new("B", "Beta"), new("C", "Gamma")];

        Assert.StartsWith("Flow · Alpha, Beta and Gamma · ", FlowMessage.Compose(three, 4, end, TimeZoneInfo.Utc, Velocity(0, 0, 0, 0), [], null).Title);
        Assert.StartsWith("Flow · Alpha · ", FlowMessage.Compose([three[0]], 4, end, TimeZoneInfo.Utc, Velocity(0, 0, 0, 0), [], null).Title);
    }

    [Fact]
    public void ATicketWithNoTitle_IsListedByItsKey()
    {
        var end = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        var content = FlowMessage.Compose(
            Both, 4, end, TimeZoneInfo.Utc, Velocity(0, 0, 0, 0), [new FlowStuck("A-1", null, "The board cannot move it", TimeSpan.FromMinutes(5))], null);

        Assert.Equal("• A-1 · The board cannot move it · 5m", content.Lines[^1]);
    }
}
