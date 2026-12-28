using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether the board's part has stopped, judged in one place so the part's own
/// read, the attention read and anything that answers from either cannot
/// disagree: <see cref="GooseWatch"/> does the same for the goose. Nothing else
/// decides "stopped".
/// </summary>
public static class PartWatch
{
    /// <summary>How long the job may go without a look before it is judged stopped: three of its intervals.</summary>
    public static readonly TimeSpan LookWithin = TimeSpan.FromSeconds(3L * PartJob.IntervalSeconds);

    /// <summary>How long a pass may stand with no runner having finished one before the part is judged stopped.</summary>
    public static readonly TimeSpan PassDue = TimeSpan.FromMinutes(30);

    /// <summary>Why a part whose runner's key is revoked, expired or gone has stopped.</summary>
    public const string RunnerGoneWhy = "its runner is gone";

    /// <summary>Why a part with a pass due that no runner takes has stopped.</summary>
    public static readonly string NoPassFinishedWhy =
        $"no runner has finished a pass in {(int)PassDue.TotalMinutes} minutes - it may be too old or cannot take one";

    /// <summary>A part with no row, or no runner: off, which is not stopped.</summary>
    public static PartStateDto Off() => new(false, false, null, null, null);

    /// <summary>
    /// The part's state at <paramref name="now"/>, the first rule that holds winning:
    /// <list type="number">
    /// <item>no part row, or no runner named: off, not stopped;</item>
    /// <item>the runner's key is not live: stopped, its runner is gone;</item>
    /// <item>the last look is over three job intervals old: stopped. The last look is the later of the
    /// newest row of looks and the newest pass, and is measured from the latest of that, the server's
    /// start and when the part was switched on, so a part just switched on, or a server just started,
    /// is given its minutes;</item>
    /// <item>a pass made since the part was switched on has stood 30 minutes, open or lost, newer than
    /// any a runner finished: stopped. How old a runner is, or what it can do, is not read: how a
    /// runner takes a pass is its own matter, and this sees only that none has;</item>
    /// <item>otherwise not stopped. A quiet board makes no pass, so an old last pass is not enough.</item>
    /// </list>
    /// Reads the part's tables as the caller's context does, so a caller whose scope is narrowed must
    /// not be asked: the part reads every project.
    /// </summary>
    public static async Task<PartStateDto> JudgeAsync(
        HatchContext db, IAuthService keys, GooseWatch watch, DateTimeOffset now, CancellationToken ct)
    {
        var part = await db.Parts.AsNoTracking().FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part?.ApiKeyId is not { } runner) return Off();

        var passes = db.PartPasses.AsNoTracking().Where(p => p.PartId == part.Id);
        var made = await passes.MaxAsync(p => (DateTimeOffset?)p.CreatedAt, ct);
        var looked = await db.PartLooks.AsNoTracking().Where(l => l.PartId == part.Id).MaxAsync(l => (DateTimeOffset?)l.LastAt, ct);

        // A look that made a pass is in no row of looks, so the newest pass counts as one.
        var lastLook = looked > made || made is null ? looked : made;

        PartStateDto State(string? why) => new(true, why is not null, why, lastLook, made);

        var key = (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == runner);
        if (key is null || !key.IsLive(now)) return State(RunnerGoneWhy);

        var since = new[] { lastLook, watch.StartedAt, part.OnSince }.Max()!.Value;
        if (now - since > LookWithin) return State($"the job has not looked for {(int)(now - since).TotalMinutes} minutes");

        // A pass made before the part was switched on was another runner's, or ended as lost when it changed.
        var mine = part.OnSince is { } on ? passes.Where(p => p.CreatedAt >= on) : passes;
        string[] finishes = [EfHatchPartPass.Done, EfHatchPartPass.Refused, EfHatchPartPass.Failed];
        var finished = await mine.Where(p => finishes.Contains(p.Outcome!)).MaxAsync(p => (DateTimeOffset?)p.CreatedAt, ct);
        var due = now - PassDue;
        var standing = await mine
            .Where(p => finished == null || p.CreatedAt > finished)
            .Where(p => p.EndedAt == null || p.Outcome == EfHatchPartPass.Lost)
            .AnyAsync(p => p.CreatedAt <= due, ct);
        return State(standing ? NoPassFinishedWhy : null);
    }
}
