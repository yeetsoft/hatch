using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Hatch's API, and mostly the three properties that are expensive to get wrong
/// later: an issue key means one issue forever, a hierarchy stays a tree, and
/// every mutation leaves exactly one honest line in the audit trail.
/// </summary>
public class IssuesControllerTests
{
    // ---- Numbering ----

    [Fact]
    public async Task IssueNumbers_CountUpWithinAProject()
    {
        var h = await NewAsync();

        var first = await h.CreateAsync("task", "the first thing");
        var second = await h.CreateAsync("task", "the second thing");

        Assert.Equal("AER-1", first.Key);
        Assert.Equal("AER-2", second.Key);
    }

    [Fact]
    public async Task TwoProjects_NumberThemselvesIndependently()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "hatch work");

        var other = await h.CreateAsync("task", "ops work", projectId: h.OtherProjectId);

        Assert.Equal("OPS-1", other.Key);
    }

    /// <summary>
    /// A number is never handed back. <c>AER-12</c> in an old chat log has to
    /// be a dead link rather than a different ticket, which is why the counter
    /// is a column and not <c>MAX(Number) + 1</c>.
    /// </summary>
    [Fact]
    public async Task ADeletedIssuesNumber_IsNotReused()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "doomed");
        await h.Issues.DeleteIssue("AER-1", default);

        var next = await h.CreateAsync("task", "after it");

        Assert.Equal("AER-2", next.Key);
    }

    [Fact]
    public async Task ANewIssue_LandsInTheLeftmostColumnAtTheBottom()
    {
        var h = await NewAsync();
        var first = await h.CreateAsync("task", "first");

        var second = await h.CreateAsync("task", "second");

        Assert.Equal(h.Inbox, first.StatusId);
        Assert.Equal(h.Inbox, second.StatusId);
        Assert.True(second.Rank > first.Rank);
    }

    // ---- Where a program files ----

    [Fact]
    public async Task AKeysIssue_IsBornInTheTickedColumn()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);
        h.Caller.Key = AProgram();

        var issue = await h.CreateAsync("task", "filed by a key");

        Assert.Equal(h.Todo, issue.StatusId);
    }

    [Fact]
    public async Task AKeysIssue_IsBornInTheTickedColumn_WithAParent()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);
        h.Caller.Key = AProgram();

        var issue = await h.CreateAsync("story", "filed under a parent", parentKey: "AER-1");

        Assert.Equal(h.Todo, issue.StatusId);
    }

    [Fact]
    public async Task APersonsIssue_IsBornLeftmost_WhileTheColumnIsTicked()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);

        var issue = await h.CreateAsync("task", "filed by a person");

        Assert.Equal(h.Inbox, issue.StatusId);
    }

    [Fact]
    public async Task AnIssueFiledByNobody_IsCreatedByTheOperator()
    {
        var h = await NewAsync();
        h.Caller.Person = null;

        var issue = await h.CreateAsync("task", "filed by nobody");

        Assert.Equal("operator", issue.CreatedBy);
    }

    [Fact]
    public async Task AnIssueAPersonFiles_ReadsNoStandIn()
    {
        var h = await NewAsync();

        var filed = await h.CreateAsync("task", "filed by a person");

        Assert.False(filed.TitleStandIn);
        Assert.False(Value(await h.Issues.GetIssue(filed.Key, default)).TitleStandIn);
        Assert.False((await h.Db.Issues.AsNoTracking().SingleAsync()).TitleStandIn);
    }

    [Fact]
    public async Task AnIssueAKeyFiles_ReadsNoStandIn()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var filed = await h.CreateAsync("task", "filed by a key");

        Assert.False(filed.TitleStandIn);
        Assert.False(Value(await h.Issues.GetIssue(filed.Key, default)).TitleStandIn);
    }

    [Fact]
    public async Task AMarkedIssue_ReadsTrue_AndAPersonsRetitleClearsItForGood()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "Weave: the next thread");
        await MarkAsync(h);
        Assert.True(Value(await h.Issues.GetIssue("AER-1", default)).TitleStandIn);

        var retitled = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "Find the next thread"), default));
        Assert.False(retitled.TitleStandIn);

        await h.Issues.PatchIssue("AER-1", Patch(title: "Weave: the next thread"), default);
        Assert.False(Value(await h.Issues.GetIssue("AER-1", default)).TitleStandIn);
    }

    [Fact]
    public async Task AKeysRetitle_ClearsTheMark()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "Weave: the next thread");
        await MarkAsync(h);
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var retitled = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "Find the next thread"), default));

        Assert.False(retitled.TitleStandIn);
        Assert.False((await h.Db.Issues.AsNoTracking().SingleAsync()).TitleStandIn);
    }

    [Fact]
    public async Task AnEditThatSendsTheTitleBackUnchanged_LeavesTheMark()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "Weave: the next thread");
        await MarkAsync(h);

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "Weave: the next thread"), default));

        Assert.True(patched.TitleStandIn);
        Assert.True((await h.Db.Issues.AsNoTracking().SingleAsync()).TitleStandIn);
    }

    private static async Task MarkAsync(Harness h)
    {
        var row = await h.Db.Issues.SingleAsync();
        row.TitleStandIn = true;
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task AKeyFiledIssue_CarriesTheKeysNameOnItsCard()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var issue = await h.CreateAsync("task", "filed by a key");

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        Assert.Equal("hatch", Assert.Single(cards, c => c.Key == issue.Key).CreatedBy);
    }

    [Fact]
    public async Task NothingTicked_BothCallersLandLeftmost()
    {
        var h = await NewAsync();

        var person = await h.CreateAsync("task", "filed by a person");
        h.Caller.Key = AProgram();
        var key = await h.CreateAsync("task", "filed by a key");

        Assert.Equal(h.Inbox, person.StatusId);
        Assert.Equal(h.Inbox, key.StatusId);
    }

    [Fact]
    public async Task ATickedColumnMadeDeferred_FilesLeftmostAgain()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();
        h.Caller.Key = AProgram();

        var issue = await h.CreateAsync("task", "filed after the tick went stale");

        Assert.Equal(h.Inbox, issue.StatusId);
    }

    [Fact]
    public async Task ATickedColumnMadeTerminal_FilesLeftmostAgain()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsTerminal = true;
        await h.Db.SaveChangesAsync();
        h.Caller.Key = AProgram();

        var issue = await h.CreateAsync("task", "filed after the tick went stale");

        Assert.Equal(h.Inbox, issue.StatusId);
    }

    [Fact]
    public async Task AKeysIssue_LandsBelowOneAlreadyInTheTickedColumn()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);
        h.Caller.Key = AProgram();

        var first = await h.CreateAsync("task", "first");
        var second = await h.CreateAsync("task", "second");

        Assert.Equal(h.Todo, first.StatusId);
        Assert.Equal(h.Todo, second.StatusId);
        Assert.True(second.Rank > first.Rank);
    }

    /// <summary>The key a test files as, when it wants the caller to be a program rather than a person.</summary>
    private static EfApiKey AProgram() => new()
    {
        Name = "hatch",
        Hash = [1],
        Prefix = "hatch_ak_x",
        CreatedAt = Now,
    };

    // ---- Resolving a key ----

    [Fact]
    public async Task AnIssueKey_ResolvesWhateverCaseItIsTypedIn()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        Assert.Equal("the thing", Value(await h.Issues.GetIssue("AER-1", default)).Title);
        Assert.Equal("the thing", Value(await h.Issues.GetIssue("aer-1", default)).Title);
    }

    /// <summary>
    /// Every way of not naming an issue is the same 404 - a number nobody
    /// minted, a project that does not exist, and a string that is not a key at
    /// all. There is nothing worth telling apart between them.
    /// </summary>
    [Theory]
    [InlineData("AER-999")]
    [InlineData("ZZZ-1")]
    [InlineData("AER")]
    [InlineData("AER-")]
    [InlineData("AER-0")]
    [InlineData("AER-x")]
    [InlineData("-1")]
    public async Task AKeyThatNamesNothing_IsA404(string key)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        Assert.IsType<NotFoundResult>((await h.Issues.GetIssue(key, default)).Result);
    }

    // ---- Parenting ----

    [Fact]
    public async Task AStory_HangsUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        var story = await h.CreateAsync("story", "phase 0", parentKey: "AER-1");

        Assert.Equal("AER-1", story.ParentKey);
        Assert.Equal(["AER-2"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
    }

    [Fact]
    public async Task ATask_HangsUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        var task = await h.CreateAsync("task", "a checkbox", parentKey: "AER-1");

        Assert.Equal("AER-1", task.ParentKey);
        Assert.Equal(["AER-2"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
    }

    [Fact]
    public async Task AStory_HangsUnderAReflection_TheSameAsUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("reflection", "the reflection");

        var story = await h.CreateAsync("story", "phase 0", parentKey: "AER-1");

        Assert.Equal("AER-1", story.ParentKey);
        Assert.Equal(["AER-2"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
    }

    [Fact]
    public async Task AReflection_HangsUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        var reflection = await h.CreateAsync("reflection", "a reflection on the plan", parentKey: "AER-1");

        Assert.Equal("AER-1", reflection.ParentKey);
        Assert.Equal(["AER-2"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
    }

    [Fact]
    public async Task ATaskFiledOnItsOwn_CanBeMovedUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a checkbox");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default));

        Assert.Equal("AER-1", moved.ParentKey);
        Assert.Equal(["AER-2"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
    }

    [Fact]
    public async Task AParentInAnotherProject_IsAccepted()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "ops plan", projectId: h.OtherProjectId);

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "phase 0", null, "OPS-1", null, null), default);

        var story = Created(result);
        Assert.Equal("AER-1", story.Key);
        Assert.Equal("OPS-1", story.ParentKey);
        Assert.Equal(["AER-1"], Value(await h.Issues.GetIssue("OPS-1", default)).ChildKeys);
    }

    [Fact]
    public async Task AnIssueCanBeParentedAcrossTheLine_ByPatchAndByBulkEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "one");
        await h.CreateAsync("story", "two");
        await h.CreateAsync("epic", "ops plan", projectId: h.OtherProjectId);

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(parentKey: "OPS-1"), default));
        var bulk = Value(await h.Issues.BulkEdit(Bulk(["AER-2"], parentKey: "OPS-1"), default));

        Assert.Equal("OPS-1", patched.ParentKey);
        Assert.Equal(["AER-2"], bulk.Changed);
        Assert.Equal(["AER-1", "AER-2"], Value(await h.Issues.GetIssue("OPS-1", default)).ChildKeys);
    }

    [Fact]
    public async Task AcrossTheLine_TheTypePairing_TheSelfCheckAndTheCycleWalkStillRefuse()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a chore", projectId: h.OtherProjectId);
        await h.CreateAsync("epic", "ops plan", parentKey: "AER-1", projectId: h.OtherProjectId);

        var pairing = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "phase 0", null, "OPS-1", null, null), default);
        Assert.Contains("hangs under", Reason(pairing.Result));

        var self = await h.Issues.PatchIssue("AER-1", Patch(parentKey: "AER-1"), default);
        Assert.Contains("its own parent", Reason(self.Result));

        var cycle = await h.Issues.PatchIssue("AER-1", Patch(parentKey: "OPS-2"), default);
        Assert.Contains("already below", Reason(cycle.Result));
    }

    // ---- An ambition whose every capability holds ----

    [Fact]
    public async Task AKeyFilingAnEpic_UnderAnAmbitionWhoseEveryCapabilityHolds_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Contains("every capability of AER-1 holds", Reason(result.Result));
        Assert.Contains("nothing is left to carve", Reason(result.Result));
    }

    [Fact]
    public async Task AKeyMovingAnEpic_UnderThatAmbition_IsRefused_ThroughPatchAndBulkEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.CreateAsync("epic", "elsewhere");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Caller.Key = AProgram();

        var patched = await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default);
        Assert.Contains("nothing is left to carve", Reason(patched.Result));

        var bulk = Value(await h.Issues.BulkEdit(Bulk(["AER-2"], parentKey: "AER-1"), default));
        var failure = Assert.Single(bulk.Failures);
        Assert.Equal("AER-2", failure.Key);
        Assert.Contains("nothing is left to carve", failure.Reason);
    }

    [Theory]
    [InlineData(EfHatchCapabilityVerdict.DoesNotHold)]
    [InlineData(EfHatchCapabilityVerdict.CannotTell)]
    public async Task AnEpic_IsAccepted_WhenACapabilitysNewestVerdictIsNotHolds(string verdict)
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, verdict);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Equal("AER-1", Created(result).ParentKey);
    }

    [Fact]
    public async Task AnEpic_IsAccepted_WhenTheNewestVerdictWinsOverAnOlderOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Caller.Key = AProgram();

        // An older holds under a newer does-not-hold: the newest verdict
        // is what counts, so this is accepted.
        var accepted = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the first cut", null, "AER-1", null, null), default);
        Assert.Equal("AER-1", Created(accepted).ParentKey);

        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);

        // The reverse - a newer holds on top - refuses.
        var refused = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the second cut", null, "AER-1", null, null), default);
        Assert.Contains("nothing is left to carve", Reason(refused.Result));
    }

    [Fact]
    public async Task AnEpic_IsAccepted_WhenOneCapabilityHasNoVerdictYet()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var holding = await h.AddCapabilityAsync("AER-1", position: 0);
        await h.AddVerdictAsync(holding, EfHatchCapabilityVerdict.Holds);
        await h.AddCapabilityAsync("AER-1", position: 1);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Equal("AER-1", Created(result).ParentKey);
    }

    [Fact]
    public async Task AnAmbitionWithNoCapabilities_IsNotRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the first cut", null, "AER-1", null, null), default);

        Assert.Equal("AER-1", Created(result).ParentKey);
    }

    [Fact]
    public async Task APerson_IsNeverRefused_WithTheWallOnOrOff()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);

        var wallOn = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the first cut", null, "AER-1", null, null), default);
        Assert.Equal("AER-1", Created(wallOn).ParentKey);

        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Person, Guid.NewGuid(), "x");

        var wallOff = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the second cut", null, "AER-1", null, null), default);
        Assert.Equal("AER-1", Created(wallOff).ParentKey);
    }

    [Fact]
    public async Task AKeylessRunnerWithTheWallOff_IsRefusedTheSameAsAKeyWithTheWallOn()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "x");

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Contains("nothing is left to carve", Reason(result.Result));
    }

    [Fact]
    public async Task AnEpicAlreadyUnderTheAmbition_CanStillBeEditedByAKey_ByPatchAndByBulkEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.CreateAsync("epic", "the first cut", parentKey: "AER-1");
        await h.CreateAsync("epic", "the second cut", parentKey: "AER-1");
        var capability = await h.AddCapabilityAsync("AER-1");
        await h.AddVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Caller.Key = AProgram();

        var patched = Value(await h.Issues.PatchIssue("AER-2", Patch(title: "the first cut, retitled", parentKey: "AER-1"), default));
        Assert.Equal("AER-1", patched.ParentKey);

        var bulk = Value(await h.Issues.BulkEdit(Bulk(["AER-3"], parentKey: "AER-1"), default));
        Assert.Empty(bulk.Failures);
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-3", default)).ParentKey);
    }

    // ---- An ambition whose budget is spent ----

    [Fact]
    public async Task AKeyFilingAnEpic_UnderAnAmbitionWhoseBudgetIsSpent_IsRefused_NamingBothAmounts()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.SpendAsync("AER-1", budget: 10m, cost: 12.5m);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        var reason = Reason(result.Result);
        Assert.Contains("the budget of AER-1 is spent", reason);
        Assert.Contains("$12.50 of $10.00", reason);
    }

    [Fact]
    public async Task AKeyMovingAnEpic_UnderAnAmbitionWithASpentBudget_IsRefused_ThroughPatchAndBulkEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.CreateAsync("epic", "elsewhere");
        await h.SpendAsync("AER-1", budget: 10m, cost: 10m);
        h.Caller.Key = AProgram();

        var patched = await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default);
        Assert.Contains("$10.00 of $10.00", Reason(patched.Result));

        var bulk = Value(await h.Issues.BulkEdit(Bulk(["AER-2"], parentKey: "AER-1"), default));
        var failure = Assert.Single(bulk.Failures);
        Assert.Equal("AER-2", failure.Key);
        Assert.Contains("the budget of AER-1 is spent", failure.Reason);
    }

    [Fact]
    public async Task AnAmbitionWithNoBudget_IsNeverRefused_WhateverItHasCost()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.SpendAsync("AER-1", budget: null, cost: 100000m);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Equal("AER-1", Created(result).ParentKey);
    }

    [Fact]
    public async Task AnAmbitionUnderItsBudget_IsNotRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.SpendAsync("AER-1", budget: 10m, cost: 9.99m);
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "one more cut", null, "AER-1", null, null), default);

        Assert.Equal("AER-1", Created(result).ParentKey);
    }

    [Fact]
    public async Task APerson_IsNeverRefusedForASpentBudget_WithTheWallOnOrOff()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.SpendAsync("AER-1", budget: 10m, cost: 20m);

        var wallOn = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the first cut", null, "AER-1", null, null), default);
        Assert.Equal("AER-1", Created(wallOn).ParentKey);

        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Person, Guid.NewGuid(), "x");

        var wallOff = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "epic", "the second cut", null, "AER-1", null, null), default);
        Assert.Equal("AER-1", Created(wallOff).ParentKey);
    }

    [Fact]
    public async Task AnEpicAlreadyUnderAnAmbitionWithASpentBudget_CanStillBeEditedByAKey()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "ship it");
        await h.CreateAsync("epic", "the first cut", parentKey: "AER-1");
        await h.SpendAsync("AER-1", budget: 10m, cost: 20m);
        h.Caller.Key = AProgram();

        var patched = Value(await h.Issues.PatchIssue("AER-2", Patch(title: "the first cut, retitled", parentKey: "AER-1"), default));
        Assert.Equal("AER-1", patched.ParentKey);
    }

    [Fact]
    public async Task AnEpicMoved_LeavesAChildInAnotherProjectLinkedWithItsOldKey_AndCarriesTheRest()
    {
        var h = await NewAsync();
        var lab = await h.ThirdProjectAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "same project", parentKey: "AER-1");
        await h.CreateAsync("story", "other project", parentKey: "AER-1", projectId: lab);
        await h.CreateAsync("task", "under the other one", parentKey: "LAB-1");

        var moved = Value(await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal("OPS-1", Value(await h.Issues.GetIssue("OPS-2", default)).ParentKey);

        var away = Value(await h.Issues.GetIssue("LAB-1", default));
        Assert.Equal(lab, away.ProjectId);
        Assert.Equal("OPS-1", away.ParentKey);
        Assert.Equal("LAB-1", Value(await h.Issues.GetIssue("AER-3", default)).ParentKey);
        Assert.Empty((await h.EventsAsync("LAB-1")).Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));
        Assert.Equal(1, Assert.Single((await h.EventsAsync("OPS-1")).Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged))
            .Payload!.Value.GetProperty("descendants").GetInt32());
    }

    [Fact]
    public async Task AnEpicMovedWithoutDescendants_StillLeavesAChildInAnotherProjectLinked()
    {
        var h = await NewAsync();
        var lab = await h.ThirdProjectAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "same project", parentKey: "AER-1");
        await h.CreateAsync("story", "other project", parentKey: "AER-1", projectId: lab);

        await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId, moveDescendants: false), default);

        Assert.Equal("OPS-1", Value(await h.Issues.GetIssue("AER-2", default)).ParentKey);
        Assert.Equal("OPS-1", Value(await h.Issues.GetIssue("LAB-1", default)).ParentKey);
        Assert.Empty((await h.EventsAsync("AER-2")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
    }

    [Fact]
    public async Task AParentOfTheWrongType_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "a chore");

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "phase 0", null, "AER-1", null, null), default);

        Assert.Contains("hangs under", Reason(result.Result));
    }

    [Fact]
    public async Task AParentThatDoesNotExist_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "phase 0", null, "AER-99", null, null), default);

        Assert.Contains("no AER-99", Reason(result.Result));
    }

    /// <summary>
    /// A loop is not merely untidy: the detail page follows parents upward, and
    /// a cycle is a page that never finishes.
    /// </summary>
    [Fact]
    public async Task AParentThatIsAlreadyBelowTheIssue_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "outer");
        await h.CreateAsync("epic", "inner", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(parentKey: "AER-2"), default);

        Assert.Contains("already below", Reason(result.Result));
        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).ParentKey);
    }

    [Fact]
    public async Task AnIssue_CannotBeItsOwnParent()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "outer");

        var result = await h.Issues.PatchIssue("AER-1", Patch(parentKey: "AER-1"), default);

        Assert.Contains("its own parent", Reason(result.Result));
    }

    /// <summary>
    /// A JSON body cannot otherwise tell "no opinion" from "no parent", so the
    /// empty string is the clear - and an absent field has to leave the parent
    /// exactly where it was.
    /// </summary>
    [Fact]
    public async Task AnEmptyParentKeyClearsTheParent_AndAnAbsentOneLeavesIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");

        await h.Issues.PatchIssue("AER-2", Patch(title: "phase zero"), default);
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-2", default)).ParentKey);

        await h.Issues.PatchIssue("AER-2", Patch(parentKey: ""), default);
        Assert.Null(Value(await h.Issues.GetIssue("AER-2", default)).ParentKey);
    }

    // ---- Filed from ----

    [Fact]
    public async Task AnIssueFiledFromAnother_RecordsItAndTheSourceListsIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a gap found while working", filedFromKey: "AER-1");

        var filed = Value(await h.Issues.GetIssue("AER-2", default));
        var source = Value(await h.Issues.GetIssue("AER-1", default));

        Assert.Equal("AER-1", filed.FiledFromKey);
        Assert.Empty(filed.FiledKeys);
        Assert.Null(source.FiledFromKey);
        Assert.Equal(["AER-2"], source.FiledKeys);
        Assert.Null(filed.ParentKey);
        // Born in the one save: a create writes no change event of its own.
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync("AER-2")).Kind);
    }

    [Fact]
    public async Task FiledKeys_AreInKeyOrderAcrossProjects()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "an ops gap", projectId: h.OtherProjectId, filedFromKey: "AER-1");
        await h.CreateAsync("task", "a second", filedFromKey: "AER-1");
        await h.CreateAsync("task", "a third", filedFromKey: "AER-1");

        Assert.Equal(["AER-2", "AER-3", "OPS-1"], Value(await h.Issues.GetIssue("AER-1", default)).FiledKeys);
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("OPS-1", default)).FiledFromKey);
    }

    [Fact]
    public async Task FilingFromAnIssueThatIsNotThere_IsRefusedWithAReason()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var created = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "two", null, null, null, null, FiledFromKey: "AER-99"), default);
        var patched = await h.Issues.PatchIssue("AER-1", Patch(filedFromKey: "AER-99"), default);
        var malformed = await h.Issues.PatchIssue("AER-1", Patch(filedFromKey: "banana"), default);

        Assert.Equal("400: there is no AER-99", Reason(created.Result));
        Assert.Equal("400: there is no AER-99", Reason(patched.Result));
        Assert.Contains("is not an issue key", Reason(malformed.Result));
        Assert.Single(await h.EventsAsync("AER-1"));
    }

    [Fact]
    public async Task AnIssue_CannotBeFiledFromItself()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = await h.Issues.PatchIssue("AER-1", Patch(filedFromKey: "AER-1"), default);

        Assert.Equal("400: an issue cannot be filed from itself", Reason(result.Result));
        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).FiledFromKey);
    }

    [Fact]
    public async Task APatchSetsChangesAndClearsTheSource_AndAnAbsentOneLeavesIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "one");
        await h.CreateAsync("epic", "two");
        await h.CreateAsync("task", "the gap");

        Value(await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: "AER-1"), default));
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-3", default)).FiledFromKey);

        Value(await h.Issues.PatchIssue("AER-3", Patch(title: "the same gap"), default));
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-3", default)).FiledFromKey);

        Value(await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: "AER-2"), default));
        Assert.Equal("AER-2", Value(await h.Issues.GetIssue("AER-3", default)).FiledFromKey);
        Assert.Empty(Value(await h.Issues.GetIssue("AER-1", default)).FiledKeys);

        Value(await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: ""), default));
        Assert.Null(Value(await h.Issues.GetIssue("AER-3", default)).FiledFromKey);
        Assert.Empty(Value(await h.Issues.GetIssue("AER-2", default)).FiledKeys);
    }

    [Fact]
    public async Task AFiledFromChange_WritesOneEventOnTheIssueThatChangedAndOnNoOther()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "one");
        await h.CreateAsync("epic", "two");
        await h.CreateAsync("task", "the gap");

        await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: "AER-1"), default);
        await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: "AER-1"), default);
        await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: "AER-2"), default);
        await h.Issues.PatchIssue("AER-3", Patch(filedFromKey: ""), default);

        var events = (await h.EventsAsync("AER-3")).Where(e => e.Kind == EfHatchIssueEvent.FiledFromChanged)
            .Select(e => (From: e.Payload!.Value.GetProperty("from"), To: e.Payload!.Value.GetProperty("to"))).Reverse().ToList();

        Assert.Equal(3, events.Count);
        Assert.Equal(JsonValueKind.Null, events[0].From.ValueKind);
        Assert.Equal("AER-1", events[0].To.GetString());
        Assert.Equal("AER-1", events[1].From.GetString());
        Assert.Equal("AER-2", events[1].To.GetString());
        Assert.Equal("AER-2", events[2].From.GetString());
        Assert.Equal(JsonValueKind.Null, events[2].To.ValueKind);

        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync("AER-1")).Kind);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync("AER-2")).Kind);
    }

    [Fact]
    public async Task ABulkEdit_FilesEveryIssueItNamesFromTheSource_AndReportsAnUnknownOneAsAFailure()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-2", "AER-3"], filedFromKey: "AER-1"), default));

        Assert.Equal(["AER-2", "AER-3"], result.Changed);
        Assert.Equal(["AER-2", "AER-3"], Value(await h.Issues.GetIssue("AER-1", default)).FiledKeys);

        var self = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], filedFromKey: "AER-1"), default));

        Assert.Equal(["AER-2"], self.Unchanged);
        Assert.Equal("AER-1", self.Failures.Single().Key);
        Assert.Contains("filed from itself", self.Failures.Single().Reason);

        var unknown = await h.Issues.BulkEdit(Bulk(["AER-2"], filedFromKey: "AER-99"), default);
        Assert.Equal("AER-2", Value(unknown).Failures.Single().Key);
        Assert.Contains("there is no AER-99", Value(unknown).Failures.Single().Reason);
    }

    [Fact]
    public async Task TheListing_AnswersFiveHundredCardsByDefault_InKeyThenNumberOrder()
    {
        var h = await NewAsync();
        await h.SeedAsync(501);

        var first = await h.SearchAsync();
        var last = await h.SearchAsync(offset: 500);

        Assert.Equal(500, first.Count);
        Assert.Equal("AER-1", first[0]);
        Assert.Equal("AER-500", first[^1]);
        Assert.Equal(["AER-501"], last);
    }

    [Fact]
    public async Task ALimit_SetsThePageSize_AndOffsetSkipsInOrder()
    {
        var h = await NewAsync();
        await h.SeedAsync(5);

        Assert.Equal(["AER-1", "AER-2"], await h.SearchAsync(limit: 2));
        Assert.Equal(["AER-3", "AER-4"], await h.SearchAsync(limit: 2, offset: 2));
        Assert.Equal(["AER-5"], await h.SearchAsync(limit: 2, offset: 4));
        Assert.Equal(5, (await h.SearchAsync(limit: 2000)).Count);
    }

    [Fact]
    public async Task APageShorterThanTheLimit_IsTheLast_AndAnOffsetPastTheEnd_IsEmpty()
    {
        var h = await NewAsync();
        await h.SeedAsync(5);

        Assert.Equal(["AER-4", "AER-5"], await h.SearchAsync(limit: 3, offset: 3));
        Assert.Empty(await h.SearchAsync(offset: 5));
        Assert.Empty(await h.SearchAsync(limit: 3, offset: 500));
    }

    [Fact]
    public async Task PagesRunProjectKeyThenNumber_AndDoNotOverlap()
    {
        var h = await NewAsync();
        await h.SeedAsync(3, h.OtherProjectId);
        await h.SeedAsync(3);

        var pages = new List<string>();
        for (var offset = 0; offset < 6; offset += 2)
            pages.AddRange(await h.SearchAsync(limit: 2, offset: offset));

        Assert.Equal(["AER-1", "AER-2", "AER-3", "OPS-1", "OPS-2", "OPS-3"], pages);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2001)]
    public async Task ALimitOutsideOneToTwoThousand_IsRefused_NamingTheRange(int limit)
    {
        var h = await NewAsync();

        var refused = await h.Issues.SearchIssues(null, null, null, null, null, null, null, default, limit: limit);

        Assert.Equal($"400: a limit is between 1 and 2000 - not {limit}", Reason(refused.Result));
    }

    [Fact]
    public async Task ANegativeOffset_IsRefused_BeforeAnyLookup()
    {
        var h = await NewAsync();

        var refused = await h.Issues.SearchIssues(null, null, null, null, "AER-99", null, null, default, offset: -1);

        Assert.Equal("400: an offset is not negative - not -1", Reason(refused.Result));
    }

    [Fact]
    public async Task TheFilter_FindsWhatWasFiledFromAnIssue_AndCombinesWithTheOthers()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a task", filedFromKey: "AER-1");
        await h.CreateAsync("bug", "a bug", filedFromKey: "AER-1");
        await h.CreateAsync("task", "unrelated");

        Assert.Equal(["AER-2", "AER-3"], await h.SearchAsync(filedFromKey: "AER-1"));
        Assert.Equal(["AER-3"], await h.SearchAsync(type: "bug", filedFromKey: "AER-1"));
        Assert.Equal(["AER-1", "AER-4"], await h.SearchAsync(filedFromKey: ""));
        Assert.Empty(await h.SearchAsync(filedFromKey: "AER-4"));

        var unknown = await h.Issues.SearchIssues(null, null, null, null, null, null, "AER-99", default);
        Assert.Equal("400: there is no AER-99", Reason(unknown.Result));
    }

    [Fact]
    public async Task DeletingTheSource_LeavesWhatWasFiledFromItFiledFromNothing_WithNoEventOnThem()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "the gap", filedFromKey: "AER-1");

        await h.Issues.DeleteIssue("AER-1", default);

        Assert.Null(Value(await h.Issues.GetIssue("AER-2", default)).FiledFromKey);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync("AER-2")).Kind);
    }

    [Fact]
    public async Task AProjectMove_KeepsWhatAnIssueWasFiledFrom()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "the gap", filedFromKey: "AER-1");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal("AER-1", moved.FiledFromKey);
        Assert.Equal(["OPS-1"], Value(await h.Issues.GetIssue("AER-1", default)).FiledKeys);
    }

    // ---- Priority, inherited live at read ----

    [Fact]
    public async Task FiledUnderAnEmergencyParent_IsBornEmergency()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Emergency);

        var child = await h.CreateAsync("story", "the story", parentKey: "AER-1");

        // "Born emergency" now means the read, not the row: the child's own
        // stored level is inherit, and GetIssue/SearchIssues read emergency by
        // walking to the parent, naming it.
        Assert.Equal(PriorityLevels.InheritName, child.PriorityOwn);
        Assert.Equal(PriorityLevels.EmergencyName, child.Priority);
        Assert.Equal("AER-1", child.PriorityFrom);
    }

    [Fact]
    public async Task TheCreatedEvent_NeverCarriesEmergencyFrom()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Emergency);

        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        var e = Assert.Single(await h.EventsAsync("AER-2"));
        Assert.False(e.Payload!.Value.TryGetProperty("emergencyFrom", out _));
    }

    [Fact]
    public async Task FiledUnderAnExpeditedParent_InheritsExpedited()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Expedited);

        // Expedited inherits exactly as Emergency does now - there is one
        // walk, and it does not stop asking "what level" at Emergency.
        var child = await h.CreateAsync("story", "the story", parentKey: "AER-1");

        Assert.Equal(PriorityLevels.ExpeditedName, child.Priority);
        Assert.Equal("AER-1", child.PriorityFrom);
    }

    [Fact]
    public async Task FiledUnderAParentThatIsNotEmergency_IsNotEmergency()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");

        var child = await h.CreateAsync("story", "the story", parentKey: "AER-1");

        Assert.Equal(PriorityLevels.NormalName, child.Priority);
        Assert.Null(child.PriorityFrom);
    }

    [Fact]
    public async Task FiledWithNoParent_IsNotEmergency()
    {
        var h = await NewAsync();

        var issue = await h.CreateAsync("task", "a chore");

        Assert.Equal(PriorityLevels.NormalName, issue.Priority);
        Assert.Null(issue.PriorityFrom);
    }

    /// <summary>AC1: a read three generations deep still finds the level set at the top.</summary>
    [Fact]
    public async Task AThreeGenerationRead_FindsTheLevelSetAtTheTop()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Emergency);
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        var grandchild = await h.CreateAsync("task", "the task", parentKey: "AER-2");

        var found = Value(await h.Issues.GetIssue("AER-3", default));

        Assert.Equal(PriorityLevels.EmergencyName, found.Priority);
        Assert.Equal(PriorityLevels.InheritName, found.PriorityOwn);
        Assert.Equal("AER-1", found.PriorityFrom);
        Assert.Equal(grandchild.Key, found.Key);
    }

    /// <summary>AC4: reparenting changes what is inherited at once, both ways.</summary>
    [Fact]
    public async Task ReparentedUnderAnEmergencyParent_ReadsEmergencyAtOnce()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Emergency);
        await h.CreateAsync("task", "a chore");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default));
        Assert.Equal(PriorityLevels.EmergencyName, moved.Priority);
        Assert.Equal("AER-1", moved.PriorityFrom);

        var movedBack = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: ""), default));
        Assert.Equal(PriorityLevels.NormalName, movedBack.Priority);
        Assert.Null(movedBack.PriorityFrom);
    }

    /// <summary>
    /// AC3: a real Normal on the epic still changes what an already-filed
    /// child reads, immediately - the child's own row is inherit, and the
    /// walk now stops at the epic's real Normal rather than passing through
    /// it, so the level the child reads comes from the epic by name.
    /// </summary>
    [Fact]
    public async Task UnmarkingTheEmergencyParent_ChangesWhatAnAlreadyFiledChildReads()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PriorityAsync("AER-1", PriorityLevels.Emergency);
        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        await h.PriorityAsync("AER-1", PriorityLevels.Normal);

        var found = Value(await h.Issues.GetIssue("AER-2", default));
        Assert.Equal(PriorityLevels.NormalName, found.Priority);
        Assert.Equal("AER-1", found.PriorityFrom);
    }

    /// <summary>AC11: a board with no inheritance in play reads Normal effective, inherit own, and no ancestor named.</summary>
    [Fact]
    public async Task ABoardWithNoInheritance_ReadsNormalEffectiveAndInheritOwn()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        await h.CreateAsync("task", "a chore");

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        Assert.All(cards, c =>
        {
            Assert.Equal(PriorityLevels.NormalName, c.Priority);
            Assert.Equal(PriorityLevels.InheritName, c.PriorityOwn);
            Assert.Null(c.PriorityFrom);
        });
    }

    // ---- NoCode, never on a card with a child ----

    [Fact]
    public async Task NoCode_DeclaredStoryWithATask_CardCarriesNull()
    {
        var h = await NewAsync();
        var story = await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "a chore", parentKey: story.Key);
        var row = await h.Db.Issues.FirstAsync(i => i.Project!.Key + "-" + i.Number == story.Key);
        row.NoCode = "delivered by the child tasks' PRs";
        row.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        Assert.Null(Assert.Single(cards, c => c.Key == story.Key).NoCode);
    }

    [Fact]
    public async Task CreatedBy_RidesTheListedCard()
    {
        var h = await NewAsync();
        var issue = await h.CreateAsync("task", "a chore");
        var row = await h.Db.Issues.FirstAsync(i => i.Project!.Key + "-" + i.Number == issue.Key);
        row.CreatedBy = "Pam Beesly";
        await h.Db.SaveChangesAsync();

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        Assert.Equal("Pam Beesly", Assert.Single(cards, c => c.Key == issue.Key).CreatedBy);
    }

    // ---- PreApproval, inherited live at read ----

    [Fact]
    public async Task FiledUnderAPreApprovedParent_IsBornPreApproved()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.PreApproved);

        var child = await h.CreateAsync("story", "the story", parentKey: "AER-1");

        // "Born pre-approved" now means the read, not the row: the child's own
        // stored level is None, and GetIssue/SearchIssues read pre-approved by
        // walking to the parent, naming it.
        Assert.Equal(PreApprovalLevels.InheritName, child.PreApprovalOwn);
        Assert.Equal(PreApprovalLevels.PreApprovedName, child.PreApproval);
        Assert.Equal("AER-1", child.PreApprovalFrom);
    }

    [Fact]
    public async Task TheCreatedEvent_NeverCarriesAPreApprovalFromShapedKey()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.PreApproved);

        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        var e = Assert.Single(await h.EventsAsync("AER-2"));
        Assert.False(e.Payload!.Value.TryGetProperty("preApprovalFrom", out _));
    }

    [Fact]
    public async Task TheCreatedEvent_NeverCarriesExpressFrom()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.Express);

        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        var e = Assert.Single(await h.EventsAsync("AER-2"));
        Assert.False(e.Payload!.Value.TryGetProperty("expressFrom", out _));
    }

    [Fact]
    public async Task FiledUnderAParentThatIsNotPreApproved_IsNotPreApproved()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");

        var child = await h.CreateAsync("story", "the story", parentKey: "AER-1");

        Assert.Equal(PreApprovalLevels.NoneName, child.PreApproval);
        Assert.Null(child.PreApprovalFrom);
    }

    [Fact]
    public async Task FiledWithNoParent_IsNotPreApproved()
    {
        var h = await NewAsync();

        var issue = await h.CreateAsync("task", "a chore");

        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApproval);
        Assert.Null(issue.PreApprovalFrom);
    }

    /// <summary>A three-generation read finds the level set at the top.</summary>
    [Fact]
    public async Task AThreeGenerationRead_FindsThePreApprovedLevelSetAtTheTop()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.PreApproved);
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        var grandchild = await h.CreateAsync("task", "the task", parentKey: "AER-2");

        var found = Value(await h.Issues.GetIssue("AER-3", default));

        Assert.Equal(PreApprovalLevels.PreApprovedName, found.PreApproval);
        Assert.Equal(PreApprovalLevels.InheritName, found.PreApprovalOwn);
        Assert.Equal("AER-1", found.PreApprovalFrom);
        Assert.Equal(grandchild.Key, found.Key);
    }

    /// <summary>Reparenting changes what is inherited at once, both ways.</summary>
    [Fact]
    public async Task ReparentedUnderAPreApprovedParent_ReadsPreApprovedAtOnce()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.PreApproved);
        await h.CreateAsync("task", "a chore");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default));
        Assert.Equal(PreApprovalLevels.PreApprovedName, moved.PreApproval);
        Assert.Equal("AER-1", moved.PreApprovalFrom);

        var movedBack = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: ""), default));
        Assert.Equal(PreApprovalLevels.NoneName, movedBack.PreApproval);
        Assert.Null(movedBack.PreApprovalFrom);
    }

    /// <summary>Reparenting under an express parent reads it at once too.</summary>
    [Fact]
    public async Task ReparentedUnderAnExpressParent_ReadsExpressAtOnce()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.Express);
        await h.CreateAsync("task", "a chore");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(parentKey: "AER-1"), default));
        Assert.Equal(PreApprovalLevels.ExpressName, moved.PreApproval);
        Assert.Equal("AER-1", moved.PreApprovalFrom);
    }

    /// <summary>Unmarking the parent changes what an already-filed child reads, immediately - there is no own-row copy for the walk to look past.</summary>
    [Fact]
    public async Task UnmarkingThePreApprovedParent_ChangesWhatAnAlreadyFiledChildReads()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.PreApprovalAsync("AER-1", PreApprovalLevels.PreApproved);
        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        await h.PreApprovalAsync("AER-1", null);

        var found = Value(await h.Issues.GetIssue("AER-2", default));
        Assert.Equal(PreApprovalLevels.NoneName, found.PreApproval);
        Assert.Equal(PreApprovalLevels.InheritName, found.PreApprovalOwn);
        Assert.Null(found.PreApprovalFrom);
    }

    /// <summary>A board with nothing set anywhere reads preApproval as none, and every issue's own level as inherit.</summary>
    [Fact]
    public async Task ABoardWithNothingSet_ReadsNoneAndEveryOwnLevelAsInherit()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        await h.CreateAsync("task", "a chore");

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        Assert.All(cards, c =>
        {
            Assert.Equal(PreApprovalLevels.NoneName, c.PreApproval);
            Assert.Equal(PreApprovalLevels.InheritName, c.PreApprovalOwn);
            Assert.Null(c.PreApprovalFrom);
        });
    }

    // ---- Events ----

    [Fact]
    public async Task Creating_WritesOneCreatedEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var events = await h.EventsAsync("AER-1");

        Assert.Equal([EfHatchIssueEvent.Created], events.Select(e => e.Kind));
        Assert.Equal("Nathan", events[0].Actor);
    }

    [Theory]
    [InlineData(nameof(IssuePatchRequest.Title), EfHatchIssueEvent.Retitled)]
    [InlineData(nameof(IssuePatchRequest.Description), EfHatchIssueEvent.Redescribed)]
    [InlineData(nameof(IssuePatchRequest.Type), EfHatchIssueEvent.Retyped)]
    [InlineData(nameof(IssuePatchRequest.StatusId), EfHatchIssueEvent.StatusChanged)]
    [InlineData(nameof(IssuePatchRequest.ParentKey), EfHatchIssueEvent.ParentChanged)]
    public async Task EachChangedField_WritesItsOwnEvent(string field, string kind)
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "the thing");

        var patch = field switch
        {
            nameof(IssuePatchRequest.Title) => Patch(title: "something else"),
            nameof(IssuePatchRequest.Description) => Patch(description: "now with detail"),
            nameof(IssuePatchRequest.Type) => Patch(type: "bug"),
            nameof(IssuePatchRequest.StatusId) => Patch(statusId: h.Done),
            _ => Patch(parentKey: "AER-1"),
        };

        await h.Issues.PatchIssue("AER-2", patch, default);

        var events = await h.EventsAsync("AER-2");
        Assert.Equal([kind, EfHatchIssueEvent.Created], events.Select(e => e.Kind));
    }

    // ---- The specification ----

    [Fact]
    public async Task ANewIssue_ReadsAnEmptySpecification()
    {
        var h = await NewAsync();

        var filed = await h.CreateAsync("story", "the thing");

        Assert.Equal("", filed.Specification);
        Assert.Equal("", Value(await h.Issues.GetIssue("AER-1", default)).Specification);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WritingTheSpecification_AsAKeyOrAPerson_IsNotRefused_AndLeavesTheDescriptionAlone(bool asKey)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.PatchIssue("AER-1", Patch(description: "what a person wrote"), default);
        if (asKey)
        {
            h.Caller.Person = null;
            h.Caller.Key = AProgram();
        }

        var redescribedBefore = (await h.EventsAsync("AER-1")).Count(e => e.Kind == EfHatchIssueEvent.Redescribed);

        var result = await h.Issues.PatchIssue("AER-1", Patch(specification: "what hatch has to say"), default);

        var written = Value(result);
        Assert.Equal("what hatch has to say", written.Specification);
        Assert.Equal("what a person wrote", written.Description);
        var read = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal("what hatch has to say", read.Specification);
        Assert.Equal("what a person wrote", read.Description);

        var events = await h.EventsAsync("AER-1");
        Assert.Equal(redescribedBefore, events.Count(e => e.Kind == EfHatchIssueEvent.Redescribed));
        var respecified = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.Respecified);
        Assert.Equal("", respecified.Payload!.Value.GetProperty("from").GetString());
        Assert.Equal("what hatch has to say", respecified.Payload!.Value.GetProperty("to").GetString());
        var stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Equal(Now, stored.UpdatedAt);
    }

    [Fact]
    public async Task SendingTheSameSpecificationAgain_WritesNoEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.PatchIssue("AER-1", Patch(specification: "once"), default);
        var before = (await h.EventsAsync("AER-1")).Count;

        await h.Issues.PatchIssue("AER-1", Patch(specification: "once"), default);

        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task ChangingTheSpecification_WritesTheTextBeforeAndAfter()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.PatchIssue("AER-1", Patch(specification: "first"), default);

        await h.Issues.PatchIssue("AER-1", Patch(specification: "second"), default);

        var changes = (await h.EventsAsync("AER-1")).Where(e => e.Kind == EfHatchIssueEvent.Respecified).ToList();
        Assert.Equal(2, changes.Count);
        Assert.Equal("first", changes[0].Payload!.Value.GetProperty("from").GetString());
        Assert.Equal("second", changes[0].Payload!.Value.GetProperty("to").GetString());
    }

    [Fact]
    public async Task AnEmptySpecification_ClearsIt_AndAnEditWithoutOneLeavesItAlone()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.PatchIssue("AER-1", Patch(specification: "kept"), default);

        var other = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "renamed"), default));
        Assert.Equal("kept", other.Specification);

        var cleared = Value(await h.Issues.PatchIssue("AER-1", Patch(specification: ""), default));
        Assert.Equal("", cleared.Specification);
        Assert.Equal("", Value(await h.Issues.GetIssue("AER-1", default)).Specification);
    }

    [Fact]
    public async Task WhiteSpaceAlone_IsStoredAsAnEmptySpecification()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.PatchIssue("AER-1", Patch(specification: "kept"), default);

        var blanked = Value(await h.Issues.PatchIssue("AER-1", Patch(specification: "   \n"), default));

        Assert.Equal("", blanked.Specification);
        Assert.Equal("", Value(await h.Issues.GetIssue("AER-1", default)).Specification);
    }

    [Fact]
    public async Task WhiteSpaceAlone_OnAnEmptySpecification_WritesNoEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(specification: "  "), default);

        Assert.DoesNotContain(await h.EventsAsync("AER-1"), e => e.Kind == EfHatchIssueEvent.Respecified);
    }

    [Fact]
    public async Task ASpecificationOverTheLimit_IsRefusedWithASentence()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Issues.PatchIssue(
            "AER-1", Patch(specification: new string('x', EfHatchIssue.MaxSpecificationLength + 1)), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal($"a specification is at most {EfHatchIssue.MaxSpecificationLength} characters", refused.Value);
        Assert.Equal("", Value(await h.Issues.GetIssue("AER-1", default)).Specification);
    }

    [Fact]
    public async Task ARetitle_AddsTheOldTitleToPreviousTitles()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the gasket");

        await h.Issues.PatchIssue("AER-1", Patch(title: "the sprocket"), default);

        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Equal("the sprocket", issue.Title);
        Assert.Equal(["the gasket"], issue.PreviousTitlesNewestFirst());
    }

    [Fact]
    public async Task RetitlingBackToAnEarlierTitle_LeavesOnlyTheOneInBetween()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "A");

        await h.Issues.PatchIssue("AER-1", Patch(title: "B"), default);
        await h.Issues.PatchIssue("AER-1", Patch(title: "A"), default);

        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Equal("A", issue.Title);
        Assert.Equal(["B"], issue.PreviousTitlesNewestFirst());
    }

    [Fact]
    public async Task ABulkEdit_NeverTouchesTitleOrPreviousTitles()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the gasket");
        await h.Issues.PatchIssue("AER-1", Patch(title: "the sprocket"), default);

        await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: h.Done), default);

        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Equal("the sprocket", issue.Title);
        Assert.Equal(["the gasket"], issue.PreviousTitlesNewestFirst());
    }

    [Fact]
    public async Task AnUnchangedTitle_WritesNoEventAndLeavesPreviousTitlesAlone()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the gasket");
        await h.Issues.PatchIssue("AER-1", Patch(title: "the sprocket"), default);

        await h.Issues.PatchIssue("AER-1", Patch(title: "the sprocket"), default);

        var events = await h.EventsAsync("AER-1");
        Assert.Equal([EfHatchIssueEvent.Retitled, EfHatchIssueEvent.Created], events.Select(e => e.Kind));

        var issue = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Equal(["the gasket"], issue.PreviousTitlesNewestFirst());
    }

    [Fact]
    public async Task AnEpic_IsRetypeableToAReflectionAndBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        var retyped = Value(await h.Issues.PatchIssue("AER-1", Patch(type: "reflection"), default));
        Assert.Equal("reflection", retyped.Type);

        var retypedBack = Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default));
        Assert.Equal("epic", retypedBack.Type);
    }

    [Fact]
    public async Task AnAmbition_IsFiledWithNoParent_AndTakesOnlyEpics()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the long view");
        await h.CreateAsync("epic", "a plan");

        var withParent = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "ambition", "under a plan", null, "AER-2", null, null), default);
        Assert.Contains("an ambition takes no parent", Reason(withParent.Result));

        var epicUnder = await h.CreateAsync("epic", "a plan under it", parentKey: "AER-1");
        Assert.Equal("AER-1", epicUnder.ParentKey);

        foreach (var type in new[] { "story", "task", "bug" })
        {
            var under = await h.Issues.CreateIssue(
                new IssueCreateRequest(h.ProjectId, type, "under the ambition", null, "AER-1", null, null), default);
            Assert.Contains($"a {type} hangs under", Reason(under.Result));
        }
    }

    [Fact]
    public async Task AnAmbition_PatchedUnderAParent_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the long view");
        await h.CreateAsync("epic", "a plan");

        var result = await h.Issues.PatchIssue("AER-1", Patch(parentKey: "AER-2"), default);

        Assert.Contains("an ambition takes no parent", Reason(result.Result));
    }

    [Fact]
    public async Task ABrainstorm_IsFiledWithNoParent_AndARefusalNamesItWhenGivenOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "a plan");

        var filed = await h.CreateAsync("brainstorm", "ideas for the quarter");
        Assert.Equal("brainstorm", filed.Type);
        Assert.Null(filed.ParentKey);

        var withParent = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "brainstorm", "under a plan", null, "AER-1", null, null), default);
        Assert.Contains("a brainstorm takes no parent", Reason(withParent.Result));
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    [InlineData("reflection")]
    [InlineData("ambition")]
    public async Task AnIssue_FiledUnderABrainstorm_IsRefused(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("brainstorm", "ideas for the quarter");

        var under = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, type, "under the brainstorm", null, "AER-1", null, null), default);

        var reason = Reason(under.Result);
        Assert.Contains(type == "ambition" ? "an ambition takes no parent" : "not a brainstorm", reason);
    }

    [Fact]
    public async Task AStory_WithAParent_IsRefusedAsABrainstorm()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "brainstorm"), default);

        Assert.Contains("a brainstorm takes no parent", Reason(result.Result));
        Assert.Equal("story", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task AnEpic_WithAStoryChild_IsRefusedAsABrainstorm_NamingTheFirstChild()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: "brainstorm"), default);

        var reason = Reason(result.Result);
        Assert.Contains("AER-2 is a story, which cannot hang under a brainstorm", reason);
        Assert.DoesNotContain("AER-3", reason);
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Fact]
    public async Task AnEpicWithNeitherParentNorChild_RetypesToABrainstorm_AndBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        Assert.Equal("brainstorm", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "brainstorm"), default)).Type);
        Assert.Equal("epic", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default)).Type);
    }

    [Fact]
    public async Task AnEpic_CanBeRetypedToABrainstorm_WhileItsParentIsCleared()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");

        var result = Value(await h.Issues.PatchIssue("AER-2", Patch(type: "brainstorm", parentKey: ""), default));

        Assert.Equal("brainstorm", result.Type);
        Assert.Null(result.ParentKey);
    }

    [Fact]
    public async Task AScreening_IsFiledWithNoParent_AndARefusalNamesItWhenGivenOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "a plan");

        var filed = await h.CreateAsync("screening", "ideas for the quarter");
        Assert.Equal("screening", filed.Type);
        Assert.Null(filed.ParentKey);

        var withParent = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "screening", "under a plan", null, "AER-1", null, null), default);
        Assert.Contains("a screening takes no parent", Reason(withParent.Result));
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    [InlineData("reflection")]
    [InlineData("ambition")]
    public async Task AnIssue_FiledUnderAScreening_IsRefused(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("screening", "ideas for the quarter");

        var under = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, type, "under the screening", null, "AER-1", null, null), default);

        var reason = Reason(under.Result);
        Assert.Contains(type == "ambition" ? "an ambition takes no parent" : "not a screening", reason);
    }

    [Fact]
    public async Task AStory_WithAParent_IsRefusedAsAScreening()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "screening"), default);

        Assert.Contains("a screening takes no parent", Reason(result.Result));
        Assert.Equal("story", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task AnEpic_WithAStoryChild_IsRefusedAsAScreening_NamingTheFirstChild()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: "screening"), default);

        var reason = Reason(result.Result);
        Assert.Contains("AER-2 is a story, which cannot hang under a screening", reason);
        Assert.DoesNotContain("AER-3", reason);
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Fact]
    public async Task AnEpicWithNeitherParentNorChild_RetypesToAScreening_AndBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        Assert.Equal("screening", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "screening"), default)).Type);
        Assert.Equal("epic", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default)).Type);
    }

    [Fact]
    public async Task AnEpic_CanBeRetypedToAScreening_WhileItsParentIsCleared()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");

        var result = Value(await h.Issues.PatchIssue("AER-2", Patch(type: "screening", parentKey: ""), default));

        Assert.Equal("screening", result.Type);
        Assert.Null(result.ParentKey);
    }

    [Fact]
    public async Task AShaping_IsFiledWithNoParent_AndARefusalNamesItWhenGivenOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "a plan");

        var filed = await h.CreateAsync("shaping", "levels for Search");
        Assert.Equal("shaping", filed.Type);
        Assert.Null(filed.ParentKey);

        var withParent = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "shaping", "under a plan", null, "AER-1", null, null), default);
        Assert.Contains("a shaping takes no parent", Reason(withParent.Result));
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    [InlineData("reflection")]
    [InlineData("ambition")]
    public async Task AnIssue_FiledUnderAShaping_IsRefused(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("shaping", "levels for Search");

        var under = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, type, "under the shaping", null, "AER-1", null, null), default);

        var reason = Reason(under.Result);
        Assert.Contains(type == "ambition" ? "an ambition takes no parent" : "not a shaping", reason);
    }

    [Fact]
    public async Task AStory_WithAParent_IsRefusedAsAShaping()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "shaping"), default);

        Assert.Contains("a shaping takes no parent", Reason(result.Result));
        Assert.Equal("story", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task AnEpic_WithAStoryChild_IsRefusedAsAShaping_NamingTheFirstChild()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: "shaping"), default);

        var reason = Reason(result.Result);
        Assert.Contains("AER-2 is a story, which cannot hang under a shaping", reason);
        Assert.DoesNotContain("AER-3", reason);
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Fact]
    public async Task AnEpicWithNeitherParentNorChild_RetypesToAShaping_AndBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        Assert.Equal("shaping", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "shaping"), default)).Type);
        Assert.Equal("epic", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default)).Type);
    }

    [Fact]
    public async Task AnEpic_CanBeRetypedToAShaping_WhileItsParentIsCleared()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");

        var result = Value(await h.Issues.PatchIssue("AER-2", Patch(type: "shaping", parentKey: ""), default));

        Assert.Equal("shaping", result.Type);
        Assert.Null(result.ParentKey);
    }

    [Fact]
    public async Task AWorkTicket_IsFiledUnderNothing_AWorkTicketAnEpicOrAReflection_AndFoundBySearch()
    {
        var h = await NewAsync();
        var top = await h.CreateAsync("work", "the whole of it");
        Assert.Equal("work", top.Type);
        Assert.Null(top.ParentKey);

        await h.CreateAsync("epic", "a plan");
        await h.CreateAsync("reflection", "a look back", parentKey: "AER-2");
        Assert.Equal("AER-1", (await h.CreateAsync("work", "under work", parentKey: "AER-1")).ParentKey);
        Assert.Equal("AER-2", (await h.CreateAsync("work", "under an epic", parentKey: "AER-2")).ParentKey);
        Assert.Equal("AER-3", (await h.CreateAsync("work", "under a reflection", parentKey: "AER-3")).ParentKey);

        var found = await h.Issues.SearchIssues(null, "work", null, null, null, null, null, default);
        Assert.Equal(4, Value(found).Count);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public async Task AStoryATaskOrABug_MayHangUnderAWorkTicket(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");

        Assert.Equal("AER-1", (await h.CreateAsync(type, "a part", parentKey: "AER-1")).ParentKey);
    }

    [Theory]
    [InlineData("story", "a work ticket hangs under a work ticket or an epic or a reflection, not a story")]
    [InlineData("task", "a work ticket hangs under a work ticket or an epic or a reflection, not a task")]
    [InlineData("bug", "a work ticket hangs under a work ticket or an epic or a reflection, not a bug")]
    public async Task AWorkTicket_FiledUnderAStoryATaskOrABug_IsRefused_SayingAWorkTicket(string parentType, string sentence)
    {
        var h = await NewAsync();
        await h.CreateAsync(parentType, "the parent");

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "work", "beneath", null, "AER-1", null, null), default);

        Assert.Contains(sentence, Reason(result.Result));
        Assert.DoesNotContain("a work,", Reason(result.Result));
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("ambition")]
    [InlineData("reflection")]
    public async Task AnIssue_FiledUnderAWorkTicket_IsRefused_ForATypeThatDoesNotTakeIt(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, type, "under the work", null, "AER-1", null, null), default);

        Assert.Contains(type == "ambition" ? "an ambition takes no parent" : "not a work ticket", Reason(result.Result));
    }

    [Fact]
    public async Task AStoryWithTasks_RetypesToWork_AndBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-2");

        Assert.Equal("work", Value(await h.Issues.PatchIssue("AER-2", Patch(type: "work"), default)).Type);
        Assert.Equal("story", Value(await h.Issues.PatchIssue("AER-2", Patch(type: "story"), default)).Type);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("reflection")]
    public async Task AnEpic_WithAnEpicOrAReflectionBeneath_IsRefusedAsWork(string child)
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync(child, "beneath", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: "work"), default);

        Assert.Contains($"AER-2 is {(child == "epic" ? "an epic" : "a reflection")}, which cannot hang under a work ticket", Reason(result.Result));
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task ATask_UnderAStoryOrABug_IsRefusedAsWork(string parent)
    {
        var h = await NewAsync();
        await h.CreateAsync(parent, "the parent");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "work"), default);

        Assert.Contains("a work ticket cannot hang under", Reason(result.Result));
        Assert.Equal("task", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task ATask_UnderAnEpic_RetypesToWork()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        Assert.Equal("work", Value(await h.Issues.PatchIssue("AER-2", Patch(type: "work"), default)).Type);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public async Task AWorkTicket_WithAWorkTicketBeneath_IsRefusedAsAnythingButAnEpic(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");
        await h.CreateAsync("work", "a part", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: type), default);

        Assert.Contains($"AER-2 is a work ticket, which cannot hang under {(type == "story" ? "a story" : $"a {type}")}", Reason(result.Result));
        Assert.Equal("work", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Fact]
    public async Task AWorkTicket_WithAWorkTicketBeneath_RetypesToAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");
        await h.CreateAsync("work", "a part", parentKey: "AER-1");

        Assert.Equal("epic", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default)).Type);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public async Task AWorkTicket_UnderAWorkTicket_RetypesToAStoryATaskOrABug(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");
        await h.CreateAsync("work", "a part", parentKey: "AER-1");

        Assert.Equal(type, Value(await h.Issues.PatchIssue("AER-2", Patch(type: type), default)).Type);
    }

    [Fact]
    public async Task AWorkTicket_UnderAWorkTicket_IsRefusedAsAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("work", "the whole of it");
        await h.CreateAsync("work", "a part", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "epic"), default);

        Assert.Contains("an epic cannot hang under a work ticket", Reason(result.Result));
        Assert.Equal("work", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task AnEpicOfEpics_RetypesToAnAmbition_WithOneEventAndItsDescriptionUntouched()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");
        await h.CreateAsync("epic", "another part", parentKey: "AER-1");
        await h.Issues.PatchIssue("AER-1", Patch(description: "the brief"), default);
        var before = (await h.EventsAsync("AER-1")).Count;

        var retyped = Value(await h.Issues.PatchIssue("AER-1", Patch(type: "ambition"), default));

        Assert.Equal("ambition", retyped.Type);
        Assert.Equal("the brief", retyped.Description);
        var events = await h.EventsAsync("AER-1");
        Assert.Single(events, e => e.Kind == EfHatchIssueEvent.Retyped);
        Assert.Equal(before + 1, events.Count);
    }

    [Fact]
    public async Task AnEpicWithNoChildren_RetypesToAnAmbition()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");

        Assert.Equal("ambition", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "ambition"), default)).Type);
    }

    [Fact]
    public async Task AnEpic_WithAStoryChild_IsRefusedAsAnAmbition_NamingTheFirstOffender()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: "ambition"), default);

        var reason = Reason(result.Result);
        Assert.Contains("AER-3 is a story", reason);
        Assert.DoesNotContain("AER-4", reason);
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-1", default)).Type);
    }

    [Fact]
    public async Task AnEpic_WithAParent_IsRefusedAsAnAmbition()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: "ambition"), default);

        Assert.Contains("an ambition takes no parent", Reason(result.Result));
    }

    [Fact]
    public async Task AnEpic_CanBeRetypedToAnAmbition_WhileItsParentIsCleared()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("epic", "a part", parentKey: "AER-1");

        var result = Value(await h.Issues.PatchIssue("AER-2", Patch(type: "ambition", parentKey: ""), default));

        Assert.Equal("ambition", result.Type);
        Assert.Null(result.ParentKey);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public async Task AnAmbition_WithEpicChildren_IsRefusedAsATypeTheyCannotHangUnder(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the long view");
        await h.CreateAsync("epic", "a plan", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-1", Patch(type: type), default);

        Assert.Contains("AER-2 is an epic", Reason(result.Result));
    }

    [Fact]
    public async Task AnAmbition_WithEpicChildren_RetypesToAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the long view");
        await h.CreateAsync("epic", "a plan", parentKey: "AER-1");

        Assert.Equal("epic", Value(await h.Issues.PatchIssue("AER-1", Patch(type: "epic"), default)).Type);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    [InlineData("task")]
    [InlineData("reflection")]
    public async Task AnEpic_UnderAnAmbition_IsRefusedAsAnyOtherType(string type)
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the long view");
        await h.CreateAsync("epic", "a plan", parentKey: "AER-1");

        var result = await h.Issues.PatchIssue("AER-2", Patch(type: type), default);

        Assert.Contains("cannot hang under an ambition", Reason(result.Result));
        Assert.Equal("epic", Value(await h.Issues.GetIssue("AER-2", default)).Type);
    }

    [Fact]
    public async Task AnEventsPayload_SaysWhatItChangedFromAndTo()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(title: "the other thing"), default);

        var payload = (await h.EventsAsync("AER-1"))[0].Payload!.Value;
        Assert.Equal("the thing", payload.GetProperty("from").GetString());
        Assert.Equal("the other thing", payload.GetProperty("to").GetString());
    }

    /// <summary>
    /// A status event names the columns and numbers them: ids alone stop meaning
    /// anything once a column is deleted, and names alone once one is renamed.
    /// </summary>
    [Fact]
    public async Task AStatusEvent_NamesAndNumbersTheColumns()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        var payload = (await h.EventsAsync("AER-1"))[0].Payload!.Value;
        Assert.Equal("inbox", payload.GetProperty("from").GetString());
        Assert.Equal("done", payload.GetProperty("to").GetString());
        Assert.Equal(h.Inbox, payload.GetProperty("fromId").GetInt32());
        Assert.Equal(h.Done, payload.GetProperty("toId").GetInt32());
    }

    [Fact]
    public async Task AStatusPatch_NamesAndNumbersTheColumns()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(statusId: h.Done), default);

        var changed = (await h.EventsAsync("AER-1")).Single(e => e.Kind == EfHatchIssueEvent.StatusChanged);
        var payload = changed.Payload!.Value;
        Assert.Equal("inbox", payload.GetProperty("from").GetString());
        Assert.Equal("done", payload.GetProperty("to").GetString());
        Assert.Equal(h.Inbox, payload.GetProperty("fromId").GetInt32());
        Assert.Equal(h.Done, payload.GetProperty("toId").GetInt32());
    }

    [Fact]
    public async Task AFieldResentUnchanged_WritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(title: "the thing", type: "story"), default);

        Assert.Single(await h.EventsAsync("AER-1"));
    }

    [Fact]
    public async Task SeveralFieldsAtOnce_WriteOneEventEach()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(title: "renamed", type: "bug", description: "why"), default);

        var kinds = (await h.EventsAsync("AER-1")).Select(e => e.Kind).ToList();
        Assert.Equal(3, kinds.Count(k => k != EfHatchIssueEvent.Created));
    }

    // ---- Moving between projects ----

    [Fact]
    public async Task AnUnknownTargetProject_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Issues.PatchIssue("AER-1", Patch(projectId: 99999), default);

        Assert.Contains("99999", Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString());
        Assert.Single(await h.EventsAsync("AER-1"));
    }

    [Fact]
    public async Task TheIssuesOwnProjectSentExplicitly_IsUnchanged()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(projectId: h.ProjectId), default);

        Assert.Single(await h.EventsAsync("AER-1"));
    }

    [Fact]
    public async Task AKeyOrKeylessRunnerMovingAProject_Is403AndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        h.Caller.Key = AProgram();

        var result = await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("moving an issue to another project is a person's call, not an agent's", obj.Value);
        Assert.Single(await h.EventsAsync("AER-1"));
    }

    // ---- Filing at a level ----

    private static Task<ActionResult<IssueDto>> FileAt(Harness h, string? priority = null, string? preApproval = null) =>
        h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "the thing", null, null, null, null, Priority: priority, PreApproval: preApproval),
            default);

    private static async Task<int> NextNumberAsync(Harness h) =>
        (await h.Db.Projects.AsNoTracking().FirstAsync(p => p.Id == h.ProjectId)).NextIssueNumber;

    /// <summary>
    /// A board whose send-back column is the inbox and is protected, so that
    /// filing express has a question to ask: todo is ticked as the
    /// implementation column and the inbox is the column that feeds it.
    /// </summary>
    private static async Task GateSendBackAsync(Harness h)
    {
        var todo = await h.Db.Statuses.FirstAsync(s => s.Id == h.Todo);
        var inbox = await h.Db.Statuses.FirstAsync(s => s.Id == h.Inbox);
        todo.IsImplementation = true;
        inbox.IsProtected = true;
        await h.Db.SaveChangesAsync();

        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        Assert.Equal(h.Inbox, Columns.SendBack(statuses)?.Id);
    }

    [Theory]
    [InlineData("expedited", null)]
    [InlineData("normal", null)]
    [InlineData(null, "preapproved")]
    [InlineData(null, "none")]
    [InlineData("normal", "none")]
    public async Task AKeyFilingAtALevel_Is403AndMintsNothing(string? priority, string? preApproval)
    {
        var h = await NewAsync();
        h.Caller.Key = AProgram();
        var before = await NextNumberAsync(h);

        var result = await FileAt(h, priority, preApproval);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("choosing an issue's priority, pre-approval, local-model, title level or design mark is a person's call, not an agent's", obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Fact]
    public async Task AKeyFilingAtALevelOnAProjectThatDoesNotExist_Is403Not404()
    {
        var h = await NewAsync();
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(99999, "story", "the thing", null, null, null, null, PreApproval: "express"), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task AKeyFilingWithNeitherLevel_StillFilesAsBefore()
    {
        var h = await NewAsync();
        h.Caller.Key = AProgram();

        var issue = Created(await FileAt(h));

        Assert.Equal(PriorityLevels.NormalName, issue.Priority);
        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApproval);
        Assert.Single(await h.EventsAsync(issue.Key));
    }

    [Theory]
    [InlineData("urgent", null, "\"urgent\" is not a priority - inherit, paused, economy, low, normal, expedited or emergency")]
    [InlineData(null, "yes", "\"yes\" is not a pre-approval level - inherit, none, express or preapproved")]
    [InlineData("", null, "\"\" is not a priority - inherit, paused, economy, low, normal, expedited or emergency")]
    public async Task AnUnknownLevelName_Is400NamingTheLevelsAndMintsNothing(string? priority, string? preApproval, string expected)
    {
        var h = await NewAsync();
        var before = await NextNumberAsync(h);

        var result = await FileAt(h, priority, preApproval);

        var obj = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(expected, obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Fact]
    public async Task APersonFilingAtAPriority_IsBornThereWithOneEvent()
    {
        var h = await NewAsync();

        var issue = Created(await FileAt(h, priority: "emergency"));

        Assert.Equal(PriorityLevels.EmergencyName, issue.Priority);
        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApproval);
        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(events).Kind);
    }

    [Fact]
    public async Task APersonFilingWithNeitherLevel_IsNormalAndNoneWithOneEvent()
    {
        var h = await NewAsync();

        var issue = Created(await FileAt(h));

        Assert.Equal(PriorityLevels.NormalName, issue.Priority);
        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApproval);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync(issue.Key)).Kind);
    }

    [Fact]
    public async Task ANonApproverFilingPreapproved_Is403AndMintsNothing()
    {
        var h = await NewAsync();
        h.Actors.Me = h.Actors.AddPerson("Ada");
        var before = await NextNumberAsync(h);

        var result = await FileAt(h, preApproval: "preapproved");

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(
            "only an owner or approver of AER may set pre-approval - it is the approve press given in advance",
            obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApproverFilingPreapproved_IsBornThereWithOneEvent(string role)
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, role);
        h.Actors.Me = ada;

        var issue = Created(await FileAt(h, preApproval: "preapproved"));

        Assert.Equal(PreApprovalLevels.PreApprovedName, issue.PreApproval);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync(issue.Key)).Kind);
    }

    [Fact]
    public async Task ANonMemberFilingExpressWhereTheBoardHasNoSendBackColumn_IsBornExpress()
    {
        var h = await NewAsync();
        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        Assert.Null(Columns.SendBack(statuses));
        h.Actors.Me = h.Actors.AddPerson("Ada");

        var issue = Created(await FileAt(h, preApproval: "express"));

        Assert.Equal(PreApprovalLevels.ExpressName, issue.PreApproval);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync(issue.Key)).Kind);
    }

    [Fact]
    public async Task ANonMemberFilingExpressIntoAGatedSendBackColumn_Is403AndMintsNothing()
    {
        var h = await NewAsync();
        await GateSendBackAsync(h);
        h.Actors.Me = h.Actors.AddPerson("Ada");
        var before = await NextNumberAsync(h);

        var result = await FileAt(h, preApproval: "express");

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("only an owner or approver of AER may move work into \"inbox\"", obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApproverFilingExpressIntoAGatedSendBackColumn_IsBornExpress(string role)
    {
        var h = await NewAsync();
        await GateSendBackAsync(h);
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, role);
        h.Actors.Me = ada;

        var issue = Created(await FileAt(h, preApproval: "express"));

        Assert.Equal(PreApprovalLevels.ExpressName, issue.PreApproval);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(await h.EventsAsync(issue.Key)).Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("inherit")]
    public async Task APersonFilingAtAPriorityAndInheritInAGatedBoard_AsksNoPreApprovalQuestion(string? preApproval)
    {
        var h = await NewAsync();
        await GateSendBackAsync(h);
        h.Actors.Me = h.Actors.AddPerson("Ada");

        var issue = Created(await FileAt(h, priority: "low", preApproval: preApproval));

        Assert.Equal(PriorityLevels.LowName, issue.Priority);
        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApproval);
        Assert.Equal(PreApprovalLevels.InheritName, issue.PreApprovalOwn);
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync()).PreApproval);
    }

    [Fact]
    public async Task ANonMemberFilingAtNoneInAGatedBoard_IsAskedTheSendBackQuestion()
    {
        var h = await NewAsync();
        await GateSendBackAsync(h);
        h.Actors.Me = h.Actors.AddPerson("Ada");

        var result = await FileAt(h, preApproval: "none");

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AnApproverFilingAtNone_IsBornAtARealNoneThatNamesThem()
    {
        var h = await NewAsync();
        await GateSendBackAsync(h);
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Approver);
        h.Actors.Me = ada;

        var issue = Created(await FileAt(h, preApproval: "none"));

        Assert.Equal(PreApprovalLevels.NoneName, issue.PreApprovalOwn);
        var row = await h.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal(PreApprovalLevels.None, row.PreApproval);
        Assert.Equal(ada.Id, row.PreApprovalSetBy);
    }

    [Fact]
    public async Task AnUnknownProjectFilingAtAPreApproval_Is404()
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(99999, "story", "the thing", null, null, null, null, PreApproval: "express"), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AMovingSetHoldingALiveClaim_Is409NamingItAndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "the subtask", parentKey: "AER-1");
        await h.ClaimAsync("AER-2");

        var result = await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("AER-2", Reason(result.Result));
        Assert.Single(await h.EventsAsync("AER-1"));
        Assert.Single(await h.EventsAsync("AER-2"));
    }

    [Fact]
    public async Task AParentKeySentWithAMove_ResolvesAgainstTheTargetProject()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("epic", "the candidate parent", projectId: h.OtherProjectId);

        var result = await h.Issues.PatchIssue(
            "AER-1", Patch(projectId: h.OtherProjectId, parentKey: "OPS-1"), default);

        Assert.DoesNotContain("is in another project", Reason(result.Result));
    }

    [Fact]
    public async Task ALeafIssueMoved_GetsANewKeyInTheTargetAndTheOldKey404s()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var moved = Value(await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.IsType<NotFoundResult>((await h.Issues.GetIssue("AER-1", default)).Result);

        var events = await h.EventsAsync("OPS-1");
        var projectChanged = Assert.Single(events.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));
        var payload = projectChanged.Payload!.Value;
        Assert.Equal("AER-1", payload.GetProperty("from").GetString());
        Assert.Equal("OPS-1", payload.GetProperty("to").GetString());
        Assert.Equal(0, payload.GetProperty("descendants").GetInt32());
    }

    [Fact]
    public async Task AStoryMovedWithDescendants_ReKeysEveryTaskAndKeepsItsOldEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the old epic");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        await h.CreateAsync("task", "task one", parentKey: "AER-2");
        await h.CreateAsync("task", "task two", parentKey: "AER-2");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal("AER-1", moved.ParentKey);
        Assert.Empty((await h.EventsAsync("OPS-1")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));

        var taskOne = Value(await h.Issues.GetIssue("OPS-2", default));
        var taskTwo = Value(await h.Issues.GetIssue("OPS-3", default));
        Assert.Equal("OPS-1", taskOne.ParentKey);
        Assert.Equal("OPS-1", taskTwo.ParentKey);

        var storyEvents = await h.EventsAsync("OPS-1");
        var projectChanged = Assert.Single(storyEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));
        Assert.Equal(2, projectChanged.Payload!.Value.GetProperty("descendants").GetInt32());
    }

    [Fact]
    public async Task AStoryMovedWithoutDescendants_OnlyReKeysTheStory_AndItsTasksStayUnderIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the old epic");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        await h.CreateAsync("task", "the task", parentKey: "AER-2");
        await h.CreateAsync("task", "the subtask's sibling", parentKey: "AER-2");

        var moved = Value(await h.Issues.PatchIssue(
            "AER-2", Patch(projectId: h.OtherProjectId, moveDescendants: false), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal("AER-1", moved.ParentKey);

        var task = Value(await h.Issues.GetIssue("AER-3", default));
        Assert.Equal(h.ProjectId, task.ProjectId);
        Assert.Equal("OPS-1", task.ParentKey);
        Assert.Equal("OPS-1", Value(await h.Issues.GetIssue("AER-4", default)).ParentKey);
        Assert.Empty((await h.EventsAsync("AER-3")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
        Assert.Empty((await h.EventsAsync("OPS-1")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
    }

    [Fact]
    public async Task AChildLeftBehind_KeepsItsOwnSubtreeIntact()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "the child", parentKey: "AER-1");
        await h.CreateAsync("task", "the grandchild", parentKey: "AER-2");

        await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId, moveDescendants: false), default);

        Assert.Equal("OPS-1", Value(await h.Issues.GetIssue("AER-2", default)).ParentKey);
        Assert.Equal("AER-2", Value(await h.Issues.GetIssue("AER-3", default)).ParentKey);
    }

    [Fact]
    public async Task AMoveNamingNoParent_KeepsTheParent_AndWritesNoParentChange()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("AER-1", moved.ParentKey);
        Assert.Equal(["OPS-1"], Value(await h.Issues.GetIssue("AER-1", default)).ChildKeys);
        var events = await h.EventsAsync("OPS-1");
        Assert.Single(events.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));
        Assert.Empty(events.Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
    }

    [Fact]
    public async Task AMoveNamingAnEmptyParent_StillClearsIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId, parentKey: ""), default));

        Assert.Null(moved.ParentKey);
        var change = Assert.Single((await h.EventsAsync("OPS-1")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
        Assert.Equal("AER-1", change.Payload!.Value.GetProperty("from").GetString());
    }

    [Fact]
    public async Task AMoveNamingAnotherParent_ReParentsAndWritesOneParentChange()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "the story", parentKey: "AER-1");
        await h.CreateAsync("epic", "the ops plan", projectId: h.OtherProjectId);

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId, parentKey: "OPS-1"), default));

        Assert.Equal("OPS-2", moved.Key);
        Assert.Equal("OPS-1", moved.ParentKey);
        var change = Assert.Single((await h.EventsAsync("OPS-2")).Where(e => e.Kind == EfHatchIssueEvent.ParentChanged));
        Assert.Equal("AER-1", change.Payload!.Value.GetProperty("from").GetString());
        Assert.Equal("OPS-1", change.Payload!.Value.GetProperty("to").GetString());
    }

    // ---- A move and a story whose tasks share one pull request ----

    private static async Task ShareOnePullRequestAsync(Harness h, string key)
    {
        var row = await h.Db.Issues.Include(i => i.Project).FirstAsync(i => i.Project!.Key + "-" + i.Number == key);
        row.OnePullRequest = true;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ATaskMovedAwayFromAOnePrStory_IsRefusedAndWritesNothing_ButMovesWhenTheStoryIsOff()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "the task", parentKey: "AER-1");
        await ShareOnePullRequestAsync(h, "AER-1");

        var refused = await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId), default);

        Assert.Contains("AER-1 shares one pull request across its tasks", Reason(refused.Result));
        Assert.Equal(h.ProjectId, Value(await h.Issues.GetIssue("AER-2", default)).ProjectId);
        Assert.Single(await h.EventsAsync("AER-2"));

        (await h.Db.Issues.FirstAsync(i => i.Number == 1)).OnePullRequest = false;
        await h.Db.SaveChangesAsync();

        var moved = Value(await h.Issues.PatchIssue("AER-2", Patch(projectId: h.OtherProjectId), default));
        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal("AER-1", moved.ParentKey);
    }

    [Fact]
    public async Task AOnePrStoryMovedWithoutDescendants_IsRefusedWithTheCrossProjectSentence_AndWithThemGoesThrough()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "one", parentKey: "AER-1");
        await h.CreateAsync("task", "two", parentKey: "AER-1");
        await ShareOnePullRequestAsync(h, "AER-1");

        var refused = await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId, moveDescendants: false), default);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        Assert.Contains(OnePrLock.CrossProjectRefusal("AER-1", 2), Reason(refused.Result));
        Assert.Equal(h.ProjectId, Value(await h.Issues.GetIssue("AER-1", default)).ProjectId);
        Assert.Single(await h.EventsAsync("AER-1"));
        Assert.Single(await h.EventsAsync("AER-2"));

        var moved = Value(await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId, moveDescendants: true), default));

        Assert.Equal("OPS-1", moved.Key);
        Assert.Equal(["OPS-2", "OPS-3"], moved.ChildKeys);
    }

    [Fact]
    public async Task AOnePrStoryWithATaskInAThirdProject_IsRefusedEvenWhenItsOthersMoveAlong()
    {
        var h = await NewAsync();
        var lab = await h.ThirdProjectAsync();
        await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "here", parentKey: "AER-1");
        await h.CreateAsync("task", "there", parentKey: "AER-1", projectId: lab);
        await ShareOnePullRequestAsync(h, "AER-1");

        var refused = await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default);

        Assert.Contains(OnePrLock.CrossProjectRefusal("AER-1", 1), Reason(refused.Result));
    }

    [Fact]
    public async Task ABulkMove_ReportsTheKeyThatRefusesAndMovesTheRest()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "shares one pull request");
        await h.CreateAsync("task", "its task", parentKey: "AER-1");
        await h.CreateAsync("story", "a plain story");
        await ShareOnePullRequestAsync(h, "AER-1");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-3"], projectId: h.OtherProjectId, moveDescendants: false), default));

        Assert.Equal(["OPS-1"], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("AER-1", failure.Key);
        Assert.Equal(OnePrLock.CrossProjectRefusal("AER-1", 1), failure.Reason);
        Assert.Equal(h.ProjectId, Value(await h.Issues.GetIssue("AER-1", default)).ProjectId);
    }

    /// <summary>
    /// The one case that would still pass without the explicit
    /// <c>.Project = target</c> fixup if a test only checked the database row
    /// and not the response DTO - EF does not refresh an already-loaded
    /// reference navigation just because the FK scalar underneath it changed.
    /// </summary>
    [Fact]
    public async Task AMovedIssuesResponseDto_ReflectsTheTargetProjectEvenWhenItsNavigationWasAlreadyLoaded()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        // Loaded into the same context PatchIssue uses, so Project is already
        // a tracked, loaded reference before the move runs.
        await h.Db.Issues.Include(i => i.Project).FirstAsync(i => i.Number == 1);

        var moved = Value(await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS", moved.ProjectKey);
        Assert.Equal("OPS-1", moved.Key);
    }

    /// <summary>
    /// A second context creating an issue in the target project between the
    /// move's read and its write - the same race <c>CreateIssueAsync</c>
    /// already survives, now exercised against the retry loop a move needs
    /// too.
    /// </summary>
    [Fact]
    public async Task AMoveRacingANewIssueInTheTarget_StillMintsADistinctNumber()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        // Read through the harness's own context first, so its tracked copy
        // of the target project's NextIssueNumber is stale once the second
        // context below advances the real row underneath it.
        await h.Db.Projects.FirstAsync(p => p.Id == h.OtherProjectId);

        await using var racing = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(h.DbName).Options);
        var racingProject = await racing.Projects.FirstAsync(p => p.Id == h.OtherProjectId);
        racing.Issues.Add(new EfHatchIssue
        {
            ProjectId = racingProject.Id,
            Number = racingProject.NextIssueNumber,
            Type = "task",
            Title = "raced in first",
            StatusId = h.Inbox,
            Rank = 1000,
            CreatedBy = "someone else",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        racingProject.NextIssueNumber++;
        await racing.SaveChangesAsync();

        var moved = Value(await h.Issues.PatchIssue("AER-1", Patch(projectId: h.OtherProjectId), default));

        Assert.Equal("OPS-2", moved.Key);
        Assert.Equal("raced in first", Value(await h.Issues.GetIssue("OPS-1", default)).Title);
    }

    // ---- Ready and due ----

    [Fact]
    public async Task AnIssue_CarriesBothDatesBack()
    {
        var h = await NewAsync();

        var created = await h.CreateAsync("task", "renew the cert", readyAt: "2027-08-15", dueAt: "2027-09-01T17:00:00Z");

        Assert.Equal("2027-08-15", created.ReadyAt);
        Assert.Equal("2027-09-01T17:00:00Z", created.DueAt);
    }

    [Fact]
    public async Task AnIssueWithNoDates_HasNeither()
    {
        var h = await NewAsync();

        var created = await h.CreateAsync("task", "some day");

        Assert.Null(created.ReadyAt);
        Assert.Null(created.DueAt);
    }

    /// <summary>
    /// Half of what a tracker is for is recording that something was due last
    /// Tuesday. A form that argues about it is one people stop telling the
    /// truth to.
    /// </summary>
    [Fact]
    public async Task ADateInThePast_IsAccepted()
    {
        var h = await NewAsync();

        var created = await h.CreateAsync("bug", "this was overdue", dueAt: "2020-01-01");

        Assert.Equal("2020-01-01", created.DueAt);
    }

    /// <summary>
    /// A ready date after a due date is a mix-up worth seeing on the card, not
    /// one worth refusing an edit for. Nothing here checks one against the
    /// other.
    /// </summary>
    [Fact]
    public async Task AnIssueReadyAfterItIsDue_IsNotArguedWith()
    {
        var h = await NewAsync();

        var created = await h.CreateAsync("task", "backwards", readyAt: "2027-09-01", dueAt: "2027-08-15");

        Assert.Equal("2027-09-01", created.ReadyAt);
        Assert.Equal("2027-08-15", created.DueAt);
    }

    [Theory]
    [InlineData("tomorrow", "readyAt")]
    [InlineData("2026-13-45", "readyAt")]
    public async Task AReadyDateThatIsNotADate_IsRefusedWithAReason(string text, string field)
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "when?", null, null, text, null), default);

        Assert.Contains(field, Reason(result.Result));
        Assert.Contains("2026-09-12", Reason(result.Result));
    }

    [Fact]
    public async Task ADueDateThatIsNotADate_IsRefusedAndNamesTheFieldItCameFrom()
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "when?", null, null, null, "soon"), default);

        Assert.Contains("dueAt", Reason(result.Result));
    }

    [Fact]
    public async Task SettingADate_WritesOneEventNamingBothEnds()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert");

        await h.Issues.PatchIssue("AER-1", Patch(dueAt: "2027-09-01"), default);

        var events = await h.EventsAsync("AER-1");
        Assert.Equal([EfHatchIssueEvent.DueChanged, EfHatchIssueEvent.Created], events.Select(e => e.Kind));

        var payload = events[0].Payload!.Value;
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("from").ValueKind);
        Assert.Equal("2027-09-01", payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task MovingBothDatesAtOnce_WritesOneEventEach()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", readyAt: "2027-08-15", dueAt: "2027-09-01");

        await h.Issues.PatchIssue("AER-1", Patch(readyAt: "2027-08-20", dueAt: "2027-09-05"), default);

        var kinds = (await h.EventsAsync("AER-1")).Select(e => e.Kind).ToList();
        Assert.Contains(EfHatchIssueEvent.ReadyChanged, kinds);
        Assert.Contains(EfHatchIssueEvent.DueChanged, kinds);
    }

    /// <summary>
    /// The empty string clears a date, the same way it clears a parent - and
    /// the trail says so, because "this stopped being due" is exactly the line
    /// somebody comes looking for.
    /// </summary>
    [Fact]
    public async Task AnEmptyDate_ClearsItAndSaysSo()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", dueAt: "2027-09-01");

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(dueAt: ""), default));

        Assert.Null(patched.DueAt);
        var payload = (await h.EventsAsync("AER-1"))[0].Payload!.Value;
        Assert.Equal("2027-09-01", payload.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("to").ValueKind);
    }

    /// <summary>
    /// Null is no opinion. A PATCH sent to rename an issue must not quietly
    /// take its dates off it.
    /// </summary>
    [Fact]
    public async Task ADateNotMentioned_IsLeftAlone()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", readyAt: "2027-08-15", dueAt: "2027-09-01");

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "renew the wildcard cert"), default));

        Assert.Equal("2027-08-15", patched.ReadyAt);
        Assert.Equal("2027-09-01", patched.DueAt);
    }

    /// <summary>
    /// The round trip a client actually makes: read an issue, change one field,
    /// send the rest back untouched. Handing a date back exactly as it arrived
    /// is not an edit and must not read as one.
    /// </summary>
    [Fact]
    public async Task ADateResentUnchanged_WritesNothing()
    {
        var h = await NewAsync();
        var created = await h.CreateAsync("task", "renew the cert", readyAt: "2027-08-15", dueAt: "2027-09-01T17:00:00Z");

        await h.Issues.PatchIssue("AER-1", Patch(readyAt: created.ReadyAt, dueAt: created.DueAt), default);

        Assert.Single(await h.EventsAsync("AER-1"));
    }

    /// <summary>
    /// The same instant written with an offset is the same instant. It
    /// normalises to UTC on the way in, so it is not an edit either.
    /// </summary>
    [Fact]
    public async Task TheSameInstantInAnotherZone_IsNotAnEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", dueAt: "2027-09-01T21:00:00Z");

        await h.Issues.PatchIssue("AER-1", Patch(dueAt: "2027-09-01T17:00:00-04:00"), default);

        Assert.Single(await h.EventsAsync("AER-1"));
    }

    /// <summary>
    /// A date and an instant at that date's midnight are different promises -
    /// "by the 12th" and "by the 12th at 00:00" - so swapping one for the other
    /// is a change the trail records.
    /// </summary>
    [Fact]
    public async Task AddingATimeOfDayToADate_IsAnEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", dueAt: "2027-09-01");

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(dueAt: "2027-09-01T00:00:00Z"), default));

        Assert.Equal("2027-09-01T00:00:00Z", patched.DueAt);
        Assert.Equal(2, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task ADateThatIsNotADate_IsRefusedWithoutTouchingTheIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", dueAt: "2027-09-01");

        var result = await h.Issues.PatchIssue("AER-1", Patch(title: "renamed", dueAt: "whenever"), default);

        Assert.Contains("dueAt", Reason(result.Result));
        Assert.Equal("renew the cert", Value(await h.Issues.GetIssue("AER-1", default)).Title);
    }

    // ---- The pull request ----

    [Fact]
    public async Task AFreshIssue_PointsAtNoPullRequest()
    {
        var h = await NewAsync();

        var created = await h.CreateAsync("task", "the work");

        Assert.Null(created.PullRequestUrl);
    }

    [Fact]
    public async Task APullRequestUrl_IsSetAndCarriedBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        var patched = Value(await h.Issues.PatchIssue(
            "AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default));

        Assert.Equal("https://example.com/owner/repo/pull/12", patched.PullRequestUrl);
        Assert.Equal("https://example.com/owner/repo/pull/12", Value(await h.Issues.GetIssue("AER-1", default)).PullRequestUrl);
    }

    /// <summary>
    /// The field holds one URL; the trail holds every one it has held. That is
    /// the whole reason this is a scalar and not a list.
    /// </summary>
    [Fact]
    public async Task SettingAPullRequest_WritesOneEventNamingBothEnds()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/13"), default);

        var events = await h.EventsAsync("AER-1");
        Assert.Equal(
            [EfHatchIssueEvent.PullRequestChanged, EfHatchIssueEvent.PullRequestChanged, EfHatchIssueEvent.Created],
            events.Select(e => e.Kind));

        var payload = events[0].Payload!.Value;
        Assert.Equal("https://example.com/owner/repo/pull/12", payload.GetProperty("from").GetString());
        Assert.Equal("https://example.com/owner/repo/pull/13", payload.GetProperty("to").GetString());
    }

    /// <summary>The empty string clears it, the same way it clears a date or a parent.</summary>
    [Fact]
    public async Task AnEmptyPullRequestUrl_ClearsItAndSaysSo()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: ""), default));

        Assert.Null(patched.PullRequestUrl);
        var payload = (await h.EventsAsync("AER-1"))[0].Payload!.Value;
        Assert.Equal("https://example.com/owner/repo/pull/12", payload.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("to").ValueKind);
    }

    /// <summary>Null is no opinion. A PATCH sent to rename an issue must not unhook it from its review.</summary>
    [Fact]
    public async Task APullRequestNotMentioned_IsLeftAlone()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var patched = Value(await h.Issues.PatchIssue("AER-1", Patch(title: "the same work, renamed"), default));

        Assert.Equal("https://example.com/owner/repo/pull/12", patched.PullRequestUrl);
    }

    /// <summary>
    /// The call `hatch.sh pr` makes twice in one session, because the second
    /// push reran it. Re-sending the URL an issue already holds is not an edit
    /// and must not read as one.
    /// </summary>
    [Fact]
    public async Task APullRequestResentUnchanged_WritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        Assert.Equal(2, (await h.EventsAsync("AER-1")).Count);
    }

    /// <summary>Clearing what is already clear is not an edit either.</summary>
    [Fact]
    public async Task ClearingAPullRequestThatIsNotSet_WritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: ""), default);

        Assert.Single(await h.EventsAsync("AER-1"));
    }

    /// <summary>
    /// A stale close is cleared the moment a fresh pull request is recorded -
    /// see <see cref="EfHatchIssue.PullRequestClosedAt"/>. Without this, an
    /// issue whose first pull request closed would still read as closed once
    /// `hatch pr` pointed it at a second one.
    /// </summary>
    [Fact]
    public async Task ARecordedPullRequest_ClearsAPreviouslySetPullRequestClosedAt()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var issue = await h.Db.Issues.FirstAsync(i => i.Number == 1);
        issue.PullRequestClosedAt = Now;
        await h.Db.SaveChangesAsync();

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/13"), default);

        Assert.Null((await h.Db.Issues.FirstAsync(i => i.Number == 1)).PullRequestClosedAt);
    }

    /// <summary>
    /// What the forge said about one pull request is wrong for another, so
    /// pointing the issue at a different url clears all four fields it was read
    /// into - and the event that already says the url changed is the only one.
    /// </summary>
    [Fact]
    public async Task ARecordedPullRequest_ClearsThePullRequestStateReadFromThePreviousOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var issue = await h.Db.Issues.FirstAsync(i => i.Number == 1);
        issue.PullRequestMergeState = MergeStates.Clean;
        issue.PullRequestReviewDecision = ReviewDecisions.Approved;
        issue.PullRequestHeadSha = "0123456789abcdef0123456789abcdef01234567";
        issue.PullRequestHeadBranch = "aer-1-the-work";
        issue.PullRequestHeadSince = Now;
        issue.PullRequestReadAt = Now;
        await h.Db.SaveChangesAsync();

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/13"), default);

        var after = await h.Db.Issues.FirstAsync(i => i.Number == 1);
        Assert.Null(after.PullRequestMergeState);
        Assert.Null(after.PullRequestReviewDecision);
        Assert.Null(after.PullRequestHeadSha);
        Assert.Null(after.PullRequestHeadBranch);
        Assert.Null(after.PullRequestHeadSince);
        Assert.Null(after.PullRequestReadAt);
    }

    [Fact]
    public async Task ReSendingTheSamePullRequestUrl_LeavesThePullRequestState()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var issue = await h.Db.Issues.FirstAsync(i => i.Number == 1);
        issue.PullRequestMergeState = MergeStates.Blocked;
        issue.PullRequestReviewDecision = ReviewDecisions.ChangesRequested;
        issue.PullRequestHeadSha = "0123456789abcdef0123456789abcdef01234567";
        issue.PullRequestHeadSince = Now;
        issue.PullRequestReadAt = Now;
        await h.Db.SaveChangesAsync();

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/12"), default);

        var after = await h.Db.Issues.FirstAsync(i => i.Number == 1);
        Assert.Equal(MergeStates.Blocked, after.PullRequestMergeState);
        Assert.Equal(ReviewDecisions.ChangesRequested, after.PullRequestReviewDecision);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", after.PullRequestHeadSha);
        Assert.Equal(Now, after.PullRequestHeadSince);
        Assert.Equal(Now, after.PullRequestReadAt);
    }

    /// <summary>
    /// The rule is that the link opens, not whose forge it points at. A
    /// self-hosted one on a private address is a pull request like any other.
    /// </summary>
    [Theory]
    [InlineData("owner/repo/pull/12")]
    [InlineData("example.com/owner/repo/pull/12")]
    [InlineData("/issues/AER-1")]
    [InlineData("ftp://example.com/owner/repo/pull/12")]
    [InlineData("javascript:alert(1)")]
    public async Task APullRequestUrlThatWouldNotOpen_IsRefusedWithAReason(string text)
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        var result = await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: text), default);

        Assert.Contains("pull request url", Reason(result.Result));
        Assert.Contains("http", Reason(result.Result));
        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).PullRequestUrl);
    }

    [Fact]
    public async Task APullRequestUrlLongerThanTheColumn_IsRefusedWithAReason()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        var tooLong = "https://example.com/owner/repo/pull/" + new string('9', EfHatchIssue.MaxPullRequestUrlLength);
        var result = await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: tooLong), default);

        Assert.Contains($"{EfHatchIssue.MaxPullRequestUrlLength} characters", Reason(result.Result));
    }

    /// <summary>
    /// Refused before anything is written, like every other bad field on this
    /// endpoint - an edit nobody meant takes nothing with it.
    /// </summary>
    [Fact]
    public async Task ABadPullRequestUrl_IsRefusedWithoutTouchingTheIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");

        var result = await h.Issues.PatchIssue("AER-1", Patch(title: "renamed", pullRequestUrl: "not a url"), default);

        Assert.Contains("pull request url", Reason(result.Result));
        Assert.Equal("the work", Value(await h.Issues.GetIssue("AER-1", default)).Title);
    }

    // ---- Moving ----

    [Fact]
    public async Task AMoveAcrossColumns_WritesAStatusChange()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        var events = await h.EventsAsync("AER-1");
        Assert.Equal([EfHatchIssueEvent.StatusChanged, EfHatchIssueEvent.Created], events.Select(e => e.Kind));
        Assert.Equal(h.Done, Value(await h.Issues.GetIssue("AER-1", default)).StatusId);
    }

    // ---- ClosedAt ----

    private static async Task<DateTimeOffset?> ClosedAtAsync(Harness h, int number) =>
        (await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Number == number)).ClosedAt;

    [Fact]
    public async Task AMoveIntoATerminalColumn_StampsClosedAt()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        Assert.Null(await ClosedAtAsync(h, 1));

        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(Now, await ClosedAtAsync(h, 1));
    }

    [Fact]
    public async Task AMoveOutOfATerminalColumn_ClearsClosedAt()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Todo, null, null), default);

        Assert.Null(await ClosedAtAsync(h, 1));
    }

    [Fact]
    public async Task AMoveBetweenTwoTerminalColumns_KeepsTheEarlierClosedAt()
    {
        var h = await NewAsync();
        var shelved = new EfHatchStatus { Name = "shipped", SortOrder = 50, IsTerminal = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        await h.CreateAsync("story", "the thing");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        h.Time.Advance(TimeSpan.FromHours(3));
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(shelved.Id, null, null), default);

        Assert.Equal(Now, await ClosedAtAsync(h, 1));
    }

    [Fact]
    public async Task APatchIntoATerminalColumn_StampsClosedAt()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Issues.PatchIssue("AER-1", Patch(statusId: h.Done), default);

        Assert.Equal(Now, await ClosedAtAsync(h, 1));
    }

    [Fact]
    public async Task ABulkMoveIntoATerminalColumn_StampsEveryIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");

        await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], statusId: h.Done), default);

        Assert.Equal(Now, await ClosedAtAsync(h, 1));
        Assert.Equal(Now, await ClosedAtAsync(h, 2));
    }
    /// <summary>
    /// Tidying a column is board hygiene, not work. Logging it would bury the
    /// status changes that matter under a hundred lines of dragging.
    /// </summary>
    [Fact]
    public async Task AMoveWithinAColumn_WritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "top");
        await h.CreateAsync("story", "bottom");

        await h.Issues.MoveIssue("AER-2", new IssueMoveRequest(h.Inbox, null, "AER-1"), default);

        Assert.Single(await h.EventsAsync("AER-2"));
        var moved = Value(await h.Issues.GetIssue("AER-2", default));
        var stayed = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.True(moved.Rank < stayed.Rank);
    }

    [Fact]
    public async Task AMoveToAColumnThatDoesNotExist_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(9999, null, null), default);

        Assert.Contains("no column", Reason(result.Result));
    }

    [Fact]
    public async Task AMoveNamingTheColumnItIsIn_Moves()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null, h.Inbox), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    /// <summary>
    /// The precondition that lets an undo run without overruling anyone: the
    /// card has left the column the caller expected, so nothing moves, no
    /// event is written and the rank is untouched.
    /// </summary>
    [Fact]
    public async Task AMoveNamingAColumnItHasLeft_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "the other");
        var before = Value(await h.Issues.GetIssue("AER-1", default));
        var eventsBefore = (await h.EventsAsync("AER-1")).Count;

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, "AER-2", null, h.Done), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("AER-1 is in ", Reason(result.Result));
        Assert.Contains("nothing moved", Reason(result.Result));
        var after = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal(h.Inbox, after.StatusId);
        Assert.Equal(before.Rank, after.Rank);
        Assert.Equal(eventsBefore, (await h.EventsAsync("AER-1")).Count);
    }

    // ---- Protected columns ----

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApprover_MayMoveIntoAProtectedColumn(string role)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, role);
        h.Actors.Me = owner;

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Approved, null, null), default);

        Assert.Equal(h.Approved, Value(result).StatusId);
    }

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApprover_MayPatchIntoAProtectedColumn(string role)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, role);
        h.Actors.Me = owner;

        var result = await h.Issues.PatchIssue("AER-1", Patch(statusId: h.Approved), default);

        Assert.Equal(h.Approved, Value(result).StatusId);
    }

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApprover_MayBulkEditIntoAProtectedColumn(string role)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, role);
        h.Actors.Me = owner;

        var result = await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: h.Approved), default);

        Assert.Equal(["AER-1"], Value(result).Changed);
    }

    // ---- Filing into a chosen column ----

    private static Task<ActionResult<IssueDto>> FileInto(Harness h, int? statusId) =>
        h.Issues.CreateIssue(new IssueCreateRequest(h.ProjectId, "story", "a thing", null, null, null, null, StatusId: statusId), default);

    [Fact]
    public async Task FilingWithNoColumn_LandsLeftmost()
    {
        var h = await NewAsync();

        var issue = Created(await FileInto(h, null));

        Assert.Equal(h.Inbox, issue.StatusId);
    }

    [Fact]
    public async Task FilingIntoAColumn_LandsThere()
    {
        var h = await NewAsync();

        var issue = Created(await FileInto(h, h.Todo));

        Assert.Equal(h.Todo, issue.StatusId);
    }

    [Fact]
    public async Task FilingIntoAnUnknownColumn_Is400()
    {
        var h = await NewAsync();

        var result = await FileInto(h, 9999);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<BadRequestObjectResult>(result.Result).StatusCode);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task FilingIntoADeferredColumn_Is400AndMintsNothing()
    {
        var h = await NewAsync();
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var result = await FileInto(h, h.Todo);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"todo\" is deferred - an issue is not born there", bad.Value);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task FilingIntoATerminalColumn_Is400AndMintsNothing()
    {
        var h = await NewAsync();

        var result = await FileInto(h, h.Done);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"done\" is a done column - an issue is not born there", bad.Value);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKeyFilingIntoAProtectedColumn_Is403WithTheProgramSentenceAndMintsNothing()
    {
        var h = await NewAsync();
        h.Caller.Key = AProgram();

        var result = await FileInto(h, h.Approved);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("moving work into a protected column is an owner's or approver's call, not an agent's", obj.Value);
        Assert.Empty(h.Db.Issues);
    }

    [Theory]
    [InlineData(ProjectMemberRole.Owner)]
    [InlineData(ProjectMemberRole.Approver)]
    public async Task AnOwnerOrApprover_MayFileIntoAProtectedColumn(string role)
    {
        var h = await NewAsync();
        var person = h.Actors.AddPerson("Ada");
        await h.MemberAsync(person.Id, role);
        h.Actors.Me = person;

        var issue = Created(await FileInto(h, h.Approved));

        Assert.Equal(h.Approved, issue.StatusId);
    }

    [Fact]
    public async Task ANonMemberFilingIntoAProtectedColumn_Is403NamingTheProjectAndMintsNothing()
    {
        var h = await NewAsync();
        h.Actors.Me = h.Actors.AddPerson("Ada");

        var result = await FileInto(h, h.Approved);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("only an owner or approver of AER may move work into \"approved\"", obj.Value);
        Assert.Empty(h.Db.Issues);
    }

    // ---- Bulk: priority, pre-approval and human work ----

    [Fact]
    public async Task ABulkEdit_SetsEachLevelFieldThenTakesItOffWithInherit()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Owner);
        h.Actors.Me = ada;

        var set = Value(await h.Issues.BulkEdit(
            Bulk(["AER-1"], priority: "expedited", preApproval: "preapproved", humanWork: "human"), default));

        Assert.Equal(["AER-1"], set.Changed);
        var issue = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal(PriorityLevels.ExpeditedName, issue.PriorityOwn);
        Assert.Equal(PreApprovalLevels.PreApprovedName, issue.PreApprovalOwn);
        Assert.Equal(HumanWorkValues.Human, issue.HumanWorkOwn);
        var stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.NotNull(stored.PrioritySetBy);
        Assert.NotNull(stored.PreApprovalSetBy);

        var events = await h.EventsAsync("AER-1");
        var priority = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.PriorityChanged).Payload!.Value;
        Assert.Equal(PriorityLevels.InheritName, priority.GetProperty("from").GetString());
        Assert.Equal(PriorityLevels.ExpeditedName, priority.GetProperty("to").GetString());
        var pre = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.PreApprovalChanged).Payload!.Value;
        Assert.Equal(PreApprovalLevels.InheritName, pre.GetProperty("from").GetString());
        Assert.Equal(PreApprovalLevels.PreApprovedName, pre.GetProperty("to").GetString());
        var human = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).Payload!.Value;
        Assert.Equal(HumanWorkValues.Inherit, human.GetProperty("from").GetString());
        Assert.Equal(HumanWorkValues.Human, human.GetProperty("to").GetString());

        var off = Value(await h.Issues.BulkEdit(
            Bulk(["AER-1"], priority: "inherit", preApproval: "inherit", humanWork: "inherit"), default));

        Assert.Equal(["AER-1"], off.Changed);
        issue = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal(PriorityLevels.InheritName, issue.PriorityOwn);
        Assert.Equal(PreApprovalLevels.InheritName, issue.PreApprovalOwn);
        Assert.Equal(HumanWorkValues.Inherit, issue.HumanWorkOwn);
        h.Db.ChangeTracker.Clear();
        stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Null(stored.PrioritySetBy);
        Assert.Null(stored.PreApprovalSetBy);
        Assert.Equal(2, (await h.EventsAsync("AER-1")).Count(e => e.Kind == EfHatchIssueEvent.PriorityChanged));
    }

    [Fact]
    public async Task ABulkEdit_SetsLocalAndMovesBetweenHumanAndLocal_EachWithItsEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Owner);
        h.Actors.Me = ada;

        Assert.Equal(["AER-1"], Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "local"), default)).Changed);
        var issue = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal(HumanWorkValues.Local, issue.HumanWork);
        Assert.Equal(HumanWorkValues.Local, issue.HumanWorkOwn);
        h.Db.ChangeTracker.Clear();
        var stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.True(stored.HumanWork);
        Assert.True(stored.HumanWorkLocal);

        // Human is a change from local - the mark clears - and so is local from human.
        Assert.Equal(["AER-1"], Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "human"), default)).Changed);
        h.Db.ChangeTracker.Clear();
        stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.True(stored.HumanWork);
        Assert.Null(stored.HumanWorkLocal);
        Assert.Equal(["AER-1"], Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "local"), default)).Changed);
        Assert.Equal(["AER-1"], Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "inherit"), default)).Changed);
        h.Db.ChangeTracker.Clear();
        stored = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        Assert.Null(stored.HumanWork);
        Assert.Null(stored.HumanWorkLocal);

        var sides = (await h.EventsAsync("AER-1"))
            .Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged)
            .Reverse()
            .Select(e => (e.Payload!.Value.GetProperty("from").GetString(), e.Payload!.Value.GetProperty("to").GetString()))
            .ToArray();
        Assert.Equal(
            [("inherit", "local"), ("local", "human"), ("human", "local"), ("local", "inherit")],
            sides);
    }

    [Fact]
    public async Task ASecondBulkLocal_IsUnchangedAndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Owner);
        h.Actors.Me = ada;
        await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "local"), default);
        var before = (await h.EventsAsync("AER-1")).Count;

        var again = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "local"), default));

        Assert.Empty(again.Changed);
        Assert.Equal(["AER-1"], again.Unchanged);
        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task AKeyNamingLocalInABulkEdit_Is403AndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        h.Caller.Key = AProgram();
        var before = (await h.EventsAsync("AER-1")).Count;

        var result = await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "local"), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("setting an issue's priority, pre-approval or human work is a person's call, not an agent's", obj.Value);
        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task ASecondIdenticalBulkLevelEdit_IsUnchangedAndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Owner);
        h.Actors.Me = ada;
        await h.Issues.BulkEdit(Bulk(["AER-1"], priority: "low", preApproval: "express", humanWork: "agent"), default);
        var before = (await h.EventsAsync("AER-1")).Count;

        var again = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], priority: "low", preApproval: "express", humanWork: "agent"), default));

        Assert.Empty(again.Changed);
        Assert.Equal(["AER-1"], again.Unchanged);
        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
    }

    [Theory]
    [InlineData("priority", "nonsense")]
    [InlineData("priority", "")]
    [InlineData("preApproval", "nonsense")]
    [InlineData("preApproval", "")]
    [InlineData("humanWork", "nonsense")]
    [InlineData("humanWork", "")]
    public async Task ABadLevelName_Is400InTheSingleRoutesSentenceAndWritesNothing(string field, string name)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "another");
        var before = (await h.EventsAsync("AER-1")).Count;

        var request = field switch
        {
            "priority" => Bulk(["AER-1", "AER-2"], priority: name, humanWork: "human"),
            "preApproval" => Bulk(["AER-1", "AER-2"], preApproval: name, humanWork: "human"),
            _ => Bulk(["AER-1", "AER-2"], humanWork: name, priority: "low"),
        };
        var result = await h.Issues.BulkEdit(request, default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(
            field switch
            {
                "priority" => IssueExpediteController.UnknownPriority(name),
                "preApproval" => IssuePreApprovalController.UnknownLevel(name),
                _ => IssueHumanWorkController.UnknownValue(name),
            },
            bad.Value);
        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
        Assert.Equal(HumanWorkValues.Inherit, Value(await h.Issues.GetIssue("AER-2", default)).HumanWorkOwn);
        Assert.Equal(PriorityLevels.InheritName, Value(await h.Issues.GetIssue("AER-2", default)).PriorityOwn);
    }

    [Theory]
    [InlineData("priority", "normal")]
    [InlineData("preApproval", "none")]
    [InlineData("humanWork", "inherit")]
    public async Task AKeyNamingALevelField_Is403AndWritesNothing(string field, string value)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        h.Caller.Key = AProgram();
        var before = (await h.EventsAsync("AER-1")).Count;

        var request = field switch
        {
            "priority" => Bulk(["AER-1"], priority: value),
            "preApproval" => Bulk(["AER-1"], preApproval: value),
            _ => Bulk(["AER-1"], humanWork: value),
        };
        var result = await h.Issues.BulkEdit(request, default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("setting an issue's priority, pre-approval or human work is a person's call, not an agent's", obj.Value);
        Assert.Equal(before, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task AKeyNamingALevelFieldAndAnUnknownKey_IsRefusedBeforeAnyIssueIsLookedUp()
    {
        var h = await NewAsync();
        h.Caller.Key = AProgram();

        var result = await h.Issues.BulkEdit(Bulk(["AER-99"], priority: "nonsense"), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task AKeyBulkEditingNoLevelField_StillWorks()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        h.Caller.Key = AProgram();

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], dueAt: "2030-01-01"), default));

        Assert.Equal(["AER-1"], result.Changed);
    }

    [Fact]
    public async Task ARequestNamingOnlyALevelField_IsNotEmpty()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], humanWork: "agent"), default));

        Assert.Equal(["AER-1"], result.Changed);
    }

    [Fact]
    public async Task APersonWhoApprovesOneProjectButNotTheOther_SetsPreapprovedOnOneAndIsRefusedOnTheOther()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "ours");
        await h.CreateAsync("story", "theirs", projectId: h.OtherProjectId);
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Approver);
        h.Actors.Me = ada;

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "OPS-1"], preApproval: "preapproved"), default));

        Assert.Equal(["AER-1"], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("OPS-1", failure.Key);
        Assert.Equal("only an owner or approver of OPS may set pre-approval - it is the approve press given in advance", failure.Reason);
        Assert.Equal(PreApprovalLevels.PreApprovedName, Value(await h.Issues.GetIssue("AER-1", default)).PreApprovalOwn);
        Assert.Equal(PreApprovalLevels.InheritName, Value(await h.Issues.GetIssue("OPS-1", default)).PreApprovalOwn);
        Assert.DoesNotContain(await h.EventsAsync("OPS-1"), e => e.Kind == EfHatchIssueEvent.PreApprovalChanged);
    }

    [Fact]
    public async Task AMovingBulkEdit_AsksThePreApprovalGateOfTheTargetProject()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "one");
        await h.CreateAsync("story", "two");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Approver, h.OtherProjectId);
        h.Actors.Me = ada;

        // Ada approves only the project the issue is moving into, so the move succeeds.
        var into = Value(await h.Issues.BulkEdit(
            Bulk(["AER-1"], projectId: h.OtherProjectId, preApproval: "preapproved"), default));

        Assert.Single(into.Rekeyed);
        Assert.Empty(into.Failures);
        var moved = Value(await h.Issues.GetIssue(into.Rekeyed[0].To, default));
        Assert.Equal(PreApprovalLevels.PreApprovedName, moved.PreApprovalOwn);
    }

    [Fact]
    public async Task AMovingBulkEdit_RefusesWhereTheApproverOnlyApprovesTheSourceProject()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "one");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(ada.Id, ProjectMemberRole.Approver);
        h.Actors.Me = ada;

        var result = Value(await h.Issues.BulkEdit(
            Bulk(["AER-1"], projectId: h.OtherProjectId, preApproval: "preapproved"), default));

        var failure = Assert.Single(result.Failures);
        Assert.Equal("only an owner or approver of OPS may set pre-approval - it is the approve press given in advance", failure.Reason);
        Assert.Empty(result.Rekeyed);
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-1", default)).Key);
    }

    [Fact]
    public void NoPatchRequest_CarriesALevelField()
    {
        Assert.DoesNotContain(
            typeof(IssuePatchRequest).GetProperties(),
            p => p.Name is "Priority" or "PreApproval" or "HumanWork");
    }

    [Fact]
    public async Task ANonMember_Is403NamingTheProjectMovingIntoAProtectedColumn()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        h.Actors.Me = h.Actors.AddPerson("Ada");

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Approved, null, null), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("only an owner or approver of AER may move work into \"approved\"", obj.Value);
    }

    [Fact]
    public async Task AKey_Is403WithTheProgramSentenceRegardlessOfMembership()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, ProjectMemberRole.Owner);
        h.Actors.Me = owner;
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Approved, null, null), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("moving work into a protected column is an owner's or approver's call, not an agent's", obj.Value);
    }

    [Fact]
    public async Task ALocalOperatorWhereTheWallIsOff_MayMoveIntoAProtectedColumn()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var ada = new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada");
        h.Actors.Live.Add(ada);
        await h.MemberAsync(ada.Id, ProjectMemberRole.Owner);
        h.Caller.Local = ada;
        h.Actors.Me = ada;

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Approved, null, null), default);

        Assert.Equal(h.Approved, Value(result).StatusId);
    }

    [Fact]
    public async Task AMoveIntoAMergeColumnWithNoPullRequestUrl_Is400AndSucceedsOnceOneIsSet()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, ProjectMemberRole.Owner);
        h.Actors.Me = owner;

        var refused = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Merges, null, null), default);

        Assert.Contains("merges the pull request, and this issue has none recorded", Reason(refused.Result));

        await h.Issues.PatchIssue("AER-1", Patch(pullRequestUrl: "https://example.com/owner/repo/pull/1"), default);
        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Merges, null, null), default);

        Assert.Equal(h.Merges, Value(result).StatusId);
    }

    [Fact]
    public async Task ASameColumnReorderInsideAProtectedColumn_NeedsNoMembership()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "top");
        await h.CreateAsync("story", "middle");
        await h.CreateAsync("story", "bottom");
        await h.SeedStatusAsync("AER-1", h.Approved);
        await h.SeedStatusAsync("AER-2", h.Approved);
        await h.SeedStatusAsync("AER-3", h.Approved);

        var result = await h.Issues.MoveIssue("AER-2", new IssueMoveRequest(h.Approved, "AER-1", "AER-3"), default);

        Assert.Equal(h.Approved, Value(result).StatusId);
    }

    [Fact]
    public async Task AMoveOutOfAProtectedColumn_NeedsNoMembership()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.SeedStatusAsync("AER-1", h.Approved);

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    [Fact]
    public async Task ABulkEditMixingAnApprovableKeyWithOneThatIsNot_Is200SplittingChangedAndFailures()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "the other", projectId: h.OtherProjectId);
        var owner = h.Actors.AddPerson("Ada");
        await h.MemberAsync(owner.Id, ProjectMemberRole.Owner, h.ProjectId);
        h.Actors.Me = owner;

        var result = await h.Issues.BulkEdit(Bulk(["AER-1", "OPS-1"], statusId: h.Approved), default);

        var value = Value(result);
        Assert.Equal(["AER-1"], value.Changed);
        var failure = Assert.Single(value.Failures);
        Assert.Equal("OPS-1", failure.Key);
        Assert.Equal("only an owner or approver of OPS may move work into \"approved\"", failure.Reason);
    }

    // ---- Check claims ----

    [Fact]
    public async Task AKey_Is409WhenTheLiveClaimsPlaybookIsCheck()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        var playbookId = await h.AddPlaybookAsync(isCheck: true);
        await h.ClaimAsync("AER-1", playbookId: playbookId);
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Contains("a session judges here, it does not move the ticket", Reason(result.Result));
    }

    [Fact]
    public async Task APerson_IsNotRefused_UnderTheSameCheckClaim()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        var playbookId = await h.AddPlaybookAsync(isCheck: true);
        await h.ClaimAsync("AER-1", playbookId: playbookId);

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    [Fact]
    public async Task AKey_SucceedsUnaffected_WithNoClaim()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    [Fact]
    public async Task AKey_SucceedsUnaffected_UnderANonCheckPlaybook()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        var playbookId = await h.AddPlaybookAsync(isCheck: false);
        await h.ClaimAsync("AER-1", playbookId: playbookId);
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    [Fact]
    public async Task AKey_SucceedsUnaffected_UnderAClaimWithNoPlaybook()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        await h.ClaimAsync("AER-1");
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Equal(h.Done, Value(result).StatusId);
    }

    [Fact]
    public async Task AKeysSameColumnReorder_Is409WhenTheLiveClaimsPlaybookIsCheck()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "top");
        await h.CreateAsync("task", "middle");
        await h.CreateAsync("task", "bottom");
        await h.SeedStatusAsync("AER-1", h.Todo);
        await h.SeedStatusAsync("AER-2", h.Todo);
        await h.SeedStatusAsync("AER-3", h.Todo);
        var playbookId = await h.AddPlaybookAsync(isCheck: true);
        await h.ClaimAsync("AER-2", playbookId: playbookId);
        h.Caller.Key = AProgram();

        var result = await h.Issues.MoveIssue("AER-2", new IssueMoveRequest(h.Todo, "AER-1", "AER-3"), default);

        Assert.Contains("a session judges here, it does not move the ticket", Reason(result.Result));
    }

    // ---- Deleting ----

    /// <summary>
    /// Deleting an epic outdents its stories rather than taking them off the
    /// board with it.
    /// </summary>
    [Fact]
    public async Task DeletingAParent_OutdentsItsChildren()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");

        await h.Issues.DeleteIssue("AER-1", default);

        var orphan = Value(await h.Issues.GetIssue("AER-2", default));
        Assert.Null(orphan.ParentKey);
    }

    [Fact]
    public async Task DeletingAnIssue_TakesItsCommentsAndEventsWithIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Thread.AddComment("AER-1", new CommentCreateRequest("a word"), default);

        await h.Issues.DeleteIssue("AER-1", default);

        Assert.Empty(await h.Db.Comments.ToListAsync());
        Assert.Empty(await h.Db.IssueEvents.ToListAsync());
    }

    // ---- Comments ----

    [Fact]
    public async Task ACommentIsRecordedAndLeavesAnEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Thread.AddComment("AER-1", new CommentCreateRequest("  looked at this  "), default);

        var comments = Value(await h.Thread.GetComments("AER-1", default));
        Assert.Equal("looked at this", Assert.Single(comments).Body);
        Assert.Equal("Nathan", comments[0].Author);
        Assert.Contains(EfHatchIssueEvent.Commented, (await h.EventsAsync("AER-1")).Select(e => e.Kind));
    }

    [Fact]
    public async Task AnEmptyComment_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest("   "), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task CommentsAndEventsOnAnUnknownIssue_Are404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Thread.GetComments("AER-9", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Thread.GetEvents("AER-9", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Thread.AddComment("AER-9", new CommentCreateRequest("hi"), default)).Result);
    }

    // ---- Questions ----

    /* A question is the one comment that something acts on: it stops the issue
       being dispatched (WorkController) and it puts a badge on the card. So
       these pin the two things that would quietly break that - what counts as
       an answer, and what counts as still open. */

    [Fact]
    public async Task AQuestion_IsAskedAndLeavesItsOwnEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var asked = Created(await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("per-node or global?", "question"), default));

        Assert.Equal(EfHatchComment.Question, asked.Kind);
        Assert.Null(asked.AnswersId);

        // Its own kind, not "commented": the trail is asked when somebody wants
        // to know when this stopped moving and why.
        Assert.Contains(EfHatchIssueEvent.Asked, (await h.EventsAsync("AER-1")).Select(e => e.Kind));
    }

    [Fact]
    public async Task AQuestion_ReadsHoldFromEveryReader_AndANoteReadsNull()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "per-node or global?");
        Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest("just a note"), default));

        Assert.Equal("hold", Assert.Single(Value(await h.Questions.GetQuestions(open: true, default))).Level);
        Assert.Equal("hold", Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default))).Level);

        var thread = Value(await h.Thread.GetComments("AER-1", default));
        Assert.Equal("hold", thread.Single(c => c.Kind == EfHatchComment.Question).Level);
        Assert.Null(thread.Single(c => c.Kind == EfHatchComment.Note).Level);
    }

    [Fact]
    public async Task AQuestionWithALevelInTheColumn_ReadsItFromEveryReader()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");

        var row = await h.Db.Comments.SingleAsync(c => c.Id == asked.Id);
        row.Level = QuestionLevels.BuildName;
        await h.Db.SaveChangesAsync();

        Assert.Equal("build", Assert.Single(Value(await h.Questions.GetQuestions(open: true, default))).Level);
        Assert.Equal("build", Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default))).Level);
        Assert.Equal("build", Value(await h.Thread.GetComments("AER-1", default)).Single().Level);
    }

    [Fact]
    public async Task ACommentCarryingALevel_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("per-node or global?", EfHatchComment.Question, Level: "merge"), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("set by a person", Assert.IsType<string>(refused.Value));
        Assert.Empty(h.Db.Comments);
    }

    [Fact]
    public async Task AskingAQuestion_ReturnsItAtHold()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        Assert.Equal("hold", (await h.AskAsync("AER-1", "per-node or global?")).Level);
    }

    /// <summary>Puts a ticket in a column straight on its row - what a move accepts is another test's business.</summary>
    private static async Task SetStatusAsync(Harness h, string key, int statusId)
    {
        IssueKey.TryParse(key, out var projectKey, out var number);
        var row = await h.Db.Issues.Include(i => i.Project).SingleAsync(i => i.Project!.Key == projectKey && i.Number == number);
        row.StatusId = statusId;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AskingOnAStory_NamesItsOpenTasks_InKeyOrder()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "first", parentKey: "AER-1");
        await h.CreateAsync("task", "second", parentKey: "AER-1");

        var asked = await h.AskAsync("AER-1", "per-node or global?");

        Assert.Equal(["AER-2", "AER-3"], asked.AlsoHolds);
    }

    [Fact]
    public async Task AskingOnAnEpic_NamesItsStoriesAndTheirTasks()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the epic");
        await h.CreateAsync("story", "a story", parentKey: "AER-1");
        await h.CreateAsync("task", "a task", parentKey: "AER-2");

        Assert.Equal(["AER-2", "AER-3"], (await h.AskAsync("AER-1", "which way?")).AlsoHolds);
    }

    [Fact]
    public async Task AskingOnAStory_LeavesOutDoneDeferredAndWaitingTickets()
    {
        var h = await NewAsync();
        var deferred = new EfHatchStatus { Name = "later", SortOrder = 50, IsDeferred = true };
        h.Db.Statuses.Add(deferred);
        await h.Db.SaveChangesAsync();

        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "open", parentKey: "AER-1");
        await h.CreateAsync("task", "done", parentKey: "AER-1");
        await h.CreateAsync("task", "deferred", parentKey: "AER-1");
        await h.CreateAsync("task", "waits on it, beneath nothing");
        await SetStatusAsync(h, "AER-3", h.Done);
        await SetStatusAsync(h, "AER-4", deferred.Id);
        h.Db.Dependencies.Add(new EfHatchIssueDependency { IssueId = (await h.Db.Issues.SingleAsync(i => i.Number == 5)).Id, DependsOnId = (await h.Db.Issues.SingleAsync(i => i.Number == 1)).Id, CreatedBy = "test", CreatedAt = Now });
        await h.Db.SaveChangesAsync();

        Assert.Equal(["AER-2"], (await h.AskAsync("AER-1", "which?")).AlsoHolds);
    }

    [Fact]
    public async Task AskingOnATicketWithNothingOpenBeneath_CarriesNoList()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "done", parentKey: "AER-1");
        await SetStatusAsync(h, "AER-2", h.Done);

        Assert.Null((await h.AskAsync("AER-1", "which?")).AlsoHolds);
    }

    [Fact]
    public async Task AskingOnAnAmbition_NamesOnlyWhatIsFlaggedDangerous_OrSitsUnderIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the ambition");
        await h.CreateAsync("epic", "plain", parentKey: "AER-1");
        await h.CreateAsync("story", "plain too", parentKey: "AER-2");
        await h.CreateAsync("epic", "risky", parentKey: "AER-1");
        await h.CreateAsync("story", "under the risky one", parentKey: "AER-4");
        (await h.Db.Issues.SingleAsync(i => i.Number == 4)).Dangerous = "load test";
        await h.Db.SaveChangesAsync();

        Assert.Equal(["AER-4", "AER-5"], (await h.AskAsync("AER-1", "which?")).AlsoHolds);
    }

    [Fact]
    public async Task AskingOnAnAmbitionWithNothingDangerous_CarriesNoList()
    {
        var h = await NewAsync();
        await h.CreateAsync("ambition", "the ambition");
        await h.CreateAsync("epic", "plain", parentKey: "AER-1");

        Assert.Null((await h.AskAsync("AER-1", "which?")).AlsoHolds);
    }

    [Fact]
    public async Task APlainComment_AndAnAnswer_CarryNoList()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "open", parentKey: "AER-1");
        var asked = await h.AskAsync("AER-1", "which?");

        var note = Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest("a note"), default));
        var answer = await h.AnswerAsync("AER-1", asked.Id, "this one");

        Assert.Null(note.AlsoHolds);
        Assert.Null(answer.AlsoHolds);
    }

    [Fact]
    public async Task AskingAsACallerWhoSeesOneProject_NeitherNamesNorCountsATicketInAnother()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("task", "visible", parentKey: "AER-1");
        await h.CreateAsync("task", "in another project", projectId: h.OtherProjectId);
        (await h.Db.Issues.SingleAsync(i => i.Project!.Key == "OPS" && i.Number == 1)).ParentId = (await h.Db.Issues.SingleAsync(i => i.Number == 1 && i.ProjectId == h.ProjectId)).Id;
        await h.Db.SaveChangesAsync();

        await using var scoped = ScopeSeed.Request(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(h.DbName).Options, ScopeSeed.Only(h.ProjectId));
        var thread = new IssueThreadController(scoped, h.Caller, h.Time);

        var asked = Created(await thread.AddComment("AER-1", new CommentCreateRequest("which?", EfHatchComment.Question), default));

        Assert.Equal(["AER-2"], asked.AlsoHolds);
    }

    [Fact]
    public async Task AnAnswer_ClosesTheQuestionItNames()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");

        Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));

        await h.AnswerAsync("AER-1", asked.Id, "per-node");

        Assert.Empty(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));

        var all = Value(await h.Questions.GetIssueQuestions("AER-1", open: false, default));
        Assert.Equal("per-node", Assert.Single(Assert.Single(all).Answers).Body);
    }

    [Fact]
    public async Task AnsweringTwice_LeavesBothAnswersAndTheQuestionClosed()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "which disk?");

        await h.AnswerAsync("AER-1", asked.Id, "the bulk one");
        await h.AnswerAsync("AER-1", asked.Id, "on reflection, the reserved one");

        // The link points from the answer to the question, so a second answer
        // is a refinement rather than an edit - and the first stays where it
        // was said.
        Assert.Empty(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));

        var answers = Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: false, default))).Answers;
        Assert.Equal(["the bulk one", "on reflection, the reserved one"], answers.Select(a => a.Body));
    }

    [Fact]
    public async Task AnAnswerWithNoQuestion_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest("yes", "answer"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AnAnswerToACommentThatIsNotAQuestion_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var note = Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest("sha abc123"), default));

        var result = await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("yes", "answer", note.Id), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AnAnswerToAQuestionOnAnotherIssue_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "the other thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");

        // A cross-issue link would put the answer on a thread nobody reading
        // the question can see, and would leave AER-1 blocked forever.
        var result = await h.Thread.AddComment(
            "AER-2", new CommentCreateRequest("per-node", "answer", asked.Id), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));
    }

    [Fact]
    public async Task ANoteThatNamesAQuestion_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");

        // Sent by a client that has misunderstood something. Dropping the half
        // it got wrong is how it stays misunderstood.
        var result = await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("thinking about it", null, asked.Id), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AKindNobodyDefined_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest("hm", "musing"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task ACommentWithNoKind_IsStillJustAComment()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.Thread.AddComment("AER-1", new CommentCreateRequest("sha abc123"), default);

        // The whole thread predating questions has to keep reading as notes,
        // and so does every client that has never heard of a kind.
        var comment = Assert.Single(Value(await h.Thread.GetComments("AER-1", default)));
        Assert.Equal(EfHatchComment.Note, comment.Kind);
        Assert.Empty(Value(await h.Questions.GetQuestions(open: true, default)));
    }

    [Fact]
    public async Task AMessage_IsAcceptedAndLeavesAMessagedEvent()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var sent = Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest("stop, use the other table", "message"), default));

        Assert.Equal(EfHatchComment.Message, sent.Kind);
        Assert.Null(sent.DeliveredAt);
        Assert.Null(sent.DeliveredTo);

        var kinds = (await h.EventsAsync("AER-1")).Select(e => e.Kind).ToList();
        Assert.Contains(EfHatchIssueEvent.Messaged, kinds);
        Assert.DoesNotContain(EfHatchIssueEvent.Commented, kinds);
    }

    [Fact]
    public async Task AMessage_CannotNameAQuestionOrOfferOptions()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");

        var naming = await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("hm", "message", asked.Id), default);
        var offering = await h.Thread.AddComment(
            "AER-1",
            new CommentCreateRequest("hm", "message", null, [new QuestionOptionDto("a", null, false), new QuestionOptionDto("b", null, false)]),
            default);

        Assert.IsType<BadRequestObjectResult>(naming.Result);
        Assert.IsType<BadRequestObjectResult>(offering.Result);
    }

    [Fact]
    public async Task ANote_CarriesNoDeliveryState()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.Thread.AddComment("AER-1", new CommentCreateRequest("sha abc123"), default);

        var note = Assert.Single(Value(await h.Thread.GetComments("AER-1", default)));

        Assert.Null(note.DeliveredAt);
        Assert.Null(note.DeliveredTo);
    }

    [Fact]
    public async Task TheHouseWideList_IsEveryOpenQuestionOldestFirst()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "the other thing");

        var first = await h.AskAsync("AER-1", "asked first");
        await h.AskAsync("AER-2", "asked second");
        await h.AskAsync("AER-1", "asked third");
        await h.AnswerAsync("AER-1", first.Id, "settled");

        var open = Value(await h.Questions.GetQuestions(open: true, default));

        // Oldest first is answering order: the question that has waited longest
        // is holding something up longest.
        Assert.Equal(["asked second", "asked third"], open.Select(q => q.Body));
        Assert.Equal(["AER-2", "AER-1"], open.Select(q => q.IssueKey));
    }

    [Fact]
    public async Task AQuestionOnADoneIssue_IsLeftOutOfTheOpenListAndMarkedObviatedInTheRecord()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still relevant?");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Empty(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));

        var all = Value(await h.Questions.GetIssueQuestions("AER-1", open: false, default));
        Assert.True(Assert.Single(all).Obviated);
    }

    [Fact]
    public async Task AQuestionOnADoneIssue_IsLeftOutOfTheHouseWideOpenList()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still relevant?");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        Assert.Empty(Value(await h.Questions.GetQuestions(open: true, default)));
    }

    [Fact]
    public async Task AQuestionOnAnOrdinaryIssue_IsNotObviated()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still open");

        Assert.False(Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default))).Obviated);
        Assert.False(Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: false, default))).Obviated);
        Assert.False(Assert.Single(Value(await h.Questions.GetQuestions(open: true, default))).Obviated);
        Assert.False(Assert.Single(Value(await h.Questions.GetQuestions(open: false, default))).Obviated);
    }

    [Fact]
    public async Task AQuestionOnADeferredIssue_IsObviated()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still open");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Todo, null, null), default);
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        Assert.Empty(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));
        Assert.True(Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: false, default))).Obviated);
        Assert.Empty(Value(await h.Questions.GetQuestions(open: true, default)));
        Assert.True(Assert.Single(Value(await h.Questions.GetQuestions(open: false, default))).Obviated);
    }

    [Fact]
    public async Task TheBoard_CountsWhatEachCardIsWaitingOn()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.CreateAsync("story", "the quiet one");

        var answered = await h.AskAsync("AER-1", "already settled");
        await h.AnswerAsync("AER-1", answered.Id, "yes");
        await h.AskAsync("AER-1", "still open");
        await h.AskAsync("AER-1", "also open");

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(2, board.Issues.Single(i => i.Key == "AER-1").OpenQuestions);
        Assert.Equal(0, board.Issues.Single(i => i.Key == "AER-2").OpenQuestions);
    }

    [Fact]
    public async Task TheBoard_StopsCountingAQuestionOnceTheCardIsInATerminalColumn()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still open");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Done, null, null), default);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(0, board.Issues.Single(i => i.Key == "AER-1").OpenQuestions);
    }

    [Fact]
    public async Task TheBoard_StopsCountingAQuestionOnACardInADeferredColumn_AndCountsItAgainOnceMovedBack()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        await h.AskAsync("AER-1", "still open");
        await h.Issues.MoveIssue("AER-1", new IssueMoveRequest(h.Todo, null, null), default);
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(0, board.Issues.Single(i => i.Key == "AER-1").OpenQuestions);

        row.IsDeferred = false;
        await h.Db.SaveChangesAsync();

        board = Value(await h.Board.GetBoard(default));

        Assert.Equal(1, board.Issues.Single(i => i.Key == "AER-1").OpenQuestions);
    }

    // ---- Options on a question ----

    /* Options are what turn a question from a paragraph into something the
       operator presses. Every rule pinned here is about the menu arriving
       readable - a question nobody can act on strands the ticket that carries
       it, and the dispatch stays refused until somebody does. */

    [Fact]
    public async Task AQuestionCarriesTheAnswersItOffers()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var asked = Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "How should the epic meter weight its children?",
            EfHatchComment.Question,
            Options:
            [
                new QuestionOptionDto("Child-weighted", "Each story is 1/n of its epic whatever its size", Recommended: true),
                new QuestionOptionDto("Leaf-weighted", "Every task counts equally, so the bar tracks work remaining"),
            ]), default));

        Assert.NotNull(asked.Options);
        Assert.Equal(["Child-weighted", "Leaf-weighted"], asked.Options.Select(o => o.Label));
        Assert.True(asked.Options[0].Recommended);
        Assert.False(asked.Options[1].Recommended);

        // And they survive the round trip through jsonb, which is the half that
        // a hand-rolled serializer would get wrong.
        var question = Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));
        Assert.Equal("Each story is 1/n of its epic whatever its size", question.Options![0].Detail);
    }

    [Fact]
    public async Task AQuestionAskedInProse_OffersNothingRatherThanAnEmptyMenu()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        await h.AskAsync("AER-1", "What should this be called?");

        // Null, not []. "Asked in prose" and "offered a menu with nothing on
        // it" are different things, and only the first one ever happens.
        var question = Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));
        Assert.Null(question.Options);
    }

    [Fact]
    public async Task AnswersAndNotes_MayNotOfferOptions()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "which way?");

        var option = new QuestionOptionDto[] { new("this way"), new("that way") };

        Assert.IsType<BadRequestObjectResult>(
            (await h.Thread.AddComment("AER-1", new CommentCreateRequest("a note", Options: option), default)).Result);

        Assert.IsType<BadRequestObjectResult>(
            (await h.Thread.AddComment("AER-1", new CommentCreateRequest(
                "this way", EfHatchComment.Answer, asked.Id, option), default)).Result);
    }

    [Theory]
    [InlineData(1, "not a question")]
    [InlineData(QuestionOptionDto.MaxPerQuestion + 1, "at most")]
    public async Task AMenuOfTheWrongSize_IsRefused(int count, string because)
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var options = Enumerable.Range(1, count).Select(n => new QuestionOptionDto($"option {n}")).ToList();

        var result = await h.Thread.AddComment(
            "AER-1", new CommentCreateRequest("which?", EfHatchComment.Question, Options: options), default);

        Assert.Contains(because, Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString());
    }

    [Fact]
    public async Task TwoOptionsWithTheSameLabel_AreRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        // Case-insensitively the same, because the label becomes the answer's
        // own body - two that differ only by case leave a thread nobody can
        // read back to find out which was taken.
        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "which?", EfHatchComment.Question,
            Options: [new QuestionOptionDto("Per-node"), new QuestionOptionDto("per-node")]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task TwoRecommendations_AreRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "which?", EfHatchComment.Question,
            Options:
            [
                new QuestionOptionDto("this way", Recommended: true),
                new QuestionOptionDto("that way", Recommended: true),
            ]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AnOptionWithNoLabel_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "which?", EfHatchComment.Question,
            Options: [new QuestionOptionDto("   "), new QuestionOptionDto("that way")]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AnOptionLabelLongEnoughToBeAParagraph_IsRefused()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        // A label is pressed and read back; the reasoning belongs in the detail
        // beside it, which is allowed to run long.
        var result = await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "which?", EfHatchComment.Question,
            Options:
            [
                new QuestionOptionDto(new string('x', QuestionOptionDto.MaxLabelLength + 1)),
                new QuestionOptionDto("that way"),
            ]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task OptionsAreStoredTrimmed()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");

        var asked = Created(await h.Thread.AddComment("AER-1", new CommentCreateRequest(
            "which?", EfHatchComment.Question,
            Options:
            [
                new QuestionOptionDto("  Per-node  ", "  one budget a node  "),
                new QuestionOptionDto("Global", "   "),
            ]), default));

        Assert.Equal("Per-node", asked.Options![0].Label);
        Assert.Equal("one budget a node", asked.Options[0].Detail);

        // Whitespace is not a detail. Blank comes back absent, so the UI has one
        // thing to test rather than two.
        Assert.Null(asked.Options[1].Detail);
    }

    [Fact]
    public async Task AnOptionsColumnThatWillNotParse_ReadsAsAskedInProse()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "which?");

        // Hand-edited, or written by a shape this build does not know. The
        // question is still a question and is still answerable in the box; only
        // the menu is gone. Throwing here would strand the ticket instead.
        var row = await h.Db.Comments.SingleAsync(c => c.Id == asked.Id);
        row.Options = "{ this is not a list";
        await h.Db.SaveChangesAsync();

        var question = Assert.Single(Value(await h.Questions.GetIssueQuestions("AER-1", open: true, default)));
        Assert.Null(question.Options);
        Assert.Equal("which?", question.Body);
    }

    [Fact]
    public async Task DeletingAnIssue_TakesItsQuestionsAndAnswersWithIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the thing");
        var asked = await h.AskAsync("AER-1", "per-node or global?");
        await h.AnswerAsync("AER-1", asked.Id, "per-node");

        // The answer points at the question, so this is the delete that a
        // RESTRICT on that link would have refused - see the CommentQuestions
        // migration.
        await h.Issues.DeleteIssue("AER-1", default);

        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task QuestionsOnAnUnknownIssue_Are404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Questions.GetIssueQuestions("AER-9", open: true, default)).Result);
    }

    // ---- Validation ----

    [Theory]
    [InlineData("", "story", "needs a title")]
    [InlineData("   ", "story", "needs a title")]
    [InlineData("fine", "chore", "one of ambition, epic")]
    [InlineData("fine", "", "one of ambition, epic")]
    public async Task AMalformedIssue_IsRefusedWithAReason(string title, string type, string expected)
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(new IssueCreateRequest(h.ProjectId, type, title, null, null, null, null), default);

        Assert.Contains(expected, Reason(result.Result));
    }

    // The request is read from JSON, as the route reads it, so a member left out and a null one are both held.
    [Theory]
    [InlineData("""{ "projectId": 0, "title": "a thing" }""")]
    [InlineData("""{ "projectId": 0, "type": null, "title": "a thing" }""")]
    public async Task AFilingWithNoType_IsAWorkTicket(string json)
    {
        var h = await NewAsync();
        var request = JsonSerializer.Deserialize<IssueCreateRequest>(json, JsonSerializerOptions.Web)!;

        var result = await h.Issues.CreateIssue(request with { ProjectId = h.ProjectId }, default);

        var filed = Assert.IsType<IssueDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
        Assert.Equal("work", filed.Type);
    }

    [Fact]
    public async Task AnIssueInAProjectThatDoesNotExist_IsA404()
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(new IssueCreateRequest(9999, "task", "orphan", null, null, null, null), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- The board ----

    [Fact]
    public async Task TheBoard_ReturnsEveryColumnInOrderAndEveryCardInTheHouse()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");
        await h.CreateAsync("task", "ops work", projectId: h.OtherProjectId);
        await h.Issues.MoveIssue("AER-2", new IssueMoveRequest(h.Done, null, null), default);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(["inbox", "todo", "approved", "merges", "done"], board.Statuses.Select(s => s.Name));
        Assert.Equal(["AER-1", "OPS-1", "AER-2"], board.Issues.Select(i => i.Key));
        Assert.Equal("AER-1", board.Issues.Single(i => i.Key == "AER-2").ParentKey);
        Assert.Equal("OPS", board.Issues.Single(i => i.Key == "OPS-1").ProjectKey);
    }

    /// <summary>
    /// Including the ones nobody can work on yet. The browser folds those away
    /// and the server does not - a client that does not know about the fold has
    /// to be able to tell an empty board from a filtered one.
    /// </summary>
    [Fact]
    public async Task TheBoard_CarriesBothDatesAndHidesNothing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "not yet", readyAt: "2027-08-15", dueAt: "2027-09-01");
        await h.CreateAsync("task", "right now");

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(["AER-1", "AER-2"], board.Issues.Select(i => i.Key));
        var waiting = board.Issues.Single(i => i.Key == "AER-1");
        Assert.Equal("2027-08-15", waiting.ReadyAt);
        Assert.Equal("2027-09-01", waiting.DueAt);
        Assert.Null(board.Issues.Single(i => i.Key == "AER-2").ReadyAt);
    }

    /// <summary>
    /// The assignee, on the two reads a client actually draws from - and the
    /// one thing that has to be true of both: an id that no longer resolves is
    /// nobody, in the same breath and without a 500.
    /// </summary>
    [Fact]
    public async Task AnAssignee_RidesTheIssueAndTheCard()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        await h.CreateAsync("task", "hers");
        await h.AssignAsync("AER-1", ada.Id);

        var issue = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal("person", issue.Assignee!.Kind);
        Assert.Equal(ada.Id, issue.Assignee.Id);
        Assert.Equal("Ada", issue.Assignee.Name);

        var card = Value(await h.Board.GetBoard(default)).Issues.Single(i => i.Key == "AER-1");
        Assert.Equal(ada.Id, card.Assignee!.Id);
    }

    [Fact]
    public async Task AnIssueNobodyOwns_SaysSoAsNull()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "nobody's");

        // Null is the only way "nobody" is said - there is no empty-object form
        // for a client to have to know about.
        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).Assignee);
        Assert.Null(Value(await h.Board.GetBoard(default)).Issues.Single().Assignee);
    }

    [Fact]
    public async Task AnAssigneeWhoIsGone_ReadsAsNobodyRatherThanThrowing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "was somebody's");

        // The column holds an id the directory does not know: a deleted person,
        // or a key that has since been revoked. Nothing swept it and nothing
        // needs to.
        await h.AssignAsync("AER-1", Guid.NewGuid());

        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).Assignee);
        Assert.Null(Value(await h.Board.GetBoard(default)).Issues.Single().Assignee);
    }

    // ---- Delete guards ----

    [Fact]
    public async Task AProjectWithIssuesInIt_CannotBeDeleted()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        var result = await h.Projects.DeleteProject(h.ProjectId, default);

        Assert.Contains("still has 1 issue", Reason(result));
    }

    [Fact]
    public async Task AnEmptyProject_CanBeDeleted()
    {
        var h = await NewAsync();

        Assert.IsType<NoContentResult>(await h.Projects.DeleteProject(h.OtherProjectId, default));
    }

    [Fact]
    public async Task AColumnWithCardsInIt_CannotBeDeleted()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        var result = await h.Statuses.DeleteStatus(h.Inbox, default);

        Assert.Contains("still holds 1 issue", Reason(result));
    }

    [Fact]
    public async Task AnEmptyColumn_CanBeDeleted()
    {
        var h = await NewAsync();

        Assert.IsType<NoContentResult>(await h.Statuses.DeleteStatus(h.Done, default));
    }

    /// <summary>
    /// A board with no columns has nowhere to put a new issue, and no page that
    /// can put a column back. The last one stays.
    /// </summary>
    [Fact]
    public async Task TheLastColumn_CannotBeDeleted()
    {
        var h = await NewAsync();
        await h.Statuses.DeleteStatus(h.Done, default);
        await h.Statuses.DeleteStatus(h.Todo, default);
        await h.Statuses.DeleteStatus(h.Approved, default);
        await h.Statuses.DeleteStatus(h.Merges, default);

        var result = await h.Statuses.DeleteStatus(h.Inbox, default);

        Assert.Contains("at least one column", Reason(result));
    }

    /// <summary>
    /// An empty column a playbook still names is refused with a 409, at either
    /// end of the playbook. The foreign key would refuse it too, but as a 500 -
    /// and the in-memory store these tests use cannot see foreign keys at all.
    /// </summary>
    [Fact]
    public async Task AColumnAPlaybookNames_CannotBeDeleted()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(isCheck: false);

        Assert.Contains("still has 1 playbook naming it", Reason(await h.Statuses.DeleteStatus(h.Todo, default)));
        Assert.Contains("still has 1 playbook naming it", Reason(await h.Statuses.DeleteStatus(h.Done, default)));
    }

    [Fact]
    public async Task AProjectsAutoHealColumn_CannotBeDeleted()
    {
        var h = await NewAsync();
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.AutoHealBugStatusId = h.Approved;
        await h.Db.SaveChangesAsync();

        var result = await h.Statuses.DeleteStatus(h.Approved, default);

        Assert.Contains("is where AER files auto-heal bugs", Reason(result));
    }

    /// <summary>
    /// A verdict keeps the column its check ran in after the issue has moved on,
    /// so a column can be empty of issues and still be pointed at by one.
    /// </summary>
    [Fact]
    public async Task AColumnAVerdictWasRecordedIn_CannotBeDeleted()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        var issue = await h.Db.Issues.SingleAsync();
        var playbookId = await h.AddPlaybookAsync(isCheck: true);
        h.Db.Verdicts.Add(new EfHatchVerdict
        {
            IssueId = issue.Id,
            PlaybookId = playbookId,
            StatusId = h.Merges,
            Verdict = "pass",
            Author = "hatch-agent",
            ClaimToken = Guid.NewGuid(),
            CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var result = await h.Statuses.DeleteStatus(h.Merges, default);

        Assert.Contains("still has 1 verdict recorded against it", Reason(result));
    }

    /// <summary>
    /// The issue read through its own route says which branch is checked: the
    /// recorded pull request's, not the one its contribution came in on.
    /// </summary>
    [Fact]
    public async Task AMergesColumnIssueWhosePullRequestWasReplaced_NamesTheRecordedBranchInItsMergeWork()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the work");
        var issue = await h.Db.Issues.SingleAsync();
        issue.StatusId = h.Merges;
        issue.PullRequestUrl = "https://example.com/o/r/pull/2";
        issue.PullRequestHeadBranch = "feature/recorded";
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/1", HeadBranch = "contrib/theirs",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        h.Db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = issue.ProjectId, Remote = "https://example.com/o/r", Canonical = RemoteIdentity.Canonical("https://example.com/o/r").Canonical!,
            SortOrder = 0, CreatedAt = Now,
        });
        h.Db.MergeChecks.Add(new EfHatchMergeCheck
        {
            IssueId = issue.Id, Remote = "https://example.com/o/r", Canonical = RemoteIdentity.Canonical("https://example.com/o/r").Canonical!, Trunk = "main",
            TrunkSha = new string('a', 40), Verdict = MergeVerdicts.None, CheckedAt = Now,
            Runner = "host:/checkout", CheckedBy = "runner",
        });
        await h.Db.SaveChangesAsync();

        var read = Value(await h.Issues.GetIssue("AER-1", default));

        Assert.Contains("`feature/recorded`", read.MergeWork?.Sentence);
        Assert.DoesNotContain("contrib/theirs", read.MergeWork?.Sentence);
    }

    // ---- Projects and statuses ----

    [Theory]
    [InlineData("A")]
    [InlineData("TOOLONGKEY")]
    [InlineData("1AB")]
    public async Task AMalformedProjectKey_IsRefused(string key)
    {
        var h = await NewAsync();

        var result = await h.Projects.CreateProject(new ProjectCreateRequest(key, "Something"), default);

        Assert.Contains("two to six letters or digits", Reason(result.Result));
    }

    /// <summary>
    /// A key typed in lower case is a key typed in lower case, not a mistake.
    /// It is upper-cased on the way in - the same normalization
    /// <see cref="IssueKey.TryParse"/> does on the way back out.
    /// </summary>
    [Fact]
    public async Task AKeyTypedInLowerCase_IsShoutedRatherThanRefused()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("hat", "Hatch"), default));

        Assert.Equal("HAT", created.Key);
    }

    [Fact]
    public async Task ADuplicateProjectKey_Is409()
    {
        var h = await NewAsync();

        var result = await h.Projects.CreateProject(new ProjectCreateRequest("aer", "Again"), default);

        Assert.Contains("already taken", Reason(result.Result));
    }

    [Fact]
    public async Task RenamingAProject_LeavesItsKeyAlone()
    {
        var h = await NewAsync();

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest("The House"), default));

        Assert.Equal("The House", patched.Name);
        Assert.Equal("AER", patched.Key);
    }

    // ---- Rekeying ----

    /// <summary>
    /// The point of the whole feature, and the thing that would make it not
    /// worth having if it were false: a rekeyed project keeps its tree. Every
    /// story stays under its epic and every task under its story, because
    /// parentage is a foreign key and the key is only a prefix.
    /// </summary>
    [Fact]
    public async Task RekeyingAProject_KeepsEveryParentAndChildHookedUp()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");
        await h.CreateAsync("task", "first checkbox", parentKey: "AER-2");

        await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "HAT"), default);

        Assert.Equal("HAT-1", Value(await h.Issues.GetIssue("HAT-2", default)).ParentKey);
        Assert.Equal("HAT-2", Value(await h.Issues.GetIssue("HAT-3", default)).ParentKey);
        Assert.Equal(["HAT-2"], Value(await h.Issues.GetIssue("HAT-1", default)).ChildKeys);
    }

    /// <summary>
    /// The cost, stated as a test so nobody is surprised by it: the old key
    /// names nothing afterwards. Text that spelled it out - a commit message, a
    /// chat log - is pointing at a dead link, and that is the trade the operator
    /// is shown before the speed bump lets them through.
    /// </summary>
    [Fact]
    public async Task AfterARekey_TheOldKeyIsA404()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "HAT"), default);

        Assert.IsType<NotFoundResult>((await h.Issues.GetIssue("AER-1", default)).Result);
        Assert.Equal("the thing", Value(await h.Issues.GetIssue("HAT-1", default)).Title);
    }

    /// <summary>
    /// Numbers are the project's, not the key's. A rekey must not hand HAT-1 to
    /// a second issue while AER-1 is still sitting there wearing it.
    /// </summary>
    [Fact]
    public async Task ARekey_DoesNotResetTheNumbering()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "first");
        await h.CreateAsync("task", "second");

        await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "HAT"), default);
        var next = await h.CreateAsync("task", "third");

        Assert.Equal("HAT-3", next.Key);
    }

    [Fact]
    public async Task ARekeyToATakenKey_Is409()
    {
        var h = await NewAsync();

        var result = await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "OPS"), default);

        Assert.Contains("already taken", Reason(result.Result));
        Assert.Equal("AER", Value(await h.Projects.GetProjects(default)).First(p => p.Id == h.ProjectId).Key);
    }

    /// <summary>A project is not in conflict with itself - re-sending its own key is a no-op, not a 409.</summary>
    [Fact]
    public async Task ARekeyToTheKeyItAlreadyHas_IsFine()
    {
        var h = await NewAsync();

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "aer"), default));

        Assert.Equal("AER", patched.Key);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("TOOLONGKEY")]
    [InlineData("1AB")]
    [InlineData("A-B")]
    public async Task AMalformedNewKey_IsRefused(string key)
    {
        var h = await NewAsync();

        var result = await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, key), default);

        Assert.Contains("two to six letters or digits", Reason(result.Result));
    }

    [Fact]
    public async Task ARekey_ShoutsALowerCaseKeyRatherThanRefusingIt()
    {
        var h = await NewAsync();

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "hat"), default));

        Assert.Equal("HAT", patched.Key);
    }

    /// <summary>
    /// Null is no opinion here too. A request that only rekeys must not have to
    /// re-send a name, and must not blank the one already there.
    /// </summary>
    [Fact]
    public async Task ARekeyThatMentionsNoName_LeavesTheNameAlone()
    {
        var h = await NewAsync();

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, "HAT"), default));

        Assert.Equal("Hatch", patched.Name);
    }

    [Fact]
    public async Task ARenameToNothing_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest("   "), default);

        Assert.Contains("needs a name", Reason(result.Result));
    }

    [Fact]
    public async Task ANewColumn_GoesOnTheRight()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.Equal(["inbox", "todo", "approved", "merges", "done", "review"], Value(await h.Statuses.GetStatuses(default)).Select(s => s.Name));
        Assert.False(created.IsTerminal);
        Assert.False(created.IsDeferred);
    }

    // ---- Deferred columns ----
    //
    // The second flag a column can carry, and the one the board reads as "do
    // not draw this". Independent of the first: the two answer different
    // questions - "this shipped" and "stop counting this" - and a board may
    // have several of either.

    [Fact]
    public async Task AColumnMayBeDeferredFromTheStart()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(
            new StatusCreateRequest("shelved", null, null, null, true), default));

        Assert.True(created.IsDeferred);
        Assert.False(created.IsTerminal);
    }

    [Fact]
    public async Task DeferredIsTickedAndUntickedLikeTheDoneBox()
    {
        var h = await NewAsync();

        Assert.True(Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest(null, null, null, null, true), default)).IsDeferred);
        Assert.False(Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest(null, null, null, null, false), default)).IsDeferred);
    }

    /// <summary>
    /// Null is "leave it alone" here as everywhere, so renaming a shelf does
    /// not quietly put it back on the board.
    /// </summary>
    [Fact]
    public async Task PatchingSomethingElse_LeavesDeferredWhereItWas()
    {
        var h = await NewAsync();
        await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest(null, null, null, null, true), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("later", null, null), default));

        Assert.Equal("later", patched.Name);
        Assert.True(patched.IsDeferred);
    }

    /// <summary>
    /// StatusPatchRequest carries no IsWip - a key that could reach the flag
    /// through the ordinarily key-writable status route could put its own
    /// column in the WIP section. Deserialized with the same defaults the web
    /// client and the server share, the field has nowhere to land.
    /// </summary>
    [Fact]
    public async Task PatchingIsWipThroughTheKeyWritableRoute_LeavesTheFlagAlone()
    {
        var h = await NewAsync();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<StatusPatchRequest>("""{"isWip": true}""", options)!;

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, request, default));

        Assert.False(patched.IsWip);
    }

    /// <summary>
    /// More than one shelf is allowed, and they are ordinary columns in every
    /// other way - the board is simply not where they are drawn.
    /// </summary>
    [Fact]
    public async Task AnyNumberOfColumnsMayBeDeferred()
    {
        var h = await NewAsync();
        await h.Statuses.CreateStatus(new StatusCreateRequest("shelved", null, null, null, true), default);
        await h.Statuses.CreateStatus(new StatusCreateRequest("someday", null, null, null, true), default);

        Assert.Equal(
            ["shelved", "someday"],
            Value(await h.Statuses.GetStatuses(default)).Where(s => s.IsDeferred).Select(s => s.Name));
    }

    // ---- Express skips ----
    //
    // The night train's column flag: which columns carry an express issue
    // across with no session. Set only through its own route - PutExpressSkips
    // - and untouched by the two ordinary routes, the same split IsDeferred
    // draws against PatchStatus except that neither CreateStatus nor
    // PatchStatus can set this one at all.

    [Fact]
    public async Task ANewColumn_StartsUnticked()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.False(created.ExpressSkips);
    }

    [Fact]
    public async Task PutExpressSkips_TicksAndUnticksIt()
    {
        var h = await NewAsync();

        var ticked = Value(await h.Statuses.PutExpressSkips(h.Todo, new ExpressSkipsRequest(true), default));
        Assert.True(ticked.ExpressSkips);

        var unticked = Value(await h.Statuses.PutExpressSkips(h.Todo, new ExpressSkipsRequest(false), default));
        Assert.False(unticked.ExpressSkips);
    }

    [Fact]
    public async Task APatchOfOtherFields_LeavesExpressSkipsAlone()
    {
        var h = await NewAsync();
        await h.Statuses.PutExpressSkips(h.Todo, new ExpressSkipsRequest(true), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("later", null, null), default));

        Assert.Equal("later", patched.Name);
        Assert.True(patched.ExpressSkips);
    }

    // ---- Parent pulls ----
    //
    // The pull half of the same kind of flag: whether a child standing here is
    // carried on to the next column with no session while its parent stands in
    // the implementation column. Set only through its own route -
    // PutParentPulls - and untouched by the two ordinary routes, the same
    // split ExpressSkips draws.

    [Fact]
    public async Task ANewColumn_StartsWithParentPullsUnticked()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.False(created.ParentPulls);
    }

    [Fact]
    public async Task PutParentPulls_TicksAndUnticksIt()
    {
        var h = await NewAsync();

        var ticked = Value(await h.Statuses.PutParentPulls(h.Todo, new ParentPullsRequest(true), default));
        Assert.True(ticked.ParentPulls);

        var unticked = Value(await h.Statuses.PutParentPulls(h.Todo, new ParentPullsRequest(false), default));
        Assert.False(unticked.ParentPulls);
    }

    [Fact]
    public async Task APatchOfOtherFields_LeavesParentPullsAlone()
    {
        var h = await NewAsync();
        await h.Statuses.PutParentPulls(h.Todo, new ParentPullsRequest(true), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("later", null, null), default));

        Assert.Equal("later", patched.Name);
        Assert.True(patched.ParentPulls);
    }

    // ---- Agent files ----
    //
    // The column an issue filed by a program is born in. Set only through its
    // own route - PutAgentFiles - and untouched by the two ordinary routes,
    // the same split ParentPulls draws. Unlike ExpressSkips and ParentPulls,
    // at most one column ever holds it, and it refuses a deferred or a
    // terminal column outright.

    [Fact]
    public async Task ANewColumn_StartsWithAgentFilesUnticked()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.False(created.AgentFiles);
    }

    [Fact]
    public async Task PutAgentFiles_TicksAndUnticksIt()
    {
        var h = await NewAsync();

        var ticked = Value(await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default));
        Assert.True(ticked.AgentFiles);

        var unticked = Value(await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(false), default));
        Assert.False(unticked.AgentFiles);
    }

    [Fact]
    public async Task APatchOfOtherFields_LeavesAgentFilesAlone()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("later", null, null), default));

        Assert.Equal("later", patched.Name);
        Assert.True(patched.AgentFiles);
    }

    [Fact]
    public async Task TickingASecondColumn_MovesTheTickRatherThanAddingOne()
    {
        var h = await NewAsync();
        await h.Statuses.PutAgentFiles(h.Todo, new AgentFilesRequest(true), default);

        var ticked = Value(await h.Statuses.PutAgentFiles(h.Inbox, new AgentFilesRequest(true), default));

        Assert.True(ticked.AgentFiles);
        var statuses = Value(await h.Statuses.GetStatuses(default));
        Assert.Single(statuses, s => s.AgentFiles);
        Assert.False(statuses.Single(s => s.Id == h.Todo).AgentFiles);
    }

    [Fact]
    public async Task TickingATerminalColumn_Is400AndWritesNothing()
    {
        var h = await NewAsync();

        var result = await h.Statuses.PutAgentFiles(h.Done, new AgentFilesRequest(true), default);

        Assert.Contains("\"done\" is a done column", Reason(result.Result));
        Assert.DoesNotContain(Value(await h.Statuses.GetStatuses(default)), s => s.AgentFiles);
    }

    [Fact]
    public async Task TickingADeferredColumn_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Inbox);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var result = await h.Statuses.PutAgentFiles(h.Inbox, new AgentFilesRequest(true), default);

        Assert.Contains("\"inbox\" is deferred", Reason(result.Result));
        Assert.DoesNotContain(Value(await h.Statuses.GetStatuses(default)), s => s.AgentFiles);
    }

    // ---- Implementation column ----
    //
    // The column where code gets written. Set only through its own route -
    // PutImplementation - and untouched by the two ordinary routes, the same
    // split AgentFiles draws. At most one column ever holds it, it refuses a
    // deferred or a terminal column outright, and an untick is always
    // accepted, including on a column that became deferred after the tick.

    [Fact]
    public async Task ANewColumn_StartsWithImplementationUnticked()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.False(created.IsImplementation);
    }

    [Fact]
    public async Task PutImplementation_TicksAndUnticksIt()
    {
        var h = await NewAsync();

        var ticked = Value(await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(true), default));
        Assert.True(ticked.IsImplementation);

        var unticked = Value(await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(false), default));
        Assert.False(unticked.IsImplementation);
    }

    [Fact]
    public async Task APatchOfOtherFields_LeavesImplementationAlone()
    {
        var h = await NewAsync();
        await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(true), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("later", null, null), default));

        Assert.Equal("later", patched.Name);
        Assert.True(patched.IsImplementation);
    }

    [Fact]
    public async Task TickingASecondImplementationColumn_MovesTheTick()
    {
        var h = await NewAsync();
        await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(true), default);

        var ticked = Value(await h.Statuses.PutImplementation(h.Inbox, new ImplementationRequest(true), default));

        Assert.True(ticked.IsImplementation);
        var statuses = Value(await h.Statuses.GetStatuses(default));
        Assert.Single(statuses, s => s.IsImplementation);
        Assert.False(statuses.Single(s => s.Id == h.Todo).IsImplementation);
    }

    [Fact]
    public async Task TickingATerminalColumnImplementation_Is400AndWritesNothing()
    {
        var h = await NewAsync();

        var result = await h.Statuses.PutImplementation(h.Done, new ImplementationRequest(true), default);

        Assert.Contains("\"done\" is a done column", Reason(result.Result));
        Assert.DoesNotContain(Value(await h.Statuses.GetStatuses(default)), s => s.IsImplementation);
    }

    [Fact]
    public async Task TickingADeferredColumnImplementation_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Inbox);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var result = await h.Statuses.PutImplementation(h.Inbox, new ImplementationRequest(true), default);

        Assert.Contains("\"inbox\" is deferred", Reason(result.Result));
        Assert.DoesNotContain(Value(await h.Statuses.GetStatuses(default)), s => s.IsImplementation);
    }

    [Fact]
    public async Task UntickingAColumnDeferredSinceItWasTicked_IsAccepted()
    {
        var h = await NewAsync();
        await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(true), default);
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var unticked = Value(await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(false), default));

        Assert.False(unticked.IsImplementation);
    }

    [Fact]
    public async Task TheBoard_CarriesTheImplementationTick()
    {
        var h = await NewAsync();
        await h.Statuses.PutImplementation(h.Todo, new ImplementationRequest(true), default);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(h.Todo, Assert.Single(board.Statuses, s => s.IsImplementation).Id);
    }

    [Fact]
    public async Task ReorderingAColumn_MovesIt()
    {
        var h = await NewAsync();

        await h.Statuses.PatchStatus(h.Done, new StatusPatchRequest(null, 5, null), default);

        Assert.Equal(["done", "inbox", "todo", "approved", "merges"], Value(await h.Statuses.GetStatuses(default)).Select(s => s.Name));
    }

    [Fact]
    public async Task ADuplicateColumnName_Is409()
    {
        var h = await NewAsync();

        var result = await h.Statuses.CreateStatus(new StatusCreateRequest("todo", null, null), default);

        Assert.Contains("already a \"todo\" column", Reason(result.Result));
    }

    // ---- Column colours ----

    [Fact]
    public async Task AColumnWithNothingSaidAboutItsColour_WearsTheDefault()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null), default));

        Assert.Equal(EfHatchStatus.DefaultColor, created.Color);
    }

    /// <summary>
    /// One stored shape, lower case, so two spellings of one colour compare
    /// equal - see <see cref="EfHatchStatus.NormalizeColor"/>.
    /// </summary>
    [Fact]
    public async Task AColourIsStoredInOneCase()
    {
        var h = await NewAsync();

        var created = Created(await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null, "#AB12EF"), default));

        Assert.Equal("#ab12ef", created.Color);
    }

    [Fact]
    public async Task RecolouringAColumn_KeepsEverythingElseAboutIt()
    {
        var h = await NewAsync();

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest(null, null, null, "#2a78d6"), default));

        Assert.Equal("#2a78d6", patched.Color);
        Assert.Equal("todo", patched.Name);
        Assert.Equal(20, patched.SortOrder);
    }

    [Fact]
    public async Task RenamingAColumn_DoesNotTakeItsColourOff()
    {
        var h = await NewAsync();
        await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest(null, null, null, "#2a78d6"), default);

        var patched = Value(await h.Statuses.PatchStatus(h.Todo, new StatusPatchRequest("next up", null, null), default));

        Assert.Equal("#2a78d6", patched.Color);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#ab1")]
    [InlineData("6b7280")]
    [InlineData("#gggggg")]
    [InlineData("rgb(1,2,3)")]
    public async Task AColourThatIsNotAHexValue_IsRefusedWithAReason(string color)
    {
        var h = await NewAsync();

        var result = await h.Statuses.CreateStatus(new StatusCreateRequest("review", null, null, color), default);

        Assert.Contains("hex value", Reason(result.Result));
    }

    /// <summary>
    /// The board draws the colour, so the board has to carry it - the columns
    /// come from one request and there is no second call to look one up.
    /// </summary>
    [Fact]
    public async Task TheBoard_CarriesEachColumnsColour()
    {
        var h = await NewAsync();
        await h.Statuses.PatchStatus(h.Done, new StatusPatchRequest(null, null, null, "#008300"), default);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("#008300", board.Statuses.Single(s => s.Id == h.Done).Color);
    }

    // ---- Searching ----

    [Fact]
    public async Task ASearchWithNoFilters_IsTheWholeBoard()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a thing");

        Assert.Equal(["AER-1", "AER-2"], await h.SearchAsync());
    }

    [Fact]
    public async Task ASearchByType_ReturnsOnlyThatType()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("bug", "the leak");

        Assert.Equal(["AER-2"], await h.SearchAsync(type: "bug"));
    }

    [Fact]
    public async Task ASearchByStatus_ReturnsOnlyThatColumn()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "still filed");
        await h.CreateAsync("task", "started");
        await h.Issues.PatchIssue("AER-2", Patch(statusId: h.Todo), default);

        Assert.Equal(["AER-2"], await h.SearchAsync(statusId: h.Todo));
    }

    [Fact]
    public async Task ASearchByParent_ReturnsItsChildrenAndNotItsGrandchildren()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");
        await h.CreateAsync("task", "a checkbox", parentKey: "AER-2");

        Assert.Equal(["AER-2"], await h.SearchAsync(parentKey: "AER-1"));
    }

    /// <summary>
    /// The empty string is the one filter that cannot be written any other way:
    /// "no parent at all", which is how the orphans get found. It reads the same
    /// as it does on a patch body, where empty clears the parent.
    /// </summary>
    [Fact]
    public async Task ASearchForNoParent_FindsTheOrphans()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");

        Assert.Equal(["AER-1"], await h.SearchAsync(parentKey: ""));
    }

    /// <summary>
    /// The reason the ancestor filter exists: everything under an epic, at every
    /// level, in one request - and not the epic itself, because "under AER-1" is
    /// a question about what hangs beneath it.
    /// </summary>
    [Fact]
    public async Task ASearchByAncestor_ReachesEveryLevelBelowItAndNotTheAncestor()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");
        await h.CreateAsync("task", "a checkbox", parentKey: "AER-2");
        await h.CreateAsync("task", "another checkbox", parentKey: "AER-2");
        await h.CreateAsync("task", "unrelated");

        Assert.Equal(["AER-2", "AER-3", "AER-4"], await h.SearchAsync(ancestorKey: "AER-1"));
    }

    [Fact]
    public async Task ASearchByAncestorOfALeaf_FindsNothingRatherThanFailing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "on its own");

        Assert.Empty(await h.SearchAsync(ancestorKey: "AER-1"));
    }

    [Fact]
    public async Task ATextSearch_MatchesPartOfATitleInAnyCase()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "Renew the certificate");
        await h.CreateAsync("task", "Feed the cat");

        Assert.Equal(["AER-1"], await h.SearchAsync(text: "CERTIF"));
    }

    /// <summary>
    /// A key pasted into a search box is a lookup. The key is computed rather
    /// than stored, so nothing about a substring match on a title would ever
    /// find it.
    /// </summary>
    [Fact]
    public async Task ATextSearchForAKey_FindsThatIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "nothing alike");
        await h.CreateAsync("task", "nor this");

        Assert.Equal(["AER-2"], await h.SearchAsync(text: "aer-2"));
    }

    [Fact]
    public async Task FiltersCombine()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("story", "phase 0", parentKey: "AER-1");
        await h.CreateAsync("bug", "phase 0 leaks", parentKey: "AER-1");

        Assert.Equal(["AER-3"], await h.SearchAsync(ancestorKey: "AER-1", type: "bug"));
    }

    [Fact]
    public async Task ASearchByProject_StaysInIt()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "house work");
        await h.CreateAsync("task", "ops work", projectId: h.OtherProjectId);

        Assert.Equal(["OPS-1"], await h.SearchAsync(projectId: [h.OtherProjectId]));
    }

    [Fact]
    public async Task ASearchByTwoProjectIds_AnswersEitherProjects()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "house work");
        await h.CreateAsync("task", "ops work", projectId: h.OtherProjectId);

        Assert.Equal(
            ["AER-1", "OPS-1"],
            (await h.SearchAsync(projectId: [h.ProjectId, h.OtherProjectId])).OrderBy(k => k));
    }

    [Fact]
    public async Task ASearchByARepeatedProjectId_CountsOnce_SameAsOnce()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "house work");

        Assert.Equal(["AER-1"], await h.SearchAsync(projectId: [h.ProjectId, h.ProjectId]));
    }

    [Fact]
    public async Task ASearchByAnUnknownProjectIdMixedWithAKnownOne_AnswersTheKnownOnesRatherThanRefusing()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "house work");

        Assert.Equal(["AER-1"], await h.SearchAsync(projectId: [h.ProjectId, 999_999]));
    }

    [Fact]
    public async Task ASearchByAnUnknownProjectIdAlone_AnswersNoHitsRatherThanARefusal()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "house work");

        Assert.Empty(await h.SearchAsync(projectId: [999_999]));
    }

    [Fact]
    public async Task ASearchForATypeThatIsNotOne_IsRefusedWithAReason()
    {
        var h = await NewAsync();

        var result = await h.Issues.SearchIssues(null, "epicc", null, null, null, null, null, default);

        Assert.Contains("epic, reflection, brainstorm, screening, shaping, work, story, task, bug", Reason(result.Result));
    }

    [Fact]
    public async Task ASearchUnderAnIssueThatDoesNotExist_SaysSo()
    {
        var h = await NewAsync();

        var result = await h.Issues.SearchIssues(null, null, null, null, "AER-99", null, null, default);

        Assert.Contains("there is no AER-99", Reason(result.Result));
    }

    // ---- Editing in bulk ----

    [Fact]
    public async Task ABulkEdit_MovesEveryIssueItNames()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "untouched");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], statusId: h.Todo), default));

        Assert.Equal(["AER-1", "AER-2"], result.Changed);
        Assert.Equal(["AER-1", "AER-2"], await h.SearchAsync(statusId: h.Todo));
        Assert.Equal(h.Inbox, Value(await h.Issues.GetIssue("AER-3", default)).StatusId);
    }

    /// <summary>
    /// Nothing is saved until the batch finishes, so every issue in it would be
    /// told the same "bottom of the column" if the ranks were asked for one at a
    /// time. Ties are survivable and are still not what was meant - the order
    /// the list was in is the order the column should end up in.
    /// </summary>
    [Fact]
    public async Task ABulkMoveIntoOneColumn_LandsThemInOrderRatherThanOnTopOfEachOther()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "three");

        await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2", "AER-3"], statusId: h.Todo), default);

        var ranks = new List<long>();
        foreach (var key in new[] { "AER-1", "AER-2", "AER-3" })
            ranks.Add(Value(await h.Issues.GetIssue(key, default)).Rank);

        Assert.Equal(ranks.Count, ranks.Distinct().Count());
        Assert.Equal(ranks.OrderBy(r => r), ranks);
    }

    [Fact]
    public async Task ABulkEdit_TouchesOnlyTheFieldsItNames()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "renew the cert", dueAt: "2027-09-01");

        await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: h.Todo), default);

        var issue = Value(await h.Issues.GetIssue("AER-1", default));
        Assert.Equal("renew the cert", issue.Title);
        Assert.Equal("2027-09-01", issue.DueAt);
        Assert.Equal("task", issue.Type);
    }

    [Fact]
    public async Task ABulkEdit_WritesOneEventPerChangedFieldPerIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");

        await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], statusId: h.Todo, dueAt: "2027-09-01"), default);

        foreach (var key in new[] { "AER-1", "AER-2" })
        {
            var kinds = (await h.EventsAsync(key)).Select(e => e.Kind).ToList();
            Assert.Equal([EfHatchIssueEvent.DueChanged, EfHatchIssueEvent.StatusChanged, EfHatchIssueEvent.Created], kinds);
        }
    }

    /// <summary>
    /// Running the same bulk edit twice is not two edits. An issue already
    /// holding every named value comes back unchanged and writes nothing, which
    /// is what keeps a trail readable after somebody presses Apply twice.
    /// </summary>
    [Fact]
    public async Task ABulkEditAppliedTwice_IsOneEdit()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: h.Todo), default);

        var again = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: h.Todo), default));

        Assert.Empty(again.Changed);
        Assert.Equal(["AER-1"], again.Unchanged);
        Assert.Equal(2, (await h.EventsAsync("AER-1")).Count);
    }

    [Fact]
    public async Task ABulkEditWithAnEmptyDate_ClearsItEverywhere()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one", dueAt: "2027-09-01");
        await h.CreateAsync("task", "two", dueAt: "2027-10-01");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], dueAt: ""), default));

        Assert.Equal(["AER-1", "AER-2"], result.Changed);
        Assert.Null(Value(await h.Issues.GetIssue("AER-1", default)).DueAt);
        Assert.Null(Value(await h.Issues.GetIssue("AER-2", default)).DueAt);
    }

    [Fact]
    public async Task ABulkEditNamingAnIssueThatIsNotThere_ReportsItAndDoesTheRest()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-99"], statusId: h.Todo), default));

        Assert.Equal(["AER-1"], result.Changed);
        Assert.Equal("AER-99", result.Failures.Single().Key);
        Assert.Contains("there is no AER-99", result.Failures.Single().Reason);
    }

    /// <summary>
    /// The property the whole bulk path is built around, and the reason
    /// <c>StageEditAsync</c> looks everything up before it writes anything: one
    /// issue's refusal must leave that issue exactly as it was, while the batch
    /// around it goes through. A mutation staged before the refusal would be
    /// saved by the batch's own SaveChanges.
    /// </summary>
    [Fact]
    public async Task AnIssueThatRefusesTheEdit_IsLeftCompletelyUntouched()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "phase 0");
        await h.CreateAsync("task", "a checkbox");
        await h.CreateAsync("epic", "the plan");

        // A task hangs under a story and an epic does not, so the third issue
        // refuses the parent while the second takes it.
        var result = Value(await h.Issues.BulkEdit(
            Bulk(["AER-2", "AER-3"], statusId: h.Todo, parentKey: "AER-1"), default));

        Assert.Equal(["AER-2"], result.Changed);
        Assert.Equal("AER-3", result.Failures.Single().Key);

        var refused = Value(await h.Issues.GetIssue("AER-3", default));
        Assert.Equal(h.Inbox, refused.StatusId);
        Assert.Null(refused.ParentKey);
        Assert.Single(await h.EventsAsync("AER-3"));
    }

    [Fact]
    public async Task ABulkEdit_CanHangATaskUnderAnEpic()
    {
        var h = await NewAsync();
        await h.CreateAsync("epic", "the plan");
        await h.CreateAsync("task", "a checkbox");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-2"], parentKey: "AER-1"), default));

        Assert.Equal(["AER-2"], result.Changed);
        Assert.Empty(result.Failures);
        Assert.Equal("AER-1", Value(await h.Issues.GetIssue("AER-2", default)).ParentKey);
    }

    [Fact]
    public async Task ABulkEditNamingNoIssues_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Issues.BulkEdit(Bulk([], statusId: h.Todo), default);

        Assert.Contains("name at least one issue", Reason(result.Result));
    }

    [Fact]
    public async Task ABulkEditThatChangesNothing_IsRefusedRatherThanRunAgainstEveryIssue()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = await h.Issues.BulkEdit(Bulk(["AER-1"]), default);

        Assert.Contains("has to change something", Reason(result.Result));
    }

    /// <summary>
    /// Something wrong with the edit itself is the whole request's problem, not
    /// a hundred identical failures - and nothing is written before it is found.
    /// </summary>
    [Theory]
    [InlineData("epicc", null, null)]
    [InlineData(null, "whenever", null)]
    [InlineData(null, null, "soon")]
    public async Task ABulkEditThatIsNotAnEdit_RefusesTheWholeRequest(string? type, string? readyAt, string? dueAt)
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = await h.Issues.BulkEdit(
            new IssueBulkEditRequest(["AER-1"], type, null, null, readyAt, dueAt), default);

        Assert.Contains("400", Reason(result.Result));
        Assert.Single(await h.EventsAsync("AER-1"));
    }

    [Fact]
    public async Task ABulkEditToAColumnThatIsNotThere_RefusesTheWholeRequest()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], statusId: 9999), default));

        Assert.Contains("there is no column 9999", result.Failures.Single().Reason);
        Assert.Empty(result.Changed);
    }

    /// <summary>A client that named one issue twice meant it once - that is not a failure to report.</summary>
    [Fact]
    public async Task ABulkEditNamingTheSameIssueTwice_CountsItOnce()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "aer-1"], statusId: h.Todo), default));

        Assert.Equal(["AER-1"], result.Changed);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public async Task ABulkEditNamingMoreIssuesThanAnyoneMeantTo_IsRefused()
    {
        var h = await NewAsync();
        var keys = Enumerable.Range(1, 501).Select(n => $"AER-{n}").ToList();

        var result = await h.Issues.BulkEdit(Bulk(keys, statusId: h.Todo), default);

        Assert.Contains("at most 500", Reason(result.Result));
    }

    // ---- Moving between projects, in bulk ----

    [Fact]
    public async Task ABulkMove_ReKeysTheLeafAndTheOldKey404s()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-1"], result.Changed);
        Assert.IsType<NotFoundResult>((await h.Issues.GetIssue("AER-1", default)).Result);

        var events = await h.EventsAsync("OPS-1");
        var projectChanged = Assert.Single(events.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));
        var payload = projectChanged.Payload!.Value;
        Assert.Equal("AER-1", payload.GetProperty("from").GetString());
        Assert.Equal("OPS-1", payload.GetProperty("to").GetString());
        Assert.Equal(0, payload.GetProperty("descendants").GetInt32());
    }

    [Fact]
    public async Task ABulkEditNamingOnlyAProject_IsAcceptedRatherThanRefusedAsEmpty()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-1"], result.Changed);
    }

    [Fact]
    public async Task ABulkMoveWithAClaimedIssueAmongFreeOnes_FailsOnlyTheClaimedOne()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "three");
        await h.ClaimAsync("AER-2");

        var result = Value(await h.Issues.BulkEdit(
            Bulk(["AER-1", "AER-2", "AER-3"], projectId: h.OtherProjectId), default));

        Assert.Equal("AER-2", result.Failures.Single().Key);
        Assert.Equal(["OPS-1", "OPS-2"], result.Changed);
    }

    [Fact]
    public async Task ABulkMoveRunAgainNamingTheNowDeadOldKey_ReportsItAsNotThere()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");
        await h.Issues.BulkEdit(Bulk(["AER-1"], projectId: h.OtherProjectId), default);

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], projectId: h.OtherProjectId), default));

        Assert.Equal("AER-1", result.Failures.Single().Key);
        Assert.Contains("there is no AER-1", result.Failures.Single().Reason);
    }

    [Fact]
    public async Task ABulkKeyOrKeylessRunnerMovingAProject_Is403AndWritesNothingForAny()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "three");
        h.Caller.Key = AProgram();

        var result = await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2", "AER-3"], projectId: h.OtherProjectId), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("moving an issue to another project is a person's call, not an agent's", obj.Value);
        Assert.Single(await h.EventsAsync("AER-1"));
        Assert.Single(await h.EventsAsync("AER-2"));
        Assert.Single(await h.EventsAsync("AER-3"));
    }

    [Fact]
    public async Task ABulkUnknownTargetProject_Is400ForTheWholeRequestAndWritesNothingForAny()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "three");

        var result = await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2", "AER-3"], projectId: 99999), default);

        Assert.Contains("99999", Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString());
        Assert.Single(await h.EventsAsync("AER-1"));
        Assert.Single(await h.EventsAsync("AER-2"));
        Assert.Single(await h.EventsAsync("AER-3"));
    }

    [Fact]
    public async Task ABulkMoveNamingATaskBeforeItsOwnStory_DoesNotDoubleMoveTheTask()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "the task", parentKey: "AER-1");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-2", "AER-1"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-1"], result.Changed);
        Assert.Equal(["OPS-2"], result.Unchanged);

        var task = Value(await h.Issues.GetIssue("OPS-2", default));
        Assert.Equal("OPS-1", task.ParentKey);

        var taskEvents = await h.EventsAsync("OPS-2");
        Assert.Single(taskEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));

        Assert.Equal(2, result.Rekeyed.Count);
        Assert.Contains(result.Rekeyed, r => r.From == "AER-1" && r.To == "OPS-1");
        Assert.Contains(result.Rekeyed, r => r.From == "AER-2" && r.To == "OPS-2");
    }

    [Fact]
    public async Task ABulkMoveNamingAStoryBeforeItsOwnTask_AlsoDoesNotDoubleMoveTheTask()
    {
        var h = await NewAsync();
        await h.CreateAsync("story", "the story");
        await h.CreateAsync("task", "the task", parentKey: "AER-1");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1", "AER-2"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-1"], result.Changed);
        Assert.Equal(["OPS-2"], result.Unchanged);

        var task = Value(await h.Issues.GetIssue("OPS-2", default));
        Assert.Equal("OPS-1", task.ParentKey);

        var taskEvents = await h.EventsAsync("OPS-2");
        Assert.Single(taskEvents.Where(e => e.Kind == EfHatchIssueEvent.ProjectChanged));

        Assert.Equal(2, result.Rekeyed.Count);
        Assert.Contains(result.Rekeyed, r => r.From == "AER-1" && r.To == "OPS-1");
        Assert.Contains(result.Rekeyed, r => r.From == "AER-2" && r.To == "OPS-2");
    }

    [Fact]
    public async Task ABulkMoveOfIndependentLeaves_ReportsChangedInTheRequestsOwnOrder()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "one");
        await h.CreateAsync("task", "two");
        await h.CreateAsync("task", "three");

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-3", "AER-1", "AER-2"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-1", "OPS-2", "OPS-3"], result.Changed);
        Assert.Equal(
            [("AER-3", "OPS-1"), ("AER-1", "OPS-2"), ("AER-2", "OPS-3")],
            result.Rekeyed.Select(r => (r.From, r.To)));
    }

    /// <summary>
    /// A second context creating an issue in the target project between a
    /// bulk move's read and its write - the same race
    /// <see cref="AMoveRacingANewIssueInTheTarget_StillMintsADistinctNumber"/>
    /// already survives for a single <c>PATCH</c>, now exercised against
    /// <c>BulkEdit</c>'s own retry.
    /// </summary>
    [Fact]
    public async Task ABulkMoveRacingANewIssueInTheTarget_StillMintsADistinctNumber()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "the thing");

        // Read through the harness's own context first, so its tracked copy
        // of the target project's NextIssueNumber is stale once the second
        // context below advances the real row underneath it.
        await h.Db.Projects.FirstAsync(p => p.Id == h.OtherProjectId);

        await using var racing = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(h.DbName).Options);
        var racingProject = await racing.Projects.FirstAsync(p => p.Id == h.OtherProjectId);
        racing.Issues.Add(new EfHatchIssue
        {
            ProjectId = racingProject.Id,
            Number = racingProject.NextIssueNumber,
            Type = "task",
            Title = "raced in first",
            StatusId = h.Inbox,
            Rank = 1000,
            CreatedBy = "someone else",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        racingProject.NextIssueNumber++;
        await racing.SaveChangesAsync();

        var result = Value(await h.Issues.BulkEdit(Bulk(["AER-1"], projectId: h.OtherProjectId), default));

        Assert.Equal(["OPS-2"], result.Changed);
        Assert.Equal("raced in first", Value(await h.Issues.GetIssue("OPS-1", default)).Title);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    // ---- The claim, on every read a client draws from ----

    [Fact]
    public async Task ALiveClaim_RidesTheIssueAndTheCardAndTheSearch()
    {
        var h = await NewAsync();
        var issue = await h.CreateAsync("story", "somebody is on it");
        await h.ClaimAsync(issue.Key, "hatch", "somewhere:/checkouts/one", "running the tests");

        var read = Value(await h.Issues.GetIssue(issue.Key, default));
        Assert.NotNull(read.Claim);
        Assert.Equal("hatch", read.Claim.ClaimedBy);
        Assert.Equal("somewhere:/checkouts/one", read.Claim.Runner);
        Assert.Equal("running the tests", read.Claim.Chatter);

        // The lease rides the read, not only the take. A client is handed the
        // TTL because it is what "last heard from four minutes ago" has to be
        // judged against: four minutes into a five-minute lease is a runner
        // about to go, and four minutes into an hour is one that is fine.
        Assert.Equal(TestClaims.Ttl, read.Claim.TtlSeconds);
        Assert.Equal(TestClaims.With().StallLapseSeconds, read.Claim.StallLapseSeconds);

        // The board and the search hand out cards rather than issues, and a
        // claim a client cannot see on the screen it lives on is a claim it
        // cannot draw.
        var card = Value(await h.Board.GetBoard(default)).Issues.Single(c => c.Key == issue.Key);
        Assert.NotNull(card.Claim);
        Assert.Equal(TestClaims.Ttl, card.Claim.TtlSeconds);
        Assert.Equal(TestClaims.With().StallLapseSeconds, card.Claim.StallLapseSeconds);

        var found = Value(await h.Issues.SearchIssues(null, null, null, null, null, "somebody is on it", null, default));
        Assert.NotNull(Assert.Single(found).Claim);
    }

    /// <summary>HA-1632: the window a claim rides is its own, on the issue and on the card.</summary>
    [Fact]
    public async Task AClaimWithItsOwnWindow_CarriesThatWindowOnTheIssueAndTheCard()
    {
        var h = await NewAsync();
        var issue = await h.CreateAsync("story", "a long one");
        await h.ClaimAsync(issue.Key, quietLimitSeconds: 1500);

        Assert.Equal(1500, Value(await h.Issues.GetIssue(issue.Key, default)).Claim!.StallLapseSeconds);

        var card = Value(await h.Board.GetBoard(default)).Issues.Single(c => c.Key == issue.Key);
        Assert.Equal(1500, card.Claim!.StallLapseSeconds);
    }

    [Fact]
    public async Task AClaim_NeverCarriesItsToken()
    {
        var h = await NewAsync();
        var issue = await h.CreateAsync("story", "held");
        var token = await h.ClaimAsync(issue.Key);

        // The token is a capability, not a fact about the issue. A read that
        // carried it would let anybody holding a board read steal or refresh
        // somebody else's lease - so it is on no read anywhere, and the way to
        // test that is to look at what the whole payload serializes to.
        var payload = System.Text.Json.JsonSerializer.Serialize(Value(await h.Issues.GetIssue(issue.Key, default)));

        Assert.DoesNotContain(token.ToString(), payload);
        Assert.Contains("hatch", payload);
    }

    [Fact]
    public async Task AnExpiredClaim_RidesNothing()
    {
        var h = await NewAsync();
        var issue = await h.CreateAsync("story", "its runner died");
        await h.ClaimAsync(issue.Key);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        // Null rather than a claim with an old heartbeat: the arithmetic is the
        // server's, and no client should have to redo it.
        Assert.Null(Value(await h.Issues.GetIssue(issue.Key, default)).Claim);
        Assert.Null(Value(await h.Board.GetBoard(default)).Issues.Single(c => c.Key == issue.Key).Claim);
    }

    // ---- Stuck ----

    /// <summary>The harness's controller has no dispatch, so a case that needs one builds its own from the harness's parts.</summary>
    private static IssuesController WithDispatch(Harness h)
    {
        var claims = TestClaims.With();
        return new IssuesController(
            h.Db, new RankService(h.Db), h.Actors, claims, h.Caller, h.Time, new ProjectAccess(h.Db, h.Actors),
            dispatch: new Dispatch(h.Db, h.Actors, claims, h.Time));
    }

    private static async Task SetAsync(Harness h, string key, Action<EfHatchIssue> change)
    {
        IssueKey.TryParse(key, out var projectKey, out var number);
        var issue = await h.Db.Issues.WithKey(projectKey, number).FirstAsync();
        change(issue);
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ATaskOnHumanWorkUnderAnEpic_SaysWhyItIsStuck_AndItsSiblingSaysNothing()
    {
        var h = await NewAsync();
        var epic = await h.CreateAsync("epic", "the epic");
        var story = await h.CreateAsync("story", "the story", epic.Key);
        var by = await h.CreateAsync("task", "by hand", story.Key);
        var free = await h.CreateAsync("task", "free", story.Key);
        await SetAsync(h, by.Key, i => i.HumanWork = true);
        var issues = WithDispatch(h);

        Assert.Equal(Wip.WhyHumanWork, Value(await issues.GetIssue(by.Key, default)).Stuck);
        Assert.Null(Value(await issues.GetIssue(free.Key, default)).Stuck);
        Assert.Null(Value(await issues.GetIssue(epic.Key, default)).Stuck);
    }

    [Fact]
    public async Task ATicketInATerminalColumn_SaysNothingOfBeingStuck()
    {
        var h = await NewAsync();
        var epic = await h.CreateAsync("epic", "the epic");
        var story = await h.CreateAsync("story", "the story", epic.Key);
        var by = await h.CreateAsync("task", "by hand", story.Key);
        await SetAsync(h, by.Key, i => i.HumanWork = true);
        await h.SeedStatusAsync(by.Key, h.Done);

        Assert.Null(Value(await WithDispatch(h).GetIssue(by.Key, default)).Stuck);
    }

    [Fact]
    public async Task AReasonItsParentHasToo_IsNamedOnTheTicketItStartsOn()
    {
        var h = await NewAsync();
        var epic = await h.CreateAsync("epic", "the epic");
        var story = await h.CreateAsync("story", "the story", epic.Key);
        var by = await h.CreateAsync("task", "by hand", story.Key);
        await SetAsync(h, story.Key, i => i.HumanWork = true);
        await SetAsync(h, by.Key, i => i.HumanWork = true);
        var issues = WithDispatch(h);

        Assert.Equal(Wip.WhyHumanWork, Value(await issues.GetIssue(story.Key, default)).Stuck);
        Assert.Null(Value(await issues.GetIssue(by.Key, default)).Stuck);
    }

    [Fact]
    public async Task AStoryWithNoEpicAbove_SaysNothingOfBeingStuck()
    {
        var h = await NewAsync();
        var story = await h.CreateAsync("story", "the story");
        var by = await h.CreateAsync("task", "by hand", story.Key);
        await SetAsync(h, story.Key, i => i.HumanWork = true);
        await SetAsync(h, by.Key, i => i.HumanWork = true);
        var issues = WithDispatch(h);

        Assert.Null(Value(await issues.GetIssue(story.Key, default)).Stuck);
        Assert.Null(Value(await issues.GetIssue(by.Key, default)).Stuck);
    }

    [Fact]
    public async Task WithNoDispatchToAsk_TheStuckTicketReadsNull()
    {
        var h = await NewAsync();
        var epic = await h.CreateAsync("epic", "the epic");
        var by = await h.CreateAsync("task", "by hand", epic.Key);
        await SetAsync(h, by.Key, i => i.HumanWork = true);

        Assert.Null(Value(await h.Issues.GetIssue(by.Key, default)).Stuck);
        Assert.Equal(Wip.WhyHumanWork, Value(await WithDispatch(h).GetIssue(by.Key, default)).Stuck);
    }

    [Fact]
    public async Task TheListAndTheBoard_CarryNoStuck()
    {
        var h = await NewAsync();
        var epic = await h.CreateAsync("epic", "the epic");
        var by = await h.CreateAsync("task", "by hand", epic.Key);
        await SetAsync(h, by.Key, i => i.HumanWork = true);
        var issues = WithDispatch(h);

        Assert.NotNull(Value(await issues.GetIssue(by.Key, default)).Stuck);
        var listed = Value(await issues.SearchIssues(null, null, null, null, null, null, null, default));
        Assert.Contains(listed, c => c.Key == by.Key);
        Assert.DoesNotContain("stuck", System.Text.Json.JsonSerializer.Serialize(listed), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stuck", System.Text.Json.JsonSerializer.Serialize(Value(await h.Board.GetBoard(default))), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }

        /// <summary>The in-memory database's own name, for a test that needs a second <see cref="HatchContext"/> against the same store - see the racing-create tests under "Moving between projects".</summary>
        public required string DbName { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubCallerIdentity Caller { get; init; }

        /// <summary>Who the house knows. Empty until a test says otherwise, which reads as "nobody is assigned to anything".</summary>
        public required StubActorDirectory Actors { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required QuestionsController Questions { get; init; }
        public required BoardController Board { get; init; }
        public required ProjectsController Projects { get; init; }
        public required StatusesController Statuses { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherProjectId { get; init; }
        public required int Inbox { get; init; }
        public required int Todo { get; init; }
        public required int Done { get; init; }
        public required int Approved { get; init; }
        public required int Merges { get; init; }

        /// <summary>
        /// A lease, written straight onto the row - what the claim endpoints
        /// accept and refuse is IssueClaimTests' business, and these tests are
        /// about what a read hands out once one is there.
        /// </summary>
        public async Task<Guid> ClaimAsync(
            string key, string by = "hatch", string runner = "somewhere:/checkouts/one",
            string? chatter = null, int? playbookId = null, int? quietLimitSeconds = null)
        {
            var token = Guid.NewGuid();
            var now = Time.GetUtcNow();
            var issue = await Db.Issues.Include(i => i.Project)
                .FirstAsync(i => i.Project!.Key + "-" + i.Number == key);

            issue.ClaimToken = token;
            issue.ClaimedBy = by;
            issue.ClaimRunner = runner;
            issue.ClaimedAt = now;
            issue.ClaimHeartbeatAt = now;
            issue.ClaimChatter = chatter;
            issue.ClaimChatterAt = chatter is null ? null : now;
            issue.ClaimPlaybookId = playbookId;
            issue.ClaimQuietLimitSeconds = quietLimitSeconds;
            await Db.SaveChangesAsync();

            return token;
        }

        /// <summary>A playbook row, shaped like <c>VerdictsControllerTests.Harness.AddPlaybookAsync</c> - this <c>Harness</c> had no way to make one before this.</summary>
        public async Task<int> AddPlaybookAsync(bool isCheck)
        {
            var playbook = new EfHatchPlaybook
            {
                FromStatusId = Todo,
                ToStatusId = Done,
                Types = isCheck ? "check" : "not-check",
                Shape = EfHatchPlaybook.AnyShape,
                Prompt = "look at it",
                Model = "sonnet",
                Effort = "medium",
                IsCheck = isCheck,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Playbooks.Add(playbook);
            await Db.SaveChangesAsync();
            return playbook.Id;
        }

        /// <summary>A third project, keyed <c>LAB</c>, for a test that needs a line to cross that neither end of a move is on.</summary>
        public async Task<int> ThirdProjectAsync()
        {
            var lab = new EfHatchProject { Key = "LAB", Name = "Laboratory", CreatedAt = Now };
            Db.Projects.Add(lab);
            await Db.SaveChangesAsync();
            return lab.Id;
        }

        /// <summary>A capability of the ambition named by <paramref name="key"/>, with no verdict yet.</summary>
        public async Task<long> AddCapabilityAsync(string key, int position = 0)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var ambition = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            var capability = new EfHatchCapability
            {
                IssueId = ambition.Id,
                Position = position,
                Statement = $"capability {position}",
                HowToTell = "look",
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Capabilities.Add(capability);
            await Db.SaveChangesAsync();
            return capability.Id;
        }

        /// <summary>A budget on the issue named by <paramref name="key"/>, and a work log row costing <paramref name="cost"/> on it.</summary>
        public async Task SpendAsync(string key, decimal? budget, decimal cost)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.BudgetUsd = budget;
            Db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = $"s-{Guid.NewGuid():N}",
                StartedAt = Now, EndedAt = Now, DurationMs = 0, CreatedAt = Now, CostUsd = cost,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A verdict row of its own, one <see cref="HatchContext.SaveChangesAsync"/>
        /// so its <c>Id</c> orders it after whatever came before - what
        /// <see cref="IssueCapabilitiesController.NewestVerdictsAsync"/> reads newest by.
        /// </summary>
        public async Task AddVerdictAsync(long capabilityId, string verdict)
        {
            Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
            {
                CapabilityId = capabilityId,
                Verdict = verdict,
                LookedAt = "the trunk",
                Sha = "abc1234",
                Author = "hatch",
                CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<IssueDto> CreateAsync(
            string type,
            string title,
            string? parentKey = null,
            int? projectId = null,
            string? readyAt = null,
            string? dueAt = null,
            string? filedFromKey = null)
        {
            var result = await Issues.CreateIssue(
                new IssueCreateRequest(projectId ?? ProjectId, type, title, null, parentKey, readyAt, dueAt, FiledFromKey: filedFromKey), default);

            return Created(result);
        }

        /// <summary>
        /// An issue given to a person, written straight to the column - what
        /// the route that writes one accepts and refuses is
        /// <see cref="AssigneeControllerTests"/>'s business, and these tests are
        /// about what the two reads make of it once it is set. An id the
        /// directory does not know is how a deleted person is written here.
        /// </summary>
        public async Task AssignAsync(string key, Guid personId)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.AssigneePersonId = personId;
            await Db.SaveChangesAsync();
        }

        /// <summary>A person's role on a project - what <see cref="ProjectAccess"/> reads to answer owner/approver.</summary>
        public async Task MemberAsync(Guid personId, string role, int? projectId = null)
        {
            Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = projectId ?? ProjectId,
                PersonId = personId,
                Role = role,
                CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Written straight to the row, the same as <see cref="AssignAsync"/> -
        /// for a test that needs an issue already standing in a protected
        /// column without going through the controller, which would itself
        /// demand membership.
        /// </summary>
        public async Task SeedStatusAsync(string key, int statusId)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.StatusId = statusId;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Written straight to the row, the same as <see cref="AssignAsync"/> -
        /// what the dedicated route accepts and refuses is
        /// <c>IssueExpediteControllerTests</c>' business, and these tests are
        /// about what filing under an emergency parent makes of it.
        /// </summary>
        public async Task PriorityAsync(string key, int level)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.Priority = level;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Written straight to the row, the same as <see cref="PriorityAsync"/>.
        /// </summary>
        public async Task PreApprovalAsync(string key, int? level)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.PreApproval = level;
            await Db.SaveChangesAsync();
        }

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default));

        /// <summary>A question on an issue, as an agent would ask one.</summary>
        public async Task<CommentDto> AskAsync(string key, string body) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest(body, EfHatchComment.Question), default));

        /// <summary>The answer to one, as a person would give it.</summary>
        public async Task<CommentDto> AnswerAsync(string key, long questionId, string body) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest(body, EfHatchComment.Answer, questionId), default));

        /// <summary>The keys a filter finds, in the order the endpoint returns them.</summary>
        public async Task<IReadOnlyList<string>> SearchAsync(
            List<int>? projectId = null,
            string? type = null,
            int? statusId = null,
            string? parentKey = null,
            string? ancestorKey = null,
            string? text = null,
            string? filedFromKey = null,
            int? limit = null,
            int? offset = null)
        {
            var result = await Issues.SearchIssues(
                projectId, type, statusId, parentKey, ancestorKey, text, filedFromKey, default,
                limit: limit ?? 500, offset: offset ?? 0);
            return Value(result).Select(i => i.Key).ToList();
        }

        /// <summary>Rows straight into the context, with none of a create's work - for a test that needs hundreds of them.</summary>
        public async Task SeedAsync(int count, int? projectId = null)
        {
            for (var n = 1; n <= count; n++)
            {
                Db.Issues.Add(new EfHatchIssue
                {
                    ProjectId = projectId ?? ProjectId,
                    Number = n,
                    Type = "task",
                    Title = $"row {n}",
                    StatusId = Inbox,
                    Rank = 1000 + n,
                    CreatedBy = "seed",
                    CreatedAt = Now,
                    UpdatedAt = Now,
                });
            }

            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var dbName = Guid.NewGuid().ToString();
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(dbName).Options);

        var hatch = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var ops = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 30, IsProtected = true };
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 35, IsProtected = true, MergesPullRequest = true };
        db.AddRange(hatch, ops, inbox, todo, done, approved, merges);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var ranks = new RankService(db);
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            DbName = dbName,
            Time = time,
            Caller = caller,
            Actors = actors,
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Questions = new QuestionsController(db),
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon()),
            Projects = new ProjectsController(db, time, caller, actors, new ProjectAccess(db, actors), NullLogger<ProjectsController>.Instance, ranks, TestClaims.With()),
            Statuses = new StatusesController(db, new StubActorDirectory(), caller, time, NullLogger<StatusesController>.Instance),
            ProjectId = hatch.Id,
            OtherProjectId = ops.Id,
            Inbox = inbox.Id,
            Todo = todo.Id,
            Done = done.Id,
            Approved = approved.Id,
            Merges = merges.Id,
        };
    }

    /// <summary>Whoever the test says is holding the phone. Their name is the audit actor.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        /// <summary>The key this test says is calling, when it is a program rather than a person.</summary>
        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        /// <summary>Local mode's third lane: the person at the machine, or a runner that named itself. Null is every install with a wall.</summary>
        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    // ---- Category ----

    [Theory]
    [InlineData("bug", null, null, "bug")]
    [InlineData("task", null, null, "none")]
    [InlineData("task", null, "feature", "feature")]
    [InlineData("task", null, "bug", "bug")]
    [InlineData("bug", null, "feature", "bug")]
    [InlineData("bug", "none", "feature", "none")]
    [InlineData("bug", "feature", null, "feature")]
    [InlineData("task", "none", "feature", "none")]
    [InlineData("task", "bug", "feature", "bug")]
    public async Task AFiledTicket_TakesTheCategoryNamed_ElseABugsOwn_ElseItsParents(
        string type, string? named, string? parents, string expected)
    {
        var h = await NewAsync();
        string? parentKey = null;
        if (parents is not null)
        {
            var parent = Created(await h.Issues.CreateIssue(Filing(h, "story", parents), default));
            parentKey = parent.Key;
        }

        var filed = Created(await h.Issues.CreateIssue(Filing(h, type, named, parentKey), default));

        Assert.Equal(expected, filed.Category);
        Assert.Equal(expected, Value(await h.Issues.GetIssue(filed.Key, default)).Category);
        Assert.DoesNotContain(await h.Db.IssueEvents.ToListAsync(), e => e.Kind == EfHatchIssueEvent.CategoryChanged);
    }

    [Fact]
    public async Task ALaterRetypeOrReparent_ChangesNoCategory()
    {
        var h = await NewAsync();
        Created(await h.Issues.CreateIssue(Filing(h, "story", "feature"), default));
        var task = await h.CreateAsync("task", "loose");

        Value(await h.Issues.PatchIssue(task.Key, Patch(parentKey: "AER-1"), default));
        var retyped = Value(await h.Issues.PatchIssue(task.Key, Patch(type: "bug"), default));

        Assert.Equal("none", retyped.Category);
    }

    /// <summary>A row written with no category, as every one filed before the column was.</summary>
    [Fact]
    public async Task ATicketThatWasNeverGivenOne_ReadsNone_OnTheReadAndOnEveryCard()
    {
        var h = await NewAsync();
        await h.SeedAsync(1);

        Assert.Equal("none", Value(await h.Issues.GetIssue("AER-1", default)).Category);
        Assert.Equal("none", Assert.Single(Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default))).Category);
        Assert.Equal("none", Assert.Single(Value(await h.Board.GetBoard(default)).Issues).Category);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bug")]
    [InlineData("chore")]
    public async Task AnUnknownCategory_IsRefusedByAllThreeRoutes_AndNothingIsWritten(string name)
    {
        var h = await NewAsync();
        var sentence = $"\"{name}\" is not a category - feature, bug or none";
        await h.CreateAsync("task", "held");
        var events = await h.Db.IssueEvents.CountAsync();

        var created = await h.Issues.CreateIssue(Filing(h, "task", name), default);
        var patched = await h.Issues.PatchIssue("AER-1", Patch(title: "renamed") with { Category = name }, default);
        var bulk = await h.Issues.BulkEdit(Bulk(["AER-1"], type: "story") with { Category = name }, default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(created.Result).Value);
        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(patched.Result).Value);
        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(bulk.Result).Value);
        var row = await h.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal(("held", "task", Categories.None), (row.Title, row.Type, row.Category));
        Assert.Equal(events, await h.Db.IssueEvents.CountAsync());
    }

    [Fact]
    public async Task AKey_SetsTheCategory_AtFiling_ByTheEdit_AndInBulk()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var filed = Created(await h.Issues.CreateIssue(Filing(h, "task", "feature"), default));
        var patched = Value(await h.Issues.PatchIssue(filed.Key, Patch() with { Category = "bug" }, default));
        var bulk = Value(await h.Issues.BulkEdit(Bulk([filed.Key]) with { Category = "none" }, default));

        Assert.Equal("feature", filed.Category);
        Assert.Equal("bug", patched.Category);
        Assert.Equal([filed.Key], bulk.Changed);
        Assert.Equal("none", Value(await h.Issues.GetIssue(filed.Key, default)).Category);
    }

    [Fact]
    public async Task AChangeOfCategory_WritesOneEventByName_AndTheHeldOneWritesNone()
    {
        var h = await NewAsync();
        await h.CreateAsync("task", "a thing");

        Value(await h.Issues.PatchIssue("AER-1", Patch() with { Category = "feature" }, default));
        Value(await h.Issues.PatchIssue("AER-1", Patch() with { Category = "feature" }, default));
        var again = Value(await h.Issues.BulkEdit(Bulk(["AER-1"]) with { Category = "feature" }, default));

        Assert.Equal(["AER-1"], again.Unchanged);
        var written = Assert.Single(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.CategoryChanged).ToListAsync());
        var payload = JsonDocument.Parse(written.Payload!).RootElement;
        Assert.Equal("none", payload.GetProperty("from").GetString());
        Assert.Equal("feature", payload.GetProperty("to").GetString());
    }

    private static IssueCreateRequest Filing(Harness h, string type, string? category, string? parentKey = null) =>
        new(h.ProjectId, type, "filed", null, parentKey, null, null, Category: category);

    private static IssuePatchRequest Patch(
        string? title = null,
        string? description = null,
        string? type = null,
        int? statusId = null,
        string? parentKey = null,
        string? readyAt = null,
        string? dueAt = null,
        string? pullRequestUrl = null,
        int? projectId = null,
        bool? moveDescendants = null,
        string? filedFromKey = null,
        string? specification = null) =>
        new(title, description, type, statusId, parentKey, readyAt, dueAt, pullRequestUrl, projectId, moveDescendants,
            FiledFromKey: filedFromKey, Specification: specification);

    private static IssueBulkEditRequest Bulk(
        IReadOnlyList<string> keys,
        string? type = null,
        int? statusId = null,
        string? parentKey = null,
        string? readyAt = null,
        string? dueAt = null,
        int? projectId = null,
        bool? moveDescendants = null,
        string? filedFromKey = null,
        string? priority = null,
        string? preApproval = null,
        string? humanWork = null) =>
        new(keys, type, statusId, parentKey, readyAt, dueAt, projectId, moveDescendants, filedFromKey, priority, preApproval, humanWork);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => $"{o.StatusCode}: {o.Value}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
