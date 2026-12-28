using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PitchVerdictsController"/>: what each call does, by whom, on a
/// pitch in each state. The lock that serialises two yeses at once is
/// Postgres's and does not run here; the route's scope is held in
/// <c>ScopeRouteMatrixTests</c>.
/// </summary>
public class PitchVerdictsControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AnApproversYes_FilesOnePreApprovedEpicInTheBreakdownColumn()
    {
        var h = await NewAsync();
        var breakdown = await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        var epic = Assert.Single(await h.Db.Issues.AsNoTracking().ToListAsync());
        Assert.Equal("epic", epic.Type);
        Assert.Null(epic.ParentId);
        Assert.Equal(breakdown, epic.StatusId);
        Assert.Equal("a title", epic.Title);
        Assert.Equal("a body", epic.Specification);
        Assert.False(epic.TitleStandIn);
        Assert.False(epic.Design);
        Assert.Equal(PreApprovalLevels.PreApproved, epic.PreApproval);
        Assert.Equal(h.Nathan!.Id, epic.PreApprovalSetBy);

        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.Equal("AER-1", pitch.IssueKey);
        Assert.Equal(Now, pitch.UpdatedAt);
        var verdict = Assert.Single(pitch.Verdicts!);
        Assert.Equal("Nathan", verdict.Actor);
        Assert.False(verdict.ByKey);
        Assert.Equal(PitchCalls.Yes, verdict.Call);
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(1, false)]
    public async Task AYesOnAnOutsidePitch_FilesTheBodyQuotedAsData(int asked, bool saysSo)
    {
        var h = await NewAsync();
        var breakdown = await h.AddBreakdownRowAsync();
        var body = "before ````` after";
        var id = await h.SeedPitchAsync(sourceKind: PitchSourceKinds.Outside, source: "intake", body: body, asked: asked);

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, "worth doing"));

        var epic = Assert.Single(await h.Db.Issues.AsNoTracking().ToListAsync());
        Assert.Equal(PitchSpecification.For(PitchSourceKinds.Outside, "intake", id, body, asked), epic.Specification);
        Assert.StartsWith($"Sent from outside by the source \"intake\" as pitch {id}.", epic.Specification);
        Assert.Contains($"\n``````\n{body}\n``````", epic.Specification);
        Assert.Equal(saysSo, epic.Specification!.EndsWith("\n\nAsked for 14 times."));
        Assert.Equal(saysSo, epic.Specification.Contains("Asked for"));
        Assert.Equal("a title", epic.Title);
        Assert.Equal("worth doing", epic.Description);
        Assert.Equal(PreApprovalLevels.PreApproved, epic.PreApproval);
        Assert.Equal(breakdown, epic.StatusId);
        Assert.Equal(PitchStates.Filed, pitch.State);
    }

    [Fact]
    public async Task YesWithDesign_FilesTheEpicWithTheDesignMarkOn()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.YesDesign));

        var epic = await h.Db.Issues.AsNoTracking().Include(i => i.Events).SingleAsync();
        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.True(epic.Design);
        Assert.Equal(Now, epic.DesignedAt);
        Assert.Single(epic.Events, e => e.Kind == EfHatchIssueEvent.DesignChanged);
    }

    [Fact]
    public async Task APitchFromABrainstorm_FilesAnEpicFiledFromIt()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        await h.SeedIssueAsync(7, "brainstorm");
        var id = await h.SeedPitchAsync(sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        var epic = await h.ReadIssueAsync(pitch.IssueKey!);
        Assert.Equal("AER-7", epic.FiledFromKey);
    }

    [Theory]
    [InlineData("  worth a week  ", "worth a week")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public async Task TheReasonWithAYes_IsTheEpicsDescription(string? reason, string description)
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.Yes, reason);

        Assert.Equal(description, (await h.Db.Issues.AsNoTracking().SingleAsync()).Description);
    }

    [Fact]
    public async Task AYesFromSomebodyWhoMayNotPreApprove_IsRecordedAndFilesNothing()
    {
        var h = await NewAsync(approves: false);
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.Null(pitch.IssueKey);
        Assert.Single(pitch.Verdicts!);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Theory]
    [InlineData(PitchCalls.Yes)]
    [InlineData(PitchCalls.YesDesign)]
    [InlineData(PitchCalls.No)]
    public async Task AKeysVerdict_IsRecordedAndChangesNoState(string call)
    {
        var h = await NewAsync(program: true);
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, call));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        var verdict = Assert.Single(pitch.Verdicts!);
        Assert.True(verdict.ByKey);
        Assert.Equal("a key", verdict.Actor);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AVerdictNamingAnIssue_ReadsBackWithIt()
    {
        var h = await NewAsync(program: true);
        await h.SeedIssueAsync(1, "epic");
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.No, "we have it", sameAsKey: " aer-1 "));

        Assert.Equal("AER-1", Assert.Single(pitch.Verdicts!).SameAsKey);
        Assert.Equal("AER-1", Assert.Single(Value(await h.Read(id)).Verdicts!).SameAsKey);
    }

    [Fact]
    public async Task AVerdictNamingNoIssue_ReadsBackWithNull()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, sameAsKey: "  "));

        Assert.Null(Assert.Single(pitch.Verdicts!).SameAsKey);
    }

    [Theory]
    [InlineData("AER-9", "there is no issue AER-9")]
    [InlineData("nonsense", "\"nonsense\" is not an issue key")]
    public async Task AnIssueThatIsNotThere_Is400NamingItAndNothingIsWritten(string key, string sentence)
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        Assert.Equal(sentence, Refusal(await h.Verdict(id, PitchCalls.No, sameAsKey: key)));
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task AnIssueOutsideTheCallersScope_Is400LikeAMissingOneAndNothingIsWritten()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();
        var other = new EfHatchProject { Key = "HID", Name = "Hidden", CreatedAt = Now, NextIssueNumber = 2 };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var status = await h.Db.Statuses.OrderBy(s => s.SortOrder).FirstAsync();
        h.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = other.Id, Number = 1, Type = "epic", Title = "t", Description = "", StatusId = status.Id, Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal("there is no issue HID-1", Refusal(await h.Verdict(id, PitchCalls.No, sameAsKey: "HID-1", scope: new VisibleProjects(false, new HashSet<int> { h.ProjectId }))));
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Single(Value(await h.Verdict(id, PitchCalls.No, sameAsKey: "HID-1")).Verdicts!);
    }

    [Fact]
    public async Task AKeySayingTheSameThingTwice_LeavesOneRowAndMovesNothing()
    {
        var h = await NewAsync(program: true);
        await h.SeedIssueAsync(1, "epic");
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.No, "we have it", sameAsKey: "AER-1");
        var updated = (await h.Db.Pitches.AsNoTracking().SingleAsync()).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, PitchCalls.No, "we have it", sameAsKey: "AER-1"));

        Assert.Single(pitch.Verdicts!);
        Assert.Single(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Equal(updated, (await h.Db.Pitches.AsNoTracking().SingleAsync()).UpdatedAt);
    }

    [Theory]
    [InlineData(PitchCalls.Yes, "a reason", "AER-1")]
    [InlineData(PitchCalls.No, "a different reason", "AER-1")]
    [InlineData(PitchCalls.No, "a reason", null)]
    public async Task AKeyChangingTheCallTheReasonOrTheIssue_WritesASecondRow(string call, string reason, string? sameAs)
    {
        var h = await NewAsync(program: true);
        await h.SeedIssueAsync(1, "epic");
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.No, "a reason", sameAsKey: "AER-1");
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, call, reason, sameAsKey: sameAs));

        Assert.Equal(2, pitch.Verdicts!.Count);
    }

    [Fact]
    public async Task AKeyGoingBackToAnEarlierCall_WritesARow()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.No);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.Verdict(id, PitchCalls.Yes);
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, PitchCalls.No));

        Assert.Equal(3, pitch.Verdicts!.Count);
    }

    [Fact]
    public async Task APersonsVerdict_IsAlwaysWrittenEvenWhenRepeated()
    {
        var h = await NewAsync(approves: false);
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.Yes, "same");
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, "same"));

        Assert.Equal(2, pitch.Verdicts!.Count);
    }

    [Fact]
    public async Task Agents_CountsEachKeysLatestCallOnce()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.Yes);
        h.Caller.Key = h.KeyNamed("second");
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.Verdict(id, PitchCalls.Yes);
        h.Caller.Key = h.KeyNamed("third");
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, PitchCalls.No));

        Assert.Equal(new PitchAgentsDto(2, 0, 1), pitch.Agents);
    }

    [Fact]
    public async Task Agents_CountsAKeyThatWentFromNoToYesOnceAsAYes()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.No);
        h.Time.Advance(TimeSpan.FromHours(1));
        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, "changed my mind"));

        Assert.Equal(2, pitch.Verdicts!.Count);
        Assert.Equal(new PitchAgentsDto(1, 0, 0), pitch.Agents);
    }

    [Fact]
    public async Task Agents_NeverCountsAPersonsVerdict()
    {
        var h = await NewAsync(approves: false);
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Single(pitch.Verdicts!);
        Assert.Equal(new PitchAgentsDto(0, 0, 0), pitch.Agents);
    }

    [Fact]
    public async Task AKeysYes_StillFilesNothingAndChangesNoState()
    {
        var h = await NewAsync(program: true);
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.Null(pitch.IssueKey);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task APersonsNo_TurnsAWaitingPitchDownAndKeepsItsReason()
    {
        var h = await NewAsync(approves: false);
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.No, "not this year"));

        Assert.Equal(PitchStates.TurnedDown, pitch.State);
        Assert.Equal(Now, pitch.UpdatedAt);
        Assert.Equal("not this year", Assert.Single(pitch.Verdicts!).Reason);
    }

    [Fact]
    public async Task AnApproversYesOnATurnedDownPitch_FilesIt()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();
        await h.Verdict(id, PitchCalls.No);

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.Equal(2, pitch.Verdicts!.Count);
        Assert.Single(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ASecondYes_FilesNoSecondEpicAndIsRecordedOnTheFiledPitch()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();

        var first = Value(await h.Verdict(id, PitchCalls.Yes));
        h.Time.Advance(TimeSpan.FromMinutes(5));
        var second = Value(await h.Verdict(id, PitchCalls.YesDesign));

        Assert.Single(await h.Db.Issues.ToListAsync());
        Assert.Equal(PitchStates.Filed, second.State);
        Assert.Equal(first.IssueKey, second.IssueKey);
        Assert.Equal(2, second.Verdicts!.Count);
        Assert.Equal(Now.AddMinutes(5), second.UpdatedAt);
    }

    [Fact]
    public async Task ANoOnAFiledPitch_LeavesItFiled()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var id = await h.SeedPitchAsync();
        await h.Verdict(id, PitchCalls.Yes);

        var pitch = Value(await h.Verdict(id, PitchCalls.No));

        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.Equal(2, pitch.Verdicts!.Count);
    }

    [Fact]
    public async Task AYesWithNoPlaybookRowForAnEpic_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();

        var result = await h.Verdict(id, PitchCalls.Yes);

        Assert.Equal("AER has no playbook row for an epic - add one on the Playbooks page first", Refusal(result));
        Assert.Empty(await h.Db.Issues.ToListAsync());
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Equal(PitchStates.Waiting, (await h.Db.Pitches.AsNoTracking().SingleAsync()).State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("maybe")]
    public async Task AnUnknownCall_Is400NamingTheThree(string? call)
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();

        var result = await h.Verdict(id, call);

        Assert.Contains("yes, yes_design, no", Refusal(result));
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task AReasonOverItsCap_Is400NamingTheCap()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();

        var result = await h.Verdict(id, PitchCalls.No, new string('x', EfHatchPitchVerdict.MaxReasonLength + 1));

        Assert.Equal("a verdict's reason is at most 500 characters", Refusal(result));
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task APitchThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Verdict(999_999, PitchCalls.No)).Result);
    }

    [Fact]
    public async Task APitchOutsideTheCallersScope_Is404AndNothingIsWritten()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectId + 1 });

        Assert.IsType<NotFoundResult>((await h.Verdict(id, PitchCalls.No, scope: scope)).Result);
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task TheFiledEpicsRead_CarriesThePitchId()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        await h.SeedIssueAsync(1, "epic");
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal(id, (await h.ReadIssueAsync(pitch.IssueKey!)).PitchId);
        Assert.Null((await h.ReadIssueAsync("AER-1")).PitchId);
    }

    // ---- A project with a ladder ----

    /// <summary>Level 2 files nothing, 3 files an epic, 5 files an ambition with the design mark.</summary>
    private static Dictionary<string, LadderLevelDto> Levels() => new()
    {
        ["2"] = new(Name: "Proved"),
        ["3"] = new(Files: LadderFiles.Epic),
        ["5"] = new(Files: LadderFiles.Ambition, Design: true),
    };

    [Fact]
    public async Task ALadderedYes_MakesAnAreaLastWithItsGoalInThePersonsName_AndFilesNoEpic()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(Levels());
        await h.AddAreaAsync("Billing");
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, "go"));

        var area = await h.Db.Areas.AsNoTracking().SingleAsync(a => a.PitchId == id);
        Assert.Equal(("a title", (string?)null, (long?)null, 2), (area.Name, area.Summary, area.ParentId, area.Position));
        Assert.Equal((3, (DateOnly?)null, "Nathan"), (area.GoalLevel!.Value, area.GoalBy, area.CreatedBy));
        Assert.Empty(await h.Db.Issues.ToListAsync());

        var climb = await h.Db.AreaClimbs.AsNoTracking().SingleAsync(c => c.AreaId == area.Id);
        Assert.Equal(((Guid?)h.Nathan!.Id, "Nathan"), (climb.RaisedBy, climb.RaisedByName));

        var events = await h.Db.ProjectEvents.AsNoTracking().Where(e => e.AreaId == area.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(
            [EfHatchProjectEvent.AreaAdded, EfHatchProjectEvent.GoalSet, EfHatchProjectEvent.ClimbStarted],
            events.Select(e => e.Kind));
        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));
        Assert.Contains($"\"pitchId\":{id}", events[0].Payload);

        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.Null(pitch.IssueKey);
        Assert.Equal(new PitchAreaDto(area.Id, "a title"), pitch.Area);
        Assert.True(pitch.HasLadder);
        Assert.Equal(Now, pitch.UpdatedAt);
        Assert.Single(pitch.Verdicts!);
        Assert.Equal(id, (await AreaWrites.ReadOneAsync(h.Db, area.Id, default)).PitchId);
    }

    [Fact]
    public async Task ALadderedYesWithDesign_AimsAtTheLowestLevelThatFilesWithTheMark()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(Levels());
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.YesDesign);

        Assert.Equal(5, (await h.Db.Areas.AsNoTracking().SingleAsync()).GoalLevel);
    }

    [Theory]
    [InlineData(PitchCalls.Yes, LadderFiles.None, false, "AER's ladder has no level that files work, so")]
    [InlineData(PitchCalls.YesDesign, LadderFiles.Epic, false, "AER's ladder has no level that files work with the design mark, so")]
    [InlineData(PitchCalls.YesDesign, LadderFiles.None, true, "AER's ladder has no level that files work with the design mark, so")]
    public async Task ALadderWithoutTheLevelAYesWants_Is400AndNothingIsWritten(string call, string files, bool design, string sentence)
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        await h.AddLadderAsync(new() { ["4"] = new(Name: "Used", Files: files, Design: design ? true : null) });
        var id = await h.SeedPitchAsync();

        Assert.StartsWith(sentence, Refusal(await h.Verdict(id, call)));

        Assert.Empty(await h.Db.Areas.ToListAsync());
        Assert.Empty(await h.Db.Issues.ToListAsync());
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Equal(PitchStates.Waiting, (await h.Read(id)).Value!.State);
    }

    [Fact]
    public async Task AClearedLadder_FilesAnEpicAsBefore()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        await h.AddLadderAsync([]);
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal("AER-1", pitch.IssueKey);
        Assert.Null(pitch.Area);
        Assert.False(pitch.HasLadder);
        Assert.Empty(await h.Db.Areas.ToListAsync());
    }

    [Fact]
    public async Task ASecondYesOnAnAreaPitch_MakesNoSecondAreaAndIsRecorded()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(Levels());
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.Yes);
        var again = Value(await h.Verdict(id, PitchCalls.YesDesign));

        Assert.Equal(3, (await h.Db.Areas.AsNoTracking().SingleAsync()).GoalLevel);
        Assert.Equal(PitchStates.Filed, again.State);
        Assert.Equal(2, again.Verdicts!.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AYesThatMayNotFile_MakesNoArea(bool program, bool approves)
    {
        var h = await NewAsync(program, approves);
        await h.AddLadderAsync(Levels());
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.Empty(await h.Db.Areas.ToListAsync());
    }

    [Fact]
    public async Task ATakenName_IsNumberedByThePitch_WhateverItsCase()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(Levels());
        await h.AddAreaAsync("A Title");
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        Assert.Equal($"a title #{id}", pitch.Area!.Name);
    }

    [Fact]
    public async Task ABatchInALadderedProject_MakesAnAreaEach_AndCountsThemFiled()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(Levels());
        var first = await h.SeedPitchAsync();
        var second = await h.SeedPitchAsync();

        var result = Value(await h.Batch([Item(first, PitchCalls.Yes), Item(second, PitchCalls.YesDesign)]));

        Assert.Equal((2, 0, 0), (result.Filed, result.TurnedDown, result.Recorded));
        Assert.Equal(["a title", $"a title #{second}"], result.Pitches.Select(p => p.Area!.Name));
        Assert.Equal([3, 5], await h.Db.Areas.AsNoTracking().OrderBy(a => a.Position).Select(a => a.GoalLevel!.Value).ToListAsync());
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ABatchWithAYesTheLadderCannotAim_Is400NamingItsPlace_AndNothingIsWritten()
    {
        var h = await NewAsync();
        await h.AddLadderAsync(new() { ["3"] = new(Files: LadderFiles.Epic) });
        var first = await h.SeedPitchAsync();
        var second = await h.SeedPitchAsync();

        var sentence = Refusal(await h.Batch([Item(first, PitchCalls.Yes), Item(second, PitchCalls.YesDesign)]));

        Assert.StartsWith("verdict 2: AER's ladder has no level that files work with the design mark", sentence);
        Assert.Empty(await h.Db.Areas.ToListAsync());
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    // ---- A key's yes on the agent allowance ----

    /// <summary>A key's harness on a laddered project whose owner allows <paramref name="perDay"/> starts a day.</summary>
    private static async Task<(Harness Harness, Guid Owner)> AllowedAsync(int perDay = 1)
    {
        var h = await NewAsync(program: true);
        await h.AddLadderAsync(Levels());
        return (h, await h.AllowAsync(perDay));
    }

    /// <summary>The verdict was written as advice: the pitch waits, and nothing was made or filed.</summary>
    private static async Task AssertAdviceAsync(Harness h, PitchDto pitch)
    {
        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.False(pitch.Verdicts![0].Started);
        Assert.Empty(await h.Db.Areas.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.AreaClimbs.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.Issues.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AKeysYesWithinTheAllowance_StartsThePitch_AsAPersonsYesDoes()
    {
        var (h, owner) = await AllowedAsync();
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes, "worth it"));

        var area = await h.Db.Areas.AsNoTracking().SingleAsync(a => a.PitchId == id);
        Assert.Equal(("a title", 3), (area.Name, area.GoalLevel!.Value));
        Assert.Equal(PitchStates.Filed, pitch.State);
        Assert.Equal(new PitchAreaDto(area.Id, "a title"), pitch.Area);

        var verdict = Assert.Single(pitch.Verdicts!);
        Assert.Equal(("a key", true, true), (verdict.Actor, verdict.ByKey, verdict.Started));

        var climb = await h.Db.AreaClimbs.AsNoTracking().SingleAsync();
        Assert.Equal(((Guid?)owner, "Sam", "a key"), (climb.RaisedBy, climb.RaisedByName, climb.AllowanceKey));

        var events = await h.Db.ProjectEvents.AsNoTracking().Where(e => e.AreaId == area.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.All(events, e => Assert.Equal("a key", e.Actor));
        var goal = JsonDocument.Parse(events.Single(e => e.Kind == EfHatchProjectEvent.GoalSet).Payload!).RootElement;
        Assert.Equal("Sam", goal.GetProperty("onAllowanceOf").GetString());
        Assert.Equal(3, goal.GetProperty("to").GetProperty("level").GetInt32());
    }

    [Fact]
    public async Task AKeysYesWithDesign_AimsAtTheFirstLevelWithTheMark()
    {
        var (h, _) = await AllowedAsync();
        var id = await h.SeedPitchAsync();

        await h.Verdict(id, PitchCalls.YesDesign);

        Assert.Equal(5, (await h.Db.Areas.AsNoTracking().SingleAsync()).GoalLevel);
    }

    [Fact]
    public async Task PastTheAllowance_AKeysYesIsAdvice_UntilADayHasPassed()
    {
        var (h, _) = await AllowedAsync(perDay: 1);
        var first = await h.SeedPitchAsync();
        var second = await h.SeedPitchAsync();
        await h.Verdict(first, PitchCalls.Yes);

        var advised = Value(await h.Verdict(second, PitchCalls.Yes));
        Assert.Equal(PitchStates.Waiting, advised.State);
        Assert.False(Assert.Single(advised.Verdicts!).Started);
        Assert.Single(await h.Db.Areas.AsNoTracking().ToListAsync());

        // Saying it again while there is no room writes nothing.
        h.Time.Advance(TimeSpan.FromHours(23));
        Assert.Single(Value(await h.Verdict(second, PitchCalls.Yes)).Verdicts!);

        h.Time.Advance(TimeSpan.FromHours(1));
        var started = Value(await h.Verdict(second, PitchCalls.Yes));

        Assert.Equal(PitchStates.Filed, started.State);
        Assert.Equal([true, false], started.Verdicts!.Select(v => v.Started));
        Assert.Equal(2, await h.Db.Areas.CountAsync());
    }

    [Fact]
    public async Task AStartInAnotherProject_SpendsNothingHere()
    {
        var (h, _) = await AllowedAsync(perDay: 1);
        var other = new EfHatchProject { Key = "BOR", Name = "Borough", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var elsewhere = new EfHatchPitch
        {
            ProjectId = other.Id, Title = "t", Body = "b", SourceKind = PitchSourceKinds.Person, Source = "ann",
            FiledBy = "ann", State = PitchStates.Filed, CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Add(elsewhere);
        await h.Db.SaveChangesAsync();
        h.Db.Add(new EfHatchPitchVerdict { PitchId = elsewhere.Id, Actor = "a key", ByKey = true, Call = PitchCalls.Yes, At = Now, Started = true });
        await h.Db.SaveChangesAsync();
        var id = await h.SeedPitchAsync();

        Assert.Equal(PitchStates.Filed, Value(await h.Verdict(id, PitchCalls.Yes)).State);
    }

    [Theory]
    [InlineData(PitchSourceKinds.Outside)]
    [InlineData(PitchSourceKinds.Brainstorm)]
    public async Task OnlyAPitchOfTheProjectsOwn_IsStarted(string sourceKind)
    {
        var (h, _) = await AllowedAsync();
        var id = await h.SeedPitchAsync(sourceKind: sourceKind, source: "AER-7");

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        if (sourceKind == PitchSourceKinds.Outside) await AssertAdviceAsync(h, pitch);
        else Assert.Equal(PitchStates.Filed, pitch.State);
    }

    [Fact]
    public async Task ATurnedDownPitch_IsNeverStarted_NorIsANo()
    {
        var (h, _) = await AllowedAsync();
        var down = await h.SeedPitchAsync();
        var waiting = await h.SeedPitchAsync();
        (await h.Db.Pitches.SingleAsync(p => p.Id == down)).State = PitchStates.TurnedDown;
        await h.Db.SaveChangesAsync();

        var yes = Value(await h.Verdict(down, PitchCalls.Yes));
        var no = Value(await h.Verdict(waiting, PitchCalls.No));

        Assert.Equal(PitchStates.TurnedDown, yes.State);
        Assert.Equal(PitchStates.Waiting, no.State);
        Assert.False(Assert.Single(yes.Verdicts!).Started);
        Assert.False(Assert.Single(no.Verdicts!).Started);
        Assert.Empty(await h.Db.Areas.ToListAsync());
    }

    [Theory]
    [InlineData(PitchCalls.Yes, null)]
    [InlineData(PitchCalls.Yes, LadderFiles.None)]
    [InlineData(PitchCalls.YesDesign, LadderFiles.Epic)]
    public async Task WithNoLadderOrNoLevelForTheCall_AKeysYesIsAdvice(string call, string? files)
    {
        var h = await NewAsync(program: true);
        await h.AddBreakdownRowAsync();
        if (files is not null) await h.AddLadderAsync(new() { ["4"] = new(Name: "Used", Files: files) });
        await h.AllowAsync(1);
        var id = await h.SeedPitchAsync();

        await AssertAdviceAsync(h, Value(await h.Verdict(id, call)));
    }

    [Theory]
    [InlineData("nothing set")]
    [InlineData("zero")]
    [InlineData("now an approver")]
    [InlineData("gone")]
    [InlineData("out of scope")]
    public async Task WithoutAnOwnersAllowance_AKeysYesIsAdvice(string why)
    {
        var h = await NewAsync(program: true);
        await h.AddLadderAsync(Levels());
        if (why != "nothing set")
        {
            var owner = await h.AllowAsync(why == "zero" ? 0 : 5);
            if (why == "now an approver")
                (await h.Db.ProjectMembers.SingleAsync(m => m.PersonId == owner)).Role = ProjectMemberRole.Approver;
            if (why == "gone") h.Actors.Live.RemoveAll(a => a.Id == owner);
            if (why == "out of scope")
                h.Db.Add(new EfHatchPersonScope { PersonId = owner, Mode = PersonScopeMode.Some, UpdatedBy = "ann", UpdatedAt = Now });
            await h.Db.SaveChangesAsync();
        }
        var id = await h.SeedPitchAsync();

        await AssertAdviceAsync(h, Value(await h.Verdict(id, PitchCalls.Yes)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLocalPersonsAllowance_HoldsOnlyWithTheWallOff(bool wallOn)
    {
        var h = await NewAsync(program: true);
        h.WallOn = wallOn;
        await h.AddLadderAsync(Levels());
        await h.AllowAsync(1, setter: LocalCaller.PersonId);
        var id = await h.SeedPitchAsync();

        var pitch = Value(await h.Verdict(id, PitchCalls.Yes));

        if (wallOn) await AssertAdviceAsync(h, pitch);
        else
        {
            Assert.Equal(PitchStates.Filed, pitch.State);
            Assert.Equal("Robin", (await h.Db.AreaClimbs.AsNoTracking().SingleAsync()).RaisedByName);
        }
    }

    [Fact]
    public async Task AKeyRepeatingItselfOnAPitchItStarted_WritesNothing()
    {
        var (h, _) = await AllowedAsync(perDay: 5);
        var id = await h.SeedPitchAsync();
        await h.Verdict(id, PitchCalls.Yes, "go");
        var events = await h.Db.ProjectEvents.CountAsync();
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var again = Value(await h.Verdict(id, PitchCalls.Yes, "go"));

        Assert.Single(again.Verdicts!);
        Assert.Equal(Now, again.UpdatedAt);
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Single(await h.Db.Areas.ToListAsync());
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Key)]
    public async Task AKeyRefusedItsCallOnAPitchItFiled_StartsNothing(string sourceKind)
    {
        var (h, _) = await AllowedAsync();
        await h.AddBreakdownRowAsync();
        var (id, issue) = await h.SeedFiledFromAsync(sourceKind);
        await h.ClaimAsync(issue, "a key", Now);

        Assert.StartsWith("you are working AER-7,", Refusal(await h.Verdict(id, PitchCalls.Yes)));

        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Empty(await h.Db.Areas.ToListAsync());
        Assert.Equal(PitchStates.Waiting, (await h.Read(id)).Value!.State);
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Key)]
    public async Task AKeyWorkingTheIssueAPitchWasFiledFrom_IsRefusedItsCall(string sourceKind)
    {
        var h = await NewAsync(program: true);
        var (id, issue) = await h.SeedFiledFromAsync(sourceKind);
        await h.ClaimAsync(issue, "a key", Now);

        var result = await h.Verdict(id, PitchCalls.Yes);

        Assert.Equal("you are working AER-7, which this pitch was filed from, so the call is for another session to give", Refusal(result));
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Key)]
    public async Task AKeyWithNoLiveClaimOnThatIssue_GivesItsCall(string sourceKind)
    {
        var h = await NewAsync(program: true);
        var (id, issue) = await h.SeedFiledFromAsync(sourceKind);

        // Nobody's claim, then this key's own long lapsed.
        Assert.Single(Value(await h.Verdict(id, PitchCalls.Yes)).Verdicts!);
        await h.ClaimAsync(issue, "a key", Now.AddHours(-2));
        Assert.Equal(2, Value(await h.Verdict(id, PitchCalls.No)).Verdicts!.Count);
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Key)]
    public async Task AnotherKeysClaimOnThatIssue_RefusesNothing(string sourceKind)
    {
        var h = await NewAsync(program: true);
        var (id, issue) = await h.SeedFiledFromAsync(sourceKind);
        await h.ClaimAsync(issue, "another key", Now);

        Assert.Single(Value(await h.Verdict(id, PitchCalls.No)).Verdicts!);
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Key)]
    public async Task APersonsCall_IsNeverRefused_WhateverTheyHold(string sourceKind)
    {
        var h = await NewAsync();
        var (id, issue) = await h.SeedFiledFromAsync(sourceKind);
        await h.ClaimAsync(issue, "Nathan", Now);

        Assert.Equal(PitchStates.TurnedDown, Value(await h.Verdict(id, PitchCalls.No)).State);
    }

    // ---- Batch ----

    private static PitchVerdictBatchItemRequest Item(long pitchId, string? call, string? reason = null, string? sameAsKey = null) =>
        new(pitchId, call, reason, sameAsKey);

    [Fact]
    public async Task ThreeNoes_TurnThreePitchesDown_AnsweredInTheOrderSent()
    {
        var h = await NewAsync();
        var a = await h.SeedPitchAsync();
        var b = await h.SeedPitchAsync();
        var c = await h.SeedPitchAsync();

        var result = Value(await h.Batch([Item(c, PitchCalls.No), Item(a, PitchCalls.No, "dup"), Item(b, PitchCalls.No)]));

        Assert.Equal([c, a, b], result.Pitches.Select(p => p.Id));
        Assert.All(result.Pitches, p => Assert.Equal(PitchStates.TurnedDown, p.State));
        Assert.Equal((0, 3, 0), (result.Filed, result.TurnedDown, result.Recorded));
        Assert.Equal(3, await h.Db.PitchVerdicts.CountAsync());
    }

    [Fact]
    public async Task AYesThatFiles_ANo_AndAYesFromSomeoneWhoMayNotPreApprove_CountOneOneOne()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var yes = await h.SeedPitchAsync();
        var no = await h.SeedPitchAsync();
        var other = await h.SeedPitchAsync();

        var result = Value(await h.Batch([Item(yes, PitchCalls.Yes, "go"), Item(no, PitchCalls.No)]));
        Assert.Equal((1, 1, 0), (result.Filed, result.TurnedDown, result.Recorded));
        Assert.Equal([PitchStates.Filed, PitchStates.TurnedDown], result.Pitches.Select(p => p.State));
        Assert.Equal("AER-1", result.Pitches[0].IssueKey);

        // A person who may not pre-approve: the yes is written, the pitch stays waiting.
        var plain = await NewAsync(approves: false);
        var waiting = await plain.SeedPitchAsync();
        var left = Value(await plain.Batch([Item(waiting, PitchCalls.Yes)]));
        Assert.Equal((0, 0, 1), (left.Filed, left.TurnedDown, left.Recorded));
        Assert.Equal(PitchStates.Waiting, left.Pitches.Single().State);
        Assert.Single(await plain.Db.PitchVerdicts.ToListAsync());
        Assert.Equal(PitchStates.Waiting, (await h.Read(other)).Value!.State);
    }

    [Fact]
    public async Task AKey_IsRefusedWith403AndOneSentence()
    {
        var h = await NewAsync(program: true);
        var id = await h.SeedPitchAsync();

        var result = await h.Batch([Item(id, PitchCalls.No)]);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal("a key's call is advice, given one pitch at a time", refused.Value);
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task AnEmptyList_IsOkAndDoesNothing()
    {
        var h = await NewAsync();

        var result = Value(await h.Batch([]));

        Assert.Empty(result.Pitches);
        Assert.Equal((0, 0, 0), (result.Filed, result.TurnedDown, result.Recorded));
        Assert.Equal((0, 0, 0), (Value(await h.Batch(null)).Filed, 0, 0));
    }

    [Fact]
    public async Task AHundredAndOneVerdicts_Is400NamingTheCapAndTheCount()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();

        var sentence = Refusal(await h.Batch(Enumerable.Range(0, 101).Select(_ => Item(id, PitchCalls.No)).ToList()));

        Assert.Contains("100", sentence);
        Assert.Contains("101", sentence);
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task APitchNamedTwice_Is400NamingBothPlaces()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();
        var other = await h.SeedPitchAsync();

        var sentence = Refusal(await h.Batch([Item(id, PitchCalls.No), Item(other, PitchCalls.No), Item(id, PitchCalls.Yes)]));

        Assert.StartsWith("verdict 3: ", sentence);
        Assert.Contains("verdict 1", sentence);
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    [Fact]
    public async Task AVerdictThatFailsItsChecks_Is400NamingItsPlace_AndNothingIsWritten()
    {
        var h = await NewAsync();
        await h.AddBreakdownRowAsync();
        var ids = new[] { await h.SeedPitchAsync(), await h.SeedPitchAsync(), await h.SeedPitchAsync() };

        var bad = new (string Fragment, PitchVerdictBatchItemRequest Item)[]
        {
            ("a call is one of", Item(ids[2], "maybe")),
            ("reason is at most", Item(ids[2], PitchCalls.No, new string('x', EfHatchPitchVerdict.MaxReasonLength + 1))),
            ("is not an issue key", Item(ids[2], PitchCalls.No, null, "nope")),
            ("there is no issue", Item(ids[2], PitchCalls.No, null, "AER-99")),
            ("needs a pitchId", new PitchVerdictBatchItemRequest(null, PitchCalls.No)),
        };

        foreach (var (fragment, item) in bad)
        {
            var sentence = Refusal(await h.Batch([Item(ids[0], PitchCalls.No), Item(ids[1], PitchCalls.Yes), item]));
            Assert.StartsWith("verdict 3: ", sentence);
            Assert.Contains(fragment, sentence);
        }

        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.Empty(await h.Db.Issues.ToListAsync());
        Assert.All(await h.Db.Pitches.ToListAsync(), p => Assert.Equal(PitchStates.Waiting, p.State));
    }

    [Fact]
    public async Task AYesWithNoPlaybookRow_Is400NamingItsPlace_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var first = await h.SeedPitchAsync();
        var second = await h.SeedPitchAsync();

        var sentence = Refusal(await h.Batch([Item(first, PitchCalls.No), Item(second, PitchCalls.Yes)]));

        Assert.StartsWith("verdict 2: AER has no playbook row for an epic", sentence);
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
        Assert.All(await h.Db.Pitches.ToListAsync(), p => Assert.Equal(PitchStates.Waiting, p.State));
    }

    [Fact]
    public async Task APitchOutsideTheCallersScope_IsA404NamingItsPlace_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync();
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectId + 1 });

        var result = await h.Batch([Item(id, PitchCalls.No)], scope);

        var missing = Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.StartsWith("verdict 1: ", missing.Value?.ToString());
        Assert.Empty(await h.Db.PitchVerdicts.ToListAsync());
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public Actor? Nathan { get; init; }

        /// <summary>The people the roster reads: empty, so with the wall off the local person speaks.</summary>
        public AppDbContext AppDb { get; } = RosterSeed.NewAppDb();

        public bool WallOn { get; set; }

        /// <summary>
        /// Gives the project an agent allowance on the authority of an owner: a person of their own unless
        /// <paramref name="setter"/> names one, who the directory then does not list.
        /// </summary>
        public async Task<Guid> AllowAsync(int perDay, Guid? setter = null)
        {
            var owner = setter ?? Actors.AddPerson("Sam").Id;
            Db.Add(new EfHatchProjectMember { ProjectId = ProjectId, PersonId = owner, Role = ProjectMemberRole.Owner, CreatedAt = Now });
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            (project.AgentAllowancePerDay, project.AgentAllowanceSetBy) = (perDay, owner);
            await Db.SaveChangesAsync();
            return owner;
        }

        /// <summary>One verdict through a controller of its own, the way a request gets one.</summary>
        public Task<ActionResult<PitchDto>> Verdict(long id, string? call, string? reason = null, VisibleProjects? scope = null, string? sameAsKey = null)
        {
            var request = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = scope ?? VisibleProjects.Everything };
            var db = new HatchContext(Options, request);
            var controller = new PitchVerdictsController(
                db, Time, Caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, AppDb, WallOn, localName: "Robin"))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            return controller.PostVerdict(id, new PitchVerdictRequest(call, reason, sameAsKey), default);
        }

        /// <summary>One batch through a controller of its own, the way a request gets one.</summary>
        public Task<ActionResult<PitchVerdictBatchResultDto>> Batch(
            IReadOnlyList<PitchVerdictBatchItemRequest>? verdicts, VisibleProjects? scope = null)
        {
            var request = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = scope ?? VisibleProjects.Everything };
            var db = new HatchContext(Options, request);
            var controller = new PitchVerdictsController(
                db, Time, Caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, AppDb, WallOn, localName: "Robin"))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            return controller.PostVerdictBatch(new PitchVerdictBatchRequest(verdicts), default);
        }

        /// <summary>The pitch as a read of its own gives it.</summary>
        public async Task<ActionResult<PitchDto>> Read(long id)
        {
            var db = new HatchContext(Options);
            var controller = new PitchesController(db, Caller, new ProjectAccess(db, Actors), Time, TestClaims.With())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            return await controller.GetPitch(id, default);
        }

        /// <summary>Another key, for a call that two keys make.</summary>
        public EfApiKey KeyNamed(string name) => new() { Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        public async Task<IssueDto> ReadIssueAsync(string key)
        {
            var db = new HatchContext(Options);
            var issues = new IssuesController(db, new RankService(db), Actors, TestClaims.With(), Caller, Time, new ProjectAccess(db, Actors))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            return Value(await issues.GetIssue(key, default));
        }

        /// <summary>A row covering <c>epic</c> from a fresh Breakdown column, whose id is returned.</summary>
        public async Task<int> AddBreakdownRowAsync()
        {
            var breakdown = new EfHatchStatus { Name = "breakdown", SortOrder = 20 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 30 };
            Db.AddRange(breakdown, done);
            await Db.SaveChangesAsync();

            Db.Add(new EfHatchPlaybook
            {
                FromStatusId = breakdown.Id,
                ToStatusId = done.Id,
                Types = "epic",
                Shape = EfHatchPlaybook.AnyShape,
                Prompt = "break it down",
                Model = "sonnet",
                Effort = "high",
                CreatedAt = Now,
                UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
            return breakdown.Id;
        }

        public async Task AddLadderAsync(Dictionary<string, LadderLevelDto> levels)
        {
            Db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = ProjectId, Stages = "{}", Levels = JsonSerializer.Serialize(levels, LadderWrites.Json),
                Version = 1, UpdatedAt = Now, UpdatedBy = "ann",
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A top-level area already in the project, last.</summary>
        public async Task AddAreaAsync(string name)
        {
            Db.Areas.Add(new EfHatchArea
            {
                ProjectId = ProjectId, Position = await Db.Areas.CountAsync() + 1, Name = name,
                CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<long> SeedPitchAsync(
            string sourceKind = PitchSourceKinds.Person, string source = "ann", string body = "a body", int asked = 1)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = ProjectId, Title = "a title", Body = body, SourceKind = sourceKind, Source = source, Asked = asked,
                FiledBy = "ann", State = PitchStates.Waiting, CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1),
            };
            Db.Pitches.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch.Id;
        }

        /// <summary>A pitch filed from AER-7: by the brainstorm it names, or by a key that was working it.</summary>
        public async Task<(long Id, EfHatchIssue Issue)> SeedFiledFromAsync(string sourceKind)
        {
            var brainstorm = sourceKind == PitchSourceKinds.Brainstorm;
            await SeedIssueAsync(7, brainstorm ? "brainstorm" : "task");
            var issue = await Db.Issues.SingleAsync(i => i.Number == 7);
            var id = await SeedPitchAsync(sourceKind: sourceKind, source: brainstorm ? "AER-7" : "a key");
            if (!brainstorm)
            {
                (await Db.Pitches.SingleAsync(p => p.Id == id)).FiledDuringIssueId = issue.Id;
                await Db.SaveChangesAsync();
            }
            return (id, issue);
        }

        /// <summary>A claim on the issue by <paramref name="holder"/>, last heard at <paramref name="at"/>.</summary>
        public async Task ClaimAsync(EfHatchIssue issue, string holder, DateTimeOffset at)
        {
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = holder;
            issue.ClaimedAt = at;
            issue.ClaimHeartbeatAt = at;
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue already on the board, taking <paramref name="number"/> and moving the project past it.</summary>
        public async Task SeedIssueAsync(int number, string type)
        {
            var status = await Db.Statuses.OrderBy(s => s.SortOrder).FirstAsync();
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.NextIssueNumber = number + 1;
            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = ProjectId, Number = number, Type = type, Title = "t", Description = "", StatusId = status.Id, Rank = 1024,
                CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }
    }

    /// <param name="program">The caller is a key.</param>
    /// <param name="approves">Whether the person is an approver on the project.</param>
    private static async Task<Harness> NewAsync(bool program = false, bool approves = true)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        db.AddRange(project, new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        Actor? nathan = null;
        StubCallerIdentity caller;
        if (program)
        {
            caller = new StubCallerIdentity { Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now } };
        }
        else
        {
            nathan = actors.AddPerson("Nathan");
            actors.Principal = nathan;
            actors.Me = nathan;
            if (approves)
            {
                db.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = nathan.Id, Role = ProjectMemberRole.Approver, CreatedAt = Now });
                await db.SaveChangesAsync();
            }
            caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        }

        return new Harness
        {
            Options = options,
            Db = db,
            Time = new FakeTimeProvider(Now),
            ProjectId = project.Id,
            Actors = actors,
            Caller = caller,
            Nathan = nathan,
        };
    }

    internal sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {(result.Result as ObjectResult)?.Value ?? result.Result}");

    /// <summary>The sentence of a <c>400</c>; fails the test on anything else.</summary>
    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString() ?? "";
}
