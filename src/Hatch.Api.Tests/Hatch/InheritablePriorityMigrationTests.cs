using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The backfill <see cref="InheritablePriority"/> runs, against real rows -
/// the same pattern <see cref="IssueClosedAtBackfillTests"/> uses: the exact
/// SQL text the migration's <c>Up()</c> carries, run against a database
/// already on the current (nullable) schema, so an edit to the statement
/// breaks this test rather than a copy of it.
///
/// The tree built here has a Normal that means inherit on both sides of the
/// statement - the whole of what it changes - and the point of the test is
/// that <see cref="PriorityTree.Effective"/> reads the same level off every
/// issue before the statement runs (reading the old, pre-backfill 0 as
/// inherit by hand, since that reading is no longer in the product) as it
/// does after (reading the real null the statement leaves behind).
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class InheritablePriorityMigrationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task The_backfill_leaves_every_issues_effective_priority_unchanged()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "IP", Name = "Inherit Priority", CreatedAt = T0 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        EfHatchIssue File(int number, long? parentId, int priority) => new()
        {
            ProjectId = project.Id,
            ParentId = parentId,
            Number = number,
            Type = "task",
            Title = $"Issue {number}",
            StatusId = todo.Id,
            Rank = number * 1024,
            Priority = priority,
            CreatedBy = "operator",
            CreatedAt = T0,
            UpdatedAt = T0,
        };

        // A real tree: an expedited epic, a story under it that means inherit,
        // two tasks under the story (one that means inherit and one at a real
        // level of its own), a second story at Emergency, and an orphan that
        // means inherit with nowhere to inherit from.
        var epic = File(1, null, PriorityLevels.Expedited);
        db.Issues.Add(epic);
        await db.SaveChangesAsync();

        var storyA = File(2, epic.Id, PriorityLevels.Normal);
        var storyB = File(3, epic.Id, PriorityLevels.Emergency);
        db.Issues.AddRange(storyA, storyB);
        await db.SaveChangesAsync();

        var taskA1 = File(4, storyA.Id, PriorityLevels.Normal);
        var taskA2 = File(5, storyA.Id, PriorityLevels.Low);
        var orphan = File(6, null, PriorityLevels.Normal);
        db.Issues.AddRange(taskA1, taskA2, orphan);
        await db.SaveChangesAsync();

        var ids = new[] { epic.Id, storyA.Id, storyB.Id, taskA1.Id, taskA2.Id, orphan.Id };

        // Before: the old reading, by hand - a stored 0 passes through, the
        // way the walk treated every Normal before this ticket.
        db.ChangeTracker.Clear();
        var before = await ReadAsync(db, ids);
        var oldEffective = ids.ToDictionary(id => id, id => OldEffective(before, id));

        await db.Database.ExecuteSqlRawAsync(BackfillSql);

        // After: the real column, read through the production walk.
        db.ChangeTracker.Clear();
        var after = await ReadAsync(db, ids);
        var tree = new PriorityTree(after.ToDictionary(
            r => r.Key, r => (r.Value.ParentId, r.Key.ToString(), r.Value.Priority, PreApprovalLevels.None)));

        foreach (var id in ids)
            Assert.Equal(oldEffective[id], tree.Effective(id).Level);

        // And the point of the migration: a stored 0 is gone, a real level is not.
        Assert.Null(after[storyA.Id].Priority);
        Assert.Null(after[taskA1.Id].Priority);
        Assert.Null(after[orphan.Id].Priority);
        Assert.Equal(PriorityLevels.Expedited, after[epic.Id].Priority);
        Assert.Equal(PriorityLevels.Emergency, after[storyB.Id].Priority);
        Assert.Equal(PriorityLevels.Low, after[taskA2.Id].Priority);
    }

    private static async Task<Dictionary<long, (long? ParentId, int? Priority)>> ReadAsync(HatchContext db, IEnumerable<long> ids) =>
        await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => (i.ParentId, i.Priority));

    /// <summary>The walk as it read before this ticket: a stored 0, own or inherited, passes through to the next ancestor.</summary>
    private static int OldEffective(Dictionary<long, (long? ParentId, int? Priority)> rows, long id)
    {
        var seen = new HashSet<long>();
        long? at = id;

        while (at is { } current && seen.Add(current) && rows.TryGetValue(current, out var row))
        {
            if (row.Priority is { } level && level != PriorityLevels.Normal) return level;
            at = row.ParentId;
        }

        return PriorityLevels.Normal;
    }

    private static string BackfillSql => new InheritablePriorityProbe().Forward.OfType<SqlOperation>().Single().Sql;

    private sealed class InheritablePriorityProbe : InheritablePriority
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
