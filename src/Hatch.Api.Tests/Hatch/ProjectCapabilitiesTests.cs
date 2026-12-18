using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A capability belongs to a project, and an ambition may drive it: the project's own
/// routes, the routes by id, the history each write leaves on the project, and what
/// deleting or moving an ambition does to the rows it drove.
/// </summary>
public class ProjectCapabilitiesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // ---- Adding without an ambition ----

    [Fact]
    public async Task APersonAddsToAProject_WithNoAmbitionAndNoPosition_AndItReadsBackLoose()
    {
        var h = await NewAsync();

        var added = await h.AddLooseAsync(h.A, "it works", "run it");

        Assert.Null(added.Position);
        Assert.Null(added.AmbitionKey);
        Assert.Equal(h.A, added.ProjectId);
        Assert.Equal("a person", added.CreatedBy);
        Assert.Equal(["it works"], (await h.ListAsync(h.A, loose: true)).Select(c => c.Statement));
    }

    [Fact]
    public async Task AKeyAddsToAProject_AtAnyTime_AndIsNamedInTheHistory()
    {
        var h = await NewAsync();
        h.ActAsKey();

        var added = await h.AddLooseAsync(h.A, "it works", "run it");

        var events = await h.EventsAsync(added.Id);
        var only = Assert.Single(events);
        Assert.Equal(("capability_added", "hatch", h.A), (only.Kind, only.Actor, only.ProjectId));
        Assert.Equal(added.Id, only.CapabilityId);
        Assert.Equal(JsonValueKind.Null, only.Payload!.Value.GetProperty("position").ValueKind);
        Assert.Equal("it works", only.Payload!.Value.GetProperty("statement").GetString());
    }

    [Fact]
    public async Task AnAddNamingAPosition_OnAProject_IsRefused_AndWritesNothing()
    {
        var h = await NewAsync();

        var result = await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h", 1), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await h.Db.Capabilities.ToListAsync());
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    [Fact]
    public async Task AnAddOnAProjectThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Projects.PostCapability(999, new CapabilityCreateRequest("s", "h"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Projects.GetCapabilities(999, false, default)).Result);
    }

    [Fact]
    public async Task ABlankLine_OnAProject_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", " "), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // ---- Editing, naming, judging and removing a loose one ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryWrite_OnALooseCapability_LeavesOneProjectEvent_ByPersonAndByKey(bool asKey)
    {
        var h = await NewAsync();
        var added = await h.AddLooseAsync(h.A, "first", "how");
        if (asKey) h.ActAsKey();
        var actor = asKey ? "hatch" : "a person";

        await h.EditAsync(added.Id, statement: "second");
        await h.EditAsync(added.Id, name: "Short");
        await h.JudgeAsync(added.Id, "holds");
        Assert.IsType<NoContentResult>(await h.ById.DeleteCapability(added.Id, default));

        var events = (await h.EventsAsync(added.Id)).Reverse().ToList();
        Assert.Equal(
            ["capability_added", "capability_edited", "capability_named", "capability_judged", "capability_removed"],
            events.Select(e => e.Kind));
        Assert.All(events.Skip(1), e => Assert.Equal(actor, e.Actor));
        Assert.All(events, e => Assert.Equal((h.A, added.Id), (e.ProjectId, e.CapabilityId)));
        Assert.Equal("first", events[1].Payload!.Value.GetProperty("from").GetProperty("statement").GetString());
        Assert.Equal("Short", events[2].Payload!.Value.GetProperty("to").GetString());
        Assert.Equal("holds", events[3].Payload!.Value.GetProperty("verdict").GetString());
        Assert.Equal("second", events[4].Payload!.Value.GetProperty("statement").GetString());
    }

    [Fact]
    public async Task AnEditThatChangesNothing_OnALooseCapability_WritesNoEvent()
    {
        var h = await NewAsync();
        var added = await h.AddLooseAsync(h.A, "first", "how");

        await h.EditAsync(added.Id, statement: "first");

        Assert.Single(await h.EventsAsync(added.Id));
    }

    [Fact]
    public async Task ALooseCapability_WritesNoAmbitionEvent_BecauseThereIsNoAmbition()
    {
        var h = await NewAsync();
        await h.AddLooseAsync(h.A, "first", "how");

        Assert.DoesNotContain(await h.Db.IssueEvents.ToListAsync(), e => e.Kind.StartsWith("capability_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheHistoryOfARemovedCapability_IsStillAnswered_AndNothingIsNotFound()
    {
        var h = await NewAsync();
        var added = await h.AddLooseAsync(h.A, "first", "how");
        await h.ById.DeleteCapability(added.Id, default);

        var events = (await h.ById.GetEvents(added.Id, default)).Value!;

        Assert.Equal(["capability_removed", "capability_added"], events.Select(e => e.Kind));
        Assert.IsType<NotFoundResult>((await h.ById.GetEvents(12345, default)).Result);
    }

    [Fact]
    public async Task TheVerdictsOfALooseCapability_ReadNewestFirst_AndTheStateFollowsTheNewest()
    {
        var h = await NewAsync();
        var added = await h.AddLooseAsync(h.A, "first", "how");

        await h.JudgeAsync(added.Id, "does_not_hold");
        await h.JudgeAsync(added.Id, "holds");

        Assert.Equal(["holds", "does_not_hold"], (await h.ById.GetVerdicts(added.Id, default)).Value!.Select(v => v.Verdict));
        Assert.Equal("holds", Assert.Single(await h.ListAsync(h.A)).State);
    }

    [Fact]
    public async Task ABadVerdict_OnAProjectCapability_IsRefused_AndWritesNoHistory()
    {
        var h = await NewAsync();
        var added = await h.AddLooseAsync(h.A, "first", "how");

        var result = await h.ById.PostVerdict(added.Id, new CapabilityVerdictRequest("maybe", "x", "abc"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Single(await h.EventsAsync(added.Id));
    }

    // ---- The ambition's rules, by either route ----

    [Fact]
    public async Task AKey_WritingADrivenCapabilityById_IsGatedPastTheImplementationColumn_ButNotBefore()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "first", "how");
        h.ActAsKey();

        Assert.IsType<CapabilityDto>((await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest("again"), default)).Value);

        await h.PutInAsync(ambition, h.Doing);

        Assert.Equal(403, Assert.IsType<ObjectResult>((await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest("third"), default)).Result).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(await h.ById.DeleteCapability(driven.Id, default)).StatusCode);
        Assert.Equal("again", (await h.ListAsync(h.A)).Single().Statement);
    }

    [Fact]
    public async Task AVerdictOnADrivenCapability_IsNeverGated_ByEitherRoute()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "first", "how");
        await h.PutInAsync(ambition, h.Doing);
        h.ActAsKey();

        await h.JudgeAsync(driven.Id, "holds");
        var byAmbition = await h.Ambitions.PostVerdict(ambition, driven.Id, new CapabilityVerdictRequest("does_not_hold", "the code", "abc"), default);

        Assert.IsType<CreatedAtActionResult>(byAmbition.Result);
        Assert.Equal(2, (await h.EventsAsync(driven.Id)).Count(e => e.Kind == "capability_judged"));
    }

    [Fact]
    public async Task APersonsEdit_ByIdOnADrivenCapability_OpensTheSameChange_AndWritesBothHistories()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "first", "how");
        var ambitionId = (await h.Db.Issues.SingleAsync(i => i.Type == "ambition")).Id;

        await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest("changed"), default);

        var changes = await AmbitionChanges.ReadAsync(h.Db, [ambitionId], default);
        Assert.Contains(changes[ambitionId][0].Events, e => e.Kind == "capability_edited");
        var projectEvent = (await h.EventsAsync(driven.Id)).First();
        Assert.Equal("capability_edited", projectEvent.Kind);
        Assert.Equal(1, projectEvent.Payload!.Value.GetProperty("position").GetInt32());
    }

    [Fact]
    public async Task ADeleteById_OfADrivenCapability_RenumbersTheRest_AndWritesBothHistories()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var one = await h.AddDrivenAsync(ambition, "one", "how");
        await h.AddDrivenAsync(ambition, "two", "how");
        await h.AddDrivenAsync(ambition, "three", "how");

        await h.ById.DeleteCapability(one.Id, default);

        var left = await h.Ambitions.GetCapabilities(ambition, default);
        Assert.Equal([("two", 1), ("three", 2)], left.Value!.Select(c => (c.Statement, c.Position ?? 0)));
        Assert.Contains(await h.Db.IssueEvents.ToListAsync(), e => e.Kind == "capability_removed");
        Assert.Equal("capability_removed", (await h.EventsAsync(one.Id)).First().Kind);
    }

    [Fact]
    public async Task AnAddByAnAmbition_SetsTheProject_AndWritesTheProjectEventToo()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);

        var added = await h.AddDrivenAsync(ambition, "first", "how");

        Assert.Equal(h.A, added.ProjectId);
        Assert.Equal(ambition, added.AmbitionKey);
        Assert.Equal(h.A, (await h.Db.Capabilities.SingleAsync()).ProjectId);
        Assert.Equal("capability_added", Assert.Single(await h.EventsAsync(added.Id)).Kind);
    }

    [Fact]
    public async Task AReorder_WritesNoProjectHistory()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var one = await h.AddDrivenAsync(ambition, "one", "how");
        var two = await h.AddDrivenAsync(ambition, "two", "how");
        var before = await h.Db.ProjectEvents.CountAsync();

        await h.Ambitions.PutOrder(ambition, new CapabilityOrderRequest([two.Id, one.Id]), default);

        Assert.Equal(before, await h.Db.ProjectEvents.CountAsync());
    }

    // ---- Reading ----

    [Fact]
    public async Task TheList_HasDrivenFirstByAmbitionThenPosition_ThenLooseById()
    {
        var h = await NewAsync();
        await h.AddLooseAsync(h.A, "loose one", "how");
        var ambition = await h.FileAmbitionAsync(h.A);
        await h.AddDrivenAsync(ambition, "driven one", "how");
        await h.AddLooseAsync(h.A, "loose two", "how");
        await h.AddDrivenAsync(ambition, "driven two", "how");

        Assert.Equal(["driven one", "driven two", "loose one", "loose two"], (await h.ListAsync(h.A)).Select(c => c.Statement));
        Assert.Equal(["loose one", "loose two"], (await h.ListAsync(h.A, loose: true)).Select(c => c.Statement));
    }

    [Fact]
    public async Task TheList_OfOneProject_NamesNothingOfTheOther()
    {
        var h = await NewAsync();
        await h.AddLooseAsync(h.A, "in A", "how");
        await h.AddLooseAsync(h.B, "in B", "how");
        var ambitionB = await h.FileAmbitionAsync(h.B);
        await h.AddDrivenAsync(ambitionB, "driven in B", "how");

        Assert.Equal(["in A"], (await h.ListAsync(h.A)).Select(c => c.Statement));
        Assert.Equal(["driven in B", "in B"], (await h.ListAsync(h.B)).Select(c => c.Statement));
    }

    [Fact]
    public async Task ARowWithNoProject_ReadsAsItsAmbitionsProject()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "first", "how");
        (await h.Db.Capabilities.SingleAsync()).ProjectId = null;
        await h.Db.SaveChangesAsync();

        var read = Assert.Single(await h.ListAsync(h.A));

        Assert.Equal((driven.Id, h.A), (read.Id, read.ProjectId));
        Assert.Empty(await h.ListAsync(h.B));
        Assert.Equal("first", (await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest(Name: "N"), default)).Value!.Statement);
    }

    // ---- Deleting and moving an ambition ----

    [Fact]
    public async Task DeletingAnAmbition_LeavesItsCapabilitiesLoose_WithTheirVerdictsAndHistory()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var kept = await h.AddDrivenAsync(ambition, "kept", "how");
        await h.JudgeAsync(kept.Id, "holds");
        var other = await h.FileAmbitionAsync(h.A);
        await h.AddDrivenAsync(other, "theirs", "how");

        Assert.IsType<NoContentResult>(await h.Issues.DeleteIssue(ambition, default));

        var read = (await h.ListAsync(h.A)).Single(c => c.Id == kept.Id);
        Assert.Null(read.Position);
        Assert.Null(read.AmbitionKey);
        Assert.Equal((h.A, "holds"), (read.ProjectId, read.State));
        Assert.Equal(["capability_judged", "capability_added"], (await h.EventsAsync(kept.Id)).Select(e => e.Kind));
        Assert.Equal(other, (await h.ListAsync(h.A)).Single(c => c.Statement == "theirs").AmbitionKey);
    }

    [Fact]
    public async Task DeletingAnAmbition_WhoseRowHasNoProject_LeavesItOnTheAmbitionsProject()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var kept = await h.AddDrivenAsync(ambition, "kept", "how");
        (await h.Db.Capabilities.SingleAsync()).ProjectId = null;
        await h.Db.SaveChangesAsync();

        await h.Issues.DeleteIssue(ambition, default);

        Assert.Equal(kept.Id, Assert.Single(await h.ListAsync(h.A)).Id);
    }

    [Fact]
    public async Task MovingAnAmbition_TakesItsCapabilitiesToTheOtherProject()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        await h.AddDrivenAsync(ambition, "driven", "how");
        await h.AddLooseAsync(h.A, "loose", "how");

        var moved = await h.Issues.PatchIssue(
            ambition, new IssuePatchRequest(null, null, null, null, null, null, null, null, h.B, true), default);
        Assert.NotNull(moved.Value);

        Assert.Equal(["driven"], (await h.ListAsync(h.B)).Select(c => c.Statement));
        Assert.Equal(["loose"], (await h.ListAsync(h.A)).Select(c => c.Statement));
    }

    [Fact]
    public async Task AProjectThatHoldsACapability_CannotBeDeleted_AndTheRefusalCountsThem()
    {
        var h = await NewAsync();
        var empty = await h.Projects2.DeleteProject(h.B, default);
        Assert.IsType<NoContentResult>(empty);

        await h.AddLooseAsync(h.A, "one", "how");
        await h.AddLooseAsync(h.A, "two", "how");

        var refused = Assert.IsType<ConflictObjectResult>(await h.Projects2.DeleteProject(h.A, default));
        Assert.Equal("AER still has 2 capabilities in it", refused.Value);
    }

    // ---- Serving ----

    [Fact]
    public async Task AnEpicServes_ALooseCapabilityOfItsOwnProject_AndReadsItWithNoAmbition()
    {
        var h = await NewAsync();
        var loose = await h.AddLooseAsync(h.A, "loose", "how");
        var epic = await h.FileAsync(h.A, "epic");

        var served = Assert.Single((await h.Serves.PutServes(epic, new IssueServesWriteRequest([loose.Id]), default)).Value!);

        Assert.Equal(loose.Id, served.CapabilityId);
        Assert.Null(served.AmbitionKey);
        Assert.Null(served.Position);
        Assert.Equal("AER", served.ProjectKey);
        Assert.Equal("not_checked", served.State);
    }

    [Fact]
    public async Task AnEpicCannotServe_ALooseCapabilityOfAnotherProject_AndTheRefusalNamesBoth()
    {
        var h = await NewAsync();
        var loose = await h.AddLooseAsync(h.B, "loose", "how");
        var epic = await h.FileAsync(h.A, "epic");

        var result = await h.Serves.PutServes(epic, new IssueServesWriteRequest([loose.Id]), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal($"capability {loose.Id} belongs to project OPS, and {epic} is in AER", refused.Value);
        Assert.Empty(await h.Db.CapabilityLinks.ToListAsync());
    }

    [Fact]
    public async Task ADeletedAmbitionsCapability_BecomesLoose_AndTheEpicsLinkToItStaysVisible()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "driven", "how");
        var epic = await h.FileAsync(h.A, "epic", parent: ambition);
        await h.Serves.PutServes(epic, new IssueServesWriteRequest([driven.Id]), default);

        await h.Issues.DeleteIssue(ambition, default);

        // The capability keeps its project, so it is now a loose one of the epic's own project.
        var served = Assert.Single((await h.Serves.GetServes(epic, default)).Value!);
        Assert.Equal(driven.Id, served.CapabilityId);
        Assert.Null(served.AmbitionKey);
        Assert.Null(served.Position);
        Assert.Equal("AER", served.ProjectKey);
        await h.Serves.PutServes(epic, new IssueServesWriteRequest([]), default);
        Assert.Empty(await h.Db.CapabilityLinks.ToListAsync());
    }

    // ---- The backfill, against Postgres ----

    [Fact]
    public void TheBackfill_IsOneUpdate_ThatTouchesOnlyRowsWithNoProject()
    {
        var sql = BackfillSql;

        Assert.Contains("\"ProjectId\" IS NULL", sql);
        Assert.Contains("c.\"IssueId\" = i.\"Id\"", sql);
    }

    [SkippableFact]
    public async Task TheBackfill_GivesEveryRowItsAmbitionsProject_AndLeavesTheRestAlone()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var one = new EfHatchProject { Key = "ONE", Name = "one", CreatedAt = Now };
        var two = new EfHatchProject { Key = "TWO", Name = "two", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "todo", SortOrder = 1 };
        db.AddRange(one, two, status);
        await db.SaveChangesAsync();
        var ambition = new EfHatchIssue
        {
            ProjectId = one.Id, Number = 1, Type = "ambition", Title = "a", StatusId = status.Id, Rank = 1024,
            CreatedBy = "t", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(ambition);
        await db.SaveChangesAsync();
        EfHatchCapability Row(int? projectId, long? issueId) => new()
        {
            ProjectId = projectId, IssueId = issueId, Position = issueId is null ? null : 1, Statement = "s", HowToTell = "h",
            CreatedBy = "t", CreatedAt = Now, UpdatedAt = Now,
        };
        var old = Row(null, ambition.Id);
        var filled = Row(two.Id, ambition.Id);
        var loose = Row(two.Id, null);
        db.Capabilities.AddRange(old, filled, loose);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync(BackfillSql);

        db.ChangeTracker.Clear();
        var rows = await db.Capabilities.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ProjectId);
        Assert.Equal(one.Id, rows[old.Id]);
        Assert.Equal(two.Id, rows[filled.Id]);
        Assert.Equal(two.Id, rows[loose.Id]);
    }

    private static string BackfillSql => new Probe().Forward.OfType<SqlOperation>().Single().Sql;

    private sealed class Probe : AddCapabilityProject
    {
        public IReadOnlyList<MigrationOperation> Forward
        {
            get
            {
                var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
                Up(builder);
                return builder.Operations;
            }
        }
    }

    // ---- The harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required ProjectCapabilitiesController Projects { get; init; }
        public required ProjectsController Projects2 { get; init; }
        public required CapabilitiesController ById { get; init; }
        public required IssueCapabilitiesController Ambitions { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueServesController Serves { get; init; }
        public required int A { get; init; }
        public required int B { get; init; }
        public required int Doing { get; init; }

        public void ActAsKey()
        {
            Caller.Person = null;
            Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        }

        public async Task<string> FileAsync(int project, string type, string? parent = null) =>
            ((IssueDto)((CreatedAtActionResult)(await Issues.CreateIssue(
                new IssueCreateRequest(project, type, $"a {type}", null, parent, null, null), default)).Result!).Value!).Key;

        public Task<string> FileAmbitionAsync(int project) => FileAsync(project, "ambition");

        public async Task PutInAsync(string key, int statusId)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
            (await Db.Issues.WithKey(projectKey, number).SingleAsync()).StatusId = statusId;
            await Db.SaveChangesAsync();
        }

        public async Task<CapabilityDto> AddLooseAsync(int project, string statement, string howToTell) =>
            (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
                (await Projects.PostCapability(project, new CapabilityCreateRequest(statement, howToTell), default)).Result).Value!;

        public async Task<CapabilityDto> AddDrivenAsync(string ambition, string statement, string howToTell) =>
            (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
                (await Ambitions.PostCapability(ambition, new CapabilityCreateRequest(statement, howToTell), default)).Result).Value!;

        public async Task<CapabilityDto[]> ListAsync(int project, bool loose = false) =>
            (await Projects.GetCapabilities(project, loose, default)).Value!;

        public async Task<CapabilityDto> EditAsync(long id, string? statement = null, string? name = null) =>
            (await ById.PatchCapability(id, new CapabilityPatchRequest(statement, null, name), default)).Value!;

        public async Task JudgeAsync(long id, string verdict) =>
            Assert.IsType<CreatedAtActionResult>(
                (await ById.PostVerdict(id, new CapabilityVerdictRequest(verdict, "the code", "abc1234"), default)).Result);

        /// <summary>The capability's project history, newest first.</summary>
        public async Task<IReadOnlyList<ProjectEventDto>> EventsAsync(long id) =>
            (await ById.GetEvents(id, default)).Value!;
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var b = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        db.AddRange(a, b);
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true };
        db.AddRange(todo, doing, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        return new Harness
        {
            Db = db,
            Caller = caller,
            Projects = new ProjectCapabilitiesController(db, caller, time),
            Projects2 = new ProjectsController(db, time, caller, actors, new ProjectAccess(db, actors), NullLogger<ProjectsController>.Instance, ranks, TestClaims.With()),
            ById = new CapabilitiesController(db, caller, time),
            Ambitions = new IssueCapabilitiesController(db, caller, time),
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Serves = new IssueServesController(db, caller, time),
            A = a.Id,
            B = b.Id,
            Doing = doing.Id,
        };
    }
}
