using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The progress read sends the same statements for two ambitions as for twenty (HA-2864,
/// HA-2866): the ambitions, their events, capabilities, open epics, links and closed epics
/// are each read once, whatever the scope. Counted on Postgres, the way
/// <see cref="AmbitionsReadCostTests"/> counts the Ambitions read.
///
/// <para>Both seeds give every ambition capabilities that were added, judged to hold, judged
/// not to hold, held again and removed, as events, an open epic that serves one of them and
/// an epic closed on a delivery day, so every statement the read can send is sent at both sizes.</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every
/// seed, so it must never name a database anybody uses.</para>
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class AmbitionProgressReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheRead_SendsTheSameStatements_ForTwoAmbitionsAsForTwenty()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var two = await MeasureAsync(2);
        var twenty = await MeasureAsync(20);

        Assert.True(
            two.Count == twenty.Count,
            $"2 ambitions sent {two.Count} statements and 20 sent {twenty.Count}:{Environment.NewLine}{Listed(two)}{Environment.NewLine}{Listed(twenty)}");
    }

    private static string Listed(IReadOnlyList<ReadCounter.Statement> sent) =>
        $"{sent.Count}: {string.Join(", ", sent.Select(s => s.Table))}";

    private static async Task<IReadOnlyList<ReadCounter.Statement>> MeasureAsync(int ambitions)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await SeedAsync(connectionString, ambitions);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await new AmbitionsController(
                    db, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now))
                .GetProgress(null, null, null, null, 0, default);

            var rows = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(ambitions, rows.Length);
            // Three capabilities were added, one removed after it held and one broke and held again:
            // two in scope, both delivered.
            Assert.All(rows, r => Assert.Equal((2, 2, 0), (r.Now.Scope, r.Now.Delivered, r.Now.Remaining)));
            // The start of the period is read from the events already in hand: no statement more.
            // Every event falls inside the default fourteen days, so scope was empty at the start,
            // and the three adds and the one removal are two days of change.
            Assert.All(rows, r => Assert.Equal(0, r.AtStart.Scope));
            Assert.All(rows, r => Assert.Equal(
                [new AmbitionScopeChangeDto(new DateOnly(2026, 1, 22), 3, 0), new AmbitionScopeChangeDto(new DateOnly(2026, 1, 28), 0, 1)], r.Because));
            // Delivered on two days, with the closed epic on the first; the open epic serves one.
            Assert.All(rows, r => Assert.Equal([1, 0], r.Deliveries.Select(d => d.Landed.Count)));
            Assert.All(rows, r => Assert.Equal([1], Assert.Single(r.OpenEpics).Serves));
        });

        return measured.Statements;
    }

    /// <summary>
    /// The ambitions, with the events their capabilities leave. Capability one is added and holds.
    /// Two is added, holds, stops holding and holds again. Three is added, holds and is removed.
    /// </summary>
    private static async Task SeedAsync(string connectionString, int ambitions)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, todo, doing, done);
        await db.SaveChangesAsync();

        for (var n = 1; n <= ambitions; n++)
        {
            var ambition = new EfHatchIssue
            {
                ProjectId = project.Id, Number = n, Type = "ambition", Title = $"ambition {n}", Description = "",
                StatusId = n % 2 == 0 ? doing.Id : todo.Id, Rank = n, StartedAt = Now.AddDays(-10),
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(ambition);
            await db.SaveChangesAsync();

            var ids = new List<long>();
            for (var position = 1; position <= 3; position++)
            {
                var capability = new EfHatchCapability
                {
                    IssueId = ambition.Id, Position = position, Statement = $"it works {position}", HowToTell = "look",
                    CreatedBy = "operator", CreatedAt = Now.AddDays(-9), UpdatedAt = Now.AddDays(-9),
                };
                db.Capabilities.Add(capability);
                await db.SaveChangesAsync();
                ids.Add(capability.Id);
            }

            void Event(string kind, int day, long id, string? verdict = null) =>
                db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = ambition.Id, Actor = "operator", Kind = kind, At = Now.AddDays(day),
                    Payload = JsonSerializer.Serialize(verdict is null ? new { id } : (object)new { id, verdict }),
                });

            foreach (var id in ids) Event(EfHatchIssueEvent.CapabilityAdded, -9, id);

            Event(EfHatchIssueEvent.CapabilityJudged, -8, ids[0], EfHatchCapabilityVerdict.Holds);
            Event(EfHatchIssueEvent.CapabilityJudged, -8, ids[1], EfHatchCapabilityVerdict.Holds);
            Event(EfHatchIssueEvent.CapabilityJudged, -8, ids[2], EfHatchCapabilityVerdict.Holds);
            Event(EfHatchIssueEvent.CapabilityJudged, -6, ids[1], EfHatchCapabilityVerdict.DoesNotHold);
            Event(EfHatchIssueEvent.CapabilityJudged, -4, ids[1], EfHatchCapabilityVerdict.Holds);
            Event(EfHatchIssueEvent.CapabilityRemoved, -3, ids[2]);

            // The row a read of the bar would find; the removed capability's row is gone with it.
            db.Capabilities.RemoveRange(db.Capabilities.Local.Where(c => c.Id == ids[2]));
            await db.SaveChangesAsync();

            EfHatchIssue Epic(int number, int statusId, DateTimeOffset? closedAt) => new()
            {
                ProjectId = project.Id, Number = number, Type = "epic", Title = $"epic {number}", Description = "",
                ParentId = ambition.Id, StatusId = statusId, Rank = number, ClosedAt = closedAt,
                CreatedBy = "operator", CreatedAt = Now.AddDays(-9), UpdatedAt = Now,
            };

            var open = Epic(1000 + n, doing.Id, null);
            db.Issues.AddRange(open, Epic(2000 + n, done.Id, Now.AddDays(-8)));
            await db.SaveChangesAsync();

            db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = ids[0], IssueId = open.Id, Actor = "operator", At = Now.AddDays(-9) });
            await db.SaveChangesAsync();
        }
    }
}
