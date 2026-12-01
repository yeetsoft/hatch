using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The backfill statement <see cref="AddIssueBreakdowns"/> runs, against real
/// rows - the same shape <see cref="IssuePreviousTitlesBackfillTests"/> uses:
/// this lifts the one SQL operation out of the migration and runs that exact
/// text, so an edit to the migration that changes what the statement does
/// breaks this test instead of drifting beside a copy of it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class IssueBreakdownsBackfillTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task AnIssueWithASpecification_GetsOneUnmarkedRowOfItsHeldTexts()
    {
        await using var h = await NewAsync();
        var issue = await h.FileAsync(1, "a person's words", "the breakdown");

        await h.BackfillAsync();

        var row = Assert.Single(await h.RowsAsync());
        Assert.Equal(issue.Id, row.IssueId);
        Assert.Equal("a person's words", row.Description);
        Assert.Equal("the breakdown", row.Specification);
        Assert.False(row.ChangedByPerson);
    }

    [SkippableFact]
    public async Task AnIssueWithNoSpecification_OrOnlyWhitespace_GetsNoRow()
    {
        await using var h = await NewAsync();
        await h.FileAsync(1, "only words", "");
        await h.FileAsync(2, "words and blanks", " \t\r\n ");
        var kept = await h.FileAsync(3, "", "kept");

        await h.BackfillAsync();

        var row = Assert.Single(await h.RowsAsync());
        Assert.Equal(kept.Id, row.IssueId);
    }

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "BD", Name = "Breakdowns", CreatedAt = T0 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        return new Harness { Db = db, ProjectId = project.Id, StatusId = todo.Id };
    }

    private sealed class Harness : IAsyncDisposable
    {
        public required HatchContext Db { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }

        public async Task<EfHatchIssue> FileAsync(int number, string description, string specification)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId,
                Number = number,
                Type = "task",
                Title = $"issue {number}",
                Description = description,
                Specification = specification,
                StatusId = StatusId,
                Rank = number * 1024,
                CreatedBy = "operator",
                CreatedAt = T0,
                UpdatedAt = T0,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task BackfillAsync() => await Db.Database.ExecuteSqlRawAsync(BackfillSql);

        public async Task<List<EfHatchIssueBreakdown>> RowsAsync()
        {
            Db.ChangeTracker.Clear();
            return await Db.IssueBreakdowns.AsNoTracking().ToListAsync();
        }

        public async ValueTask DisposeAsync() => await Db.DisposeAsync();

        private static string BackfillSql =>
            new AddIssueBreakdownsProbe().Forward.OfType<SqlOperation>().Single().Sql;

        private sealed class AddIssueBreakdownsProbe : AddIssueBreakdowns
        {
            public IReadOnlyList<MigrationOperation> Forward
            {
                get
                {
                    var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
                    Up(builder);
                    return builder.Operations;
                }
            }
        }
    }
}
