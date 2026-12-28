using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="IssueProjection.ToDtoAsync"/> reads one issue's family instead of
/// the whole board's priority tree (HA-3797), but it must answer exactly what
/// <see cref="IssueProjection.ToDtosAsync"/> would have answered for that issue
/// alone off the whole tree - every field, for every issue on the seed, for a
/// reader who sees everything and for one whose scope is narrowed to one
/// project.
///
/// <para>The seed is extended with a story in one project whose parent is an
/// epic in the other and whose own child is a task in that other project too -
/// the one row <see cref="PriorityTree.Disclose"/> can get wrong, since a
/// family tree only reads that story's ancestors and its direct children, and
/// a scoped reader must still see both as beyond its scope.</para>
/// </summary>
public class IssueFamilyEquivalenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheFamilyRead_AgreesWithTheWholeTreeRead_ForEveryIssue()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the seed needs a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var (connectionString, board) = await ReadCostSeed.SeedAsync(ReadCostSeed.Small, Now, extend: ExtendAsync);

        await using var whole = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var allIssues = await whole.Issues.AsNoTracking().Include(i => i.Project).ToListAsync();
        var claims = TestClaims.With();
        var actors = new StubActorDirectory();

        var failures = new List<string>();

        async Task CompareAsync(HatchContext db, string label, EfHatchIssue issue)
        {
            var familyAnswer = await IssueProjection.ToDtoAsync(db, actors, issue, claims, Now, default);
            var wholeAnswer = (await IssueProjection.ToDtosAsync(db, actors, [issue], claims, Now, default))[issue.Id];

            var familyJson = JsonSerializer.Serialize(familyAnswer);
            var wholeJson = JsonSerializer.Serialize(wholeAnswer);
            if (familyJson != wholeJson)
                failures.Add($"{label} {issue.Id}: family answer differs from the whole-tree one" +
                    Environment.NewLine + "family: " + familyJson + Environment.NewLine + "whole:  " + wholeJson);
        }

        // An unbounded reader: every issue on the seed, plus the cross-project trio.
        foreach (var issue in allIssues)
            await CompareAsync(whole, "unscoped", issue);

        // A reader scoped to the first project alone: every issue that project holds, including the
        // story whose parent and whose own child both sit in the second - the row Disclose must
        // blank the same way down either path.
        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int> { board.ProjectA }),
        };
        await using var scoped = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options, scope);
        var scopedIssues = await scoped.Issues.AsNoTracking().Include(i => i.Project).ToListAsync();

        foreach (var issue in scopedIssues)
            await CompareAsync(scoped, "scoped", issue);

        if (failures.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine + Environment.NewLine, failures));
    }

    /// <summary>
    /// One story under the first project, whose own parent is an epic in the
    /// second and whose own child is a task in the second too - crossing the
    /// line both upward and downward from the same row.
    /// </summary>
    private static async Task ExtendAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues)
    {
        var numberA = issues.Where(i => i.ProjectId == board.ProjectA).Max(i => i.Number);
        var numberB = issues.Where(i => i.ProjectId == board.ProjectB).Max(i => i.Number);

        var crossEpic = new EfHatchIssue
        {
            ProjectId = board.ProjectB, Number = ++numberB, Type = "epic", Title = "cross epic", StatusId = board.Doing,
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
    }
}
