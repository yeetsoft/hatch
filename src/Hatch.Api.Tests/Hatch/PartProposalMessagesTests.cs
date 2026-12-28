using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the part's proposals say in Slack, and who is told, in memory on <see cref="FakeChatProvider"/>: each state's
/// words, the direct message to a person (in the ticket's thread where there is one), what is told to nobody, the admin's
/// do-and-report message, and what the part says about a ticket. The press is <see cref="PartProposalPressTests"/>'s.
/// </summary>
public class PartProposalMessagesTests
{
    // ---- 1. an open proposal, to its person ----

    [Fact]
    public async Task AnOpenProposal_IsToldToItsPerson_AsTheSentenceThenTheReason_WithTheActionsButtonAndNo()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue, "It has waited on a person for a week. Nobody has answered. A third sentence.");

        await w.SweepAsync();

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(("direct", $"proposal:{proposal.Id}", w.AnnLink, null), (row.Kind, row.Subject, row.LinkId, row.ParentId));
        var content = PartChatWorld.ContentOf(row);
        Assert.Equal("Set AER-1, \"ticket 1\", as human work", content.Title);
        Assert.Equal(["It has waited on a person for a week. Nobody has answered."], content.Lines);
        Assert.Equal(
            [(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "Set as human work"), (PartChatWorld.Button(proposal.Id, ChatProposalVerb.No), "No")],
            content.Actions!.Select(a => (a.Id, a.Label)));
        Assert.Equal($"{PartChatWorld.Origin}/issues/AER-1", content.TitleLink!.Url);

        // Where buttons cannot go, one line points at the ticket.
        var stand = Assert.Single(content.InPlaceOfActions!);
        Assert.Contains(stand, s => s.Url == $"{PartChatWorld.Origin}/issues/AER-1");
    }

    [Fact]
    public async Task AnOpenProposal_IsTold_Once()
    {
        var w = await PartChatWorld.NewAsync();
        await w.ProposeAsync(await w.IssueAsync());

        await w.SweepAsync();
        await w.SweepAsync();
        await w.SweepAsync();

        Assert.Single(await w.RowsAsync());
        Assert.Single(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task AProposal_IsAReplyInTheThreadOfTheTicketsOwnMessage_ToThatPerson_WhereThereIsOne()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var ticketMessage = await w.TicketMessageAsync(issue);
        var proposal = await w.ProposeAsync(issue);

        await w.SweepAsync();

        var row = (await w.RowOfAsync(proposal))!;
        Assert.Equal((ticketMessage, w.AnnLink), (row.ParentId, row.LinkId));

        // The ticket's own subject is never written here, so the stuck check still tells it.
        Assert.Single(await w.Db.ChatSubjects.Where(s => s.Subject == $"ticket:{issue.Id}").ToListAsync());
        Assert.DoesNotContain(await w.RowsAsync(), r => r.Subject == $"ticket:{issue.Id}" && r.ParentId is not null);
    }

    [Fact]
    public async Task AProposalOnATicketWithNoMessage_IsATopLevelMessage_AndAnotherTicketsThreadIsNotUsed()
    {
        var w = await PartChatWorld.NewAsync();
        var other = await w.IssueAsync();
        await w.TicketMessageAsync(other);
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);

        await w.SweepAsync();

        Assert.Null((await w.RowOfAsync(proposal))!.ParentId);
    }

    // ---- 1b. later news joins the first message's thread ----

    [Fact]
    public async Task ALaterProposalOnTheTicket_IsAReplyInTheThreadOfTheFirstProposalsMessage()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var first = await w.ProposeAsync(issue);
        await w.SweepAsync();
        await w.ExpireAsync();

        var second = await w.ProposeAsync(issue);
        Assert.NotEqual(first.Id, second.Id);
        await w.SweepAsync();

        var parent = (await w.RowOfAsync(first))!;
        var row = (await w.RowOfAsync(second))!;
        Assert.Equal((parent.Id, w.AnnLink, null), (row.ParentId, row.LinkId, parent.ParentId));
    }

    [Fact]
    public async Task WhatThePartDidAlone_IsAReplyInTheThreadOfTheAdminsOwnMessageAboutTheTicket_WhereThereIsOne()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();

        // An earlier proposal went to Ada.
        var first = await w.ProposeAsync(issue);
        (await w.Db.PartProposals.SingleAsync(p => p.Id == first.Id)).ForPersonId = w.Ada.Id;
        await w.Db.SaveChangesAsync();
        await w.SweepAsync();
        await w.ExpireAsync();

        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        var alone = await w.ProposeAsync(issue);
        Assert.Equal(EfHatchPartProposal.DoneAlone, alone.State);
        await w.SweepAsync();

        var parent = (await w.RowOfAsync(first))!;
        var row = (await w.RowOfAsync(alone))!;
        Assert.Equal((parent.Id, w.AdaLink), (row.ParentId, row.LinkId));

        await w.SweepAsync();
        Assert.Single(await w.RowsAsync(), r => r.Subject == PartProposalMessages.SubjectOf(alone.Id));
    }

    [Fact]
    public async Task TwoFreshProposalsOnATicketInOneSweep_OpenOneMessage_AndTheSecondIsAReplyAtTheNextLook()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var first = await w.ProposeAsync(issue);
        var again = new EfHatchPartProposal
        {
            PassId = first.PassId, Kind = first.Kind, IssueId = first.IssueId, Reason = "again", ForPersonId = first.ForPersonId,
            StatusIdAtProposal = first.StatusIdAtProposal, CreatedAt = first.CreatedAt,
        };
        w.Db.PartProposals.Add(again);
        await w.Db.SaveChangesAsync();

        await w.SweepAsync();

        var top = Assert.Single(await w.RowsAsync());
        Assert.Equal((PartProposalMessages.SubjectOf(first.Id), null), (top.Subject, top.ParentId));

        await w.SweepAsync();

        var reply = Assert.Single(await w.RowsAsync(), r => r.Subject == PartProposalMessages.SubjectOf(again.Id));
        Assert.Equal(top.Id, reply.ParentId);
        Assert.Equal(2, (await w.RowsAsync()).Count);
    }

    [Fact]
    public async Task AMessageGivenUpOn_IsNoThread_AndTheNewMessageIsTopLevel()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var first = await w.ProposeAsync(issue);
        await w.SweepAsync();
        await w.ExpireAsync();
        await w.SweepAsync();

        var dropped = await w.Db.ChatMessages.SingleAsync(m => m.Subject == PartProposalMessages.SubjectOf(first.Id));
        dropped.DroppedAt = w.Time.GetUtcNow();
        await w.Db.SaveChangesAsync();

        var second = await w.ProposeAsync(issue);
        await w.SweepAsync();

        Assert.Null((await w.RowOfAsync(second))!.ParentId);
    }

    [Fact]
    public async Task AStuckMessageThatIsItselfAReply_IsNotAThreadsRoot()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var first = await w.ProposeAsync(issue);
        await w.SweepAsync();
        var root = (await w.RowOfAsync(first))!;

        await w.Outbox.QueueToLinksAsync(
            ChatMessageKind.Direct, $"ticket:{issue.Id}", [w.AnnLink], new ChatMessageContent("AER-1 stuck", null, [], []), default, root.Id);
        await w.Db.SaveChangesAsync();
        await w.ExpireAsync();

        var second = await w.ProposeAsync(issue);
        await w.SweepAsync();

        Assert.Equal(root.Id, (await w.RowOfAsync(second))!.ParentId);
    }

    // ---- 2. nobody to tell ----

    [Fact]
    public async Task AProposalWithNoPerson_SendsNothing_AndIsNotSentAsANewMessageLater()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        var stored = await w.Db.PartProposals.SingleAsync(p => p.Id == proposal.Id);
        stored.ForPersonId = null;
        await w.Db.SaveChangesAsync();

        await w.SweepAsync();
        await w.SweepAsync();
        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.No, default);
        await w.SweepAsync();

        Assert.Empty(await w.RowsAsync());
        await w.SendAsync();
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APersonWithNoConfirmedLinkInABoundWorkspace_IsToldNothing_AndAlinkMadeLaterIsNotSentTheOldProposal()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();

        // Ann's one link is in a workspace the project is not bound to.
        var link = await w.Db.ChatLinks.SingleAsync(l => l.Id == w.AnnLink);
        link.WorkspaceId = await w.Chat.Seed.WorkspaceAsync("TELSE");
        await w.Db.SaveChangesAsync();
        var proposal = await w.ProposeAsync(issue);

        await w.SweepAsync();
        Assert.Empty(await w.RowsAsync());

        link.WorkspaceId = w.Workspace;
        await w.Db.SaveChangesAsync();
        await w.SweepAsync();

        Assert.Empty(await w.RowsAsync());
        Assert.Equal(EfHatchPartProposal.Open, (await w.ReloadAsync(proposal)).State);
    }

    [Theory]
    [InlineData("unconfirmed")]
    [InlineData("stuck-off")]
    public async Task ALinkThatIsNotConfirmed_OrHasTheTicketSwitchOff_IsNotOneToTell(string how)
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var link = await w.Db.ChatLinks.SingleAsync(l => l.Id == w.AnnLink);
        if (how == "unconfirmed") link.ConfirmedAt = null;
        else link.StuckTickets = false;
        await w.Db.SaveChangesAsync();
        await w.ProposeAsync(issue);

        await w.SweepAsync();

        Assert.Empty(await w.RowsAsync());
    }

    [Fact]
    public async Task OfTwoLinks_TheOldestConfirmedIsChosen()
    {
        var w = await PartChatWorld.NewAsync();
        var second = await w.Chat.Seed.LinkAsync(w.Workspace, w.Ann.Id, "UANN2");
        (await w.Db.ChatLinks.SingleAsync(l => l.Id == second)).ConfirmedAt = PartChatWorld.Now.AddDays(-10);
        await w.Db.SaveChangesAsync();
        var proposal = await w.ProposeAsync(await w.IssueAsync());

        await w.SweepAsync();

        Assert.Equal(second, (await w.RowOfAsync(proposal))!.LinkId);
    }

    // ---- 3. the message follows the proposal to its end ----

    [Fact]
    public async Task APressedProposal_IsEdited_WithWhoAndWhen_AndTheButtonsGo()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        await w.SweepAsync();

        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.Do, default);
        await w.SweepAsync();

        var content = PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!);
        Assert.Null(content.Actions);
        Assert.Equal(["because", "Done by Ann at 2026-11-23 12:00 UTC."], content.Lines);
        Assert.Equal(2, (await w.RowOfAsync(proposal))!.Revision);
    }

    [Fact]
    public async Task ADeclinedProposal_IsEdited_ToSayWhoSaidNo()
    {
        var w = await PartChatWorld.NewAsync();
        var proposal = await w.ProposeAsync(await w.IssueAsync());
        await w.SweepAsync();

        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.No, default);
        await w.SweepAsync();

        var content = PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!);
        Assert.Null(content.Actions);
        Assert.Equal("Ann said no at 2026-11-23 12:00 UTC.", content.Lines[^1]);
    }

    [Fact]
    public async Task AnExpiredProposal_IsEdited_ToSayItRanOutAfterThreeDays_InTheStatesWordsAndNotTheStoredOnes()
    {
        var w = await PartChatWorld.NewAsync();
        var proposal = await w.ProposeAsync(await w.IssueAsync());
        await w.SweepAsync();

        w.Time.Advance(TimeSpan.FromDays(3));
        await w.Proposals.ExpireAsync(w.Time.GetUtcNow(), default);
        await w.SweepAsync();

        var content = PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!);
        Assert.Null(content.Actions);
        Assert.Equal("Ran out after three days with no answer.", content.Lines[^1]);
        Assert.DoesNotContain("three days passed", string.Join(' ', content.Lines));
    }

    [Fact]
    public async Task AProposalThatTheTicketOutranFirst_IsEdited_ToSayWhy()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        await w.SweepAsync();

        // Somebody set it by hand.
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).HumanWork = true;
        await w.Db.SaveChangesAsync();
        await w.Proposals.ExpireAsync(w.Time.GetUtcNow(), default);
        await w.SweepAsync();

        var content = PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!);
        Assert.Null(content.Actions);
        Assert.Equal("Not done: the ticket already is as asked.", content.Lines[^1]);
    }

    [Fact]
    public async Task AnEndedProposalNeverTold_IsNotTold_AndATimeBeyondAWeekIsNotEdited()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.No, default);

        await w.SweepAsync();
        Assert.Empty(await w.RowsAsync());

        var other = await w.ProposeAsync(await w.IssueAsync());
        await w.SweepAsync();
        w.Time.Advance(TimeSpan.FromDays(2));
        await w.Proposals.PressAsync(other.Id, w.Ann.Id, "Ann", PartProposals.No, default);
        w.Time.Advance(PartProposalMessages.EditFor + TimeSpan.FromDays(1));
        await w.SweepAsync();

        Assert.Equal(1, (await w.RowOfAsync(other))!.Revision);
    }

    // ---- 4. what the part did alone ----

    [Fact]
    public async Task WhatThePartDidAlone_IsToldToTheAdminWhoSetTheLevel_InOneTopLevelMessage_WithUndo()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.TicketMessageAsync(issue);
        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        var proposal = await w.ProposeAsync(issue, "It waits on a person.");
        Assert.Equal(EfHatchPartProposal.DoneAlone, proposal.State);

        await w.SweepAsync();

        var row = (await w.RowOfAsync(proposal))!;
        Assert.Equal((w.AdaLink, null), (row.LinkId, row.ParentId));
        var content = PartChatWorld.ContentOf(row);
        Assert.Equal("Set AER-1, \"ticket 1\", as human work", content.Title);
        Assert.Equal(["It waits on a person.", "Done on its own at 2026-11-23 12:00 UTC. Undo puts it back."], content.Lines);
        Assert.Equal([(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Undo), "Undo")], content.Actions!.Select(a => (a.Id, a.Label)));

        // Ann, the owner, hears nothing of it, and a second sweep adds nothing.
        await w.SweepAsync();
        Assert.Single(await w.RowsAsync(), r => r.Subject.StartsWith("proposal:"));
    }

    [Fact]
    public async Task WhatThePartDidAtDo_IsToldToNobody_StaysOnThePage_AndNoLevelChangeOrUndoTellsIt()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.SetLevelAsync(EfHatchPartLevel.Do);
        var proposal = await w.ProposeAsync(issue, "It waits on a person.");
        Assert.Equal((EfHatchPartProposal.DoneAlone, EfHatchPartLevel.Do), (proposal.State, proposal.ActedAtLevel));
        Assert.True((await w.ReloadAsync(issue)).HumanWork);

        await w.SweepAsync();
        await w.SendAsync();

        await AssertNothingToldAsync(w);
        var listed = Assert.IsType<OkObjectResult>(
            (await new PartProposalsController(w.Db, new StubCallerIdentity { Person = w.Ada }, w.Proposals).List("done-alone", default)).Result);
        var dto = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PartProposalDto>>(listed.Value));
        Assert.Equal((proposal.Id, "done-alone"), (dto.Id, dto.State));

        // The level the part acted at is the one that counts: a later level changes nothing about this row.
        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        await w.SweepAsync();
        await w.SendAsync();
        await AssertNothingToldAsync(w);

        // An undo is quiet too: there is no message to edit, and none is made.
        Assert.Equal(PartPressCase.Done, (await w.Proposals.UndoAsync(proposal.Id, w.Ada.Id, "Ada", default)).Case);
        await w.SweepAsync();
        await w.SendAsync();
        await AssertNothingToldAsync(w);
    }

    [Fact]
    public async Task WhatThePartDidAtDoAndReport_IsStillToldOnce_WhenTheLevelIsChangedToDoBeforeTheFirstSweep()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        var proposal = await w.ProposeAsync(issue, "It waits on a person.");
        Assert.Equal(EfHatchPartLevel.DoAndReport, proposal.ActedAtLevel);

        await w.SetLevelAsync(EfHatchPartLevel.Do);
        await w.SweepAsync();
        await w.SweepAsync();

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(($"proposal:{proposal.Id}", w.AdaLink), (row.Subject, row.LinkId));
    }

    private static async Task AssertNothingToldAsync(PartChatWorld w)
    {
        Assert.Empty(await w.RowsAsync());
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APutBackProposal_IsEdited_ToSayWhoPutItBack()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        var proposal = await w.ProposeAsync(issue);
        await w.SweepAsync();

        await w.Proposals.UndoAsync(proposal.Id, w.Ada.Id, "Ada", default);
        await w.SweepAsync();

        var content = PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!);
        Assert.Null(content.Actions);
        Assert.Equal("Put back by Ada at 2026-11-23 12:00 UTC.", content.Lines[^1]);
    }

    // ---- 5. what the part says ----

    [Fact]
    public async Task WhatThePartSays_IsAReplyInTheTicketsThread_OncePerSaying()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var ticketMessage = await w.TicketMessageAsync(issue);
        var pass = await w.PassAsync([new PartSay("It is waiting on a review.", "AER-1"), new PartSay("Nothing else to report.")]);

        await w.SweepAsync();
        await w.SweepAsync();

        var said = Assert.Single(await w.RowsAsync(), r => r.Subject.StartsWith("say:"));
        Assert.Equal(($"say:{pass}:0", ticketMessage, w.AnnLink), (said.Subject, said.ParentId, said.LinkId));
        var content = PartChatWorld.ContentOf(said);
        Assert.Equal(("AER-1 ticket 1", "It is waiting on a review."), (content.Title, content.Body));
        Assert.Null(content.Actions);
    }

    [Fact]
    public async Task WhatThePartSays_GoesUnderTheTicketsTopLevelProposalMessage_WhereTheStuckCheckToldNothing()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        var pass = await w.PassAsync([new PartSay("Worth a look.", "AER-1")]);

        await w.SweepAsync();

        var said = Assert.Single(await w.RowsAsync(), r => r.Subject.StartsWith("say:"));
        var parent = (await w.RowOfAsync(proposal))!;
        Assert.Equal((parent.Id, $"say:{pass}:0"), (said.ParentId, said.Subject));
    }

    [Fact]
    public async Task WhatThePartSays_WithNoThread_GoesNowhere_AndNeverOpensAMessage()
    {
        var w = await PartChatWorld.NewAsync();
        await w.IssueAsync();
        await w.PassAsync([new PartSay("It is waiting on a review.", "AER-1"), new PartSay("A general word.")]);

        await w.SweepAsync();
        await w.SweepAsync();

        Assert.Empty(await w.RowsAsync());
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task ASayingOfAPassThatEndedLongAgo_IsNotTold()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.TicketMessageAsync(issue);
        await w.PassAsync([new PartSay("Old news.", "AER-1")]);

        w.Time.Advance(PartProposalMessages.SayFor + TimeSpan.FromHours(1));
        await w.SweepAsync();

        Assert.Single(await w.RowsAsync());
    }

    // ---- 6. the part's own look ----

    [Fact]
    public async Task APartThatIsOff_SendsNothing_AndAPartThatIsOn_TellsInItsLook()
    {
        var w = await PartChatWorld.NewAsync();
        var proposal = await w.ProposeAsync(await w.IssueAsync());

        await w.Job().RunAsync(default);
        Assert.Empty(await w.RowsAsync());

        await w.PartOnAsync();
        await w.Job().RunAsync(default);

        Assert.Equal(proposal.Id, PartProposalMessages.ProposalIdOf((await w.RowsAsync()).Single().Subject));
    }

    [Fact]
    public async Task ALookThatEndsAProposal_EditsItsMessage_InTheSameLook()
    {
        var w = await PartChatWorld.NewAsync();
        var proposal = await w.ProposeAsync(await w.IssueAsync());
        await w.PartOnAsync();
        await w.Job().RunAsync(default);
        Assert.NotNull(PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!).Actions);

        w.Time.Advance(TimeSpan.FromDays(3));
        await w.OpenPassAsync();
        await w.Job().RunAsync(default);

        Assert.Null(PartChatWorld.ContentOf((await w.RowOfAsync(proposal))!).Actions);
    }

    // ---- 7. one sender, end to end ----

    [Fact]
    public async Task TheSenderPostsAProposalInTheTicketsThread_AndEditsItInPlace_WhenItEnds()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.TicketMessageAsync(issue);
        var proposal = await w.ProposeAsync(issue);
        await w.SweepAsync();

        await w.SendAsync();
        await w.SendAsync();

        var post = Assert.Single(w.Provider.Sends);
        Assert.Equal(("post", "D-UANN"), (post.Kind, post.ChannelId));
        var thread = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(("D-UANN", "ts-1"), (thread.ChannelId, thread.ThreadId));
        Assert.Equal("Set AER-1, \"ticket 1\", as human work", thread.Content.Title);

        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.No, default);
        await w.SweepAsync();
        await w.SendAsync();

        var edit = w.Provider.Sends.Last();
        Assert.Equal(("update", "ts-thread-1"), (edit.Kind, edit.MessageId));
        Assert.Single(w.Provider.ThreadPosts);
    }

    // ---- a proposal about no ticket ----

    /// <summary>A proposal made about something that is not a ticket, as the pass stores it, for the person it is for.</summary>
    private static async Task<EfHatchPartProposal> SubjectProposalAsync(
        PartChatWorld w, string kind, string subject, string basis, string args = "{}", Guid? forPerson = null)
    {
        var row = new EfHatchPartProposal
        {
            PassId = 7, Kind = kind, Subject = subject, Reason = "because", CreatedAt = w.Time.GetUtcNow(), Args = args, Basis = basis,
            ForPersonId = forPerson,
        };
        w.Db.PartProposals.Add(row);
        await w.Db.SaveChangesAsync();
        return row;
    }

    [Fact]
    public async Task AProjectProposal_IsATopLevelMessageToTheOwner_WithNoTicketToLinkTo()
    {
        var w = await PartChatWorld.NewAsync();
        var proposal = await SubjectProposalAsync(
            w, SetProjectPriority.Name, "project:AER", """{"level":"normal","by":null,"at":null,"name":"Aer"}""",
            """{"level":"paused"}""", forPerson: w.Ann.Id);

        await w.SweepAsync();

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal(($"proposal:{proposal.Id}", w.AnnLink, null), (row.Subject, row.LinkId, row.ParentId));
        var content = PartChatWorld.ContentOf(row);
        Assert.Equal("Pause project AER, \"Aer\"", content.Title);
        Assert.Null(content.TitleLink);
        Assert.Equal(["because"], content.Lines);
        Assert.Equal(
            [(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "Set the project's level"), (PartChatWorld.Button(proposal.Id, ChatProposalVerb.No), "No")],
            content.Actions!.Select(a => (a.Id, a.Label)));
        Assert.Equal("Do it from Hatch", Assert.Single(Assert.Single(content.InPlaceOfActions!)).Text);
    }

    [Fact]
    public async Task ARunnerProposal_LinksToTheRunner_AndAFindingProposalToTheGoose()
    {
        var w = await PartChatWorld.NewAsync();
        var runner = await SubjectProposalAsync(w, LiftRunnerPause.Name, "runner:runner a:12", "{}");
        var finding = await SubjectProposalAsync(
            w, FileBug.Name, "finding:5", """{"title":"Merge train standing behind AER-9","project":"AER"}""", forPerson: w.Ann.Id);

        await w.SweepAsync();

        // A runner has no project, so nobody is its person: it is built for the page, and no message is queued.
        var rows = await w.RowsAsync();
        Assert.DoesNotContain(rows, r => r.Subject == $"proposal:{runner.Id}");
        var runnerContent = w.Messages.Build(await w.Db.PartProposals.AsNoTracking().Include(p => p.Issue).SingleAsync(p => p.Id == runner.Id));
        Assert.Equal("Lift the board's pause on runner a, session 12", runnerContent.Title);
        Assert.Equal($"{PartChatWorld.Origin}/runners/runner%20a", runnerContent.TitleLink!.Url);
        Assert.Contains(Assert.Single(runnerContent.InPlaceOfActions!), s => s.Url == $"{PartChatWorld.Origin}/runners/runner%20a");

        var bugContent = PartChatWorld.ContentOf(Assert.Single(rows, r => r.Subject == $"proposal:{finding.Id}"));
        Assert.Equal("File a bug for \"Merge train standing behind AER-9\" in AER", bugContent.Title);
        Assert.Equal($"{PartChatWorld.Origin}/goose", bugContent.TitleLink!.Url);
        Assert.Equal("File a bug", bugContent.Actions![0].Label);
    }

    [Fact]
    public async Task AProposalAboutNoTicket_IsEditedAsItEnds_AndTheUndoOfOneWithNoUndoSaysWhyAndNamesNoTicket()
    {
        var w = await PartChatWorld.NewAsync();
        var made = new EfHatchGooseFinding
        {
            Check = "train-ready", Subject = "AER", Token = "AER-9", ProjectId = w.Project.Id,
            BeganAt = PartChatWorld.Now.AddHours(-2), OpenedAt = PartChatWorld.Now.AddHours(-1), Sentence = "stood ready",
        };
        w.Db.GooseFindings.Add(made);
        await w.Db.SaveChangesAsync();
        var proposal = await SubjectProposalAsync(
            w, FileBug.Name, $"finding:{made.Id}", """{"title":"A finding","project":"AER"}""", forPerson: w.Ann.Id);
        await w.SweepAsync();
        await w.SendAsync();

        await w.Proposals.PressAsync(proposal.Id, w.Ann.Id, "Ann", PartProposals.No, default);
        await w.SweepAsync();
        await w.SendAsync();

        var edit = w.Provider.Sends.Last();
        Assert.Equal("update", edit.Kind);
        var ended = (await w.ReloadAsync(proposal));
        Assert.Equal(EfHatchPartProposal.Declined, ended.State);
        var content = w.Messages.Build(await w.Db.PartProposals.AsNoTracking().Include(p => p.Issue).SingleAsync(p => p.Id == proposal.Id));
        Assert.Null(content.Actions);
        Assert.Equal(["because", "Ann said no at " + ChatText.When(ended.EndedAt!.Value) + "."], content.Lines);

        var notUndone = w.Messages.BuildNotUndone(ended, "it cannot be undone");
        Assert.Contains("Not put back: it cannot be undone.", notUndone.Lines);
        Assert.Equal($"{PartChatWorld.Origin}/goose", Assert.Single(notUndone.InPlaceOfActions!).Single(s => s.Url is not null).Url);
    }

    [Fact]
    public void TheButtonsOfAProposal_AreReadFromTheirIds_AndNothingElseIsRead()
    {
        foreach (var verb in Enum.GetValues<ChatProposalVerb>())
            Assert.Equal(new ChatProposalTarget(42, verb), ChatProposalAction.Read(ChatProposalAction.Write(42, verb)));

        foreach (var other in new[]
        {
            null, "", "hatch.answer:42:0", "hatch.clock:42", "hatch.run:42:later", "hatch.proposal-do:", "hatch.proposal-do:x",
            "hatch.proposal-do:-1", "hatch.proposal-do:4:2", "hatch.proposal-yes:42", "proposal-do:42",
        })
            Assert.Null(ChatProposalAction.Read(other));
    }
}
