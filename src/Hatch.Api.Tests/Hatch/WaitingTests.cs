using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The waiting list: one ranked answer to what waits on a person - what each item holds and frees, how a
/// ticket that waits for several reasons folds into one item, who can clear it, and that the Ballot counts
/// what a question holds by the same code.
/// </summary>
public class WaitingTests
{
    private static readonly DateTimeOffset Now = AttentionControllerTests.Now;

    private static string Key(EfHatchIssue issue) => AttentionControllerTests.Key(issue);

    private static async Task<WaitingDto> ListAsync(Waiting reader, bool forMe = false, params int[] projects) =>
        await reader.ReadAsync(forMe, projects, default);

    /// <summary>A question asked on an issue, with a menu of options where <paramref name="options"/> says.</summary>
    private static async Task<EfHatchComment> AskAsync(
        AttentionControllerTests.Harness h, EfHatchIssue issue, string body, bool options = false, DateTimeOffset? at = null, string? level = null)
    {
        var comment = new EfHatchComment
        {
            IssueId = issue.Id,
            Author = "hatch-agent",
            Body = body,
            Kind = EfHatchComment.Question,
            Level = level,
            Options = options ? Questions.WriteOptions([new QuestionOptionDto("yes"), new QuestionOptionDto("no")]) : null,
            CreatedAt = at ?? Now,
        };

        h.Db.Comments.Add(comment);
        await h.Db.SaveChangesAsync();
        return comment;
    }

    private static EfPerson APerson(PersonRole role = PersonRole.User) =>
        new() { Id = Guid.NewGuid(), Name = "Ada", Role = role, CreatedAt = Now, UpdatedAt = Now };

    // ---- The list ----

    [Fact]
    public async Task TheBoardGivesOneList_WithTheMostHeldForTheLeastTimeFirst()
    {
        var h = await AttentionControllerTests.NewAsync();
        var epic = await h.FileAsync("epic", "a decision over three tasks", h.Todo, rank: 1024);
        // In the first column: a ticket still being written is nobody's ready step, so only the question speaks for them.
        for (var i = 0; i < 3; i++) await h.FileAsync("task", $"under {i}", h.Inbox, rank: 2048 + i, parentId: epic.Id);
        await AskAsync(h, epic, "which way?");

        var review = await h.FileAsync("story", "to review", h.Review, rank: 1024, pullRequestUrl: "https://forge.example/pulls/1");
        var stalled = await h.FileAsync("story", "held by a person", h.Todo, rank: 4096);
        stalled.Held = true;
        var human = await h.FileAsync("story", "a person's to do", h.Todo, rank: 5120);
        human.HumanWork = true;
        await h.Db.SaveChangesAsync();

        var list = await ListAsync(h.Waiting);

        // Holds divided by minutes: the question holds four for three minutes, the stalled ticket one for three,
        // the review one for ten, the human work one for thirty.
        Assert.Equal([Key(epic), Key(stalled), Key(review), Key(human)], list.Items.Select(i => i.Key));
        Assert.Equal(
            [WaitingKinds.QuestionProse, WaitingKinds.Stalled, WaitingKinds.Review, WaitingKinds.HumanWork],
            list.Items.Select(i => i.Kind));
        Assert.Equal([3, 3, 10, 30], list.Items.Select(i => i.Minutes));
        Assert.Equal([4, 1, 1, 1], list.Items.Select(i => i.Holds));
        Assert.Equal([4, 1, 1, 1], list.Items.Select(i => i.Frees));
        Assert.Equal(
            [WaitingClearers.Person, WaitingClearers.Person, WaitingClearers.Approver, WaitingClearers.Person],
            list.Items.Select(i => i.ClearedBy));
        Assert.All(list.Items, i => Assert.False(string.IsNullOrWhiteSpace(i.Do) || string.IsNullOrWhiteSpace(i.Why)));
    }

    [Fact]
    public async Task AQuestionWithOptions_TakesOneMinute_AndOneInProseThree()
    {
        var h = await AttentionControllerTests.NewAsync();
        var pick = await h.FileAsync("task", "pick", h.Todo, rank: 1024);
        var write = await h.FileAsync("task", "write", h.Todo, rank: 2048);
        await AskAsync(h, pick, "which?", options: true);
        await AskAsync(h, write, "why?");

        var list = await ListAsync(h.Waiting);

        Assert.Equal([WaitingKinds.QuestionOptions, WaitingKinds.QuestionProse], list.Items.Select(i => i.Kind));
        Assert.Equal([1, 3], list.Items.Select(i => i.Minutes));
    }

