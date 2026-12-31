using Hatch.Api.Common;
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
/// A project's question clock: how long an easy and a hard question wait
/// before the board settles them, and what level they settle to. Only an owner
/// writes it, never a key, and nothing acts on it yet.
/// </summary>
public class ProjectQuestionClockTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static ProjectQuestionClockWriteRequest Clock(int? easy, int? hard, string? level) => new(easy, hard, level);

    [Fact]
    public async Task AFreshProject_StartsWithNothingSet()
    {
        var h = await NewAsync();

        var created = await CreateAsync(h);

        Assert.Null(created.QuestionClockEasyMinutes);
        Assert.Null(created.QuestionClockHardMinutes);
        Assert.Null(created.QuestionClockLevel);
        Assert.Null(created.QuestionClockBy);
        Assert.Null(created.QuestionClockAt);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Null(read.QuestionClockEasyMinutes);
        Assert.Null(read.QuestionClockHardMinutes);
        Assert.Null(read.QuestionClockLevel);
    }

    [Fact]
    public async Task AnOwnerSettingTheClock_ReadsItBackWithWhoAndWhen()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default));

        Assert.Equal(60, written.QuestionClockEasyMinutes);
        Assert.Equal(1440, written.QuestionClockHardMinutes);
        Assert.Equal(QuestionLevels.BuildName, written.QuestionClockLevel);
        Assert.Equal(h.Nathan.Name, written.QuestionClockBy);
        Assert.Equal(Now, written.QuestionClockAt);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(60, read.QuestionClockEasyMinutes);
        Assert.Equal(1440, read.QuestionClockHardMinutes);
        Assert.Equal(QuestionLevels.BuildName, read.QuestionClockLevel);
        Assert.Equal(h.Nathan.Name, read.QuestionClockBy);
        Assert.Equal(Now, read.QuestionClockAt);
    }

    [Fact]
    public async Task OneGradeMaySettleWhileTheOtherNeverDoes()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(
            created.Id, Clock(QuestionClock.MinMinutes, null, QuestionLevels.MergeName), default));

        Assert.Equal(QuestionClock.MinMinutes, written.QuestionClockEasyMinutes);
        Assert.Null(written.QuestionClockHardMinutes);
        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockLevel);

        var other = Value(await h.Projects.PutQuestionClock(
            created.Id, Clock(null, QuestionClock.MaxMinutes, QuestionLevels.MergeName), default));

        Assert.Null(other.QuestionClockEasyMinutes);
        Assert.Equal(QuestionClock.MaxMinutes, other.QuestionClockHardMinutes);
    }

    [Fact]
    public async Task ASecondIdenticalWrite_ChangesNothing_AuditColumnsIncluded()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.QuestionClockBy = "someone earlier";
        row.QuestionClockAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default));

        Assert.Equal(60, result.QuestionClockEasyMinutes);
        Assert.Equal("someone earlier", result.QuestionClockBy);
        Assert.Equal(Now.AddDays(-1), result.QuestionClockAt);
    }

    [Theory]
    [InlineData(61, 1440, QuestionLevels.BuildName)]
    [InlineData(60, 1441, QuestionLevels.BuildName)]
    [InlineData(60, 1440, QuestionLevels.MergeName)]
    public async Task AWriteThatDiffersInAnyOneValue_IsStamped(int easy, int hard, string level)
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.QuestionClockBy = "someone earlier";
        row.QuestionClockAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutQuestionClock(created.Id, Clock(easy, hard, level), default));

        Assert.Equal(h.Nathan.Name, result.QuestionClockBy);
        Assert.Equal(Now, result.QuestionClockAt);
    }

    [Fact]
    public async Task ClearingTheClock_SendsAllThreeNull_AndStampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.QuestionClockBy = "someone earlier";
        row.QuestionClockAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(null, null, null), default));

        Assert.Null(written.QuestionClockEasyMinutes);
        Assert.Null(written.QuestionClockHardMinutes);
        Assert.Null(written.QuestionClockLevel);
        Assert.Equal(h.Nathan.Name, written.QuestionClockBy);
        Assert.Equal(Now, written.QuestionClockAt);
    }

    [Fact]
    public async Task ClearingAClockThatWasNeverSet_StampsNothing()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(null, null, null), default));

        Assert.Null(written.QuestionClockBy);
        Assert.Null(written.QuestionClockAt);
    }

    [Theory]
    [InlineData(0, null, QuestionLevels.BuildName)]
    [InlineData(-5, null, QuestionLevels.BuildName)]
    [InlineData(null, 0, QuestionLevels.BuildName)]
    [InlineData(43201, null, QuestionLevels.BuildName)]
    [InlineData(null, 43201, QuestionLevels.MergeName)]
    [InlineData(60, 1440, "settle")]
    [InlineData(60, 1440, "hold")]
    [InlineData(60, 1440, "")]
    [InlineData(60, 1440, null)]
    [InlineData(null, 1440, null)]
    [InlineData(null, null, QuestionLevels.BuildName)]
    public async Task ARefusedWrite_Is400WithASentence_AndWritesNothing(int? easy, int? hard, string? level)
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var result = await h.Projects.PutQuestionClock(created.Id, Clock(easy, hard, level), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.False(string.IsNullOrWhiteSpace(bad.Value as string));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.QuestionClockEasyMinutes);
        Assert.Null(row.QuestionClockHardMinutes);
        Assert.Null(row.QuestionClockLevel);
        Assert.Null(row.QuestionClockBy);
        Assert.Null(row.QuestionClockAt);
    }

    // ---- A level for each grade ----

    private static ProjectQuestionClockWriteRequest Levels(int? easy, int? hard, string? level, string? hardLevel) =>
        new(easy, hard, level, HardLevel: hardLevel);

    [Fact]
    public async Task ALevelForEachGrade_IsSaved_AndReadBackOnTheWriteAndTheList()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(
            created.Id, Levels(60, 1440, QuestionLevels.MergeName, QuestionLevels.BuildName), default));

        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockLevel);
        Assert.Equal(QuestionLevels.BuildName, written.QuestionClockHardLevel);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(QuestionLevels.MergeName, read.QuestionClockLevel);
        Assert.Equal(QuestionLevels.BuildName, read.QuestionClockHardLevel);
    }

    [Fact]
    public async Task ARequestWithOnlyLevel_SetsBothGrades()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, Levels(60, 1440, QuestionLevels.MergeName, QuestionLevels.BuildName), default);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.MergeName), default));

        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockLevel);
        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockHardLevel);
        Assert.Null((await h.Db.Projects.FindAsync(created.Id))!.QuestionClockHardLevel);
    }

    [Fact]
    public async Task ChangingOnlyTheHardLevel_IsStamped_AndRepeatingItIsNot()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.QuestionClockBy = "someone earlier";
        row.QuestionClockAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        // The same pair spelled out is what the project already holds.
        var same = Value(await h.Projects.PutQuestionClock(
            created.Id, Levels(60, 1440, QuestionLevels.BuildName, QuestionLevels.BuildName), default));
        Assert.Equal("someone earlier", same.QuestionClockBy);

        var changed = Value(await h.Projects.PutQuestionClock(
            created.Id, Levels(60, 1440, QuestionLevels.BuildName, QuestionLevels.MergeName), default));
        Assert.Equal(h.Nathan.Name, changed.QuestionClockBy);
        Assert.Equal(Now, changed.QuestionClockAt);
        Assert.Equal(QuestionLevels.MergeName, changed.QuestionClockHardLevel);
    }

    [Fact]
    public async Task AHardWaitAlone_NeedsNoEasyLevel()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(
            created.Id, Levels(null, 1440, null, QuestionLevels.MergeName), default));

        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockHardLevel);
        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockLevel);
    }

    [Theory]
    [InlineData(60, 1440, QuestionLevels.BuildName, "hold")]
    [InlineData(60, 1440, QuestionLevels.BuildName, "settle")]
    [InlineData(60, 1440, null, QuestionLevels.BuildName)]
    [InlineData(null, null, null, QuestionLevels.BuildName)]
    public async Task ARefusedHardLevel_Is400WithASentence_AndWritesNothing(int? easy, int? hard, string? level, string hardLevel)
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var result = await h.Projects.PutQuestionClock(created.Id, Levels(easy, hard, level, hardLevel), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.False(string.IsNullOrWhiteSpace(bad.Value as string));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.QuestionClockLevel);
        Assert.Null(row.QuestionClockHardLevel);
        Assert.Null(row.QuestionClockBy);
    }

    // ---- The away pair ----

    [Fact]
    public async Task TheAwayPair_IsSaved_AndReadBackOnTheWriteAndTheList()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var written = Value(await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 60, 120), default));

        Assert.Equal(60, written.QuestionClockAwayEasyMinutes);
        Assert.Equal(120, written.QuestionClockAwayHardMinutes);
        Assert.Equal(h.Nathan.Name, written.QuestionClockBy);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(60, read.QuestionClockAwayEasyMinutes);
        Assert.Equal(120, read.QuestionClockAwayHardMinutes);
    }

    [Fact]
    public async Task ChangingOnlyTheAwayPair_IsStamped_AndRepeatingItIsNot()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 60, 120), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.QuestionClockBy = "someone earlier";
        row.QuestionClockAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var same = Value(await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 60, 120), default));
        Assert.Equal("someone earlier", same.QuestionClockBy);

        var changed = Value(await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 61, 120), default));
        Assert.Equal(h.Nathan.Name, changed.QuestionClockBy);
        Assert.Equal(Now, changed.QuestionClockAt);
    }

    [Fact]
    public async Task ARequestThatLeavesTheAwayPairOut_ClearsIt()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 60, 120), default);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(1440, 2880, QuestionLevels.BuildName), default));

        Assert.Null(written.QuestionClockAwayEasyMinutes);
        Assert.Null(written.QuestionClockAwayHardMinutes);
    }

    [Fact]
    public async Task AllFiveNull_ClearsTheWholeClock_AwayPairIncluded()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        await h.Projects.PutQuestionClock(created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, 60, 120), default);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(null, null, null), default));

        Assert.Null(written.QuestionClockEasyMinutes);
        Assert.Null(written.QuestionClockAwayEasyMinutes);
        Assert.Null(written.QuestionClockAwayHardMinutes);
        Assert.Null(written.QuestionClockLevel);
    }

    [Fact]
    public async Task AnAwayWaitAloneIsAWait_SoItNeedsALevel_AndWithOneItStands()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var refused = await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(null, null, null, 60, null), default);
        Assert.IsType<BadRequestObjectResult>(refused.Result);

        var written = Value(await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(null, null, QuestionLevels.MergeName, 60, null), default));
        Assert.Equal(60, written.QuestionClockAwayEasyMinutes);
        Assert.Equal(QuestionLevels.MergeName, written.QuestionClockLevel);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(43201, null)]
    [InlineData(null, 0)]
    [InlineData(null, 43201)]
    public async Task AnAwayWaitOutOfBounds_Is400NamingIt_AndWritesNothing(int? awayEasy, int? awayHard)
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);

        var result = await h.Projects.PutQuestionClock(
            created.Id, new ProjectQuestionClockWriteRequest(1440, 2880, QuestionLevels.BuildName, awayEasy, awayHard), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains(awayEasy is null ? "awayHardMinutes" : "awayEasyMinutes", bad.Value as string);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.QuestionClockEasyMinutes);
        Assert.Null(row.QuestionClockAwayEasyMinutes);
        Assert.Null(row.QuestionClockAwayHardMinutes);
    }

    // ---- Members say when they are away ----

    [Fact]
    public async Task AMember_CarriesWhenTheyAreAwayUntil_AndNotOnceItHasPassed()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        var other = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, other.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Db.PersonAways.Add(new EfHatchPersonAway { PersonId = h.Nathan.Id, Until = Now.AddDays(2), SetAt = Now });
        h.Db.PersonAways.Add(new EfHatchPersonAway { PersonId = other.Id, Until = Now.AddMinutes(-1), SetAt = Now.AddDays(-3) });
        await h.Db.SaveChangesAsync();

        var members = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).Members;

        Assert.Equal(Now.AddDays(2), members.Single(m => m.PersonId == h.Nathan.Id).AwayUntil);
        Assert.Null(members.Single(m => m.PersonId == other.Id).AwayUntil);

        var written = Value(await h.Projects.PutQuestionClock(created.Id, Clock(null, null, null), default));
        Assert.Equal(Now.AddDays(2), written.Members.Single(m => m.PersonId == h.Nathan.Id).AwayUntil);
    }

    [Fact]
    public async Task AKey_Is403_AndWritesNothing()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutQuestionClock(h.ProjectId, Clock(60, 1440, QuestionLevels.BuildName), default);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(refused.Value as string));
        Assert.Null((await h.Db.Projects.FindAsync(h.ProjectId))!.QuestionClockEasyMinutes);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403NamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = await CreateAsync(h);
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutQuestionClock(created.Id, Clock(60, 1440, QuestionLevels.BuildName), default);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Contains("only an owner of TST may change its question clock", refused.Value as string);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.QuestionClockEasyMinutes);
        Assert.Null(row.QuestionClockBy);
        Assert.Null(row.QuestionClockAt);
    }

    [Fact]
    public async Task AnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutQuestionClock(h.ProjectId + 1000, Clock(60, 1440, QuestionLevels.BuildName), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required ProjectsController Projects { get; init; }
        public required HatchContext Db { get; init; }
        public required int ProjectId { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required Actor Nathan { get; init; }
    }

    private static async Task<Harness> NewAsync(bool program = false)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        var nathan = actors.AddPerson("Nathan");

        var caller = program
            ? new StubCaller { Key = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now } }
            : new StubCaller { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        if (!program)
        {
            actors.Principal = nathan;
            actors.Me = nathan;
        }

        return new Harness
        {
            Projects = new ProjectsController(
                db, new FakeTimeProvider(Now), caller, actors, new ProjectAccess(db, actors),
                NullLogger<ProjectsController>.Instance, new RankService(db), TestClaims.With())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
            Db = db,
            ProjectId = project.Id,
            Actors = actors,
            Nathan = nathan,
        };
    }

    private static async Task<ProjectDto> CreateAsync(Harness h)
    {
        var result = await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default);
        return result.Result is CreatedAtActionResult created
            ? (ProjectDto)created.Value!
            : result.Value ?? throw new InvalidOperationException("expected a created project");
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    /// <summary>Whoever is holding the phone: a person, or the key an agent carries.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; init; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null);

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? CallerIdentity.Unattributed);
    }
}
