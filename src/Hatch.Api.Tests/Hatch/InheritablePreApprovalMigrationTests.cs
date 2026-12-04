using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The backfill <see cref="InheritablePreApproval"/> runs, against real rows -
/// the same pattern <see cref="InheritablePriorityMigrationTests"/> uses: the
/// exact SQL text the migration's <c>Up()</c> carries, run against a database
/// already on the current (nullable) schema, so an edit to a statement breaks
/// this test rather than a copy of it.
///
/// The tree built here has a None that means inherit under both an Express and
/// a Pre-approved parent - the whole of what the statement changes - and the
/// point is that <see cref="PriorityTree.EffectivePreApproval"/> reads the same
/// level off every issue before the statement runs (reading the old stored 0 as
/// pass-through by hand, since that reading is no longer in the product) as it
/// does after (reading the real null it leaves behind). The trail is rewritten
/// beside it, because the board health report rebuilds history from the events.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class InheritablePreApprovalMigrationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task The_backfill_leaves_every_issues_effective_pre_approval_unchanged_and_rewrites_the_trail()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "IP", Name = "Inherit Pre-approval", CreatedAt = T0 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        EfHatchIssue File(int number, long? parentId, int preApproval) => new()
        {
            ProjectId = project.Id,
            ParentId = parentId,
            Number = number,
            Type = "task",
            Title = $"Issue {number}",
            StatusId = todo.Id,
            Rank = number * 1024,
            PreApproval = preApproval,
            CreatedBy = "operator",
            CreatedAt = T0,
            UpdatedAt = T0,
        };

        // A real tree: an Express epic and a Pre-approved epic, a story under
        // each that means inherit, tasks under the stories (one that means
        // inherit and one at a level of its own), and an orphan that means
        // inherit with nothing above it.
        var express = File(1, null, PreApprovalLevels.Express);
        var approved = File(2, null, PreApprovalLevels.PreApproved);
        db.Issues.AddRange(express, approved);
        await db.SaveChangesAsync();

        var storyA = File(3, express.Id, PreApprovalLevels.None);
        var storyB = File(4, approved.Id, PreApprovalLevels.None);
        db.Issues.AddRange(storyA, storyB);
        await db.SaveChangesAsync();

        var taskA1 = File(5, storyA.Id, PreApprovalLevels.None);
        var taskA2 = File(6, storyA.Id, PreApprovalLevels.PreApproved);
        var taskB1 = File(7, storyB.Id, PreApprovalLevels.None);
        var orphan = File(8, null, PreApprovalLevels.None);
        db.Issues.AddRange(taskA1, taskA2, taskB1, orphan);
        await db.SaveChangesAsync();

        var ids = new[] { express.Id, approved.Id, storyA.Id, storyB.Id, taskA1.Id, taskA2.Id, taskB1.Id, orphan.Id };

        // The trail as it stood: every old "none" meant inherit. A different
        // kind of event carrying the same word is not the migration's to touch.
        db.IssueEvents.AddRange(
            Event(storyA.Id, EfHatchIssueEvent.PreApprovalChanged, "none", "express"),
            Event(storyA.Id, EfHatchIssueEvent.PreApprovalChanged, "express", "none"),
            Event(storyB.Id, EfHatchIssueEvent.PreApprovalChanged, "none", "preapproved"),
            Event(storyB.Id, EfHatchIssueEvent.StatusChanged, "none", "none"));
        await db.SaveChangesAsync();

        // Before: the old reading, by hand - a stored 0 passes through, the
        // way the walk treated every None before this ticket.
        db.ChangeTracker.Clear();
        var before = await ReadAsync(db, ids);
        var oldEffective = ids.ToDictionary(id => id, id => OldEffective(before, id));

        foreach (var sql in BackfillSql)
            await db.Database.ExecuteSqlRawAsync(sql);

        // After: the real column, read through the production walk.
        db.ChangeTracker.Clear();
        var after = await ReadAsync(db, ids);
        var tree = new PriorityTree(after.ToDictionary(
            r => r.Key, r => (r.Value.ParentId, r.Key.ToString(), (int?)null, r.Value.PreApproval)));

        foreach (var id in ids)
            Assert.Equal(oldEffective[id], tree.EffectivePreApproval(id).Level);

        // Spot the readings that matter, so a pair of mistakes cannot cancel.
        Assert.Equal(PreApprovalLevels.Express, tree.EffectivePreApproval(taskA1.Id).Level);
        Assert.Equal(PreApprovalLevels.PreApproved, tree.EffectivePreApproval(taskA2.Id).Level);
        Assert.Equal(PreApprovalLevels.PreApproved, tree.EffectivePreApproval(taskB1.Id).Level);
        Assert.Equal(PreApprovalLevels.None, tree.EffectivePreApproval(orphan.Id).Level);

        // And the point of the migration: a stored 0 is gone, a real level is not.
        foreach (var id in new[] { storyA.Id, storyB.Id, taskA1.Id, taskB1.Id, orphan.Id })
            Assert.Null(after[id].PreApproval);
        Assert.Equal(PreApprovalLevels.Express, after[express.Id].PreApproval);
        Assert.Equal(PreApprovalLevels.PreApproved, after[approved.Id].PreApproval);
        Assert.Equal(PreApprovalLevels.PreApproved, after[taskA2.Id].PreApproval);

        // The trail now says inherit where it said none, on both sides, and
        // only on the pre-approval events.
        db.ChangeTracker.Clear();
        var events = await db.IssueEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(
            [("inherit", "express"), ("express", "inherit"), ("inherit", "preapproved")],
            events.Where(e => e.Kind == EfHatchIssueEvent.PreApprovalChanged).Select(Sides).ToList());
        Assert.Equal(("none", "none"), Sides(Assert.Single(events, e => e.Kind == EfHatchIssueEvent.StatusChanged)));
    }

    private static EfHatchIssueEvent Event(long issueId, string kind, string from, string to) => new()
    {
        IssueId = issueId,
        Actor = "operator",
        Kind = kind,
        Payload = $"{{\"from\":\"{from}\",\"to\":\"{to}\"}}",
        At = T0,
    };

    private static (string From, string To) Sides(EfHatchIssueEvent e)
    {
        using var payload = JsonDocument.Parse(e.Payload!);
        return (payload.RootElement.GetProperty("from").GetString()!, payload.RootElement.GetProperty("to").GetString()!);
    }

    private static async Task<Dictionary<long, (long? ParentId, int? PreApproval)>> ReadAsync(HatchContext db, IEnumerable<long> ids) =>
        await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => (i.ParentId, i.PreApproval));

    /// <summary>The walk as it read before this ticket: a stored 0, own or inherited, passes through to the next ancestor.</summary>
    private static int OldEffective(Dictionary<long, (long? ParentId, int? PreApproval)> rows, long id)
    {
        var seen = new HashSet<long>();
        long? at = id;

        while (at is { } current && seen.Add(current) && rows.TryGetValue(current, out var row))
        {
            if (row.PreApproval is { } level && level != PreApprovalLevels.None) return level;
            at = row.ParentId;
        }

        return PreApprovalLevels.None;
    }

    private static IReadOnlyList<string> BackfillSql => new InheritablePreApprovalProbe().Forward.OfType<SqlOperation>().Select(o => o.Sql).ToList();

    private sealed class InheritablePreApprovalProbe : InheritablePreApproval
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