    [Fact]
    public async Task AGooseFindingStuckAndAskedAbout_IsOneItemWithThreeReasons()
    {
        var h = await AttentionControllerTests.NewAsync();
        var one = await h.FileAsync("task", "waits on its twin", h.Todo, rank: 1024);
        var two = await h.FileAsync("task", "waits on the first", h.Todo, rank: 2048);

        // A ring: each waits on the other, which the board reads as stuck.
        await h.DependsAsync(one, two);
        await h.DependsAsync(two, one);
        await AskAsync(h, one, "which should go first?");
        h.Db.GooseFindings.Add(new EfHatchGooseFinding
        {
            Check = "stuck", Subject = "AER", Token = Key(one), ProjectId = h.ProjectId,
            BeganAt = Now.AddHours(-2), OpenedAt = Now.AddHours(-1), Sentence = "it has stood still",
        });
        await h.Db.SaveChangesAsync();

        var list = await ListAsync(h.Waiting);

        var item = Assert.Single(list.Items, i => i.Key == Key(one));
        Assert.Equal(WaitingKinds.QuestionProse, item.Kind);
        Assert.Equal([WaitingKinds.GooseFinding, WaitingKinds.Stuck], item.Also.Select(r => r.Kind));
        Assert.All(item.Also, r => Assert.False(string.IsNullOrWhiteSpace(r.Why)));
    }

    [Fact]
    public async Task ATicketWaitingOnTwoItems_CountsInBothHoldsAndInNeitherFrees()
    {
        var h = await AttentionControllerTests.NewAsync();
        var first = await h.FileAsync("task", "first question", h.Todo, rank: 1024);
        var second = await h.FileAsync("task", "second question", h.Todo, rank: 2048);
        var both = await h.FileAsync("task", "waits on both", h.Todo, rank: 3072);
        await h.DependsAsync(both, first);
        await h.DependsAsync(both, second);
        await AskAsync(h, first, "one?");
        await AskAsync(h, second, "two?");

        var list = await ListAsync(h.Waiting);

        // Each holds its own ticket and the one that waits on both; neither frees that one alone.
        Assert.Equal([Key(first), Key(second)], list.Items.Select(i => i.Key));
        Assert.Equal([2, 2], list.Items.Select(i => i.Holds));
        Assert.Equal([1, 1], list.Items.Select(i => i.Frees));
    }

    [Fact]
    public async Task HoldsFollowDependsToTheEnd_AndTakeTheOpenTicketsUnderADependent()
    {
        var h = await AttentionControllerTests.NewAsync();
        var asked = await h.FileAsync("task", "asked", h.Todo, rank: 1024);
        var next = await h.FileAsync("epic", "waits on the asked one", h.Todo, rank: 2048);
        var under = await h.FileAsync("task", "under that epic", h.Todo, rank: 3072, parentId: next.Id);
        await h.FileAsync("task", "done under it", h.Done, rank: 4096, parentId: next.Id);
        var last = await h.FileAsync("task", "waits on the epic's task", h.Todo, rank: 5120);
        await h.DependsAsync(next, asked);
        await h.DependsAsync(last, under);
        await AskAsync(h, asked, "go?");

        var item = Assert.Single((await ListAsync(h.Waiting)).Items, i => i.Key == Key(asked));

        // asked, the epic, its open task, and the ticket that waits on that task. Not the one already done.
        Assert.Equal(4, item.Holds);
    }

    [Fact]
    public async Task ADependencyRing_EndsTheWalk()
    {
        var h = await AttentionControllerTests.NewAsync();
        var one = await h.FileAsync("task", "one", h.Todo, rank: 1024);
        var two = await h.FileAsync("task", "two", h.Todo, rank: 2048);
        await h.DependsAsync(one, two);
        await h.DependsAsync(two, one);
        await AskAsync(h, one, "which?");

        var item = Assert.Single((await ListAsync(h.Waiting)).Items, i => i.Key == Key(one));

        Assert.Equal(2, item.Holds);
    }

    // ---- Every list is read or named ----

