using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of setting a question aside the database owns: the lock on its row, and what deleting the newer
/// question does. Skips without a Postgres; run it with <c>make test-api-db</c>.
/// </summary>
public class QuestionSetAsideDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static HatchContext Context(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

    [SkippableFact]
    public async Task InsideACallersTransaction_ItIsSetAside_AndDeletingTheNewerIssueOpensItAgain()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var db = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(db, Now, 60, 1440, QuestionLevels.BuildName);
        var from = await world.IssueAsync();
        var to = await world.IssueAsync(status: world.Deferred);
        var old = await world.AskAsync(from, QuestionUndo.Easy, Now.AddHours(-2));

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var tracked = await db.Comments.SingleAsync(c => c.Id == old.Id);
            await QuestionSetAside.StageAsync(db, tracked, to.Id, "splitter", ActorKind.Key, Now, default);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await using var read = Context(connection);
        Assert.NotNull((await read.Comments.AsNoTracking().SingleAsync(c => c.Id == old.Id)).AskedAgainId);
        Assert.DoesNotContain(old.Id, await Questions.Open(read).Select(c => c.Id).ToListAsync());

        // The cascade takes the newer question with its issue, and the database clears the pointer.
        await read.Database.ExecuteSqlAsync($"DELETE FROM hatch.\"Issues\" WHERE \"Id\" = {to.Id}");

        Assert.Null((await read.Comments.AsNoTracking().SingleAsync(c => c.Id == old.Id)).AskedAgainId);
        Assert.Contains(old.Id, await Questions.Open(read).Select(c => c.Id).ToListAsync());
    }
}
