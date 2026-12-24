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
/// The ladder routes: the round trip as fields and as YAML, who may write, every refusal leaving the two tables
/// alone, the one event a change writes, and the history read off those events.
/// </summary>
public class ProjectLadderControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Get_WhereNoneWasWritten_IsAnEmptyLadderAtVersionZero()
    {
        var h = await NewAsync();

        var ladder = Value(await h.Ladder.GetLadder(h.ProjectId, default));

        Assert.Equal(0, ladder.Version);
        Assert.Empty(ladder.Stages);
        Assert.Empty(ladder.Levels);
        Assert.Equal("", ladder.Yaml);
        Assert.Null(ladder.UpdatedAt);
        Assert.Null(ladder.UpdatedBy);
    }

    [Fact]
    public async Task Put_AsFieldsAndAsYaml_StoreTheSameLadderAndTheSameText()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("BOB");

        var asFields = Value(await h.PutAsync(Fields(0, Full)));
        var asYaml = Value(await h.Ladder.PutLadder(other, new ProjectLadderWriteRequest(0, null, null, asFields.Yaml), default));

        Assert.Equal(1, asFields.Version);
        Assert.Equal("Nathan", asFields.UpdatedBy);
        Assert.Equal(Now, asFields.UpdatedAt);
        Assert.Equal(Full, new LadderDto(asFields.Stages, asFields.Levels));
        Assert.Equal(Full, new LadderDto(asYaml.Stages, asYaml.Levels));
        Assert.Equal(asFields.Yaml, asYaml.Yaml);
        Assert.Equal(LadderFile.Write(Full), asFields.Yaml);

        var read = Value(await h.Ladder.GetLadder(h.ProjectId, default));
        Assert.Equal(Full, new LadderDto(read.Stages, read.Levels));
        Assert.Equal(asFields.Yaml, read.Yaml);
    }

    [Theory]
    [InlineData(true, "a project's ladder is an owner's to set, not an agent's")]
    [InlineData(false, "only an owner of AER may set its ladder")]
    public async Task Put_ByAKeyOrSomeoneWhoIsNotAnOwner_IsRefusedAndWritesNothing(bool program, string why)
    {
        var h = await NewAsync(program, owner: false);

        var result = (await h.PutAsync(Fields(0, Full))).Result;

        var refused = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(why, refused.Value);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task AProjectTheCallerCannotSee_AndAList_AreNotFound()
    {
        var h = await NewAsync();
        var list = await h.AddProjectAsync("LST", ProjectKinds.List);

        foreach (var id in new[] { 9999, list })
        {
            Assert.IsType<NotFoundResult>((await h.Ladder.GetLadder(id, default)).Result);
            Assert.IsType<NotFoundResult>((await h.Ladder.PutLadder(id, Fields(0, Full), default)).Result);
            Assert.IsType<NotFoundResult>((await h.Ladder.GetHistory(id, null, default)).Result);
        }

        await h.AssertNothingWrittenAsync();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Put_WithBothShapesOrNeither_IsABadRequest(bool fields, bool yaml)
    {
        var h = await NewAsync();

        var request = new ProjectLadderWriteRequest(0, fields ? [] : null, null, yaml ? "" : null);

        Assert.IsType<BadRequestObjectResult>((await h.PutAsync(request)).Result);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Put_YamlThatDoesNotParse_NamesTheLine()
    {
        var h = await NewAsync();

        var result = await h.PutAsync(new ProjectLadderWriteRequest(0, null, null, "levels:\n  3:\n    nam: x\n"));

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"nam\" is not a field of a level (line 3)", refused.Value);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Put_WithThreeFaults_AnswersAllThreeAndWritesNothing()
    {
        var h = await NewAsync();
        Value(await h.PutAsync(Fields(0, OneLevel("Before"))));

        var result = await h.PutAsync(Fields(1, Ladder(
            ("10", new LadderLevelDto(Name: "x")),
            ("2", new LadderLevelDto(Name: new string('x', 41))),
            ("3", new LadderLevelDto(Files: "launch")))));

        Assert.Equal(3, Faults(result).Count);
        var read = Value(await h.Ladder.GetLadder(h.ProjectId, default));
        Assert.Equal(1, read.Version);
        Assert.Equal("Before", read.Levels["3"].Name);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task Put_ALevelFilingAnEpicWithNoRowForOne_NamesTheLevelAndTheType()
    {
        var h = await NewAsync();

        var result = await h.PutAsync(Fields(0, Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic)))));

        Assert.Equal(["level 3 files an epic, and no playbook row in AER covers an epic"], Faults(result));
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Put_OnARepoSourcedProject_CountsTheFilesOwnRow()
    {
        var h = await NewAsync();
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        h.Db.AddRange(todo, doing);
        await h.Db.SaveChangesAsync();
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.RepoSourced = true;
        h.Db.Add(new EfHatchProjectRepository
        {
            ProjectId = h.ProjectId, Remote = "https://example.com/o/r", Canonical = "example.com/o/r",
            BaseBranch = "main", SortOrder = 1, CreatedAt = Now,
        });
        h.Db.PlaybookFiles.Add(new EfHatchPlaybookFile
        {
            Remote = "https://example.com/o/r", Canonical = "example.com/o/r", Trunk = "main", Sha = new string('a', 40),
            State = EfHatchPlaybookFile.ParsedState, Hash = new string('b', 64), CheckedAt = Now, Runner = "host:/checkout",
            CheckedBy = "runner",
            Rows = EfHatchPlaybookFile.WriteRows(
                [new PlaybookFileRow(todo.Id, doing.Id, ["epic"], EfHatchPlaybook.AnyShape, "weave", "sonnet", "high", null, null, [], false)]),
        });
        await h.Db.SaveChangesAsync();

        var written = Value(await h.PutAsync(Fields(0, Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic))))));

        Assert.Equal(1, written.Version);
    }

    [Fact]
    public async Task AChange_WritesOneEventWithBeforeAndAfter_AndTheSameLadderAgainWritesNone()
    {
        var h = await NewAsync();

        Value(await h.PutAsync(Fields(0, OneLevel("First"))));
        h.Time.Advance(TimeSpan.FromHours(1));
        Value(await h.PutAsync(Fields(1, OneLevel("Second"))));
        h.Time.Advance(TimeSpan.FromHours(1));
        var again = Value(await h.PutAsync(Fields(2, OneLevel("  Second  "))));

        Assert.Equal(2, again.Version);
        Assert.Equal(Now.AddHours(1), again.UpdatedAt);
        var history = Value(await h.Ladder.GetHistory(h.ProjectId, null, default));
        Assert.Equal([2, 1], history.Select(e => e.Version));
        Assert.Equal("Nathan", history[0].Actor);
        Assert.Equal(Now.AddHours(1), history[0].At);
        Assert.Equal(OneLevel("First"), history[0].Before);
        Assert.Equal(OneLevel("Second"), history[0].After);
        Assert.Null(history[0].ProposalId);
        Assert.Null(history[0].ProposalAuthor);
        Assert.Null(history[1].Before);
        Assert.All(await h.Db.ProjectEvents.ToListAsync(), e =>
        {
            Assert.Equal(EfHatchProjectEvent.LadderChanged, e.Kind);
            Assert.Null(e.AreaId);
            Assert.Null(e.CapabilityId);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Put_FromAVersionThatIsNotCurrent_IsAConflict(int basedOn)
    {
        var h = await NewAsync();
        Value(await h.PutAsync(Fields(0, OneLevel("First"))));

        var result = await h.PutAsync(Fields(basedOn, OneLevel("Second")));

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("the ladder has changed since it was read - reload", conflict.Value);
        Assert.Equal("First", Value(await h.Ladder.GetLadder(h.ProjectId, default)).Levels["3"].Name);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task AWriteThatLosesTheRace_AnswersFalse()
    {
        var h = await NewAsync();
        Value(await h.PutAsync(Fields(0, OneLevel("First"))));
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        await using var loser = new HatchContext(h.Options);
        await loser.ProjectLadders.SingleAsync(); // holds version 1
        Value(await h.PutAsync(Fields(1, OneLevel("Second"))));

        var written = await LadderWrites.WriteAsync(loser, project, OneLevel("Third"), 1, "Bo", Now, null, default);

        Assert.False(written);
    }

    [Fact]
    public async Task AWriteFromAVersionThatHasMoved_AnswersFalse()
    {
        var h = await NewAsync();
        Value(await h.PutAsync(Fields(0, OneLevel("First"))));
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        await using var later = new HatchContext(h.Options);

        var written = await LadderWrites.WriteAsync(later, project, OneLevel("Second"), 0, "Bo", Now, null, default);

        Assert.False(written);
        Assert.Equal(1, await later.ProjectEvents.CountAsync());
    }

    [Fact]
    public async Task AnEmptyLadder_ClearsItAndKeepsTheRow()
    {
        var h = await NewAsync();
        Value(await h.PutAsync(Fields(0, Full)));

        var cleared = Value(await h.PutAsync(new ProjectLadderWriteRequest(1, null, null, "")));

        Assert.Equal(2, cleared.Version);
        Assert.Empty(cleared.Stages);
        Assert.Empty(cleared.Levels);
        Assert.Equal("", cleared.Yaml);
        Assert.Equal(2, (await h.Db.ProjectLadders.AsNoTracking().SingleAsync()).Version);
        var newest = Value(await h.Ladder.GetHistory(h.ProjectId, 1, default)).Single();
        Assert.Equal(Full, newest.Before);
        Assert.Null(newest.After);
    }

    [Fact]
    public async Task AnEmptyLadder_WhereNoneWasWritten_WritesNothing()
    {
        var h = await NewAsync();

        var answer = Value(await h.PutAsync(new ProjectLadderWriteRequest(0, [], [], null)));

        Assert.Equal(0, answer.Version);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Put_ANullLevel_SaysNothing()
    {
        var h = await NewAsync();

        var answer = Value(await h.PutAsync(new ProjectLadderWriteRequest(
            0, null, new() { ["3"] = null!, ["4"] = new(Capabilities: [null!]) }, null)));

        Assert.Empty(answer.Levels);
    }

    [Fact]
    public async Task History_IsNewestFirst_AndTakesALimit()
    {
        var h = await NewAsync();
        for (var version = 0; version < 25; version++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            Value(await h.PutAsync(Fields(version, OneLevel($"Name {version}"))));
        }

        var byDefault = Value(await h.Ladder.GetHistory(h.ProjectId, null, default));
        var three = Value(await h.Ladder.GetHistory(h.ProjectId, 3, default));
        var all = Value(await h.Ladder.GetHistory(h.ProjectId, 1000, default));

        Assert.Equal(20, byDefault.Count);
        Assert.Equal([25, 24, 23], three.Select(e => e.Version));
        Assert.Equal(25, all.Count);
        Assert.IsType<BadRequestObjectResult>((await h.Ladder.GetHistory(h.ProjectId, 0, default)).Result);
    }

    [Fact]
    public async Task History_AnswersNoMoreThanAHundred()
    {
        var h = await NewAsync();
        for (var version = 0; version < 101; version++)
            Value(await h.PutAsync(Fields(version, OneLevel($"Name {version}"))));

        var history = Value(await h.Ladder.GetHistory(h.ProjectId, 1000, default));

        Assert.Equal(100, history.Count);
        Assert.Equal(101, history[0].Version);
    }

    [Fact]
    public async Task ALadderChange_LeavesAnAreasHistoryAlone()
    {
        var h = await NewAsync();
        var area = new EfHatchArea
        {
            ProjectId = h.ProjectId, Name = "Alerts", Position = 1, CreatedBy = "Nathan", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Areas.Add(area);
        await h.Db.SaveChangesAsync();
        h.Db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = h.ProjectId, AreaId = area.Id, Actor = "Nathan", Kind = EfHatchProjectEvent.AreaAdded, At = Now,
        });
        await h.Db.SaveChangesAsync();

        Value(await h.PutAsync(Fields(0, Full)));

        var events = Value(await new AreasController(h.Db, new StubActorDirectory(), h.Caller, h.Time).GetEvents(area.Id, default));
        Assert.Equal([EfHatchProjectEvent.AreaAdded], events.Select(e => e.Kind));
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

    private static ProjectLadderWriteRequest Fields(int basedOn, LadderDto ladder) =>
        new(basedOn, new Dictionary<string, string>(ladder.Stages), new Dictionary<string, LadderLevelDto>(ladder.Levels), null);

    private static T Value<T>(ActionResult<T> result)
    {
        Assert.Null(result.Result);
        return result.Value!;
    }

    private static IReadOnlyList<string> Faults(ActionResult<ProjectLadderDto> result)
    {
        var body = Assert.IsType<BadRequestObjectResult>(result.Result).Value!;
        return Assert.IsAssignableFrom<IReadOnlyList<string>>(body.GetType().GetProperty("faults")!.GetValue(body));
    }

    private static async Task<Harness> NewAsync(bool program = false, bool owner = true)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();
        var nathan = actors.AddPerson("Nathan");
        if (!program) actors.Me = actors.Principal = nathan;

        var caller = new StubCaller(program);
        var dispatch = new Dispatch(db, actors, TestClaims.With(), time);
        var harness = new Harness
        {
            Db = db,
            Options = options,
            Time = time,
            Caller = caller,
            Person = nathan,
            Owner = owner,
            Ladder = new ProjectLadderController(
                db, time, caller, new ProjectAccess(db, actors), dispatch, NullLogger<ProjectLadderController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
        };
        harness.ProjectId = await harness.AddProjectAsync("AER");
        return harness;
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required ICallerIdentity Caller { get; init; }
        public required Actor Person { get; init; }
        public required bool Owner { get; init; }
        public required ProjectLadderController Ladder { get; init; }
        public int ProjectId { get; set; }

        /// <summary>A project, owned by the harness's person unless it was built without an owner.</summary>
        public async Task<int> AddProjectAsync(string key, string kind = ProjectKinds.Board)
        {
            var project = new EfHatchProject { Key = key, Name = key, Kind = kind, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();

            if (Owner)
            {
                Db.ProjectMembers.Add(new EfHatchProjectMember
                {
                    ProjectId = project.Id, PersonId = Person.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now,
                });
                await Db.SaveChangesAsync();
            }

            return project.Id;
        }

        public Task<ActionResult<ProjectLadderDto>> PutAsync(ProjectLadderWriteRequest request) =>
            Ladder.PutLadder(ProjectId, request, default);

        public async Task AssertNothingWrittenAsync()
        {
            Assert.Empty(await Db.ProjectLadders.AsNoTracking().ToListAsync());
            Assert.Empty(await Db.ProjectEvents.AsNoTracking().ToListAsync());
        }
    }

    /// <summary>Nathan, or the key an agent carries.</summary>
    private sealed class StubCaller(bool program) : ICallerIdentity
    {
        private readonly EfPerson person = new() { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(program ? null : person.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(program ? null : person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(program);

        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(program ? "hatch" : person.Name);
    }
}
