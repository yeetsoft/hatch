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
        Assert.Equal("AER-1 is stuck: The export page will not load", content.Title);
        Assert.Contains("unanswered question", content.Lines[0]);
        Assert.Equal("Since 2026-12-17 12:00 UTC", content.Lines[1]);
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

        Assert.Equal("AER-1 is stuck: one two three", ChatMessageContent.Read(Assert.Single(await Messages(h)).Content)!.Title);
    }

    [Fact]
    public async Task ATicketThatThrows_IsNotMarkedTold_AndTheRestOfTheSweepRuns()
    {
        var h = new Harness();
        await StuckAsync(h, "first");
        await StuckAsync(h, "second");
        var (seed, workspace) = await SeededAsync(h);
        await seed.LinkAsync(workspace, await OwnerAsync(h));
        h.Owners = new ThrowsFor("AER-1", h);

        var observation = await SweepPastBoundAsync(h);

        var message = Assert.Single(await Messages(h));
        Assert.StartsWith("AER-2 is stuck", ChatMessageContent.Read(message.Content)!.Title);
        var subject = Assert.Single(await h.Db.ChatSubjects.ToListAsync());
        Assert.Equal(message.Subject, subject.Subject);
        Assert.Equal(2, await h.Db.GooseSightings.CountAsync());
        Assert.Contains("1 told", observation.Looked);

        // The one that failed is tried again on the next sweep, with a working service.
        h.Owners = new StuckOwnerMessages(
            h.Db, RosterSeed.For(h.Db, h.AppDb), new ChatOutbox(h.Db, h.Time), new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions())),
            NullLogger<StuckOwnerMessages>.Instance);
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

    // ---- helpers ----

    private sealed class ThrowsFor(string key, Harness h) : StuckOwnerMessages(
        h.Db, RosterSeed.For(h.Db, h.AppDb), new ChatOutbox(h.Db, h.Time),
        new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions())), NullLogger<StuckOwnerMessages>.Instance)
    {
        internal override ChatMessageContent Build(Planned ticket) =>
            ticket.Key == key ? throw new InvalidOperationException("no message for this one") : base.Build(ticket);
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
    private static async Task<Guid> LivePersonAsync(Harness h)
    {
        var id = Guid.NewGuid();
        h.AppDb.People.Add(new EfPerson { Id = id, Name = "P", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
        await h.AppDb.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> OwnerAsync(Harness h, string role = ProjectMemberRole.Owner, bool live = true)
    {
        var id = live ? await LivePersonAsync(h) : Guid.NewGuid();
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
}
