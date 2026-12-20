using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The read the flow post draws its charts from, against the route it was lifted out of: for the same
/// projects and the same window, the same answer, on moves seeded across the last week.
/// </summary>
public class CumulativeFlowReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan[] Windows = [TimeSpan.FromHours(4), TimeSpan.FromDays(2), TimeSpan.FromDays(7)];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required ReportsController Reports { get; init; }
    }

    /// <summary>Two projects and a board, with issues filed over the last month that moved at several hours.</summary>
    private static async Task<Harness> SeededAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var aer = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OTHER", Name = "Other", CreatedAt = Now };
        var backlog = new EfHatchStatus { Name = "backlog", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        db.AddRange(aer, other, backlog, doing, done);
        await db.SaveChangesAsync();

        var moves = new (EfHatchProject Project, int Created, EfHatchStatus To, TimeSpan Ago)[]
        {
            (aer, 20, doing, TimeSpan.FromMinutes(30)),
            (aer, 20, done, TimeSpan.FromHours(3)),
            (aer, 10, doing, TimeSpan.FromHours(30)),
            (aer, 10, done, TimeSpan.FromDays(4)),
            (other, 15, doing, TimeSpan.FromHours(2)),
            (other, 15, done, TimeSpan.FromDays(6)),
        };

        var number = 0;
        foreach (var (project, created, to, ago) in moves)
        {
            var at = Now - ago;
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = ++number, Type = "task", Title = "moved", Description = "", StatusId = to.Id,
                Rank = number, CreatedBy = "ann", CreatedAt = Now.AddDays(-created), UpdatedAt = at,
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();

            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "ann", Kind = EfHatchIssueEvent.StatusChanged, At = at,
                Payload = $$"""{"from":"backlog","to":"{{to.Name}}","fromId":{{backlog.Id}},"toId":{{to.Id}}}""",
            });
            await db.SaveChangesAsync();
        }

        return new Harness
        {
            Db = db,
            Reports = new ReportsController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
        };
    }

    private static string Wire<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static async Task<string> RouteAsync(Harness h, TimeSpan window, params string[] keys)
    {
        var result = await h.Reports.GetCumulativeFlow(
            (Now - window).ToString("O"), Now.ToString("O"), keys.Length > 0 ? keys.ToList() : null, default);

        return Wire(result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}"));
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(48, null)]
    [InlineData(168, null)]
    [InlineData(4, "AER")]
    [InlineData(48, "AER")]
    [InlineData(168, "OTHER")]
    public async Task OneWindow_IsWhatTheRouteAnswers(int hours, string? key)
    {
        var h = await SeededAsync();
        var window = TimeSpan.FromHours(hours);

        var (_, charts) = await CumulativeFlowRead.ReadAsync(
            h.Db, [(Now - window, Now)], Now, key is null ? new HashSet<string>() : [key], default);

        var chart = Assert.Single(charts);
        Assert.NotEmpty(chart.Points);
        Assert.Equal(await RouteAsync(h, window, key is null ? [] : [key]), Wire(chart));
    }

    [Fact]
    public async Task ThreeWindows_AreEachWhatTheRouteAnswers_InTheOrderAsked()
    {
        var h = await SeededAsync();

        var (statuses, charts) = await CumulativeFlowRead.ReadAsync(
            h.Db, Windows.Select(w => (Now - w, Now)).ToList(), Now, new HashSet<string> { "AER", "OTHER" }, default);

        Assert.Equal(["backlog", "doing", "done"], statuses.Select(s => s.Name));
        Assert.Equal(Windows.Length, charts.Count);
        for (var i = 0; i < Windows.Length; i++)
            Assert.Equal(await RouteAsync(h, Windows[i], "AER", "OTHER"), Wire(charts[i]));
    }
}
