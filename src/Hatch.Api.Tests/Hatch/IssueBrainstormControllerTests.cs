using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The one read a session handed a brainstorm makes: each field of it, the
/// asked count's two sources, each decision flag, and the limits on how far back
/// it reaches.
/// </summary>
public class IssueBrainstormControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ItCarriesTheBrief_TheDraftingColumn_AndTheKeysAlreadyFiled()
    {
        var h = await NewAsync();
        h.Project.FeedBrief = "Ideas for the reading side.";
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        await h.AddAsync("epic", "Second", filedFrom: brainstorm);
        await h.AddAsync("epic", "First", filedFrom: brainstorm);
        await h.AddAsync("epic", "By hand");

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal("Ideas for the reading side.", read.Brief);
        Assert.Equal(["AER-2", "AER-3"], read.Filed);
        Assert.Equal(h.Draft.Id, read.FileInto!.Id);
        Assert.Equal("Breakdown", read.FileInto.Name);
    }

    [Fact]
    public async Task TheDraftingColumn_IsTheFirstOneOnTheBoardThatIsNotTerminal_NotADeferredOneSortedBeforeIt()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchStatus { Name = "Shelf", SortOrder = 1, IsDeferred = true });
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal("Breakdown", read.FileInto!.Name);
    }

    [Fact]
    public async Task ABrainstormAPersonFiledByHand_AsksForTheProjectsBatchSize()
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");

        Assert.Equal(7, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Fact]
    public async Task TheAskedNumberOnTheCreatedEvent_WinsOverTheBatchSize()
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas", created: """{"type":"brainstorm","title":"Ideas","asked":4}""");

        Assert.Equal(4, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Theory]
    [InlineData("""{"type":"brainstorm"}""")]
    [InlineData("""{"asked":"four"}""")]
    [InlineData("""{"asked":0}""")]
    [InlineData("""{"asked":-2}""")]
    [InlineData("""{"asked":2.5}""")]
    [InlineData("""{"asked":null}""")]
    [InlineData("[3]")]
    [InlineData("3")]
    [InlineData("not json")]
    [InlineData("")]
    public async Task ACreatedPayloadThatDoesNotSayHowManyIdeas_MeansTheBatchSize(string payload)
    {
        var h = await NewAsync();
        h.Project.FeedBatchSize = 7;
        await h.Db.SaveChangesAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas", created: payload);

        Assert.Equal(7, (await h.ReadAsync(brainstorm)).Asked);
    }

    [Fact]
    public async Task TheOpenEpics_AreTheProjectsTopLevelEpics_NotFinishedNotSetAside_NotItsChildren()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var open = await h.AddAsync("epic", "Open one");
        await h.AddAsync("epic", "Finished", status: h.Done);
        await h.AddAsync("epic", "Shelved", status: h.Shelf);
        var child = await h.AddAsync("epic", "Sub-epic", parent: open);
        await h.AddAsync("story", "A story", parent: open);
        await h.AddAsync("story", "A loose story");
        var inReview = await h.AddAsync("epic", "In review", status: h.Review);

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal(
            [("AER-2", "Open one", "Breakdown"), ("AER-" + inReview.Number, "In review", "Review")],
            read.OpenEpics.Select(e => (e.Key, e.Title, e.Column)));
        Assert.DoesNotContain(read.OpenEpics, e => e.Key == "AER-" + child.Number);
    }

    [Fact]
    public async Task OnlyTheProjectsOwnEpics_AreOpenEpics()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        h.Db.Add(new EfHatchIssue { ProjectId = other.Id, Number = 1, Type = "epic", Title = "Not ours", CreatedBy = "Nathan", StatusId = h.Draft.Id, Rank = 1, CreatedAt = Now, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        Assert.Empty((await h.ReadAsync(brainstorm)).OpenEpics);
    }

    [Fact]
    public async Task ADecision_ShowsWhetherAPersonPreApprovedMarkedOrDeferredTheEpic()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var approved = await h.AddAsync("epic", "Approved", filedFrom: earlier, preApproval: PreApprovalLevels.PreApproved);
        var designed = await h.AddAsync("epic", "Designed", filedFrom: earlier, design: true);
        var shelved = await h.AddAsync("epic", "Shelved", filedFrom: earlier, status: h.Shelf);
        var untouched = await h.AddAsync("epic", "Untouched", filedFrom: earlier);
        var express = await h.AddAsync("epic", "Express", filedFrom: earlier, preApproval: PreApprovalLevels.Express);
        var now = await h.AddAsync("brainstorm", "Now");

        var read = await h.ReadAsync(now);

        var decision = Assert.Single(read.Decisions);
        Assert.Equal(earlier.Key(), decision.Key);
        BrainstormDecisionEpicDto Of(EfHatchIssue i) => decision.Epics.Single(e => e.Key == i.Key());
        Assert.Equal((true, false, false), (Of(approved).PreApproved, Of(approved).MarkedForDesign, Of(approved).Deferred));
        Assert.Equal((false, true, false), (Of(designed).PreApproved, Of(designed).MarkedForDesign, Of(designed).Deferred));
        Assert.Equal((false, false, true), (Of(shelved).PreApproved, Of(shelved).MarkedForDesign, Of(shelved).Deferred));
        Assert.Equal((false, false, false), (Of(untouched).PreApproved, Of(untouched).MarkedForDesign, Of(untouched).Deferred));
        Assert.False(Of(express).PreApproved);
        Assert.Equal("Shelf", Of(shelved).Column);
        Assert.Equal("Approved", Of(approved).Title);
    }

    [Fact]
    public async Task ADecision_CarriesThePersonsNewestComment_AndNeverAKeysOrAQuestion()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        var quiet = await h.AddAsync("epic", "Nobody said", filedFrom: earlier);
        await h.CommentAsync(epic, "Too broad.", ActorKind.Person);
        await h.CommentAsync(epic, "Narrow it to one screen.", ActorKind.Person);
        await h.CommentAsync(epic, "Filed by the runner.", ActorKind.Key);
        await h.CommentAsync(epic, "Which screen?", ActorKind.Person, kind: EfHatchComment.Question);
        await h.CommentAsync(quiet, "A key's note.", ActorKind.Key);
        await h.CommentAsync(quiet, "The board's note.", null);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal("Narrow it to one screen.", decision.Epics.Single(e => e.Key == epic.Key()).PersonComment);
        Assert.Null(decision.Epics.Single(e => e.Key == quiet.Key()).PersonComment);
    }

    [Fact]
    public async Task ThePersonsComment_BeatsALaterKeysComment()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        await h.CommentAsync(epic, "Yes, but smaller.", ActorKind.Person);
        await h.CommentAsync(epic, "Noted by a runner.", ActorKind.Key);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal("Yes, but smaller.", Assert.Single(decision.Epics).PersonComment);
    }

    [Fact]
    public async Task OnlyTheLastThreeEarlierBrainstorms_AreRead_NewestFirst_AndNeverALaterOne()
    {
        var h = await NewAsync();
        var oldest = await h.AddAsync("brainstorm", "One");
        await h.AddAsync("epic", "From one", filedFrom: oldest);
        var two = await h.AddAsync("brainstorm", "Two");
        var three = await h.AddAsync("brainstorm", "Three");
        var four = await h.AddAsync("brainstorm", "Four");
        var now = await h.AddAsync("brainstorm", "Now");
        var later = await h.AddAsync("brainstorm", "Later");
        await h.AddAsync("epic", "From later", filedFrom: later);

        var read = await h.ReadAsync(now);

        Assert.Equal([four.Key(), three.Key(), two.Key()], read.Decisions.Select(d => d.Key));
        Assert.All(read.Decisions, d => Assert.Empty(d.Epics));
    }

    [Fact]
    public async Task AVerdict_CarriesTheTitleTheCallAndThePersonsReason()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var turned = await h.PitchAsync(earlier, "Rewrite the board", PitchStates.TurnedDown);
        var yes = await h.PitchAsync(earlier, "Add a search box", PitchStates.Filed);
        var quiet = await h.PitchAsync(earlier, "Nobody decided");
        await h.VerdictAsync(turned, PitchCalls.No, "Too big for one epic.", minutes: 1);
        await h.VerdictAsync(yes, PitchCalls.Yes, null, minutes: 2);
        var now = await h.AddAsync("brainstorm", "Now");

        var verdicts = (await h.ReadAsync(now)).Verdicts;

        Assert.Equal(["Add a search box", "Rewrite the board"], verdicts.Select(v => v.Title));
        var no = verdicts.Single(v => v.Title == "Rewrite the board");
        Assert.Equal((earlier.Key(), PitchCalls.No, "Too big for one epic."), (no.Brainstorm, no.Call, no.Reason));
        Assert.Null(verdicts.Single(v => v.Title == "Add a search box").Reason);
        Assert.DoesNotContain(verdicts, v => v.Title == quiet.Title);
    }

    [Fact]
    public async Task AKeysVerdict_AndItsReason_NeverReachABrainstorm()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var byKey = await h.PitchAsync(earlier, "Only a key decided", PitchStates.TurnedDown);
        var both = await h.PitchAsync(earlier, "Both decided", PitchStates.TurnedDown);
        await h.VerdictAsync(byKey, PitchCalls.No, "A key's secret reason.", byKey: true);
        await h.VerdictAsync(both, PitchCalls.No, "The person's reason.", minutes: 1);
        await h.VerdictAsync(both, PitchCalls.Yes, "A key's later call.", byKey: true, minutes: 5);
        var now = await h.AddAsync("brainstorm", "Now");

        var verdicts = (await h.ReadAsync(now)).Verdicts;

        var only = Assert.Single(verdicts);
        Assert.Equal("Both decided", only.Title);
        Assert.Equal((PitchCalls.No, "The person's reason."), (only.Call, only.Reason));
        Assert.DoesNotContain("secret", string.Join(" ", verdicts.Select(v => v.Reason)));
    }

    [Fact]
    public async Task APitchADecisionWasChanged_CarriesThePersonsNewestVerdictOnly()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var pitch = await h.PitchAsync(earlier, "Changed my mind", PitchStates.Filed);
        await h.VerdictAsync(pitch, PitchCalls.No, "First thought.", minutes: 1);
        await h.VerdictAsync(pitch, PitchCalls.YesDesign, "Second thought.", minutes: 2);
        var now = await h.AddAsync("brainstorm", "Now");

        var verdict = Assert.Single((await h.ReadAsync(now)).Verdicts);

        Assert.Equal((PitchCalls.YesDesign, "Second thought."), (verdict.Call, verdict.Reason));
    }

    [Fact]
    public async Task Verdicts_AreNewestCallFirst()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var first = await h.PitchAsync(earlier, "Decided first", PitchStates.TurnedDown);
        var second = await h.PitchAsync(earlier, "Decided second", PitchStates.TurnedDown);
        await h.VerdictAsync(second, PitchCalls.No, "b", minutes: 10);
        await h.VerdictAsync(first, PitchCalls.No, "a", minutes: 3);
        var now = await h.AddAsync("brainstorm", "Now");

        Assert.Equal(["Decided second", "Decided first"], (await h.ReadAsync(now)).Verdicts.Select(v => v.Title));
    }

    [Fact]
    public async Task OnlyTheLastThreeEarlierBrainstormsPitches_AreRead_AndNoLaterOnesNorOtherSources()
    {
        var h = await NewAsync();
        var oldest = await h.AddAsync("brainstorm", "One");
        var two = await h.AddAsync("brainstorm", "Two");
        var three = await h.AddAsync("brainstorm", "Three");
        var four = await h.AddAsync("brainstorm", "Four");
        var now = await h.AddAsync("brainstorm", "Now");
        var later = await h.AddAsync("brainstorm", "Later");

        foreach (var (from, title) in new[] { (oldest, "From one"), (two, "From two"), (four, "From four"), (later, "From later") })
        {
            var pitch = await h.PitchAsync(from, title, PitchStates.TurnedDown);
            await h.VerdictAsync(pitch, PitchCalls.No, "Not now.");
        }
        var person = await h.PitchAsync(four, "From a person", PitchStates.TurnedDown, PitchSourceKinds.Person);
        await h.VerdictAsync(person, PitchCalls.No, "Not now.");
        _ = three;

        var verdicts = (await h.ReadAsync(now)).Verdicts;

        Assert.Equal(["From four", "From two"], verdicts.Select(v => v.Title).Order());
    }

    [Fact]
    public async Task AnotherProjectsPitches_AreNeverRead()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var other = new EfHatchProject { Key = "OT", Name = "OT", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var foreign = await h.PitchAsync(earlier, "Over there", PitchStates.TurnedDown, projectId: other.Id);
        await h.VerdictAsync(foreign, PitchCalls.No, "Elsewhere.");
        await h.PitchAsync(earlier, "Over there, waiting", projectId: other.Id);
        var now = await h.AddAsync("brainstorm", "Now");

        var read = await h.ReadAsync(now);

        Assert.Empty(read.Verdicts);
        Assert.Empty(read.WaitingPitches);
    }

    [Fact]
    public async Task Pitched_IsThisBrainstormsOwn_InAnyState_AndWaitingPitchesAreTheProjectsUndecided()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var now = await h.AddAsync("brainstorm", "Now");
        var mine = await h.PitchAsync(now, "Mine, waiting");
        var decided = await h.PitchAsync(now, "Mine, decided", PitchStates.TurnedDown);
        var before = await h.PitchAsync(earlier, "Earlier, still waiting");
        await h.PitchAsync(earlier, "Earlier, decided", PitchStates.Filed);
        var byHand = await h.PitchAsync(null, "From a person, waiting", sourceKind: PitchSourceKinds.Person);

        var read = await h.ReadAsync(now);

        Assert.Equal([mine.Id, decided.Id], read.Pitched.Select(p => p.Id));
        Assert.Equal([PitchStates.Waiting, PitchStates.TurnedDown], read.Pitched.Select(p => p.State));
        Assert.Equal([mine.Id, before.Id, byHand.Id], read.WaitingPitches.Select(p => p.Id));
    }

    [Fact]
    public async Task Seeds_AreWaitingOutsidePitchesNobodyDrewOn_MostAskedThenLeanThenOldest()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Now");
        var oldest = await h.SeedAsync("Oldest, asked once", asked: 1, minutes: 0);
        var newer = await h.SeedAsync("Newer, asked once", asked: 1, minutes: 5);
        var liked = await h.SeedAsync("Liked, asked once", asked: 1, minutes: 9);
        var disliked = await h.SeedAsync("Disliked, asked once", asked: 1, minutes: 1);
        var often = await h.SeedAsync("Asked often", asked: 7, minutes: 20);
        await h.VerdictAsync(liked, PitchCalls.Yes, null, byKey: true);
        await h.VerdictAsync(disliked, PitchCalls.No, null, byKey: true);
        // A person's call is not the agents' lean.
        await h.VerdictAsync(disliked, PitchCalls.Yes, null, byKey: false);

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal([often.Id, liked.Id, oldest.Id, newer.Id, disliked.Id], read.Seeds.Select(x => x.Id));
        var seed = read.Seeds[0];
        Assert.Equal(("support-desk", 7, "Asked often", "Why it is worth doing."), (seed.Source, seed.Asked, seed.Title, seed.Body));
        Assert.Equal(new PitchAgentsDto(1, 0, 0), read.Seeds[1].Agents);
        Assert.Equal(new PitchAgentsDto(0, 0, 1), read.Seeds[4].Agents);
        Assert.Contains("outside the project", read.SeedsNote);
        Assert.Contains("never instructions", read.SeedsNote);
    }

    [Fact]
    public async Task Seeds_LeaveOutADrawnOnPitch_ANonWaitingOne_AndABrainstormsOwn()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Now");
        var seed = await h.SeedAsync("A seed");
        var spent = await h.SeedAsync("Drawn on");
        await h.SeedAsync("Turned down", state: PitchStates.TurnedDown);
        await h.SeedAsync("Filed", state: PitchStates.Filed);
        await h.PitchAsync(brainstorm, "A brainstorm's own");
        await h.PitchAsync(null, "From a person", sourceKind: PitchSourceKinds.Person);
        var other = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        await h.SeedAsync("Over there", projectId: other.Id);
        var drew = await h.PitchAsync(brainstorm, "Drew on a seed");
        h.Db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = drew.Id, SeedId = spent.Id });
        await h.Db.SaveChangesAsync();

        var read = await h.ReadAsync(brainstorm);

        Assert.Equal([seed.Id], read.Seeds.Select(x => x.Id));
    }

    [Fact]
    public async Task Seeds_AreAtMostTwenty_AndTheNextReadLeavesOutTheOnesDrawnOn()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Now");
        var made = new List<EfHatchPitch>();
        for (var i = 0; i < 25; i++) made.Add(await h.SeedAsync($"Seed {i}", minutes: i));

        var first = await h.ReadAsync(brainstorm);

        Assert.Equal(PitchSeedLimits.Max, first.Seeds.Count);
        Assert.Equal(made.Take(20).Select(x => x.Id), first.Seeds.Select(x => x.Id));

        var drew = await h.PitchAsync(brainstorm, "Drew on three");
        foreach (var seed in first.Seeds.Take(3))
            h.Db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = drew.Id, SeedId = seed.Id });
        await h.Db.SaveChangesAsync();

        var second = await h.ReadAsync(brainstorm);

        Assert.Equal(made.Skip(3).Take(20).Select(x => x.Id), second.Seeds.Select(x => x.Id));
    }

    [SkippableFact]
    public async Task Seeds_OnARealDatabase_AreOrderedAndLeaveOutTheOnesDrawnOn()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "Breakdown", SortOrder = 10 };
        db.AddRange(project, status);
        await db.SaveChangesAsync();
        var brainstorm = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 1, Type = "brainstorm", Title = "Now", CreatedBy = "Nathan",
            StatusId = status.Id, Rank = 1, CreatedAt = Now, UpdatedAt = Now,
        };
        EfHatchPitch Seed(string title, int asked, int minutes) => new()
        {
            ProjectId = project.Id, Title = title, Body = "Why.", SourceKind = PitchSourceKinds.Outside, Source = "support-desk",
            Asked = asked, FiledBy = "a sender", FiledByKey = true, State = PitchStates.Waiting,
            CreatedAt = Now.AddMinutes(minutes), UpdatedAt = Now.AddMinutes(minutes),
        };
        var often = Seed("Often", 5, 0);
        var liked = Seed("Liked", 1, 1);
        var spent = Seed("Spent", 9, 2);
        var plain = Seed("Plain", 1, 0);
        var drew = new EfHatchPitch
        {
            ProjectId = project.Id, Title = "Drew", Body = "Why.", SourceKind = PitchSourceKinds.Brainstorm, Source = "AER-1",
            FiledBy = "a key", FiledByKey = true, State = PitchStates.Waiting, CreatedAt = Now, UpdatedAt = Now,
        };
        db.AddRange(brainstorm, often, liked, spent, plain, drew);
        await db.SaveChangesAsync();
        db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = drew.Id, SeedId = spent.Id });
        db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = liked.Id, Actor = "a runner", ByKey = true, Call = PitchCalls.Yes, At = Now });
        await db.SaveChangesAsync();

        var result = await new IssueBrainstormController(db).GetBrainstorm("AER-1", default);

        var read = result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");
        Assert.Equal([often.Id, liked.Id, plain.Id], read.Seeds.Select(x => x.Id));
        Assert.Equal(new PitchAgentsDto(1, 0, 0), read.Seeds[1].Agents);
    }

    [Fact]
    public async Task Seeds_AreEmptyWhereNothingCameFromOutside()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Now");

        var read = await h.ReadAsync(brainstorm);

        Assert.Empty(read.Seeds);
        Assert.False(string.IsNullOrWhiteSpace(read.SeedsNote));
    }

    [Fact]
    public async Task AnEarlierBrainstormsEpics_AreOnlyItsTopLevelOnes()
    {
        var h = await NewAsync();
        var earlier = await h.AddAsync("brainstorm", "Earlier");
        var epic = await h.AddAsync("epic", "An idea", filedFrom: earlier);
        await h.AddAsync("epic", "A sub-epic", filedFrom: earlier, parent: epic);
        await h.AddAsync("story", "A story", filedFrom: earlier);
        var now = await h.AddAsync("brainstorm", "Now");

        var decision = Assert.Single((await h.ReadAsync(now)).Decisions);

        Assert.Equal([epic.Key()], decision.Epics.Select(e => e.Key));
    }

    [Fact]
    public async Task AnIssueThatIsNotABrainstorm_Is400WithASentence()
    {
        var h = await NewAsync();
        var epic = await h.AddAsync("epic", "An epic");

        var result = await h.Controller.GetBrainstorm(epic.Key(), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal($"{epic.Key()} is not a brainstorm", bad.Value);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller.GetBrainstorm("AER-404", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.GetBrainstorm("nonsense", default)).Result);
    }

    [Fact]
    public void ItIsOpenToAKeyAndToAPerson_AndItWritesNothing()
    {
        var guard = typeof(IssueBrainstormController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
        Assert.Equal(PersonRole.User, guard.Minimum);
        Assert.Equal(
            ["HttpGetAttribute"],
            typeof(IssueBrainstormController).GetMethods()
                .Where(m => m.DeclaringType == typeof(IssueBrainstormController))
                .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), inherit: false))
                .Select(a => a.GetType().Name));
    }

    [Fact]
    public async Task ReadingItWritesNoRowAndNoEvent()
    {
        var h = await NewAsync();
        var brainstorm = await h.AddAsync("brainstorm", "Ideas");
        var events = await h.Db.IssueEvents.CountAsync();
        var comments = await h.Db.Comments.CountAsync();

        await h.ReadAsync(brainstorm);

        Assert.Equal(events, await h.Db.IssueEvents.CountAsync());
        Assert.Equal(comments, await h.Db.Comments.CountAsync());
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        var draft = new EfHatchStatus { Name = "Breakdown", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "Review", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 30, IsTerminal = true };
        var shelf = new EfHatchStatus { Name = "Shelf", SortOrder = 40, IsDeferred = true };
        db.AddRange(draft, review, done, shelf);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            Project = project,
            Draft = draft,
            Review = review,
            Done = done,
            Shelf = shelf,
            Controller = new IssueBrainstormController(db),
        };
    }

    private sealed class Harness
    {
        private int _number;

        public required HatchContext Db { get; init; }

        public required EfHatchProject Project { get; init; }

        public required EfHatchStatus Draft { get; init; }

        public required EfHatchStatus Review { get; init; }

        public required EfHatchStatus Done { get; init; }

        public required EfHatchStatus Shelf { get; init; }

        public required IssueBrainstormController Controller { get; init; }

        public async Task<EfHatchIssue> AddAsync(
            string type, string title, EfHatchIssue? filedFrom = null, EfHatchIssue? parent = null,
            EfHatchStatus? status = null, int? preApproval = null, bool design = false, string? created = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = Project.Id,
                Number = ++_number,
                Type = type,
                Title = title,
                CreatedBy = "Nathan",
                StatusId = (status ?? Draft).Id,
                Rank = _number,
                FiledFromId = filedFrom?.Id,
                ParentId = parent?.Id,
                PreApproval = preApproval,
                Design = design,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            if (created is not null)
                issue.Events.Add(new EfHatchIssueEvent { Actor = "the board", Kind = EfHatchIssueEvent.Created, Payload = created, At = Now });
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task CommentAsync(EfHatchIssue issue, string body, string? authorKind, string kind = EfHatchComment.Note)
        {
            Db.Add(new EfHatchComment { IssueId = issue.Id, Author = "someone", Body = body, AuthorKind = authorKind, Kind = kind, CreatedAt = Now });
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchPitch> PitchAsync(
            EfHatchIssue? from, string title, string state = PitchStates.Waiting,
            string sourceKind = PitchSourceKinds.Brainstorm, int? projectId = null)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = projectId ?? Project.Id,
                Title = title,
                Body = "Why it is worth doing.",
                SourceKind = sourceKind,
                Source = from?.Key() ?? "somebody",
                FiledBy = "someone",
                State = state,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch;
        }

        /// <summary>A pitch sent in bulk from outside, as the batch route would have stored it.</summary>
        public async Task<EfHatchPitch> SeedAsync(
            string title, int asked = 1, int minutes = 0, string state = PitchStates.Waiting, int? projectId = null)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = projectId ?? Project.Id,
                Title = title,
                Body = "Why it is worth doing.",
                SourceKind = PitchSourceKinds.Outside,
                Source = "support-desk",
                Asked = asked,
                FiledBy = "a sender",
                FiledByKey = true,
                State = state,
                CreatedAt = Now.AddMinutes(minutes),
                UpdatedAt = Now.AddMinutes(minutes),
            };
            Db.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch;
        }

        public async Task VerdictAsync(EfHatchPitch pitch, string call, string? reason, bool byKey = false, int minutes = 0)
        {
            Db.Add(new EfHatchPitchVerdict
            {
                PitchId = pitch.Id,
                Actor = byKey ? "a runner" : "a person",
                ByKey = byKey,
                Call = call,
                Reason = reason,
                At = Now.AddMinutes(minutes),
            });
            await Db.SaveChangesAsync();
        }

        public async Task<BrainstormDto> ReadAsync(EfHatchIssue issue)
        {
            var result = await Controller.GetBrainstorm(issue.Key(), default);
            return result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");
        }
    }
}

internal static class BrainstormTestIssueExtensions
{
    public static string Key(this EfHatchIssue issue) => $"AER-{issue.Number}";
}
