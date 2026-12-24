using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The four buttons of a run that move a ticket - Approve, Close, Done and Start it - pressed in a direct message.
/// Each moves the ticket as the linked person by the body the issue page's move route runs, with the same refusals;
/// a person who may not make the move is never given the item, and a press from one is refused with nothing changed.
/// </summary>
public class ChatWaitingRunMovesTests
{
    private const string PullRequest = "https://forge.example.test/pull/7";

    private static async Task<RunWorld> OwnerAsync(bool wall = false)
    {
        var w = await RunWorld.NewAsync(moves: true, wall: wall);
        await w.GiveAnnAsync(ProjectMemberRole.Owner);
        return w;
    }

    private static async Task<EfHatchChatWaitingRunItem> GivenAsync(RunWorld w, WaitingItemDto item, string said = "an hour")
    {
        w.List.Extra.Add(item);
        await w.SayAsync(said);
        return Assert.Single(await w.ItemsAsync());
    }

    private static Task<int> StatusOfAsync(RunWorld w, EfHatchIssue issue) =>
        w.Db.Issues.AsNoTracking().Where(i => i.Id == issue.Id).Select(i => i.StatusId).SingleAsync();

    private static Task<int> MovesOfAsync(RunWorld w, EfHatchIssue issue) =>
        w.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.StatusChanged);

    // ---- What is given out ----

    [Fact]
    public async Task AReview_IsGivenWithApprove_AndALinkToThePullRequest_AndLaterBesideThem()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InReview, pullRequest: PullRequest);

        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10));

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal(["approve", ChatRunAction.Link, ChatRunAction.Later], RunWorld.Buttons(post).Select(b => b.Verb));
        Assert.All(RunWorld.Buttons(post), b => Assert.Equal(item.Id, b.ItemId));
        Assert.Equal(["Approve", "Pull request", "Later"], post.Actions!.Select(a => a.Label));
        Assert.Equal([true, false, false], post.Actions!.Select(a => a.Primary));
        Assert.Equal([null, PullRequest, null], post.Actions!.Select(a => a.Url));
        Assert.Contains($"Moves {w.Key(issue.Number)} from In Review into Approved.", post.Lines);
        Assert.Equal(w.InReview.ToString(), item.Basis);
    }

    [Fact]
    public async Task AReviewWithNoPullRequest_IsNotGiven()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InReview);

        await GivenAsyncNone(w, RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10));

        Assert.Empty(await w.ItemsAsync());
    }

    [Theory]
    [InlineData(WaitingKinds.Close, "Close")]
    [InlineData(WaitingKinds.HumanWork, "Done")]
    [InlineData(WaitingKinds.Ambition, "Start it")]
    public async Task EachOtherKind_IsGivenWithItsOneButton(string kind, string label)
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(kind == WaitingKinds.Ambition ? w.ToDo : w.InProgress);

        await GivenAsync(w, RunWorld.Item(kind, w.Key(issue.Number), 1));

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal([label, "Later"], post.Actions!.Select(a => a.Label));
        Assert.Null(post.Actions![0].Url);
    }

    [Fact]
    public async Task HumanWorkOfSeveralTickets_GetsOneButtonForEach_AndAPressMovesThatTicketAlone()
    {
        var w = await OwnerAsync();
        var first = await w.TicketAsync(w.InProgress);
        var second = await w.TicketAsync(w.InProgress);
        var tickets = new[] { first, second }.Select(t => new WaitingTicketDto(w.Key(t.Number), t.Title, "Do it", 1)).ToList();

        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.HumanWork, w.Key(first.Number), 2, tickets));

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal(["d0", "d1", ChatRunAction.Later], RunWorld.Buttons(post).Select(b => b.Verb));
        Assert.Equal([$"Done: {w.Key(first.Number)}", $"Done: {w.Key(second.Number)}", "Later"], post.Actions!.Select(a => a.Label));

        await w.PressAsync(item, "d1");

        Assert.Equal(w.Done, await StatusOfAsync(w, second));
        Assert.Equal(w.InProgress, await StatusOfAsync(w, first));
        Assert.Equal($"✅ Moved {w.Key(second.Number)} into Done.", Assert.Single(w.Provider.Sends).Content.Title);
    }

    // ---- The press ----

    [Theory]
    [InlineData(WaitingKinds.Review, "approve")]
    [InlineData(WaitingKinds.Close, "close")]
    [InlineData(WaitingKinds.HumanWork, "d0")]
    [InlineData(WaitingKinds.Ambition, "start")]
    public async Task APress_MovesTheTicket_AsTheLinkedPerson_AndTheMessageSaysSo(string kind, string verb)
    {
        var w = await OwnerAsync();
        var from = kind switch { WaitingKinds.Review => w.InReview, WaitingKinds.Ambition => w.ToDo, _ => w.InProgress };
        var issue = await w.TicketAsync(from, pullRequest: PullRequest);
        var item = await GivenAsync(w, RunWorld.Item(kind, w.Key(issue.Number), 1));
        var into = kind switch { WaitingKinds.Review => w.Approved, WaitingKinds.Ambition => w.InProgress, _ => w.Done };

        await w.PressAsync(item, verb);

        Assert.Equal(into, await StatusOfAsync(w, issue));
        var moved = await w.Db.IssueEvents.SingleAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.StatusChanged);
        Assert.Equal("Ann", moved.Actor);
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await w.ItemsAsync())[0].State);
        var edit = Assert.Single(w.Provider.Sends);
        Assert.StartsWith($"✅ Moved {w.Key(issue.Number)} into ", edit.Content.Title);
        Assert.Null(edit.Content.Actions);
    }

    [Theory]
    [InlineData(WaitingKinds.Review, "approve")]
    [InlineData(WaitingKinds.Close, "close")]
    [InlineData(WaitingKinds.HumanWork, "d0")]
    [InlineData(WaitingKinds.Ambition, "start")]
    public async Task APress_WritesWhatTheMoveRouteWrites_ExceptWhoDidIt(string kind, string verb)
    {
        var door = await Parity.ByRouteAsync(kind);
        var press = await Parity.ByPressAsync(kind, verb);

        // The one difference is who: the route's caller, and the person the press is linked to. The board's own
        // events (the changelog task it files) are the same in both.
        Assert.Contains("Nathan", door.Actors);
        Assert.DoesNotContain("Ann", door.Actors);
        Assert.Contains("Ann", press.Actors);
        Assert.DoesNotContain("Nathan", press.Actors);
        Assert.Equal(door.Actors.Select(a => a == "Nathan" ? "Ann" : a), press.Actors);
        Assert.Equal(door.Kinds, press.Kinds);
        Assert.Equal(door.Payloads, press.Payloads);
        Assert.Equal(door.StatusId, press.StatusId);
        Assert.Equal(door.ClosedAt, press.ClosedAt);
        Assert.Equal(door.Rank, press.Rank);
        Assert.Equal(door.Issues, press.Issues);
        Assert.Equal(door.ChangelogTasks, press.ChangelogTasks);
        Assert.Equal(kind is WaitingKinds.Close or WaitingKinds.HumanWork, press.ClosedAt is not null);
        if (kind is WaitingKinds.Close or WaitingKinds.HumanWork) Assert.Equal(1, press.ChangelogTasks);
    }

    // ---- Who may ----

    [Fact]
    public async Task APersonWhoIsNotAnOwnerOrApprover_IsNotGivenAReview_ByTheRunOrTheFinisher()
    {
        var w = await RunWorld.NewAsync(moves: true);
        var issue = await w.TicketAsync(w.InReview, pullRequest: PullRequest);
        var review = RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10);

        await GivenAsyncNone(w, review);

        Assert.Empty(await w.ItemsAsync());
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal(EfHatchChatWaitingRun.NothingFits, run.EndedBecause);

        var finisher = w.FinisherFor(WaitingKinds.Review);
        Assert.Null(await finisher.OfferAsync(review, w.W.Ann.Id, new HashSet<string>(), default));
    }

    private static async Task GivenAsyncNone(RunWorld w, WaitingItemDto item)
    {
        w.List.Extra.Add(item);
        await w.SayAsync("an hour");
    }

    [Fact]
    public async Task AnApprover_IsGivenAReview_AsAnOwnerIs()
    {
        var w = await RunWorld.NewAsync(moves: true);
        await w.GiveAnnAsync(ProjectMemberRole.Approver);
        var issue = await w.TicketAsync(w.InReview, pullRequest: PullRequest);

        await GivenAsync(w, RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10));

        Assert.Single(w.Provider.ThreadPosts);
    }

    [Fact]
    public async Task APressSentWhileThePersonHadTheRight_IsRefusedOnceTheyLoseIt_AndNothingChanges()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InReview, pullRequest: PullRequest);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10));
        w.Db.ProjectMembers.RemoveRange(await w.Db.ProjectMembers.ToListAsync());
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "approve");

        Assert.Equal(w.InReview, await StatusOfAsync(w, issue));
        Assert.Equal(0, await MovesOfAsync(w, issue));
        var reply = Assert.Single(w.Provider.Replies).Content;
        Assert.Equal("Nothing was moved", reply.Title);
        Assert.Contains("only an owner or approver", reply.Body);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APressByAPersonWhoLostSightOfTheProject_IsRefused_AndNothingChanges()
    {
        var w = await OwnerAsync(wall: true);
        var issue = await w.TicketAsync(w.InProgress);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Close, w.Key(issue.Number), 1));
        w.Db.PersonScopes.Add(new EfHatchPersonScope
        {
            PersonId = w.W.Ann.Id, Mode = PersonScopeMode.None, UpdatedBy = "an admin", UpdatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "close");

        Assert.Equal(w.InProgress, await StatusOfAsync(w, issue));
        Assert.Equal("You cannot see this project", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
    }

    [Fact]
    public async Task APersonWhoCannotSeeTheProject_IsNotGivenTheItem()
    {
        var w = await OwnerAsync(wall: true);
        w.Db.PersonScopes.Add(new EfHatchPersonScope
        {
            PersonId = w.W.Ann.Id, Mode = PersonScopeMode.None, UpdatedBy = "an admin", UpdatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();
        var issue = await w.TicketAsync(w.InProgress);

        await GivenAsyncNone(w, RunWorld.Item(WaitingKinds.Close, w.Key(issue.Number), 1));

        Assert.Empty(await w.ItemsAsync());
    }

    [Fact]
    public async Task APressByAnotherMember_ChangesNothing_AndIsToldToLinkAnAccount()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InProgress);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Close, w.Key(issue.Number), 1));

        await w.PressAsync(item, "close", member: "U2");

        Assert.Equal(w.InProgress, await StatusOfAsync(w, issue));
        Assert.Equal("Link your Slack account to do this from here", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
    }

    // ---- What has changed meanwhile ----

    [Fact]
    public async Task TheSamePressTwice_MovesOnce_AndTheSecondIsToldItIsDone()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InProgress);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Close, w.Key(issue.Number), 1));

        await w.PressAsync(item, "close");
        await w.PressAsync(item, "close");

        Assert.Equal(1, await MovesOfAsync(w, issue));
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(1, Assert.Single(await w.RunsAsync()).DoneCount);
    }

    [Fact]
    public async Task ATicketSomebodyElseMovedMeanwhile_IsClearedAndNotMovedAgain()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InProgress);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Close, w.Key(issue.Number), 1));
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).StatusId = w.InReview;
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "close");

        Assert.Equal(w.InReview, await StatusOfAsync(w, issue));
        Assert.Equal(0, await MovesOfAsync(w, issue));
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
        Assert.Equal($"☑️ {w.Key(issue.Number)} was moved by somebody else, so nothing changed.", Assert.Single(w.Provider.Sends).Content.Title);
    }

    [Fact]
    public async Task StartIt_IntoAFullColumn_IsRefused_AndNothingMoves()
    {
        var w = await OwnerAsync();
        w.Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 1 });
        await w.Db.SaveChangesAsync();
        await w.TicketAsync(w.InProgress);
        var waiting = await w.TicketAsync(w.ToDo);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Ambition, w.Key(waiting.Number), 1));

        await w.PressAsync(item, "start");

        Assert.Equal(w.ToDo, await StatusOfAsync(w, waiting));
        Assert.Equal(0, await MovesOfAsync(w, waiting));
        var reply = Assert.Single(w.Provider.Replies).Content;
        Assert.Equal("Nothing was moved", reply.Title);
        Assert.Contains("the WIP section is full", reply.Body);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
    }

    // ---- The run's clock, and the link ----

    [Fact]
    public async Task AFiveMinuteRun_GivesTheCloseAndTheQuestion_ButNotTheTenMinuteReview()
    {
        var w = await OwnerAsync();
        var asked = await w.AskAsync("Which?");
        var review = await w.TicketAsync(w.InReview, pullRequest: PullRequest);
        var close = await w.TicketAsync(w.InProgress);
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.Review, w.Key(review.Number), 10));
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.Close, w.Key(close.Number), 1));

        await w.SayAsync("five minutes");
        await w.PressAsync(Assert.Single(await w.ItemsAsync()), "close");

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal($"Do the thing on {w.Key(close.Number)}.", w.Provider.ThreadPosts[0].Content.Title);
        Assert.Equal($"Pick an option for the question on {w.Key(asked.Number)}.", w.Provider.ThreadPosts[1].Content.Title);
        Assert.DoesNotContain(w.Provider.ThreadPosts, p => p.Content.Actions!.Any(a => a.Label == "Approve"));
        Assert.Equal(w.InReview, await StatusOfAsync(w, review));
    }

    [Fact]
    public async Task APressOnTheLinkButton_ChangesNothing_AndSaysNothing()
    {
        var w = await OwnerAsync();
        var issue = await w.TicketAsync(w.InReview, pullRequest: PullRequest);
        var item = await GivenAsync(w, RunWorld.Item(WaitingKinds.Review, w.Key(issue.Number), 10));

        await w.PressAsync(item, ChatRunAction.Link);
        await w.PressAsync(item, ChatRunAction.Link, member: "U2");

        Assert.Equal(w.InReview, await StatusOfAsync(w, issue));
        Assert.Empty(w.Provider.Replies);
        Assert.Empty(w.Provider.Sends);
        Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
    }

    // ---- The columns ----

    [Fact]
    public async Task EachKind_HasOneTarget_AndOnlyFromWhereItsHopStarts()
    {
        var w = await OwnerAsync();
        var statuses = await w.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        EfHatchStatus At(int id) => statuses.Single(s => s.Id == id);

        Assert.Equal(w.Approved, RunMoves.TargetFor(WaitingKinds.Review, statuses, At(w.InReview))?.Id);
        Assert.Null(RunMoves.TargetFor(WaitingKinds.Review, statuses, At(w.InProgress)));
        Assert.Equal(w.Done, RunMoves.TargetFor(WaitingKinds.Close, statuses, At(w.Approved))?.Id);
        Assert.Equal(w.Done, RunMoves.TargetFor(WaitingKinds.HumanWork, statuses, At(w.InProgress))?.Id);
        Assert.Null(RunMoves.TargetFor(WaitingKinds.Close, statuses, At(w.Done)));
        Assert.Equal(w.InProgress, RunMoves.TargetFor(WaitingKinds.Ambition, statuses, At(w.ToDo))?.Id);
        Assert.Null(RunMoves.TargetFor(WaitingKinds.Ambition, statuses, At(w.InReview)));
        Assert.Null(RunMoves.TargetFor(WaitingKinds.Stalled, statuses, At(w.ToDo)));
    }

    /// <summary>One ticket moved by the issue page's route in a world of its own, and one by a press in another, to read side by side.</summary>
    private static class Parity
    {
        public sealed record Outcome(
            List<string> Actors, List<string> Kinds, List<string?> Payloads, int StatusId, DateTimeOffset? ClosedAt, long Rank, int Issues, int ChangelogTasks);

        private static async Task<(RunWorld W, EfHatchIssue Issue, int From)> WorldAsync(string kind)
        {
            var w = await RunWorld.NewAsync(moves: true);
            await w.GiveAnnAsync(ProjectMemberRole.Owner);
            var from = kind switch { WaitingKinds.Review => w.InReview, WaitingKinds.Ambition => w.ToDo, _ => w.InProgress };
            // A repository with a changelog, so a close files its task, as it does on a board.
            w.Db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = w.W.Project, Remote = "git@forge.example.test:team/repo.git", Canonical = "forge.example.test/team/repo",
                Changelog = true, CreatedAt = w.W.Time.GetUtcNow(),
            });
            await w.Db.SaveChangesAsync();
            var issue = await w.TicketAsync(from, pullRequest: kind == WaitingKinds.Review ? PullRequest : null);
            return (w, issue, from);
        }

        public static async Task<Outcome> ByRouteAsync(string kind)
        {
            var (w, issue, _) = await WorldAsync(kind);

            // Nathan holds the phone, with the same right on the project the linked person has.
            var nathan = new EfPerson { Id = Guid.NewGuid(), Name = "Nathan", CreatedAt = w.W.Time.GetUtcNow(), UpdatedAt = w.W.Time.GetUtcNow() };
            w.Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = w.W.Project, PersonId = nathan.Id, Role = ProjectMemberRole.Owner, CreatedAt = w.W.Time.GetUtcNow(),
            });
            await w.Db.SaveChangesAsync();

            var actors = new StubActorDirectory();
            actors.Me = new Actor(ActorKind.Person, nathan.Id, nathan.Name);
            var caller = new StubCallerIdentity { Person = nathan };
            var chat = new ChangelogMessages(new ChatOutbox(w.Db, w.W.Time), w.Links, w.Db);
            var controller = new IssuesController(
                w.Db, new RankService(w.Db), actors, TestClaims.With(), caller, w.W.Time, new ProjectAccess(w.Db, actors), chat);

            var into = kind switch { WaitingKinds.Review => w.Approved, WaitingKinds.Ambition => w.InProgress, _ => w.Done };
            var result = await controller.MoveIssue(w.Key(issue.Number), new IssueMoveRequest(into, null, null), default);
            Assert.Null(result.Result);

            return await ReadAsync(w, issue);
        }

        public static async Task<Outcome> ByPressAsync(string kind, string verb)
        {
            var (w, issue, _) = await WorldAsync(kind);
            var item = await GivenAsync(w, RunWorld.Item(kind, w.Key(issue.Number), 10));

            await w.PressAsync(item, verb);

            return await ReadAsync(w, issue);
        }

        private static async Task<Outcome> ReadAsync(RunWorld w, EfHatchIssue issue)
        {
            var events = await w.Db.IssueEvents.AsNoTracking().Where(e => e.IssueId == issue.Id && e.Kind != EfHatchIssueEvent.Created)
                .OrderBy(e => e.Id).ToListAsync();
            var row = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
            return new Outcome(
                events.Select(e => e.Actor).ToList(), events.Select(e => e.Kind).ToList(), events.Select(e => e.Payload?.Replace(w.ProjectKey, "KEY")).ToList(),
                row.StatusId, row.ClosedAt, row.Rank, await w.Db.Issues.CountAsync(), await w.Db.ChangelogTasks.CountAsync());
        }
    }
}
