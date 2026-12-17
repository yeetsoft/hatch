using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Keeps why a runner was handed nothing, so a lane's idle cell can say it.
/// </summary>
/// <remarks>
/// <para>The queue knows why when it answers a runner with nothing and never
/// kept it. <see cref="RecordAsync"/> writes the reason only when it differs
/// from the newest one kept, so a runner asking every few seconds with the same
/// answer writes once. <see cref="EndAsync"/> writes a null row when a claim
/// ends the reason, so the same reason after the claim is a change again.</para>
///
/// <para>A table of its own rather than a column on the state record: that
/// table is one row per state change and folds neighbours of one state.</para>
/// </remarks>
public static class RunnerIdleLog
{
    /// <summary>
    /// Keeps <paramref name="why"/> for the runner when it differs from the newest
    /// reason kept, and saves. True when it wrote a row.
    /// </summary>
    public static async Task<bool> RecordAsync(HatchContext db, string name, string why, DateTimeOffset now, CancellationToken ct)
    {
        var last = await LastAsync(db, name, ct);
        if (last is not null && last.Why == why) return false;

        Add(db, name, why, now, last);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Ends the reason a claim ends: writes a null row when the newest one is not
    /// already null, and saves. True when it wrote a row.
    /// </summary>
    public static async Task<bool> EndAsync(HatchContext db, string name, DateTimeOffset now, CancellationToken ct)
    {
        var last = await LastAsync(db, name, ct);
        if (last?.Why is null) return false;

        Add(db, name, null, now, last);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>A row's instant is never earlier than the last row's.</summary>
    private static void Add(HatchContext db, string name, string? why, DateTimeOffset now, EfHatchRunnerIdleReason? last) =>
        db.RunnerIdleReasons.Add(new EfHatchRunnerIdleReason
        {
            Runner = name,
            At = last is not null && now < last.At ? last.At : now,
            Why = why,
        });

    /// <summary>The newest row written for the runner, by instant and then id.</summary>
    private static Task<EfHatchRunnerIdleReason?> LastAsync(HatchContext db, string name, CancellationToken ct) =>
        db.RunnerIdleReasons.AsNoTracking()
            .Where(r => r.Runner == name)
            .OrderByDescending(r => r.At).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);
}
