using Hatch.Api.Modules.Hatch;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The report read sends the same statements for two ambitions as for twenty (HA-2906): the ambitions,
/// the columns, the playbooks, the budgets and everything the progress read takes are each read once,
/// whatever the scope. Counted on Postgres, the way <see cref="AmbitionProgressReadCostTests"/> counts
/// the progress read, over the same seed with every ambition put in the implementation column so the
/// report counts all of them. Both the default range and <c>from=start</c> are counted, since the
/// second reads each ambition from its own start.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every
/// seed, so it must never name a database anybody uses.</para>
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class AmbitionReportReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableTheory]
    [InlineData(null)]
    [InlineData("start")]
    public async Task TheRead_SendsTheSameStatements_ForTwoAmbitionsAsForTwenty(string? from)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var two = await MeasureAsync(2, from);
        var twenty = await MeasureAsync(20, from);

        Assert.True(
            two.Count == twenty.Count,
            $"2 ambitions sent {two.Count} statements and 20 sent {twenty.Count}:{Environment.NewLine}{Listed(two)}{Environment.NewLine}{Listed(twenty)}");
    }

    /// <summary>
    /// The ready ambitions are listed in the same statements however many there are (HA-2873). The default
    /// seed puts every second ambition in the column before implementation, so half of them are ready.
    /// </summary>
    [SkippableFact]
    public async Task TheComingUpList_SendsTheSameStatements_ForTwoAmbitionsAsForTwenty()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var two = await MeasureComingUpAsync(2);
        var twenty = await MeasureComingUpAsync(20);

        Assert.True(
            two.Statements.Count == twenty.Statements.Count,
            $"2 ambitions sent {two.Statements.Count} statements and 20 sent {twenty.Statements.Count}:{Environment.NewLine}{Listed(two.Statements)}{Environment.NewLine}{Listed(twenty.Statements)}");
        Assert.Equal(1, two.Coming);
        Assert.Equal(10, twenty.Coming);
    }

    private static async Task<(IReadOnlyList<ReadCounter.Statement> Statements, int Coming)> MeasureComingUpAsync(int ambitions)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await AmbitionProgressReadCostTests.SeedAsync(connectionString, ambitions, everyAmbitionRuns: false);

        var coming = 0;
        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await new AmbitionsController(
                    db, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now))
                .GetReport(null, null, null, 0, default);

            var report = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.All(report.ComingUp, c => Assert.Equal(("ready", 2, "Ambition read in one go."), (c.Stage, c.Capabilities, c.Summary)));
            coming = report.ComingUp.Count;
        });

        return (measured.Statements, coming);
    }

    private static string Listed(IReadOnlyList<ReadCounter.Statement> sent) =>
        $"{sent.Count}: {string.Join(", ", sent.Select(s => s.Table))}";

    private static async Task<IReadOnlyList<ReadCounter.Statement>> MeasureAsync(int ambitions, string? from)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await AmbitionProgressReadCostTests.SeedAsync(connectionString, ambitions, everyAmbitionRuns: true);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await new AmbitionsController(
                    db, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now))
                .GetReport(null, from, null, 0, default);

            var report = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(ambitions, report.Ambitions.Count);
            // Three capabilities were added and one removed after it held: two live rows. The seed gives
            // both a holds verdict row, so both hold now.
            Assert.All(report.Ambitions, r => Assert.Equal(new AmbitionCapabilityCountsDto(2, 2, 0, 0, 0), r.Capabilities));
            Assert.All(report.Ambitions, r => Assert.Equal((2, 2, 0), (r.Progress.Now.Scope, r.Progress.Now.Delivered, r.Progress.Now.Remaining)));
            Assert.Equal(Now, report.ReadAt);
            Assert.All(report.Ambitions, r => Assert.Equal(("Ambition read in one go.", Now), (r.Progress.Summary, r.Progress.ReadAt)));
            Assert.All(report.Ambitions, r => Assert.Equal([("it works 1", "delivered"), ("it works 2", "delivered")], r.Progress.Capabilities.Select(c => (c.Statement, c.State))));
            // The seed's ambitions started ten days before the read, so both ranges reach every one of
            // its events, and the shipped epic and the two stories fall inside them.
            Assert.All(report.Ambitions, r => Assert.Equal((2, 1, 2), (r.Progress.Period.Delivered.Count, r.Progress.Period.Epics.Count, r.Progress.Period.Stories.Count)));
            Assert.Equal(2 * ambitions, report.Totals.Capabilities.Total);
            Assert.Equal(ambitions, report.Totals.OpenEpics);
        });

        return measured.Statements;
    }
}
