using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Where the rest of a split is (HA-4145), read off the <c>split_off</c> events the split wrote. It is history, so
/// it holds for a ticket that is no longer parked, and only the single issue read asks for it.
/// </summary>
public class SplitLineageReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SplitAt = new(2026, 12, 30, 9, 15, 0, TimeSpan.Zero);

    private sealed class World
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Done { get; init; }

        public async Task<EfHatchIssue> IssueAsync(string type, int? projectId = null, int? statusId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = project.NextIssueNumber++, Type = type, Title = $"a {type}",
                StatusId = statusId ?? Todo, Rank = 100, CreatedBy = "hatch", CreatedAt = Now.AddDays(-20), UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public string KeyOf(EfHatchIssue issue, string project = "AER") => IssueKey.Format(project, issue.Number);

        public async Task SplitAsync(EfHatchIssue on, string role, string from, string to, DateTimeOffset? at = null)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = on.Id, Actor = "ann", Kind = EfHatchIssueEvent.SplitOff, At = at ?? SplitAt,
                Payload = System.Text.Json.JsonSerializer.Serialize(new { role, from, to }),
            });
            await Db.SaveChangesAsync();
        }

        public async Task<IssueDto> ReadAsync(EfHatchIssue issue, HatchContext? db = null) =>
            await IssueProjection.ToDtoAsync(db ?? Db, new StubActorDirectory(), issue, TestClaims.With(), Now, default);

        public async Task<IssueDto> ListReadAsync(EfHatchIssue issue) =>
            (await IssueProjection.ToDtosAsync(Db, new StubActorDirectory(), [issue], TestClaims.With(), Now, default))[issue.Id];
    }

    private static async Task<World> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 5 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        db.AddRange(project, todo, done);
        await db.SaveChangesAsync();
        return new World { Options = options, Db = db, ProjectId = project.Id, Todo = todo.Id, Done = done.Id };
    }

    [Fact]
    public async Task ASplitTicket_SaysWhereTheRestWaits_AndTheNewEpicSaysWhatItWasSplitFrom()
    {
        var w = await NewAsync();
        var original = await w.IssueAsync("story");
        var epic = await w.IssueAsync("epic");
        await w.SplitAsync(original, "original", w.KeyOf(original), w.KeyOf(epic));
        await w.SplitAsync(epic, "new", w.KeyOf(original), w.KeyOf(epic));

        var stayed = Assert.Single((await w.ReadAsync(original)).SplitLineage);
        var rest = Assert.Single((await w.ReadAsync(epic)).SplitLineage);

        Assert.Equal(new SplitLineageDto(SplitLineageKinds.To, SplitAt, w.KeyOf(epic)), stayed);
        Assert.Equal(new SplitLineageDto(SplitLineageKinds.From, SplitAt, w.KeyOf(original)), rest);
    }

    [Fact]
    public async Task ACutToDo_ReadsThroughItsCutAndItsSecond()
    {
        var w = await NewAsync();
        var cut = await w.IssueAsync("task");
        var second = await w.IssueAsync("task");
        await w.SplitAsync(cut, "cut", w.KeyOf(cut), w.KeyOf(second));
        await w.SplitAsync(second, "second", w.KeyOf(cut), w.KeyOf(second));

        Assert.Equal(w.KeyOf(second), Assert.Single((await w.ReadAsync(cut)).SplitLineage).OtherKey);
        Assert.Equal(SplitLineageKinds.From, Assert.Single((await w.ReadAsync(second)).SplitLineage).Kind);
    }

    [Fact]
    public async Task ATicketAWholeParkOrAMoveTouched_HasNoSplitLine()
    {
        var w = await NewAsync();
        var parked = await w.IssueAsync("story");
        var moved = await w.IssueAsync("task");
        await w.SplitAsync(parked, "original", w.KeyOf(parked), w.KeyOf(parked));
        await w.SplitAsync(moved, "moved", w.KeyOf(moved), "AER-99");

        Assert.Empty((await w.ReadAsync(parked)).SplitLineage);
        Assert.Empty((await w.ReadAsync(moved)).SplitLineage);
    }

    [Fact]
    public async Task ASecondSplitOfTheSameTicket_AddsASecondLine_OldestFirst()
    {
        var w = await NewAsync();
        var original = await w.IssueAsync("story");
        var first = await w.IssueAsync("epic");
        var second = await w.IssueAsync("epic");
        await w.SplitAsync(original, "original", w.KeyOf(original), w.KeyOf(second), SplitAt);
        await w.SplitAsync(original, "original", w.KeyOf(original), w.KeyOf(first), SplitAt.AddDays(-10));

        var lines = (await w.ReadAsync(original)).SplitLineage;

        Assert.Equal([w.KeyOf(first), w.KeyOf(second)], lines.Select(l => l.OtherKey));
        Assert.Equal([SplitAt.AddDays(-10), SplitAt], lines.Select(l => l.At));
    }

    [Fact]
    public async Task ASplitTicket_KeepsItsLine_AfterItCloses_AndNeedsNoPause()
    {
        var w = await NewAsync();
        var original = await w.IssueAsync("story", statusId: w.Done);
        await w.SplitAsync(original, "original", w.KeyOf(original), "AER-40");

        var read = await w.ReadAsync(original);

        Assert.Null(read.Parked);
        Assert.Single(read.SplitLineage);
    }

    [Fact]
    public async Task AReaderWhoMayNotSeeTheOtherHalf_IsToldThereIsOne_AndNoKey()
    {
        var w = await NewAsync();
        var hiddenProject = new EfHatchProject { Key = "HID", Name = "Hidden", CreatedAt = Now };
        w.Db.Add(hiddenProject);
        await w.Db.SaveChangesAsync();
        var original = await w.IssueAsync("story");
        var epic = await w.IssueAsync("epic", projectId: hiddenProject.Id);
        await w.SplitAsync(original, "original", w.KeyOf(original), w.KeyOf(epic, "HID"));

        await using var scoped = ScopeSeed.Request(w.Options, ScopeSeed.Only(w.ProjectId));
        var seen = Assert.Single((await w.ReadAsync(await scoped.Issues.SingleAsync(i => i.Id == original.Id), scoped)).SplitLineage);

        Assert.Equal(new SplitLineageDto(SplitLineageKinds.To, SplitAt, null), seen);
    }

    [Fact]
    public async Task AListRead_CarriesNoSplitLine_EvenWhereTheTicketWasSplit()
    {
        var w = await NewAsync();
        var original = await w.IssueAsync("story");
        await w.SplitAsync(original, "original", w.KeyOf(original), "AER-40");

        Assert.Empty((await w.ListReadAsync(original)).SplitLineage);
        Assert.Single((await w.ReadAsync(original)).SplitLineage);
    }
}
