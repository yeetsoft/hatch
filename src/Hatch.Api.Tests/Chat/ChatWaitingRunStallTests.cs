using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The three buttons of a run that are not moves - Try again and Make it human work on a stalled ticket, File a bug on a
/// goose finding - pressed in a direct message. Each does what the web page's write does, as the linked person, with
/// the same checks; a person below the User role is given none of them, and a press from one is refused.
/// </summary>
public class ChatWaitingRunStallTests
{
    private static async Task<RunWorld> AnnAsync(bool wall = false)
    {
        // Ann is a User, and holds no role on the project: none of the three writes asks for one.
        return await RunWorld.NewAsync(moves: true, wall: wall);
    }

    private static async Task<EfHatchChatWaitingRunItem> GivenAsync(RunWorld w, WaitingItemDto item, string said = "an hour")
    {
        w.List.Extra.Add(item);
        await w.SayAsync(said);
        return Assert.Single(await w.ItemsAsync());
    }

    /// <summary>A ticket the board marked stalled, with why.</summary>
    private static async Task<EfHatchIssue> StalledAsync(RunWorld w, bool held = false)
    {
        var issue = await w.TicketAsync(w.InProgress);
        var row = await w.Db.Issues.SingleAsync(i => i.Id == issue.Id);
        row.StalledAt = w.W.Time.GetUtcNow().AddMinutes(-20);
        row.StalledWhy = "The merge conflicts with main.";
        row.Held = held;
        await w.Db.SaveChangesAsync();
        return row;
    }

    private static WaitingItemDto Stalled(RunWorld w, EfHatchIssue issue) => RunWorld.Item(WaitingKinds.Stalled, w.Key(issue.Number), 3);

    private static async Task<EfHatchGooseFinding> FindingAsync(RunWorld w, int? projectId, string? bugKey = null)
    {
        var finding = new EfHatchGooseFinding
        {
            Check = "train-ready", Subject = w.ProjectKey, Token = "AER-12", ProjectId = projectId,
            BeganAt = w.W.Time.GetUtcNow().AddHours(-1), OpenedAt = w.W.Time.GetUtcNow().AddMinutes(-45),
            Sentence = "The merge train has stood.", Evidence = GooseFindingEvidence.Write([new("head", "AER-12")]),
        };
        w.Db.GooseFindings.Add(finding);
        await w.Db.SaveChangesAsync();
        return finding;
    }

    private static WaitingItemDto FindingItem(RunWorld w, EfHatchGooseFinding finding, string? ticketKey = null) =>
        (ticketKey is null
            ? new WaitingItemDto(
                WaitingKinds.GooseFinding, null, w.ProjectKey, "Goose finding: train-ready", "File a bug for the finding, or fix what it names.",
                finding.Sentence, ChatOutboxTests.Now, 5, 0, 0, WaitingClearers.Person, [])
            : RunWorld.Item(WaitingKinds.GooseFinding, ticketKey, 5)) with { FindingId = finding.Id };

    private static async Task SetRoleAsync(RunWorld w, PersonRole role)
    {
        (await w.W.AppDb.People.SingleAsync(p => p.Id == w.W.Ann.Id)).Role = role;
        await w.W.AppDb.SaveChangesAsync();
    }

    // ---- What is given out ----

