using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using static Hatch.Api.Tests.Hatch.GooseStuckCheckTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="StuckOwnerMessages"/>, driven through <see cref="GooseStuckCheck"/> the way a sweep runs it: a
/// project's only owner is told once, through one link, of a ticket stuck past the bound, and anything else
/// queues and remembers nothing.
/// </summary>
public class StuckOwnerMessagesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(60);

    private static string Direct => ChatOutbox.KindName(ChatMessageKind.Direct);
    private static string Blocker => ChatOutbox.KindName(ChatMessageKind.Blocker);

    [Fact]
    public async Task AnOnlyOwnerWithALink_IsToldOnce_WithTitleReasonSinceAndLink()
    {
        var h = new Harness();
        h.UsePublicUrl("https://hatch.example");
        var issue = await StuckAsync(h, "The export page will not load");
        var (seed, workspace) = await SeededAsync(h);
        var owner = await OwnerAsync(h);
        var link = await seed.LinkAsync(workspace, owner);

        var observation = await SweepPastBoundAsync(h);

        var message = Assert.Single(await Messages(h));
        Assert.Equal(link, message.LinkId);
        Assert.Equal(StuckOwnerMessages.SubjectOf(issue.Id), message.Subject);
        var content = ChatMessageContent.Read(message.Content)!;
        Assert.Equal("AER-1 The export page will not load", content.Title);
        Assert.Equal("Answer the question on AER-1.", content.Lines[0]);
        Assert.Equal("Which way?", content.Lines[1]);
        Assert.Contains("unanswered question", content.Lines[2]);
        Assert.Equal("Since 2026-12-17 12:00 UTC", content.Lines[3]);
        Assert.Equal("Holds 1 ticket, frees 1", content.Lines[4]);
        Assert.Equal(new ChatLink("AER-1", "https://hatch.example/issues/AER-1"), content.TitleLink);
        Assert.Contains("1 told, 0 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task WithNoPublicUrl_TheMessageGoesOutWithNoLink()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));

        await SweepPastBoundAsync(h);

        var content = ChatMessageContent.Read(Assert.Single(await Messages(h)).Content)!;
        Assert.Null(content.TitleLink);
    }

    [Fact]
    public async Task ANeverToldTicket_IsNotToldBeforeTheBound()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));

        await h.SweepAsync();
        h.Time.Advance(Bound - TimeSpan.FromMinutes(1));
        var observation = await h.SweepAsync();

        Assert.Empty(await Messages(h));
        Assert.DoesNotContain("told", observation.Looked);
    }

    [Fact]
    public async Task ATicketAlreadyTold_IsNeverToldAgain_WhateverChanges()
    {
        var h = new Harness();
        var issue = await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var owner = await OwnerAsync(h);
        await seed.LinkAsync(workspace, owner);
        await SweepPastBoundAsync(h);
        Assert.Single(await Messages(h));

        // The next sweep.
        var observation = await h.SweepAsync();
        Assert.Single(await Messages(h));
        Assert.DoesNotContain("told", observation.Looked);

        // It unsticks, and sticks again.
        var question = await h.Db.Comments.SingleAsync();
        await h.AnswerAsync(question);
        await h.SweepAsync();
        await h.AskAsync(issue);
        await SweepPastBoundAsync(h);
        Assert.Single(await Messages(h));

        // A new owner, with a link of their own.
        h.Db.ProjectMembers.RemoveRange(await h.Db.ProjectMembers.ToListAsync());
        await h.Db.SaveChangesAsync();
        await seed.LinkAsync(workspace, await OwnerAsync(h), memberId: "U2");
        await h.SweepAsync();
        Assert.Single(await Messages(h));

        // A move to another project with its own owner.
        var other = await seed.ProjectAsync("OTH");
        var otherWorkspace = await seed.WorkspaceAsync("T2", other);
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = other, PersonId = await LivePersonAsync(h), Role = ProjectMemberRole.Owner, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        await seed.LinkAsync(otherWorkspace, h.Db.ProjectMembers.Single(m => m.ProjectId == other).PersonId, memberId: "U3");
        (await h.Db.Issues.SingleAsync(i => i.Id == issue.Id)).ProjectId = other;
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Single(await Messages(h));
        Assert.Single(await h.Db.ChatSubjects.Where(s => s.Kind == Direct).ToListAsync());
    }

    [Fact]
    public async Task AProposalMessageToTheOwnerCameFirst_TheStuckMessageIsAReplyInItsThread_SentOnce_AndEditedInPlace()
    {
        var h = new Harness();
        var issue = await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var link = await seed.LinkAsync(workspace, await OwnerAsync(h));

        var proposal = new EfHatchPartProposal
        {
            PassId = 1, Kind = SetHumanWork.Name, IssueId = issue.Id, Reason = "because", StatusIdAtProposal = issue.StatusId, CreatedAt = Now,
        };
        h.Db.PartProposals.Add(proposal);
        await h.Db.SaveChangesAsync();
        await new ChatOutbox(h.Db, h.Time).QueueToLinksAsync(
            ChatMessageKind.Direct, PartProposalMessages.SubjectOf(proposal.Id), [link], new ChatMessageContent("Set AER-1", null, [], []), default);
        await h.Db.SaveChangesAsync();
        var first = await h.Db.ChatMessages.SingleAsync();

        await SweepPastBoundAsync(h);

        var told = Assert.Single(await Messages(h), m => m.Subject == StuckOwnerMessages.SubjectOf(issue.Id));
        Assert.Equal((first.Id, link), (told.ParentId, told.LinkId));
        Assert.Equal(2, (await Messages(h)).Count);

        // Told once, and then kept current in place.
        var revision = told.Revision;
        await h.AnswerAsync(await h.Db.Comments.SingleAsync());
        await h.SweepAsync();
        await h.SweepAsync();

        var after = Assert.Single(await Messages(h), m => m.Subject == StuckOwnerMessages.SubjectOf(issue.Id));
        Assert.Equal((told.Id, first.Id), (after.Id, after.ParentId));
        Assert.True(after.Revision > revision);
        Assert.Equal(2, (await Messages(h)).Count);
    }

    public enum Nowhere { TwoOwners, NoOwner, OnlyAnApprover, OwnerGone, NoConfirmedLink, LinkInAnUnboundWorkspace }

    [Theory]
    [InlineData(Nowhere.TwoOwners)]
    [InlineData(Nowhere.NoOwner)]
    [InlineData(Nowhere.OnlyAnApprover)]
    [InlineData(Nowhere.OwnerGone)]
    [InlineData(Nowhere.NoConfirmedLink)]
    [InlineData(Nowhere.LinkInAnUnboundWorkspace)]
    public async Task WhereThereIsNobodyToTell_NothingIsQueuedOrRemembered_AndTheRunCountsIt(Nowhere case_)
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await ArrangeAsync(h, seed, workspace, case_);

        var observation = await SweepPastBoundAsync(h);

        Assert.Empty(await Messages(h));
        Assert.Empty(await h.Db.ChatSubjects.ToListAsync());
        Assert.Contains("0 told, 1 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task AnOwnerWhoLinksLater_IsToldOfATicketStillStuck()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var owner = await OwnerAsync(h);
        await SweepPastBoundAsync(h);
        Assert.Empty(await Messages(h));

        await seed.LinkAsync(workspace, owner);
        var observation = await h.SweepAsync();

        Assert.Single(await Messages(h));
        Assert.Contains("1 told", observation.Looked);
    }

    [Fact]
    public async Task WithTwoLinks_TheOldestConfirmedIsUsed()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var second = await seed.WorkspaceAsync("T2", h.ProjectId);
        var owner = await OwnerAsync(h);
        var newer = await seed.LinkAsync(second, owner, memberId: "U2");
        var older = await seed.LinkAsync(workspace, owner, memberId: "U1");
        (await h.Db.ChatLinks.SingleAsync(l => l.Id == newer)).ConfirmedAt = Now.AddDays(1);
        (await h.Db.ChatLinks.SingleAsync(l => l.Id == older)).ConfirmedAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        await SweepPastBoundAsync(h);

        Assert.Equal(older, Assert.Single(await Messages(h)).LinkId);
    }

    [Fact]
    public async Task ATitleHoldingSlackSyntax_ReachesSlackAsPlainText()
    {
        var h = new Harness();
        await StuckAsync(h, "<@U123> <!channel> fish & chips");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));

        await SweepPastBoundAsync(h);

        var content = ChatMessageContent.Read(Assert.Single(await Messages(h)).Content)!;
        Assert.Contains("<@U123>", content.Title);
        var text = SlackChatProvider.Format(content);
        Assert.Contains("&lt;@U123&gt;", text);
        Assert.Contains("&lt;!channel&gt;", text);
        Assert.Contains("&amp;", text);
        Assert.DoesNotContain("<@U123>", text);
        Assert.DoesNotContain("<!channel>", text);
        Assert.DoesNotContain("&amp;amp;", text);
    }

    [Fact]
    public async Task ATitleHoldingNewlines_IsOneLine()
    {
        var h = new Harness();
        await StuckAsync(h, "one\r\ntwo\nthree");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));

        await SweepPastBoundAsync(h);

        Assert.Equal("AER-1 one two three", ChatMessageContent.Read(Assert.Single(await Messages(h)).Content)!.Title);
    }

    [Fact]
    public async Task ATicketThatThrows_IsNotMarkedTold_AndTheRestOfTheSweepRuns()
    {
        var h = new Harness();
        await StuckAsync(h, "first");
        await StuckAsync(h, "second");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));
        var working = h.Owners;
        h.Owners = tickets => new ThrowsFor("AER-1", h, tickets);

        var observation = await SweepPastBoundAsync(h);

        var message = Assert.Single(await Messages(h));
        Assert.StartsWith("AER-2 ", ChatMessageContent.Read(message.Content)!.Title);
        var subject = Assert.Single(await h.Db.ChatSubjects.ToListAsync());
        Assert.Equal(message.Subject, subject.Subject);
        Assert.Equal(2, await h.Db.GooseSightings.CountAsync());
        Assert.Contains("1 told", observation.Looked);

        // The one that failed is tried again on the next sweep, with a working service.
        h.Owners = working;
        await h.SweepAsync();
        Assert.Equal(2, (await Messages(h)).Count);
    }

    [Fact]
    public void AStepNoLiveRunnerCanTake_SaysWhyEachOneCannot()
    {
        var step = new Dispatch.ReadyStep(
            1, 1, "AER", "AER-1", 1, [], [],
            [new RunnerReasonDto("alder", "no dotnet"), new RunnerReasonDto("birch", "refusing work")]);

        Assert.Equal(
            "No live runner can take it - alder: no dotnet; birch: refusing work",
            StuckOwnerMessages.ReasonOf(null, step, liveRunnerCount: 2));
    }

    [Fact]
    public void WithNoLiveRunner_OrNoReasonAtAll_TheQueuesSentenceOrAPlainOneIsUsed()
    {
        var step = new Dispatch.ReadyStep(1, 1, "AER", "AER-1", 1, [], [], [new RunnerReasonDto("alder", "no dotnet")]);

        Assert.Equal(StuckOwnerMessages.NoReason, StuckOwnerMessages.ReasonOf(null, step, liveRunnerCount: 0));
    }


    // ---- the blockers channel ----

    [Fact]
    public async Task TwoOwners_OneLinked_OnePost_TheLinkedOneTagged_TheOtherNamed()
    {
        var h = new Harness();
        h.UsePublicUrl("https://hatch.example");
        var issue = await StuckAsync(h, "The export page will not load");
        var (seed, workspace) = await SeededAsync(h);
        var room = await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(workspace, await OwnerAsync(h, name: "Ada"), memberId: "U1ADA");
        await OwnerAsync(h, name: "Grace Hopper");

        var observation = await SweepPastBoundAsync(h);

        var post = Assert.Single(await Posts(h));
        Assert.Equal(room, post.RoomId);
        Assert.Null(post.LinkId);
        Assert.Equal(h.ProjectId, post.ProjectId);
        Assert.Equal(StuckOwnerMessages.SubjectOf(issue.Id), post.Subject);
        var said = Said(post);
        Assert.Contains("Owners: <@U1ADA>, Grace Hopper", said);
        Assert.Contains("AER-1", said);
        Assert.Contains("Since 2026-12-17 12:00 UTC", said);
        Assert.Empty(await Messages(h));
        Assert.Contains("1 told, 0 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task AnOwnerLinkedOnlyInAnotherWorkspace_IsNamedNotTagged()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var other = await seed.WorkspaceAsync("T2", h.ProjectId);
        await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(other, await OwnerAsync(h, name: "Ada"), memberId: "U1ADA");
        await OwnerAsync(h, name: "Grace");

        await SweepPastBoundAsync(h);

        Assert.Contains("Owners: Ada, Grace", Said(Assert.Single(await Posts(h))));
    }

    [Fact]
    public async Task OneOwnerWithNoConfirmedLink_IsNamedInOnePost()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(workspace, await OwnerAsync(h, name: "Ada"), memberId: "U1ADA", confirmed: false);

        await SweepPastBoundAsync(h);

        var said = Said(Assert.Single(await Posts(h)));
        Assert.Contains("Owners: Ada", said);
        Assert.DoesNotContain("<@", said);
    }

    [Fact]
    public async Task NoOwner_OnePost_WithNoOwnersLine()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");

        await SweepPastBoundAsync(h);

        var content = ChatMessageContent.Read(Assert.Single(await Posts(h)).Content)!;
        Assert.Null(content.Rich);
        Assert.Equal(2, content.Lines.Count);
        Assert.DoesNotContain("Owners", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task ApproversAreNotNamed()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        await OwnerAsync(h, ProjectMemberRole.Approver, name: "Approver");

        await SweepPastBoundAsync(h);

        Assert.DoesNotContain("Approver", Said(Assert.Single(await Posts(h))));
    }

    [Fact]
    public async Task OneLinkedOwner_IsToldDirectly_AndNothingGoesToTheChannel()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(workspace, await OwnerAsync(h), memberId: "U1ADA");

        await SweepPastBoundAsync(h);

        Assert.Single(await Messages(h));
        Assert.Empty(await Posts(h));
    }

    [Fact]
    public async Task AnOnlyOwnerWithTheSwitchOff_AndARoom_IsPostedToTheChannel_TaggedAndNotMessaged()
    {
        var h = new Harness();
        var issue = await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var room = await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(workspace, await OwnerAsync(h, name: "Ada"), memberId: "U1ADA", stuckTickets: false);

        var observation = await SweepPastBoundAsync(h);

        var post = Assert.Single(await Posts(h));
        Assert.Equal(room, post.RoomId);
        Assert.Equal(StuckOwnerMessages.SubjectOf(issue.Id), post.Subject);
        Assert.Contains("Owners: <@U1ADA>", Said(post));
        Assert.Empty(await Messages(h));
        Assert.Contains("1 told, 0 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task AnOnlyOwnerWithTheSwitchOff_AndNoRoom_IsToldNothing_AndNothingIsRemembered()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h), memberId: "U1ADA", stuckTickets: false);

        var observation = await SweepPastBoundAsync(h);

        Assert.Empty(await h.Db.ChatMessages.ToListAsync());
        Assert.Empty(await h.Db.ChatSubjects.ToListAsync());
        Assert.Contains("0 told, 1 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task WithTwoLinks_TheOldestOneOff_TheNewerOneIsUsed()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var second = await seed.WorkspaceAsync("T2", h.ProjectId);
        var owner = await OwnerAsync(h);
        var newer = await seed.LinkAsync(second, owner, memberId: "U2");
        var older = await seed.LinkAsync(workspace, owner, memberId: "U1", stuckTickets: false);
        (await h.Db.ChatLinks.SingleAsync(l => l.Id == newer)).ConfirmedAt = Now.AddDays(1);
        (await h.Db.ChatLinks.SingleAsync(l => l.Id == older)).ConfirmedAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        await SweepPastBoundAsync(h);

        Assert.Equal(newer, Assert.Single(await Messages(h)).LinkId);
        Assert.Empty(await Posts(h));
    }

    [Fact]
    public async Task WithNoMatchingRoom_NothingIsSentOrRemembered_AndAddingOneSendsOnTheNextSweep()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "general", changelog: true, questions: true, problems: true);
        await seed.RoomAsync(workspace, "blockers");

        var observation = await SweepPastBoundAsync(h);

        Assert.Empty(await h.Db.ChatMessages.ToListAsync());
        Assert.Empty(await h.Db.ChatSubjects.ToListAsync());
        Assert.Contains("0 told, 1 with nowhere to go", observation.Looked);

        await seed.RoomAsync(workspace, "AER-Blockers");
        observation = await h.SweepAsync();

        Assert.Single(await Posts(h));
        Assert.Contains("1 told, 0 with nowhere to go", observation.Looked);
    }

    [Fact]
    public async Task ARoomWithEverySwitchOff_IsUsed_ByItsName()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers", changelog: false, questions: false, problems: false, unownedProblems: false);

        await SweepPastBoundAsync(h);

        Assert.Single(await Posts(h));
    }

    [Fact]
    public async Task ARoomOnChosenProjects_IsUsedOnlyWhenThisProjectIsChosen()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var elsewhere = await seed.ProjectAsync("OTH");
        var room = await seed.RoomAsync(workspace, "aer-blockers", allProjects: false, chosen: [elsewhere]);

        await SweepPastBoundAsync(h);
        Assert.Empty(await Posts(h));
        Assert.Empty(await h.Db.ChatSubjects.ToListAsync());

        h.Db.ChatRoomProjects.Add(new EfHatchChatRoomProject { RoomId = room, WorkspaceId = workspace, ProjectId = h.ProjectId });
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Single(await Posts(h));
    }

    [Fact]
    public async Task ARoomInAWorkspaceTheProjectIsNotBoundTo_IsNotUsed()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, _) = await SeededAsync(h);
        var unbound = await seed.WorkspaceAsync("T9");
        await seed.RoomAsync(unbound, "aer-blockers");

        await SweepPastBoundAsync(h);

        Assert.Empty(await Posts(h));
    }

    [Fact]
    public async Task TheKeyBeatsTheName_ThenTheRoomAddedFirstWins()
    {
        var h = new Harness();
        (await h.Db.Projects.SingleAsync()).Name = "Big Hatch";
        await h.Db.SaveChangesAsync();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var second = await seed.WorkspaceAsync("T2", h.ProjectId);
        var byName = await seed.RoomAsync(workspace, "big-hatch-blockers");
        var newer = await seed.RoomAsync(second, "aer-blockers");
        var older = await seed.RoomAsync(workspace, "AER-blockers");
        (await h.Db.ChatRooms.SingleAsync(r => r.Id == newer)).CreatedAt = Now.AddDays(1);
        (await h.Db.ChatRooms.SingleAsync(r => r.Id == older)).CreatedAt = Now.AddDays(-1);
        (await h.Db.ChatRooms.SingleAsync(r => r.Id == byName)).CreatedAt = Now.AddDays(-5);
        await h.Db.SaveChangesAsync();

        await SweepPastBoundAsync(h);

        Assert.Equal(older, Assert.Single(await Posts(h)).RoomId);
    }

    [Fact]
    public async Task TheName_WithSpacesAsHyphens_IsMatchedWhenNoKeyRoomExists()
    {
        var h = new Harness();
        (await h.Db.Projects.SingleAsync()).Name = "Big Hatch";
        await h.Db.SaveChangesAsync();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        var room = await seed.RoomAsync(workspace, "big-hatch-blockers");

        await SweepPastBoundAsync(h);

        Assert.Equal(room, Assert.Single(await Posts(h)).RoomId);
    }

    [Fact]
    public async Task ATicketPostedToTheChannel_IsNotToldDirectlyWhenTheOwnerLinksLater_AndTheReverse()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        var owner = await OwnerAsync(h, name: "Ada");
        await SweepPastBoundAsync(h);
        Assert.Single(await Posts(h));

        await seed.LinkAsync(workspace, owner, memberId: "U1ADA");
        var observation = await h.SweepAsync();

        Assert.Empty(await Messages(h));
        Assert.Single(await Posts(h));
        Assert.DoesNotContain("told", observation.Looked);

        // The reverse: told directly first, then a second owner arrives, and the channel stays quiet.
        var g = new Harness();
        await StuckAsync(g, "a thing");
        var (gseed, gworkspace) = await SeededAsync(g);
        await gseed.RoomAsync(gworkspace, "aer-blockers");
        await gseed.LinkAsync(gworkspace, await OwnerAsync(g), memberId: "U1ADA");
        await SweepPastBoundAsync(g);
        await OwnerAsync(g, name: "Second");
        await g.SweepAsync();

        Assert.Single(await Messages(g));
        Assert.Empty(await Posts(g));
    }

    [Fact]
    public async Task ATitleOrNameHoldingSlackSyntax_TagsNobody_AndABadStoredMemberIdIsNotATag()
    {
        var h = new Harness();
        await StuckAsync(h, "<@U123> <!channel> fish");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        await seed.LinkAsync(workspace, await OwnerAsync(h, name: "<@U999>"), memberId: "U1> <!channel");
        await OwnerAsync(h, name: "<!here>");

        await SweepPastBoundAsync(h);

        var said = Said(Assert.Single(await Posts(h)));
        Assert.DoesNotContain("<@", said);
        Assert.DoesNotContain("<!", said);
        Assert.Contains("&lt;@U123&gt;", said);
        Assert.Contains("&lt;@U999&gt;", said);
    }

    [Fact]
    public async Task APostThatThrows_IsNotMarkedTold_AndTheRestOfTheSweepRuns()
    {
        var h = new Harness();
        await StuckAsync(h, "first");
        await StuckAsync(h, "second");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        h.Owners = tickets => new ThrowsFor("AER-1", h, tickets);

        await SweepPastBoundAsync(h);

        var post = Assert.Single(await Posts(h));
        Assert.StartsWith("AER-2 is stuck", ChatMessageContent.Read(post.Content)!.Title);
        Assert.Single(await h.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task ALongOwnersLine_NamesTenAndSaysHowManyMore()
    {
        var h = new Harness();
        await StuckAsync(h, "a thing");
        var (seed, workspace) = await SeededAsync(h);
        await seed.RoomAsync(workspace, "aer-blockers");
        for (var i = 0; i < 13; i++) await OwnerAsync(h, name: $"Owner {i:00}");

        await SweepPastBoundAsync(h);

        var said = Said(Assert.Single(await Posts(h)));
        Assert.Contains("Owner 09", said);
        Assert.DoesNotContain("Owner 10", said);
        Assert.Contains("and 3 more", said);
    }

    // ---- helpers ----

    private sealed class ThrowsFor(string key, Harness h, TicketMessages tickets) : StuckOwnerMessages(
        h.Db, RosterSeed.For(h.Db, h.AppDb), new ChatOutbox(h.Db, h.Time), h.Links, tickets,
        Microsoft.Extensions.Options.Options.Create(h.Auth), h.Time, NullLogger<StuckOwnerMessages>.Instance)
    {
        internal override ChatMessageContent Build(Planned ticket, TicketWaits waits) =>
            ticket.Key == key ? throw new InvalidOperationException("no message for this one") : base.Build(ticket, waits);

        internal override ChatMessageContent BuildBlocker(PlannedRoom ticket) =>
            ticket.Key == key ? throw new InvalidOperationException("no message for this one") : base.BuildBlocker(ticket);
    }

    private static async Task<EfHatchIssue> StuckAsync(Harness h, string title)
    {
        var (issue, _) = await h.SeedStuckQuestionAsync();
        issue.Title = title;
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task<(ChatOutboxSeed Seed, int Workspace)> SeededAsync(Harness h)
    {
        var seed = new ChatOutboxSeed(h.Db, Now);
        return (seed, await seed.WorkspaceAsync("T1", h.ProjectId));
    }

    /// <summary>A person still in Hatch.</summary>
    private static async Task<Guid> LivePersonAsync(Harness h, string name = "P")
    {
        var id = Guid.NewGuid();
        h.AppDb.People.Add(new EfPerson { Id = id, Name = name, Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
        await h.AppDb.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> OwnerAsync(Harness h, string role = ProjectMemberRole.Owner, bool live = true, string name = "P")
    {
        var id = live ? await LivePersonAsync(h, name) : Guid.NewGuid();
        h.Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = h.ProjectId, PersonId = id, Role = role, CreatedAt = Now });
        await h.Db.SaveChangesAsync();
        return id;
    }

    private static async Task ArrangeAsync(Harness h, ChatOutboxSeed seed, int workspace, Nowhere case_)
    {
        switch (case_)
        {
            case Nowhere.TwoOwners:
                await seed.LinkAsync(workspace, await OwnerAsync(h), memberId: "U1");
                await seed.LinkAsync(workspace, await OwnerAsync(h), memberId: "U2");
                break;
            case Nowhere.NoOwner:
                break;
            case Nowhere.OnlyAnApprover:
                await seed.LinkAsync(workspace, await OwnerAsync(h, ProjectMemberRole.Approver));
                break;
            case Nowhere.OwnerGone:
                await seed.LinkAsync(workspace, await OwnerAsync(h, live: false));
                break;
            case Nowhere.NoConfirmedLink:
                await seed.LinkAsync(workspace, await OwnerAsync(h), confirmed: false);
                break;
            case Nowhere.LinkInAnUnboundWorkspace:
                var unbound = await seed.WorkspaceAsync("T9");
                await seed.LinkAsync(unbound, await OwnerAsync(h));
                break;
        }
    }

    /// <summary>One sweep to start the clock, then one a full bound later.</summary>
    private static async Task<GooseObservation> SweepPastBoundAsync(Harness h)
    {
        await h.SweepAsync();
        h.Time.Advance(Bound);
        return await h.SweepAsync();
    }

    private static Task<List<EfHatchChatMessage>> Messages(Harness h) =>
        h.Db.ChatMessages.Where(m => m.Kind == Direct).OrderBy(m => m.Id).ToListAsync();

    private static Task<List<EfHatchChatMessage>> Posts(Harness h) =>
        h.Db.ChatMessages.Where(m => m.Kind == Blocker).OrderBy(m => m.Id).ToListAsync();

    private static string Said(EfHatchChatMessage post) => SlackChatProvider.Format(ChatMessageContent.Read(post.Content)!);
}
