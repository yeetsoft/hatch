using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Xunit;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="StuckList"/> - the one read of stuck tickets that the goose and a
/// room's flow report both call. The goose's own sentences stay pinned by
/// <see cref="GooseStuckCheckTests"/>; here is the read itself.
/// </summary>
public class StuckListTests
{
    [Fact]
    public async Task AMarkedTicketWithNoSighting_BeganAtTheReadsOwnInstant()
    {
        var h = new GooseStuckCheckTests.Harness();
        var (issue, _) = await h.SeedStuckQuestionAsync();

        var read = await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.NotNull(read);
        var row = Assert.Single(read.Rows);
        Assert.Equal(h.KeyOf(issue), row.Key);
        Assert.Equal(issue.Id, row.IssueId);
        Assert.Equal(h.ProjectId, row.ProjectId);
        Assert.Equal(read.Now, row.Began);
        Assert.Equal(h.Time.GetUtcNow(), read.Now);
        Assert.False(string.IsNullOrWhiteSpace(row.Reason));
        Assert.Empty(read.Sightings);
    }

    [Fact]
    public async Task ASightedTicket_ReadsTheSightingsBeganAt()
    {
        var h = new GooseStuckCheckTests.Harness();
        var (issue, _) = await h.SeedStuckQuestionAsync();
        var key = h.KeyOf(issue);
        var earlier = h.Time.GetUtcNow().AddHours(-3);
        h.Db.GooseSightings.Add(new EfHatchGooseSighting
        {
            Check = "stuck", Subject = key, Token = "stuck", ProjectId = h.ProjectId, BeganAt = earlier,
        });
        await h.Db.SaveChangesAsync();

        var read = await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal(earlier, Assert.Single(read.Rows).Began);
        Assert.Single(read.Sightings);
    }

    [Fact]
    public async Task APausedProjectsTicket_IsLeftOut()
    {
        var h = new GooseStuckCheckTests.Harness();
        await h.SeedStuckQuestionAsync();
        await h.PauseProjectAsync();

        var read = await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.NotNull(read);
        Assert.Empty(read.Rows);
    }

    [Fact]
    public async Task AFirstColumnTicket_IsLeftOut()
    {
        var h = new GooseStuckCheckTests.Harness();
        var draft = await h.SeedAsync("task", h.Todo);
        await h.AskAsync(draft);
        var (inProgress, _) = await h.SeedStuckQuestionAsync();

        var read = await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.NotNull(read);
        var row = Assert.Single(read.Rows);
        Assert.Equal(h.KeyOf(inProgress), row.Key);
    }

    [Fact]
    public async Task TwoReadsOfOneBoard_GiveEqualRows()
    {
        var h = new GooseStuckCheckTests.Harness();
        await h.SeedStuckQuestionAsync();
        await h.SeedStuckQuestionAsync();

        var first = await h.NewStuckList().ReadAsync(CancellationToken.None);
        var second = await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(2, first.Rows.Count);
        Assert.Equal(first.Rows, second.Rows);
    }

    [Fact]
    public async Task AReadSavesNothingAndAddsNoRow()
    {
        var h = new GooseStuckCheckTests.Harness();
        await h.SeedStuckQuestionAsync();

        await h.NewStuckList().ReadAsync(CancellationToken.None);

        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Empty(h.Db.GooseSightings);
    }
}
