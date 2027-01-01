using System.Reflection;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Splitting an epic in one call: the new parked epic, what moves under it, the question, what waits on what, the
/// two texts and the trail - and that a refusal writes nothing. The read it works from is
/// <see cref="IssueSplitControllerTests"/>'s.
/// </summary>
public class IssueSplitWriteControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    // ---- Who may ----

    [Fact]
    public void TheAttribute_AcceptsAKey()
    {
        var method = typeof(IssueSplitWriteController).GetMethod(nameof(IssueSplitWriteController.PostSplit))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>()!;
        Assert.True(attribute.AcceptKey);
        Assert.Null(typeof(IssueSplitWriteController).GetCustomAttribute<RequireRoleAttribute>());
    }

    [Fact]
    public async Task AKeyWithALiveClaimOnTheEpic_MaySplit()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);

        Created(await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));
    }

    [Fact]
    public async Task AKeyWithALiveClaimOnATicketUnderTheEpic_MaySplit()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Blocked, key.Name);

        Created(await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));
    }

    [Fact]
    public async Task AKeyClaimingTheEpic_MaySplitThroughATicketUnderIt()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);

        Created(await h.SplitAsync(e.Blocked, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        var roles = (await db.IssueEvents.AsNoTracking()
                .Where(v => v.IssueId == e.Epic.Id && v.Kind == EfHatchIssueEvent.SplitOff)
                .ToListAsync())
            .Select(v => JsonDocument.Parse(v.Payload!).RootElement.GetProperty("role").GetString()).Order().ToList();
        Assert.Equal(["made", "original"], roles);
    }

    [Fact]
    public async Task ALocalMarkOnTheEpic_LetsAKeySplitThroughATicketUnderIt()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.MarkLocalAsync(e.Epic);

        Created(await h.SplitAsync(e.Blocked, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));
    }

    /// <summary>The names are refused, whether the bad one is in the body or is the ticket asked about.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeyClaimingTheEpic_IsToldWhatIsWrongWithTheNames_NotThatItMayNotSplit(bool askedIsTheDoneOne)
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);
        var stamp = (await h.PlanAsync(e.Epic, [e.Blocked])).Stamp;
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(
            askedIsTheDoneOne ? e.Done[0] : e.Blocked, [e.Done[0]], stamp: stamp, controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("is not open", (string)refused.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeyClaimingTheEpic_IsToldWhyThePlanIsRefused_ThroughATicketUnderIt()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);
        await h.MutateAsync(e.Epic, i => i.StatusId = h.Closed.Id);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Blocked, [e.Blocked], stamp: "", controller: Harness.On(h.Db, h.Actors));

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal($"{e.Epic.Key} is finished, so there is nothing to split.", conflict.Value);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeyMarkedLocal_MaySplit()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.MarkLocalAsync(e.Epic);

        Created(await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));
    }

    [Fact]
    public async Task AKeyWithNoClaimAndNoLocalMark_Is403()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeyWithAnExpiredClaim_Is403()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name, claimedAt: Now.AddMinutes(-20), heartbeatAt: Now.AddMinutes(-20));
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeyHoldingAnotherKeysClaim_Is403()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.ClaimAsync(e.Epic, "a-different-session");
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeysWhole_IsRefused()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], question: "?", whole: true, controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Contains("ask its question instead", (string)refused.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task APlanThatSaysWhole_IsRefusedToAKey_EvenWithoutAskingForIt()
    {
        var h = await NewAsync();
        var lone = await h.SeedAsync("epic", "Lone", h.Open);
        var only = await h.SeedAsync("story", "the one", h.Open, lone);
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(lone, key.Name);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(lone, [only], question: "?", controller: Harness.On(h.Db, h.Actors));

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("ask its question instead", (string)conflict.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeysSecondSplitOfATicketItAlreadyMoved_Is409()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);
        var controller = Harness.On(h.Db, h.Actors);

        var first = Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "first?", controller: controller));

        // The same key, now marked local on the ticket it already moved, so the gate lets it back in.
        await h.MarkLocalAsync(e.Blocked);
        using var db = h.Fresh();
        var secondEpic = new Seeded((await h.ByKeyAsync(db, first.NewKey)).Id, first.NewKey);
        // Something else stays under the new epic, so this second call is not whole - the refusal under test
        // is the one about splitting the same ticket twice, not the one about pausing whole.
        await h.SeedAsync("story", "stays behind", h.Closed, secondEpic);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(secondEpic, [e.Blocked], question: "second?", controller: controller);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("already moved", (string)conflict.Value!);
        Assert.True(((string)conflict.Value!).Contains(e.Blocked.Key) || ((string)conflict.Value!).Contains(e.Waiting.Key));
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeysSplit_WritesOneMadeEvent_OnTheClaimedTicket()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Blocked, key.Name);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        var made = await db.IssueEvents.AsNoTracking()
            .Where(v => v.IssueId == e.Blocked.Id && v.Kind == EfHatchIssueEvent.SplitOff)
            .ToListAsync();
        var payloads = made.Select(v => JsonDocument.Parse(v.Payload!).RootElement.GetProperty("role").GetString()).Order().ToList();
        Assert.Equal(["made", "moved"], payloads);
        Assert.Equal(key.Name, made.Single(v => JsonDocument.Parse(v.Payload!).RootElement.GetProperty("role").GetString() == "made").Actor);

        // No other ticket touched by the split carries a "made" event.
        var newEpic = await h.ByKeyAsync(db, result.NewKey);
        async Task<bool> AnyMade(long id) => (await db.IssueEvents.AsNoTracking()
            .Where(v => v.IssueId == id && v.Kind == EfHatchIssueEvent.SplitOff).ToListAsync())
            .Any(v => JsonDocument.Parse(v.Payload!).RootElement.GetProperty("role").GetString() == "made");
        Assert.False(await AnyMade(e.Epic.Id));
        Assert.False(await AnyMade(newEpic.Id));
        Assert.False(await AnyMade(e.Waiting.Id));
    }

    [Fact]
    public async Task AKeysSplit_RaisesNothing_NoPriorityNoPreApproval_ButThePause()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], controller: Harness.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        var made = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal((PriorityLevels.Paused, null), (made.Priority, made.PrioritySetBy));
        Assert.Null(made.PreApproval);
        Assert.Null(made.PreApprovalSetBy);
        Assert.Equal(
            0, await db.IssueEvents.AsNoTracking()
                .CountAsync(v => v.IssueId == made.Id && v.Kind == EfHatchIssueEvent.PreApprovalChanged));
    }

    // ---- The new epic ----

    [Fact]
    public async Task TheNewEpic_IsFiledBesideTheOriginal_AtTheBottom_AndPaused()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        Assert.Equal(e.Epic.Key, result.Key);
        Assert.NotEqual(e.Epic.Key, result.NewKey);
        Assert.Equal("Payments, part 2", result.Title);
        Assert.Equal([e.Blocked.Key, e.Waiting.Key], result.Moved);
        Assert.False(result.Whole);

        using var db = h.Fresh();
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id);
        var epic = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal((original.ProjectId, original.ParentId, original.Type, original.StatusId), (epic.ProjectId, epic.ParentId, epic.Type, epic.StatusId));
        Assert.Equal(e.Epic.Id, epic.FiledFromId);
        Assert.Equal(PriorityLevels.Paused, epic.Priority);
        Assert.Equal(h.Me.Id, epic.PrioritySetBy);
        Assert.Equal("Sam", epic.CreatedBy);
        Assert.True(epic.Rank > await db.Issues.AsNoTracking().Where(i => i.StatusId == epic.StatusId && i.Id != epic.Id).MaxAsync(i => i.Rank));
        Assert.Null(original.Priority);
        Assert.Contains(await db.IssueEvents.AsNoTracking().Where(v => v.IssueId == epic.Id).Select(v => v.Kind).ToListAsync(),
            k => k == EfHatchIssueEvent.Created);

        // The blocked ticket and what waits on it moved; the done ones stayed.
        Assert.Equal([epic.Id, epic.Id], await db.Issues.AsNoTracking().Where(i => i.Id == e.Blocked.Id || i.Id == e.Waiting.Id).Select(i => i.ParentId!.Value).ToListAsync());
        Assert.All(e.Done, d => Assert.Equal(e.Epic.Id, db.Issues.AsNoTracking().Single(i => i.Id == d.Id).ParentId));
        Assert.Equal(await db.Projects.AsNoTracking().Select(p => p.NextIssueNumber).FirstAsync(), epic.Number + 1);
    }

    [Fact]
    public async Task TheNewEpic_CopiesWhatTheTicketsBelowInherit_WithWhoSetIt()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var who = Guid.NewGuid();
        await h.MutateAsync(e.Epic, i =>
        {
            i.PreApproval = PreApprovalLevels.PreApproved;
            i.PreApprovalSetBy = who;
            i.HumanWork = true;
            i.LocalModel = LocalModelLevels.Prefer;
            i.WipLimit = 3;
        });
        h.Db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = e.Epic.Id, RunnerName = "slow", By = "Kit", At = Now });
        await h.Db.SaveChangesAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal((PreApprovalLevels.PreApproved, who, true, LocalModelLevels.Prefer, 3),
            (epic.PreApproval, epic.PreApprovalSetBy, epic.HumanWork, epic.LocalModel, epic.WipLimit));
        var omission = await db.RunnerOmissions.AsNoTracking().SingleAsync(o => o.IssueId == epic.Id);
        Assert.Equal(("slow", "Kit"), (omission.RunnerName, omission.By));

        // A moved ticket still reads what it inherited: the same human work, local model and omitted runner.
        var tree = await PriorityTree.ForAsync(db, h.Actors, default, ignoreFilters: true);
        Assert.True(tree.EffectiveHumanWork(e.Blocked.Id).Human);
        Assert.Equal(LocalModelLevels.Prefer, tree.EffectiveLocalModel(e.Blocked.Id).Level);
        Assert.Equal(["slow"], tree.EffectiveOmittedRunners(e.Blocked.Id).Select(o => o.Runner));
        Assert.Equal(epic.Id, db.Issues.AsNoTracking().Single(i => i.Id == e.Blocked.Id).ParentId);
    }

    [Fact]
    public async Task AKeysSplit_ParksATicketInAnotherProject_BecauseItsPauseCrossesTheLine()
    {
        var h = await NewAsync();
        var above = await h.SeedAsync("ambition", "the year", h.Open);
        var epic = await h.SeedAsync("epic", "Payments", h.Open, above);
        await h.SeedAsync("story", "done", h.Closed, epic);
        var blocked = await h.SeedAsync("story", "the charge", h.Open, epic, hidden: true);

        // A key is behind the split: nobody is named as setting the pause.
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(epic, key.Name);
        var result = Created(await h.SplitAsync(epic, [blocked], controller: Harness.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        var made = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal((PriorityLevels.Paused, null, true), (made.Priority, made.PrioritySetBy, made.PrioritySetBySplit));
        Assert.Equal(made.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == blocked.Id)).ParentId);

        var statuses = await db.Statuses.AsNoTracking().ToListAsync();
        var whole = await PriorityTree.ForAsync(db, h.Actors, default, ignoreFilters: true);
        var family = await PriorityTree.ForFamilyAsync(db, h.Actors, statuses, blocked.Id, "[]", default);
        var chains = await PriorityTree.ForChainsAsync(db, h.Actors, statuses, default);
        var ancestors = (await AncestorChains.ForAsync(db, h.Actors, [blocked.Id], statuses, default)).Tree;

        foreach (var tree in new[] { whole, family, chains, ancestors })
        {
            Assert.Equal(PriorityLevels.Paused, tree.Effective(blocked.Id).Level);
            Assert.Null(tree.PassedOver(blocked.Id).Priority);
        }
    }

    // ---- What moves ----

    [Fact]
    public async Task AMovedTicket_ChangesNothingButItsParent()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.MutateAsync(e.Blocked, i =>
        {
            i.AssigneePersonId = h.Me.Id;
            i.StartedAt = Now.AddDays(-2);
            i.PreApproval = PreApprovalLevels.Express;
            i.Dangerous = "loud";
            i.OnePullRequest = true;
        });
        var before = await h.ValuesAsync(e.Blocked, e.Waiting);

        Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        var after = await h.ValuesAsync(e.Blocked, e.Waiting);
        foreach (var (id, values) in before)
            foreach (var (name, value) in values)
                if (name is not (nameof(EfHatchIssue.ParentId) or nameof(EfHatchIssue.UpdatedAt) or nameof(EfHatchIssue.Search)))
                    Assert.True(Equals(value, after[id][name]), $"{name} of a moved ticket changed: {value} became {after[id][name]}");
        Assert.NotEqual(before[e.Blocked.Id][nameof(EfHatchIssue.ParentId)], after[e.Blocked.Id][nameof(EfHatchIssue.ParentId)]);
    }

    [Fact]
    public async Task APriorityOfItsOwn_GoesToInherit_AndAPausedOneStays()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var under = await h.SeedAsync("task", "under the blocked one", h.Open, e.Blocked);
        var paused = await h.SeedAsync("task", "already paused", h.Open, e.Blocked);
        await h.MutateAsync(e.Blocked, i => i.Priority = PriorityLevels.Emergency);
        await h.MutateAsync(under, i => { i.Priority = PriorityLevels.Expedited; i.PrioritySetBy = h.Me.Id; });
        await h.MutateAsync(paused, i => i.Priority = PriorityLevels.Paused);

        Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        using var db = h.Fresh();
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Blocked.Id)).Priority);
        var underRow = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == under.Id);
        Assert.Null(underRow.Priority);
        Assert.Null(underRow.PrioritySetBy);
        Assert.Equal(PriorityLevels.Paused, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == paused.Id)).Priority);

        // Those under the blocked ticket keep their parent: only the one whose parent was the epic is reparented.
        Assert.Equal(e.Blocked.Id, underRow.ParentId);
        var changes = await db.IssueEvents.AsNoTracking().Where(v => v.IssueId == e.Blocked.Id && v.Kind == EfHatchIssueEvent.PriorityChanged).CountAsync();
        Assert.Equal(1, changes);
        Assert.Equal(0, await db.IssueEvents.AsNoTracking().CountAsync(v => v.IssueId == paused.Id && v.Kind == EfHatchIssueEvent.PriorityChanged));
    }

    // ---- The question ----

    [Fact]
    public async Task AQuestionOnTheOriginal_IsSetAside_AndAskedAgainOnTheNewEpic()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var q = await h.AskAsync(e.Epic, "which processor?");

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], questionId: q));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        var old = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == q);
        var again = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == old.AskedAgainId);
        Assert.Equal((epic.Id, "which processor?", EfHatchComment.Question), (again.IssueId, again.Body, again.Kind));
        Assert.Equal(again.Id, epic.WaitsForQuestionId);
        Assert.Equal(again.Id, result.QuestionId);
        Assert.Equal(PriorityLevels.Paused, epic.Priority);
    }

    [Fact]
    public async Task AQuestionOnAMovedTicket_Stays_AndTheNewEpicPointsAtIt()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var q = await h.AskAsync(e.Blocked, "which one?");

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], questionId: q));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal(q, epic.WaitsForQuestionId);
        Assert.Equal(q, result.QuestionId);
        var row = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == q);
        Assert.Equal((e.Blocked.Id, null), (row.IssueId, row.AskedAgainId));
        Assert.Equal(1, await db.Comments.AsNoTracking().CountAsync(c => c.Kind == EfHatchComment.Question));
    }

    [Fact]
    public async Task TypedWords_AreANewQuestionOnTheNewEpic()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "  Do we keep the old processor?  "));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        var asked = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question);
        Assert.Equal((epic.Id, "Do we keep the old processor?", "Sam", ActorKind.Person), (asked.IssueId, asked.Body, asked.Author, asked.AuthorKind));
        Assert.Equal(asked.Id, epic.WaitsForQuestionId);
        Assert.Contains(await db.IssueEvents.AsNoTracking().Where(v => v.IssueId == epic.Id).Select(v => v.Kind).ToListAsync(),
            k => k == EfHatchIssueEvent.Asked);
    }

    [Fact]
    public async Task WithNeitherAQuestionNorWords_OrBoth_IsA400_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var q = await h.AskAsync(e.Epic, "which?");
        var before = await h.CountsAsync();

        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], bare: true)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], questionId: q, question: "and this")).Result);

        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AQuestionThatStays_IsAnswered_OrNotThere_IsA400()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var staying = await h.SeedAsync("story", "keeps going", h.Open, e.Epic);
        var onStay = await h.AskAsync(staying, "stays");
        var answered = await h.AskAsync(e.Epic, "answered");
        h.Db.Comments.Add(new EfHatchComment { IssueId = e.Epic.Id, Author = "Sam", Body = "yes", AnswersId = answered, CreatedAt = Now });
        await h.Db.SaveChangesAsync();
        var before = await h.CountsAsync();

        foreach (var id in new[] { onStay, answered, 9999 })
            Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], questionId: id)).Result);

        Assert.Equal(before, await h.CountsAsync());
    }

    // ---- Refusals write nothing ----

    [Fact]
    public async Task AStalePlan_IsA409_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var stamp = (await h.PlanAsync(e.Epic, [e.Blocked])).Stamp;
        await h.SeedAsync("story", "a new one", h.Open, e.Epic);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], question: "which?", stamp: stamp);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains($"{e.Epic.Key} changed since the plan was read: it now moves 2 tickets and keeps 1. Read it again.", (string)conflict.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ATicketNamedThatHasSinceMoved_IsStale_NotAMistake()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var stamp = (await h.PlanAsync(e.Epic, [e.Blocked])).Stamp;
        Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "first?"));
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], question: "second?", stamp: stamp);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("changed since the plan was read", (string)conflict.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task APlanThatIsARefusal_IsA409WithItsSentence_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.MutateAsync(e.Epic, i => i.StatusId = h.Closed.Id);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], question: "which?", stamp: "");

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal($"{e.Epic.Key} is finished, so there is nothing to split.", conflict.Value);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ABadKey_AndATitleThatIsBlankOrLong_AndANotWaitingThatDoesNotWait()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var stranger = await h.SeedAsync("story", "unrelated", h.Open);
        var before = await h.CountsAsync();

        Assert.IsType<NotFoundResult>((await h.Controller.PostSplit("nonsense", Request(null, "?", ""), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.PostSplit("AER-99999", Request(null, "?", ""), default)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], question: "?", title: "  ")).Result);
        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], question: "?", title: new string('x', 301))).Result);
        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], question: "?", notWaiting: [stranger])).Result);

        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ATicketTheReaderCannotSee_Is404()
    {
        var h = await NewAsync();
        var hidden = await h.SeedAsync("epic", "elsewhere", h.Open, hidden: true);
        await h.SeedAsync("story", "done", h.Closed, hidden, hidden: true);

        var result = await h.Scoped().PostSplit(hidden.Key, Request(null, "?", ""), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- What waits on what ----

    [Fact]
    public async Task TheNewEpic_WaitsOnWhatTheOriginalWaitsOn_AndWhatWaitedOnTheOriginalWaitsOnBoth_LessTheNamed()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var blocker = await h.SeedAsync("story", "the vendor", h.Open);
        var finished = await h.SeedAsync("story", "already done", h.Closed);
        var after = await h.SeedAsync("story", "after payments", h.Open);
        var left = await h.SeedAsync("story", "not after the new half", h.Open);
        await h.DependAsync(e.Epic, blocker);
        await h.DependAsync(e.Epic, finished);
        await h.DependAsync(after, e.Epic);
        await h.DependAsync(left, e.Epic);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], notWaiting: [left]));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        async Task<long[]> WaitsOn(long id) =>
            (await db.Dependencies.AsNoTracking().Where(d => d.IssueId == id).Select(d => d.DependsOnId).ToListAsync()).Order().ToArray();

        // Only the unfinished blocker is carried over.
        Assert.Equal([blocker.Id], await WaitsOn(epic.Id));
        Assert.Equal(new[] { e.Epic.Id, epic.Id }.Order(), await WaitsOn(after.Id));
        Assert.Equal([e.Epic.Id], await WaitsOn(left.Id));
        // What the original already waited on, it still does.
        Assert.Equal(new[] { blocker.Id, finished.Id }.Order(), await WaitsOn(e.Epic.Id));
        Assert.Contains(await db.IssueEvents.AsNoTracking().Where(v => v.IssueId == after.Id).Select(v => v.Kind).ToListAsync(),
            k => k == EfHatchIssueEvent.DependencyAdded);
    }

    // ---- A story cut in two ----

    [Fact]
    public async Task ACutStory_GetsASecondStoryUnderTheNewEpic_WithNoQuestionOfItsOwn()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var story = await h.SeedAsync("story", "Invoices", h.Open, epic);
        var done = await h.SeedAsync("task", "template", h.Closed, story);
        var blocked = await h.SeedAsync("task", "tax rules", h.Open, story);
        var free = await h.SeedAsync("task", "layout", h.Open, story);
        var vendor = await h.SeedAsync("story", "the vendor", h.Open);
        var elsewhere = await h.SeedAsync("story", "waits on the story", h.Open);
        await h.DependAsync(story, vendor);
        await h.DependAsync(elsewhere, story);
        await h.MutateAsync(story, i => i.HumanWork = true);

        var result = Created(await h.SplitAsync(epic, [blocked], question: "which rules?"));

        var cut = Assert.Single(result.Second);
        Assert.Equal(story.Key, cut.Key);
        using var db = h.Fresh();
        var newEpic = await h.ByKeyAsync(db, result.NewKey);
        var second = await h.ByKeyAsync(db, cut.NewKey);
        Assert.Equal(("story", "Invoices, part 2", newEpic.Id, true), (second.Type, second.Title, second.ParentId, second.HumanWork));
        Assert.Equal(story.Id, second.FiledFromId);
        Assert.Null(second.WaitsForQuestionId);
        Assert.Null(second.Priority);

        Assert.Equal(second.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == blocked.Id)).ParentId);
        Assert.Equal(story.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == free.Id)).ParentId);
        Assert.Equal(story.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == done.Id)).ParentId);
        Assert.Equal(epic.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).ParentId);

        // The second half waits on what the story waits on, and what waited on the story waits on both.
        Assert.Equal([vendor.Id], await db.Dependencies.AsNoTracking().Where(d => d.IssueId == second.Id).Select(d => d.DependsOnId).ToListAsync());
        Assert.Equal(new[] { story.Id, second.Id }.Order(), (await db.Dependencies.AsNoTracking().Where(d => d.IssueId == elsewhere.Id).Select(d => d.DependsOnId).ToListAsync()).Order());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheSecondStory_WaitsOnTheFirst_OnlyWhereTheBranchIsSharedAndWorkHasBegun(bool sharesBranch, bool begun)
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var story = await h.SeedAsync("story", "Invoices", h.Open, epic, onePr: sharesBranch ? true : false);
        await h.SeedAsync("task", "template", h.Closed, story);
        var blocked = await h.SeedAsync("task", "tax rules", h.Open, story);
        await h.SeedAsync("task", "layout", h.Open, story);
        if (begun) await h.MutateAsync(blocked, i => i.StartedAt = Now.AddDays(-1));

        var result = Created(await h.SplitAsync(epic, [blocked], question: "which rules?"));

        using var db = h.Fresh();
        var second = await h.ByKeyAsync(db, Assert.Single(result.Second).NewKey);
        var waits = await db.Dependencies.AsNoTracking().Where(d => d.IssueId == second.Id).Select(d => d.DependsOnId).ToListAsync();
        Assert.Equal(sharesBranch && begun ? new List<long> { story.Id } : new List<long>(), waits);
    }

    // ---- The two texts, and no person's edit ----

    [Fact]
    public async Task TheTwoTexts_AreWrittenByTheBoard_AndTheDescriptionIsUntouched()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.MutateAsync(e.Epic, i =>
        {
            i.Description = "Take card payments.";
            i.Specification = "Cards first, then wallets.";
            i.SpecificationWrittenBy = "Sam";
            i.SpecificationWrittenByKind = ActorKind.Person;
        });
        h.Db.IssueBreakdowns.Add(new EfHatchIssueBreakdown { IssueId = e.Epic.Id, Description = "Take card payments.", Specification = "Cards first, then wallets." });
        await h.Db.SaveChangesAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "which processor?"));

        using var db = h.Fresh();
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id);
        var epic = await h.ByKeyAsync(db, result.NewKey);

        Assert.Equal("Take card payments.", original.Description);
        Assert.StartsWith("Cards first, then wallets.\n\n## Split off\n\n2026-12-31: which processor?\n\nNow " + result.NewKey + ".", original.Specification);
        Assert.Contains($"- {e.Blocked.Key}", original.Specification);
        Assert.Contains($"- {e.Waiting.Key}", original.Specification);
        Assert.Null(original.SpecificationWrittenBy);
        Assert.Null(original.SpecificationWrittenByKind);

        Assert.StartsWith("Paused until this is decided: which processor?", epic.Specification);
        Assert.Contains($"- {e.Blocked.Key} the charge", epic.Specification);
        Assert.Contains($"## From {e.Epic.Key}\n\nCards first, then wallets.", epic.Specification);
        Assert.Equal("", epic.Description);
        Assert.Null(epic.SpecificationWrittenBy);
        Assert.Null(epic.SpecificationWrittenByKind);

        // The record of what a session wrote takes the board's text, so neither reads as a person's edit.
        var kept = await db.IssueBreakdowns.AsNoTracking().SingleAsync(b => b.IssueId == e.Epic.Id);
        Assert.Equal((original.Specification, false), (kept.Specification, kept.ChangedByPerson));
        Assert.Equal(epic.Specification, (await db.IssueBreakdowns.AsNoTracking().SingleAsync(b => b.IssueId == epic.Id)).Specification);
    }

    [Fact]
    public async Task WithNoSpecification_TheDescriptionIsWhatTheNewEpicCarries()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.MutateAsync(e.Epic, i => i.Description = "Take card payments.");

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "which?"));

        using var db = h.Fresh();
        Assert.Contains($"## From {e.Epic.Key}\n\nTake card payments.", (await h.ByKeyAsync(db, result.NewKey)).Specification);
        Assert.Equal("Take card payments.", (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id)).Description);
    }

    [Fact]
    public async Task ASecondSplit_AddsToTheSameSection()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var more = await h.SeedAsync("story", "the refund", h.Open, e.Epic);
        await h.SeedAsync("story", "keeps going", h.Open, e.Epic);

        Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "first?"));
        Created(await h.SplitAsync(e.Epic, [more], question: "second?"));

        using var db = h.Fresh();
        var spec = (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id)).Specification;
        Assert.Equal(1, spec.Split("## Split off").Length - 1);
        Assert.True(spec.IndexOf("first?", StringComparison.Ordinal) < spec.IndexOf("second?", StringComparison.Ordinal));
    }

    // ---- The trail ----

    [Fact]
    public async Task EveryTicketTheSplitTouched_SaysWhatHappened_WithTheActor()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var story = await h.SeedAsync("story", "Invoices", h.Open, epic);
        await h.SeedAsync("task", "template", h.Closed, story);
        var blocked = await h.SeedAsync("task", "tax rules", h.Open, story);
        var whole = await h.SeedAsync("story", "Refunds", h.Open, epic);
        await h.DependAsync(whole, blocked);
        var beside = await h.SeedAsync("story", "done", h.Closed, epic);

        var result = Created(await h.SplitAsync(epic, [blocked], question: "which rules?"));

        using var db = h.Fresh();
        var newEpic = await h.ByKeyAsync(db, result.NewKey);
        var second = await h.ByKeyAsync(db, result.Second[0].NewKey);

        async Task<(string Role, string From, string To, string Actor)> Said(long id)
        {
            var e = await db.IssueEvents.AsNoTracking().SingleAsync(v => v.IssueId == id && v.Kind == EfHatchIssueEvent.SplitOff);
            using var json = JsonDocument.Parse(e.Payload!);
            var p = json.RootElement;
            return (p.GetProperty("role").GetString()!, p.GetProperty("from").GetString()!, p.GetProperty("to").GetString()!, e.Actor);
        }

        Assert.Equal(("original", epic.Key, result.NewKey, "Sam"), await Said(epic.Id));
        Assert.Equal(("new", epic.Key, result.NewKey, "Sam"), await Said(newEpic.Id));
        Assert.Equal(("cut", story.Key, second.Key(), "Sam"), await Said(story.Id));
        Assert.Equal(("second", story.Key, second.Key(), "Sam"), await Said(second.Id));
        Assert.Equal(("moved", story.Key, second.Key(), "Sam"), await Said(blocked.Id));
        Assert.Equal(("moved", epic.Key, result.NewKey, "Sam"), await Said(whole.Id));
        Assert.Equal(0, await db.IssueEvents.AsNoTracking().CountAsync(v => v.IssueId == beside.Id && v.Kind == EfHatchIssueEvent.SplitOff));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATicketWorkLeft_KeepsWhatLeft_OnItsOwnEvent(bool sharesBranch)
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var story = await h.SeedAsync("story", "Invoices", h.Open, epic, onePr: sharesBranch);
        await h.SeedAsync("task", "template", h.Closed, story);
        var blocked = await h.SeedAsync("task", "tax rules", h.Open, story);
        await h.SeedAsync("task", "layout", h.Open, story);
        var whole = await h.SeedAsync("story", "Refunds", h.Open, epic);
        await h.DependAsync(whole, blocked);
        await h.MutateAsync(blocked, i => i.StartedAt = Now.AddDays(-1));

        var result = Created(await h.SplitAsync(epic, [blocked], question: "which rules?"));

        using var db = h.Fresh();
        async Task<JsonElement> Said(long id) => JsonDocument.Parse(
            (await db.IssueEvents.AsNoTracking().SingleAsync(v => v.IssueId == id && v.Kind == EfHatchIssueEvent.SplitOff)).Payload!)
            .RootElement.Clone();
        static string[] List(JsonElement p, string name) => p.GetProperty(name).EnumerateArray().Select(v => v.GetString()!).ToArray();

        var original = await Said(epic.Id);
        Assert.Equal(("which rules?", result.NewKey), (original.GetProperty("question").GetString(), original.GetProperty("epic").GetString()));
        Assert.Equal(result.Moved, List(original, "moved"));
        Assert.Contains(blocked.Key, List(original, "moved"));
        Assert.Contains(whole.Key, List(original, "moved"));
        // The task shares its story's branch, not the epic's.
        Assert.Empty(List(original, "shared"));

        var cut = await Said(story.Id);
        Assert.Equal(("which rules?", result.NewKey), (cut.GetProperty("question").GetString(), cut.GetProperty("epic").GetString()));
        Assert.Equal([blocked.Key], List(cut, "moved"));
        Assert.Equal(sharesBranch ? [blocked.Key] : Array.Empty<string>(), List(cut, "shared"));

        // Nothing left the ticket that moved.
        Assert.False((await Said(blocked.Id)).TryGetProperty("moved", out _));
    }

    [Fact]
    public async Task AStorySplit_NamesTheMovedTasksThatHadBegunOnItsBranch()
    {
        var h = await NewAsync();
        var story = await h.SeedAsync("story", "Invoices", h.Open, onePr: true);
        await h.SeedAsync("task", "template", h.Closed, story);
        var begun = await h.SeedAsync("task", "tax rules", h.Open, story);
        var fresh = await h.SeedAsync("task", "receipts", h.Open, story);
        await h.SeedAsync("task", "layout", h.Open, story);
        await h.MutateAsync(begun, i => i.StartedAt = Now.AddDays(-1));

        Created(await h.SplitAsync(story, [begun, fresh], question: "which rules?"));

        using var db = h.Fresh();
        var payload = (await db.IssueEvents.AsNoTracking().SingleAsync(v => v.IssueId == story.Id && v.Kind == EfHatchIssueEvent.SplitOff)).Payload!;
        using var json = JsonDocument.Parse(payload);
        Assert.Equal([begun.Key], json.RootElement.GetProperty("shared").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(2, json.RootElement.GetProperty("moved").GetArrayLength());
    }

    [Fact]
    public async Task ATicketElsewhereThatWaitsOnAMovedOne_GetsOneComment_NamingTheEpicAndTheQuestion()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var elsewhere = await h.SeedAsync("story", "downstream", h.Open);
        await h.DependAsync(elsewhere, e.Blocked);
        await h.DependAsync(elsewhere, e.Waiting);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], question: "which processor?"));

        using var db = h.Fresh();
        var note = await db.Comments.AsNoTracking().SingleAsync(c => c.IssueId == elsewhere.Id);
        Assert.Equal("Sam", note.Author);
        Assert.Contains(e.Blocked.Key, note.Body);
        Assert.Contains(result.NewKey, note.Body);
        Assert.Contains("which processor?", note.Body);
        Assert.Equal(0, await db.Comments.AsNoTracking().CountAsync(c => c.IssueId == e.Epic.Id && c.Kind != EfHatchComment.Question));
    }

    // ---- A person's mark to split ends with the split (HA-4269) ----

    [Fact]
    public async Task ASplit_EndsTheMarkOnTheTicketSplit_ForSplit_AndTheNewEpicStartsUnmarked()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        await h.MutateAsync(e.Epic, i => i.SplitAskedAt = Now);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        using var db = h.Fresh();
        var original = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id);
        Assert.Null(original.SplitAskedAt);
        Assert.Null(original.SplitAskedQuestionId);
        var ended = await db.IssueEvents.AsNoTracking().SingleAsync(x => x.Kind == EfHatchIssueEvent.SplitUnasked);
        Assert.Equal(e.Epic.Id, ended.IssueId);
        Assert.Equal("{\"reason\":\"split\"}", ended.Payload);
        var copies = await db.Issues.AsNoTracking().Where(i => i.FiledFromId == e.Epic.Id).ToListAsync();
        Assert.NotEmpty(copies);
        Assert.All(copies, c => Assert.Null(c.SplitAskedAt));
        Assert.NotNull(result.NewKey);
    }

    [Fact]
    public async Task AWholeSplit_EndsTheMark_ForSplit_NotForParked()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var blocked = await h.SeedAsync("story", "tax rules", h.Open, epic);
        await h.MutateAsync(epic, i => i.SplitAskedAt = Now);

        Created(await h.SplitAsync(epic, [blocked], question: "which rules?", whole: true));

        using var db = h.Fresh();
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == epic.Id)).SplitAskedAt);
        var ended = await db.IssueEvents.AsNoTracking().SingleAsync(x => x.Kind == EfHatchIssueEvent.SplitUnasked);
        Assert.Equal("{\"reason\":\"split\"}", ended.Payload);
    }

    [Fact]
    public async Task ASplit_LeavesAnUnmarkedTicketWithNoSplitEvent()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        Created(await h.SplitAsync(e.Epic, [e.Blocked]));

        using var db = h.Fresh();
        Assert.Empty(await db.IssueEvents.AsNoTracking().Where(x => x.Kind == EfHatchIssueEvent.SplitUnasked).ToListAsync());
    }

    // ---- Whole ----

    [Fact]
    public async Task Whole_PausesTheTicketItself_AndPointsItAtTheQuestion()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var blocked = await h.SeedAsync("story", "tax rules", h.Open, epic);
        await h.MutateAsync(blocked, i => i.Priority = PriorityLevels.Emergency);
        var issues = await h.Db.Issues.CountAsync();

        var result = Created(await h.SplitAsync(epic, [blocked], question: "which rules?", whole: true));

        Assert.True(result.Whole);
        Assert.Equal((epic.Key, epic.Key), (result.Key, result.NewKey));
        Assert.Empty(result.Moved);
        Assert.Empty(result.Second);
        using var db = h.Fresh();
        Assert.Equal(issues, await db.Issues.CountAsync());
        var row = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == epic.Id);
        var asked = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question);
        Assert.Equal((PriorityLevels.Paused, asked.Id, epic.Id), (row.Priority, row.WaitsForQuestionId, asked.IssueId));
        Assert.Equal(asked.Id, result.QuestionId);
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == blocked.Id)).Priority);
        Assert.Equal(epic.Id, (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == blocked.Id)).ParentId);
    }

    [Fact]
    public async Task Whole_IsAllowedOnlyWhereThePlanSaysWhole_AndIsNeededThere()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var lone = await h.SeedAsync("epic", "Lone", h.Open);
        var only = await h.SeedAsync("story", "the one", h.Open, lone);
        var before = await h.CountsAsync();

        Assert.IsType<ConflictObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], question: "?", whole: true)).Result);
        Assert.IsType<ConflictObjectResult>((await h.SplitAsync(lone, [only], question: "?")).Result);

        Assert.Equal(before, await h.CountsAsync());
    }

    // ---- The day to look again ----

    private static readonly DateTimeOffset ThirdOfJanuary = new(2027, 1, 3, 0, 0, 0, TimeSpan.Zero);

    private static async Task<List<string>> LookAgainEventsAsync(HatchContext db, long issueId) =>
        (await db.IssueEvents.AsNoTracking().Where(v => v.IssueId == issueId && v.Kind == EfHatchIssueEvent.LookAgainChanged)
            .OrderBy(v => v.Id).Select(v => v.Payload!).ToListAsync())
        .Select(p => JsonDocument.Parse(p).RootElement)
        .Select(p => $"{(p.GetProperty("from").ValueKind == JsonValueKind.Null ? "null" : p.GetProperty("from").GetString())}>{p.GetProperty("to").GetString()}")
        .ToList();

    [Fact]
    public async Task ASplitWithADay_ParksTheNewEpicWithIt_AndWritesTheEvent()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: "2027-01-03"));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        Assert.Equal(ThirdOfJanuary, epic.LookAgainOn);
        Assert.Equal(["null>2027-01-03"], await LookAgainEventsAsync(db, epic.Id));
        Assert.Null((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == e.Epic.Id)).LookAgainOn);
        Assert.Empty(await LookAgainEventsAsync(db, e.Epic.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ASplitWithNoDay_HoldsNone_AndWritesNoSuchEvent(string? day)
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: day));

        using var db = h.Fresh();
        var epic = await h.ByKeyAsync(db, result.NewKey);
        Assert.Null(epic.LookAgainOn);
        Assert.Empty(await LookAgainEventsAsync(db, epic.Id));
    }

    [Fact]
    public async Task ADayToday_IsAllowed()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: "2026-12-31"));

        using var db = h.Fresh();
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero), (await h.ByKeyAsync(db, result.NewKey)).LookAgainOn);
    }

    [Fact]
    public async Task AWholeSplitWithADay_ParksTheTicketItselfWithIt()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var blocked = await h.SeedAsync("story", "tax rules", h.Open, epic);

        Created(await h.SplitAsync(epic, [blocked], question: "which rules?", whole: true, lookAgainOn: "2027-01-03"));

        using var db = h.Fresh();
        var row = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == epic.Id);
        Assert.Equal((PriorityLevels.Paused, ThirdOfJanuary), (row.Priority, row.LookAgainOn));
        Assert.Equal(["null>2027-01-03"], await LookAgainEventsAsync(db, epic.Id));
    }

    [Fact]
    public async Task AWholeSplitWithADayAndNoQuestion_IsRefused_AndWritesNothing()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Billing", h.Open);
        var blocked = await h.SeedAsync("story", "tax rules", h.Open, epic);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(epic, [blocked], whole: true, bare: true, lookAgainOn: "2027-01-03");

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeysDay_IsRefusedWith403_WhateverItsClaim_AndWritesNothing()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: "2027-01-03", controller: Harness.On(h.Db, h.Actors));

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Contains("a person does", (string)refused.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task AKeysSplitWithNoDay_StillWorks()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var key = h.Actors.AddKey("a-session");
        h.Actors.Me = key;
        await h.ClaimAsync(e.Epic, key.Name);

        var result = Created(await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: "", controller: Harness.On(h.Db, h.Actors)));

        using var db = h.Fresh();
        Assert.Null((await h.ByKeyAsync(db, result.NewKey)).LookAgainOn);
    }

    [Theory]
    [InlineData("2026-12-30", "before today")]
    [InlineData("not a day", "not a day to look again")]
    [InlineData("2027-01-03T09:30:00Z", "has a time of day")]
    public async Task ADayThatCannotBeUsed_IsRefusedWith400_AndWritesNothing(string day, string words)
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var before = await h.CountsAsync();

        var result = await h.SplitAsync(e.Epic, [e.Blocked], lookAgainOn: day);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains(words, (string)refused.Value!);
        Assert.Equal(before, await h.CountsAsync());
    }

    [Fact]
    public async Task ThePlansStamp_IsTheSameWithOrWithoutADay()
    {
        var h = await NewAsync();
        var e = await h.PaymentsAsync();
        var stamp = (await h.PlanAsync(e.Epic, [e.Blocked])).Stamp;

        // A refused day changes nothing the stamp reads, and the stamp read before the day was chosen still holds.
        Assert.IsType<BadRequestObjectResult>((await h.SplitAsync(e.Epic, [e.Blocked], stamp: stamp, lookAgainOn: "2026-12-01")).Result);
        Assert.Equal(stamp, (await h.PlanAsync(e.Epic, [e.Blocked])).Stamp);

        Created(await h.SplitAsync(e.Epic, [e.Blocked], stamp: stamp, lookAgainOn: "2027-01-03"));
    }

    // ---- Harness ----

    internal static SplitResultDto Created(ActionResult<SplitResultDto> result)
    {
        if (result.Result is ObjectResult { StatusCode: not 201 } refused) Assert.Fail($"{refused.StatusCode}: {refused.Value}");
        var created = Assert.IsType<CreatedResult>(result.Result);
        return Assert.IsType<SplitResultDto>(created.Value);
    }

    private static SplitRequest Request(string[]? blocked, string? question, string stamp) =>
        new(blocked, null, null, question, null, stamp, null, false);

    internal sealed record Seeded(long Id, string Key);

    internal sealed record Payments(Seeded Epic, Seeded[] Done, Seeded Blocked, Seeded Waiting);

    internal sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required IssueSplitWriteController Controller { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required Actor Me { get; init; }
        public required int ProjectId { get; init; }
        public required int HiddenProjectId { get; init; }
        public required EfHatchStatus Open { get; init; }
        public required EfHatchStatus Closed { get; init; }

        private int next;

        public HatchContext Fresh() => new(Options);

        /// <summary>An epic with eight done stories, one blocked, one waiting on it.</summary>
        public async Task<Payments> PaymentsAsync()
        {
            var above = await SeedAsync("ambition", "the year", Open);
            var epic = await SeedAsync("epic", "Payments", Open, above);
            var done = new List<Seeded>();
            for (var n = 1; n <= 8; n++) done.Add(await SeedAsync("story", $"done {n}", Closed, epic));
            var blocked = await SeedAsync("story", "the charge", Open, epic);
            var waiting = await SeedAsync("story", "the receipt", Open, epic);
            await DependAsync(waiting, blocked);
            return new Payments(epic, [.. done], blocked, waiting);
        }

        public async Task<Seeded> SeedAsync(
            string type, string title, EfHatchStatus status, Seeded? parent = null, bool hidden = false, bool? onePr = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = hidden ? HiddenProjectId : ProjectId,
                Number = ++next,
                Type = type,
                Title = title,
                StatusId = status.Id,
                ParentId = parent?.Id,
                OnePullRequest = onePr,
                Rank = next * RankService.Gap,
                CreatedBy = "a person",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            foreach (var project in await Db.Projects.ToListAsync()) project.NextIssueNumber = next + 1;
            await Db.SaveChangesAsync();
            return new Seeded(issue.Id, $"{(hidden ? "BBB" : "AER")}-{issue.Number}");
        }

        public async Task DependAsync(Seeded waiting, Seeded on)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = on.Id, CreatedBy = "a person", CreatedAt = Now });
            await Db.SaveChangesAsync();
        }

        public async Task MutateAsync(Seeded issue, Action<EfHatchIssue> change)
        {
            change(await Db.Issues.SingleAsync(i => i.Id == issue.Id));
            await Db.SaveChangesAsync();
        }

        /// <summary>A live claim on <paramref name="issue"/>, held by <paramref name="by"/> since <paramref name="claimedAt"/>.</summary>
        public Task ClaimAsync(Seeded issue, string by, DateTimeOffset? claimedAt = null, DateTimeOffset? heartbeatAt = null) =>
            MutateAsync(issue, i =>
            {
                i.ClaimToken = Guid.NewGuid();
                i.ClaimedBy = by;
                i.ClaimRunner = "runner-1";
                i.ClaimedAt = claimedAt ?? Now;
                i.ClaimHeartbeatAt = heartbeatAt ?? claimedAt ?? Now;
            });

        /// <summary>The mark <c>hatch start</c> leaves outside the loop - see <see cref="EfHatchIssue.HumanWorkLocal"/>.</summary>
        public Task MarkLocalAsync(Seeded issue) => MutateAsync(issue, i => { i.HumanWork = true; i.HumanWorkLocal = true; });

        public async Task<long> AskAsync(Seeded issue, string body)
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = "runner", Body = body, Kind = EfHatchComment.Question,
                Level = QuestionLevels.HoldName, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question.Id;
        }

        public async Task<EfHatchIssue> ByKeyAsync(HatchContext db, string key)
        {
            IssueKey.TryParse(key, out _, out var number);
            return await db.Issues.AsNoTracking().SingleAsync(i => i.ProjectId == ProjectId && i.Number == number);
        }

        public async Task<SplitPlanDto> PlanAsync(Seeded issue, Seeded[]? blocked)
        {
            var result = await Reader().GetSplit(issue.Key, blocked?.Select(s => s.Key).ToArray(), null, default);
            return result.Value ?? throw new InvalidOperationException($"expected a plan, got {(result.Result as ObjectResult)?.Value}");
        }

        public async Task<ActionResult<SplitResultDto>> SplitAsync(
            Seeded issue, Seeded[]? blocked, long? questionId = null, string? question = null, string? title = null,
            Seeded[]? notWaiting = null, bool whole = false, string? stamp = null, bool bare = false,
            IssueSplitWriteController? controller = null, string? lookAgainOn = null)
        {
            if (questionId is null && question is null && !bare) question = "which one?";
            stamp ??= (await PlanAsync(issue, blocked)).Stamp;
            return await (controller ?? Controller).PostSplit(
                issue.Key,
                new SplitRequest(
                    blocked?.Select(s => s.Key).ToArray(), null, questionId, question, title, stamp,
                    notWaiting?.Select(s => s.Key).ToArray(), whole, lookAgainOn),
                default);
        }

        /// <summary>The same board, read by somebody who sees AER and not BBB.</summary>
        public IssueSplitWriteController Scoped() => On(new HatchContext(
            Options,
            new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
            {
                Current = new VisibleProjects(false, new HashSet<int> { ProjectId }),
            }), Actors);

        /// <summary>Every row a split could add or change, counted, so a refusal can show it wrote none.</summary>
        public async Task<string> CountsAsync()
        {
            using var db = Fresh();
            var issues = await db.Issues.AsNoTracking().OrderBy(i => i.Id).Select(i => $"{i.Id}:{i.ParentId}:{i.Priority}:{i.UpdatedAt:o}:{i.Specification}").ToListAsync();
            return string.Join('|', issues)
                + $"#{await db.IssueEvents.CountAsync()}#{await db.Comments.CountAsync()}#{await db.Dependencies.CountAsync()}"
                + $"#{await db.IssueBreakdowns.CountAsync()}#{string.Join(',', await db.Projects.AsNoTracking().Select(p => p.NextIssueNumber).ToListAsync())}";
        }

        public async Task<Dictionary<long, Dictionary<string, object?>>> ValuesAsync(params Seeded[] issues)
        {
            using var db = Fresh();
            var result = new Dictionary<long, Dictionary<string, object?>>();
            foreach (var seeded in issues)
            {
                var row = await db.Issues.AsNoTracking().SingleAsync(i => i.Id == seeded.Id);
                result[seeded.Id] = typeof(EfHatchIssue).GetProperties()
                    .Where(p => p.PropertyType.IsValueType || p.PropertyType == typeof(string))
                    .ToDictionary(p => p.Name, p => p.GetValue(row));
            }

            return result;
        }

        internal IssueSplitController Reader() =>
            new(Db, Actors, TestClaims.With(), new Dispatch(Db, Actors, TestClaims.With(), new FakeTimeProvider(Now)), new FakeTimeProvider(Now));

        public static IssueSplitWriteController On(HatchContext db, StubActorDirectory actors)
        {
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            var caller = new StubCallerIdentity { Local = actors.Me };
            return new IssueSplitWriteController(db, actors, claims, new Dispatch(db, actors, claims, time), new RankService(db), caller, time);
        }
    }

    internal static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "BBB", Name = "Other", CreatedAt = Now };
        db.AddRange(project, other);
        var open = new EfHatchStatus { Name = "working", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 30, IsProtected = true };
        var closed = new EfHatchStatus { Name = "finished", SortOrder = 40, IsTerminal = true };
        db.AddRange(open, review, approved, closed);
        await db.SaveChangesAsync();

        var me = new Actor(ActorKind.Person, Guid.NewGuid(), "Sam");
        var actors = new StubActorDirectory { Me = me };
        actors.Live.Add(me);

        return new Harness
        {
            Options = options,
            Db = db,
            Controller = Harness.On(db, actors),
            Actors = actors,
            Me = me,
            ProjectId = project.Id,
            HiddenProjectId = other.Id,
            Open = open,
            Closed = closed,
        };
    }
}
