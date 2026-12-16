using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="TrainsWhy.EventsAsync"/> takes the newest five events of every ticket in one query, a <c>Take</c>
/// inside a <c>SelectMany</c>. EF's in-memory provider runs that as plain LINQ, so it cannot show that Npgsql
/// translates it; this runs it against a real Postgres. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.
/// </summary>
public class TrainsEventsDatabaseTests
{
    private static readonly DateTimeOffset Base = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TwoTicketsWithSevenEventsEach_ReturnTheirNewestFiveEach_FromOneTranslatedQuery()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the query goes through a real Postgres. " +
            "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;

        long one, two, three;
        await using (var seed = new HatchContext(options))
        {
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            var project = new EfHatchProject { Key = "AA", Name = "A", CreatedAt = Base };
            seed.AddRange(todo, project);
            await seed.SaveChangesAsync();

            EfHatchIssue Issue(int number) => new()
            {
                ProjectId = project.Id, Number = number, Type = "task", Title = "task", Description = "",
                StatusId = todo.Id, Rank = number, CreatedBy = "ann", CreatedAt = Base, UpdatedAt = Base,
            };

            var issues = new[] { Issue(1), Issue(2), Issue(3) };
            seed.AddRange(issues);
            await seed.SaveChangesAsync();
            (one, two, three) = (issues[0].Id, issues[1].Id, issues[2].Id);

            // Two with seven events, one with two, and a second event at one instant so the tie is broken by id.
            foreach (var issue in issues.Take(2))
                for (var day = 1; day <= 7; day++)
                    seed.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "bo", Kind = EfHatchIssueEvent.BroughtCurrent, At = Base.AddDays(day) });
            seed.IssueEvents.AddRange(
                new EfHatchIssueEvent { IssueId = three, Actor = "bo", Kind = EfHatchIssueEvent.Created, At = Base },
                new EfHatchIssueEvent { IssueId = three, Actor = "bo", Kind = EfHatchIssueEvent.Retitled, At = Base });
            await seed.SaveChangesAsync();
        }

        await using var db = new HatchContext(options);
        var events = await TrainsWhy.EventsAsync(db, [one, two, three], default);

        Assert.Equal(3, events.Count);
        foreach (var id in new[] { one, two })
        {
            Assert.Equal(5, events[id].Count);
            Assert.Equal(Enumerable.Range(3, 5).Reverse().Select(d => Base.AddDays(d)), events[id].Select(e => e.At));
        }

        // The later of two events at one instant comes first.
        Assert.Equal(["retitled", "created"], events[three].Select(e => e.Kind));
    }
}