    [Fact]
    public void EveryListOnAttentionDto_IsInTheReadOrNamedTheLoopsOwn()
    {
        var named = Waiting.Sources.Concat(Waiting.LoopsOwn.Keys).ToHashSet();
        var properties = typeof(AttentionDto).GetProperties().Select(p => p.Name).ToList();

        var unnamed = properties.Where(p => !named.Contains(p)).ToList();
        Assert.True(
            unnamed.Count == 0,
            $"AttentionDto.{string.Join(", AttentionDto.", unnamed)} is neither read by the waiting list (Waiting.Sources) nor named the loop's own, with a reason (Waiting.LoopsOwn).");

        var stale = named.Where(n => !properties.Contains(n)).ToList();
        Assert.True(stale.Count == 0, $"{string.Join(", ", stale)} is no longer a property of AttentionDto.");

        var both = Waiting.Sources.Intersect(Waiting.LoopsOwn.Keys).ToList();
        Assert.True(both.Count == 0, $"{string.Join(", ", both)} is both read and named the loop's own.");

        Assert.All(Waiting.LoopsOwn, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{pair.Key} has no reason."));
    }

    [Fact]
    public void EveryKind_HasMinutes_AndTheTableIsInOrder()
    {
        Assert.Equal(15, WaitingKinds.All.Count);
        Assert.Equal(WaitingKinds.All.Count, WaitingKinds.All.Distinct().Count());
        Assert.All(WaitingKinds.All, kind => Assert.True(WaitingMinutes.For(kind) > 0));
        Assert.Equal(30, WaitingMinutes.For(WaitingKinds.HumanWork));
        Assert.Equal(10, WaitingMinutes.For(WaitingKinds.Review));
    }

    // ---- Who it is for ----

    [Fact]
    public async Task ForMe_LeavesOutWhatThePersonCannotSeeOrMayNotDo()
    {
        var h = await AttentionControllerTests.NewAsync();
        var asked = await h.FileAsync("task", "asked", h.Todo, rank: 1024);
        var review = await h.FileAsync("story", "to review", h.Review, rank: 1024, pullRequestUrl: "https://forge.example/pulls/1");
        var human = await h.FileAsync("story", "to do", h.Todo, rank: 2048);
        human.HumanWork = true;
        await h.Db.SaveChangesAsync();
        await AskAsync(h, asked, "which?");

        // Past three sweeps' worth of silence the goose has stopped, which only an admin clears.
        h.Db.GooseRuns.Add(new EfHatchGooseRun { FirstRanAt = Now.AddHours(-1), LastRanAt = Now, Sweeps = 3 });
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromSeconds(3 * GooseSettings.IntervalSeconds(new HatchOptions()) + 1));

        var person = APerson();
        h.Caller.Person = person;

        var everything = await ListAsync(h.Waiting);
        Assert.Contains(everything.Items, i => i.Kind == WaitingKinds.GooseStopped);
        Assert.Contains(everything.Items, i => i.Key == Key(review));

        // A user who approves nothing: the question and the human work, and neither the review nor the goose.
        var mine = await ListAsync(h.Waiting, forMe: true);
        Assert.Equal(
            new[] { Key(asked), Key(human) }.Order(),
            mine.Items.Select(i => i.Key!).Order());

        await h.MemberAsync(h.ProjectId, person.Id, ProjectMemberRole.Approver);
        Assert.Contains(Key(review), (await ListAsync(h.Waiting, forMe: true)).Items.Select(i => i.Key));

        person.Role = PersonRole.Admin;
        Assert.Contains((await ListAsync(h.Waiting, forMe: true)).Items, i => i.Kind == WaitingKinds.GooseStopped);

        // A key is read as its owner.
        person.Role = PersonRole.User;
        var key = await h.AddKeyAsync("a loop", person.Id);
        key.Owner = person;
        h.Caller.Person = null;
        h.Caller.ApiKey = key;
        Assert.Contains(Key(review), (await ListAsync(h.Waiting, forMe: true)).Items.Select(i => i.Key));

        // Nobody known, nothing is for them.
        h.Caller.ApiKey = null;
        Assert.Empty((await ListAsync(h.Waiting, forMe: true)).Items);
    }

    [Fact]
    public async Task ANarrowedReader_NeverSeesAnotherProjectsKey_AndCountsItsHiddenTickets()
    {
        var h = await AttentionControllerTests.NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var asked = await h.FileAsync("task", "asked here", h.Todo, rank: 1024);
        var hiddenDependent = await h.FileAsync("task", "waits on it from another project", h.Todo, rank: 2048, projectId: other);
        var hiddenAsked = await h.FileAsync("task", "asked there", h.Todo, rank: 3072, projectId: other);
        await h.DependsAsync(hiddenDependent, asked);
        await AskAsync(h, asked, "here?");
        await AskAsync(h, hiddenAsked, "there?");

        var whole = await ListAsync(h.Waiting);
        var narrowed = await ListAsync(h.WaitingFor(h.ProjectId));

        Assert.Equal(2, whole.Items.Count);

        var item = Assert.Single(narrowed.Items);
        Assert.Equal(Key(asked), item.Key);

        // A count, never a name: the dependent in the other project is held, and nothing here says its key.
        Assert.Equal(2, item.Holds);
        Assert.DoesNotContain("OTH", JsonSerializer.Serialize(narrowed));

        // And the Ballot counts it the same way for the same reader.
        var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var ballot = Assert.Single((await Ballot.BuildAsync(scoped, [], default)).Questions);
        Assert.Equal(2, ballot.Holds);
    }

