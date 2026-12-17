using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>contribution</c> field of HQL against the Postgres that ships, since what the issue's one
/// optional contribution row becomes in SQL is the point.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.</para>
/// </summary>
public class SearchHqlContributionDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheContributionField_AsksWhetherTheIssueCameFromOutside()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;
        await using var seed = new HatchContext(options);

        var board = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var open = new EfHatchStatus { Name = "open", SortOrder = 10 };
        seed.AddRange(board, open);
        await seed.SaveChangesAsync();

        EfHatchIssue Row(int number, bool closed = false) => new()
        {
            ProjectId = board.Id, Number = number, Type = "task", Title = $"issue {number}", StatusId = open.Id, Rank = number * 1000,
            CreatedBy = "Ada", CreatedAt = Now.AddMinutes(number), UpdatedAt = Now, ClosedAt = closed ? Now : null,
        };

        var one = Row(1);
        var two = Row(2);
        var three = Row(3, closed: true);
        var four = Row(4, closed: true);
        seed.Issues.AddRange(one, two, three, four);
        await seed.SaveChangesAsync();

        // One contribution on an open issue, one on a closed one.
        seed.Contributions.AddRange(
            new EfHatchContribution { IssueId = two.Id, AuthorLogin = "someone", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "test" },
            new EfHatchContribution { IssueId = three.Id, AuthorLogin = "another", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "test" });
        await seed.SaveChangesAsync();

        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, []);
        var search = new SearchController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));

        async Task<string[]> Keys(string q) =>
            (await search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql")).Value!
                .Hits.Select(x => x.Card.Key).Order().ToArray();

        Assert.Equal(["AER-2", "AER-3"], await Keys("contribution is not empty"));
        Assert.Equal(["AER-1", "AER-4"], await Keys("contribution is empty"));
        Assert.Equal(await Keys("contribution is not empty"), await Keys("not (contribution is empty)"));
        Assert.Equal(await Keys("contribution is empty"), await Keys("not (contribution is not empty)"));
        Assert.Equal(["AER-2"], await Keys("contribution is not empty and closed is empty"));
    }
}
