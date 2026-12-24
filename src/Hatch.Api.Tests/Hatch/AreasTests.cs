using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A project's areas: adding, moving, ordering and removing them, placing a capability in one
/// at a level, who may write, and what each write leaves in the project's history. One test
/// for each line of the story's acceptance, then the rules each leans on.
/// </summary>
public class AreasTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    /// <summary>How the API reads a body.</summary>
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // ---- Acceptance 1: shaping a project into areas ----

    [Fact]
    public async Task APersonAddsAreas_PutsOneUnderAnother_RenamesOne_ReordersAndRemovesAnEmptyOne_AndEachWriteLeavesAnEvent()
    {
        var h = await NewAsync();

        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing", summary: "Money in");
        var reports = await h.AddAreaAsync(h.A, "Reports");
        Assert.Equal([1, 2, 3], new[] { alerts.Position, billing.Position, reports.Position });

        // Put one under another: it goes last among its new siblings, and the gap closes.
        var moved = await h.PatchAreaAsync(reports.Id, h.Parent(alerts.Id));
        Assert.Equal(alerts.Id, moved.ParentId);
        Assert.Equal(1, moved.Position);
        Assert.Equal("Alerts › Reports", moved.FullName);

        var renamed = await h.PatchAreaAsync(billing.Id, new AreaPatchRequest(Name: "Invoicing"));
        Assert.Equal("Invoicing", renamed.Name);
        Assert.Equal("Money in", renamed.Summary);

        var email = await h.AddAreaAsync(h.A, "Email", alerts.Id);
        var sms = await h.AddAreaAsync(h.A, "SMS", alerts.Id);
        Assert.Equal([1, 2, 3], (await h.ListAreasAsync(h.A)).Where(a => a.ParentId == alerts.Id).Select(a => a.Position));

        // Reordered within the parent: every sibling, once.
        await h.OrderAsync(h.A, alerts.Id, sms.Id, reports.Id, email.Id);
        Assert.Equal(["SMS", "Reports", "Email"], (await h.ListAreasAsync(h.A)).Where(a => a.ParentId == alerts.Id).Select(a => a.Name));

        Assert.IsType<NoContentResult>(await h.Areas.DeleteArea(sms.Id, default));
        Assert.Equal(["Reports", "Email"], (await h.ListAreasAsync(h.A)).Where(a => a.ParentId == alerts.Id).Select(a => a.Name));
        Assert.Equal([1, 2], (await h.ListAreasAsync(h.A)).Where(a => a.ParentId == alerts.Id).Select(a => a.Position));

        Assert.Equal([EfHatchProjectEvent.AreaAdded], (await h.AreaEventsAsync(alerts.Id)).Select(e => e.Kind));
        Assert.Equal(
            [EfHatchProjectEvent.AreaMoved, EfHatchProjectEvent.AreaMoved, EfHatchProjectEvent.AreaAdded],
            (await h.AreaEventsAsync(reports.Id)).Select(e => e.Kind));

        var renameEvent = Assert.Single(await h.AreaEventsAsync(billing.Id), e => e.Kind == EfHatchProjectEvent.AreaRenamed);
        Assert.Equal("a person", renameEvent.Actor);
        Assert.Equal(h.A, renameEvent.ProjectId);
        Assert.Equal("Billing", renameEvent.Payload!.Value.GetProperty("from").GetProperty("name").GetString());
        Assert.Equal("Invoicing", renameEvent.Payload!.Value.GetProperty("to").GetProperty("name").GetString());

        var removed = (await h.AreaEventsAsync(sms.Id)).First();
        Assert.Equal(EfHatchProjectEvent.AreaRemoved, removed.Kind);
        Assert.Equal("SMS", removed.Payload!.Value.GetProperty("name").GetString());
        Assert.Equal(alerts.Id, removed.Payload!.Value.GetProperty("parentId").GetInt64());
    }

    [Fact]
    public async Task AMove_WritesFromAndToOnTheEvent_AndAReorderThatChangesNothingWritesNothing()
    {
        var h = await NewAsync();
        var one = await h.AddAreaAsync(h.A, "One");
        var two = await h.AddAreaAsync(h.A, "Two");
        var three = await h.AddAreaAsync(h.A, "Three", one.Id);

        await h.PatchAreaAsync(three.Id, h.Parent(null));

        var moved = (await h.AreaEventsAsync(three.Id)).First();
        Assert.Equal(EfHatchProjectEvent.AreaMoved, moved.Kind);
        Assert.Equal(one.Id, moved.Payload!.Value.GetProperty("from").GetProperty("parentId").GetInt64());
        Assert.Equal(1, moved.Payload!.Value.GetProperty("from").GetProperty("position").GetInt32());
        Assert.Equal(JsonValueKind.Null, moved.Payload!.Value.GetProperty("to").GetProperty("parentId").ValueKind);
        Assert.Equal(3, moved.Payload!.Value.GetProperty("to").GetProperty("position").GetInt32());

        var before = await h.Db.ProjectEvents.CountAsync();
        await h.OrderAsync(h.A, null, one.Id, two.Id, three.Id);
        await h.PatchAreaAsync(two.Id, new AreaPatchRequest(Name: "Two"));
        await h.PatchAreaAsync(two.Id, h.Parent(null));
        Assert.Equal(before, await h.Db.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task ARenameAndAMoveInOnePatch_WriteBothEvents()
    {
        var h = await NewAsync();
        var one = await h.AddAreaAsync(h.A, "One");
        var two = await h.AddAreaAsync(h.A, "Two");

        await h.PatchAreaAsync(two.Id, new AreaPatchRequest(Name: "Second") { ParentId = one.Id });

        Assert.Equal(
            [EfHatchProjectEvent.AreaMoved, EfHatchProjectEvent.AreaRenamed, EfHatchProjectEvent.AreaAdded],
            (await h.AreaEventsAsync(two.Id)).Select(e => e.Kind));
    }

    [Fact]
    public async Task TheAreasRead_EachTopLevelAreaFollowedByThoseUnderIt_WithCountsByLevel()
    {
        var h = await NewAsync();
        var first = await h.AddAreaAsync(h.A, "First");
        var second = await h.AddAreaAsync(h.A, "Second");
        await h.AddAreaAsync(h.A, "Under second", second.Id);
        await h.AddAreaAsync(h.A, "Under first", first.Id);
        var cap = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(cap.Id, first.Id, 5);
        var other = await h.AddLooseAsync(h.A, "it also works", "run it");
        await h.PlaceAsync(other.Id, first.Id, 5);
        var third = await h.AddLooseAsync(h.A, "and this", "run it");
        await h.PlaceAsync(third.Id, first.Id, 9);

        var read = await h.ListAreasAsync(h.A);

        Assert.Equal(["First", "Under first", "Second", "Under second"], read.Select(a => a.Name));
        Assert.Equal([0, 0, 0, 0, 2, 0, 0, 0, 1], read[0].CapabilitiesByLevel);
        Assert.All(read.Skip(1), a => Assert.Equal(new int[9], a.CapabilitiesByLevel));
        Assert.Equal("First › Under first", read[1].FullName);
    }

    // ---- Acceptance 2: what is refused ----

    [Fact]
    public async Task RemovingAnAreaThatHoldsCapabilities_OrHasAreasUnderIt_IsRefused_AndSaysHowMany()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");
        foreach (var statement in new[] { "one", "two" })
            await h.PlaceAsync((await h.AddLooseAsync(h.A, statement, "run it")).Id, alerts.Id, 3);
        await h.AddAreaAsync(h.A, "Email", billing.Id);
        await h.AddAreaAsync(h.A, "SMS", billing.Id);

        var holds = Assert.IsType<ConflictObjectResult>(await h.Areas.DeleteArea(alerts.Id, default));
        var under = Assert.IsType<ConflictObjectResult>(await h.Areas.DeleteArea(billing.Id, default));

        Assert.Equal("Alerts still has 2 capabilities in it", holds.Value);
        Assert.Equal("Billing still has 2 areas under it", under.Value);
        Assert.Equal(4, (await h.ListAreasAsync(h.A)).Length);
        Assert.Empty(await h.Db.ProjectEvents.Where(e => e.Kind == EfHatchProjectEvent.AreaRemoved).ToListAsync());
    }

    [Fact]
    public async Task OneCapabilityOrOneArea_IsSaidInTheSingular()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "one", "run it")).Id, alerts.Id, 1);

        Assert.Equal("Alerts still has 1 capability in it", Assert.IsType<ConflictObjectResult>(await h.Areas.DeleteArea(alerts.Id, default)).Value);
    }

    [Fact]
    public async Task AnAreaUnderOneThatIsItselfUnderAnother_UnderOneInAnotherProject_UnderItself_OrWithAreasUnderIt_IsRefusedWithASentence()
    {
        var h = await NewAsync();
        var top = await h.AddAreaAsync(h.A, "Top");
        var inner = await h.AddAreaAsync(h.A, "Inner", top.Id);
        var loose = await h.AddAreaAsync(h.A, "Loose");
        var elsewhere = await h.AddAreaAsync(h.B, "Elsewhere");

        // Under one that is itself under another: on add and on a move.
        Assert.Contains("one level deep", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("Deep", ParentId: inner.Id), default)));
        Assert.Contains("one level deep", await h.RefusedAsync(h.Areas.PatchArea(loose.Id, h.Parent(inner.Id), default)));

        // Under one in another project, and under one that is nobody's.
        Assert.Contains("is not an area of this project", await h.RefusedAsync(h.Areas.PatchArea(loose.Id, h.Parent(elsewhere.Id), default)));
        Assert.Contains("is not an area of this project", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("Lost", ParentId: 999_999), default)));

        // Under itself.
        Assert.Contains("under itself", await h.RefusedAsync(h.Areas.PatchArea(loose.Id, h.Parent(loose.Id), default)));

        // An area that has areas under it goes under none.
        Assert.Contains("has areas under it", await h.RefusedAsync(h.Areas.PatchArea(top.Id, h.Parent(loose.Id), default)));

        Assert.Equal([null, top.Id, null], (await h.ListAreasAsync(h.A)).OrderBy(a => a.Id).Select(a => a.ParentId));
    }

    // ---- Acceptance 3: placing a capability ----

    [Fact]
    public async Task APersonPlacesACapabilityAtLevel5_MovesItToLevel6_AndTakesItOut()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");

        var placed = await h.PlaceAsync(capability.Id, alerts.Id, 5);
        Assert.Equal((alerts.Id, "Alerts", 5), (placed.AreaId, placed.AreaName, placed.Level));

        var moved = await h.PlaceAsync(capability.Id, alerts.Id, 6);
        Assert.Equal(6, moved.Level);

        var out_ = await h.TakeOutAsync(capability.Id);
        Assert.Null(out_.AreaId);
        Assert.Null(out_.AreaName);
        Assert.Null(out_.Level);

        var events = (await h.EventsAsync(capability.Id)).Where(e => e.Kind == EfHatchProjectEvent.CapabilityPlaced).ToList();
        Assert.Equal(3, events.Count);

        // Newest first: the take-out names the area it left, the others the area after.
        Assert.All(events, e => Assert.Equal(alerts.Id, e.AreaId));
        var takeOut = events[0].Payload!.Value;
        Assert.Equal(alerts.Id, takeOut.GetProperty("from").GetProperty("areaId").GetInt64());
        Assert.Equal(6, takeOut.GetProperty("from").GetProperty("level").GetInt32());
        Assert.Equal(JsonValueKind.Null, takeOut.GetProperty("to").GetProperty("areaId").ValueKind);
        Assert.Equal(JsonValueKind.Null, takeOut.GetProperty("to").GetProperty("level").ValueKind);
        Assert.Equal(5, events[1].Payload!.Value.GetProperty("from").GetProperty("level").GetInt32());
        Assert.Equal(6, events[1].Payload!.Value.GetProperty("to").GetProperty("level").GetInt32());
        Assert.Equal(JsonValueKind.Null, events[2].Payload!.Value.GetProperty("from").GetProperty("areaId").ValueKind);

        Assert.Equal(events.Select(e => e.Id).OrderByDescending(i => i), events.Select(e => e.Id));
        Assert.All(events, e => Assert.Equal("a person", e.Actor));
    }

    [Fact]
    public async Task ACapabilityAnAmbitionDrives_IsPlaced_KeepsItsAmbition_AndWritesNoIssueEvent()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "it works", "run it");
        var issueEvents = await h.Db.IssueEvents.CountAsync();
        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Type == "ambition");
        var ambitionUpdated = issue.UpdatedAt;

        h.Time.Advance(TimeSpan.FromHours(1));
        var placed = await h.PlaceAsync(driven.Id, alerts.Id, 5);
        await h.PlaceAsync(driven.Id, alerts.Id, 6);
        var taken = await h.TakeOutAsync(driven.Id);

        Assert.Equal(ambition, placed.AmbitionKey);
        Assert.Equal(ambition, taken.AmbitionKey);
        Assert.Equal(1, taken.Position);
        Assert.Equal(issueEvents, await h.Db.IssueEvents.CountAsync());
        Assert.Equal(ambitionUpdated, (await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).UpdatedAt);
        Assert.Equal(Now.AddHours(1), (await h.Db.Capabilities.AsNoTracking().SingleAsync(c => c.Id == driven.Id)).UpdatedAt);
        Assert.Equal(3, (await h.EventsAsync(driven.Id)).Count(e => e.Kind == EfHatchProjectEvent.CapabilityPlaced));
    }

    [Fact]
    public async Task APlacementThatChangesNothing_WritesNothing()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, alerts.Id, 5);
        var events = await h.Db.ProjectEvents.CountAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.PlaceAsync(capability.Id, alerts.Id, 5);
        await h.TakeOutAsync((await h.AddLooseAsync(h.A, "another", "run it")).Id);

        // The take-out of a capability in no area is no change either; only the add above wrote.
        Assert.Equal(events + 1, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(Now, (await h.Db.Capabilities.AsNoTracking().SingleAsync(c => c.Id == capability.Id)).UpdatedAt);
    }

    [Fact]
    public async Task APatchWithWordsAndAPlacement_WritesBothEvents_AndTheWordsEventNamesTheAreaItWasIn()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, alerts.Id, 2);

        await h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest(Statement: "it works well") { AreaId = billing.Id, Level = 3 }, default);

        var events = await h.EventsAsync(capability.Id);
        var edited = Assert.Single(events, e => e.Kind == EfHatchProjectEvent.CapabilityEdited);
        var placed = events.First(e => e.Kind == EfHatchProjectEvent.CapabilityPlaced);
        Assert.Equal(alerts.Id, edited.AreaId);
        Assert.Equal(billing.Id, placed.AreaId);
        Assert.Equal("it works well", (await h.ListAsync(h.A)).Single(c => c.Id == capability.Id).Statement);
    }

    [Fact]
    public async Task AnAddCanPlaceTheCapability_OnEitherRoute()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var ambition = await h.FileAmbitionAsync(h.A);

        var loose = Assert.IsType<CreatedAtActionResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("it works", "run it") { AreaId = alerts.Id, Level = 4 }, default)).Result);
        var driven = Assert.IsType<CreatedAtActionResult>(
            (await h.Ambitions.PostCapability(ambition, new CapabilityCreateRequest("it also works", "run it") { AreaId = alerts.Id, Level = 7 }, default)).Result);

        Assert.Equal((alerts.Id, 4), (((CapabilityDto)loose.Value!).AreaId, ((CapabilityDto)loose.Value!).Level));
        Assert.Equal((alerts.Id, 7, ambition), (((CapabilityDto)driven.Value!).AreaId, ((CapabilityDto)driven.Value!).Level, ((CapabilityDto)driven.Value!).AmbitionKey));
        Assert.Equal(alerts.Id, (await h.EventsAsync(((CapabilityDto)loose.Value!).Id)).Single().AreaId);
    }

    [Fact]
    public async Task APlacementNeedsBothOrNeither_AnAreaOfTheProject_AndALevelFrom1To9()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var elsewhere = await h.AddAreaAsync(h.B, "Elsewhere");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");

        Assert.Contains("go together", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = alerts.Id }, default)));
        Assert.Contains("go together", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { Level = 5 }, default)));
        Assert.Contains("go together", await h.RefusedAsync(h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { Level = 5 }, default)));
        Assert.Contains("1 to 9", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = alerts.Id, Level = 0 }, default)));
        Assert.Contains("1 to 9", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = alerts.Id, Level = 10 }, default)));
        Assert.Contains("is not an area of this project", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = elsewhere.Id, Level = 5 }, default)));
        Assert.Contains("is not an area of this project", await h.RefusedAsync(h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = 999_999, Level = 5 }, default)));

        var read = (await h.ListAsync(h.A)).Single();
        Assert.Null(read.AreaId);
        Assert.Empty((await h.EventsAsync(capability.Id)).Where(e => e.Kind == EfHatchProjectEvent.CapabilityPlaced));
    }

    [Fact]
    public async Task ThePlacementLeftOutOfAPatch_IsLeftAlone_ButSentAsNullTakesTheCapabilityOut()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, alerts.Id, 5);

        var edited = (await h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest(Name: "works"), default)).Value!;
        Assert.Equal((alerts.Id, 5), (edited.AreaId, edited.Level));

        var body = JsonSerializer.Deserialize<CapabilityPatchRequest>("""{"areaId":null,"level":null}""", Web)!;
        var taken = (await h.ById.PatchCapability(capability.Id, body, default)).Value!;
        Assert.Null(taken.AreaId);
    }

    // ---- Absent is not null ----

    [Fact]
    public void ABodyThatLeavesAFieldOut_IsNotOneThatSendsNull()
    {
        T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

        Assert.False(Read<AreaPatchRequest>("""{"name":"x"}""").ParentSent);
        Assert.True(Read<AreaPatchRequest>("""{"parentId":null}""").ParentSent);
        var under = Read<AreaPatchRequest>("""{"parentId":7}""");
        Assert.True(under.ParentSent);
        Assert.Equal(7, under.ParentId);

        Assert.False(Read<CapabilityPatchRequest>("""{"statement":"x"}""").PlacementSent);
        Assert.True(Read<CapabilityPatchRequest>("""{"areaId":null,"level":null}""").PlacementSent);
        Assert.True(Read<CapabilityPatchRequest>("""{"level":4}""").PlacementSent);
        Assert.False(Read<CapabilityCreateRequest>("""{"statement":"s","howToTell":"h"}""").PlacementSent);
        Assert.True(Read<CapabilityCreateRequest>("""{"statement":"s","howToTell":"h","areaId":null}""").PlacementSent);
    }

    [Fact]
    public async Task APatchThatLeavesParentIdOut_LeavesTheAreaWhereItIs_AndNullMovesItToTheTop()
    {
        var h = await NewAsync();
        var top = await h.AddAreaAsync(h.A, "Top");
        var inner = await h.AddAreaAsync(h.A, "Inner", top.Id);

        var renamed = await h.PatchAreaAsync(inner.Id, JsonSerializer.Deserialize<AreaPatchRequest>("""{"name":"Innermost"}""", Web)!);
        Assert.Equal(top.Id, renamed.ParentId);

        var moved = await h.PatchAreaAsync(inner.Id, JsonSerializer.Deserialize<AreaPatchRequest>("""{"parentId":null}""", Web)!);
        Assert.Null(moved.ParentId);
        Assert.Equal(2, moved.Position);
    }

    // ---- Acceptance 4: who may write ----

    [Fact]
    public async Task AKeyReadsEveryArea_AndIsRefusedWhatIsAPersonsCall_AndLeavesNoEvent()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        Assert.NotNull((await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(5), default)).Value);
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        Assert.Equal(2, (await h.Areas.GetAreas(h.A, default)).Value!.Length);
        Assert.NotEmpty((await h.Areas.GetEvents(alerts.Id, default)).Value!);

        Assert.Equal(403, Status(await h.Areas.PostArea(h.A, new AreaCreateRequest("Reports", Position: 1), default)));
        Assert.Equal(403, Status(await h.Areas.PatchArea(alerts.Id, h.Parent(billing.Id), default)));
        Assert.Equal(403, Status(await h.Areas.PutOrder(h.A, new AreaOrderRequest(null, [billing.Id, alerts.Id]), default)));
        Assert.Equal(403, Status(await h.Areas.DeleteArea(billing.Id, default)));
        Assert.Equal(403, Status(await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(5), default)));
        Assert.Equal(403, Status(await h.Areas.DeleteGoal(alerts.Id, default)));

        // And a placement at or below the goal, on a patch or on a post; Alerts' goal is 5 and a person set it.
        Assert.Equal(403, Status(await h.ById.PatchCapability(capability.Id, new CapabilityPatchRequest { AreaId = alerts.Id, Level = 5 }, default)));
        Assert.Equal(403, Status(await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = alerts.Id, Level = 2 }, default)));

        h.ActAsPerson();
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(["Alerts", "Billing"], (await h.ListAreasAsync(h.A)).Select(a => a.Name));
        Assert.Null((await h.ListAsync(h.A)).Single().AreaId);
        Assert.Single(await h.Db.Capabilities.ToListAsync());
    }

    [Fact]
    public async Task AKeyAddsAnArea_AtTheTopLevelAndUnderOneWithNoGoal_LastAmongItsSiblings_AndTheEventNamesTheKey()
    {
        var h = await NewAsync();
        await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");
        h.ActAsKey();

        var top = Assert.IsType<CreatedAtActionResult>((await h.Areas.PostArea(h.A, new AreaCreateRequest("Reports", "what it is"), default)).Result);
        var reports = (AreaDto)top.Value!;
        var under = (AreaDto)Assert.IsType<CreatedAtActionResult>(
            (await h.Areas.PostArea(h.A, new AreaCreateRequest("Invoices", null, billing.Id), default)).Result).Value!;
        var second = (AreaDto)Assert.IsType<CreatedAtActionResult>(
            (await h.Areas.PostArea(h.A, new AreaCreateRequest("Refunds", null, billing.Id), default)).Result).Value!;

        Assert.Equal((3, "what it is", null), (reports.Position, reports.Summary, reports.GoalLevel));
        Assert.Equal((billing.Id, 1, 2), (under.ParentId, under.Position, second.Position));
        Assert.Equal("hatch", (await h.AreaEventsAsync(reports.Id)).Single(e => e.Kind == EfHatchProjectEvent.AreaAdded).Actor);
        Assert.Equal("hatch", (await h.AreaEventsAsync(under.Id)).Single(e => e.Kind == EfHatchProjectEvent.AreaAdded).Actor);
    }

    [Fact]
    public async Task AKeyIsRefusedAnAreaWithAPosition_OrUnderOneWithAGoal_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "it works", "run it")).Id, alerts.Id, 3);
        await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(7), default);
        var areas = await h.Db.Areas.CountAsync();
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        var positioned = Assert.IsType<ObjectResult>((await h.Areas.PostArea(h.A, new AreaCreateRequest("Reports", Position: 1), default)).Result);
        var underGoal = Assert.IsType<ObjectResult>((await h.Areas.PostArea(h.A, new AreaCreateRequest("Reports", null, alerts.Id), default)).Result);

        Assert.Equal(403, positioned.StatusCode);
        Assert.Contains("no position", (string)positioned.Value!);
        Assert.Equal(403, underGoal.StatusCode);
        Assert.Contains("Alerts has a goal", (string)underGoal.Value!);
        Assert.Equal(areas, await h.Db.Areas.CountAsync());
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task AKeyAddingAnArea_KeepsTheNameRules()
    {
        var h = await NewAsync();
        await h.AddAreaAsync(h.A, "Alerts");
        h.ActAsKey();

        Assert.Equal(400, Status(await h.Areas.PostArea(h.A, new AreaCreateRequest("alerts"), default)));
        Assert.Equal(400, Status(await h.Areas.PostArea(h.A, new AreaCreateRequest(new string('x', 61)), default)));
        Assert.Equal(400, Status(await h.Areas.PostArea(h.A, new AreaCreateRequest("two\nlines"), default)));
    }

    [Fact]
    public async Task AKeyRenamesAnAreaWithNoGoal_SetsAndClearsItsSummary_AndTheEventNamesTheKey()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        h.ActAsKey();

        var renamed = (await h.Areas.PatchArea(alerts.Id, new AreaPatchRequest(Name: "Paging", Summary: "who gets woken"), default)).Value!;
        Assert.Equal(("Paging", "who gets woken"), (renamed.Name, renamed.Summary));

        var cleared = (await h.Areas.PatchArea(alerts.Id, new AreaPatchRequest(Summary: ""), default)).Value!;
        Assert.Equal(("Paging", null), (cleared.Name, cleared.Summary));

        var events = (await h.AreaEventsAsync(alerts.Id)).Where(e => e.Kind == EfHatchProjectEvent.AreaRenamed).ToList();
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal("hatch", e.Actor));
    }

    [Fact]
    public async Task AKeyIsRefusedARenameOfAnAreaWithAGoal_ButAPersonIsNot_AndAPersonAddsUnderIt()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "it works", "run it")).Id, alerts.Id, 3);
        await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(7), default);
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        var name = Assert.IsType<ObjectResult>((await h.Areas.PatchArea(alerts.Id, new AreaPatchRequest(Name: "Paging"), default)).Result);
        var summary = Assert.IsType<ObjectResult>((await h.Areas.PatchArea(alerts.Id, new AreaPatchRequest(Summary: "x"), default)).Result);

        Assert.Equal((403, 403), (name.StatusCode, summary.StatusCode));
        Assert.Contains("has a goal", (string)name.Value!);
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());

        h.ActAsPerson();
        Assert.Equal("Paging", (await h.Areas.PatchArea(alerts.Id, new AreaPatchRequest(Name: "Paging"), default)).Value!.Name);
        Assert.Equal(alerts.Id, (await h.AddAreaAsync(h.A, "Email", alerts.Id)).ParentId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeyIsRefusedAPatchWholeThatAlsoSendsAParent_NullOrNot(bool withParent)
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        var patch = new AreaPatchRequest(Name: "Renamed") { ParentId = withParent ? billing.Id : null };

        var refused = Assert.IsType<ObjectResult>((await h.Areas.PatchArea(alerts.Id, patch, default)).Result);

        Assert.Equal(403, refused.StatusCode);
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        h.ActAsPerson();
        Assert.Equal(["Alerts", "Billing"], (await h.ListAreasAsync(h.A)).Select(a => a.Name));
    }

    [Fact]
    public async Task AKeyAddingUnderAnAreaOfAnotherProject_Is400()
    {
        var h = await NewAsync();
        var other = await h.AddAreaAsync(h.B, "Elsewhere");
        h.ActAsKey();

        Assert.Equal(400, Status(await h.Areas.PostArea(h.A, new AreaCreateRequest("Reports", null, other.Id), default)));
    }

    [Fact]
    public async Task AKeyIsRefusedAPatchOrADelete_OfACapabilityAtOrBelowTheGoal_ByEitherRoute_ButItsVerdictIsAccepted()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "it works", "run it");
        var loose = await h.AddLooseAsync(h.A, "it also works", "run it");
        await h.PlaceAsync(driven.Id, alerts.Id, 3);
        await h.PlaceAsync(loose.Id, alerts.Id, 4);
        Assert.NotNull((await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(6), default)).Value);
        var before = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        Assert.Equal(403, Status(await h.ById.PatchCapability(loose.Id, new CapabilityPatchRequest(Statement: "changed"), default)));
        Assert.Equal(403, Status(await h.ById.DeleteCapability(loose.Id, default)));
        Assert.Equal(403, Status(await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest(Statement: "changed"), default)));
        Assert.Equal(403, Status(await h.ById.DeleteCapability(driven.Id, default)));
        Assert.Equal(403, Status(await h.Ambitions.PatchCapability(ambition, driven.Id, new CapabilityPatchRequest(Statement: "changed"), default)));
        Assert.Equal(403, Status(await h.Ambitions.DeleteCapability(ambition, driven.Id, default)));
        Assert.Equal(before, await h.Db.ProjectEvents.CountAsync());

        // A verdict is never gated, by either route.
        await h.JudgeAsync(loose.Id, "holds");
        Assert.IsType<CreatedAtActionResult>((await h.Ambitions.PostVerdict(ambition, driven.Id, new CapabilityVerdictRequest("holds", "the code", "abc1234"), default)).Result);
        var judged = (await h.EventsAsync(loose.Id)).First();
        Assert.Equal(EfHatchProjectEvent.CapabilityJudged, judged.Kind);
        Assert.Equal(alerts.Id, judged.AreaId);
        Assert.Equal("hatch", judged.Actor);
        Assert.Equal("holds", (await h.ListAsync(h.A)).Single(c => c.Id == loose.Id).State);

        // A capability in no area is as it was: a key may write it.
        var free = await h.AddLooseAsync(h.A, "a third", "run it");
        Assert.Equal("a third, changed", (await h.ById.PatchCapability(free.Id, new CapabilityPatchRequest(Statement: "a third, changed"), default)).Value!.Statement);
    }

    [Fact]
    public async Task APerson_IsNeverRefusedACapabilityInAnArea()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, alerts.Id, 3);

        Assert.Equal("changed", (await h.EditAsync(capability.Id, "changed")).Statement);
        Assert.IsType<NoContentResult>(await h.ById.DeleteCapability(capability.Id, default));
    }

    // ---- The line is the area's goal ----

    /// <summary>An area of the project with a goal, and a person-placed capability at each of the levels given.</summary>
    private static async Task<(AreaDto Area, CapabilityDto[] Rows)> GoalAreaAsync(Harness h, int goal, params int[] levels)
    {
        var area = await h.AddAreaAsync(h.A, "Billing");

        // The goal first: a goal that is already met is refused.
        Assert.Equal(goal, (await h.Areas.PutGoal(area.Id, new AreaGoalRequest(goal), default)).Value!.GoalLevel);

        var rows = new List<CapabilityDto>();
        foreach (var level in levels)
        {
            var row = await h.AddLooseAsync(h.A, $"works at {level}", "run it");
            rows.Add(await h.PlaceAsync(row.Id, area.Id, level));
        }

        return (area, rows.ToArray());
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task AKeyAdds_OnlyAboveTheGoal_ByEitherRoute(int level, bool allowed)
    {
        var h = await NewAsync();
        var (area, _) = await GoalAreaAsync(h, 6);
        var ambition = await h.FileAmbitionAsync(h.A);
        var rows = await h.Db.Capabilities.CountAsync();
        h.ActAsKey();

        var byProject = await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = level }, default);
        var byAmbition = await h.Ambitions.PostCapability(ambition, new CapabilityCreateRequest("s2", "h") { AreaId = area.Id, Level = level }, default);

        if (allowed)
        {
            Assert.IsType<CreatedAtActionResult>(byProject.Result);
            Assert.IsType<CreatedAtActionResult>(byAmbition.Result);
            Assert.Equal(rows + 2, await h.Db.Capabilities.CountAsync());
            return;
        }

        Assert.Equal(403, Status(byProject));
        Assert.Equal(403, Status(byAmbition));
        Assert.Equal(rows, await h.Db.Capabilities.CountAsync());
    }

    [Fact]
    public async Task ARefusal_IsOneSentence_NamingTheAreaAndTheGoal()
    {
        var h = await NewAsync();
        var (area, _) = await GoalAreaAsync(h, 6);
        h.ActAsKey();

        var refused = Assert.IsType<ObjectResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 4 }, default)).Result);

        Assert.Equal("TRL 4 is within Billing's goal of TRL 6, so writing there is a person's call, not an agent's", refused.Value);
    }

    [Fact]
    public async Task ARefusal_SaysLevel_OnAProjectWithALadder()
    {
        var h = await NewAsync();
        var (area, _) = await GoalAreaAsync(h, 6);
        h.Db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = h.A,
            Stages = "{}",
            Levels = """{"1":{"name":"Seed"}}""",
            Version = 1,
            UpdatedAt = Now,
            UpdatedBy = "Ada",
        });
        await h.Db.SaveChangesAsync();
        h.ActAsKey();

        var refused = Assert.IsType<ObjectResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 4 }, default)).Result);

        Assert.Equal("Level 4 is within Billing's goal of Level 6, so writing there is a person's call, not an agent's", refused.Value);
    }

    [Fact]
    public async Task AKeyMayWriteAnyLevel_WhereTheAreaHasNoGoal()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Billing");
        var row = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(row.Id, area.Id, 2);
        h.ActAsKey();

        var added = (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 1 }, default)).Result).Value!;
        Assert.Equal("changed", (await h.EditAsync(row.Id, "changed")).Statement);
        Assert.Equal(9, (await h.PlaceAsync(row.Id, area.Id, 9)).Level);
        Assert.Null((await h.TakeOutAsync(row.Id)).AreaId);
        Assert.IsType<NoContentResult>(await h.ById.DeleteCapability(added.Id, default));
    }

    [Fact]
    public async Task AKeyIsRefusedEveryWrite_OfARowAtOrBelowTheGoal_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var (area, rows) = await GoalAreaAsync(h, 6, 4, 6);
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        foreach (var row in rows)
        {
            Assert.Equal(403, Status(await h.ById.PatchCapability(row.Id, new CapabilityPatchRequest(Statement: "changed"), default)));
            Assert.Equal(403, Status(await h.ById.PatchCapability(row.Id, new CapabilityPatchRequest(Name: "a name"), default)));
            Assert.Equal(403, Status(await h.ById.PatchCapability(row.Id, new CapabilityPatchRequest { AreaId = area.Id, Level = 8 }, default)));
            Assert.Equal(403, Status(await h.ById.PatchCapability(row.Id, new CapabilityPatchRequest { AreaId = null, Level = null }, default)));
            Assert.Equal(403, Status(await h.ById.DeleteCapability(row.Id, default)));
        }

        h.ActAsPerson();
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(["works at 4", "works at 6"], (await h.ListAsync(h.A)).Select(c => c.Statement).Order());
        Assert.All(await h.ListAsync(h.A), c => Assert.Equal(area.Id, c.AreaId));
    }

    [Fact]
    public async Task AKeyEdits_MovesAndRemoves_ARowAboveTheGoal()
    {
        var h = await NewAsync();
        var (area, rows) = await GoalAreaAsync(h, 6, 8);
        var other = await h.AddAreaAsync(h.A, "Alerts");
        h.ActAsKey();

        Assert.Equal("changed", (await h.EditAsync(rows[0].Id, "changed")).Statement);
        Assert.Equal("a name", (await h.ById.PatchCapability(rows[0].Id, new CapabilityPatchRequest(Name: "a name"), default)).Value!.Name);
        Assert.Equal(9, (await h.PlaceAsync(rows[0].Id, area.Id, 9)).Level);
        Assert.Equal((other.Id, 7), ((await h.PlaceAsync(rows[0].Id, other.Id, 7)) is var moved ? (moved.AreaId!.Value, moved.Level!.Value) : default));
        Assert.Null((await h.TakeOutAsync(rows[0].Id)).AreaId);
        Assert.Equal(2, (await h.PlaceAsync(rows[0].Id, other.Id, 2)).Level);
        Assert.IsType<NoContentResult>(await h.ById.DeleteCapability(rows[0].Id, default));
    }

    [Fact]
    public async Task AMove_IsCheckedAtBothEnds()
    {
        var h = await NewAsync();
        var (area, rows) = await GoalAreaAsync(h, 6, 8);
        var free = await h.AddAreaAsync(h.A, "Alerts");
        h.ActAsKey();

        // Into the goal's range, from above it.
        Assert.Equal(403, Status(await h.ById.PatchCapability(rows[0].Id, new CapabilityPatchRequest { AreaId = area.Id, Level = 5 }, default)));
        // Out of it, from within it: the row is a person's.
        h.ActAsPerson();
        var inside = await h.PlaceAsync(rows[0].Id, area.Id, 3);
        h.ActAsKey();
        Assert.Equal(403, Status(await h.ById.PatchCapability(inside.Id, new CapabilityPatchRequest { AreaId = free.Id, Level = 8 }, default)));
        Assert.Equal(403, Status(await h.ById.PatchCapability(inside.Id, new CapabilityPatchRequest { AreaId = area.Id, Level = 9 }, default)));

        h.ActAsPerson();
        Assert.Equal((area.Id, 3), ((await h.ListAsync(h.A)).Single() is var row ? (row.AreaId!.Value, row.Level!.Value) : default));
    }

    [Fact]
    public async Task ABadArea_IsA400_BeforeTheGoalIsAsked()
    {
        var h = await NewAsync();
        await GoalAreaAsync(h, 6);
        h.ActAsKey();

        Assert.IsType<BadRequestObjectResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = 999, Level = 2 }, default)).Result);
    }

    [Fact]
    public async Task ADrivenRow_MeetsTheAmbitionsGateToo_AndTheGoal()
    {
        var h = await NewAsync();
        var (area, _) = await GoalAreaAsync(h, 6);
        var ambition = await h.FileAmbitionAsync(h.A);
        var driven = await h.AddDrivenAsync(ambition, "it works", "run it");
        await h.PlaceAsync(driven.Id, area.Id, 8);
        h.ActAsKey();

        // Before the implementation column the row above the goal is the key's to write...
        Assert.Equal("changed", (await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest(Statement: "changed"), default)).Value!.Statement);
        Assert.Equal("again", (await h.Ambitions.PatchCapability(ambition, driven.Id, new CapabilityPatchRequest(Statement: "again"), default)).Value!.Statement);
        // ...and below the goal it is not.
        Assert.Equal(403, Status(await h.Ambitions.PostCapability(ambition, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 3 }, default)));

        // Past the column, the ambition's own gate refuses it, whatever the level.
        h.ActAsPerson();
        await MoveAmbitionToAsync(h, ambition, "doing");
        h.ActAsKey();
        Assert.Equal(403, Status(await h.ById.PatchCapability(driven.Id, new CapabilityPatchRequest(Statement: "late"), default)));
        Assert.Equal(403, Status(await h.Ambitions.PatchCapability(ambition, driven.Id, new CapabilityPatchRequest(Statement: "late"), default)));
        Assert.Equal(403, Status(await h.ById.DeleteCapability(driven.Id, default)));
    }

    [Fact]
    public async Task APerson_IsNeverRefused_WhateverTheGoal()
    {
        var h = await NewAsync();
        var (area, rows) = await GoalAreaAsync(h, 6, 4);

        Assert.Equal(2, (await h.PlaceAsync(rows[0].Id, area.Id, 2)).Level);
        Assert.IsType<CreatedAtActionResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 1 }, default)).Result);
        Assert.IsType<NoContentResult>(await h.ById.DeleteCapability(rows[0].Id, default));
    }

    [Fact]
    public async Task AKeysVerdict_IsNeverGated_AtOrBelowTheGoal()
    {
        var h = await NewAsync();
        var (_, rows) = await GoalAreaAsync(h, 6, 3);
        h.ActAsKey();

        await h.JudgeAsync(rows[0].Id, "holds");

        Assert.Equal("holds", (await h.ListAsync(h.A)).Single().State);
    }

    // ---- Who placed it last ----

    [Fact]
    public async Task APlacement_RemembersWhetherAKeyMadeIt_AndAPersonsClearsIt()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Billing");
        var old = await h.AddLooseAsync(h.A, "from a person", "run it");
        h.ActAsKey();
        var draft = (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 5 }, default)).Result).Value!;

        Assert.True(await PlacedByKeyAsync(h, draft.Id));
        Assert.False(await PlacedByKeyAsync(h, old.Id));

        // Editing the words does not clear it.
        await h.EditAsync(draft.Id, "reworded");
        Assert.True(await PlacedByKeyAsync(h, draft.Id));

        // A key placing the row sets it; a person doing so, even to where it already is, clears it.
        await h.PlaceAsync(old.Id, area.Id, 7);
        Assert.True(await PlacedByKeyAsync(h, old.Id));
        h.ActAsPerson();
        await h.PlaceAsync(old.Id, area.Id, 7);
        Assert.False(await PlacedByKeyAsync(h, old.Id));
        await h.PlaceAsync(draft.Id, area.Id, 6);
        Assert.False(await PlacedByKeyAsync(h, draft.Id));
    }

    [Fact]
    public async Task APersonReSendingTheSamePlacement_WritesNoProjectEvent()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Billing");
        h.ActAsKey();
        var draft = (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
            (await h.Projects.PostCapability(h.A, new CapabilityCreateRequest("s", "h") { AreaId = area.Id, Level = 5 }, default)).Result).Value!;
        h.ActAsPerson();
        var events = (await h.EventsAsync(draft.Id)).Count(e => e.Kind != EfHatchProjectEvent.LevelChanged);

        await h.PlaceAsync(draft.Id, area.Id, 5);

        Assert.Equal(events, (await h.EventsAsync(draft.Id)).Count(e => e.Kind != EfHatchProjectEvent.LevelChanged));
        Assert.False(await PlacedByKeyAsync(h, draft.Id));
    }

    [Fact]
    public async Task ARowFromBeforeTheColumn_ReadsAsAPersons()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Billing");
        var row = await h.AddLooseAsync(h.A, "old", "run it");
        await h.PlaceAsync(row.Id, area.Id, 4);

        Assert.False(await PlacedByKeyAsync(h, row.Id));
        Assert.False(new EfHatchCapability { Position = null, Statement = "s", HowToTell = "h", CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now }.PlacedByKey);
    }

    [Fact]
    public async Task ASetOrClearedGoal_MovesNoAreasLevel()
    {
        var h = await NewAsync();
        var (area, rows) = await GoalAreaAsync(h, 6, 3);
        await h.JudgeAsync(rows[0].Id, "holds");
        var history = await h.Db.AreaLevels.CountAsync();

        await h.Areas.PutGoal(area.Id, new AreaGoalRequest(9), default);
        await h.Areas.PutGoal(area.Id, new AreaGoalRequest(1), default);
        await h.Areas.DeleteGoal(area.Id, default);

        Assert.Equal(history, await h.Db.AreaLevels.CountAsync());
    }

    private static async Task<bool> PlacedByKeyAsync(Harness h, long id) =>
        (await h.Db.Capabilities.AsNoTracking().SingleAsync(c => c.Id == id)).PlacedByKey;

    private static async Task MoveAmbitionToAsync(Harness h, string key, string status)
    {
        var number = int.Parse(key.Substring(key.IndexOf('-') + 1));
        var issue = await h.Db.Issues.SingleAsync(i => i.Number == number && i.ProjectId == h.A);
        issue.StatusId = (await h.Db.Statuses.SingleAsync(s => s.Name == status)).Id;
        await h.Db.SaveChangesAsync();
    }

    // ---- Acceptance 5: names ----

    [Fact]
    public async Task TwoAreasInOneProject_CannotShareAName_HoweverItIsCasedAndWhereverTheySit()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var billing = await h.AddAreaAsync(h.A, "Billing");

        Assert.Contains("already in this project", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("ALERTS"), default)));
        Assert.Contains("already in this project", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("  alerts  ", ParentId: billing.Id), default)));
        Assert.Contains("already in this project", await h.RefusedAsync(h.Areas.PatchArea(billing.Id, new AreaPatchRequest(Name: "aLeRtS"), default)));

        var under = await h.AddAreaAsync(h.A, "Email", alerts.Id);
        Assert.Contains("already in this project", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("email"), default)));
        Assert.Equal(["Alerts", "Billing", "Email"], (await h.ListAreasAsync(h.A)).Select(a => a.Name).Order());
        Assert.Equal(alerts.Id, under.ParentId);

        // The same name in another project is not a clash, and an area may change its own case.
        await h.AddAreaAsync(h.B, "Alerts");
        Assert.Equal("ALERTS", (await h.PatchAreaAsync(alerts.Id, new AreaPatchRequest(Name: "ALERTS"))).Name);
    }

    [Fact]
    public async Task ANameIsOneLineOf1To60Characters_AndASummaryAtMost300()
    {
        var h = await NewAsync();

        foreach (var bad in new[] { "", "   ", new string('x', 61), "two\nlines", "two\rlines" })
            Assert.Contains("1 to 60", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest(bad), default)));
        Assert.Contains("summary is at most 300", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("Ok", new string('s', 301)), default)));

        var edge = await h.AddAreaAsync(h.A, new string('x', 60), summary: new string('s', 300));
        Assert.Equal(60, edge.Name.Length);
        Assert.Equal(300, edge.Summary!.Length);
        Assert.Contains("1 to 60", await h.RefusedAsync(h.Areas.PatchArea(edge.Id, new AreaPatchRequest(Name: ""), default)));
        Assert.Contains("summary is at most 300", await h.RefusedAsync(h.Areas.PatchArea(edge.Id, new AreaPatchRequest(Summary: new string('s', 301)), default)));

        // Trimmed, and a blank summary clears it.
        var trimmed = await h.AddAreaAsync(h.A, "  Padded  ", summary: "  words  ");
        Assert.Equal(("Padded", "words"), (trimmed.Name, trimmed.Summary));
        Assert.Null((await h.PatchAreaAsync(trimmed.Id, new AreaPatchRequest(Summary: " "))).Summary);
        Assert.Equal(["Padded"], (await h.ListAreasAsync(h.A)).Where(a => a.Id == trimmed.Id).Select(a => a.Name));
    }

    [Fact]
    public async Task APositionOnAddAndTheOrderBody_AreHeldToTheSiblings()
    {
        var h = await NewAsync();
        var one = await h.AddAreaAsync(h.A, "One");
        var two = await h.AddAreaAsync(h.A, "Two");

        var first = await h.AddAreaAsync(h.A, "Zero", position: 1);
        Assert.Equal(["Zero", "One", "Two"], (await h.ListAreasAsync(h.A)).Select(a => a.Name));
        Assert.Equal(1, first.Position);
        Assert.Contains("outside 1 to 4", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("Far", Position: 9), default)));
        Assert.Contains("outside 1 to 4", await h.RefusedAsync(h.Areas.PostArea(h.A, new AreaCreateRequest("Far", Position: 0), default)));

        Assert.Contains("twice", await h.RefusedAsync(h.Areas.PutOrder(h.A, new AreaOrderRequest(null, [one.Id, one.Id, two.Id]), default)));
        Assert.Contains("is not one of those under", await h.RefusedAsync(h.Areas.PutOrder(h.A, new AreaOrderRequest(null, [one.Id, two.Id, 999_999]), default)));
        Assert.Contains("must name every one", await h.RefusedAsync(h.Areas.PutOrder(h.A, new AreaOrderRequest(null, [one.Id, two.Id]), default)));
        Assert.Contains("is not an area of this project", await h.RefusedAsync(h.Areas.PutOrder(h.A, new AreaOrderRequest(999_999, []), default)));
        Assert.Equal(["Zero", "One", "Two"], (await h.ListAreasAsync(h.A)).Select(a => a.Name));
    }

    [Fact]
    public async Task ATopLevelAreaMovesWithEverythingUnderIt()
    {
        var h = await NewAsync();
        var one = await h.AddAreaAsync(h.A, "One");
        var two = await h.AddAreaAsync(h.A, "Two");
        await h.AddAreaAsync(h.A, "Under one", one.Id);

        await h.OrderAsync(h.A, null, two.Id, one.Id);

        Assert.Equal(["Two", "One", "Under one"], (await h.ListAreasAsync(h.A)).Select(a => a.Name));
    }

    // ---- Acceptance 6: scope ----

    [Fact]
    public async Task AProjectThatIsNotAVisibleBoard_HasNoAreasToRead_OrWrite()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Areas.GetAreas(999_999, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Areas.PostArea(999_999, new AreaCreateRequest("Alerts"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Areas.PutOrder(999_999, new AreaOrderRequest(null, []), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Areas.PatchArea(999_999, new AreaPatchRequest(Name: "x"), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Areas.DeleteArea(999_999, default));
        Assert.IsType<NotFoundResult>((await h.Areas.GetEvents(999_999, default)).Result);
    }

    [Fact]
    public async Task AnAreasHistory_ReadsAfterItIsRemoved_AndIs404OnlyWithNoRowAndNoEvent()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Alerts");
        Assert.IsType<NoContentResult>(await h.Areas.DeleteArea(area.Id, default));

        Assert.Equal([EfHatchProjectEvent.AreaRemoved, EfHatchProjectEvent.AreaAdded], (await h.AreaEventsAsync(area.Id)).Select(e => e.Kind));
    }

    [Fact]
    public async Task DeletingAnAreaClosesTheGapAmongItsSiblings()
    {
        var h = await NewAsync();
        var one = await h.AddAreaAsync(h.A, "One");
        await h.AddAreaAsync(h.A, "Two");
        await h.AddAreaAsync(h.A, "Three");

        Assert.IsType<NoContentResult>(await h.Areas.DeleteArea(one.Id, default));

        Assert.Equal([("Two", 1), ("Three", 2)], (await h.ListAreasAsync(h.A)).Select(a => (a.Name, a.Position)));
    }

    // ---- Goals ----

    [Fact]
    public async Task APersonSetsAGoal_ChangesIt_SendsItAgain_ClearsIt_AndClearsItAgain_AndEachRealChangeLeavesAnEvent()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "it works", "run it")).Id, alerts.Id, 3);

        var set = (await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(7, new DateOnly(2027, 6, 30)), default)).Value!;
        Assert.Equal(7, set.GoalLevel);
        Assert.Equal(new DateOnly(2027, 6, 30), set.GoalBy);

        var changed = (await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(8), default)).Value!;
        Assert.Equal(8, changed.GoalLevel);
        Assert.Null(changed.GoalBy);

        // The same again is an answer, and writes nothing.
        var before = await h.Db.ProjectEvents.CountAsync();
        Assert.Equal(8, (await h.Areas.PutGoal(alerts.Id, new AreaGoalRequest(8), default)).Value!.GoalLevel);
        Assert.Equal(before, await h.Db.ProjectEvents.CountAsync());

        Assert.IsType<NoContentResult>(await h.Areas.DeleteGoal(alerts.Id, default));
        var cleared = (await h.ListAreasAsync(h.A)).Single();
        Assert.Null(cleared.GoalLevel);
        Assert.Null(cleared.GoalBy);

        before = await h.Db.ProjectEvents.CountAsync();
        Assert.IsType<NoContentResult>(await h.Areas.DeleteGoal(alerts.Id, default));
        Assert.Equal(before, await h.Db.ProjectEvents.CountAsync());

        var events = (await h.AreaEventsAsync(alerts.Id)).Where(e => e.Kind.StartsWith("goal_")).ToList();
        Assert.Equal([EfHatchProjectEvent.GoalCleared, EfHatchProjectEvent.GoalSet, EfHatchProjectEvent.GoalSet], events.Select(e => e.Kind));

        var clear = events[0].Payload!.Value;
        Assert.Equal(8, clear.GetProperty("from").GetProperty("level").GetInt32());
        Assert.Equal(JsonValueKind.Null, clear.GetProperty("to").ValueKind);

        var change = events[1].Payload!.Value;
        Assert.Equal(7, change.GetProperty("from").GetProperty("level").GetInt32());
        Assert.Equal("2027-06-30", change.GetProperty("from").GetProperty("by").GetString());
        Assert.Equal(8, change.GetProperty("to").GetProperty("level").GetInt32());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("to").GetProperty("by").ValueKind);

        var first = events[2].Payload!.Value;
        Assert.Equal(JsonValueKind.Null, first.GetProperty("from").ValueKind);
        Assert.Equal(alerts.Id, first.GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task AGoalIsRefused_AtZeroOrTen_AtOrBelowTheAreasLevel_ForAHeading_AndAtNine()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Alerts");
        var heading = await h.AddAreaAsync(h.A, "Platform");
        await h.AddAreaAsync(h.A, "Child", heading.Id);
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, area.Id, 4);
        await h.JudgeAsync(capability.Id, EfHatchCapabilityVerdict.Holds);
        var top = await h.AddAreaAsync(h.A, "Live");
        var nine = await h.AddLooseAsync(h.A, "all of it", "run it");
        await h.PlaceAsync(nine.Id, top.Id, 9);
        await h.JudgeAsync(nine.Id, EfHatchCapabilityVerdict.Holds);
        var events = await h.Db.ProjectEvents.CountAsync();

        Assert.Equal("a goal is a level from 1 to 9", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(0), default)));
        Assert.Equal("a goal is a level from 1 to 9", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(10), default)));
        Assert.Equal("Alerts stands at TRL 4, so a goal is a level above 4", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(4), default)));
        Assert.Equal("Alerts stands at TRL 4, so a goal is a level above 4", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(2), default)));
        Assert.Equal(
            "Platform is a heading - it has no level, so it takes no goal", await h.RefusedAsync(h.Areas.PutGoal(heading.Id, new AreaGoalRequest(5), default)));

        Assert.Equal("Live stands at TRL 9, so there is nothing left to aim at", await h.RefusedAsync(h.Areas.PutGoal(top.Id, new AreaGoalRequest(9), default)));

        Assert.All(await h.ListAreasAsync(h.A), a => Assert.Null(a.GoalLevel));
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
    }

    // ---- A note on an area ----

    [Fact]
    public async Task APersonSetsANote_RestampsItOnEverySave_AndClearsIt_EachLeavingAnEventNamingThem()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        Assert.Null(alerts.Note);

        var set = await h.SetNoteAsync(alerts.Id, "  Invite-only for now.  ");
        Assert.Equal(("Invite-only for now.", "a person", Now), (set.Note, set.NoteBy, set.NoteAt));

        // The same text again is a confirmation: it restamps who and when, and says so in the history.
        h.Time.Advance(TimeSpan.FromDays(3));
        var again = await h.SetNoteAsync(alerts.Id, "Invite-only for now.");
        Assert.Equal(Now.AddDays(3), again.NoteAt);
        Assert.Equal(2, (await h.AreaEventsAsync(alerts.Id)).Count(e => e.Kind == EfHatchProjectEvent.NoteSet));

        var changed = await h.SetNoteAsync(alerts.Id, "Open to everyone.");
        var newest = (await h.AreaEventsAsync(alerts.Id)).First();
        Assert.Equal((EfHatchProjectEvent.NoteSet, "a person"), (newest.Kind, newest.Actor));
        Assert.Equal("Invite-only for now.", newest.Payload!.Value.GetProperty("from").GetString());
        Assert.Equal(changed.Note, newest.Payload!.Value.GetProperty("to").GetString());

        Assert.IsType<NoContentResult>(await h.Areas.DeleteNote(alerts.Id, default));
        var cleared = (await h.ListAreasAsync(h.A)).Single();
        Assert.Equal((null, null, null), (cleared.Note, cleared.NoteBy, cleared.NoteAt));
        var clearEvent = (await h.AreaEventsAsync(alerts.Id)).First();
        Assert.Equal((EfHatchProjectEvent.NoteCleared, "a person"), (clearEvent.Kind, clearEvent.Actor));
        Assert.Equal("Open to everyone.", clearEvent.Payload!.Value.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, clearEvent.Payload!.Value.GetProperty("to").ValueKind);
    }

    [Fact]
    public async Task ClearingAnAreaWithNoNote_Succeeds_AndWritesNoEvent()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var events = await h.Db.ProjectEvents.CountAsync();

        Assert.IsType<NoContentResult>(await h.Areas.DeleteNote(alerts.Id, default));

        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.IsType<NotFoundResult>(await h.Areas.DeleteNote(9999, default));
        Assert.IsType<NotFoundResult>((await h.Areas.PutNote(9999, new AreaNoteRequest("x"), default)).Result);
    }

    [Fact]
    public async Task ANoteIs1To300Characters_Trimmed_AndARefusalLeavesTheOldNoteAlone()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.SetNoteAsync(alerts.Id, "kept");
        var events = await h.Db.ProjectEvents.CountAsync();

        foreach (var bad in new[] { "", "   ", "\n", new string('n', 301), "  " + new string('n', 301) + "  " })
            Assert.Contains("1 to 300", await h.RefusedAsync(h.Areas.PutNote(alerts.Id, new AreaNoteRequest(bad), default)));

        Assert.Equal("kept", (await h.ListAreasAsync(h.A)).Single().Note);
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());

        // The edge is allowed, and spaces around it do not count.
        Assert.Equal(300, (await h.SetNoteAsync(alerts.Id, " " + new string('n', 300) + " ")).Note!.Length);
    }

    [Fact]
    public async Task AKeyIsRefusedANote_Set_OrCleared_AndLeavesNoEvent()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        await h.SetNoteAsync(alerts.Id, "mine");
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        Assert.Equal(403, Status(await h.Areas.PutNote(alerts.Id, new AreaNoteRequest("a key's"), default)));
        Assert.Equal(403, Status(await h.Areas.DeleteNote(alerts.Id, default)));

        // A key still reads the note.
        var read = (await h.Areas.GetAreas(h.A, default)).Value!.Single();
        Assert.Equal(("mine", "a person"), (read.Note, read.NoteBy));
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task ANote_NeverMovesALevel_AndSurvivesARename()
    {
        var h = await NewAsync();
        var alerts = await h.AddAreaAsync(h.A, "Alerts");
        var levels = await h.Db.AreaLevels.CountAsync();

        await h.SetNoteAsync(alerts.Id, "kept");
        await h.PatchAreaAsync(alerts.Id, new AreaPatchRequest(Name: "Paging"));

        Assert.Equal(levels, await h.Db.AreaLevels.CountAsync());
        Assert.Equal("kept", (await h.ListAreasAsync(h.A)).Single().Note);
    }

    [Fact]
    public async Task AMetGoal_CannotBeSentAgain_OrGetANewDateAlone_ButCanBeCleared()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Alerts");
        var capability = await h.AddLooseAsync(h.A, "it works", "run it");
        await h.PlaceAsync(capability.Id, area.Id, 7);
        Assert.Equal(7, (await h.Areas.PutGoal(area.Id, new AreaGoalRequest(7, new DateOnly(2027, 1, 1)), default)).Value!.GoalLevel);

        await h.JudgeAsync(capability.Id, EfHatchCapabilityVerdict.Holds);
        var events = await h.Db.ProjectEvents.CountAsync();

        // The goal is met, so the same level and a new date alone are both refused, before the same-again check.
        Assert.Equal("Alerts stands at TRL 7, so a goal is a level above 7", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(7, new DateOnly(2027, 1, 1)), default)));
        Assert.Equal("Alerts stands at TRL 7, so a goal is a level above 7", await h.RefusedAsync(h.Areas.PutGoal(area.Id, new AreaGoalRequest(7, new DateOnly(2028, 1, 1)), default)));
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(7, (await h.ListAreasAsync(h.A)).Single().GoalLevel);

        Assert.IsType<NoContentResult>(await h.Areas.DeleteGoal(area.Id, default));
        Assert.Null((await h.ListAreasAsync(h.A)).Single().GoalLevel);
    }

    [Fact]
    public async Task AGoalDateInThePast_IsAccepted()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "it works", "run it")).Id, area.Id, 3);

        Assert.Equal(new DateOnly(2020, 1, 1), (await h.Areas.PutGoal(area.Id, new AreaGoalRequest(5, new DateOnly(2020, 1, 1)), default)).Value!.GoalBy);
    }

    [Fact]
    public async Task ASetGoal_MovesNoIssueAndWritesNoIssueEvent()
    {
        var h = await NewAsync();
        var area = await h.AddAreaAsync(h.A, "Alerts");
        await h.PlaceAsync((await h.AddLooseAsync(h.A, "it works", "run it")).Id, area.Id, 3);
        var issues = await h.Db.Issues.CountAsync();
        var issueEvents = await h.Db.IssueEvents.CountAsync();

        await h.Areas.PutGoal(area.Id, new AreaGoalRequest(6), default);
        await h.Areas.DeleteGoal(area.Id, default);

        Assert.Equal(issues, await h.Db.Issues.CountAsync());
        Assert.Equal(issueEvents, await h.Db.IssueEvents.CountAsync());
    }

    [Fact]
    public async Task AGoalOnAMissingArea_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Areas.PutGoal(999, new AreaGoalRequest(5), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Areas.DeleteGoal(999, default));
    }

    // ---- The harness ----

    private static int Status<T>(ActionResult<T> result) => Assert.IsAssignableFrom<ObjectResult>(result.Result).StatusCode!.Value;

    private static int Status(IActionResult result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode!.Value;

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AreasController Areas { get; init; }
        public required ProjectCapabilitiesController Projects { get; init; }
        public required CapabilitiesController ById { get; init; }
        public required IssueCapabilitiesController Ambitions { get; init; }
        public required IssuesController Issues { get; init; }
        public required int A { get; init; }
        public required int B { get; init; }

        private readonly EfPerson _person = new() { Name = "a person", CreatedAt = Now, UpdatedAt = Now };

        public void ActAsKey()
        {
            Caller.Person = null;
            Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        }

        public void ActAsPerson()
        {
            Caller.Person = _person;
            Caller.ApiKey = null;
        }

        /// <summary>A patch that sends <c>parentId</c>, null included.</summary>
        public AreaPatchRequest Parent(long? parentId) => new() { ParentId = parentId };

        public async Task<AreaDto> AddAreaAsync(int project, string name, long? parentId = null, int? position = null, string? summary = null) =>
            (AreaDto)Assert.IsType<CreatedAtActionResult>(
                (await Areas.PostArea(project, new AreaCreateRequest(name, summary, parentId, position), default)).Result).Value!;

        public async Task<AreaDto> PatchAreaAsync(long id, AreaPatchRequest request) =>
            (await Areas.PatchArea(id, request, default)).Value!;

        public async Task<AreaDto> SetNoteAsync(long id, string text) =>
            (await Areas.PutNote(id, new AreaNoteRequest(text), default)).Value!;

        public async Task<AreaDto[]> ListAreasAsync(int project) => (await Areas.GetAreas(project, default)).Value!;

        public async Task OrderAsync(int project, long? parentId, params long[] ids) =>
            Assert.NotNull((await Areas.PutOrder(project, new AreaOrderRequest(parentId, ids), default)).Value);

        // What was written to the project's event log; the level history's own level_changed lines are AreaLevelLedgerTests'.
        public async Task<IReadOnlyList<ProjectEventDto>> AreaEventsAsync(long id) =>
            (await Areas.GetEvents(id, default)).Value!.Where(e => e.Kind != EfHatchProjectEvent.LevelChanged).ToList();

        /// <summary>The sentence a refused call answered, failing where it was not refused with a 400.</summary>
        public async Task<string> RefusedAsync<T>(Task<ActionResult<T>> call)
        {
            var bad = Assert.IsType<BadRequestObjectResult>((await call).Result);
            return (string)bad.Value!;
        }

        public async Task<string> FileAmbitionAsync(int project) =>
            ((IssueDto)((CreatedAtActionResult)(await Issues.CreateIssue(
                new IssueCreateRequest(project, "ambition", "an ambition", null, null, null, null), default)).Result!).Value!).Key;

        public async Task<CapabilityDto> AddLooseAsync(int project, string statement, string howToTell) =>
            (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
                (await Projects.PostCapability(project, new CapabilityCreateRequest(statement, howToTell), default)).Result).Value!;

        public async Task<CapabilityDto> AddDrivenAsync(string ambition, string statement, string howToTell) =>
            (CapabilityDto)Assert.IsType<CreatedAtActionResult>(
                (await Ambitions.PostCapability(ambition, new CapabilityCreateRequest(statement, howToTell), default)).Result).Value!;

        public async Task<CapabilityDto[]> ListAsync(int project) => (await Projects.GetCapabilities(project, false, default)).Value!;

        public async Task<CapabilityDto> EditAsync(long id, string statement) =>
            (await ById.PatchCapability(id, new CapabilityPatchRequest(statement), default)).Value!;

        public async Task<CapabilityDto> PlaceAsync(long id, long areaId, int level) =>
            (await ById.PatchCapability(id, new CapabilityPatchRequest { AreaId = areaId, Level = level }, default)).Value!;

        public async Task<CapabilityDto> TakeOutAsync(long id) =>
            (await ById.PatchCapability(id, new CapabilityPatchRequest { AreaId = null, Level = null }, default)).Value!;

        public async Task JudgeAsync(long id, string verdict) =>
            Assert.IsType<CreatedAtActionResult>(
                (await ById.PostVerdict(id, new CapabilityVerdictRequest(verdict, "the code", "abc1234"), default)).Result);

        /// <summary>The capability's project history, newest first.</summary>
        public async Task<IReadOnlyList<ProjectEventDto>> EventsAsync(long id) => (await ById.GetEvents(id, default)).Value!;
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var b = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        db.AddRange(a, b);
        db.AddRange(
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true },
            new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        return new Harness
        {
            Db = db,
            Caller = caller,
            Time = time,
            Areas = new AreasController(db, actors, caller, time),
            Projects = new ProjectCapabilitiesController(db, caller, time),
            ById = new CapabilitiesController(db, caller, time),
            Ambitions = new IssueCapabilitiesController(db, caller, time),
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            A = a.Id,
            B = b.Id,
        };
    }
}