    // ---- For a named person, with no request behind it ----

    [Fact]
    public async Task ReadForAPerson_NeedsNoCaller_KeepsToTheirScope_AndMayClearWhatTheyMay()
    {
        var h = await AttentionControllerTests.NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var asked = await h.FileAsync("task", "asked here", h.Todo, rank: 1024);
        var review = await h.FileAsync("story", "to review", h.Review, rank: 1024, pullRequestUrl: "https://forge.example/pulls/1");
        var there = await h.FileAsync("task", "asked there", h.Todo, rank: 2048, projectId: other);
        await AskAsync(h, asked, "here?");
        await AskAsync(h, there, "there?");
        var person = APerson();

        // Nobody is calling: a listener has no request, so the caller names no one.
        Assert.Null(await h.Caller.PersonAsync(default));
        Assert.Empty((await ListAsync(h.Waiting, forMe: true)).Items);

        // The scope is the person's: nothing of the other project, and the review is an approver's to clear.
        var mine = await h.WaitingFor(h.ProjectId).ReadForAsync(person.Id, person, default);
        Assert.Equal([Key(asked)], mine.Items.Select(i => i.Key));
        Assert.DoesNotContain("OTH", JsonSerializer.Serialize(mine));

        await h.MemberAsync(h.ProjectId, person.Id, ProjectMemberRole.Approver);
        var approver = await h.WaitingFor(h.ProjectId).ReadForAsync(person.Id, person, default);
        Assert.Equal(new[] { Key(asked), Key(review) }.Order(), approver.Items.Select(i => i.Key!).Order());

        // The wall-off local person has no row and may clear all; anybody else with no row clears nothing.
        var local = await h.Waiting.ReadForAsync(global::Hatch.Api.Services.Auth.LocalCaller.PersonId, null, default);
        Assert.Equal(3, local.Items.Count);
        Assert.Empty((await h.Waiting.ReadForAsync(Guid.NewGuid(), null, default)).Items);
    }

    [Fact]
    public async Task ReadForAPerson_SendsThemTheirOwnRunnersFailure_AndNobodyElseThem()
    {
        var h = await AttentionControllerTests.NewAsync();
        h.Auth.Enabled = true;
        var ann = APerson();
        var bob = APerson();
        var key = await h.AddKeyAsync("one", ann.Id);
        await h.AddSessionAsync(key, "host:/checkouts/one");
        await h.FailAsync(key, "host:/checkouts/one", RunnerFailureKinds.Forge, "gh: not logged in", TimeSpan.FromMinutes(10), ended: false);

        // With no caller behind it the owner's runner is lost, which is why the read takes the person.
        Assert.Empty((await h.Waiting.ReadForAsync(Guid.NewGuid(), null, default)).Items);

        var theirs = await h.Waiting.ReadForAsync(ann.Id, ann, default);
        var item = Assert.Single(theirs.Items);
        Assert.Equal((WaitingKinds.RunnerFailing, "The runner one"), (item.Kind, item.Title));

        Assert.Empty((await h.Waiting.ReadForAsync(bob.Id, bob, default)).Items);
    }

    [Fact]
    public async Task ProjectId_NarrowsTheList_AndDropsWhatNamesNoProject()
    {
        var h = await AttentionControllerTests.NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var here = await h.FileAsync("task", "here", h.Todo, rank: 1024);
        var there = await h.FileAsync("task", "there", h.Todo, rank: 2048, projectId: other);
        await AskAsync(h, here, "here?");
        await AskAsync(h, there, "there?");

        Assert.Equal([Key(here)], (await ListAsync(h.Waiting, projects: h.ProjectId)).Items.Select(i => i.Key));
        Assert.Equal(2, (await ListAsync(h.Waiting)).Items.Count);
    }

    // ---- What is left out ----

    [Fact]
    public async Task APausedTicket_IsLeftOut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var paused = await h.FileAsync("task", "paused", h.Todo, rank: 1024);
        var open = await h.FileAsync("task", "open", h.Todo, rank: 2048);
        paused.Priority = PriorityLevels.Paused;
        await h.Db.SaveChangesAsync();
        await AskAsync(h, paused, "paused?");
        await AskAsync(h, open, "open?");

