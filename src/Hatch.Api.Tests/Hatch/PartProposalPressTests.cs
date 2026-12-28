using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A press on a proposal's button, in memory on <see cref="FakeChatProvider"/>: it does the thing as the person who pressed,
/// the message is edited in place to say what came of it, and a press that is refused, or is not on this proposal's own
/// message, changes nothing.
/// </summary>
public class PartProposalPressTests
{
    private static async Task<(PartChatWorld W, EfHatchIssue Issue, EfHatchPartProposal Proposal)> OpenAsync()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue, "It waits on a person.");
        await w.SweepAsync();
        await w.SendAsync();
        Assert.Equal("ts-1", (await w.RowOfAsync(proposal))!.ExternalId);
        return (w, issue, proposal);
    }

    private static async Task<(PartChatWorld W, EfHatchIssue Issue, EfHatchPartProposal Proposal)> DoneAloneAsync()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        await w.SetLevelAsync(EfHatchPartLevel.DoAndReport);
        var proposal = await w.ProposeAsync(issue, "It waits on a person.");
        await w.SweepAsync();
        await w.SendAsync();
        return (w, issue, proposal);
    }

    private static ChatMessageContent Stored(EfHatchChatMessage? row) => PartChatWorld.ContentOf(row!);

    // ---- 1. the answers ----

    [Fact]
    public async Task APressOnTheActionsButton_DoesItAsThePresser_AndTheSenderEditsTheMessageInPlace()
    {
        var (w, issue, proposal) = await OpenAsync();

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1"), default);

        Assert.True((await w.ReloadAsync(issue)).HumanWork);
        var event_ = await w.Db.IssueEvents.SingleAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged);
        Assert.Equal("Ann", event_.Actor);
        var ended = await w.ReloadAsync(proposal);
        Assert.Equal((EfHatchPartProposal.Pressed, "Ann", w.Ann.Id), (ended.State, ended.EndedBy, ended.ActedForId));
        Assert.Empty(w.Provider.Replies);

        var row = (await w.RowOfAsync(proposal))!;
        Assert.Equal(2, row.Revision);
        Assert.Null(Stored(row).Actions);
        Assert.Equal("Done by Ann at 2026-11-23 12:00 UTC.", Stored(row).Lines[^1]);

        await w.SendAsync();
        var edit = w.Provider.Sends.Last();
        Assert.Equal(("update", "ts-1", "D-UANN"), (edit.Kind, edit.MessageId, edit.ChannelId));
        Assert.Null(edit.Content.Actions);
    }

    [Fact]
    public async Task APressOnNo_EndsIt_AndDoesNothing()
    {
        var (w, issue, proposal) = await OpenAsync();

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.No), "ts-1"), default);

        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal((EfHatchPartProposal.Declined, "Ann"), ((await w.ReloadAsync(proposal)).State, (await w.ReloadAsync(proposal)).EndedBy));
        var content = Stored(await w.RowOfAsync(proposal));
        Assert.Null(content.Actions);
        Assert.Equal("Ann said no at 2026-11-23 12:00 UTC.", content.Lines[^1]);
        Assert.Empty(w.Provider.Replies);
    }

    [Fact]
    public async Task APressOnUndo_PutsItBack_AsThePresser_AndTheMessageSaysSo()
    {
        var (w, issue, proposal) = await DoneAloneAsync();
        Assert.True((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal("ts-1", (await w.RowOfAsync(proposal))!.ExternalId);

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Undo), "ts-1", "UADA"), default);

        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        var ended = await w.ReloadAsync(proposal);
        Assert.Equal((EfHatchPartProposal.Undone, "Ada"), (ended.State, ended.EndedBy));
        var content = Stored(await w.RowOfAsync(proposal));
        Assert.Null(content.Actions);
        Assert.Equal("Put back by Ada at 2026-11-23 12:00 UTC.", content.Lines[^1]);

        await w.SendAsync();
        Assert.Equal("update", w.Provider.Sends.Last().Kind);
    }

    [Fact]
    public async Task AnUndoThatCannotPutItBack_SaysWhyInTheMessage_AndTakesTheButtonOff_AndALaterSweepLeavesItBe()
    {
        var (w, issue, proposal) = await DoneAloneAsync();
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).HumanWork = null;
        await w.Db.SaveChangesAsync();

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Undo), "ts-1", "UADA"), default);

        Assert.Equal(EfHatchPartProposal.DoneAlone, (await w.ReloadAsync(proposal)).State);
        var content = Stored(await w.RowOfAsync(proposal));
        Assert.Null(content.Actions);
        Assert.Contains(content.Lines, l => l.StartsWith("Not put back: its human work is "));
        var revision = (await w.RowOfAsync(proposal))!.Revision;

        await w.SweepAsync();

        Assert.Equal(revision, (await w.RowOfAsync(proposal))!.Revision);
    }

    // ---- 2. refused, and not done ----

    [Fact]
    public async Task APersonWhoMayNotDoIt_IsToldInAReplyOnlyTheySee_AndTheButtonsStay()
    {
        var w = await PartChatWorld.NewAsync();
        var issue = await w.IssueAsync();
        var proposal = await w.ProposeAsync(issue);
        var stored = await w.Db.PartProposals.SingleAsync(p => p.Id == proposal.Id);
        stored.ForPersonId = w.Pat.Id;
        await w.Db.SaveChangesAsync();
        await w.SweepAsync();
        await w.SendAsync();
        var before = (await w.RowOfAsync(proposal))!;

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1", "UPAT"), default);

        var (url, reply) = Assert.Single(w.Provider.Replies);
        Assert.Equal(PartChatWorld.Address, url);
        Assert.False(w.Provider.ReplaceOriginals.Single());
        Assert.Equal("You may not do this", reply.Title);
        Assert.StartsWith("You may not do this", reply.Body);
        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal(EfHatchPartProposal.Open, (await w.ReloadAsync(proposal)).State);
        var after = (await w.RowOfAsync(proposal))!;
        Assert.Equal((before.Revision, before.Content), (after.Revision, after.Content));
        Assert.Equal(2, Stored(after).Actions!.Count);
    }

    [Fact]
    public async Task APressTheWriteRefuses_IsAnsweredInAReplyOnlyThePresserSees_AndTheButtonsStay()
    {
        var w = await PartChatWorld.NewAsync();
        var ambition = await w.IssueAsync();
        ambition.Type = "ambition";
        w.Db.Capabilities.Add(new EfHatchCapability
        {
            IssueId = ambition.Id, ProjectId = ambition.ProjectId, Position = 1, Statement = "it does", HowToTell = "look",
            CreatedBy = "Sam", CreatedAt = PartChatWorld.Now, UpdatedAt = PartChatWorld.Now,
        });
        w.Doing.IsImplementation = true;
        w.Doing.MergesPullRequest = true;
        await w.Db.SaveChangesAsync();
        Assert.Null(await w.Proposals.PlanAsync(
            7, [new PartProposal(StartAmbition.Name, PartChatWorld.KeyOf(ambition), "It is ready.")], w.Time.GetUtcNow(), default));
        var proposal = await w.Db.PartProposals.AsNoTracking().SingleAsync();
        await w.SweepAsync();
        await w.SendAsync();
        var before = (await w.RowOfAsync(proposal))!;
        Assert.StartsWith($"Start {PartChatWorld.KeyOf(ambition)}", Stored(before).Title);
        Assert.Contains("A pass will check 1 capability.", Stored(before).Title);

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1"), default);

        var (_, reply) = Assert.Single(w.Provider.Replies);
        Assert.Equal("Nothing was done", reply.Title);
        Assert.Contains("merges the pull request", reply.Body);
        Assert.Equal(w.Todo.Id, (await w.ReloadAsync(ambition)).StatusId);
        Assert.Equal(EfHatchPartProposal.Open, (await w.ReloadAsync(proposal)).State);
        var after = (await w.RowOfAsync(proposal))!;
        Assert.Equal((before.Revision, before.Content), (after.Revision, after.Content));
    }

    [Fact]
    public async Task APressAfterTheTicketMoved_DoesNothing_AndTheMessageIsEditedToSayWhy()
    {
        var (w, issue, proposal) = await OpenAsync();
        (await w.Db.Issues.SingleAsync(i => i.Id == issue.Id)).StatusId = w.Doing.Id;
        await w.Db.SaveChangesAsync();

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1"), default);

        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal(EfHatchPartProposal.Stale, (await w.ReloadAsync(proposal)).State);
        var content = Stored(await w.RowOfAsync(proposal));
        Assert.Null(content.Actions);
        Assert.Equal("Not done: the ticket has moved to another column since it was proposed.", content.Lines[^1]);
        Assert.Empty(w.Provider.Replies);
    }

    [Fact]
    public async Task AProposalThatAlreadyEnded_IsNotPressedAgain_AndTheMessageSaysHowItEnded()
    {
        var (w, issue, proposal) = await OpenAsync();
        var press = w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1");
        await w.Press.HandleAsync(w.Workspace, press, default);
        var revision = (await w.RowOfAsync(proposal))!.Revision;

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.No), "ts-1"), default);
        await w.Press.HandleAsync(w.Workspace, press, default);

        Assert.Equal(1, await w.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged));
        Assert.Equal(EfHatchPartProposal.Pressed, (await w.ReloadAsync(proposal)).State);
        Assert.Equal(revision, (await w.RowOfAsync(proposal))!.Revision);
    }

    // ---- 3. not this one's own ----

    [Fact]
    public async Task APressOnAnotherMessage_AnotherPerson_OrAnotherWorkspace_IsLeftAlone_WithNoReply()
    {
        var (w, issue, proposal) = await OpenAsync();
        var @do = PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do);
        var otherWorkspace = await w.Chat.Seed.WorkspaceAsync("TOTHER");

        // Another message, another member, another conversation, another workspace, another proposal's id.
        await w.Press.HandleAsync(w.Workspace, w.PressOf(@do, "ts-99"), default);
        await w.Press.HandleAsync(w.Workspace, w.PressOf(@do, "ts-1", "UADA"), default);
        await w.Press.HandleAsync(w.Workspace, w.PressOf(@do, "ts-1") with { ChannelId = "D-ELSEWHERE" }, default);
        await w.Press.HandleAsync(otherWorkspace, w.PressOf(@do, "ts-1"), default);
        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id + 1, ChatProposalVerb.Do), "ts-1"), default);

        Assert.Empty(w.Provider.Replies);
        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal(EfHatchPartProposal.Open, (await w.ReloadAsync(proposal)).State);
        Assert.Equal(1, (await w.RowOfAsync(proposal))!.Revision);
    }

    [Fact]
    public async Task AnIdThatIsNotAProposals_IsLeftToItsOwnHandler()
    {
        var (w, _, _) = await OpenAsync();

        foreach (var id in new[] { "hatch.answer:1:0", "hatch.clock:1", "hatch.run:1:later", "hatch.proposal-do:", "nothing" })
            await w.Press.HandleAsync(w.Workspace, w.PressOf(id, "ts-1"), default);

        Assert.Empty(w.Provider.Replies);
        Assert.Equal(1, (await w.Db.ChatMessages.SingleAsync()).Revision);
    }

    [Fact]
    public async Task APresserWithNoConfirmedLink_IsToldToLinkTheirAccount_AndNothingIsDone()
    {
        var (w, issue, proposal) = await OpenAsync();
        (await w.Db.ChatLinks.SingleAsync(l => l.Id == w.AnnLink)).ConfirmedAt = null;
        await w.Db.SaveChangesAsync();

        await w.Press.HandleAsync(w.Workspace, w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1"), default);

        var (_, reply) = Assert.Single(w.Provider.Replies);
        Assert.Equal("Link your Slack account to do this from here", reply.Title);
        Assert.Equal([new ChatLink("Settings", $"{PartChatWorld.Origin}/settings")], reply.Links);
        Assert.Null((await w.ReloadAsync(issue)).HumanWork);
        Assert.Equal(EfHatchPartProposal.Open, (await w.ReloadAsync(proposal)).State);
    }

    [Fact]
    public async Task AReplyThatThrows_IsNotAFailureOfThePress()
    {
        var (w, _, proposal) = await OpenAsync();
        (await w.Db.ChatLinks.SingleAsync(l => l.Id == w.AnnLink)).ConfirmedAt = null;
        await w.Db.SaveChangesAsync();
        w.Provider.ReplyScript = (url, _) => throw new HttpRequestException($"could not reach {url}");

        var press = w.PressOf(PartChatWorld.Button(proposal.Id, ChatProposalVerb.Do), "ts-1");
        var ex = await Record.ExceptionAsync(() => w.Press.HandleAsync(w.Workspace, press, default));

        Assert.Null(ex);
        Assert.Single(w.Provider.Replies);
    }
}
