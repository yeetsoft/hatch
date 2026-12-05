using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Two changes to one field of one todo that arrive at the same moment end with one written and one held back, never both. That
/// is a lock on the todo, held for the change's transaction, so it needs a real Postgres: the in-memory provider has neither.
/// Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class TodoFieldClashTests
{
    private const string NoDatabase =
        "HATCH_TEST_DATABASE_URL is unset - this goes through a real Postgres. " +
        "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.";

    [SkippableFact]
    public async Task TwoChangesToOneTitleAtOnce_OneIsWritten_OneIsHeld_AndTheTitleIsRetitledOnce()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        var made = await w.OpenAsync(w.Mary);
        var created = await TodoChangesControllerTests.Send(
            made.Changes, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "A" } });
        Assert.Equal("written", Assert.Single(created).Outcome);

        // Two sessions, so two contexts and two connections, as two requests have. Both saw A.
        var (one, two) = (await w.OpenAsync(w.Mary), await w.OpenAsync(w.Mary));
        var sent = await Task.WhenAll(
            TodoChangesControllerTests.Send(one.Changes, Retitle("A", "B")),
            TodoChangesControllerTests.Send(two.Changes, Retitle("A", "C")));

        var answers = sent.Select(Assert.Single).ToList();
        Assert.Equal(["clash", "written"], answers.Select(a => a.Outcome).Order(StringComparer.Ordinal));
        Assert.All(answers, a => Assert.Equal("TODO-1", a.Key));

        var winner = answers.Single(a => a.Outcome == "written");
        var loser = answers.Single(a => a.Outcome == "clash");
        var title = (await w.RowAsync("TODO-1")).Title;
        Assert.Contains(title, new[] { "B", "C" });

        // The held answer says what the winner put there, and the winner is the one that was written.
        var held = Assert.Single(loser.Held!);
        Assert.Equal("title", held.Field);
        Assert.Equal($"\"{title}\"", held.Now!.Value.GetRawText());
        Assert.Equal("Mary", held.By);
        Assert.NotEqual(winner.Outcome, loser.Outcome);

        var retitled = (await w.EventsAsync("TODO-1")).Where(e => e.Kind == "retitled").ToList();
        Assert.Single(retitled);
        Assert.Equal(2, (await w.RecordsAsync()).Count(r => r.Kind == "edit"));
    }

    private static object Retitle(string was, string to) => new
    {
        id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { was, to } },
    };
}