    [Fact]
    public async Task AStalledTicket_IsGivenWithTryAgainFirstAndGreen_AndMakeItHumanWorkBesideIt()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);

        var item = await GivenAsync(w, Stalled(w, issue));

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal(["retry", "human", ChatRunAction.Later], RunWorld.Buttons(post).Select(b => b.Verb));
        Assert.Equal(["Try again", "Make it human work", "Later"], post.Actions!.Select(a => a.Label));
        Assert.Equal([true, false, false], post.Actions!.Select(a => a.Primary));
        Assert.Contains($"{w.Key(issue.Number)} is stalled: The merge conflicts with main.", post.Lines);
        Assert.Equal($"s{issue.StalledAt!.Value.UtcTicks}", item.Basis);
    }

    [Fact]
    public async Task AHeldTicketWithNoStall_IsGivenToo_WithHeldAsItsBasis()
    {
        var w = await AnnAsync();
        var issue = await w.TicketAsync(w.InProgress);
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).Held = true;
        await w.Db.SaveChangesAsync();

        var item = await GivenAsync(w, Stalled(w, issue));

        Assert.Equal("held", item.Basis);
    }

    [Fact]
    public async Task ATicketThatIsNeitherStalledNorHeld_IsNotGiven()
    {
        var w = await AnnAsync();
        var issue = await w.TicketAsync(w.InProgress);
        w.List.Extra.Add(Stalled(w, issue));

        await w.SayAsync("an hour");

        Assert.Empty(await w.ItemsAsync());
    }

    [Fact]
    public async Task AStalledTicketThatIsHumanWorkAlready_IsGivenOnlyTryAgain()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        issue.HumanWork = true;
        await w.Db.SaveChangesAsync();

        await GivenAsync(w, Stalled(w, issue));

        Assert.Equal(["Try again", "Later"], Assert.Single(w.Provider.ThreadPosts).Content.Actions!.Select(a => a.Label));
    }

    [Fact]
    public async Task AFindingWithATicket_IsGivenFileABug_AndAFindingWithNone_IsGivenItToo()
    {
        var w = await AnnAsync();
        var finding = await FindingAsync(w, w.W.Project);
        var item = await GivenAsync(w, FindingItem(w, finding));

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal(["File a bug", "Later"], post.Actions!.Select(a => a.Label));
        Assert.True(post.Actions![0].Primary);
        Assert.Null(item.IssueKey);
        Assert.Equal(finding.Id.ToString(), item.Basis);
        Assert.Contains(post.Lines, l => l.StartsWith($"Files a bug in {w.ProjectKey}: "));
    }

    [Fact]
    public async Task AFindingThatNamesNoProject_OrHasABugAlready_IsNotGiven()
    {
        var w = await AnnAsync();
        var none = await FindingAsync(w, null);
        var bugged = await FindingAsync(w, w.W.Project);
        bugged.BugIssueId = (await w.TicketAsync(w.ToDo, "bug")).Id;
        await w.Db.SaveChangesAsync();
        w.List.Extra.Add(FindingItem(w, none));
        w.List.Extra.Add(FindingItem(w, bugged));

        await w.SayAsync("an hour");

        Assert.Empty(await w.ItemsAsync());
    }

    [Fact]
    public async Task AFindingThatIsOnlyAnotherReasonAStalledTicketWaits_GivesTheStalledItsOwnButtonsAndNoBug()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        await GivenAsync(w, Stalled(w, issue) with { Also = [new WaitingReasonDto(WaitingKinds.GooseFinding, "A finding.")] });

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.DoesNotContain(post.Actions!, a => a.Label == "File a bug");
    }

    // ---- The press ----

    [Fact]
    public async Task TryAgain_ResumesTheTicket_AsTheLinkedPerson_AndTheMessageSaysSo()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w, held: true);
        var item = await GivenAsync(w, Stalled(w, issue));

        await w.PressAsync(item, "retry");

        var row = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.False(row.Held);
        Assert.Null(row.StalledAt);
        Assert.Null(row.StalledWhy);
        var resumed = await w.Db.IssueEvents.SingleAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Resumed);
        Assert.Equal("Ann", resumed.Actor);
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await w.ItemsAsync())[0].State);
        Assert.StartsWith($"✅ Resumed {w.Key(issue.Number)}.", Assert.Single(w.Provider.Sends).Content.Title);
    }

    [Fact]
    public async Task MakeItHumanWork_SetsHumanWork_AsTheLinkedPerson_AndTheStallMarkStays()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        var item = await GivenAsync(w, Stalled(w, issue));

        await w.PressAsync(item, "human");

        var row = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.True(row.HumanWork);
        Assert.NotNull(row.StalledAt);
        var changed = await w.Db.IssueEvents.SingleAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged);
        Assert.Equal("Ann", changed.Actor);
        Assert.Equal($"✅ Made {w.Key(issue.Number)} human work.", w.Provider.Sends[0].Content.Title);

        // The stall as it stands was given once, so the run does not give it again.
        Assert.Single(await w.ItemsAsync());
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal("1 done, 0 tickets can move. 1 still waits on you.", w.Provider.ThreadPosts[1].Content.Title);
    }

    [Fact]
    public async Task FileABug_FilesTheBugInTheFindingsProject_AsTheLinkedPerson_ForAFindingWithNoTicket()
    {
        var w = await AnnAsync();
        var finding = await FindingAsync(w, w.W.Project);
        var item = await GivenAsync(w, FindingItem(w, finding));

        await w.PressAsync(item, "bug");

        var bug = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Type == "bug");
        // The leftmost column, where the route files it by default.
        Assert.Equal((await w.Db.Statuses.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).FirstAsync()).Id, bug.StatusId);
        Assert.Equal(PriorityLevels.Expedited, bug.Priority);
        Assert.Equal("Ann", bug.CreatedBy);
        Assert.Equal(bug.Id, (await w.Db.GooseFindings.AsNoTracking().SingleAsync(f => f.Id == finding.Id)).BugIssueId);
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await w.ItemsAsync())[0].State);
        Assert.Equal($"✅ Filed {w.Key(bug.Number)}.", Assert.Single(w.Provider.Sends).Content.Title);
    }

    [Fact]
    public async Task FileABug_PressedTwice_FilesOne()
    {
        var w = await AnnAsync();
        var finding = await FindingAsync(w, w.W.Project);
        var item = await GivenAsync(w, FindingItem(w, finding));

        await w.PressAsync(item, "bug");
        await w.PressAsync(item, "bug");

        Assert.Equal(1, await w.Db.Issues.CountAsync(i => i.Type == "bug"));
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);
    }

    // ---- What has changed meanwhile ----

    [Fact]
    public async Task AStalledTicketResumedBySomebodyElseMeanwhile_IsClearedAndNothingIsWritten_AndTheNextFollows()
    {
        var w = await AnnAsync();
        var first = await StalledAsync(w);
        var second = await StalledAsync(w);
        w.List.Extra.Add(Stalled(w, first));
        w.List.Extra.Add(Stalled(w, second));
        await w.SayAsync("an hour");
        var item = (await w.ItemsAsync())[0];
        var row = await w.Db.Issues.SingleAsync(i => i.Id == first.Id);
        row.StalledAt = null;
        row.StalledWhy = null;
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "retry");

        Assert.Equal(0, await w.Db.IssueEvents.CountAsync(e => e.IssueId == first.Id && e.Kind == EfHatchIssueEvent.Resumed));
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
        Assert.Equal($"☑️ {w.Key(first.Number)} was resumed by somebody else, so nothing changed.", Assert.Single(w.Provider.Sends).Content.Title);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task AStalledTicketThatStalledAgain_IsClearedBecauseTheBasisDiffers()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        var item = await GivenAsync(w, Stalled(w, issue));
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).StalledAt = w.W.Time.GetUtcNow().AddMinutes(-1);
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "human");

        Assert.Null((await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
    }

    [Fact]
    public async Task MakeItHumanWork_OnATicketThatBecameHumanWorkMeanwhile_IsCleared()
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        var item = await GivenAsync(w, Stalled(w, issue));
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).HumanWork = true;
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "human");

        Assert.Equal(0, await w.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged));
        Assert.Equal($"☑️ {w.Key(issue.Number)} is human work already, so nothing changed.", Assert.Single(w.Provider.Sends).Content.Title);
    }

    [Fact]
    public async Task AFindingBuggedMeanwhile_IsClearedAndNamesTheBug_AndFilesNothing()
    {
        var w = await AnnAsync();
        var finding = await FindingAsync(w, w.W.Project);
        var item = await GivenAsync(w, FindingItem(w, finding));
        var other = await w.TicketAsync(w.ToDo, "bug");
        (await w.Db.GooseFindings.SingleAsync(f => f.Id == finding.Id)).BugIssueId = other.Id;
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "bug");

        Assert.Equal(1, await w.Db.Issues.CountAsync(i => i.Type == "bug"));
        Assert.Equal($"☑️ {w.Key(other.Number)} was filed for it by somebody else, so nothing changed.", Assert.Single(w.Provider.Sends).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
    }

    // ---- Who may ----

    [Theory]
    [InlineData(PersonRole.Pending)]
    public async Task APersonBelowUser_IsGivenNoneOfTheThree(PersonRole role)
    {
        var w = await AnnAsync();
        await SetRoleAsync(w, role);
        var stalled = await StalledAsync(w);
        var finding = await FindingAsync(w, w.W.Project);
        w.List.Extra.Add(Stalled(w, stalled));
        w.List.Extra.Add(FindingItem(w, finding));

        await w.SayAsync("an hour");

        Assert.Empty(await w.ItemsAsync());
        Assert.Null(await w.FinisherFor(WaitingKinds.Stalled).OfferAsync(Stalled(w, stalled), w.W.Ann.Id, new HashSet<string>(), default));
        Assert.Null(await w.FinisherFor(WaitingKinds.GooseFinding).OfferAsync(FindingItem(w, finding), w.W.Ann.Id, new HashSet<string>(), default));
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("human")]
    public async Task APressFromOneWhoLostTheRoleSince_IsRefused_AndNothingIsWritten(string verb)
    {
        var w = await AnnAsync();
        var issue = await StalledAsync(w);
        var item = await GivenAsync(w, Stalled(w, issue));
        await SetRoleAsync(w, PersonRole.Pending);

        await w.PressAsync(item, verb);

        var row = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id);
        Assert.NotNull(row.StalledAt);
        Assert.Null(row.HumanWork);
        Assert.Equal(0, await w.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id && e.Kind != EfHatchIssueEvent.Created));
        Assert.Equal("You may not do this", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
    }

    [Fact]
    public async Task FileABugFromOneWhoLostTheRoleSince_IsRefused_AndFilesNothing()
    {
        var w = await AnnAsync();
        var finding = await FindingAsync(w, w.W.Project);
        var item = await GivenAsync(w, FindingItem(w, finding));
        await SetRoleAsync(w, PersonRole.Pending);

        await w.PressAsync(item, "bug");

        Assert.Equal(0, await w.Db.Issues.CountAsync());
        Assert.Equal("You may not do this", Assert.Single(w.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task APersonWhoCannotSeeTheProject_IsGivenNeitherTheStalledTicketNorTheFinding()
    {
        var w = await AnnAsync(wall: true);
        w.Db.PersonScopes.Add(new EfHatchPersonScope
        {
            PersonId = w.W.Ann.Id, Mode = PersonScopeMode.None, UpdatedBy = "an admin", UpdatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();
        var stalled = await StalledAsync(w);
        var finding = await FindingAsync(w, w.W.Project);
        w.List.Extra.Add(Stalled(w, stalled));
        w.List.Extra.Add(FindingItem(w, finding));

        await w.SayAsync("an hour");

        Assert.Empty(await w.ItemsAsync());
    }

    // ---- The whole run ----

    [Fact]
    public async Task AFiveMinuteRun_FinishesAQuestion_AStalledTicketAndAnother_EachInHerName_AndTheLastMessageSaysWhatWasFreed()
    {
        var w = await AnnAsync();
        var asked = await w.AskAsync("Which?");
        var again = await StalledAsync(w);
        var human = await StalledAsync(w);
        w.List.Extra.Add(Stalled(w, again) with { Frees = 2 });
        w.List.Extra.Add(Stalled(w, human) with { Frees = 3 });
        w.List.Stands = async item =>
        {
            var number = int.Parse(item.Key!.Split('-')[1]);
            return await w.Db.Issues.AsNoTracking().AnyAsync(i => i.Number == number && (i.StalledAt != null || i.Held) && i.HumanWork == null);
        };

        await w.SayAsync("five minutes");
        var items = await w.ItemsAsync();
        await w.PressAsync(items[0], "retry");
        await w.PressAsync((await w.ItemsAsync())[1], "human");
        await w.PressAsync((await w.ItemsAsync())[2], "a0");

        Assert.Equal(3, (await w.ItemsAsync()).Count(i => i.State == EfHatchChatWaitingRunItem.Done));
        Assert.Equal("Ann", (await w.Db.IssueEvents.SingleAsync(e => e.IssueId == again.Id && e.Kind == EfHatchIssueEvent.Resumed)).Actor);
        Assert.Equal("Ann", (await w.Db.IssueEvents.SingleAsync(e => e.IssueId == human.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged)).Actor);
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal((3, 6), (run.DoneCount, run.FreedCount));
        var last = w.Provider.ThreadPosts[^1].Content;
        Assert.Equal("3 done, 6 tickets can move. Nothing else waits on you.", last.Title);
        Assert.Equal(w.Links.Ballot(), Assert.Single(last.Links).Url);
    }

    [Fact]
    public async Task AFiveMinuteRun_FinishesAQuestion_AStalledTicketAndAHumanWorkTicket_InOneThread_AndTheLastMessageSaysWhatWasFreed()
    {
        var w = await AnnAsync();
        var asked = await w.AskAsync("Which?");
        var stalled = await StalledAsync(w);
        var human = await w.TicketAsync(w.InProgress);
        human.HumanWork = true;
        await w.Db.SaveChangesAsync();
        w.List.Extra.Add(Stalled(w, stalled) with { Frees = 2 });
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.HumanWork, w.Key(human.Number), 1) with { Frees = 3 });
        w.List.Stands = async item =>
        {
            var number = int.Parse(item.Key!.Split('-')[1]);
            var row = await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == number);
            return item.Kind == WaitingKinds.Stalled ? row.StalledAt != null || row.Held : row.StatusId != w.Done;
        };

        var said = await w.SayAsync("five minutes");
        await w.PressAsync((await w.ItemsAsync())[0], "retry");
        Assert.Equal(["Done", "Later"], w.Provider.ThreadPosts[1].Content.Actions!.Select(a => a.Label));
        await w.PressAsync((await w.ItemsAsync())[1], "d0");
        await w.PressAsync((await w.ItemsAsync())[2], "a0");

        Assert.Equal(4, w.Provider.ThreadPosts.Count);
        Assert.All(w.Provider.ThreadPosts, p => Assert.Equal(said.MessageId, p.ThreadId));
        var items = await w.ItemsAsync();
        Assert.Equal(3, items.Count);
        Assert.All(items, i => Assert.Equal(EfHatchChatWaitingRunItem.Done, i.State));
        Assert.Equal("Ann", (await w.Db.IssueEvents.SingleAsync(e => e.IssueId == stalled.Id && e.Kind == EfHatchIssueEvent.Resumed)).Actor);
        Assert.Equal("Ann", (await w.Db.IssueEvents.SingleAsync(e => e.IssueId == human.Id && e.Kind == EfHatchIssueEvent.StatusChanged)).Actor);
        Assert.Equal(w.Done, (await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == human.Id)).StatusId);
        var answer = Assert.Single(await w.AnswersAsync());
        Assert.Equal(("Ann", asked.Issue.Id), (answer.Author, answer.IssueId));
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal((3, 6), (run.DoneCount, run.FreedCount));
        var last = w.Provider.ThreadPosts[^1].Content;
        Assert.Equal("3 done, 6 tickets can move. Nothing else waits on you.", last.Title);
        Assert.Equal(w.Links.Ballot(), Assert.Single(last.Links).Url);
    }

    // ---- The same as the web page's write ----

    [Fact]
    public async Task TryAgain_WritesWhatTheHoldRouteWrites_ExceptWhoDidIt()
    {
        var door = await Parity.ByRouteAsync(Parity.Hold);
        var press = await Parity.ByPressAsync(Parity.Hold);

        Parity.AssertSame(door, press);
        Assert.Equal(["resumed"], press.Kinds);
    }

    [Fact]
    public async Task MakeItHumanWork_WritesWhatTheHumanWorkRouteWrites_ExceptWhoDidIt()
    {
        var door = await Parity.ByRouteAsync(Parity.HumanWork);
        var press = await Parity.ByPressAsync(Parity.HumanWork);

        Parity.AssertSame(door, press);
        Assert.Equal(["human_work_changed"], press.Kinds);
    }

    [Fact]
    public async Task FileABug_FilesWhatTheBugRouteFiles_ExceptWhoDidIt()
    {
        var door = await Parity.ByRouteAsync(Parity.Bug);
        var press = await Parity.ByPressAsync(Parity.Bug);

        Parity.AssertSame(door, press);
        Assert.Equal(["created"], press.Kinds);
        Assert.Equal(1, press.Issues);
    }

    /// <summary>One write made by the web page's route in a world of its own, and one by a press in another, to read side by side.</summary>
    private static class Parity
    {
        public const string Hold = "hold";
        public const string HumanWork = "human-work";
        public const string Bug = "bug";

        public sealed record Outcome(
            List<string> Actors, List<string> Kinds, List<string?> Payloads, string Row, int Issues, long? BugOfFinding);

        public static void AssertSame(Outcome door, Outcome press)
        {
            Assert.Contains("Nathan", door.Actors);
            Assert.DoesNotContain("Ann", door.Actors);
            Assert.Contains("Ann", press.Actors);
            Assert.DoesNotContain("Nathan", press.Actors);
            Assert.Equal(door.Actors.Select(a => a == "Nathan" ? "Ann" : a), press.Actors);
            Assert.Equal(door.Kinds, press.Kinds);
            Assert.Equal(door.Payloads, press.Payloads);
            Assert.Equal(door.Row.Replace("Nathan", "Ann"), press.Row);
            Assert.Equal(door.Issues, press.Issues);
            Assert.Equal(door.BugOfFinding is null, press.BugOfFinding is null);
        }

        private static async Task<(RunWorld W, EfHatchIssue? Issue, EfHatchGooseFinding? Finding)> WorldAsync(string what)
        {
            var w = await RunWorld.NewAsync(moves: true);
            return what == Bug
                ? (w, null, await FindingAsync(w, w.W.Project))
                : (w, await StalledAsync(w, held: what == Hold), null);
        }

        public static async Task<Outcome> ByRouteAsync(string what)
        {
            var (w, issue, finding) = await WorldAsync(what);

            var nathan = new EfPerson { Id = Guid.NewGuid(), Name = "Nathan", Role = PersonRole.User, CreatedAt = w.W.Time.GetUtcNow(), UpdatedAt = w.W.Time.GetUtcNow() };
            var actors = new StubActorDirectory();
            actors.Me = new Actor(ActorKind.Person, nathan.Id, nathan.Name);
            var caller = new MergeCheckControllerTests.StubCallerIdentity { Person = nathan };
            var claims = TestClaims.With();

            switch (what)
            {
                case Hold:
                    Assert.NotNull((await new IssueStallController(w.Db, actors, claims, caller, w.W.Time)
                        .PutHold(w.Key(issue!.Number), new HoldRequest(false), default)).Value);
                    break;

                case HumanWork:
                    Assert.NotNull((await new IssueHumanWorkController(w.Db, actors, claims, caller, w.W.Time)
                        .PutIssueHumanWork(w.Key(issue!.Number), new HumanWorkRequest("human"), default)).Value);
                    break;

                default:
                    var bug = new GooseFindingBugController(
                        w.Db, new RankService(w.Db), actors, claims, caller, w.W.Time, Options.Create(new HatchOptions()))
                    {
                        ControllerContext = new ControllerContext(),
                    };
                    Assert.NotNull((await bug.PostBug(finding!.Id, null, default)).Value);
                    break;
            }

            return await ReadAsync(w, what, issue);
        }

        public static async Task<Outcome> ByPressAsync(string what)
        {
            var (w, issue, finding) = await WorldAsync(what);
            var item = what == Bug
                ? await GivenAsync(w, FindingItem(w, finding!))
                : await GivenAsync(w, Stalled(w, issue!));

            await w.PressAsync(item, what switch { Hold => "retry", HumanWork => "human", _ => "bug" });

            return await ReadAsync(w, what, issue);
        }

        private static async Task<Outcome> ReadAsync(RunWorld w, string what, EfHatchIssue? issue)
        {
            var row = what == Bug
                ? await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Type == "bug")
                : await w.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == issue!.Id);

            var events = await w.Db.IssueEvents.AsNoTracking()
                .Where(e => e.IssueId == row.Id && (what == Bug || e.Kind != EfHatchIssueEvent.Created))
                .OrderBy(e => e.Id).ToListAsync();

            var fields = string.Join('|',
                row.Title, row.Type, row.StatusId, row.Priority, row.Held, row.StalledAt is null, row.StalledWhy, row.HumanWork, row.HumanWorkLocal,
                row.Specification, row.Description, row.TitleStandIn, row.PreApproval, row.CreatedBy, row.SpecificationWrittenBy,
                row.SpecificationWrittenByKind, row.DescriptionWrittenBy, row.UpdatedAt, row.Rank, row.Number);
            return new Outcome(
                events.Select(e => e.Actor).ToList(), events.Select(e => e.Kind).ToList(),
                events.Select(e => e.Payload?.Replace(w.ProjectKey, "KEY")).ToList(),
                fields, await w.Db.Issues.CountAsync(),
                await w.Db.GooseFindings.AsNoTracking().Select(f => f.BugIssueId).FirstOrDefaultAsync());
        }
    }
}
