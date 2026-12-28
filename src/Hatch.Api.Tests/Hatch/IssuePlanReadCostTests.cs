using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/plan/{key}</c> reads one issue's subtree and its family rather
/// than folding the whole tracker (HA-3798). Measured on Postgres, the way
/// <see cref="IssueReadCostTests"/> measures a single-issue read: a fixed number
/// of statements and rows, whatever else the board holds - adding a board's worth
/// of issues outside the subtree leaves what is read unchanged.
///
/// <para>The rows are those Postgres sends back. How many it scans to find them is
/// not pinned: the waiting-question read joins <c>Issues</c> through the query
/// filters in each subquery, and on a board this small the planner scans rather
/// than uses an index, so what it scans moves with the board. The same is said
/// of <c>Comments</c> in <see cref="ReportReadCostTests"/>.</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on
/// every seed, so it must never name a database anybody uses.</para>
/// </summary>
public class IssuePlanReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>What the read costs at the seed's own issue count, pinned so a read that grows with the board fails here.</summary>
    private const int PinnedStatements = 13;

    /// <summary>The rows those statements return: the epic, its stories and tasks, and their children's cards.</summary>
    private const int PinnedRows = 52;

    [SkippableFact]
    public async Task APlanRead_CostsTheSame_WhateverElseIsOnTheBoard()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var small = await MeasureAsync(outside: 0);
        var large = await MeasureAsync(outside: ReadCostSeed.Issues);

        var before = await MeasureAsync(outside: ReadCostSeed.Issues, wholeTree: true);

        Assert.Equal(PinnedStatements, small.Cost.Statements);
        Assert.Equal(PinnedRows, small.Cost.Rows);

        // Nothing outside the subtree is sent, so adding a board's worth of issues
        // there changes neither the statements nor the rows they return.
        Assert.Equal(small.Cost.Statements, large.Cost.Statements);
        Assert.Equal(small.Cost.Rows, large.Cost.Rows);

        // And it is a fraction of what the whole fold and the whole tree sent for the same answer.
        Assert.True(
            large.Cost.Rows * 10 < before.Cost.Rows,
            $"the read returned {large.Cost.Rows} rows against {before.Cost.Rows} for the whole-tracker fold");
    }

    /// <summary>
    /// Seeds the board, then <paramref name="outside"/> more issues under an epic
    /// of their own, and measures <c>GET /api/plan/{key}</c> for the first
    /// epic - the same row, with the same stories and tasks under it, whatever
    /// else the board holds.
    /// </summary>
    private static async Task<ReadCounter.Measured> MeasureAsync(int outside, bool wholeTree = false)
    {
        var (connectionString, _) = await ReadCostSeed.SeedAsync(
            ReadCostSeed.Small, Now, ReadCostSeed.Issues, (db, board, issues) => ExtendAsync(db, board, issues, outside));

        await using var setup = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var epic = await setup.Issues.AsNoTracking().Include(i => i.Project)
            .Where(i => i.Type == "epic")
            .OrderBy(i => i.Id)
            .FirstAsync();
        var key = IssueKey.Format(epic.Project!.Key, epic.Number);

        var time = new FakeTimeProvider(Now);

        return await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var controller = new PlanController(db, new StubActorDirectory(), TestClaims.With(), time);

            if (wholeTree)
            {
                // The way the route read it before HA-3798.
                var whole = await Rollup.LoadAsync(db, default);
                var priorities = await PriorityTree.ForReaderAsync(db, new StubActorDirectory(), default);
                await controller.ShapeAsync(epic.Id, key, whole, priorities, default);
                return;
            }

            var result = await controller.GetIssuePlan(key, default);
            Assert.True(result.Value is not null, "the read was refused - a refusal costs nothing and would be written down as a cheap read");
        });
    }

    /// <summary>An epic, a story under it and <paramref name="count"/> tasks under that, each with a question waiting - none of it under the epic measured.</summary>
    private static async Task ExtendAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues, int count)
    {
        if (count == 0) return;

        var number = issues.Where(i => i.ProjectId == board.ProjectA).Max(i => i.Number);
        var rank = 1024L * (issues.Count + 1);

        EfHatchIssue Add(string type, EfHatchIssue? parent) => new()
        {
            ProjectId = board.ProjectA, Number = ++number, Type = type, Title = $"outside {type}", StatusId = board.Doing,
            ParentId = parent?.Id, Rank = rank++, CreatedBy = ReadCostSeed.Actor, CreatedAt = Now.AddDays(-10), UpdatedAt = Now,
        };

        var epic = Add("epic", null);
        db.Issues.Add(epic);
        await db.SaveChangesAsync();

        var story = Add("story", epic);
        db.Issues.Add(story);
        await db.SaveChangesAsync();

        var tasks = Enumerable.Range(0, count).Select(_ => Add("task", story)).ToList();
        db.Issues.AddRange(tasks);
        await db.SaveChangesAsync();

        db.Comments.AddRange(tasks.Select(t => new EfHatchComment
        {
            IssueId = t.Id, Author = ReadCostSeed.Actor, Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = Now.AddDays(-1),
        }));
        await db.SaveChangesAsync();
    }
}
