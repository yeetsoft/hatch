using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The people fields of HQL against the Postgres that ships, since what the lowercase comparison of
/// <c>creator</c> and the per-key list conditions of <c>assignee</c> become is the point.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it. The same cases as
/// <c>SearchHqlTests</c> runs in memory, on a few rows.</para>
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class SearchHqlPeopleDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task ThePeopleFields_ReadAsTheyDoInMemoryToo()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;
        await using var seed = new HatchContext(options);

        var board = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now, NextIssueNumber = 2 };
        var open = new EfHatchStatus { Name = "open", SortOrder = 10 };
        seed.AddRange(board, list, open);
        await seed.SaveChangesAsync();

        var actors = new StubActorDirectory();
        var ada = actors.AddPerson("Ada");
        actors.AddPerson("Bram");
        var cron = new Actor(ActorKind.Key, Guid.NewGuid(), "Cron", ada.Id);
        actors.Live.Add(cron);

        EfHatchIssue Row(EfHatchProject project, int number, string type, string by, Guid? person = null, Guid? key = null) => new()
        {
            ProjectId = project.Id, Number = number, Type = type, Title = $"issue {number}", StatusId = open.Id, Rank = number * 1000,
            CreatedBy = by, CreatedAt = Now.AddMinutes(number), UpdatedAt = Now, AssigneePersonId = person, AssigneeApiKeyId = key,
        };

        seed.Issues.AddRange(
            Row(board, 1, "task", "Bram", person: ada.Id),
            Row(board, 2, "task", "BRAM", key: cron.Id),
            Row(board, 3, "task", "Ada"),
            Row(board, 4, "task", "ada", person: Guid.NewGuid()),
            Row(list, 1, EfHatchIssue.Todo, "Bram", key: cron.Id));
        seed.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = list.Id, PersonId = ada.Id, Role = "owner", CreatedAt = Now });
        seed.ListAgents.Add(new EfHatchListAgent { ProjectId = list.Id, PersonId = ada.Id, ApiKeyId = cron.Id, CreatedAt = Now });
        await seed.SaveChangesAsync();

        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [list.Id]);
        var search = new SearchController(db, actors, TestClaims.With(), new FakeTimeProvider(Now));

        async Task<string[]> Keys(string q) =>
            (await search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql")).Value!
                .Hits.Select(x => x.Card.Key).Order().ToArray();

        Assert.Equal(["AER-1", "AER-2", "LST-1"], await Keys("creator = bram"));
        Assert.Equal(["AER-3", "AER-4"], await Keys("creator in (ADA)"));
        Assert.Equal(["AER-3", "AER-4"], await Keys("creator != bram"));
        Assert.Equal(["AER-1"], await Keys("assignee = ADA"));
        Assert.Equal(["AER-2", "LST-1"], await Keys("assignee = cron"));
        Assert.Equal(["AER-1", "AER-2", "LST-1"], await Keys("assignee in (ada, cron)"));
        Assert.Equal(["AER-3", "AER-4"], await Keys("assignee is empty"));
        Assert.Equal(["AER-1", "AER-2", "LST-1"], await Keys("assignee is not empty"));
        Assert.Equal(["AER-2", "AER-3", "AER-4", "LST-1"], await Keys("assignee != ada"));

        // The key stops reaching the list: its todo reads as nobody's, and so does the query.
        seed.ListAgents.RemoveRange(await seed.ListAgents.IgnoreQueryFilters().ToListAsync());
        await seed.SaveChangesAsync();
        Assert.Equal(["AER-2"], await Keys("assignee = cron"));
        Assert.Equal(["AER-3", "AER-4", "LST-1"], await Keys("assignee is empty"));
    }
}
