using Hatch.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Applies the pending destructive contract steps (<see cref="IModuleContractStep"/>),
/// through <see cref="ContractSteps.RunAsync"/>. Registered in <c>HatchModule.cs</c>
/// straight after <c>IssueTextSplitStep</c>, so it runs last among the module's own
/// <see cref="IModuleMigrationStep"/>s, once every migration and every other step has
/// already run.
/// </summary>
internal sealed class ContractStepsStep(
    HatchContext db, IEnumerable<IModuleContractStep> steps, IHatchRevision revision, TimeProvider time)
    : IModuleMigrationStep
{
    public Task RunAsync(ILogger logger, CancellationToken ct) =>
        ContractSteps.RunAsync(db, [.. steps], revision.IsDevelopment ? null : revision.Revision, time.GetUtcNow(), logger, ct);
}

/// <summary>
/// The walk itself, with no DI around it so a test calls it directly.
///
/// <para>Steps already recorded in <see cref="HatchContext.ContractSteps"/> are
/// dropped; what is left is taken in id order. A board that has never had a copy
/// check in - <see cref="HatchContext.ServingBuilds"/> holds no row at all - waits on
/// every step, the same as one upgraded from a build too old to have written the
/// serving-builds table at all: there is nothing to read that says it is safe.
/// Otherwise a step waits while any row <see cref="ServingBuilds.Serving"/> still
/// counts as serving carries no <see cref="EfHatchServingBuild.ContractStep"/>, or
/// one older than the step's own id. The first step that waits stops the walk: a
/// later step is never checked, let alone applied, while an earlier one is
/// pending.</para>
///
/// <para>Each step that can run, applies in its own transaction: the SQL, then the
/// row that records it, one <c>SaveChangesAsync</c> and a commit. A throw - from the
/// SQL or from the save - rolls the transaction back, records nothing, and
/// propagates, which fails the migrate run and makes it exit non-zero; the next
/// migrate-mode start tries the same step again.</para>
/// </summary>
internal static class ContractSteps
{
    /// <summary>The newest registered step's id, by <see cref="string.CompareOrdinal(string?, string?)"/>, or null for none.</summary>
    public static string? Newest(IServiceProvider services) =>
        services.GetServices<IModuleContractStep>()
            .Select(s => s.Id)
            .Aggregate((string?)null, (max, id) => max is null || string.CompareOrdinal(id, max) > 0 ? id : max);

    public static async Task RunAsync(
        HatchContext db, IReadOnlyList<IModuleContractStep> steps, string? revision, DateTimeOffset now, ILogger logger, CancellationToken ct)
    {
        var applied = await db.ContractSteps.Select(s => s.Id).ToListAsync(ct);
        var pending = steps.Where(s => !applied.Contains(s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        if (pending.Count == 0) return;

        var everSeen = await db.ServingBuilds.AnyAsync(ct);
        var serving = await ServingBuilds.Serving(db.ServingBuilds, now).AsNoTracking().ToListAsync(ct);

        foreach (var step in pending)
        {
            if (!everSeen)
            {
                logger.LogWarning(
                    "Contract step {Id} waits: {Removes}. No copy has ever checked in, which this board treats as a build too old to have written the serving-builds table.",
                    step.Id, step.Removes);
                return;
            }

            var behind = serving.FirstOrDefault(b => b.ContractStep is null || string.CompareOrdinal(b.ContractStep, step.Id) < 0);
            if (behind is not null)
            {
                logger.LogWarning(
                    "Contract step {Id} waits: {Removes}. {Host} ({Revision}) is still serving without it.",
                    step.Id, step.Removes, behind.Host, behind.Revision ?? "source");
                return;
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            await using (var command = db.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = step.Sql;
                command.Transaction = tx.GetDbTransaction();
                await command.ExecuteNonQueryAsync(ct);
            }

            db.ContractSteps.Add(new EfHatchContractStep { Id = step.Id, Removes = step.Removes, AppliedAt = now, Revision = revision });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            logger.LogInformation("Contract step {Id} applied: {Removes}.", step.Id, step.Removes);
        }
    }
}
