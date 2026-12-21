using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/plan/{key}</c> reads one issue's subtree and its family
/// (HA-3798), but it must answer exactly what the whole-tracker fold and the
/// whole board's priority tree answer for that issue: the totals, the
/// children, the waiting counts and the beyond-scope flags, for every issue on
/// the seed, for a reader who sees everything and for one whose scope is
/// narrowed to one project.
///
/// <para>The seed is extended with a story in one project whose parent is an
/// epic in the other, whose own child is a task in the other too, and which has
/// questions waiting on it - the rows a subtree read and a family read can get
/// wrong, since a hidden parent still carries a level down and a hidden
/// grandchild must still read as beyond scope.</para>
/// </summary>
public class IssuePlanEquivalenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheSubtreeRead_AgreesWithTheWholeTreeRead_ForEveryIssue()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the seed needs a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, board) = await ReadCostSeed.SeedAsync(ReadCostSeed.Small, Now, extend: ExtendAsync);

        var actors = new StubActorDirectory();
        var failures = new List<string>();
        var compared = 0;

        async Task CompareAsync(HatchContext db, string label)
        {
            var controller = new PlanController(db, actors, TestClaims.With(), new FakeTimeProvider(Now));
            var issues = await db.Issues.AsNoTracking().Include(i => i.Project).OrderBy(i => i.Id).ToListAsync();

            // The way the route read it before: the whole fold and the whole tree.
            var whole = await Rollup.LoadAsync(db, default);
            var priorities = await PriorityTree.ForReaderAsync(db, actors, default);

            foreach (var issue in issues)
            {
                var key = IssueKey.Format(issue.Project!.Key, issue.Number);

                var now = (await controller.GetIssuePlan(key, default)).Value;
                var before = await controller.ShapeAsync(issue.Id, key, whole, priorities, default);

                compared++;
                if (now is null) { failures.Add($"{label} {key}: the read was refused"); continue; }

                var nowJson = JsonSerializer.Serialize(now);
                var beforeJson = JsonSerializer.Serialize(before);
                if (nowJson != beforeJson)
                    failures.Add($"{label} {key}: the subtree answer differs from the whole-tree one" +
                        Environment.NewLine + "now:    " + nowJson + Environment.NewLine + "before: " + beforeJson);
            }
        }

        await using var unbounded = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        await CompareAsync(unbounded, "unscoped");

        // A reader scoped to the first project alone, which holds the story whose
        // parent and whose own child both sit in the second.
        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int> { board.ProjectA }),
        };
        await using var scoped = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options, scope);
        await CompareAsync(scoped, "scoped");

        Assert.True(compared > ReadCostSeed.Issues, "the comparison should have covered every issue at both scopes");

        if (failures.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine + Environment.NewLine, failures));
    }

    /// <summary>
    /// One story under the first project, whose own parent is an epic in the
    /// second (carrying a priority the story inherits) and whose own child is a
    /// task in the second too, with a question waiting on the story and on the
    /// child - crossing the line both upward and downward from the same row.
    /// </summary>
    private static async Task ExtendAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues)
    {
        var numberA = issues.Where(i => i.ProjectId == board.ProjectA).Max(i => i.Number);
        var numberB = issues.Where(i => i.ProjectId == board.ProjectB).Max(i => i.Number);

        var crossEpic = new EfHatchIssue
        {
            ProjectId = board.ProjectB, Number = ++numberB, Type = "epic", Title = "cross epic", StatusId = board.Doing,
            Priority = PriorityLevels.Expedited,
            Rank = 1024L * (issues.Count + 1), CreatedBy = ReadCostSeed.Actor, CreatedAt = Now.AddDays(-10), UpdatedAt = Now,
        };
        db.Issues.Add(crossEpic);
        await db.SaveChangesAsync();

        var crossStory = new EfHatchIssue
        {
            ProjectId = board.ProjectA, Number = ++numberA, Type = "story", Title = "cross story", StatusId = board.Doing,
            ParentId = crossEpic.Id, Rank = 1024L * (issues.Count + 2), CreatedBy = ReadCostSeed.Actor,
            CreatedAt = Now.AddDays(-9), UpdatedAt = Now,
        };
        db.Issues.Add(crossStory);
        await db.SaveChangesAsync();

        var crossChild = new EfHatchIssue
        {
            ProjectId = board.ProjectB, Number = ++numberB, Type = "task", Title = "cross child", StatusId = board.Doing,
            ParentId = crossStory.Id, Rank = 1024L * (issues.Count + 3), CreatedBy = ReadCostSeed.Actor,
            CreatedAt = Now.AddDays(-8), UpdatedAt = Now,
        };
        db.Issues.Add(crossChild);
        await db.SaveChangesAsync();

        // Open questions, which the seed's own - every one answered - never leave waiting.
        foreach (var onIssue in new[] { crossStory, crossChild, issues.First(i => i.Type == "story"), issues.First(i => i.Type == "task") })
            db.Comments.Add(new EfHatchComment
            {
                IssueId = onIssue.Id, Author = ReadCostSeed.Actor, Body = "which way?", Kind = EfHatchComment.Question,
                CreatedAt = Now.AddDays(-1),
            });
        await db.SaveChangesAsync();
    }
}
