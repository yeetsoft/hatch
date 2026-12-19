using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Gives every area that was there before the ledger a first row, cause <c>recorded</c>, at the
/// level it reads now (HA-3617). It runs in migrate mode after the migrations, through
/// <see cref="IModuleMigrationStep"/>, and never in serving mode - so a read stays a read.
/// </summary>
/// <remarks>
/// Safe to run twice: an area that has a row stops matching, so a second run writes nothing. A
/// heading has no level and so no row; it stays unmatched and is passed by its id, not met again.
/// A run that fails keeps the batches it saved, and the next one takes what is left.
/// </remarks>
internal sealed class AreaLevelFirstRowsStep(HatchContext db, TimeProvider time) : IModuleMigrationStep
{
    internal const int BatchSize = 100;

    public async Task RunAsync(ILogger logger, CancellationToken ct)
    {
        var written = await RunAsync(db, time.GetUtcNow(), ct);
        logger.LogInformation("Area levels: {Written} area{S} given a first row.", written, written == 1 ? "" : "s");
    }

    /// <summary>The walk itself, with no DI around it so a test calls it directly. Answers how many rows it wrote.</summary>
    internal static async Task<int> RunAsync(HatchContext db, DateTimeOffset now, CancellationToken ct)
    {
        var written = 0;
        long after = 0;

        while (true)
        {
            var ids = await db.Areas.AsNoTracking()
                .Where(a => a.Id > after && !db.AreaLevels.Any(l => l.AreaId == a.Id))
                .OrderBy(a => a.Id)
                .Select(a => a.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (ids.Count == 0) break;

            await AreaLevelLedger.RecordAsync(db, ids, AreaLevelCause.Recorded, null, now, ct);
            written += db.ChangeTracker.Entries<EfHatchAreaLevel>().Count(e => e.State == EntityState.Added);
            await db.SaveChangesAsync(ct);

            db.ChangeTracker.Clear();
            after = ids[^1];
        }

        return written;
    }
}
