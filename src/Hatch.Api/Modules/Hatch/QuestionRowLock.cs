using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The lock on one question's own row. <see cref="QuestionSettleJob"/> and <see cref="QuestionAnswers"/> both
/// take it, so a sweep settling a question and a person answering it come one after the other, and the second
/// reads what the first wrote.
/// </summary>
internal static class QuestionRowLock
{
    /// <summary>
    /// Held to the end of the caller's transaction, and a no-op where the database has no row locks (the in-memory
    /// provider the tests use, where nothing races). The caller opens the transaction first.
    /// </summary>
    public static async Task AcquireAsync(HatchContext db, long id, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Comments\" WHERE \"Id\" = {id} FOR UPDATE", ct);
        }
    }
}
