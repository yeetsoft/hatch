using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the route writes, what it refuses to write twice, how the override is
/// read down a tree - and the property the design rests on, which is that an
/// API key cannot set one.
/// </summary>
public class IssueHumanWorkControllerTests
{
    // ---- Setting ----

    [Fact]
    public async Task AnIssue_ReadsAgentInheritUntilSomebodySaysSo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.Equal(HumanWorkValues.Agent, issue.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, issue.HumanWorkOwn);
        Assert.Null(issue.HumanWorkFrom);
    }

    [Theory]
    [InlineData(HumanWorkValues.Human, true)]
    [InlineData(HumanWorkValues.Local, true)]
    [InlineData(HumanWorkValues.Agent, false)]
    public async Task AValue_IsSetByName(string name, bool value)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, name);

        Assert.Equal(name, set.HumanWork);
        Assert.Equal(name, set.HumanWorkOwn);
        Assert.Null(set.HumanWorkFrom);
        var row = await h.RowAsync(issue.Key);
        Assert.Equal(value, row.HumanWork);
        // The mark is set for local alone, and is null - not false - for every other name.
        Assert.Equal(name == HumanWorkValues.Local ? true : null, row.HumanWorkLocal);
    }

    [Fact]
    public async Task Inherit_ClearsAnOverride()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Human);

        var cleared = await h.SetAsync(issue.Key, HumanWorkValues.Inherit);

        Assert.Equal(HumanWorkValues.Agent, cleared.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, cleared.HumanWorkOwn);
        Assert.Null((await h.RowAsync(issue.Key)).HumanWork);
    }

    [Fact]
    public async Task AnUnknownName_IsABadRequestAndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest("sometimes"), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"sometimes\" is not a human-work setting - human, local, agent or inherit", bad.Value);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>(
            (await h.HumanWork.PutIssueHumanWork("AER-404", new HumanWorkRequest("human"), default)).Result);
    }

    // ---- The trail ----

    [Fact]
    public async Task Setting_WritesWhoDidItAndWhichWay()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, HumanWorkValues.Human);
        await h.SetAsync(issue.Key, HumanWorkValues.Agent);

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));
        Assert.Equal(("inherit", "human"), Sides(events[0]));
        Assert.Equal(("human", "agent"), Sides(events[1]));
    }

    [Fact]
    public async Task SettingTheValueItAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Human);

        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.SetAsync(issue.Key, HumanWorkValues.Human);

        Assert.Equal(HumanWorkValues.Human, again.HumanWork);
        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task SettingLocalWhenItIsAlreadyLocal_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Local);

        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.SetAsync(issue.Key, HumanWorkValues.Local);

        Assert.Equal(HumanWorkValues.Local, again.HumanWork);
        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task HumanAndLocal_AreDifferentValues_AndEachChangeWritesAnEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, HumanWorkValues.Human);
        await h.SetAsync(issue.Key, HumanWorkValues.Local);
        await h.SetAsync(issue.Key, HumanWorkValues.Human);
        await h.SetAsync(issue.Key, HumanWorkValues.Local);
        var cleared = await h.SetAsync(issue.Key, HumanWorkValues.Inherit);

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(
            [("inherit", "human"), ("human", "local"), ("local", "human"), ("human", "local"), ("local", "inherit")],
            events.Select(Sides).ToArray());
        Assert.Equal(HumanWorkValues.Inherit, cleared.HumanWorkOwn);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.HumanWork);
        Assert.Null(row.HumanWorkLocal);
    }

    [Fact]
    public async Task LocalToAgent_ClearsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Local);

        await h.SetAsync(issue.Key, HumanWorkValues.Agent);

        var row = await h.RowAsync(issue.Key);
        Assert.False(row.HumanWork);
        Assert.Null(row.HumanWorkLocal);
        Assert.Equal(("local", "agent"), Sides((await h.EventsAsync(issue.Key))[^1]));
    }

    [Fact]
    public async Task SettingInheritOnSomethingNeverSet_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, HumanWorkValues.Inherit);

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    // ---- Inheritance ----

    [Fact]
    public async Task AChild_ReadsItsParentsOverrideAndSaysWhoseItIs()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Human);

        var read = await h.ReadAsync(story.Key);

        Assert.Equal(HumanWorkValues.Human, read.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, read.HumanWorkOwn);
        Assert.Equal(epic.Key, read.HumanWorkFrom);
        Assert.Null((await h.RowAsync(story.Key)).HumanWork);
    }

    [Fact]
    public async Task AnInheritInTheMiddle_DoesNotStopTheWalk()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        var task = await h.FileAsync("task", "the task", story.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Human);

        var read = await h.ReadAsync(task.Key);

        Assert.Equal(HumanWorkValues.Human, read.HumanWork);
        Assert.Equal(epic.Key, read.HumanWorkFrom);
    }

    [Fact]
    public async Task AChildsOwnAgent_StopsTheWalkUnderAHumanAncestor()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        var task = await h.FileAsync("task", "the task", story.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Human);
        await h.SetAsync(task.Key, HumanWorkValues.Agent);

        var read = await h.ReadAsync(task.Key);

        Assert.Equal(HumanWorkValues.Agent, read.HumanWork);
        Assert.Equal(HumanWorkValues.Agent, read.HumanWorkOwn);
        Assert.Null(read.HumanWorkFrom);

        // The story between them still reads the epic's, since nothing of its
        // own stops the walk there.
        Assert.Equal(HumanWorkValues.Human, (await h.ReadAsync(story.Key)).HumanWork);
    }

    [Fact]
    public async Task AChildUnderALocalParent_ReadsLocalFromTheParent_ItsOwnStaysInherit()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        var task = await h.FileAsync("task", "the task", story.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Local);

        var read = await h.ReadAsync(task.Key);

        Assert.Equal(HumanWorkValues.Local, read.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, read.HumanWorkOwn);
        Assert.Equal(epic.Key, read.HumanWorkFrom);
        Assert.Equal(HumanWorkValues.Local, (await h.ReadAsync(epic.Key)).HumanWorkOwn);
    }

    [Fact]
    public async Task AChildsOwnAgent_StopsTheWalkUnderALocalAncestor()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Local);
        await h.SetAsync(story.Key, HumanWorkValues.Agent);

        var read = await h.ReadAsync(story.Key);

        Assert.Equal(HumanWorkValues.Agent, read.HumanWork);
        Assert.Null(read.HumanWorkFrom);
    }

    [Fact]
    public async Task AChildsOwnHuman_UnderALocalAncestor_ReadsHumanNotLocal()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Local);
        await h.SetAsync(story.Key, HumanWorkValues.Human);

        Assert.Equal(HumanWorkValues.Human, (await h.ReadAsync(story.Key)).HumanWork);
    }

    [Fact]
    public async Task ClearingTheChildsAgent_ReturnsToTheAncestorsHuman()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Human);
        await h.SetAsync(story.Key, HumanWorkValues.Agent);

        await h.SetAsync(story.Key, HumanWorkValues.Inherit);

        var read = await h.ReadAsync(story.Key);
        Assert.Equal(HumanWorkValues.Human, read.HumanWork);
        Assert.Equal(epic.Key, read.HumanWorkFrom);
    }

    [Fact]
    public async Task Reparenting_ChangesItAtOnceWithNoWrite()
    {
        var h = await NewAsync();
        var human = await h.FileAsync("epic", "a person's epic");
        await h.SetAsync(human.Key, HumanWorkValues.Human);
        var plain = await h.FileAsync("epic", "a plain epic");
        var story = await h.FileAsync("story", "moves between them", human.Key);

        Assert.Equal(HumanWorkValues.Human, (await h.ReadAsync(story.Key)).HumanWork);

        await h.ReparentAsync(story.Key, plain.Key);

        Assert.Equal(HumanWorkValues.Agent, (await h.ReadAsync(story.Key)).HumanWork);
        Assert.Empty(await h.EventsAsync(story.Key));
    }

    [Fact]
    public async Task AnEpicSetAgent_WinsOverAHumanGrandparent()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "the ambition");
        await h.SetAsync(ambition.Key, HumanWorkValues.Human);
        var epic = await h.FileAsync("epic", "the epic", ambition.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Agent);

        var read = await h.ReadAsync(epic.Key);

        Assert.Equal(HumanWorkValues.Agent, read.HumanWork);
        Assert.Null(read.HumanWorkFrom);
    }

    // ---- The edge that is cut ----

    [Fact]
    public void SettingIt_IsOpenToAnApiKey_AndTheActionRefusesWhatAKeyMayNotWrite()
    {
        var guard = typeof(IssueHumanWorkController)
            .GetMethod(nameof(IssueHumanWorkController.PutIssueHumanWork))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        // The role gate lets a key through so the action can say which two
        // writes it may make; and no class-level attribute to inherit one from.
        Assert.NotNull(guard);
        Assert.True(guard.AcceptKey);

        Assert.Empty(typeof(IssueHumanWorkController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    [Fact]
    public async Task AProgramCaller_GetsA403AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest("human"), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("marking an issue as human work is a person's call, not an agent's", obj.Value);
        Assert.Null((await h.RowAsync(issue.Key)).HumanWork);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AProgramCaller_NamingLocal_OnAPersonsHuman_GetsA403AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Human);
        h.AsKey();

        var refusal = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest("local"), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(IssueHumanWorkController.NotAPersonSentence, obj.Value);
        var row = await h.RowAsync(issue.Key);
        Assert.True(row.HumanWork);
        Assert.Null(row.HumanWorkLocal);
        Assert.Single(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AProgramCaller_IsRefusedBeforeTheIssueIsLookedUp()
    {
        var h = await NewAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.HumanWork.PutIssueHumanWork("AER-404", new HumanWorkRequest("human"), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    // ---- Reading ----

    [Fact]
    public async Task ACard_CarriesTheOverride()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Human);

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        var card = cards.Single(c => c.Key == story.Key);
        Assert.Equal(HumanWorkValues.Human, card.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, card.HumanWorkOwn);
        Assert.Equal(epic.Key, card.HumanWorkFrom);
    }

    [Fact]
    public async Task TheBoardCard_CarriesTheOverride()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Human);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal(HumanWorkValues.Human, board.Issues.Single(c => c.Key == issue.Key).HumanWork);
    }

    [Fact]
    public async Task ACard_CarriesLocalOwnAndInherited()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, HumanWorkValues.Local);

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        var own = cards.Single(c => c.Key == epic.Key);
        Assert.Equal(HumanWorkValues.Local, own.HumanWork);
        Assert.Equal(HumanWorkValues.Local, own.HumanWorkOwn);
        Assert.Null(own.HumanWorkFrom);
        var child = cards.Single(c => c.Key == story.Key);
        Assert.Equal(HumanWorkValues.Local, child.HumanWork);
        Assert.Equal(HumanWorkValues.Inherit, child.HumanWorkOwn);
        Assert.Equal(epic.Key, child.HumanWorkFrom);
    }

    [Fact]
    public async Task TheBoardCard_CarriesLocal()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Local);

        var board = Value(await h.Board.GetBoard(default));

        var card = board.Issues.Single(c => c.Key == issue.Key);
        Assert.Equal(HumanWorkValues.Local, card.HumanWork);
        Assert.Equal(HumanWorkValues.Local, card.HumanWorkOwn);
    }

    // ---- Filing with it ----

    private const string CombinedCreateRefusal = "choosing an issue's priority, pre-approval, local-model, title level or design mark is a person's call, not an agent's";

    private static IssueCreateRequest Filing(int projectId, string? humanWork, string? priority = null) =>
        new(projectId, "task", "a thing", null, null, null, null, Priority: priority, HumanWork: humanWork);

    private static async Task<int> NextNumberAsync(Harness h) =>
        (await h.Db.Projects.AsNoTracking().FirstAsync(p => p.Id == h.ProjectId)).NextIssueNumber;

    /// <summary>The key a test files as, when it wants the caller to be a program rather than a person.</summary>
    private static EfApiKey AProgram() => new()
    {
        Name = "a-runner",
        Hash = [1],
        Prefix = "hatch_ak_x",
        CreatedAt = Now,
    };

    /// <summary>Every event the database holds, by kind - a filing writes <c>created</c> and nothing else.</summary>
    private static async Task<List<string>> AllEventKindsAsync(Harness h) =>
        await h.Db.IssueEvents.AsNoTracking().Select(e => e.Kind).ToListAsync();

    [Fact]
    public async Task FilingWithNoHumanWork_BirthsItInherit_WithCreatedAlone()
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, null), default));

        Assert.Equal(HumanWorkValues.Inherit, filed.HumanWorkOwn);
        Assert.Null((await h.RowAsync(filed.Key)).HumanWork);
        Assert.Equal([EfHatchIssueEvent.Created], await AllEventKindsAsync(h));
    }

    [Theory]
    [InlineData(HumanWorkValues.Human, true)]
    [InlineData(HumanWorkValues.Local, true)]
    [InlineData(HumanWorkValues.Agent, false)]
    [InlineData(HumanWorkValues.Inherit, null)]
    public async Task FilingWithAValue_StoresItOwn_WithCreatedAlone(string name, bool? value)
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, name), default));

        Assert.Equal(name, filed.HumanWorkOwn);
        Assert.Equal(name, (await h.ReadAsync(filed.Key)).HumanWorkOwn);
        var row = await h.RowAsync(filed.Key);
        Assert.Equal(value, row.HumanWork);
        Assert.Equal(name == HumanWorkValues.Local ? true : null, row.HumanWorkLocal);
        Assert.Equal([EfHatchIssueEvent.Created], await AllEventKindsAsync(h));
    }

    [Fact]
    public async Task FilingWithAnUnknownName_Is400WithTheRoutesSentence_AndUsesNoNumber()
    {
        var h = await NewAsync();
        var before = await NextNumberAsync(h);

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, "sometimes"), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(IssueHumanWorkController.UnknownValue("sometimes"), bad.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Theory]
    [InlineData(HumanWorkValues.Agent)]
    [InlineData(HumanWorkValues.Inherit)]
    [InlineData("sometimes")]
    [InlineData("Human")]
    [InlineData("Local")]
    public async Task AKeyNamingHumanWorkAtFiling_Gets403WithTheRoutesSentence_AndNothingIsFiled(string name)
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();
        var before = await NextNumberAsync(h);

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, name), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(IssueHumanWorkController.NotAPersonSentence, obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Fact]
    public async Task AKeyFilingHumanWork_Gets201_StoresItOwn_WithCreatedAlone()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, HumanWorkValues.Human), default));

        Assert.Equal(HumanWorkValues.Human, filed.HumanWorkOwn);
        Assert.True((await h.RowAsync(filed.Key)).HumanWork);
        Assert.Equal([EfHatchIssueEvent.Created], await AllEventKindsAsync(h));
    }

    [Fact]
    public async Task AKeyNamingHumanWorkWithAnotherLevel_Gets403WithTheCombinedSentence()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, HumanWorkValues.Human, priority: "expedited"), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(CombinedCreateRefusal, obj.Value);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKeyFilingWithNoHumanWork_IsNotRefused()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, null), default));

        Assert.Equal(HumanWorkValues.Inherit, filed.HumanWorkOwn);
    }

    [Fact]
    public async Task AKeyFilingLocal_Gets201_StoresItOwn_WithCreatedAlone()
    {
        var h = await NewAsync();
        h.AsKey();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, HumanWorkValues.Local), default));

        Assert.Equal(HumanWorkValues.Local, filed.HumanWorkOwn);
        var row = await h.RowAsync(filed.Key);
        Assert.True(row.HumanWork);
        Assert.True(row.HumanWorkLocal);
        Assert.Equal([EfHatchIssueEvent.Created], await AllEventKindsAsync(h));
    }

    [Fact]
    public async Task AKeyFilingLocalWithAnotherLevel_Gets403WithTheCombinedSentence()
    {
        var h = await NewAsync();
        h.AsKey();

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, HumanWorkValues.Local, priority: "expedited"), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(CombinedCreateRefusal, obj.Value);
        Assert.Empty(h.Db.Issues);
    }

    // ---- A key's own two writes ----

    [Theory]
    [InlineData(HumanWorkValues.Agent)]
    [InlineData(HumanWorkValues.Inherit)]
    public async Task AKeyMarkingLocal_WhereTheOwnValueIsAgentOrInherit_Succeeds_AsTheKey(string own)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, own);
        h.AsKey();

        var read = await h.SetAsync(issue.Key, HumanWorkValues.Local);

        Assert.Equal(HumanWorkValues.Local, read.HumanWorkOwn);
        var row = await h.RowAsync(issue.Key);
        Assert.True(row.HumanWork);
        Assert.True(row.HumanWorkLocal);
        var change = (await h.EventsAsync(issue.Key)).Last();
        Assert.Equal("a-runner", change.Actor);
        Assert.Equal((own, HumanWorkValues.Local), Sides(change));
    }

    [Fact]
    public async Task AKeyLiftingLocal_ToInherit_Succeeds_AsTheKey()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Local);
        h.AsKey();

        var read = await h.SetAsync(issue.Key, HumanWorkValues.Inherit);

        Assert.Equal(HumanWorkValues.Inherit, read.HumanWorkOwn);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.HumanWork);
        Assert.Null(row.HumanWorkLocal);
        var change = (await h.EventsAsync(issue.Key)).Last();
        Assert.Equal("a-runner", change.Actor);
        Assert.Equal((HumanWorkValues.Local, HumanWorkValues.Inherit), Sides(change));
    }

    [Theory]
    [InlineData(HumanWorkValues.Human, HumanWorkValues.Human)]
    [InlineData(HumanWorkValues.Human, HumanWorkValues.Agent)]
    [InlineData(HumanWorkValues.Human, "sometimes")]
    [InlineData(HumanWorkValues.Inherit, HumanWorkValues.Human)]
    [InlineData(HumanWorkValues.Inherit, HumanWorkValues.Agent)]
    [InlineData(HumanWorkValues.Inherit, "sometimes")]
    [InlineData(HumanWorkValues.Human, HumanWorkValues.Local)]
    [InlineData(HumanWorkValues.Human, HumanWorkValues.Inherit)]
    [InlineData(HumanWorkValues.Agent, HumanWorkValues.Inherit)]
    [InlineData(HumanWorkValues.Local, HumanWorkValues.Human)]
    [InlineData(HumanWorkValues.Local, HumanWorkValues.Agent)]
    public async Task AKeyWrite_ThatIsNotOneOfItsTwo_Gets403AndNothingIsWritten(string own, string write)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, own);
        var before = await h.RowAsync(issue.Key);
        var eventsBefore = (await h.EventsAsync(issue.Key)).Count;
        h.AsKey();

        var refusal = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest(write), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(IssueHumanWorkController.NotAPersonSentence, obj.Value);
        var after = await h.RowAsync(issue.Key);
        Assert.Equal(before.HumanWork, after.HumanWork);
        Assert.Equal(before.HumanWorkLocal, after.HumanWorkLocal);
        Assert.Equal(eventsBefore, (await h.EventsAsync(issue.Key)).Count);
    }

    [Theory]
    [InlineData(HumanWorkValues.Local, HumanWorkValues.Local)]
    [InlineData(HumanWorkValues.Inherit, HumanWorkValues.Inherit)]
    public async Task AKeySettingTheValueTheIssueAlreadyHolds_IsANo_op200_EvenUnderAClaim(string own, string write)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, own);
        await h.ClaimAsync(issue.Key);
        var updatedAt = (await h.RowAsync(issue.Key)).UpdatedAt;
        var eventsBefore = (await h.EventsAsync(issue.Key)).Count;
        h.AsKey();

        var read = await h.SetAsync(issue.Key, write);

        Assert.Equal(own, read.HumanWorkOwn);
        Assert.Equal(updatedAt, (await h.RowAsync(issue.Key)).UpdatedAt);
        Assert.Equal(eventsBefore, (await h.EventsAsync(issue.Key)).Count);
    }

    [Fact]
    public async Task AKeyNamingAMissingIssue_IsA404_ForLocalAndInherit_AndA403ForTheRest()
    {
        var h = await NewAsync();
        h.AsKey();

        Assert.IsType<NotFoundResult>((await h.HumanWork.PutIssueHumanWork("AER-404", new HumanWorkRequest("local"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.HumanWork.PutIssueHumanWork("AER-404", new HumanWorkRequest("inherit"), default)).Result);
        var obj = Assert.IsType<ObjectResult>((await h.HumanWork.PutIssueHumanWork("AER-404", new HumanWorkRequest("agent"), default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    // ---- A live claim ----

    [Fact]
    public async Task AKeyMarkingLocal_OnAClaimedIssue_Gets409NamingTheHolder_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key);
        h.AsKey();

        var refusal = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest("local"), default);

        var conflict = Assert.IsType<ConflictObjectResult>(refusal.Result);
        Assert.Equal("Nathan is working this from somewhere:/checkouts/one, last heard from just now", conflict.Value);
        Assert.Null((await h.RowAsync(issue.Key)).HumanWork);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AKeyMarkingLocal_BelowAClaimedParent_Gets409NamingTheParent()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.ClaimAsync(epic.Key);
        h.AsKey();

        var refusal = await h.HumanWork.PutIssueHumanWork(story.Key, new HumanWorkRequest("local"), default);

        var conflict = Assert.IsType<ConflictObjectResult>(refusal.Result);
        Assert.Equal(
            $"Nathan is working {epic.Key}, above this, from somewhere:/checkouts/one, last heard from just now",
            conflict.Value);
        Assert.Null((await h.RowAsync(story.Key)).HumanWork);
    }

    [Fact]
    public async Task AKeyMarkingLocal_AboveAClaimedChild_Gets409NamingTheChild()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.ClaimAsync(story.Key);
        h.AsKey();

        var refusal = await h.HumanWork.PutIssueHumanWork(epic.Key, new HumanWorkRequest("local"), default);

        var conflict = Assert.IsType<ConflictObjectResult>(refusal.Result);
        Assert.Equal(
            $"Nathan is working {story.Key}, below this, from somewhere:/checkouts/one, last heard from just now",
            conflict.Value);
        Assert.Null((await h.RowAsync(epic.Key)).HumanWork);
    }

    [Fact]
    public async Task AKeyLiftingLocal_UnderALiveClaim_IsNotRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, HumanWorkValues.Local);
        await h.ClaimAsync(issue.Key);
        h.AsKey();

        var read = await h.SetAsync(issue.Key, HumanWorkValues.Inherit);

        Assert.Equal(HumanWorkValues.Inherit, read.HumanWorkOwn);
    }

    [Fact]
    public async Task AKeyMarkingLocal_UnderADeadClaim_Succeeds()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key);
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));
        h.AsKey();

        var read = await h.SetAsync(issue.Key, HumanWorkValues.Local);

        Assert.Equal(HumanWorkValues.Local, read.HumanWorkOwn);
    }

    [Fact]
    public async Task AKeyMarkingLocal_UnderAQuietClaim_Succeeds()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key);
        // Past the five-minute quiet limit, but a fresh heartbeat keeps the lease itself alive.
        h.Time.Advance(TimeSpan.FromMinutes(6));
        var row = await h.TrackedAsync(issue.Key);
        row.ClaimHeartbeatAt = h.Time.GetUtcNow();
        await h.Db.SaveChangesAsync();
        h.AsKey();

        var read = await h.SetAsync(issue.Key, HumanWorkValues.Local);

        Assert.Equal(HumanWorkValues.Local, read.HumanWorkOwn);
    }

    [Theory]
    [InlineData(HumanWorkValues.Local)]
    [InlineData(HumanWorkValues.Human)]
    public async Task APersonsWrite_UnderALiveClaim_IsNeverRefused(string name)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key);

        var read = await h.SetAsync(issue.Key, name);

        Assert.Equal(name, read.HumanWorkOwn);
    }

    // ---- Bulk ----

    [Theory]
    [InlineData(HumanWorkValues.Local)]
    [InlineData(HumanWorkValues.Inherit)]
    [InlineData(HumanWorkValues.Human)]
    public async Task ABulkEditNamingHumanWork_IsA403ForAKey_WhateverTheValue(string name)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.AsKey();

        var result = await h.Issues.BulkEdit(new IssueBulkEditRequest([issue.Key], HumanWork: name), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Null((await h.RowAsync(issue.Key)).HumanWork);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssueHumanWorkController HumanWork { get; init; }
        public required IssuesController Issues { get; init; }
        public required BoardController Board { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, parentKey, null, null), default));

        public async Task<IssueDto> SetAsync(string key, string value) =>
            Value(await HumanWork.PutIssueHumanWork(key, new HumanWorkRequest(value), default));

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        public async Task ReparentAsync(string key, string newParentKey)
        {
            Value(await Issues.PatchIssue(
                key, new IssuePatchRequest(null, null, null, null, newParentKey, null, null, null, null, null), default));
        }

        /// <summary>The caller becomes a key named <c>a-runner</c>, as a program is.</summary>
        public void AsKey()
        {
            Caller.Person = null;
            Caller.Key = AProgram();
        }

        /// <summary>The row, tracked, for a test that writes it.</summary>
        public async Task<EfHatchIssue> TrackedAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>
        /// A live claim, written straight onto the row: the in-memory database cannot
        /// run the take's <c>ExecuteUpdate</c>.
        /// </summary>
        public async Task ClaimAsync(string key)
        {
            var row = await TrackedAsync(key);
            row.ClaimToken = Guid.NewGuid();
            row.ClaimedBy = "Nathan";
            row.ClaimRunner = "somewhere:/checkouts/one";
            row.ClaimedAt = Time.GetUtcNow();
            row.ClaimHeartbeatAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
        }

        /// <summary>The row itself, which is what the projection is read against.</summary>
        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>The override's own events, oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged)
                .Reverse()
                .ToList();
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            HumanWork = new IssueHumanWorkController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon()),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
        };
    }

    /// <summary>Whoever the test says is holding the phone. Their name is the audit actor.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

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

    /// <summary>The two sides a <c>human_work_changed</c> event carries, by name.</summary>
    private static (string From, string To) Sides(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from").GetString()!, payload.GetProperty("to").GetString()!);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
