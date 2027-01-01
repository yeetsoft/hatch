using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using H = Hatch.Api.Tests.Hatch.IssueSplitWriteControllerTests.Harness;
using Seeded = Hatch.Api.Tests.Hatch.IssueSplitWriteControllerTests.Seeded;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Cutting one ticket in two in one call: where each criterion goes, what the original and the new half are
/// written as, what waits on what, and that a refusal writes nothing. The read it works from is
/// <see cref="IssueSplitControllerTests"/>'s and the rest of the write is <see cref="IssueSplitWriteControllerTests"/>'s.
/// </summary>
public class IssueSplitCutTests
{
    private const string Five =
        "Quotes show live terms.\n\n## Acceptance criteria\n\n- first\n- second\n- third\n- fourth\n- fifth\n";

    private static string Spec(params int[] numbers) =>
        "Body.\n\n## Acceptance criteria\n\n" + string.Join("\n", numbers.Select(n => $"- criterion {n}")) + "\n";

    private static SplitCutRequest Cut(
        int[] stays, int[] moves, string? staysSpec = null, string? movesSpec = null, string? staysTitle = null,
        string stand = "the page works with sample quotes", string? left = null, string[]? needs = null) =>
        new(
            new SplitHalfRequest(staysTitle, staysSpec ?? Spec(stays), stays),
            new SplitHalfRequest("Quotes, live terms", movesSpec ?? Spec(moves), moves),
            stand, left, needs);

    private static async Task<ActionResult<SplitResultDto>> CutAsync(
        H h, Seeded issue, SplitCutRequest cut, string? question = "which terms?", string? stamp = null,
        long? questionId = null, string[]? notWaiting = null, IssueSplitWriteController? controller = null,
        string? title = null)
    {
        stamp ??= (await h.Reader().GetSplit(issue.Key, null, null, default, true, cut.NeedsOnlyWhatStays)).Value!.Stamp;
        return await (controller ?? h.Controller).PostSplit(
            issue.Key, new SplitRequest(null, null, questionId, question, title, stamp, notWaiting, false, Cut: cut), default);
    }

    private static SplitResultDto Made(ActionResult<SplitResultDto> result) => IssueSplitWriteControllerTests.Created(result);

    private static async Task<(Seeded Epic, Seeded Story)> StoryUnderAnEpicAsync(H h)
    {
        var epic = await h.SeedAsync("epic", "Payments", h.Open);
        var story = await h.SeedAsync("story", "Quotes", h.Open, epic);
        await h.MutateAsync(story, i =>
        {
            i.Specification = Five;
            i.Description = "the person's own words";
        });
        return (epic, story);
    }

    private static async Task<EfHatchIssue> ByTitleAsync(H h, string title)
    {
        using var db = h.Fresh();
        return await db.Issues.AsNoTracking().SingleAsync(i => i.Title == title);
    }

    private static async Task<List<JsonElement>> SplitEventsAsync(H h, long id)
    {
        using var db = h.Fresh();
        return (await db.IssueEvents.AsNoTracking().Where(e => e.IssueId == id && e.Kind == EfHatchIssueEvent.SplitOff).ToListAsync())
            .Select(e => JsonDocument.Parse(e.Payload!).RootElement.Clone()).ToList();
    }

    // ---- What a cut writes ----

