using System.Security.Cryptography;
using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PitchesController"/> on the paths EF's in-memory provider can
/// run: filing, listing and reading a pitch, with the caller's scope applied
/// through a real <see cref="RequestScope"/>, and every refusal in a sentence.
/// The same routes are held to the whole scope matrix in
/// <c>ScopeRouteMatrixTests</c>.
/// </summary>
public class PitchesControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    // ---- Filing ----

    [Fact]
    public async Task AddPitch_APersonFilesOne_ItReadsBackWaitingWithTheirName()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.Equal(PitchSourceKinds.Person, pitch.SourceKind);
        Assert.Equal("a person", pitch.Source);
        Assert.Equal("a person", pitch.FiledBy);
        Assert.False(pitch.FiledByKey);
        Assert.Equal("AER", pitch.ProjectKey);
        Assert.Null(pitch.IssueKey);
        Assert.Equal(Now, pitch.CreatedAt);
        Assert.Equal(pitch.CreatedAt, pitch.UpdatedAt);

        var read = Value(await h.Controller().GetPitch(pitch.Id, default));
        Assert.Equal(PitchStates.Waiting, read.State);
        Assert.Equal(PitchSourceKinds.Person, read.SourceKind);
        Assert.Equal("a person", read.Source);
    }

    [Fact]
    public async Task AddPitch_AnswersCreatedAtItsOwnRoute()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default);

        var created = Assert.IsType<CreatedResult>(result.Result);
        Assert.Equal($"/api/pitches/{((PitchDto)created.Value!).Id}", created.Location);
    }

    [Fact]
    public async Task AddPitch_AKeyNamingABrainstorm_ReadsBackWithSourceKindBrainstormAndItsKey()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectA, 7, "brainstorm");

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "aer-7"), default));

        Assert.Equal(PitchSourceKinds.Brainstorm, pitch.SourceKind);
        Assert.Equal("AER-7", pitch.Source);
        Assert.True(pitch.FiledByKey);
        Assert.Equal("a key", pitch.FiledBy);

        var read = Value(await h.Controller().GetPitch(pitch.Id, default));
        Assert.Equal(PitchSourceKinds.Brainstorm, read.SourceKind);
        Assert.Equal("AER-7", read.Source);
    }

    [Fact]
    public async Task AddPitch_AKeyWithNoBrainstorm_IsSourceKindKeyAndItsName()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(PitchSourceKinds.Key, pitch.SourceKind);
        Assert.Equal("a key", pitch.Source);
        Assert.True(pitch.FiledByKey);
    }

    [Fact]
    public async Task AddPitch_AKeyHoldingAClaim_RecordsTheIssueItWasWorking()
    {
        var h = await NewAsync();
        var working = await h.SeedIssueAsync(h.ProjectA, 7, "task");
        await h.ClaimAsync(working, h.Key.Name, Now);

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(working.Id, await h.FiledDuringAsync(pitch.Id));
    }

    [Fact]
    public async Task AddPitch_AKeyHoldingSeveralClaims_RecordsTheNewest()
    {
        var h = await NewAsync();
        var newest = await h.SeedIssueAsync(h.ProjectA, 7, "task");
        var older = await h.SeedIssueAsync(h.ProjectA, 8, "task");
        await h.ClaimAsync(newest, h.Key.Name, Now.AddSeconds(-10));
        await h.ClaimAsync(older, h.Key.Name, Now.AddSeconds(-60));

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(newest.Id, await h.FiledDuringAsync(pitch.Id));
    }

    [Fact]
    public async Task AddPitch_WithNoLiveClaimOfItsOwn_RecordsNoIssue()
    {
        var h = await NewAsync();
        var lapsed = await h.SeedIssueAsync(h.ProjectA, 7, "task");
        var anothers = await h.SeedIssueAsync(h.ProjectA, 8, "task");
        await h.ClaimAsync(lapsed, h.Key.Name, Now.AddHours(-2));
        await h.ClaimAsync(anothers, "another key", Now);

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Null(await h.FiledDuringAsync(pitch.Id));
    }

    [Fact]
    public async Task AddPitch_APersonsOrABrainstormsPitch_RecordsNoIssue()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectA, 7, "brainstorm");
        var working = await h.SeedIssueAsync(h.ProjectA, 8, "task");
        await h.ClaimAsync(working, h.Key.Name, Now);
        await h.ClaimAsync(await h.SeedIssueAsync(h.ProjectA, 9, "task"), "a person", Now);

        var byPerson = Created(await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));
        var brainstormed = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "AER-7"), default));

        Assert.Null(await h.FiledDuringAsync(byPerson.Id));
        Assert.Null(await h.FiledDuringAsync(brainstormed.Id));
    }

    [Fact]
    public async Task AddPitch_AKeyOutOfScope_Is404AndNothingIsWritten()
    {
        var h = await NewAsync();
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var result = await h.Controller(h.Key, scope).AddPitch(new PitchCreateRequest(h.ProjectB, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_AProjectThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(999_999, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_AListIsNotAHomeForAPitch()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ListId, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyNamingAnEpic_Is400SayingItIsAnEpic()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectA, 3, "epic");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "AER-3"), default);

        Assert.Contains("AER-3 is an epic, not a brainstorm", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyInAnotherProject_Is400SayingSo()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectB, 4, "brainstorm");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "OPS-4"), default);

        Assert.Contains("OPS-4 is in another project, not AER", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyThatIsNotAnIssue_Is400()
    {
        var h = await NewAsync();

        Assert.Contains("is not an issue key", Refusal(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "t", "b", "nonsense"), default)));
        Assert.Contains("there is no issue AER-99", Refusal(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "t", "b", "AER-99"), default)));
    }

    [Fact]
    public async Task AddPitch_ATitleOverItsCap_Is400NamingTheCap()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, new string('x', EfHatchIssue.MaxTitleLength + 1), "a body"), default);

        Assert.Equal($"a pitch's title is at most {EfHatchIssue.MaxTitleLength} characters", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABodyOverItsCap_Is400NamingTheCap()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", new string('x', EfHatchIssue.MaxSpecificationLength + 1)), default);

        Assert.Equal($"a pitch's body is at most {EfHatchIssue.MaxSpecificationLength} characters", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ATitleAndBodyOfExactlyTheCap_Pass()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(
            new PitchCreateRequest(h.ProjectA, new string('x', EfHatchIssue.MaxTitleLength), new string('y', EfHatchIssue.MaxSpecificationLength)), default));

        Assert.Equal(EfHatchIssue.MaxTitleLength, pitch.Title.Length);
        Assert.Equal(EfHatchIssue.MaxSpecificationLength, pitch.Body.Length);
    }

    [Fact]
    public async Task AddPitch_TrimsTheTitleAndBody()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "  a title \n", "\t a body  "), default));

        Assert.Equal("a title", pitch.Title);
        Assert.Equal("a body", pitch.Body);
    }

    [Theory]
    [InlineData(null, "a body", "a pitch needs a title")]
    [InlineData("   ", "a body", "a pitch needs a title")]
    [InlineData("a title", null, "a pitch needs a body")]
    [InlineData("a title", " ", "a pitch needs a body")]
    public async Task AddPitch_AMissingTitleOrBody_Is400(string? title, string? body, string sentence)
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, title, body), default);

        Assert.Equal(sentence, Refusal(result));
    }

    [Fact]
    public async Task AddPitch_AMissingProject_Is400()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(null, "a title", "a body"), default);

        Assert.Equal("a pitch needs a project", Refusal(result));
    }

    // ---- Sending in bulk ----

    private static PitchBatchItemRequest Idea(string title, string? reference = null, int? asked = null) =>
        new(title, "a body", reference, asked);

    private static PitchBatchRequest Batch(int projectId, string source, params PitchBatchItemRequest[] pitches) =>
        new(projectId, source, pitches);

    [Fact]
    public async Task AddPitchBatch_AKeySendsThreeNewIdeas_ThreePitchesReadBackWaitingAndOutside()
    {
        var h = await NewAsync();

        var result = Value(await h.Controller(h.Key).AddPitchBatch(
            Batch(h.ProjectA, "support-desk", Idea("one", asked: 3), Idea("two"), Idea("three", asked: 12)), default));

        Assert.Equal(3, result.Created);
        Assert.Equal(0, result.Raised);
        Assert.Equal(0, result.Unchanged);
        Assert.All(result.Results, r => Assert.Equal(PitchBatchOutcomes.Created, r.Outcome));

        var read = Value(await h.Controller().GetPitches([h.ProjectA], null, [PitchSourceKinds.Outside], "support-desk", 50, 0, null, false, default));
        Assert.Equal(3, read.Total);
        Assert.All(read.Pitches, p =>
        {
            Assert.Equal(PitchStates.Waiting, p.State);
            Assert.Equal(PitchSourceKinds.Outside, p.SourceKind);
            Assert.Equal("support-desk", p.Source);
            Assert.Equal("a key", p.FiledBy);
            Assert.True(p.FiledByKey);
        });
        var asked = result.Results.Select(r => read.Pitches.Single(p => p.Id == r.Id).Asked).ToArray();
        Assert.Equal([3, 1, 12], asked);
    }

    [Fact]
    public async Task AddPitchBatch_TheSameBatchAgain_IsUnchangedAndWritesNothing()
    {
        var h = await NewAsync();
        var batch = Batch(h.ProjectA, "support-desk", Idea("one", asked: 3), Idea("two"), Idea("three"));
        var first = Value(await h.Controller(h.Key).AddPitchBatch(batch, default));
        var before = await h.Db.Pitches.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        h.Time.Advance(TimeSpan.FromHours(1));

        var again = Value(await h.Controller(h.Key).AddPitchBatch(batch, default));

        Assert.Equal(0, again.Created);
        Assert.Equal(0, again.Raised);
        Assert.Equal(3, again.Unchanged);
        Assert.All(again.Results, r => Assert.Equal(PitchBatchOutcomes.Unchanged, r.Outcome));
        Assert.Equal(first.Results.Select(r => r.Id), again.Results.Select(r => r.Id));
        var after = await h.Db.Pitches.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(before.Select(p => (p.Id, p.Asked, p.UpdatedAt)), after.Select(p => (p.Id, p.Asked, p.UpdatedAt)));
    }

    [Fact]
    public async Task AddPitchBatch_AnIdeaSentAgainWithAHigherAsked_IsRaisedAndNothingElseChanges()
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one", asked: 3)), default);
        var before = await h.Db.Pitches.AsNoTracking().SingleAsync();
        h.Time.Advance(TimeSpan.FromHours(1));

        var result = Value(await h.Controller(h.Key).AddPitchBatch(
            new PitchBatchRequest(h.ProjectA, "support-desk", [new PitchBatchItemRequest("one", "a different body", null, 9)]), default));

        Assert.Equal(1, result.Raised);
        Assert.Equal(PitchBatchOutcomes.Raised, result.Results[0].Outcome);
        var after = await h.Db.Pitches.AsNoTracking().SingleAsync();
        Assert.Equal(9, after.Asked);
        Assert.Equal(before.Title, after.Title);
        Assert.Equal(before.Body, after.Body);
        Assert.Equal(before.State, after.State);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
    }

    [Fact]
    public async Task AddPitchBatch_ALowerAskedThanTheOneHeld_IsUnchanged()
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one", asked: 9)), default);

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one", asked: 2)), default));

        Assert.Equal(1, result.Unchanged);
        Assert.Equal(9, (await h.Db.Pitches.AsNoTracking().SingleAsync()).Asked);
    }

    [Fact]
    public async Task AddPitchBatch_ARepeatWithADifferentTitleButTheSameRef_IsTheSamePitch()
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("first wording", "  TICKET   42 ")), default);

        var result = Value(await h.Controller(h.Key).AddPitchBatch(
            Batch(h.ProjectA, "support-desk", Idea("second wording", "ticket 42", asked: 2)), default));

        Assert.Equal(1, result.Raised);
        var pitch = await h.Db.Pitches.AsNoTracking().SingleAsync();
        Assert.Equal("first wording", pitch.Title);
        Assert.Equal(2, pitch.Asked);
        Assert.Equal("ticket 42", pitch.MatchKey);
    }

    [Fact]
    public async Task AddPitchBatch_ARepeatWithNoRefAndATitleDifferingInCaseAndSpacing_IsTheSamePitch()
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("Dark  Mode")), default);

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("  dark mode ", asked: 4)), default));

        Assert.Equal(1, result.Raised);
        Assert.Equal(1, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_TheSameIdeaFromASecondSource_IsASecondPitch()
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one")), default);

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "sales-calls", Idea("one")), default));

        Assert.Equal(1, result.Created);
        Assert.Equal(2, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_TwoIdeasWithOneMatchKeyInOneBatch_MakeOnePitchHoldingTheLargerAsked()
    {
        var h = await NewAsync();

        var result = Value(await h.Controller(h.Key).AddPitchBatch(
            Batch(h.ProjectA, "support-desk", Idea("one", "r1", asked: 2), Idea("other", "R1", asked: 7), Idea("third", "r1", asked: 5)), default));

        var pitch = await h.Db.Pitches.AsNoTracking().SingleAsync();
        Assert.Equal(7, pitch.Asked);
        Assert.Equal("one", pitch.Title);
        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Raised);
        Assert.Equal(1, result.Unchanged);
        Assert.All(result.Results, r => Assert.Equal(pitch.Id, r.Id));
    }

    [Theory]
    [InlineData(PitchStates.TurnedDown)]
    [InlineData(PitchStates.Filed)]
    public async Task AddPitchBatch_ARepeatOfADecidedPitch_RaisesItsCountAndLeavesItsState(string state)
    {
        var h = await NewAsync();
        await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one")), default);
        var stored = await h.Db.Pitches.SingleAsync();
        stored.State = state;
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("one", asked: 6)), default));

        Assert.Equal(1, result.Raised);
        var after = await h.Db.Pitches.AsNoTracking().SingleAsync();
        Assert.Equal(state, after.State);
        Assert.Equal(6, after.Asked);
    }

    [Fact]
    public async Task AddPitchBatch_AnIdeaAlreadyHeldByTheSource_IsFoundByItsMatchKey()
    {
        var h = await NewAsync();
        var id = await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", "ticket 42", asked: 2);
        await h.SeedOutsidePitchAsync(h.ProjectB, "support-desk", "ticket 42");

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", Idea("worded anew", "Ticket 42", asked: 5)), default));

        Assert.Equal(id, result.Results[0].Id);
        Assert.Equal(PitchBatchOutcomes.Raised, result.Results[0].Outcome);
        Assert.Equal(5, (await h.Db.Pitches.AsNoTracking().SingleAsync(p => p.Id == id)).Asked);
        Assert.Equal(2, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_AnEmptyBatch_Is200WithNothingDone()
    {
        var h = await NewAsync();

        var result = Value(await h.Controller(h.Key).AddPitchBatch(new PitchBatchRequest(h.ProjectA, "support-desk", null), default));

        Assert.Empty(result.Results);
        Assert.Equal(0, result.Created + result.Raised + result.Unchanged);
    }

    public static TheoryData<string, string> Refusals => new()
    {
        { "title", "pitch 2: a pitch needs a title" },
        { "long-title", "pitch 2: a pitch's title is at most 300 characters" },
        { "body", "pitch 2: a pitch needs a body" },
        { "long-body", "pitch 2: a pitch's body is at most 20000 characters" },
        { "long-ref", "pitch 2: a pitch's ref is at most 2000 characters" },
        { "asked-zero", "pitch 2: asked is between 1 and 1000000 - not 0" },
        { "asked-huge", "pitch 2: asked is between 1 and 1000000 - not 1000001" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task AddPitchBatch_ABadCap_Is400NamingItAndThePitch_AndNothingIsWritten(string which, string sentence)
    {
        var h = await NewAsync();
        PitchBatchItemRequest bad = which switch
        {
            "title" => new("  ", "a body"),
            "long-title" => new(new string('t', 301), "a body"),
            "body" => new("two", " "),
            "long-body" => new("two", new string('b', 20_001)),
            "long-ref" => new("two", "a body", new string('r', 2001)),
            "asked-zero" => new("two", "a body", null, 0),
            _ => new("two", "a body", null, 1_000_001),
        };

        var result = await h.Controller(h.Key).AddPitchBatch(new PitchBatchRequest(h.ProjectA, "support-desk", [Idea("one"), bad]), default);

        Assert.Equal(sentence, Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_MoreThanTheBatchCap_Is400NamingTheCapAndTheCount()
    {
        var h = await NewAsync();
        var ideas = Enumerable.Range(0, 101).Select(i => Idea($"idea {i}")).ToArray();

        var result = await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", ideas), default);

        Assert.Equal("a batch is at most 100 pitches - not 101", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_AHundredIdeas_AreAccepted()
    {
        var h = await NewAsync();
        var ideas = Enumerable.Range(0, 100).Select(i => Idea($"idea {i}")).ToArray();

        var result = Value(await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, "support-desk", ideas), default));

        Assert.Equal(100, result.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Support Desk")]
    [InlineData("support_desk")]
    public async Task AddPitchBatch_ABadSource_Is400AndNothingIsWritten(string? source)
    {
        var h = await NewAsync();

        var result = await h.Controller(h.Key).AddPitchBatch(new PitchBatchRequest(h.ProjectA, source, [Idea("one")]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_ASourceOverFortyCharacters_Is400()
    {
        var h = await NewAsync();

        var result = await h.Controller(h.Key).AddPitchBatch(Batch(h.ProjectA, new string('a', 41), Idea("one")), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task AddPitchBatch_AKeyOutOfScope_Is404AndNothingIsWritten()
    {
        var h = await NewAsync();
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var result = await h.Controller(h.Key, scope).AddPitchBatch(Batch(h.ProjectB, "support-desk", Idea("one")), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitchBatch_AProjectThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        var result = await h.Controller(h.Key).AddPitchBatch(Batch(999_999, "support-desk", Idea("one")), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    // ---- Listing ----

    [Fact]
    public async Task GetPitches_FiltersByProject()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "in a");
        await h.SeedPitchAsync(h.ProjectB, "in b");

        var page = Value(await h.Controller().GetPitches([h.ProjectB], null, null, null, 50, 0, null, false, default));

        Assert.Equal(["in b"], page.Pitches.Select(p => p.Title));
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task GetPitches_FiltersByState()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "waiting one");
        await h.SeedPitchAsync(h.ProjectA, "turned down one", state: PitchStates.TurnedDown);

        var page = Value(await h.Controller().GetPitches(null, PitchStates.TurnedDown, null, null, 50, 0, null, false, default));

        Assert.Equal(["turned down one"], page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitches_FiltersBySourceKindAndSource()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "from a person", sourceKind: PitchSourceKinds.Person, source: "ann");
        await h.SeedPitchAsync(h.ProjectA, "from a brainstorm", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");
        await h.SeedPitchAsync(h.ProjectA, "from another brainstorm", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-8");

        var byKind = Value(await h.Controller().GetPitches(null, null, [PitchSourceKinds.Brainstorm], null, 50, 0, null, false, default));
        var bySource = Value(await h.Controller().GetPitches(null, null, null, "AER-8", 50, 0, null, false, default));
        var byBoth = Value(await h.Controller().GetPitches(null, null, [PitchSourceKinds.Person], "AER-8", 50, 0, null, false, default));

        Assert.Equal(2, byKind.Total);
        Assert.Equal(["from another brainstorm"], bySource.Pitches.Select(p => p.Title));
        Assert.Empty(byBoth.Pitches);
    }

    [Fact]
    public async Task GetPitches_OrdersWaitingOldestFirst_ThenDecidedMostRecentlyDecidedFirst()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "decided early", state: PitchStates.Filed, at: Now.AddDays(-1), updatedAt: Now.AddDays(-5));
        await h.SeedPitchAsync(h.ProjectA, "waiting new", at: Now.AddDays(-2));
        await h.SeedPitchAsync(h.ProjectA, "decided late", state: PitchStates.TurnedDown, at: Now.AddDays(-9), updatedAt: Now.AddDays(-1));
        await h.SeedPitchAsync(h.ProjectA, "waiting old", at: Now.AddDays(-8));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, null, false, default));

        Assert.Equal(["waiting old", "waiting new", "decided late", "decided early"], page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitches_PagesAndReportsTheTotalAheadOfPaging()
    {
        var h = await NewAsync();
        for (var i = 1; i <= 5; i++) await h.SeedPitchAsync(h.ProjectA, $"pitch {i}", at: Now.AddMinutes(i));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 2, 2, null, false, default));

        Assert.Equal(["pitch 3", "pitch 4"], page.Pitches.Select(p => p.Title));
        Assert.Equal(5, page.Total);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task GetPitches_ALimitOutOfRange_Is400(int limit)
    {
        var h = await NewAsync();

        var result = await h.Controller().GetPitches(null, null, null, null, limit, 0, null, false, default);

        Assert.Equal($"a limit is between 1 and {PitchesController.MaxLimit} - not {limit}", Refusal(result));
    }

    [Fact]
    public async Task GetPitches_ANegativeOffset_Is400()
    {
        var h = await NewAsync();

        Assert.Contains("an offset is not negative", Refusal(await h.Controller().GetPitches(null, null, null, null, 50, -1, null, false, default)));
    }

    [Fact]
    public async Task GetPitches_AnUnknownStateOrSourceKind_Is400ListingTheAllowedOnes()
    {
        var h = await NewAsync();

        Assert.Contains("waiting, turned_down, filed", Refusal(await h.Controller().GetPitches(null, "maybe", null, null, 50, 0, null, false, default)));
        Assert.Contains("brainstorm, person, key", Refusal(await h.Controller().GetPitches(null, null, ["dream"], null, 50, 0, null, false, default)));
        Assert.Contains("not \"dream\"", Refusal(await h.Controller().GetPitches(null, null, [PitchSourceKinds.Person, "dream"], null, 50, 0, null, false, default)));
    }

    [Fact]
    public async Task GetPitches_RepeatedSourceKinds_ListTheirUnionAndNoOthers()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "from a person", sourceKind: PitchSourceKinds.Person, source: "ann");
        await h.SeedPitchAsync(h.ProjectA, "from a brainstorm", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");
        await h.SeedPitchAsync(h.ProjectA, "from outside", sourceKind: PitchSourceKinds.Outside, source: "support-desk");

        var page = Value(await h.Controller().GetPitches(null, null, [PitchSourceKinds.Brainstorm, PitchSourceKinds.Person], null, 50, 0, null, false, default));

        Assert.Equal(2, page.Total);
        Assert.DoesNotContain("from outside", page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitchSources_CountsPerOutsideSourceAndPerOtherKind_MostFirst()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "b1", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");
        await h.SeedPitchAsync(h.ProjectA, "b2", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-8");
        await h.SeedPitchAsync(h.ProjectA, "p1", sourceKind: PitchSourceKinds.Person, source: "ann");
        await h.SeedPitchAsync(h.ProjectA, "k1", sourceKind: PitchSourceKinds.Key, source: "runner");
        await h.SeedPitchAsync(h.ProjectA, "o1", sourceKind: PitchSourceKinds.Outside, source: "support-desk");
        await h.SeedPitchAsync(h.ProjectA, "o2", sourceKind: PitchSourceKinds.Outside, source: "support-desk");
        await h.SeedPitchAsync(h.ProjectA, "o3", sourceKind: PitchSourceKinds.Outside, source: "public-form");
        await h.SeedPitchAsync(h.ProjectA, "o4 decided", sourceKind: PitchSourceKinds.Outside, source: "public-form", state: PitchStates.Filed);

        var read = Value(await h.Controller().GetPitchSources(null, PitchStates.Waiting, default));

        Assert.Equal(
            [
                (PitchSourceKinds.Brainstorm, (string?)null, 2),
                (PitchSourceKinds.Outside, "support-desk", 2),
                (PitchSourceKinds.Key, null, 1),
                (PitchSourceKinds.Outside, "public-form", 1),
                (PitchSourceKinds.Person, null, 1),
            ],
            read.Sources.Select(s => (s.SourceKind, s.Source, s.Count)));
    }

    [Fact]
    public async Task GetPitchSources_WithNoState_CountsEveryState()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "waiting", sourceKind: PitchSourceKinds.Person);
        await h.SeedPitchAsync(h.ProjectA, "decided", sourceKind: PitchSourceKinds.Person, state: PitchStates.TurnedDown);

        var read = Value(await h.Controller().GetPitchSources(null, null, default));

        Assert.Equal(2, Assert.Single(read.Sources).Count);
    }

    [Fact]
    public async Task GetPitchSources_CountsNothingInAProjectOutsideTheCallersScope()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "in a", sourceKind: PitchSourceKinds.Person);
        await h.SeedPitchAsync(h.ProjectB, "in b", sourceKind: PitchSourceKinds.Person);
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var all = Value(await h.Controller(scope: scope).GetPitchSources(null, null, default));
        var named = Value(await h.Controller(scope: scope).GetPitchSources([h.ProjectB], null, default));

        Assert.Equal(1, Assert.Single(all.Sources).Count);
        Assert.Empty(named.Sources);
    }

    [Fact]
    public async Task GetPitchSources_AnUnknownState_Is400ListingTheAllowedOnes()
    {
        var h = await NewAsync();

        Assert.Contains("waiting, turned_down, filed", Refusal(await h.Controller().GetPitchSources(null, "maybe", default)));
    }

    [Fact]
    public async Task GetPitches_ListsNothingInAProjectOutsideTheCallersScope()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "in a");
        await h.SeedPitchAsync(h.ProjectB, "in b");
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var all = Value(await h.Controller(scope: scope).GetPitches(null, null, null, null, 50, 0, null, false, default));
        var named = Value(await h.Controller(scope: scope).GetPitches([h.ProjectB], null, null, null, 50, 0, null, false, default));

        Assert.Equal(["in a"], all.Pitches.Select(p => p.Title));
        Assert.Equal(1, all.Total);
        Assert.Empty(named.Pitches);
        Assert.Equal(0, named.Total);
    }

    [Fact]
    public async Task GetPitches_CarriesNoVerdictsAndNoCanFile()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "a pitch");

        var pitch = Assert.Single(Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, null, false, default)).Pitches);

        Assert.Null(pitch.Verdicts);
        Assert.Null(pitch.CanFile);
    }

    // ---- Reading ----

    [Fact]
    public async Task GetPitch_ReadsVerdictsNewestFirst_AndTheIssueKeyOfAFiledPitch()
    {
        var h = await NewAsync();
        var issue = await h.SeedIssueAsync(h.ProjectA, 12, "story");
        var id = await h.SeedPitchAsync(h.ProjectA, "a pitch", state: PitchStates.Filed, issueId: issue.Id);
        h.Db.PitchVerdicts.AddRange(
            new EfHatchPitchVerdict { PitchId = id, Actor = "ann", Call = PitchCalls.No, Reason = "not yet", At = Now.AddHours(-2) },
            new EfHatchPitchVerdict { PitchId = id, Actor = "bob", ByKey = true, Call = PitchCalls.Yes, At = Now.AddHours(-1) });
        await h.Db.SaveChangesAsync();

        var pitch = Value(await h.Controller().GetPitch(id, default));

        Assert.Equal("AER-12", pitch.IssueKey);
        Assert.Equal(["bob", "ann"], pitch.Verdicts!.Select(v => v.Actor));
        Assert.True(pitch.Verdicts![0].ByKey);
        Assert.Equal("not yet", pitch.Verdicts![1].Reason);
    }

    [Fact]
    public async Task GetPitch_ThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller().GetPitch(999_999, default)).Result);
    }

    [Fact]
    public async Task GetPitch_InAProjectOutsideTheCallersScope_Is404()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync(h.ProjectB, "in b");
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        Assert.IsType<NotFoundResult>((await h.Controller(scope: scope).GetPitch(id, default)).Result);
        Assert.Equal("in b", Value(await h.Controller().GetPitch(id, default)).Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetPitch_CanFileIsWhatTheAccessServiceSays(bool approves)
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync(h.ProjectA, "a pitch");

        var pitch = Value(await h.Controller(approves: approves).GetPitch(id, default));

        Assert.Equal(approves, pitch.CanFile);
    }

    [Fact]
    public async Task APitchFiledAsAnArea_CarriesItOnTheListAndTheRead_AndTheReadSaysTheProjectHasALadder()
    {
        var h = await NewAsync();
        var filed = await h.SeedPitchAsync(h.ProjectA, "filed", state: PitchStates.Filed);
        var other = await h.SeedPitchAsync(h.ProjectB, "other");
        var area = new EfHatchArea
        {
            ProjectId = h.ProjectA, Position = 1, Name = "Alerts", PitchId = filed, CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Areas.Add(area);
        h.Db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = h.ProjectA, Stages = "{}", Levels = """{"3":{"files":"epic"}}""", Version = 1, UpdatedAt = Now, UpdatedBy = "ann",
        });
        await h.Db.SaveChangesAsync();

        var expected = new PitchAreaDto(area.Id, "Alerts");
        var list = Value(await h.Controller().GetPitches(null, null, null, null));
        Assert.Equal(expected, list.Pitches.Single(p => p.Id == filed).Area);
        Assert.Null(list.Pitches.Single(p => p.Id == other).Area);
        Assert.All(list.Pitches, p => Assert.Null(p.HasLadder));

        var read = Value(await h.Controller().GetPitch(filed, default));
        Assert.Equal((expected, true, (string?)null), (read.Area, read.HasLadder, read.IssueKey));
        Assert.False(Value(await h.Controller().GetPitch(other, default)).HasLadder);
    }

    // ---- Order and unjudged ----

    [Fact]
    public async Task GetPitches_OrderAgents_PutsTheHighestLeanFirstAndTiesOldestFirst()
    {
        var h = await NewAsync();
        var none = await h.SeedPitchAsync(h.ProjectA, "none", at: Now.AddDays(-5));
        var mixed = await h.SeedPitchAsync(h.ProjectA, "yes and design", at: Now.AddDays(-3));
        var tie = await h.SeedPitchAsync(h.ProjectA, "two yeses", at: Now.AddDays(-2));
        var no = await h.SeedPitchAsync(h.ProjectA, "a no", at: Now.AddDays(-4));
        var flipped = await h.SeedPitchAsync(h.ProjectA, "no then yes", at: Now.AddDays(-1), state: PitchStates.Filed);
        await h.VerdictAsync(mixed, "k1", PitchCalls.Yes);
        await h.VerdictAsync(mixed, "k2", PitchCalls.YesDesign);
        await h.VerdictAsync(tie, "k1", PitchCalls.Yes);
        await h.VerdictAsync(tie, "k2", PitchCalls.Yes);
        await h.VerdictAsync(no, "k1", PitchCalls.No);
        await h.VerdictAsync(flipped, "k1", PitchCalls.No, at: Now.AddHours(-3));
        await h.VerdictAsync(flipped, "k1", PitchCalls.Yes, at: Now.AddHours(-2));
        // A person's calls are never counted.
        await h.VerdictAsync(none, "ann", PitchCalls.Yes, byKey: false);
        await h.VerdictAsync(none, "bob", PitchCalls.Yes, byKey: false);

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, PitchOrders.Agents, false, default));

        Assert.Equal(["yes and design", "two yeses", "no then yes", "none", "a no"], page.Pitches.Select(p => p.Title));
        Assert.Equal(new PitchAgentsDto(1, 1, 0), page.Pitches[0].Agents);
        Assert.Equal(new PitchAgentsDto(1, 0, 0), page.Pitches[2].Agents);
        Assert.Equal(new PitchAgentsDto(0, 0, 0), page.Pitches[3].Agents);
        Assert.Equal(new PitchAgentsDto(0, 0, 1), page.Pitches[4].Agents);
    }

    [Fact]
    public async Task GetPitches_OrderAsked_PutsTheMostAskedFirstAndTiesOldestFirst()
    {
        var h = await NewAsync();
        await h.SeedAskedAsync(h.ProjectA, "twice, newer", 2, Now.AddDays(-1));
        await h.SeedAskedAsync(h.ProjectA, "once", 1, Now.AddDays(-9));
        await h.SeedAskedAsync(h.ProjectA, "five times", 5, Now.AddDays(-2));
        await h.SeedAskedAsync(h.ProjectA, "twice, older", 2, Now.AddDays(-4));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, PitchOrders.Asked, false, default));

        Assert.Equal(["five times", "twice, older", "twice, newer", "once"], page.Pitches.Select(p => p.Title));
    }

    [Theory]
    [InlineData(PitchOrders.Agents)]
    [InlineData(PitchOrders.Asked)]
    [InlineData(PitchOrders.Oldest)]
    public async Task GetPitches_AnOrder_GivesTheSamePagesTwiceEvenWhenEveryPitchTies(string order)
    {
        var h = await NewAsync();
        for (var i = 0; i < 5; i++) await h.SeedPitchAsync(h.ProjectA, $"pitch {i}", at: Now);

        async Task<List<long>> Pages() =>
        [
            .. Value(await h.Controller().GetPitches(null, null, null, null, 2, 0, order, false, default)).Pitches.Select(p => p.Id),
            .. Value(await h.Controller().GetPitches(null, null, null, null, 2, 2, order, false, default)).Pitches.Select(p => p.Id),
            .. Value(await h.Controller().GetPitches(null, null, null, null, 2, 4, order, false, default)).Pitches.Select(p => p.Id),
        ];

        var first = await Pages();
        Assert.Equal(first, await Pages());
        Assert.Equal(5, first.Distinct().Count());
        Assert.Equal(first.Order(), first);
    }

    [Fact]
    public async Task GetPitches_OrderOldest_IsCreatedAtOverEveryState()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "decided newest", state: PitchStates.Filed, at: Now.AddDays(-1), updatedAt: Now);
        await h.SeedPitchAsync(h.ProjectA, "waiting middle", at: Now.AddDays(-2));
        await h.SeedPitchAsync(h.ProjectA, "decided oldest", state: PitchStates.TurnedDown, at: Now.AddDays(-3), updatedAt: Now);

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, PitchOrders.Oldest, false, default));

        Assert.Equal(["decided oldest", "waiting middle", "decided newest"], page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitches_AnOrderThatIsNotOne_Is400NamingTheThree()
    {
        var h = await NewAsync();

        var result = await h.Controller().GetPitches(null, null, null, null, 50, 0, "newest", false, default);

        Assert.Equal("an order is one of oldest, agents, asked - not \"newest\"", Refusal(result));
    }

    [Fact]
    public async Task GetPitches_Unjudged_DropsWhatThePersonJudgedAndKeepsWhatOthersJudged()
    {
        var h = await NewAsync();
        var mine = await h.SeedPitchAsync(h.ProjectA, "mine", at: Now.AddDays(-4));
        var theirs = await h.SeedPitchAsync(h.ProjectA, "theirs", at: Now.AddDays(-3));
        await h.SeedPitchAsync(h.ProjectA, "untouched", at: Now.AddDays(-2));
        var sameNameKey = await h.SeedPitchAsync(h.ProjectA, "a key by the same name", at: Now.AddDays(-1));
        await h.VerdictAsync(mine, "a person", PitchCalls.No, byKey: false);
        await h.VerdictAsync(theirs, "bob", PitchCalls.Yes, byKey: false);
        await h.VerdictAsync(sameNameKey, "a person", PitchCalls.Yes, byKey: true);

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, null, true, default));

        Assert.Equal(["theirs", "untouched", "a key by the same name"], page.Pitches.Select(p => p.Title));
        Assert.Equal(3, page.Total);
    }

    [Fact]
    public async Task GetPitches_Unjudged_DropsWhatTheKeyJudgedAndKeepsAPersonsOfTheSameName()
    {
        var h = await NewAsync();
        var mine = await h.SeedPitchAsync(h.ProjectA, "mine", at: Now.AddDays(-4));
        var otherKey = await h.SeedPitchAsync(h.ProjectA, "another key's", at: Now.AddDays(-3));
        var person = await h.SeedPitchAsync(h.ProjectA, "a person's", at: Now.AddDays(-2));
        await h.VerdictAsync(mine, "a key", PitchCalls.No, byKey: true);
        await h.VerdictAsync(otherKey, "second key", PitchCalls.No, byKey: true);
        await h.VerdictAsync(person, "a key", PitchCalls.No, byKey: false);

        var page = Value(await h.Controller(h.Key).GetPitches(null, null, null, null, 50, 0, null, true, default));

        Assert.Equal(["another key's", "a person's"], page.Pitches.Select(p => p.Title));
        Assert.Equal(2, page.Total);
    }

    [Fact]
    public async Task GetPitches_UnjudgedWithPaging_ReportsTheTotalOfWhatIsLeft()
    {
        var h = await NewAsync();
        for (var i = 1; i <= 4; i++)
        {
            var id = await h.SeedPitchAsync(h.ProjectA, $"pitch {i}", at: Now.AddMinutes(i));
            if (i % 2 == 0) await h.VerdictAsync(id, "a person", PitchCalls.No, byKey: false);
        }

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 1, 1, null, true, default));

        Assert.Equal(["pitch 3"], page.Pitches.Select(p => p.Title));
        Assert.Equal(2, page.Total);
    }

    // ---- Seeds ----

    [Fact]
    public async Task AddPitch_WithSeedIds_ReadsBackBothWaysAndLeavesTheSeedsAlone()
    {
        var h = await NewAsync();
        var one = await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", "ref-1", "First seed");
        var two = await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", "ref-2", "Second seed", state: PitchStates.TurnedDown);
        var before = await h.Db.Pitches.AsNoTracking().Where(p => p.Id == one || p.Id == two).OrderBy(p => p.Id).ToListAsync();

        var created = Created(await h.Controller(h.Key).AddPitch(
            new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [two, one, two]), default));

        Assert.Equal([one, two], created.DrewOn!.Select(l => l.Id));
        Assert.Equal(["First seed", "Second seed"], created.DrewOn!.Select(l => l.Title));
        Assert.Equal(["support-desk", "support-desk"], created.DrewOn!.Select(l => l.Source));
        Assert.Equal([PitchStates.Waiting, PitchStates.TurnedDown], created.DrewOn!.Select(l => l.State));
        Assert.Empty(created.DrawnOnBy!);

        var read = Value(await h.Controller().GetPitch(created.Id, default));
        Assert.Equal([one, two], read.DrewOn!.Select(l => l.Id));

        foreach (var seedId in new[] { one, two })
        {
            var seed = Value(await h.Controller().GetPitch(seedId, default));
            var link = Assert.Single(seed.DrawnOnBy!);
            Assert.Equal(created.Id, link.Id);
            Assert.Equal("a title", link.Title);
            Assert.Equal("a key", link.Source);
            Assert.Empty(seed.DrewOn!);
        }

        var after = await h.Db.Pitches.AsNoTracking().Where(p => p.Id == one || p.Id == two).OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(before.Select(p => (p.State, p.UpdatedAt, p.Asked, p.IssueId)), after.Select(p => (p.State, p.UpdatedAt, p.Asked, p.IssueId)));
    }

    [Fact]
    public async Task GetPitches_CarriesEachPitchsLinks_AndAnEmptyListWhereThereAreNone()
    {
        var h = await NewAsync();
        var seed = await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", "ref-1", "A seed");
        var plain = await h.SeedPitchAsync(h.ProjectA, "plain");
        var drew = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [seed]), default));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, ct: default));

        Assert.Equal([seed], page.Pitches.Single(p => p.Id == drew.Id).DrewOn!.Select(l => l.Id));
        Assert.Equal([drew.Id], page.Pitches.Single(p => p.Id == seed).DrawnOnBy!.Select(l => l.Id));
        var none = page.Pitches.Single(p => p.Id == plain);
        Assert.Empty(none.DrewOn!);
        Assert.Empty(none.DrawnOnBy!);
    }

    [Fact]
    public async Task AddPitch_ASeedThatIsNotAPitch_Is400NamingItAndNothingIsWritten()
    {
        var h = await NewAsync();
        var good = await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", "ref-1");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [good, 999_999]), default);

        Assert.Equal("there is no pitch 999999", Refusal(result));
        await NothingWrittenAsync(h, pitches: 1);
    }

    [Fact]
    public async Task AddPitch_ASeedInAnotherProject_Is400NamingItAndNothingIsWritten()
    {
        var h = await NewAsync();
        var elsewhere = await h.SeedOutsidePitchAsync(h.ProjectB, "support-desk", "ref-1");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [elsewhere]), default);

        Assert.Equal($"pitch {elsewhere} is in another project, not AER", Refusal(result));
        await NothingWrittenAsync(h, pitches: 1);
    }

    [Fact]
    public async Task AddPitch_ASeedThatIsNotFromOutside_Is400NamingItAndNothingIsWritten()
    {
        var h = await NewAsync();
        var ours = await h.SeedPitchAsync(h.ProjectA, "a person's own");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [ours]), default);

        Assert.Equal($"pitch {ours} is not from outside", Refusal(result));
        await NothingWrittenAsync(h, pitches: 1);
    }

    [Fact]
    public async Task AddPitch_ASeedInAProjectTheCallerCannotSee_ReadsAsNoSuchPitch()
    {
        var h = await NewAsync();
        var hidden = await h.SeedOutsidePitchAsync(h.ProjectB, "support-desk", "ref-1");
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var result = await h.Controller(h.Key, scope).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [hidden]), default);

        Assert.Equal($"there is no pitch {hidden}", Refusal(result));
    }

    [Fact]
    public async Task AddPitch_MoreThanTwentySeeds_Is400AndNothingIsWritten()
    {
        var h = await NewAsync();
        var ids = new List<long>();
        for (var i = 0; i < 21; i++) ids.Add(await h.SeedOutsidePitchAsync(h.ProjectA, "support-desk", $"ref-{i}"));

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: ids), default);

        Assert.Equal("a pitch draws on at most 20 seeds - not 21", Refusal(result));
        await NothingWrittenAsync(h, pitches: 21);

        // Twenty is the cap, and a repeated id counts once.
        var ok = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", SeedIds: [.. ids.Take(20), ids[0]]), default);
        Assert.Equal(20, Created(ok).DrewOn!.Count);
    }

    private static async Task NothingWrittenAsync(Harness h, int pitches)
    {
        Assert.Equal(pitches, await h.Db.Pitches.CountAsync());
        Assert.Equal(0, await h.Db.PitchSeeds.CountAsync());
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectA { get; init; }
        public required int ProjectB { get; init; }
        public required int ListId { get; init; }
        public required int StatusId { get; init; }

        public EfApiKey Key { get; } = new() { Name = "a key", Prefix = "hatch_ak_aaaa", Hash = new byte[32], CreatedAt = Now };

        /// <summary>A controller for a person, or for the key given, reading through the scope given (every project when none).</summary>
        public PitchesController Controller(EfApiKey? key = null, VisibleProjects? scope = null, bool approves = false)
        {
            var request = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = scope ?? VisibleProjects.Everything };
            var db = new HatchContext(Options, request);
            var caller = new StubCallerIdentity
            {
                Person = key is null ? new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } : null,
                Key = key,
            };
            return new PitchesController(db, caller, new StubProjectAccess(approves), Time, TestClaims.With());
        }

        public async Task<long> SeedPitchAsync(
            int projectId, string title, string state = PitchStates.Waiting, string sourceKind = PitchSourceKinds.Person,
            string source = "ann", DateTimeOffset? at = null, DateTimeOffset? updatedAt = null, long? issueId = null)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = projectId, Title = title, Body = "a body", SourceKind = sourceKind, Source = source,
                FiledBy = "ann", State = state, IssueId = issueId,
                CreatedAt = at ?? Now, UpdatedAt = updatedAt ?? at ?? Now,
            };
            Db.Pitches.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch.Id;
        }

        public async Task<long> SeedAskedAsync(int projectId, string title, int asked, DateTimeOffset at)
        {
            var id = await SeedPitchAsync(projectId, title, at: at);
            var pitch = await Db.Pitches.SingleAsync(p => p.Id == id);
            pitch.Asked = asked;
            await Db.SaveChangesAsync();
            return id;
        }

        /// <summary>A verdict as the verdict route would have stored it, by a key unless said otherwise.</summary>
        public async Task VerdictAsync(long pitchId, string actor, string call, bool byKey = true, DateTimeOffset? at = null)
        {
            Db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = pitchId, Actor = actor, ByKey = byKey, Call = call, At = at ?? Now });
            await Db.SaveChangesAsync();
        }

        /// <summary>A pitch sent in bulk, as the batch route would have stored it.</summary>
        public async Task<long> SeedOutsidePitchAsync(
            int projectId, string source, string matchKey, string title = "an idea", int asked = 1, string state = PitchStates.Waiting)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = projectId, Title = title, Body = "a body", SourceKind = PitchSourceKinds.Outside, Source = source,
                Asked = asked, MatchKey = matchKey,
                MatchHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(matchKey))).ToLowerInvariant(),
                FiledBy = "a key", FiledByKey = true, State = state, CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Pitches.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch.Id;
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

        public Task<long?> FiledDuringAsync(long pitchId) =>
            Db.Pitches.AsNoTracking().Where(p => p.Id == pitchId).Select(p => p.FiledDuringIssueId).SingleAsync();

        public async Task<EfHatchIssue> SeedIssueAsync(int projectId, int number, string type)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = number, Type = type, Title = "t", Description = "", StatusId = StatusId, Rank = 1024,
                CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var projectA = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var projectB = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "List", Kind = ProjectKinds.List, CreatedAt = Now };
        var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        db.AddRange(projectA, projectB, list, status);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Time = new FakeTimeProvider(Now),
            ProjectA = projectA.Id,
            ProjectB = projectB.Id,
            ListId = list.Id,
            StatusId = status.Id,
        };
    }

    private sealed class StubProjectAccess(bool approves) : IProjectAccess
    {
        public Task<bool> IsOwnerAsync(int projectId, CancellationToken ct) => Task.FromResult(approves);
        public Task<bool> CanApproveAsync(int projectId, CancellationToken ct) => Task.FromResult(approves);
        public Task<bool> CanMoveIntoAsync(int projectId, EfHatchStatus status, CancellationToken ct) => Task.FromResult(approves);
    }

    private sealed class StubCallerIdentity : ICallerIdentity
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
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Describe(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Describe(result.Result)}");

    /// <summary>The sentence of a <c>400</c>; fails the test on anything else.</summary>
    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString() ?? "";

    private static string Describe(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
