using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A search with words finds its matches through the three search indexes and
/// runs the match once (HA-3220). A board of a few thousand rows is read end to
/// end by the planner whatever indexes it has, so the plan is the proof: the
/// statement EF really sent is run under <c>EXPLAIN</c> on a session that has
/// sequential scans turned off, and the plan must name the index of each table
/// and read none of them end to end. It points at
/// <c>HATCH_TEST_DATABASE_URL</c>, which is emptied by each test, so it must
/// never name a database anybody uses.
/// </summary>
public class SearchIndexPlanTests
{
    private const string Word = "sprocket";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private sealed record Seeded(string ConnectionString, List<long> InTitle, List<long> InComment, List<long> InWorkLog);

    /// <summary>
    /// The board, seeded once for the class. Every case only reads it, and
    /// seeding three thousand rows then <c>VACUUM (ANALYZE)</c> took longer than
    /// all seven plans together when each case did it again (HA-3595).
    /// </summary>
    private static readonly Lazy<Task<Seeded>> Board = new(SeedCoreAsync);

    private static Task<Seeded> SeedAsync() => Board.Value;

    /// <summary>
    /// A board of thousands of issues, comments and work-log entries that hold
    /// none of the word, and two of each that do, on six different issues; then
    /// <c>VACUUM (ANALYZE)</c>, so the planner has the statistics it would have
    /// on a real one.
    /// </summary>
    private static async Task<Seeded> SeedCoreAsync()
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "SRC", Name = "Search", CreatedAt = Now.AddDays(-120) };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        const int count = 3000;
        var issues = Enumerable.Range(1, count).Select(n => new EfHatchIssue
        {
            ProjectId = project.Id, Number = n, Type = "task", StatusId = todo.Id,
            Title = n is 7 or 8 ? $"the {Word} housing {n}" : $"gasket number {n} for the pump",
            Description = $"a few words about thing {n}",
            Rank = 1024L * n, CreatedBy = "bo", CreatedAt = Now.AddMinutes(-n), UpdatedAt = Now,
        }).ToList();
        db.Issues.AddRange(issues);
        await db.SaveChangesAsync();

        for (var n = 0; n < count; n++)
        {
            db.Comments.Add(new EfHatchComment
            {
                IssueId = issues[n].Id, Author = "bo", Kind = EfHatchComment.Note, CreatedAt = Now.AddMinutes(-n),
                Body = n is 1001 or 1002 ? $"the {Word} is loose" : $"checked valve {n} again",
            });

            db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issues[n].Id, SessionId = $"s{n}",
                StartedAt = Now.AddMinutes(-n * 3), EndedAt = Now.AddMinutes(-n * 3 + 2), DurationMs = 120_000,
                Title = $"pass {n}", Summary = n is 2001 or 2002 ? $"swapped the {Word}" : $"tightened bolt {n}",
                CreatedAt = Now.AddMinutes(-n * 3 + 2),
            });
        }

        await db.SaveChangesAsync();

        await db.Database.OpenConnectionAsync();
        await using var vacuum = db.Database.GetDbConnection().CreateCommand();
        vacuum.CommandText = "VACUUM (ANALYZE)";
        await vacuum.ExecuteNonQueryAsync();

        return new Seeded(
            connectionString,
            [issues[6].Id, issues[7].Id],
            [issues[1001].Id, issues[1002].Id],
            [issues[2001].Id, issues[2002].Id]);
    }

    private static Task<ActionResult<SearchDto>> SearchAsync(HatchContext db, string? q, int limit = 50, string? mode = null) =>
        new SearchController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now))
            .GetSearch(q, null, null, null, null, null, null, null, limit, 0, default, mode);

    [SkippableFact]
    public async Task ASearchWithWords_ReadsEachTableThroughItsOwnIndex_AndNoneEndToEnd()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the plan comes from a real Postgres.");
        var seeded = await SeedAsync();

        var sent = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, Word));
        var ids = sent.First(c => c.Sql.Contains("UNION"));

        var plan = await PlanProbe.ExplainAsync(seeded.ConnectionString, ids);

        Assert.Contains("IX_Issues_SearchVector", plan);
        Assert.Contains("IX_Comments_SearchVector", plan);
        Assert.Contains("IX_WorkLogEntries_SearchVector", plan);

        var ends = PlanProbe.SeqScans(plan);
        Assert.DoesNotContain("Issues", ends);
        Assert.DoesNotContain("Comments", ends);
        Assert.DoesNotContain("WorkLogEntries", ends);
    }

    [SkippableFact]
    public async Task ATextClause_ReadsEachTableThroughItsOwnIndex_AndNoneEndToEnd()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the plan comes from a real Postgres.");
        var seeded = await SeedAsync();

        var sent = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, $"text ~ {Word}", mode: "hql"));
        var ids = sent.First(c => c.Sql.Contains("UNION"));

        var plan = await PlanProbe.ExplainAsync(seeded.ConnectionString, ids);

        Assert.Contains("IX_Issues_SearchVector", plan);
        Assert.Contains("IX_Comments_SearchVector", plan);
        Assert.Contains("IX_WorkLogEntries_SearchVector", plan);

        var ends = PlanProbe.SeqScans(plan);
        Assert.DoesNotContain("Issues", ends);
        Assert.DoesNotContain("Comments", ends);
        Assert.DoesNotContain("WorkLogEntries", ends);
    }

    [SkippableFact]
    public async Task ATitleClause_ReadsTheTitleIndex_AndNotTheIssuesEndToEnd()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the plan comes from a real Postgres.");
        var seeded = await SeedAsync();

        var sent = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, $"title ~ {Word}", mode: "hql"));
        var ids = sent.First(c => c.Sql.Contains("TitleVector"));

        var plan = await PlanProbe.ExplainAsync(seeded.ConnectionString, ids);

        Assert.Contains("IX_Issues_TitleVector", plan);
        Assert.DoesNotContain("Issues", PlanProbe.SeqScans(plan));
    }

    [SkippableFact]
    public async Task AQueryWithNoWordsClause_TouchesNoSearchVector()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the statements come from a real Postgres.");
        var seeded = await SeedAsync();

        var sent = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, "type = task", mode: "hql"));

        Assert.DoesNotContain(sent, c => c.Sql.Contains("SearchVector") || c.Sql.Contains("TitleVector"));
    }

    [SkippableFact]
    public async Task ASearchWithWords_SendsAsManyStatementsAsOneWithout_AndMatchesInExactlyOne()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the plan comes from a real Postgres.");
        var seeded = await SeedAsync();

        var with = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, Word));
        var without = await PlanProbe.CaptureAllAsync(seeded.ConnectionString, db => SearchAsync(db, null));

        Assert.Equal(without.Count, with.Count);
        Assert.Single(with, c => c.Sql.Contains("UNION"));
        Assert.DoesNotContain(without, c => c.Sql.Contains("UNION"));
    }

    [SkippableFact]
    public async Task TheSeededSearch_FindsAllSixIssues_EachSayingWhereItWasFound()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the search needs a real Postgres.");
        var seeded = await SeedAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(seeded.ConnectionString).Options);

        var found = (await SearchAsync(db, Word)).Value!;

        Assert.Equal(6, found.Total);
        Assert.Equal(6, found.Hits.Count);

        var byId = found.Hits.ToDictionary(h => h.Card.Key);
        string[] Matched(long id) => [.. byId[$"SRC-{db.Issues.Single(i => i.Id == id).Number}"].Matched];

        Assert.All(seeded.InTitle, id => Assert.Equal(["title"], Matched(id)));
        Assert.All(seeded.InComment, id => Assert.Equal(["comment"], Matched(id)));
        Assert.All(seeded.InWorkLog, id => Assert.Equal(["work-log"], Matched(id)));
    }

    [SkippableFact]
    public async Task ASmallPage_StillCountsEveryMatch()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the search needs a real Postgres.");
        var seeded = await SeedAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(seeded.ConnectionString).Options);

        var found = (await SearchAsync(db, Word, limit: 2)).Value!;

        Assert.Equal(6, found.Total);
        Assert.Equal(2, found.Hits.Count);
    }
}
