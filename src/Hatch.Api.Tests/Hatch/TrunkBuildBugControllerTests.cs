using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The button a failing trunk's row offers: what it files, in whose project, and
/// why a second press never gets a second bug.
/// </summary>
public class TrunkBuildBugControllerTests
{
    private const string Canonical = "forge.example/owner/repo";

    [Fact]
    public async Task PressingIt_FilesAnExpeditedBug_InTheBoundProjectsFirstColumn()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api", "CI"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal("bug", dto.Type);
        Assert.Equal("Build failing on main", dto.Title);
        Assert.True(dto.Expedited);
        Assert.False(dto.Express);
        Assert.Contains(Canonical, dto.Specification);
        Assert.Contains(row.Sha, dto.Specification);
        Assert.Contains("https://forge.example/checks/api", dto.Specification);
        Assert.Contains("https://forge.example/checks/CI", dto.Specification);
        Assert.Equal("", dto.Description);
        Assert.Null(dto.DescriptionWrittenBy);
        Assert.Null(dto.SpecificationWrittenBy);
        Assert.Null(dto.SpecificationWrittenByKind);

        var inbox = await h.Db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstAsync();
        Assert.Equal(inbox.Id, dto.StatusId);
    }

    [Fact]
    public async Task TheBug_IsFiledUnderATitleTheBoardMadeUp_SoItIsMarkedAStandIn()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.True(dto.TitleStandIn);
        Assert.True((await h.Db.Issues.SingleAsync()).TitleStandIn);
    }

    [Fact]
    public async Task PressingIt_AttachesTheBugToTheRow()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        var stored = await h.Db.TrunkBuilds.SingleAsync(t => t.Id == row.Id);
        Assert.Equal(dto.Key, IssueKey.Format("AER", (await h.Db.Issues.SingleAsync(i => i.Id == stored.FixIssueId)).Number));
    }

    [Fact]
    public async Task TheBugFiled_ReadsWhichTrunkItFixes_AndCarriesTheEventThatSaysSo()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api", "CI"]);
        row.OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(["api", "CI"]);
        await h.Db.SaveChangesAsync();

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        var fix = Assert.Single(dto.TrunkFix!);
        Assert.Equal((Canonical, "main", row.Sha), (fix.Canonical, fix.Trunk, fix.Sha));
        Assert.Equal(["CI", "api"], fix.Checks);

        var trail = await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.TrunkFixChanged).ToListAsync();
        var written = Assert.Single(trail);
        var payload = IssueEventPayload.Parse(written.Payload)!.Value;
        Assert.Equal("filed", payload.GetProperty("why").GetString());
        Assert.Equal(dto.Key, payload.GetProperty("to").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, payload.GetProperty("from").ValueKind);
        Assert.Equal(Canonical, payload.GetProperty("repository").GetString());
        Assert.Equal("main", payload.GetProperty("trunk").GetString());
        Assert.Equal(row.Sha, payload.GetProperty("sha").GetString());
        Assert.Equal(await h.Db.Issues.Select(i => i.Id).SingleAsync(), written.IssueId);
    }

    [Fact]
    public async Task ASecondPress_AnswersTheSameBug_AndFilesNoSecondOne()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var first = Value(await h.Bug.PostBug(row.Id, null, default));
        var second = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal(first.Key, second.Key);
        Assert.Equal(1, await h.Db.Issues.CountAsync(i => i.Type == "bug"));
    }

    [Fact]
    public async Task ATrunkThatHasSincePassed_IsRefusedWithConflict()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Passed);

        Assert.IsType<ConflictObjectResult>((await h.Bug.PostBug(row.Id, null, default)).Result);
        Assert.Empty(await h.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
    }

    [Fact]
    public async Task NoProjectBindingTheRepository_IsRefusedNamingTheProjectsPage()
    {
        var h = await NewAsync();
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var reason = Assert.IsType<BadRequestObjectResult>((await h.Bug.PostBug(row.Id, null, default)).Result).Value!.ToString();

        Assert.Contains(Canonical, reason);
        Assert.Contains("Projects page", reason);
    }

    [Fact]
    public async Task ARowThatBindsToTwoProjects_FilesInThePrimarysFirst()
    {
        var h = await NewAsync();
        var second = await h.NewProjectAsync("OPS");
        await h.BindRepositoryAsync(second, Canonical, sortOrder: 0);
        await h.BindRepositoryAsync(h.ProjectId, Canonical, sortOrder: 1);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.StartsWith("OPS-", dto.Key);
    }

    [Fact]
    public async Task ARowThatBindsToTwoProjects_NeitherPrimary_FilesInTheLowestId()
    {
        var h = await NewAsync();
        var second = await h.NewProjectAsync("OPS");
        await h.BindRepositoryAsync(second, Canonical, sortOrder: 1);
        await h.BindRepositoryAsync(h.ProjectId, Canonical, sortOrder: 1);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.StartsWith("AER-", dto.Key);
    }

    [Fact]
    public async Task ARowThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Bug.PostBug(404, null, default)).Result);
    }

    // ---- The body ----

    [Fact]
    public async Task ABody_FilesExpressAtALevel_IntoAChosenColumn()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var doing = await h.AddStatusAsync("doing", sortOrder: 15);

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(true, "emergency", doing.Id), default));

        Assert.True(dto.Express);
        Assert.Equal(doing.Id, dto.StatusId);
        Assert.Equal(PriorityLevels.EmergencyName, dto.Priority);
    }

    [Fact]
    public async Task APreApprovalLevel_IsFiledAsNamed_ForAPersonWhoMayApprove()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Me = ada;
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = h.ProjectId, PersonId = ada.Id, Role = ProjectMemberRole.Approver, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, null, "preapproved"), default));

        Assert.Equal("preapproved", dto.PreApproval);
    }

    [Fact]
    public async Task TheBugItFiles_RecordsNoSetterForItsLevels()
    {
        // The level is the project's own setting, not a person's call, so it
        // never crosses a project line (HA-2466) - even when a person pressed
        // the button and named a level.
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Me = ada;

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, null, "express"), default));

        var bug = await h.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal(PreApprovalLevels.Express, bug.PreApproval);
        Assert.Null(bug.PreApprovalSetBy);
        Assert.Null(bug.PrioritySetBy);
        Assert.Equal("express", dto.PreApproval);
    }

    [Fact]
    public async Task PreApprovedFromAPersonWhoMayNotApprove_IsRefusedForbidden_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var result = Assert.IsType<ObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, null, "preapproved"), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Contains("owner or approver", result.Value!.ToString());
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ThePreApprovalLevel_WinsOverTheOlderExpressBoolean_WhenBothAreSent()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(true, null, null, "none"), default));

        Assert.Equal("none", dto.PreApproval);
        Assert.False(dto.Express);
    }

    [Fact]
    public async Task TheOlderExpressBoolean_StillFilesExpress_WhenNoLevelIsSent()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(true, null, null), default));

        Assert.Equal("express", dto.PreApproval);
    }

    [Fact]
    public async Task AnUnknownPreApprovalLevel_IsRefused_InTheWordsTheLevelRouteUses()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var result = Assert.IsType<BadRequestObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, null, "nonsense"), default)).Result);

        Assert.Equal(IssuePreApprovalController.UnknownLevel("nonsense"), result.Value);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ABody_WithNoStatusId_StillFilesIntoTheLeftmostColumn()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(true, "emergency", null), default));

        var inbox = await h.Db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstAsync();
        Assert.Equal(inbox.Id, dto.StatusId);
        Assert.True(dto.Express);
        Assert.Equal(PriorityLevels.EmergencyName, dto.Priority);
    }

    [Fact]
    public async Task ABadPriorityName_IsRefused_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var reason = Assert.IsType<BadRequestObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, "urgent", null), default)).Result).Value!.ToString();

        Assert.Contains("urgent", reason);
        Assert.Contains("paused, economy, low, normal, expedited or emergency", reason);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AStatusIdNamingNoColumn_IsRefused_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var reason = Assert.IsType<BadRequestObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, 999999), default)).Result).Value!.ToString();

        Assert.Contains("999999", reason);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AStatusIdNamingATerminalColumn_IsRefused_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var done = await h.Db.Statuses.SingleAsync(s => s.Name == "done");

        Assert.IsType<BadRequestObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, done.Id), default)).Result);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AStatusIdNamingADeferredColumn_IsRefused_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var parked = await h.AddStatusAsync("parked", sortOrder: 15, isDeferred: true);

        Assert.IsType<BadRequestObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, parked.Id), default)).Result);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AStatusIdNamingAProtectedColumn_WithNoApprover_IsRefusedForbidden()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var guarded = await h.AddStatusAsync("guarded", sortOrder: 15, isProtected: true);

        var result = Assert.IsType<ObjectResult>((await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, guarded.Id), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Contains("owner or approver", result.Value!.ToString());
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AStatusIdNamingAProtectedColumn_WithAnApprover_Files()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var guarded = await h.AddStatusAsync("guarded", sortOrder: 15, isProtected: true);
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Me = ada;
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = h.ProjectId, PersonId = ada.Id, Role = ProjectMemberRole.Approver, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var dto = Value(await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, guarded.Id), default));

        Assert.Equal(guarded.Id, dto.StatusId);
    }

    [Fact]
    public async Task AStatusIdNamingAFullWipColumn_IsRefusedWithConflict_AndFilesNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var full = await h.AddStatusAsync("doing", sortOrder: 15, isWip: true);
        h.Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 0 });
        await h.Db.SaveChangesAsync();

        Assert.IsType<ConflictObjectResult>(
            (await h.Bug.PostBug(row.Id, new TrunkBuildBugRequest(null, null, full.Id), default)).Result);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task NoStatusId_NeverConsultsTheWipGate_EvenWhenTheLeftmostColumnIsFull()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        var inbox = await h.Db.Statuses.SingleAsync(s => s.Name == "inbox");
        inbox.IsWip = true;
        h.Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 0 });
        await h.Db.SaveChangesAsync();

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal(inbox.Id, dto.StatusId);
    }

    // ---- The gate ----

    [Fact]
    public void PostingIt_CarriesNoClassLevelAttribute_SoTheRouteTakesNoKey()
    {
        Assert.Null(typeof(TrunkBuildBugController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false).SingleOrDefault());
    }

    [Fact]
    public void PostingIt_AcceptsAKey_AtPersonMinimum()
    {
        var guard = typeof(TrunkBuildBugController)
            .GetMethods()
            .Single(m => m.Name == nameof(TrunkBuildBugController.PostBug))
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.Equal(PersonRole.User, guard.Minimum);
        Assert.True(guard.AcceptKey);
    }

    // ---- A key's call ----

    [Fact]
    public async Task AKey_WithAutoFilingOn_FilesAtTheProjectsConfiguredValues()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var doing = await h.AddStatusAsync("doing", sortOrder: 15);
        await h.ConfigureAutoHealAsync(true, priority: PriorityLevels.Low, preApproval: PreApprovalLevels.PreApproved, statusId: doing.Id);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal(PriorityLevels.LowName, dto.Priority);
        Assert.Equal(PreApprovalLevels.PreApprovedName, dto.PreApproval);
        Assert.Equal(doing.Id, dto.StatusId);
    }

    // ---- The model, the effort and the ask ----

    private static async Task<(string? Model, string? Effort, string Specification, List<EfHatchIssueEvent> Events)> ReadBackAsync(Harness h, IssueDto dto)
    {
        IssueKey.TryParse(dto.Key, out var projectKey, out var number);
        var issue = await h.Db.Issues.Include(i => i.Events).WithKey(projectKey, number).SingleAsync();
        return (issue.ModelOverride, issue.EffortOverride, issue.Specification, issue.Events.ToList());
    }

    [Fact]
    public async Task AKey_WithNothingSet_FilesOnFableAtMax_AndSaysSoInTheEvents()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        await h.ConfigureAutoHealAsync(true);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal("fable", dto.ModelOverride);
        Assert.Equal("max", dto.EffortOverride);
        var (model, effort, _, events) = await ReadBackAsync(h, dto);
        Assert.Equal("fable", model);
        Assert.Equal("max", effort);
        var modelEvent = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.ModelOverrideChanged);
        var effortEvent = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.EffortOverrideChanged);
        Assert.Contains("\"to\":\"fable\"", modelEvent.Payload);
        Assert.Contains("\"to\":\"max\"", effortEvent.Payload);
    }

    [Fact]
    public async Task AKey_FilesOnTheModelAndEffortTheProjectChose()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        await h.ConfigureAutoHealAsync(true, model: "opus", effort: "high");
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal("opus", dto.ModelOverride);
        Assert.Equal("high", dto.EffortOverride);
        var (model, effort, _, _) = await ReadBackAsync(h, dto);
        Assert.Equal("opus", model);
        Assert.Equal("high", effort);
    }

    [Fact]
    public async Task APerson_FilingFromTheButton_GetsTheProjectsModelAndEffortToo_EvenWithAutoFilingOff()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        await h.ConfigureAutoHealAsync(false, model: "opus", effort: "xhigh");
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal("opus", dto.ModelOverride);
        Assert.Equal("xhigh", dto.EffortOverride);
        var (_, _, _, events) = await ReadBackAsync(h, dto);
        Assert.Single(events, e => e.Kind == EfHatchIssueEvent.ModelOverrideChanged);
        Assert.Single(events, e => e.Kind == EfHatchIssueEvent.EffortOverrideChanged);
    }

    [Fact]
    public async Task TheFiledBug_KeepsTheFailingBuildLines_AndAsksForTheCauseTheEvidenceAndAFix()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        var (_, _, specification, _) = await ReadBackAsync(h, dto);
        Assert.Contains($"Sha: {row.Sha}", specification);
        Assert.StartsWith(row.Remote, specification);
        Assert.EndsWith(TrunkBugBrief.Ask, specification);
        Assert.Contains("**The cause.**", specification);
        Assert.Contains("a log line, a before-and-after timing, or a profile", specification);
        Assert.Contains("**A fix for that cause.**", specification);
        Assert.Contains("raises a limit or timeout, adds a retry or rerun, or skips or quarantines a test", specification);
        Assert.Contains("delivers all five", specification);
        Assert.Contains("**Whether it was seen before.**", specification);
        Assert.Contains("**What keeps it out.**", specification);
        Assert.Contains("If this is the first time, say so. Nothing more is needed.", specification);
        Assert.Contains("It fixes one more case of a cause seen before, and adds nothing that keeps the cause out.", specification);
        Assert.Contains(
            "only alongside a filed issue for what is left to do, the cause or what keeps it out, at the same priority as this one",
            specification);
        Assert.Contains("run it without `--cause` and name the issue in the reason", specification);
        Assert.Contains("`hatch stopgap <this key> \"why\" --cause <cause key>`", specification);
        Assert.Contains("a person approves it", specification);
    }

    [Fact]
    public async Task AKey_WithAutoFilingOff_IsRefusedNamingTheProjectsPage()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var reason = Assert.IsType<BadRequestObjectResult>((await h.Bug.PostBug(row.Id, null, default)).Result).Value!.ToString();

        Assert.Contains("Projects page", reason);
        Assert.Empty(await h.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
    }

    [Fact]
    public async Task AKey_WithNoProjectBindingTheRepository_IsRefusedNamingTheProjectsPage()
    {
        var h = await NewAsync();
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var reason = Assert.IsType<BadRequestObjectResult>((await h.Bug.PostBug(row.Id, null, default)).Result).Value!.ToString();

        Assert.Contains(Canonical, reason);
        Assert.Contains("Projects page", reason);
    }

    [Fact]
    public async Task ASecondKeyCall_AnswersTheSameBug_AndFilesNoSecondOne()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        await h.ConfigureAutoHealAsync(true);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var first = Value(await h.Bug.PostBug(row.Id, null, default));
        var second = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.Equal(first.Key, second.Key);
        Assert.Equal(1, await h.Db.Issues.CountAsync(i => i.Type == "bug"));
    }

    [Fact]
    public async Task APerson_FilesRegardlessOfAutoHealEnabled()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        var dto = Value(await h.Bug.PostBug(row.Id, null, default));

        Assert.True(dto.Expedited);
        Assert.False(dto.Express);
        var inbox = await h.Db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstAsync();
        Assert.Equal(inbox.Id, dto.StatusId);
    }

    // ---- A key's call: an issue in flight carries the fix ----

    private sealed record Flight(
        Harness H, EfHatchStatus Doing, EfHatchStatus Review, EfHatchTrunkBuild Row);

    private static async Task<Flight> FlightAsync(bool autoFiling = true)
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(h.ProjectId, Canonical);
        var doing = await h.AddStatusAsync("doing", sortOrder: 15);
        var review = await h.AddStatusAsync("review", sortOrder: 17);
        await h.ConfigureAutoHealAsync(autoFiling, priority: PriorityLevels.Low, preApproval: PreApprovalLevels.PreApproved);
        var row = await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api", "CI"]);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        return new Flight(h, doing, review, row);
    }

    private static async Task<EfHatchIssue> IssueAsync(
        Harness h, EfHatchStatus status, long rank = 1, string type = "story", int preApproval = PreApprovalLevels.PreApproved,
        long? parentId = null, int? projectId = null)
    {
        var project = await h.Db.Projects.SingleAsync(p => p.Id == (projectId ?? h.ProjectId));
        var number = project.NextIssueNumber++;
        var issue = new EfHatchIssue
        {
            ProjectId = project.Id, Number = number, Type = type, Title = $"issue {number}", StatusId = status.Id, Rank = rank,
            PreApproval = preApproval, ParentId = parentId, CreatedBy = "t", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    /// <summary>
    /// A review row whose branch merges cleanly, with its build at <paramref name="build"/>, or unread when null. A
    /// failed build fails <paramref name="buildFails"/>, which is what the trunk fails unless said otherwise.
    /// </summary>
    private static async Task<EfHatchIssue> ReviewRowAsync(
        Harness h, EfHatchStatus review, string? build, long rank = 1, string merge = MergeVerdicts.Clean,
        string[]? buildFails = null, string type = "story", int preApproval = PreApprovalLevels.PreApproved,
        long? parentId = null, int? projectId = null)
    {
        var issue = await IssueAsync(h, review, rank, type, preApproval, parentId, projectId);
        var sha = new string('b', 40);
        h.Db.MergeChecks.Add(new EfHatchMergeCheck
        {
            IssueId = issue.Id, Remote = Canonical, Canonical = Canonical, Trunk = "main", TrunkSha = new string('1', 40),
            Verdict = merge, Branch = "aer-1-thing", BranchSha = sha, HoldsTrunk = true, Files = EfHatchMergeCheck.JoinFiles([]),
            CheckedAt = Now, Runner = "box:/work/repo", CheckedBy = "runner",
        });
        if (build is not null)
            h.Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = Canonical, Canonical = Canonical, Branch = "aer-1-thing", Sha = sha, ShaSince = Now,
                Verdict = build,
                Failing = build == BuildVerdicts.Failed
                    ? EfHatchBuildCheck.WriteFailing((buildFails ?? ["api", "CI"]).Select(n => new FailingCheckDto(n, null)).ToList())
                    : null,
                CheckedAt = Now, Runner = "box:/work/repo", CheckedBy = "runner",
            });
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task<IssueDto> PressAsync(Flight f) => Value(await f.H.Bug.PostBug(f.Row.Id, null, default));

    private static async Task AssertFiledAsync(Flight f, int expectedBugs = 1)
    {
        var dto = await PressAsync(f);
        Assert.Equal("filed", dto.TrunkFixWhy);
        Assert.Equal(expectedBugs, await f.H.Db.Issues.CountAsync(i => i.Type == "bug" && i.Title == "Build failing on main"));
        Assert.Equal(dto.Key, await KeyOfAsync(f.H, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId!.Value));
    }

    private static async Task<string> KeyOfAsync(Harness h, long id) =>
        IssueKey.Format("AER", (await h.Db.Issues.SingleAsync(i => i.Id == id)).Number);

    [Fact]
    public async Task AKey_ElectsAPreApprovedReviewRowWithAFailedBuild_AndFilesNothing()
    {
        var f = await FlightAsync();
        var carrier = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);

        var dto = await PressAsync(f);

        Assert.Equal("elected", dto.TrunkFixWhy);
        Assert.Equal(await KeyOfAsync(f.H, carrier.Id), dto.Key);
        Assert.Equal(1, await f.H.Db.Issues.CountAsync());
        Assert.Equal(carrier.Id, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);

        var fix = Assert.Single(dto.TrunkFix!);
        Assert.Equal((Canonical, "main", f.Row.Sha), (fix.Canonical, fix.Trunk, fix.Sha));

        var comment = Assert.Single(await f.H.Db.Comments.ToListAsync());
        Assert.Equal(carrier.Id, comment.IssueId);
        Assert.Equal("a key", comment.Author);
        Assert.Contains("carries the fix", comment.Body);
        Assert.Contains("no bug was filed", comment.Body);
        Assert.Contains("2222222", comment.Body);
        Assert.Contains("api", comment.Body);
        Assert.Contains("CI", comment.Body);
        Assert.DoesNotContain("own pull request merges", comment.Body);

        var written = Assert.Single(await f.H.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.TrunkFixChanged).ToListAsync());
        Assert.Equal(carrier.Id, written.IssueId);
        var payload = IssueEventPayload.Parse(written.Payload)!.Value;
        Assert.Equal("elected", payload.GetProperty("why").GetString());
        Assert.Equal(dto.Key, payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task ABranchThatOnlyConflicts_IsNotElected_AndABugIsFiled()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, null, merge: MergeVerdicts.Conflicted);

        await AssertFiledAsync(f);
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task ABuildThatFailsMoreThanTheTrunkDoes_IsElected()
    {
        var f = await FlightAsync();
        var carrier = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, buildFails: ["api", "CI", "lint"]);

        Assert.Equal("elected", (await PressAsync(f)).TrunkFixWhy);
        Assert.Equal(carrier.Id, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);
    }

    [Theory]
    [InlineData("api")]
    [InlineData("lint")]
    public async Task ABuildThatDoesNotFailEveryCheckTheTrunkFails_IsNotElected_AndABugIsFiled(string fails)
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, buildFails: [fails]);

        await AssertFiledAsync(f);
    }

    [Fact]
    public async Task AStalledReviewRow_IsNotElected_AndABugIsFiled()
    {
        var f = await FlightAsync();
        var stalled = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);
        stalled.StalledAt = Now.AddMinutes(-5);
        await f.H.Db.SaveChangesAsync();

        await AssertFiledAsync(f);
    }

    [Fact]
    public async Task OnceAnElectedIssueHasBeenLetGo_NoOtherIsElected_AndABugIsFiled()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);
        f.Row.ElectionClosed = true;
        await f.H.Db.SaveChangesAsync();

        await AssertFiledAsync(f);
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AReviewRow_IsElected_AndACodeColumnRowRankedBeforeItIsLeftAlone()
    {
        var f = await FlightAsync();
        await IssueAsync(f.H, f.Doing, rank: 1);
        var inReview = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 9);

        await PressAsync(f);

        Assert.Equal(inReview.Id, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);
    }

    [Fact]
    public async Task TwoReviewRows_ElectTheFirstInBoardOrder()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 5);
        var first = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 2);

        await PressAsync(f);

        Assert.Equal(first.Id, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);
    }

    [Fact]
    public async Task ARowInACodeColumn_IsNeverElected_AndABugIsFiled()
    {
        var f = await FlightAsync();
        await IssueAsync(f.H, f.Doing);

        await AssertFiledAsync(f);
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task ACleanGreenReviewRow_IsNotElected_AndABugIsFiled()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Passed);

        await AssertFiledAsync(f);
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Theory]
    [InlineData(BuildVerdicts.Pending)]
    [InlineData(null)]
    public async Task AReviewRowWhoseBuildIsStillRunningOrUnread_IsNotElected(string? build)
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, build);

        await AssertFiledAsync(f);
    }

    public enum Passed
    {
        OpenQuestion, Person, Express, Held, Paused, HumanWork, Local, Stopgap, ReadyLater, OnePrTask, Dangerous,
    }

    [Theory]
    [InlineData(Passed.OpenQuestion)]
    [InlineData(Passed.Person)]
    [InlineData(Passed.Express)]
    [InlineData(Passed.Held)]
    [InlineData(Passed.Paused)]
    [InlineData(Passed.HumanWork)]
    [InlineData(Passed.Local)]
    [InlineData(Passed.Stopgap)]
    [InlineData(Passed.ReadyLater)]
    [InlineData(Passed.OnePrTask)]
    [InlineData(Passed.Dangerous)]
    public async Task AnIssue_IsPassedOver_AndABugIsFiled(Passed why)
    {
        var f = await FlightAsync();
        // The story the task rides stands in the inbox, left of where code is written, so it is no candidate itself.
        var inbox = await f.H.Db.Statuses.SingleAsync(s => s.Name == "inbox");
        var parent = why == Passed.OnePrTask ? await IssueAsync(f.H, inbox, rank: 1) : null;
        if (parent is not null) parent.OnePullRequest = true;
        var issue = await ReviewRowAsync(
            f.H, f.Review, BuildVerdicts.Failed, type: why == Passed.OnePrTask ? "task" : "story",
            preApproval: why == Passed.Express ? PreApprovalLevels.Express : PreApprovalLevels.PreApproved,
            parentId: parent?.Id);

        switch (why)
        {
            case Passed.OpenQuestion:
                f.H.Db.Comments.Add(new EfHatchComment
                {
                    IssueId = issue.Id, Author = "agent", Body = "which?", Kind = EfHatchComment.Question, CreatedAt = Now,
                });
                break;
            case Passed.Person:
                issue.AssigneePersonId = f.H.Caller.Person?.Id ?? Guid.NewGuid();
                break;
            case Passed.Held: issue.Held = true; break;
            case Passed.Paused: issue.Priority = PriorityLevels.Paused; break;
            case Passed.HumanWork: issue.HumanWork = true; break;
            case Passed.Local: issue.HumanWork = true; issue.HumanWorkLocal = true; break;
            case Passed.Stopgap: issue.Stopgap = "a plan that buys time"; break;
            case Passed.ReadyLater: issue.ReadyAt = Now.AddDays(3); break;
            case Passed.Dangerous: issue.Dangerous = "crashes the machine on purpose"; break;
        }

        await f.H.Db.SaveChangesAsync();

        await AssertFiledAsync(f);
        Assert.Empty(await f.H.Db.Comments.Where(c => c.Kind != EfHatchComment.Question).ToListAsync());
    }

    [Fact]
    public async Task APassedOverIssue_DoesNotStopALaterOneBeingElected()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 1, preApproval: PreApprovalLevels.Express);
        var next = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 2);

        await PressAsync(f);

        Assert.Equal(next.Id, (await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);
    }

    [Fact]
    public async Task AnIssueInAnotherProject_IsNotElected()
    {
        var f = await FlightAsync();
        var otherId = await f.H.NewProjectAsync("OTH");
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, projectId: otherId);

        await AssertFiledAsync(f);
    }

    [Fact]
    public async Task WithNoCandidate_ABugIsFiled_AtTheProjectsPriorityAndPreApproval()
    {
        var f = await FlightAsync();

        var dto = await PressAsync(f);

        Assert.Equal("filed", dto.TrunkFixWhy);
        Assert.Equal(PriorityLevels.LowName, dto.Priority);
        Assert.Equal(PreApprovalLevels.PreApprovedName, dto.PreApproval);
        Assert.Equal("bug", dto.Type);
    }

    [Fact]
    public async Task AKeyWithAutoFilingOff_IsRefusedWithTodaysSentence_EvenWhereACandidateStands()
    {
        var f = await FlightAsync(autoFiling: false);
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);

        var reason = Assert.IsType<BadRequestObjectResult>((await f.H.Bug.PostBug(f.Row.Id, null, default)).Result).Value!.ToString();

        Assert.Equal("AER has auto-filing off - turn it on from the Projects page", reason);
        Assert.Null((await f.H.Db.TrunkBuilds.SingleAsync()).FixIssueId);
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task APersonsPress_FilesABug_EvenWhereACandidateStands()
    {
        var f = await FlightAsync();
        f.H.Caller.Key = null;
        f.H.Caller.Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);

        var dto = await PressAsync(f);

        Assert.Equal("filed", dto.TrunkFixWhy);
        Assert.Equal(1, await f.H.Db.Issues.CountAsync(i => i.Type == "bug"));
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AProjectThatLandsOnTheTrunk_ElectsNothing_AndFilesTheBug()
    {
        var f = await FlightAsync();
        (await f.H.Db.Projects.SingleAsync(p => p.Id == f.H.ProjectId)).Landing = Landings.Trunk;
        await f.H.Db.SaveChangesAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);

        await AssertFiledAsync(f);
    }

    [Fact]
    public async Task ASecondKeyCall_AnswersTheElectedIssue_AndWritesNoSecondComment()
    {
        var f = await FlightAsync();
        await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);

        var first = await PressAsync(f);
        var second = await PressAsync(f);

        Assert.Equal(first.Key, second.Key);
        Assert.Single(await f.H.Db.Comments.ToListAsync());
        Assert.Single(await f.H.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.TrunkFixChanged).ToListAsync());
    }


    // ---- The sweep: an elected issue no runner works is let go ----

    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(31);

    private static async Task<EfHatchTrunkBuild> RowAsync(Flight f) => await f.H.Db.TrunkBuilds.AsNoTracking().SingleAsync();

    private static async Task<EfHatchIssue> ElectedAsync(Flight f)
    {
        var carrier = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed);
        Assert.Equal("elected", (await PressAsync(f)).TrunkFixWhy);
        return carrier;
    }

    [Fact]
    public async Task ASweep_LetsGoAnElectedIssueNoRunnerHasWorked_FilesTheBug_AndClosesTheElection()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);

        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();

        var row = await RowAsync(f);
        Assert.True(row.ElectionClosed);
        Assert.Equal("filed", row.FixWhy);
        var bug = await f.H.Db.Issues.SingleAsync(i => i.Id == row.FixIssueId);
        Assert.Equal("bug", bug.Type);
        Assert.Equal("Build failing on main", bug.Title);

        var letGo = Assert.Single(await f.H.Db.IssueEvents
            .Where(e => e.IssueId == carrier.Id && e.Kind == EfHatchIssueEvent.TrunkFixChanged && e.Actor == "Hatch").ToListAsync());
        var payload = IssueEventPayload.Parse(letGo.Payload)!.Value;
        Assert.Equal("quiet", payload.GetProperty("why").GetString());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("to").ValueKind);

        var comment = Assert.Single(await f.H.Db.Comments.Where(c => c.IssueId == carrier.Id && c.Author == "Hatch").ToListAsync());
        Assert.Contains("no longer carries the fix", comment.Body);
        Assert.Contains("30 minutes", comment.Body);
        Assert.Contains(await KeyOfAsync(f.H, bug.Id), comment.Body);
    }

    [Fact]
    public async Task AfterAQuietLetGo_NoOtherIssueIsElected_UntilTheTrunkPasses()
    {
        var f = await FlightAsync();
        await ElectedAsync(f);
        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();

        // The filed bug is let go again, and another good candidate stands: still none is chosen.
        var other = await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Failed, rank: 2);
        var tracked = await f.H.Db.TrunkBuilds.SingleAsync();
        tracked.FixIssueId = null;
        await f.H.Db.SaveChangesAsync();

        var dto = await PressAsync(f);

        Assert.Equal("filed", dto.TrunkFixWhy);
        Assert.NotEqual(other.Id, (await RowAsync(f)).FixIssueId);
    }

    [Fact]
    public async Task ASweep_LeavesAnElectedIssue_ThatHasBeenWorkedWithinTheWindow()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);

        f.H.Time.Advance(TimeSpan.FromMinutes(29));
        await f.H.SweepAsync();
        Assert.Equal(carrier.Id, (await RowAsync(f)).FixIssueId);

        // A runner heard from at minute 25 starts the window again.
        (await f.H.Db.Issues.SingleAsync(i => i.Id == carrier.Id)).ClaimHeartbeatAt = Now.AddMinutes(25);
        await f.H.Db.SaveChangesAsync();
        f.H.Time.Advance(TimeSpan.FromMinutes(10));
        await f.H.SweepAsync();
        var row = await RowAsync(f);
        Assert.Equal(carrier.Id, row.FixIssueId);
        Assert.False(row.ElectionClosed);

        f.H.Time.Advance(TimeSpan.FromMinutes(25));
        await f.H.SweepAsync();
        Assert.True((await RowAsync(f)).ElectionClosed);
    }

    [Fact]
    public async Task ASweep_KeepsTheFix_OnAnIssueWhoseBuildIsStillRunning()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);
        (await f.H.Db.BuildChecks.SingleAsync(b => b.IssueId == carrier.Id)).Verdict = BuildVerdicts.Pending;
        await f.H.Db.SaveChangesAsync();

        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();

        var row = await RowAsync(f);
        Assert.Equal(carrier.Id, row.FixIssueId);
        Assert.False(row.ElectionClosed);
    }

    [Fact]
    public async Task ASweep_KeepsTheFix_OnAnIssueOnItsWayToMerging()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);
        var merging = await f.H.AddStatusAsync("merging", sortOrder: 18, isProtected: true);
        (await f.H.Db.Issues.SingleAsync(i => i.Id == carrier.Id)).StatusId = merging.Id;
        await f.H.Db.SaveChangesAsync();

        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();

        var row = await RowAsync(f);
        Assert.Equal(carrier.Id, row.FixIssueId);
        Assert.False(row.ElectionClosed);
    }

    [Fact]
    public async Task ASweep_LetsGoWithNoBug_WhereAutoFilingHasSinceBeenTurnedOff()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);
        await f.H.ConfigureAutoHealAsync(false);

        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();

        var row = await RowAsync(f);
        Assert.Null(row.FixIssueId);
        Assert.True(row.ElectionClosed);
        Assert.Equal(1, await f.H.Db.Issues.CountAsync());
        Assert.Contains("No bug was filed", (await f.H.Db.Comments.SingleAsync(c => c.IssueId == carrier.Id && c.Author == "Hatch")).Body);
    }

    [Theory]
    [InlineData("filed")]
    [InlineData("ticked")]
    public async Task ASweep_NeverLetsGoABugOrATickedIssue_ButTellsPeopleOnceForEachQuietSpell(string why)
    {
        var f = await FlightAsync();
        var issue = await IssueAsync(f.H, f.Doing);
        var row = await f.H.Db.TrunkBuilds.SingleAsync();
        row.FixIssueId = issue.Id;
        row.FixWhy = why;
        row.FixNamedAt = Now;
        await f.H.Db.SaveChangesAsync();

        f.H.Time.Advance(TimeSpan.FromMinutes(29));
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());

        f.H.Time.Advance(TimeSpan.FromMinutes(2));
        await f.H.SweepAsync();
        await f.H.SweepAsync();

        var stored = await RowAsync(f);
        Assert.Equal(issue.Id, stored.FixIssueId);
        Assert.False(stored.ElectionClosed);
        Assert.NotNull(stored.FixQuietToldAt);
        var told = Assert.Single(await f.H.Db.Comments.ToListAsync());
        Assert.Equal("Hatch", told.Author);
        Assert.Equal(issue.Id, told.IssueId);
        Assert.Contains("does not let it go", told.Body);

        // A runner works it, goes quiet again, and people hear of that spell too.
        f.H.Time.Advance(TimeSpan.FromMinutes(1));
        (await f.H.Db.Issues.SingleAsync(i => i.Id == issue.Id)).ClaimHeartbeatAt = f.H.Time.GetUtcNow();
        await f.H.Db.SaveChangesAsync();
        f.H.Time.Advance(Quiet);
        await f.H.SweepAsync();
        Assert.Equal(2, await f.H.Db.Comments.CountAsync());
    }

    [Fact]
    public async Task ASweep_CountsFromWhenASessionEnded_ThoughReleasingClearsTheHeartbeat()
    {
        var f = await FlightAsync();
        var carrier = await ElectedAsync(f);

        // Forty minutes of work, and then the claim is let go: no token and no heartbeat are left, only the event.
        f.H.Time.Advance(TimeSpan.FromMinutes(40));
        await ClaimEventAsync(f, carrier.Id, EfHatchIssueEvent.ClaimReleased);
        f.H.Time.Advance(TimeSpan.FromMinutes(29));
        await f.H.SweepAsync();
        Assert.Equal(carrier.Id, (await RowAsync(f)).FixIssueId);

        f.H.Time.Advance(TimeSpan.FromMinutes(1));
        await f.H.SweepAsync();
        Assert.True((await RowAsync(f)).ElectionClosed);
    }

    [Theory]
    [InlineData("filed")]
    [InlineData("ticked")]
    public async Task ASweep_TellsNobody_WhileTheFixIsWorked_OrItsChildIs(string why)
    {
        var f = await FlightAsync();
        var issue = await NamedAsync(f, await IssueAsync(f.H, f.Doing), why);
        var child = await IssueAsync(f.H, f.Doing);
        child.ParentId = issue.Id;
        child.ClaimToken = Guid.NewGuid();
        child.ClaimedAt = child.ClaimChatterAt = child.ClaimHeartbeatAt = Now.AddMinutes(60);
        await f.H.Db.SaveChangesAsync();

        f.H.Time.Advance(TimeSpan.FromMinutes(60));
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());

        // The child's session ends, and nobody comes for thirty minutes.
        (child.ClaimToken, child.ClaimHeartbeatAt) = (null, null);
        await ClaimEventAsync(f, child.Id, EfHatchIssueEvent.ClaimReleased);
        f.H.Time.Advance(TimeSpan.FromMinutes(29));
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());

        f.H.Time.Advance(TimeSpan.FromMinutes(1));
        await f.H.SweepAsync();
        Assert.Single(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task ASweep_TellsNobody_WhileTheFiledBugsBuildIsRunning_ButDoesOnceItFails()
    {
        var f = await FlightAsync();
        var bug = await NamedAsync(f, await ReviewRowAsync(f.H, f.Review, BuildVerdicts.Pending, rank: 1), "filed");

        f.H.Time.Advance(TimeSpan.FromHours(1));
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());

        (await f.H.Db.BuildChecks.SingleAsync(b => b.IssueId == bug.Id)).Verdict = BuildVerdicts.Failed;
        await f.H.Db.SaveChangesAsync();
        await f.H.SweepAsync();
        Assert.Single(await f.H.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task ASweep_TellsNobody_OfAFixPastReview_OrOneAPersonHas()
    {
        var f = await FlightAsync();
        var merging = await f.H.AddStatusAsync("merging", sortOrder: 18, isProtected: true);
        var bug = await NamedAsync(f, await IssueAsync(f.H, merging), "filed");
        f.H.Time.Advance(TimeSpan.FromHours(1));
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());

        (bug.StatusId, bug.AssigneePersonId) = (f.Doing.Id, Guid.NewGuid());
        await f.H.Db.SaveChangesAsync();
        await f.H.SweepAsync();
        Assert.Empty(await f.H.Db.Comments.ToListAsync());
    }

    /// <summary>Names <paramref name="issue"/> as the failing trunk's fix now, for <paramref name="why"/>.</summary>
    private static async Task<EfHatchIssue> NamedAsync(Flight f, EfHatchIssue issue, string why)
    {
        TrunkFixes.Name(f.H.Db, await f.H.Db.TrunkBuilds.SingleAsync(), issue, "AER", why, "runner", f.H.Time.GetUtcNow());
        await f.H.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task ClaimEventAsync(Flight f, long issueId, string kind)
    {
        f.H.Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issueId, Actor = "runner", Kind = kind, At = f.H.Time.GetUtcNow() });
        await f.H.Db.SaveChangesAsync();
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private sealed class FailureLog(List<Exception> failures) : ILogger<TrunkFixSweepJob>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null) failures.Add(exception);
        }
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required TrunkBuildBugController Bug { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int ProjectId { get; init; }
        public required MergeCheckControllerTests.StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }

        public List<Exception> Failures { get; } = [];

        /// <summary>The sweep, which swallows what it cannot do and says so in its log: a failure is kept here and fails the test.</summary>
        public async Task SweepAsync()
        {
            var logger = new FailureLog(Failures);
            await new TrunkFixSweepJob(Db, new RankService(Db), Actors, TestClaims.With(), Time, logger).RunAsync(default);
            Assert.Empty(Failures);
        }

        private int nextRepoOrder = 1;

        public async Task<EfHatchStatus> AddStatusAsync(
            string name, int sortOrder, bool isDeferred = false, bool isProtected = false, bool isWip = false)
        {
            var status = new EfHatchStatus
            {
                Name = name, SortOrder = sortOrder, IsDeferred = isDeferred, IsProtected = isProtected, IsWip = isWip,
            };
            Db.Statuses.Add(status);
            await Db.SaveChangesAsync();
            return status;
        }

        public async Task<EfHatchTrunkBuild> TrunkAsync(string verdict, string[]? failing = null)
        {
            var row = new EfHatchTrunkBuild
            {
                Remote = "git@forge.example:owner/repo.git",
                Canonical = Canonical,
                Trunk = "main",
                Sha = new string('2', 40),
                ShaSince = Now,
                Verdict = verdict,
                Failing = EfHatchBuildCheck.WriteFailing(
                    (failing ?? []).Select(n => new FailingCheckDto(n, $"https://forge.example/checks/{n}")).ToList()),
                CheckedAt = Now,
                Runner = "box:/work/repo",
                CheckedBy = "runner",
            };

            Db.TrunkBuilds.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task<int> NewProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        public async Task BindRepositoryAsync(int projectId, string canonical, int? sortOrder = null)
        {
            Db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = projectId,
                Remote = canonical,
                Canonical = canonical,
                SortOrder = sortOrder ?? nextRepoOrder++,
                CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task ConfigureAutoHealAsync(
            bool enabled, int priority = PriorityLevels.Emergency, int preApproval = PreApprovalLevels.Express, int? statusId = null,
            string? model = null, string? effort = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.AutoHealBugEnabled = enabled;
            project.AutoHealBugPriority = priority;
            project.AutoHealBugPreApproval = preApproval;
            project.AutoHealBugStatusId = statusId;
            if (model is not null) project.AutoHealBugModel = model;
            if (effort is not null) project.AutoHealBugEffort = effort;
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var hatch = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(hatch);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new MergeCheckControllerTests.StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        var httpContext = new DefaultHttpContext();
        var controllerContext = new ControllerContext(new ActionContext(
            httpContext, new RouteData(), new ControllerActionDescriptor(), new ModelStateDictionary()));

        return new Harness
        {
            Db = db,
            Bug = new TrunkBuildBugController(db, new RankService(db), actors, TestClaims.With(), caller, time)
            {
                ControllerContext = controllerContext,
            },
            Actors = actors,
            ProjectId = hatch.Id,
            Caller = caller,
            Time = time,
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
