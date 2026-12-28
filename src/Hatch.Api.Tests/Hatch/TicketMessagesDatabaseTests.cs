using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using static Hatch.Api.Tests.Hatch.TicketMessagesTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A ticket's one message over a real Postgres: the reads that find the kept messages, the open question, the
/// ending event and the pressed message are SQL the in-memory provider never writes. Skips without a Postgres; run
/// it with <c>make test-api-db</c>.
/// </summary>
public class TicketMessagesDatabaseTests
{
    [SkippableFact]
    public async Task ToldEndedEditedBackAndPressed_OnPostgres()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        var connection = await HatchDatabase.PrepareAsync();
        var w = await NewAsync(options: new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
        await w.AddFindingAsync();

        await SweepPastBoundAsync(w.H);
        Assert.Equal(2, Read(Assert.Single(await w.MessagesAsync())).Actions!.Count);

        await w.H.SweepAsync();
        Assert.Equal(1, Assert.Single(await w.MessagesAsync()).Revision);

        await w.AnswerAsync("left", "Sam");
        (await w.H.Db.GooseFindings.SingleAsync()).ClosedAt = w.H.Time.GetUtcNow();
        await w.H.Db.SaveChangesAsync();
        await w.H.SweepAsync();
        Assert.StartsWith("Ended: answered by Sam at ", Assert.Single(Read(Assert.Single(await w.MessagesAsync())).Lines));

        var next = await w.H.AskAsync(w.Issue);
        next.Options = w.Question.Options;
        await w.H.Db.SaveChangesAsync();
        await w.H.SweepAsync();
        Assert.Equal(3, Assert.Single(await w.MessagesAsync()).Revision);

        var press = await w.DeliveredPressAsync();
        var outcome = await w.Presses().AnswerAsync(w.Workspace, press, default);
        Assert.Equal(PressCase.Answered, outcome.Case);
    }
}