        Assert.Equal([Key(open)], (await ListAsync(h.Waiting)).Items.Select(i => i.Key));
    }

    [Fact]
    public async Task ATicketInAPausedProject_IsLeftOut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var here = await h.FileAsync("task", "here", h.Todo, rank: 1024);
        var there = await h.FileAsync("task", "there", h.Todo, rank: 2048, projectId: other);
        (await h.Db.Projects.FirstAsync(p => p.Id == other)).Priority = ProjectPriorities.Paused;
        await h.Db.SaveChangesAsync();
        await AskAsync(h, here, "here?");
        await AskAsync(h, there, "there?");

        Assert.Equal([Key(here)], (await ListAsync(h.Waiting)).Items.Select(i => i.Key));
    }

    [Fact]
    public async Task ATicketInTheBoardsFirstColumn_IsLeftOut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var draft = await h.FileAsync("task", "still being written", h.Inbox, rank: 1024);
        var open = await h.FileAsync("task", "open", h.Todo, rank: 2048);
        await AskAsync(h, draft, "draft?");
        await AskAsync(h, open, "open?");

        Assert.Equal([Key(open)], (await ListAsync(h.Waiting)).Items.Select(i => i.Key));
    }

    [Fact]
    public async Task ATicketMarkedLocal_IsLeftOut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var local = await h.FileAsync("task", "this machine's", h.Todo, rank: 1024);
        var open = await h.FileAsync("task", "open", h.Todo, rank: 2048);
        local.HumanWork = true;
        local.HumanWorkLocal = true;
        await h.Db.SaveChangesAsync();
        await AskAsync(h, local, "local?");
        await AskAsync(h, open, "open?");

        Assert.Equal([Key(open)], (await ListAsync(h.Waiting)).Items.Select(i => i.Key));
    }

    [Fact]
    public async Task ALookBack_IsLeftOut()
    {
        var h = await AttentionControllerTests.NewAsync();
        var decided = await h.FileAsync("task", "the loop decided", h.InProgress, rank: 1024);
        var open = await h.FileAsync("task", "open", h.Todo, rank: 2048);
        var question = await AskAsync(h, decided, "which route?", level: QuestionLevels.BuildName);
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = decided.Id, Author = "hatch-loop", Body = "Keep it.", Kind = EfHatchComment.Answer,
            AnswersId = question.Id, AuthorKind = ActorKind.Key, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        await AskAsync(h, open, "open?");

        Assert.Equal([Key(open)], (await ListAsync(h.Waiting)).Items.Select(i => i.Key));
    }

    // ---- The Ballot ----

    [Fact]
    public async Task TheBallotsHolds_AgreeWithTheListForEveryQuestion()
    {
        var h = await AttentionControllerTests.NewAsync();

        var epic = await h.FileAsync("epic", "an epic", h.Todo, rank: 1024);
        var task = await h.FileAsync("task", "under the epic", h.Todo, rank: 2048, parentId: epic.Id);
        var dependent = await h.FileAsync("story", "waits on that task", h.Todo, rank: 3072);
        await h.FileAsync("task", "under the dependent", h.Todo, rank: 4096, parentId: dependent.Id);
        await h.DependsAsync(dependent, task);

        // A question on an ambition holds the ambition and not the work beneath it.
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo, rank: 5120);
        await h.FileAsync("epic", "under the ambition", h.Todo, rank: 6144, parentId: ambition.Id);

        var lone = await h.FileAsync("task", "alone", h.Todo, rank: 7168);

        await AskAsync(h, epic, "on the epic?");
        await AskAsync(h, ambition, "on the ambition?", options: true);
        await AskAsync(h, lone, "on the lone one?");

        var ballot = (await Ballot.BuildAsync(h.Db, [], default)).Questions;
        var list = (await ListAsync(h.Waiting)).Items;

        Assert.Equal(3, ballot.Count);
        foreach (var entry in ballot)
        {
            var item = Assert.Single(list, i => i.Key == entry.Question.IssueKey);
            Assert.Equal(entry.Holds, item.Holds);
        }

        Assert.Equal(4, ballot.Single(q => q.Question.IssueKey == Key(epic)).Holds);
        Assert.Equal(1, ballot.Single(q => q.Question.IssueKey == Key(ambition)).Holds);
        Assert.Equal(1, ballot.Single(q => q.Question.IssueKey == Key(lone)).Holds);
    }
}
