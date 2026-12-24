using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PartNotebook"/> - what a pass may write in the part's notebook. The
/// pins are the ones that keep it small and a person's word final: a set is
/// let through whole or refused whole, a corrected thread keeps its words, and
/// a deleted one is not opened again at once.
/// </summary>
public class PartNotebookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Soon = Now.AddHours(2);

    [Fact]
    public async Task AnOpenOnATicket_IsStagedAndSaved()
    {
        var h = await Harness.NewAsync();

        var refusal = await h.Apply(Open("HA-1"));
        await h.Db.SaveChangesAsync();

        Assert.Null(refusal);
        var row = Assert.Single(await h.Db.PartThreads.ToListAsync());
        Assert.Equal(h.Issue(1).Id, row.IssueId);
        Assert.Null(row.Thing);
        Assert.Equal(Now, row.CreatedAt);
        Assert.Equal(Soon, row.LookAt);
    }

    [Fact]
    public async Task AnOpenOnAThing_IsStagedTrimmed()
    {
        var h = await Harness.NewAsync();

        Assert.Null(await h.Apply(new PartOp("open", Thing: "  the nightly build  ", Watching: "w", Expects: "e", LookAt: Soon)));
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(await h.Db.PartThreads.ToListAsync());
        Assert.Null(row.IssueId);
        Assert.Equal("the nightly build", row.Thing);
    }

    // ---- open ----

    [Theory]
    [InlineData("HA-1", "a thing")]
    [InlineData(null, null)]
    [InlineData("  ", "")]
    public async Task AnOpen_NeedsExactlyOneOfATicketAndAThing(string? ticket, string? thing)
    {
        var h = await Harness.NewAsync();

        var refusal = await h.Apply(new PartOp("open", Ticket: ticket, Thing: thing, Watching: "w", Expects: "e", LookAt: Soon));

        Assert.Contains("exactly one", refusal);
        Assert.False(h.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(null, "e")]
    [InlineData("w", null)]
    [InlineData("  ", "e")]
    public async Task AnOpen_NeedsBothTexts(string? watching, string? expects)
    {
        var h = await Harness.NewAsync();

        Assert.Contains("both", await h.Apply(new PartOp("open", Ticket: "HA-1", Watching: watching, Expects: expects, LookAt: Soon)));
    }

    [Fact]
    public async Task AnOpen_OnATicketOffTheBoard_OrNowhere_IsRefused()
    {
        var h = await Harness.NewAsync();

        Assert.Contains("no ticket", await h.Apply(Open("LST-1")));
        Assert.Contains("no ticket", await h.Apply(Open("HA-99")));
        Assert.Contains("not a ticket key", await h.Apply(Open("nonsense")));
        Assert.False(h.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task AnOpen_OnATicketAlreadyOpen_IsRefused_UnlessTheSetClosesItFirst()
    {
        var h = await Harness.NewAsync();
        var thread = await h.OpenAsync(issue: 1);

        Assert.Contains("already", await h.Apply(Open("HA-1")));
        Assert.Null(await h.Apply(new PartOp("close", Id: thread.Id), Open("HA-1")));
    }

    // ---- lookAt ----

    [Fact]
    public async Task ALookAt_IsAfterNow_AndAtMostFourteenDaysOn()
    {
        var h = await Harness.NewAsync();

        Assert.Contains("after now", await h.Apply(Open("HA-1", Now)));
        Assert.Contains("after now", await h.Apply(Open("HA-1", Now.AddSeconds(-1))));
        Assert.Contains("14 days", await h.Apply(Open("HA-1", Now.AddDays(14).AddSeconds(1))));
        Assert.Null(await h.Apply(Open("HA-1", Now.AddSeconds(1))));
        Assert.Null(await h.Apply(Open("HA-2", Now.AddDays(14))));
    }

    [Fact]
    public async Task AnUpdateOfLookAt_FollowsTheSameBounds()
    {
        var h = await Harness.NewAsync();
        var thread = await h.OpenAsync(issue: 1);

        Assert.Contains("after now", await h.Apply(new PartOp("update", Id: thread.Id, LookAt: Now)));
        Assert.Contains("14 days", await h.Apply(new PartOp("update", Id: thread.Id, LookAt: Now.AddDays(15))));
        Assert.Null(await h.Apply(new PartOp("update", Id: thread.Id, LookAt: Now.AddDays(3))));
        await h.Db.SaveChangesAsync();

        Assert.Equal(Now.AddDays(3), (await h.Db.PartThreads.SingleAsync()).LookAt);
    }

    // ---- the cap ----

    [Fact]
    public async Task TheThirtyFirstOpenThread_RefusesTheWholeSet()
    {
        var h = await Harness.NewAsync(issues: 40);
        for (var i = 1; i <= 29; i++) await h.OpenAsync(issue: i);
        var kept = await h.OpenAsync(issue: 30);

        // The update is fine on its own, and must not be applied beside the open that is not.
        var refusal = await h.Apply(new PartOp("update", Id: kept.Id, Watching: "reworded"), Open("HA-31"), Open("HA-32"));

        Assert.Contains("30", refusal);
        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Equal(30, await h.Db.PartThreads.CountAsync());
        Assert.Equal("w", (await h.Db.PartThreads.FirstAsync(t => t.Id == kept.Id)).Watching);
    }

    [Fact]
    public async Task ThirtyOpenThreads_AreLetThrough_AndClosesInTheSameSetFreeRoom()
    {
        var h = await Harness.NewAsync(issues: 40);
        var first = await h.OpenAsync(issue: 1);
        for (var i = 2; i <= 30; i++) await h.OpenAsync(issue: i);

        Assert.NotNull(await h.Apply(Open("HA-31")));
        Assert.Null(await h.Apply(new PartOp("close", Id: first.Id), Open("HA-31")));
        await h.Db.SaveChangesAsync();

        Assert.Equal(30, await h.Db.PartThreads.CountAsync(t => t.ClosedAt == null));
        Assert.Equal(Now, (await h.Db.PartThreads.FirstAsync(t => t.Id == first.Id)).ClosedAt);
    }

    [Fact]
    public async Task ClosedAndDeletedThreads_DoNotCountTowardTheCap()
    {
        var h = await Harness.NewAsync(issues: 40);
        for (var i = 1; i <= 30; i++) await h.OpenAsync(issue: i, closed: i <= 5, deleted: i is > 5 and <= 10);

        Assert.Null(await h.Apply(Open("HA-31"), Open("HA-32"), Open("HA-33"), Open("HA-34"), Open("HA-35")));
    }

    // ---- a person's correction ----

    [Fact]
    public async Task ACorrectedThread_KeepsItsWords_ButMayBeClosedOrLookedAtLater()
    {
        var h = await Harness.NewAsync();
        var thread = await h.OpenAsync(issue: 1, correctedBy: "Sam");

        Assert.Contains("corrected", await h.Apply(new PartOp("update", Id: thread.Id, Watching: "something else")));
        Assert.Contains("corrected", await h.Apply(new PartOp("update", Id: thread.Id, Expects: "something else")));
        Assert.False(h.Db.ChangeTracker.HasChanges());

        // The same words are not rewording, and a new time is allowed.
        Assert.Null(await h.Apply(new PartOp("update", Id: thread.Id, Watching: "w", Expects: " e ", LookAt: Now.AddDays(2))));
        await h.Db.SaveChangesAsync();
        var row = await h.Db.PartThreads.SingleAsync();
        Assert.Equal("w", row.Watching);
        Assert.Equal("e", row.Expects);
        Assert.Equal(Now.AddDays(2), row.LookAt);

        Assert.Null(await h.Apply(new PartOp("close", Id: thread.Id)));
        await h.Db.SaveChangesAsync();
        Assert.Equal(Now, (await h.Db.PartThreads.SingleAsync()).ClosedAt);
    }

    [Fact]
    public async Task AThreadNobodyCorrected_MayBeReworded()
    {
        var h = await Harness.NewAsync();
        var thread = await h.OpenAsync(issue: 1);

        Assert.Null(await h.Apply(new PartOp("update", Id: thread.Id, Watching: "new words", Expects: "new hope")));
        await h.Db.SaveChangesAsync();

        var row = await h.Db.PartThreads.SingleAsync();
        Assert.Equal("new words", row.Watching);
        Assert.Equal("new hope", row.Expects);
        Assert.Null(row.CorrectedBy);
    }

    // ---- gone threads ----

    [Fact]
    public async Task AnUpdateOrCloseOfADeletedOrClosedThread_IsDroppedWithoutRefusing()
    {
        var h = await Harness.NewAsync(issues: 5);
        var deleted = await h.OpenAsync(issue: 1, deleted: true);
        var closed = await h.OpenAsync(issue: 2, closed: true);
        var live = await h.OpenAsync(issue: 3);

        var refusal = await h.Apply(
            new PartOp("update", Id: deleted.Id, Watching: "x"), new PartOp("close", Id: deleted.Id),
            new PartOp("update", Id: closed.Id, Watching: "y"), new PartOp("close", Id: closed.Id),
            new PartOp("update", Id: live.Id, Watching: "z"));
        await h.Db.SaveChangesAsync();

        Assert.Null(refusal);
        var rows = await h.Db.PartThreads.ToDictionaryAsync(t => t.Id);
        Assert.Equal("w", rows[deleted.Id].Watching);
        Assert.Null(rows[deleted.Id].ClosedAt);
        Assert.Equal("w", rows[closed.Id].Watching);
        Assert.Equal(h.ClosedAt, rows[closed.Id].ClosedAt);
        Assert.Equal("z", rows[live.Id].Watching);
    }

    [Fact]
    public async Task AnIdThatNeverExisted_IsRefused()
    {
        var h = await Harness.NewAsync();

        Assert.Contains("no thread 999", await h.Apply(new PartOp("close", Id: 999)));
        Assert.Contains("no thread 999", await h.Apply(new PartOp("update", Id: 999, Watching: "x")));
        Assert.Contains("no thread", await h.Apply(new PartOp("close")));
    }

    [Fact]
    public async Task AnUnknownOperation_IsRefused()
    {
        var h = await Harness.NewAsync();

        Assert.Contains("not an operation", await h.Apply(new PartOp("delete", Id: 1)));
    }

    // ---- after a delete ----

    [Fact]
    public async Task AfterADelete_ATicketIsNotOpenedAgainUntilItChangesStatus()
    {
        var h = await Harness.NewAsync();
        var deletedAt = Now.AddHours(-1);
        await h.OpenAsync(issue: 1, deleted: true, deletedAt: deletedAt);

        Assert.Contains("changes status", await h.Apply(Open("HA-1")));

        // A status change from before the delete does not lift it ...
        await h.StatusChangedAsync(1, deletedAt.AddMinutes(-5));
        Assert.Contains("changes status", await h.Apply(Open("HA-1")));
        // ... and one at the same moment does not either: it has to be later.
        await h.StatusChangedAsync(1, deletedAt);
        Assert.Contains("changes status", await h.Apply(Open("HA-1")));

        // Another ticket's change does not lift it.
        await h.StatusChangedAsync(2, deletedAt.AddMinutes(5));
        Assert.Contains("changes status", await h.Apply(Open("HA-1")));

        // A later event of another kind does not lift it.
        await h.EventAsync(1, "commented", deletedAt.AddMinutes(5));
        Assert.Contains("changes status", await h.Apply(Open("HA-1")));

        await h.StatusChangedAsync(1, deletedAt.AddMinutes(5));
        Assert.Null(await h.Apply(Open("HA-1")));
    }

    [Fact]
    public async Task AfterADelete_AThingIsNotOpenedAgainForFourteenDays_CaseIgnored()
    {
        var h = await Harness.NewAsync();
        await h.OpenAsync(thing: "The Nightly Build", deleted: true, deletedAt: Now.AddDays(-13).AddHours(-23));

        Assert.Contains("not opened again", await h.Apply(Thing("  the nightly BUILD ")));
        Assert.Null(await h.Apply(Thing("another thing")));
    }

    [Fact]
    public async Task AThingDeletedFourteenDaysAgo_MayBeOpenedAgain()
    {
        var h = await Harness.NewAsync();
        await h.OpenAsync(thing: "The Nightly Build", deleted: true, deletedAt: Now.AddDays(-14));

        Assert.Null(await h.Apply(Thing("the nightly build")));
    }

    // ---- nothing is saved here ----

    [Fact]
    public async Task APassThatIsLetThrough_SavesNothingItself()
    {
        var h = await Harness.NewAsync();

        Assert.Null(await h.Apply(Open("HA-1")));

        Assert.Empty(await new HatchContext(h.Options).PartThreads.ToListAsync());
        Assert.True(h.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task ASetThatRefusesInTheMiddle_StagesTheEarlierOperationsOfItNotAtAll()
    {
        var h = await Harness.NewAsync();
        var thread = await h.OpenAsync(issue: 1);

        var refusal = await h.Apply(new PartOp("close", Id: thread.Id), Open("HA-2"), Open("HA-99"));

        Assert.NotNull(refusal);
        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Null((await h.Db.PartThreads.SingleAsync()).ClosedAt);
    }

    private static PartOp Open(string ticket, DateTimeOffset? lookAt = null) =>
        new("open", Ticket: ticket, Watching: "w", Expects: "e", LookAt: lookAt ?? Soon);

    private static PartOp Thing(string thing) => new("open", Thing: thing, Watching: "w", Expects: "e", LookAt: Soon);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required EfHatchPart Part { get; init; }
        public DateTimeOffset ClosedAt { get; } = Now.AddHours(-3);

        private readonly Dictionary<int, EfHatchIssue> issues = [];

        public EfHatchIssue Issue(int number) => issues[number];

        public static async Task<Harness> NewAsync(int issues = 5)
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            var db = new HatchContext(options);

            var board = new EfHatchProject { Key = "HA", Name = "Hatch", CreatedAt = Now };
            var list = new EfHatchProject { Key = "LST", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now };
            var status = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            var part = new EfHatchPart { Name = EfHatchPart.Board };
            db.AddRange(board, list, status, part);
            await db.SaveChangesAsync();

            var harness = new Harness { Options = options, Db = db, Part = part };
            for (var n = 1; n <= issues; n++) harness.issues[n] = await harness.FileAsync(board, status, n);

            var todo = await harness.FileAsync(list, status, 1);
            Assert.NotEqual(0, todo.Id);
            return harness;
        }

        private async Task<EfHatchIssue> FileAsync(EfHatchProject project, EfHatchStatus status, int number)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = number, Type = "task", Title = $"issue {number}", Description = "",
                StatusId = status.Id, Rank = 1024, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public Task<string?> Apply(params PartOp[] ops) => new PartNotebook(Db).ApplyAsync(Part, ops, Now);

        public async Task<EfHatchPartThread> OpenAsync(
            int? issue = null, string? thing = null, bool closed = false, bool deleted = false,
            DateTimeOffset? deletedAt = null, string? correctedBy = null)
        {
            var row = new EfHatchPartThread
            {
                PartId = Part.Id, IssueId = issue is { } n ? issues[n].Id : null, Thing = thing,
                Watching = "w", Expects = "e", LookAt = Soon, CreatedAt = Now.AddDays(-2), UpdatedAt = Now.AddDays(-2),
                ClosedAt = closed ? ClosedAt : null,
                DeletedAt = deleted ? deletedAt ?? Now.AddDays(-1) : null, DeletedBy = deleted ? "Sam" : null,
                CorrectedBy = correctedBy, CorrectedAt = correctedBy is null ? null : Now.AddDays(-1),
            };
            Db.PartThreads.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public Task StatusChangedAsync(int number, DateTimeOffset at) => EventAsync(number, EfHatchIssueEvent.StatusChanged, at);

        public async Task EventAsync(int number, string kind, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issues[number].Id, Actor = "operator", Kind = kind, At = at });
            await Db.SaveChangesAsync();
        }
    }
}
