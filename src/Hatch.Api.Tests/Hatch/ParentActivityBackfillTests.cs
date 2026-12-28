using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The backfill <see cref="BackfillParentActivity"/> runs, against real rows: the
/// migration's own SQL, since <see cref="HatchDatabase"/> never runs an <c>Up()</c>.
/// </summary>
public class ParentActivityBackfillTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_migration_carries_one_backfill_statement_over_the_issues_table()
    {
        Assert.Contains("hatch.\"Issues\"", BackfillSql);
    }

    [SkippableFact]
    public async Task On_a_real_database_every_issue_above_another_takes_its_latest_time_and_no_other_moves()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "BF", Name = "Backfill", CreatedAt = T0 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        EfHatchIssue File(int number, int days, EfHatchIssue? parent = null) => new()
        {
            ProjectId = project.Id,
            Number = number,
            Type = "task",
            Title = $"Issue {number}",
            StatusId = todo.Id,
            Rank = number * 1024,
            CreatedBy = "operator",
            CreatedAt = T0,
            UpdatedAt = T0.AddDays(days),
            ActivityAt = T0.AddDays(days),
            Parent = parent,
        };

        var epic = File(1, 1);
        var story = File(2, 2, epic);
        // Past the first ten thousand ids, so the walk has to come round again to reach it.
        var task = File(3, 9, story);
        task.Id = 25_000;
        var lone = File(4, 4);
        var ahead = File(5, 20);
        var older = File(6, 6, ahead);
        // A cycle, which the walk has to end on.
        var one = File(7, 7);
        var two = File(8, 8, one);
        db.Issues.AddRange(epic, story, task, lone, ahead, older, one, two);
        await db.SaveChangesAsync();

        // Saving lifts parents, so put every time back to what a build before this one would have left.
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE hatch."Issues" SET "ActivityAt" = "UpdatedAt";
            UPDATE hatch."Issues" SET "ParentId" = (SELECT "Id" FROM hatch."Issues" WHERE "Number" = 8) WHERE "Number" = 7;
            """);

        await db.Database.ExecuteSqlRawAsync(BackfillSql);

        db.ChangeTracker.Clear();
        var byNumber = await db.Issues.AsNoTracking().ToDictionaryAsync(i => i.Number, i => i.ActivityAt);

        Assert.Equal(T0.AddDays(9), byNumber[1]);
        Assert.Equal(T0.AddDays(9), byNumber[2]);
        Assert.Equal(T0.AddDays(9), byNumber[3]);
        Assert.Equal(T0.AddDays(4), byNumber[4]);
        Assert.Equal(T0.AddDays(20), byNumber[5]);
        Assert.Equal(T0.AddDays(6), byNumber[6]);
        Assert.Equal(T0.AddDays(8), byNumber[7]);
        Assert.Equal(T0.AddDays(8), byNumber[8]);
    }

    private static string BackfillSql => new BackfillParentActivityProbe().Forward.OfType<SqlOperation>().Single().Sql;

    private sealed class BackfillParentActivityProbe : BackfillParentActivity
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
