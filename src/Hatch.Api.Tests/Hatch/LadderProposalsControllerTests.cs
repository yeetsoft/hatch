using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Proposing a change to a ladder: a key files it and changes nothing live, an owner decides it one at a time, and
/// a proposal the ladder has moved past is out of date on the read and cannot be approved.
/// </summary>
public class LadderProposalsControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AKey_FilesAProposalWithAReasonAndATicket_AndTheLadderIsUnchanged()
    {
        var h = await NewAsync();
        var issue = await h.AddIssueAsync("Rework the ladder");

        var filed = Created(await h.Key.ProposeLadder(h.ProjectId, Request("Level 3 needs a name", OneLevel("Spike"), issueKey: "AER-1"), default));

        Assert.Equal("Level 3 needs a name", filed.Reason);
        Assert.Equal("AER-1", filed.IssueKey);
        Assert.Equal("Rework the ladder", filed.IssueTitle);
        Assert.Equal("hatch", filed.Author);
        Assert.Equal(EfHatchLadderProposal.Pending, filed.State);
        Assert.Equal(Now, filed.CreatedAt);
        Assert.Null(filed.DecidedAt);
        Assert.Null(filed.DecidedBy);
        Assert.Equal(0, filed.BasedOnVersion);
        Assert.False(filed.OutOfDate);
        Assert.Equal(OneLevel("Spike"), filed.Proposed);
        Assert.Equal(LadderFile.Write(OneLevel("Spike")), filed.ProposedYaml);
        Assert.Null(filed.Before);
        Assert.Null(filed.BeforeYaml);

        Assert.Empty(await h.Db.ProjectLadders.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
        var events = await h.IssueEventsAsync(issue);
        var proposed = Assert.Single(events);
        Assert.Equal(EfHatchIssueEvent.LadderProposed, proposed.Kind);
        Assert.Equal("hatch", proposed.Actor);
        var payload = JsonDocument.Parse(proposed.Payload!).RootElement;
        Assert.Equal(filed.Id, payload.GetProperty("proposalId").GetInt64());
        Assert.Equal("AER", payload.GetProperty("project").GetString());
        Assert.Equal("Level 3 needs a name", payload.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task AProposal_CanBeFiledAsYaml_AndKeepsTheLadderItWasBasedOn()
    {
        var h = await NewAsync();
        await h.WriteLadderAsync(OneLevel("First"), 0);

        var filed = Created(await h.Key.ProposeLadder(
            h.ProjectId, new LadderProposalRequest("as text", null, 1, null, null, LadderFile.Write(OneLevel("Second"))), default));

        Assert.Equal(1, filed.BasedOnVersion);
        Assert.Equal(OneLevel("Second"), filed.Proposed);
        Assert.Equal(OneLevel("First"), filed.Before);
        Assert.Equal(LadderFile.Write(OneLevel("First")), filed.BeforeYaml);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApprovingOrRejecting_ByAKeyOrSomeoneWhoIsNotAnOwner_IsRefusedAndChangesNothing(bool byKey)
    {
        var h = await NewAsync();
        var filed = await h.FileAsync(OneLevel("Spike"));
        var who = byKey ? h.Key : h.Member;
        var why = byKey
            ? "approving a ladder proposal is an owner's call, not an agent's"
            : "only an owner of AER may decide a ladder proposal";

        var approve = (await who.ApproveProposal(h.ProjectId, filed.Id, default)).Result;
        var reject = (await who.RejectProposal(h.ProjectId, filed.Id, default)).Result;

        var refused = Assert.IsType<ObjectResult>(approve);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(why, refused.Value);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(reject).StatusCode);
        Assert.Equal(EfHatchLadderProposal.Pending, (await h.Db.LadderProposals.AsNoTracking().SingleAsync()).State);
        Assert.Empty(await h.Db.ProjectLadders.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AnOwnersApproval_WritesTheLadderWhole_RaisesTheVersion_AndNamesTheApproverAndTheProposal()
    {
        var h = await NewAsync();
        var issue = await h.AddIssueAsync("Rework the ladder");
        var filed = await h.FileAsync(Full, issueKey: "AER-1");
        h.Time.Advance(TimeSpan.FromHours(1));

        var approved = Value(await h.Owner.ApproveProposal(h.ProjectId, filed.Id, default));

        Assert.Equal(EfHatchLadderProposal.Approved, approved.State);
        Assert.Equal("Nathan", approved.DecidedBy);
        Assert.Equal(Now.AddHours(1), approved.DecidedAt);
        Assert.False(approved.OutOfDate);

        var row = await h.Db.ProjectLadders.AsNoTracking().SingleAsync();
        Assert.Equal(1, row.Version);
        Assert.Equal("Nathan", row.UpdatedBy);
        Assert.Equal(Full, LadderWrites.Read(row));

        var change = Assert.Single(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
        Assert.Equal(EfHatchProjectEvent.LadderChanged, change.Kind);
        var entry = LadderWrites.ReadEntry(change);
        Assert.Equal("Nathan", entry.Actor);
        Assert.Equal(1, entry.Version);
        Assert.Equal(filed.Id, entry.ProposalId);
        Assert.Equal("hatch", entry.ProposalAuthor);
        Assert.Null(entry.Before);
        Assert.Equal(Full, entry.After);

        var events = await h.IssueEventsAsync(issue);
        Assert.Equal([EfHatchIssueEvent.LadderProposed, EfHatchIssueEvent.LadderProposalApproved], events.Select(e => e.Kind));
        Assert.Equal("Nathan", events[1].Actor);
        Assert.Equal(filed.Id, JsonDocument.Parse(events[1].Payload!).RootElement.GetProperty("proposalId").GetInt64());
    }

    [Fact]
    public async Task TwoPendingProposals_ApprovingTheFirstMakesTheSecondOutOfDate_SoItCanOnlyBeRejected()
    {
        var h = await NewAsync();
        await h.WriteLadderAsync(OneLevel("Zero"), 0);
        var first = await h.FileAsync(OneLevel("One"), basedOn: 1);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await h.FileAsync(OneLevel("Two"), basedOn: 1);
        Assert.All(Value(await h.Key.GetProposals(h.ProjectId, null, default)), p => Assert.False(p.OutOfDate));

        Value(await h.Owner.ApproveProposal(h.ProjectId, first.Id, default));

        var read = Value(await h.Key.GetProposal(h.ProjectId, second.Id, default));
        Assert.True(read.OutOfDate);
        Assert.Equal(EfHatchLadderProposal.Pending, read.State);
        var pending = Value(await h.Key.GetProposals(h.ProjectId, null, default));
        Assert.Equal([second.Id], pending.Select(p => p.Id));
        Assert.True(pending[0].OutOfDate);

        var conflict = Assert.IsType<ConflictObjectResult>((await h.Owner.ApproveProposal(h.ProjectId, second.Id, default)).Result);
        Assert.Equal($"the ladder has changed since proposal {second.Id} was made - reject it, or have it made again", conflict.Value);
        Assert.Equal(2, (await h.Db.ProjectLadders.AsNoTracking().SingleAsync()).Version);
        Assert.Equal(OneLevel("One"), LadderWrites.Read(await h.Db.ProjectLadders.AsNoTracking().SingleAsync()));

        var rejected = Value(await h.Owner.RejectProposal(h.ProjectId, second.Id, default));
        Assert.Equal(EfHatchLadderProposal.Rejected, rejected.State);
        Assert.False(rejected.OutOfDate);
        Assert.Equal("Nathan", rejected.DecidedBy);
        Assert.Equal(2, (await h.Db.ProjectLadders.AsNoTracking().SingleAsync()).Version);
    }

    [Fact]
    public async Task AProposalValidWhenFiled_ApprovedAfterTheOnlyEpicRowWasRemoved_IsRefusedWithTheCoverageSentence()
    {
        var h = await NewAsync();
        var row = await h.AddEpicRowAsync();
        var filed = await h.FileAsync(Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic))));
        h.Db.Playbooks.Remove(await h.Db.Playbooks.SingleAsync(p => p.Id == row));
        await h.Db.SaveChangesAsync();

        var result = await h.Owner.ApproveProposal(h.ProjectId, filed.Id, default);

        var body = Assert.IsType<BadRequestObjectResult>(result.Result).Value!;
        var faults = Assert.IsAssignableFrom<IReadOnlyList<string>>(body.GetType().GetProperty("faults")!.GetValue(body));
        Assert.Equal(["level 3 files an epic, and no playbook row in AER covers an epic"], faults);
        Assert.Equal(EfHatchLadderProposal.Pending, (await h.Db.LadderProposals.AsNoTracking().SingleAsync()).State);
        Assert.Empty(await h.Db.ProjectLadders.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task ARejection_MarksTheProposalAndWritesAnEventOnTheTicket_AndLeavesTheLadderAlone()
    {
        var h = await NewAsync();
        var issue = await h.AddIssueAsync("Rework the ladder");
        var filed = await h.FileAsync(OneLevel("Spike"), issueKey: "AER-1");

        var rejected = Value(await h.Owner.RejectProposal(h.ProjectId, filed.Id, default));

        Assert.Equal(EfHatchLadderProposal.Rejected, rejected.State);
        Assert.Equal("Nathan", rejected.DecidedBy);
        Assert.Equal(Now, rejected.DecidedAt);
        Assert.Empty(await h.Db.ProjectLadders.AsNoTracking().ToListAsync());
        Assert.Empty(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
        var events = await h.IssueEventsAsync(issue);
        Assert.Equal([EfHatchIssueEvent.LadderProposed, EfHatchIssueEvent.LadderProposalRejected], events.Select(e => e.Kind));
        Assert.Equal(filed.Id, JsonDocument.Parse(events[1].Payload!).RootElement.GetProperty("proposalId").GetInt64());
    }

    [Fact]
    public async Task AProposalThatIsNotPending_CannotBeDecidedAgain()
    {
        var h = await NewAsync();
        var approved = await h.FileAsync(OneLevel("One"));
        Value(await h.Owner.ApproveProposal(h.ProjectId, approved.Id, default));
        var rejected = await h.FileAsync(OneLevel("Two"), basedOn: 1);
        Value(await h.Owner.RejectProposal(h.ProjectId, rejected.Id, default));

        foreach (var (id, state) in new[] { (approved.Id, "approved"), (rejected.Id, "rejected") })
        {
            var approve = Assert.IsType<ConflictObjectResult>((await h.Owner.ApproveProposal(h.ProjectId, id, default)).Result);
            var reject = Assert.IsType<ConflictObjectResult>((await h.Owner.RejectProposal(h.ProjectId, id, default)).Result);
            Assert.Equal($"proposal {id} is already {state}", approve.Value);
            Assert.Equal($"proposal {id} is already {state}", reject.Value);
        }

        Assert.Equal(1, (await h.Db.ProjectLadders.AsNoTracking().SingleAsync()).Version);
        Assert.Single(await h.Db.ProjectEvents.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task ABlankReason_IsABadRequest(string? reason)
    {
        var h = await NewAsync();

        var result = await h.Key.ProposeLadder(h.ProjectId, Request(reason, OneLevel("Spike")), default);

        Assert.Equal("a proposal needs a reason", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AReasonThatIsTooLong_IsABadRequest()
    {
        var h = await NewAsync();

        var result = await h.Key.ProposeLadder(
            h.ProjectId, Request(new string('x', EfHatchComment.MaxBodyLength + 1), OneLevel("Spike")), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData("AER-99")]
    [InlineData("nonsense")]
    public async Task ATicketThatDoesNotExist_IsNotFound(string issueKey)
    {
        var h = await NewAsync();

        var result = await h.Key.ProposeLadder(h.ProjectId, Request("why", OneLevel("Spike"), issueKey: issueKey), default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AProjectThatCannotBeSeen_AndAList_AreNotFound()
    {
        var h = await NewAsync();
        var list = await h.AddProjectAsync("LST", ProjectKinds.List);

        foreach (var id in new[] { 9999, list })
        {
            Assert.IsType<NotFoundResult>((await h.Key.ProposeLadder(id, Request("why", OneLevel("Spike")), default)).Result);
            Assert.IsType<NotFoundResult>((await h.Key.GetProposals(id, null, default)).Result);
            Assert.IsType<NotFoundResult>((await h.Key.GetProposal(id, 1, default)).Result);
            Assert.IsType<NotFoundResult>((await h.Owner.ApproveProposal(id, 1, default)).Result);
            Assert.IsType<NotFoundResult>((await h.Owner.RejectProposal(id, 1, default)).Result);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ABodyWithBothShapesOrNeither_IsABadRequest(bool fields, bool yaml)
    {
        var h = await NewAsync();

        var result = await h.Key.ProposeLadder(
            h.ProjectId, new LadderProposalRequest("why", null, 0, fields ? [] : null, null, yaml ? "" : null), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AProposalBasedOnAVersionThatIsNotCurrent_IsAConflict()
    {
        var h = await NewAsync();
        await h.WriteLadderAsync(OneLevel("First"), 0);

        var result = await h.Key.ProposeLadder(h.ProjectId, Request("why", OneLevel("Second"), basedOn: 0), default);

        Assert.Equal(LadderWrites.Stale, Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AProposalWithFaults_AnswersAllOfThemAndFilesNothing()
    {
        var h = await NewAsync();

        var result = await h.Key.ProposeLadder(h.ProjectId, Request("why", Ladder(
            ("10", new LadderLevelDto(Name: "x")),
            ("2", new LadderLevelDto(Name: new string('x', 41))),
            ("3", new LadderLevelDto(Files: "launch")))), default);

        var body = Assert.IsType<BadRequestObjectResult>(result.Result).Value!;
        var faults = Assert.IsAssignableFrom<IReadOnlyList<string>>(body.GetType().GetProperty("faults")!.GetValue(body));
        Assert.Equal(3, faults.Count);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProposalThatChangesNothing_IsABadRequest(bool aLadderIsHeld)
    {
        var h = await NewAsync();
        if (aLadderIsHeld) await h.WriteLadderAsync(OneLevel("Same"), 0);

        var result = await h.Key.ProposeLadder(
            h.ProjectId, Request("why", aLadderIsHeld ? OneLevel("  Same  ") : Ladder(), basedOn: aLadderIsHeld ? 1 : 0), default);

        Assert.Contains("it changes nothing", Assert.IsType<BadRequestObjectResult>(result.Result).Value as string);
        Assert.Empty(await h.Db.LadderProposals.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AProposalOfAnotherProject_IsNotFoundThroughThisOne()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("BOB");
        var filed = Created(await h.Key.ProposeLadder(other, Request("why", OneLevel("Spike")), default));

        Assert.IsType<NotFoundResult>((await h.Key.GetProposal(h.ProjectId, filed.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Owner.ApproveProposal(h.ProjectId, filed.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Owner.RejectProposal(h.ProjectId, filed.Id, default)).Result);
        Assert.Empty(Value(await h.Key.GetProposals(h.ProjectId, "all", default)));
        Assert.Single(Value(await h.Key.GetProposals(other, null, default)));
        Assert.Equal(EfHatchLadderProposal.Pending, (await h.Db.LadderProposals.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task ADeletedTicket_LeavesTheProposalStanding_WithNoIssueId()
    {
        var h = await NewAsync();
        var issue = await h.AddIssueAsync("Rework the ladder");
        var filed = await h.FileAsync(OneLevel("Spike"), issueKey: "AER-1");

        await using (var deleting = new HatchContext(h.Options))
        {
            await deleting.LadderProposals.SingleAsync();
            deleting.Issues.Remove(await deleting.Issues.SingleAsync(i => i.Id == issue));
            await deleting.SaveChangesAsync();
        }

        Assert.Null((await h.Db.LadderProposals.AsNoTracking().SingleAsync()).IssueId);
        var read = Value(await h.Key.GetProposal(h.ProjectId, filed.Id, default));
        Assert.Null(read.IssueKey);
        Assert.Null(read.IssueTitle);

        var approved = Value(await h.Owner.ApproveProposal(h.ProjectId, filed.Id, default));
        Assert.Equal(EfHatchLadderProposal.Approved, approved.State);
        Assert.Equal(1, (await h.Db.ProjectLadders.AsNoTracking().SingleAsync()).Version);
    }

    [Fact]
    public async Task AProposalWithNoTicket_WritesNoIssueEvents()
    {
        var h = await NewAsync();
        var issue = await h.AddIssueAsync("Rework the ladder");
        var filed = await h.FileAsync(OneLevel("Spike"));

        Value(await h.Owner.RejectProposal(h.ProjectId, filed.Id, default));

        Assert.Empty(await h.IssueEventsAsync(issue));
    }

    [Fact]
    public async Task TheList_TakesAStateAndIsOldestFirst()
    {
        var h = await NewAsync();
        var first = await h.FileAsync(OneLevel("One"));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await h.FileAsync(OneLevel("Two"));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var third = await h.FileAsync(OneLevel("Three"));
        Value(await h.Owner.RejectProposal(h.ProjectId, second.Id, default));
        Value(await h.Owner.ApproveProposal(h.ProjectId, third.Id, default));

        async Task<long[]> IdsAsync(string? state) => Value(await h.Key.GetProposals(h.ProjectId, state, default)).Select(p => p.Id).ToArray();

        Assert.Equal([first.Id], await IdsAsync(null));
        Assert.Equal([first.Id], await IdsAsync("pending"));
        Assert.Equal([second.Id], await IdsAsync("rejected"));
        Assert.Equal([third.Id], await IdsAsync("approved"));
        Assert.Equal([first.Id, second.Id, third.Id], await IdsAsync("all"));
        Assert.IsType<BadRequestObjectResult>((await h.Key.GetProposals(h.ProjectId, "waiting", default)).Result);
    }

    [Fact]
    public async Task AnApprovedOrRejectedProposal_IsNeverOutOfDate()
    {
        var h = await NewAsync();
        var first = await h.FileAsync(OneLevel("One"));
        var second = await h.FileAsync(OneLevel("Two"));
        Value(await h.Owner.ApproveProposal(h.ProjectId, first.Id, default));
        Value(await h.Owner.RejectProposal(h.ProjectId, second.Id, default));

        var all = Value(await h.Key.GetProposals(h.ProjectId, "all", default));

        Assert.All(all, p => Assert.False(p.OutOfDate));
    }

    private static readonly LadderDto Full = new(
        new Dictionary<string, string> { [LadderStages.Concept] = "Sketch", [LadderStages.Live] = "Shipped" },
        new Dictionary<string, LadderLevelDto>
        {
            ["3"] = new(
                Name: "Spike", Meaning: "The hard part works.", Brief: "Prove the risky part first.",
                Capabilities: [new LadderCapabilityDto("Spiked", "A spike answers the question", "Run it")]),
            ["7"] = new(Name: "In use", PreApproved: true),
        });

    private static LadderDto Ladder(params (string Key, LadderLevelDto Level)[] levels) =>
        new(new Dictionary<string, string>(), levels.ToDictionary(l => l.Key, l => l.Level));

    private static LadderDto OneLevel(string name) => Ladder(("3", new LadderLevelDto(Name: name)));

    private static LadderProposalRequest Request(string? reason, LadderDto ladder, string? issueKey = null, int basedOn = 0) =>
        new(reason, issueKey, basedOn, new Dictionary<string, string>(ladder.Stages), new Dictionary<string, LadderLevelDto>(ladder.Levels), null);

    private static T Value<T>(ActionResult<T> result)
    {
        Assert.Null(result.Result);
        return result.Value!;
    }

    private static LadderProposalDto Created(ActionResult<LadderProposalDto> result)
    {
        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        return Assert.IsType<LadderProposalDto>(created.Value);
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var time = new FakeTimeProvider(Now);

        var ownerActors = new StubActorDirectory();
        var nathan = ownerActors.AddPerson("Nathan");
        ownerActors.Me = ownerActors.Principal = nathan;
        var memberActors = new StubActorDirectory();
        var bo = memberActors.AddPerson("Bo");
        memberActors.Me = memberActors.Principal = bo;
        var keyActors = new StubActorDirectory();

        LadderProposalsController Controller(StubActorDirectory actors, ICallerIdentity caller)
        {
            var context = new HatchContext(options);
            return new LadderProposalsController(
                context, time, caller, new ProjectAccess(context, actors), new Dispatch(context, actors, TestClaims.With(), time),
                NullLogger<LadderProposalsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
        }

        var db = new HatchContext(options);
        var harness = new Harness
        {
            Db = db,
            Options = options,
            Time = time,
            Key = Controller(keyActors, new StubCaller("hatch", null)),
            Owner = Controller(ownerActors, new StubCaller("Nathan", nathan.Id)),
            Member = Controller(memberActors, new StubCaller("Bo", bo.Id)),
            OwnerId = nathan.Id,
            MemberId = bo.Id,
        };
        harness.ProjectId = await harness.AddProjectAsync("AER");
        return harness;
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required LadderProposalsController Key { get; init; }
        public required LadderProposalsController Owner { get; init; }
        public required LadderProposalsController Member { get; init; }
        public required Guid OwnerId { get; init; }
        public required Guid MemberId { get; init; }
        public int ProjectId { get; set; }

        private int issues;

        /// <summary>A project Nathan owns and Bo belongs to without owning.</summary>
        public async Task<int> AddProjectAsync(string key, string kind = ProjectKinds.Board)
        {
            var project = new EfHatchProject { Key = key, Name = key, Kind = kind, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = project.Id, PersonId = OwnerId, Role = ProjectMemberRole.Owner, CreatedAt = Now,
            });
            Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = project.Id, PersonId = MemberId, Role = ProjectMemberRole.Member, CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>A ticket in AER, numbered 1, 2 and so on; answers its id.</summary>
        public async Task<long> AddIssueAsync(string title)
        {
            var status = await Db.Statuses.FirstOrDefaultAsync() ?? Db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 20 }).Entity;
            await Db.SaveChangesAsync();
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId, Number = ++issues, Type = "task", Title = title, Description = "", StatusId = status.Id,
                Rank = 1, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue.Id;
        }

        /// <summary>The one row that covers an epic; answers its id.</summary>
        public async Task<int> AddEpicRowAsync()
        {
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
            Db.AddRange(todo, doing);
            await Db.SaveChangesAsync();
            var row = new EfHatchPlaybook
            {
                FromStatusId = todo.Id, ToStatusId = doing.Id, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
                Prompt = "weave", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Playbooks.Add(row);
            await Db.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>An owner's own write, through the one code path both routes share.</summary>
        public async Task WriteLadderAsync(LadderDto ladder, int basedOn)
        {
            await using var context = new HatchContext(Options);
            var project = await context.Projects.SingleAsync(p => p.Id == ProjectId);
            Assert.True(await LadderWrites.WriteAsync(context, project, ladder, basedOn, "Nathan", Now, null, default));
        }

        /// <summary>A pending proposal from a key.</summary>
        public async Task<LadderProposalDto> FileAsync(LadderDto ladder, string? issueKey = null, int basedOn = 0)
        {
            var result = await Key.ProposeLadder(ProjectId, Request("why", ladder, issueKey, basedOn), default);
            return Created(result);
        }

        public async Task<List<EfHatchIssueEvent>> IssueEventsAsync(long issueId) =>
            await Db.IssueEvents.AsNoTracking().Where(e => e.IssueId == issueId).OrderBy(e => e.Id).ToListAsync();
    }

    /// <summary>Nathan, Bo, or the key an agent carries.</summary>
    private sealed class StubCaller(string name, Guid? personId) : ICallerIdentity
    {
        private readonly EfPerson? person = personId is { } id ? new EfPerson { Id = id, Name = name, CreatedAt = Now, UpdatedAt = Now } : null;

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(personId);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(personId is null);

        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(name);
    }
}
