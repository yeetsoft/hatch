using System.Globalization;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Settings;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What an unattended run takes off the board, and what it is told to do with
/// it.
///
/// These are the rules that decide how an agent spends money and what it is
/// allowed to change, so each one is pinned rather than trusted to a prompt:
/// the board is worked right to left, a terminal column is never an agent's to
/// enter, a transition with no playbook dispatches nothing at all, and which
/// types a move applies to is that playbook row's to say and nowhere else's.
/// </summary>
public class WorkControllerTests
{
    // ---- The link a session writes into a pull request ----

    [Theory]
    [InlineData("https://home.example.com/", "https://home.example.com/issues/AER-1")]
    [InlineData("", null)]
    [InlineData("home.example.com", null)]
    public async Task Work_IssueUrl_IsTheConfiguredOriginAndNullWithoutOne(string configured, string? expected)
    {
        var h = await NewAsync(configured);
        var issue = await h.FileAsync("story", "a story", h.InProgress);

        Assert.Equal(expected, Value(await h.Work.GetWork(Key(issue), null, default)).IssueUrl);
    }

    [Fact]
    public async Task Work_WithoutTheDeclaration_HandsTheSpecificationUnderDescription_AndLeavesSpecificationAlone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);
        issue.Description = "";
        issue.Specification = "the brief a key wrote";
        issue.SpecificationWrittenBy = "a-runner";
        issue.SpecificationWrittenByKind = "key";
        await h.Db.SaveChangesAsync();

        var older = Value(await h.Work.GetWork(Key(issue), null, default)).Issue;
        var declared = Value(await h.Work.GetWork(Key(issue), null, default, specification: true)).Issue;
        var next = Value(await h.Work.GetNextWork(0, null, null, default)).Issue;
        var declaredNext = Value(await h.Work.GetNextWork(0, null, null, default, specification: true)).Issue;

        foreach (var read in new[] { older, next })
        {
            Assert.Equal("the brief a key wrote", read.Description);
            Assert.Equal("a-runner", read.DescriptionWrittenBy);
            Assert.Equal("key", read.DescriptionWrittenByKind);
            Assert.Equal("the brief a key wrote", read.Specification);
            Assert.Equal("a-runner", read.SpecificationWrittenBy);
        }

        foreach (var read in new[] { declared, declaredNext })
        {
            Assert.Equal("", read.Description);
            Assert.Null(read.DescriptionWrittenBy);
            Assert.Equal("the brief a key wrote", read.Specification);
            Assert.Equal("a-runner", read.SpecificationWrittenBy);
        }
    }

    [Fact]
    public async Task Work_WithBothTexts_KeepsEachAsItIsWhenTheRunnerDeclaresIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);
        issue.Description = "the person's words";
        issue.DescriptionWrittenBy = "Nathan";
        issue.DescriptionWrittenByKind = "person";
        issue.Specification = "what Hatch wrote";
        issue.SpecificationWrittenBy = "a-runner";
        issue.SpecificationWrittenByKind = "key";
        await h.Db.SaveChangesAsync();

        var declared = Value(await h.Work.GetWork(Key(issue), null, default, specification: true)).Issue;

        Assert.Equal("the person's words", declared.Description);
        Assert.Equal("Nathan", declared.DescriptionWrittenBy);
        Assert.Equal("what Hatch wrote", declared.Specification);
    }

    [Fact]
    public async Task Work_OnAnIssueWithNoSpecification_IsUntouchedWithOrWithoutTheDeclaration()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);
        issue.Description = "only the person's words";
        issue.DescriptionWrittenBy = "Nathan";
        issue.DescriptionWrittenByKind = "person";
        await h.Db.SaveChangesAsync();

        foreach (var declared in new bool?[] { null, false, true })
        {
            var read = Value(await h.Work.GetWork(Key(issue), null, default, specification: declared)).Issue;
            Assert.Equal("only the person's words", read.Description);
            Assert.Equal("Nathan", read.DescriptionWrittenBy);
            Assert.Equal("", read.Specification);
        }
    }

    [Fact]
    public async Task Work_CarriesTheIssuesOwnProjectsLandingAndChecksRequired()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(landing: "direct", checksRequired: false);
        var issue = await h.FileAsync("story", "a story", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("direct", work.Landing);
        Assert.False(work.ChecksRequired);
    }

    [Fact]
    public async Task Work_OnAFreshProject_AllowsUnsignedCommits()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.True(work.AllowsUnsignedCommits);
    }

    [Fact]
    public async Task Work_OnAProjectThatAllowsOnlySignedCommits_SaysSo()
    {
        var h = await NewAsync();
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.AllowsUnsignedCommits = false;
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.False(work.AllowsUnsignedCommits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Work_SaysWhetherTheProjectLetsAKeyPickModels(bool keysPickModels)
    {
        var h = await NewAsync();
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.KeysPickModels = keysPickModels;
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "a story", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(keysPickModels, work.KeysPickModels);
    }

    // ---- Picking ----

    [Fact]
    public async Task NextWork_TakesTheRightmostColumnBeforeTheLeftmost()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "sitting in todo", h.Todo);
        var advanced = await h.FileAsync("story", "already underway", h.InProgress);

        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        // Both are workable. The one nearer the end of the board wins, because
        // a board worked left to right starts everything and finishes nothing.
        Assert.Equal(Key(advanced), work.Issue.Key);
        Assert.Equal("review", work.ToStatus!.Name);
    }

    [Fact]
    public async Task NextWork_TakesTheTopOfTheColumn()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "top", h.Todo, rank: 1024);
        await h.FileAsync("story", "below it", h.Todo, rank: 2048);

        Assert.Equal(Key(first), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_SkipsAnIssueWhoseReadyDateHasNotArrived()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "waiting on a renewal", h.Todo, rank: 1024, readyAt: Now.AddDays(3));
        var workable = await h.FileAsync("story", "can start now", h.Todo, rank: 2048);

        // The folded card is above it and is passed over anyway - the board
        // hides it for the same reason (schedule.ts).
        Assert.Equal(Key(workable), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_TakesAnIssueReadyLaterToday()
    {
        var h = await NewAsync();
        var today = await h.FileAsync("story", "ready at five", h.Todo, readyAt: Now.AddHours(5));

        // Ready from the start of the day it names, whatever hour was set: a
        // ticket that becomes workable at 5pm is not one nobody may look at
        // over breakfast.
        Assert.Equal(Key(today), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_SaysNothingWhenTheOnlyWorkLeftIsTheOperatorsToJudge()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "waiting on a human", h.Review);
        await h.FileAsync("story", "shipped", h.Done);

        // Review's only exit is terminal and done has no exit at all, so an
        // unattended run has nothing it may do - which is a 204, not a card.
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
    }

    // ---- Why a runner was handed nothing ----

    private static Task<List<EfHatchRunnerIdleReason>> IdleReasonsAsync(Harness h, string runner) =>
        h.Db.RunnerIdleReasons.AsNoTracking().Where(r => r.Runner == runner).OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task NextWork_NothingToTakeWhileTheSliceIsFull_KeepsWip()
    {
        var h = await NewAsync();
        await h.WipAsync(2, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.Review, rank: 512);
        await h.FileAsync("story", "already inside too", h.Review, rank: 1024);
        await h.FileAsync("story", "waiting to get in", h.Todo, rank: 2048);
        var key = await h.AddKeyAsync(RunnerName());
        h.Caller.Key = key;

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        var row = Assert.Single(await IdleReasonsAsync(h, key.Name));
        Assert.Equal((RunnerLanes.IdleWip, Now), (row.Why, row.At));
    }

    [Fact]
    public async Task NextWork_NoWorkAtAll_KeepsNothingClear()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "shipped", h.Done);
        var key = await h.AddKeyAsync(RunnerName());
        h.Caller.Key = key;

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        Assert.Equal([RunnerLanes.IdleNothingClear], (await IdleReasonsAsync(h, key.Name)).Select(r => r.Why));
    }

    [Fact]
    public async Task NextWork_AskingAgainWithTheSameAnswer_WritesNothing()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(RunnerName());
        h.Caller.Key = key;

        for (var i = 0; i < 3; i++)
            Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        Assert.Single(await IdleReasonsAsync(h, key.Name));
    }

    [Fact]
    public async Task NextWork_TheAnswerChanging_WritesTheNewReason()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(RunnerName());
        h.Caller.Key = key;
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        await h.WipAsync(2, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.Review, rank: 512);
        await h.FileAsync("story", "already inside too", h.Review, rank: 1024);
        await h.FileAsync("story", "waiting to get in", h.Todo, rank: 2048);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        Assert.Equal([RunnerLanes.IdleNothingClear, RunnerLanes.IdleWip], (await IdleReasonsAsync(h, key.Name)).Select(r => r.Why));
    }

    [Fact]
    public async Task NextWork_WithoutAKey_KeepsNothing()
    {
        var h = await NewAsync();
        h.Caller.Key = null;

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        Assert.Empty(await h.Db.RunnerIdleReasons.ToListAsync());
    }

    [Fact]
    public async Task NextWork_UnderAnEpic_KeepsNothing()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        h.Caller.Key = await h.AddKeyAsync(RunnerName());

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, Key(epic), null, default)).Result);

        Assert.Empty(await h.Db.RunnerIdleReasons.ToListAsync());
    }

    [Fact]
    public async Task NextWork_HandingOverWork_KeepsNothing()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "can start now", h.Todo, rank: 2048);
        h.Caller.Key = await h.AddKeyAsync(RunnerName());

        Assert.NotNull(Value(await h.Work.GetNextWork(0, null, null, default)).Issue);

        Assert.Empty(await h.Db.RunnerIdleReasons.ToListAsync());
    }

    // ---- Whose work it is ----

    [Fact]
    public async Task NextWork_SkipsAnIssueAssignedToAPerson()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 1024);
        var workable = await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        // A name on a ticket takes it off the night shift. The folded card is
        // above it and is passed over anyway, the same as a ready date.
        Assert.Equal(Key(workable), Value(await h.Work.GetNextWork(0, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_TakesAnIssueAssignedToAnApiKey()
    {
        var h = await NewAsync();
        var claude = h.Actors.AddKey("Claude");
        var its = await h.FileAsync("story", "assigned to the agent", h.Todo, rank: 1024);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(its, apiKeyId: claude.Id);

        // "people only": assigning a ticket to Claude and having Claude stop
        // picking it up would read backwards.
        Assert.Equal(Key(its), Value(await h.Work.GetNextWork(0, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_TakesAnIssueWhoseAssignedPersonHasBeenDeleted()
    {
        var h = await NewAsync();
        var hers = await h.FileAsync("story", "was Ada's", h.Todo, rank: 1024);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);

        // The column holds an id the directory does not know, which is what a
        // deleted person looks like from here. It is not assigned, so it is not
        // folded - the liveness rule reaching the dispatcher without a sweeper.
        await h.AssignAsync(hers, personId: Guid.NewGuid());

        Assert.Equal(Key(hers), Value(await h.Work.GetNextWork(0, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Work_ForANamedKey_IsNotFoldedByAnAssignee()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 1024);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        // Named by hand, nothing refuses it: this is the loop's policy about
        // what it may *start*, not a fact about the work - the same line the
        // ready date sits on.
        Assert.Null(Value(await h.Work.GetWork(Key(hers), default)).Blocked);
    }

    [Fact]
    public async Task Queue_SaysAnIssueIsAssigned()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 1024);
        await h.AssignAsync(hers, personId: ada.Id);

        // The sentence, not just the fold: hatch.sh prints .blocked verbatim,
        // so this is the whole of what an operator reading a queue is told.
        var folded = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(hers));
        Assert.Equal("assigned to Ada - an unattended pass leaves a person's work alone", folded.Blocked);
        Assert.Equal(BlockedKinds.Person, folded.BlockedKind);
    }

    private static IReadOnlyList<IdleQueueRowDto> Idle(ActionResult<IReadOnlyList<QueueEntryDto>> result)
    {
        Assert.Null(result.Value);
        return Assert.IsAssignableFrom<IReadOnlyList<IdleQueueRowDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task Queue_IdleKeepsAClearRowWholeAndShrinksAFoldedOne()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var clear = await h.FileAsync("story", "Nobody is on this", h.Todo, rank: 1024);
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        var full = Value(await h.Work.GetQueue(0, null, default, descriptions: false));
        var idle = Idle(await h.Work.GetQueue(0, null, default, descriptions: false, idle: true));

        Assert.Equal(full.Select(e => e.Issue.Key), idle.Select(r => r.Key));
        Assert.Contains(full, e => e.Blocked is not null);
        Assert.Contains(full, e => e.Blocked is null);
        foreach (var (whole, row) in full.Zip(idle))
        {
            Assert.Equal(whole.Issue.Title, row.Title);
            Assert.Equal(whole.Issue.Priority, row.Priority);
            Assert.Equal(whole.ProjectPriority, row.ProjectPriority);
            Assert.Equal(whole.Blocked, row.Blocked);
            Assert.Equal(whole.BlockedKind, row.BlockedKind);
            if (whole.Blocked is null)
                Assert.Equal(JsonSerializer.Serialize(whole), JsonSerializer.Serialize(row.Entry));
            else
                Assert.Null(row.Entry);
        }

        Assert.Equal(Key(clear), idle.Single(r => r.Blocked is null).Key);
        Assert.Equal(Key(hers), idle.Single(r => r.Blocked is not null).Key);
    }

    [Fact]
    public async Task Queue_IdleLeavesABareReadAsItWas()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "Nobody is on this", h.Todo, rank: 1024);

        var bare = await h.Work.GetQueue(0, null, default);
        var named = await h.Work.GetQueue(0, null, default, idle: false);

        Assert.NotNull(bare.Value);
        Assert.Equal(JsonSerializer.Serialize(bare.Value), JsonSerializer.Serialize(named.Value));
    }

    [Fact]
    public async Task Queue_IdleFoldedRowIsUnderAThirdOfTheSize()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 1024);
        await h.AssignAsync(hers, personId: ada.Id);

        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var full = JsonSerializer.Serialize(Only(await h.Work.GetQueue(0, null, default, descriptions: false)), web);
        var small = JsonSerializer.Serialize(Assert.Single(Idle(await h.Work.GetQueue(0, null, default, descriptions: false, idle: true))), web);

        Assert.True(small.Length * 3 < full.Length, $"{small.Length} bytes against {full.Length}");
    }

    [Fact]
    public async Task Queue_RowCarriesThePlaybooksModel()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        await h.FileAsync("story", "runs on the playbook's model", h.Todo);

        Assert.Equal("sonnet", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Queue_RowCarriesTheIssuesModelOverride()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "runs on its own model", h.Todo);
        issue.ModelOverride = "claude-opus-5";
        await h.Db.SaveChangesAsync();

        Assert.Equal("claude-opus-5", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Queue_RowWithNoPlaybookCarriesNoModel()
    {
        var h = await NewAsync();
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo));
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "nothing matches this", h.Todo);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Queue_RowCarriesThePlaybooksDeniedTools()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000,
            deniedTools: ["Bash(git push:*)", "WebFetch"]));
        await h.FileAsync("story", "denied what the playbook denies", h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(new[] { "Bash(git push:*)", "WebFetch" }, entry.DeniedTools);
    }

    [Fact]
    public async Task Queue_RowWithNoPlaybookCarriesNoDeniedTools()
    {
        var h = await NewAsync();
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo));
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "nothing matches this", h.Todo);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).DeniedTools);
    }

    [Fact]
    public async Task Queue_RowWhosePlaybookDeniesNothingCarriesAnEmptyList()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        await h.FileAsync("story", "a playbook that denies nothing", h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.NotNull(entry.DeniedTools);
        Assert.Empty(entry.DeniedTools);
    }

    /// <summary>
    /// "Mine held" (docs/hatch.md): plain `next`, without `mine`, still skips a
    /// ticket assigned to the caller's own person exactly as it skips anybody
    /// else's. This is the regression that would fail first if the mine fold
    /// and the person-assignee fold were accidentally merged into one.
    /// </summary>
    [Fact]
    public async Task NextWork_WithoutMine_StillSkipsATicketAssignedToTheCallersOwnPerson()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = ada;
        var hers = await h.FileAsync("story", "Ada's own", h.Todo, rank: 1024);
        var workable = await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        Assert.Equal(Key(workable), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- --mine ----

    [Fact]
    public async Task Mine_TakesATicketAssignedToThePrincipal()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = ada;
        var hers = await h.FileAsync("story", "Ada's own", h.Todo, rank: 1024);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        Assert.Equal(Key(hers), Value(await h.Work.GetNextWork(0, null, null, null, null, null, true, default)).Issue.Key);
    }

    /// <summary>
    /// The key still needs an owner for --mine to run at all (criterion 8) -
    /// belonging to nobody is refused outright, even for a ticket the key
    /// would otherwise reach through this second, additional match.
    /// </summary>
    [Fact]
    public async Task Mine_TakesATicketAssignedToTheCallingKey()
    {
        var h = await NewAsync();
        var claude = h.Actors.AddKey("Claude");
        h.Actors.Me = claude;
        h.Actors.Principal = h.Actors.AddPerson("Ada");
        var its = await h.FileAsync("story", "the agent's own", h.Todo, rank: 1024);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(its, apiKeyId: claude.Id);

        Assert.Equal(Key(its), Value(await h.Work.GetNextWork(0, null, null, null, null, null, true, default)).Issue.Key);
    }

    [Fact]
    public async Task Mine_SkipsAnUnassignedTicketAndOneAssignedToSomebodyElse()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = h.Actors.AddPerson("Nathan");
        var hers = await h.FileAsync("story", "Ada's own", h.Todo, rank: 1024);
        var nobodys = await h.FileAsync("story", "nobody's", h.Todo, rank: 2048);
        await h.AssignAsync(hers, personId: ada.Id);

        var folded = Value(await h.Work.GetQueue(0, null, null, null, null, true, default));
        var theirs = folded.Single(e => e.Issue.Key == Key(hers));
        Assert.Equal("assigned to Ada, not to you", theirs.Blocked);
        Assert.Equal(BlockedKinds.Other, theirs.BlockedKind);
        var unassigned = folded.Single(e => e.Issue.Key == Key(nobodys));
        Assert.Equal("assigned to nobody - a --mine pass takes only your own", unassigned.Blocked);
        Assert.Equal(BlockedKinds.Other, unassigned.BlockedKind);
    }

    [Fact]
    public async Task Mine_WithNoPrincipal_Is400WithTheSentence()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "workable", h.Todo);

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetNextWork(0, null, null, null, null, null, true, default)).Result);

        Assert.Equal(
            "this key belongs to nobody, so it has no tickets of its own - an admin sets its owner on the API Keys page",
            refused.Value);
    }

    [Fact]
    public async Task Work_ForANamedKey_IgnoresMineEvenWhenAssignedToSomebodyElse()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var hers = await h.FileAsync("story", "Ada is on this", h.Todo, rank: 1024);
        await h.AssignAsync(hers, personId: ada.Id);

        // Somebody who names a ticket has already chosen it - `mine` is not a
        // parameter `work/{key}` even reads.
        Assert.Null(Value(await h.Work.GetWork(Key(hers), default)).Blocked);
    }

    [Fact]
    public async Task Mine_StillFoldsALiveClaimHeldBySomebodyElse()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = ada;
        var hers = await h.FileAsync("story", "Ada's, but somebody else has it", h.Todo, rank: 1024);
        await h.AssignAsync(hers, personId: ada.Id);
        await h.ClaimAsync(hers, by: "Someone else");

        var folded = Value(await h.Work.GetQueue(0, null, null, null, null, true, default))
            .Single(e => e.Issue.Key == Key(hers));
        Assert.NotNull(folded.Blocked);
    }

    [Fact]
    public async Task Mine_StillFoldsAReadyDateNotYetArrived()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = ada;
        var hers = await h.FileAsync("story", "Ada's, but not yet", h.Todo, rank: 1024, readyAt: Now.AddDays(3));
        await h.AssignAsync(hers, personId: ada.Id);

        var folded = Value(await h.Work.GetQueue(0, null, null, null, null, true, default))
            .Single(e => e.Issue.Key == Key(hers));
        Assert.Equal($"not workable until {IssueMoment.Format(hers.ReadyAt, hers.ReadyAtHasTime)}", folded.Blocked);
    }

    [Fact]
    public async Task Mine_StillFoldsAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Principal = ada;
        var hers = await h.FileAsync("story", "Ada's, but somebody asked something", h.Todo, rank: 1024);
        await h.AssignAsync(hers, personId: ada.Id);
        await h.AskAsync(hers, "which approach?");

        var folded = Value(await h.Work.GetQueue(0, null, null, null, null, true, default))
            .Single(e => e.Issue.Key == Key(hers));
        Assert.Contains("unanswered question", folded.Blocked);
    }

    // ---- One corner of the board ----

    [Fact]
    public async Task NextWork_UnderAnEpic_LeavesTheRestOfTheBoardAlone()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("epic", "the one I am pushing", h.Done, rank: 4096);
        var story = await h.FileAsync("story", "under mine", h.Todo, rank: 2048, parentId: mine.Id);
        var elsewhere = await h.FileAsync("story", "another epic's, and above it", h.Todo, rank: 1024);

        // Unscoped this is the top of the column and would win outright.
        Assert.Equal(Key(elsewhere), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        Assert.Equal(Key(story), Value(await h.Work.GetNextWork(0, Key(mine), null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_UnderAnEpic_ReachesAStoryTwoLevelsDown()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Todo, rank: 4096);
        var under = await h.FileAsync("epic", "an epic inside it", h.Todo, rank: 2048, parentId: epic.Id);
        var story = await h.FileAsync("story", "the story", h.InProgress, rank: 1024, parentId: under.Id);

        // Right to left still decides inside the scope: the story is further
        // along than the epic above it, and depth has nothing to do with it.
        Assert.Equal(Key(story), Value(await h.Work.GetNextWork(0, Key(epic), null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_UnderAnEpic_PassesOverABlockedChildExactlyAsTheWholeBoardDoes()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress, rank: 4096);
        var asked = await h.FileAsync("story", "waiting on a decision", h.Todo, rank: 1024, parentId: epic.Id);
        var workable = await h.FileAsync("story", "nothing in its way", h.Todo, rank: 2048, parentId: epic.Id);
        await h.AskAsync(asked, "per-node or global?");

        // The scope narrows the candidates and decides nothing about them.
        Assert.Equal(Key(workable), Value(await h.Work.GetNextWork(0, Key(epic), null, default)).Issue.Key);
    }

    [Fact]
    public async Task NextWork_UnderAnEpic_DoesNotOfferTheEpicItself()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "workable, and not the question", h.Todo);

        // "Under AER-1" is a question about what hangs beneath it. Asked of
        // the whole board this epic is the only thing on it and is the answer;
        // asked of itself it is not a candidate for its own scope.
        Assert.Equal(Key(epic), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, Key(epic), null, default)).Result);
    }

    [Fact]
    public async Task NextWork_UnderAnEpicWithNothingToDo_IsThe204AnEmptyBoardGives()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "finished", h.Todo, rank: 4096);
        await h.FileAsync("story", "shipped", h.Done, rank: 2048, parentId: epic.Id);
        await h.FileAsync("story", "somebody else's problem", h.Todo, rank: 1024);

        // Not a failure - `hatch.sh` reads it as "nothing to do", which is what
        // it means whether the scope is one epic or the whole tracker.
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, Key(epic), null, default)).Result);
    }

    [Fact]
    public async Task NextWork_UnderAKeyNobodyMinted_IsTheSentenceTheSearchEndpointUses()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "workable", h.Todo);

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Work.GetNextWork(0, "AER-999", null, default)).Result);

        // A scope nobody can name is a typo, not an empty subtree, and it must
        // not read as "the work has run out".
        Assert.Equal("there is no AER-999", refused.Value);
    }

    // ---- What the loop may pick up ----
    //
    // Which types a move applies to is the playbook row's to say and nowhere
    // else's. What is left here is the loop's own policy - the ready date, and
    // nothing else since a dependency replaced the sibling rule. It is
    // `next`-only: a person who names a ticket is giving an instruction, and
    // housekeeping does not overrule it. A dependency is not housekeeping and
    // is asked of a named ticket too - see the dependency section below.

    [Fact]
    public async Task NextWork_TakesTheTopOfTheColumnWhateverTypeThePlaybookNames()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "somebody has to choose what this contains", h.Todo, rank: 1024);
        await h.FileAsync("story", "the unit that ships", h.Todo, rank: 2048);

        // A playbook names epics for todo to in progress, so an epic at the top
        // of the column is the top of the column. The matrix is the one
        // statement of which types a move applies to; a constant here saying it
        // a second time is what shadowed it.
        Assert.Equal(Key(epic), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Work_OnANamedIssueIgnoresTheLoopsPolicy()
    {
        var h = await NewAsync();
        var held = await h.FileAsync("story", "not until the soak test", h.Todo, readyAt: Now.AddDays(3));
        await h.FileAsync("story", "workable now", h.Todo, rank: 2048);

        // A pass folds it, and the second story is why the board is not empty
        // and the fold has to be read off the scan rather than off a 204.
        var folded = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(held));
        Assert.Contains("not workable until", folded.Blocked);

        // Named by hand, nothing refuses it: a ready date is a decision about
        // what an unattended run may *start*, not a fact about the issue.
        Assert.Null(Value(await h.Work.GetWork(Key(held), null, default)).Blocked);
    }

    [Fact]
    public async Task Work_OnANamedIssueAndOnAPass_AgreeAboutEveryType()
    {
        var h = await NewAsync();
        var filed = new Dictionary<string, string>();
        var rank = 1024L;
        foreach (var type in EfHatchIssue.BoardTypes)
            filed[type] = Key(await h.FileAsync(type, $"an ordinary {type}", h.Todo, rank: rank += 1024));

        var queue = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);

        // Nothing about a type is the pass's to decide any more, so the two
        // verdicts cannot differ on one. Asserted per type, so a failure says
        // which type stopped agreeing rather than that something did.
        foreach (var (type, key) in filed)
            Assert.Equal((type, Value(await h.Work.GetWork(key, null, default)).Blocked), (type, queue[key]));
    }

    // ---- An ambition's pass ----

    [Theory]
    [InlineData(2, 1, 0, null)]
    [InlineData(null, 0, 0, null)]
    [InlineData(1, 0, 3, null)]
    [InlineData(null, 1, 0, "1 of its epics is open, and it runs 1 at once - the next pass runs when one closes")]
    [InlineData(2, 2, 0, "2 of its epics are open, and it runs 2 at once - the next pass runs when one closes")]
    [InlineData(2, 2, 1, "2 of its epics are open, and it runs 2 at once - the next pass runs when one closes")]
    public async Task Work_AnAmbitionInTheImplementationColumn_IsAimedAtItsOwnColumnAndAnswersAsThePassDoes(
        int? limit, int open, int deferred, string? sentence)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        if (limit is { } n) await h.SetEpicLimitAsync(ambition, n);
        for (var i = 0; i < open; i++) await h.FileAsync("epic", $"open {i}", h.Todo, parentId: ambition.Id);
        // The clear case with no epics open files closed ones instead, and the
        // deferred column holds the shelved one the count must leave out.
        for (var i = 0; i < (open == 0 && limit == 1 ? 3 : 0); i++) await h.FileAsync("epic", $"closed {i}", h.Done, parentId: ambition.Id);
        for (var i = 0; i < deferred; i++) await h.FileAsync("epic", $"shelved {i}", h.Shelved, parentId: ambition.Id);

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));

        Assert.Equal(sentence, named.Blocked);
        Assert.Equal(named.Blocked, queue.Blocked);
        Assert.Equal(h.InProgress, named.FromStatus.Id);
        Assert.Equal(named.FromStatus.Id, named.ToStatus!.Id);
        Assert.False(named.Hop);
        Assert.Equal(WorkKinds.Advance, named.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Work_AnAmbitionWhosePassRanOnTheSameRoom_AnswersAsTheQueueDoes(bool roomOpened)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        await h.SetEpicLimitAsync(ambition, 2);
        var epic = await h.FileAsync("epic", "open", h.Todo, parentId: ambition.Id);
        epic.CreatedAt = Now.AddHours(-2).AddMinutes(-5); // the pass filed it
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "pass", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
        });
        if (roomOpened)
            h.Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = ambition.Id, Actor = "operator", Kind = EfHatchIssueEvent.WipLimitChanged, At = Now.AddHours(-1) });
        await h.Db.SaveChangesAsync();

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));

        var sentence = roomOpened ? null
            : "a pass ran on it 2 hours ago and nothing has opened room since - the next runs when an epic under it closes or a person changes it";
        Assert.Equal(sentence, named.Blocked);
        Assert.Equal(named.Blocked, queue.Blocked);
        if (!roomOpened) Assert.Equal(BlockedKinds.Family, queue.BlockedKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Work_AnAmbitionWhosePassDidNothing_AnswersAsTheQueueDoes(bool shapingRow)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        if (shapingRow)
        {
            var shaping = Playbook(h.Todo, h.InProgress, "ambition", "opus");
            shaping.ShapesAmbition = true;
            h.Db.Playbooks.Add(shaping);
        }
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "pass", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
        });
        await h.Db.SaveChangesAsync();

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));

        if (shapingRow)
        {
            // The board sends it back itself: a hop to the column that shapes it.
            Assert.Null(named.Blocked);
            Assert.Null(queue.Blocked);
            Assert.True(named.Hop);
            Assert.True(queue.Hop);
            Assert.Equal(HopKinds.SendBack, queue.HopKind);
            Assert.Equal(h.Todo, named.ToStatus!.Id);
            Assert.Equal(h.Todo, queue.ToStatus!.Id);
            return;
        }

        Assert.Equal(
            "its last pass, 2 hours ago, could neither carve an epic nor find every capability holding - no row shapes ambitions here, so a person reshapes it",
            named.Blocked);
        Assert.Equal(named.Blocked, queue.Blocked);
        Assert.Equal(BlockedKinds.Person, queue.BlockedKind);
    }

    [Theory]
    [InlineData("marked", true, DesignStages.Designing, true)]
    [InlineData("unmarked", false, null, true)]
    [InlineData("designed", false, DesignStages.Designed, true)]
    [InlineData("marked", false, null, false)]
    public async Task Work_AMarkedIssueInTheDesignColumn_AnswersAsTheQueueDoes(string state, bool onTheDesignRow, string? stage, bool designRow)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        if (designRow)
        {
            var designing = Playbook(h.Todo, h.InProgress, "", "opus");
            designing.Designs = true;
            h.Db.Playbooks.Add(designing);
        }
        h.Db.Playbooks.Add(Playbook(h.Todo, h.InProgress, "", "haiku"));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "S", h.Todo);
        if (state != "unmarked")
        {
            issue.Design = true;
            issue.DesignedAt = Now;
            issue.DesignDoneAt = state == "designed" ? Now : null;
            await h.Db.SaveChangesAsync();
        }

        var named = Value(await h.Work.GetWork(Key(issue), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

        Assert.Equal(queue.Blocked, named.Blocked);
        Assert.Equal(queue.Hop, named.Hop);
        Assert.Equal(queue.Model, named.Playbook?.Model);
        Assert.Equal(onTheDesignRow, named.Playbook?.Designs ?? false);
        Assert.Equal(stage, queue.Design);
        if (!designRow)
            Assert.Equal($"{Key(issue)} is marked for design, and no row designs here - add one on the Playbooks page, or untick Design", queue.Blocked);
        else
            Assert.Null(queue.Blocked);
    }

    /// <summary>An ambition in the implementation column whose pass ended two hours ago having done nothing, and a row that shapes it.</summary>
    private static async Task<(Harness H, EfHatchIssue Ambition)> IdleAmbitionAsync(int open = 1)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        var shaping = Playbook(h.Todo, h.InProgress, "ambition", "opus");
        shaping.ShapesAmbition = true;
        h.Db.Playbooks.Add(shaping);
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        await h.SetEpicLimitAsync(ambition, 3);
        for (var i = 0; i < open; i++) await h.FileAsync("epic", $"open {i}", h.Todo, parentId: ambition.Id);
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "pass", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
        });
        await h.Db.SaveChangesAsync();
        return (h, ambition);
    }

    [Fact]
    public async Task HopWork_AnAmbitionWhosePassDidNothing_IsCarriedBackToTheShapingColumnWithOneComment()
    {
        var (h, ambition) = await IdleAmbitionAsync();

        var moved = Value(await h.Work.HopWork(Key(ambition), null, null, null, default));

        Assert.Equal(h.Todo, moved.StatusId);
        Assert.Equal(h.Todo, (await h.Db.Issues.SingleAsync(i => i.Id == ambition.Id)).StatusId);

        var change = await h.Db.IssueEvents.Where(e => e.IssueId == ambition.Id && e.Kind == EfHatchIssueEvent.StatusChanged)
            .OrderByDescending(e => e.Id).FirstAsync();
        using var payload = JsonDocument.Parse(change.Payload!);
        Assert.True(payload.RootElement.GetProperty("sendback").GetBoolean());
        Assert.Equal(Now.AddHours(-2), payload.RootElement.GetProperty("passEndedAt").GetDateTimeOffset());
        Assert.Equal(h.Todo, payload.RootElement.GetProperty("toId").GetInt32());
        Assert.False(payload.RootElement.TryGetProperty("length", out _));

        var comment = await h.Db.Comments.SingleAsync(c => c.IssueId == ambition.Id);
        Assert.Equal(
            $"Sent back to be shaped again: its last pass, on {Now.AddHours(-2).UtcDateTime:yyyy-MM-dd}, could neither carve an epic nor find every capability holding.",
            comment.Body);
        Assert.False(string.IsNullOrWhiteSpace(comment.Author));
    }

    [Fact]
    public async Task HopWork_AnAmbitionWhosePassDidNothing_KeepsItsOpenEpicsRunning()
    {
        var (h, ambition) = await IdleAmbitionAsync(open: 2);
        var epics = await h.Db.Issues.Where(i => i.ParentId == ambition.Id).ToListAsync();
        foreach (var epic in epics) { epic.StatusId = h.InProgress; }
        await h.Db.SaveChangesAsync();

        Value(await h.Work.HopWork(Key(ambition), null, null, null, default));

        Assert.All(await h.Db.Issues.Where(i => i.ParentId == ambition.Id).ToListAsync(), e => Assert.Equal(h.InProgress, e.StatusId));
    }

    [Fact]
    public async Task HopWork_AnAmbitionWithAnOpenQuestionBeneathIt_IsAnsweredNotSentBack()
    {
        var (h, ambition, _, _, _) = await AskedAsync();
        var shaping = Playbook(h.Todo, h.InProgress, "ambition", "opus");
        shaping.ShapesAmbition = true;
        h.Db.Playbooks.Add(shaping);
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "pass", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
        });
        await h.Db.SaveChangesAsync();

        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));
        Assert.False(queue.Hop);
        Assert.Equal(WorkKinds.Answer, queue.Kind);

        var result = await h.Work.HopWork(Key(ambition), null, null, null, default);

        Assert.NotEqual(StatusCodes.Status200OK, (result.Result as ObjectResult)?.StatusCode ?? StatusCodes.Status200OK);
        Assert.Equal(h.InProgress, (await h.Db.Issues.SingleAsync(i => i.Id == ambition.Id)).StatusId);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == ambition.Id).ToListAsync());
    }

    // ---- An ambition aimed at a change ----

    /// <summary>
    /// An ambition with room, its pass row and a flagged row that differ in their
    /// prompt, a capability edited an hour ago, and an epic filed well before that
    /// serving the capability at positions 2 and 1.
    /// </summary>
    private static async Task<(Harness H, EfHatchIssue Ambition, EfHatchIssue Epic, EfHatchIssueEvent Event, EfHatchPlaybook Flagged)> ChangedAsync()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var flagged = Playbook(h.InProgress, h.InProgress, "ambition", "opus");
        flagged.Prompt = "work out the change";
        flagged.WorksOutChanges = true;
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        h.Db.Playbooks.Add(flagged);
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        await h.SetEpicLimitAsync(ambition, 5);
        var epic = await h.FileAsync("epic", "the epic", h.Todo, parentId: ambition.Id);
        epic.CreatedAt = Now.AddHours(-3);

        foreach (var position in new[] { 2, 1 })
        {
            var capability = new EfHatchCapability
            {
                IssueId = ambition.Id, Position = position, Statement = $"capability {position}", HowToTell = "seen",
                CreatedBy = "operator", CreatedAt = Now.AddHours(-4), UpdatedAt = Now.AddHours(-4),
            };
            h.Db.Capabilities.Add(capability);
            await h.Db.SaveChangesAsync();
            h.Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capability.Id, IssueId = epic.Id, Actor = "operator", At = Now.AddHours(-3) });
        }

        var changed = new EfHatchIssueEvent
        {
            IssueId = ambition.Id, Actor = "operator", Kind = EfHatchIssueEvent.CapabilityEdited, At = Now.AddHours(-1),
            Payload = """{"id":7,"position":1,"from":{"statement":"old","howToTell":"was"},"to":{"statement":"new","howToTell":"is"}}""",
        };
        h.Db.IssueEvents.Add(changed);
        await h.Db.SaveChangesAsync();
        return (h, ambition, epic, changed, flagged);
    }

    [Fact]
    public async Task Work_AnAmbitionWithAChange_ReadsAsChangeWithTheChangeTheEpicsAndTheFlaggedRow()
    {
        var (h, ambition, epic, changed, flagged) = await ChangedAsync();

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));

        Assert.Null(named.Blocked);
        Assert.Equal(WorkKinds.Change, named.Kind);
        Assert.Equal("change", named.Kind);
        Assert.False(named.Hop);
        Assert.Equal(h.InProgress, named.ToStatus!.Id);
        var changing = named.Changing!;
        Assert.Equal(changed.Id, changing.Id);
        var entry = changing.Entries.Single();
        Assert.Equal(changed.Id, entry.EventId);
        Assert.Equal("changed", entry.Kind);
        Assert.Equal("old", entry.StatementBefore);
        Assert.Equal("new", entry.StatementAfter);
        var weighed = changing.Epics.Single();
        Assert.Equal(Key(epic), weighed.Key);
        Assert.Equal("the epic", weighed.Title);
        Assert.Equal("todo", weighed.Column);
        Assert.Equal([1, 2], weighed.Serves);
        Assert.Equal(flagged.Id, named.Playbook!.Id);
        Assert.Equal("work out the change", named.Playbook.Prompt);
        Assert.Equal("opus", named.Model);
        Assert.Null(named.Answering);

        Assert.Equal(WorkKinds.Change, queue.Kind);
        Assert.Equal("works out what a change does to 1 epic", queue.Changing);
        Assert.Null(queue.Answering);
        Assert.Equal(named.Kind, queue.Kind);
        Assert.Equal(named.Blocked, queue.Blocked);
    }

    [Fact]
    public async Task Work_OnTheDispatchOfAnythingElse_CarriesNoChanging()
    {
        var (h, ambition, _, changed, _) = await ChangedAsync();
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "changed", StartedAt = Now.AddMinutes(-70), EndedAt = Now.AddMinutes(-60), DurationMs = 600_000, CreatedAt = Now.AddMinutes(-60),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
            ChangeEventId = changed.Id,
        });
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(ambition), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));

        Assert.Null(work.Changing);
        Assert.Null(queue.Changing);
        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal(WorkKinds.Advance, queue.Kind);
        Assert.NotEqual("opus", work.Model);
    }

    // ---- A draft ambition aimed at the row that shapes it ----

    /// <summary>
    /// A board with a flagged row from inbox to todo for ambitions, and a draft ambition standing in
    /// <paramref name="column"/>. The implementation column is in progress.
    /// </summary>
    private static async Task<(Harness H, EfHatchIssue Draft, EfHatchPlaybook Flagged)> DraftAsync(Func<Harness, int> column)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var flagged = Playbook(h.Inbox, h.Todo, "ambition", "opus");
        flagged.Prompt = "shape the draft";
        flagged.ShapesAmbition = true;
        h.Db.Playbooks.Add(flagged);
        await h.Db.SaveChangesAsync();
        var draft = await h.FileAsync("ambition", "D", column(h));
        return (h, draft, flagged);
    }

    [Fact]
    public async Task Work_ADraftAmbitionInTheFromColumn_IsBriefedByTheShapingRowAndTheQueueAgrees()
    {
        var (h, draft, flagged) = await DraftAsync(x => x.Inbox);

        var named = Value(await h.Work.GetWork(Key(draft), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(draft));

        Assert.Null(named.Blocked);
        Assert.Equal(WorkKinds.Advance, named.Kind);
        Assert.False(named.Hop);
        Assert.Equal(h.Inbox, named.FromStatus.Id);
        Assert.Equal(h.Todo, named.ToStatus!.Id);
        Assert.Equal(flagged.Id, named.Playbook!.Id);
        Assert.Equal("opus", named.Model);

        Assert.Null(queue.Blocked);
        Assert.Equal(WorkKinds.Advance, queue.Kind);
        Assert.False(queue.Hop);
        Assert.Equal(h.Inbox, queue.FromStatus.Id);
        Assert.Equal(h.Todo, queue.ToStatus!.Id);
        Assert.Equal(named.Model, queue.Model);
    }

    [Fact]
    public async Task Work_ADraftAmbitionInTheToColumn_WaitsForAPersonToStartIt()
    {
        var (h, draft, _) = await DraftAsync(x => x.Todo);

        // The harness board carries a row for any type from todo, so a generic row stands on
        // the draft's move: it covers every type, but never a draft.
        Assert.Contains(h.Db.Playbooks, p => p.FromStatusId == h.Todo && p.Types == "" && !p.ShapesAmbition);

        var named = Value(await h.Work.GetWork(Key(draft), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(draft));

        const string waits = "waits for a person to start it - move it into \"in progress\"";
        Assert.Equal(waits, named.Blocked);
        Assert.Equal(waits, queue.Blocked);
        Assert.Equal(BlockedKinds.Person, queue.BlockedKind);
        Assert.Null(named.Playbook);
    }

    [Fact]
    public async Task Hop_ADraftAmbitionInTheToColumn_IsRefusedWithTheSameSentenceAsTheQueue()
    {
        var (h, draft, _) = await DraftAsync(x => x.Todo);
        Assert.Contains(h.Db.Playbooks, p => p.FromStatusId == h.Todo && p.Types == "" && !p.ShapesAmbition);

        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(draft));
        var result = await h.Work.HopWork(Key(draft), null, null, null, default);

        var refused = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(queue.Blocked, refused.Value);
        Assert.Equal("waits for a person to start it - move it into \"in progress\"", refused.Value);
        Assert.Equal(h.Todo, (await h.Db.Issues.FirstAsync(i => i.Id == draft.Id)).StatusId);
    }

    [Fact]
    public async Task Hop_APreApprovedDraftInTheFeederColumn_IsStillCarriedToTheNextColumn()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);
        await h.PreApprovedAsync(draft);
        await h.TickExpressSkipsAsync(h.Inbox);

        var moved = Value(await h.Work.HopWork(Key(draft), null, null, null, default));

        Assert.Equal(h.Todo, moved.StatusId);
        Assert.Equal(h.Todo, (await h.Db.Issues.FirstAsync(i => i.Id == draft.Id)).StatusId);
    }

    [Fact]
    public async Task Work_ADraftOnTheShapingRow_ListsTheFilesEitherTextLinks_EachOnce()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);

        var fromDescription = Guid.NewGuid();
        var fromSpecification = Guid.NewGuid();
        foreach (var id in new[] { fromDescription, fromSpecification })
            h.Db.Attachments.Add(new EfHatchAttachment
            {
                Id = id, Bytes = [1], ContentType = "image/png", FileName = $"{id}.png", Size = 1, CreatedAt = Now,
            });
        draft.Description = $"The person attached [one](/api/attachments/{fromDescription}).";
        draft.Specification = $"Hatch links [two](/api/attachments/{fromSpecification}) and the first again /api/attachments/{fromDescription}.";
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(draft), null, default));

        Assert.IsType<WorkShapingDto>(work.Shaping);
        Assert.Equal([fromDescription, fromSpecification], work.Files!.Select(f => f.Id));
    }

    [Fact]
    public async Task Work_ADraftWithNoSpecification_ListsTheFilesItsDescriptionLinksAsBefore()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);

        var only = Guid.NewGuid();
        h.Db.Attachments.Add(new EfHatchAttachment
        {
            Id = only, Bytes = [1], ContentType = "image/png", FileName = "only.png", Size = 1, CreatedAt = Now,
        });
        draft.Description = $"See /api/images/{only}.";
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(draft), null, default));

        Assert.Equal([only], work.Files!.Select(f => f.Id));
    }

    [Fact]
    public async Task Work_ADraftOnTheShapingRow_CarriesItsDreamsAndTheFilesItsDescriptionLinks_EachInItsOwnField()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);

        var older = new EfHatchDream { Body = "older\nwords", Author = "p", Source = "a chat", CreatedAt = Now.AddHours(-2), UpdatedAt = Now.AddHours(-2) };
        var newer = new EfHatchDream { Body = "newer words", Author = "p", CreatedAt = Now.AddHours(-1), UpdatedAt = Now.AddHours(-1) };
        var unrelated = new EfHatchDream { Body = "not on the draft", Author = "p", CreatedAt = Now, UpdatedAt = Now };
        h.Db.Dreams.AddRange(older, newer, unrelated);
        await h.Db.SaveChangesAsync();
        h.Db.DreamThreads.AddRange(
            new EfHatchDreamThread { DreamId = older.Id, IssueId = draft.Id, Actor = "p", At = Now },
            new EfHatchDreamThread { DreamId = newer.Id, IssueId = draft.Id, Actor = "p", At = Now });

        var stored = Guid.NewGuid();
        var gone = Guid.NewGuid();
        h.Db.Attachments.Add(new EfHatchAttachment
        {
            Id = stored, Bytes = [1, 2, 3, 4], ContentType = "image/png", FileName = "board.png", Size = 4, CreatedAt = Now,
        });
        draft.Description = $"See ![board](/api/images/{stored}) and [clip](/api/attachments/{gone}) and again /api/images/{stored}.";
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(draft), null, default));

        var shaping = Assert.IsType<WorkShapingDto>(work.Shaping);
        Assert.Equal([newer.Id, older.Id], shaping.Dreams.Select(d => d.Id));
        Assert.Equal("newer words", shaping.Dreams[0].Body);
        Assert.Null(shaping.Dreams[0].Source);
        Assert.Equal("older\nwords", shaping.Dreams[1].Body);
        Assert.Equal("a chat", shaping.Dreams[1].Source);

        Assert.Equal(2, work.Files!.Count);
        Assert.Equal(new WorkFileDto(stored, "board.png", "image/png", 4), work.Files[0]);
        Assert.Equal(new WorkFileDto(gone, null, null, null, Deleted: true), work.Files[1]);
    }

    [Fact]
    public async Task Work_ADraftOnTheShapingRowWithNothingGiven_CarriesNoDreamsAndNullFiles()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);

        var work = Value(await h.Work.GetWork(Key(draft), null, default));

        Assert.Empty(Assert.IsType<WorkShapingDto>(work.Shaping).Dreams);
        Assert.Null(work.Files);
    }

    // ---- The files a ticket links, whatever its row ----

    /// <summary>A stored image, and the Specification text that links it.</summary>
    private static async Task<(Guid Id, string Link)> StoreImageAsync(Harness h, string name)
    {
        var id = Guid.NewGuid();
        h.Db.Attachments.Add(new EfHatchAttachment
        {
            Id = id, Bytes = [1, 2], ContentType = "image/png", FileName = name, Size = 2, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        return (id, $"See ![the design](/api/images/{id}).");
    }

    [Fact]
    public async Task Work_AnImplementationStory_CarriesTheFilesItsSpecificationLinks()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);
        var (id, link) = await StoreImageAsync(h, "design.png");
        story.Specification = link;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal([new WorkFileDto(id, "design.png", "image/png", 2)], work.Files);
        Assert.Null(work.Shaping);
    }

    [Fact]
    public async Task Work_AStoryInTheBreakdownColumn_CarriesTheFilesItsSpecificationLinks()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.Todo);
        var (id, link) = await StoreImageAsync(h, "design.png");
        story.Specification = link;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.False(work.Hop);
        Assert.Equal([new WorkFileDto(id, "design.png", "image/png", 2)], work.Files);
    }

    [Fact]
    public async Task Work_ATicketLinkingNothing_CarriesNullFiles()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);
        story.Description = "No pictures here, and a [link](https://example.test/a.png) that is not ours.";
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).Files);
    }

    [Fact]
    public async Task Work_AHop_CarriesNoFiles()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "planned by its story", h.Todo, parentId: story.Id);
        var (_, link) = await StoreImageAsync(h, "design.png");
        task.Specification = link;
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Todo);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.True(work.Hop);
        Assert.Null(work.Files);
    }

    // ---- Where in chat a ticket was filed from ----

    [Theory]
    [InlineData("demo-bugs")]
    [InlineData(null)]
    public async Task Work_ATicketFiledFromChat_CarriesItsOrigin(string? channel)
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);
        story.ChatProvider = "slack";
        story.ChatChannelName = channel;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(new WorkChatOriginDto("slack", channel), work.ChatOrigin);
    }

    [Fact]
    public async Task Work_ATicketFiledAnyOtherWay_CarriesNoChatOrigin()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);

        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).ChatOrigin);
    }

    [Fact]
    public async Task Work_AHop_CarriesNoChatOrigin()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "planned by its story", h.Todo, parentId: story.Id);
        task.ChatProvider = "slack";
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Todo);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.True(work.Hop);
        Assert.Null(work.ChatOrigin);
    }

    // ---- The area and level a climb filed a ticket for ----

    [Fact]
    public async Task Work_ClimbLevel_ATicketAClimbFiled_CarriesItsAreaLevelAndBrief()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);
        var area = await FiledByAClimbAsync(h, story);
        h.Db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = story.ProjectId, Stages = "{}",
            Levels = JsonSerializer.Serialize(
                new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Proved", Meaning: "It is shown.", Brief: "  # Show it\nSend one.\n") },
                LadderWrites.Json),
            Version = 1, UpdatedAt = Now, UpdatedBy = "a person",
        });
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(new WorkClimbLevelDto(area, "Alerts", 2, "Proved", "It is shown.", "# Show it\nSend one."), work.Climb);
        Assert.Equal(new IssueClimbLevelDto(area, "Alerts", 2, "Proved"), work.Issue.ClimbLevel);
    }

    [Fact]
    public async Task Work_ClimbLevel_WithNoLadder_IsTheHousesWordsAndNoBrief()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);
        var area = await FiledByAClimbAsync(h, story);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        var house = ReadinessScale.Levels[2];
        Assert.Equal(new WorkClimbLevelDto(area, "Alerts", 2, house.Name, house.Meaning, null), work.Climb);
    }

    [Fact]
    public async Task Work_ClimbLevel_AnOrdinaryTicket_CarriesNone()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "a story", h.InProgress);

        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).Climb);
    }

    [Fact]
    public async Task Work_ClimbLevel_AHop_CarriesNone()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "planned by its story", h.Todo, parentId: story.Id);
        await FiledByAClimbAsync(h, task);
        await h.TickParentPullsAsync(h.Todo);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.True(work.Hop);
        Assert.Null(work.Climb);
    }

    /// <summary>Records that a climb filed <paramref name="issue"/> for level 2 of a new area, and answers the area's id.</summary>
    private static async Task<long> FiledByAClimbAsync(Harness h, EfHatchIssue issue)
    {
        var area = new EfHatchArea
        {
            ProjectId = issue.ProjectId, Position = 1, Name = "Alerts", GoalLevel = 4,
            CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Areas.Add(area);
        await h.Db.SaveChangesAsync();

        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = issue.ProjectId, AreaId = area.Id, RaisedByName = "a person", StartedAt = Now,
        };
        h.Db.AreaClimbs.Add(climb);
        h.Db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = issue.Id, ProjectId = issue.ProjectId, AreaId = area.Id, Level = 2, FiledAt = Now,
        });
        await h.Db.SaveChangesAsync();
        return area.Id;
    }

    [Fact]
    public async Task Work_AnythingButAShapingDispatch_CarriesNoShaping()
    {
        // A draft in the to-column is not on the shaping row.
        var (h, draft, _) = await DraftAsync(x => x.Todo);
        var dream = new EfHatchDream { Body = "words", Author = "p", CreatedAt = Now, UpdatedAt = Now };
        h.Db.Dreams.Add(dream);
        await h.Db.SaveChangesAsync();
        h.Db.DreamThreads.Add(new EfHatchDreamThread { DreamId = dream.Id, IssueId = draft.Id, Actor = "p", At = Now });
        var story = await h.FileAsync("story", "ordinary", h.InProgress);
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(draft), null, default)).Shaping);
        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).Shaping);

        // And with no flagged row at all, a draft in the from-column has none either.
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks.Where(p => p.ShapesAmbition));
        var plain = await h.FileAsync("ambition", "plain", h.Inbox);
        await h.Db.SaveChangesAsync();
        Assert.Null(Value(await h.Work.GetWork(Key(plain), null, default)).Shaping);
    }

    // ---- The issue that fixes a failing trunk ----

    private static readonly IReadOnlyList<FailingCheckDto> TrunkChecks =
        [new("build", "https://example.com/checks/1"), new("unit tests", null)];

    /// <summary>A bound repository whose trunk is failing, named for <paramref name="fix"/> when given, and a project that sets its trunk-bug model.</summary>
    private static async Task FailTrunkAsync(Harness h, EfHatchIssue? fix)
    {
        await h.BindRepositoryAsync("https://example.com/o/r");
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.AutoHealBugModel = "opus";
        project.AutoHealBugEffort = "xhigh";
        await h.Db.SaveChangesAsync();
        await h.TrunkBuildAsync("main", "abc123", BuildVerdicts.Failed, failing: TrunkChecks, fix: fix);
    }

    [Fact]
    public async Task Work_TheIssueFixingATrunk_CarriesTheOutageAsItsOwn()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "fixes main", h.Todo);
        await FailTrunkAsync(h, task);

        var outage = Assert.Single(Value(await h.Work.GetWork(Key(task), null, default)).TrunkOutages!);

        Assert.Equal("https://example.com/o/r", outage.Remote);
        Assert.Equal("main", outage.Trunk);
        Assert.Equal("abc123", outage.Sha);
        Assert.Equal(TrunkChecks, outage.Failing);
        Assert.Equal(Now.AddHours(-3), outage.Since);
        Assert.Equal(Key(task), outage.FixIssueKey);
        Assert.True(outage.IsThisIssue);
    }

    [Fact]
    public async Task Work_AnOutage_CarriesEveryCheckThatHasFailedSinceItBegan_AndNullWhereNoneWasKept()
    {
        var h = await NewAsync();
        var fixer = await h.FileAsync("task", "fixes main", h.Todo);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.TrunkBuildAsync("main", "abc123", BuildVerdicts.Failed, failing: TrunkChecks, fix: fixer, outageChecks: ["build", "lint", "unit tests"]);
        await h.TrunkBuildAsync("release", "def456", BuildVerdicts.Failed, failing: TrunkChecks);

        var outages = Value(await h.Work.GetWork(Key(fixer), null, default)).TrunkOutages!;

        Assert.Equal(["build", "lint", "unit tests"], outages.Single(o => o.Trunk == "main").OutageChecks);
        Assert.Null(outages.Single(o => o.Trunk == "release").OutageChecks);
    }

    [Fact]
    public async Task Work_AnotherIssue_SeesTheOutageAsNotItsOwn_AndRunsOnItsPlaybook()
    {
        var h = await NewAsync();
        var fixer = await h.FileAsync("task", "fixes main", h.Todo);
        var other = await h.FileAsync("task", "unrelated", h.Todo);
        await FailTrunkAsync(h, fixer);

        var work = Value(await h.Work.GetWork(Key(other), null, default));

        var outage = Assert.Single(work.TrunkOutages!);
        Assert.False(outage.IsThisIssue);
        Assert.Equal(Key(fixer), outage.FixIssueKey);
        Assert.Equal("sonnet", work.Playbook!.Model);
        Assert.Equal("high", work.Playbook.Effort);
    }

    [Fact]
    public async Task Work_AFailingTrunkNoOneFixes_IsNamedWithNoFixIssue()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "unrelated", h.Todo);
        await FailTrunkAsync(h, null);

        var outage = Assert.Single(Value(await h.Work.GetWork(Key(task), null, default)).TrunkOutages!);

        Assert.Null(outage.FixIssueKey);
        Assert.False(outage.IsThisIssue);
    }

    [Fact]
    public async Task Work_WithNoFailingTrunk_CarriesNullOutages()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "quiet", h.Todo);
        await h.BindRepositoryAsync("https://example.com/o/r");
        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).TrunkOutages);

        await h.TrunkBuildAsync("main", "abc123", BuildVerdicts.Passed);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).TrunkOutages);
    }

    [Fact]
    public async Task Work_ATrunkOfARepositoryTheProjectDoesNotBind_IsLeftOut()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "elsewhere", h.Todo);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.TrunkBuildAsync(
            "main", "abc123", BuildVerdicts.Failed, remote: "https://example.com/o/not-bound", failing: TrunkChecks);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).TrunkOutages);
    }

    [Fact]
    public async Task Work_TheFixIssue_RunsOnTheProjectsTrunkBugModelAndEffort()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "fixes main", h.Todo);
        await FailTrunkAsync(h, task);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("opus", work.Playbook!.Model);
        Assert.Equal("xhigh", work.Playbook.Effort);
        Assert.Equal("opus", work.Model);
        Assert.False(work.ModelIsLocal);
        Assert.False(work.ModelFellBack);
    }

    [Fact]
    public async Task Work_TheFixIssuesOwnOverrides_BeatTheProjectsTrunkBugValues()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "fixes main", h.Todo);
        await FailTrunkAsync(h, task);
        await h.OverrideAsync(task, model: "haiku", effort: "low");

        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        Assert.Equal("haiku", playbook.Model);
        Assert.Equal("low", playbook.Effort);

        // Each is independent of the other.
        await h.OverrideAsync(task, model: "haiku");
        playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;
        Assert.Equal("haiku", playbook.Model);
        Assert.Equal("xhigh", playbook.Effort);

        await h.OverrideAsync(task, effort: "low");
        playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;
        Assert.Equal("opus", playbook.Model);
        Assert.Equal("low", playbook.Effort);
    }

    [Fact]
    public async Task Work_TheFixIssue_ReturnsToItsPlaybookOnceTheOutageIsLetGo()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "fixes main", h.Todo);
        await FailTrunkAsync(h, task);
        Assert.Equal("opus", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);

        await TrunkFixes.LetGoAsync(h.Db, [task.Id], TrunkFixReasons.Passed, TrunkFixes.HatchActor, Now, default);
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));
        Assert.Equal("sonnet", work.Playbook!.Model);
        Assert.Equal("high", work.Playbook.Effort);
        // Nothing was written to the issue, so nothing is left to undo.
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == task.Id)).ModelOverride);
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == task.Id)).EffortOverride);
    }

    [Fact]
    public async Task Work_TheFixIssue_ThatPrefersALocalModel_RunsOnTheTrunkBugModelWithNoFallBack()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        var task = await h.FileAsync("task", "fixes main", h.Todo);
        task.LocalModel = LocalModelLevels.Prefer;
        await h.Db.SaveChangesAsync();
        await FailTrunkAsync(h, task);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("opus", work.Playbook!.Model);
        Assert.False(work.ModelIsLocal);
        Assert.False(work.ModelFellBack);
    }

    [Fact]
    public async Task Work_AHop_CarriesTheOutage_ButNoPlaybook()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "planned by its story", h.Todo, parentId: story.Id);
        await h.TickParentPullsAsync(h.Todo);
        await FailTrunkAsync(h, task);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.True(work.Hop);
        Assert.Null(work.Playbook);
        Assert.True(Assert.Single(work.TrunkOutages!).IsThisIssue);
    }

    // ---- An ambition aimed at a question ----

    /// <summary>
    /// An ambition with room, its pass row and a flagged row that differ in their
    /// prompt, an epic, and a story under the epic carrying an open question at
    /// <paramref name="level"/> with options.
    /// </summary>
    private static async Task<(Harness H, EfHatchIssue Ambition, EfHatchIssue Story, EfHatchComment Question, EfHatchPlaybook Flagged)> AskedAsync(
        string level = QuestionLevels.BuildName)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var flagged = Playbook(h.InProgress, h.InProgress, "ambition", "opus");
        flagged.Prompt = "answer the question";
        flagged.AnswersQuestions = true;
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        h.Db.Playbooks.Add(flagged);
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        await h.SetEpicLimitAsync(ambition, 5);
        var epic = await h.FileAsync("epic", "the epic", h.Todo, parentId: ambition.Id);
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: epic.Id);
        var question = await AskAtAsync(h, story, level, RecommendedOption);
        return (h, ambition, story, question, flagged);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task Work_AnAmbitionWithAnOpenQuestionBeneathIt_ReadsAsAnswerWithTheQuestionAndTheFlaggedRow(string level)
    {
        var (h, ambition, story, question, flagged) = await AskedAsync(level);

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));

        Assert.Null(named.Blocked);
        Assert.Equal(WorkKinds.Answer, named.Kind);
        Assert.False(named.Hop);
        Assert.Equal(h.InProgress, named.ToStatus!.Id);
        var answering = named.Answering!;
        Assert.Equal(question.Id, answering.QuestionId);
        Assert.Equal(Key(story), answering.IssueKey);
        Assert.Equal("under it", answering.IssueTitle);
        Assert.Equal("per-node or global?", answering.Body);
        Assert.Equal(level, answering.Level);
        Assert.Equal(question.Author, answering.AskedBy);
        Assert.Equal(question.CreatedAt, answering.AskedAt);
        Assert.Equal("per-node", answering.Options!.Single(o => o.Recommended).Label);
        Assert.Equal(flagged.Id, named.Playbook!.Id);
        Assert.Equal("answer the question", named.Playbook.Prompt);
        Assert.Equal("opus", named.Model);
    }

    [Fact]
    public async Task Queue_NamesTheIssueAndTheQuestion_AndAgreesWithTheDispatch()
    {
        var (h, ambition, story, _, _) = await AskedAsync();

        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(ambition));
        var named = Value(await h.Work.GetWork(Key(ambition), null, default));

        Assert.Equal(WorkKinds.Answer, queue.Kind);
        Assert.Equal($"answers the question on {Key(story)}: per-node or global?", queue.Answering);
        Assert.Equal(named.Kind, queue.Kind);
    }

    [Fact]
    public async Task Work_OnTheDispatchOfAnythingElse_CarriesNoAnswering()
    {
        var (h, _, story, _, _) = await AskedAsync();
        h.Db.Playbooks.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(work.Answering);
        Assert.Null(queue.Answering);
        Assert.NotEqual(WorkKinds.Answer, work.Kind);
    }

    [Fact]
    public async Task Work_OnceAWorkedRowNamesTheQuestion_TheAmbitionReadsAsItsPassAgain()
    {
        var (h, ambition, _, question, _) = await AskedAsync();
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = "answer", StartedAt = Now.AddHours(-2).AddMinutes(-10), EndedAt = Now.AddHours(-2), DurationMs = 600_000, CreatedAt = Now.AddHours(-2),
            IssueType = "ambition", PlaybookFromStatusId = h.InProgress, PlaybookToStatusId = h.InProgress, Outcome = ClaimOutcomes.Worked,
            QuestionId = question.Id,
        });
        await h.Db.SaveChangesAsync();

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));

        Assert.Null(named.Answering);
        Assert.Equal(WorkKinds.Advance, named.Kind);
        Assert.Equal("sonnet", named.Playbook!.Model);
    }

    [Fact]
    public async Task Work_OnABoardWithNoFlaggedRow_ReadsAsThePassEvenWithAQuestionBeneath()
    {
        var (h, ambition, _, _, flagged) = await AskedAsync();
        h.Db.Playbooks.Remove(flagged);
        await h.Db.SaveChangesAsync();

        var named = Value(await h.Work.GetWork(Key(ambition), null, default));

        Assert.Null(named.Answering);
        Assert.Equal(WorkKinds.Advance, named.Kind);
    }

    // ---- What it waits on ----
    //
    // A dependency gates one move: the one into the column an agent writes the
    // code in, which on this board is todo to in progress exactly as it is on a
    // stock one. Everything left of it still moves, an issue already in it
    // finishes, and satisfied means terminal - a blocker in review still
    // blocks, or the second story starts on the first one's unmerged branch.

    // A waits on B, B on its open child B1, B1 on A: every move the board would
    // make waits on another that waits on it. Written straight to the table,
    // because the controller's ring check walks dependency edges only and
    // refuses A <- B1 <- ... never; the parent edge is what closes this one.
    private static async Task<(EfHatchIssue A, EfHatchIssue B, EfHatchIssue B1)> DeadlockedRingAsync(Harness h)
    {
        var a = await h.FileAsync("story", "story a", h.Todo, rank: 1024);
        var b = await h.FileAsync("story", "story b", h.InProgress, rank: 2048);
        var b1 = await h.FileAsync("task", "task b1", h.Todo, parentId: b.Id);
        await h.DependsAsync(a, b);
        await h.DependsAsync(b1, a);
        return (a, b, b1);
    }

    private static void AssertDeadlocked(QueueEntryDto entry)
    {
        Assert.True(entry.Deadlocked);
        Assert.StartsWith("deadlocked - ", entry.Blocked);
        Assert.NotNull(entry.BlockedKind);
    }

    [Fact]
    public async Task Queue_ADeadlockedRing_MarksEveryRowAndKeepsItsKind()
    {
        var h = await NewAsync();
        var (a, b, b1) = await DeadlockedRingAsync(h);
        var bystander = await h.FileAsync("story", "bystander", h.Todo, rank: 4096);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        foreach (var issue in new[] { a, b, b1 }) AssertDeadlocked(queue.Single(e => e.Issue.Key == Key(issue)));
        Assert.Equal(BlockedKinds.Dependency, queue.Single(e => e.Issue.Key == Key(a)).BlockedKind);
        var clear = queue.Single(e => e.Issue.Key == Key(bystander));
        Assert.False(clear.Deadlocked);
        Assert.DoesNotContain("deadlocked", clear.Blocked ?? "");
    }

    [Fact]
    public async Task Queue_ADeadlockedRing_StillMarksTheSubtreeWhenScopedToIt()
    {
        var h = await NewAsync();
        var (a, b, b1) = await DeadlockedRingAsync(h);

        var queue = Value(await h.Work.GetQueue(0, Key(b), default));

        // The subtree is the descendants: neither A nor B itself is in it, yet
        // B1 is still judged by the ring they close.
        Assert.DoesNotContain(queue, e => e.Issue.Key == Key(a) || e.Issue.Key == Key(b));
        AssertDeadlocked(queue.Single(e => e.Issue.Key == Key(b1)));
    }

    [Fact]
    public async Task Queue_ADeadlockedRing_StillMarksItForAKeyThatOwnsNothing()
    {
        var h = await NewAsync();
        h.Actors.Principal = h.Actors.AddPerson("Nathan");
        var (a, b, b1) = await DeadlockedRingAsync(h);

        var queue = Value(await h.Work.GetQueue(0, null, null, null, null, true, default));

        foreach (var issue in new[] { a, b, b1 }) AssertDeadlocked(queue.Single(e => e.Issue.Key == Key(issue)));
    }

    [Fact]
    public async Task Queue_ADeadlockedRing_IsStillMarkedWhereTheCheckoutIsWrong()
    {
        var h = await NewAsync();
        var (a, b, b1) = await DeadlockedRingAsync(h);

        var queue = Value(await h.Work.GetQueue(0, null, ["https://example.com/other.git"], false, ct: default));

        foreach (var issue in new[] { a, b, b1 }) AssertDeadlocked(queue.Single(e => e.Issue.Key == Key(issue)));
    }

    [Fact]
    public async Task Queue_ABrokenRing_MarksNothing()
    {
        var h = await NewAsync();
        var (a, b, b1) = await DeadlockedRingAsync(h);
        await h.AskAsync(b1, "which way?");

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.All(queue, e => Assert.False(e.Deadlocked));
        Assert.DoesNotContain(queue, e => e.Blocked is not null && e.Blocked.StartsWith("deadlocked - "));
        Assert.Contains(queue, e => e.Issue.Key == Key(a));
    }

    [Fact]
    public async Task NextWork_PassesOverAnIssueWaitingOnUnfinishedWork()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review, rank: 1024);
        var second = await h.FileAsync("story", "phase two", h.Todo, rank: 1024);
        await h.DependsAsync(second, first);

        var next = await h.FileAsync("story", "unrelated", h.Todo, rank: 2048);

        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task ADependency_DoesNotHoldUpTheColumnsBeforeImplementation()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Inbox);
        await h.DependsAsync(second, first);

        // The seeded matrix says nothing about inbox to todo, so this test
        // supplies the row - the fold under examination is the dependency's,
        // and a missing playbook would hide it.
        h.Db.Add(Playbook(h.Inbox, h.Todo, "", "sonnet"));
        await h.Db.SaveChangesAsync();

        // Still broken down, still landed in the backlog, still analysed. Only
        // the writing waits.
        Assert.Null(Value(await h.Work.GetWork(Key(second), null, default)).Blocked);
    }

    /// <summary>
    /// What an issue was filed from is provenance and nothing gates on it: B,
    /// filed from an issue that is still open, is dispatched exactly as C,
    /// filed from nothing - the same queue entry, the same next pick, the same
    /// answer to a named take - whether the source is waiting, or being worked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIssueFiledFromAnOpenIssue_IsDispatchedExactlyAsOneFiledFromNothing(bool sourceClaimed)
    {
        var h = await NewAsync();
        var source = await h.FileAsync("story", "the source, still open", h.Review);
        var filed = await h.FileAsync("story", "filed from it", h.Todo, rank: 1024);
        var control = await h.FileAsync("story", "filed from nothing", h.Todo, rank: 2048);
        filed.FiledFromId = source.Id;
        await h.Db.SaveChangesAsync();
        if (sourceClaimed) await h.ClaimAsync(source);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var b = queue.Single(e => e.Issue.Key == Key(filed));
        var c = queue.Single(e => e.Issue.Key == Key(control));

        Assert.Null(b.Blocked);
        Assert.Null(b.BlockedKind);
        Assert.False(b.Deadlocked);
        Assert.Equal(c.Blocked, b.Blocked);
        Assert.Equal(c.BlockedKind, b.BlockedKind);
        Assert.Equal(c.Deadlocked, b.Deadlocked);
        Assert.Equal(c.Kind, b.Kind);
        Assert.Equal(c.Hop, b.Hop);
        Assert.Equal(c.ToStatus?.Id, b.ToStatus?.Id);

        // Not held off, and picked first by its own rank, as it would be with
        // no source at all.
        Assert.Equal(Key(filed), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetWork(Key(filed), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(control), null, default)).Blocked);
    }

    [Fact]
    public async Task ADependency_DoesNotStopWorkThatHasAlreadyStarted()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two, half written", h.InProgress);
        await h.DependsAsync(second, first);

        // The move into review is not a dependency's to refuse: an issue that
        // is already being written finishes rather than stalling half-done.
        Assert.Null(Value(await h.Work.GetWork(Key(second), null, default)).Blocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADependency_IsSatisfiedOnlyByATerminalColumn(bool merged)
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", merged ? h.Done : h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);

        var blocked = Value(await h.Work.GetWork(Key(second), null, default)).Blocked;

        if (merged) Assert.Null(blocked);
        else Assert.Contains($"{Key(first)} is not done", blocked);
    }

    [Fact]
    public async Task ADependencyAnAncestorHolds_ReachesEverythingBelowIt()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);

        var task = await h.FileAsync("task", "a piece of phase two", h.Todo, parentId: second.Id);

        // The task holds no edge of its own, and an epic-level "phase two after
        // phase one" would say nothing at all if it did not reach down.
        var blocked = Value(await h.Work.GetWork(Key(task), null, default)).Blocked;

        Assert.Contains($"{Key(first)} is not done", blocked);
        Assert.Contains($"{Key(second)} above this", blocked);
    }

    [Fact]
    public async Task NextWork_StartsASecondStoryUnderAParentThatIsAwaitingReview()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("epic", "the effort", h.Done, rank: 8192);
        await h.FileAsync("story", "already up for review", h.Review, rank: 1024, parentId: parent.Id);
        var next = await h.FileAsync("story", "independent of it", h.Todo, rank: 1024, parentId: parent.Id);

        // What the sibling rule refused. Two stories under one epic with no
        // edge between them are two independent pieces of work, and the loop
        // says so by taking the second one.
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Work_OnANamedIssueStillRefusesAnUnmetDependency()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);

        // Unlike the ready date, this is a fact about the work rather than
        // housekeeping - somebody who disagrees takes the edge off.
        Assert.Equal(
            $"{Key(first)} is not done, and this cannot be implemented until it is",
            Value(await h.Work.GetWork(Key(second), null, default)).Blocked);
    }

    [Fact]
    public async Task TheSentence_NamesEveryBlockerInKeyOrder()
    {
        var h = await NewAsync();
        var one = await h.FileAsync("story", "phase one", h.Review);
        var two = await h.FileAsync("story", "phase one and a half", h.Todo);
        var three = await h.FileAsync("story", "phase one and three quarters", h.Todo);
        var last = await h.FileAsync("story", "phase two", h.Todo);

        await h.DependsAsync(last, three);
        await h.DependsAsync(last, one);
        await h.DependsAsync(last, two);

        // Key order and not insertion order, so two passes over an unchanged
        // board print the same sentence.
        Assert.Equal(
            $"{Key(one)}, {Key(two)} and {Key(three)} are not done, "
            + "and this cannot be implemented until they are",
            Value(await h.Work.GetWork(Key(last), null, default)).Blocked);
    }

    // ---- Its children are still open ----
    //
    // The mirror of the dependency fold above: that one gates the move in to
    // the implementation column, this one gates the move out of it. A parent
    // standing there is not itself the work while a child is not yet closed -
    // its children are - so it is folded rather than carried into review.

    [Fact]
    public async Task AParentWithAnOpenChild_IsFolded()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "not started", h.Todo, parentId: parent.Id);

        Assert.Equal(
            "its children are the work, and some are still open",
            Value(await h.Work.GetWork(Key(parent), null, default)).Blocked);
    }

    [Fact]
    public async Task AParentWithADeferredChild_IsFolded()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "shelved, not closed", h.Shelved, parentId: parent.Id);

        // A deferred child is not terminal, so it is still open - the same
        // rule a shelved blocker is held to.
        Assert.Equal(
            "its children are the work, and some are still open",
            Value(await h.Work.GetWork(Key(parent), null, default)).Blocked);
    }

    [Fact]
    public async Task AParentWhoseChildrenAreAllTerminal_IsClear()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "shipped", h.Done, parentId: parent.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(parent), null, default)).Blocked);
    }

    [Fact]
    public async Task AChildlessIssue_IsUnaffected()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing under it", h.InProgress);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task AParentWithOpenChildren_IsUnaffectedLeftOfImplementation()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "still being broken down", h.Todo);
        await h.FileAsync("task", "not started", h.Todo, parentId: parent.Id);

        // Nothing else changes: still broken down, still lands in the
        // backlog, still analysed. Only the move out of implementation folds.
        Assert.Null(Value(await h.Work.GetWork(Key(parent), null, default)).Blocked);
    }

    // ---- An epic waits for its own children (HA-125) ----
    //
    // An epic's own version of the rule above: it ignores a deferred child
    // entirely rather than counting it open, and it reaches the epic
    // wherever it stands in the WIP section rather than only the
    // implementation column - see FamilyGate.EpicFold and its guard in
    // Blocked.

    [Fact]
    public async Task AnEpicWhoseChildrenAreAllTerminal_IsClear()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "shipped one", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped two", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped three", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped four", h.Done, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithTerminalAndDeferredChildren_IsClear()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "shipped one", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped two", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped three", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shelved", h.Shelved, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithOnlyADeferredChild_IsClear()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("task", "shelved, not closed", h.Shelved, parentId: epic.Id);

        // Unlike AParentWithADeferredChild_IsFolded's story, a deferred child
        // does not count against an epic at all - shelving is the operator's
        // call, not a gap the epic is held for.
        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithOneOpenChild_NamesTheCount()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);
        await h.FileAsync("story", "shipped one", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped two", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped three", h.Done, parentId: epic.Id);

        Assert.Equal(
            "1 of its 4 children is not done - an epic is verified once its stories are",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithTwoOpenChildren_NamesTheCount()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "not started one", h.Todo, parentId: epic.Id);
        await h.FileAsync("story", "not started two", h.Todo, parentId: epic.Id);
        await h.FileAsync("story", "shipped one", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped two", h.Done, parentId: epic.Id);

        Assert.Equal(
            "2 of its 4 children are not done - an epic is verified once its stories are",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);

        var row = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));
        Assert.Equal("2 of its 4 children are not done - an epic is verified once its stories are", row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Fact]
    public async Task AnEpicWithADeferredAndAnOpenChild_DoesNotCountTheDeferredOne()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "shelved", h.Shelved, parentId: epic.Id);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);
        await h.FileAsync("story", "shipped one", h.Done, parentId: epic.Id);
        await h.FileAsync("story", "shipped two", h.Done, parentId: epic.Id);

        Assert.Equal(
            "1 of its 3 children is not done - an epic is verified once its stories are",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithOneOpenChildOnly_ReadsItsOnlyChild()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);

        Assert.Equal(
            "its only child is not done - an epic is verified once its stories are",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithNoChildren_IsFolded()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "nothing under it yet", h.InProgress);

        Assert.Equal(
            "nothing is filed under it - an epic runs its stories, and it has none",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AReflectionWithNoChildren_IsFoldedTheSameWayAnEpicIs()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var reflection = await h.FileAsync("reflection", "nothing under it yet", h.InProgress);

        Assert.Equal(
            "nothing is filed under it - an epic runs its stories, and it has none",
            Value(await h.Work.GetWork(Key(reflection), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithAnOpenGrandchild_IsUnaffected()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var story = await h.FileAsync("story", "shipped", h.Done, parentId: epic.Id);
        await h.FileAsync("task", "still open", h.Todo, parentId: story.Id);

        // Direct children only - a grandchild left open is the story's own
        // business, not this fold's.
        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AParentWithADeferredChild_IsStillFoldedWhenItIsAStory()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "shelved, not closed", h.Shelved, parentId: parent.Id);

        // The regression this guard has to hold: the epic's own rule does not
        // also exempt a story - AParentWithADeferredChild_IsFolded's sentence,
        // unchanged.
        Assert.Equal(
            "its children are the work, and some are still open",
            Value(await h.Work.GetWork(Key(parent), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithAnOpenChild_IsUnaffectedWhenTheColumnIsNotFlaggedWip()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);

        // Guarded to from.IsWip - an un-flagged board leaves an epic with an
        // open child dispatched exactly as before this fold existed.
        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicInTodoWithAnOpenChild_IsNotHeldByThisFold()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "still being broken down", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicInReviewWithAnOpenChild_IsFoldedByTheReviewRuleNotThisOne()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Review);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);

        // The fold applies only to the move to the next column: an epic
        // sitting in review, on the move to itself, is folded by ReviewWork's
        // own rule - the !conflicts guard keeps this fold off that move
        // entirely.
        Assert.Equal(
            "no runner has checked its branch against the trunk yet",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task AnEpicWithAnUnansweredQuestionAndAnOpenChild_IsFoldedByTheQuestionFirst()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);
        await h.AskAsync(epic, "which way?");

        Assert.Contains("unanswered question", Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task GetNextWork_PassesOverAHeldEpicToTheNextClearRow()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var child = await h.FileAsync("task", "not started", h.Todo, parentId: epic.Id);

        Assert.Equal(Key(child), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- Which checkout a runner declares ----
    //
    // Opt-in, not a default: a request carrying none of remote, standing or
    // clones is undeclared and folds nothing at all, which is what keeps an
    // older CLI and the issue page working unchanged after this landed. Once a
    // caller does declare, the fold sits beside the dependency gate and shares
    // its restriction to the column an agent writes code in - a wrong checkout
    // is a fact about the work, so it refuses a named dispatch exactly as a
    // pass would, whoever is asking and whatever they already hold.

    [Theory]
    [InlineData("https://example.com/o/r.git")]
    [InlineData("git@example.com:o/r.git")]
    [InlineData("example.com/o/r/")]
    public async Task Work_MatchesAnySpellingOfADeclaredRemote(string spelling)
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "on the bound remote", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), remote: [spelling], ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_FoldsARunnerWithNoneOfTheProjectsRemotes()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "bound elsewhere", h.Todo);

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Value(await h.Work.GetWork(
                Key(issue), remote: ["https://example.com/other.git"], standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_NamesEveryBoundRemoteWhenNoneMatch()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/one");
        await h.BindRepositoryAsync("https://example.com/o/two");
        var issue = await h.FileAsync("story", "bound to two, has neither", h.Todo);

        Assert.Equal(
            "bound to https://example.com/o/one and https://example.com/o/two, and this runner has no checkout of it",
            Value(await h.Work.GetWork(Key(issue), standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_ARunnerThatWillCloneIsNotFoldedByAMissingCheckout()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "bound elsewhere", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), clones: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_UndeclaredFoldsNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "bound elsewhere", h.Todo);

        // Every pre-existing test in this file already proves this by
        // construction - this one names it.
        Assert.Null(Value(await h.Work.GetWork(Key(issue), ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_AnUnboundProjectIsWorkableFromAStandingCheckout()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing bound yet", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_AnUnboundProjectIsFoldedWithoutAStandingCheckout()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing bound yet", h.Todo);

        Assert.Equal(
            $"{Key(issue)} is bound to no repository - bind one on the Projects page, or run the loop inside a checkout",
            Value(await h.Work.GetWork(Key(issue), standing: false, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_NamesEachRepositorysMatchedRemoteAndThePrimary()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/one");
        await h.BindRepositoryAsync("https://example.com/o/two");
        await h.BindRepositoryAsync("https://example.com/o/three");
        var issue = await h.FileAsync("story", "three remotes", h.Todo);

        var work = Value(await h.Work.GetWork(
            Key(issue), remote: ["https://example.com/o/one.git", "https://example.com/o/two.git"], ct: default));

        // The primary matching is enough - the dispatch is not folded - and
        // every entry names which of the caller's own spellings matched it, in
        // the project's own order.
        Assert.Null(work.Blocked);
        Assert.Equal(3, work.Repositories.Count);
        Assert.True(work.Repositories[0].Primary);
        Assert.False(work.Repositories[1].Primary);
        Assert.False(work.Repositories[2].Primary);
        Assert.Equal("https://example.com/o/one.git", work.Repositories[0].MatchedRemote);
        Assert.Equal("https://example.com/o/two.git", work.Repositories[1].MatchedRemote);
        Assert.Null(work.Repositories[2].MatchedRemote);
    }

    [Fact]
    public async Task Work_FoldsARunnerHoldingOnlyANonPrimaryRepository()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/one");
        await h.BindRepositoryAsync("https://example.com/o/two");
        var issue = await h.FileAsync("story", "the primary is elsewhere", h.Todo);

        // Every session spawns in the primary's checkout, so holding a later
        // repository is no better than holding none.
        Assert.Equal(
            "its primary repository is https://example.com/o/one, and this runner has no checkout of it",
            Value(await h.Work.GetWork(Key(issue), remote: ["https://example.com/o/two.git"], ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_TheRepositoryFoldAppliesBeforeImplementation()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "still being broken down", h.Inbox);
        h.Db.Add(Playbook(h.Inbox, h.Todo, "", "sonnet"));
        await h.Db.SaveChangesAsync();

        // Every session runs in the primary's checkout, whatever the move, so
        // the fold is not confined to the column the code is written in.
        const string sentence = "bound to https://example.com/o/r, and this runner has no checkout of it";
        Assert.Equal(
            sentence,
            Value(await h.Work.GetWork(
                Key(issue), remote: ["https://example.com/other.git"], standing: true, ct: default)).Blocked);
        Assert.Equal(
            sentence,
            Only(await h.Work.GetQueue(0, null, standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Work_AHopOutsideImplementationIsNotFoldedByARepository()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);

        // A hop runs no session, so it needs no checkout - unless it lands in
        // implementation, which Hop_IsFoldedByARepositoryTheRunnerLacks pins.
        var entry = Only(await h.Work.GetQueue(0, null, standing: true, ct: default));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Work_ARunnersOwnClaimDoesNotWaiveAMismatchedRepository()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "claimed by the caller itself", h.Todo);
        var token = await h.ClaimAsync(issue);

        // Unlike a claim, which the holder's own token waives, a wrong
        // checkout is a fact about the work - it refuses whoever asks,
        // including the one runner already holding this issue.
        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Value(await h.Work.GetWork(
                Key(issue), heldToken: token, remote: ["https://example.com/other.git"], standing: true,
                ct: default)).Blocked);
    }

    // ---- Brief limit, the fold ----
    //
    // A playbook row can cap how long a leaf's description may be before a
    // session is spawned on it (EfHatchPlaybook.BriefLimit) - past that, the
    // move is folded naming both lengths, rather than spawning a session on a
    // brief nobody has broken down yet. See HA-359.

    [Fact]
    public async Task Work_ALeafsOverLongBriefIsFoldedBeforeASessionIsSpawned()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "too long to spawn on", h.Todo);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        var sentence = $"its brief is {1001.ToString("N0", CultureInfo.InvariantCulture)} characters, " +
                        $"and this move is spawned on at most {1000.ToString("N0", CultureInfo.InvariantCulture)} - cut it into tasks first";
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(sentence, row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task Work_ABriefLimitDoesNotFoldAnIssueWithChildren()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "already broken down", h.Todo);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.FileAsync("task", "a task under it", h.Todo, parentId: issue.Id);

        // Its children are the brief, not its own description, so a length
        // nobody will read in one sitting is not this issue's to be folded on.
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Work_ARowWithNoBriefLimitFoldsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "however long", h.Todo);
        issue.Description = new string('x', 100_000);
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Work_ABriefAtTheLimitIsNotFolded_OneOverIs()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var atLimit = await h.FileAsync("story", "exactly at the limit", h.Todo);
        atLimit.Description = new string('x', 1000);
        var overLimit = await h.FileAsync("story", "one over the limit", h.Todo);
        overLimit.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(atLimit), null, default)).Blocked);
        Assert.Equal(
            $"its brief is {1001.ToString("N0", CultureInfo.InvariantCulture)} characters, " +
            $"and this move is spawned on at most {1000.ToString("N0", CultureInfo.InvariantCulture)} - cut it into tasks first",
            Value(await h.Work.GetWork(Key(overLimit), null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_AnExpressIssueOverTheBriefLimitStillHops()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "carried across anyway", h.Todo);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Queue_AHopRowStillCarriesAModel()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "carried across, still sized", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal("sonnet", entry.Model);
    }

    [Fact]
    public async Task Queue_AHopRowStillCarriesTheDeniedTools()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000, deniedTools: ["WebFetch"]));
        var issue = await h.FileAsync("story", "carried across, still denied", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(new[] { "WebFetch" }, entry.DeniedTools);
    }

    [Fact]
    public async Task Queue_APulledChildOverTheBriefLimitStillHops()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "sonnet", briefLimit: 1000));
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        child.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    // ---- Parent pulls out of the column that feeds implementation (AR-52) ----
    //
    // That column's playbook is the analysis that cuts a story into tasks and
    // plans a task, so a pull carries only what was already planned: a task
    // under a story, not a story under an epic, and not a child too long to
    // stay in the implementation column once it got there.

    [Fact]
    public async Task ParentPull_OutOfTheFeederColumn_CarriesATaskUnderARunningStory()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "planned by its story", h.Todo, parentId: story.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);

        var moved = Value(await h.Work.HopWork(Key(task), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task ParentPull_OutOfTheFeederColumn_DoesNotCarryAStoryUnderARunningEpic()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "opus"));
        await h.TickParentPullsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var story = await h.FileAsync("story", "not yet cut into tasks", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
        Assert.Equal("opus", Value(await h.Work.GetWork(Key(story), null, default)).Playbook!.Model);

        var result = await h.Work.HopWork(Key(story), null, null, null, default);
        Assert.NotEqual(StatusCodes.Status200OK, (result.Result as ObjectResult)?.StatusCode ?? StatusCodes.Status200OK);
        Assert.Equal(h.Todo, (await h.Db.Issues.FirstAsync(i => i.Id == story.Id)).StatusId);
    }

    // A changelog task the board filed itself has its brief written, so the
    // analysis the feeder column runs has nothing to add to it.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParentPull_OutOfTheFeederColumn_CarriesARecordedChangelogTaskUnderAClosedEpic(bool overTheLimit)
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "task", "sonnet", briefLimit: 1000));
        var epic = await h.FileAsync("epic", "the epic", h.Done);
        var task = await h.FileAsync("task", "Record the epic in the changelog", h.Todo, parentId: epic.Id);
        if (overTheLimit) task.Description = new string('x', 1001);
        h.Db.ChangelogTasks.Add(new EfHatchChangelogTask
        {
            IssueId = task.Id, SourceIssueId = epic.Id, Canonical = "host/owner/repo", CreatedAt = DateTimeOffset.UtcNow,
        });
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);

        var moved = Value(await h.Work.HopWork(Key(task), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task ParentPull_OutOfTheFeederColumn_DoesNotCarryAnUnrecordedTaskUnderAClosedEpic()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Done);
        var task = await h.FileAsync("task", "Record the epic in the changelog", h.Todo, parentId: epic.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
    }

    [Fact]
    public async Task ParentPull_ForARecordedChangelogTask_NeedsTheFeederColumnTicked()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Done);
        var task = await h.FileAsync("task", "Record the epic in the changelog", h.Todo, parentId: epic.Id);
        h.Db.ChangelogTasks.Add(new EfHatchChangelogTask
        {
            IssueId = task.Id, SourceIssueId = epic.Id, Canonical = "host/owner/repo", CreatedAt = DateTimeOffset.UtcNow,
        });
        await h.Db.SaveChangesAsync();

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
    }

    [Fact]
    public async Task ParentPull_OutOfBacklog_StillCarriesAStoryUnderARunningEpic_AndATaskOverTheLimit()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "task", "sonnet", briefLimit: 1000));
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var story = await h.FileAsync("story", "pulled off the backlog as ever", h.Inbox, parentId: epic.Id);
        var parentStory = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "long", h.Inbox, parentId: parentStory.Id);
        task.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Inbox);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        foreach (var key in new[] { Key(story), Key(task) })
        {
            var entry = queue.Single(e => e.Issue.Key == key);
            Assert.Null(entry.Blocked);
            Assert.True(entry.Hop);
            Assert.Equal(HopKinds.Parent, entry.HopKind);
        }
    }

    [Fact]
    public async Task ParentPull_OutOfTheFeederColumn_DoesNotCarryATaskOverTheImplementationColumnsBriefLimit()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "opus"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "task", "sonnet", briefLimit: 1000));
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var task = await h.FileAsync("task", "too long to stay in progress", h.Todo, parentId: story.Id);
        task.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
    }

    [Fact]
    public async Task ParentPull_OutOfTheFeederColumn_StillFoldsOnAnUnmetDependency()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var t1 = await h.FileAsync("task", "first", h.Todo, parentId: story.Id);
        var t2 = await h.FileAsync("task", "second, after the first", h.Todo, parentId: story.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.DependsAsync(t2, t1);

        var second = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(t2));

        Assert.Equal(BlockedKinds.Dependency, second.BlockedKind);
        Assert.False(second.Hop);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task ParentPull_OutOfTheFeederColumn_StillFoldsOnASiblingHoldingTheSharedBranch(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Equal(SharedBranchHold(first), entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    // ---- WorkDto.NextBriefLimit ----
    //
    // The matched row's BriefLimit out of (destination column -> the column
    // after it), for the issue's type, carried so the client knows at least
    // what the *next* session will be spawned under - not this one's, and
    // never the queue's - see HA-1204.

    [Fact]
    public async Task Work_NextBriefLimit_IsTheRowCoveringTheColumnAfterTheDestination()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 8000));
        var issue = await h.FileAsync("story", "a story in todo", h.Todo);

        Assert.Equal(8000, Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task NextWork_NextBriefLimit_IsTheRowCoveringTheColumnAfterTheDestination()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 8000));
        await h.FileAsync("story", "a story in todo", h.Todo);

        Assert.Equal(8000, Value(await h.Work.GetNextWork(0, null, null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullWithNoPlaybookOutOfTheDestination()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        var issue = await h.FileAsync("story", "a story in todo", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullWhenTheRowBeyondDoesNotCoverTheType()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "task", "sonnet", briefLimit: 8000));
        var issue = await h.FileAsync("story", "a story in todo", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullWhenTheRowBeyondHasNoLimit()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet"));
        var issue = await h.FileAsync("story", "a story in todo", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullForAnIssueWithChildren()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 8000));
        var issue = await h.FileAsync("story", "already broken down", h.Todo);
        await h.FileAsync("task", "a task under it", h.Todo, parentId: issue.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullWhenNothingBeyondTheDestinationHasAPlaybook()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet"));
        var issue = await h.FileAsync("story", "already in progress", h.InProgress);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    [Fact]
    public async Task Work_NextBriefLimit_IsNullOnAHoppedDispatch()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 8000));
        var issue = await h.FileAsync("story", "carried across anyway", h.Todo);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).NextBriefLimit);
    }

    // ---- Brief limit, the send-back hop ----
    //
    // The same fold, carried one step further: a childless issue over its
    // playbook's BriefLimit does not merely sit where it is - the loop writes
    // it back to the column that feeds the implementation column, with no
    // session. See HA-394.

    [Fact]
    public async Task Hop_AnOverLongChildlessIssueInImplementation_SendsBackToTheFeederColumn()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var already = await h.FileAsync("story", "already in the feeder column", h.Todo, rank: 1024);
        var issue = await h.FileAsync("story", "too long to spawn on", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Todo, moved.StatusId);
        Assert.Equal(h.Todo, row.StatusId);
        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task Hop_WritesOneStatusChangedEventNamingTheCallerAndCarryingSendBack()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "too long to spawn on", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("sendback").GetBoolean());
        Assert.Equal(1001, payload.GetProperty("length").GetInt32());
        Assert.Equal(1000, payload.GetProperty("limit").GetInt32());
        AssertColumns(e, h.InProgress, h.Todo);
    }

    [Fact]
    public async Task Hop_ABriefOverTheLimit_WithAChild_IsNotASendBackHop()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "too long, but already broken down", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        // Terminal, so this is not also folded by "its children are the work,
        // and some are still open" above the send-back check - the point here
        // is specifically that a childless issue is the only one a send-back
        // hop ever carries.
        await h.FileAsync("task", "a child, already done", h.Done, parentId: issue.Id);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    [Fact]
    public async Task Hop_ABriefOverTheLimit_StandingInTheFeederColumn_IsNotASendBackHop()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "too long, standing in the feeder column itself", h.Todo);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        var sentence = $"its brief is {1001.ToString("N0", CultureInfo.InvariantCulture)} characters, " +
                        $"and this move is spawned on at most {1000.ToString("N0", CultureInfo.InvariantCulture)} - cut it into tasks first";
        Assert.Equal(sentence, work.Blocked);
        Assert.False(work.Hop);
    }

    // ---- Send-back streak, bounded by StallResumeLimit ----
    //
    // A round trip writes two events: the send-back itself (sendback: true),
    // and - further back - the ordinary advance that put the issue back in
    // the implementation column (no sendback flag). See HA-397.

    private static async Task RoundTripsAsync(Harness h, EfHatchIssue issue, DateTimeOffset at, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged,
                new { from = "todo", to = "in progress" }, at.AddMinutes(i * 2));
            await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged,
                new { from = "in progress", to = "todo", sendback = true, length = 1001, limit = 1000 }, at.AddMinutes(i * 2 + 1));
        }
    }

    [Fact]
    public async Task Hop_UnderTheSendBackStreakLimit_IsStillSentBack()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "bounced twice already, still under the limit", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await RoundTripsAsync(h, issue, Now, 2);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        Assert.Equal(h.Todo, moved.StatusId);
    }

    [Fact]
    public async Task Work_AtTheSendBackStreakLimit_IsFolded_NotSentBackAgain()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "bounced three times already, at the limit", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await RoundTripsAsync(h, issue, Now, 3);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(
            "sent back 3 times in a row, at this board's limit of 3 - held for a person now, not sent back again",
            work.Blocked);
        Assert.False(work.Hop);
        Assert.Null(work.SentBack);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(work.Blocked, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);

        var before =(await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events.Count;
        var result = await h.Work.HopWork(Key(issue), null, null, null, default);
        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(before, (await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events.Count);
    }

    [Fact]
    public async Task Hop_ASendBackStreakBrokenByAnOrdinaryMove_DoesNotCountTheRoundTripsBeforeIt()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "two round trips, then a real advance, then back", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();
        await RoundTripsAsync(h, issue, Now, 2);
        await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "in progress", to = "review" }, Now.AddMinutes(10));
        await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "review", to = "in progress" }, Now.AddMinutes(11));

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        Assert.Equal(h.Todo, moved.StatusId);
    }

    /// <summary>
    /// The send-back reads ask for <c>status_changed</c> events only (HA-2801),
    /// and answer what the fold gives over the whole trail: comments, claims
    /// and releases between the round trips neither count nor break the streak.
    /// </summary>
    [Fact]
    public async Task SendBackStreak_WithOtherKindsBetweenTheStatusChanges_CountsAsTheWholeTrailDoes()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "bounced twice, with a session and a comment between", h.InProgress);
        var other = await h.FileAsync("story", "another trail, never sent back", h.InProgress);

        await RoundTripsAsync(h, issue, Now, 1);
        await h.LogEventAsync(issue, EfHatchIssueEvent.ClaimTaken, new { runner = "r" }, Now.AddMinutes(3));
        await h.LogEventAsync(issue, EfHatchIssueEvent.Commented, new { }, Now.AddMinutes(4));
        await h.LogEventAsync(issue, EfHatchIssueEvent.ClaimReleased, new { outcome = "dropped", runner = "r" }, Now.AddMinutes(5));
        await RoundTripsAsync(h, issue, Now.AddMinutes(10), 1);
        await h.LogEventAsync(issue, EfHatchIssueEvent.Commented, new { }, Now.AddMinutes(20));
        await h.LogEventAsync(other, EfHatchIssueEvent.Commented, new { }, Now.AddMinutes(21));

        var whole = (await h.Db.IssueEvents.Where(e => e.IssueId == issue.Id)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id).ToListAsync())
            .Select(e => (e.Kind, e.Payload));
        var expected = SendBackStreak.Count(whole, "in progress");
        Assert.Equal(2, expected);

        Assert.Equal(expected, await SendBackStreak.ForIssueAsync(h.Db, issue.Id, "in progress", 3, default));

        var counts = await SendBackStreak.CountsAsync(h.Db, [issue.Id, other.Id], "in progress", 3, default);
        Assert.Equal(expected, counts[issue.Id]);
        Assert.False(counts.ContainsKey(other.Id));
    }

    /// <summary>A streak longer than the limit plus one reads as the limit plus one: the reads stop there.</summary>
    [Fact]
    public async Task SendBackStreak_PastTheLimit_ReadsAsOnePastIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "bounced far more often than the limit", h.InProgress);
        await RoundTripsAsync(h, issue, Now, 6);

        Assert.Equal(3, await SendBackStreak.ForIssueAsync(h.Db, issue.Id, "in progress", 2, default));
        Assert.Equal(3, (await SendBackStreak.CountsAsync(h.Db, [issue.Id], "in progress", 2, default))[issue.Id]);
    }

    // ---- Refusals ----

    /// <summary>
    /// Nothing is ever dispatched into a terminal column. An issue in review is
    /// dispatched to review itself - there is something to do there, and only
    /// the operator moves it on - so the sentence saying so is unreachable from
    /// that column and stays for any other whose next column is terminal.
    /// </summary>
    [Fact]
    public async Task Work_NeverEntersATerminalColumn_AnIssueInReviewIsDispatchedToReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "ready for a verdict", h.Review);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("review", work.ToStatus!.Name);
        Assert.Equal(work.FromStatus.Id, work.ToStatus.Id);
        Assert.Equal(WorkKinds.Conflicts, work.Kind);
        Assert.DoesNotContain("only the operator", work.Blocked);
        Assert.True(work.InReview);
    }

    [Fact]
    public async Task Work_InReview_IsFalseForAnIssueInAnEarlierColumn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "not there yet", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.False(work.InReview);
    }

    // ---- HA-1036: AsksReleaseNote ----

    [Fact]
    public async Task AsksReleaseNote_IsTrueForAParentlessLeafMovingFromImplementationIntoReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "a leaf, no parent", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal("review", work.ToStatus!.Name);
        Assert.True(work.AsksReleaseNote);
    }

    [Fact]
    public async Task AsksReleaseNote_IsFalseForAScreening_ButTrueForABrainstorm()
    {
        var h = await NewAsync();
        var screening = await h.FileAsync("screening", "a look, no parent", h.InProgress);
        var brainstorm = await h.FileAsync("brainstorm", "an idea, no parent", h.InProgress);

        var looked = Value(await h.Work.GetWork(Key(screening), null, default));
        var idea = Value(await h.Work.GetWork(Key(brainstorm), null, default));

        Assert.Equal(WorkKinds.Advance, looked.Kind);
        Assert.False(looked.AsksReleaseNote);
        Assert.Equal(WorkKinds.Advance, idea.Kind);
        Assert.True(idea.AsksReleaseNote);
    }

    [Fact]
    public async Task AsksReleaseNote_IsTrueForAParentlessEpicsCloseout()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("epic", "an epic, no open children", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal("review", work.ToStatus!.Name);
        Assert.True(work.AsksReleaseNote);
    }

    [Fact]
    public async Task AsksReleaseNote_IsFalseForAChild()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the parent", h.InProgress);
        var issue = await h.FileAsync("task", "a child, otherwise ready to advance", h.InProgress, parentId: parent.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal("review", work.ToStatus!.Name);
        Assert.False(work.AsksReleaseNote);
    }

    [Fact]
    public async Task AsksReleaseNote_IsFalseForAMoveIntoAnyOtherColumn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "not yet in implementation", h.Todo);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("in progress", work.ToStatus!.Name);
        Assert.False(work.AsksReleaseNote);
    }

    [Fact]
    public async Task AsksReleaseNote_IsFalseForAConflictsDispatch()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "ready for a verdict", h.Review);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(WorkKinds.Conflicts, work.Kind);
        Assert.False(work.AsksReleaseNote);
    }

    // ---- Serving: the capabilities an epic's verification judges ----

    private static async Task<EfHatchCapability> ServeAsync(Harness h, EfHatchIssue epic, string statement, string? name = null)
    {
        var capability = new EfHatchCapability
        {
            ProjectId = h.ProjectId, IssueId = null, Position = null, Name = name, Statement = statement, HowToTell = "run " + statement,
            CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Capabilities.Add(capability);
        await h.Db.SaveChangesAsync();
        h.Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capability.Id, IssueId = epic.Id, Actor = "operator", At = Now });
        await h.Db.SaveChangesAsync();
        return capability;
    }

    [Fact]
    public async Task Serving_ListsEachCapabilityAnEpicServes_WhenItsFinishedStoriesMoveItIntoReview()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "finished", h.Done, parentId: epic.Id);
        var second = await ServeAsync(h, epic, "second thing holds", name: "Second");
        var first = await ServeAsync(h, epic, "first thing holds");
        h.Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
        {
            CapabilityId = second.Id, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "x", Sha = "abc1234", Author = "operator", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(epic), null, default));

        Assert.Equal("review", work.ToStatus!.Name);
        Assert.NotNull(work.Serving);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), work.Serving.Select(c => c.Id));
        var named = work.Serving.Single(c => c.Id == second.Id);
        Assert.Equal(("Second", "second thing holds", "run second thing holds", "holds"), (named.ShortName, named.Statement, named.HowToTell, named.State));
        Assert.Equal("not_checked", work.Serving.Single(c => c.Id == first.Id).State);
    }

    [Fact]
    public async Task Serving_IsNull_ForAnEpicThatServesNothing()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("story", "finished", h.Done, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Serving);
    }

    [Fact]
    public async Task Serving_IsNull_ForAStory()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "finished", h.Done, parentId: story.Id);
        await ServeAsync(h, story, "never listed");

        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).Serving);
    }

    // ---- HA-2366: ReleaseNoteFor ----

    private static async Task<(EfHatchIssue Source, EfHatchIssue Task)> RecordChangelogTaskAsync(
        Harness h, string? note, bool recorded = true)
    {
        var source = await h.FileAsync("epic", "what shipped", h.Todo);
        source.ReleaseNote = note;
        var task = await h.FileAsync("task", "bring the changelog current", h.InProgress);
        if (recorded)
            h.Db.ChangelogTasks.Add(new EfHatchChangelogTask
            {
                IssueId = task.Id, SourceIssueId = source.Id, Canonical = "host/owner/repo", CreatedAt = DateTimeOffset.UtcNow,
            });
        await h.Db.SaveChangesAsync();
        return (source, task);
    }

    [Fact]
    public async Task ReleaseNoteFor_NamesTheDeliveredIssue_WhenARecordedTasksSourceHasNoNote()
    {
        var h = await NewAsync();
        var (source, task) = await RecordChangelogTaskAsync(h, note: null);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(Key(source), work.ReleaseNoteFor);
    }

    [Theory]
    [InlineData("It shipped.")]
    [InlineData("   ")]
    public async Task ReleaseNoteFor_IsNullWhereTheNoteExists_AndNamedWhereItIsOnlyWhitespace(string note)
    {
        var h = await NewAsync();
        var (source, task) = await RecordChangelogTaskAsync(h, note);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(string.IsNullOrWhiteSpace(note) ? Key(source) : null, work.ReleaseNoteFor);
    }

    [Fact]
    public async Task ReleaseNoteFor_IsNullForATaskTheBoardDidNotRecord()
    {
        var h = await NewAsync();
        var (_, task) = await RecordChangelogTaskAsync(h, note: null, recorded: false);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Null(work.ReleaseNoteFor);
    }

    [Fact]
    public async Task ReleaseNoteFor_IsNullForTheDeliveredIssueItself()
    {
        var h = await NewAsync();
        var (source, _) = await RecordChangelogTaskAsync(h, note: null);

        var work = Value(await h.Work.GetWork(Key(source), null, default));

        Assert.Null(work.ReleaseNoteFor);
    }

    // ---- HA-2198/HA-2199: OffersNoCode ----

    [Fact]
    public async Task OffersNoCode_IsFalseForADispatchLeftOfReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "not yet in implementation", h.Todo);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("in progress", work.ToStatus!.Name);
        Assert.False(work.OffersNoCode);
    }

    [Fact]
    public async Task OffersNoCode_IsTrueForADispatchIntoReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "a leaf, no parent", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("review", work.ToStatus!.Name);
        Assert.True(work.OffersNoCode);
    }

    [Fact]
    public async Task Work_StillRefusesTheTerminalNextColumnForAnyOtherColumn()
    {
        // Two terminal columns, so the column before the second one is not the
        // review column and its next column is terminal - which is the sentence
        // the rest of the board keeps.
        var h = await NewAsync();
        var shipped = new EfHatchStatus { Name = "shipped", SortOrder = 50, IsTerminal = true };
        var between = new EfHatchStatus { Name = "between", SortOrder = 45 };
        h.Db.AddRange(shipped, between);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "waiting", between.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("shipped", work.ToStatus!.Name);
        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal("the next column is \"shipped\", and only the operator moves work there", work.Blocked);
    }

    [Fact]
    public async Task Work_RefusesTheProtectedNextColumn()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 50, IsProtected = true };
        var between = new EfHatchStatus { Name = "between", SortOrder = 45 };
        h.Db.AddRange(approved, between);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "waiting", between.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("approved", work.ToStatus!.Name);
        Assert.Equal("the next column is \"approved\", and only its approvers move work there", work.Blocked);
    }

    /// <summary>
    /// On a board with no terminal column the review column is the rightmost
    /// one and is where work ends: it is not dispatched to itself, and there is
    /// still nowhere for it to go.
    /// </summary>
    [Fact]
    public async Task Work_DoesNotDispatchReviewToItselfWhenNoTerminalColumnStandsAfterIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "at the end of the board", h.Review);
        h.Db.Statuses.Remove(await h.Db.Statuses.SingleAsync(s => s.Id == h.Done));
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Null(work.ToStatus);
        Assert.Contains("nowhere for this to go", work.Blocked);
        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.DoesNotContain(Key(issue), Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Work_RefusesWhenThereIsNoPlaybookForTheTransition()
    {
        var h = await NewAsync();
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "specified, undispatchable", h.Todo);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Contains("no playbook covers", work.Blocked);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Work_OnANamedIssueAnswersEvenWhenItIsBlocked()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "shipped", h.Done);

        // A person who asked for this key is owed the sentence saying why it
        // cannot move, not a 404.
        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(Key(issue), work.Issue.Key);
        Assert.Null(work.ToStatus);
        Assert.NotNull(work.Blocked);
    }

    [Fact]
    public async Task Work_RefusesAnIssueHoldingAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "asked and waiting", h.Todo);
        await h.AskAsync(issue, "per-node or global?");

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        // Not a missing playbook and not a terminal column: this one is waiting
        // on a person, and dispatching at it would produce a second session
        // asking the same thing or guessing at the answer.
        Assert.Contains("unanswered question", work.Blocked);
        Assert.NotNull(work.Playbook);
    }

    [Fact]
    public async Task Work_IsNotFoldedOnTheQuestionOfAnOverturnedLookBack_ForTheReworkItFiled()
    {
        var h = await NewAsync();
        (await h.Db.Statuses.FindAsync(h.Todo))!.AgentFiles = true;
        var story = await h.FileAsync("story", "shipped", h.Done);
        // FileAsync numbers issues itself, so the project's next number is told where they stopped.
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).NextIssueNumber = 1000;
        var question = await h.AskAsync(story, "per-node or global?");
        question.Level = QuestionLevels.MergeName;
        await h.Db.SaveChangesAsync();

        var overturn = Assert.IsType<QuestionOverturnDto>(
            Assert.IsType<OkObjectResult>((await h.Overturn.Overturn(Key(story), question.Id, new QuestionOverturnRequest("global"), default)).Result).Value);

        // The rework stands under the story, in the agents' column, with its
        // question answered - nothing left to fold it on.
        var work = Value(await h.Work.GetWork(overturn.TaskKey, null, default));
        Assert.Null(work.Blocked);
    }

    [Fact]
    public async Task AProseQuestion_FoldsHoweverLongItWaits()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "asked in prose", h.Todo);
        await h.AskAsync(issue, "what should this be called?");

        h.Time.Advance(TimeSpan.FromDays(1));

        // No options at all - never a stall question, whatever its body reads
        // like, so it never lapses.
        Assert.Contains("unanswered question", Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_NamesNoLapseOnAnOrdinaryClearRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "nothing special", h.Todo);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).ClearNote);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    // ---- The count of let-go increments ----

    [Fact]
    public async Task LetGo_IsZeroForAnIssueWithNoTrailAtAll()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "never claimed", h.Todo);

        Assert.Equal(0, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_CountsTrailingDroppedReleases()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "let go twice in a row", h.Todo);

        await Released(h, issue, Now, ClaimOutcomes.Dropped);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Dropped);

        Assert.Equal(2, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_StopsAtAWorkedRelease()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "worked, then dropped once", h.Todo);

        await Released(h, issue, Now, ClaimOutcomes.Worked);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Dropped);

        Assert.Equal(1, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_StopsAtARecusedRelease()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped, recused, then dropped once", h.Todo);

        await Released(h, issue, Now, ClaimOutcomes.Dropped);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Recused);
        await Released(h, issue, Now.AddMinutes(2), ClaimOutcomes.Dropped);

        Assert.Equal(1, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_StopsAtAStatusChange()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "moved, then dropped once", h.Todo);

        await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "Backlog", to = "Todo" }, Now);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Dropped);

        Assert.Equal(1, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_StopsAtAPersonsAnswer()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "answered, then dropped once", h.Todo);

        await h.LogEventAsync(issue, EfHatchIssueEvent.Answered, new { questionId = 1 }, Now);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Dropped);

        Assert.Equal(1, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    [Fact]
    public async Task LetGo_SkipsOverAReleaseWithNoOutcome_AndAnAnswerWrittenByALapse()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "skipped over rather than counted or stopped at", h.Todo);

        await Released(h, issue, Now, ClaimOutcomes.Dropped);
        await h.LogEventAsync(issue, EfHatchIssueEvent.Answered, new { questionId = 1, lapsed = true }, Now.AddMinutes(1));
        await Released(h, issue, Now.AddMinutes(2), outcome: null);
        await Released(h, issue, Now.AddMinutes(3), ClaimOutcomes.Dropped);

        Assert.Equal(2, Value(await h.Work.GetWork(Key(issue), null, default)).LetGo);
    }

    /// <summary>A release event, in the <c>{ from, to, outcome }</c> shape the controller writes - a null <c>outcome</c> reads back the same as one left out entirely, since nothing here asks for the difference. A <paramref name="runner"/> adds the <c>runner</c> an outcome-bearing release carries.</summary>
    private static Task Released(Harness h, EfHatchIssue issue, DateTimeOffset at, string? outcome, string? runner = null) =>
        h.LogEventAsync(
            issue,
            EfHatchIssueEvent.ClaimReleased,
            runner is null
                ? new { from = "Nathan on host:/checkout", to = (string?)null, outcome }
                : new { from = $"Nathan on {runner}", to = (string?)null, outcome, runner },
            at);

    // ---- A runner that let a ticket go is not the one that takes it next ----

    private static string RunnerName() => $"runner-{Guid.NewGuid():N}";

    private static async Task<EfHatchRunner> AddLoopRunnerAsync(Harness h, string name, Action<EfHatchRunner>? tweak = null)
    {
        var row = new EfHatchRunner
        {
            Name = name,
            Kind = EfHatchRunner.LoopKind,
            FirstSeenAt = Now,
            LastSeenAt = Now,
            State = EfHatchRunner.Running,
        };
        tweak?.Invoke(row);
        h.Db.LegacyRunners.Add(row);
        await h.Db.SaveChangesAsync();
        return row;
    }

    private static string DeferralSentence(string runner, int minutes) =>
        $"{runner} let this go {minutes} minutes ago, and another live runner could take it - it is left for them while one can";

    [Fact]
    public async Task LetGoBy_AFoldedTicketIsLeftToThePeer_AndOnlyForTheRunnerThatDroppedIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await AddLoopRunnerAsync(h, b);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var forA = Only(await h.Work.GetQueue(runner: a));
        Assert.Equal(DeferralSentence(a, 7), forA.Blocked);
        Assert.Equal(BlockedKinds.Other, forA.BlockedKind);

        var forB = Only(await h.Work.GetQueue(runner: b));
        var forNobody = Only(await h.Work.GetQueue());
        Assert.Null(forB.Blocked);
        Assert.Equal((forNobody.Blocked, forNobody.BlockedKind, forNobody.ClearNote), (forB.Blocked, forB.BlockedKind, forB.ClearNote));

        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(runner: b)).Issue.Key);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(runner: a)).Result);
    }

    [Fact]
    public async Task LetGoBy_APeerOmittedFromTheTicket_IsNotOneThatCouldTakeIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await AddLoopRunnerAsync(h, b);
        h.Db.Add(new EfHatchIssueRunnerOmission { IssueId = issue.Id, RunnerName = b, By = "operator", At = Now.AddMinutes(-3) });
        await h.Db.SaveChangesAsync();
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B is the only other live runner, and B's own scan folds the ticket.
        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);

        // A third live runner that is not omitted could take it, so A defers again.
        await AddLoopRunnerAsync(h, RunnerName());
        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_AsRunnerGivesTheSameSentenceAsTheRunnerParameter()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await AddLoopRunnerAsync(h, RunnerName());
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var asRunner = Only(await h.Work.GetQueue(asRunner: a));

        Assert.Equal(DeferralSentence(a, 7), asRunner.Blocked);
    }

    [Fact]
    public async Task LetGoBy_WithOnlyTheDroppingRunnerLive_ItGetsTheTicketBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(runner: a)).Issue.Key);
    }

    [Fact]
    public async Task LetGoBy_ARunnerWithNoRow_IsDeferredLikeAnyOther()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by a runner that has no row", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, RunnerName());
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // The record is the trail's, not the row's.
        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    public enum Peer { Paused, Stale, Once, Exhausted, AgentDown, BoardPaused, Until, OutOfRuns, MineOfAnother, MineOfNobody, OtherRepository }

    [Theory]
    [InlineData(Peer.Paused)]
    [InlineData(Peer.Stale)]
    [InlineData(Peer.Once)]
    [InlineData(Peer.Exhausted)]
    [InlineData(Peer.AgentDown)]
    [InlineData(Peer.BoardPaused)]
    [InlineData(Peer.Until)]
    [InlineData(Peer.OutOfRuns)]
    [InlineData(Peer.MineOfAnother)]
    [InlineData(Peer.MineOfNobody)]
    [InlineData(Peer.OtherRepository)]
    public async Task LetGoBy_APeerThatCannotTakeIt_LeavesTheTicketWithTheRunnerThatDroppedIt(Peer peer)
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var nathan = h.Actors.AddPerson("Nathan");
        var ada = h.Actors.AddPerson("Ada");
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        await h.AssignAsync(issue, personId: nathan.Id);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a, row => { row.Mine = true; row.ForPersonId = nathan.Id; });
        await AddLoopRunnerAsync(h, RunnerName(), row =>
        {
            switch (peer)
            {
                case Peer.Paused: row.State = EfHatchRunner.Paused; break;
                case Peer.Stale: row.LastSeenAt = Now.AddDays(-1); break;
                case Peer.Once: row.Kind = EfHatchRunner.OnceKind; break;
                case Peer.Exhausted: row.ExhaustedUntil = Now.AddHours(1); break;
                case Peer.AgentDown: row.AgentDownUntil = Now.AddHours(1); break;
                case Peer.BoardPaused:
                    row.AgentDownUntil = Now.AddHours(1);
                    row.AgentDownKind = RunnerAgentDownKinds.BoardPaused;
                    break;
                case Peer.Until: row.UntilAt = Now.AddMinutes(-1); break;
                case Peer.OutOfRuns: row.MaxRuns = 3; row.Runs = 3; break;
                case Peer.MineOfAnother: row.Mine = true; row.ForPersonId = ada.Id; break;
                case Peer.MineOfNobody: row.Mine = true; row.ForPersonId = null; break;
                case Peer.OtherRepository:
                    row.Remotes = "https://example.com/o/other";
                    row.Clones = false;
                    row.Standing = false;
                    break;
            }
        });
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        Assert.Null(Only(await h.Work.GetQueue(asRunner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_APeerThatIsMineAndOwnsTheTicket_CouldTakeIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        var issue = await h.FileAsync("task", "Nathan's own", h.Todo);
        await h.AssignAsync(issue, personId: nathan.Id);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a, row => { row.Mine = true; row.ForPersonId = nathan.Id; });
        await AddLoopRunnerAsync(h, RunnerName(), row => { row.Mine = true; row.ForPersonId = nathan.Id; });
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(asRunner: a)).Blocked);
    }

    public enum Since { Worked, NoOutcome, StatusChange, PersonsAnswer, NoRunnerOnTheDrop }

    [Theory]
    [InlineData(Since.Worked)]
    [InlineData(Since.NoOutcome)]
    [InlineData(Since.StatusChange)]
    [InlineData(Since.PersonsAnswer)]
    [InlineData(Since.NoRunnerOnTheDrop)]
    public async Task LetGoBy_AnythingThatClearsTheRecord_ClearsTheFold(Since since)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await AddLoopRunnerAsync(h, RunnerName());

        if (since == Since.NoRunnerOnTheDrop)
        {
            await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped);
        }
        else
        {
            await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);
            switch (since)
            {
                case Since.Worked: await Released(h, issue, Now.AddMinutes(-5), ClaimOutcomes.Worked, a); break;
                case Since.NoOutcome: await Released(h, issue, Now.AddMinutes(-5), null); break;
                case Since.StatusChange:
                    await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "Backlog", to = "Todo" }, Now.AddMinutes(-5));
                    break;
                case Since.PersonsAnswer:
                    await h.LogEventAsync(issue, EfHatchIssueEvent.Answered, new { questionId = 1 }, Now.AddMinutes(-5));
                    break;
            }
        }

        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_ADropByAnotherRunnerMovesTheRecord()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A, then B", h.Todo);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await AddLoopRunnerAsync(h, b);
        await Released(h, issue, Now.AddMinutes(-9), ClaimOutcomes.Dropped, a);
        await Released(h, issue, Now.AddMinutes(-3), ClaimOutcomes.Dropped, b);

        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);
        Assert.Equal(DeferralSentence(b, 3), Only(await h.Work.GetQueue(runner: b)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_ASessionOnlyPeerWithNoBeat_DefersTheLetGoTicketAsABeatDoes()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var b = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(b, "here:/one", standing: true);

        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_ABeatAndASessionOfOneKey_AreTwoPeersNeverOne()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B's own beat cannot take the ticket - it is paused - but a live
        // session under the same key, standing on its own checkout, still
        // can: the two are two peers, so A still defers.
        var b = await h.AddKeyAsync(RunnerName());
        await AddLoopRunnerAsync(h, b.Name, row => row.State = EfHatchRunner.Paused);
        await h.AddSessionAsync(b, "here:/one", standing: true);

        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_TheCallersOwnSiblingSession_NeverDefersItsOwnTicketBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        var a = await h.AddKeyAsync(RunnerName());
        await AddLoopRunnerAsync(h, a.Name);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a.Name);

        // A second session under A's own key name is not a peer: the loop
        // sends only its key name as `runner`, so a sibling session of the
        // very key asking is excluded, the same way A's own beat is.
        await h.AddSessionAsync(a, "here:/two", standing: true);

        Assert.Null(Only(await h.Work.GetQueue(runner: a.Name)).Blocked);
    }

    // ---- A row left for a runner marked preferred, while it is free ----

    private const string MarkedWhere = "build-box:/work/marked";

    /// <summary>A keyed runner with a live beat and, where <paramref name="preferred"/>, a config row marking it preferred.</summary>
    private static async Task<EfApiKey> KeyedRunnerAsync(
        Harness h, bool preferred, Action<EfHatchRunner>? tweak = null, Action<EfHatchRunnerConfig>? configure = null, bool beat = true)
    {
        var key = await h.AddKeyAsync(RunnerName());
        if (preferred || configure is not null)
        {
            var config = new EfHatchRunnerConfig { ApiKeyId = key.Id, Preferred = preferred, UpdatedAt = Now };
            configure?.Invoke(config);
            h.Db.RunnerConfigs.Add(config);
            await h.Db.SaveChangesAsync();
        }

        if (beat) await AddLoopRunnerAsync(h, key.Name, row => { row.Where = preferred ? MarkedWhere : "plain-box:/work/plain"; tweak?.Invoke(row); });
        return key;
    }

    private static string LeftForPreferred(EfHatchIssue issue, string runner) =>
        ModelFamilies.LeftForPreferred(Key(issue), "todo", runner);

    [Fact]
    public async Task Preferred_AnUnmarkedRunner_IsToldTheRowIsLeftForTheMarkedOne_FromEveryDoor()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "left for the build box", h.Todo);
        var marked = await KeyedRunnerAsync(h, preferred: true);
        var plain = await KeyedRunnerAsync(h, preferred: false);
        var sentence = LeftForPreferred(issue, marked.Name);

        Assert.Equal($"{Key(issue)} in todo is left for {marked.Name}, which is preferred and free", sentence);

        foreach (var queue in new[] { await h.Work.GetQueue(runner: plain.Name), await h.Work.GetQueue(asRunner: plain.Name) })
        {
            var entry = Only(queue);
            Assert.Equal(sentence, entry.Blocked);
            Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
        }

        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(issue), runner: plain.Name)).Blocked);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(runner: plain.Name)).Result);

        // The marked runner reads the row clear, and takes it.
        Assert.Null(Only(await h.Work.GetQueue(runner: marked.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(asRunner: marked.Name)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: marked.Name)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(runner: marked.Name)).Issue.Key);

        // A caller that names no runner is nobody's asker, and is never folded.
        Assert.Null(Only(await h.Work.GetQueue()).Blocked);
    }

    public enum MarkedPeer { Claim, Paused, Exhausted, AgentDown, Until, OutOfRuns, Stale, Pulling, Gone, Retired, EndedSession }

    [Theory]
    [InlineData(MarkedPeer.Claim)]
    [InlineData(MarkedPeer.Paused)]
    [InlineData(MarkedPeer.Exhausted)]
    [InlineData(MarkedPeer.AgentDown)]
    [InlineData(MarkedPeer.Until)]
    [InlineData(MarkedPeer.OutOfRuns)]
    [InlineData(MarkedPeer.Stale)]
    [InlineData(MarkedPeer.Pulling)]
    [InlineData(MarkedPeer.Gone)]
    [InlineData(MarkedPeer.Retired)]
    [InlineData(MarkedPeer.EndedSession)]
    public async Task Preferred_AMarkedRunnerThatIsNotFree_LeavesTheRowToTheUnmarkedOne(MarkedPeer state)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "the marked runner is busy", h.Todo);
        var other = await h.FileAsync("task", "what the marked runner is holding", h.InProgress);
        var marked = await KeyedRunnerAsync(h, preferred: true, beat: state is not (MarkedPeer.Gone or MarkedPeer.EndedSession), tweak: row =>
        {
            switch (state)
            {
                case MarkedPeer.Paused: row.State = EfHatchRunner.Paused; break;
                case MarkedPeer.Exhausted: row.ExhaustedUntil = Now.AddHours(1); break;
                case MarkedPeer.AgentDown: row.AgentDownUntil = Now.AddHours(1); break;
                case MarkedPeer.Until: row.UntilAt = Now.AddMinutes(-1); break;
                case MarkedPeer.OutOfRuns: row.MaxRuns = 3; row.Runs = 3; break;
                case MarkedPeer.Stale: row.LastSeenAt = Now.AddDays(-1); break;
                case MarkedPeer.Pulling: row.Pulling = true; break;
                case MarkedPeer.Retired: row.RetiredAt = Now; break;
            }
        });
        var plain = await KeyedRunnerAsync(h, preferred: false);
        if (state == MarkedPeer.Claim) await h.ClaimAsync(other, by: marked.Name, runner: MarkedWhere);
        // A loop the sweep ended: its key may still call the board, but it is not beating.
        if (state == MarkedPeer.EndedSession)
        {
            var ended = await h.AddSessionAsync(marked, MarkedWhere);
            ended.EndedAt = Now;
            await h.Db.SaveChangesAsync();
        }

        Assert.Null(Entry(await h.Work.GetQueue(runner: plain.Name), issue).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: plain.Name)).Blocked);
    }

    [Fact]
    public async Task Preferred_AMarkedRunnerWithOnlyAnEndedSession_HoldsNothingBack_AndNextGoesToTheOtherRunner()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "the marked runner went quiet", h.Todo);
        var marked = await KeyedRunnerAsync(h, preferred: true, beat: false);
        var plain = await KeyedRunnerAsync(h, preferred: false);

        // The sweep ended the marked runner's only session; its key may go on calling the board.
        var ended = await h.AddSessionAsync(marked, MarkedWhere);
        ended.EndedAt = Now;
        await h.Db.SaveChangesAsync();

        Assert.Null(Only(await h.Work.GetQueue(runner: plain.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(asRunner: plain.Name)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(runner: plain.Name)).Issue.Key);
    }

    public enum MarkedRule { Tag, Omitted, RefusedModel, ColumnRule }

    [Theory]
    [InlineData(MarkedRule.Tag)]
    [InlineData(MarkedRule.Omitted)]
    [InlineData(MarkedRule.RefusedModel)]
    [InlineData(MarkedRule.ColumnRule)]
    public async Task Preferred_AMarkedRunnerThatCannotTakeTheRow_LeavesItToTheUnmarkedOne(MarkedRule rule)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "not the marked runner's", h.Todo);
        if (rule == MarkedRule.Tag) await h.RequireTagsAsync("macos");
        if (rule == MarkedRule.RefusedModel) await h.OverrideAsync(issue, model: "fable");

        var marked = await KeyedRunnerAsync(h, preferred: true, configure: config =>
        {
            if (rule == MarkedRule.RefusedModel) config.RefusedModels = RunnerTagColumn.Write(["fable"]);
            if (rule == MarkedRule.ColumnRule)
            {
                config.StatusMode = RunnerStatusMode.Except;
                config.StatusIds = RunnerStatusIdsColumn.Write([h.Todo]);
            }
        });
        var plain = await KeyedRunnerAsync(h, preferred: false);
        if (rule == MarkedRule.Omitted) await OmitAsync(h, issue, marked.Name, by: "operator");

        // The unmarked asker says it advertises the tag; the marked runner's own config does not.
        List<string>? tag = rule == MarkedRule.Tag ? ["macos"] : null;
        Assert.Null(Only(await h.Work.GetQueue(runner: plain.Name, tag: tag)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: plain.Name, tag: tag)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(runner: plain.Name, tag: tag)).Issue.Key);
    }

    [Fact]
    public async Task Preferred_ThePreferenceIsNeverAppliedToAHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await KeyedRunnerAsync(h, preferred: true);
        var plain = await KeyedRunnerAsync(h, preferred: false);

        var entry = Only(await h.Work.GetQueue(runner: plain.Name));
        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: plain.Name)).Blocked);
    }

    [Fact]
    public async Task Preferred_TheAskersOwnReason_IsSaidBeforeIt()
    {
        var h = await NewAsync();
        var letGo = await h.FileAsync("task", "the unmarked runner let this go", h.Todo);
        var omitted = await h.FileAsync("task", "the unmarked runner is omitted", h.Todo);
        var marked = await KeyedRunnerAsync(h, preferred: true);
        var plain = await KeyedRunnerAsync(h, preferred: false);
        await Released(h, letGo, Now.AddMinutes(-7), ClaimOutcomes.Dropped, plain.Name);
        await OmitAsync(h, omitted, plain.Name, by: "operator");

        var queue = await h.Work.GetQueue(runner: plain.Name);

        Assert.Equal(DeferralSentence(plain.Name, 7), Entry(queue, letGo).Blocked);
        var reason = Entry(queue, omitted).Blocked;
        Assert.StartsWith($"{Key(omitted)} is not worked by {plain.Name} - operator omitted it", reason);
        Assert.DoesNotContain("preferred", reason);
        Assert.DoesNotContain("preferred", Value(await h.Work.GetWork(Key(omitted), runner: plain.Name)).Blocked);

        // The marked runner reads the let-go row clear.
        Assert.Null(Entry(await h.Work.GetQueue(runner: marked.Name), letGo).Blocked);
    }

    [Fact]
    public async Task Preferred_APeersOwnScanDoesNotApplyIt_SoTwoMarkedRunnersEachReadTheRowClear()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "two build boxes", h.Todo);
        var first = await KeyedRunnerAsync(h, preferred: true);
        var second = await KeyedRunnerAsync(h, preferred: true);

        Assert.Null(Only(await h.Work.GetQueue(runner: first.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(runner: second.Name)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: first.Name)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: second.Name)).Blocked);
    }

    // ---- Omitted runners on a named dispatch and a hop ----

    private static async Task OmitAsync(Harness h, EfHatchIssue issue, string runner, string by, string? reason = null)
    {
        h.Db.Add(new EfHatchIssueRunnerOmission { IssueId = issue.Id, RunnerName = runner, By = by, At = Now.AddMinutes(-3), Reason = reason });
        await h.Db.SaveChangesAsync();
    }

    private static string OmissionSentence(EfHatchIssue issue, string runner, string prefix = "operator omitted it") =>
        $"{Key(issue)} is not worked by {runner} - {prefix} 3 minutes ago";

    [Fact]
    public async Task GetWork_WithRunner_FoldsAnIssueOmittedForIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "omitted for A", h.Todo);
        var a = RunnerName();
        await OmitAsync(h, issue, a, by: "operator");

        Assert.Equal(OmissionSentence(issue, a), Value(await h.Work.GetWork(Key(issue), runner: a)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), runner: RunnerName())).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue))).Blocked);

        var own = await h.FileAsync("task", "recused by A", h.Todo);
        await OmitAsync(h, own, a, by: a);
        Assert.Equal(OmissionSentence(own, a, "it recused itself"), Value(await h.Work.GetWork(Key(own), runner: a)).Blocked);
    }

    [Fact]
    public async Task Hop_WithRunner_OmittedForIt_Is409AndWritesNoEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        var a = RunnerName();
        await OmitAsync(h, issue, a, by: "operator");

        var result = await h.Work.HopWork(Key(issue), null, null, null, default, runner: a);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Contains(OmissionSentence(issue, a), response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);

        var other = await h.Work.HopWork(Key(issue), null, null, null, default, runner: RunnerName());
        Assert.Equal(h.InProgress, Value(other).StatusId);
    }

    [Fact]
    public async Task Queue_AsRunner_FoldsAnOmittedIssueWithNoRunnerParameter()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "omitted for A", h.Todo);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await OmitAsync(h, issue, a, by: "operator");

        var forA = Only(await h.Work.GetQueue(asRunner: a));
        Assert.Equal(OmissionSentence(issue, a), forA.Blocked);
        Assert.Equal(BlockedKinds.Other, forA.BlockedKind);
        Assert.Null(Only(await h.Work.GetQueue()).Blocked);
    }

    // A recusal lasts as long as the ticket stays in its column: every route here that moves a ticket ends it.

    private const string Recuser = "the-recuser";
    private const string OmittedByAnotherKey = "the-omitted";

    private static async Task RecuseAndOmitAsync(Harness h, EfHatchIssue issue)
    {
        await OmitAsync(h, issue, Recuser, by: Recuser, reason: "no model key, and a reason long enough that a sixty character cut would lose its end");
        await OmitAsync(h, issue, OmittedByAnotherKey, by: "operator");
    }

    private static async Task AssertRecusalEndedAsync(Harness h, EfHatchIssue issue, int movedTo)
    {
        var name = (await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == movedTo)).Name;

        var kept = await h.Db.RunnerOmissions.AsNoTracking().Where(o => o.IssueId == issue.Id).ToListAsync();
        Assert.Equal(OmittedByAnotherKey, Assert.Single(kept).RunnerName);

        var lifted = Assert.Single(await h.Db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.RunnerOmissionLifted).ToListAsync());
        var payload = JsonDocument.Parse(lifted.Payload!).RootElement;
        Assert.Equal(Recuser, payload.GetProperty("runner").GetString());
        Assert.Equal(name, payload.GetProperty("moved").GetString());
    }

    [Fact]
    public async Task Hop_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        var (approved, issue) = await ApproveEligibleAsync(h);
        await RecuseAndOmitAsync(h, issue);

        Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        await AssertRecusalEndedAsync(h, issue, approved.Id);
    }

    [Fact]
    public async Task VerdictWork_Pass_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        var playbookId = await ReviewCheckAsync(h);
        var approved = await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "being checked", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        await RecuseAndOmitAsync(h, issue);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        Value(await h.Work.VerdictWork(Key(issue), token, ct: default));

        await AssertRecusalEndedAsync(h, issue, approved.Id);
    }

    [Fact]
    public async Task VerdictWork_Fail_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        await RecuseAndOmitAsync(h, issue);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "the build broke");

        Value(await h.Work.VerdictWork(Key(issue), token, ct: default));

        await AssertRecusalEndedAsync(h, issue, h.InProgress);
    }

    [Fact]
    public async Task MergedWork_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await RecuseAndOmitAsync(h, issue);

        Value(await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        await AssertRecusalEndedAsync(h, issue, h.Done);
    }

    [Fact]
    public async Task MergedWork_EndsTheRecusalsOfTheStoryAndOfTheTasksItCarries()
    {
        var h = await NewAsync();
        var (story, task) = await OnePrParentAsync(h, "story");
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, "https://example.com/o/r/pull/1");
        await RecuseAndOmitAsync(h, task);
        await OmitAsync(h, story, "the-storys-own", by: "the-storys-own");

        Value(await h.Work.MergedWork(
            Key(story), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        Assert.Equal(h.Done, (await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == task.Id)).StatusId);
        await AssertRecusalEndedAsync(h, task, h.Done);
        Assert.Empty(await h.Db.RunnerOmissions.AsNoTracking().Where(o => o.IssueId == story.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its branch conflicts", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);
        await RecuseAndOmitAsync(h, issue);

        Value(await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        await AssertRecusalEndedAsync(h, issue, h.Review);
    }

    [Fact]
    public async Task LandedWork_EndsARecusal_AndKeepsAnotherKeysOmission()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);
        await RecuseAndOmitAsync(h, issue);

        Value(await h.Work.LandedWork(Key(issue), default));

        await AssertRecusalEndedAsync(h, issue, h.Done);
    }

    /// <summary>
    /// The ticket that was locked in review: two runners in In Progress, one that recused itself and one another key
    /// omitted. The ticket moves to review through the issue route, with a pull request recorded, a clean merge check
    /// and a passing build, and each runner then reads the queue.
    /// </summary>
    [Fact]
    public async Task Queue_AfterTheMoveToReview_OffersARecusedRunnerTheTicket_AndStillRefusesAnotherKeysOmission()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "carried into the merge column", h.InProgress);
        await h.PreApproveAsync(issue);
        await AddLoopRunnerAsync(h, Recuser);
        await AddLoopRunnerAsync(h, OmittedByAnotherKey);
        await RecuseAndOmitAsync(h, issue);

        Assert.StartsWith(OmissionSentence(issue, Recuser, "it recused itself"), Only(await h.Work.GetQueue(asRunner: Recuser)).Blocked);

        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        var issues = new IssuesController(h.Db, new RankService(h.Db), h.Actors, TestClaims.With(), h.Caller, h.Time, new ProjectAccess(h.Db, h.Actors));
        Value(await issues.MoveIssue(Key(issue), new IssueMoveRequest(h.Review, null, null), default));
        h.Db.ChangeTracker.Clear();

        var forRecuser = Only(await h.Work.GetQueue(asRunner: Recuser));
        Assert.Null(forRecuser.Blocked);
        Assert.True(forRecuser.Hop);

        var forOmitted = Only(await h.Work.GetQueue(asRunner: OmittedByAnotherKey));
        Assert.Equal(OmissionSentence(issue, OmittedByAnotherKey), forOmitted.Blocked);
    }

    // ---- HA-395: whether the last move was a send-back, carried to the next session ----

    [Fact]
    public async Task SentBack_IsNullForAnIssueWithNoTrailAtAll()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "never sent back", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).SentBack);
    }

    [Fact]
    public async Task SentBack_ReadsBackTheLengthAndLimitOffASendBackHop()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "too long to spawn on", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var sentBack = Value(await h.Work.GetWork(Key(issue), null, default)).SentBack;
        Assert.NotNull(sentBack);
        Assert.Equal(1001, sentBack!.Length);
        Assert.Equal(1000, sentBack.Limit);
    }

    [Fact]
    public async Task SentBack_IsClearedByALaterStatusChange()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "sent back, then moved on", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        await h.Work.HopWork(Key(issue), null, null, null, default);
        await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "Todo", to = "In Progress" }, Now.AddMinutes(1));

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).SentBack);
    }

    [Fact]
    public async Task SentBack_CanTakeChildrenIsTrueForATypeLegalParentTypesNamesForATask()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "story", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("story", "a story, which can take tasks", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        await h.Work.HopWork(Key(issue), null, null, null, default);

        Assert.True(Value(await h.Work.GetWork(Key(issue), null, default)).SentBack!.CanTakeChildren);
    }

    [Fact]
    public async Task SentBack_CanTakeChildrenIsFalseForATaskItself()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "task", "sonnet", briefLimit: 1000));
        var issue = await h.FileAsync("task", "a task, which takes no children", h.InProgress);
        issue.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        await h.Work.HopWork(Key(issue), null, null, null, default);

        Assert.False(Value(await h.Work.GetWork(Key(issue), null, default)).SentBack!.CanTakeChildren);
    }

    [Fact]
    public async Task NextWork_PassesOverAnIssueWaitingOnAnAnswer()
    {
        var h = await NewAsync();
        var asked = await h.FileAsync("story", "waiting on a decision", h.Todo, rank: 1024);
        var workable = await h.FileAsync("story", "nothing in its way", h.Todo, rank: 2048);
        await h.AskAsync(asked, "per-node or global?");

        // Folded past exactly as a card whose ready date has not arrived is,
        // and for the same reason: it is not workable yet.
        Assert.Equal(Key(workable), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Work_DispatchesOnceTheQuestionHasBeenAnswered()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "asked and answered", h.Todo);
        var question = await h.AskAsync(issue, "per-node or global?");
        await h.AnswerAsync(issue, question, "per-node");

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Null(work.Blocked);
    }

    [Fact]
    public async Task Work_CarriesTheAnsweredQuestionsSoTheNextSessionDoesNotReopenThem()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "decided", h.Todo);
        var question = await h.AskAsync(issue, "per-node or global?");
        await h.AnswerAsync(issue, question, "per-node");

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        var carried = Assert.Single(work.Questions);
        Assert.Equal("per-node or global?", carried.Body);
        Assert.Equal("per-node", Assert.Single(carried.Answers).Body);
    }

    // ---- HA-2531: questions a session may build past ----

    private static readonly IReadOnlyList<QuestionOptionDto> RecommendedOption =
        [new("per-node", "Cheaper to run.", Recommended: true), new("global")];

    /// <summary>A question at a level, written to the row as nothing sets one yet.</summary>
    private static async Task<EfHatchComment> AskAtAsync(
        Harness h, EfHatchIssue issue, string level, IReadOnlyList<QuestionOptionDto>? options)
    {
        var question = await h.AskAsync(issue, "per-node or global?");
        question.Level = level;
        question.Options = Questions.WriteOptions(options);
        await h.Db.SaveChangesAsync();
        return question;
    }

    [Fact]
    public async Task Work_CarriesABuildQuestionFromAboveInBuildPast_AndLeavesQuestionsTheTicketsOwn()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: epic.Id);
        await AskAtAsync(h, epic, QuestionLevels.BuildName, RecommendedOption);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        var past = Assert.Single(work.BuildPast!);
        Assert.Equal(Key(epic), past.IssueKey);
        Assert.Equal("build", past.Level);
        Assert.Equal("per-node", past.Options!.Single(o => o.Recommended).Label);
        Assert.Empty(work.Questions);
    }

    [Fact]
    public async Task Work_CarriesTheTicketsOwnMergeQuestionInBuildPast()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "asks its own", h.Todo);
        await AskAtAsync(h, story, QuestionLevels.MergeName, RecommendedOption);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal("merge", Assert.Single(work.BuildPast!).Level);
    }

    [Fact]
    public async Task Work_LeavesOutAHoldQuestion_OneWithNoRecommendation_AndAnAnsweredOne()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: epic.Id);
        await AskAtAsync(h, epic, QuestionLevels.HoldName, RecommendedOption);
        await AskAtAsync(h, epic, QuestionLevels.BuildName, [new("per-node"), new("global")]);
        await AskAtAsync(h, epic, QuestionLevels.BuildName, null);
        var answered = await AskAtAsync(h, story, QuestionLevels.MergeName, RecommendedOption);
        await h.AnswerAsync(story, answered, "per-node");

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Null(work.BuildPast);
    }

    // ---- HA-2572: the ambition and its principles ----

    [Fact]
    public async Task Work_OnAStoryTwoLevelsUnderAnAmbition_CarriesItsKeyTitleAndPrinciples()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "Ship it right", h.InProgress);
        ambition.Description = "A short summary.\n\n## Principles\n\n- per-node, not per-run\n- say why, not just what\n";
        await h.Db.SaveChangesAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress, parentId: ambition.Id);
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: epic.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(Key(ambition), work.Ambition!.Key);
        Assert.Equal("Ship it right", work.Ambition.Title);
        Assert.Equal(["per-node, not per-run", "say why, not just what"], work.Ambition.Principles);
    }

    [Fact]
    public async Task Work_WithNoAmbitionAnywhereAbove_GetsNoAmbition()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "stands on its own", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Ambition);
    }

    [Fact]
    public async Task Work_OnAnAmbitionsOwnDispatch_GetsNoAmbition()
    {
        var h = await NewAsync();
        h.Db.Playbooks.Add(Playbook(h.InProgress, h.InProgress, "ambition", "sonnet"));
        await h.Db.SaveChangesAsync();
        var ambition = await h.FileAsync("ambition", "the ambition itself", h.InProgress);
        ambition.Description = "## Principles\n\n- not its own ambition\n";
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(ambition), null, default)).Ambition);
    }

    [Fact]
    public async Task Work_OnAnAmbitionHoldingPrinciplesInBothTexts_CarriesBoth_TheDescriptionsFirst_EachOnce()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "two texts", h.InProgress);
        ambition.Description = "## Principles\n\n- from the description\n- said in both\n";
        ambition.Specification = "## Principles\n\n- from the Specification\n- SAID IN BOTH\n";
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: ambition.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(["from the description", "said in both", "from the Specification"], work.Ambition!.Principles);
    }

    [Fact]
    public async Task Work_OnAnAmbitionWhoseSpecificationHoldsThePrinciplesAlone_StillCarriesThem()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "spec only", h.InProgress);
        ambition.Description = "Just prose from the person.";
        ambition.Specification = "## Principles\n\n- written where Hatch writes\n";
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: ambition.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(["written where Hatch writes"], work.Ambition!.Principles);
    }

    [Fact]
    public async Task Work_OnAnAmbitionWithNoPrinciplesHeading_StillGetsKeyAndTitle_WithAnEmptyList()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "no principles yet", h.InProgress);
        ambition.Description = "Just prose, no heading of that name.";
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "under it", h.Todo, parentId: ambition.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(Key(ambition), work.Ambition!.Key);
        Assert.Equal("no principles yet", work.Ambition.Title);
        Assert.Empty(work.Ambition.Principles);
    }

    [Fact]
    public async Task Work_CarriesTheUnreadMessagesAndNotTheOnesAlreadyDelivered()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "watched", h.Todo);
        await h.SayAsync(issue, EfHatchComment.Message, "the first, already read", deliveredAt: Now);
        await h.SayAsync(issue, EfHatchComment.Message, "use the other table");
        await h.SayAsync(issue, EfHatchComment.Note, "sha abc123");

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        // Only the unread message rides the dispatch: a delivered one has been
        // read, and a note was never said to the agent.
        var carried = Assert.Single(work.Messages!);
        Assert.Equal("use the other table", carried.Body);
        Assert.Null(carried.DeliveredAt);
    }

    [Fact]
    public async Task Work_CarriesNoMessagesWhenThereAreNone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "quiet", h.Todo);

        Assert.Empty(Value(await h.Work.GetWork(Key(issue), null, default)).Messages!);
    }

    // ---- Matching ----

    [Fact]
    public async Task Work_PrefersThePlaybookThatNamesTheType()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "a big one", h.Todo);
        var task = await h.FileAsync("task", "a small one", h.Todo);

        Assert.Equal("opus", Value(await h.Work.GetWork(Key(epic), null, default)).Playbook!.Model);
        Assert.Equal("sonnet", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_FallsBackToTheCatchAllForATypeNobodyNamed()
    {
        var h = await NewAsync();
        var bug = await h.FileAsync("bug", "unnamed by any specific row", h.Todo);

        var playbook = Value(await h.Work.GetWork(Key(bug), null, default)).Playbook;

        Assert.NotNull(playbook);
        Assert.Empty(playbook.Types);
    }

    [Fact]
    public async Task Work_PrefersThePlaybookThatNamesTheTypeOverOneThatOnlyNamesTheShape()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "type-wins"));
        h.Db.Add(Playbook(h.Todo, h.InProgress, "", "shape-wins", shape: "leaf"));
        await h.Db.SaveChangesAsync();

        var task = await h.FileAsync("task", "a leaf that both rows could speak for", h.Todo);

        Assert.Equal("type-wins", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_PrefersThePlaybookThatNamesTheShapeOverABareAnyRow()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "", "shape-wins", shape: "leaf"));
        await h.Db.SaveChangesAsync();

        var task = await h.FileAsync("task", "a leaf with no children", h.Todo);

        // The seeded catch-all ("", any, sonnet) also covers this issue; the
        // shape-specific row must outrank it even though neither names a type.
        Assert.Equal("shape-wins", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_OnATrueTieInSpecificity_TheOlderRowWins()
    {
        var h = await NewAsync();
        var older = Playbook(h.Todo, h.InProgress, "task", "older-wins");
        var newer = Playbook(h.Todo, h.InProgress, "task", "newer-loses");
        h.Db.Add(older);
        await h.Db.SaveChangesAsync();
        h.Db.Add(newer);
        await h.Db.SaveChangesAsync();

        Assert.True(older.Id < newer.Id);

        var task = await h.FileAsync("task", "matched by two rows tied on specificity", h.Todo);

        Assert.Equal("older-wins", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_ALeafShapedPlaybookDoesNotCoverAnIssueWithChildren()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "leaf-only", shape: "leaf"));
        await h.Db.SaveChangesAsync();

        var parent = await h.FileAsync("story", "has a child", h.Todo);
        await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);

        // The seeded catch-all is the only row left that can cover it - the
        // leaf row does not, because this issue is a parent.
        Assert.Equal("sonnet", Value(await h.Work.GetWork(Key(parent), null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_AParentShapedPlaybookDoesNotCoverAChildlessIssue()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "parent-only", shape: "parent"));
        await h.Db.SaveChangesAsync();

        var story = await h.FileAsync("story", "no children", h.Todo);

        Assert.Equal("sonnet", Value(await h.Work.GetWork(Key(story), null, default)).Playbook!.Model);
    }

    /// <summary>
    /// The pair SeedCloseoutPlaybook seeds onto the implementation -&gt; review
    /// transition: a childless story still dispatches with the implementation
    /// (leaf) prompt, and a story whose only child is already closed dispatches
    /// with the closeout (parent) prompt instead - isParent is total children,
    /// not open ones, so a closed child is enough to make this issue a parent.
    /// </summary>
    [Fact]
    public async Task Work_AChildlessStoryGetsTheLeafModelAndAStoryWithOnlyClosedChildrenGetsTheParentModel()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.InProgress, h.Review, "", "leaf-model", shape: "leaf"));
        h.Db.Add(Playbook(h.InProgress, h.Review, "", "parent-model", shape: "parent"));
        await h.Db.SaveChangesAsync();

        var childless = await h.FileAsync("story", "no children", h.InProgress);
        var closedOut = await h.FileAsync("story", "its only child is already done", h.InProgress);
        await h.FileAsync("task", "the closed child", h.Done, parentId: closedOut.Id);

        Assert.Equal("leaf-model", Value(await h.Work.GetWork(Key(childless), null, default)).Playbook!.Model);
        Assert.Equal("parent-model", Value(await h.Work.GetWork(Key(closedOut), null, default)).Playbook!.Model);
    }

    /// <summary>
    /// The stock in progress -> review verification row names only "epic", so
    /// Covers lets it run for an epic that is a parent and folds a reflection
    /// that is a parent with the no-playbook sentence, though both sit on the
    /// same transition. The harness's catch-all is cleared first: its empty
    /// type list would cover a reflection and mask the gap this pins.
    /// </summary>
    [Fact]
    public async Task Work_TheStockEpicVerificationRowCoversAnEpicButNotAReflectionThatIsAParent()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks.Where(p => p.FromStatusId == h.InProgress));
        h.Db.Add(Playbook(h.InProgress, h.Review, "epic", "opus"));
        await h.Db.SaveChangesAsync();

        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        await h.FileAsync("task", "its only child, already done", h.Done, parentId: epic.Id);

        var reflection = await h.FileAsync("reflection", "the reflection", h.InProgress);
        await h.FileAsync("task", "its only child, already done", h.Done, parentId: reflection.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);

        var reflectionWork = Value(await h.Work.GetWork(Key(reflection), null, default));
        Assert.Equal(
            "no playbook covers \"in progress\" to \"review\" for a reflection - add one on the Playbooks page",
            reflectionWork.Blocked);
        Assert.Null(reflectionWork.Playbook);
    }

    // ---- Matching, by project (HA-424) ----

    [Fact]
    public async Task Work_APlaybookNamingAProject_IsUsedForThatProjectsIssue_AndNeverForAnothers()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "a-only", shape: "any", projectId: h.ProjectId));
        await h.Db.SaveChangesAsync();

        var ownTask = await h.FileAsync("task", "in the named project", h.Todo);
        var otherTask = await h.FileAsync("task", "in the other project", h.Todo, projectId: other);

        Assert.Equal("a-only", Value(await h.Work.GetWork(Key(ownTask), null, default)).Playbook!.Model);
        Assert.Equal("sonnet", Value(await h.Work.GetWork(Key("OTH", otherTask), null, default)).Playbook!.Model);
        var ownWork = Value(await h.Work.GetWork(Key(ownTask), null, default));
        Assert.Equal("AER", ownWork.Playbook!.ProjectKey);
        Assert.Equal("project", ownWork.Playbook!.Source);
        Assert.Null(ownWork.PlaybookFile);
    }

    [Fact]
    public async Task Work_AnIssueInAProjectWithNoProjectRow_FallsBackToTheBoardWideRow()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "a-only", shape: "any", projectId: h.ProjectId));
        await h.Db.SaveChangesAsync();

        var otherTask = await h.FileAsync("task", "no row names this project", h.Todo, projectId: other);

        var work = Value(await h.Work.GetWork(Key("OTH", otherTask), null, default));
        Assert.Equal("sonnet", work.Playbook!.Model);
        Assert.Null(work.Playbook!.ProjectKey);
        Assert.Null(work.Playbook!.ProjectName);
        Assert.Equal("board", work.Playbook!.Source);
        Assert.Null(work.PlaybookFile);
    }

    [Fact]
    public async Task Work_AProjectRowWithNoType_BeatsABoardWideRowThatNamesTheIssuesType()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "", "project-wins", shape: "any", projectId: h.ProjectId));
        await h.Db.SaveChangesAsync();

        var task = await h.FileAsync("task", "the board-wide row names this type, the project row names no type", h.Todo);

        Assert.Equal("project-wins", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.Model);
    }

    /// <summary>
    /// The fold has no <c>Playbook</c> field to read a model off, so the project
    /// scoping is read the way <see cref="Work_ALeafsOverLongBriefIsFoldedBeforeASessionIsSpawned"/>
    /// reads any other playbook field through the fold: a <c>BriefLimit</c> only
    /// project A's row carries folds project A's over-long story and nothing
    /// about project B's identical one, which falls back to the board-wide row
    /// that carries no limit at all.
    /// </summary>
    [Fact]
    public async Task Queue_ABriefLimitOnAProjectsOwnRow_FoldsOnlyThatProjectsIssue()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(Playbook(h.Todo, h.InProgress, "story", "sonnet", briefLimit: 1000, projectId: h.ProjectId));
        await h.Db.SaveChangesAsync();

        var ownStory = await h.FileAsync("story", "in the project with the limit", h.Todo);
        ownStory.Description = new string('x', 1001);
        var otherStory = await h.FileAsync("story", "in the project with no limit of its own", h.Todo, projectId: other);
        otherStory.Description = new string('x', 1001);
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetQueue(0, null, default));
        Assert.NotNull(rows.Single(r => r.Issue.Key == Key(ownStory)).Blocked);
        Assert.Null(rows.Single(r => r.Issue.Key == Key("OTH", otherStory)).Blocked);
    }

    [Fact]
    public async Task Next_APlaybookNamingAProject_IsUsedForThatProjectsIssueAndNeverForAnothers()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "a-only", shape: "any", projectId: h.ProjectId));
        await h.Db.SaveChangesAsync();

        var otherTask = await h.FileAsync("task", "the only issue, in the other project", h.Todo, projectId: other);

        Assert.Equal("sonnet", Value(await h.Work.GetNextWork(ct: default)).Playbook!.Model);
    }

    // ---- Matching, repo-sourced (HA-815) ----

    /// <summary>
    /// A file-sourced transient row's own <c>Project</c> navigation is null even
    /// though its <c>ProjectId</c> is set to the real project's id - the trap:
    /// <c>ProjectKey</c>/<c>ProjectName</c> must come from <c>issue.Project</c>,
    /// never from the playbook row itself.
    /// </summary>
    [Fact]
    public async Task Work_AFileMatchOnARepoSourcedProject_CarriesTheFileSourceAndTheProjectsRealKeyAndName()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);

        var task = await h.FileAsync("task", "a repo-sourced project's own file covers this move", h.Todo);

        var work = Value(await h.Work.GetWork(Key(task), null, default));
        Assert.Equal("file", work.Playbook!.Source);
        Assert.Equal("fable", work.Playbook!.Model);
        Assert.Equal("AER", work.Playbook!.ProjectKey);
        Assert.Equal("Hatch", work.Playbook!.ProjectName);
        Assert.NotNull(work.PlaybookFile);
        Assert.Equal(".hatch/playbooks.yaml", work.PlaybookFile!.Path);
        Assert.Equal(repo.Canonical, work.PlaybookFile!.Canonical);
        Assert.Equal("main", work.PlaybookFile!.Trunk);
        Assert.Equal(new string('a', 40), work.PlaybookFile!.Sha);
    }

    /// <summary>
    /// The same repo-sourced project, a transition its file has no row for: the
    /// resolution falls through to the board-wide row that does cover it (one
    /// of the three <see cref="NewAsync"/> seeds on every board), and the file
    /// is still carried even though it is not the row that matched.
    /// </summary>
    [Fact]
    public async Task Work_ARepoSourcedProjectsFileHasNoRowForTheMove_FallsBackToTheBoardWideRowWithTheFileStillCarried()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);

        var task = await h.FileAsync("task", "the file has no row for this transition", h.InProgress);

        var work = Value(await h.Work.GetWork(Key(task), null, default));
        Assert.Equal("board", work.Playbook!.Source);
        Assert.Equal("sonnet", work.Playbook!.Model);
        Assert.NotNull(work.PlaybookFile);
    }

    // ---- The issue's own model and effort ----

    [Fact]
    public async Task Work_WithNoOverride_ReportsThePlaybooksOwnValues()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "an ordinary one", h.Todo);

        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        Assert.Equal("sonnet", playbook.Model);
        Assert.Equal("high", playbook.Effort);
    }

    [Fact]
    public async Task Work_ReportsAModelOverrideInPlaceOfThePlaybooks()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "harder than its column suggests", h.Todo);
        await h.OverrideAsync(task, model: "opus");

        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        // The value that won, in place - and the effort still the row's own,
        // because the two are independent.
        Assert.Equal("opus", playbook.Model);
        Assert.Equal("high", playbook.Effort);
    }

    [Fact]
    public async Task Work_CarriesTheRowsLocalModel_AndAnOverrideLeavesItAlone()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        await h.Db.SaveChangesAsync();
        var task = await h.FileAsync("task", "runs somewhere else", h.Todo);

        Assert.Equal("fake:1b", Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.LocalModel);

        await h.OverrideAsync(task, model: "opus");
        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        Assert.Equal("opus", playbook.Model);
        Assert.Equal("fake:1b", playbook.LocalModel);
    }

    [Fact]
    public async Task Work_ARequiredTicket_RunsOnTheRowsLocalModel()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        var task = await h.FileAsync("task", "stays on this machine", h.Todo);
        task.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("fake:1b", work.Playbook!.Model);
        Assert.Equal("fake:1b", work.Model);
        Assert.True(work.ModelIsLocal);
        Assert.Equal("fake:1b", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Work_ARequiredTicket_WithAModelOverride_RunsOnTheOverride()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        var task = await h.FileAsync("task", "its own model wins", h.Todo);
        task.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();
        await h.OverrideAsync(task, model: "opus");

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("opus", work.Playbook!.Model);
        Assert.Equal("opus", work.Model);
        Assert.False(work.ModelIsLocal);
        Assert.Equal("opus", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Work_ARequiredTicket_OnARowWithNoLocalModel_RunsAsItDoesToday()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "its row names no local model", h.Todo);
        task.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("sonnet", work.Playbook!.Model);
        Assert.Equal("sonnet", work.Model);
        Assert.False(work.ModelIsLocal);
    }

    [Fact]
    public async Task Work_APreferringTicket_WithNoAsker_RunsOnTheRowsModel_AndSaysItFellBack()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        var task = await h.FileAsync("task", "nobody asked for it", h.Todo);
        task.LocalModel = LocalModelLevels.Prefer;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("sonnet", work.Model);
        Assert.False(work.ModelIsLocal);
        Assert.True(work.ModelFellBack);
    }

    [Fact]
    public async Task Work_ARequiredTicket_DoesNotSayItFellBack()
    {
        var h = await NewAsync();
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        var task = await h.FileAsync("task", "stays here", h.Todo);
        task.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();

        Assert.False(Value(await h.Work.GetWork(Key(task), null, default)).ModelFellBack);
    }

    // ---- The issue's picks ----

    /// <summary>Every row at opus and xhigh, and a task with a different pick for each side of the board.</summary>
    private static async Task<EfHatchIssue> PickedAsync(Harness h, int statusId)
    {
        foreach (var row in h.Db.Playbooks) (row.Model, row.Effort) = ("opus", "xhigh");
        var task = await h.FileAsync("task", "cheaper than its row", statusId);
        (task.PlanningModel, task.PlanningEffort, task.PlanningPickBy) = ("sonnet", "medium", "planner");
        (task.CodingModel, task.CodingEffort, task.CodingPickBy) = ("haiku", "low", "coder");
        await h.Db.SaveChangesAsync();
        return task;
    }

    [Theory]
    [InlineData(false, "sonnet", "medium", PickSides.Planning, "planner")]
    [InlineData(true, "haiku", "low", PickSides.Coding, "coder")]
    public async Task Work_APick_LowersTheMoveOnItsSide_AndSaysSo(bool coding, string model, string effort, string side, string by)
    {
        var h = await NewAsync();
        var task = await PickedAsync(h, coding ? h.InProgress : h.Todo);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal((model, effort), (work.Playbook!.Model, work.Playbook.Effort));
        Assert.Equal(model, work.Model);
        Assert.Equal(new WorkModelChoiceDto(ModelSources.Pick, ModelSources.Pick, "opus", "xhigh", side, by), work.ModelChoice);
        Assert.Equal(model, Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Work_AnOverride_BeatsThePick_OnItsOwnField()
    {
        var h = await NewAsync();
        var task = await PickedAsync(h, h.Todo);
        await h.OverrideAsync(task, model: "fable");

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(("fable", "medium"), (work.Playbook!.Model, work.Playbook.Effort));
        Assert.Equal(new WorkModelChoiceDto(ModelSources.Override, ModelSources.Pick, "opus", "xhigh", PickSides.Planning, "planner"), work.ModelChoice);
        Assert.Equal("fable", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    [Fact]
    public async Task Work_ALocalRun_IgnoresThePicks()
    {
        var h = await NewAsync();
        var task = await PickedAsync(h, h.Todo);
        foreach (var row in h.Db.Playbooks) row.LocalModel = "fake:1b";
        task.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(("fake:1b", "xhigh"), (work.Playbook!.Model, work.Playbook.Effort));
        Assert.Equal(new WorkModelChoiceDto(ModelSources.Local, ModelSources.Row, "opus", "xhigh"), work.ModelChoice);
    }

    [Fact]
    public async Task Work_TheIssueFixingATrunk_RunsOnTheTrunkBugValues_NotItsPicks()
    {
        var h = await NewAsync();
        var task = await PickedAsync(h, h.Todo);
        await FailTrunkAsync(h, task);
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        (project.AutoHealBugModel, project.AutoHealBugEffort) = ("fable", "max");
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(("fable", "max"), (work.Playbook!.Model, work.Playbook.Effort));
        Assert.Equal(new WorkModelChoiceDto(ModelSources.Trunk, ModelSources.Trunk, "opus", "xhigh"), work.ModelChoice);
        Assert.Equal("fable", Only(await h.Work.GetQueue(0, null, default)).Model);
    }

    // ---- A preferred local model, when a local runner is free ----

    private static readonly List<string> CloudModels = ["haiku", "sonnet"];

    private static readonly List<string> LocalModels = ["fake:1b"];

    /// <summary>One idle Ollama runner and one cloud runner, and every Todo row naming <c>fake:1b</c> as its local model.</summary>
    private static async Task<(string Local, string Cloud)> PreferringFleetAsync(Harness h, Action<EfHatchRunner>? tweakLocal = null)
    {
        foreach (var row in h.Db.Playbooks.Where(p => p.FromStatusId == h.Todo)) row.LocalModel = "fake:1b";
        await h.Db.SaveChangesAsync();

        var local = RunnerName();
        var cloud = RunnerName();
        await AddLoopRunnerAsync(h, local, row =>
        {
            row.Agent = "ollama";
            row.Models = "fake:1b";
            row.Where = "gpu-box:/work/local";
            tweakLocal?.Invoke(row);
        });
        await AddLoopRunnerAsync(h, cloud, row =>
        {
            row.Agent = "claude";
            row.Models = "haiku\nsonnet";
            row.Where = "cloud-box:/work/cloud";
        });
        return (local, cloud);
    }

    private static async Task<EfHatchIssue> PreferringTaskAsync(Harness h, string title, long? parentId = null)
    {
        var task = await h.FileAsync("task", title, h.Todo, parentId: parentId);
        if (parentId is null) task.LocalModel = LocalModelLevels.Prefer;
        await h.Db.SaveChangesAsync();
        return task;
    }

    private static QueueEntryDto Entry(ActionResult<IReadOnlyList<QueueEntryDto>> queue, EfHatchIssue issue) =>
        Value(queue).Single(e => e.Issue.Key == Key(issue));

    private static string LeftFor(EfHatchIssue issue, string runner) =>
        ModelFamilies.LeftForLocal(Key(issue), "todo", runner, "fake:1b");

    [Fact]
    public async Task Prefer_ATaskUnderAPreferringEpic_RunsLocally_WhileTheOllamaRunnerIsIdle()
    {
        var h = await NewAsync();
        var (local, cloud) = await PreferringFleetAsync(h);
        var epic = await h.FileAsync("epic", "prefers a local model", h.InProgress);
        epic.LocalModel = LocalModelLevels.Prefer;
        await h.Db.SaveChangesAsync();
        var task = await PreferringTaskAsync(h, "runs on the GPU", epic.Id);

        // The cloud runner is told the ticket is left for the free local one, from every door.
        var sentence = LeftFor(task, local);
        Assert.Equal(sentence, Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude")).Blocked);

        // The Ollama runner is not folded, and gets the move on the local model.
        Assert.Null(Entry(await h.Work.GetQueue(runner: local, model: LocalModels, agent: "ollama"), task).Blocked);
        Assert.Equal("fake:1b", Entry(await h.Work.GetQueue(runner: local, model: LocalModels, agent: "ollama"), task).Model);
        var work = Value(await h.Work.GetWork(Key(task), runner: local, model: LocalModels, agent: "ollama"));
        Assert.Null(work.Blocked);
        Assert.Equal("fake:1b", work.Model);
        Assert.Equal("fake:1b", work.Playbook!.Model);
        Assert.True(work.ModelIsLocal);
        Assert.False(work.ModelFellBack);
    }

    [Fact]
    public async Task Prefer_ASecondTask_WhileTheOllamaRunnerIsBusy_RunsOnTheRowsModel()
    {
        var h = await NewAsync();
        var (local, cloud) = await PreferringFleetAsync(h);
        var first = await PreferringTaskAsync(h, "holds the GPU");
        var second = await PreferringTaskAsync(h, "filed while it is busy");
        await h.ClaimAsync(first, by: local, runner: "gpu-box:/work/local");

        var entry = Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), second);
        Assert.Null(entry.Blocked);
        Assert.Equal("sonnet", entry.Model);

        var work = Value(await h.Work.GetWork(Key(second), runner: cloud, model: CloudModels, agent: "claude"));
        Assert.Null(work.Blocked);
        Assert.Equal("sonnet", work.Model);
        Assert.False(work.ModelIsLocal);
        Assert.True(work.ModelFellBack);

        Assert.Equal(Key(second), Value(await h.Work.GetNextWork(runner: cloud, model: CloudModels, agent: "claude")).Issue.Key);
    }

    [Fact]
    public async Task Prefer_WhileTheOllamaRunnerIsPaused_TheCloudRunnerTakesItOnTheRowsModel()
    {
        var h = await NewAsync();
        var (_, cloud) = await PreferringFleetAsync(h, row => row.State = EfHatchRunner.Paused);
        var task = await PreferringTaskAsync(h, "nobody local is running");

        Assert.Null(Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        var work = Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude"));
        Assert.Equal("sonnet", work.Model);
        Assert.True(work.ModelFellBack);
    }

    [Fact]
    public async Task Prefer_WhileTheOllamaRunnerIsPulling_TheCloudRunnerTakesItOnTheRowsModel()
    {
        var h = await NewAsync();
        var (_, cloud) = await PreferringFleetAsync(h, row => row.Pulling = true);
        var task = await PreferringTaskAsync(h, "the GPU box is pulling a model");

        Assert.Null(Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        var work = Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude"));
        Assert.Equal("sonnet", work.Model);
        Assert.True(work.ModelFellBack);
    }

    [Fact]
    public async Task Prefer_WhenTheOllamaRunnerIsOmittedOnTheTicket_TheCloudRunnerTakesItOnTheRowsModel()
    {
        var h = await NewAsync();
        var (local, cloud) = await PreferringFleetAsync(h);
        var task = await PreferringTaskAsync(h, "not for the GPU");
        await OmitAsync(h, task, local, by: "operator");

        Assert.Null(Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        var work = Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude"));
        Assert.Equal("sonnet", work.Model);
        Assert.True(work.ModelFellBack);
    }

    [Fact]
    public async Task Prefer_WhenTheOllamaRunnerDoesNotListTheModel_TheCloudRunnerTakesItOnTheRowsModel()
    {
        var h = await NewAsync();
        var (_, cloud) = await PreferringFleetAsync(h, row => row.Models = "other:7b");
        var task = await PreferringTaskAsync(h, "the GPU box lacks the model");

        Assert.Null(Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        Assert.True(Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude")).ModelFellBack);
    }

    [Fact]
    public async Task Prefer_AnIssueModelOverride_Wins_AndFoldsNothing()
    {
        var h = await NewAsync();
        var (_, cloud) = await PreferringFleetAsync(h);
        var task = await PreferringTaskAsync(h, "its own model wins");
        await h.OverrideAsync(task, model: "haiku");

        Assert.Null(Entry(await h.Work.GetQueue(runner: cloud, model: CloudModels, agent: "claude"), task).Blocked);
        var work = Value(await h.Work.GetWork(Key(task), runner: cloud, model: CloudModels, agent: "claude"));
        Assert.Equal("haiku", work.Model);
        Assert.False(work.ModelFellBack);
    }

    [Fact]
    public async Task Work_ARowNobodySetALocalModelOn_CarriesNone()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "stays where it is", h.Todo);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Playbook!.LocalModel);
    }

    [Fact]
    public async Task Work_ReportsAnEffortOverrideTheSameWay()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "subtle rather than large", h.Todo);
        await h.OverrideAsync(task, effort: "max");

        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        Assert.Equal("sonnet", playbook.Model);
        Assert.Equal("max", playbook.Effort);
    }

    [Fact]
    public async Task Work_ReportsBothOverrides_AndTheRowThatSpoke()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "both", h.Todo);
        await h.OverrideAsync(task, model: "haiku", effort: "low");

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal("haiku", work.Playbook!.Model);
        Assert.Equal("low", work.Playbook.Effort);

        // The dispatch names the playbook that spoke as well as the values
        // that won: everything but the two fields is still the matched row's.
        Assert.Equal("do the thing", work.Playbook.Prompt);
        Assert.Equal(h.Todo, work.Playbook.FromStatusId);
        Assert.Equal(h.InProgress, work.Playbook.ToStatusId);

        // ...and the override rides the same payload, which is how a printed
        // line says where the value came from.
        Assert.Equal("haiku", work.Issue.ModelOverride);
        Assert.Equal("low", work.Issue.EffortOverride);
    }

    [Fact]
    public async Task Work_NextReportsTheOverrideToo()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the only thing on the board", h.Todo);
        await h.OverrideAsync(story, model: "opus");

        // One fold point, both endpoints: `next` and `{key}` reach the same
        // resolve, so there is no second place to remember.
        Assert.Equal("opus", Value(await h.Work.GetNextWork(0, null, null, default)).Playbook!.Model);
    }

    [Fact]
    public async Task Work_AnOverrideOnAParent_DoesNotReachItsChild()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the expensive one", h.Todo, rank: 4096);
        var task = await h.FileAsync("task", "under it", h.Todo, rank: 1024, parentId: story.Id);
        await h.OverrideAsync(story, model: "opus", effort: "max");

        var playbook = Value(await h.Work.GetWork(Key(task), null, default)).Playbook!;

        // This issue only. An epic set to opus does not spend opus on its
        // stories - a task that needs the big model says so itself.
        Assert.Equal("sonnet", playbook.Model);
        Assert.Equal("high", playbook.Effort);
    }

    [Fact]
    public async Task Work_AnOverrideChangesWhatADispatchCosts_NeverWhetherOneHappens()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "nowhere to go from here", h.Inbox);
        await h.OverrideAsync(story, model: "opus", effort: "max");

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        // Nothing in the refusal ladder learns about overrides: an issue with
        // no playbook for its next move still dispatches nothing.
        Assert.Null(work.Playbook);
        Assert.Contains("no playbook covers", work.Blocked);
    }

    [Fact]
    public async Task Work_CarriesTheChildrenSoTheAgentCanDescend()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        await h.FileAsync("task", "first", h.Todo, parentId: story.Id);
        await h.FileAsync("task", "second", h.Todo, parentId: story.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(["first", "second"], work.Children.Select(c => c.Title));
    }

    [Fact]
    public async Task Work_AChildCard_CarriesItsOwnCreatedBy()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        await h.FileAsync("task", "a task", h.Todo, parentId: story.Id, createdBy: "rall-runner");

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal("rall-runner", Assert.Single(work.Children).CreatedBy);
    }

    /// <summary>HA-2984 AC3: a child card reads the level it inherits, naming its parent as the source.</summary>
    [Fact]
    public async Task Work_AnInheritingChildCard_ReadsItsParentsLevelWithPriorityFromNamingIt()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        story.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();
        var task = await h.FileAsync("task", "a task", h.Todo, parentId: story.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        var card = Assert.Single(work.Children);
        Assert.True(card.Expedited);
        Assert.Equal("expedited", card.Priority);
        Assert.Equal("inherit", card.PriorityOwn);
        Assert.Equal(Key(story), card.PriorityFrom);
    }

    /// <summary>HA-2986: a child card reads inherit at null and none at a real None, each beside the level it is running at.</summary>
    [Fact]
    public async Task Work_AChildCard_ReadsPreApprovalOwnInheritAtNullAndNoneAtARealNone()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        await h.ExpressAsync(story);
        var inheriting = await h.FileAsync("task", "inherits", h.Todo, parentId: story.Id);
        var optedOut = await h.FileAsync("task", "opted out", h.Todo, parentId: story.Id);
        optedOut.PreApproval = PreApprovalLevels.None;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        var inherit = work.Children.Single(c => c.Key == Key(inheriting));
        Assert.Equal("inherit", inherit.PreApprovalOwn);
        Assert.Equal("express", inherit.PreApproval);
        Assert.Equal(Key(story), inherit.PreApprovalFrom);
        var none = work.Children.Single(c => c.Key == Key(optedOut));
        Assert.Equal("none", none.PreApprovalOwn);
        Assert.Equal("none", none.PreApproval);
        Assert.Null(none.PreApprovalFrom);
    }

    /// <summary>HA-2986: a real None stops the walk at an express parent, so a column marked to skip for express does not carry the child.</summary>
    [Fact]
    public async Task Queue_AChildAtARealNoneUnderAnExpressParent_IsNotCarriedPastAnExpressSkipColumn()
    {
        var h = await NewAsync();
        h.Db.Add(Playbook(h.Todo, h.InProgress, "task", "sonnet", briefLimit: 1000));
        var epic = await h.FileAsync("epic", "express epic", h.InProgress);
        await h.ExpressAsync(epic);
        var inheriting = await h.FileAsync("task", "inherits express", h.Todo, parentId: epic.Id);
        var optedOut = await h.FileAsync("task", "opts out", h.Todo, parentId: epic.Id);
        optedOut.PreApproval = PreApprovalLevels.None;
        await h.Db.SaveChangesAsync();
        await h.TickExpressSkipsAsync(h.Todo);

        var queue = await h.Work.GetQueue(0, null, default);

        var carried = EntryFor(queue, inheriting);
        Assert.True(carried.Hop);
        Assert.Equal(HopKinds.Express, carried.HopKind);
        var held = EntryFor(queue, optedOut);
        Assert.False(held.Hop);
        Assert.Null(held.HopKind);
    }

    /// <summary>HA-2986: under a Pre-approved parent, a real None gets no approve hop; an inheriting child does.</summary>
    [Fact]
    public async Task Queue_AChildAtARealNoneUnderAPreApprovedParent_GetsNoApproveHop()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var epic = await h.FileAsync("epic", "pre-approved epic", h.InProgress);
        await h.PreApprovedAsync(epic);
        var inheriting = await ReadyToMergeUnderAsync(h, epic, "inherits", optOut: false);
        var optedOut = await ReadyToMergeUnderAsync(h, epic, "opts out", optOut: true);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal(HopKinds.Approve, EntryFor(queue, inheriting).HopKind);
        var held = EntryFor(queue, optedOut);
        Assert.False(held.Hop);
        Assert.Null(held.HopKind);
    }

    /// <summary>HA-2986: nor does a real None under a Pre-approved parent close on its parent's pre-approval.</summary>
    [Fact]
    public async Task Queue_AStoryAtARealNoneUnderAPreApprovedParent_GetsNoCloseHop()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "pre-approved epic", h.InProgress);
        await h.PreApprovedAsync(epic);
        var inheriting = await h.FileAsync("story", "inherits", h.Review, parentId: epic.Id);
        await h.FileAsync("task", "done", h.Done, parentId: inheriting.Id);
        var optedOut = await h.FileAsync("story", "opts out", h.Review, parentId: epic.Id);
        optedOut.PreApproval = PreApprovalLevels.None;
        await h.FileAsync("task", "done too", h.Done, parentId: optedOut.Id);
        await h.Db.SaveChangesAsync();

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal(HopKinds.Close, EntryFor(queue, inheriting).HopKind);
        Assert.Null(EntryFor(queue, optedOut).HopKind);
    }

    /// <summary>HA-2984 AC2: a child card at a real Normal reads its own level, not its parent's.</summary>
    [Fact]
    public async Task Work_AChildCardAtARealNormal_StopsTheWalkAndReadsItsOwnLevel()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        story.Priority = PriorityLevels.Expedited;
        var task = await h.FileAsync("task", "a task", h.Todo, parentId: story.Id);
        task.Priority = PriorityLevels.Normal;
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        var card = Assert.Single(work.Children);
        Assert.False(card.Expedited);
        Assert.Equal("normal", card.Priority);
        Assert.Equal("normal", card.PriorityOwn);
        Assert.Null(card.PriorityFrom);
    }

    [Fact]
    public async Task Work_CarriesTheBoardsColumnsSoAChildsStatusHasAName()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        await h.FileAsync("task", "first", h.InProgress, parentId: story.Id);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Contains(work.Statuses!, s => s.Id == h.InProgress && s.Name == "in progress");
    }

    [Fact]
    public async Task AColumn_ReadsTheSameOnStatusesBoardQueueAndWork()
    {
        var h = await NewAsync();
        var column = await h.Db.Statuses.SingleAsync(s => s.Id == h.InProgress);
        column.IsWip = true;
        column.ExpressSkips = true;
        column.ParentPulls = true;
        column.AgentFiles = true;
        column.IsImplementation = true;
        column.IsProtected = true;
        column.MergesPullRequest = true;
        await h.Db.SaveChangesAsync();
        await h.TagColumnAsync(h.InProgress, "macos");
        var story = await h.FileAsync("story", "headed for the column", h.Todo);

        var listed = Value(await h.Statuses.GetStatuses(default)).Single(s => s.Id == h.InProgress);
        var onBoard = Value(await h.Board.GetBoard(default)).Statuses.Single(s => s.Id == h.InProgress);
        var queued = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story)).ToStatus;
        var onWork = Value(await h.Work.GetWork(Key(story), null, default)).Statuses!.Single(s => s.Id == h.InProgress);

        // The comparison below passes trivially if everything reads false, so
        // pin the reference copy first.
        Assert.True(listed.IsProtected);
        Assert.True(listed.MergesPullRequest);
        Assert.True(listed.AgentFiles);
        Assert.True(listed.IsImplementation);
        Assert.NotNull(queued);

        // JSON rather than the records: RunnerTags is a list, which a record
        // compares by reference. JSON also covers any field added later.
        var expected = JsonSerializer.Serialize(listed);
        Assert.Equal(expected, JsonSerializer.Serialize(onBoard));
        Assert.Equal(expected, JsonSerializer.Serialize(queued));
        Assert.Equal(expected, JsonSerializer.Serialize(onWork));
    }

    [Fact]
    public async Task Work_CarriesAColumnsOwnRunnerTags()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "parent", h.Todo);
        (await h.Db.Statuses.SingleAsync(s => s.Id == h.InProgress)).RunnerTags = RunnerTagColumn.Write(["macos", "xcode"]);
        await h.Db.SaveChangesAsync();

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(["macos", "xcode"], work.Statuses!.Single(s => s.Id == h.InProgress).RunnerTags);
    }

    // ---- The scan ----
    //
    // What a whole pass would do, rather than what its first step is. These
    // pin the two properties the endpoint exists for: it is the same walk
    // `next` takes, and every fold it makes says why.

    [Fact]
    public async Task Queue_ReportsTheBoardInTheOrderTheDispatcherWalksIt()
    {
        var h = await NewAsync();
        var filed = await h.FileAsync("story", "in the inbox", h.Inbox);
        var waiting = await h.FileAsync("story", "below the top of todo", h.Todo, rank: 2048);
        var top = await h.FileAsync("story", "top of todo", h.Todo, rank: 1024);
        var underway = await h.FileAsync("story", "underway", h.InProgress);
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Rightmost column first, then top of the column down - the scheduling
        // policy, written out rather than implied by which card came back.
        Assert.Equal(
            new[] { judged, underway, top, waiting, filed }.Select(Key),
            queue.Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_ListsEveryExpeditedCandidateBeforeEveryOtherOne()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var underway = await h.FileAsync("story", "underway", h.InProgress);
        var hurry = await h.FileAsync("bug", "the one somebody is waiting on", h.Inbox);

        await h.ExpediteAsync(hurry);

        // An expedited bug in the leftmost column, above a non-expedited story
        // in the rightmost one. Right to left is the policy; this is the one
        // thing that comes before it.
        Assert.Equal(
            new[] { hurry, judged, underway }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_ListsEveryEmergencyCandidateBeforeEveryExpeditedOneBeforeEveryOtherOne()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var underway = await h.FileAsync("story", "underway", h.InProgress);
        var hurry = await h.FileAsync("bug", "expedited, in the leftmost column", h.Inbox);
        var alarm = await h.FileAsync("bug", "emergency, further along", h.Todo);

        await h.ExpediteAsync(hurry);
        await h.EmergencyAsync(alarm);

        // Emergency before expedited before everything else, whatever column
        // each sits in - three files rather than two.
        Assert.Equal(
            new[] { alarm, hurry, judged, underway }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_ListsEveryLowCandidateAfterNormalAndBeforeEconomy()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var underway = await h.FileAsync("story", "underway", h.InProgress);
        var hurry = await h.FileAsync("bug", "expedited, in the leftmost column", h.Inbox);
        var alarm = await h.FileAsync("bug", "emergency, further along", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, in the leftmost column", h.Inbox);
        var thrifty = await h.FileAsync("bug", "economy, in the leftmost column", h.Inbox);

        await h.ExpediteAsync(hurry);
        await h.EmergencyAsync(alarm);
        await h.LowAsync(unhurried);
        await h.EconomyAsync(thrifty);

        // Emergency, then expedited, then everything else, then low, then
        // economy last of all - a fifth tier rather than four.
        Assert.Equal(
            new[] { alarm, hurry, judged, underway, unhurried, thrifty }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    // ---- A tranche is parked while a higher one has clear work (HA-239) ----

    [Fact]
    public async Task Queue_ParksAClearEconomyCandidateBehindAClearNormalOne()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, clear", h.Todo);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // The normal candidate is the one a pass would actually dispatch -
        // the park can only fold rows next was never going to reach.
        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            $"{Key(normal)} ranks normal and is clear - nothing at economy is picked up while higher-ranking work is available",
            queue.Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(BlockedKinds.Turn, queue.Single(e => e.Issue.Key == Key(thrifty)).BlockedKind);
    }

    [Fact]
    public async Task Queue_ParksEveryTierBelowAClearExpeditedCandidate()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var hurry = await h.FileAsync("bug", "expedited, clear", h.Todo);
        await h.ExpediteAsync(hurry);
        var normal = await h.FileAsync("bug", "normal, otherwise clear", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, otherwise clear", h.Todo);
        await h.LowAsync(unhurried);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Every tier strictly below expedited, carrying the identical
        // sentence - naming the expedited row, not an immediate neighbour.
        string Sentence(string level) =>
            $"{Key(hurry)} ranks expedited and is clear - nothing at {level} is picked up while higher-ranking work is available";
        Assert.Equal(Sentence("normal"), queue.Single(e => e.Issue.Key == Key(normal)).Blocked);
        Assert.Equal(Sentence("low"), queue.Single(e => e.Issue.Key == Key(unhurried)).Blocked);
        Assert.Equal(Sentence("economy"), queue.Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task AnEmergencyCandidate_IsNeverParked()
    {
        var h = await NewAsync();
        var alarm = await h.FileAsync("bug", "emergency, clear", h.Todo);
        await h.EmergencyAsync(alarm);
        var hurry = await h.FileAsync("bug", "expedited, clear", h.Todo);
        await h.ExpediteAsync(hurry);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Nothing is ever above emergency to park it; expedited, one tier
        // down, is parked by it - both directions of the same boundary.
        Assert.Null(queue.Single(e => e.Issue.Key == Key(alarm)).Blocked);
        Assert.Equal(
            $"{Key(alarm)} ranks emergency and is clear - nothing at expedited is picked up while higher-ranking work is available",
            queue.Single(e => e.Issue.Key == Key(hurry)).Blocked);
    }

    [Fact]
    public async Task AnAlreadyBlockedLowerTierRow_KeepsItsOwnSentence()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.FileAsync("bug", "normal, clear", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, already folded", h.Inbox);
        await h.LowAsync(unhurried);

        // Ahead of pace on every window, so low's own gate clears and does
        // not mask the fold this test means to exercise.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // h.Inbox has no playbook into h.Todo, so this row is already folded
        // for a reason that has nothing to do with tier order - the override
        // only ever replaces a null, never a fold that already exists.
        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Contains("no playbook covers", queue.Single(e => e.Issue.Key == Key(unhurried)).Blocked);
    }

    [Fact]
    public async Task AnExpressEconomyIssueBehindAClearNormalRow_IsStillHoppedAndNeverParked()
    {
        var h = await NewAsync();
        await h.FileAsync("bug", "normal, clear", h.Todo);
        var thrifty = await h.FileAsync("story", "economy, express", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.ExpressAsync(thrifty);
        await h.TickExpressSkipsAsync(h.Todo);

        var row = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty));
        Assert.True(row.Hop);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task AClearHopInAHigherTier_StillParksTheTiersBelowIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var hop = await h.FileAsync("story", "normal, hopped", h.Todo);
        await h.ExpressAsync(hop);
        await h.TickExpressSkipsAsync(h.Todo);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var hopRow = queue.Single(e => e.Issue.Key == Key(hop));
        Assert.True(hopRow.Hop);
        Assert.Null(hopRow.Blocked);

        // The row that parks need not itself spawn a session.
        Assert.Equal(
            $"{Key(hop)} ranks normal and is clear - nothing at economy is picked up while higher-ranking work is available",
            queue.Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task NamedDispatch_OnAParkedEconomyIssue_AnswersItAnyway()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.FileAsync("bug", "normal, clear", h.Todo);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // work/{key} never scans, so the park - a fact about the walk -
        // never applies: a person naming a ticket is never told "parked".
        Assert.Null(Value(await h.Work.GetWork(Key(thrifty), null, default)).Blocked);
    }

    // ---- A tranche is parked only while a higher one is clear (HA-313) ----
    //
    // A fold parks nothing, however it folds the row that carries it: a live
    // claim, a running build, an unmet dependency, open children, a full WIP
    // section, a future ready date, a sibling in flight - every one of these
    // can stand for days, and a tier parked behind it would be a tier that
    // never runs. Only a row with no fold at all - clear - parks the tiers
    // below it, and that park disappears the moment the row stops being
    // clear (because it is claimed) rather than the moment it starts (because
    // it is folded).

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowALiveClaimHolds()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, somebody else's claim", h.Todo);
        await h.ClaimAsync(normal, by: "Someone else");
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWithARunningBuild()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.ConflictPlaybookAsync();
        var normal = await h.FileAsync("story", "normal, build running", h.Review);
        await h.VerdictAsync(normal, MergeVerdicts.Clean);
        await h.BuildAsync(normal, BuildVerdicts.Pending);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWithAnUnmetDependency()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        // Paused so this row is judged in the paused tier, last of all, and
        // never competes with "normal" for the one slot the normal tier's
        // own walk remembers - only whether it is done is what the
        // dependency itself reads.
        var blocker = await h.FileAsync("story", "not done yet", h.Review);
        await h.PauseAsync(blocker);
        var normal = await h.FileAsync("story", "normal, waiting on it", h.Todo);
        await h.DependsAsync(normal, blocker);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWhoseChildrenAreTheWork()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("story", "normal, its children are the work", h.InProgress);
        // Claimed, so the open child that folds its parent is not itself a
        // second, clear normal-tier candidate - the fold under test is the
        // parent's, not a second row this test did not mean to add.
        var child = await h.FileAsync("task", "not started", h.Todo, parentId: normal.Id);
        await h.ClaimAsync(child);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindAnEpicWithAnOpenChild()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "normal, its only child is not done", h.InProgress);
        // Claimed, so the open child is folded rather than a second, clear
        // normal-tier candidate of its own - this test is about the epic's
        // own fold, not a second row it did not mean to add.
        var child = await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);
        await h.ClaimAsync(child);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // The operator's reported case: a normal epic standing in the WIP
        // section with an open child used to park economy, and low, for as
        // long as the epic runs - days. It parks nothing now, so the second
        // assertion is the one that matters: next answers the low tranche
        // rather than idling behind an epic that is not itself the work.
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowHeldByAFullWipSection()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.WipAsync(1, h.InProgress, h.Review);
        // Already inside the section, so none of HA-313's own-tier rules
        // touch it - it is the thing the normal row below is folded behind,
        // not a second candidate at its own tier.
        var occupant = await h.FileAsync("story", "already inside", h.InProgress, rank: 256);
        await h.ClaimAsync(occupant);
        var normal = await h.FileAsync("story", "normal, no room", h.Todo, rank: 1024);
        // A task - the WIP slice above counts only stories and bugs, so this
        // is never folded by the section itself, and the only fold it could
        // carry is the park the normal row above it no longer gives it.
        var thrifty = await h.FileAsync("task", "economy, otherwise clear", h.Todo, rank: 2048);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWithAReadyDateInTheFuture()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, not ready yet", h.Todo, readyAt: Now.AddDays(3));
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWithASiblingInFlight()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        await h.OnePrAsync(parent, true);
        // Claimed, so the sibling already pulled through is folded rather
        // than a second, clear normal-tier candidate of its own - this test
        // is about the family's own folds, not a third row it did not mean
        // to add.
        var inFlight = await h.FileAsync("task", "already pulled through", h.InProgress, parentId: parent.Id);
        await h.ClaimAsync(inFlight);
        await h.FileAsync("task", "normal, a sibling is in flight", h.Inbox, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Inbox);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // Whichever of the family's own folds the walk reaches first - the
        // parent's open children, or the sibling pulled past the one that
        // would otherwise be pulled - a fold parks nothing, so economy runs
        // regardless of which one it is.
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWithAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, waiting on an answer", h.Todo);
        await h.AskAsync(normal, "which way?");
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // Nothing the board does answers a question - only a person - so it
        // parks nothing.
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowAssignedToAPerson()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var ada = h.Actors.AddPerson("Ada");
        var normal = await h.FileAsync("bug", "normal, Ada's", h.Todo);
        await h.AssignAsync(normal, personId: ada.Id);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindAChildlessTopLevelEpic()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E, nothing filed under it", h.Todo);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(
            FamilyGate.NothingUnder,
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic)).Blocked);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowNoPlaybookCovers()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        // h.Inbox has no playbook into h.Todo - see AnAlreadyBlockedLowerTierRow_KeepsItsOwnSentence.
        var normal = await h.FileAsync("bug", "normal, nowhere a playbook covers", h.Inbox);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Contains(
            "no playbook covers",
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(normal)).Blocked);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindANormalRowWhoseBranchMergesCleanly()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.ConflictPlaybookAsync();
        var normal = await h.FileAsync("story", "normal, nothing for an agent to do", h.Review);
        await h.VerdictAsync(normal, MergeVerdicts.Clean);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // Most rows in review read this way, and if it parked, one pull
        // request awaiting the operator would stop the whole board below
        // normal.
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task Queue_DoesNotParkAClearEconomyCandidateBehindAChildlessEpicWithNothingFiledUnderIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "nothing under it yet", h.InProgress);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(
            FamilyGate.NothingUnder,
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic)).Blocked);
    }

    [Fact]
    public async Task AFoldedLowerTierRow_KeepsItsOwnSentenceRatherThanThePark()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.FileAsync("bug", "normal, clear", h.Todo);
        var blocker = await h.FileAsync("story", "not done yet", h.Review);
        await h.PauseAsync(blocker);
        var thrifty = await h.FileAsync("story", "economy, waiting on a dependency", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.DependsAsync(thrifty, blocker);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // The park only ever replaces a null - a row already folded, for
        // whatever reason, keeps the sentence that fold gives it regardless
        // of what is clear above it.
        Assert.Contains(
            "is not done",
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
    }

    [Fact]
    public async Task Queue_AFoldedExpeditedRowParksNothingBelowIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var hurry = await h.FileAsync("bug", "expedited, somebody else's claim", h.Todo);
        await h.ExpediteAsync(hurry);
        await h.ClaimAsync(hurry, by: "Someone else");
        var normal = await h.FileAsync("bug", "normal, otherwise clear", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, otherwise clear", h.Todo);
        await h.LowAsync(unhurried);
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // A folded expedited row parks nothing: normal is the first clear
        // row the walk sees, and is itself the only thing it parks.
        Assert.Null(queue.Single(e => e.Issue.Key == Key(normal)).Blocked);
        Assert.Equal(
            $"{Key(normal)} ranks normal and is clear - nothing at low is picked up while higher-ranking work is available",
            queue.Single(e => e.Issue.Key == Key(unhurried)).Blocked);
        Assert.Equal(
            $"{Key(normal)} ranks normal and is clear - nothing at economy is picked up while higher-ranking work is available",
            queue.Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- asRunner ----

    /// <summary>
    /// The runner's row carries a repository (<c>https://example.com/o/other</c>)
    /// that is not the one the expedited issue's own project needs - so the
    /// declared and undeclared readings of the very same board disagree about
    /// which row is clear, and the disagreement is the proof that
    /// <c>asRunner</c> is the one walk read a second way rather than a second
    /// walk that happens to agree with it today.
    /// </summary>
    [Fact]
    public async Task Queue_AsRunner_AnswersTheNamedRowsDeclaration()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var hurry = await h.FileAsync("bug", "expedited, bound to the project's own repo", h.Todo, rank: 1024);
        await h.ExpediteAsync(hurry);

        // A second project, bound to the repository this runner actually
        // holds - so its issue is the one the asRunner reading can reach and
        // the undeclared reading has no reason to treat any differently.
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var (otherCanonical, _) = RemoteIdentity.Canonical("https://example.com/o/other");
        h.Db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = other.Id,
            Remote = "https://example.com/o/other",
            Canonical = otherCanonical!,
            SortOrder = 0,
            CreatedAt = Now,
        });
        var normal = new EfHatchIssue
        {
            ProjectId = other.Id,
            Number = 1,
            Type = "bug",
            Title = "normal, bound to the runner's own repo",
            Description = "",
            StatusId = h.Todo,
            Rank = 2048,
            CreatedBy = "operator",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        h.Db.Issues.Add(normal);
        await h.Db.SaveChangesAsync();
        var otherKey = IssueKey.Format("OTH", 1);

        const string runnerName = "host:/checkout";
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = runnerName,
            Kind = EfHatchRunner.LoopKind,
            FirstSeenAt = Now,
            LastSeenAt = Now,
            State = EfHatchRunner.Running,
            Remotes = "https://example.com/o/other",
            Clones = false,
            Standing = false,
        });
        await h.Db.SaveChangesAsync();

        // Undeclared: nothing is folded by repository at all, so the
        // expedited row is clear outright and parks the normal one behind it.
        var undeclared = Value(await h.Work.GetQueue(0, null, default));
        Assert.Null(undeclared.Single(e => e.Issue.Key == Key(hurry)).Blocked);
        Assert.Equal(
            $"{Key(hurry)} ranks expedited and is clear - nothing at normal is picked up while higher-ranking work is available",
            undeclared.Single(e => e.Issue.Key == otherKey).Blocked);

        // asRunner: the row's own repository is declared, so the expedited
        // row - bound to a checkout this runner lacks - folds by it instead,
        // and the park rule costs nothing: the normal row, bound to the
        // repository this runner actually holds, reads clear on its own.
        var asRunner = Value(await h.Work.GetQueue(0, null, null, null, null, false, default, runnerName));
        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            asRunner.Single(e => e.Issue.Key == Key(hurry)).Blocked);
        Assert.Null(asRunner.Single(e => e.Issue.Key == otherKey).Blocked);

        // The same walk, read two ways: declaring the row's own fields
        // directly answers pointwise identically to naming the row.
        var declaredDirectly = Value(await h.Work.GetQueue(
            0, null, ["https://example.com/o/other"], false, false, false, default));
        Assert.Equal(
            asRunner.Select(e => (e.Issue.Key, e.Blocked)),
            declaredDirectly.Select(e => (e.Issue.Key, e.Blocked)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Queue_AsRunnerNamingNoLiveRow_Is400(bool agedOut)
    {
        var h = await NewAsync();
        await h.FileAsync("story", "clear", h.Todo);

        if (agedOut)
        {
            // Outside Runners.DropBefore's horizon (two hours): the row
            // exists, and reads exactly as if it did not.
            h.Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = "host:/checkout",
                Kind = EfHatchRunner.LoopKind,
                FirstSeenAt = Now - TimeSpan.FromHours(4),
                LastSeenAt = Now - TimeSpan.FromHours(3),
                State = EfHatchRunner.Running,
            });
            await h.Db.SaveChangesAsync();
        }

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetQueue(0, null, null, null, null, false, default, "host:/checkout")).Result);

        Assert.Equal("there is no runner named host:/checkout", refused.Value);
    }

    [Theory]
    [InlineData("remote")]
    [InlineData("standing")]
    [InlineData("clones")]
    [InlineData("mine")]
    [InlineData("ancestorKey")]
    public async Task Queue_AsRunnerGivenWithASecondDeclaration_Is400(string which)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "clear", h.Todo);

        const string runnerName = "host:/checkout";
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = runnerName,
            Kind = EfHatchRunner.LoopKind,
            FirstSeenAt = Now,
            LastSeenAt = Now,
            State = EfHatchRunner.Running,
        });
        await h.Db.SaveChangesAsync();

        var call = which switch
        {
            "remote" => h.Work.GetQueue(0, null, ["https://example.com/o/r"], null, null, false, default, runnerName),
            "standing" => h.Work.GetQueue(0, null, null, true, null, false, default, runnerName),
            "clones" => h.Work.GetQueue(0, null, null, null, true, false, default, runnerName),
            "mine" => h.Work.GetQueue(0, null, null, null, null, true, default, runnerName),
            "ancestorKey" => h.Work.GetQueue(0, Key(issue), null, null, null, false, default, runnerName),
            _ => throw new InvalidOperationException(which),
        };

        var refused = Assert.IsType<BadRequestObjectResult>((await call).Result);

        Assert.Equal(
            "asRunner answers off that runner's own row - remote, standing, clones, mine and " +
            "ancestorKey may not be given alongside it",
            refused.Value);
    }

    [Fact]
    public async Task Queue_AsRunner_MineNarrowsToTheRowsOwnPersonNotTheCaller()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        var ada = h.Actors.AddPerson("Ada");

        // The browser session's own identity - not the row's - to prove it
        // decides nothing here.
        h.Actors.Principal = ada;

        var nathans = await h.FileAsync("story", "Nathan's own", h.Todo, rank: 1024);
        await h.AssignAsync(nathans, personId: nathan.Id);
        var adas = await h.FileAsync("story", "Ada's own", h.Todo, rank: 2048);
        await h.AssignAsync(adas, personId: ada.Id);

        const string runnerName = "host:/checkout";
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = runnerName,
            Kind = EfHatchRunner.LoopKind,
            FirstSeenAt = Now,
            LastSeenAt = Now,
            State = EfHatchRunner.Running,
            Mine = true,
            ForPersonId = nathan.Id,
        });
        await h.Db.SaveChangesAsync();

        var queue = Value(await h.Work.GetQueue(0, null, null, null, null, false, default, runnerName));

        Assert.Null(queue.Single(e => e.Issue.Key == Key(nathans)).Blocked);
        Assert.Equal("assigned to Ada, not to you", queue.Single(e => e.Issue.Key == Key(adas)).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_MineWithNoForPersonId_Is400()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "clear", h.Todo);

        const string runnerName = "host:/checkout";
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = runnerName,
            Kind = EfHatchRunner.LoopKind,
            FirstSeenAt = Now,
            LastSeenAt = Now,
            State = EfHatchRunner.Running,
            Mine = true,
            ForPersonId = null,
        });
        await h.Db.SaveChangesAsync();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetQueue(0, null, null, null, null, false, default, runnerName)).Result);

        Assert.Equal(
            $"{runnerName} belongs to nobody, so it has no tickets of its own - an admin sets its owner on the API Keys page",
            refused.Value);
    }

    [Fact]
    public async Task Queue_AFoldedLowRowParksNothing()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var unhurried = await h.FileAsync("bug", "low, somebody else's claim", h.Todo);
        await h.LowAsync(unhurried);
        await h.ClaimAsync(unhurried, by: "Someone else");
        var thrifty = await h.FileAsync("bug", "economy, otherwise clear", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty)).Blocked);
        Assert.Equal(Key(thrifty), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AFoldedEmergencyRow_KeepsItsOwnSentenceAndParksNothingBelowIt()
    {
        var h = await NewAsync();
        var alarm = await h.FileAsync("bug", "emergency, somebody else's claim", h.Todo);
        await h.EmergencyAsync(alarm);
        await h.ClaimAsync(alarm, by: "Someone else");
        var hurry = await h.FileAsync("bug", "expedited, otherwise clear", h.Todo);
        await h.ExpediteAsync(hurry);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Nothing is ever above emergency to replace its own sentence with a
        // park sentence, and a fold - its own or anyone else's - parks
        // nothing: expedited is clear, not parked.
        Assert.Contains("is working", queue.Single(e => e.Issue.Key == Key(alarm)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(hurry)).Blocked);
        Assert.Equal(Key(hurry), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnExpressEconomyIssueBehindAFoldedNormalRow_IsClearAndStillHopped()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, somebody else's claim", h.Todo);
        await h.ClaimAsync(normal, by: "Someone else");
        var thrifty = await h.FileAsync("story", "economy, express", h.Todo);
        await h.EconomyAsync(thrifty);
        await h.ExpressAsync(thrifty);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // Passes for a second reason now, as well as the first: a hop is
        // exempt from being parked itself, and a folded normal row would
        // not park it anyway.
        var row = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(thrifty));
        Assert.True(row.Hop);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task Next_AnswersTheLowCandidateOnceTheClearNormalOneIsClaimed()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var normal = await h.FileAsync("bug", "normal, clear", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, otherwise clear", h.Todo);
        await h.LowAsync(unhurried);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // While normal is clear, low is parked and says so.
        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Equal(
            $"{Key(normal)} ranks normal and is clear - nothing at low is picked up while higher-ranking work is available",
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(unhurried)).Blocked);

        // The instant normal is claimed it is folded, not clear, and the
        // park on low is gone on the very next pass.
        await h.ClaimAsync(normal);
        Assert.Equal(Key(unhurried), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(unhurried)).Blocked);
    }

    [Fact]
    public async Task Queue_StillParksEveryTierBelowAClearNormalRowWhileAFoldedOneStandsAboveIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var claimed = await h.FileAsync("bug", "normal, somebody else's claim", h.Todo, rank: 256);
        await h.ClaimAsync(claimed, by: "Someone else");
        var clear = await h.FileAsync("bug", "normal, clear", h.Todo, rank: 512);
        var unhurried = await h.FileAsync("bug", "low, otherwise clear", h.Todo, rank: 1024);
        await h.LowAsync(unhurried);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        // The walk still finds the first clear row, not the first row: low
        // is parked naming the clear normal row, not the claimed one ahead
        // of it in walk order.
        Assert.Equal(
            $"{Key(clear)} ranks normal and is clear - nothing at low is picked up while higher-ranking work is available",
            Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(unhurried)).Blocked);
    }

    [Fact]
    public async Task Next_AnswersTheNormalCandidateOverTheLowOne()
    {
        var h = await NewAsync();
        var unhurried = await h.FileAsync("bug", "low", h.Inbox);
        var normal = await h.FileAsync("bug", "normal", h.Todo);
        await h.LowAsync(unhurried);

        // Whatever column each stands in - low never outranks a clear normal
        // candidate, because it is a fourth tier below it and not a gate.
        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Next_AnswersTheLowCandidateWhenItIsTheOnlyOne()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var unhurried = await h.FileAsync("bug", "low", h.Todo);
        await h.LowAsync(unhurried);

        // A 5-hour session window with 2 hours left - 60% elapsed - and only
        // 10% spent, well ahead of pace, so low's own gate (HA-226) clears it.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(unhurried), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- Heavy rows wait while the session window is used (HA-3560) ----

    /// <summary>A heavy row: fable at max effort, by the issue's own overrides.</summary>
    private static async Task<EfHatchIssue> FileHeavyAsync(Harness h, string title = "heavy", long rank = 1024)
    {
        var issue = await h.FileAsync("task", title, h.Todo, rank: rank);
        await h.OverrideAsync(issue, model: "fable", effort: "max");
        return issue;
    }

    [Fact]
    public async Task AHeavyRowPastTheThreshold_IsSkippedByNextForTheLightRowBelowIt()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var heavy = await FileHeavyAsync(h, rank: 1024);
        var light = await h.FileAsync("task", "light", h.Todo, rank: 2048);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 84, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(light), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var rows = Value(await h.Work.GetQueue(0, null, default));
        var held = Assert.Single(rows, r => r.Issue.Key == Key(heavy));
        Assert.Equal("saving usage: 84% of the session window used, past the 80% heavy rows wait under", held.Blocked);
        Assert.Equal(BlockedKinds.Usage, held.BlockedKind);
        Assert.False(held.Deadlocked);
        Assert.Null(Assert.Single(rows, r => r.Issue.Key == Key(light)).Blocked);
    }

    [Fact]
    public async Task AHeavyRowPastTheThreshold_WithNothingLighterBelow_Answers204()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await FileHeavyAsync(h);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 80, Now + TimeSpan.FromHours(2)));

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
    }

    [Fact]
    public async Task AHeavyRowUnderTheThreshold_IsHandedOut()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var heavy = await FileHeavyAsync(h);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 79, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(heavy), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task AHeavyRowWhoseSessionWindowHasReset_IsHandedOut()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var heavy = await FileHeavyAsync(h);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 99, Now - TimeSpan.FromMinutes(1)));

        Assert.Equal(Key(heavy), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AHeavyRowWithNoUsageReading_IsHandedOut()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var heavy = await FileHeavyAsync(h);

        Assert.Equal(Key(heavy), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task AHeavyRowOnAnOwnerlessKey_IsHandedOut()
    {
        var h = await NewAsync();
        var heavy = await FileHeavyAsync(h);

        Assert.Equal(Key(heavy), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task ALightRowPastTheThreshold_IsHandedOutAsToday()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var light = await h.FileAsync("task", "light", h.Todo);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 99, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(light), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task NamedDispatch_OnAHeldHeavyRow_ReturnsItAnyway()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var heavy = await FileHeavyAsync(h);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 99, Now + TimeSpan.FromHours(2)));

        Assert.Null(Value(await h.Work.GetWork(Key(heavy), null, default)).Blocked);
    }

    [Fact]
    public async Task TheBoardsOwnThreshold_ReachesNext()
    {
        // 60% is under the default 80, so only a threshold read from the
        // settings service holds the row - a WorkController that built its
        // Dispatch without one would hand it out.
        var h = await NewAsync(siteSettings: new StubSiteSettings(heavyRowThreshold: 50));
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await FileHeavyAsync(h);
        var light = await h.FileAsync("task", "light", h.Todo, rank: 2048);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 60, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(light), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Contains("past the 50% heavy rows wait under", Value(await h.Work.GetQueue(0, null, default)).First().Blocked);
    }

    // ---- Economy's own pace gate (HA-209) ----

    [Fact]
    public async Task AnEconomyCandidateAheadOnEveryWindow_IsAnsweredByNextAndCarriesTheClearNote()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "thrifty", h.Todo);
        await h.EconomyAsync(issue);

        // A 5-hour session window with 2 hours left - 60% elapsed - and only
        // 10% spent, 50 points ahead of pace.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(row.Blocked);
        Assert.Contains("50", row.ClearNote);
    }

    [Fact]
    public async Task AnEconomyCandidateBehindPaceOnOneWindow_Answers204AndQueueCarriesTheNumbers()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "thrifty", h.Todo);
        await h.EconomyAsync(issue);

        // Same window - 60% elapsed - but 51% spent: one point short of the
        // 10-point reserve.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 51, Now + TimeSpan.FromHours(2)));

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Contains("51%", row.Blocked);
        Assert.Contains("60%", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task AnEconomyCandidateWithNoUsageReadingAtAll_IsFoldedWithThatSentence()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "thrifty", h.Todo);
        await h.EconomyAsync(issue);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.Contains("no usage reading", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task AnEconomyCandidateOnAnOwnerlessKey_IsFoldedWithThatSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("bug", "thrifty", h.Todo);
        await h.EconomyAsync(issue);

        // No Principal set on the directory at all - the key belongs to nobody.
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.Contains("belongs to nobody", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task NamedDispatch_OnABehindPaceEconomyIssue_ReturnsItAnyway()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "thrifty", h.Todo);
        await h.EconomyAsync(issue);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 51, Now + TimeSpan.FromHours(2)));

        // work/{key} never scans, so the gate - a loop policy - never applies.
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task AnExpressEconomyIssueBehindPace_IsClearAndStillHopped()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("story", "thrifty, carried across", h.Todo);
        await h.EconomyAsync(issue);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 51, Now + TimeSpan.FromHours(2)));

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(row.Blocked);
        Assert.True(row.Hop);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);
    }

    // ---- Low's own pace gate (HA-226) ----

    [Fact]
    public async Task ALowCandidateAheadOnTheSessionWindow_IsAnsweredByNextAndCarriesTheClearNote()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "unhurried", h.Todo);
        await h.LowAsync(issue);

        // A 5-hour session window with 2 hours left - 60% elapsed - and only
        // 10% spent, 50 points ahead of pace.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 10, Now + TimeSpan.FromHours(2)));

        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(row.Blocked);
        Assert.Contains("50", row.ClearNote);
    }

    [Fact]
    public async Task ALowCandidateOnePointBehindOnTheSessionWindow_Answers204AndQueueCarriesTheNumbers()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "unhurried", h.Todo);
        await h.LowAsync(issue);

        // Same window - 60% elapsed - but 61% spent: low holds nothing in
        // reserve, so a margin of -1 is the first point that reads behind.
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 61, Now + TimeSpan.FromHours(2)));

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Contains("61%", row.Blocked);
        Assert.Contains("60%", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task ALowCandidateWithNoUsageReadingAtAll_IsFoldedWithThatSentence()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "unhurried", h.Todo);
        await h.LowAsync(issue);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.Contains("no usage reading", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task ALowCandidateOnAnOwnerlessKey_IsFoldedWithThatSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("bug", "unhurried", h.Todo);
        await h.LowAsync(issue);

        // No Principal set on the directory at all - the key belongs to nobody.
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.Contains("belongs to nobody", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task NamedDispatch_OnABehindPaceLowIssue_ReturnsItAnyway()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("bug", "unhurried", h.Todo);
        await h.LowAsync(issue);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 61, Now + TimeSpan.FromHours(2)));

        // work/{key} never scans, so the gate - a loop policy - never applies.
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task AnExpressLowIssueBehindPace_IsClearAndStillHopped()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var issue = await h.FileAsync("story", "unhurried, carried across", h.Todo);
        await h.LowAsync(issue);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.SeedUsageAsync(nathan.Id, Now, ("session", 61, Now + TimeSpan.FromHours(2)));

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(row.Blocked);
        Assert.True(row.Hop);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task Queue_ListsATaskInheritingEmergencyFromItsEpicBeforeOneExpeditedOnItsOwnRow()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the emergency epic", h.Todo);
        await h.EmergencyAsync(epic);
        var inherited = await h.FileAsync("task", "inherits emergency, own row normal", h.InProgress, parentId: epic.Id);
        var hurry = await h.FileAsync("bug", "expedited on its own row, in an earlier column", h.Inbox);
        await h.ExpediteAsync(hurry);

        // Emergency - the inherited task, then the epic itself (InProgress is
        // right of Todo) - before expedited, whatever column each sits in.
        Assert.Equal(
            new[] { inherited, epic, hurry }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_KeepsTheBoardsOwnOrderInsideEachHalf()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var top = await h.FileAsync("story", "top of todo", h.Todo, rank: 1024);
        var below = await h.FileAsync("story", "below it", h.Todo, rank: 2048);
        var hurryLeft = await h.FileAsync("story", "hurried, in the inbox", h.Inbox);
        var hurryRight = await h.FileAsync("story", "hurried, further along", h.Review, rank: 2048);

        await h.ExpediteAsync(hurryLeft);
        await h.ExpediteAsync(hurryRight);

        // Rightmost column first and (Rank, Id) within a column, applied twice:
        // once to the expedited candidates and once to everything else.
        Assert.Equal(
            new[] { hurryRight, hurryLeft, judged, top, below }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task NextWork_TakesTheFirstUnblockedRowOfThatQueue()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "awaiting the operator", h.Review);
        var hurry = await h.FileAsync("story", "the hurried one", h.Todo);

        await h.ExpediteAsync(hurry);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        // Still one walk, reported and acted on. The queue expedite publishes
        // is the queue next takes.
        Assert.Equal(Key(hurry), work.Issue.Key);
        Assert.Equal(queue.First(e => e.Blocked is null).Issue.Key, work.Issue.Key);
    }

    [Fact]
    public async Task AnExpeditedIssueThatIsBlocked_IsFoldedWithTheSameSentenceAndThePassCarriesOn()
    {
        var h = await NewAsync();
        var hurried = await h.FileAsync("story", "hurried, waiting on a person", h.Todo, rank: 1024);
        var ordinary = await h.FileAsync("story", "waiting on a person", h.Todo, rank: 2048);
        var next = await h.FileAsync("story", "the one behind them", h.Todo, rank: 3072);
        await h.AskAsync(hurried, "per-node or global?");
        await h.AskAsync(ordinary, "per-node or global?");

        await h.ExpediteAsync(hurried);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Expedite carries nothing past its own reason: the row is considered
        // first, folded with exactly the sentence the same fold gives an
        // ordinary issue, and the pass goes on to the next one.
        Assert.Equal(Key(hurried), queue[0].Issue.Key);
        Assert.NotNull(queue[0].Blocked);
        Assert.Equal(queue.Single(e => e.Issue.Key == Key(ordinary)).Blocked, queue[0].Blocked);
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnEmergencyIssueThatIsBlocked_IsFoldedWithTheSameSentenceAndThePassCarriesOn()
    {
        var h = await NewAsync();
        var alarmed = await h.FileAsync("story", "emergency, waiting on a person", h.Todo, rank: 1024);
        var ordinary = await h.FileAsync("story", "waiting on a person", h.Todo, rank: 2048);
        var next = await h.FileAsync("story", "the one behind them", h.Todo, rank: 3072);
        await h.AskAsync(alarmed, "per-node or global?");
        await h.AskAsync(ordinary, "per-node or global?");

        await h.EmergencyAsync(alarmed);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Priority carries nothing past its own reason: the row is considered
        // first, folded with exactly the sentence the same fold gives an
        // ordinary issue, and the pass goes on to the next one.
        Assert.Equal(Key(alarmed), queue[0].Issue.Key);
        Assert.NotNull(queue[0].Blocked);
        Assert.Equal(queue.Single(e => e.Issue.Key == Key(ordinary)).Blocked, queue[0].Blocked);
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task APausedIssue_IsFoldedOnAPassWithItsOwnSentence()
    {
        var h = await NewAsync();
        var paused = await h.FileAsync("story", "set aside", h.Todo, rank: 1024);
        var next = await h.FileAsync("story", "unrelated", h.Todo, rank: 2048);
        await h.PauseAsync(paused);

        var blocked = Value(await h.Work.GetQueue(0, null, default))
            .Single(e => e.Issue.Key == Key(paused)).Blocked;
        Assert.Equal("paused - a person set it aside, and nothing picks it up until they set it back", blocked);

        // Never offered by next, and the pass carries on to the next issue.
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- HA-352: the mark ----

    [Fact]
    public async Task AHeldIssue_IsFoldedOnAPassWithItsOwnSentence()
    {
        var h = await NewAsync();
        var held = await h.FileAsync("story", "a person parked this", h.Todo, rank: 1024);
        var next = await h.FileAsync("story", "unrelated", h.Todo, rank: 2048);
        await h.HoldAsync(held);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(held));
        var blocked = entry.Blocked;
        Assert.Equal("held - a person told the loop to leave this alone until they say otherwise", blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);

        Assert.Equal(
            blocked, Value(await h.Work.GetWork(Key(held), null, default)).Blocked);

        // Never offered by next, and the pass carries on to the next issue.
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnIssueStalled14MinutesAgo_IsFolded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "stalled recently", h.Todo);
        await h.StallAsync(issue, Now, "left a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(14));

        Assert.Contains("stalled", Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task AnIssueStalled16MinutesAgo_IsClear()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "stalled a while ago", h.Todo);
        await h.StallAsync(issue, Now, "left a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(16));

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task AStallResumeMinutesOfZero_NeverResumesUnattended()
    {
        var h = await NewAsync(claims: TestClaims.With(stallResumeMinutes: 0));
        var issue = await h.FileAsync("task", "marked on a board that never resumes", h.Todo);
        await h.StallAsync(issue, Now, "a half-finished merge");

        h.Time.Advance(TimeSpan.FromDays(1));

        Assert.Contains(
            "this board never resumes a marked ticket unattended",
            Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
        Assert.Equal(BlockedKinds.Person, Only(await h.Work.GetQueue(0, null, default)).BlockedKind);
    }

    [Fact]
    public async Task Queue_NamesTheResumeOnARowClearOnlyBecauseOfIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "stalled a while ago", h.Todo);
        await h.StallAsync(issue, Now, "a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(18));

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(row.Blocked);
        Assert.Equal("it stalled 18 minutes ago and resumes itself after 15 minutes", row.ClearNote);
    }

    [Fact]
    public async Task Queue_AStalledRowInsideTheResumeWindow_IsFoldedAsOther()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "stalled a moment ago", h.Todo);
        await h.StallAsync(issue, Now, "a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(5));

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.StartsWith("stalled 5 minutes ago", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task AnIssueAtTheStallResumeLimit_IsFolded_NotResumed()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "stalled three times in a row", h.Todo);
        await Released(h, issue, Now, ClaimOutcomes.Dropped);
        await Released(h, issue, Now.AddMinutes(1), ClaimOutcomes.Dropped);
        await Released(h, issue, Now.AddMinutes(2), ClaimOutcomes.Dropped);
        await h.StallAsync(issue, Now.AddMinutes(2), "a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(20));

        var blocked = Value(await h.Work.GetWork(Key(issue), null, default)).Blocked;
        Assert.Contains("stalled 3 times in a row", blocked);
        Assert.Contains("held for a person now", blocked);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(blocked, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task NamedWorkAndTheScan_AgreeOnAStalledIssuesVerdict()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "marked", h.Todo);
        await h.StallAsync(issue, Now, "a half-finished merge");

        h.Time.Advance(TimeSpan.FromMinutes(5));

        var named = Value(await h.Work.GetWork(Key(issue), null, default)).Blocked;
        var scanned = Only(await h.Work.GetQueue(0, null, default)).Blocked;

        Assert.NotNull(named);
        Assert.Equal(named, scanned);
    }

    [Fact]
    public async Task APausedIssue_NamedDirectly_IsRefusedWithTheSameSentence()
    {
        var h = await NewAsync();
        var paused = await h.FileAsync("story", "set aside", h.Todo);
        await h.PauseAsync(paused);

        Assert.Equal(
            "paused - a person set it aside, and nothing picks it up until they set it back",
            Value(await h.Work.GetWork(Key(paused), null, default)).Blocked);
    }

    [Fact]
    public async Task AStoryUnderAPausedEpic_IsFoldedNamingTheEpic_AndAnExpeditedTaskUnderItIsNot()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "set aside for now", h.Todo);
        await h.PauseAsync(epic);
        var story = await h.FileAsync("story", "inherits the pause", h.InProgress, parentId: epic.Id);
        var task = await h.FileAsync("task", "its own level wins", h.InProgress, parentId: story.Id);
        await h.ExpediteAsync(task);

        Assert.Equal(
            $"paused from {Key(epic)} - a person set it aside, and nothing picks it up until they set it back",
            Value(await h.Work.GetWork(Key(story), null, default)).Blocked);

        // The task's own expedited level is nearer than the epic's paused one,
        // so it is not folded by it at all - reached in the expedited walk.
        Assert.Equal(Key(task), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    // ---- HA-2515: human work - a person's own, and no runner picks it up ----

    [Fact]
    public async Task AHumanIssue_IsFoldedOnAPassWithItsOwnSentence()
    {
        var h = await NewAsync();
        var human = await h.FileAsync("story", "a person does this one", h.Todo, rank: 1024);
        var next = await h.FileAsync("story", "unrelated", h.Todo, rank: 2048);
        await h.HumanWorkAsync(human, true);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(human));
        Assert.Equal("human work - a person does this one, and no runner picks it up", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);

        Assert.Equal(entry.Blocked, Value(await h.Work.GetWork(Key(human), null, default)).Blocked);

        // Never offered by next, and the pass carries on to the next issue.
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AStoryUnderAHumanEpic_IsFoldedNamingTheEpic()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "a person works this epic", h.Todo);
        await h.HumanWorkAsync(epic, true);
        var story = await h.FileAsync("story", "inherits the override", h.InProgress, parentId: epic.Id);

        Assert.Equal(
            $"human work from {Key(epic)} - a person does this one, and no runner picks it up",
            Value(await h.Work.GetWork(Key(story), null, default)).Blocked);
    }

    [Fact]
    public async Task AnAgentTaskUnderAHumanEpic_DispatchesNormally()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "a person works this epic", h.Todo);
        await h.HumanWorkAsync(epic, true);
        var story = await h.FileAsync("story", "inherits the override", h.InProgress, parentId: epic.Id);
        var task = await h.FileAsync("task", "opts back out", h.Todo, parentId: story.Id);
        await h.HumanWorkAsync(task, false);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Blocked);
        Assert.Equal(Key(task), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AHumanIssue_InATickedColumn_IsNotHopped()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a person works this one, would otherwise be carried on", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.HumanWorkAsync(issue, true);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("human work - a person does this one, and no runner picks it up", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    private const string LocalSentence = "worked locally - somebody is working this outside the runners, and no runner picks it up";

    [Fact]
    public async Task ALocalIssue_IsFoldedOnAPassWithItsOwnSentence()
    {
        var h = await NewAsync();
        var local = await h.FileAsync("story", "somebody works this one on their machine", h.Todo, rank: 1024);
        var next = await h.FileAsync("story", "unrelated", h.Todo, rank: 2048);
        await h.HumanWorkAsync(local, true, local: true);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(local));
        Assert.Equal(LocalSentence, entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);

        Assert.Equal(LocalSentence, Value(await h.Work.GetWork(Key(local), null, default)).Blocked);

        // Never offered by next, and the pass carries on to the next issue.
        Assert.Equal(Key(next), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AStoryUnderALocalEpic_IsFoldedNamingTheEpic()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "somebody works this epic locally", h.Todo);
        await h.HumanWorkAsync(epic, true, local: true);
        var story = await h.FileAsync("story", "inherits the override", h.InProgress, parentId: epic.Id);

        Assert.Equal(
            $"worked locally from {Key(epic)} - somebody is working this outside the runners, and no runner picks it up",
            Value(await h.Work.GetWork(Key(story), null, default)).Blocked);
    }

    [Fact]
    public async Task AnAgentTaskUnderALocalEpic_DispatchesNormally()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "somebody works this epic locally", h.Todo);
        await h.HumanWorkAsync(epic, true, local: true);
        var story = await h.FileAsync("story", "inherits the override", h.InProgress, parentId: epic.Id);
        var task = await h.FileAsync("task", "opts back out", h.Todo, parentId: story.Id);
        await h.HumanWorkAsync(task, false);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Blocked);
        Assert.Equal(Key(task), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AHumanTaskUnderALocalEpic_KeepsTheHumanSentence()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "somebody works this epic locally", h.Todo);
        await h.HumanWorkAsync(epic, true, local: true);
        var story = await h.FileAsync("story", "a person's own", h.InProgress, parentId: epic.Id);
        await h.HumanWorkAsync(story, true);

        Assert.Equal(
            "human work - a person does this one, and no runner picks it up",
            Value(await h.Work.GetWork(Key(story), null, default)).Blocked);
    }

    [Fact]
    public async Task ALocalIssue_InATickedColumn_IsNotHopped()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "worked locally, would otherwise be carried on", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.HumanWorkAsync(issue, true, local: true);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(LocalSentence, entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task Queue_LeavesOutTheColumnsWithNowhereToGo_AndListsReview()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "shipped", h.Done);
        var live = await h.FileAsync("story", "still going", h.Todo);
        var up = await h.FileAsync("story", "up for review", h.Review);

        // Done is terminal, so the dispatcher never reaches it. An issue it
        // never reaches is not one the pass skipped, and shipped work is not a
        // backlog. Review has somewhere to go - itself - so its issues are
        // listed, each either a conflict to fix or a row saying why not.
        Assert.Equal(
            [Key(up), Key(live)],
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    /// <summary>
    /// Nothing comes off the shelf on a pass's say-so. The refusal names the
    /// column rather than saying "there is nowhere for this to go", which is
    /// true of a deferred column and no use to anybody reading a queue.
    /// </summary>
    [Fact]
    public async Task Queue_FoldsPastAShelvedIssueAndSaysWhy()
    {
        var h = await NewAsync();
        var parked = await h.FileAsync("story", "not now", h.Shelved);

        var entry = Value(await h.Work.GetQueue(0, null, default)).SingleOrDefault(e => e.Issue.Key == Key(parked));

        // Either it is not in the queue at all, or it is there refused - both
        // are "nothing is dispatched from here", and only the second has a
        // sentence to check.
        if (entry is not null) Assert.Contains("deferred", entry.Blocked);

        Assert.DoesNotContain(
            Key(parked),
            Value(await h.Work.GetQueue(0, null, default)).Where(e => e.Blocked is null).Select(e => e.Issue.Key));
    }

    /// <summary>
    /// Named by hand rather than found by a scan, which is the path that hands
    /// out an actual refusal to read - and the one somebody hits when they
    /// wonder why the loop is ignoring a ticket they parked last week.
    /// </summary>
    [Fact]
    public async Task Work_RefusesAShelvedIssueByName()
    {
        var h = await NewAsync();
        var parked = await h.FileAsync("story", "not now", h.Shelved);

        var work = Value(await h.Work.GetWork(Key(parked), null, default));

        Assert.Contains("deferred", work.Blocked);
    }

    /// <summary>
    /// The board closes over the gap. "In progress" advances into review even
    /// though a deferred column is sorted between them, which is the whole of
    /// why the geometry is measured off the drawn columns.
    /// </summary>
    [Fact]
    public async Task Queue_AdvancesPastADeferredColumnRatherThanIntoIt()
    {
        var h = await NewAsync();
        var live = await h.FileAsync("story", "being written", h.InProgress);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(Key(live), entry.Issue.Key);
        Assert.Equal(h.Review, entry.ToStatus?.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task Queue_FirstClearEntryIsWhatNextReturns()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "awaiting the operator", h.Review);
        await h.FileAsync("epic", "not workable until the soak test ends", h.Todo, rank: 1024, readyAt: Now.AddDays(3));
        await h.FileAsync("story", "waiting on a renewal", h.Todo, rank: 2048, readyAt: Now.AddDays(3));
        await h.FileAsync("story", "the one it should take", h.Todo, rank: 3072);
        await h.FileAsync("story", "below it", h.Todo, rank: 4096);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        // The property the endpoint exists for: one walk, reported and acted
        // on. Two loops that could disagree about the order of the board is
        // precisely the bug the scan is here to expose.
        Assert.Equal(queue.First(e => e.Blocked is null).Issue.Key, work.Issue.Key);
    }

    [Fact]
    public async Task Queue_AgreesWithNextWhenThereIsNothingToDo()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "awaiting the operator", h.Review);
        var asked = await h.FileAsync("story", "waiting on a person", h.Todo);
        await h.AskAsync(asked, "per-node or global?");

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.All(queue, e => Assert.NotNull(e.Blocked));
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
    }

    [Fact]
    public async Task Queue_OnAnEmptyBoardIsEmptyRatherThanRefused()
    {
        var h = await NewAsync();

        Assert.Empty(Value(await h.Work.GetQueue(0, null, default)));
    }

    // ---- ...and every fold it makes, named ----

    [Fact]
    public async Task Queue_NamesAReadyDateThatHasNotArrived()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "waiting on a renewal", h.Todo, readyAt: Now.AddDays(3));

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Contains("not workable until", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task Queue_NamesAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Todo);
        await h.AskAsync(issue, "how should retries be scoped?");

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Contains("unanswered question", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task Queue_NamesTheUnfinishedWorkAnIssueWaitsOn()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);

        var row = Value(await h.Work.GetQueue(0, null, default))
            .Single(e => e.Issue.Key == Key(second));

        Assert.Equal(
            $"{Key(first)} is not done, and this cannot be implemented until it is",
            row.Blocked);
        Assert.Equal(BlockedKinds.Dependency, row.BlockedKind);
    }

    [Fact]
    public async Task Queue_NamesARepositoryTheRunnerLacks()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.FileAsync("story", "bound elsewhere", h.Todo);

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Only(await h.Work.GetQueue(0, null, standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Queue_NamesTheAncestorHoldingTheEdge()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);
        var task = await h.FileAsync("task", "a piece of phase two", h.Todo, parentId: second.Id);

        var blocked = Value(await h.Work.GetQueue(0, null, default))
            .Single(e => e.Issue.Key == Key(task)).Blocked;

        // Whose edge it is matters to whoever reads the queue: the fix is on
        // the story, not on the task in front of them.
        Assert.Equal(
            $"{Key(first)} is not done, and {Key(second)} above this cannot be implemented until it is",
            blocked);
    }

    [Fact]
    public async Task Queue_NamesAColumnAndTypeNoPlaybookCovers()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "somebody's paragraph", h.Inbox);

        // Nothing in the seeded matrix speaks for inbox to todo here, which is
        // the difference between "no work left" and "no instructions left" -
        // and a loop that could not tell them apart would report a finished
        // board every night.
        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("no playbook covers \"inbox\" to \"todo\" for a story - add one on the Playbooks page", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task Queue_FoldsATypeOnlyWhereNoPlaybookCoversIt()
    {
        var h = await NewAsync();
        await h.FileAsync("epic", "somebody's paragraph", h.Inbox);

        var blocked = Only(await h.Work.GetQueue(0, null, default)).Blocked;

        // One statement of which types a move applies to, and it is the
        // playbook's. A type is a reason only where no row covers the
        // transition for it, and then the sentence names the fix rather than
        // an unwritten rule about what a run picks up.
        Assert.Equal(
            "no playbook covers \"inbox\" to \"todo\" for an epic - add one on the Playbooks page",
            blocked);
        Assert.DoesNotContain("unattended run", blocked);
    }

    [Fact]
    public async Task Queue_NamesTheNextColumnBeingTerminalForAColumnThatIsNotReview()
    {
        var h = await NewAsync();
        h.Db.AddRange(
            new EfHatchStatus { Name = "between", SortOrder = 45 },
            new EfHatchStatus { Name = "shipped", SortOrder = 50, IsTerminal = true });
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "awaiting the operator", (await h.Db.Statuses.SingleAsync(s => s.Name == "between")).Id);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("the next column is \"shipped\", and only the operator moves work there", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task Queue_SaysTheVerdictBeforeItSaysThePlaybookIsMissing()
    {
        var h = await NewAsync();
        await h.FileAsync("epic", "an epic in review", h.Review);

        // Both are true. A branch nobody has checked is the one worth
        // printing: writing a conflict playbook would not make this issue an
        // agent's to work until a runner has looked.
        Assert.Equal(
            "no runner has checked its branch against the trunk yet",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_OrdersEachColumnExactlyAsTheBoardDoes()
    {
        var h = await NewAsync();

        // Interleaved ranks and out-of-order ids across two columns, so that
        // neither the insertion order nor the id can pass for the sort.
        await h.FileAsync("story", "todo, third", h.Todo, rank: 4096);
        await h.FileAsync("story", "in progress, second", h.InProgress, rank: 2048);
        await h.FileAsync("story", "todo, first", h.Todo, rank: 1024);
        await h.FileAsync("bug", "in progress, first", h.InProgress, rank: 1024);
        await h.FileAsync("task", "todo, second", h.Todo, rank: 2048);
        await h.FileAsync("epic", "in progress, third", h.InProgress, rank: 4096);

        var board = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default));
        var queue = Value(await h.Work.GetQueue(0, null, default));

        // Per column, not flat: the board is ordered by status id and the
        // queue is walked right to left, and what agrees is the sequence
        // inside a column. BoardController serves (StatusId, Rank, Id) and the
        // scan serves (Rank, Id) per column - a card's place in the queue is
        // its place on the board, and nothing between them re-sorts.
        foreach (var column in new[] { h.Todo, h.InProgress })
            Assert.Equal(
                board.Issues.Where(c => c.StatusId == column).Select(c => c.Key),
                queue.Where(e => e.FromStatus.Id == column).Select(e => e.Issue.Key));
    }

    // ---- Tags (HA-1201) ----

    [Fact]
    public async Task Queue_NamesTheTagsTheProjectRequires()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);

        var none = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            none.Blocked);
        Assert.Equal(BlockedKinds.Other, none.BlockedKind);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises linux",
            Only(await h.Work.GetQueue(0, null, default, tag: ["linux"])).Blocked);

        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default, tag: ["macos"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos", "xcode"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos", "xcode", "linux"])).Blocked);
    }

    // ---- Tags off the calling key's config (AR-78) ----

    private static async Task ConfigureKeyTagsAsync(Harness h, params string[] tags)
    {
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig
        {
            ApiKeyId = h.Caller.Key!.Id,
            Tags = RunnerTagColumn.Write(tags),
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Queue_ACallWithAKeyAndNoTag_IsJudgedOnTheKeysConfigTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        await ConfigureKeyTagsAsync(h, "macos", "xcode");

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Queue_AKeyWithNoConfigTags_StillFoldsAsAdvertisingNone()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        await ConfigureKeyTagsAsync(h);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ACallWithNoKey_IgnoresEveryKeysConfigTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        await ConfigureKeyTagsAsync(h, "macos", "xcode");
        h.Caller.Key = null;

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ACallWithNoKeyAndNoTag_IsTheBoardsOwnScan()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var inProgress = await h.FileAsync("story", "built only on a mac", h.InProgress);
        var todo = await h.FileAsync("story", "not yet in progress", h.Todo);
        h.Caller.Key = null;

        var entries = Value(await h.Work.GetQueue(0, null, default));
        Assert.Null(entries.Single(e => e.Issue.Key == Key(inProgress)).Blocked);
        Assert.Null(entries.Single(e => e.Issue.Key == Key(todo)).Blocked);
    }

    [Fact]
    public async Task Queue_ACallWithNoKeyAndAnExplicitTag_StillFoldsOnIt()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var tagged = await h.FileAsync("story", "built only on a mac", h.InProgress);
        h.Caller.Key = null;

        Assert.Equal(
            $"{Key(tagged)} is worked only by a runner advertising macos and xcode - this runner advertises linux",
            Only(await h.Work.GetQueue(0, null, default, tag: ["linux"])).Blocked);
    }

    [Fact]
    public async Task Queue_ACallWithNoKeyAndDangerousFalse_StillFoldsOnTheFlag()
    {
        var h = await NewAsync();
        var flagged = await FileFlaggedAsync(h);
        h.Caller.Key = null;

        Assert.Equal(
            $"{Key(flagged)} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            Only(await h.Work.GetQueue(0, null, default, dangerous: false)).Blocked);
    }

    [Fact]
    public async Task Queue_ACallWithNoKey_AsksTakersOfTheTagRequiringRow()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.FileAsync("task", "built only on a mac", h.InProgress);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a, r => r.Tags = "macos\nxcode");
        await AddLoopRunnerAsync(h, b);
        h.Caller.Key = null;

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Equal(new[] { a }, entry.Takers);
        Assert.Equal(b, entry.Untaken!.Single().Runner);
    }

    /// <summary>
    /// HA-2792: what a takers queue costs, counted by who asked. The meter is
    /// the way a later change that removes a scan proves it did.
    /// </summary>
    [Fact]
    public async Task Queue_WithTakersAndTwoLiveRunners_CountsFourScansAllNamedQueue()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "one clear row", h.InProgress);
        await AddLoopRunnerAsync(h, RunnerName());
        await AddLoopRunnerAsync(h, RunnerName());
        h.Caller.Key = null;

        using var probe = new ScanMeterProbe();
        await h.Work.GetQueue(0, null, default, takers: true);

        // Four, each by the queue and by nobody else:
        //   1  WorkController.GetQueue's own scan, the rows it returns.
        //   2  Dispatch.TakersWithRowsAsync's undeclared scan of the whole board.
        //   3-4  Dispatch.PeerRowsAsync, one scan per live runner, so two.
        Assert.Equal(new Dictionary<string, long> { ["queue"] = 4 }, probe.Scans.ToDictionary(p => p.Key, p => p.Value));
        Assert.Equal(4, probe.Tally.Scans);
        Assert.Equal(new Dictionary<string, int> { ["queue"] = 4 }, probe.Tally.ByCaller.ToDictionary(p => p.Key, p => p.Value));

        // Trees built inside those scans are tagged queue. The controller builds
        // none of its own since HA-3890: the rows' projection reads the load's, so
        // the one tree is the load's, tagged queue.
        Assert.Equal(1, probe.TreeBuilds["queue"]);
        Assert.Equal(new[] { "queue" }, probe.TreeBuilds.Keys.Order());
    }

    [Fact]
    public async Task Next_ACallWithNoKey_AnswersForATagRequiringProject()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);

        h.Caller.Key = null;
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Work_ACallWithNoKey_CarriesNoTagSentence()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        h.Caller.Key = null;

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_AnExplicitTag_ReplacesTheKeysConfigTagsAndNeverJoinsThem()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        await ConfigureKeyTagsAsync(h, "macos", "xcode");

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises linux",
            Only(await h.Work.GetQueue(0, null, default, tag: ["linux"])).Blocked);
        Assert.NotNull(Value(await h.Work.GetWork(Key(issue), null, default, tag: ["linux"])).Blocked);
    }

    [Fact]
    public async Task Queue_AProjectRequiringNoTags_IsClearWhateverTheCallerSends()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "built anywhere", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos"])).Blocked);
    }

    [Fact]
    public async Task Queue_NamesTheTagsAColumnRequiresDirectly()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.Todo, "macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.Todo);

        var none = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            $"{Key(issue)} in todo is worked only by a runner advertising macos and xcode - this runner advertises none",
            none.Blocked);
        Assert.Equal(BlockedKinds.Other, none.BlockedKind);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos", "xcode"])).Blocked);
    }

    [Fact]
    public async Task Queue_ATagRequiringProjectsStoryInTodo_IsFoldedForATaglessCaller()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "not yet in progress", h.Todo);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos", "xcode"])).Blocked);
    }

    [Fact]
    public async Task Queue_AConflictedReviewRow_FoldsByTagsTheSameWayImplementationDoes()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, conflicted", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, tag: ["macos", "xcode"])).Blocked);
    }

    [Fact]
    public async Task Queue_ACleanReviewRow_KeepsItsOwnSentenceRatherThanTheTagFold()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, clean", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);

        var blocked = Only(await h.Work.GetQueue(0, null, default)).Blocked;
        Assert.NotNull(blocked);
        Assert.DoesNotContain("worked only by", blocked);
    }

    [Fact]
    public async Task Next_FoldsByTagsForATaglessCaller_AndAnswersForATaggedOne()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.Equal(
            Key(issue),
            Value(await h.Work.GetNextWork(0, null, null, default, tag: ["macos", "xcode"])).Issue.Key);
    }

    [Fact]
    public async Task Work_CarriesTheSameTagSentence_AndIsClearWithTheTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default, tag: ["macos", "xcode"])).Blocked);
    }

    // ---- Dangerous: ?dangerous=false is a runner that refuses flagged work ----

    private static async Task<EfHatchIssue> FileFlaggedAsync(Harness h)
    {
        var issue = await h.FileAsync("story", "load test", h.InProgress);
        issue.Dangerous = "load-tests the API";
        await h.Db.SaveChangesAsync();
        return issue;
    }

    [Fact]
    public async Task Queue_AFlaggedRow_CarriesTheDangerSentenceOnlyWhenTheRunnerRefusesDangerousWork()
    {
        var h = await NewAsync();
        var issue = await FileFlaggedAsync(h);

        var refused = Only(await h.Work.GetQueue(0, null, default, dangerous: false));
        Assert.Equal(
            $"{Key(issue)} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            refused.Blocked);
        Assert.Equal(BlockedKinds.Other, refused.BlockedKind);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, dangerous: true)).Blocked);
    }

    [Fact]
    public async Task Next_AFlaggedRow_IsNoContentWhenTheRunnerRefusesDangerousWork_AndAnswersOtherwise()
    {
        var h = await NewAsync();
        var issue = await FileFlaggedAsync(h);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default, dangerous: false)).Result);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default, dangerous: true)).Issue.Key);
    }

    [Fact]
    public async Task Work_AFlaggedRow_CarriesTheDangerSentenceOnlyWhenTheRunnerRefusesDangerousWork()
    {
        var h = await NewAsync();
        var issue = await FileFlaggedAsync(h);

        Assert.Equal(
            $"{Key(issue)} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            Value(await h.Work.GetWork(Key(issue), null, default, dangerous: false)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default, dangerous: true)).Blocked);
    }

    [Fact]
    public async Task Hop_InATagRequiringProject_WithNoTag_Is409AndWritesNoEvent()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Contains(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    [Fact]
    public async Task Hop_InATagRequiringProject_WithTheWrongTag_Is409AndWritesNoEvent()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default, tag: ["linux"]);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Contains(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises linux",
            response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    [Fact]
    public async Task Hop_InATagRequiringProject_WithTheRightTags_CarriesItAcross()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var already = await h.FileAsync("story", "already in the target column", h.InProgress, rank: 1024);
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default, tag: ["macos", "xcode"]));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.InProgress, moved.StatusId);
        Assert.Equal(h.InProgress, row.StatusId);
        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task Queue_AsRunner_FoldsByTheRowsOwnTagsRatherThanTheQueryString()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);

        h.Db.LegacyRunners.AddRange(
            new EfHatchRunner
            {
                Name = "linux-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, Tags = "linux",
            },
            new EfHatchRunner
            {
                Name = "mac-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, Tags = "macos\nxcode",
            },
            new EfHatchRunner
            {
                Name = "bare-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, Tags = null,
            });
        await h.Db.SaveChangesAsync();

        // The query string's own tags are ignored beside asRunner, even where
        // they disagree with the row's: the row's own declaration is what is read.
        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises linux",
            Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "linux-box", ["macos", "xcode"])).Blocked);

        Assert.Null(Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "mac-box")).Blocked);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "bare-box")).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_FoldsFlaggedWorkByTheRowsOwnRefusesDangerous()
    {
        var h = await NewAsync();
        var issue = await FileFlaggedAsync(h);

        h.Db.LegacyRunners.AddRange(
            new EfHatchRunner
            {
                Name = "careful-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, RefusesDangerous = true,
            },
            new EfHatchRunner
            {
                Name = "willing-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, RefusesDangerous = false,
            },
            new EfHatchRunner
            {
                Name = "silent-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, RefusesDangerous = null,
            });
        await h.Db.SaveChangesAsync();

        // The query string's own ?dangerous= is ignored beside asRunner, even
        // where it disagrees with the row: the row wins both ways.
        Assert.Equal(
            $"{Key(issue)} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "careful-box", dangerous: true)).Blocked);

        Assert.Null(Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "willing-box", dangerous: false)).Blocked);

        Assert.Null(Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "silent-box")).Blocked);
    }

    [Fact]
    public async Task Tag_WithASpaceInside_Is400OnNextQueueAndWork()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "clear", h.Todo);
        const string expected = "a tag has no space or comma inside - not \"a b\"";

        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetNextWork(0, null, null, default, tag: ["a b"])).Result).Value);
        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetQueue(0, null, default, tag: ["a b"])).Result).Value);
        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetWork(Key(issue), null, default, tag: ["a b"])).Result).Value);
    }

    [Fact]
    public async Task Tag_NineOfThem_Is400OnNextQueueAndWork()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "clear", h.Todo);
        var nine = Enumerable.Range(1, 9).Select(i => $"t{i}").ToList();
        const string expected = "a runner carries at most 8 tags";

        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetNextWork(0, null, null, default, tag: nine)).Result).Value);
        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetQueue(0, null, default, tag: nine)).Result).Value);
        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetWork(Key(issue), null, default, tag: nine)).Result).Value);
    }

    [Fact]
    public async Task Queue_ARepositoryFoldComesBeforeATagFold()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.RequireTagsAsync("macos", "xcode");
        await h.FileAsync("story", "bound elsewhere and tag-gated", h.InProgress);

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Only(await h.Work.GetQueue(0, null, standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Queue_ATagFoldedExpeditedRowParksNothingBelowIt()
    {
        var h = await NewAsync();
        // The issue's own tag, not the project's: a project's would fold the clear row below it too.
        var hurry = await h.FileAsync("bug", "expedited, tag-gated", h.InProgress);
        hurry.RunnerTags = RunnerTagColumn.Write(["macos"]);
        await h.Db.SaveChangesAsync();
        await h.ExpediteAsync(hurry);
        var normal = await h.FileAsync("bug", "normal, otherwise clear", h.Todo);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.NotNull(queue.Single(e => e.Issue.Key == Key(hurry)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(normal)).Blocked);
    }

    // ---- A project's level: expedited first, paused never (HA-2355) ----

    private const string ParkedByProject =
        "{0} is in expedited project {1} and is clear - nothing in a project at normal is picked up while an expedited project has work available";

    private const string LowParkedByNormalProject =
        "{0} is in project {1} and is clear - nothing in a project at low is picked up while another project has work available";

    private const string LowParkedByExpeditedProject =
        "{0} is in expedited project {1} and is clear - nothing in a project at low is picked up while an expedited project has work available";

    private const string ProjectPaused =
        "project {0} is paused - a person set it aside, and nothing in it picks up until they set it back";

    [Fact]
    public async Task AnExpeditedProject_IsWorkedFirst_AndTheOthersClearRowsAreParkedNamingIt()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var own = await h.FileAsync("story", "in the normal project, further along", h.InProgress);
        var theirs = await h.FileAsync("story", "in the expedited project, further left", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited, other);

        Assert.Equal(Key("OTH", theirs), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var first = queue.First(e => e.Blocked is null);
        Assert.Equal(Key("OTH", theirs), first.Issue.Key);
        Assert.Equal(ProjectPriorities.Expedited, first.ProjectPriority);

        var parked = queue.Single(e => e.Issue.Key == Key(own));
        Assert.Equal(string.Format(ParkedByProject, Key("OTH", theirs), "OTH"), parked.Blocked);
        Assert.Equal(BlockedKinds.Turn, parked.BlockedKind);
        Assert.Equal(ProjectPriorities.Normal, parked.ProjectPriority);
    }

    [Fact]
    public async Task AnExpeditedProjectsNormalRow_BeatsAnotherProjectsExpeditedRow_AndAnEmergencyBeatsBoth()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var hurried = await h.FileAsync("bug", "expedited, in the normal project", h.Review);
        await h.ExpediteAsync(hurried);
        var theirs = await h.FileAsync("story", "normal, in the expedited project", h.Inbox, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited, other);

        Assert.Equal(
            new[] { Key("OTH", theirs), Key(hurried) },
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));

        var alarm = await h.FileAsync("bug", "emergency, in the normal project", h.Todo);
        await h.EmergencyAsync(alarm);

        Assert.Equal(
            new[] { Key(alarm), Key("OTH", theirs), Key(hurried) },
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
        Assert.Equal(Key(alarm), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnExpeditedProject_ARunnerBoundElsewhere_IsHandedTheOtherProjectsClearRow()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var own = await h.FileAsync("story", "in the normal project", h.Todo);
        await h.FileAsync("story", "in the expedited project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited);

        Assert.Equal(Key(own), Value(await h.Work.GetNextWork(0, null, null, default, project: ["AER"])).Issue.Key);
        AssertNothingParked(Value(await h.Work.GetQueue(0, null, default, project: ["AER"])));
    }

    [Fact]
    public async Task AnExpeditedProject_ARunnerMissingItsTag_IsHandedTheOtherProjectsClearRow()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FileAsync("story", "in the expedited project, which needs a tag", h.InProgress);
        var theirs = await h.FileAsync("story", "in the normal project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited);
        await h.RequireTagsAsync("macos");

        Assert.Equal(Key("OTH", theirs), Value(await h.Work.GetNextWork(0, null, null, default, tag: ["linux"])).Issue.Key);
        AssertNothingParked(Value(await h.Work.GetQueue(0, null, default, tag: ["linux"])));
    }

    [Fact]
    public async Task AnExpeditedProject_ARunnerMissingADeclaredDependency_IsHandedTheOtherProjectsClearRow()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        await h.FileAsync("task", "in the expedited project, which needs dotnet 10", h.InProgress);
        var theirs = await h.FileAsync("task", "in the normal project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited);

        Assert.Equal(Key("OTH", theirs), Value(await h.Work.GetNextWork(0, null, null, default, has: ["dotnet@8"])).Issue.Key);
        AssertNothingParked(Value(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"])));
    }

    [Fact]
    public async Task ALowProject_IsWorkedLast_AndItsClearRowIsParkedNamingTheOtherProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var normal = await h.FileAsync("story", "in the normal project, further left", h.Todo);
        var low = await h.FileAsync("story", "in the low project, further along", h.InProgress, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, other);

        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var parked = queue.Single(e => e.Issue.Key == Key("OTH", low));
        Assert.Equal(string.Format(LowParkedByNormalProject, Key(normal), "AER"), parked.Blocked);
        Assert.Equal(BlockedKinds.Turn, parked.BlockedKind);
        Assert.Equal(ProjectPriorities.Low, parked.ProjectPriority);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(normal)).Blocked);
    }

    [Fact]
    public async Task ALowProject_ParkedByAnExpeditedProject_ReadsTheExpeditedSentence()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var expedited = await h.FileAsync("story", "in the expedited project", h.Todo);
        var low = await h.FileAsync("story", "in the low project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, other);

        var parked = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key("OTH", low));
        Assert.Equal(string.Format(LowParkedByExpeditedProject, Key(expedited), "AER"), parked.Blocked);
        Assert.Equal(BlockedKinds.Turn, parked.BlockedKind);
    }

    [Fact]
    public async Task ALowProjectsExpeditedIssue_WaitsBehindANormalProjectsNormalIssue()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var normal = await h.FileAsync("story", "normal, in the normal project", h.Todo);
        var hurried = await h.FileAsync("story", "expedited, in the low project", h.Todo, projectId: other);
        await h.ExpediteAsync(hurried);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, other);

        Assert.Equal(Key(normal), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal(new[] { Key(normal), Key("OTH", hurried) }, queue.Select(e => e.Issue.Key));
        Assert.Equal(string.Format(LowParkedByNormalProject, Key(normal), "AER"), queue[1].Blocked);
    }

    [Fact]
    public async Task TheQueue_ListsALowProjectsRowsAfterEveryNormalOneAndBeforeEveryPausedOne()
    {
        var h = await NewAsync();
        var low = await h.AddProjectAsync("LOW");
        var paused = await h.AddProjectAsync("PSD");
        var pausedRow = await h.FileAsync("story", "paused project, furthest right", h.InProgress, projectId: paused);
        var lowRow = await h.FileAsync("story", "low project, further right", h.InProgress, projectId: low);
        var normalRow = await h.FileAsync("story", "normal project, furthest left", h.Todo);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, low);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, paused);

        Assert.Equal(
            new[] { Key(normalRow), Key("LOW", lowRow), Key("PSD", pausedRow) },
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task ALowProject_FillsTheGaps_WhenTheOtherProjectsOnlyTicketIsClaimed()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var normal = await h.FileAsync("story", "claimed, in the normal project", h.Todo);
        var low = await h.FileAsync("story", "in the low project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, other);
        await h.ClaimAsync(normal, by: "Someone else");

        Assert.Equal(Key("OTH", low), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key("OTH", low)).Blocked);
    }

    [Fact]
    public async Task ALowProject_FillsTheGaps_WhenTheOtherProjectsTicketIsFoldedForAnOpenQuestion()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var normal = await h.FileAsync("story", "asked about, in the normal project", h.Todo);
        await h.AskAsync(normal, "which way?");
        var low = await h.FileAsync("story", "in the low project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, other);

        Assert.Equal(Key("OTH", low), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        AssertNothingParked(Value(await h.Work.GetQueue(0, null, default)));
    }

    [Fact]
    public async Task ALowProject_ARunnerBoundToItAlone_IsParkedByNothing()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FileAsync("story", "in the normal project", h.Todo, projectId: other);
        var low = await h.FileAsync("story", "in the low project", h.Todo);
        await h.SetProjectLevelAsync(ProjectPriorities.Low);

        Assert.Equal(Key(low), Value(await h.Work.GetNextWork(0, null, null, default, project: ["AER"])).Issue.Key);
        AssertNothingParked(Value(await h.Work.GetQueue(0, null, default, project: ["AER"])));
    }

    [Fact]
    public async Task AnEmergencyInALowProject_IsHandedOutBeforeAnExpeditedProjectsWork()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var expedited = await h.FileAsync("story", "in the expedited project", h.Todo, projectId: other);
        var alarm = await h.FileAsync("bug", "emergency, in the low project", h.Todo);
        await h.EmergencyAsync(alarm);
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited, other);
        await h.SetProjectLevelAsync(ProjectPriorities.Low);

        Assert.Equal(Key(alarm), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Equal(
            new[] { Key(alarm), Key("OTH", expedited) },
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task AHopInALowProject_IsStillCarriedWhileAnotherProjectHasClearWork()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.FileAsync("story", "in the normal project", h.Todo, projectId: other);
        var hop = await h.FileAsync("story", "in the low project, express", h.Todo);
        await h.ExpressAsync(hop);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.SetProjectLevelAsync(ProjectPriorities.Low);

        var row = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(hop));
        Assert.True(row.Hop);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task AProjectLevelTheWalkDoesNotKnow_IsWalkedAsNormal()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var low = await h.AddProjectAsync("LOW");
        var odd = await h.FileAsync("story", "in the project at an unknown level", h.Todo);
        var normal = await h.FileAsync("story", "in the normal project", h.Todo, projectId: other);
        var lowRow = await h.FileAsync("story", "in the low project", h.Todo, projectId: low);
        await h.SetProjectLevelAsync("urgent-ish");
        await h.SetProjectLevelAsync(ProjectPriorities.Low, low);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Null(queue.Single(e => e.Issue.Key == Key(odd)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key("OTH", normal)).Blocked);
        Assert.Equal(string.Format(LowParkedByNormalProject, Key(odd), "AER"), queue.Single(e => e.Issue.Key == Key("LOW", lowRow)).Blocked);
    }

    private static void AssertNothingParked(IReadOnlyList<QueueEntryDto> queue)
    {
        Assert.Contains(queue, e => e.Blocked is null);
        Assert.DoesNotContain(queue, e => e.BlockedKind == BlockedKinds.Turn);
    }

    [Fact]
    public async Task APausedProject_IsFoldedOnEveryReadWithTheProjectSentence()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var paused = await h.FileAsync("story", "in the paused project", h.Todo);
        var live = await h.FileAsync("story", "in the other project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused);
        var sentence = string.Format(ProjectPaused, "AER");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(paused));
        Assert.Equal(sentence, entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.Equal(Key("OTH", live), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);

        var named = Value(await h.Work.GetWork(Key(paused), null, default));
        Assert.Equal(sentence, named.Blocked);
    }

    [Fact]
    public async Task AnEmergencyInAPausedProject_IsStillFolded_AndParksNothing()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var alarm = await h.FileAsync("bug", "emergency, in the paused project", h.Todo);
        await h.EmergencyAsync(alarm);
        var live = await h.FileAsync("story", "in the other project", h.Todo, projectId: other);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal(string.Format(ProjectPaused, "AER"), queue.Single(e => e.Issue.Key == Key(alarm)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key("OTH", live)).Blocked);
    }

    [Fact]
    public async Task APausedProject_IsNotHopped()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "would otherwise be carried on", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(string.Format(ProjectPaused, "AER"), entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task APausedProjects_MergeColumnRow_KeepsTheMergeJudgesSentence()
    {
        var h = await NewAsync();
        await MergingRowAsync(h);

        var before = Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], ct: default)).Blocked;
        await h.SetProjectLevelAsync(ProjectPriorities.Paused);
        var after = Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], ct: default)).Blocked;

        Assert.NotNull(before);
        Assert.Equal(before, after);
    }

    // ---- Models: a move the runner cannot spawn is folded ----

    private static string NotOffered(EfHatchIssue issue, string column, string model, string? agent) =>
        ModelFamilies.NotOffered(Key(issue), column, model, agent);

    [Fact]
    public async Task Queue_AnOverrideTheRunnerDoesNotOffer_IsFoldedInEveryColumnItStandsIn()
    {
        var h = await NewAsync();
        var todo = await h.FileAsync("task", "wants fable", h.Todo);
        var doing = await h.FileAsync("task", "also wants fable", h.InProgress);
        await h.OverrideAsync(todo, model: "fable");
        await h.OverrideAsync(doing, model: "fable");

        var queue = Value(await h.Work.GetQueue(0, null, default, model: ["haiku", "sonnet"], agent: "claude"));

        var foldedTodo = queue.Single(e => e.Issue.Key == Key(todo));
        Assert.Equal(NotOffered(todo, "todo", "fable", "claude"), foldedTodo.Blocked);
        Assert.Equal(BlockedKinds.Other, foldedTodo.BlockedKind);

        var foldedDoing = queue.Single(e => e.Issue.Key == Key(doing));
        Assert.Equal(NotOffered(doing, "in progress", "fable", "claude"), foldedDoing.Blocked);
        Assert.Equal(BlockedKinds.Other, foldedDoing.BlockedKind);
    }

    [Fact]
    public async Task Queue_AModelWithNoAgent_IsFoldedWithTheSentenceThatNamesNoAgent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");

        var entry = Only(await h.Work.GetQueue(0, null, default, model: ["haiku"]));

        Assert.Equal(NotOffered(issue, "todo", "fable", null), entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Queue_ADeclaredAlias_IsNotFolded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, model: ["haiku", "fable"], agent: "claude")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, agent: "claude")).Blocked);
    }

    [Fact]
    public async Task Queue_NothingSent_FoldsNothingOnModels()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_APinnedIdOfAnotherAgent_IsFoldedWithTheWrongAgentSentence_AndOneOfTheRunnersOwnIsNot()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "pinned", h.Todo);

        await h.OverrideAsync(issue, model: "gpt-6-luna");
        var wrong = Only(await h.Work.GetQueue(0, null, default, agent: "claude"));
        Assert.Equal(ModelFamilies.Default.WrongAgent("gpt-6-luna", "claude"), wrong.Blocked);
        Assert.Equal(BlockedKinds.Other, wrong.BlockedKind);

        // Without an agent there is nothing to be wrong about.
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, model: ["haiku"])).Blocked);

        await h.OverrideAsync(issue, model: "claude-opus-5");
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, agent: "claude")).Blocked);
    }

    [Fact]
    public async Task Queue_APinnedIdMissingFromTheRunnersListOfIds_IsFoldedWithTheNotOfferedSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "pinned", h.Todo);
        await h.OverrideAsync(issue, model: "alpha:1b");

        var folded = Only(await h.Work.GetQueue(0, null, default, model: ["beta:2b"], agent: "ollama"));
        Assert.Equal(NotOffered(issue, "todo", "alpha:1b", "ollama"), folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, model: ["alpha:1b", "beta:2b"], agent: "ollama")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, agent: "ollama")).Blocked);
    }

    [Fact]
    public async Task Queue_AHop_IsNeverFoldedOnItsModel()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.OverrideAsync(issue, model: "fable");
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);

        var entry = Only(await h.Work.GetQueue(0, null, default, model: ["haiku"], agent: "claude"));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Next_SkipsAFoldedRowToTheNextClearOne_AndWorkReturnsTheFoldedRowBlocked()
    {
        var h = await NewAsync();
        var clear = await h.FileAsync("task", "runs on haiku", h.Todo);
        var folded = await h.FileAsync("task", "wants fable", h.InProgress);
        await h.OverrideAsync(clear, model: "haiku");
        await h.OverrideAsync(folded, model: "fable");

        var next = Value(await h.Work.GetNextWork(0, null, null, default, model: ["haiku"], agent: "claude"));
        Assert.Equal(Key(clear), next.Issue.Key);

        var named = Value(await h.Work.GetWork(Key(folded), null, default, model: ["haiku"], agent: "claude"));
        Assert.Equal(NotOffered(folded, "in progress", "fable", "claude"), named.Blocked);

        Assert.Null(Value(await h.Work.GetWork(Key(folded), null, default, model: ["fable"], agent: "claude")).Blocked);
    }

    [Fact]
    public async Task Next_EveryRowFolded_IsNoContent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default, model: ["haiku"])).Result);
    }

    [Fact]
    public async Task Queue_AsRunner_ReadsTheRowsModelsAndAgent_AndARowThatNeverReportedFoldsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var offers = RunnerName();
        var silent = RunnerName();
        await AddLoopRunnerAsync(h, offers, r => { r.Agent = "claude"; r.Models = "haiku\nsonnet"; });
        await AddLoopRunnerAsync(h, silent);

        var folded = Only(await h.Work.GetQueue(0, null, default, asRunner: offers));
        Assert.Equal(NotOffered(issue, "todo", "fable", "claude"), folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, asRunner: silent)).Blocked);

        // The query's own models are ignored beside the row's, as tag is.
        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default, asRunner: offers, model: ["fable"])).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_WithOnlyASessionDeclaringModels_FoldsARowThatWantsAnother()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, where: "here:/one", agent: "claude", models: "haiku\nsonnet", standing: true);

        var folded = Only(await h.Work.GetQueue(0, null, default, asRunner: key.Name));

        Assert.Equal(NotOffered(issue, "todo", "fable", "claude"), folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);
    }

    [Fact]
    public async Task LetGoBy_APeerThatLacksTheModel_IsNotOneThatCouldTakeTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a);
        var peer = await AddLoopRunnerAsync(h, b, r => { r.Agent = "claude"; r.Models = "haiku\nsonnet"; });
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B is the only other live runner, and B's own scan folds the ticket.
        Assert.Null(Only(await h.Work.GetQueue(runner: a, model: ["fable"], agent: "claude")).Blocked);

        peer.Models = "haiku\nsonnet\nfable";
        await h.Db.SaveChangesAsync();
        Assert.Equal(
            DeferralSentence(a, 7),
            Only(await h.Work.GetQueue(runner: a, model: ["fable"], agent: "claude")).Blocked);
    }

    [Fact]
    public async Task LetGoBy_ASessionOnlyPeerThatLacksTheModel_IsNotOneThatCouldTakeTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        var key = await h.AddKeyAsync(RunnerName());
        var session = await h.AddSessionAsync(key, where: "here:/one", agent: "claude", models: "haiku\nsonnet", standing: true);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // The peer is a key with no beat at all - a session-only loop - and its own scan folds the ticket.
        Assert.Null(Only(await h.Work.GetQueue(runner: a, model: ["fable"], agent: "claude")).Blocked);

        session.Models = "haiku\nsonnet\nfable";
        await h.Db.SaveChangesAsync();
        Assert.Equal(
            DeferralSentence(a, 7),
            Only(await h.Work.GetQueue(runner: a, model: ["fable"], agent: "claude")).Blocked);
    }

    // ---- Refused models: a move the runner will not take is folded for it ----

    private static string Refused(EfHatchIssue issue, string column, string model, string runner) =>
        ModelFamilies.Refused(Key(issue), column, model, runner);

    /// <summary>A key with a config row refusing <paramref name="refused"/>, the identity a <c>runner</c> name resolves to.</summary>
    private static async Task<EfApiKey> RefusingKeyAsync(Harness h, params string[] refused)
    {
        var key = await h.AddKeyAsync(RunnerName());
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig
        {
            ApiKeyId = key.Id,
            RefusedModels = RunnerTagColumn.Write(refused),
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        return key;
    }

    [Fact]
    public async Task Queue_ARefusedAlias_IsFoldedForTheRefusingRunnerOnly()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var refuses = await RefusingKeyAsync(h, "fable");
        var other = await h.AddKeyAsync(RunnerName());

        var folded = Only(await h.Work.GetQueue(0, null, default, runner: refuses.Name));
        Assert.Equal(Refused(issue, "todo", "fable", refuses.Name), folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);

        // A key with no config row, a name no key answers to, and no name at all refuse nothing.
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: other.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: "no-such-runner")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ARefusedAlias_CoversAPinnedIdThatNamesIt_AndNoOther()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "pinned to a fable", h.Todo);
        await h.OverrideAsync(issue, model: "claude-fable-5-2");
        var fable = await RefusingKeyAsync(h, "fable");
        var opus = await RefusingKeyAsync(h, "opus");

        Assert.Equal(
            Refused(issue, "todo", "claude-fable-5-2", fable.Name),
            Only(await h.Work.GetQueue(0, null, default, runner: fable.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: opus.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_ARefusedPinnedId_MatchesItselfOnly()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "pinned", h.Todo);
        await h.OverrideAsync(issue, model: "claude-opus-5-5");
        var same = await RefusingKeyAsync(h, "claude-opus-5-5");
        var newer = await RefusingKeyAsync(h, "claude-opus-5-6");

        Assert.Equal(
            Refused(issue, "todo", "claude-opus-5-5", same.Name),
            Only(await h.Work.GetQueue(0, null, default, runner: same.Name)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: newer.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_ARefusedModel_IsReadOffThePlaybookWhenTheIssueNamesNone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "runs on the playbook model", h.Todo);
        var key = await RefusingKeyAsync(h, "sonnet");

        Assert.Equal(
            Refused(issue, "todo", "sonnet", key.Name),
            Only(await h.Work.GetQueue(0, null, default, runner: key.Name)).Blocked);
    }

    [Fact]
    public async Task RefusalFold_AMoveThatNamesNoModel_IsNeverFolded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "no override", h.Todo);
        issue.Project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };

        Assert.Null(Dispatch.RefusalFold(issue, todo, null, new RunnerRefusal("a", ["fable", "opus", "sonnet", "haiku"]), [todo], false));
        Assert.Null(Dispatch.RefusalFold(issue, todo, null, null, [todo], false));
        Assert.Null(Dispatch.RefusalFold(issue, todo, null, new RunnerRefusal("a", []), [todo], false));
    }

    [Fact]
    public async Task Queue_AHop_IsNeverFoldedOnARefusal()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.OverrideAsync(issue, model: "fable");
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);
        var key = await RefusingKeyAsync(h, "fable");

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: key.Name));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Queue_AnIdleReviewSelfMove_KeepsItsOwnSentenceRatherThanTheRefusal()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, clean", h.Review);
        await h.OverrideAsync(issue, model: "fable");
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        var key = await RefusingKeyAsync(h, "fable");

        var blocked = Only(await h.Work.GetQueue(0, null, default, runner: key.Name)).Blocked;

        Assert.NotNull(blocked);
        Assert.DoesNotContain("refuses it", blocked);
    }

    [Fact]
    public async Task Queue_AsRunnerAndRunner_AgreeOnARefusal()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var key = await RefusingKeyAsync(h, "fable");
        await AddLoopRunnerAsync(h, key.Name);

        var asRunner = Only(await h.Work.GetQueue(0, null, default, asRunner: key.Name));
        var runner = Only(await h.Work.GetQueue(0, null, default, runner: key.Name));

        Assert.Equal(Refused(issue, "todo", "fable", key.Name), asRunner.Blocked);
        Assert.Equal(asRunner.Blocked, runner.Blocked);
        Assert.Equal(asRunner.BlockedKind, runner.BlockedKind);
    }

    [Fact]
    public async Task Queue_AsRunnerWithOnlyASession_ReadsTheKeysRefusals()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var key = await RefusingKeyAsync(h, "fable");
        await h.AddSessionAsync(key, where: "here:/one", standing: true);

        Assert.Equal(
            Refused(issue, "todo", "fable", key.Name),
            Only(await h.Work.GetQueue(0, null, default, asRunner: key.Name)).Blocked);
    }

    [Fact]
    public async Task Next_SkipsARefusedRowToTheNextClearOne_AndWorkReturnsTheRefusedRowBlocked()
    {
        var h = await NewAsync();
        var clear = await h.FileAsync("task", "runs on haiku", h.Todo);
        var refused = await h.FileAsync("task", "wants fable", h.InProgress);
        await h.OverrideAsync(clear, model: "haiku");
        await h.OverrideAsync(refused, model: "fable");
        var key = await RefusingKeyAsync(h, "fable");
        var other = await h.AddKeyAsync(RunnerName());

        var next = Value(await h.Work.GetNextWork(0, null, null, default, runner: key.Name));
        Assert.Equal(Key(clear), next.Issue.Key);
        Assert.Equal(Key(refused), Value(await h.Work.GetNextWork(0, null, null, default, runner: other.Name)).Issue.Key);

        var named = Value(await h.Work.GetWork(Key(refused), null, default, runner: key.Name));
        Assert.Equal(Refused(refused, "in progress", "fable", key.Name), named.Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(refused), null, default, runner: other.Name)).Blocked);
    }

    [Fact]
    public async Task Next_EveryRowRefused_IsNoContent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var key = await RefusingKeyAsync(h, "fable");

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default, runner: key.Name)).Result);
    }

    [Fact]
    public async Task Work_ANamedTicketWithNoRunnerSent_IsFoldedOnTheCallingKeysOwnRefusals()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var key = await RefusingKeyAsync(h, "fable");

        // The CLI's work KEY sends no runner: the calling key is the runner.
        h.Caller.Key = key;

        Assert.Equal(
            Refused(issue, "todo", "fable", key.Name),
            Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Work_ANamedTicketFromAKeyThatRefusesNothing_IsClear()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "wants fable", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        h.Caller.Key = await h.AddKeyAsync(RunnerName());

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_APeerThatRefusesTheModel_IsNotOneThatCouldTakeTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.Todo);
        await h.OverrideAsync(issue, model: "fable");
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        var peer = await RefusingKeyAsync(h, "fable");
        await AddLoopRunnerAsync(h, peer.Name);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B is the only other live runner, and B refuses the model: nobody else could take it.
        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);

        var config = await h.Db.RunnerConfigs.SingleAsync(c => c.ApiKeyId == peer.Id);
        config.RefusedModels = RunnerTagColumn.Write([]);
        await h.Db.SaveChangesAsync();
        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    // ---- Signed commits: a runner that has not said it signs is never handed a move on a signed-only project ----

    private static string SigningSentence(EfHatchIssue issue, string tail) =>
        $"{Key(issue)} allows only signed commits - {tail}";

    private static async Task<(Harness H, EfHatchIssue Issue)> SignedOnlyBoardAsync()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "signed only", h.Todo);
        await h.RequireSignedCommitsAsync();

        // The harness's caller is a key by default; these tests are keyless
        // unless one says otherwise, the way the board's own scan is.
        h.Caller.Key = null;
        return (h, issue);
    }

    [Fact]
    public async Task Queue_SigningOff_FoldsASignedOnlyTicket_OnTheSentence()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var runner = RunnerName();

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: runner, signing: "off"));

        Assert.Equal(SigningSentence(issue, $"{runner} does not sign its commits"), entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Queue_SigningFails_NamesTheReason_AndWorksIsClear()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var runner = RunnerName();

        Assert.Equal(
            SigningSentence(issue, $"signing fails on {runner} (gpg: signing failed: No pinentry)"),
            Only(await h.Work.GetQueue(0, null, default, runner: runner, signing: "fails", signingWhy: "gpg: signing failed: No pinentry")).Blocked);
        Assert.Equal(
            SigningSentence(issue, $"signing fails on {runner}"),
            Only(await h.Work.GetQueue(0, null, default, runner: runner, signing: "fails")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: runner, signing: "works")).Blocked);
    }

    [Fact]
    public async Task Queue_AKeyedCallerNamingNoRunner_ReadsAsNotHavingSaid()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        h.Caller.Key = new EfApiKey { Name = "no-such-runner", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now };

        Assert.Equal(
            SigningSentence(issue, "no-such-runner has not said whether it signs"),
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ASigningWordOffTheList_CountsAsNotSent()
    {
        var (h, _) = await SignedOnlyBoardAsync();

        // Keyless, so not sent means not judged.
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), signing: "perhaps")).Blocked);
    }

    [Fact]
    public async Task Queue_AKeyedCallerThatNeverSaid_IsFolded_AndAKeylessOneIsNot()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one");

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);

        h.Caller.Key = key;
        Assert.Equal(
            SigningSentence(issue, $"{key.Name} has not said whether it signs"),
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_AKeyedCaller_IsJudgedOnItsLiveSessions_TheWorstAnswerWinning()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", signing: "works");
        h.Caller.Key = key;

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);

        await h.AddSessionAsync(key, "here:/two", signing: "off");
        Assert.Equal(
            SigningSentence(issue, $"{key.Name} does not sign its commits"),
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ASentSigningWord_BeatsTheRow()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", signing: "works");
        h.Caller.Key = key;

        Assert.Equal(
            SigningSentence(issue, $"{key.Name} does not sign its commits"),
            Only(await h.Work.GetQueue(0, null, default, signing: "off")).Blocked);
    }

    [Fact]
    public async Task Queue_TheRunnerParameter_NamesWhoseSessionsAnswer()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var asker = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(asker, "here:/one", signing: "works");
        var named = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(named, "here:/two", signing: "off");
        h.Caller.Key = asker;

        Assert.Equal(
            SigningSentence(issue, $"{named.Name} does not sign its commits"),
            Only(await h.Work.GetQueue(0, null, default, runner: named.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_ReadsTheRunnersOwnRow_AndIgnoresTheSentWord()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", standing: true, signing: "off");

        Assert.Equal(
            SigningSentence(issue, $"{key.Name} does not sign its commits"),
            Only(await h.Work.GetQueue(asRunner: key.Name, signing: "works")).Blocked);
    }

    [Fact]
    public async Task Next_SkipsASignedOnlyTicketInSilence_AndTakesAnAllowingProjectsTicket()
    {
        var (h, signedOnly) = await SignedOnlyBoardAsync();
        var otherId = await h.AddProjectAsync("OTH");
        var allowed = await h.FileAsync("task", "unsigned is fine", h.Todo, rank: 2048, projectId: otherId);
        var runner = RunnerName();

        var work = Value(await h.Work.GetNextWork(0, null, null, default, runner: runner, signing: "off"));

        Assert.NotEqual(Key(signedOnly), work.Issue.Key);
        Assert.Equal(allowed.Id, (await h.Db.Issues.SingleAsync(i => i.Project!.Key == "OTH" && i.Number == allowed.Number)).Id);

        Assert.Equal(
            Key(signedOnly),
            Value(await h.Work.GetNextWork(0, null, null, default, runner: runner, signing: "works")).Issue.Key);
    }

    [Fact]
    public async Task Next_ASignedOnlyTicketAlone_IsNoContentToARunnerThatDoesNotSign()
    {
        var (h, _) = await SignedOnlyBoardAsync();

        Assert.IsType<NoContentResult>(
            (await h.Work.GetNextWork(0, null, null, default, runner: RunnerName(), signing: "off")).Result);
    }

    [Fact]
    public async Task Work_ANamedSignedOnlyTicket_IsRefused_AndFallsBackToTheCallingKey()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        h.Caller.Key = key;

        Assert.Equal(
            SigningSentence(issue, $"{key.Name} has not said whether it signs"),
            Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);

        await h.AddSessionAsync(key, "here:/one", signing: "works");
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);

        Assert.Equal(
            SigningSentence(issue, $"{key.Name} does not sign its commits"),
            Value(await h.Work.GetWork(Key(issue), null, default, signing: "off")).Blocked);
    }

    [Fact]
    public async Task Queue_AnExpressHop_IsNeverFoldedOnSigning()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);
        await h.RequireSignedCommitsAsync();

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), signing: "off"));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Queue_AnIdleReviewSelfMove_KeepsItsOwnSentenceRatherThanTheSigningOne()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, clean", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.RequireSignedCommitsAsync();

        var blocked = Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), signing: "off")).Blocked;

        Assert.NotNull(blocked);
        Assert.DoesNotContain("allows only signed commits", blocked);
    }

    [Fact]
    public async Task Queue_AProjectThatAllowsUnsignedCommits_ChangesNothingForAnyCaller()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "unsigned is fine", h.Todo);
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", signing: "off");
        h.Caller.Key = key;

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, signing: "off")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, signing: "fails", signingWhy: "no")).Blocked);
    }

    [Fact]
    public async Task LetGoBy_APeerThatCannotSign_IsNotAPeerThatCouldTakeASignedOnlyTicket()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var b = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(b, "here:/one", standing: true, signing: "off");

        // The asker is keyless, so it is not itself judged on signing; its only
        // peer cannot take the ticket, so there is nobody to leave it for.
        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_APeerThatSigns_StillTakesASignedOnlyLetGoTicket()
    {
        var (h, issue) = await SignedOnlyBoardAsync();
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var b = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(b, "here:/one", standing: true, signing: "works");

        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    // ---- Forge: a runner whose forge sign-in fails is never handed work that ends in a pull request ----

    private static string ForgePrSentence(EfHatchIssue issue, string runner, string? why = null) =>
        $"{Key(issue)} ends in a pull request - {runner} cannot reach its forge" + (why is null ? "" : $" (gh said: {why})");

    private static string ForgeBuildSentence(EfHatchIssue issue, string runner, string? why = null) =>
        $"{Key(issue)}'s failing build cannot be read by {runner} - it cannot reach its forge" + (why is null ? "" : $" (gh said: {why})");

    private static async Task<(Harness H, EfHatchIssue Issue)> BuildingBoardAsync()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "being built", h.InProgress);

        // Keyless unless a test says otherwise, the way the board's own scan is.
        h.Caller.Key = null;
        return (h, issue);
    }

    [Fact]
    public async Task Queue_ForgeFails_FoldsTheImplementationStep_OnTheSentence()
    {
        var (h, issue) = await BuildingBoardAsync();
        var runner = RunnerName();

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: runner, forge: "fails", forgeWhy: "not logged in"));

        Assert.Equal(ForgePrSentence(issue, runner, "not logged in"), entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Queue_ForgeFailsWithNoReason_HasNoParentheses()
    {
        var (h, issue) = await BuildingBoardAsync();
        var runner = RunnerName();

        Assert.Equal(
            ForgePrSentence(issue, runner),
            Only(await h.Work.GetQueue(0, null, default, runner: runner, forge: "fails")).Blocked);
    }

    [Fact]
    public async Task Queue_ForgeWorks_NoAnswerAndAWordOffTheList_FoldNothing()
    {
        var (h, _) = await BuildingBoardAsync();
        var runner = RunnerName();

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: runner, forge: "works")).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: runner)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: runner, forge: "perhaps")).Blocked);

        // A keyed caller that never said is not judged either: only fails folds.
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one");
        h.Caller.Key = key;
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Queue_ForgeFails_InAProjectThatLandsOnItsTrunk_FoldsNothing()
    {
        var (h, _) = await BuildingBoardAsync();
        await h.SetLandingAsync(Landings.Trunk);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), forge: "fails")).Blocked);
    }

    [Fact]
    public async Task Queue_ForgeFails_ATaskOnItsStorysSharedBranch_IsNotFolded_ButTheStoryIs()
    {
        var h = await NewAsync();
        h.Caller.Key = null;
        var runner = RunnerName();
        var (story, waiting) = await OnePrParentAsync(h, "story");
        var building = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);

        var queue = Value(await h.Work.GetQueue(0, null, default, runner: runner, forge: "fails"));

        // The task rides its story's one pull request and opens none. The story still has an open
        // child, so it is not the work yet either.
        Assert.Null(queue.Single(e => e.Issue.Key == Key(building)).Blocked);
        Assert.DoesNotContain("cannot reach its forge", queue.Single(e => e.Issue.Key == Key(story)).Blocked);

        // With the task pushed and waiting, the story's own step opens the pull request.
        building.StatusId = h.Review;
        await h.Db.SaveChangesAsync();
        queue = Value(await h.Work.GetQueue(0, null, default, runner: runner, forge: "fails"));
        Assert.Equal(ForgePrSentence(story, runner), queue.Single(e => e.Issue.Key == Key(story)).Blocked);
        Assert.DoesNotContain("cannot reach its forge", queue.Single(e => e.Issue.Key == Key(waiting)).Blocked);

        // And a runner whose forge works is not held back from it.
        Assert.Null(Value(await h.Work.GetQueue(0, null, default, runner: runner, forge: "works")).Single(e => e.Issue.Key == Key(story)).Blocked);
    }

    [Fact]
    public async Task Queue_ForgeFails_BuildWorkInReview_IsFoldedOnTheSecondSentence_AndConflictWorkIsNot()
    {
        var h = await NewAsync();
        h.Caller.Key = null;
        await h.ConflictPlaybookAsync();
        var red = await h.FileAsync("story", "red build", h.Review);
        await h.VerdictAsync(red, MergeVerdicts.Clean);
        await h.BuildAsync(red, BuildVerdicts.Failed);
        var conflicted = await h.FileAsync("story", "conflicted", h.Review);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);
        var runner = RunnerName();

        var queue = Value(await h.Work.GetQueue(0, null, default, runner: runner, forge: "fails", forgeWhy: "HTTP 401"));

        var build = queue.Single(e => e.Issue.Key == Key(red));
        Assert.Equal(ForgeBuildSentence(red, runner, "HTTP 401"), build.Blocked);
        Assert.Equal(BlockedKinds.Other, build.BlockedKind);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(conflicted)).Blocked);

        queue = Value(await h.Work.GetQueue(0, null, default, runner: runner, forge: "works"));
        Assert.Null(queue.Single(e => e.Issue.Key == Key(red)).Blocked);
    }

    [Fact]
    public async Task Queue_ForgeFails_AnExpressHop_IsNeverFolded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), forge: "fails"));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Queue_ForgeFails_AnIdleReviewSelfMove_KeepsItsOwnSentence()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, clean", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);

        var blocked = Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), forge: "fails")).Blocked;

        Assert.NotNull(blocked);
        Assert.DoesNotContain("cannot reach its forge", blocked);
    }

    [Fact]
    public async Task Queue_ForgeFails_AColumnLeftOfImplementation_IsNotFolded()
    {
        var h = await NewAsync();
        h.Caller.Key = null;
        await h.FileAsync("task", "not started", h.Todo);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: RunnerName(), forge: "fails")).Blocked);
    }

    [Fact]
    public async Task Queue_AKeyedCaller_IsJudgedOnItsLiveSessions_TheWorstForgeAnswerWinning()
    {
        var (h, issue) = await BuildingBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", forge: "works");
        h.Caller.Key = key;

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);

        await h.AddSessionAsync(key, "here:/two", forge: "fails", forgeWhy: "gh auth status failed");
        Assert.Equal(
            ForgePrSentence(issue, key.Name, "gh auth status failed"),
            Only(await h.Work.GetQueue(0, null, default)).Blocked);

        // A sent word beats the sessions, and the runner parameter names whose sessions answer.
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, forge: "works")).Blocked);
        var other = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(other, "here:/three", forge: "works");
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, runner: other.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_ReadsTheRunnersOwnForgeAnswer_AndIgnoresTheSentWord()
    {
        var (h, issue) = await BuildingBoardAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", standing: true, forge: "fails", forgeWhy: "no token");

        Assert.Equal(
            ForgePrSentence(issue, key.Name, "no token"),
            Only(await h.Work.GetQueue(asRunner: key.Name, forge: "works")).Blocked);
    }

    [Fact]
    public async Task Next_SkipsAnImplementationStepInSilence_ForARunnerWhoseForgeFails()
    {
        var (h, building) = await BuildingBoardAsync();
        var todo = await h.FileAsync("task", "not started", h.Todo, rank: 2048);
        var runner = RunnerName();

        var work = Value(await h.Work.GetNextWork(0, null, null, default, runner: runner, forge: "fails"));

        Assert.Equal(Key(todo), work.Issue.Key);
        Assert.Equal(
            Key(building),
            Value(await h.Work.GetNextWork(0, null, null, default, runner: runner, forge: "works")).Issue.Key);
    }

    [Fact]
    public async Task Work_ANamedImplementationStep_IsRefusedWithTheSentence_ForARunnerWhoseForgeFails()
    {
        var (h, issue) = await BuildingBoardAsync();
        var runner = RunnerName();

        Assert.Equal(
            ForgePrSentence(issue, runner, "no token"),
            Value(await h.Work.GetWork(Key(issue), null, default, runner: runner, forge: "fails", forgeWhy: "no token")).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default, runner: runner, forge: "works")).Blocked);
    }

    [Fact]
    public async Task Queue_Takers_ARunnerWhoseForgeFails_IsUntaken_AndThePeerIsATaker()
    {
        var (h, issue) = await BuildingBoardAsync();
        var failing = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(failing, "here:/one", standing: true, forge: "fails", forgeWhy: "no token");
        var fine = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(fine, "here:/two", standing: true, forge: "works");

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Equal(new[] { fine.Name }, entry.Takers);
        Assert.Equal(new RunnerReasonDto(failing.Name, ForgePrSentence(issue, failing.Name, "no token")), entry.Untaken!.Single());
    }

    [Fact]
    public async Task LetGoBy_APeerWhoseForgeFails_IsNotOneThatCouldTakeTheStep()
    {
        var (h, issue) = await BuildingBoardAsync();
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        var b = await h.AddKeyAsync(RunnerName());
        var session = await h.AddSessionAsync(b, "here:/one", standing: true, forge: "fails");

        // Its only peer cannot open the pull request, so there is nobody to leave it for.
        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);

        session.Forge = "works";
        await h.Db.SaveChangesAsync();
        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    // ---- Refused columns: a runner never handed a move out of a column it does not work ----

    /// <summary>A key with a config row carrying the column rule <paramref name="mode"/> over <paramref name="ids"/>.</summary>
    private static async Task<EfApiKey> ColumnRuleKeyAsync(Harness h, string mode, params int[] ids)
    {
        var key = await h.AddKeyAsync(RunnerName());
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig
        {
            ApiKeyId = key.Id,
            StatusMode = mode,
            StatusIds = RunnerStatusIdsColumn.Write(ids),
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        return key;
    }

    private static async Task<string> ColumnNameAsync(Harness h, int id) =>
        (await h.Db.Statuses.SingleAsync(s => s.Id == id)).Name;

    [Fact]
    public async Task Queue_OnlyRule_LeavesTheListedColumnClear_AndFoldsTheRest()
    {
        var h = await NewAsync();
        var doing = await h.FileAsync("task", "in progress", h.InProgress);
        var todo = await h.FileAsync("task", "to do", h.Todo);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Only, h.InProgress);

        var queue = Value(await h.Work.GetQueue(0, null, default, runner: key.Name));

        Assert.Null(queue.Single(e => e.Issue.Key == Key(doing)).Blocked);
        var folded = queue.Single(e => e.Issue.Key == Key(todo));
        Assert.Equal(
            $"{Key(todo)} in {await ColumnNameAsync(h, h.Todo)} is not worked by {key.Name} - it works only {await ColumnNameAsync(h, h.InProgress)}",
            folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);
    }

    [Fact]
    public async Task Queue_ExceptRule_FoldsTheListedColumn_AndLeavesTheRestClear()
    {
        var h = await NewAsync();
        var doing = await h.FileAsync("task", "in progress", h.InProgress);
        var todo = await h.FileAsync("task", "to do", h.Todo);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.InProgress);

        var queue = Value(await h.Work.GetQueue(0, null, default, runner: key.Name));

        Assert.Equal(
            $"{Key(doing)} in {await ColumnNameAsync(h, h.InProgress)} is not worked by {key.Name} - it works every column except {await ColumnNameAsync(h, h.InProgress)}",
            queue.Single(e => e.Issue.Key == Key(doing)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(todo)).Blocked);
    }

    [Fact]
    public async Task Queue_AllRule_AndNoConfigRow_FoldNothing()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "in progress", h.InProgress);
        await h.FileAsync("task", "to do", h.Todo);
        var all = await ColumnRuleKeyAsync(h, RunnerStatusMode.All, h.InProgress);
        var bare = await h.AddKeyAsync(RunnerName());

        Assert.All(Value(await h.Work.GetQueue(0, null, default, runner: all.Name)), e => Assert.Null(e.Blocked));
        Assert.All(Value(await h.Work.GetQueue(0, null, default, runner: bare.Name)), e => Assert.Null(e.Blocked));
    }

    [Fact]
    public async Task Queue_AColumnRuleNamingNoColumn_ChangesNothing()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "in progress", h.InProgress);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, 999_999);

        Assert.All(Value(await h.Work.GetQueue(0, null, default, runner: key.Name)), e => Assert.Null(e.Blocked));
    }

    [Fact]
    public async Task Work_ANamedTicketWithNoRunnerName_IsJudgedOnTheCallingKeysColumnRule()
    {
        var h = await NewAsync();
        var doing = await h.FileAsync("task", "in progress", h.InProgress);
        var todo = await h.FileAsync("task", "to do", h.Todo);
        h.Caller.Key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.InProgress);

        Assert.Equal(
            $"{Key(doing)} in {await ColumnNameAsync(h, h.InProgress)} is not worked by {h.Caller.Key.Name} - it works every column except {await ColumnNameAsync(h, h.InProgress)}",
            Value(await h.Work.GetWork(Key(doing), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(todo), null, default)).Blocked);
    }

    [Fact]
    public async Task Next_AColumnRule_NeverHandsOverAMoveOutOfARefusedColumn()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "in progress", h.InProgress);
        var todo = await h.FileAsync("task", "to do", h.Todo);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.InProgress);

        Assert.Equal(Key(todo), Value(await h.Work.GetNextWork(0, null, null, default, runner: key.Name)).Issue.Key);
    }

    [Fact]
    public async Task Queue_AHop_IsNeverFoldedOnAColumnRule()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.Inbox);

        var entry = Only(await h.Work.GetQueue(0, null, default, runner: key.Name));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Queue_AnIdleReviewSelfMove_KeepsItsOwnSentenceRatherThanTheColumnRule()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review, clean", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.Review);

        var blocked = Only(await h.Work.GetQueue(0, null, default, runner: key.Name)).Blocked;

        Assert.NotNull(blocked);
        Assert.DoesNotContain("is not worked by", blocked);
    }

    [Fact]
    public async Task Queue_ARunnerWrongOnTagsAndColumns_HearsAboutTheTagsFirst()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "built only on a mac", h.InProgress);
        var key = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.InProgress);

        Assert.Equal(
            $"{Key(issue)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            Only(await h.Work.GetQueue(0, null, default, runner: key.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_Takers_ARunnerThatRefusesTheColumn_IsUntaken_AndThePeerIsATaker()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "being built", h.InProgress);
        var refuses = await ColumnRuleKeyAsync(h, RunnerStatusMode.Except, h.InProgress);
        await AddLoopRunnerAsync(h, refuses.Name);
        var other = RunnerName();
        await AddLoopRunnerAsync(h, other);

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        var column = await ColumnNameAsync(h, h.InProgress);
        Assert.Equal(new[] { other }, entry.Takers);
        Assert.Equal(
            new RunnerReasonDto(refuses.Name, $"{Key(issue)} in {column} is not worked by {refuses.Name} - it works every column except {column}"),
            entry.Untaken!.Single());
    }

    [Fact]
    public async Task LetGoBy_APeerThatDoesNotWorkTheColumn_IsNotOneThatCouldTakeTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "dropped by A", h.InProgress);
        var a = RunnerName();
        await AddLoopRunnerAsync(h, a);
        var peer = await ColumnRuleKeyAsync(h, RunnerStatusMode.Only, h.Todo);
        await AddLoopRunnerAsync(h, peer.Name);
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B is the only other live runner, and B does not work the column: nobody else could take it.
        Assert.Null(Only(await h.Work.GetQueue(runner: a)).Blocked);

        var config = await h.Db.RunnerConfigs.SingleAsync(c => c.ApiKeyId == peer.Id);
        config.StatusMode = RunnerStatusMode.All;
        await h.Db.SaveChangesAsync();
        Assert.Equal(DeferralSentence(a, 7), Only(await h.Work.GetQueue(runner: a)).Blocked);
    }

    [Fact]
    public async Task Models_ABadEntry_IsRefusedWithTheRunnerModelsSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "anything", h.Todo);

        var wrongAgent = RunnerModels.Normalise(["gpt-6-luna"], "claude", out _)!;
        var nonsense = RunnerModels.Normalise(["nonsense"], null, out _)!;

        Assert.Equal(wrongAgent, Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(0, null, default, model: ["gpt-6-luna"], agent: "claude")).Result).Value);
        Assert.Equal(nonsense, Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(0, null, default, model: ["nonsense"])).Result).Value);
        Assert.Equal(nonsense, Assert.IsType<BadRequestObjectResult>((await h.Work.GetNextWork(0, null, null, default, model: ["nonsense"])).Result).Value);
        Assert.Equal(nonsense, Assert.IsType<BadRequestObjectResult>((await h.Work.GetWork(Key(issue), null, default, model: ["nonsense"])).Result).Value);
    }

    // ---- Dependencies: a move the runner's has-list cannot satisfy is folded ----

    private static string NeedsSentence(EfHatchIssue issue, string needs, string canonicals, string has) =>
        $"{Key(issue)} needs {needs} ({canonicals}'s {DependencyDeclaration.Path}) - this runner has {has}";

    private static async Task<EfHatchProjectRepository> NeedingAsync(Harness h, params DeclaredDependency[] entries)
    {
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", EfHatchDependencyFile.ParsedState, entries);
        return repo;
    }

    [Fact]
    public async Task Dependencies_AnUnmetNeed_FoldsEveryCodeGatedMove_ButNotTheMoveIntoImplementation()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        await h.ConflictPlaybookAsync();
        var doing = await h.FileAsync("task", "being built", h.InProgress);
        var todo = await h.FileAsync("task", "not started", h.Todo);
        var conflicted = await h.FileAsync("story", "conflicted", h.Review);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);
        var red = await h.FileAsync("story", "red build", h.Review);
        await h.VerdictAsync(red, MergeVerdicts.Clean);
        await h.BuildAsync(red, BuildVerdicts.Failed);

        var queue = Value(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"]));

        foreach (var issue in new[] { doing, conflicted, red })
        {
            var entry = queue.Single(e => e.Issue.Key == Key(issue));
            Assert.Equal(NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8"), entry.Blocked);
            Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
        }

        Assert.Null(queue.Single(e => e.Issue.Key == Key(todo)).Blocked);
    }

    [Fact]
    public async Task Dependencies_AHop_IsNeverFolded()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("story", "carried across", h.Inbox);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Inbox);

        var entry = Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"]));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    [Fact]
    public async Task Dependencies_ASatisfyingVersion_AndABareNeedMetByAnyVersion_FoldNothing()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"), new DeclaredDependency("node", null));
        await h.FileAsync("task", "being built", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@10.0.100", "node@22"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8", "dotnet@10.0.100", "node"])).Blocked);
        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@10.0.100"])).Blocked);
    }

    [Fact]
    public async Task Dependencies_AVersionIsAMinimum_ANewerRunnerIsNotFolded()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("node", "22"));
        var issue = await h.FileAsync("task", "being built", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["node@24.1.0"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["node@22"])).Blocked);
        Assert.Equal(
            NeedsSentence(issue, "node 22 or newer", repo.Canonical, "node 21.6.0"),
            Only(await h.Work.GetQueue(0, null, default, has: ["node@21.6.0"])).Blocked);
    }

    [Fact]
    public async Task Dependencies_NoHasSent_FoldsNothing()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", EfHatchDependencyFile.ParsedState, [new DeclaredDependency("dotnet", "10")]);
        var issue = await h.FileAsync("task", "being built", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Equal(Key(issue), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Dependencies_SeveralUnmet_AreOneSentenceNamingEachOfThem()
    {
        var h = await NewAsync();
        var one = await h.BindRepositoryAsync("https://example.com/o/one", "main");
        var two = await h.BindRepositoryAsync("https://example.com/o/two", "main");
        await h.DependencyFileAsync(one, "main", EfHatchDependencyFile.ParsedState,
            [new DeclaredDependency("dotnet", "10"), new DeclaredDependency("make", null)]);
        await h.DependencyFileAsync(two, "main", EfHatchDependencyFile.ParsedState,
            [new DeclaredDependency("node", "22"), new DeclaredDependency("dotnet", "10")]);
        var issue = await h.FileAsync("task", "being built", h.InProgress);

        var entry = Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8", "node@20"]));

        Assert.Equal(
            $"{Key(issue)} needs dotnet 10 or newer, make and node 22 or newer " +
            $"({one.Canonical} and {two.Canonical}'s {DependencyDeclaration.Path}) - " +
            "this runner has dotnet 8, no make and node 20",
            entry.Blocked);
    }

    [Fact]
    public async Task Dependencies_AnInvalidFile_FoldsWithItsOwnSentence_ForAnyJudgedRunner()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        var sha = new string('c', 40);
        await h.DependencyFileAsync(repo, "main", EfHatchDependencyFile.InvalidState, problem: "is not valid JSON (line 3)", sha: sha);
        await h.FileAsync("task", "being built", h.InProgress);

        var expected = $"{repo.Canonical}'s {DependencyDeclaration.Path} is invalid at {sha} (is not valid JSON (line 3)) - fix it on the trunk";

        Assert.Equal(expected, Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@10"])).Blocked);
        Assert.Equal(expected, Only(await h.Work.GetQueue(0, null, default, has: ["node"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Dependencies_AnAbsentFile_OrNoRow_FoldsNothing()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.FileAsync("task", "being built", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"])).Blocked);

        await h.DependencyFileAsync(repo, "main", EfHatchDependencyFile.AbsentState);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"])).Blocked);
    }

    [Fact]
    public async Task Dependencies_NoBoundRepository_FoldsNothing()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "being built", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, has: ["dotnet@8"])).Blocked);
    }

    [Fact]
    public async Task Next_SkipsAnUnmetRowToTheNextClearOne_AndWorkReturnsTheFoldedRowBlocked()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var folded = await h.FileAsync("task", "being built", h.InProgress);
        var clear = await h.FileAsync("task", "not started", h.Todo);

        var next = Value(await h.Work.GetNextWork(0, null, null, default, has: ["dotnet@8"]));
        Assert.Equal(Key(clear), next.Issue.Key);

        var named = Value(await h.Work.GetWork(Key(folded), null, default, has: ["dotnet@8"]));
        Assert.Equal(NeedsSentence(folded, "dotnet 10 or newer", repo.Canonical, "dotnet 8"), named.Blocked);

        Assert.Null(Value(await h.Work.GetWork(Key(folded), null, default, has: ["dotnet@10"])).Blocked);
    }

    [Fact]
    public async Task Next_EveryRowUnmet_IsNoContent()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        await h.FileAsync("task", "being built", h.InProgress);

        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default, has: ["dotnet@8"])).Result);
    }

    [Fact]
    public async Task Queue_AsRunner_ReadsTheRowsHas_AndARowThatNeverReportedFoldsNothing()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("task", "being built", h.InProgress);
        var lacks = RunnerName();
        var silent = RunnerName();
        await AddLoopRunnerAsync(h, lacks, r => r.Has = "dotnet@8");
        await AddLoopRunnerAsync(h, silent);

        var folded = Only(await h.Work.GetQueue(0, null, default, asRunner: lacks));
        Assert.Equal(NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8"), folded.Blocked);
        Assert.Equal(BlockedKinds.Other, folded.BlockedKind);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, asRunner: silent)).Blocked);

        // The query's own has is ignored beside the row's, as model is.
        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default, asRunner: lacks, has: ["dotnet@10"])).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default, asRunner: silent, has: ["dotnet@8"])).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunner_InOneFleet_TheRunnerThatMeetsTheDeclarationIsOffered_AndTheOtherIsFolded()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("task", "being built", h.InProgress);
        var lacks = RunnerName();
        var meets = RunnerName();
        await AddLoopRunnerAsync(h, lacks, r => r.Has = "dotnet@8");
        await AddLoopRunnerAsync(h, meets, r => r.Has = "dotnet@10.0.100");

        Assert.Null(Only(await h.Work.GetQueue(0, null, default, asRunner: meets)).Blocked);
        Assert.Equal(
            NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8"),
            Only(await h.Work.GetQueue(0, null, default, asRunner: lacks)).Blocked);
    }

    [Fact]
    public async Task LetGoBy_APeerThatLacksTheDependency_IsNotOneThatCouldTakeTheTicket()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("task", "dropped by A", h.InProgress);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a);
        var peer = await AddLoopRunnerAsync(h, b, r => r.Has = "dotnet@8");
        await Released(h, issue, Now.AddMinutes(-7), ClaimOutcomes.Dropped, a);

        // B is the only other live runner, and B's own scan folds the ticket.
        Assert.Null(Only(await h.Work.GetQueue(runner: a, has: ["dotnet@10"])).Blocked);

        peer.Has = "dotnet@10.0.100";
        await h.Db.SaveChangesAsync();
        Assert.Equal(
            DeferralSentence(a, 7),
            Only(await h.Work.GetQueue(runner: a, has: ["dotnet@10"])).Blocked);
    }

    [Fact]
    public async Task Queue_Takers_OneLacksTheDependencyOneHasIt()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("task", "being built", h.InProgress);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a, r => r.Has = "dotnet@8");
        await AddLoopRunnerAsync(h, b, r => r.Has = "dotnet@10");

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Equal(new[] { b }, entry.Takers);
        Assert.Equal(
            new RunnerReasonDto(a, NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8")),
            entry.Untaken!.Single());
    }

    [Fact]
    public async Task Queue_Takers_NeitherHasTheDependency()
    {
        var h = await NewAsync();
        var repo = await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        var issue = await h.FileAsync("task", "being built", h.InProgress);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a, r => r.Has = "dotnet@8");
        await AddLoopRunnerAsync(h, b, r => r.Has = "dotnet@8");

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        var sentence = NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8");
        Assert.Empty(entry.Takers!);
        Assert.Equal(
            new[] { a, b }.OrderBy(n => n, StringComparer.Ordinal).Select(n => new RunnerReasonDto(n, sentence)),
            entry.Untaken);
    }

    [Fact]
    public async Task Queue_Takers_TwoTakersLeavesUntakenEmpty()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        await h.FileAsync("task", "being built", h.InProgress);
        var a = RunnerName();
        var b = RunnerName();
        await AddLoopRunnerAsync(h, a, r => r.Has = "dotnet@10");
        await AddLoopRunnerAsync(h, b, r => r.Has = "dotnet@10");

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Equal(new[] { a, b }.OrderBy(n => n, StringComparer.Ordinal), entry.Takers);
        Assert.Empty(entry.Untaken!);
    }

    [Fact]
    public async Task Queue_Takers_OmittedLeavesBothNull()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "being built", h.InProgress);
        await AddLoopRunnerAsync(h, RunnerName(), r => r.Has = "dotnet@10");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Takers);
        Assert.Null(entry.Untaken);
    }

    [Fact]
    public async Task Queue_Takers_NoLiveRunnerIsNull_AndSoIsOnlyAStaleOne()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "being built", h.InProgress);

        var none = Only(await h.Work.GetQueue(0, null, default, takers: true));
        Assert.Null(none.Takers);
        Assert.Null(none.Untaken);

        await AddLoopRunnerAsync(h, RunnerName(), r => r.LastSeenAt = Now.AddHours(-1));

        var stale = Only(await h.Work.GetQueue(0, null, default, takers: true));
        Assert.Null(stale.Takers);
        Assert.Null(stale.Untaken);
    }

    [Fact]
    public async Task Queue_Takers_ARowFoldedForEveryoneIsNullNotEmpty()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "asked and waiting", h.Todo);
        await h.AskAsync(issue, "which way?");
        await AddLoopRunnerAsync(h, RunnerName());

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Null(entry.Takers);
        Assert.Null(entry.Untaken);
    }

    [Fact]
    public async Task Queue_Takers_ABeatAndASessionOfOneKeyCountAsOneName()
    {
        var h = await NewAsync();
        await NeedingAsync(h, new DeclaredDependency("dotnet", "10"));
        await h.FileAsync("task", "being built", h.InProgress);
        var key = await h.AddKeyAsync(RunnerName());
        await AddLoopRunnerAsync(h, key.Name, r => r.Has = "dotnet@10");
        await h.AddSessionAsync(key, "here:/one", standing: true);

        var entry = Only(await h.Work.GetQueue(0, null, default, takers: true));

        Assert.Equal(new[] { key.Name }, entry.Takers);
    }

    [Fact]
    public async Task Dependencies_ABadEntry_IsRefusedWithTheDependencySetSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "anything", h.Todo);

        var unknown = DependencySet.Normalise(["nonsense"], out _)!;
        var badVersion = DependencySet.Normalise(["dotnet@ten"], out _)!;

        Assert.Equal(unknown, Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(0, null, default, has: ["nonsense"])).Result).Value);
        Assert.Equal(badVersion, Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(0, null, default, has: ["dotnet@ten"])).Result).Value);
        Assert.Equal(unknown, Assert.IsType<BadRequestObjectResult>((await h.Work.GetNextWork(0, null, null, default, has: ["nonsense"])).Result).Value);
        Assert.Equal(unknown, Assert.IsType<BadRequestObjectResult>((await h.Work.GetWork(Key(issue), null, default, has: ["nonsense"])).Result).Value);
    }

    // ---- Projects, a runner's own binding (HA-1535) ----

    [Fact]
    public async Task Queue_NamesTheProjectThisRunnerIsBoundTo()
    {
        var h = await NewAsync();
        var fil = await h.AddProjectAsync("FIL");
        var issue = await h.FileAsync("story", "in AER", h.InProgress);
        var filIssue = await h.FileAsync("story", "in FIL", h.InProgress, projectId: fil);

        var bound = Value(await h.Work.GetQueue(0, null, default, project: ["FIL"]));
        Assert.Equal(
            $"{Key(issue)} is in project AER - this runner is bound to FIL",
            bound.Single(e => e.Issue.Key == Key(issue)).Blocked);
        Assert.Null(bound.Single(e => e.Issue.Key == Key("FIL", filIssue)).Blocked);

        var other = Value(await h.Work.GetQueue(0, null, default, project: ["AER"]));
        Assert.Null(other.Single(e => e.Issue.Key == Key(issue)).Blocked);
        Assert.Equal(
            $"{Key("FIL", filIssue)} is in project FIL - this runner is bound to AER",
            other.Single(e => e.Issue.Key == Key("FIL", filIssue)).Blocked);
    }

    [Fact]
    public async Task Queue_ALowerCaseProject_EqualsTheUpperCaseOne()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        await h.FileAsync("story", "in AER", h.InProgress);

        Assert.Equal(
            Only(await h.Work.GetQueue(0, null, default, project: ["FIL"])).Blocked,
            Only(await h.Work.GetQueue(0, null, default, project: ["fil"])).Blocked);
    }

    [Fact]
    public async Task Queue_AProjectBoundToNothing_FoldsNothingOnProjects()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "built anywhere", h.InProgress);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task NextWork_WithAProjectBound_SkipsAClearRowOutsideItAndReturnsTheOneInside()
    {
        var h = await NewAsync();
        var fil = await h.AddProjectAsync("FIL");
        await h.FileAsync("story", "in AER", h.InProgress);
        var filIssue = await h.FileAsync("story", "in FIL", h.InProgress, projectId: fil);

        Assert.Equal(
            Key("FIL", filIssue),
            Value(await h.Work.GetNextWork(0, null, null, default, project: ["FIL"])).Issue.Key);
    }

    [Fact]
    public async Task Project_AnUnknownKey_Is400OnNextAndQueue()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "clear", h.Todo);
        const string expected = "there is no project NOPE";

        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetNextWork(0, null, null, default, project: ["NOPE"])).Result).Value);
        Assert.Equal(expected, Assert.IsType<BadRequestObjectResult>(
            (await h.Work.GetQueue(0, null, default, project: ["NOPE"])).Result).Value);
    }

    [Fact]
    public async Task Queue_AsRunner_FoldsByTheRowsOwnProjectsRatherThanTheQueryString()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        var issue = await h.FileAsync("story", "in AER", h.InProgress);

        h.Db.LegacyRunners.AddRange(
            new EfHatchRunner
            {
                Name = "fil-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, Projects = "FIL",
            },
            new EfHatchRunner
            {
                Name = "aer-box", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
                State = EfHatchRunner.Running, Projects = "FIL\nAER",
            });
        await h.Db.SaveChangesAsync();

        // The query string's own project is ignored beside asRunner, even
        // where it disagrees with the row's: the row's own declaration is
        // what is read, the same way a row's own tags are.
        Assert.Equal(
            $"{Key(issue)} is in project AER - this runner is bound to FIL",
            Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "fil-box", null, ["AER"])).Blocked);

        Assert.Null(Only(await h.Work.GetQueue(0, null, null, null, null, false, default, "aer-box")).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunnerWithTwoLiveSessions_UnionsTheirProjects_AndRefusesDangerousIfEitherDoes()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "in AER", h.InProgress);
        issue.Dangerous = "load-tests the API";
        await h.Db.SaveChangesAsync();

        var key = await h.AddKeyAsync("two-sessions");
        await h.AddSessionAsync(key, "here:/one", projects: ["FIL"], remotes: "https://example.com/o/r");
        await h.AddSessionAsync(key, "here:/two", projects: ["FIL", "AER"], refusesDangerous: true, remotes: "https://example.com/o/r");

        Assert.Equal(
            $"{Key(issue)} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            Only(await h.Work.GetQueue(asRunner: key.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunnerWithOneLiveSessionAndNoBeat_IsAnsweredOffItsOwnDeclaration()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        var issue = await h.FileAsync("story", "in AER", h.InProgress);

        var key = await h.AddKeyAsync("session-only");
        await h.AddSessionAsync(key, "here:/one", projects: ["FIL"]);

        Assert.Equal(
            $"{Key(issue)} is in project AER - this runner is bound to FIL",
            Only(await h.Work.GetQueue(asRunner: key.Name)).Blocked);
    }

    [Fact]
    public async Task Queue_AsRunnerWhoseOnlySessionHasEndedOrAgedOut_Is400()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "clear", h.Todo);

        var ended = await h.AddKeyAsync("ended-session");
        var endedSession = await h.AddSessionAsync(ended, "here:/one");
        endedSession.EndedAt = Now;
        await h.Db.SaveChangesAsync();

        Assert.Equal(
            $"there is no runner named {ended.Name}",
            Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(asRunner: ended.Name)).Result).Value);

        var aged = await h.AddKeyAsync("aged-session");
        await h.AddSessionAsync(aged, "here:/one");
        h.Time.Advance(TimeSpan.FromSeconds(91));

        Assert.Equal(
            $"there is no runner named {aged.Name}",
            Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(asRunner: aged.Name)).Result).Value);
    }

    [Fact]
    public async Task Queue_AsRunnerWithABeatAndALiveSession_FoldsBoth()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        var issue = await h.FileAsync("story", "in AER", h.InProgress);

        var key = await h.AddKeyAsync("mixed");
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = key.Name, Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Projects = "FIL",
        });
        await h.Db.SaveChangesAsync();
        await h.AddSessionAsync(key, "here:/one", projects: ["FIL", "AER"]);

        Assert.Null(Only(await h.Work.GetQueue(asRunner: key.Name)).Blocked);
    }

    // ---- Runner tags, the union and where it comes from (HA-1367) ----

    [Fact]
    public async Task Work_AStoryUnderATaggedEpic_UnionsTheEpicsTagAndNamesItAsTheSource()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.InProgress);
        await h.TagAsync(epic, "gpu");
        var story = await h.FileAsync("story", "s", h.InProgress, parentId: epic.Id);

        var issue = Value(await h.Work.GetWork(Key(story), null, default)).Issue;

        Assert.Equal(["gpu"], issue.RunnerTags);
        Assert.Empty(issue.RunnerTagsOwn);
        var source = Assert.Single(issue.RunnerTagsFrom);
        Assert.Equal(RunnerTagSourceKinds.Issue, source.Kind);
        Assert.Equal(Key(epic), source.Key);
        Assert.Equal(["gpu"], source.Tags);
    }

    [Fact]
    public async Task Work_AStoryReparentedOntoAnUntaggedIssue_LosesTheTagWithNoWriteToItsOwnColumn_AndRegainsItReparentedBack()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.InProgress);
        await h.TagAsync(epic, "gpu");
        var story = await h.FileAsync("story", "s", h.InProgress, parentId: epic.Id);
        var fresh = await h.FileAsync("epic", "untagged", h.InProgress);

        story.ParentId = fresh.Id;
        await h.Db.SaveChangesAsync();

        var reparented = Value(await h.Work.GetWork(Key(story), null, default)).Issue;
        Assert.Empty(reparented.RunnerTags);
        Assert.Equal("[]", story.RunnerTags);

        story.ParentId = epic.Id;
        await h.Db.SaveChangesAsync();

        var back = Value(await h.Work.GetWork(Key(story), null, default)).Issue;
        Assert.Equal(["gpu"], back.RunnerTags);
    }

    [Fact]
    public async Task Work_AProjectsTagAndAnAncestorsTag_UnionInOrderAheadOfTheTasksOwn_WithTheTasksOwnRowNeverNamed()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("linux");
        var epic = await h.FileAsync("epic", "e", h.InProgress);
        await h.TagAsync(epic, "gpu");
        var task = await h.FileAsync("task", "t", h.InProgress, parentId: epic.Id);
        await h.TagAsync(task, "macos");

        var issue = Value(await h.Work.GetWork(Key(task), null, default)).Issue;

        Assert.Equal(["linux", "gpu", "macos"], issue.RunnerTags);
        Assert.Equal(2, issue.RunnerTagsFrom.Count);
        Assert.Equal(RunnerTagSourceKinds.Project, issue.RunnerTagsFrom[0].Kind);
        Assert.Equal("AER", issue.RunnerTagsFrom[0].Key);
        Assert.Equal(["linux"], issue.RunnerTagsFrom[0].Tags);
        Assert.Equal(RunnerTagSourceKinds.Issue, issue.RunnerTagsFrom[1].Kind);
        Assert.Equal(Key(epic), issue.RunnerTagsFrom[1].Key);
        Assert.Equal(["gpu"], issue.RunnerTagsFrom[1].Tags);
    }

    // ---- Express, the hop ----
    //
    // An express issue standing in a column marked ExpressSkips is carried on
    // with no session, as long as it has no unanswered question. Every other
    // fold still holds it exactly as it holds any other issue - these tests
    // reuse each fold's own setup from above and assert its own sentence.

    [Fact]
    public async Task Queue_ListsAnExpressIssueInATickedColumnAsClearAndAHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);

        var work = Value(await h.Work.GetNextWork(0, null, null, default));
        Assert.Equal(Key(issue), work.Issue.Key);
        Assert.True(work.Hop);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Hop_IsFoldedByALiveClaimSomebodyElseHolds()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "somebody's already on this", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.ClaimAsync(issue, by: "Ada");

        var blocked = Only(await h.Work.GetQueue(0, null, default)).Blocked;

        Assert.NotNull(blocked);
        Assert.False(Only(await h.Work.GetQueue(0, null, default)).Hop);
    }

    [Fact]
    public async Task Hop_IsFoldedByAReadyDateThatHasNotArrived()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a renewal", h.Todo, readyAt: Now.AddDays(3));
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        Assert.Contains("not workable until", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Hop_IsFoldedByAPersonAssignee()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var issue = await h.FileAsync("story", "Ada is on this", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.AssignAsync(issue, personId: ada.Id);

        Assert.Contains("assigned to Ada", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Hop_IsFoldedByAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.AskAsync(issue, "per-node or global?");

        Assert.Contains("unanswered question", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Hop_IsFoldedByAnUnmetDependencyOnTheMoveIntoInProgress()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);
        await h.ExpressAsync(second);
        await h.TickExpressSkipsAsync(h.Todo);

        var blocked = Value(await h.Work.GetQueue(0, null, default))
            .Single(e => e.Issue.Key == Key(second)).Blocked;

        Assert.Equal($"{Key(first)} is not done, and this cannot be implemented until it is", blocked);
    }

    [Fact]
    public async Task Hop_IsFoldedByARepositoryTheRunnerLacks()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "bound elsewhere", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Only(await h.Work.GetQueue(0, null, standing: true, ct: default)).Blocked);
    }

    [Fact]
    public async Task Hop_IsRefusedWhereTheNextColumnIsTerminal()
    {
        var h = await NewAsync();
        h.Db.AddRange(
            new EfHatchStatus { Name = "between", SortOrder = 45 },
            new EfHatchStatus { Name = "shipped", SortOrder = 50, IsTerminal = true });
        await h.Db.SaveChangesAsync();
        var between = await h.Db.Statuses.SingleAsync(s => s.Name == "between");
        var issue = await h.FileAsync("story", "the last mile", between.Id);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(between.Id);

        Assert.Equal(
            "the next column is \"shipped\", and only the operator moves work there",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Hop_IsRefusedWhereTheNextColumnIsProtected()
    {
        var h = await NewAsync();
        h.Db.AddRange(
            new EfHatchStatus { Name = "between", SortOrder = 45 },
            new EfHatchStatus { Name = "shipped", SortOrder = 50, IsProtected = true });
        await h.Db.SaveChangesAsync();
        var between = await h.Db.Statuses.SingleAsync(s => s.Name == "between");
        var issue = await h.FileAsync("story", "the last mile", between.Id);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(between.Id);

        var row = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("the next column is \"shipped\", and only its approvers move work there", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ATickedColumnWithAPlaybook_IsAHopAndNotASession()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "would otherwise dispatch normally", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        // Todo -> InProgress has a playbook seeded in NewAsync - the point is
        // that the hop takes it anyway, and hands out no playbook.
        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.True(work.Hop);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task AnIssueThatIsNotExpress_InATickedColumn_IsUnchanged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "an ordinary story", h.Todo);
        await h.TickExpressSkipsAsync(h.Todo);

        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.False(work.Hop);
        Assert.NotNull(work.Playbook);
    }

    [Fact]
    public async Task AnExpressIssue_InAnUntickedColumn_IsUnchanged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "express, but nothing skips todo", h.Todo);
        await h.ExpressAsync(issue);

        var work = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.False(work.Hop);
        Assert.NotNull(work.Playbook);
    }

    [Fact]
    public async Task ATickedDeferredColumn_HopsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "shelved and express", h.Shelved);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Shelved);

        var entry = Value(await h.Work.GetQueue(0, null, default)).SingleOrDefault(e => e.Issue.Key == Key(issue));
        if (entry is not null) Assert.False(entry.Hop);

        Assert.DoesNotContain(
            Key(issue),
            Value(await h.Work.GetQueue(0, null, default)).Where(e => e.Hop).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Express_ChangesNoOrderInTheQueue()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var top = await h.FileAsync("story", "top of todo", h.Todo, rank: 1024);
        var hop = await h.FileAsync("story", "carried across", h.Todo, rank: 2048);
        await h.ExpressAsync(hop);
        await h.TickExpressSkipsAsync(h.Todo);

        // Express is not expedite: it floats nothing, so the row still sits
        // exactly where its rank puts it.
        Assert.Equal(
            new[] { judged, top, hop }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Hop_MovesTheIssueExactlyOneColumn_ToTheBottom()
    {
        var h = await NewAsync();
        var already = await h.FileAsync("story", "already in the target column", h.InProgress, rank: 1024);
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.InProgress, moved.StatusId);
        Assert.Equal(h.InProgress, row.StatusId);
        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task Hop_WritesOneStatusChangedEventNamingTheCallerAndCarryingExpress()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
        Assert.True(System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement.GetProperty("express").GetBoolean());
        AssertColumns(e, h.Todo, h.InProgress);
    }

    // ---- Approve, the hop (HA-561) ----
    //
    // A pre-approved issue in review, with a branch MergeWork.Judge would
    // merge or bring current, is carried into the merge column with no
    // session - the hop HopKind calls Approve. Each test below cuts its own
    // merge column, since the stock harness has none.

    private static void AssertColumns(EfHatchIssueEvent e, int fromId, int toId)
    {
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(fromId, payload.GetProperty("fromId").GetInt32());
        Assert.Equal(toId, payload.GetProperty("toId").GetInt32());
    }

    private static async Task<(EfHatchStatus Approved, EfHatchIssue Issue)> ApproveEligibleAsync(Harness h)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("story", "carried into the merge column", h.Review);
        await h.PreApproveAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        return (approved, issue);
    }

    [Fact]
    public async Task Hop_MovesAPreApprovedMergeableIssueFromReviewToTheMergeColumn_ToTheBottom()
    {
        var h = await NewAsync();
        var (approved, issue) = await ApproveEligibleAsync(h);
        var already = await h.FileAsync("story", "already in the merge column", approved.Id, rank: 1024);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(approved.Id, moved.StatusId);
        Assert.Equal(approved.Id, row.StatusId);
        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_WritesOneStatusChangedEventCarryingPreapprovedTrue()
    {
        var h = await NewAsync();
        var (approved, issue) = await ApproveEligibleAsync(h);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.True(System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement.GetProperty("preapproved").GetBoolean());
        AssertColumns(e, h.Review, approved.Id);
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_WritesTheApprovalCommentNamingItsOwnRow()
    {
        var h = await NewAsync();
        var (_, issue) = await ApproveEligibleAsync(h);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Approved by its pre-approval on its own row: its branch holds main and its build passes.",
            comment.Body);
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_WritesTheApprovalCommentNamingTheAncestor()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var parent = await h.FileAsync("story", "the pre-approval's own row", h.Todo);
        await h.PreApproveAsync(parent);
        var issue = await h.FileAsync("task", "carried on its parent's pre-approval", h.Review, parentId: parent.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            $"Approved by its pre-approval from {Key(parent)}: its branch holds main and its build passes.",
            comment.Body);
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_Is409WhenTheVerdictNoLongerSaysMergeOrUpdate()
    {
        var h = await NewAsync();
        var (_, issue) = await ApproveEligibleAsync(h);
        var build = await h.Db.BuildChecks.FirstAsync(b => b.IssueId == issue.Id);
        build.Verdict = BuildVerdicts.Pending;
        await h.Db.SaveChangesAsync();

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal("its build on bbbbbbb is still running", response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_Is409WhenAnotherCallerAlreadyMovedIt()
    {
        var h = await NewAsync();
        var (approved, issue) = await ApproveEligibleAsync(h);
        issue.StatusId = approved.Id;
        await h.Db.SaveChangesAsync();

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal("no live runner is eligible to drive this project's merges", response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task Hop_OnAnApproveRow_RefusesThroughClaimGateWhenClaimed()
    {
        var h = await NewAsync();
        var (_, issue) = await ApproveEligibleAsync(h);
        await h.ClaimAsync(issue, by: "Ada");

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    /// <summary>
    /// An issue in review, filed the way the outside filer files one: through the contribution route, by
    /// the loop's key, for a pull request opened under the forge login of a member whose switch is
    /// <paramref name="optedIn"/>. Merged-clean and green, so the only thing deciding the hop is whether
    /// the filing pre-approved it.
    /// </summary>
    private static async Task<(EfHatchStatus Approved, EfHatchIssue Issue)> FiledByAMemberAsync(Harness h, bool optedIn)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);

        var person = h.Actors.AddPerson("Octavia");
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = h.ProjectId, PersonId = person.Id, Role = ProjectMemberRole.Member,
            ForgeLogin = "octo-cat", PreApprovesPullRequests = optedIn, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("story", "filed from outside", h.Review);
        var contributions = new IssueContributionController(
            h.Db, h.Actors, TestClaims.With(), h.Caller,
            new Runners(Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision()),
            h.Time);
        Value(await contributions.PutIssueContribution(
            Key(issue),
            new ContributionRequest("https://example.com/pr/1", "topic", "Octo-Cat", "FIRST_TIME_CONTRIBUTOR", null, null, null, null, null),
            default));

        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        return (approved, issue);
    }

    [Fact]
    public async Task Hop_CarriesAnOptedInMembersFiledPullRequest_ToTheMergeColumn()
    {
        var h = await NewAsync();
        var (approved, issue) = await FiledByAMemberAsync(h, optedIn: true);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        Assert.Equal(approved.Id, moved.StatusId);
        Assert.Equal(PreApprovalLevels.PreApprovedName, moved.PreApproval);
        Assert.Equal("Octavia", moved.Contribution!.PreApprovedFor);
    }

    [Fact]
    public async Task Hop_LeavesAFiledPullRequest_WhereTheMembersSwitchIsOff()
    {
        var h = await NewAsync();
        var (_, issue) = await FiledByAMemberAsync(h, optedIn: false);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(h.Review, (await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id)).StatusId);
    }

    [Fact]
    public async Task Hop_OnAnIssueThatIsNotAHop_Is409AndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "an ordinary story", h.Todo);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    [Fact]
    public async Task Hop_OnABlockedIssue_Is409CarryingTheFoldsSentenceAndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.AskAsync(issue, "per-node or global?");

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Contains("unanswered question", response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    [Fact]
    public async Task Hop_ThroughAKey_IsAllowed()
    {
        // WorkController's own harness authenticates every call as a key
        // (StubCallerIdentity.Key) - the same caller every other test in this
        // file already uses. This test exists to say so out loud: a hop
        // inherits the class's AcceptKey rather than a person-only route,
        // because the loop is exactly who calls one.
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task AnExpressPausedIssue_InATickedColumn_IsNotHopped()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "set aside, would otherwise be carried on", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.PauseAsync(issue);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            "paused - a person set it aside, and nothing picks it up until they set it back", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    // ---- The approve hop (HA-560) ----
    //
    // A pre-approved review row whose branch MergeWork.Judge would merge or
    // bring current is carried to the merge column with no session - the
    // sixth hop, HopKinds.Approve. Every other fold still holds it exactly as
    // it holds any other issue, the same contract Express holds above.

    [Fact]
    public async Task Queue_ListsAPreApprovedMergeableReviewRowAsClearAndAHopNamingTheMergeColumn()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "ready to merge", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Approve, entry.HopKind);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
        Assert.Equal("its branch holds main and its build passes", entry.ClearNote);
    }

    [Fact]
    public async Task Queue_ListsAPreApprovedBehindMergeableReviewRowAsAHopToo()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean but stale", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // Merge or update, never merge alone - a hop carries either.
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Approve, entry.HopKind);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
        Assert.Equal("bringing its branch current from main", entry.ClearNote);
    }

    [Fact]
    public async Task AnIssueThatIsPreApprovedButNotClean_IsNotAHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "conflicts with main", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // Conflicted work is real work for a session, not a fold - Fold is
        // null, so the review-fold at Dispatch.cs never fires, and this falls
        // through to the review-to-review self-move, which the stock board
        // has no playbook for.
        Assert.False(entry.Hop);
        Assert.Contains("no playbook covers", entry.Blocked);
    }

    [Fact]
    public async Task AnIssueThatIsOnlyExpress_WithAMergeableBranch_IsNotAnApproveHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "only express, not pre-approved", h.Review);
        await h.ExpressAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; express does not carry it past review, so it waits for an owner or approver to approve it",
            entry.Blocked);
    }

    [Fact]
    public async Task APreApprovedCleanIssueWithNoPullRequest_IsNotAnApproveHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "pre-approved, but no pull request yet", h.Review);
        await h.PreApprovedAsync(issue);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(
            "deadlocked - its branch merges cleanly with main and its build passes, but it is pre-approved with no pull request recorded, " +
            $"so nothing carries it past review - record its pull request with `hatch pr {Key(issue)} <url>`",
            entry.Blocked);
        Assert.True(entry.Deadlocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task APreApprovedCleanIssueOnABoardWithNoMergeColumn_IsNotAnApproveHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "pre-approved, but nowhere to merge it to", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do",
            entry.Blocked);
    }

    [Fact]
    public async Task APreApprovedCleanIssueStandingInTheMergeColumnItself_IsNotAnApproveHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "already standing in the merge column", approved.Id);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // HopKind's Approve arm requires AwaitingReview to be where the row
        // stands - once the row is the merge column itself, that fails, and
        // this falls to the ordinary merge-column fold instead.
        Assert.False(entry.Hop);
        Assert.Equal(WorkKinds.Merge, entry.Kind);
        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task ApproveHop_IsFoldedByALiveClaimSomebodyElseHolds()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "somebody's already on this", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await h.ClaimAsync(issue, by: "Ada");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.NotNull(entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ApproveHop_IsFoldedByAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await h.AskAsync(issue, "per-node or global?");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Contains("unanswered question", entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task GetWork_OnAPreApprovedMergeableReviewRow_NamesTheMergeColumnAndCarriesTheClearNote()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "ready to merge", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(approved.Id, work.ToStatus!.Id);
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Approve, work.HopKind);
        Assert.Equal("its branch holds main and its build passes", work.ClearNote);
        Assert.Null(work.Blocked);
    }

    // ---- The close hop (HA-472) ----
    //
    // A pre-approved review row with no pull request, every child done by its
    // type's own rule, is carried to the first terminal column with no
    // session - the seventh hop, HopKinds.Close. Every other fold still holds
    // it exactly as it holds any other issue, the same contract Express and
    // Approve hold above.

    [Fact]
    public async Task Queue_ListsAPreApprovedReviewRowWithADoneChildAsClearAndAHopNamingDone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task Queue_ListsAPreApprovedEpicRowWithADoneChildAsACloseHopToo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("epic", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("story", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task Queue_ListsAPreApprovedReflectionRowWithADoneChildAsACloseHopToo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("reflection", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("story", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task Queue_ListsAPreApprovedEpicRowWithOnlyADeferredChildAsACloseHopToo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("epic", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("story", "shelved, not counted", h.Shelved, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // FamilyGate.EpicFold excludes a deferred child entirely - not open,
        // not counted - so this is still a close hop, the one place Close and
        // a plain OpenChildren fold would disagree.
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task AStoryWithOnlyADeferredChild_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "not an epic", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "shelved, still counted as open", h.Shelved, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // FamilyGate.OpenChildren counts a deferred child as open, so this is
        // not a close hop - the review self-move falls through to
        // ReviewWork.Judge's own fold instead.
        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task AChildlessPreApprovedReviewRowWithNoPullRequest_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing to close against", h.Review);
        await h.PreApprovedAsync(issue);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    // ---- A ticket finished with no code (AR-54) ----
    //
    // The declaration is a claim that the work needed no branch. A
    // pre-approved declared row is the close hop's whether or not anything is
    // filed under it; one that is not stands in review for a person.

    [Fact]
    public async Task Queue_ListsAPreApprovedChildlessReviewRowThatDeclaredNoCodeAsACloseHopToDone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task HopWork_OnADeclaredNoCodeRow_ClosesItAndSaysSoOnTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Closed by its pre-approval on its own row: finished with no code - the setting was already right.",
            comment.Body);
        var e = Assert.Single(row.Events, ev => ev.Kind == EfHatchIssueEvent.StatusChanged);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("preapproved").GetBoolean());
        Assert.True(payload.GetProperty("nocode").GetBoolean());
    }

    // ---- The changelog task, filed as an issue closes ----

    [Fact]
    public async Task HopWork_ClosingAParentlessIssue_FilesTheChangelogTask()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/owner/repo.git");
        repo.Changelog = true;
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        await AssertChangelogTaskFiledAsync(h, issue);
    }

    [Fact]
    public async Task MergedWork_ClosingAParentlessIssue_FilesTheChangelogTask()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/owner/repo.git");
        repo.Changelog = true;
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        await AssertChangelogTaskFiledAsync(h, issue);
    }

    [Fact]
    public async Task LandedWork_ClosingAParentlessIssue_FilesTheChangelogTask()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var repo = await h.BindRepositoryAsync("https://example.com/o/r");
        repo.Changelog = true;
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        Value(await h.Work.LandedWork(Key(issue), default));

        await AssertChangelogTaskFiledAsync(h, issue, "example.com/o/r");
    }

    // ---- A merge moves the trunk under every other clean check ----

    private const string MergedPr = "https://example.com/o/r/pull/1";

    private static Task<List<EfHatchMergeCheck>> ChecksOfAsync(Harness h, EfHatchIssue issue) =>
        h.Db.MergeChecks.AsNoTracking().IgnoreQueryFilters().Where(m => m.IssueId == issue.Id).ToListAsync();

    private static async Task MergeAsync(Harness h, EfHatchIssue issue)
    {
        await h.SetPullRequestAsync(issue, MergedPr);
        await h.Work.MergedWork(Key(issue), new PullRequestMergedRequest(MergedPr, "somewhere:/checkouts/one"), default);
    }

    [Fact]
    public async Task MergedWork_MarksASiblingsCleanCheckAsNoLongerHoldingTheTrunk()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var merged = await h.FileAsync("task", "merging", h.Review);
        var sibling = await h.FileAsync("task", "next in the train", h.Review);
        await h.VerdictAsync(merged, MergeVerdicts.Clean, holdsTrunk: true);
        await h.VerdictAsync(sibling, MergeVerdicts.Clean, holdsTrunk: true);
        var before = (await ChecksOfAsync(h, sibling)).Single();
        var eventsBefore = await h.Db.IssueEvents.CountAsync(e => e.IssueId == sibling.Id);

        await MergeAsync(h, merged);

        var after = (await ChecksOfAsync(h, sibling)).Single();
        Assert.False(after.HoldsTrunk);
        Assert.Equal(before.TrunkSha, after.TrunkSha);
        Assert.Equal(before.BranchSha, after.BranchSha);
        Assert.Equal(before.CheckedAt, after.CheckedAt);
        Assert.Equal(before.Verdict, after.Verdict);
        Assert.Equal(eventsBefore, await h.Db.IssueEvents.CountAsync(e => e.IssueId == sibling.Id));
    }

    [Fact]
    public async Task MergedWork_LeavesChecksThatItDidNotMoveUnderAlone()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var merged = await h.FileAsync("task", "merging", h.Review);
        var otherTrunk = await h.FileAsync("task", "on another trunk", h.Review);
        var otherRepo = await h.FileAsync("task", "on another repository", h.Review);
        var conflicted = await h.FileAsync("task", "conflicted", h.Review);
        var unknown = await h.FileAsync("task", "never judged", h.Review);
        await h.VerdictAsync(merged, MergeVerdicts.Clean, holdsTrunk: true);
        await h.VerdictAsync(otherTrunk, MergeVerdicts.Clean, trunk: "release", holdsTrunk: true);
        await h.VerdictAsync(otherRepo, MergeVerdicts.Clean, remote: "https://example.com/o/elsewhere", holdsTrunk: true);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, holdsTrunk: true);
        await h.VerdictAsync(unknown, MergeVerdicts.Clean, holdsTrunk: null);

        await MergeAsync(h, merged);

        Assert.True((await ChecksOfAsync(h, merged)).Single().HoldsTrunk);
        Assert.True((await ChecksOfAsync(h, otherTrunk)).Single().HoldsTrunk);
        Assert.True((await ChecksOfAsync(h, otherRepo)).Single().HoldsTrunk);
        Assert.True((await ChecksOfAsync(h, conflicted)).Single().HoldsTrunk);
        Assert.Null((await ChecksOfAsync(h, unknown)).Single().HoldsTrunk);
    }

    [Fact]
    public async Task MergedWork_MarksASiblingInAnotherProjectThatBindsTheSameRepository()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var otherProject = await h.AddProjectAsync("OTH");
        var (canonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        h.Db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = otherProject, Remote = "https://example.com/o/r", Canonical = canonical!, SortOrder = 0, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        var merged = await h.FileAsync("task", "merging", h.Review);
        var here = await h.FileAsync("task", "same project", h.Review);
        var there = await h.FileAsync("task", "other project", h.Review, projectId: otherProject);
        await h.VerdictAsync(merged, MergeVerdicts.Clean, holdsTrunk: true);
        await h.VerdictAsync(here, MergeVerdicts.Clean, holdsTrunk: true);
        await h.VerdictAsync(there, MergeVerdicts.Clean, holdsTrunk: true);

        await MergeAsync(h, merged);

        Assert.False((await ChecksOfAsync(h, here)).Single().HoldsTrunk);
        Assert.False((await ChecksOfAsync(h, there)).Single().HoldsTrunk);
    }

    // ---- The changelog message, queued as an issue closes ----

    [Fact]
    public async Task HopWork_ClosingAParentlessIssue_QueuesTheChangelogMessage()
    {
        var h = await NewAsync();
        await h.ChangelogRoomAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        await AssertChangelogMessageAsync(h, issue);
    }

    [Fact]
    public async Task MergedWork_ClosingAParentlessIssue_QueuesTheChangelogMessage()
    {
        var h = await NewAsync();
        await h.ChangelogRoomAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        await AssertChangelogMessageAsync(h, issue);
    }

    [Fact]
    public async Task MergedWork_OnAStory_QueuesOneMessage_AndNoneForTheTasksItCarries()
    {
        var h = await NewAsync();
        await h.ChangelogRoomAsync();
        var story = await h.FileAsync("story", "shared pull request", h.Review);
        await h.SetPullRequestAsync(story, "https://example.com/o/r/pull/1");
        await h.FileAsync("task", "a part", h.Review, parentId: story.Id);

        await h.Work.MergedWork(
            Key(story), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        await AssertChangelogMessageAsync(h, story);
    }

    [Fact]
    public async Task LandedWork_ClosingAParentlessIssue_QueuesTheChangelogMessage()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        await h.ChangelogRoomAsync();
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        Value(await h.Work.LandedWork(Key(issue), default));

        await AssertChangelogMessageAsync(h, issue);
    }

    private static async Task AssertChangelogMessageAsync(Harness h, EfHatchIssue closed)
    {
        var row = await h.Db.ChatMessages.IgnoreQueryFilters().SingleAsync();
        Assert.Equal("changelog", row.Kind);
        Assert.Equal($"issue:{closed.Id}", row.Subject);
        Assert.Equal(h.ProjectId, row.ProjectId);
        var content = ChatMessageContent.Read(row.Content)!;
        Assert.Equal($"{Key(closed)} {closed.Title}", content.Title);
        Assert.Equal("shipped", content.TitlePrefix);
        Assert.Equal(closed.Type, content.TitleType);
        Assert.Equal(Key(closed), content.TitleLink!.Label);
        Assert.Equal(h.Done, (await h.Db.Issues.SingleAsync(i => i.Id == closed.Id)).StatusId);
    }

    [Fact]
    public async Task MergedWork_OnAStoryTheTasksItCarriesDone_FileNoChangelogTaskOfTheirOwn()
    {
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync("https://example.com/owner/repo.git");
        repo.Changelog = true;
        var story = await h.FileAsync("story", "shared pull request", h.Review);
        await h.SetPullRequestAsync(story, "https://example.com/o/r/pull/1");
        await h.FileAsync("task", "a part", h.Review, parentId: story.Id);

        await h.Work.MergedWork(
            Key(story), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var record = await h.Db.ChangelogTasks.SingleAsync();
        Assert.Equal(story.Id, record.SourceIssueId);
    }

    /// <summary>
    /// HA-2361's last acceptance, chained: each link has its own test, and this
    /// one follows a single close from the close hop to a file the board reads
    /// as current, so a seam between two of them is checked too.
    /// </summary>
    [Fact]
    public async Task ChangelogLoop_APreApprovedEpicClosed_RunsToACurrentFile()
    {
        const string remote = "https://example.com/owner/repo.git";
        const string origin = "https://hatch.test";
        var h = await NewAsync();
        var repo = await h.BindRepositoryAsync(remote);
        repo.Changelog = true;
        await h.Db.SaveChangesAsync();
        var epic = await h.FileAsync("epic", "ready to close", h.Review);
        await h.PreApprovedAsync(epic);
        await h.FileAsync("story", "the only child", h.Done, parentId: epic.Id);

        // The harness numbers what it files itself; the project's own counter, which the filed task takes, must come after them.
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).NextIssueNumber = 3;
        await h.Db.SaveChangesAsync();

        // The close hop files exactly one task, in the column that feeds implementation.
        Value(await h.Work.HopWork(Key(epic), null, null, null, default));

        Assert.Equal(h.Done, (await h.Db.Issues.SingleAsync(i => i.Id == epic.Id)).StatusId);
        var record = await h.Db.ChangelogTasks.SingleAsync();
        Assert.Equal(epic.Id, record.SourceIssueId);
        var task = await h.Db.Issues.SingleAsync(i => i.Id == record.IssueId);
        Assert.Equal(epic.Id, task.ParentId);
        Assert.Equal($"Record {Key(epic)} in the changelog", task.Title);
        Assert.Equal(h.Todo, task.StatusId);

        // The board carries it into implementation, as the parent hop does.
        await h.TickParentPullsAsync(h.Todo);
        Value(await h.Work.HopWork(Key(task), [remote], null, null, default));
        Assert.Equal(h.InProgress, (await h.Db.Issues.SingleAsync(i => i.Id == task.Id)).StatusId);

        // The runner reads the file the board answers with and puts those bytes back.
        var options = Options.Create(new HatchOptions { PublicBaseUrl = origin });
        var served = await new ChangelogController(h.Db, h.Time, options).GetChangelogFile(remote, default);
        var yaml = Assert.IsType<ContentResult>(served).Content!;
        var issuesBefore = await h.Db.Issues.CountAsync();
        var put = new ChangelogFileController(h.Db, new StubActorDirectory(), h.Caller, h.Time, options, new RankService(h.Db), NullLogger<ChangelogFileController>.Instance);

        var stored = Value(await put.PutChangelogFile(
            new ChangelogFileRequest(
                remote, "main", new string('1', 40), Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(yaml)), null, "box:/work/repo"),
            default));

        Assert.Equal(ChangelogFile.CurrentState, stored.State);
        Assert.Null(stored.Behind);
        Assert.Contains($"key: {Key(epic)}", yaml);
        Assert.DoesNotContain(Key(task), yaml);
        Assert.DoesNotContain(task.Title, yaml);
        Assert.Equal(issuesBefore, await h.Db.Issues.CountAsync());
        Assert.Single(await h.Db.ChangelogTasks.ToListAsync());
    }

    private static async Task AssertChangelogTaskFiledAsync(Harness h, EfHatchIssue closed, string canonical = "example.com/owner/repo")
    {
        var record = await h.Db.ChangelogTasks.SingleAsync();
        Assert.Equal(closed.Id, record.SourceIssueId);
        Assert.Equal(canonical, record.Canonical);

        var task = await h.Db.Issues.SingleAsync(i => i.Id == record.IssueId);
        Assert.Equal($"Record {Key(closed)} in the changelog", task.Title);
        Assert.Equal(ChangelogTasks.Actor, task.CreatedBy);

        var filed = await h.Db.IssueEvents.SingleAsync(e => e.IssueId == closed.Id && e.Kind == EfHatchIssueEvent.ChangelogTaskFiled);
        Assert.Equal(ChangelogTasks.Actor, filed.Actor);
    }

    [Fact]
    public async Task HopWork_OnADeclaredNoCodeRow_NamesTheAncestorWhosePreApprovalCarriedIt()
    {
        var h = await NewAsync();
        var grandparent = await h.FileAsync("story", "the pre-approval's own row", h.Todo);
        await h.PreApproveAsync(grandparent);
        var issue = await h.FileAsync("task", "needed no change", h.Review, parentId: grandparent.Id);
        await h.DeclareNoCodeAsync(issue, "already done upstream");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            $"Closed by its pre-approval from {Key(grandparent)}: finished with no code - already done upstream.",
            comment.Body);
    }

    [Fact]
    public async Task ATaskThatDependsOnADeclaredNoCodeRow_IsDispatchedOnceTheCloseHopIsTaken()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("task", "needed no change", h.Review, rank: 1024);
        await h.PreApprovedAsync(first);
        await h.DeclareNoCodeAsync(first, "the setting was already right");
        var second = await h.FileAsync("task", "waits on the first", h.Todo, rank: 1024);
        await h.DependsAsync(second, first);

        var waiting = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(second));
        Assert.NotNull(waiting.Blocked);

        await h.Work.HopWork(Key(first), null, null, null, default);

        Assert.Equal(Key(second), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnExpressOnlyReviewRowThatDeclaredNoCode_IsFoldedForAPersonToClose()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.ExpressAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(NoCode.Sentence, entry.Blocked);
    }

    [Fact]
    public async Task ADeclaredNoCodeRowWithAnOpenChild_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "declared, but not finished", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the children are the work");
        await h.FileAsync("task", "still open", h.Todo, parentId: issue.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

        Assert.False(entry.Hop);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ADeclaredNoCodeTask_IsNotWaitingOnTheStorysPullRequest(string type)
    {
        var h = await NewAsync();
        var (_, task) = await OnePrParentAsync(h, type);
        await h.DeclareNoCodeAsync(task, "nothing to push");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.DoesNotContain("waiting on", entry.Blocked);
        Assert.Equal(NoCode.Sentence, entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_APreApprovedDeclaredNoCodeTask_IsACloseHop(string type)
    {
        var h = await NewAsync();
        var (_, task) = await OnePrParentAsync(h, type);
        await h.PreApprovedAsync(task);
        await h.DeclareNoCodeAsync(task, "nothing to push");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task APreApprovedParentWithADoneChildButAPullRequest_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "has a pull request after all", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // Not an Approve hop either - MergeWork.Judge with nothing recorded
        // is Pending, not Merge/Update.
        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task AnExpressOnlyParentWithADoneChild_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "express, not pre-approved", h.Review);
        await h.ExpressAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task APreApprovedParentWithAnOpenChild_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "still in flight", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "still open", h.Todo, parentId: issue.Id);

        // The child itself is walkable (todo, not terminal), so it shows up
        // as its own row alongside the parent's - pick the parent's out by key.
        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task Queue_ListsAReviewRowWithADoneChildInASettingOnProjectAsACloseHop()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close, by the setting", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task GetWork_OnAReviewRowWithADoneChildInASettingOnProject_NamesDoneAndIsAHop()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close, by the setting", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(h.Done, work.ToStatus!.Id);
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Close, work.HopKind);
        Assert.Null(work.Blocked);
    }

    [Fact]
    public async Task Queue_ListsAnEpicWithOnlyAShelvedChildInASettingOnProjectAsACloseHop()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("epic", "ready to close, by the setting", h.Review);
        await h.FileAsync("story", "shelved", h.Shelved, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Theory]
    [InlineData("story", "task")]
    [InlineData("epic", "story")]
    public async Task AParentWithAnOpenChildInASettingOnProject_IsNotACloseHop(string type, string childType)
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync(type, "still in flight", h.Review);
        await h.FileAsync(childType, "still open", h.Todo, parentId: issue.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task AParentWithADoneChildInASettingOffProject_WhenNotPreApproved_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "neither pre-approved nor the setting", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task AParentWithADoneChildButAPullRequestInASettingOnProject_IsNotACloseHop()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "has a pull request", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // Not an Approve hop either - it is not pre-approved.
        Assert.False(entry.Hop);
        Assert.Contains("no runner has checked its branch", entry.Blocked);
    }

    [Fact]
    public async Task ADeclaredNoCodeChildlessTaskInASettingOnProject_WhenNotPreApproved_IsNotACloseHop()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "declared, but only the setting", h.Review);
        await h.DeclareNoCodeAsync(issue, "nothing to push");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.NotNull(entry.Blocked);
    }

    [Fact]
    public async Task Queue_ListsADeclaredNoCodeChildlessReviewRowInASettingOnProjectAsACloseHop()
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync();
        var issue = await h.FileAsync("task", "declared, closed by the setting", h.Review);
        await h.DeclareNoCodeAsync(issue, "nothing to push");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
        Assert.Equal(h.Done, entry.ToStatus!.Id);
        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task HopWork_OnADeclaredNoCodeRowInASettingOnProject_ClosesItUnderTheSetting()
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync();
        var issue = await h.FileAsync("task", "declared, closed by the setting", h.Review);
        await h.DeclareNoCodeAsync(issue, "nothing to push");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            $"Closed under {Key(issue)}'s setting, a no-code declaration closes the ticket: finished with no code - nothing to push.",
            comment.Body);
        var e = Assert.Single(row.Events, ev => ev.Kind == EfHatchIssueEvent.StatusChanged);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("nocode", payload.GetProperty("approved").GetString());
        Assert.True(payload.GetProperty("nocode").GetBoolean());
        Assert.False(payload.TryGetProperty("preapproved", out _));
    }

    [Fact]
    public async Task ADeclaredNoCodeChildlessReviewRowInASettingOffProject_IsNotACloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "declared, but the setting is off", h.Review);
        await h.DeclareNoCodeAsync(issue, "nothing to push");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(NoCode.Sentence, entry.Blocked);
    }

    [Fact]
    public async Task ADeclaredNoCodeRowWithAnOpenChildInASettingOnProject_IsNotACloseHop()
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync();
        var issue = await h.FileAsync("story", "declared, but not finished", h.Review);
        await h.DeclareNoCodeAsync(issue, "the children are the work");
        await h.FileAsync("task", "still open", h.Todo, parentId: issue.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AnUndeclaredChildlessReviewRowInASettingOnProject_IsNotACloseHop()
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync();
        var issue = await h.FileAsync("task", "never declared", h.Review);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task HopWork_OnAPreApprovedDeclaredNoCodeRowInASettingOnProject_KeepsThePreApprovalCommentAndPayload()
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Closed by its pre-approval on its own row: finished with no code - the setting was already right.",
            comment.Body);
        var e = Assert.Single(row.Events, ev => ev.Kind == EfHatchIssueEvent.StatusChanged);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("preapproved").GetBoolean());
        Assert.True(payload.GetProperty("nocode").GetBoolean());
    }

    [Fact]
    public async Task CloseHop_IsFoldedByALiveClaimSomebodyElseHolds()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "somebody's already on this", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await h.ClaimAsync(issue, by: "Ada");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.NotNull(entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task CloseHop_IsFoldedByAnUnansweredQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await h.AskAsync(issue, "per-node or global?");

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Contains("unanswered question", entry.Blocked);
        Assert.False(entry.Hop);
    }

    // ---- A stopped child stays stopped ----
    //
    // A person asked whether to shelve or keep a child finds it where the
    // session left it. Each test asks on the child only, never on the running
    // parent, and each carries a control: the same child with no question
    // moves, so the question is the only thing holding it.

    private static async Task<EfHatchIssue> RunningEpicAsync(Harness h)
    {
        await h.TickWipAsync(h.InProgress, h.Review);
        return await h.FileAsync("epic", "the running epic", h.InProgress);
    }

    [Fact]
    public async Task AChildInTheFeederColumn_WithAQuestion_IsNotHandedOut_AndTheQueueNamesTheQuestion()
    {
        var h = await NewAsync();
        var epic = await RunningEpicAsync(h);
        var child = await h.FileAsync("story", "the stopped child", h.Todo, parentId: epic.Id);
        await h.ExpressAsync(child);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.AskAsync(child, "shelve it or keep it?");

        var entry = EntryFor(await h.Work.GetQueue(0, null, default), child);
        var work = Value(await h.Work.GetWork(Key(child), null, default));

        Assert.False(entry.Hop);
        Assert.Contains("unanswered question", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.Contains("unanswered question", work.Blocked);
        Assert.Equal(h.Todo, (await h.Db.Issues.FirstAsync(i => i.Id == child.Id)).StatusId);
    }

    [Fact]
    public async Task AChildInTheBacklog_WithAQuestion_IsNotPulledByTheUnderHop()
    {
        var h = await NewAsync();
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await RunningEpicAsync(h);
        var control = await h.FileAsync("story", "no question", h.Inbox, parentId: epic.Id);
        var child = await h.FileAsync("story", "the stopped child", h.Inbox, parentId: epic.Id);
        await h.AskAsync(child, "shelve it or keep it?");

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.True(EntryFor(queue, control).Hop);
        Assert.Equal(HopKinds.Under, EntryFor(queue, control).HopKind);
        Assert.False(EntryFor(queue, child).Hop);
        Assert.Contains("unanswered question", EntryFor(queue, child).Blocked);
    }

    [Fact]
    public async Task AChildInTheFeederColumn_WithAQuestion_IsNotPulledByTheParentHop()
    {
        var h = await NewAsync();
        await h.TickParentPullsAsync(h.Todo);
        var story = await h.FileAsync("story", "the running story", h.InProgress);
        var control = await h.FileAsync("task", "no question", h.Todo, parentId: story.Id);
        var child = await h.FileAsync("task", "the stopped child", h.Todo, parentId: story.Id);
        await h.AskAsync(child, "shelve it or keep it?");

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.True(EntryFor(queue, control).Hop);
        Assert.Equal(HopKinds.Parent, EntryFor(queue, control).HopKind);
        Assert.False(EntryFor(queue, child).Hop);
        Assert.Contains("unanswered question", EntryFor(queue, child).Blocked);
    }

    [Fact]
    public async Task AChildInReview_WithAQuestion_IsNotCarriedByTheApproveHop()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var epic = await RunningEpicAsync(h);
        var control = await ReadyToMergeAsync(h, parentId: epic.Id);
        var child = await h.FileAsync("story", "the stopped child", h.Review, parentId: epic.Id);
        await h.PreApprovedAsync(child);
        await h.SetPullRequestAsync(child, "https://example.com/o/r/pull/2");
        await h.VerdictAsync(child, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(child, BuildVerdicts.Passed);
        await h.AskAsync(child, "shelve it or keep it?");

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.True(EntryFor(queue, control).Hop);
        Assert.Equal(HopKinds.Approve, EntryFor(queue, control).HopKind);
        Assert.False(EntryFor(queue, child).Hop);
        Assert.Contains("unanswered question", EntryFor(queue, child).Blocked);
    }

    [Fact]
    public async Task AChildInReview_WithAQuestion_IsNotCarriedByTheCloseHop()
    {
        var h = await NewAsync();
        var epic = await RunningEpicAsync(h);
        var control = await h.FileAsync("story", "no question", h.Review, parentId: epic.Id);
        await h.PreApprovedAsync(control);
        await h.FileAsync("task", "its only task", h.Done, parentId: control.Id);
        var child = await h.FileAsync("story", "the stopped child", h.Review, parentId: epic.Id);
        await h.PreApprovedAsync(child);
        await h.FileAsync("task", "its only task", h.Done, parentId: child.Id);
        await h.AskAsync(child, "shelve it or keep it?");

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.True(EntryFor(queue, control).Hop);
        Assert.Equal(HopKinds.Close, EntryFor(queue, control).HopKind);
        Assert.False(EntryFor(queue, child).Hop);
        Assert.Contains("unanswered question", EntryFor(queue, child).Blocked);
    }

    [Fact]
    public async Task AChildsQuestion_ShowsInTheHouseList_NamingTheChild()
    {
        var h = await NewAsync();
        var epic = await RunningEpicAsync(h);
        var child = await h.FileAsync("story", "the stopped child", h.Todo, parentId: epic.Id);
        var other = await h.FileAsync("story", "an unrelated story", h.Inbox);
        await h.AskAsync(child, "shelve it or keep it?");
        await h.AskAsync(other, "per-node or global?");

        var questions = Value(await new QuestionsController(h.Db).GetQuestions());

        var mine = Assert.Single(questions, q => q.IssueKey == Key(child));
        Assert.Equal("the stopped child", mine.IssueTitle);
        Assert.Equal("shelve it or keep it?", mine.Body);
        Assert.Contains(questions, q => q.IssueKey == Key(other));
    }

    [Fact]
    public async Task AnsweringAChildsQuestion_LetsItMoveAgain_AndMovesNothing()
    {
        var h = await NewAsync();
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await RunningEpicAsync(h);
        var child = await h.FileAsync("story", "the stopped child", h.Inbox, parentId: epic.Id);
        var question = await h.AskAsync(child, "shelve it or keep it?");
        Assert.False(EntryFor(await h.Work.GetQueue(0, null, default), child).Hop);
        var before = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == child.Id);

        await h.AnswerAsync(child, question, "keep it");

        var after = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == child.Id);
        var entry = EntryFor(await h.Work.GetQueue(0, null, default), child);
        Assert.Equal((before.StatusId, before.Rank), (after.StatusId, after.Rank));
        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
    }

    // ---- Question levels: hold folds every move, build folds what would merge or close ----

    private static async Task<EfHatchComment> AskAtAsync(Harness h, EfHatchIssue issue, string level)
    {
        var question = await h.AskAsync(issue, "per-node or global?");
        question.Level = level;
        await h.Db.SaveChangesAsync();
        return question;
    }

    private static QueueEntryDto EntryFor(ActionResult<IReadOnlyList<QueueEntryDto>> queue, EfHatchIssue issue) =>
        Value(queue).Single(e => e.Issue.Key == Key(issue));

    /// <summary>A pre-approved story in review that would be carried into the merge column.</summary>
    private static async Task<EfHatchIssue> ReadyToMergeAsync(Harness h, long? parentId = null)
    {
        var issue = await h.FileAsync("story", "ready to merge", h.Review, parentId: parentId);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        return issue;
    }

    private static async Task<EfHatchIssue> ReadyToMergeUnderAsync(Harness h, EfHatchIssue parent, string title, bool optOut)
    {
        var issue = await h.FileAsync("task", title, h.Review, parentId: parent.Id);
        if (optOut) issue.PreApproval = PreApprovalLevels.None;
        await h.Db.SaveChangesAsync();
        await h.SetPullRequestAsync(issue, $"https://example.com/o/r/pull/{issue.Number}");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        return issue;
    }

    private static async Task AddApprovedAsync(Harness h)
    {
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Question_AtHold_FoldsEveryMoveWithTodaysSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting on a person", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await AskAtAsync(h, issue, QuestionLevels.HoldName);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("1 unanswered question - it is waiting on a person, not on an agent", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
    }

    [Fact]
    public async Task Question_AtHoldOnAnEpic_FoldsAStoryBeneathItNamingTheEpic()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.InProgress, rank: 4096);
        var story = await h.FileAsync("story", "beneath it", h.Todo, parentId: epic.Id);
        await h.ExpressAsync(story);
        await h.TickExpressSkipsAsync(h.Todo);
        await AskAtAsync(h, epic, QuestionLevels.HoldName);

        var entry = EntryFor(await h.Work.GetQueue(0, null, default), story);

        Assert.Equal($"1 unanswered question on {Key(epic)} - it is waiting on a person, not on an agent", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
    }

    [Fact]
    public async Task Question_AtBuild_DispatchesAStoryInToDoAsUsual()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "being built", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await AskAtAsync(h, issue, QuestionLevels.BuildName);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Question_AtBuild_FoldsTheApproveHop()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var issue = await ReadyToMergeAsync(h);
        await AskAtAsync(h, issue, QuestionLevels.BuildName);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal($"1 unanswered question at build on {Key(issue)} - it is built, and a person answers before it merges", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task Question_AtBuild_FoldsTheCloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await AskAtAsync(h, issue, QuestionLevels.BuildName);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal($"1 unanswered question at build on {Key(issue)} - it is built, and a person answers before it merges", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    /// <summary>
    /// A question at hold with a recommendation, asked two hours ago, then settled by the sweep to the project's
    /// <paramref name="level"/> - the board's own path to a level, not a row written by hand.
    /// </summary>
    private static async Task<EfHatchComment> SettledByTheSweepAsync(
        Harness h, EfHatchIssue issue, string level, IReadOnlyList<QuestionOptionDto>? options = null)
    {
        var question = await h.AskAsync(issue, "per-node or global?");
        question.CreatedAt = Now.AddHours(-2);
        question.Undo = QuestionUndo.Easy;
        question.Options = Questions.WriteOptions(options ?? RecommendedOption);
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.QuestionClockEasyMinutes = 60;
        project.QuestionClockLevel = level;
        await h.Db.SaveChangesAsync();

        await new QuestionSettleJob(h.Db, h.Time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default);

        Assert.Equal(level, (await h.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == question.Id)).Level);
        return question;
    }

    [Fact]
    public async Task Question_SettledToBuildByTheSweep_DispatchesAStoryInToDo_WhereItHeldAtHold()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting a while", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        var asked = await h.AskAsync(issue, "per-node or global?");
        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        h.Db.Comments.Remove(asked);
        await h.Db.SaveChangesAsync();

        await SettledByTheSweepAsync(h, issue, QuestionLevels.BuildName);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Question_SettledOnTheFallbackByTheSweep_IsCarriedInBuildPastWithIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting a while", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await SettledByTheSweepAsync(h, issue, QuestionLevels.BuildName, QuestionSettleWorld.Chore);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal("skip", Assert.Single(work.BuildPast!).SettledOn);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName, true)]
    [InlineData(QuestionLevels.MergeName, false)]
    public async Task Question_SettledByTheSweep_HoldsTheApproveHopAtBuild_AndFreesItAtMerge(string level, bool held)
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var issue = await ReadyToMergeAsync(h);
        await SettledByTheSweepAsync(h, issue, level);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        if (held)
        {
            Assert.Equal($"1 unanswered question at build on {Key(issue)} - it is built, and a person answers before it merges", entry.Blocked);
            Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
            Assert.False(entry.Hop);
        }
        else
        {
            Assert.Null(entry.Blocked);
            Assert.True(entry.Hop);
            Assert.Equal(HopKinds.Approve, entry.HopKind);
        }
    }

    [Fact]
    public async Task Question_AtBuildOnAnEpic_DispatchesAStoryBeneathAndFoldsItsApproveHopNamingTheEpic()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var epic = await h.FileAsync("epic", "the epic", h.InProgress, rank: 4096);
        var building = await h.FileAsync("story", "being built", h.Todo, parentId: epic.Id);
        await h.ExpressAsync(building);
        await h.TickExpressSkipsAsync(h.Todo);
        var merging = await ReadyToMergeAsync(h, parentId: epic.Id);
        await AskAtAsync(h, epic, QuestionLevels.BuildName);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Null(EntryFor(queue, building).Blocked);
        var held = EntryFor(queue, merging);
        Assert.Equal($"1 unanswered question at build on {Key(epic)} - it is built, and a person answers before it merges", held.Blocked);
        Assert.Equal(BlockedKinds.Person, held.BlockedKind);
    }

    [Fact]
    public async Task Question_AtBuild_InATrunkProject_FoldsTheMoveIntoImplementationAndLetsEarlierMovesGo()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var building = await h.FileAsync("story", "about to be built", h.Todo);
        var earlier = await h.FileAsync("story", "not yet in to do", h.Inbox);
        await h.ExpressAsync(building);
        await h.ExpressAsync(earlier);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.TickExpressSkipsAsync(h.Inbox);
        await AskAtAsync(h, building, QuestionLevels.BuildName);
        await AskAtAsync(h, earlier, QuestionLevels.BuildName);

        var queue = await h.Work.GetQueue(0, null, default);

        var held = EntryFor(queue, building);
        Assert.Equal($"1 unanswered question at build on {Key(building)} - it is built, and a person answers before it merges", held.Blocked);
        Assert.Equal(BlockedKinds.Person, held.BlockedKind);
        Assert.Null(EntryFor(queue, earlier).Blocked);
    }

    [Fact]
    public async Task Question_AtMerge_FoldsNothing()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var building = await h.FileAsync("story", "being built", h.Todo);
        await h.ExpressAsync(building);
        await h.TickExpressSkipsAsync(h.Todo);
        var merging = await ReadyToMergeAsync(h);
        await AskAtAsync(h, building, QuestionLevels.MergeName);
        await AskAtAsync(h, merging, QuestionLevels.MergeName);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Null(EntryFor(queue, building).Blocked);
        var merged = EntryFor(queue, merging);
        Assert.Null(merged.Blocked);
        Assert.True(merged.Hop);
        Assert.Equal(HopKinds.Approve, merged.HopKind);
    }

    [Fact]
    public async Task Question_AtMerge_DoesNotFoldTheCloseHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await AskAtAsync(h, issue, QuestionLevels.MergeName);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName)]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task Question_OnADangerousIssue_IsFoldedAtAnyLevelNamingBoth(string level)
    {
        var h = await NewAsync();
        var issue = await FileFlaggedAsync(h);
        await AskAtAsync(h, issue, level);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            $"1 unanswered question on {Key(issue)}, and it is flagged dangerous (load-tests the API) - a person answers before any of it moves",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
    }

    [Fact]
    public async Task Question_OnADangerousAncestor_FoldsAChildWhoseOwnQuestionIsAtMerge()
    {
        var h = await NewAsync();
        var epic = await FileFlaggedAsync(h);
        var story = await h.FileAsync("story", "beneath it", h.Todo, parentId: epic.Id);
        await h.ExpressAsync(story);
        await h.TickExpressSkipsAsync(h.Todo);
        await AskAtAsync(h, story, QuestionLevels.MergeName);

        var entry = EntryFor(await h.Work.GetQueue(0, null, default), story);

        Assert.Equal(
            $"1 unanswered question on {Key(story)}, and it is flagged dangerous (load-tests the API) - a person answers before any of it moves",
            entry.Blocked);
    }

    [Fact]
    public async Task Question_OnARowInTheMergesColumn_IsJudgedByTheMergeJudgeFirst()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "waiting to merge", merges.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await AskAtAsync(h, issue, QuestionLevels.HoldName);

        var entry = EntryFor(await h.Work.GetQueue(0, null, default), issue);

        Assert.DoesNotContain("unanswered question", entry.Blocked);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName, true)]
    [InlineData(QuestionLevels.BuildName, true)]
    [InlineData(QuestionLevels.MergeName, false)]
    public async Task VerdictWork_PassWithAQuestion_StaysInReviewAtHoldAndBuild_AndMergesAtMerge(string level, bool stays)
    {
        var h = await NewAsync();
        var playbookId = await ReviewCheckAsync(h);
        var approved = await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "being checked", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        await AskAtAsync(h, issue, level);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        Value(await h.Work.VerdictWork(Key(issue), token, ct: default));
        var row = await h.Db.Issues.Include(i => i.Events).Include(i => i.Comments).FirstAsync(i => i.Id == issue.Id);
        var verdictRow = await h.Db.Verdicts.FirstAsync(v => v.IssueId == issue.Id);

        Assert.NotNull(verdictRow.AppliedAt);
        Assert.Contains(row.Comments, c => c.Kind == EfHatchComment.Verdict && c.Body == "looks right");

        if (stays)
        {
            Assert.Equal(h.Review, row.StatusId);
            Assert.Empty(row.Events.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged));
            Assert.Contains(row.Comments, c => c.Body.StartsWith($"Passed its check and stays in review - 1 unanswered question", StringComparison.Ordinal));
            Assert.DoesNotContain(row.Comments, c => c.Body.StartsWith("Approved by", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(approved.Id, row.StatusId);
            Assert.Contains(row.Comments, c => c.Body.StartsWith("Approved by", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task GetWork_OnAPreApprovedReviewRowWithADoneChild_NamesDoneAndIsAHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));

        Assert.Equal(h.Done, work.ToStatus!.Id);
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Close, work.HopKind);
        Assert.Null(work.Blocked);
    }

    [Fact]
    public async Task HopWork_MovesAPreApprovedReviewRowWithADoneChild_ToDone()
    {
        var h = await NewAsync();
        var already = await h.FileAsync("story", "already in done", h.Done, rank: 1024);
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Done, moved.StatusId);
        Assert.Equal(h.Done, row.StatusId);
        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task HopWork_OnACloseRow_WritesOneStatusChangedEventCarryingPreapprovedTrue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.True(System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement.GetProperty("preapproved").GetBoolean());
        AssertColumns(e, h.Review, h.Done);
    }

    [Fact]
    public async Task HopWork_OnACloseRow_StampsClosedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        Assert.Equal(Now, row.ClosedAt);
    }

    [Fact]
    public async Task HopWork_OnACloseRow_WritesTheClosedCommentNamingItsOwnRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Closed by its pre-approval on its own row: every child is done.",
            comment.Body);
    }

    [Fact]
    public async Task HopWork_OnACloseRow_WritesTheClosedCommentNamingTheAncestor()
    {
        var h = await NewAsync();
        var grandparent = await h.FileAsync("story", "the pre-approval's own row", h.Todo);
        await h.PreApproveAsync(grandparent);
        var issue = await h.FileAsync("task", "carried on its grandparent's pre-approval", h.Review, parentId: grandparent.Id);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            $"Closed by its pre-approval from {Key(grandparent)}: every child is done.",
            comment.Body);
    }

    [Fact]
    public async Task HopWork_OnASettingOnlyCloseRow_MovesItToDone()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Done, moved.StatusId);
        Assert.Equal(h.Done, row.StatusId);
    }

    [Fact]
    public async Task HopWork_OnASettingOnlyCloseRow_WritesOneStatusChangedEventCarryingApprovedSetting()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("setting", payload.GetProperty("approved").GetString());
        Assert.False(payload.TryGetProperty("preapproved", out _));
        AssertColumns(e, h.Review, h.Done);
    }

    [Fact]
    public async Task HopWork_OnASettingOnlyCloseRow_WritesTheClosedUnderTheSettingComment()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            $"Closed under {Key(issue)}'s setting, a passing check approves the merge: every child is done.",
            comment.Body);
    }

    [Fact]
    public async Task HopWork_OnAPreApprovedCloseRowInASettingOnProject_KeepsThePreApprovalsPayloadAndComment()
    {
        var h = await NewAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);

        await h.Work.HopWork(Key(issue), null, null, null, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var payload = System.Text.Json.JsonDocument.Parse(Assert.Single(row.Events).Payload!).RootElement;
        Assert.True(payload.GetProperty("preapproved").GetBoolean());
        Assert.False(payload.TryGetProperty("approved", out _));
        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal("Closed by its pre-approval on its own row: every child is done.", comment.Body);
    }

    [Fact]
    public async Task HopWork_OnACloseRow_Is409WhenAChildHasReopened()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        var child = await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        child.StatusId = h.Todo;
        await h.Db.SaveChangesAsync();

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal("no runner has checked its branch against the trunk yet", response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task HopWork_OnACloseRow_Is409WhenAnotherCallerAlreadyMovedIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        issue.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal("\"done\" is where work ends - there is nothing after it", response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task HopWork_OnACloseRow_RefusesThroughClaimGateWhenClaimed()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close", h.Review);
        await h.PreApprovedAsync(issue);
        await h.FileAsync("task", "the only child", h.Done, parentId: issue.Id);
        await h.ClaimAsync(issue, by: "Ada");

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    // ---- Approving a mirrored epic (HA-2271) ----
    //
    // The epic-level approval HA-2228 exists for, end to end: a person
    // pre-approves a mirrored epic and nothing else. The approve hop carries
    // each contribution child into the merge column once it is clean and
    // green, the merged route closes each, and the close hop closes the epic.
    // Every step after the pre-approval goes through Work, as the loop would
    // call it; each phase is asserted on its own, so withholding any one of
    // the approve hop, the merged route or the close hop fails the test.

    private static async Task<(EfHatchStatus Approved, EfHatchIssue Epic, EfHatchIssue First, EfHatchIssue Second)>
        MirroredEpicAsync(Harness h, string secondBuild)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var epic = await h.FileAsync("epic", "a mirrored epic", h.Review);
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = epic.Id, OriginInstance = "elsewhere", OriginKey = "EL-1",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();

        var first = await ContributionChildAsync(h, epic, 1, BuildVerdicts.Passed);
        var second = await ContributionChildAsync(h, epic, 2, secondBuild);

        // The one write a person makes: the pre-approval, on the epic alone.
        await h.PreApprovedAsync(epic);

        return (approved, epic, first, second);
    }

    private static async Task<EfHatchIssue> ContributionChildAsync(
        Harness h, EfHatchIssue epic, int n, string build)
    {
        var url = $"https://example.com/o/r/pull/{n}";
        var child = await h.FileAsync("story", $"contribution {n}", h.Review, parentId: epic.Id, rank: 1024 * n);
        await h.SetPullRequestAsync(child, url);
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = child.Id, PullRequestUrl = url, HeadBranch = $"feature/thing-{n}",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(child, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(child, build);
        return child;
    }

    private static async Task<int> StatusOfAsync(Harness h, EfHatchIssue issue) =>
        (await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id)).StatusId;

    [Fact]
    public async Task PreApprovingAMirroredEpic_CarriesEachCleanGreenContributionThroughTheTrainAndClosesTheEpic()
    {
        var h = await NewAsync();
        var (approved, epic, first, second) = await MirroredEpicAsync(h, BuildVerdicts.Passed);

        // The approve hop names each contribution; the epic itself is no hop.
        var queue = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        foreach (var child in new[] { first, second })
        {
            var entry = queue[Key(child)];
            Assert.True(entry.Hop);
            Assert.Equal(HopKinds.Approve, entry.HopKind);
            Assert.Equal(approved.Id, entry.ToStatus!.Id);
            Assert.Null(entry.Blocked);
        }
        Assert.False(queue[Key(epic)].Hop);
        Assert.Equal(StatusCodes.Status409Conflict,
            ((ObjectResult)(await h.Work.HopWork(Key(epic), null, null, null, default)).Result!).StatusCode);

        // The approve hop carries each into the merge column.
        foreach (var child in new[] { first, second })
        {
            Assert.Equal(approved.Id, Value(await h.Work.HopWork(Key(child), null, null, null, default)).StatusId);
            Assert.Equal(approved.Id, await StatusOfAsync(h, child));
        }

        // The merged route closes each; the epic waits while one is open.
        await h.Work.MergedWork(
            Key(first), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        Assert.Equal(h.Done, await StatusOfAsync(h, first));
        Assert.Equal(StatusCodes.Status409Conflict,
            ((ObjectResult)(await h.Work.HopWork(Key(epic), null, null, null, default)).Result!).StatusCode);
        Assert.Equal(h.Review, await StatusOfAsync(h, epic));

        await h.Work.MergedWork(
            Key(second), new PullRequestMergedRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default);
        Assert.Equal(h.Done, await StatusOfAsync(h, second));

        // The close hop closes the epic, on its pre-approval.
        Assert.Equal(h.Done, Value(await h.Work.HopWork(Key(epic), null, null, null, default)).StatusId);
        Assert.Equal(h.Done, await StatusOfAsync(h, epic));

        var events = await h.Db.IssueEvents
            .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && new[] { epic.Id, first.Id, second.Id }.Contains(e.IssueId))
            .ToListAsync();
        Assert.Equal(5, events.Count);
        Assert.All(events, e => Assert.Equal("hatch-loop", e.Actor));
        var close = JsonDocument.Parse(events.Single(e => e.IssueId == epic.Id).Payload!).RootElement;
        Assert.True(close.GetProperty("preapproved").GetBoolean());
    }

    [Fact]
    public async Task PreApprovingAMirroredEpic_WithOneContributionRed_MergesTheOtherAndLeavesTheEpicOpen()
    {
        var h = await NewAsync();
        var (approved, epic, first, second) = await MirroredEpicAsync(h, BuildVerdicts.Failed);

        var queue = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        Assert.True(queue[Key(first)].Hop);
        Assert.Equal(HopKinds.Approve, queue[Key(first)].HopKind);
        Assert.False(queue[Key(second)].Hop);
        Assert.Equal(ReviewWork.ContributionHeld, queue[Key(second)].Blocked);

        // The clean one is carried and merged exactly as before.
        Assert.Equal(approved.Id, Value(await h.Work.HopWork(Key(first), null, null, null, default)).StatusId);
        await h.Work.MergedWork(
            Key(first), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        Assert.Equal(h.Done, await StatusOfAsync(h, first));

        // The red one is not carried, and the epic stays open behind it.
        Assert.Equal(StatusCodes.Status409Conflict,
            ((ObjectResult)(await h.Work.HopWork(Key(second), null, null, null, default)).Result!).StatusCode);
        Assert.Equal(h.Review, await StatusOfAsync(h, second));
        Assert.Equal(StatusCodes.Status409Conflict,
            ((ObjectResult)(await h.Work.HopWork(Key(epic), null, null, null, default)).Result!).StatusCode);
        Assert.Equal(h.Review, await StatusOfAsync(h, epic));
    }

    // ---- Express is routing, never priority (HA-241) ----
    //
    // Express decides whether a column needs a session - it is in no OrderBy
    // and no tier, anywhere. These widen Express_ChangesNoOrderInTheQueue
    // above into the general claim rather than one example of it.

    [Fact]
    public async Task Express_ChangesNoPositionAcrossSeveralLevelsAndColumns()
    {
        var h = await NewAsync();
        var economyRow = await h.FileAsync("bug", "economy, inbox", h.Inbox, rank: 1024);
        var lowRow = await h.FileAsync("bug", "low, inbox", h.Inbox, rank: 2048);
        var normalA = await h.FileAsync("story", "normal, todo, first", h.Todo, rank: 1024);
        var normalB = await h.FileAsync("story", "normal, todo, second", h.Todo, rank: 2048);
        var emergencyRow = await h.FileAsync("bug", "emergency, in progress", h.InProgress, rank: 1024);
        var expeditedRow = await h.FileAsync("bug", "expedited, in progress", h.InProgress, rank: 2048);

        await h.EconomyAsync(economyRow);
        await h.LowAsync(lowRow);
        await h.EmergencyAsync(emergencyRow);
        await h.ExpediteAsync(expeditedRow);
        await h.TickExpressSkipsAsync(h.Todo);

        var queueBefore = Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key).ToList();
        var boardBefore = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default))
            .Issues.Select(c => c.Key).ToList();

        // Flip every row to Express at once, Todo's own ExpressSkips included -
        // if the flag floated anything, this is where it would show.
        foreach (var row in new[] { economyRow, lowRow, normalA, normalB, emergencyRow, expeditedRow })
            await h.ExpressAsync(row);

        var queueAfter = Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key).ToList();
        var boardAfter = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default))
            .Issues.Select(c => c.Key).ToList();

        Assert.Equal(queueBefore, queueAfter);
        Assert.Equal(boardBefore, boardAfter);
    }

    [Fact]
    public async Task Express_DoesNotLiftAnEconomyOrLowRowOutOfItsTier()
    {
        var h = await NewAsync();
        var judged = await h.FileAsync("story", "awaiting the operator", h.Review);
        var underway = await h.FileAsync("story", "underway", h.InProgress);
        var hurry = await h.FileAsync("bug", "expedited, in the leftmost column", h.Inbox);
        var alarm = await h.FileAsync("bug", "emergency, further along", h.Todo);
        var unhurried = await h.FileAsync("bug", "low, express, in the leftmost column", h.Inbox);
        var thrifty = await h.FileAsync("bug", "economy, express, in the leftmost column", h.Inbox);

        await h.ExpediteAsync(hurry);
        await h.EmergencyAsync(alarm);
        await h.LowAsync(unhurried);
        await h.EconomyAsync(thrifty);
        await h.ExpressAsync(unhurried);
        await h.ExpressAsync(thrifty);

        // Express on the low and economy rows lifts neither out of its own
        // tier - the same order Queue_ListsEveryLowCandidateAfterNormalAndBeforeEconomy
        // asserts for the ordinary ones, above.
        Assert.Equal(
            new[] { alarm, hurry, judged, underway, unhurried, thrifty }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Express_DoesNotOutrankASiblingAtTheSameLevel()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "ranked first", h.Todo, rank: 1024);
        var second = await h.FileAsync("story", "ranked second, express", h.Todo, rank: 2048);
        await h.ExpressAsync(second);

        Assert.Equal(
            new[] { first, second }.Select(Key),
            Value(await h.Work.GetQueue(0, null, default)).Select(e => e.Issue.Key));

        var board = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default));
        Assert.Equal(
            new[] { first, second }.Select(Key),
            board.Issues.Where(c => c.StatusId == h.Todo).Select(c => c.Key));
    }

    [Fact]
    public async Task Express_IsNotALevel()
    {
        var h = await NewAsync();
        var plain = await h.FileAsync("story", "plain", h.Todo);
        var marked = await h.FileAsync("story", "express", h.Todo);
        await h.ExpressAsync(marked);

        var board = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default));
        var plainCard = board.Issues.Single(c => c.Key == Key(plain));
        var markedCard = board.Issues.Single(c => c.Key == Key(marked));

        Assert.Equal(plainCard.Priority, markedCard.Priority);
        Assert.Equal(plainCard.PriorityOwn, markedCard.PriorityOwn);
        Assert.Equal(plainCard.PriorityFrom, markedCard.PriorityFrom);
        Assert.False(markedCard.Expedited);
    }

    // ---- Parent pulls, the hop ----
    //
    // A child standing in a column flagged ParentPulls, whose parent stands in
    // the implementation column and none of whose siblings is in flight, is a
    // hop too - carried across with no session, the same as an express issue,
    // but naming the other reason. See HA-149.

    [Fact]
    public async Task Queue_ListsAPulledChildAsClearAndAHopCarryingTheParentKind()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);

        var work = Value(await h.Work.GetWork(Key(child), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Parent, work.HopKind);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Queue_AParentPulledChildWithAnUnmetDependency_IsFoldedNamingItAndIsNotAHop()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        var t1 = await h.FileAsync("task", "first", h.Todo, parentId: parent.Id);
        var t2 = await h.FileAsync("task", "second, after the first", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.DependsAsync(t2, t1);

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var first = queue.Single(e => e.Issue.Key == Key(t1));
        var second = queue.Single(e => e.Issue.Key == Key(t2));

        Assert.True(first.Hop);
        Assert.Equal(HopKinds.Parent, first.HopKind);
        Assert.Equal($"{Key(t1)} is not done, and this cannot be implemented until it is", second.Blocked);
        Assert.Equal(BlockedKinds.Dependency, second.BlockedKind);
        Assert.False(second.Hop);
    }

    [Fact]
    public async Task Queue_AParentPulledChild_IsPulledOnceItsDependencyIsDone()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        var t1 = await h.FileAsync("task", "first", h.Done, parentId: parent.Id);
        var t2 = await h.FileAsync("task", "second, after the first", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.DependsAsync(t2, t1);

        var second = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(t2));

        Assert.Null(second.Blocked);
        Assert.True(second.Hop);
        Assert.Equal(HopKinds.Parent, second.HopKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task Queue_AParentPulledChild_IsPulledOnceItsDependencyWaitsOnTheSharedStorysPullRequest(string type)
    {
        var h = await NewAsync();
        var (story, t1) = await OnePrParentAsync(h, type);
        var t2 = await h.FileAsync("task", "second, after the first", h.Todo, parentId: story.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.DependsAsync(t2, t1);

        var second = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(t2));

        Assert.Null(second.Blocked);
        Assert.True(second.Hop);
        Assert.Equal(HopKinds.Parent, second.HopKind);
    }

    [Fact]
    public async Task Queue_AChildWhoseParentHasNotStarted_IsNotAHop_AndKeepsTodaysDependencyFold()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.Todo);
        var t1 = await h.FileAsync("task", "first", h.Todo, parentId: parent.Id);
        var t2 = await h.FileAsync("task", "second, after the first", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.DependsAsync(t2, t1);

        var second = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(t2));

        Assert.False(second.Hop);
        Assert.Equal(BlockedKinds.Dependency, second.BlockedKind);
    }

    [Fact]
    public async Task Hop_OnAPulledChild_MovesItAndWritesPulledRatherThanExpress()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);

        var moved = Value(await h.Work.HopWork(Key(child), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == child.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("pulled").GetBoolean());
        Assert.False(payload.TryGetProperty("express", out _));
        AssertColumns(e, h.Todo, h.InProgress);
    }

    [Fact]
    public async Task APausedChild_InAColumnMarkedParentPulls_IsNotPulled()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        var child = await h.FileAsync("task", "set aside, would otherwise be pulled", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);
        await h.PauseAsync(child);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));
        Assert.Equal(
            "paused - a person set it aside, and nothing picks it up until they set it back", entry.Blocked);
        Assert.Equal(BlockedKinds.Person, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AChildWhoseParentHasNotStarted_IsFoldedNamingThat()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.Todo);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Equal(
            "its parent has not reached the implementation column, so nothing pulls it forward yet",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AChildWhoseParentHasReachedReview_IsPulledNotFolded()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic, up for review", h.Review);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Fact]
    public async Task AChildWhoseParentIsDone_IsPulledNotFolded()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic, already shipped", h.Done);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Fact]
    public async Task AChildWithASiblingInFlight_UnderAStoryNotSharingItsBranch_IsStillAParentHop()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        await h.FileAsync("task", "already pulled through", h.InProgress, parentId: parent.Id);
        var child = await h.FileAsync("task", "the child", h.Inbox, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Fact]
    public async Task ADeferredSibling_NeverHoldsBackTheOneThatPulls()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.InProgress);
        await h.FileAsync("task", "shelved, not in flight", h.Shelved, parentId: parent.Id);
        var child = await h.FileAsync("task", "the child", h.Inbox, parentId: parent.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Fact]
    public async Task AChildlessIssueInAParentPullsColumn_KeepsTheNoPlaybookFold()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "nobody's parent and nobody's child", h.Inbox);
        await h.TickParentPullsAsync(h.Inbox);

        Assert.Equal(
            "no playbook covers \"inbox\" to \"todo\" for a story - add one on the Playbooks page",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task AnExpressChildInAParentPullsColumn_IsFoldedByTheParentHold_WhenTheParentHasNotStarted()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the epic", h.Todo);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);
        await h.ExpressAsync(child);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.TickParentPullsAsync(h.Todo);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Equal(
            "its parent has not reached the implementation column, so nothing pulls it forward yet",
            entry.Blocked);
        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
    }

    // ---- A child stops where it stands until its parent reaches the
    // implementation column, whatever column it stands in (HA-775) ----

    [Fact]
    public async Task AStoryInToDoUnderAnEpicInToDo_IsFolded_WithNoColumnTickedAtAll()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "E", h.Todo);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Equal(
            "its parent has not reached the implementation column, so nothing pulls it forward yet",
            entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ATaskUnderAStoryLeftOfImplementation_IsFoldedByItsDirectParent_NotAGrandparentEpic()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "running", h.InProgress);
        var story = await h.FileAsync("story", "not started", h.Todo, parentId: epic.Id);
        var task = await h.FileAsync("task", "T", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.Equal(
            "its parent has not reached the implementation column, so nothing pulls it forward yet",
            entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AChildWhoseParentStandsInReview_OnAnUntickedColumn_IsClear()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "up for review", h.Review);
        var child = await h.FileAsync("task", "the child", h.Todo, parentId: parent.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AChildAlreadyInTheImplementationColumn_IsClear_WhateverItsParentsColumn()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "not started", h.Todo);
        var child = await h.FileAsync("task", "already building", h.InProgress, parentId: parent.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));

        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ATopLevelIssue_InAColumnWithNoPlaybook_IsUnaffected()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "nobody's parent and nobody's child", h.Inbox);

        Assert.Equal(
            "no playbook covers \"inbox\" to \"todo\" for a story - add one on the Playbooks page",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    // ---- The ticked implementation column (HAT-2) ----
    //
    // The measured implementation column holds only on the stock layout. The
    // nine-column board below has agent check columns between building and the
    // merge gate, so it measures QA. Ticked, the three rules keyed on the
    // column - the dependency gate, the open-children fold and the parent
    // pull - follow the tick; unticked, they answer as they always have.

    private const string WaitingOn = "is not done, and this cannot be implemented until it is";

    private const string NotReached =
        "its parent has not reached the implementation column, so nothing pulls it forward yet";

    private static QueueEntryDto Row(ActionResult<IReadOnlyList<QueueEntryDto>> queue, EfHatchIssue issue) =>
        Value(queue).Single(e => e.Issue.Key == Key(issue));

    [Fact]
    public async Task Ticked_ADependencyGatesToDoToBuilding_AndNotRuleCheckToQa()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        await h.TickImplementationAsync(h.InProgress);
        var blocker = await h.FileAsync("story", "unmerged", h.Review);
        var inTodo = await h.FileAsync("story", "waits", h.Todo);
        var inCheck = await h.FileAsync("story", "already building", nine.RuleCheck);
        await h.DependsAsync(inTodo, blocker);
        await h.DependsAsync(inCheck, blocker);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal($"{Key(blocker)} {WaitingOn}", Row(queue, inTodo).Blocked);
        Assert.Null(Row(queue, inCheck).Blocked);
        Assert.Equal($"{Key(blocker)} {WaitingOn}", Value(await h.Work.GetWork(Key(inTodo), null, default)).Blocked);
    }

    [Fact]
    public async Task Ticked_TheOpenChildrenFoldIsOutOfBuilding_AndNotOutOfQa()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        await h.TickImplementationAsync(h.InProgress);
        var building = await h.FileAsync("story", "building", h.InProgress);
        await h.FileAsync("task", "open", h.Todo, parentId: building.Id);
        var inQa = await h.FileAsync("story", "in qa", nine.Qa);
        await h.FileAsync("task", "open", h.Todo, parentId: inQa.Id);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal("its children are the work, and some are still open", Row(queue, building).Blocked);
        Assert.Equal(BlockedKinds.Family, Row(queue, building).BlockedKind);
        Assert.Null(Row(queue, inQa).Blocked);
    }

    [Fact]
    public async Task Ticked_AParentInBuildingPullsItsChild_AndSoDoesOneInQa_WhichStandsPastImplementation()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        await h.TickImplementationAsync(h.InProgress);
        var building = await h.FileAsync("story", "building", h.InProgress);
        var pulled = await h.FileAsync("task", "pulled", nine.Backlog, parentId: building.Id);
        var inQa = await h.FileAsync("story", "in qa", nine.Qa);
        var alsoPulled = await h.FileAsync("task", "also pulled", nine.Backlog, parentId: inQa.Id);

        var queue = await h.Work.GetQueue(0, null, default);

        var yes = Row(queue, pulled);
        Assert.Null(yes.Blocked);
        Assert.True(yes.Hop);
        Assert.Equal(HopKinds.Parent, yes.HopKind);
        Assert.Equal(h.Todo, Value(await h.Work.HopWork(Key(pulled), null, null, null, default)).StatusId);

        var alsoYes = Row(queue, alsoPulled);
        Assert.Null(alsoYes.Blocked);
        Assert.True(alsoYes.Hop);
        Assert.Equal(HopKinds.Parent, alsoYes.HopKind);
    }

    [Fact]
    public async Task Unticked_ADependencyGatesRuleCheckToQa_AsToday()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        var blocker = await h.FileAsync("story", "unmerged", h.Review);
        var inTodo = await h.FileAsync("story", "waits", h.Todo);
        var inCheck = await h.FileAsync("story", "in rule check", nine.RuleCheck);
        await h.DependsAsync(inTodo, blocker);
        await h.DependsAsync(inCheck, blocker);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal($"{Key(blocker)} {WaitingOn}", Row(queue, inCheck).Blocked);
        Assert.Null(Row(queue, inTodo).Blocked);
    }

    [Fact]
    public async Task Unticked_TheOpenChildrenFoldIsOutOfQa_AsToday()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        var building = await h.FileAsync("story", "building", h.InProgress);
        await h.FileAsync("task", "open", h.Todo, parentId: building.Id);
        var inQa = await h.FileAsync("story", "in qa", nine.Qa);
        await h.FileAsync("task", "open", h.Todo, parentId: inQa.Id);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal("its children are the work, and some are still open", Row(queue, inQa).Blocked);
        Assert.Null(Row(queue, building).Blocked);
    }

    [Fact]
    public async Task Unticked_AParentInQaPullsItsChild_AsToday()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        var inQa = await h.FileAsync("story", "in qa", nine.Qa);
        var pulled = await h.FileAsync("task", "pulled", nine.Backlog, parentId: inQa.Id);
        var building = await h.FileAsync("story", "building", h.InProgress);
        var waiting = await h.FileAsync("task", "waiting", nine.Backlog, parentId: building.Id);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal(HopKinds.Parent, Row(queue, pulled).HopKind);
        Assert.Equal(NotReached, Row(queue, waiting).Blocked);
    }

    [Theory]
    [InlineData("deferred")]
    [InlineData("terminal")]
    public async Task AStaleTick_IsIgnored(string how)
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        if (how == "deferred")
        {
            await h.TickImplementationAsync(nine.Draft);
            (await h.Db.Statuses.FirstAsync(s => s.Id == nine.Draft)).IsDeferred = true;
            await h.Db.SaveChangesAsync();
        }
        else
        {
            await h.TickImplementationAsync(h.Done);
        }

        var blocker = await h.FileAsync("story", "unmerged", h.Review);
        var inTodo = await h.FileAsync("story", "waits", h.Todo);
        var inCheck = await h.FileAsync("story", "in rule check", nine.RuleCheck);
        await h.DependsAsync(inTodo, blocker);
        await h.DependsAsync(inCheck, blocker);

        var queue = await h.Work.GetQueue(0, null, default);

        Assert.Equal($"{Key(blocker)} {WaitingOn}", Row(queue, inCheck).Blocked);
        Assert.Null(Row(queue, inTodo).Blocked);
    }

    // ---- The pull: an epic and its stories (HA-113) ----
    //
    // A sub-epic standing in a column outside the WIP section whose next
    // column is inside it, with something filed under it and its own direct
    // parent a running epic, is carried in with no session - the same hop an
    // express issue gets, naming its own reason. While it stands inside the
    // section, a story or bug under it, itself standing in a column ticked
    // ExpressSkips, is carried the same way, naming the epic that carried it.
    //
    // A top-level epic - no parent at all - is carried the same way on the
    // move that lands it in the implementation column, and on no earlier one:
    // the move off the backlog is the person's press (HA-1069). A sub-epic
    // whose parent is not a running epic is never carried (HA-202).

    [Fact]
    public async Task Queue_ListsAnEpicEnteringTheSectionAsClearAndAHopCarryingTheEpicKind()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
        Assert.Null(entry.HopUnder);

        var work = Value(await h.Work.GetWork(Key(epic), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Epic, work.HopKind);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Hop_OnAnEpicEnteringTheSection_MovesItAndWritesEpicOnTheTrail()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var moved = Value(await h.Work.HopWork(Key(epic), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == epic.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("epic").GetBoolean());
        Assert.False(payload.TryGetProperty("express", out _));
        AssertColumns(e, h.Todo, h.InProgress);
    }

    [Fact]
    public async Task Hop_OnAReflectionEnteringTheSection_MovesItTheSameWayAnEpicHopDoes()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var reflection = await h.FileAsync("reflection", "R", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under R", h.Todo, parentId: reflection.Id);

        var moved = Value(await h.Work.HopWork(Key(reflection), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task AnEpicWithNoChildren_IsFoldedNamingNothingIsFiledUnderIt()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Equal(FamilyGate.NothingUnder, entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task Hop_OnAChildlessEpicEnteringTheSection_Is409CarryingThatSentenceAndWritesNothing()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);

        var result = await h.Work.HopWork(Key(epic), null, null, null, default);

        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal(FamilyGate.NothingUnder, response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == epic.Id)).Events);
    }

    [Fact]
    public async Task AnEpicWithOnlyATaskUnderIt_IsCarried()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("task", "just a task", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
    }

    [Fact]
    public async Task ATopLevelEpicWithStoriesInTheFeederColumn_IsClearAndAHopCarryingTheEpicKind()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
        Assert.Null(entry.HopUnder);

        var work = Value(await h.Work.GetWork(Key(epic), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Epic, work.HopKind);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Hop_OnATopLevelEpicWithStories_MovesItAndWritesEpicOnTheTrail()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var moved = Value(await h.Work.HopWork(Key(epic), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == epic.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("epic").GetBoolean());
        Assert.False(payload.TryGetProperty("express", out _));
        AssertColumns(e, h.Todo, h.InProgress);
    }

    [Fact]
    public async Task ATopLevelReflectionWithStoriesInTheFeederColumn_IsClearAndAHopCarryingTheEpicKind()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var reflection = await h.FileAsync("reflection", "R", h.Todo);
        await h.FileAsync("story", "under R", h.Todo, parentId: reflection.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(reflection));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
        Assert.Null(entry.HopUnder);

        var work = Value(await h.Work.GetWork(Key(reflection), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Epic, work.HopKind);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task ATopLevelEpicWithNoChildren_IsFoldedNamingNothingIsFiledUnderIt()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(FamilyGate.NothingUnder, entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ATopLevelEpicStandingLeftOfTheFeederColumn_IsNotCarriedByTheEpicHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.Inbox);
        await h.FileAsync("story", "under E", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.NotEqual(HopKinds.Epic, entry.HopKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AStoryUnderATopLevelEpicTheHopCarriedIn_GetsTheUnderHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E, carried in", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
        Assert.Equal(Key(epic), entry.HopUnder);
    }

    [Fact]
    public async Task AnEpicWhoseParentEpicIsNotRunning_IsFoldedNamingThat()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var parkedParent = await h.FileAsync("epic", "parked, not running", h.Todo, rank: 1024);
        var epic = await h.FileAsync("epic", "E", h.Todo, rank: 2048, parentId: parkedParent.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Equal("its parent epic is not running, so nothing pulls it in", entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AnEpicWhoseParentIsAReflectionNotRunning_IsFoldedTheSameWayAsAParkedEpicParent()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var parkedParent = await h.FileAsync("reflection", "parked, not running", h.Todo, rank: 1024);
        var epic = await h.FileAsync("epic", "E", h.Todo, rank: 2048, parentId: parkedParent.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Equal("its parent epic is not running, so nothing pulls it in", entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AnEpicWhoseParentIsARunningReflection_IsCarriedTheSameWayAsARunningEpicParent()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var runningReflection = await h.FileAsync("reflection", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: runningReflection.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
    }

    [Fact]
    public async Task AFullEpicSlice_FoldsAnEpicEnteringTheSection()
    {
        var h = await NewAsync();
        await h.EpicWipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("epic", "already inside", h.InProgress, rank: 256);

        var epic = await h.FileAsync("epic", "waiting to get in", h.Todo, rank: 1024);
        await h.FileAsync("story", "under it", h.Todo, parentId: epic.Id, rank: 1025);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));
        Assert.Equal(
            "the WIP section is full - 1 of 1 epics are in it - nothing more is pulled in until something leaves",
            entry.Blocked);
        Assert.False(entry.Hop);

        var result = await h.Work.HopWork(Key(epic), null, null, null, default);
        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Contains("the WIP section is full", response.Value?.ToString());
    }

    // HA-774: the epic's own crossing is measured off the implementation
    // column, not the WIP section - the three tests below widen the WIP
    // section past implementation (To Do is ticked WIP too) specifically to
    // tell the two landmarks apart, since every test above this point has a
    // WIP section that starts exactly at implementation and cannot.

    [Fact]
    public async Task OnABoardWhereToDoIsAlsoTickedWip_ASubEpicShortOfImplementation_IsClearAndAHopCarriesIt()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.Todo, h.InProgress, h.Review);
        await h.TickImplementationAsync(h.InProgress);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);

        var work = Value(await h.Work.GetWork(Key(epic), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Epic, work.HopKind);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Hop_OnABoardWhereToDoIsAlsoTickedWip_OnASubEpicShortOfImplementation_MovesItAndWritesEpicOnTheTrail()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.Todo, h.InProgress, h.Review);
        await h.TickImplementationAsync(h.InProgress);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var moved = Value(await h.Work.HopWork(Key(epic), null, null, null, default));
        Assert.Equal(h.InProgress, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == epic.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.True(payload.GetProperty("epic").GetBoolean());
        Assert.False(payload.TryGetProperty("express", out _));
        AssertColumns(e, h.Todo, h.InProgress);
    }

    [Fact]
    public async Task OnABoardWhereToDoIsAlsoTickedWip_ATopLevelEpicInToDo_IsClearAndAHopCarriesIt()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.Todo, h.InProgress, h.Review);
        await h.TickImplementationAsync(h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(epic));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Epic, entry.HopKind);
    }

    [Fact]
    public async Task Queue_ListsAStoryUnderARunningEpicInATickedColumnAsAHopCarryingUnderTheEpic()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
        Assert.Equal(Key(epic), entry.HopUnder);

        var work = Value(await h.Work.GetWork(Key(story), null, default));
        Assert.True(work.Hop);
        Assert.Equal(HopKinds.Under, work.HopKind);
        Assert.Equal(Key(epic), work.HopUnder);
        Assert.Null(work.Playbook);
    }

    [Fact]
    public async Task Hop_OnAStoryUnderARunningEpic_MovesItAndWritesUnderOnTheTrail()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var moved = Value(await h.Work.HopWork(Key(story), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == story.Id);
        var e = Assert.Single(row.Events);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(Key(epic), payload.GetProperty("under").GetString());
        Assert.False(payload.TryGetProperty("express", out _));
        Assert.False(payload.TryGetProperty("epic", out _));
        AssertColumns(e, h.Inbox, h.Todo);
    }

    [Fact]
    public async Task ABugUnderARunningEpic_IsCarriedTheSameWay()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var bug = await h.FileAsync("bug", "a bug under E", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(bug));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
    }

    [Fact]
    public async Task ABugUnderARunningReflection_IsCarriedTheSameWayAsUnderARunningEpic()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var reflection = await h.FileAsync("reflection", "R", h.InProgress);
        var bug = await h.FileAsync("bug", "a bug under R", h.Inbox, parentId: reflection.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(bug));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
    }

    [Fact]
    public async Task ATaskUnderARunningEpic_IsNotCarried()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var task = await h.FileAsync("task", "a task under E", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ABugUnderAStoryUnderAnEpic_IsNotCarried()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S, not itself in the ticked column", h.InProgress, parentId: epic.Id);
        var bug = await h.FileAsync("bug", "under the story, not under E", h.Inbox, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(bug));

        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task TheStoriesPull_HoldsWithTheEpicInReviewToo()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.Review);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
    }

    [Fact]
    public async Task AStoryUnderARunningEpic_InAnUntickedColumn_IsFoldedByTheOrdinaryPlaybookRule()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S, nothing ticks inbox", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Equal(
            "no playbook covers \"inbox\" to \"todo\" for a story - add one on the Playbooks page",
            entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AStoryUnderAnEpicThatIsNotRunning_IsUnaffected()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E, not inside the section", h.Todo);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ARunningEpicsStory_FoldedByAnUnansweredQuestionBeforeTheHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);
        await h.AskAsync(story, "per-node or global?");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Contains("unanswered question", entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task ARunningEpicsStory_FoldedByALiveClaimOnTheEpic()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);
        await h.ClaimAsync(epic, by: "Ada");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.NotNull(entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task AStoryWithAnUnmetDependency_IsStillCarriedToToDo_TheDependencyOnlyGatesTheMoveIntoInProgress()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var blocker = await h.FileAsync("story", "not done yet", h.Todo);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);
        await h.DependsAsync(story, blocker);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
    }

    [Fact]
    public async Task WithToDoTicked_AStoryUnderE_InToDo_IsHeldByTheSectionLimitAndEpicLimit()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 256);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 512);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id, rank: 1024);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            entry.Blocked);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task GoToWorkUnderE_CarriesEsStories()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, Key(epic), default)).Single(e => e.Issue.Key == Key(story));

        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
    }

    [Fact]
    public async Task AnExpressIssueInATickedReviewWithAConflict_IsNotAHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Review);
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "up for review", h.Review);
        await h.ExpressAsync(issue);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);
        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == issue.Id)).StatusId);
    }

    [Fact]
    public async Task AStoryUnderARunningEpic_StandingInATickedReviewWithAConflict_IsNotAHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Review);
        await h.ConflictPlaybookAsync();
        var epic = await h.FileAsync("epic", "E", h.Review);
        var story = await h.FileAsync("story", "S, up for review too", h.Review, parentId: epic.Id);
        await h.VerdictAsync(story, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));
        Assert.False(entry.Hop);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);

        var result = await h.Work.HopWork(Key(story), null, null, null, default);
        Assert.Equal(StatusCodes.Status409Conflict, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == story.Id)).StatusId);
    }

    [Fact]
    public async Task TheOverlap_AStoryUnderARunningEpicInAColumnTickedBoth_HopsAsUnderNotParent()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.TickParentPullsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "E, in the implementation column", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Under, entry.HopKind);
        Assert.Equal(Key(epic), entry.HopUnder);
    }

    // ---- An issue in review ----

    [Fact]
    public async Task Review_AConflictedBranchIsClear_AndTheDispatchSaysConflicts()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "stopped merging", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
        Assert.Equal(entry.FromStatus.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Null(work.Blocked);
        Assert.Equal(WorkKinds.Conflicts, work.Kind);
        Assert.NotNull(work.Playbook);
        Assert.Equal(MergeVerdicts.Conflicted, Assert.Single(work.Issue.MergeChecks!).Verdict);
    }

    [Fact]
    public async Task Review_NoVerdictAtAllIsFoldedAsUnchecked()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.FileAsync("story", "nobody has looked", h.Review);

        Assert.Equal(
            "no runner has checked its branch against the trunk yet",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_TheUncheckedSentenceNamesTheBoundTrunk()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r", baseBranch: "develop");
        await h.FileAsync("story", "nobody has looked", h.Review);

        Assert.Equal(
            "no runner has checked its branch against develop yet",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_ACleanBranchIsFoldedAndNamesItsTrunk()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "still merges", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, trunk: "develop");

        Assert.Equal(
            "its branch merges cleanly with develop - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOn_AndNoCheckPlaybook_IsFoldedByTheMissingCheckSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "clean, green, and nothing covers the merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "a passing check would carry it into \"approved\", but no check playbook covers \"review\" to \"approved\" for a story - add one on the Playbooks page",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOn_AndANonCheckPlaybookForTheMergeMove_IsStillFolded()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet"));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "a row exists, but the scan never matches it yet", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // A row on (review, approved) that is not itself ticked IsCheck is
        // never taken for this move, check-approves-merge or not - only a row
        // ticked IsCheck ever speaks for the move a passing check would make.
        Assert.Equal(
            "a passing check would carry it into \"approved\", but no check playbook covers \"review\" to \"approved\" for a story - add one on the Playbooks page",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOn_AndACheckRow_DispatchesIntoTheMergeColumn()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean, green, and a check covers the merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Advance, entry.Kind);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);
        Assert.False(entry.Hop);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Null(work.Blocked);
        Assert.Equal(WorkKinds.Advance, work.Kind);
        Assert.Equal(approved.Id, work.ToStatus!.Id);
        Assert.True(work.Playbook!.IsCheck);
        Assert.False(work.Hop);
        Assert.Equal("in progress", work.FailStatusName);
        Assert.Null(work.NextBriefLimit);
        Assert.False(work.AsksReleaseNote);

        var next = Value(await h.Work.GetNextWork(0, null, null, default));
        Assert.Null(next.Blocked);
        Assert.Equal(WorkKinds.Advance, next.Kind);
        Assert.Equal(approved.Id, next.ToStatus!.Id);
        Assert.True(next.Playbook!.IsCheck);
        Assert.False(next.Hop);
    }

    [Fact]
    public async Task Review_AConflictedBranchWithACheckRowWaiting_StillTakesTheReviewSelfMove()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        await h.ConflictPlaybookAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "stopped merging, with a check row waiting", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
        Assert.Equal(entry.FromStatus.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.False(work.Playbook!.IsCheck);
    }

    [Fact]
    public async Task Review_AFailedBuildWithACheckRowWaiting_StillTakesTheReviewSelfMove()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        await h.ConflictPlaybookAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "red, with a check row waiting", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
        Assert.Equal(entry.FromStatus.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.False(work.Playbook!.IsCheck);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOff_AndACheckRowWritten_KeepsTheReviewJudgesSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean and green, but the setting is off", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.False(work.Playbook?.IsCheck ?? false);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOn_AndACheckRowButNoPullRequest_KeepsTheReviewJudgesSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean and green, but no pull request yet", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Landing_OnTheTrunkWithACheckRowAndNoPullRequest_IsStillFoldedAsLand()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(WorkKinds.Land, entry.Kind);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Equal(WorkKinds.Land, work.Kind);
    }

    [Fact]
    public async Task Express_WithASettingOnCheckRow_IsNotAHopAndDispatchesIntoTheMergeColumn()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "express, but a check covers the merge", h.Review);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.False(entry.Hop);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.False(work.Hop);
        Assert.True(work.Playbook!.IsCheck);
    }

    [Fact]
    public async Task HopWork_OnACheckRowDispatch_RefusesWithNotAHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean, green, and a check covers the merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);
        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("not a hop", (string)refusal.Value!);
    }

    [Fact]
    public async Task PreApproved_WithTheSettingOnAndACheckRow_DispatchesAsTheCheckNotTheApproveHop()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, approved.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "ready to merge, and a check also covers it", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.False(entry.Hop);
        Assert.Null(entry.HopKind);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.True(work.Playbook!.IsCheck);
        Assert.False(work.Hop);

        var result = await h.Work.HopWork(Key(issue), null, null, null, default);
        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("not a hop", (string)refusal.Value!);
    }

    [Fact]
    public async Task PreApproved_WithTheSettingOnAndNoCheckRow_IsStillAnApproveHopIntoTheMergeColumn()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "ready to merge, and nothing covers the move", h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Approve, entry.HopKind);
        Assert.Equal(approved.Id, entry.ToStatus!.Id);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOff_KeepsTheReviewJudgesSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean and green, but the setting is off", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_ACleanBranchWithTheSettingOn_AndNoPullRequest_KeepsTheReviewJudgesSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "clean and green, but no pull request yet", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AConflictedBranchWithTheSettingOn_IsStillConflictWorkNotTheMissingCheckSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "stopped merging, even with the setting on", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
    }

    [Fact]
    public async Task Review_NoBranchIsFolded()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "merged already", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.None);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("no branch on origin is named for it", entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    [Fact]
    public async Task Review_MoreThanOneBranchIsFolded_AndSaysWhatToDo()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "two candidates", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Ambiguous);

        Assert.Equal(
            "more than one branch on origin is named for it - delete the ones that are not its branch",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AMissingConflictPlaybookIsTheLastFold()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "stopped merging", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Equal(
            "no playbook covers \"review\" to \"review\" for a story - add one on the Playbooks page",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AConflictPlaybookNarrowedToOtherTypesLeavesTheIssueFolded()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync(types: "bug");
        var issue = await h.FileAsync("story", "stopped merging", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Contains("no playbook covers", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AnUnansweredQuestionOutranksTheConflict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "stopped merging, and asked", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);
        await h.AskAsync(issue, "which side should win?");

        Assert.Contains("unanswered question", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AnotherRunnersClaimOutranksTheConflict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "being fixed", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);
        await h.ClaimAsync(issue);

        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.DoesNotContain("checked", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AReadyDateInTheFutureOutranksTheConflict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var later = await h.FileAsync("story", "not yet", h.Review, readyAt: Now.AddDays(3));
        await h.VerdictAsync(later, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Contains("not workable until", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_TheRepositoryFoldAppliesToAConflict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "stopped merging", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it",
            Only(await h.Work.GetQueue(0, null, remote: ["https://example.com/other.git"], standing: false, ct: default)).Blocked);
    }

    [Fact]
    public async Task Review_ADeclaredCheckoutOfTheRepositoryClearsTheFold()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "stopped merging", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Null(Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], ct: default)).Blocked);
    }

    /// <summary>
    /// Dependencies gate the move into the implementation column and nothing
    /// else: a pull request that already exists is not held back by what its
    /// ticket once waited on.
    /// </summary>
    [Fact]
    public async Task Review_AnUnmetDependencyDoesNotHoldBackAConflict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var blocker = await h.FileAsync("story", "phase one", h.InProgress);
        var issue = await h.FileAsync("story", "phase two, stopped merging", h.Review);
        await h.DependsAsync(issue, blocker);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue)).Blocked);
    }

    [Fact]
    public async Task Review_AVerdictForARepositoryTheProjectNoLongerBindsIsIgnored()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/kept");
        var issue = await h.FileAsync("story", "conflicts in a repository let go", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, remote: "https://example.com/let-go", files: ["a.txt"]);

        // A verdict about something the project no longer binds is a fact about
        // nothing anybody is asking about: as far as the board can tell, nobody
        // has checked the repository it does bind.
        Assert.Equal(
            "no runner has checked its branch against the trunk yet",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AnIssueConflictsIfAnyOneOfItsRepositoriesDoes()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/one");
        await h.BindRepositoryAsync("https://example.com/two");
        var issue = await h.FileAsync("story", "clean in one, conflicted in the other", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, remote: "https://example.com/one");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, remote: "https://example.com/two", files: ["a.txt"]);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_AnUnboundProjectCountsEveryVerdict()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "no repositories bound", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, remote: "git@example.com:any/thing.git", files: ["a.txt"]);

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Review_TheFirstClearConflictIsWhatNextReturns()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var clean = await h.FileAsync("story", "clean, and first in the column", h.Review, rank: 1024);
        var conflicted = await h.FileAsync("story", "conflicted", h.Review, rank: 2048);
        await h.VerdictAsync(clean, MergeVerdicts.Clean);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var next = Value(await h.Work.GetNextWork(0, null, null, default));

        Assert.Equal(Key(conflicted), next.Issue.Key);
        Assert.Equal(WorkKinds.Conflicts, next.Kind);
    }

    [Fact]
    public async Task Review_IsWalkedBeforeTheColumnsToItsLeft()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.FileAsync("story", "ready to start", h.Todo);
        var conflicted = await h.FileAsync("story", "conflicted", h.Review);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);

        // Rightmost first: whatever is furthest along is pushed over the line
        // before anything new is opened.
        Assert.Equal(Key(conflicted), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task Kind_IsAdvanceForEveryOrdinaryMove_OnBothEndpoints()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ordinary", h.Todo);

        Assert.Equal(WorkKinds.Advance, Only(await h.Work.GetQueue(0, null, default)).Kind);
        Assert.Equal(WorkKinds.Advance, Value(await h.Work.GetWork(Key(issue), null, default)).Kind);
        Assert.Equal(WorkKinds.Advance, Value(await h.Work.GetNextWork(0, null, null, default)).Kind);
    }

    // ---- A trunk-landing issue in review ----

    private static readonly string Landed = new('c', 40);

    [Fact]
    public async Task Landing_NoLandingRecorded_IsFoldedAsPending()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("no landing is recorded for it yet", entry.Blocked);
        Assert.Equal(WorkKinds.Pending, entry.Kind);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Equal("no landing is recorded for it yet", work.Blocked);
        Assert.Equal(WorkKinds.Pending, work.Kind);
    }

    [Fact]
    public async Task Landing_OnTheTrunkWithAPassingBuild_IsFoldedAsLand()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        const string sentence = "it is on main at ccccccc and the trunk's build passes";
        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(sentence, entry.Blocked);
        Assert.Equal(WorkKinds.Land, entry.Kind);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Equal(sentence, work.Blocked);
        Assert.Equal(WorkKinds.Land, work.Kind);
    }

    [Fact]
    public async Task Landing_OnTheTrunkWithAFailedBuild_IsFoldedAsHold()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Failed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal("main's build on ccccccc failed after it landed", entry.Blocked);
        Assert.Equal(WorkKinds.Hold, entry.Kind);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Equal("main's build on ccccccc failed after it landed", work.Blocked);
        Assert.Equal(WorkKinds.Hold, work.Kind);
    }

    [Fact]
    public async Task Landing_AClaimedRow_StillSaysTheJudgesSentence()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.AssignAsync(issue, personId: Guid.NewGuid());

        Assert.Equal("no landing is recorded for it yet", Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Landing_ATrunkProjectIssueWithAPullRequest_KeepsTheReviewSentence()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "has a pr", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.StartsWith("no runner has checked its branch against", entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
    }

    [Fact]
    public async Task Landing_APullRequestProjectIssue_KeepsTheReviewSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "pr project", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.StartsWith("no runner has checked its branch against", entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
    }

    [Fact]
    public async Task ReviewRead_ATrunkLandingRowCarriesItsLandingsAndTheJudgement()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var row = Assert.Single(Value(await h.Work.GetReview(null, true, default)));
        var landing = Assert.Single(row.Landings!);
        Assert.Equal(Landed, landing.Sha);
        Assert.Equal(Landed, landing.ContainedBy);
        Assert.Equal(
            new LandingWorkDto(WorkKinds.Land, "it is on main at ccccccc and the trunk's build passes"),
            row.LandingWork);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal(entry.Kind, row.LandingWork!.Kind);
        Assert.Equal(entry.Blocked, row.LandingWork.Sentence);
    }

    [Fact]
    public async Task ReviewRead_APullRequestRowAndAMergesColumnRowCarryNoLanding()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var inReview = await h.FileAsync("story", "up for review", h.Review);
        var inMerges = await h.FileAsync("task", "ready to merge", approved.Id);

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Null(r.Landings);
            Assert.Null(r.LandingWork);
        });
    }

    // ---- An issue in review whose build failed ----

    [Fact]
    public async Task Build_AFailedBuildOnACleanBranchIsClear_AndTheDispatchSaysBuild()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "red", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
        Assert.Equal(entry.FromStatus.Id, entry.ToStatus!.Id);

        var work = Value(await h.Work.GetWork(Key(issue), null, default));
        Assert.Null(work.Blocked);
        Assert.Equal(WorkKinds.Build, work.Kind);
        Assert.NotNull(work.Playbook);
        Assert.Equal(BuildVerdicts.Failed, Assert.Single(work.Issue.BuildChecks!).Verdict);

        var next = Value(await h.Work.GetNextWork(0, null, null, default));
        Assert.Equal(Key(issue), next.Issue.Key);
        Assert.Equal(WorkKinds.Build, next.Kind);
    }

    // ---- An issue in review that fails only as the trunk does ----

    private const string TrunkRemote = "https://example.com/o/r";

    /// <summary>
    /// The outage on the trunk, written straight to the row: the checks it has
    /// failed since it began, and the issue named as fixing it.
    /// </summary>
    private static async Task<EfHatchTrunkBuild> TrunkOutageAsync(
        Harness h, EfHatchIssue? fix, string verdict = BuildVerdicts.Failed, string[]? outage = null,
        string[]? failing = null, string? sha = null)
    {
        var (canonical, _) = RemoteIdentity.Canonical(TrunkRemote);
        var row = new EfHatchTrunkBuild
        {
            Remote = TrunkRemote,
            Canonical = canonical!,
            Trunk = "main",
            Sha = sha ?? new string('a', 40),
            ShaSince = Now,
            Verdict = verdict,
            Failing = EfHatchBuildCheck.WriteFailing((failing ?? ["api"]).Select(n => new FailingCheckDto(n)).ToList()),
            OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(outage ?? ["api"]),
            FailingSince = Now,
            CheckedAt = Now,
            Runner = "host:/checkout",
            CheckedBy = "runner",
            FixIssueId = fix?.Id,
        };
        h.Db.TrunkBuilds.Add(row);
        await h.Db.SaveChangesAsync();
        return row;
    }

    private static async Task<QueueEntryDto> EntryOfAsync(Harness h, EfHatchIssue issue) =>
        Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(issue));

    private static string TrunkWaitSentence(EfHatchIssue fix) =>
        $"its build on {new string('b', 7)} fails as `main` does (api) - waiting for {Key(fix)} to fix the trunk";

    [Fact]
    public async Task Trunk_ABranchFailingAsTheTrunkDoes_WaitsForTheFix_AndNextNeverHandsItOut()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.Review, rank: 1024);
        await h.VerdictAsync(fix, MergeVerdicts.Clean);
        await h.BuildAsync(fix, BuildVerdicts.Failed);
        var waiting = await h.FileAsync("story", "fails as the trunk does", h.Review, rank: 2048);
        await h.VerdictAsync(waiting, MergeVerdicts.Clean);
        await h.BuildAsync(waiting, BuildVerdicts.Failed);
        await TrunkOutageAsync(h, fix);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        var held = queue.Single(e => e.Issue.Key == Key(waiting));
        Assert.Equal(TrunkWaitSentence(fix), held.Blocked);
        Assert.Equal(BlockedKinds.Dependency, held.BlockedKind);
        Assert.False(held.Deadlocked);
        var fixing = queue.Single(e => e.Issue.Key == Key(fix));
        Assert.Null(fixing.Blocked);
        Assert.Equal(WorkKinds.Build, fixing.Kind);

        var next = Value(await h.Work.GetNextWork(0, null, null, default));
        Assert.Equal(Key(fix), next.Issue.Key);
        Assert.Equal(WorkKinds.Build, next.Kind);

        // A named dispatch agrees with the queue.
        Assert.Equal(TrunkWaitSentence(fix), Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked);
    }

    [Fact]
    public async Task Trunk_ABranchFailingMoreThanTheTrunk_IsStillBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.InProgress);
        var issue = await h.FileAsync("story", "fails more", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed, failing: ["api", "web"]);
        await TrunkOutageAsync(h, fix);

        var entry = await EntryOfAsync(h, issue);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
    }

    [Fact]
    public async Task Trunk_TheIssueFixingIt_IsBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.Review);
        await h.VerdictAsync(fix, MergeVerdicts.Clean);
        await h.BuildAsync(fix, BuildVerdicts.Failed);
        await TrunkOutageAsync(h, fix);

        var entry = await EntryOfAsync(h, fix);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
    }

    [Fact]
    public async Task Trunk_ANewShaStillBuilding_WithTheFixMerged_KeepsTheFold()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.Done);
        var waiting = await h.FileAsync("story", "fails as the trunk does", h.Review);
        await h.VerdictAsync(waiting, MergeVerdicts.Clean);
        await h.BuildAsync(waiting, BuildVerdicts.Failed);
        await TrunkOutageAsync(h, fix, verdict: BuildVerdicts.Pending, failing: [], sha: new string('c', 40));

        var entry = await EntryOfAsync(h, waiting);

        Assert.Equal(TrunkWaitSentence(fix), entry.Blocked);
        Assert.Equal(BlockedKinds.Dependency, entry.BlockedKind);
        Assert.False(entry.Deadlocked);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
    }

    [Fact]
    public async Task Trunk_WhenTheTrunkPasses_TheFoldIsGoneAtTheNextRead()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.Done);
        var waiting = await h.FileAsync("story", "fails as the trunk does", h.Review);
        await h.VerdictAsync(waiting, MergeVerdicts.Clean);
        await h.BuildAsync(waiting, BuildVerdicts.Failed);
        var trunk = await TrunkOutageAsync(h, fix);
        Assert.NotNull((await EntryOfAsync(h, waiting)).Blocked);

        // What a passing verdict does to the row: clears the outage and lets go of the fix.
        trunk.Verdict = BuildVerdicts.Passed;
        trunk.Failing = null;
        trunk.OutageChecks = null;
        trunk.FixIssueId = null;
        await h.Db.SaveChangesAsync();

        var entry = await EntryOfAsync(h, waiting);
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
    }

    /// <summary>
    /// A trunk that passes again, with what its outage failed kept: what a pass
    /// leaves on the row. The pass came a minute after the builds were first heard.
    /// </summary>
    private static async Task<EfHatchTrunkBuild> EndedOutageAsync(Harness h, string[]? checks = null, DateTimeOffset? at = null)
    {
        var (canonical, _) = RemoteIdentity.Canonical(TrunkRemote);
        var row = new EfHatchTrunkBuild
        {
            Remote = TrunkRemote,
            Canonical = canonical!,
            Trunk = "main",
            Sha = new string('d', 40),
            ShaSince = Now.AddMinutes(1),
            Verdict = BuildVerdicts.Passed,
            EndedChecks = EfHatchTrunkBuild.WriteOutageChecks(checks ?? ["api"]),
            EndedSha = new string('d', 40),
            EndedAt = at ?? Now.AddMinutes(1),
            CheckedAt = Now,
            Runner = "host:/checkout",
            CheckedBy = "runner",
        };
        h.Db.TrunkBuilds.Add(row);
        await h.Db.SaveChangesAsync();
        return row;
    }

    private const string BringCurrentSentence =
        "its build on bbbbbbb failed as `main` did - its branch is brought current now that `main` passes";

    [Fact]
    public async Task Trunk_AnEndedOutage_MarksTheBranchForTheDriver_AndNextNeverHandsItOut()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "failed as the trunk did", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.Equal($"{BringCurrentSentence} - no live runner is eligible to drive this project's merges", entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
        Assert.IsType<NoContentResult>((await h.Work.GetNextWork(0, null, null, default)).Result);
        Assert.True(Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).BringCurrent);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_WithALiveDriver_NamesIt()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var issue = await h.FileAsync("story", "failed as the trunk did", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);
        h.Time.Advance(TimeSpan.FromMinutes(1));

        var entry = await EntryOfAsync(h, issue);

        Assert.Equal($"{BringCurrentSentence} - for the driver, last heard from 1 minute ago, to do", entry.Blocked);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_IsNotACheckThatCarriesTheRowIntoMerge()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "failed as the trunk did", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.StartsWith(BringCurrentSentence, entry.Blocked);
        Assert.DoesNotContain("a passing check", entry.Blocked);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_ACheckOutsideIt_IsStillBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "failed more than the trunk", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed, failing: ["api", "web"]);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
        Assert.False(Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).BringCurrent);
    }

    /// <summary>HA-3471: the board marks the review rows its driver makes the approve hop on.</summary>
    [Fact]
    public async Task Review_APreApprovedRowWithAPassingBuildAndACleanBranch_IsMarkedForTheApproveHop()
    {
        var h = await NewAsync();
        await AddApprovedAsync(h);
        var ready = await ReadyToMergeAsync(h);
        var notPreApproved = await h.FileAsync("story", "awaiting a person", h.Review);
        await h.SetPullRequestAsync(notPreApproved, "https://example.com/o/r/pull/2");
        await h.VerdictAsync(notPreApproved, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(notPreApproved, BuildVerdicts.Passed);

        var review = Value(await h.Work.GetReview(null, true, default));

        Assert.True(review.Single(r => r.Key == Key(ready)).ApproveHop);
        Assert.False(review.Single(r => r.Key == Key(notPreApproved)).ApproveHop);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_ForAContributionRunnersDoNotWork_IsNotMarked()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "a contribution", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/9");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/9", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.Equal(ReviewWork.ContributionHeld, entry.Blocked);
        Assert.False(Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).BringCurrent);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_ForAPreApprovedContributionRunnersDoNotWork_IsMarked()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "a pre-approved contribution", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/9");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/9", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
            PreApprovedFor = Guid.NewGuid(),
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.NotEqual(ReviewWork.ContributionHeld, entry.Blocked);
        Assert.StartsWith(BringCurrentSentence, entry.Blocked);
        Assert.True(Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).BringCurrent);
    }

    [Fact]
    public async Task Trunk_AnEndedOutage_ForAReplacementPullRequest_IsMarked()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "a contribution, replaced", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/10");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/9", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await EndedOutageAsync(h);

        var entry = await EntryOfAsync(h, issue);

        Assert.NotEqual(ReviewWork.ContributionHeld, entry.Blocked);
        Assert.StartsWith(BringCurrentSentence, entry.Blocked);
        Assert.True(Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).BringCurrent);
    }

    [Fact]
    public async Task Review_AConflictedReplacementPullRequest_IsConflictWork_NotHeld()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "a contribution, replaced", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/10");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/9", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = await EntryOfAsync(h, issue);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
    }

    [Fact]
    public async Task Review_AConflictedContributionRecordedWithADifferentCaseAndSlash_IsStillHeld()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "a contribution", h.Review);
        await h.SetPullRequestAsync(issue, "HTTPS://EXAMPLE.COM/o/r/pull/9/");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/9", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var entry = await EntryOfAsync(h, issue);

        Assert.Equal(ReviewWork.ContributionHeld, entry.Blocked);
    }

    [Fact]
    public async Task Trunk_WithNoIssueNamed_TheBranchIsBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "fails as the trunk does", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await TrunkOutageAsync(h, fix: null);

        var entry = await EntryOfAsync(h, issue);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
    }

    [Fact]
    public async Task Trunk_AConflictedBranch_IsConflictWork_WhateverTheTrunkSays()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var fix = await h.FileAsync("story", "fixes the trunk", h.InProgress);
        var issue = await h.FileAsync("story", "conflicted and red", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);
        await h.BuildAsync(issue, BuildVerdicts.Failed);
        await TrunkOutageAsync(h, fix);

        var entry = await EntryOfAsync(h, issue);

        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
    }

    [Fact]
    public async Task Build_ConflictsComeFirst_WhateverTheBuildSays()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "conflicted and red", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Conflicts, entry.Kind);
        Assert.Equal(WorkKinds.Conflicts, Value(await h.Work.GetWork(Key(issue), null, default)).Kind);
    }

    [Fact]
    public async Task Build_ARunningBuildIsFolded_NamingTheShortSha()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "running", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Pending);

        Assert.Equal(
            $"its build on {new string('b', 7)} is still running",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_ARunningBuildIsFolded_EvenWithAFailingCheckAlreadyNamed()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "one failed, one still running", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Pending, failing: ["api"]);

        Assert.Equal(
            $"its build on {new string('b', 7)} is still running",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_APassingBuildIsFolded()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "green", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, trunk: "develop");
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        Assert.Equal(
            "its branch merges cleanly with develop and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_NoChecksIsFolded()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "no CI", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.None);

        Assert.Equal(
            "its branch merges cleanly with main and no checks ran on it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_AVerdictAboutAnotherShaIsNotRead_AndSaysWhichShaWasNotRead()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "stale build", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);

        // A failure, but about a tip the branch has since moved past: it says
        // nothing about the branch as it stands.
        await h.BuildAsync(issue, BuildVerdicts.Failed, sha: new string('c', 40));

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Equal($"no runner has read its build on {new string('b', 7)} yet", entry.Blocked);
    }

    [Fact]
    public async Task Build_NoBuildVerdictAtAllKeepsTodaysSentence_WhichIsWhatARepositoryThatCannotBeReadCosts()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "gh is not installed here", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, trunk: "develop");

        Assert.Equal(
            "its branch merges cleanly with develop - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_TheUncheckedBranchFoldsComeBeforeAnythingAboutTheBuild()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var unchecked_ = await h.FileAsync("story", "no merge check", h.Review, rank: 1024);
        var ambiguous = await h.FileAsync("story", "two branches", h.Review, rank: 2048);
        var none = await h.FileAsync("story", "no branch", h.Review, rank: 3072);
        await h.BuildAsync(unchecked_, BuildVerdicts.Failed);
        await h.VerdictAsync(ambiguous, MergeVerdicts.Ambiguous);
        await h.BuildAsync(ambiguous, BuildVerdicts.Failed);
        await h.VerdictAsync(none, MergeVerdicts.None);
        await h.BuildAsync(none, BuildVerdicts.Failed);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);

        Assert.Contains("no runner has checked its branch", rows[Key(unchecked_)]);
        Assert.Contains("more than one branch on origin", rows[Key(ambiguous)]);
        Assert.Equal("no branch on origin is named for it", rows[Key(none)]);
    }

    [Fact]
    public async Task Build_TwoRepositories_OneCleanAndPassedOneCleanAndFailed_IsBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/one");
        await h.BindRepositoryAsync("https://example.com/two");
        var issue = await h.FileAsync("story", "green here, red there", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, remote: "https://example.com/one");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, remote: "https://example.com/two");
        await h.BuildAsync(issue, BuildVerdicts.Passed, remote: "https://example.com/one");
        await h.BuildAsync(issue, BuildVerdicts.Failed, remote: "https://example.com/two");

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.Null(entry.Blocked);
        Assert.Equal(WorkKinds.Build, entry.Kind);
    }

    [Fact]
    public async Task Build_AFailedBuildInARepositoryTheProjectNoLongerBindsDoesNotCount()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/kept");
        var issue = await h.FileAsync("story", "red in a repository let go", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, remote: "https://example.com/kept");
        await h.BuildAsync(issue, BuildVerdicts.Failed, remote: "https://example.com/let-go");

        Assert.Equal(
            "its branch merges cleanly with main - nothing for an agent to do; it waits for an owner or approver to approve it",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_EveryOtherFoldStillOutranksAFailedBuild()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var asked = await h.FileAsync("story", "red, and asked", h.Review, rank: 1024);
        var claimed = await h.FileAsync("story", "red, and being fixed", h.Review, rank: 2048);
        var later = await h.FileAsync("story", "red, not yet", h.Review, rank: 3072, readyAt: Now.AddDays(3));
        foreach (var issue in new[] { asked, claimed, later })
        {
            await h.VerdictAsync(issue, MergeVerdicts.Clean);
            await h.BuildAsync(issue, BuildVerdicts.Failed);
        }

        await h.AskAsync(asked, "which way?");
        await h.ClaimAsync(claimed);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);

        Assert.Contains("unanswered question", rows[Key(asked)]);
        Assert.NotNull(rows[Key(claimed)]);
        Assert.DoesNotContain("checked", rows[Key(claimed)]);
        Assert.Contains("not workable until", rows[Key(later)]);
    }

    [Fact]
    public async Task Build_AMissingReviewPlaybookIsStillTheLastFold()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "red", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        Assert.Equal(
            "no playbook covers \"review\" to \"review\" for a story - add one on the Playbooks page",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task Build_TheRepositoryFoldAppliesToBuildWork()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "red", h.Review);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        var entry = Only(await h.Work.GetQueue(0, null, remote: ["https://example.com/other.git"], standing: false, ct: default));
        Assert.Equal("bound to https://example.com/o/r, and this runner has no checkout of it", entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    // ---- Blocking ids ----
    //
    // A fold that waits on other issues carries their ids out to the scan row,
    // for the deadlock check: all of them for a dependency or an open child,
    // any one of them for a full WIP section. A fold that waits on a person, a
    // clock or a build waits on no issue at all.

    private static async Task<ScanRow> ScanRowAsync(Harness h, EfHatchIssue issue)
    {
        var scan = await new Dispatch(h.Db, h.Actors, TestClaims.With(), h.Time)
            .ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        return scan.Rows.Single(r => r.Issue.Id == issue.Id);
    }

    [Fact]
    public async Task BlockingIds_ADependency_WaitsOnTheBlockersId()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("story", "phase one", h.Review);
        var second = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(second, first);

        var row = await ScanRowAsync(h, second);

        Assert.Equal(BlockedKinds.Dependency, row.BlockedKind);
        Assert.Equal([first.Id], row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_SeveralDependencies_WaitOnEveryBlockersId()
    {
        var h = await NewAsync();
        var one = await h.FileAsync("story", "phase one", h.Review);
        var two = await h.FileAsync("story", "phase one and a half", h.Todo);
        var last = await h.FileAsync("story", "phase two", h.Todo);
        await h.DependsAsync(last, two);
        await h.DependsAsync(last, one);

        var row = await ScanRowAsync(h, last);

        Assert.Equal(new[] { one.Id, two.Id }.Order(), row.WaitsOn!.Order());
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_AnOpenChild_IsWhatItsParentWaitsOn()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the story", h.InProgress);
        var child = await h.FileAsync("task", "not started", h.Todo, parentId: parent.Id);

        var row = await ScanRowAsync(h, parent);

        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
        Assert.Equal([child.Id], row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_AFullWipSection_WaitsOnAnyOfTheStoriesInIt()
    {
        var h = await NewAsync();
        await h.WipAsync(2, h.InProgress, h.Review);
        var inside = await h.FileAsync("story", "already inside", h.InProgress, rank: 512);
        var insideToo = await h.FileAsync("story", "already inside too", h.Review, rank: 512);
        var waiting = await h.FileAsync("story", "waiting to get in", h.Todo, rank: 1024);

        var row = await ScanRowAsync(h, waiting);

        Assert.Equal(BlockedKinds.Wip, row.BlockedKind);
        Assert.True(row.AnyOf);
        Assert.Equal(new[] { inside.Id, insideToo.Id }.Order(), row.WaitsOn!.Order());
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task BlockingIds_ASiblingInFlightOnTheSharedBranch_IsWhatItWaitsOn(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);

        var row = await ScanRowAsync(h, next);

        Assert.Equal([first.Id], row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task BlockingIds_ATaskWaitingOnItsStorysPullRequest_WaitsOnTheStory(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);

        var row = await ScanRowAsync(h, waiting);

        Assert.Equal([story.Id], row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_AParentNotYetStarted_IsWhatItsChildWaitsOn()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.Inbox);
        var task = await h.FileAsync("task", "the task", h.Todo, parentId: story.Id);

        var row = await ScanRowAsync(h, task);

        Assert.Equal([story.Id], row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_AQuestion_WaitsOnNoIssue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.Todo);
        await h.AskAsync(issue, "which approach?");

        var row = await ScanRowAsync(h, issue);

        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.Null(row.WaitsOn);
        Assert.False(row.AnyOf);
    }

    [Fact]
    public async Task BlockingIds_AClearRow_WaitsOnNoIssue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a story", h.Todo);

        var row = await ScanRowAsync(h, issue);

        Assert.Null(row.Blocked);
        Assert.Null(row.WaitsOn);
    }

    [Fact]
    public void BlockedWithKind_TheThreeFoldsNoQueueRowReaches_AreTaggedByTheTable()
    {
        // ScanAsync skips a column with no target, so no queue row carries these.
        // Each returns before it reads anything but the columns and the hop kind.
        static Blocking Fold(EfHatchStatus from, EfHatchStatus? to) =>
            Dispatch.BlockedWithKind(
                null!, from, to, null, 0, 0, null, null, default!, default!, default!, null, null, default!,
                null!, null!, null, null!, null, null!);

        var terminal = Fold(new EfHatchStatus { Name = "done", SortOrder = 10, IsTerminal = true }, null);
        var deferred = Fold(new EfHatchStatus { Name = "shelved", SortOrder = 20, IsDeferred = true }, null);
        var last = Fold(new EfHatchStatus { Name = "last", SortOrder = 30 }, null);

        Assert.Equal("\"done\" is where work ends - there is nothing after it", terminal.Sentence);
        Assert.Equal(BlockedKinds.Other, terminal.Kind);
        Assert.Equal("\"shelved\" is deferred - a person puts it back on the board, not a pass", deferred.Sentence);
        Assert.Equal(BlockedKinds.Person, deferred.Kind);
        Assert.Equal("there is no column after \"last\", so there is nowhere for this to go", last.Sentence);
        Assert.Equal(BlockedKinds.Other, last.Kind);
    }

    [Fact]
    public async Task Build_NothingIsEverDispatchedIntoATerminalColumn()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "shipped, and red", h.Done);
        await h.VerdictAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        Assert.DoesNotContain(Value(await h.Work.GetQueue(0, null, default)), e => e.Issue.Key == Key(issue));
        Assert.Contains("is where work ends", Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    [Fact]
    public async Task Build_TheReviewReadCarriesTheBuildVerdicts()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "red", h.Review);
        await h.BuildAsync(issue, BuildVerdicts.Failed, failing: ["api", "CI"]);

        var row = Assert.Single(Value(await h.Work.GetReview(null, true, default)));

        var build = Assert.Single(row.BuildChecks!);
        Assert.Equal(BuildVerdicts.Failed, build.Verdict);
        Assert.Equal(["CI", "api"], build.Failing.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Null(row.PullRequestUrl);
    }

    [Fact]
    public async Task Build_TheReviewReadCarriesTheProjectsLanding()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(landing: "direct");
        var issue = await h.FileAsync("story", "red", h.Review);

        var row = Assert.Single(Value(await h.Work.GetReview(null, true, default)));

        Assert.Equal("direct", row.Landing);
    }

    // ---- An issue in the merges column ----

    [Fact]
    public async Task MergeColumn_WithNoVerdictYet_IsPending()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.FileAsync("task", "waiting for a runner to check it", approved.Id);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(WorkKinds.Pending, entry.Kind);
        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithACleanBranchThatDoesNotHoldTrunk_IsAnUpdate()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "merges cleanly but stale", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(WorkKinds.Update, entry.Kind);
        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithACleanBranchThatHoldsTrunkAndAPassingBuild_IsAMerge()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(WorkKinds.Merge, entry.Kind);
        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    private static void Wait(EfHatchIssue issue)
    {
        issue.WaitingPrTitle = "AER-1 Area: what changed";
        issue.WaitingPrBody = "the body";
        issue.WaitingPrBranch = "aer-1-a-thing";
        issue.WaitingPrSha = new string('b', 40);
        issue.WaitingPrRemote = "https://example.test/repo.git";
        issue.WaitingPrRunner = "a runner";
        issue.WaitingPrWhy = "the forge refused the push of a pull request";
        issue.WaitingPrAt = DateTimeOffset.UnixEpoch;
    }

    [Fact]
    public async Task ReviewRead_CarriesTheWaitingPullRequestOfARowThatHasOne_AndNullOnTheRest()
    {
        var h = await NewAsync();
        var waiting = await h.FileAsync("story", "waits to be opened", h.Review, rank: 1024);
        await h.FileAsync("story", "has nothing waiting", h.Review, rank: 2048);
        Wait(waiting);
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        var written = Assert.IsType<WaitingPullRequestDto>(rows[0].WaitingPullRequest);
        Assert.Equal("AER-1 Area: what changed", written.Title);
        Assert.Equal("the body", written.Body);
        Assert.Equal("aer-1-a-thing", written.Branch);
        Assert.Equal(new string('b', 40), written.Sha);
        Assert.Equal("https://example.test/repo.git", written.Remote);
        Assert.Equal("a runner", written.Runner);
        Assert.Null(rows[1].WaitingPullRequest);
    }

    [Fact]
    public async Task ReviewQueue_ARowWithAWaitingPullRequestAndNoDriver_SaysNobodyIsEligibleToOpenIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waits to be opened", h.Review);
        Wait(issue);
        await h.Db.SaveChangesAsync();

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "its pull request is written and waits, and no live runner is eligible to drive this project's merges",
            entry.Blocked);
    }

    [Fact]
    public async Task ReviewQueue_ARowWithAWaitingPullRequestAndALiveDriver_NamesTheDriverThatOpensIt()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var issue = await h.FileAsync("story", "waits to be opened", h.Review);
        Wait(issue);
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.EndsWith(
            " - its pull request is written and waits for the driver, last heard from 1 minute ago, to open it",
            entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithALiveStandingDriver_NamesItOnTheHeadsRow()
    {
        var h = await NewAsync();
        var driver = RunnerName();
        await AddLoopRunnerAsync(h, driver, row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        h.Time.Advance(TimeSpan.FromMinutes(1));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("its branch holds main and its build passes - for the driver, last heard from 1 minute ago", entry.Blocked);
        Assert.Equal(BlockedKinds.Working, entry.BlockedKind);
    }

    [Fact]
    public async Task MergeColumn_WithNoLiveDriver_KeepsTheHeadsRowBlocked()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
        Assert.Equal(BlockedKinds.Other, entry.BlockedKind);
    }

    // ---- The queue's sentence beside the train's last act (HA-2949) ----

    private static async Task RecordTrainActAsync(Harness h, EfHatchIssue issue, string runner)
    {
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.TrainActBy = runner;
        project.TrainActKind = TrainActKinds.Merged;
        project.TrainActIssueId = issue.Id;
        project.TrainActAt = h.Time.GetUtcNow();
        project.TrainActElected = false;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task MergeColumn_WhenAnotherRunnerLastActed_NamesTheElectedDriverAndTheOneThatActed()
    {
        var h = await NewAsync();
        var driver = RunnerName();
        await AddLoopRunnerAsync(h, driver, row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await RecordTrainActAsync(h, issue, "the-other-loop");

        h.Time.Advance(TimeSpan.FromMinutes(1));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            $"its branch holds main and its build passes - elected driver {driver}, last heard from 1 minute ago, but the-other-loop last acted on this train 1 minute ago",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Working, entry.BlockedKind);
    }

    [Fact]
    public async Task MergeColumn_WhenTheElectedDriverLastActed_SaysNothingOfADifference()
    {
        var h = await NewAsync();
        var driver = RunnerName();
        await AddLoopRunnerAsync(h, driver, row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await RecordTrainActAsync(h, issue, driver);

        h.Time.Advance(TimeSpan.FromMinutes(1));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("its branch holds main and its build passes - for the driver, last heard from 1 minute ago", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithNobodyElectedAndARunnerThatActed_NamesTheOneThatActed()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", standing: true, forge: RunnerForge.Fails, forgeWhy: "signed out");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await RecordTrainActAsync(h, issue, "the-other-loop");

        h.Time.Advance(TimeSpan.FromMinutes(5));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "no live runner is eligible to drive this project's merges; the-other-loop last acted on this train 5 minutes ago",
            entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WhoseOnlyLiveRunnerSaysTheForgeFails_ReadsTheNoDriverSentence()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", standing: true, forge: RunnerForge.Fails, forgeWhy: "signed out");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge, the only runner cannot reach the forge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WhoseOnlyLiveRunnerSaysTheForgeWorks_IsDriven()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(key, "here:/one", standing: true, forge: RunnerForge.Works);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge, the runner reaches the forge", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.NotEqual("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithNoEligibleLiveRunner_ReadsTheNoDriverSentence()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge, nobody to drive it", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal(WorkKinds.Merge, entry.Kind);
        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_ADriverPastGoneAfterSeconds_FlipsTheHeadBackToTheNoDriverSentence()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge, its driver has since gone quiet", approved.Id);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        // No beat required to notice: this is a pure read, judged fresh
        // against the clock on every scan, the same lazy expiry a claim uses.
        h.Time.Advance(TimeSpan.FromSeconds(new HatchOptions().RunnerGoneAfterSeconds + 1));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.Equal("no live runner is eligible to drive this project's merges", entry.Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithAnExpeditedRowAheadOfANormalOne_OnlyTheNormalOneNamesTheWait()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var normal = await h.FileAsync("task", "normal, ranked behind", approved.Id, rank: 2048);
        var expedited = await h.FileAsync("task", "expedited, ready to merge", approved.Id, rank: 1024);
        await h.ExpediteAsync(expedited);
        foreach (var issue in new[] { normal, expedited })
        {
            await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
            await h.BuildAsync(issue, BuildVerdicts.Passed);
        }

        var entries = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key(expedited)).Blocked);
        Assert.Equal(BlockedKinds.Working, entries.Single(e => e.Issue.Key == Key(expedited)).BlockedKind);
        Assert.Equal(
            $"its branch holds main and its build passes - waiting its turn behind {Key(expedited)}, position 2 in the train",
            entries.Single(e => e.Issue.Key == Key(normal)).Blocked);
        Assert.Equal(BlockedKinds.Turn, entries.Single(e => e.Issue.Key == Key(normal)).BlockedKind);
    }

    [Fact]
    public async Task MergeColumn_WithAHeldRowAheadOfACleanOne_TheCleanOneIsTheHeadAndNamesNoWait()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var held = await h.FileAsync("task", "no branch named for it", approved.Id, rank: 1024);
        await h.VerdictAsync(held, MergeVerdicts.None);
        var clean = await h.FileAsync("task", "ready to merge, behind the held one", approved.Id, rank: 2048);
        await h.VerdictAsync(clean, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(clean, BuildVerdicts.Passed);

        var entries = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "no branch on origin is named for it",
            entries.Single(e => e.Issue.Key == Key(held)).Blocked);
        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key(clean)).Blocked);
    }

    [Fact]
    public async Task MergeColumn_WithAnotherHeadAheadOfACleanOne_PastTheCatchUpWindowTheCleanOneIsTheHead()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var waiting = await h.FileAsync("task", "the forge has not caught up with its branch", approved.Id, rank: 1024);
        await h.VerdictAsync(waiting, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(waiting, BuildVerdicts.None);
        await h.SetPullRequestStateAsync(waiting, null, new string('f', 40));

        var clean = await h.FileAsync("task", "ready to merge, behind the other head", approved.Id, rank: 2048);
        await h.VerdictAsync(clean, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(clean, BuildVerdicts.Passed);

        h.Time.Advance(TimeSpan.FromMinutes(16));

        var entries = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            "its pull request has not caught up with its branch in 15 minutes - it names fffffff, its branch is at bbbbbbb",
            entries.Single(e => e.Issue.Key == Key(waiting)).Blocked);
        Assert.Equal(
            "no live runner is eligible to drive this project's merges",
            entries.Single(e => e.Issue.Key == Key(clean)).Blocked);

        var rows = Value(await h.Work.GetReview(null, true, default));
        Assert.True(rows.Single(r => r.Key == Key(clean)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(waiting)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_WithAnotherHeadAheadOfACleanOne_UnderTheCatchUpWindowTheOtherHeadIsStillTheHead()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var waiting = await h.FileAsync("task", "the forge has not caught up with its branch", approved.Id, rank: 1024);
        await h.VerdictAsync(waiting, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(waiting, BuildVerdicts.None);
        await h.SetPullRequestStateAsync(waiting, null, new string('f', 40));

        var clean = await h.FileAsync("task", "ready to merge, behind the other head", approved.Id, rank: 2048);
        await h.VerdictAsync(clean, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(clean, BuildVerdicts.Passed);

        h.Time.Advance(TimeSpan.FromMinutes(5));

        var rows = Value(await h.Work.GetReview(null, true, default));
        var waitingRow = rows.Single(r => r.Key == Key(waiting)).MergeWork!;
        Assert.Equal(WorkKinds.Pending, waitingRow.Kind);
        Assert.True(waitingRow.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(clean)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_WithAClosedPullRequestAheadOfTwoCleanRows_TheFirstCleanRowIsHead()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var closed = await h.FileAsync("task", "its pull request closed without merging", approved.Id, rank: 1024);
        closed.PullRequestClosedAt = Now;
        await h.Db.SaveChangesAsync();

        var first = await h.FileAsync("task", "ready to merge, first in line", approved.Id, rank: 2048);
        await h.VerdictAsync(first, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(first, BuildVerdicts.Passed);

        var second = await h.FileAsync("task", "ready to merge, waits behind the first", approved.Id, rank: 3072);
        await h.VerdictAsync(second, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(second, BuildVerdicts.Passed);

        var entries = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "its pull request was closed without merging",
            entries.Single(e => e.Issue.Key == Key(closed)).Blocked);
        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key(first)).Blocked);
        Assert.Equal(
            $"its branch holds main and its build passes - waiting its turn behind {Key(first)}, position 3 in the train",
            entries.Single(e => e.Issue.Key == Key(second)).Blocked);
    }

    [Fact]
    public async Task MergeColumn_InTwoProjects_EachWaitingRowNamesItsOwnProjectsHead()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var other = await h.AddProjectAsync("OTH");

        var headA = await h.FileAsync("task", "ready to merge, project AER", approved.Id, rank: 1024);
        var waitingA = await h.FileAsync("task", "waits behind AER's own head", approved.Id, rank: 2048);
        var headB = await h.FileAsync("task", "ready to merge, project OTH", approved.Id, rank: 1024, projectId: other);
        var waitingB = await h.FileAsync("task", "waits behind OTH's own head", approved.Id, rank: 2048, projectId: other);

        foreach (var issue in new[] { headA, waitingA, headB, waitingB })
        {
            await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
            await h.BuildAsync(issue, BuildVerdicts.Passed);
        }

        var entries = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key(headA)).Blocked);
        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key("OTH", headB)).Blocked);
        Assert.Equal(
            $"its branch holds main and its build passes - waiting its turn behind {Key(headA)}, position 2 in the train",
            entries.Single(e => e.Issue.Key == Key(waitingA)).Blocked);
        Assert.Equal(
            $"its branch holds main and its build passes - waiting its turn behind {Key("OTH", headB)}, position 2 in the train",
            entries.Single(e => e.Issue.Key == Key("OTH", waitingB)).Blocked);
    }

    // ---- A row the train brought current keeps the head ----

    private static readonly string CleanTrunkSha = new('a', 40);

    /// <summary>
    /// Two rows in a merges column: the first (ahead in order) needs its branch
    /// brought current, the second holds the trunk and builds green. The
    /// second is marked as brought current at <paramref name="markedSha"/>.
    /// </summary>
    private static async Task<(EfHatchIssue First, EfHatchIssue Second)> MarkedBehindAnUpdateAsync(
        Harness h, string markedSha = "", string? secondVerdict = null)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var first = await h.FileAsync("task", "needs updating, first in order", approved.Id, rank: 1024);
        await h.VerdictAsync(first, MergeVerdicts.Clean, holdsTrunk: false);

        var second = await h.FileAsync("task", "brought current by the train", approved.Id, rank: 2048);
        await h.VerdictAsync(second, secondVerdict ?? MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(second, BuildVerdicts.Passed);

        second.BroughtCurrentAt = Now;
        second.BroughtCurrentTrunkSha = markedSha.Length == 0 ? CleanTrunkSha : markedSha;
        await h.Db.SaveChangesAsync();
        return (first, second);
    }

    [Fact]
    public async Task MergeColumn_ARowTheTrainBroughtCurrent_KeepsTheHeadOverAnEarlierRowThatNeedsUpdating()
    {
        var h = await NewAsync();
        await AddLoopRunnerAsync(h, RunnerName(), row => row.Standing = true);
        var (first, second) = await MarkedBehindAnUpdateAsync(h);

        var entries = Value(await h.Work.GetQueue(0, null, default));
        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal(
            "its branch holds main and its build passes - for the driver, last heard from 0 minutes ago",
            entries.Single(e => e.Issue.Key == Key(second)).Blocked);
        Assert.Equal(
            $"bringing its branch current from main - waiting its turn behind {Key(second)}, position 1 in the train",
            entries.Single(e => e.Issue.Key == Key(first)).Blocked);
        Assert.True(rows.Single(r => r.Key == Key(second)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(first)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_WithoutAMark_TheEarlierRowThatNeedsUpdatingIsHead()
    {
        var h = await NewAsync();
        var (first, second) = await MarkedBehindAnUpdateAsync(h);
        second.BroughtCurrentAt = null;
        second.BroughtCurrentTrunkSha = null;
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.True(rows.Single(r => r.Key == Key(first)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(second)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_AMarkOnAHeldRow_StopsCounting()
    {
        var h = await NewAsync();
        var (first, second) = await MarkedBehindAnUpdateAsync(h, secondVerdict: MergeVerdicts.None);

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.True(rows.Single(r => r.Key == Key(first)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(second)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_AMarkNamingAnOlderTrunkSha_StopsCounting()
    {
        var h = await NewAsync();
        var (first, second) = await MarkedBehindAnUpdateAsync(h, markedSha: new string('c', 40));

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.True(rows.Single(r => r.Key == Key(first)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(second)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task MergeColumn_AMarkOlderThanTheRowsLastMoveBetweenColumns_StopsCounting()
    {
        var h = await NewAsync();
        var (first, second) = await MarkedBehindAnUpdateAsync(h);
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = second.Id,
            Actor = "operator",
            Kind = EfHatchIssueEvent.StatusChanged,
            At = Now.AddMinutes(5),
        });
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.True(rows.Single(r => r.Key == Key(first)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(second)).MergeWork!.IsHead);
    }

    // ---- The review read ----

    [Fact]
    public async Task ReviewRead_ListsTheIssuesInReview_WithTheirVerdictsAndRepositories()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "up for review", h.Review);
        await h.FileAsync("story", "still being written", h.InProgress);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, files: ["a.txt"]);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var rows = Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default));

        var row = Assert.Single(rows);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("git@example.com:o/r.git", Assert.Single(row.Repositories).MatchedRemote);
        Assert.Equal(MergeVerdicts.Conflicted, Assert.Single(row.MergeChecks).Verdict);
        Assert.Equal("https://example.com/o/r/pull/1", row.PullRequestUrl);
        Assert.Null(row.PullRequestMergeState);
        Assert.Null(row.PullRequestReviewDecision);
        Assert.Null(row.PullRequestHeadSha);
        Assert.Null(row.PullRequestHeadSince);
        Assert.Null(row.Branch);
    }

    [Fact]
    public async Task ReviewRead_CarriesTheHeadBranchAContributionRecorded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review);
        await h.FileAsync("story", "ours", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/1", HeadBranch = "feature/thing",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal("feature/thing", rows.Single(r => r.Key == Key(issue)).Branch);
        Assert.Null(rows.Single(r => r.Key != Key(issue)).Branch);
    }

    [Fact]
    public async Task ReviewRead_CarriesTheHeadBranchARunnerReadOffThePullRequest_ForAnIssueOfOurOwn()
    {
        var h = await NewAsync();
        var read = await h.FileAsync("story", "read", h.Review);
        var unread = await h.FileAsync("story", "not read yet", h.Review);
        await h.SetPullRequestAsync(read, "https://example.com/o/r/pull/1");
        await h.SetPullRequestAsync(unread, "https://example.com/o/r/pull/2");
        read.PullRequestHeadBranch = "feature/not-named-for-the-key";
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal("feature/not-named-for-the-key", rows.Single(r => r.Key == Key(read)).Branch);
        Assert.Null(rows.Single(r => r.Key == Key(unread)).Branch);
    }

    private static async Task<EfHatchIssue> FileWithAnotherRecordedPullRequestAsync(Harness h, int status, string title)
    {
        // The contribution came in as pull/1; a session has since replaced it with pull/2.
        var issue = await h.FileAsync("story", title, status);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/2");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/1", HeadBranch = "contrib/theirs",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        return issue;
    }

    [Fact]
    public async Task ReviewRead_CarriesTheRecordedPullRequestsHeadBranch_NotTheContributors()
    {
        var h = await NewAsync();
        var issue = await FileWithAnotherRecordedPullRequestAsync(h, h.Review, "replaced");
        issue.PullRequestHeadBranch = "feature/recorded";
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal("feature/recorded", rows.Single(r => r.Key == Key(issue)).Branch);
    }

    [Fact]
    public async Task ReviewRead_CarriesNoBranchForARecordedPullRequestNobodyHasRead_NeverTheContributors()
    {
        var h = await NewAsync();
        var issue = await FileWithAnotherRecordedPullRequestAsync(h, h.Review, "replaced, unread");

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Null(rows.Single(r => r.Key == Key(issue)).Branch);
    }

    [Fact]
    public async Task ReviewRead_ARecordedPullRequestsCleanBranchIsNotPushedBack_WhereTheContributorsConflicts()
    {
        // SL-1939: the contributor's branch conflicts with the trunk, but the
        // pull request the ticket records now has a clean, green branch.
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var inMerges = await FileWithAnotherRecordedPullRequestAsync(h, approved.Id, "ready to merge");
        inMerges.PullRequestHeadBranch = "feature/recorded";
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(inMerges, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(inMerges, BuildVerdicts.Passed);

        var rows = Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default));

        var row = Assert.Single(rows);
        Assert.Equal("feature/recorded", row.Branch);
        Assert.Equal(WorkKinds.Merge, row.MergeWork?.Kind);
        Assert.NotEqual(WorkKinds.Pushback, row.MergeWork?.Kind);
    }

    [Fact]
    public async Task Review_NoBranchIsFolded_NamingThePullRequestsHeadBranchWhereARunnerReadOne()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "has a pull request", h.Review, rank: 1024);
        var ours = await h.FileAsync("story", "has none yet", h.Review, rank: 2048);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        issue.PullRequestHeadBranch = "feature/x";
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.None);
        await h.VerdictAsync(ours, MergeVerdicts.None);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);

        Assert.Equal("its recorded branch `feature/x` is not on origin", rows[Key(issue)]);
        Assert.Equal("no branch on origin is named for it", rows[Key(ours)]);
    }

    [Fact]
    public async Task ReviewRead_CarriesWhatTheForgeLastSaidAboutThePullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "up for review", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        issue.PullRequestMergeState = MergeStates.Behind;
        issue.PullRequestReviewDecision = ReviewDecisions.ReviewRequired;
        issue.PullRequestHeadSha = "0123456789abcdef0123456789abcdef01234567";
        issue.PullRequestHeadSince = Now;
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(Value(await h.Work.GetReview(null, true, default)));

        Assert.Equal(MergeStates.Behind, row.PullRequestMergeState);
        Assert.Equal(ReviewDecisions.ReviewRequired, row.PullRequestReviewDecision);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", row.PullRequestHeadSha);
        Assert.Equal(Now, row.PullRequestHeadSince);
    }

    /// <summary>
    /// A verdict is a fact about a branch and not work: a claim, a question, a
    /// ready date and a person's name all keep an issue out of the queue and
    /// none of them keeps its branch from having a verdict.
    /// </summary>
    [Fact]
    public async Task ReviewRead_IsNotNarrowedByAClaimAQuestionADateOrAnAssignee()
    {
        var h = await NewAsync();
        var claimed = await h.FileAsync("story", "being worked", h.Review);
        var asked = await h.FileAsync("story", "asked", h.Review);
        var later = await h.FileAsync("story", "not yet", h.Review, readyAt: Now.AddDays(3));
        var assigned = await h.FileAsync("story", "somebody's", h.Review);
        await h.ClaimAsync(claimed);
        await h.AskAsync(asked, "which side?");
        await h.AssignAsync(assigned, personId: Guid.NewGuid());

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Equal(
            [Key(claimed), Key(asked), Key(later), Key(assigned)],
            rows.Select(r => r.Key).Order());
    }

    [Fact]
    public async Task ReviewRead_LeavesOutWhatTheCallerHoldsNoCheckoutFor()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.FileAsync("story", "bound elsewhere", h.Review);

        Assert.Empty(Value(await h.Work.GetReview(["https://example.com/other.git"], true, default)));
    }

    [Fact]
    public async Task ReviewRead_GivesAnUnboundProjectToACallerWithAStandingCheckoutOnly()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "no repositories bound", h.Review);

        Assert.Equal(Key(issue), Assert.Single(Value(await h.Work.GetReview(null, true, default))).Key);
        Assert.Empty(Value(await h.Work.GetReview(["https://example.com/other.git"], false, default)));
    }

    [Fact]
    public async Task ReviewRead_AnswersNothingToACallerThatDeclaresNothing()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "in review", h.Review);

        Assert.Empty(Value(await h.Work.GetReview(null, null, default)));
    }

    /// <summary>
    /// Not the clone allowance: a poll clones nothing, so a repository this
    /// runner has never cloned is not one it can check.
    /// </summary>
    [Fact]
    public async Task ReviewRead_TakesNoAccountOfARunnerThatWouldClone()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.FileAsync("story", "bound elsewhere", h.Review);

        // `clones` is not a parameter here at all - the declaration is the
        // remotes and the standing checkout, and nothing else.
        Assert.Empty(Value(await h.Work.GetReview(["https://example.com/other.git"], false, default)));
    }

    [Fact]
    public async Task ReviewRead_KeepsTheColumnsOwnOrderAndLeavesOutOtherColumns()
    {
        var h = await NewAsync();
        var second = await h.FileAsync("story", "below", h.Review, rank: 2048);
        var first = await h.FileAsync("story", "top", h.Review, rank: 1024);
        await h.FileAsync("story", "shipped", h.Done);

        Assert.Equal(
            [Key(first), Key(second)],
            Value(await h.Work.GetReview(null, true, default)).Select(r => r.Key));
    }

    [Fact]
    public async Task ReviewRead_AMergesColumnIssueComesBackWithMergeWorkPopulated()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var inReview = await h.FileAsync("story", "up for review", h.Review);
        var inMerges = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.VerdictAsync(inMerges, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(inMerges, BuildVerdicts.Passed);

        var rows = Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default));

        Assert.Equal([Key(inReview), Key(inMerges)], rows.Select(r => r.Key).Order());
        Assert.Null(rows.Single(r => r.Key == Key(inReview)).MergeWork);
        Assert.Equal(
            new MergeWorkDto(WorkKinds.Merge, "its branch holds main and its build passes"),
            rows.Single(r => r.Key == Key(inMerges)).MergeWork);
    }

    [Fact]
    public async Task ReviewRead_AMergesColumnIssueWithARecordedHeadBranch_ComesBackOnceWithItsBranch()
    {
        // A merges-column row in a checkout the runner holds is both a held row
        // and a merging one; with a head branch recorded, the read once threw on
        // the duplicate and answered 500 to every runner, stopping the train.
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var inMerges = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.SetPullRequestAsync(inMerges, "https://example.com/o/r/pull/1");
        inMerges.PullRequestHeadBranch = "feature/ready";
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(inMerges, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(inMerges, BuildVerdicts.Passed);

        var rows = Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default));

        var row = Assert.Single(rows);
        Assert.Equal("feature/ready", row.Branch);
        Assert.Equal(WorkKinds.Merge, row.MergeWork?.Kind);
    }

    [Fact]
    public async Task ReviewRead_HandsTheTrainABranchBehindTheTrunkToMerge_WhereItsProjectMergesWithoutUpdating()
    {
        // What the runner's merge half acts on: with UpdateBeforeMerge off, a
        // clean, green branch that does not hold the trunk is a merge, not an update.
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).UpdateBeforeMerge = false;
        await h.Db.SaveChangesAsync();

        var behind = await h.FileAsync("task", "behind but green", approved.Id);
        await h.SetPullRequestAsync(behind, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(behind, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(behind, BuildVerdicts.Passed);

        var row = Assert.Single(Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default)));

        Assert.Equal(WorkKinds.Merge, row.MergeWork?.Kind);
        Assert.Equal("its branch merges cleanly with main and its build passes", row.MergeWork?.Sentence);
    }

    // ---- The playbook file flag (HA-824) ----

    [Fact]
    public async Task ReviewRead_FlagsARepoSourcedProjectsPrimaryRepositoryOnItsOwnRow()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "up for review", h.Review);

        var row = Assert.Single(Value(await h.Work.GetReview(["https://example.com/o/r"], null, default)));

        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(".hatch/playbooks.yaml", Assert.Single(row.Repositories).PlaybookFilePath);
    }

    [Fact]
    public async Task ReviewRead_LeavesARepositoryNoProjectReadsUnflagged()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "up for review", h.Review);

        var row = Assert.Single(Value(await h.Work.GetReview(["https://example.com/o/r"], null, default)));

        Assert.Equal(Key(issue), row.Key);
        Assert.Null(Assert.Single(row.Repositories).PlaybookFilePath);
    }

    /// <summary>
    /// The second project never turned the setting on itself - it is flagged
    /// only because the first project's primary repository shares its
    /// canonical, through that project's own <c>RepoSourced</c> row.
    /// </summary>
    [Fact]
    public async Task ReviewRead_FlagsASecondProjectsRepositoryThroughTheFirstProjectsRepoSourcedRow()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        var other = await h.AddProjectAsync("OTH");
        var (canonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        h.Db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = other,
            Remote = "https://example.com/o/r",
            Canonical = canonical!,
            SortOrder = 0,
            CreatedAt = Now,
        });
        var issue = await h.FileAsync("story", "up for review, in the other project", h.Review, projectId: other);
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(Value(await h.Work.GetReview(["https://example.com/o/r"], null, default)));

        Assert.Equal(Key("OTH", issue), row.Key);
        Assert.Equal(".hatch/playbooks.yaml", Assert.Single(row.Repositories).PlaybookFilePath);
    }

    [Fact]
    public async Task ReviewRead_LeavesARepoSourcedProjectsSecondRepositoryUnflagged()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BindRepositoryAsync("https://example.com/o/second");
        var issue = await h.FileAsync("story", "up for review", h.Review);

        var row = Assert.Single(Value(await h.Work.GetReview(["https://example.com/o/r"], null, default)));

        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(2, row.Repositories.Count);
        Assert.Equal(".hatch/playbooks.yaml", row.Repositories[0].PlaybookFilePath);
        Assert.Null(row.Repositories[1].PlaybookFilePath);
    }

    // ---- A no-checks tip, judged by what its project and its forge say (HA-730) ----
    //
    // The merge column, the approve hop and the review read all ask
    // MergeWork.Judge, so each passes it the project's ChecksRequired and the
    // issue's pull-request state: a tip nobody ran checks on past the window
    // reads hold until one of them says it may merge.

    private const string NoChecksHold = "its branch holds main and no checks ran on it";
    private const string NoChecksNotRequired = "its branch holds main; this project requires no checks";
    private const string NoChecksForgeClean = "its branch holds main, no checks ran on it, and nothing is required of it";

    private static string CheckedSha => new('b', 40);

    private static async Task<EfHatchIssue> NoChecksMergeRowAsync(Harness h, int statusId)
    {
        var issue = await h.FileAsync("story", "no checks ran", statusId);
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);
        h.Time.Advance(MergeWork.SettleWindow + TimeSpan.FromMinutes(1));
        return issue;
    }

    private static async Task<int> AddMergeColumnAsync(Harness h)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        return approved.Id;
    }

    private static async Task<(string Kind, string Sentence)> MergeWorkOfAsync(Harness h, EfHatchIssue issue)
    {
        var work = Value(await h.Work.GetReview(null, true, default)).Single(r => r.Key == Key(issue)).MergeWork!;
        return (work.Kind, work.Sentence);
    }

    [Fact]
    public async Task NoChecks_AMergeColumnRowHoldsUntilTheProjectRequiresNoChecks()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));

        Assert.Equal((WorkKinds.Hold, NoChecksHold), await MergeWorkOfAsync(h, issue));

        await h.SetLandingAsync(checksRequired: false);

        Assert.Equal((WorkKinds.Merge, NoChecksNotRequired), await MergeWorkOfAsync(h, issue));
    }

    [Fact]
    public async Task NoChecks_AMergeColumnRowMergesWhenTheForgeCalledItCleanAtTheCheckedSha()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));
        await h.SetPullRequestStateAsync(issue, MergeStates.Clean, CheckedSha);

        Assert.Equal((WorkKinds.Merge, NoChecksForgeClean), await MergeWorkOfAsync(h, issue));
    }

    [Fact]
    public async Task NoChecks_AMergeColumnRowNamesABlockedPullRequest()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));
        await h.SetPullRequestStateAsync(issue, MergeStates.Blocked, CheckedSha);

        Assert.Equal(
            (WorkKinds.Hold, NoChecksHold + " - its pull request is blocked by the repository's rules"),
            await MergeWorkOfAsync(h, issue));
    }

    [Fact]
    public async Task NoChecks_AForgeStateAboutAnotherShaWaitsThenHolds()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));
        await h.SetPullRequestStateAsync(issue, MergeStates.Clean, new string('f', 40));

        Assert.Equal(
            (WorkKinds.Pending, "waiting for the forge to catch up with its branch - its pull request names fffffff, its branch is at bbbbbbb"),
            await MergeWorkOfAsync(h, issue));

        h.Time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(
            (WorkKinds.Hold, "its pull request has not caught up with its branch in 15 minutes - it names fffffff, its branch is at bbbbbbb"),
            await MergeWorkOfAsync(h, issue));
    }

    [Fact]
    public async Task NoChecks_AnApproveHopNeedsNoChecksRequiredOrAForgeCleanAtTheCheckedSha()
    {
        var h = await NewAsync();
        var approved = await AddMergeColumnAsync(h);
        var issue = await NoChecksMergeRowAsync(h, h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var held = Only(await h.Work.GetQueue(0, null, default));
        Assert.False(held.Hop);
        Assert.Contains("no checks ran on it", held.Blocked);

        await h.SetLandingAsync(checksRequired: false);
        var notRequired = Only(await h.Work.GetQueue(0, null, default));
        Assert.True(notRequired.Hop);
        Assert.Equal(HopKinds.Approve, notRequired.HopKind);
        Assert.Equal(approved, notRequired.ToStatus!.Id);
        Assert.Equal(NoChecksNotRequired, notRequired.ClearNote);

        await h.SetLandingAsync(checksRequired: true);
        await h.SetPullRequestStateAsync(issue, MergeStates.Clean, CheckedSha);
        var clean = Only(await h.Work.GetQueue(0, null, default));
        Assert.True(clean.Hop);
        Assert.Equal(HopKinds.Approve, clean.HopKind);
        Assert.Equal(NoChecksForgeClean, clean.ClearNote);
    }

    [Fact]
    public async Task NoChecks_ADraftPullRequestIsNeverAnApproveHop()
    {
        var h = await NewAsync();
        await AddMergeColumnAsync(h);
        var issue = await NoChecksMergeRowAsync(h, h.Review);
        await h.PreApprovedAsync(issue);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.SetLandingAsync(checksRequired: false);
        await h.SetPullRequestStateAsync(issue, MergeStates.Draft, CheckedSha);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.NotNull(entry.Blocked);
    }

    [Fact]
    public async Task NoChecks_ABlockedRowIsNotPushedBack()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.SetPullRequestStateAsync(issue, MergeStates.Blocked, CheckedSha);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(NoChecksHold + " - its pull request is blocked by the repository's rules", Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task NoChecks_TheIssueProjectionJudgesAMergeColumnRowByItsProjectAndItsForgeState()
    {
        var h = await NewAsync();
        var issue = await NoChecksMergeRowAsync(h, await AddMergeColumnAsync(h));

        async Task<(string Kind, string Sentence)> ProjectedAsync()
        {
            h.Db.ChangeTracker.Clear();
            var rows = await h.Db.Issues.Where(i => i.Id == issue.Id).ToListAsync();
            var dtos = await IssueProjection.ToDtosAsync(h.Db, h.Actors, rows, TestClaims.With(), h.Time.GetUtcNow(), default);
            var work = dtos[issue.Id].MergeWork!;
            return (work.Kind, work.Sentence);
        }

        Assert.Equal((WorkKinds.Hold, NoChecksHold), await ProjectedAsync());

        await h.SetLandingAsync(checksRequired: false);
        Assert.Equal((WorkKinds.Merge, NoChecksNotRequired), await ProjectedAsync());

        await h.SetLandingAsync(checksRequired: true);
        await h.SetPullRequestStateAsync(
            await h.Db.Issues.SingleAsync(i => i.Id == issue.Id), MergeStates.Clean, CheckedSha);
        Assert.Equal((WorkKinds.Merge, NoChecksForgeClean), await ProjectedAsync());
    }

    [Fact]
    public async Task ReviewRead_ARowCarriesItsOwnProjectKey()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("story", "up for review", h.Review);

        var rows = Value(await h.Work.GetReview(["git@example.com:o/r.git"], null, default));

        Assert.Equal("AER", Assert.Single(rows).ProjectKey);
    }

    [Fact]
    public async Task ReviewRead_AMergesColumnsFirstClearRowIsHead_ItsWaitingSiblingIsNot()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var head = await h.FileAsync("task", "ready to merge", approved.Id, rank: 1024);
        await h.VerdictAsync(head, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(head, BuildVerdicts.Passed);
        var waiting = await h.FileAsync("task", "waits behind the head", approved.Id, rank: 2048);

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.True(rows.Single(r => r.Key == Key(head)).MergeWork!.IsHead);
        Assert.False(rows.Single(r => r.Key == Key(waiting)).MergeWork!.IsHead);
    }

    [Fact]
    public async Task ReviewRead_OneProjectsHeldHeadDecidesNothingForAnotherProjectsClearOne()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var other = await h.AddProjectAsync("OTH");

        var held = await h.FileAsync("task", "no branch named for it", approved.Id, rank: 1024);
        await h.VerdictAsync(held, MergeVerdicts.None);

        var clear = await h.FileAsync("task", "ready to merge, other project", approved.Id, rank: 1024, projectId: other);
        await h.VerdictAsync(clear, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(clear, BuildVerdicts.Passed);

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.False(rows.Single(r => r.Key == Key(held)).MergeWork!.IsHead);
        Assert.True(rows.Single(r => r.Key == Key("OTH", clear)).MergeWork!.IsHead);
    }

    // ---- Merged: a runner reporting that the recorded pull request has merged ----

    [Fact]
    public async Task MergedWork_AdvancesAnIssueInReviewWithAMatchingUrl_ToDone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var moved = Value(await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Done, moved.StatusId);
        Assert.Equal(h.Done, row.StatusId);
    }

    [Fact]
    public async Task MergedWork_WritesOneStatusChangedEventNamingTheCallerAndCarryingMerged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);

        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("review", payload.GetProperty("from").GetString());
        Assert.Equal("done", payload.GetProperty("to").GetString());
        Assert.True(payload.GetProperty("merged").GetBoolean());
        Assert.False(payload.TryGetProperty("runner", out _));
        AssertColumns(e, h.Review, h.Done);
    }

    [Fact]
    public async Task MergedWork_PlacesTheIssueAtTheBottomOfTheTargetColumn()
    {
        var h = await NewAsync();
        var already = await h.FileAsync("task", "already shipped", h.Done, rank: 1024);
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);

        Assert.True(row.Rank > already.Rank);
    }

    [Fact]
    public async Task MergedWork_LeavesAChildsStatusUnchanged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        var child = await h.FileAsync("task", "still in progress", h.InProgress, parentId: issue.Id);

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        var row = await h.Db.Issues.FirstAsync(i => i.Id == child.Id);

        Assert.Equal(h.InProgress, row.StatusId);
    }

    /// <summary>
    /// A column inserted between review and done moves which column is
    /// measured as <see cref="Columns.AwaitingReview"/> - so an issue left
    /// standing in the old review column is no longer in the column this route
    /// measures, and the newly inserted column is the one a merge now advances
    /// out of.
    /// </summary>
    [Fact]
    public async Task MergedWork_WithAColumnInsertedBetweenReviewAndDone_MovesTheMeasuredReviewColumn()
    {
        var h = await NewAsync();
        var inserted = new EfHatchStatus { Name = "verification", SortOrder = 37 };
        h.Db.Add(inserted);
        await h.Db.SaveChangesAsync();

        var stale = await h.FileAsync("task", "left in the old review column", h.Review);
        await h.SetPullRequestAsync(stale, "https://example.com/o/r/pull/1");
        var staleResult = await h.Work.MergedWork(
            Key(stale), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        Assert.Equal(
            "\"review\" is not the review column and does not merge the pull request - " +
            "a merge only advances a ticket waiting there",
            Assert.IsType<ConflictObjectResult>(staleResult.Result).Value);

        var current = await h.FileAsync("task", "in the newly inserted column", inserted.Id);
        await h.SetPullRequestAsync(current, "https://example.com/o/r/pull/2");
        var moved = Value(await h.Work.MergedWork(
            Key(current), new PullRequestMergedRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default));

        Assert.Equal(h.Done, moved.StatusId);
    }

    [Fact]
    public async Task MergedWork_WithAnApprovedColumnInsertedBetweenReviewAndDone_LeftInReview_AdvancesPastItToDone()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var moved = Value(await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        Assert.Equal(h.Done, moved.StatusId);
    }

    [Fact]
    public async Task MergedWork_FromTheApprovedColumnItself_AdvancesToDone()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("task", "waiting for a merge", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var moved = Value(await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        Assert.Equal(h.Done, moved.StatusId);
    }

    [Fact]
    public async Task MergedWork_FromTheApprovedColumnWithNoColumnAfterIt_Refuses()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("task", "waiting for a merge", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        h.Db.Statuses.Remove(await h.Db.Statuses.SingleAsync(s => s.Id == h.Done));
        await h.Db.SaveChangesAsync();

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "there is no column after \"approved\", so there is nowhere for this to go",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    // ---- Why the train is not acting on a merge-column row (AR-80) ----

    private const string TrainPr = "https://example.com/o/r/pull/1";

    private static async Task<EfHatchIssue> MergingRowAsync(Harness h)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await h.FileAsync("task", "waiting for a merge", approved.Id);
        await h.SetPullRequestAsync(issue, TrainPr);
        return issue;
    }

    [Fact]
    public async Task Queue_ATrainNote_SaysARunnerWithNoCheckoutHoldsNoneOfTheRepository()
    {
        var h = await NewAsync();
        await MergingRowAsync(h);

        var entry = Only(await h.Work.GetQueue(0, null, remote: ["https://example.com/other.git"], standing: false, ct: default));

        Assert.Equal(
            "this runner holds no checkout of its repository, so the merge train here does not read its pull request",
            entry.TrainNote);
    }

    [Fact]
    public async Task Queue_ATrainNote_SaysARunnerToldItDrivesNothingOnlyReportsAHandMadeMerge()
    {
        var h = await NewAsync();
        await MergingRowAsync(h);
        var key = await h.AddKeyAsync("told-nothing");
        await h.AddSessionAsync(key, "here:/one", remotes: "git@example.com:o/r.git", drivesTold: "");

        var entry = Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], runner: key.Name, ct: default));

        Assert.Equal("this runner does not drive AER's merge train, so it only reports a merge made by hand", entry.TrainNote);
    }

    [Fact]
    public async Task Queue_ATrainNote_JudgesDrivingByWhatTheHeartbeatToldNotByTheElection()
    {
        var h = await NewAsync();
        await MergingRowAsync(h);
        var key = await h.AddKeyAsync("told-it-drives");
        await h.AddSessionAsync(key, "here:/one", remotes: "git@example.com:o/r.git", drivesTold: "AER");

        var entry = Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], runner: key.Name, ct: default));

        Assert.Null(entry.TrainNote);
    }

    [Fact]
    public async Task Queue_ATrainNote_SaysTheMergedRoutesOwnRefusalSentence()
    {
        var h = await NewAsync();
        var issue = await MergingRowAsync(h);
        await h.ClaimAsync(issue, by: "Ada");

        // What the route itself says to the same write, so the two cannot drift.
        var refused = await h.Work.MergedWork(Key(issue), new PullRequestMergedRequest(TrainPr, "somewhere:/checkouts/one"), default);
        var sentence = Assert.IsType<string>(Assert.IsType<ConflictObjectResult>(refused.Result).Value);

        var entry = Only(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], ct: default));

        Assert.Equal($"the board would refuse its merge - {sentence}", entry.TrainNote);
    }

    [Fact]
    public async Task Queue_ATrainNote_IsNullOnARowOutsideTheMergesColumn_AndOnAMergeableOne()
    {
        var h = await NewAsync();
        var merging = await MergingRowAsync(h);
        var inReview = await h.FileAsync("story", "up for review", h.Review);
        await h.SetPullRequestAsync(inReview, "https://example.com/o/r/pull/2");

        var rows = Value(await h.Work.GetQueue(0, null, remote: ["git@example.com:o/r.git"], ct: default));

        Assert.Null(rows.Single(r => r.Issue.Key == Key(inReview)).TrainNote);
        Assert.Null(rows.Single(r => r.Issue.Key == Key(merging)).TrainNote);
    }

    [Fact]
    public async Task MergedWork_RefusesAnIssueNotInTheReviewColumn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "still being written", h.InProgress);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"in progress\" is not the review column and does not merge the pull request - " +
            "a merge only advances a ticket waiting there",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task MergedWork_RefusesWhenNoPullRequestIsRecorded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting, nothing recorded", h.Review);

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "no pull request is recorded on this issue, so there is nothing for a merge to confirm",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task MergedWork_RefusesWhenTheUrlDoesNotMatchTheRecordedOne()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a different merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"https://example.com/o/r/pull/2\" is not the pull request recorded on this issue",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task MergedWork_RefusesWhenThereIsNoColumnAfterReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "at the end of the board", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        h.Db.Statuses.Remove(await h.Db.Statuses.SingleAsync(s => s.Id == h.Done));
        await h.Db.SaveChangesAsync();

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "there is no column after \"review\", so there is nowhere for this to go",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task MergedWork_RefusesAClaimedIssue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "being worked right now", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.ClaimAsync(issue);

        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
    }

    /// <summary>
    /// Every runner reports every merge it sees, and a refusal the row and the
    /// columns answer alone must not pay for the claim lineage, which reads the
    /// whole board.
    /// </summary>
    [Fact]
    public async Task MergedWork_ARefusalTheRowAnswers_BuildsNoTree()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a different merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        using var scope = ScanTally.Begin("POST /api/work/{key}/merged");
        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(0, scope.Tally.TreeBuilds);
    }

    /// <summary>The claim is still asked, last, once the row's own guards pass.</summary>
    [Fact]
    public async Task MergedWork_AClaimedIssue_IsStillRefusedOnTheLineage()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "being worked right now", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.ClaimAsync(issue);

        using var scope = ScanTally.Begin("POST /api/work/{key}/merged");
        var result = await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.True(scope.Tally.TreeBuilds > 0, "the claim lineage was never read");
    }

    /// <summary>
    /// A merge lands a gap below the bottom of the terminal column, whatever
    /// else that column holds, and reading where the bottom is tracks none of
    /// the cards already there.
    /// </summary>
    [Fact]
    public async Task MergedWork_LandsAtTheBottomOfDone_WithoutTrackingWhatIsAlreadyThere()
    {
        var h = await NewAsync();
        var closed = new List<EfHatchIssue>();
        for (var i = 0; i < 3; i++) closed.Add(await h.FileAsync("task", $"closed long ago {i}", h.Done));
        var issue = await h.FileAsync("task", "waiting on its merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        var bottom = await h.Db.Issues.AsNoTracking().Where(i => i.StatusId == h.Done).MaxAsync(i => i.Rank);
        h.Db.ChangeTracker.Clear();

        Value(await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        var tracked = h.Db.ChangeTracker.Entries<EfHatchIssue>().Select(e => e.Entity.Id).ToHashSet();
        Assert.DoesNotContain(closed, c => tracked.Contains(c.Id));
        var landed = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, landed.StatusId);
        Assert.Equal(bottom + RankService.Gap, landed.Rank);
    }

    [Fact]
    public async Task MergedWork_Is404ForAKeyThatDoesNotParse()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.MergedWork(
            "nonsense", new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    [Fact]
    public async Task MergedWork_Is404ForAKeyThatDoesNotExist()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.MergedWork(
            "AER-404", new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    // ---- Pushback: a runner reporting the merge column judged this a pushback ----

    [Fact]
    public async Task PushbackWork_ForAConflictedBranch_MovesToReviewRankedAtItsBottomWithACommentAndAnEvent()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var already = await h.FileAsync("task", "already up for review", h.Review, rank: 1024);
        var issue = await h.FileAsync("task", "its branch conflicts", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);

        var moved = Value(await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Review, moved.StatusId);
        Assert.Equal(h.Review, row.StatusId);
        Assert.True(row.Rank > already.Rank);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("approved", payload.GetProperty("from").GetString());
        Assert.Equal("review", payload.GetProperty("to").GetString());
        Assert.True(payload.GetProperty("pushback").GetBoolean());
        AssertColumns(e, approved.Id, h.Review);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Its branch conflicts with the trunk - back to review to fix it.",
            comment.Body);
    }

    [Fact]
    public async Task PushbackWork_LeavesClosedAtNull_BecauseTheMergeColumnIsNeverTerminal()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its branch conflicts", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);

        await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Review, row.StatusId);
        Assert.Null(row.ClosedAt);
    }

    [Fact]
    public async Task PushbackWork_ForAFailedBuild_MovesToReviewRankedAtItsBottomWithACommentAndAnEvent()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var already = await h.FileAsync("task", "already up for review", h.Review, rank: 1024);
        var issue = await h.FileAsync("task", "its build failed", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Failed);

        var moved = Value(await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Review, moved.StatusId);
        Assert.Equal(h.Review, row.StatusId);
        Assert.True(row.Rank > already.Rank);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("approved", payload.GetProperty("from").GetString());
        Assert.Equal("review", payload.GetProperty("to").GetString());
        Assert.True(payload.GetProperty("pushback").GetBoolean());
        AssertColumns(e, approved.Id, h.Review);

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal(
            "Its build on bbbbbbb failed - back to review to fix it.",
            comment.Body);
    }

    [Fact]
    public async Task PushbackWork_RefusesAnIssueNotInAMergeColumn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "still being written", h.InProgress);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"in progress\" does not merge the pull request - a pushback only matters to the merge column",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenNoPullRequestIsRecorded()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "nothing recorded", approved.Id);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "no pull request is recorded on this issue, so there is nothing for a pushback to confirm",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenTheUrlDoesNotMatchTheRecordedOne()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "a different pull request", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"https://example.com/o/r/pull/2\" is not the pull request recorded on this issue",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenTheJudgeReadsHold()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "no branch named for it", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.None);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "no branch on origin is named for it",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_ARecordedBranchIsNamedWhenItIsNotOnOrigin()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "from outside", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = "https://example.com/o/r/pull/1", HeadBranch = "ar-77-something",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.None);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "its recorded branch `ar-77-something` is not on origin",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task Review_NoBranchIsFolded_NamingTheRecordedBranchWhereAContributionHasOne()
    {
        var h = await NewAsync();
        await h.ConflictPlaybookAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, rank: 1024);
        var ours = await h.FileAsync("story", "ours", h.Review, rank: 2048);
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, HeadBranch = "ar-77-something",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();
        await h.VerdictAsync(issue, MergeVerdicts.None);
        await h.VerdictAsync(ours, MergeVerdicts.None);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);

        Assert.Equal("its recorded branch `ar-77-something` is not on origin", rows[Key(issue)]);
        Assert.Equal("no branch on origin is named for it", rows[Key(ours)]);
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenTheJudgeReadsPending()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "waiting for a runner to check it", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "no runner has checked its branch against the trunk yet",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenTheJudgeReadsMerge()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready to merge", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "its branch holds main and its build passes",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesWhenTheJudgeReadsUpdate()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "merges cleanly but stale", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "bringing its branch current from main",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_RefusesAClaimedIssue()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its branch conflicts, but claimed", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);
        await h.ClaimAsync(issue);

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    /// <summary>
    /// A board with only the merge column, protected - <see cref="Columns.AwaitingReview"/>
    /// finds no terminal column at all, steps left over the one protected
    /// column it has, and runs off the front of the board. No merge check is
    /// needed: the destination is measured before the branch is judged.
    /// </summary>
    [Fact]
    public async Task PushbackWork_RefusesWhenTheBoardHasNoReviewColumn()
    {
        var h = await NewAsync();
        foreach (var id in new[] { h.Inbox, h.Todo, h.InProgress, h.Review, h.Done })
            (await h.Db.Statuses.SingleAsync(s => s.Id == id)).IsDeferred = true;
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "nowhere to go back to", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "there is no review column on this board, so there is nowhere for this to go back to",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    /// <summary>
    /// The same empty board, but the merge column itself is not protected -
    /// <see cref="Columns.AwaitingReview"/>'s walk never steps off it, so it
    /// names the merge column as the review column, and there is nowhere
    /// left to send the issue back to.
    /// </summary>
    [Fact]
    public async Task PushbackWork_RefusesWhenTheReviewColumnIsTheMergeColumnItself()
    {
        var h = await NewAsync();
        foreach (var id in new[] { h.Inbox, h.Todo, h.InProgress, h.Review, h.Done })
            (await h.Db.Statuses.SingleAsync(s => s.Id == id)).IsDeferred = true;
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = false, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "nowhere to go back to", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"approved\" is the merge column and the review column at once, so there is nowhere to send this back to",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id)).Events);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task PushbackWork_Is404ForAKeyThatDoesNotParse()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.PushbackWork(
            "nonsense", new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    [Fact]
    public async Task PushbackWork_Is404ForAKeyThatDoesNotExist()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.PushbackWork(
            "AER-404", new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    // ---- Emptied: a runner reporting that the pull request changes no files ----

    private const string EmptyPr = "https://example.com/o/r/pull/1868";
    private const string EmptyRemote = "https://example.com/o/r";
    private const string SecondRemote = "https://example.com/o/second";
    private const string EmptyReason =
        "pull request #1868 changes no files: everything on aer-1-thing is already in main";

    private static readonly string EmptyHead = new('b', 40);

    /// <summary>
    /// A <c>none</c> check on one remote. <see cref="Harness.VerdictAsync"/>
    /// names no branch for <c>none</c>, so the branch a runner read is set on
    /// the row here.
    /// </summary>
    private static async Task NoneCheckAsync(
        Harness h, EfHatchIssue issue, string remote = EmptyRemote, string? branch = "aer-1-thing")
    {
        await h.VerdictAsync(issue, MergeVerdicts.None, remote);
        var (canonical, _) = RemoteIdentity.Canonical(remote);
        var row = await h.Db.MergeChecks.SingleAsync(m => m.IssueId == issue.Id && m.Canonical == canonical);
        row.Branch = branch;
        row.BranchSha = branch is null ? null : EmptyHead;
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A ticket with an empty pull request and everything the board needs to agree: one bound repository, checked.</summary>
    private static async Task<EfHatchIssue> EmptyRowAsync(
        Harness h, int? statusId = null, string type = "task", long? parentId = null)
    {
        await h.BindRepositoryAsync(EmptyRemote);
        var issue = await h.FileAsync(type, "its pull request changes nothing", statusId ?? h.Review, parentId: parentId);
        await h.SetPullRequestAsync(issue, EmptyPr);
        await NoneCheckAsync(h, issue);
        return issue;
    }

    private static Task<ActionResult<IssueDto>> EmptiedAsync(
        Harness h, EfHatchIssue issue, string url = EmptyPr, string? headSha = null) =>
        h.Work.EmptiedWork(
            Key(issue), new PullRequestEmptiedRequest(url, headSha ?? EmptyHead, "somewhere:/checkouts/one"), default);

    private static async Task<string> AssertEmptiedRefusedAsync(
        Harness h, EfHatchIssue issue, string url = EmptyPr, string? headSha = null)
    {
        var before = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        var events = await h.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id);
        var comments = await h.Db.Comments.CountAsync(c => c.IssueId == issue.Id);

        var result = await EmptiedAsync(h, issue, url, headSha);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        var row = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Null(row.NoCode);
        Assert.Null(row.NoCodeAt);
        Assert.Equal(before.StatusId, row.StatusId);
        Assert.Equal(before.UpdatedAt, row.UpdatedAt);
        Assert.Equal(events, await h.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id));
        Assert.Equal(comments, await h.Db.Comments.CountAsync(c => c.IssueId == issue.Id));
        return Assert.IsType<string>(conflict.Value);
    }

    [Fact]
    public async Task EmptiedWork_FromReview_DeclaresNoCodeAndKeepsThePullRequest()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var answer = Value(await EmptiedAsync(h, issue));

        Assert.Equal(EmptyReason, answer.NoCode);
        Assert.Equal(EmptyPr, answer.PullRequestUrl);
        Assert.Equal(h.Review, answer.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal(EmptyReason, row.NoCode);
        Assert.Equal(h.Time.GetUtcNow(), row.NoCodeAt);
        Assert.Equal(h.Time.GetUtcNow(), row.UpdatedAt);
        Assert.Equal(EmptyPr, row.PullRequestUrl);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.NoCodeChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("from").ValueKind);
        Assert.Equal(EmptyReason, payload.GetProperty("to").GetString());
        Assert.Equal(EmptyPr, payload.GetProperty("pullRequest").GetString());

        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task EmptiedWork_FromTheMergeColumn_GoesBackToReviewAndIsDeclaredThere()
    {
        var h = await NewAsync();
        var approved = await AddMergeColumnAsync(h);
        var already = await h.FileAsync("task", "already up for review", h.Review, rank: 1024);
        var issue = await EmptyRowAsync(h, approved);
        await RecuseAndOmitAsync(h, issue);

        var answer = Value(await EmptiedAsync(h, issue));

        Assert.Equal(h.Review, answer.StatusId);
        Assert.Equal(EmptyReason, answer.NoCode);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Review, row.StatusId);
        Assert.True(row.Rank > already.Rank);
        Assert.Null(row.ClosedAt);

        var moved = Assert.Single(row.Events, e => e.Kind == EfHatchIssueEvent.StatusChanged);
        var payload = JsonDocument.Parse(moved.Payload!).RootElement;
        Assert.True(payload.GetProperty("emptied").GetBoolean());
        Assert.False(payload.TryGetProperty("pushback", out _));
        AssertColumns(moved, approved, h.Review);
        Assert.Single(row.Events, e => e.Kind == EfHatchIssueEvent.NoCodeChanged);

        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        await AssertRecusalEndedAsync(h, issue, h.Review);
    }

    [Fact]
    public async Task EmptiedWork_ASecondCall_AnswersAndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        Value(await EmptiedAsync(h, issue));
        var first = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        h.Time.Advance(TimeSpan.FromMinutes(5));

        var answer = Value(await EmptiedAsync(h, issue));

        Assert.Equal(EmptyReason, answer.NoCode);
        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal(first.NoCodeAt, row.NoCodeAt);
        Assert.Equal(first.UpdatedAt, row.UpdatedAt);
        Assert.Single(row.Events);
    }

    [Fact]
    public async Task EmptiedWork_AClosedPullRequest_IsSaidToBeClosed()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);

        var answer = Value(await h.Work.EmptiedWork(
            Key(issue), new PullRequestEmptiedRequest(EmptyPr, EmptyHead, "somewhere:/checkouts/one", Closed: true), default));

        Assert.Equal("pull request #1868 was closed unmerged: everything on aer-1-thing is already in main", answer.NoCode);
        Assert.Equal(EmptyPr, answer.PullRequestUrl);
    }

    [Fact]
    public async Task EmptiedWork_GetReviewSaysWhetherTheTicketIsDeclared()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        async Task<bool?> SaidAsync() =>
            Value(await h.Work.GetReview([EmptyRemote], null, default)).Single(r => r.Key == Key(issue)).NoCodeDeclared;

        Assert.False(await SaidAsync());
        Value(await EmptiedAsync(h, issue));
        Assert.True(await SaidAsync());
    }

    /// <summary>A second bound repository the issue never touched: its check reads none and names no branch.</summary>
    [Fact]
    public async Task EmptiedWork_ASecondRepositoryWithNoBranch_Passes()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.BindRepositoryAsync(SecondRemote);
        await NoneCheckAsync(h, issue, SecondRemote, branch: null);

        Assert.Equal(EmptyReason, Value(await EmptiedAsync(h, issue)).NoCode);
    }

    [Fact]
    public async Task EmptiedWork_ACheckOnARepositoryNoLongerBound_IsNotCounted()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted, SecondRemote);

        Assert.Equal(EmptyReason, Value(await EmptiedAsync(h, issue)).NoCode);
    }

    [Fact]
    public async Task EmptiedWork_TrimsTheUrlAndTheSha()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);

        Assert.Equal(EmptyReason, Value(await EmptiedAsync(h, issue, $" {EmptyPr} ", $" {EmptyHead} ")).NoCode);
    }

    [Fact]
    public async Task EmptiedWork_ALongBranchIsCutSoTheReasonFits()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(EmptyRemote);
        var issue = await h.FileAsync("task", "a long branch", h.Review);
        await h.SetPullRequestAsync(issue, EmptyPr);
        await NoneCheckAsync(h, issue, branch: "aer-1-" + new string('x', 190));

        var reason = Value(await EmptiedAsync(h, issue)).NoCode!;

        Assert.Equal(NoCodeRequest.MaxLength, reason.Length);
        Assert.StartsWith("pull request #1868 changes no files: everything on aer-1-x", reason, StringComparison.Ordinal);
        Assert.EndsWith("x\u2026 is already in main", reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptiedWork_AUrlEndingInNoNumber_SaysThePullRequest()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/latest");

        var answer = Value(await EmptiedAsync(h, issue, "https://example.com/o/r/pull/latest"));

        Assert.Equal("the pull request changes no files: everything on aer-1-thing is already in main", answer.NoCode);
    }

    [Fact]
    public async Task EmptiedWork_RefusesAColumnThatIsNeitherReviewNorMerge()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h, h.InProgress);

        Assert.Equal(
            "\"in progress\" is neither the review column nor the merge column - an empty pull request only matters there",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesWhenTheBoardHasNoReviewColumn()
    {
        var h = await NewAsync();
        foreach (var id in new[] { h.Inbox, h.Todo, h.InProgress, h.Review, h.Done })
            (await h.Db.Statuses.SingleAsync(s => s.Id == id)).IsDeferred = true;
        var issue = await EmptyRowAsync(h, await AddMergeColumnAsync(h));

        Assert.Equal(
            "there is no review column on this board, so there is nowhere for this to finish",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesAProjectThatLandsOnTheTrunk()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.SetLandingAsync(Landings.Trunk);

        Assert.Equal(
            "this project lands on the trunk, so there is no pull request to read as empty",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesWhenNoPullRequestIsRecorded()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "nothing recorded", h.Review);

        Assert.Equal(
            "no pull request is recorded on this issue, so there is nothing to read as empty",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesAUrlThatIsNotTheRecordedOne()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);

        Assert.Equal(
            "\"https://example.com/o/r/pull/2\" is not the pull request recorded on this issue",
            await AssertEmptiedRefusedAsync(h, issue, "https://example.com/o/r/pull/2"));
    }

    [Theory]
    [InlineData(EmptyPr)]
    [InlineData("https://EXAMPLE.com/o/r/pull/1868/")]
    public async Task EmptiedWork_RefusesAContributionsOwnPullRequest(string contributed)
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = issue.Id, PullRequestUrl = contributed, HeadBranch = "ar-77-something",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal(
            "this pull request came in as a contribution, so a person decides what an empty one means",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesWhenABoundRepositoryIsUnchecked()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.BindRepositoryAsync(SecondRemote);
        var (canonical, _) = RemoteIdentity.Canonical(SecondRemote);

        Assert.Equal(
            $"no runner has checked {canonical} for this issue's branch yet",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Theory]
    [InlineData(MergeVerdicts.Clean)]
    [InlineData(MergeVerdicts.Conflicted)]
    [InlineData(MergeVerdicts.Ambiguous)]
    public async Task EmptiedWork_RefusesWhenACountedCheckIsNotNone(string verdict)
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.BindRepositoryAsync(SecondRemote);
        await h.VerdictAsync(issue, verdict, SecondRemote);
        var (canonical, _) = RemoteIdentity.Canonical(SecondRemote);

        Assert.Equal(
            $"the merge check on {canonical} reads {verdict}, so the branch is not already in the trunk",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesWhenNoCheckNamesABranch()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync(EmptyRemote);
        var issue = await h.FileAsync("task", "never pushed", h.Review);
        await h.SetPullRequestAsync(issue, EmptyPr);
        await NoneCheckAsync(h, issue, branch: null);

        Assert.Equal(
            "no merge check names a branch, so there is nothing to show the work is already in the trunk",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesWhenTwoChecksNameABranch()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.BindRepositoryAsync(SecondRemote);
        await NoneCheckAsync(h, issue, SecondRemote);

        Assert.Equal(
            "2 repositories have a branch for this issue, and one of them may hold code that merged elsewhere",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesAHeadTheMergeCheckDidNotRead()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        var other = new string('c', 40);

        Assert.Equal(
            $"\"{other}\" is not where the merge check read aer-1-thing - read it again",
            await AssertEmptiedRefusedAsync(h, issue, headSha: other));
    }

    [Fact]
    public async Task EmptiedWork_RefusesOpenChildren_AndAllowsDoneOnes()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h, type: "story");
        var child = await h.FileAsync("task", "still open", h.Todo, parentId: issue.Id);

        Assert.Equal(
            "this issue has children that are not done, so it has not finished",
            await AssertEmptiedRefusedAsync(h, issue));

        child.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        Assert.Equal(EmptyReason, Value(await EmptiedAsync(h, issue)).NoCode);
    }

    [Fact]
    public async Task EmptiedWork_RefusesAClaimedIssue()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.ClaimAsync(issue);

        await AssertEmptiedRefusedAsync(h, issue);
    }

    [Fact]
    public async Task EmptiedWork_RefusesAHeldIssue()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.HoldAsync(issue);

        Assert.StartsWith("held - ", await AssertEmptiedRefusedAsync(h, issue), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptiedWork_RefusesAStalledIssue()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.StallAsync(issue, h.Time.GetUtcNow());

        Assert.StartsWith("stalled ", await AssertEmptiedRefusedAsync(h, issue), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptiedWork_RefusesAPausedProject()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused);

        Assert.Equal(
            "project AER is paused - a person set it aside",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesAPausedIssue()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.PauseAsync(issue);

        Assert.Equal("this issue is paused - a person set it aside", await AssertEmptiedRefusedAsync(h, issue));
    }

    [Fact]
    public async Task EmptiedWork_RefusesHumanWork()
    {
        var h = await NewAsync();
        var issue = await EmptyRowAsync(h);
        await h.HumanWorkAsync(issue, true);

        Assert.Equal(
            "this issue is human work, so a person says when it is finished",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptiedWork_RefusesAnOpenQuestion_OwnOrInherited(bool onTheParent)
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("story", "the parent", h.InProgress);
        var issue = await EmptyRowAsync(h, parentId: parent.Id);
        await h.AskAsync(onTheParent ? parent : issue, "which way?");

        Assert.Equal(
            "a question on this issue or above it is still open",
            await AssertEmptiedRefusedAsync(h, issue));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("AER-404")]
    public async Task EmptiedWork_Is404ForAnUnknownKey(string key)
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.EmptiedWork(
            key, new PullRequestEmptiedRequest(EmptyPr, EmptyHead, "somewhere:/checkouts/one"), default)).Result);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task HopWork_OnAnEmptiedRow_ClosesIt_PreApprovedOrUnderNoCodeCloses(bool preApproved, bool noCodeCloses)
    {
        var h = await NewAsync();
        await h.SetNoCodeClosesAsync(noCodeCloses);
        var issue = await EmptyRowAsync(h);
        if (preApproved) await h.PreApprovedAsync(issue);
        Value(await EmptiedAsync(h, issue));

        var entry = Only(await h.Work.GetQueue(0, null, default));
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Close, entry.HopKind);

        Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        var row = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        Assert.Equal(EmptyPr, row.PullRequestUrl);
        Assert.Equal(EmptyReason, row.NoCode);
    }

    /// <summary>
    /// Neither pre-approved nor under NoCodeCloses, in a project where a
    /// passing check approves the merge: a person's, with no hop and no check
    /// session for the pull request still recorded.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptiedRow_NeitherPreApprovedNorUnderNoCodeCloses_WaitsForAPerson(bool checkApprovesMerge)
    {
        var h = await NewAsync();
        await ReviewCheckAsync(h);
        await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync(checkApprovesMerge);
        var issue = await EmptyRowAsync(h);
        Value(await EmptiedAsync(h, issue));

        var entry = Only(await h.Work.GetQueue(0, null, default));

        Assert.False(entry.Hop);
        Assert.Equal(NoCode.Sentence, entry.Blocked);
    }

    // ---- Landed: carrying a trunk-landing issue judged "land" from review to the terminal column ----

    private static async Task AssertLandedRefusedAsync(Harness h, EfHatchIssue issue, string? sentence = null)
    {
        var result = await h.Work.LandedWork(Key(issue), default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        if (sentence is not null) Assert.Equal(sentence, conflict.Value);
        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Empty(row.Events);
        Assert.Equal(h.Review, row.StatusId);
        Assert.Empty(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
    }

    [Fact]
    public async Task LandedWork_CarriesALandedGreenIssueToTheTerminalColumn()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var already = await h.FileAsync("story", "already shipped", h.Done, rank: 1024);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var moved = Value(await h.Work.LandedWork(Key(issue), default));
        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Done, moved.StatusId);
        Assert.Equal(h.Done, row.StatusId);
        Assert.True(row.Rank > already.Rank);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.True(System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement.GetProperty("landed").GetBoolean());

        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal("Landed on main at ccccccc; the trunk's build passes.", comment.Body);
    }

    [Fact]
    public async Task LandedWork_StampsClosedAt()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        await h.Work.LandedWork(Key(issue), default);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(h.Done, row.StatusId);
        Assert.Equal(Now, row.ClosedAt);
    }

    [Fact]
    public async Task LandedWork_LandsAnUncheckedBuildPastTheWindowWhenNoChecksAreRequired()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk, checksRequired: false);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.None);
        h.Time.Advance(MergeWork.SettleWindow + TimeSpan.FromMinutes(1));

        var moved = Value(await h.Work.LandedWork(Key(issue), default));

        Assert.Equal(h.Done, moved.StatusId);
        var comment = Assert.Single(await h.Db.Comments.Where(c => c.IssueId == issue.Id).ToListAsync());
        Assert.Equal("Landed on main at ccccccc; this project requires no checks.", comment.Body);
    }

    [Fact]
    public async Task LandedWork_RefusesWithTheJudgesSentenceWhenNothingIsLanded()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);

        await AssertLandedRefusedAsync(h, issue, "no landing is recorded for it yet");
    }

    [Fact]
    public async Task LandedWork_RefusesWithTheJudgesSentenceWhenTheLandingIsNotContained()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed);

        await AssertLandedRefusedAsync(h, issue, "no runner has seen ccccccc on main yet");
    }

    [Fact]
    public async Task LandedWork_RefusesWithTheJudgesSentenceWhileTheBuildIsPending()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Pending);

        await AssertLandedRefusedAsync(h, issue, "main's build on ccccccc is still running");
    }

    [Fact]
    public async Task LandedWork_RefusesWithTheJudgesSentenceWhenTheBuildFailed()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Failed);

        await AssertLandedRefusedAsync(h, issue, "main's build on ccccccc failed after it landed");
    }

    [Fact]
    public async Task LandedWork_RefusesAnUncheckedBuildInsideTheWindow()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk, checksRequired: false);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.None);

        await AssertLandedRefusedAsync(h, issue, "no checks have run on main at ccccccc yet");
    }

    [Fact]
    public async Task LandedWork_RefusesAnUncheckedBuildPastTheWindowWhenChecksAreRequired()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk, checksRequired: true);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.None);
        h.Time.Advance(MergeWork.SettleWindow + TimeSpan.FromMinutes(1));

        await AssertLandedRefusedAsync(h, issue, "it is on main at ccccccc and no checks ran there");
    }

    [Fact]
    public async Task LandedWork_RefusesAnIssueNotInTheReviewColumn()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.InProgress);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        var result = await h.Work.LandedWork(Key(issue), default);

        Assert.Equal(
            $"\"{(await h.Db.Statuses.SingleAsync(s => s.Id == h.InProgress)).Name}\" is not the review column - a landing only advances a ticket waiting there",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Empty(row.Events);
        Assert.Equal(h.InProgress, row.StatusId);
    }

    [Fact]
    public async Task LandedWork_RefusesAProjectThatLandsByPullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "by pull request", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        await AssertLandedRefusedAsync(h, issue, "this project lands by pull request, so there is no landing to confirm");
    }

    [Fact]
    public async Task LandedWork_RefusesATrunkIssueWithAPullRequestRecorded()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "has a pr", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        await AssertLandedRefusedAsync(
            h, issue, "a pull request is recorded on this issue, so it lands by merge and not by landing");
    }

    [Fact]
    public async Task LandedWork_RefusesAClaimedIssue()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);
        await h.ClaimAsync(issue);

        await AssertLandedRefusedAsync(h, issue);
    }

    [Fact]
    public async Task LandedWork_Is404ForAKeyThatDoesNotParse()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.LandedWork("nonsense", default)).Result);
    }

    [Fact]
    public async Task LandedWork_Is404ForAKeyThatDoesNotExist()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.LandedWork("AER-404", default)).Result);
    }

    // ---- The project's train act (HA-2948) ----

    [Fact]
    public async Task MergedWork_SayingItMadeTheMerge_RecordsTheAct()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one", MadeMerge: true), default);

        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("hatch-loop", project.TrainActBy);
        Assert.Equal(TrainActKinds.Merged, project.TrainActKind);
        Assert.Equal(issue.Id, project.TrainActIssueId);
        Assert.Equal(Now, project.TrainActAt);
    }

    [Fact]
    public async Task MergedWork_ReportingAMergeItDidNotMake_RecordsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Null(project.TrainActBy);
    }

    /// <summary>A loop built before HA-2948 sends only the two-argument constructor, which is this same request.</summary>
    [Fact]
    public async Task MergedWork_FromALoopThatPredatesTheField_RecordsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Null((await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId)).TrainActBy);
    }

    [Fact]
    public async Task MergedWork_NamesTheCallingKey_EvenWhenTheBodyNamesAnotherRunner()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        h.Caller.Key = new EfApiKey { Name = "the-actual-caller", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now };

        await h.Work.MergedWork(
            Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "a-different-runner", MadeMerge: true), default);

        Assert.Equal("the-actual-caller", (await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId)).TrainActBy);
    }

    [Fact]
    public async Task PushbackWork_RecordsTheAct()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its branch conflicts", approved.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issue, MergeVerdicts.Conflicted);

        await h.Work.PushbackWork(
            Key(issue), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("hatch-loop", project.TrainActBy);
        Assert.Equal(TrainActKinds.PushedBack, project.TrainActKind);
        Assert.Equal(issue.Id, project.TrainActIssueId);
    }

    [Fact]
    public async Task LandedWork_RecordsTheAct()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);

        await h.Work.LandedWork(Key(issue), default);

        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("hatch-loop", project.TrainActBy);
        Assert.Equal(TrainActKinds.Landed, project.TrainActKind);
        Assert.Equal(issue.Id, project.TrainActIssueId);
    }

    [Fact]
    public async Task TrainAct_TwoRunnersOneElected_TheOtherActingTwiceKeepsItsFirstActsTime_AndTheElectedOneClearsIt()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var elected = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(elected, "here:/elected", remotes: "git@example.com:o/r.git", at: h.Time.GetUtcNow());

        // Ten seconds older, so the tie-break (oldest FirstSeenAt) elects it -
        // and every advance below stays well inside the 90-second liveness
        // window, so neither session goes stale mid-test. AddSessionAsync's
        // own "at" defaults to this file's fixed Now constant, not the
        // harness's own clock, so it has to be given explicitly here or both
        // sessions tie and the tie-break falls to a random GUID's ordering.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        var other = await h.AddKeyAsync(RunnerName());
        await h.AddSessionAsync(other, "here:/other", remotes: "git@example.com:o/r.git", at: h.Time.GetUtcNow());

        var merges = await AddMergeColumnAsync(h);
        var issueOne = await h.FileAsync("task", "its branch conflicts", merges);
        await h.SetPullRequestAsync(issueOne, "https://example.com/o/r/pull/1");
        await h.VerdictAsync(issueOne, MergeVerdicts.Conflicted);
        h.Caller.Key = other;
        await h.Work.PushbackWork(Key(issueOne), new PullRequestPushbackRequest("https://example.com/o/r/pull/1", "somewhere:/one"), default);

        var afterFirst = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal(other.Name, afterFirst.TrainActBy);
        Assert.False(afterFirst.TrainActElected);
        var firstActAt = h.Time.GetUtcNow();
        Assert.Equal(firstActAt, afterFirst.TrainOffElectionSince);

        h.Time.Advance(TimeSpan.FromSeconds(20));
        var issueTwo = await h.FileAsync("task", "its branch conflicts too", merges);
        await h.SetPullRequestAsync(issueTwo, "https://example.com/o/r/pull/2");
        await h.VerdictAsync(issueTwo, MergeVerdicts.Conflicted);
        await h.Work.PushbackWork(Key(issueTwo), new PullRequestPushbackRequest("https://example.com/o/r/pull/2", "somewhere:/one"), default);

        var afterSecond = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.False(afterSecond.TrainActElected);
        Assert.Equal(firstActAt, afterSecond.TrainOffElectionSince);

        h.Time.Advance(TimeSpan.FromSeconds(20));
        var issueThree = await h.FileAsync("task", "its branch conflicts, elected", merges);
        await h.SetPullRequestAsync(issueThree, "https://example.com/o/r/pull/3");
        await h.VerdictAsync(issueThree, MergeVerdicts.Conflicted);
        h.Caller.Key = elected;
        await h.Work.PushbackWork(Key(issueThree), new PullRequestPushbackRequest("https://example.com/o/r/pull/3", "somewhere:/one"), default);

        var afterElected = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.True(afterElected.TrainActElected);
        Assert.Null(afterElected.TrainOffElectionSince);
    }

    [Fact]
    public async Task BroughtCurrent_RecordsTheAct()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its branch is behind", merges.Id);
        var runnersService = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());

        await new BroughtCurrentController(h.Db, h.Caller, h.Time, runnersService, h.Keys)
            .PutBroughtCurrent(Key(issue), new BroughtCurrentRequest("main", new string('a', 40), "host:/checkout"), default);

        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("hatch-loop", project.TrainActBy);
        Assert.Equal(TrainActKinds.BroughtCurrent, project.TrainActKind);
        Assert.Equal(issue.Id, project.TrainActIssueId);
    }

    // ---- Closed: a runner reporting that the recorded pull request closed without merging ----

    [Fact]
    public async Task ClosedWork_SetsPullRequestClosedAtAndWritesOneEventNamingTheCaller()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its pull request closed", merges.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = Value(await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(Now, row.PullRequestClosedAt);
        Assert.Equal(merges.Id, row.StatusId);
        Assert.Equal(merges.Id, result.StatusId);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.PullRequestClosed, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
    }

    [Fact]
    public async Task ClosedWork_CalledTwice_WritesTheEventOnceAndLeavesTheFirstTimeStanding()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "its pull request closed", merges.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);
        var firstReadAt = (await h.Db.Issues.FirstAsync(i => i.Id == issue.Id)).PullRequestClosedAt;

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(firstReadAt, row.PullRequestClosedAt);
        Assert.Single(row.Events);
    }

    [Fact]
    public async Task ClosedWork_RefusesAColumnThatDoesNotMergeThePullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "still being written", h.InProgress);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"in progress\" neither merges the pull request nor finishes the ticket - a closed pull request only matters to the merge column and the done columns",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task ClosedWork_RefusesWhenNoPullRequestIsRecorded()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "nothing recorded", merges.Id);

        var result = await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "no pull request is recorded on this issue, so there is nothing for a close to confirm",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task ClosedWork_RefusesWhenTheUrlDoesNotMatchTheRecordedOne()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "a different pull request closed", merges.Id);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");

        var result = await h.Work.ClosedWork(
            Key(issue), new PullRequestClosedRequest("https://example.com/o/r/pull/2", "somewhere:/checkouts/one"), default);

        Assert.Equal(
            "\"https://example.com/o/r/pull/2\" is not the pull request recorded on this issue",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task ClosedWork_Is404ForAKeyThatDoesNotParse()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.ClosedWork(
            "nonsense", new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    [Fact]
    public async Task ClosedWork_Is404ForAKeyThatDoesNotExist()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.ClosedWork(
            "AER-404", new PullRequestClosedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default)).Result);
    }

    // ---- Closed on a finished ticket, and the finished tickets' open pull requests ----

    private const string FinishedPr = "https://example.com/o/r/pull/1";

    /// <summary>A ticket in the done column, closed <paramref name="ago"/> before now, recording <paramref name="url"/>.</summary>
    private static async Task<EfHatchIssue> FinishedTicketAsync(
        Harness h, string title = "finished", string? url = FinishedPr, TimeSpan? ago = null, string? branch = null)
    {
        var issue = await h.FileAsync("task", title, h.Done);
        issue.ClosedAt = Now - (ago ?? TimeSpan.FromDays(1));
        issue.PullRequestUrl = url;
        issue.PullRequestHeadBranch = branch;
        await h.Db.SaveChangesAsync();
        return issue;
    }

    [Fact]
    public async Task ClosedWork_OnAFinishedTicket_StampsOnceAndLeavesItsColumn()
    {
        var h = await NewAsync();
        var issue = await FinishedTicketAsync(h);
        var request = new PullRequestClosedRequest(FinishedPr, "somewhere:/checkouts/one");

        var result = Value(await h.Work.ClosedWork(Key(issue), request, default));
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Work.ClosedWork(Key(issue), request, default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(Now, row.PullRequestClosedAt);
        Assert.Equal(h.Done, row.StatusId);
        Assert.Equal(h.Done, result.StatusId);
        Assert.Equal(EfHatchIssueEvent.PullRequestClosed, Assert.Single(row.Events).Kind);
    }

    [Fact]
    public async Task FinishedPullRequests_ListsAFinishedTicketsOpenPullRequestWithItsBranch()
    {
        var h = await NewAsync();
        var issue = await FinishedTicketAsync(h, branch: "topic");

        var row = Assert.Single(Value(await h.Work.GetFinishedPullRequests(null, true, default)));

        Assert.Equal((Key(issue), FinishedPr, "topic"), (row.Key, row.PullRequestUrl, row.Branch));
        Assert.Equal(Key(issue)[..Key(issue).IndexOf('-')], row.ProjectKey);
    }

    [Fact]
    public async Task FinishedPullRequests_AnswersNothingForACallerThatDeclaresNothing()
    {
        var h = await NewAsync();
        await FinishedTicketAsync(h);

        Assert.Empty(Value(await h.Work.GetFinishedPullRequests(null, null, default)));
    }

    [Fact]
    public async Task FinishedPullRequests_ListsNewestFirst()
    {
        var h = await NewAsync();
        var older = await FinishedTicketAsync(h, "older", "https://example.com/o/r/pull/1", TimeSpan.FromDays(10));
        var newer = await FinishedTicketAsync(h, "newer", "https://example.com/o/r/pull/2", TimeSpan.FromDays(2));

        var rows = Value(await h.Work.GetFinishedPullRequests(null, true, default));

        Assert.Equal([Key(newer), Key(older)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task FinishedPullRequests_OmitsWhatIsNotACandidate()
    {
        var h = await NewAsync();
        var kept = await FinishedTicketAsync(h, "kept", "https://example.com/o/r/pull/1");
        await FinishedTicketAsync(h, "too old", "https://example.com/o/r/pull/2", TimeSpan.FromDays(31));
        await FinishedTicketAsync(h, "no pull request", null);

        var marked = await FinishedTicketAsync(h, "already closed", "https://example.com/o/r/pull/3");
        marked.PullRequestClosedAt = Now;

        var contributed = await FinishedTicketAsync(h, "a contribution's own", "https://example.com/o/r/pull/4");
        h.Db.Contributions.Add(new EfHatchContribution
        {
            IssueId = contributed.Id, OriginInstance = "elsewhere", OriginKey = "EL-1", PullRequestUrl = "https://example.com/o/r/pull/4/",
            AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
        });

        await FinishedTicketAsync(h, "sharing with a ticket in review", "https://example.com/o/r/pull/5");
        var reviewing = await h.FileAsync("task", "still in review", h.Review);
        reviewing.PullRequestUrl = "https://example.com/o/r/pull/5";

        var unfinished = await h.FileAsync("task", "in progress", h.InProgress);
        unfinished.PullRequestUrl = "https://example.com/o/r/pull/6";
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Work.GetFinishedPullRequests(null, true, default));

        Assert.Equal([Key(kept)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task FinishedPullRequests_KeepsATicketWhoseUrlIsSharedOnlyWithAnotherFinishedOne()
    {
        var h = await NewAsync();
        await FinishedTicketAsync(h, "one", FinishedPr);
        await FinishedTicketAsync(h, "two", FinishedPr);

        Assert.Equal(2, Value(await h.Work.GetFinishedPullRequests(null, true, default)).Count);
    }

    [Fact]
    public async Task FinishedPullRequests_OmitsATrunkProject()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        await FinishedTicketAsync(h);

        Assert.Empty(Value(await h.Work.GetFinishedPullRequests(null, true, default)));
    }

    [Fact]
    public async Task FinishedPullRequests_OmitsAProjectWhoseCheckoutTheCallerLacks()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var issue = await FinishedTicketAsync(h);

        Assert.Empty(Value(await h.Work.GetFinishedPullRequests(["https://example.com/other/repo"], false, default)));

        var row = Assert.Single(Value(await h.Work.GetFinishedPullRequests(["https://example.com/o/r"], false, default)));
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("example.com/o/r", Assert.Single(row.Repositories).Canonical);
    }

    // ---- Verdict apply ----

    [Fact]
    public async Task VerdictWork_Pass_MovesTheIssueToReviewAndRecordsTheFindings()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        var moved = Value(await h.Work.VerdictWork(Key(issue), token, ct: default));
        var row = await h.Db.Issues.Include(i => i.Events).Include(i => i.Comments).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Review, moved.StatusId);
        Assert.Equal(h.Review, row.StatusId);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(CheckVerdicts.Pass, payload.GetProperty("verdict").GetString());
        Assert.Equal(playbookId, payload.GetProperty("playbookId").GetInt32());
        AssertColumns(e, h.Checking, h.Review);

        var comment = Assert.Single(row.Comments);
        Assert.Equal(EfHatchComment.Verdict, comment.Kind);
        Assert.Equal("looks right", comment.Body);

        var verdictRow = await h.Db.Verdicts.FirstAsync(v => v.IssueId == issue.Id);
        Assert.NotNull(verdictRow.AppliedAt);
    }

    /// <summary>A check on the review column, which <c>Columns.Approves</c> needs: <c>CheckingAsync</c>'s own playbook ends at Checking, so a second one runs Checking to Review.</summary>
    private async Task<int> ReviewCheckAsync(Harness h)
    {
        await h.CheckingAsync();
        var playbook = Playbook(h.Checking, h.Review, "", "sonnet", isCheck: true);
        h.Db.Playbooks.Add(playbook);
        await h.Db.SaveChangesAsync();
        return playbook.Id;
    }

    private async Task<EfHatchStatus> AddApprovedColumnAsync(Harness h)
    {
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        return approved;
    }

    [Fact]
    public async Task VerdictWork_Pass_SettingOnReviewWithPrAndMergeColumnNext_MovesToMergeColumn()
    {
        var h = await NewAsync();
        var playbookId = await ReviewCheckAsync(h);
        var approved = await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "being checked", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        var moved = Value(await h.Work.VerdictWork(Key(issue), token, ct: default));
        var row = await h.Db.Issues.Include(i => i.Events).Include(i => i.Comments).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(approved.Id, moved.StatusId);
        Assert.Equal(approved.Id, row.StatusId);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(CheckVerdicts.Pass, payload.GetProperty("verdict").GetString());
        Assert.Equal(playbookId, payload.GetProperty("playbookId").GetInt32());
        Assert.Equal("check", payload.GetProperty("approved").GetString());
        AssertColumns(e, h.Review, approved.Id);

        var comments = row.Comments.OrderBy(c => c.Id).ToList();
        Assert.Equal(2, comments.Count);
        Assert.NotEqual(EfHatchComment.Verdict, comments[0].Kind);
        Assert.Equal("Approved by checking → review's passing verdict.", comments[0].Body);
        Assert.Equal(EfHatchComment.Verdict, comments[1].Kind);
        Assert.Equal("looks right", comments[1].Body);
    }

    [Fact]
    public async Task VerdictWork_Pass_SettingOnNoPullRequest_FallsBackToTarget()
    {
        var h = await NewAsync();
        var playbookId = await ReviewCheckAsync(h);
        await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "being checked", h.Review);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        await h.Work.VerdictWork(Key(issue), token, ct: default);

        await AssertPassFellBackAsync(h, issue, h.Review);
    }

    [Fact]
    public async Task VerdictWork_Pass_SettingOff_FallsBackToTarget()
    {
        var h = await NewAsync();
        var playbookId = await ReviewCheckAsync(h);
        await AddApprovedColumnAsync(h);
        var issue = await h.FileAsync("task", "being checked", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        await h.Work.VerdictWork(Key(issue), token, ct: default);

        await AssertPassFellBackAsync(h, issue, h.Review);
    }

    [Fact]
    public async Task VerdictWork_Pass_FromNotReviewColumn_FallsBackToTarget()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        await AddApprovedColumnAsync(h);
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        await h.SetPullRequestAsync(issue, "https://example.com/pr/1");
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, findings: "looks right");

        await h.Work.VerdictWork(Key(issue), token, ct: default);

        await AssertPassFellBackAsync(h, issue, h.Checking);
    }

    /// <summary>The pass went where <c>Columns.Target</c> sends it - review, whether it came from review or from checking - with no approval written.</summary>
    private static async Task AssertPassFellBackAsync(Harness h, EfHatchIssue issue, int from)
    {
        var row = await h.Db.Issues.Include(i => i.Events).Include(i => i.Comments).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Review, row.StatusId);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(CheckVerdicts.Pass, payload.GetProperty("verdict").GetString());
        Assert.False(payload.TryGetProperty("approved", out _));
        AssertColumns(e, from, h.Review);

        var comment = Assert.Single(row.Comments);
        Assert.Equal(EfHatchComment.Verdict, comment.Kind);
        Assert.Equal("looks right", comment.Body);
    }

    [Fact]
    public async Task VerdictWork_FirstFail_ReturnsTheIssueToImplementation()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "the build broke");

        var moved = Value(await h.Work.VerdictWork(Key(issue), token, ct: default));
        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.InProgress, moved.StatusId);
        Assert.Equal(h.InProgress, row.StatusId);

        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        var payload = JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal(CheckVerdicts.Fail, payload.GetProperty("verdict").GetString());
        AssertColumns(e, h.Checking, h.InProgress);
    }

    [Fact]
    public async Task VerdictWork_SecondConsecutiveFail_HoldsTheIssueAndAsks()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked a second time", h.Checking);

        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail, playbookId },
            h.Time.GetUtcNow().AddMinutes(-10));

        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "still broken");

        var moved = Value(await h.Work.VerdictWork(Key(issue), token, ct: default));
        var row = await h.Db.Issues.Include(i => i.Events).Include(i => i.Comments).FirstAsync(i => i.Id == issue.Id);

        Assert.Equal(h.Checking, moved.StatusId);
        Assert.Equal(h.Checking, row.StatusId);

        Assert.Contains(row.Events, e => e.Kind == EfHatchIssueEvent.VerdictHeld);
        Assert.Contains(row.Events, e => e.Kind == EfHatchIssueEvent.Asked);

        var question = Assert.Single(row.Comments, c => c.Kind == EfHatchComment.Question);
        Assert.Contains("still broken", question.Body);

        var verdictComment = Assert.Single(row.Comments, c => c.Kind == EfHatchComment.Verdict);
        Assert.Equal("still broken", verdictComment.Body);

        var work = Value(await h.Work.GetWork(Key(issue), token, default));
        Assert.Contains("unanswered question", work.Blocked);
    }

    [Fact]
    public async Task VerdictWork_SecondConsecutiveFail_WithChatWired_QueuesAQuestionsRoomMessage()
    {
        var h = await NewAsync();
        var seed = new ChatOutboxSeed(h.Db, Now);
        var workspace = await seed.WorkspaceAsync("TACME", h.ProjectId);
        await seed.RoomAsync(workspace, "C1", questions: true);
        var outbox = new ChatOutbox(h.Db, h.Time);
        var links = new ChatLinks(Options.Create(new HatchOptions()));
        var work = new WorkController(
            h.Db, h.Actors, TestClaims.With(), h.Time, Options.Create(new HatchOptions()), new RankService(h.Db),
            h.Caller, new Runners(Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision()),
            h.Keys, h.Sessions, chatOutbox: outbox, links: links);

        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked a second time", h.Checking);

        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail, playbookId },
            h.Time.GetUtcNow().AddMinutes(-10));

        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "still broken");

        Value(await work.VerdictWork(Key(issue), token, ct: default));

        var row = await h.Db.ChatMessages.SingleAsync();
        var question = await h.Db.Comments.SingleAsync(c => c.IssueId == issue.Id && c.Kind == EfHatchComment.Question);
        Assert.Equal($"comment:{question.Id}", row.Subject);
        Assert.Contains("still broken", ChatMessageContent.Read(row.Content)!.Body);
    }

    [Fact]
    public async Task VerdictWork_AnAnsweredEventBetweenTwoFails_ResetsTheStreak()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked a third time", h.Checking);

        var now = h.Time.GetUtcNow();
        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail, playbookId },
            now.AddMinutes(-30));
        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail, playbookId },
            now.AddMinutes(-20));
        await h.LogEventAsync(issue, EfHatchIssueEvent.Answered, new { questionId = 1 }, now.AddMinutes(-10));

        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "a third try");

        var moved = Value(await h.Work.VerdictWork(Key(issue), token, ct: default));

        Assert.Equal(h.InProgress, moved.StatusId);
    }

    [Fact]
    public async Task VerdictWork_Is409WhenTheIssueHoldsNoLiveClaim()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "unclaimed", h.Checking);

        var result = await h.Work.VerdictWork(Key(issue), Guid.NewGuid(), ct: default);

        Assert.Equal(
            $"{Key(issue)} holds no live claim, so there is nothing for this token to match",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task VerdictWork_Is409WhenTheTokenDoesNotMatchTheLiveClaim()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "claimed by somebody else's token", h.Checking);
        await h.ClaimAsync(issue, playbookId: playbookId);

        var result = await h.Work.VerdictWork(Key(issue), Guid.NewGuid(), ct: default);

        Assert.Equal(
            $"{Key(issue)}'s live claim does not match this token",
            Assert.IsType<ConflictObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task VerdictWork_Is404WhenNoVerdictWasRecordedUnderThisClaim()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "claimed but checked nothing yet", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);

        var result = await h.Work.VerdictWork(Key(issue), token, ct: default);

        Assert.Equal("no verdict was recorded under this claim", Assert.IsType<NotFoundObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task VerdictWork_Is404WhenTheVerdictWasAlreadyApplied()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "already applied", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Pass, appliedAt: h.Time.GetUtcNow());

        var result = await h.Work.VerdictWork(Key(issue), token, ct: default);

        Assert.Equal("no verdict was recorded under this claim", Assert.IsType<NotFoundObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task VerdictWork_Is404ForAKeyThatDoesNotParse()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.VerdictWork("nonsense", Guid.NewGuid(), ct: default)).Result);
    }

    [Fact]
    public async Task VerdictWork_Is404ForAKeyThatDoesNotExist()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Work.VerdictWork("AER-404", Guid.NewGuid(), ct: default)).Result);
    }

    // ---- Last check findings ----

    [Fact]
    public async Task LastCheckFindings_WhenTheLastCheckFailed_IsThatChecksFindings()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "the build broke");
        await h.Work.VerdictWork(Key(issue), token, ct: default);
        issue.ClaimToken = null;
        await h.Db.SaveChangesAsync();

        Assert.Equal("the build broke", Value(await h.Work.GetWork(Key(issue), null, default)).LastCheckFindings);
        Assert.Equal("the build broke", Value(await h.Work.GetNextWork(0, null, null, default)).LastCheckFindings);
    }

    [Fact]
    public async Task LastCheckFindings_WhenTheMostRecentMoveWasAnOrdinaryAdvance_IsNull()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "advanced normally", h.InProgress);
        await h.SayAsync(issue, EfHatchComment.Verdict, "a stale finding from long ago");
        await h.LogEventAsync(issue, EfHatchIssueEvent.StatusChanged, new { from = "todo", to = "in progress" }, Now);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).LastCheckFindings);
    }

    [Fact]
    public async Task LastCheckFindings_WhenTheMostRecentCheckPassed_IsNull()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "passed its last check", h.InProgress);
        await h.SayAsync(issue, EfHatchComment.Verdict, "looked fine");
        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "review", verdict = CheckVerdicts.Pass }, Now);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).LastCheckFindings);
    }

    [Fact]
    public async Task LastCheckFindings_InAnyColumnOtherThanImplementation_IsNullRegardlessOfHistory()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "not in the implementation column", h.Review);
        await h.SayAsync(issue, EfHatchComment.Verdict, "a finding that does not count here");
        await h.LogEventAsync(
            issue, EfHatchIssueEvent.StatusChanged,
            new { from = "checking", to = "in progress", verdict = CheckVerdicts.Fail }, Now);

        Assert.Null(Value(await h.Work.GetWork(Key(issue), null, default)).LastCheckFindings);
    }

    [Fact]
    public async Task LastCheckFindings_SurvivesTheLoopsOwnClaimTakenAfterTheFail()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var firstToken = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, firstToken, CheckVerdicts.Fail, findings: "the build broke");
        await h.Work.VerdictWork(Key(issue), firstToken, ct: default);
        var token = await h.ClaimAsync(issue);
        await h.LogEventAsync(issue, EfHatchIssueEvent.ClaimTaken, new { from = "somewhere", to = "hatch" }, Now);

        Assert.Equal("the build broke", Value(await h.Work.GetWork(Key(issue), token, default)).LastCheckFindings);
    }

    [Fact]
    public async Task LastCheckFindings_SurvivesTheCheckSessionsOwnClaimReleased_TheShapeEveryReaderMeets()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "the build broke");
        await h.Work.VerdictWork(Key(issue), token, ct: default);
        await h.LogEventAsync(
            issue, EfHatchIssueEvent.ClaimReleased,
            new { from = "checking", to = "in progress", outcome = ClaimOutcomes.Worked }, Now);
        issue.ClaimToken = null;
        await h.Db.SaveChangesAsync();

        Assert.Equal("the build broke", Value(await h.Work.GetWork(Key(issue), null, default)).LastCheckFindings);
    }

    [Fact]
    public async Task FailStatusName_IsImplementationsNameOnEveryDispatch_CheckOrNot()
    {
        var h = await NewAsync();
        var playbookId = await h.CheckingAsync();
        var issue = await h.FileAsync("task", "being checked", h.Checking);
        var token = await h.ClaimAsync(issue, playbookId: playbookId);
        await h.RecordVerdictAsync(issue, playbookId, token, CheckVerdicts.Fail, findings: "the build broke");
        await h.Work.VerdictWork(Key(issue), token, ct: default);
        issue.ClaimToken = null;
        await h.Db.SaveChangesAsync();

        Assert.Equal("in progress", Value(await h.Work.GetWork(Key(issue), null, default)).FailStatusName);
        Assert.Equal("in progress", Value(await h.Work.GetNextWork(0, null, null, default)).FailStatusName);
    }

    [Fact]
    public async Task FailStatusName_IsSetRegardlessOfWhetherTheLastVerdictWasAFail()
    {
        var h = await NewAsync();
        await h.CheckingAsync();
        var issue = await h.FileAsync("task", "advanced normally", h.InProgress);

        Assert.Equal("in progress", Value(await h.Work.GetWork(Key(issue), null, default)).FailStatusName);
    }

    // ---- The review playbook ----

    [Fact]
    public async Task Playbooks_AcceptTheReviewColumnNamingItself()
    {
        var h = await NewAsync();

        var created = Assert.IsType<CreatedAtActionResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(h.Review, h.Review, [], "resolve it", "sonnet", "high"), default)).Result);

        var dto = Assert.IsType<PlaybookDto>(created.Value);
        Assert.Equal(dto.FromStatusId, dto.ToStatusId);
    }

    [Fact]
    public async Task Playbooks_StillRefuseAnyOtherColumnNamingItself_AndSayWhichMay()
    {
        var h = await NewAsync();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(h.Todo, h.Todo, [], "loop", "sonnet", "high"), default)).Result);

        Assert.Equal(
            "a playbook moves an issue between two columns - only the review column, \"review\", may name itself, and that row is the review playbook",
            refused.Value);
    }

    [Fact]
    public async Task Playbooks_RefuseAColumnThatDoesNotExistNamingItself()
    {
        var h = await NewAsync();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(9999, 9999, [], "loop", "sonnet", "high"), default)).Result);

        Assert.Equal("there is no column 9999", refused.Value);
    }

    [Fact]
    public async Task Playbooks_TheReviewColumnIsMeasuredAfterARename()
    {
        var h = await NewAsync();
        (await h.Db.Statuses.SingleAsync(s => s.Id == h.Review)).Name = "Waiting on Nathan";
        await h.Db.SaveChangesAsync();

        Assert.IsType<CreatedAtActionResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(h.Review, h.Review, [], "resolve it", "sonnet", "high"), default)).Result);
    }

    [Fact]
    public async Task Playbooks_APatchCannotPointAnOrdinaryRowAtItsOwnColumn()
    {
        var h = await NewAsync();
        var row = await h.Db.Playbooks.FirstAsync(p => p.FromStatusId == h.Todo);

        var refused = await h.Playbooks.PatchPlaybook(
            row.Id, new PlaybookPatchRequest(null, h.Todo, null, null, null, null), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
    }

    // ---- The shape axis ----

    [Fact]
    public async Task Playbooks_RefuseAShapeThatIsNotOneOfTheThree()
    {
        var h = await NewAsync();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(h.Todo, h.InProgress, [], "do it", "sonnet", "high", Shape: "orphan"), default))
            .Result);

        Assert.Equal("a shape is one of any, leaf, parent - not \"orphan\"", refused.Value);
    }

    [Fact]
    public async Task Playbooks_RefuseADuplicateTransitionTypesAndShape()
    {
        var h = await NewAsync();
        await h.Playbooks.CreatePlaybook(
            new PlaybookCreateRequest(h.Todo, h.InProgress, [], "do it", "sonnet", "high", Shape: "leaf"), default);

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Playbooks.CreatePlaybook(
                new PlaybookCreateRequest(h.Todo, h.InProgress, [], "do it again", "sonnet", "high", Shape: "leaf"), default))
            .Result);

        Assert.Equal("there is already a playbook for that transition, those types and that shape", refused.Value);
    }

    [Fact]
    public async Task Playbooks_ASecondRowForTheSameTransitionAndTypesButADifferentShape_IsNotADuplicate()
    {
        var h = await NewAsync();
        await h.Playbooks.CreatePlaybook(
            new PlaybookCreateRequest(h.Todo, h.InProgress, [], "leaf work", "sonnet", "high", Shape: "leaf"), default);

        var created = await h.Playbooks.CreatePlaybook(
            new PlaybookCreateRequest(h.Todo, h.InProgress, [], "parent work", "sonnet", "high", Shape: "parent"), default);

        Assert.IsType<CreatedAtActionResult>(created.Result);
    }

    // ---- The claim ----
    //
    // The sixth condition: an issue somebody is working right now is not one to
    // send a second agent at. The lease is written straight onto the row here -
    // the endpoints that take and release one are IssueClaimTests' business,
    // and these are about what the dispatcher does with the columns.

    [Fact]
    public async Task AnIssueUnderALiveClaim_IsFoldedPastWithTheSentence()
    {
        var h = await NewAsync();
        var held = await h.FileAsync("story", "somebody is on it", h.Todo, rank: 1024);
        var free = await h.FileAsync("story", "nobody is on it", h.Todo, rank: 2048);
        await h.ClaimAsync(held);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "hatch is working this from somewhere:/checkouts/one, last heard from just now",
            queue.Single(e => e.Issue.Key == Key(held)).Blocked);
        Assert.Equal(BlockedKinds.Working, queue.Single(e => e.Issue.Key == Key(held)).BlockedKind);

        // And the pass takes the next thing rather than stopping.
        Assert.Equal(Key(free), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AClaimFoldsBeforeAnythingElseCanBeSaidAboutTheIssue()
    {
        var h = await NewAsync();

        // A ticket with no playbook for its move *and* somebody three minutes
        // into it. "No playbook covers this" is a true sentence about the wrong
        // thing: the claim is the only fold that says work is happening now.
        var held = await h.FileAsync("story", "underway", h.Inbox);
        await h.ClaimAsync(held);

        Assert.Equal(
            "hatch is working this from somewhere:/checkouts/one, last heard from just now",
            Only(await h.Work.GetQueue(0, null, default)).Blocked);
    }

    [Fact]
    public async Task AClaimOlderThanTheTtl_FoldsNothing()
    {
        var h = await NewAsync();
        var abandoned = await h.FileAsync("story", "its runner died", h.Todo);
        await h.ClaimAsync(abandoned);

        // No job ran and nobody cleared anything. The clock moved, which is the
        // whole of the expiry rule - and this test fails the day somebody adds
        // a sweeper and makes the predicate decorative.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.Null(Only(await h.Work.GetQueue(0, null, default)).BlockedKind);
        Assert.Equal(Key(abandoned), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task AnIssueOneAlreadyHolds_IsNotFoldedOnThatAccount()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("story", "mine", h.Todo);
        var token = await h.ClaimAsync(mine);

        // Re-reading the dispatch for a ticket one already holds is not a
        // conflict - it is what a runner does after taking the lease.
        Assert.Equal(Key(mine), Value(await h.Work.GetNextWork(0, null, token, default)).Issue.Key);
        Assert.Null(Value(await h.Work.GetWork(Key(mine), token, default)).Blocked);
    }

    [Fact]
    public async Task SomebodyElsesToken_DoesNotUnfoldTheirClaim()
    {
        var h = await NewAsync();
        var theirs = await h.FileAsync("story", "theirs", h.Todo);
        await h.ClaimAsync(theirs);

        Assert.NotNull(Only(await h.Work.GetQueue(0, null, default)).Blocked);
        Assert.NotNull(Value(await h.Work.GetWork(Key(theirs), Guid.NewGuid(), default)).Blocked);
    }

    [Fact]
    public async Task ANamedDispatch_IsRefusedByAClaimToo()
    {
        var h = await NewAsync();
        var held = await h.FileAsync("story", "underway", h.Todo);
        await h.ClaimAsync(held);

        // A claim is a fact about the issue, not the loop's own housekeeping:
        // a person naming a ticket somebody is mid-increment on gets the same
        // sentence, and it is the same method that wrote it.
        var work = Value(await h.Work.GetWork(Key(held), null, default));

        Assert.Equal(
            "hatch is working this from somewhere:/checkouts/one, last heard from just now",
            work.Blocked);
    }

    [Fact]
    public async Task ALiveClaim_RidesTheDispatchesIssueAndItsChildren()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Todo);
        var child = await h.FileAsync("story", "beneath it", h.Todo, parentId: epic.Id);
        await h.ClaimAsync(child, by: "somebody", runner: "elsewhere:/checkouts/two");

        var work = Value(await h.Work.GetWork(Key(epic), null, default));

        // The card a dispatch hands its session says who is on the child, and
        // says it without the token: that is a capability, not a fact.
        var drawn = Assert.Single(work.Children).Claim;
        Assert.NotNull(drawn);
        Assert.Equal("somebody", drawn.ClaimedBy);
        Assert.Equal("elsewhere:/checkouts/two", drawn.Runner);
    }

    // ---- One runner per line of the tree ----
    //
    // A claim holds its line: nobody else is dispatched at an ancestor or a
    // descendant of an issue somebody is working. Siblings and cousins share no
    // line and stay parallel.

    private static string From() => "hatch is working";

    private const string Where = "from somewhere:/checkouts/one, last heard from just now";

    [Fact]
    public async Task AStorysClaim_FoldsItsTask_AndThePassTakesSomethingElse()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.Todo, rank: 2048, parentId: story.Id);
        var free = await h.FileAsync("story", "elsewhere", h.Todo, rank: 3072);
        await h.ClaimAsync(story);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            $"{From()} {Key(story)}, above this, {Where}",
            queue.Single(e => e.Issue.Key == Key(task)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(free)).Blocked);
        Assert.Equal(Key(free), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task ATasksClaim_FoldsItsStory_WithTheSentenceSayingBelow()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(task);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            $"{From()} {Key(task)}, below this, {Where}",
            queue.Single(e => e.Issue.Key == Key(story)).Blocked);
        Assert.Equal(BlockedKinds.Family, queue.Single(e => e.Issue.Key == Key(story)).BlockedKind);
    }

    [Fact]
    public async Task AClaim_ReachesAtAnyDepth_InBothDirections()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Todo, rank: 1024);
        var story = await h.FileAsync("story", "the story", h.Todo, rank: 1024, parentId: epic.Id);
        var task = await h.FileAsync("task", "the task", h.Todo, rank: 1024, parentId: story.Id);

        var epicClaim = await h.ClaimAsync(epic);
        var down = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));
        Assert.Equal($"{From()} {Key(epic)}, above this, {Where}", down.Blocked);

        // Let go of the epic and hold the task instead: the epic, two levels up,
        // is folded, and so is the story between.
        epic.ClaimToken = null;
        epic.ClaimHeartbeatAt = null;
        await h.Db.SaveChangesAsync();
        await h.ClaimAsync(task);

        var up = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal($"{From()} {Key(task)}, below this, {Where}", up.Single(e => e.Issue.Key == Key(epic)).Blocked);
        Assert.Equal($"{From()} {Key(task)}, below this, {Where}", up.Single(e => e.Issue.Key == Key(story)).Blocked);
        Assert.NotEqual(Guid.Empty, epicClaim);
    }

    [Fact]
    public async Task ASiblingsClaim_FoldsNothing()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress, rank: 1024);
        var one = await h.FileAsync("task", "one", h.Todo, rank: 1024, parentId: story.Id);
        var two = await h.FileAsync("task", "two", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(one);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Null(queue.Single(e => e.Issue.Key == Key(two)).Blocked);
        Assert.Equal(Key(two), Value(await h.Work.GetNextWork(0, null, null, default)).Issue.Key);
    }

    [Fact]
    public async Task ACousinsClaim_FoldsNeitherTheCousinNorItsParent()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic", h.Done, rank: 1024);
        var s1 = await h.FileAsync("epic", "s1", h.InProgress, rank: 1024, parentId: epic.Id);
        var t1 = await h.FileAsync("task", "t1", h.Todo, rank: 1024, parentId: s1.Id);
        var s2 = await h.FileAsync("epic", "s2", h.InProgress, rank: 2048, parentId: epic.Id);
        var t2 = await h.FileAsync("task", "t2", h.Todo, rank: 2048, parentId: s2.Id);
        await h.ClaimAsync(t1);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Null(queue.Single(e => e.Issue.Key == Key(s2)).Blocked);
        Assert.Null(queue.Single(e => e.Issue.Key == Key(t2)).Blocked);
        Assert.Contains("below this", queue.Single(e => e.Issue.Key == Key(s1)).Blocked);
    }

    [Fact]
    public async Task ARelativesClaimOlderThanTheTtl_FoldsNothing()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "its runner died", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.InProgress, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(story);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.All(queue, e => Assert.Null(e.Blocked));
        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Blocked);
    }

    [Fact]
    public async Task ANamedDispatch_IsRefusedByARelativesClaimToo()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "underway", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(story);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal($"{From()} {Key(story)}, above this, {Where}", work.Blocked);
    }

    [Fact]
    public async Task AnIssueWithItsOwnClaim_PrintsItsOwnSentenceRatherThanARelatives()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(story, by: "one", runner: "somewhere:/checkouts/one");
        await h.ClaimAsync(task, by: "two", runner: "elsewhere:/checkouts/two");

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(
            "two is working this from elsewhere:/checkouts/two, last heard from just now",
            queue.Single(e => e.Issue.Key == Key(task)).Blocked);
        Assert.Equal(
            "one is working this from somewhere:/checkouts/one, last heard from just now",
            queue.Single(e => e.Issue.Key == Key(story)).Blocked);
    }

    [Fact]
    public async Task AClaimRead_WithItsOwnToken_FoldsNeitherTheStoryNorItsTask()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("epic", "the story", h.InProgress, rank: 1024);
        var task = await h.FileAsync("task", "beneath it", h.Todo, rank: 2048, parentId: story.Id);
        var token = await h.ClaimAsync(story);

        // A session holding the story must still be able to read its own tasks.
        Assert.Null(Value(await h.Work.GetWork(Key(story), token, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(task), token, default)).Blocked);
        Assert.Equal(Key(story), Value(await h.Work.GetNextWork(0, null, token, default)).Issue.Key);
    }

    // ---- One corner of the board, scanned ----

    [Fact]
    public async Task Queue_UnderAnEpic_LeavesTheRestOfTheBoardAlone()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("epic", "the one I am pushing", h.Todo);
        var story = await h.FileAsync("story", "under mine", h.Todo, parentId: mine.Id);
        await h.FileAsync("story", "somebody else's", h.Todo);

        // The same reading of ancestorKey the search filter and the meters
        // use: what hangs beneath the key, and not the key itself.
        Assert.Equal([Key(story)], Value(await h.Work.GetQueue(0, Key(mine), default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_UnderAnEpic_ReordersOnlyWhatIsInsideTheScope()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("epic", "the one I am pushing", h.Todo);
        var judged = await h.FileAsync("story", "under mine, further along", h.Review, parentId: mine.Id);
        var hurry = await h.FileAsync("story", "under mine, hurried", h.Todo, parentId: mine.Id);
        var elsewhere = await h.FileAsync("story", "somebody else's, hurried", h.Review);

        await h.ExpediteAsync(hurry);
        await h.ExpediteAsync(elsewhere);

        // The scope narrows the candidates before either walk, so a hurried
        // ticket outside it is not reached at all - and inside it the float
        // applies exactly as it does to the whole board.
        Assert.Equal(
            new[] { hurry, judged }.Select(Key),
            Value(await h.Work.GetQueue(0, Key(mine), default)).Select(e => e.Issue.Key));
    }

    [Fact]
    public async Task Queue_UnderAKeyNobodyMinted_IsTheSentenceTheSearchEndpointUses()
    {
        var h = await NewAsync();

        var refusal = Assert.IsType<BadRequestObjectResult>((await h.Work.GetQueue(0, "AER-404", default)).Result);
        Assert.Equal("there is no AER-404", refusal.Value);
    }

    [Fact]
    public async Task Queue_CarriesTheTransitionAnIssueIsClearFor()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "ready to go", h.Todo);

        var entry = Only(await h.Work.GetQueue(0, null, default));

        // What a terminal prints on the line where there is no reason: where
        // this issue is, and where the increment would leave it.
        Assert.Null(entry.Blocked);
        Assert.Equal("todo", entry.FromStatus.Name);
        Assert.Equal("in progress", entry.ToStatus!.Name);
    }

    // ---- The one edge that is cut ----

    [Fact]
    public void WritingAPlaybook_IsClosedToAnApiKey()
    {
        var writes = new[] { nameof(PlaybooksController.CreatePlaybook), nameof(PlaybooksController.PatchPlaybook), nameof(PlaybooksController.DeletePlaybook) };

        foreach (var name in writes)
        {
            var guard = typeof(PlaybooksController).GetMethod(name)!
                .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
                .Cast<RequireRoleAttribute>()
                .SingleOrDefault();

            // No scope named is the whole point: an agent that could widen its
            // own prompt and raise its own effort has no fixed point to settle
            // at. The refusal is a property of the route, not of a prompt
            // asking nicely.
            Assert.NotNull(guard);
            Assert.False(guard.AcceptKey);
        }
    }

    [Fact]
    public void ReadingAPlaybook_IsOpenToAnApiKey()
    {
        var guard = typeof(PlaybooksController).GetMethod(nameof(PlaybooksController.GetPlaybooks))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        // An agent has to be able to read what it was dispatched with.
        Assert.True(guard.AcceptKey);
    }

    // ---- The WIP section ----
    //
    // The tenth condition: a move whose from is outside the section and whose
    // to is inside it is folded while the section has no room for it - the
    // load, not counting this issue, at or over the limit. Read once for a
    // pass and once for a named dispatch, always over the whole board, and
    // placed after the dependency fold and before the review verdict.

    [Fact]
    public async Task WipFold_FoldsAStoryAndABugWaitingToEnterAFullSection()
    {
        var h = await NewAsync();
        await h.WipAsync(2, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);
        await h.FileAsync("story", "already inside too", h.Review, rank: 512);

        var story = await h.FileAsync("story", "waiting to get in", h.Todo, rank: 1024);
        var bug = await h.FileAsync("bug", "waiting to get in too", h.Todo, rank: 2048);

        const string sentence =
            "the WIP section is full - 2 of 2 stories and bugs are in it - nothing more is pulled in until something leaves";

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        var queue = rows.ToDictionary(r => r.Key, r => r.Value.Blocked);
        Assert.Equal(sentence, queue[Key(story)]);
        Assert.Equal(sentence, queue[Key(bug)]);
        Assert.Equal(BlockedKinds.Wip, rows[Key(story)].BlockedKind);
        Assert.Equal(BlockedKinds.Wip, rows[Key(bug)].BlockedKind);

        // No key and no title in it, so a digest of two rows folded for the
        // same reason still groups to one line.
        Assert.DoesNotContain(Key(story), sentence);
        Assert.DoesNotContain("waiting", sentence);

        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(story), null, default)).Blocked);
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(bug), null, default)).Blocked);
    }

    // A project that owes as many decisions as its limit starts nothing more
    // (HA-3459): the same move the gate refuses, folded for a person.

    [Fact]
    public async Task WipFold_AProjectAtItsDecisionsLimit_FoldsAStoryForAPersonWithTheGatesSentence()
    {
        var h = await NewAsync();
        await h.WipAsync(5, h.InProgress, h.Review);
        var asked = await h.FileAsync("task", "asks", h.InProgress, rank: 256);
        await h.AskAsync(asked, "which way?");
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).DecisionsLimit = 1;
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "waiting to get in", h.Todo, rank: 1024);

        var sentence =
            $"AER owes 1 of 1 decisions - answer the questions on {Key(asked)}, first - nothing more is started until they are answered";

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        Assert.Equal(sentence, rows[Key(story)].Blocked);
        Assert.Equal(BlockedKinds.Person, rows[Key(story)].BlockedKind);

        // A named dispatch folds it as a pass does.
        var named = Value(await h.Work.GetWork(Key(story), null, default));
        Assert.Equal(sentence, named.Blocked);
    }

    [Fact]
    public async Task WipFold_AProjectBelowItsDecisionsLimit_LeavesAStoryClear()
    {
        var h = await NewAsync();
        await h.WipAsync(5, h.InProgress, h.Review);
        var asked = await h.FileAsync("task", "asks", h.InProgress, rank: 256);
        await h.AskAsync(asked, "which way?");
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).DecisionsLimit = 2;
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "waiting to get in", h.Todo, rank: 1024);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        Assert.Null(rows[Key(story)].Blocked);
    }

    [Fact]
    public async Task WipFold_AFullSection_IsStillWipWhereTheProjectOwesItsDecisionsLimitToo()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);
        var asked = await h.FileAsync("task", "asks", h.Todo, rank: 256);
        await h.AskAsync(asked, "which way?");
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).DecisionsLimit = 1;
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "waiting to get in", h.Todo, rank: 1024);

        var rows = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        Assert.Equal(BlockedKinds.Wip, rows[Key(story)].BlockedKind);
        Assert.StartsWith("the WIP section is full", rows[Key(story)].Blocked);
    }

    [Fact]
    public async Task WipFold_FoldsAnExpeditedStoryTheSameWay()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var expedited = await h.FileAsync("story", "expedited but no room", h.Todo, rank: 1024);
        await h.ExpediteAsync(expedited);

        // Expedite reorders the queue and gates nothing - it is folded exactly
        // as an ordinary story in the same column would be.
        var queue = Value(await h.Work.GetQueue(0, null, default));
        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Assert.Single(queue, e => e.Issue.Key == Key(expedited)).Blocked);
    }

    [Fact]
    public async Task WipFold_DoesNotFoldATaskOrAnEpicWithNoEpicLimitSet()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        // Neither type the story-and-bug slice counts, and the epic slice has
        // no limit row here - WipFold's SliceFor check folds nothing for either.
        var task = await h.FileAsync("task", "not counted", h.Todo, rank: 1024);
        var running = await h.FileAsync("epic", "running above it", h.InProgress, rank: 2047);
        var epic = await h.FileAsync("epic", "not counted either", h.Todo, rank: 2048, parentId: running.Id);
        await h.FileAsync("task", "filed under it, so the epic arm's own fold does not speak instead", h.Todo, rank: 2049, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_FoldsAnEpicWaitingToEnterAFullEpicSlice()
    {
        var h = await NewAsync();
        await h.EpicWipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("epic", "already inside", h.InProgress, rank: 512);

        var epic = await h.FileAsync("epic", "waiting to get in", h.Todo, rank: 1024);

        Assert.Equal(
            "the WIP section is full - 1 of 1 epics are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_AStoryIsNeverFoldedByAFullEpicSlice()
    {
        var h = await NewAsync();
        await h.EpicWipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("epic", "already inside", h.InProgress, rank: 512);

        var story = await h.FileAsync("story", "waiting outside", h.Todo, rank: 1024);

        Assert.Null(Value(await h.Work.GetWork(Key(story), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_AnEpicIsNeverFoldedByAFullStoryAndBugSlice()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var running = await h.FileAsync("epic", "running above it", h.InProgress, rank: 1023);
        var epic = await h.FileAsync("epic", "waiting outside", h.Todo, rank: 1024, parentId: running.Id);
        await h.FileAsync("task", "filed under it", h.Todo, rank: 1025, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(epic), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_DoesNotFoldAMoveInsideTheSectionOrAConflictedReviewDispatchedToItself()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.ConflictPlaybookAsync();

        // Already inside, on its way further into the section - the section
        // being full is never a reason to hold up work already in it.
        var advancing = await h.FileAsync("story", "already inside, advancing", h.InProgress, rank: 512);
        Assert.Null(Value(await h.Work.GetWork(Key(advancing), null, default)).Blocked);

        // Inside, dispatched to itself for a conflict - also never folded by
        // this: a clean branch is said only of an issue in review, and this one
        // is never leaving the section on this move at all.
        var conflicted = await h.FileAsync("story", "in review, conflicted", h.Review, rank: 1024);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);
        var work = Value(await h.Work.GetWork(Key(conflicted), null, default));
        Assert.Null(work.Blocked);
        Assert.Equal(WorkKinds.Conflicts, work.Kind);
    }

    [Fact]
    public async Task WipFold_AtLimitMinusOne_AClaimedStoryStaysClearAndTheNextOneFolds()
    {
        var h = await NewAsync();
        await h.WipAsync(2, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var first = await h.FileAsync("story", "first in line", h.Todo, rank: 1024);
        var second = await h.FileAsync("story", "second in line", h.Todo, rank: 2048);

        // One below the limit, and nothing has been claimed yet - both are
        // clear.
        Assert.Null(Value(await h.Work.GetWork(Key(first), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(second), null, default)).Blocked);

        var token = await h.ClaimAsync(first);

        // Claimed, and re-read with the claim's own token: still clear, because
        // the card the claim counts is the very one asking.
        Assert.Null(Value(await h.Work.GetWork(Key(first), token, default)).Blocked);

        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var section = await Wip.LoadAsync(h.Db, new StubActorDirectory(), TestClaims.With(), statuses, h.Time.GetUtcNow(), default, []);
        Assert.Equal(1, section!.SliceFor("story")!.ClaimedInbound);

        // A second pass, over the same board: the claim now counts against the
        // next story in line.
        Assert.Equal(
            "the WIP section is full - 2 of 2 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(second), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_TwoRunnersOneSlot_TheSecondsOwnReReadFolds()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);

        var first = await h.FileAsync("story", "runner A's card", h.Todo, rank: 1024);
        var second = await h.FileAsync("story", "runner B's card", h.Todo, rank: 2048);

        var tokenA = await h.ClaimAsync(first, by: "A");

        // While A's claim is the only one live, A's own re-read is clear - the
        // slot is A's to take.
        Assert.Null(Value(await h.Work.GetWork(Key(first), tokenA, default)).Blocked);

        var tokenB = await h.ClaimAsync(second, by: "B");

        // The claim the first runner took is what stops the second from
        // filling the same slot: B's re-read, on its own different token, is
        // folded - the dispatcher never clears more cards into the section
        // than the limit has room for.
        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(second), tokenB, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_OverTheLimit_NothingNewIsPulledInAndEverythingInsideDispatchesAsBefore()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.ConflictPlaybookAsync();

        // Two already inside a section whose limit is one - an override, or a
        // limit lowered after the fact.
        var advancing = await h.FileAsync("story", "already inside, advancing", h.InProgress, rank: 512);
        var conflicted = await h.FileAsync("story", "already inside, in review", h.Review, rank: 1024);
        await h.VerdictAsync(conflicted, MergeVerdicts.Conflicted, files: ["a.txt"]);

        var waiting = await h.FileAsync("story", "waiting outside", h.Todo, rank: 2048);

        // Nothing new is pulled in...
        Assert.Equal(
            "the WIP section is full - 2 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked);

        // ...and everything already inside dispatches exactly as it would if
        // the section were not over its limit at all.
        Assert.Null(Value(await h.Work.GetWork(Key(advancing), null, default)).Blocked);
        Assert.Null(Value(await h.Work.GetWork(Key(conflicted), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_WhenTheLoadDropsBelowTheLimit_TheNextPassIsClear()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);

        var claimed = await h.FileAsync("story", "claimed inbound", h.Todo, rank: 1024);
        var waiting = await h.FileAsync("story", "waiting behind it", h.Todo, rank: 2048);

        await h.ClaimAsync(claimed);

        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked);

        // The claim on the way in outlives its TTL - a runner that died rather
        // than a card that shipped, but the load drops exactly the same way.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        Assert.Null(Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_WithNoLimitSet_NoRowIsFoldedHoweverTheColumnsAreFlagged()
    {
        var h = await NewAsync();

        // Flagged, but with no WipLimits row at all - Wip.LoadAsync returns
        // null, and WipFold treats null as "fold nothing".
        var inProgress = await h.Db.Statuses.FirstAsync(s => s.Id == h.InProgress);
        var review = await h.Db.Statuses.FirstAsync(s => s.Id == h.Review);
        inProgress.IsWip = true;
        review.IsWip = true;
        await h.Db.SaveChangesAsync();

        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);
        var waiting = await h.FileAsync("story", "waiting outside", h.Todo, rank: 1024);

        Assert.Null(Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked);
    }

    [Fact]
    public async Task WipFold_APassScopedToOneEpic_IsFoldedByLoadFromOutsideIt()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);

        // The load is the board's, not the scope's: filled entirely by work
        // outside the epic the pass is scoped to.
        await h.FileAsync("story", "outside the epic, already inside the section", h.InProgress, rank: 512);

        var epic = await h.FileAsync("epic", "the one epic", h.Todo, rank: 1024);
        var child = await h.FileAsync("story", "under the epic, waiting", h.Todo, rank: 1024, parentId: epic.Id);

        var queue = Value(await h.Work.GetQueue(0, Key(epic), default));
        var row = Assert.Single(queue, e => e.Issue.Key == Key(child));

        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            row.Blocked);
    }

    [Fact]
    public async Task WipFold_AClaimHeldByAnother_FoldsBeforeWip()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var held = await h.FileAsync("story", "somebody else is on it", h.Todo, rank: 1024);
        await h.ClaimAsync(held);

        var blocked = Value(await h.Work.GetWork(Key(held), null, default)).Blocked;
        Assert.Equal(
            "hatch is working this from somewhere:/checkouts/one, last heard from just now", blocked);
    }

    [Fact]
    public async Task WipFold_AnUnansweredQuestion_FoldsBeforeWip()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var asked = await h.FileAsync("story", "waiting on an answer", h.Todo, rank: 1024);
        await h.AskAsync(asked, "per-node or global?");

        var blocked = Value(await h.Work.GetWork(Key(asked), null, default)).Blocked;
        Assert.Contains("unanswered question", blocked);
    }

    [Fact]
    public async Task WipFold_AMissingRepository_FoldsBeforeWip()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);
        await h.BindRepositoryAsync("https://example.com/o/r");

        var issue = await h.FileAsync("story", "bound elsewhere", h.Todo, rank: 1024);

        var blocked = Value(await h.Work.GetWork(
            Key(issue), remote: ["https://example.com/other.git"], standing: true, ct: default)).Blocked;
        Assert.Equal("bound to https://example.com/o/r, and this runner has no checkout of it", blocked);
    }

    [Fact]
    public async Task WipFold_AnUnmetDependency_FoldsBeforeWip()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);
        await h.FileAsync("story", "already inside", h.InProgress, rank: 512);

        var blocker = await h.FileAsync("story", "phase one", h.Review, rank: 1024);
        var waiting = await h.FileAsync("story", "phase two", h.Todo, rank: 2048);
        await h.DependsAsync(waiting, blocker);

        var blocked = Value(await h.Work.GetWork(Key(waiting), null, default)).Blocked;
        Assert.Contains($"{Key(blocker)} is not done", blocked);
    }

    [Fact]
    public async Task WipFold_AStoryWithNoPlaybookForItsMove_IsFoldedByWipWhileFull()
    {
        var h = await NewAsync();

        // The section is To Do / In Progress here, deliberately, rather than
        // In Progress / Review: inbox to todo is a move this board's seeded
        // matrix says nothing about, which is the only way to see the WIP
        // fold and the missing-playbook fold both reach for the same row.
        await h.WipAsync(1, h.Todo, h.InProgress);
        await h.FileAsync("story", "already inside", h.Todo, rank: 512);

        var issue = await h.FileAsync("story", "no playbook, and no room either", h.Inbox, rank: 1024);

        // Said before the playbook: the section needs other work to leave,
        // and only once it does is a missing playbook worth mentioning at all.
        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(issue), null, default)).Blocked);
    }

    // ---- An epic's own limit ----
    //
    // HA-112: a story or a bug moving from outside the section to inside it,
    // whose parent is an epic, is held to that epic's own WipLimit (null
    // reading as no limit) - the same fold as above, with the epic's own numbers,
    // asked beside the section-wide one and only where a person has typed a
    // number, with no WipLimits row of its own needed.

    [Fact]
    public async Task EpicFold_FoldsNothingOfAnEpicWithNoLimit()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.FileAsync("story", "S1, already inside", h.InProgress, rank: 512, parentId: epic.Id);

        var s2 = await h.FileAsync("story", "S2, waiting", h.Todo, rank: 1024, parentId: epic.Id);
        var s3 = await h.FileAsync("story", "S3, waiting", h.Todo, rank: 2048, parentId: epic.Id);

        var queue = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);
        Assert.Null(queue[Key(s2)]);
        Assert.Null(queue[Key(s3)]);

        Assert.Null(Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_FoldsAnEpicsSecondAndThirdStoryWhileItsFirstIsInTheSection()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        await h.FileAsync("story", "S1, already inside", h.InProgress, rank: 512, parentId: epic.Id);

        var s2 = await h.FileAsync("story", "S2, waiting", h.Todo, rank: 1024, parentId: epic.Id);
        var s3 = await h.FileAsync("story", "S3, waiting", h.Todo, rank: 2048, parentId: epic.Id);
        var x = await h.FileAsync("story", "X, no parent", h.Todo, rank: 4096);

        var otherEpic = await h.FileAsync("epic", "another epic", h.InProgress, rank: 8192);
        var otherChild = await h.FileAsync("story", "under another epic", h.Todo, rank: 8200, parentId: otherEpic.Id);

        var sentence = $"{Key(epic)} is at its limit - 1 of 1 of its stories and bugs is in the WIP section - "
            + "nothing more of it is pulled in until one leaves";

        var queue = Value(await h.Work.GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key, e => e.Blocked);
        Assert.Equal(sentence, queue[Key(s2)]);
        Assert.Equal(sentence, queue[Key(s3)]);
        Assert.Null(queue[Key(x)]);
        Assert.Null(queue[Key(otherChild)]);

        var next = Value(await h.Work.GetNextWork(0, null, null, null, null, null, false, default));
        Assert.NotEqual(Key(s2), next.Issue.Key);
        Assert.NotEqual(Key(s3), next.Issue.Key);

        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_WithALimitOfTwo_ASecondStoryLandsAndAClaimedOneStaysClearWhileAThirdFolds()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 2);
        await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);

        var s2 = await h.FileAsync("story", "S2", h.Todo, rank: 1024, parentId: epic.Id);
        var s3 = await h.FileAsync("story", "S3", h.Todo, rank: 2048, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);

        var token = await h.ClaimAsync(s2);
        Assert.Null(Value(await h.Work.GetWork(Key(s2), token, default)).Blocked);

        var sentence = $"{Key(epic)} is at its limit - 2 of 2 of its stories and bugs are in the WIP section - "
            + "nothing more of it is pulled in until one leaves";
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(s3), null, default)).Blocked);

        var board = Value(await new BoardController(h.Db, h.Actors, TestClaims.With(), h.Time, TestClaims.DoneHorizon()).GetBoard(default));
        var storyBug = board.Wip!.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" }));
        Assert.Equal(2, storyBug.Load);
        Assert.Equal(1, storyBug.ClaimedInbound);
    }

    [Fact]
    public async Task EpicFold_WhenAStoryLeavesTheNextPassIsClear_ThenFoldsAgainOnceItIsClaimed()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        var s1 = await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);
        var s2 = await h.FileAsync("story", "S2", h.Todo, rank: 1024, parentId: epic.Id);
        var s3 = await h.FileAsync("story", "S3", h.Todo, rank: 2048, parentId: epic.Id);

        var sentence = $"{Key(epic)} is at its limit - 1 of 1 of its stories and bugs is in the WIP section - "
            + "nothing more of it is pulled in until one leaves";
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);

        s1.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        Assert.Null(Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);

        await h.ClaimAsync(s2);

        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(s3), null, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_AtLimitMinusOne_AClaimedStoryStaysClearAndASecondClaimFolds()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 2);
        await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);

        var s2 = await h.FileAsync("story", "S2", h.Todo, rank: 1024, parentId: epic.Id);
        var s3 = await h.FileAsync("story", "S3", h.Todo, rank: 2048, parentId: epic.Id);

        var tokenS2 = await h.ClaimAsync(s2);
        Assert.Null(Value(await h.Work.GetWork(Key(s2), tokenS2, default)).Blocked);

        var tokenS3 = await h.ClaimAsync(s3);
        var sentence = $"{Key(epic)} is at its limit - 2 of 2 of its stories and bugs are in the WIP section - "
            + "nothing more of it is pulled in until one leaves";
        Assert.Equal(sentence, Value(await h.Work.GetWork(Key(s3), tokenS3, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_WhenBothLimitsAreFull_SaysTheSectionsSentence()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.Todo, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);
        var s2 = await h.FileAsync("story", "S2", h.Todo, rank: 1024, parentId: epic.Id);

        Assert.Equal(
            "the WIP section is full - 1 of 1 stories and bugs are in it - nothing more is pulled in until something leaves",
            Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_HoldsAnExpressHop_AndTheHopEndpointIs409AndWritesNothing()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);

        var epic = await h.FileAsync("epic", "E", h.Todo, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);

        var s2 = await h.FileAsync("story", "S2, express", h.Todo, rank: 1024, parentId: epic.Id);
        await h.ExpressAsync(s2);

        var sentence = $"{Key(epic)} is at its limit - 1 of 1 of its stories and bugs is in the WIP section - "
            + "nothing more of it is pulled in until one leaves";

        var queue = Value(await h.Work.GetQueue(0, null, default));
        var row = Assert.Single(queue, e => e.Issue.Key == Key(s2));
        Assert.Equal(sentence, row.Blocked);

        var result = await h.Work.HopWork(Key(s2), null, null, null, default);
        var response = (ObjectResult)result.Result!;
        Assert.Equal(StatusCodes.Status409Conflict, response.StatusCode);
        Assert.Equal(sentence, response.Value?.ToString());
        Assert.Empty((await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == s2.Id)).Events);
    }

    [Fact]
    public async Task EpicFold_NeverHoldsATaskAnEpicOrAnAdvanceAlreadyInsideTheSection()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        var s1 = await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);

        var task = await h.FileAsync("task", "a task under E", h.Todo, rank: 1024, parentId: epic.Id);
        Assert.Null(Value(await h.Work.GetWork(Key(task), null, default)).Blocked);

        var runningEpic = await h.FileAsync("epic", "running above it", h.InProgress, rank: 2047);
        var anotherEpic = await h.FileAsync("epic", "another epic moving in", h.Todo, rank: 2048, parentId: runningEpic.Id);
        await h.FileAsync("task", "under the other epic", h.InProgress, rank: 2049, parentId: anotherEpic.Id);
        Assert.Null(Value(await h.Work.GetWork(Key(anotherEpic), null, default)).Blocked);

        // Inside the section both ways - S1 advancing from In Progress into
        // Review is never held by its own epic's limit.
        Assert.Null(Value(await h.Work.GetWork(Key(s1), null, default)).Blocked);

        var underEpic = await h.FileAsync("story", "a story under E", h.Todo, rank: 4096, parentId: epic.Id);
        var bug = await h.FileAsync("bug", "under that story, not under E", h.InProgress, rank: 4100, parentId: underEpic.Id);

        // The bug's own parent is the story, not the epic - never held by E's
        // limit, whatever E's own load.
        Assert.Null(Value(await h.Work.GetWork(Key(bug), null, default)).Blocked);
    }

    [Fact]
    public async Task EpicFold_WithNoColumnFlagged_HoldsNothingAtAll()
    {
        var h = await NewAsync();

        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 256);
        await h.SetEpicLimitAsync(epic, 1);
        await h.FileAsync("story", "S1", h.InProgress, rank: 512, parentId: epic.Id);
        var s2 = await h.FileAsync("story", "S2", h.Todo, rank: 1024, parentId: epic.Id);

        Assert.Null(Value(await h.Work.GetWork(Key(s2), null, default)).Blocked);
    }

    // ---- One pull request: a story's tasks share its branch ----
    //
    // With a story's effective OnePr on, a task that has pushed to the story's
    // branch waits in review with no pull request of its own, and the story
    // treats it as finished: the next sibling is pulled, an edge between
    // siblings clears, the story reaches its closeout, and the story's merge
    // takes the waiting tasks to Done with it. With it off, every one of these
    // is exactly as it was - the paired assertions below are that.

    /// <summary>A parent of <paramref name="type"/> - a story or a bug - with one waiting task under it.</summary>
    private static async Task<(EfHatchIssue Story, EfHatchIssue Waiting)> OnePrParentAsync(Harness h, string type, bool on = true)
    {
        var story = await h.FileAsync(type, "the story", h.InProgress);
        if (on) await h.OnePrAsync(story, true);
        var waiting = await h.FileAsync("task", "pushed and waiting", h.Review, parentId: story.Id);
        return (story, waiting);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AWaitingTask_IsFoldedNamingTheStorysPullRequest(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(waiting));

        Assert.Equal(
            $"waiting on {Key(story)}'s pull request - its work is pushed to its parent's branch, and the parent opens the one pull request",
            entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_ATaskInReviewIsFoldedAsItAlwaysWas(string type)
    {
        var h = await NewAsync();
        var (_, task) = await OnePrParentAsync(h, type, on: false);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.DoesNotContain("waiting on", entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATaskWithAPullRequestOfItsOwn_IsNotWaiting(string type)
    {
        var h = await NewAsync();
        var (_, task) = await OnePrParentAsync(h, type);
        await h.SetPullRequestAsync(task, "https://example.com/o/r/pull/9");

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.DoesNotContain("waiting on", entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATaskWhoseStoryHasAlreadyShipped_IsNotWaiting_AndIsNamedForItself(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.Done);
        await h.OnePrAsync(story, true);
        var late = await h.FileAsync("task", "arrived after the merge", h.Review, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(late));
        var work = Value(await h.Work.GetWork(Key(late), null, default));

        Assert.DoesNotContain("waiting on", entry.Blocked);
        Assert.Equal(Key(late), work.BranchKey);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATaskStillBeingWritten_IsNotWaiting(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var task = await h.FileAsync("task", "still in progress", h.InProgress, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(task));

        Assert.DoesNotContain("waiting on", entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AWaitingSibling_DoesNotHoldBackTheNextChildBeingPulled(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        var next = await h.FileAsync("task", "the next one", h.Inbox, parentId: story.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_ASiblingInReview_DoesNotHoldBackTheNextChild(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type, on: false);
        var next = await h.FileAsync("task", "the next one", h.Inbox, parentId: story.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingWithItsOwnPullRequest_StillHoldsBackTheNextChild(string type)
    {
        var h = await NewAsync();
        var (story, sibling) = await OnePrParentAsync(h, type);
        await h.SetPullRequestAsync(sibling, "https://example.com/o/r/pull/9");
        var next = await h.FileAsync("task", "the next one", h.Inbox, parentId: story.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Equal(SharedBranchHold(sibling), entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
    }

    private static string SharedBranchHold(EfHatchIssue sibling) =>
        $"{Key(sibling)}, sharing its parent's branch, is already in flight - one sibling at a time";

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingInProgress_FoldsTheMoveIntoImplementation(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Equal(SharedBranchHold(first), entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AWaitingSibling_DoesNotFoldTheMoveIntoImplementation(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Null(entry.Blocked);
    }

    [Fact]
    public async Task OnePr_Off_ASiblingInProgress_DoesNotFoldTheMove()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Null(entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingWithItsOwnPullRequest_StillFoldsTheMoveIntoImplementation(string type)
    {
        var h = await NewAsync();
        var (story, sibling) = await OnePrParentAsync(h, type);
        await h.SetPullRequestAsync(sibling, "https://example.com/o/r/pull/9");
        var next = await h.FileAsync("task", "the next one", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Equal(SharedBranchHold(sibling), entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AnEdgeToAWaitingSibling_IsSatisfied(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);
        var next = await h.FileAsync("task", "builds on the first", h.Todo, parentId: story.Id);
        await h.DependsAsync(next, waiting);

        Assert.Null(Value(await h.Work.GetWork(Key(next), null, default)).Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_AnEdgeToASiblingInReview_IsStillUnmet(string type)
    {
        var h = await NewAsync();
        var (story, inReview) = await OnePrParentAsync(h, type, on: false);
        var next = await h.FileAsync("task", "builds on the first", h.Todo, parentId: story.Id);
        await h.DependsAsync(next, inReview);

        Assert.Equal(
            $"{Key(inReview)} is not done, and this cannot be implemented until it is",
            Value(await h.Work.GetWork(Key(next), null, default)).Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AnEdgeToATaskUnderAnotherStory_IsStillUnmet(string type)
    {
        var h = await NewAsync();
        var (_, waiting) = await OnePrParentAsync(h, type);
        var other = await h.FileAsync("story", "another story", h.InProgress);
        await h.OnePrAsync(other, true);
        var next = await h.FileAsync("task", "waits on a task elsewhere", h.Todo, parentId: other.Id);
        await h.DependsAsync(next, waiting);

        Assert.Equal(
            $"{Key(waiting)} is not done, and this cannot be implemented until it is",
            Value(await h.Work.GetWork(Key(next), null, default)).Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AnEdgeToASiblingStillBeingWritten_IsStillUnmet(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "still in progress", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "builds on the first", h.Todo, parentId: story.Id);
        await h.DependsAsync(next, first);

        Assert.Equal(
            $"{Key(first)} is not done, and this cannot be implemented until it is",
            Value(await h.Work.GetWork(Key(next), null, default)).Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AStoryWhoseChildrenAreAllWaiting_IsNotFoldedForItsChildren(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        await h.FileAsync("task", "also waiting", h.Review, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Null(entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AStoryWithAChildStillToWrite_IsStillFoldedForItsChildren(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        await h.FileAsync("task", "not pushed yet", h.Todo, parentId: story.Id);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Equal("its children are the work, and some are still open", entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_AStoryWhoseChildrenAreInReview_IsStillFoldedForItsChildren(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type, on: false);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.Equal("its children are the work, and some are still open", entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_APreApprovedStoryInReview_IsNotClosedOverTasksThatHaveNotMerged(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        story.StatusId = h.Review;
        await h.PreApprovedAsync(story);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(story));

        Assert.NotEqual(HopKinds.Close, entry.HopKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AWaitingTaskInTheMergesColumn_IsNotTheHeadOfTheTrain(string type)
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();

        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var waiting = await h.FileAsync("task", "got in somehow", approved.Id, rank: 1024, parentId: story.Id);
        var real = await h.FileAsync("story", "a real pull request", approved.Id, rank: 2048);
        await h.SetPullRequestAsync(real, "https://example.com/o/r/pull/3");
        await h.VerdictAsync(real, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(real, BuildVerdicts.Passed);

        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.StartsWith("waiting on", queue.Single(e => e.Issue.Key == Key(waiting)).Blocked);
        Assert.DoesNotContain("waiting its turn", queue.Single(e => e.Issue.Key == Key(real)).Blocked);
    }

    // ---- One pull request: the branch a dispatch is named for ----

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATasksDispatch_IsNamedForItsStory(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story title", h.InProgress);
        await h.OnePrAsync(story, true);
        var task = await h.FileAsync("task", "the task title", h.Todo, parentId: story.Id);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(Key(story), work.BranchKey);
        Assert.Equal("the story title", work.BranchTitle);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATaskWithAPullRequestOfItsOwn_KeepsItsOwnBranch(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story title", h.InProgress);
        await h.OnePrAsync(story, true);
        var task = await h.FileAsync("task", "the task title", h.Todo, parentId: story.Id);
        await h.SetPullRequestAsync(task, "https://example.com/o/r/pull/9");

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(Key(task), work.BranchKey);
        Assert.Equal("the task title", work.BranchTitle);
    }

    [Fact]
    public async Task OnePr_Off_ATasksDispatch_IsNamedForItself()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story title", h.InProgress);
        var task = await h.FileAsync("task", "the task title", h.Todo, parentId: story.Id);

        var work = Value(await h.Work.GetWork(Key(task), null, default));

        Assert.Equal(Key(task), work.BranchKey);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_TheStorysOwnDispatch_IsNamedForItself(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story title", h.InProgress);
        await h.OnePrAsync(story, true);

        var work = Value(await h.Work.GetWork(Key(story), null, default));

        Assert.Equal(Key(story), work.BranchKey);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_TheProjectsDefault_NamesTheBranchToo(string type)
    {
        var h = await NewAsync();
        await h.ProjectOnePrAsync(true);
        var story = await h.FileAsync(type, "the story title", h.InProgress);
        var task = await h.FileAsync("task", "the task title", h.Todo, parentId: story.Id);

        Assert.Equal(Key(story), Value(await h.Work.GetWork(Key(task), null, default)).BranchKey);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_TheReviewPoll_LeavesOutAWaitingTaskAndKeepsTheStory(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, "https://example.com/o/r/pull/3");

        var rows = Value(await h.Work.GetReview(null, true, default));

        var row = Assert.Single(rows);
        Assert.Equal(Key(story), row.Key);
        Assert.Equal(Key(story), row.BranchKey);
        Assert.DoesNotContain(rows, r => r.Key == Key(waiting));
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_TheReviewPoll_StillListsATaskInReview(string type)
    {
        var h = await NewAsync();
        var (_, task) = await OnePrParentAsync(h, type, on: false);

        var rows = Value(await h.Work.GetReview(null, true, default));

        Assert.Contains(rows, r => r.Key == Key(task));
    }

    // ---- One pull request: one sibling at a time ----

    private static async Task<(EfHatchIssue T1, EfHatchIssue T2, EfHatchIssue T3)> ChainedTasksAsync(Harness h, NineColumns nine, bool shared)
    {
        await h.TickImplementationAsync(h.InProgress);
        await h.TickParentPullsAsync(nine.Draft);
        await h.TickParentPullsAsync(h.Todo);
        var story = await h.FileAsync("story", "the story", h.InProgress);
        if (shared) await h.OnePrAsync(story, true);
        var t1 = await h.FileAsync("task", "first", nine.Draft, rank: 1024, parentId: story.Id);
        var t2 = await h.FileAsync("task", "second, after the first", nine.Draft, rank: 2048, parentId: story.Id);
        var t3 = await h.FileAsync("task", "third, after the second", h.Todo, rank: 3072, parentId: story.Id);
        await h.DependsAsync(t2, t1);
        await h.DependsAsync(t3, t2);
        return (t1, t2, t3);
    }

    private static void AssertChainedByDependencies(IReadOnlyList<QueueEntryDto> queue, EfHatchIssue t1, EfHatchIssue t2, EfHatchIssue t3)
    {
        var first = queue.Single(e => e.Issue.Key == Key(t1));
        Assert.Null(first.Blocked);
        Assert.True(first.Hop);
        Assert.Equal(HopKinds.Parent, first.HopKind);

        foreach (var (task, before) in new[] { (t2, t1), (t3, t2) })
        {
            var entry = queue.Single(e => e.Issue.Key == Key(task));
            Assert.Equal($"{Key(before)} is not done, and this cannot be implemented until it is", entry.Blocked);
            Assert.Equal(BlockedKinds.Dependency, entry.BlockedKind);
            Assert.False(entry.Hop);
        }
    }

    [Fact]
    public async Task OnePr_Off_ChainedTasksInTheLeftColumns_AreOrderedByDependenciesAlone()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        var (t1, t2, t3) = await ChainedTasksAsync(h, nine, shared: false);

        AssertChainedByDependencies(Value(await h.Work.GetQueue(0, null, default)), t1, t2, t3);
    }

    [Fact]
    public async Task OnePr_ChainedTasksInTheLeftColumns_AreOrderedByDependenciesAlone()
    {
        var h = await NewAsync();
        var nine = await h.NineColumnsAsync();
        var (t1, t2, t3) = await ChainedTasksAsync(h, nine, shared: true);

        AssertChainedByDependencies(Value(await h.Work.GetQueue(0, null, default)), t1, t2, t3);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingInProgress_FoldsTheParentPullNamingIt(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "the next one", h.Inbox, parentId: story.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Equal(SharedBranchHold(first), entry.Blocked);
        Assert.Equal(BlockedKinds.Family, entry.BlockedKind);
        Assert.False(entry.Hop);
    }

    [Fact]
    public async Task OnePr_Off_TwoIndependentSiblings_OneInProgress_TheOtherIsAParentHop()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var next = await h.FileAsync("task", "independent of it", h.Inbox, parentId: story.Id);
        await h.TickParentPullsAsync(h.Inbox);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(next));

        Assert.Null(entry.Blocked);
        Assert.True(entry.Hop);
        Assert.Equal(HopKinds.Parent, entry.HopKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingsClaim_FoldsTheOtherTask(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "being written", h.InProgress, rank: 1024, parentId: story.Id);
        var second = await h.FileAsync("task", "next", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(first);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(second));

        Assert.Equal($"{From()} {Key(first)}, sharing its parent's branch, {Where}", entry.Blocked);
    }

    [Fact]
    public async Task OnePr_Off_ASiblingsClaim_FoldsNothing()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var first = await h.FileAsync("task", "being written", h.InProgress, rank: 1024, parentId: story.Id);
        var second = await h.FileAsync("task", "next", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(first);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(second));

        Assert.Null(entry.Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ASiblingWithItsOwnPullRequest_StillHoldsTheMoveIntoImplementation_WhateverItsClaim(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var first = await h.FileAsync("task", "its own branch", h.InProgress, rank: 1024, parentId: story.Id);
        await h.SetPullRequestAsync(first, "https://example.com/o/r/pull/9");
        var second = await h.FileAsync("task", "next", h.Todo, rank: 2048, parentId: story.Id);
        await h.ClaimAsync(first);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(second));

        Assert.Equal(SharedBranchHold(first), entry.Blocked);
    }

    [Fact]
    public async Task OnePr_TasksUnderDifferentStories_RemainParallel()
    {
        var h = await NewAsync();
        var one = await h.FileAsync("story", "one", h.InProgress);
        var two = await h.FileAsync("story", "two", h.InProgress);
        await h.OnePrAsync(one, true);
        await h.OnePrAsync(two, true);
        var first = await h.FileAsync("task", "under one", h.InProgress, rank: 1024, parentId: one.Id);
        var second = await h.FileAsync("task", "under two", h.Todo, rank: 2048, parentId: two.Id);
        await h.ClaimAsync(first);

        Assert.Null(Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(second)).Blocked);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_ATasksOwnClaim_IsNotHeldAgainstItself(string type)
    {
        var h = await NewAsync();
        var story = await h.FileAsync(type, "the story", h.InProgress);
        await h.OnePrAsync(story, true);
        var task = await h.FileAsync("task", "being written", h.InProgress, parentId: story.Id);
        var token = await h.ClaimAsync(task);

        var work = Value(await h.Work.GetWork(Key(task), token, default));

        Assert.DoesNotContain("sharing its parent's branch", work.Blocked);
    }

    // ---- One pull request: the story's merge takes its waiting tasks with it ----

    private const string StoryPr = "https://example.com/o/r/pull/3";

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AMergedStory_TakesItsWaitingTasksToDone(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);
        var alsoWaiting = await h.FileAsync("task", "also waiting", h.Review, parentId: story.Id);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);

        Value(await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default));

        h.Db.ChangeTracker.Clear();
        foreach (var id in new[] { story.Id, waiting.Id, alsoWaiting.Id })
            Assert.Equal(h.Done, (await h.Db.Issues.FirstAsync(i => i.Id == id)).StatusId);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AMergedStory_StampsClosedAtOnItselfAndOnEveryTaskItCarries(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);

        await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        h.Db.ChangeTracker.Clear();
        foreach (var id in new[] { story.Id, waiting.Id })
        {
            var row = await h.Db.Issues.FirstAsync(i => i.Id == id);
            Assert.Equal(h.Done, row.StatusId);
            Assert.Equal(Now, row.ClosedAt);
        }
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_EachTaskTheMergeMoves_GetsAStatusChangedEventNamingTheStory(string type)
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, type);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);

        await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        var row = await h.Db.Issues.Include(i => i.Events).FirstAsync(i => i.Id == waiting.Id);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, e.Kind);
        Assert.Equal("hatch-loop", e.Actor);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("review", payload.GetProperty("from").GetString());
        Assert.Equal("done", payload.GetProperty("to").GetString());
        Assert.True(payload.GetProperty("merged").GetBoolean());
        Assert.Equal(Key(story), payload.GetProperty("with").GetString());
        AssertColumns(e, h.Review, h.Done);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_AMergedStory_LeavesWhatIsNotWaitingWhereItWas(string type)
    {
        var h = await NewAsync();
        var (story, _) = await OnePrParentAsync(h, type);
        var ownPr = await h.FileAsync("task", "its own pull request", h.Review, parentId: story.Id);
        await h.SetPullRequestAsync(ownPr, "https://example.com/o/r/pull/9");
        var unwritten = await h.FileAsync("task", "never pushed", h.Todo, parentId: story.Id);
        var shelved = await h.FileAsync("task", "set aside", h.Shelved, parentId: story.Id);
        var elsewhere = await h.FileAsync("task", "another story's", h.Review);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);

        await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == ownPr.Id)).StatusId);
        Assert.Equal(h.Todo, (await h.Db.Issues.FirstAsync(i => i.Id == unwritten.Id)).StatusId);
        Assert.Equal(h.Shelved, (await h.Db.Issues.FirstAsync(i => i.Id == shelved.Id)).StatusId);
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == elsewhere.Id)).StatusId);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("bug")]
    public async Task OnePr_Off_AMergedStory_MovesOnlyItself(string type)
    {
        var h = await NewAsync();
        var (story, task) = await OnePrParentAsync(h, type, on: false);
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);

        await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(h.Done, (await h.Db.Issues.FirstAsync(i => i.Id == story.Id)).StatusId);
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == task.Id)).StatusId);
    }

    [Fact]
    public async Task OnePr_ATaskUnderABugUnderAStory_ReadsTheBugsSetting_NotTheStorys()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.Review);
        await h.OnePrAsync(story, true);
        var bug = await h.FileAsync("bug", "a bug", h.InProgress, parentId: story.Id);
        var deep = await h.FileAsync("task", "under the bug", h.Review, parentId: bug.Id);
        await h.SetPullRequestAsync(story, StoryPr);

        await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(h.Review, (await h.Db.Issues.FirstAsync(i => i.Id == deep.Id)).StatusId);
    }

    [Fact]
    public async Task OnePr_ATaskUnderABugThatSharesUnderAStory_IsTakenByTheBugsMerge()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story", h.InProgress);
        var bug = await h.FileAsync("bug", "a bug", h.Review, parentId: story.Id);
        await h.OnePrAsync(bug, true);
        var deep = await h.FileAsync("task", "under the bug", h.Review, parentId: bug.Id);
        await h.SetPullRequestAsync(bug, StoryPr);

        await h.Work.MergedWork(Key(bug), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(h.Done, (await h.Db.Issues.FirstAsync(i => i.Id == deep.Id)).StatusId);
    }

    // ---- Who started it (HA-2481): a hop that crosses Columns.SendBack records it too ----
    //
    // The board here (inbox, todo, doing "in progress", review, done) has
    // SendBack measuring to "todo", so a hop out of Inbox - the one column
    // left of it - is the one that crosses. A hop that only ever moves
    // Todo -> InProgress (the ordinary case most tests above exercise) never
    // crosses, by the same rule a person's move doesn't - see IssueStartsTests.

    [Fact]
    public async Task Hop_Express_FromInbox_RecordsTheLevelsSetter()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        var issue = await h.FileAsync("story", "carried out of the backlog", h.Inbox);
        issue.PreApproval = PreApprovalLevels.Express;
        issue.PreApprovalSetBy = ada.Id;
        await h.Db.SaveChangesAsync();
        await h.TickExpressSkipsAsync(h.Inbox);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Equal(ada.Id, row.StartedBy);
        Assert.NotNull(row.StartedAt);
    }

    [Fact]
    public async Task Hop_Express_FromInbox_WithNoSetterRecorded_RecordsNobody()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried out of the backlog", h.Inbox);
        issue.PreApproval = PreApprovalLevels.Express;
        await h.Db.SaveChangesAsync();
        await h.TickExpressSkipsAsync(h.Inbox);

        var moved = Value(await h.Work.HopWork(Key(issue), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issue.Id);
        Assert.Null(row.StartedBy);
        Assert.NotNull(row.StartedAt);
    }

    [Fact]
    public async Task Hop_Parent_FromInbox_RecordsTheParentsStarter()
    {
        var h = await NewAsync();
        var starter = h.Actors.AddPerson("Ada");
        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        epic.StartedBy = starter.Id;
        var story = await h.FileAsync("story", "pulled off the backlog", h.Inbox, parentId: epic.Id);
        await h.Db.SaveChangesAsync();
        await h.TickParentPullsAsync(h.Inbox);

        var moved = Value(await h.Work.HopWork(Key(story), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == story.Id);
        Assert.Equal(starter.Id, row.StartedBy);
        Assert.NotNull(row.StartedAt);
    }

    [Fact]
    public async Task Hop_Under_FromInbox_RecordsTheParentsStarter()
    {
        var h = await NewAsync();
        var starter = h.Actors.AddPerson("Ada");
        var epic = await h.FileAsync("epic", "carried in", h.InProgress);
        epic.StartedBy = starter.Id;
        var story = await h.FileAsync("story", "S", h.Inbox, parentId: epic.Id);
        await h.Db.SaveChangesAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Inbox);

        var moved = Value(await h.Work.HopWork(Key(story), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == story.Id);
        Assert.Equal(starter.Id, row.StartedBy);
        Assert.NotNull(row.StartedAt);
    }

    [Fact]
    public async Task Hop_Epic_FromInbox_RecordsTheParentsStarter()
    {
        var h = await NewAsync();
        var starter = h.Actors.AddPerson("Ada");
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        running.StartedBy = starter.Id;
        var epic = await h.FileAsync("epic", "E", h.Inbox, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Inbox, parentId: epic.Id);
        await h.Db.SaveChangesAsync();
        // Ticked on "todo" rather than the usual "in progress", so a sub-epic
        // one column left of it - standing in Inbox - lands inside the WIP
        // section on the single step a hop ever takes, and so crosses
        // SendBack ("todo") rather than merely reaching it from the left.
        await h.TickWipAsync(h.Todo, h.Review);

        var moved = Value(await h.Work.HopWork(Key(epic), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.AsNoTracking().FirstAsync(i => i.Id == epic.Id);
        Assert.Equal(starter.Id, row.StartedBy);
        Assert.NotNull(row.StartedAt);
    }

    // ---- A hop crosses a project line on the starter's say (HA-2482) ----

    public enum AcrossHop { Parent, Under, Epic }

    /// <summary>
    /// A parent running in project OTH, started by <paramref name="starter"/>, and the child in the harness's
    /// own project that <paramref name="hop"/> carries out of Inbox - set up as the HA-2481 cases above set up
    /// the same hop inside one project.
    /// </summary>
    private static async Task<EfHatchIssue> AcrossTheLineAsync(Harness h, AcrossHop hop, Guid starter)
    {
        var other = await h.AddProjectAsync("OTH");
        var parent = await h.FileAsync("epic", "running", h.InProgress, projectId: other);
        parent.StartedBy = starter;
        await h.Db.SaveChangesAsync();

        switch (hop)
        {
            case AcrossHop.Parent:
                await h.TickParentPullsAsync(h.Inbox);
                return await h.FileAsync("story", "pulled off the backlog", h.Inbox, parentId: parent.Id);
            case AcrossHop.Under:
                await h.TickWipAsync(h.InProgress, h.Review);
                await h.TickExpressSkipsAsync(h.Inbox);
                return await h.FileAsync("story", "S", h.Inbox, parentId: parent.Id);
            default:
                var sub = await h.FileAsync("epic", "E", h.Inbox, parentId: parent.Id);
                await h.FileAsync("story", "under E", h.Inbox, parentId: sub.Id);
                await h.TickWipAsync(h.Todo, h.Review);
                return sub;
        }
    }

    [Theory]
    [InlineData(AcrossHop.Parent)]
    [InlineData(AcrossHop.Under)]
    [InlineData(AcrossHop.Epic)]
    public async Task Hop_AcrossTheLine_OnTheStartersSay_CarriesTheChildAndRecordsTheStarter(AcrossHop hop)
    {
        var h = await NewAsync();
        var starter = h.Actors.AddPerson("Ada");
        var child = await AcrossTheLineAsync(h, hop, starter.Id);

        var moved = Value(await h.Work.HopWork(Key(child), null, null, null, default));
        Assert.Equal(h.Todo, moved.StatusId);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().FirstAsync(i => i.Id == child.Id);
        Assert.Equal(starter.Id, row.StartedBy);
        Assert.NotNull(row.StartedAt);
        var e = Assert.Single(row.Events, ev => ev.Kind == EfHatchIssueEvent.StatusChanged);
        AssertColumns(e, h.Inbox, h.Todo);
    }

    [Theory]
    [InlineData(AcrossHop.Parent)]
    [InlineData(AcrossHop.Under)]
    [InlineData(AcrossHop.Epic)]
    public async Task Hop_AcrossTheLine_WhereTheStarterHasNoSay_CarriesNothingAndTheQueueGivesTheSentence(AcrossHop hop)
    {
        var h = await NewAsync();
        var starter = h.Actors.AddPerson("Ada");
        h.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = starter.Id, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = Now });
        await h.Db.SaveChangesAsync();
        var child = await AcrossTheLineAsync(h, hop, starter.Id);

        Assert.Equal(StatusCodes.Status409Conflict,
            ((ObjectResult)(await h.Work.HopWork(Key(child), null, null, null, default)).Result!).StatusCode);

        var row = await h.Db.Issues.Include(i => i.Events).AsNoTracking().FirstAsync(i => i.Id == child.Id);
        Assert.Equal(h.Inbox, row.StatusId);
        Assert.Null(row.StartedBy);
        Assert.Empty(row.Events);

        var entry = Value(await h.Work.GetQueue(0, null, default)).Single(e => e.Issue.Key == Key(child));
        Assert.False(entry.Hop);
        // A sub-epic out of Inbox stops short of the implementation column, where the sentence is spoken
        // for it; the Todo-to-InProgress case in DispatchTests covers that one.
        if (hop != AcrossHop.Epic)
            Assert.Equal("OTH-1 is in progress, but the person who started it has no say in AER, so a person moves it", entry.Blocked);
    }

    // ---- The todos that waited on a ticket come back as it lands (HA-3064) ----

    [Fact]
    public async Task HopWork_ClosingAnIssue_SendsBackTheTodoThatWaitedOnIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        var other = await h.FileAsync("task", "still going", h.InProgress);
        await h.PreApprovedAsync(issue);
        await h.DeclareNoCodeAsync(issue, "the setting was already right");
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [issue.Id]);
        var onBoth = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [issue.Id, other.Id]);

        Value(await h.Work.HopWork(Key(issue), null, null, null, default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, Now);
        await TodoReturnsFixture.AssertStayedAsync(h.Db, onBoth);
    }

    [Fact]
    public async Task HopWork_AMoveThatDoesNotLand_LeavesTheTodoWhereItWas()
    {
        var (h, draft, _) = await DraftAsync(x => x.Inbox);
        await h.PreApprovedAsync(draft);
        await h.TickExpressSkipsAsync(h.Inbox);
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [draft.Id]);

        Assert.Equal(h.Todo, Value(await h.Work.HopWork(Key(draft), null, null, null, default)).StatusId);

        await TodoReturnsFixture.AssertStayedAsync(h.Db, todo);
    }

    [Fact]
    public async Task MergedWork_SendsBackTheTodoThatWaitedOnTheIssue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "waiting for a merge", h.Review);
        await h.SetPullRequestAsync(issue, "https://example.com/o/r/pull/1");
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [issue.Id]);

        Value(await h.Work.MergedWork(Key(issue), new PullRequestMergedRequest("https://example.com/o/r/pull/1", "somewhere:/checkouts/one"), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, Now);
    }

    [Fact]
    public async Task MergedWork_OfAStory_SendsBackTodosWaitingOnItsTasksToo_OnceEach()
    {
        var h = await NewAsync();
        var (story, waiting) = await OnePrParentAsync(h, "story");
        story.StatusId = h.Review;
        await h.SetPullRequestAsync(story, StoryPr);
        var elsewhere = await h.FileAsync("task", "not under the story", h.InProgress);
        var onTask = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [waiting.Id]);
        var onStoryAndTask = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [story.Id, waiting.Id]);
        var onElsewhere = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [elsewhere.Id]);

        Value(await h.Work.MergedWork(Key(story), new PullRequestMergedRequest(StoryPr, "somewhere:/checkouts/one"), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, onTask, Now);
        await TodoReturnsFixture.AssertReturnedAsync(h.Db, onStoryAndTask, Now);
        await TodoReturnsFixture.AssertStayedAsync(h.Db, onElsewhere);
    }

    [Fact]
    public async Task LandedWork_SendsBackTheTodoThatWaitedOnTheIssue()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "direct", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkBuildAsync("main", Landed, BuildVerdicts.Passed);
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [issue.Id]);

        Value(await h.Work.LandedWork(Key(issue), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, Now);
    }

    [Fact]
    public async Task VerdictWork_APassThatCarriesTheIssueIntoADoneColumn_SendsBackTheTodo_AndAFailDoesNot()
    {
        var h = await NewAsync();

        // A check column the dispatcher reads as straight before Done: protected, so it is not the review column.
        var review = await h.Db.Statuses.SingleAsync(s => s.Id == h.Review);
        review.IsProtected = true;
        var playbook = Playbook(h.Review, h.Done, "", "sonnet", isCheck: true);
        h.Db.Playbooks.Add(playbook);
        await h.Db.SaveChangesAsync();

        var passing = await h.FileAsync("task", "being checked", h.Review);
        var token = await h.ClaimAsync(passing, playbookId: playbook.Id);
        await h.RecordVerdictAsync(passing, playbook.Id, token, CheckVerdicts.Pass, findings: "looks right");
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [passing.Id]);

        var moved = Value(await h.Work.VerdictWork(Key(passing), token, ct: default));

        Assert.Equal(h.Done, moved.StatusId);
        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, Now);

        var failing = await h.FileAsync("task", "failing its check", h.Review);
        var failToken = await h.ClaimAsync(failing, playbookId: playbook.Id);
        await h.RecordVerdictAsync(failing, playbook.Id, failToken, CheckVerdicts.Fail, findings: "not right");
        var waitingOnFail = await TodoReturnsFixture.TodoWaitingAsync(h.Db, h.Todo, [failing.Id]);

        Value(await h.Work.VerdictWork(Key(failing), failToken, ct: default));

        await TodoReturnsFixture.AssertStayedAsync(h.Db, waitingOnFail);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The four columns <see cref="Harness.NineColumnsAsync"/> adds.</summary>
    private sealed record NineColumns(int Draft, int Backlog, int RuleCheck, int Qa);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }

        /// <summary>Who the house knows. Empty until a test says otherwise, which reads as "nobody is assigned to anything".</summary>
        public required StubActorDirectory Actors { get; init; }
        public required IAuthService Keys { get; init; }
        public required RunnerSessions Sessions { get; init; }
        public required WorkController Work { get; init; }
        public required QuestionOverturnController Overturn { get; init; }
        public required BoardController Board { get; init; }
        public required StatusesController Statuses { get; init; }
        public required PlaybooksController Playbooks { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required int ProjectId { get; init; }

        /// <summary>A workspace bound to the project, with one room that carries its changelog.</summary>
        public async Task ChangelogRoomAsync()
        {
            var seed = new ChatOutboxSeed(Db, Now);
            var workspace = await seed.WorkspaceAsync("TACME", ProjectId);
            await seed.RoomAsync(workspace, "C1", changelog: true);
        }
        public required int Inbox { get; init; }
        public required int Todo { get; init; }
        public required int InProgress { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }
        public required int Shelved { get; init; }

        /// <summary>
        /// Set by <see cref="CheckingAsync"/>, for a test that needs a check
        /// column; 0 everywhere else, which is not a valid <c>EfHatchStatus.Id</c>
        /// so a test that forgets to call it fails loudly rather than reading 0
        /// as "no row".
        /// </summary>
        public int Checking { get; private set; }

        private int next = 1;
        private int nextRepoOrder;

        /// <summary>
        /// An issue placed directly, rather than through the create endpoint -
        /// these tests are about where work is picked up from, so the column
        /// and the rank are the inputs and the create path is not under test.
        /// </summary>
        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int statusId,
            long rank = 1024, DateTimeOffset? readyAt = null, long? parentId = null, int? projectId = null,
            string createdBy = "operator")
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId ?? ProjectId,
                Number = next++,
                Type = type,
                Title = title,
                Description = "",
                StatusId = statusId,
                Rank = rank,
                ParentId = parentId,
                ReadyAt = readyAt,
                ReadyAtHasTime = readyAt is not null,
                CreatedBy = createdBy,
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>
        /// A story's own one-PR override, written straight onto the row - who may
        /// write it is <see cref="IssueOnePrControllerTests"/>' business; these
        /// tests are about what the dispatcher does once it is set.
        /// </summary>
        public async Task OnePrAsync(EfHatchIssue story, bool? on)
        {
            story.OnePullRequest = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project's default, written straight onto the row.</summary>
        public async Task ProjectOnePrAsync(bool on)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.OnePullRequest = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project allows only signed commits, written straight onto the row.</summary>
        public async Task RequireSignedCommitsAsync(int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.AllowsUnsignedCommits = false;
            await Db.SaveChangesAsync();
        }

        /// <summary>A second project on the same board, for a test about a playbook that names one project and not the other.</summary>
        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>The project's repo-sourced flag, written straight onto the row.</summary>
        public async Task SetRepoSourcedAsync(bool on = true, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.RepoSourced = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project's level, written straight onto the row - see <see cref="ProjectPriorities"/>.</summary>
        public async Task SetProjectLevelAsync(string level, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.Priority = level;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project's check-approves-merge flag, written straight onto the row.</summary>
        public async Task SetCheckApprovesMergeAsync(bool on = true)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.CheckApprovesMerge = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project's no-code-closes flag, written straight onto the row.</summary>
        public async Task SetNoCodeClosesAsync(bool on = true)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.NoCodeCloses = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>The resolved state of a repo-sourced project's own <c>.hatch/playbooks.yaml</c> copy, as a prior check against it left it.</summary>
        public async Task<EfHatchPlaybookFile> PlaybookFileAsync(
            EfHatchProjectRepository repo, string trunk, string state,
            IReadOnlyList<PlaybookFileRow>? rows = null, string? problem = null, string? sha = null)
        {
            var file = new EfHatchPlaybookFile
            {
                Remote = repo.Remote,
                Canonical = repo.Canonical,
                Trunk = trunk,
                Sha = sha ?? new string('a', 40),
                State = state,
                Rows = rows is null ? null : EfHatchPlaybookFile.WriteRows(rows),
                Problem = problem,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            };

            Db.PlaybookFiles.Add(file);
            await Db.SaveChangesAsync();
            return file;
        }

        /// <summary>The state of a repository's <c>.hatch/dependencies.json</c> on a trunk, as a prior check against it left it.</summary>
        public async Task<EfHatchDependencyFile> DependencyFileAsync(
            EfHatchProjectRepository repo, string trunk, string state,
            IReadOnlyList<DeclaredDependency>? entries = null, string? problem = null, string? sha = null)
        {
            var file = new EfHatchDependencyFile
            {
                Remote = repo.Remote,
                Canonical = repo.Canonical,
                Trunk = trunk,
                Sha = sha ?? new string('a', 40),
                State = state,
                Entries = entries is null ? null : EfHatchDependencyFile.WriteEntries(entries),
                Problem = problem,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            };

            Db.DependencyFiles.Add(file);
            await Db.SaveChangesAsync();
            return file;
        }

        /// <summary>
        /// A project's landing policy and check requirement, written straight
        /// onto the row - what the write route accepts and refuses is a
        /// separate task's business; these tests are about what the
        /// dispatcher carries once it is set.
        /// </summary>
        public async Task SetLandingAsync(string? landing = null, bool? checksRequired = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            if (landing is not null) project.Landing = landing;
            if (checksRequired is not null) project.ChecksRequired = checksRequired.Value;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// An issue given to somebody, written straight to the columns - what
        /// the route that writes them accepts and refuses is
        /// <see cref="AssigneeControllerTests"/>'s business, and these tests are
        /// about what the dispatcher does with an assignee once one is set. An
        /// id the directory does not know is how a deleted person and a revoked
        /// key are written here, which is what they are.
        /// </summary>
        public async Task AssignAsync(EfHatchIssue issue, Guid? personId = null, Guid? apiKeyId = null)
        {
            issue.AssigneePersonId = personId;
            issue.AssigneeApiKeyId = apiKeyId;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// The pull request recorded on an issue, written straight onto the row
        /// - what the route that writes it accepts and refuses is
        /// <c>IssuesController</c>'s own business; these tests are about what a
        /// merge does with it once it is there.
        /// </summary>
        public async Task SetPullRequestAsync(EfHatchIssue issue, string url)
        {
            issue.PullRequestUrl = url;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// The forge's report on an issue's pull request - the merge state and
        /// the head sha it was read at - written straight onto the row, for the
        /// same reason <see cref="SetPullRequestAsync"/> is.
        /// </summary>
        public async Task SetPullRequestStateAsync(EfHatchIssue issue, string? mergeState, string? headSha)
        {
            issue.PullRequestMergeState = mergeState;
            issue.PullRequestHeadSha = headSha;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// An issue's own model and effort, set straight on the row - what the
        /// route that writes them refuses and permits is
        /// <see cref="IssuePlaybookControllerTests"/>'s business, and these
        /// tests are about what the dispatcher does with them once set.
        /// </summary>
        public async Task OverrideAsync(EfHatchIssue issue, string? model = null, string? effort = null)
        {
            issue.ModelOverride = model;
            issue.EffortOverride = effort;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// <em>This one first</em>, written straight onto the row. What the
        /// route that writes it accepts and refuses - and above all who may
        /// press it - is <see cref="IssueExpediteControllerTests"/>'s business;
        /// these tests are about what the dispatcher does with the level once
        /// it is set.
        /// </summary>
        public async Task ExpediteAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Expedited;
            await Db.SaveChangesAsync();
        }

        /// <summary>The same, one level up - see <see cref="ExpediteAsync"/>.</summary>
        public async Task EmergencyAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Emergency;
            await Db.SaveChangesAsync();
        }

        /// <summary>The same, one level below normal - see <see cref="ExpediteAsync"/>.</summary>
        public async Task LowAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Low;
            await Db.SaveChangesAsync();
        }

        /// <summary>The same, one level further down still - see <see cref="ExpediteAsync"/>.</summary>
        public async Task EconomyAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Economy;
            await Db.SaveChangesAsync();
        }

        private int nextRunner = 1;

        /// <summary>
        /// A runner's usage reading, written straight to the table the way
        /// <c>UtilizationControllerTests</c>' own <c>SeedAsync</c> does - what
        /// <see cref="Dispatch"/>'s economy gate reads through the same
        /// <see cref="Utilization.Of"/>. The runner's own name is manufactured,
        /// since these tests are about whose account a reading belongs to and
        /// how stale it is, never about the runner itself.
        /// </summary>
        public Task SeedUsageAsync(Guid forPersonId, DateTimeOffset readAt, (string Window, int Percent, DateTimeOffset? ResetsAt) window) =>
            SeedUsageAsync(forPersonId, readAt, new RunnerUsageWindowDto(window.Window, window.Window, window.Percent, window.ResetsAt));

        public async Task SeedUsageAsync(Guid forPersonId, DateTimeOffset readAt, params RunnerUsageWindowDto[] windows)
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = $"economy-test:/checkouts/{nextRunner++}",
                Kind = EfHatchRunner.LoopKind,
                FirstSeenAt = readAt,
                LastSeenAt = readAt,
                State = EfHatchRunner.Running,
                ForPersonId = forPersonId,
                UsageReadAt = readAt,
                Usage = JsonSerializer.Serialize(windows),
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>The same, the one level that is also a gate - see <see cref="ExpediteAsync"/>.</summary>
        public async Task PauseAsync(EfHatchIssue issue)
        {
            issue.Priority = PriorityLevels.Paused;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A person's hold, written straight onto the row - what sets it from
        /// the web is out of scope here; these tests are about what
        /// <see cref="Dispatch.Blocked"/> does with it once set.
        /// </summary>
        public async Task HoldAsync(EfHatchIssue issue)
        {
            issue.Held = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A person's human-work override, written straight onto the row -
        /// what sets it from the API is <see cref="IssueHumanWorkControllerTests"/>'s
        /// business; these tests are about what <see cref="Dispatch.Blocked"/>
        /// does with it once set. <see langword="null"/> is inherit.
        /// </summary>
        public async Task HumanWorkAsync(EfHatchIssue issue, bool? value, bool local = false)
        {
            issue.HumanWork = value;
            issue.HumanWorkLocal = local && value == true ? true : null;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// The mark itself, written straight onto the row - what sets it is
        /// HA-341's next task; these tests are about what
        /// <see cref="Dispatch.Blocked"/> does with it once set.
        /// </summary>
        public async Task StallAsync(EfHatchIssue issue, DateTimeOffset at, string? why = null)
        {
            issue.StalledAt = at;
            issue.StalledWhy = why;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Express, written straight onto the row - what the route that writes
        /// it accepts and refuses is <see cref="IssuePreApprovalControllerTests"/>'s
        /// business; these tests are about what the dispatcher does with the
        /// flag once it is set.
        /// </summary>
        public async Task ExpressAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.Express;
            await Db.SaveChangesAsync();
        }

        /// <summary>The same, one level up - see <see cref="ExpressAsync"/>.</summary>
        public async Task PreApproveAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.PreApproved;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// The no-code declaration, written straight onto the row - what the
        /// route that writes it accepts and refuses is
        /// <see cref="IssueNoCodeControllerTests"/>'s business.
        /// </summary>
        public async Task DeclareNoCodeAsync(EfHatchIssue issue, string reason)
        {
            issue.NoCode = reason;
            issue.NoCodeAt = Now;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Pre-approved, one level past Express - see <see cref="ExpressAsync"/>.
        /// What HopKind's Approve arm requires alongside a mergeable review row.
        /// </summary>
        public async Task PreApprovedAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.PreApproved;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// <em>Express skips</em>, written straight onto the column - what the
        /// route that writes it accepts and refuses is
        /// <c>StatusesController.PutExpressSkips</c>'s own tests; these tests
        /// are about what the dispatcher does with a ticked column once it is
        /// there.
        /// </summary>
        public async Task TickExpressSkipsAsync(int statusId)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.ExpressSkips = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// <em>ParentPulls</em>, written straight onto the column - what the
        /// route that writes it accepts and refuses is
        /// <c>StatusesController.PutParentPulls</c>'s own tests; these tests
        /// are about what the dispatcher does with a ticked column once it is
        /// there - see HA-149.
        /// </summary>
        public async Task TickParentPullsAsync(int statusId)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.ParentPulls = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// <em>Code written here</em>, written straight onto the column - what
        /// the route that writes it accepts and refuses is HAT-3's, in
        /// <c>IssuesControllerTests</c>; these tests are about what the
        /// dispatcher does with a ticked column once it is there - see HAT-2.
        /// </summary>
        public async Task TickImplementationAsync(int statusId)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.IsImplementation = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A check column between <see cref="InProgress"/> and <see cref="Review"/>,
        /// with an <c>IsCheck</c> playbook feeding it from <see cref="InProgress"/> -
        /// for a verdict test, which needs somewhere for a check session's claim
        /// to stand. The stock harness draws no such column, so
        /// <see cref="Columns.Implementation"/> falls back to measuring off
        /// <see cref="Columns.AwaitingReview"/>'s feeder - which, once this column
        /// sits immediately before <see cref="Review"/>, would be this column and
        /// not <see cref="InProgress"/>. <see cref="TickImplementationAsync"/> is
        /// called here for that reason, so the fallback never has to run.
        /// </summary>
        public async Task<int> CheckingAsync()
        {
            var checking = new EfHatchStatus { Name = "checking", SortOrder = 33 };
            Db.Statuses.Add(checking);
            await Db.SaveChangesAsync();

            var playbook = Playbook(InProgress, checking.Id, "", "sonnet", isCheck: true);
            Db.Playbooks.Add(playbook);
            await Db.SaveChangesAsync();

            await TickImplementationAsync(InProgress);

            Checking = checking.Id;
            return playbook.Id;
        }

        /// <summary>
        /// Turns the stock board into Draft, Inbox, Backlog, To Do, Building,
        /// Rule Check, QA, Ready to Merge, Done, keeping every stock id: the
        /// five stock columns are renamed, four are added, and the deferred
        /// siding stays between Building and Rule Check. Backlog pulls. On
        /// this board the measured implementation column is QA, not Building.
        /// </summary>
        public async Task<NineColumns> NineColumnsAsync()
        {
            async Task Rename(int id, string name) => (await Db.Statuses.FirstAsync(s => s.Id == id)).Name = name;
            await Rename(Inbox, "Inbox");
            await Rename(Todo, "To Do");
            await Rename(InProgress, "Building");
            await Rename(Review, "Ready to Merge");
            await Rename(Done, "Done");

            var draft = new EfHatchStatus { Name = "Draft", SortOrder = 5 };
            var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 15, ParentPulls = true };
            var ruleCheck = new EfHatchStatus { Name = "Rule Check", SortOrder = 33 };
            var qa = new EfHatchStatus { Name = "QA", SortOrder = 34 };
            Db.AddRange(draft, backlog, ruleCheck, qa);
            await Db.SaveChangesAsync();

            Db.AddRange(
                Playbook(InProgress, ruleCheck.Id, "", "sonnet"),
                Playbook(ruleCheck.Id, qa.Id, "", "sonnet"),
                Playbook(qa.Id, Review, "", "sonnet"));
            await Db.SaveChangesAsync();

            return new NineColumns(draft.Id, backlog.Id, ruleCheck.Id, qa.Id);
        }

        /// <summary>
        /// Turns the WIP section on: the named columns count towards it, and
        /// one limit row for stories and bugs - what the settings route accepts
        /// and refuses is out of scope here (see <c>WipMoveTests</c>); these
        /// tests are about what the dispatcher does with the section once it
        /// exists.
        /// </summary>
        public async Task WipAsync(int limit, params int[] statusIds)
        {
            foreach (var id in statusIds)
            {
                var status = await Db.Statuses.FirstAsync(s => s.Id == id);
                status.IsWip = true;
            }

            Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = limit });
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Turns the WIP section on with no <c>WipLimits</c> row at all - what
        /// HA-112's own setup starts from, since an epic's limit holds whether
        /// or not the section-wide one is set.
        /// </summary>
        public async Task TickWipAsync(params int[] statusIds)
        {
            foreach (var id in statusIds)
            {
                var status = await Db.Statuses.FirstAsync(s => s.Id == id);
                status.IsWip = true;
            }

            await Db.SaveChangesAsync();
        }

        /// <summary>The same as <see cref="WipAsync"/>, for the epic slice.</summary>
        public async Task EpicWipAsync(int limit, params int[] statusIds)
        {
            foreach (var id in statusIds)
            {
                var status = await Db.Statuses.FirstAsync(s => s.Id == id);
                status.IsWip = true;
            }

            Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.Epics, Limit = limit });
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// One epic's own <c>WipLimit</c>, written straight onto the row - what
        /// <c>IssueWipLimitController</c> accepts and refuses is its own tests'
        /// business; these tests are about what HA-112's fold does with the
        /// limit once it is set.
        /// </summary>
        public async Task SetEpicLimitAsync(EfHatchIssue epic, int limit)
        {
            epic.WipLimit = limit;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A lease, written straight onto the row. What the claim endpoints
        /// accept and refuse is IssueClaimTests' business; these tests are
        /// about what the dispatcher does with a claim once it is there, which
        /// is why the columns are the input.
        /// </summary>
        public async Task<Guid> ClaimAsync(
            EfHatchIssue issue, string by = "hatch", string runner = "somewhere:/checkouts/one", int? playbookId = null)
        {
            var token = Guid.NewGuid();
            var now = Time.GetUtcNow();

            issue.ClaimToken = token;
            issue.ClaimedBy = by;
            issue.ClaimRunner = runner;
            issue.ClaimedAt = now;
            issue.ClaimHeartbeatAt = now;
            issue.ClaimPlaybookId = playbookId;
            await Db.SaveChangesAsync();

            return token;
        }

        /// <summary>
        /// A question on an issue, written straight to the table - these tests
        /// are about what a question does to a dispatch, and the endpoint that
        /// writes one is covered where the rest of the comment rules are.
        /// </summary>
        public async Task<EfHatchComment> AskAsync(EfHatchIssue issue, string body)
        {
            var comment = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "hatch-agent",
                Body = body,
                Kind = EfHatchComment.Question,
                CreatedAt = Now,
            };

            Db.Comments.Add(comment);
            await Db.SaveChangesAsync();
            return comment;
        }

        /// <summary>
        /// An event written straight to the trail, at whatever instant a test
        /// says - what a scan's newest-event read is judged against, and what
        /// the let-go count folds over.
        /// </summary>
        public async Task LogEventAsync(EfHatchIssue issue, string kind, object? payload, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id,
                Actor = "hatch-agent",
                Kind = kind,
                Payload = payload is null ? null : JsonSerializer.Serialize(payload),
                At = at,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>A comment of any kind, written straight to the table, optionally already delivered.</summary>
        public async Task SayAsync(EfHatchIssue issue, string kind, string body, DateTimeOffset? deliveredAt = null)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "Nathan",
                Body = body,
                Kind = kind,
                CreatedAt = Now,
                DeliveredAt = deliveredAt,
                DeliveredTo = deliveredAt is null ? null : "somewhere:/checkouts/one",
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// One issue made to wait on another, written straight to the table -
        /// these tests are about what an edge does to a dispatch, and what the
        /// route that writes one refuses is
        /// <see cref="IssueDependenciesControllerTests"/>'s business.
        /// </summary>
        public async Task DependsAsync(EfHatchIssue issue, EfHatchIssue blocker)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency
            {
                IssueId = issue.Id,
                DependsOnId = blocker.Id,
                CreatedBy = "hatch-agent",
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A check session's verdict, written straight to the table - what the
        /// route that writes it accepts and refuses is HA-554's business; these
        /// tests are about what the apply endpoint does with a row once it is
        /// there.
        /// </summary>
        public async Task<EfHatchVerdict> RecordVerdictAsync(
            EfHatchIssue issue, int playbookId, Guid token, string verdict, string? findings = null, DateTimeOffset? appliedAt = null)
        {
            var row = new EfHatchVerdict
            {
                IssueId = issue.Id,
                PlaybookId = playbookId,
                StatusId = issue.StatusId,
                Verdict = verdict,
                Findings = findings,
                Author = "hatch-agent",
                ClaimToken = token,
                CreatedAt = Now,
                AppliedAt = appliedAt,
            };

            Db.Verdicts.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task AnswerAsync(EfHatchIssue issue, EfHatchComment question, string body)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "operator",
                Body = body,
                Kind = EfHatchComment.Answer,
                AnswersId = question.Id,
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// The conflict playbook: the review column to itself, for every type -
        /// what the migration seeds, and what an operator deleting the row turns off.
        /// </summary>
        public async Task ConflictPlaybookAsync(string types = "")
        {
            Db.Playbooks.Add(Playbook(Review, Review, types, "sonnet"));
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A runner's verdict, written straight to the table - what the route
        /// that takes them accepts and refuses is <see cref="MergeCheckControllerTests"/>'
        /// business, and these tests are about what the dispatcher does with one.
        /// </summary>
        public async Task VerdictAsync(
            EfHatchIssue issue, string verdict, string remote = "https://example.com/o/r", string trunk = "main",
            bool? holdsTrunk = null, params string[] files)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Trunk = trunk,
                TrunkSha = new string('a', 40),
                Verdict = verdict,
                Branch = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? "aer-1-thing" : null,
                BranchSha = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? new string('b', 40) : null,
                Files = files.Length == 0 ? null : string.Join('\n', files),
                HoldsTrunk = holdsTrunk,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A runner's build verdict, written straight to the table, for the same
        /// reason <see cref="VerdictAsync"/> is. About the sha the merge verdict
        /// helper gives its branch unless a test says otherwise.
        /// </summary>
        public async Task BuildAsync(
            EfHatchIssue issue, string verdict, string remote = "https://example.com/o/r", string? sha = null,
            params string[] failing)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Branch = "aer-1-thing",
                Sha = sha ?? new string('b', 40),
                ShaSince = Now,
                Verdict = verdict,
                Failing = EfHatchBuildCheck.WriteFailing(
                    (failing.Length == 0 && verdict == BuildVerdicts.Failed ? ["api"] : failing)
                        .Select(n => new FailingCheckDto(n)).ToList()),
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A landing a runner or the author recorded, written straight to the
        /// table for the same reason <see cref="VerdictAsync"/> is. Contained
        /// by <paramref name="containedBy"/> when given - the sha a runner saw
        /// it on the trunk at - and unseen otherwise.
        /// </summary>
        public async Task LandingAsync(
            EfHatchIssue issue, string sha, string? containedBy = null,
            string remote = "https://example.com/o/r", string trunk = "main")
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.Landings.Add(new EfHatchLanding
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Trunk = trunk,
                Sha = sha,
                ContainedBy = containedBy,
                RecordedAt = Now,
                CheckedAt = containedBy is null ? null : Now,
                RecordedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>A runner's read of the trunk's build, written straight to the table.</summary>
        public async Task TrunkBuildAsync(
            string trunk, string sha, string verdict, string remote = "https://example.com/o/r",
            IReadOnlyList<FailingCheckDto>? failing = null, EfHatchIssue? fix = null,
            IReadOnlyList<string>? outageChecks = null)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                OutageChecks = outageChecks is null ? null : EfHatchTrunkBuild.WriteOutageChecks(outageChecks),
                Failing = failing is null ? null : EfHatchBuildCheck.WriteFailing(failing),
                FailingSince = failing is null ? null : Now.AddHours(-3),
                FixIssueId = fix?.Id,
                Remote = remote,
                Canonical = canonical!,
                Trunk = trunk,
                Sha = sha,
                ShaSince = Now,
                Verdict = verdict,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A remote bound to the project, written straight to the table in
        /// the order it is called - every issue <see cref="FileAsync"/> files
        /// lands in the one shared <c>AER</c> project, so every test binds
        /// against the same list. What the route that writes these accepts
        /// and refuses is <see cref="ProjectsControllerTests"/>'s business.
        /// </summary>
        public async Task<EfHatchProjectRepository> BindRepositoryAsync(string remote, string? baseBranch = null)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var repo = new EfHatchProjectRepository
            {
                ProjectId = ProjectId,
                Remote = remote,
                Canonical = canonical!,
                BaseBranch = baseBranch,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            };

            Db.ProjectRepositories.Add(repo);
            await Db.SaveChangesAsync();
            return repo;
        }

        /// <summary>A live key with no beat of its own, minted through <see cref="Keys"/> - the identity a session is held against.</summary>
        public async Task<EfApiKey> AddKeyAsync(string name, Guid? ownerPersonId = null)
        {
            var created = await Keys.CreateApiKeyAsync(name, ownerPersonId, default);
            return created!.Key;
        }

        /// <summary>
        /// A live loop session for a key, carrying only the fields
        /// <see cref="RunnerDeclaration"/>'s session overload actually reads.
        /// </summary>
        public async Task<EfHatchRunnerSession> AddSessionAsync(
            EfApiKey key, string? where = null, IReadOnlyList<string>? projects = null, bool? refusesDangerous = null,
            string? remotes = null, bool? mine = null, string? under = null, string? agent = null, DateTimeOffset? at = null,
            bool? standing = null, string? models = null, string? has = null, string? drivesTold = null,
            string? signing = null, string? signingWhy = null, string? forge = null, string? forgeWhy = null)
        {
            var session = new EfHatchRunnerSession
            {
                ApiKeyId = key.Id,
                Kind = EfHatchRunner.LoopKind,
                State = EfHatchRunner.Running,
                StartedAt = at ?? Now,
                LastSeenAt = at ?? Now,
                Where = where,
                Remotes = remotes,
                Projects = projects is null ? null : string.Join('\n', projects),
                RefusesDangerous = refusesDangerous,
                Mine = mine,
                Under = under,
                Agent = agent,
                Standing = standing,
                Models = models,
                Has = has,
                DrivesTold = drivesTold,
                Signing = signing,
                SigningWhy = signingWhy,
                Forge = forge,
                ForgeWhy = forgeWhy,
            };
            Db.RunnerSessions.Add(session);
            await Db.SaveChangesAsync();
            return session;
        }

        /// <summary>The project's own required tags, written straight onto the row.</summary>
        public async Task RequireTagsAsync(params string[] tags)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue's own required tags, written straight to its row - see <see cref="RequireTagsAsync"/> for the project's.</summary>
        public async Task TagAsync(EfHatchIssue issue, params string[] tags)
        {
            issue.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>A column's own required tags, written straight to its row - see <see cref="RequireTagsAsync"/> for the project's.</summary>
        public async Task TagColumnAsync(int statusId, params string[] tags)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }
    }

    /// <summary>
    /// A board with the shape the Playbooks migration leaves behind, and the
    /// three playbook rows these tests reason about - a type-specific one, a
    /// catch-all beside it, and one for the column further right.
    /// </summary>
    private static async Task<Harness> NewAsync(string publicBaseUrl = "", IssueClaims? claims = null, ISiteSettingsService? siteSettings = null)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };

        // Sorted into the middle of the board on purpose. Every landmark below
        // is measured off the columns the board draws, so a siding sitting
        // between two lanes has to change none of them - and if it ever does,
        // half of these tests say so at once.
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 32, IsDeferred = true };
        db.AddRange(project, inbox, todo, doing, review, done, shelved);
        await db.SaveChangesAsync();

        db.AddRange(
            Playbook(todo.Id, doing.Id, "epic", "opus"),
            Playbook(todo.Id, doing.Id, "", "sonnet"),
            Playbook(doing.Id, review.Id, "", "sonnet"));
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();

        // One clock the tests can move, because the whole point of a lazily
        // expiring lease is that nothing has to run for it to end - advancing
        // this is the only way a claim dies.
        var time = new FakeTimeProvider(Now);

        var caller = new StubCallerIdentity
        {
            Key = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now },
        };

        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);
        var sessions = new RunnerSessions(runners);

        return new Harness
        {
            Db = db,
            Time = time,
            Actors = actors,
            Keys = keys,
            Sessions = sessions,
            Work = new WorkController(
                db, actors, claims ?? TestClaims.With(), time, Options.Create(new HatchOptions { PublicBaseUrl = publicBaseUrl }),
                new RankService(db), caller, runners, keys, sessions,
                new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = publicBaseUrl })), db),
                siteSettings: siteSettings),
            Overturn = new QuestionOverturnController(db, new RankService(db), caller, time),
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon()),
            Statuses = new StatusesController(db, new StubActorDirectory(), caller, time, NullLogger<StatusesController>.Instance),
            Playbooks = new PlaybooksController(db, new FakeTimeProvider(Now), new StubCallerIdentity())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { Request = { Headers = { ["Sec-Fetch-Mode"] = "navigate" } } },
                },
            },
            Caller = caller,
            ProjectId = project.Id,
            Inbox = inbox.Id,
            Todo = todo.Id,
            InProgress = doing.Id,
            Review = review.Id,
            Done = done.Id,
            Shelved = shelved.Id,
        };
    }

    /// <summary>Whoever the test says is holding the phone - a key, ordinarily, because the loop is what calls a hop.</summary>
    public sealed class StubCallerIdentity : ICallerIdentity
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

    /// <summary>
    /// The one row of a scan of a board with one issue on it - so that a test
    /// about a single fold says which fold and nothing about arithmetic.
    /// </summary>
    private static QueueEntryDto Only(ActionResult<IReadOnlyList<QueueEntryDto>> result) => Assert.Single(Value(result));

    /// <summary>The display key of an issue these tests filed directly.</summary>
    private static string Key(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

    /// <summary>The same, for an issue filed in a second project - see <see cref="Harness.AddProjectAsync"/>.</summary>
    private static string Key(string projectKey, EfHatchIssue issue) => IssueKey.Format(projectKey, issue.Number);

    private static EfHatchPlaybook Playbook(
        int from, int to, string types, string model, string shape = "any", int? briefLimit = null,
        int? projectId = null, bool isCheck = false, IReadOnlyList<string>? deniedTools = null) => new()
    {
        FromStatusId = from,
        ToStatusId = to,
        Types = types,
        Shape = shape,
        Prompt = "do the thing",
        Model = model,
        Effort = "high",
        BriefLimit = briefLimit,
        DeniedTools = EfHatchPlaybook.WriteDeniedTools(deniedTools),
        ProjectId = projectId,
        IsCheck = isCheck,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    /// <summary>A row off a repo-sourced project's own <c>.hatch/playbooks.yaml</c> copy, resolved rather than read off a table.</summary>
    private static PlaybookFileRow FileRow(
        int from, int to, IReadOnlyList<string>? types = null, string shape = "any", string model = "sonnet") =>
        new(from, to, types ?? [], shape, "do the thing", model, "high", null, null, [], false);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
