using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What leaving parked time out costs the time split (HA-4130): two statements, the issues' priority
/// changes and the projects', the same for one finished ticket as for ten, and none where no ticket
/// finished. The project has a decisions limit, so the pauses asked for are every issue's of it.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every
/// seed, so it must never name a database anybody uses.</para>
/// </summary>
public class TimeSplitReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task WithNoFinishedTicket_NoPauseIsRead()
    {
        SkipWithoutADatabase();

        var sent = await MeasureAsync(0);

        Assert.DoesNotContain(sent, ReadsPauses);
    }

    [SkippableFact]
    public async Task TheRead_SendsTheSameStatements_ForOneFinishedTicketAsForTen_AndTwoOfThemReadPauses()
    {
        SkipWithoutADatabase();

        var one = await MeasureAsync(1);
        var ten = await MeasureAsync(10);

        Assert.True(
            one.Count == ten.Count,
            $"1 ticket sent {one.Count} statements and 10 sent {ten.Count}:{Environment.NewLine}{Listed(one)}{Environment.NewLine}{Listed(ten)}");
        Assert.Equal(2, one.Count(ReadsPauses));
        Assert.Equal(2, ten.Count(ReadsPauses));
    }

    private static void SkipWithoutADatabase() => Skip.IfNot(
        HatchDatabase.Available,
        "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.");

    private static bool ReadsPauses(ReadCounter.Statement statement) =>
        statement.Sql.Contains(EfHatchIssueEvent.PriorityChanged, StringComparison.Ordinal);

    private static string Listed(IReadOnlyList<ReadCounter.Statement> sent) =>
        $"{sent.Count}: {string.Join(", ", sent.Select(s => s.Table))}";

    private static async Task<IReadOnlyList<ReadCounter.Statement>> MeasureAsync(int finished)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await SeedAsync(connectionString, finished);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await ReportsControllerTimeSplitTests.Build(db, Now).GetTimeSplit(null, null, null, null, default);

            var report = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(finished, report.Tickets.Count);
            Assert.All(report.Tickets, t => Assert.Equal(3600, t.Seconds.Values.Sum()));
        });

        return measured.Statements;
    }

    /// <summary>Tickets two hours in the section, one of them parked, all done a day ago.</summary>
    private static async Task SeedAsync(string connectionString, int finished)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now, DecisionsLimit = 3 };
        var backlog = new EfHatchStatus { Name = "backlog", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 60, IsTerminal = true };
        db.AddRange(project, backlog, doing, done);
        await db.SaveChangesAsync();

        for (var n = 1; n <= finished; n++)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = n, Type = "story", Title = $"ticket {n}", Description = "",
                StatusId = done.Id, Rank = n, CreatedBy = "operator", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();

            void Event(string kind, int hoursAgo, string payload) => db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "operator", Kind = kind, At = Now.AddHours(-hoursAgo), Payload = payload,
            });

            Event(EfHatchIssueEvent.StatusChanged, 26, $$"""{"from":"backlog","to":"doing","fromId":{{backlog.Id}},"toId":{{doing.Id}}}""");
            Event(EfHatchIssueEvent.PriorityChanged, 26, """{"from":"inherit","to":"paused"}""");
            Event(EfHatchIssueEvent.PriorityChanged, 25, """{"from":"paused","to":"inherit"}""");
            Event(EfHatchIssueEvent.StatusChanged, 24, $$"""{"from":"doing","to":"done","fromId":{{doing.Id}},"toId":{{done.Id}}}""");
        }

        await db.SaveChangesAsync();
    }
}