    [Fact]
    public async Task TheNewTicketsEvent_SaysWhatWasCut_AndNamesTheComment()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);

        var result = Made(await CutAsync(h, story, Cut([1, 2, 3], [3, 4, 5])));

        using var db = h.Fresh();
        var container = await h.ByKeyAsync(db, result.NewKey);
        var made = Assert.Single(await SplitEventsAsync(h, container.Id), e => e.GetProperty("role").GetString() == "new");
        var comment = await db.Comments.AsNoTracking().SingleAsync(c => c.IssueId == story.Id);

        Assert.Equal(story.Id, made.GetProperty("cutId").GetInt64());
        Assert.Equal(3, made.GetProperty("criteriaMoved").GetInt32());
        Assert.Equal(5, made.GetProperty("criteriaTotal").GetInt32());
        Assert.Equal("the page works with sample quotes", made.GetProperty("standsAlone").GetString());
        Assert.Equal(comment.Id, made.GetProperty("commentId").GetInt64());
    }

    [Fact]
    public async Task AStoryUnderAnEpic_IsCutInTwo_AndEachCriterionIsPlaced()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (epic, story) = await StoryUnderAnEpicAsync(h);
        var inside = await h.SeedAsync("story", "the receipt", h.Open, epic);
        var outside = await h.SeedAsync("story", "elsewhere", h.Open);
        await h.DependAsync(inside, story);
        await h.DependAsync(outside, story);

        var result = Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5], left: "the form is on the branch")));

        Assert.Equal(epic.Key, result.Key);
        Assert.Equal("Payments, part 2", result.Title);
        Assert.Equal([inside.Key], result.Moved);
        Assert.NotNull(result.Half);
        using var db = h.Fresh();
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id);
        var half = await h.ByKeyAsync(db, result.Half!);
        var container = await h.ByKeyAsync(db, result.NewKey);

        // The original: its own place, the sent text first, the record of the cut under it.
        Assert.Equal(h.Open.Id, original.StatusId);
        Assert.Equal("Quotes", original.Title);
        Assert.Equal("the person's own words", original.Description);
        Assert.Equal(epic.Id, original.ParentId);
        Assert.StartsWith("Body.\n\n## Acceptance criteria", original.Specification);
        Assert.Equal(3, AcceptanceCriteria.Read(original.Specification).Criteria.Count);
        Assert.Contains("## Split off\n\n2026-12-31: which terms?\n\nNow " + half.Key(h) + ", under " + container.Key(h) + ".", original.Specification);
        Assert.Contains("- **4** fourth\n- **5** fifth", original.Specification);
        Assert.Contains("Left on the branch: the form is on the branch", original.Specification);
        Assert.Null(original.SpecificationWrittenBy);

        // The half: the same type, parked under the new epic, in the column the read named, its description empty.
        Assert.Equal("story", half.Type);
        Assert.Equal("Quotes, live terms", half.Title);
        Assert.Equal("", half.Description);
        Assert.Equal(container.Id, half.ParentId);
        Assert.Equal(h.Open.Id, half.StatusId);
        Assert.StartsWith($"Paused until this is decided: which terms?\n\nSplit from [{story.Key}](/issues/{story.Key}).\n\nBody.", half.Specification);
        Assert.Equal(2, AcceptanceCriteria.Read(half.Specification).Criteria.Count);
        Assert.Equal("epic", container.Type);
        Assert.Equal(PriorityLevels.Paused, container.Priority);
        Assert.NotNull(container.WaitsForQuestionId);

        // What waits on what.
        var edges = await db.Dependencies.AsNoTracking().Select(d => new { d.IssueId, d.DependsOnId }).ToListAsync();
        Assert.Contains(edges, e => e.IssueId == half.Id && e.DependsOnId == story.Id);
        foreach (var waiter in new[] { inside, outside })
        {
            Assert.Contains(edges, e => e.IssueId == waiter.Id && e.DependsOnId == story.Id);
            Assert.Contains(edges, e => e.IssueId == waiter.Id && e.DependsOnId == half.Id);
        }

        // The waiter under the same epic moved to the parked one; the one outside is told once, in its own words.
        Assert.Equal(container.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == inside.Id)).ParentId);
        var told = await db.Comments.AsNoTracking().Where(c => c.IssueId == outside.Id).ToListAsync();
        Assert.Equal($"Part of {story.Key} moved to {half.Key(h)}. This ticket waits on {story.Key}, so it now waits on {half.Key(h)} too. {half.Key(h)} is paused until this is decided: which terms?", Assert.Single(told).Body);

        // One comment on the original, quoting the criteria as they were.
        var comment = Assert.Single(await db.Comments.AsNoTracking().Where(c => c.IssueId == story.Id).ToListAsync()).Body;
        Assert.Equal(
            $"Split at: which terms?\n\nStays in {story.Key}, Quotes:\n- **1** first\n- **2** second\n- **3** third\n\n"
            + $"Moved to {half.Key(h)}, Quotes, live terms (parked):\n- **4** fourth\n- **5** fifth\n\n"
            + $"Also moved: {inside.Key}\n\nWhat stays is worth landing alone: the page works with sample quotes\n\n"
            + "Left on the branch: the form is on the branch",
            comment);

        // The old text is kept in a respecified event, and the split_off event holds the same facts.
        var respecified = (await db.IssueEvents.AsNoTracking().SingleAsync(e => e.IssueId == story.Id && e.Kind == EfHatchIssueEvent.Respecified)).Payload!;
        Assert.Equal(Five, JsonDocument.Parse(respecified).RootElement.GetProperty("from").GetString());
        var left = Assert.Single(await SplitEventsAsync(h, story.Id));
        Assert.Equal("cut", left.GetProperty("role").GetString());
        Assert.Equal(half.Key(h), left.GetProperty("to").GetString());
        Assert.Equal([half.Key(h)], left.GetProperty("moved").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([1, 2, 3], left.GetProperty("kept").EnumerateArray().Select(e => e.GetProperty("number").GetInt32()));
        Assert.Equal("fifth", left.GetProperty("criteria")[1].GetProperty("text").GetString());
        Assert.Equal([inside.Key], left.GetProperty("also").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("the page works with sample quotes", left.GetProperty("standsAlone").GetString());
        Assert.Equal("the form is on the branch", left.GetProperty("leftOnBranch").GetString());
        Assert.Equal("second", (await SplitEventsAsync(h, half.Id)).Single().GetProperty("role").GetString());
        Assert.Contains((await SplitEventsAsync(h, epic.Id)).Single().GetProperty("moved").EnumerateArray().Select(e => e.GetString()), k => k == half.Key(h));
        Assert.Equal(2, (await SplitEventsAsync(h, container.Id)).Single().GetProperty("setAside").GetInt32());
    }

    // The day to look again goes on the new parked ticket: the container here, the half where it is cut alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADayToLookAgain_GoesOnTheNewParkedTicket(bool underAnEpic)
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var story = underAnEpic ? (await StoryUnderAnEpicAsync(h)).Story : await h.SeedAsync("story", "Quotes", h.Open);
        await h.MutateAsync(story, i => i.Specification = Five);
        var stamp = (await h.Reader().GetSplit(story.Key, null, null, default, true)).Value!.Stamp;

        var result = Made(await h.Controller.PostSplit(
            story.Key,
            new SplitRequest(null, null, null, "which terms?", null, stamp, null, false, "2027-01-03", Cut([1, 2, 3], [4, 5])),
            default));

        using var db = h.Fresh();
        var parked = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal(new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero), parked.LookAgainOn);
        Assert.Equal(underAnEpic, result.NewKey != result.Half);
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).LookAgainOn);
    }

    [Fact]
    public async Task ACriterionOnBothSides_IsAllowed()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);

        Made(await CutAsync(h, story, Cut([1, 2, 3, 4], [4, 5])));

        using var db = h.Fresh();
        Assert.Equal(4, AcceptanceCriteria.Read((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).Specification).Criteria.Count);
    }

    [Fact]
    public async Task ATaskUnderAStory_CutsTheStory_AndTheHalfHangsUnderItsSecondHalf()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var epic = await h.SeedAsync("epic", "Payments", h.Open);
        var story = await h.SeedAsync("story", "Checkout", h.Open, epic);
        var task = await h.SeedAsync("task", "Quotes", h.Open, story);
        await h.MutateAsync(task, i => i.Specification = Five);

        var result = Made(await CutAsync(h, task, Cut([1, 2, 3], [4, 5])));

        var second = Assert.Single(result.Second);
        using var db = h.Fresh();
        var secondRow = await h.ByKeyAsync(db, second.NewKey);
        var half = await h.ByKeyAsync(db, result.Half!);
        Assert.Equal(story.Key, second.Key);
        Assert.Equal("task", half.Type);
        Assert.Equal(secondRow.Id, half.ParentId);
        Assert.Equal((await h.ByKeyAsync(db, result.NewKey)).Id, secondRow.ParentId);
        var cutStory = Assert.Single(await SplitEventsAsync(h, story.Id));
        Assert.Equal([half.Key(h)], cutStory.GetProperty("moved").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task ATaskUnderAStoryWithNoEpic_GetsAParkedParent()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var story = await h.SeedAsync("story", "Checkout", h.Open);
        var task = await h.SeedAsync("task", "Quotes", h.Open, story);
        await h.MutateAsync(task, i => i.Specification = Five);

        var result = Made(await CutAsync(h, task, Cut([1, 2, 3], [4, 5])));

        using var db = h.Fresh();
        var parent = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal("story", parent.Type);
        Assert.Equal("Checkout, part 2", parent.Title);
        Assert.Equal(PriorityLevels.Paused, parent.Priority);
        Assert.Equal(parent.Id, (await h.ByKeyAsync(db, result.Half!)).ParentId);
    }

    [Theory]
    [InlineData("story", null)]
    [InlineData("epic", "ambition")]
    public async Task ATicketWithNoParent_IsParkedItself_AndHoldsTheQuestion(string type, string? above)
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var top = above is null ? null : await h.SeedAsync(above, "the year", h.Open);
        var ticket = await h.SeedAsync(type, "Quotes", h.Open, top);
        await h.MutateAsync(ticket, i => i.Specification = Five);

        var result = Made(await CutAsync(h, ticket, Cut([1, 2, 3], [4, 5])));

        Assert.Equal(result.Half, result.NewKey);
        using var db = h.Fresh();
        var half = await h.ByKeyAsync(db, result.Half!);
        Assert.Equal("Quotes, live terms", half.Title);
        Assert.Equal(type, half.Type);
        Assert.Equal(top?.Id, half.ParentId);
        Assert.Equal(PriorityLevels.Paused, half.Priority);
        Assert.NotNull(half.WaitsForQuestionId);
        Assert.Contains((await db.Dependencies.AsNoTracking().ToListAsync()), d => d.IssueId == half.Id && d.DependsOnId == ticket.Id);
        Assert.Equal("original", (await SplitEventsAsync(h, ticket.Id)).Single().GetProperty("role").GetString());
        var made = (await SplitEventsAsync(h, half.Id)).Single();
        Assert.Equal("new", made.GetProperty("role").GetString());
        Assert.Equal(1, made.GetProperty("setAside").GetInt32());
    }

    [Fact]
    public async Task ATicketCutAlone_HasNoNewEpicToTitle()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var story = await h.SeedAsync("story", "Quotes", h.Open);
        await h.MutateAsync(story, i => i.Specification = Five);
        var before = await h.CountsAsync();

        var result = await CutAsync(h, story, Cut([1, 2, 3], [4, 5]), title: "a title");

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestionOnTheTicketCut_IsSetAside_AndAskedAgainOnTheParkedTicket(bool alone)
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var epic = alone ? null : await h.SeedAsync("epic", "Payments", h.Open);
        var story = await h.SeedAsync("story", "Quotes", h.Open, epic);
        await h.MutateAsync(story, i => i.Specification = Five);
        var asked = await h.AskAsync(story, "which provider?");

        var result = Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5]), question: null, questionId: asked));

        using var db = h.Fresh();
        var old = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == asked);
        var parked = await h.ByKeyAsync(db, result.NewKey);
        Assert.NotNull(old.AskedAgainId);
        Assert.Equal(old.AskedAgainId, parked.WaitsForQuestionId);
        Assert.Equal(result.QuestionId, parked.WaitsForQuestionId);
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).WaitsForQuestionId);
        Assert.Contains("Paused until this is decided: which provider?", (await h.ByKeyAsync(db, result.Half!)).Specification);
    }

    [Fact]
    public async Task ASecondCut_KeepsTheFirstOnesRecord_UnderOneHeading()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var first = Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5])));

        var second = Made(await CutAsync(h, story, Cut([1, 2], [3], stand: "the form alone is useful")));

        using var db = h.Fresh();
        var text = (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).Specification;
        Assert.Equal(1, text.Split("## Split off").Length - 1);
        Assert.Contains($"Now {first.Half}, under {first.NewKey}.", text);
        Assert.Contains($"Now {second.Half}, under {second.NewKey}.", text);
        Assert.Equal(2, AcceptanceCriteria.Read(text).Criteria.Count);
        Assert.Equal(2, (await db.IssueEvents.AsNoTracking().CountAsync(e => e.IssueId == story.Id && e.Kind == EfHatchIssueEvent.Respecified)));
    }

    [Fact]
    public async Task AWaiterThatNeedsOnlyWhatStays_AndOneLeftOut_WaitOnTheOriginalAlone()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var needsStays = await h.SeedAsync("story", "needs what stays", h.Open);
        var leftOut = await h.SeedAsync("story", "left out", h.Open);
        var both = await h.SeedAsync("story", "needs both", h.Open);
        foreach (var waiter in new[] { needsStays, leftOut, both }) await h.DependAsync(waiter, story);

        var result = Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5], needs: [needsStays.Key]), notWaiting: [leftOut.Key]));

        using var db = h.Fresh();
        var half = await h.ByKeyAsync(db, result.Half!);
        var edges = await db.Dependencies.AsNoTracking().Where(d => d.DependsOnId == half.Id).Select(d => d.IssueId).ToListAsync();
        Assert.Contains(both.Id, edges);
        Assert.DoesNotContain(needsStays.Id, edges);
        Assert.DoesNotContain(leftOut.Id, edges);
        Assert.Empty(await db.Comments.AsNoTracking().Where(c => c.IssueId == needsStays.Id || c.IssueId == leftOut.Id).ToListAsync());
        Assert.Single(await db.Comments.AsNoTracking().Where(c => c.IssueId == both.Id).ToListAsync());
    }

    [Fact]
    public async Task AKeyHoldingTheClaim_MayCut_AndTheClaimStands()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(story, key.Name);

        Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5]), controller: H.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id);
        Assert.Equal(key.Name, original.ClaimedBy);
        Assert.NotNull(original.ClaimToken);
    }

    /// <summary>
    /// A runner older than the cut counts only the <c>made</c> event, so a key's cut has to leave one on the ticket
    /// it holds, or that runner marks a stall.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKeysCut_LeavesAMadeEventOnTheTicket(bool underAnEpic)
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        Seeded story;
        if (underAnEpic) (_, story) = await StoryUnderAnEpicAsync(h);
        else
        {
            story = await h.SeedAsync("story", "Quotes", h.Open);
            await h.MutateAsync(story, i => i.Specification = Five);
        }

        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(story, key.Name);

        var result = Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5]), controller: H.On(h.Db, h.Actors)));

        var events = await SplitEventsAsync(h, story.Id);
        var made = Assert.Single(events, e => e.GetProperty("role").GetString() == "made");
        Assert.Equal(result.NewKey, made.GetProperty("to").GetString());
        var cut = Assert.Single(events, e => e.TryGetProperty("criteria", out _));
        Assert.Equal(result.Half, cut.GetProperty("to").GetString());

        using var db = h.Fresh();
        var at = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == story.Id && e.Kind == EfHatchIssueEvent.SplitOff).Select(e => e.At).Distinct().ToListAsync();
        Assert.Single(at);
    }

    [Fact]
    public async Task AKey_MayNotRetitleALockedTitle_ButMaySendItBack()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        await h.MutateAsync(story, i => i.TitleLevel = TitleLevels.Locked);
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(story, key.Name);
        var before = await h.CountsAsync();
        var controller = H.On(h.Db, h.Actors);

        var refused = await CutAsync(h, story, Cut([1, 2, 3], [4, 5], staysTitle: "Quotes, trimmed"), controller: controller);

        Assert.Equal(403, Assert.IsType<ObjectResult>(refused.Result).StatusCode);
        Assert.Equal(before, await h.CountsAsync());
        Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5], staysTitle: " Quotes "), controller: controller));
    }

    [Fact]
    public async Task APersonsTitle_ChangesOnlyWhereOneIsSent_AndIsRecorded()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);

        Made(await CutAsync(h, story, Cut([1, 2, 3], [4, 5], staysTitle: "Quotes, the list")));

        using var db = h.Fresh();
        Assert.Equal("Quotes, the list", (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).Title);
        Assert.Single(await db.IssueEvents.AsNoTracking().Where(e => e.IssueId == story.Id && e.Kind == EfHatchIssueEvent.Retitled).ToListAsync());
    }

    // ---- What a cut refuses ----

    [Fact]
    public async Task ACriterionOnNeitherSide_IsAConflict_ThatNamesAndQuotesIt()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var before = await h.CountsAsync();

        var result = await CutAsync(h, story, Cut([1, 2, 3], [4]));

        Assert.Equal("criterion 5 is on neither side: \"fifth\"", Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task EveryUnplacedCriterion_IsNamed()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);

        var result = await CutAsync(h, story, Cut([1], [2]));

        Assert.Equal(
            "criterion 3 is on neither side: \"third\"\ncriterion 4 is on neither side: \"fourth\"\ncriterion 5 is on neither side: \"fifth\"",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task ANumberTheTicketDoesNotHave_IsAConflict()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var before = await h.CountsAsync();

        var result = await CutAsync(h, story, Cut([1, 2, 3, 9], [4, 5]));

        Assert.Equal($"{story.Key} has no criterion 9: it has 5", Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ASpecificationHoldingFewerCriteriaThanWerePlaced_IsAConflict_OnEitherSide()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var before = await h.CountsAsync();

        var stays = await CutAsync(h, story, Cut([1, 2, 3], [4, 5], staysSpec: Spec(1, 2)));
        var moves = await CutAsync(h, story, Cut([1, 2, 3], [4, 5], movesSpec: Spec(4)));

        Assert.Contains("holds 2 acceptance criteria, but 3 were placed", (string)Assert.IsType<ConflictObjectResult>(stays.Result).Value!);
        Assert.Contains("holds 1 acceptance criteria, but 2 were placed", (string)Assert.IsType<ConflictObjectResult>(moves.Result).Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task CriteriaQuotedInTheSplitOffSection_AreNotCountedForASpecification()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        // Only the quoted block would hold three criteria: the text sent holds one.
        var sent = "Body.\n\n## Acceptance criteria\n\n- criterion 1\n";

        var result = await CutAsync(h, story, Cut([1, 2, 3], [4, 5], staysSpec: sent));

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task ATooLongSpecification_IsAConflict()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);

        var result = await CutAsync(
            h, story, Cut([1, 2, 3], [4, 5], movesSpec: Spec(4, 5) + new string('x', EfHatchIssue.MaxSpecificationLength)));

        Assert.Contains("a Specification is at most", (string)Assert.IsType<ConflictObjectResult>(result.Result).Value!);
    }

    [Fact]
    public async Task AStaleStamp_IsAConflict_AndWritesNothing()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var stamp = (await h.Reader().GetSplit(story.Key, null, null, default, true, null)).Value!.Stamp;
        await h.MutateAsync(story, i => i.Specification = Five + "- sixth\n");
        var before = await h.CountsAsync();

        var result = await CutAsync(h, story, Cut([1, 2, 3], [4, 5, 6]), stamp: stamp);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Theory]
    [InlineData("nostays")]
    [InlineData("nomoves")]
    [InlineData("nomovestitle")]
    [InlineData("blankstaystitle")]
    [InlineData("nostaysspec")]
    [InlineData("nomovescriteria")]
    [InlineData("nostayscriteria")]
    [InlineData("nostandsalone")]
    [InlineData("longstandsalone")]
    [InlineData("multilinestandsalone")]
    public async Task ARequestThatIsNotACut_IsABadRequest(string what)
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (_, story) = await StoryUnderAnEpicAsync(h);
        var good = Cut([1, 2, 3], [4, 5]);
        var cut = what switch
        {
            "nostays" => good with { Stays = null },
            "nomoves" => good with { Moves = null },
            "nomovestitle" => good with { Moves = good.Moves! with { Title = " " } },
            "blankstaystitle" => good with { Stays = good.Stays! with { Title = "  " } },
            "nostaysspec" => good with { Stays = good.Stays! with { Specification = null } },
            "nomovescriteria" => good with { Moves = good.Moves! with { Criteria = [] } },
            "nostayscriteria" => good with { Stays = good.Stays! with { Criteria = null } },
            "nostandsalone" => good with { StandsAlone = null },
            "longstandsalone" => good with { StandsAlone = new string('a', 301) },
            _ => good with { StandsAlone = "one\ntwo" },
        };
        var before = await h.CountsAsync();

        var result = await h.Controller.PostSplit(
            story.Key, new SplitRequest(null, null, null, "which?", null, "x", null, false, Cut: cut), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ATicketWithTicketsUnderIt_CannotBeCut()
    {
        var h = await IssueSplitWriteControllerTests.NewAsync();
        var (epic, story) = await StoryUnderAnEpicAsync(h);
        await h.SeedAsync("task", "a task", h.Open, story);
        var stamp = (await h.Reader().GetSplit(story.Key, null, null, default, true, null)).Value!.Stamp;
        var before = await h.CountsAsync();

        var result = await CutAsync(h, story, Cut([1, 2, 3], [4, 5]), stamp: stamp);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(before, await h.CountsAsync());
        Assert.NotNull(epic);
    }
}

internal static class CutTestKeys
{
    /// <summary>The key of a ticket in the test project.</summary>
    public static string Key(this EfHatchIssue issue, H h) => $"AER-{issue.Number}";
}
