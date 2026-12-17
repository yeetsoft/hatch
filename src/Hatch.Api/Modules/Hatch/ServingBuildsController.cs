using Hatch.Api.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which builds of Hatch are serving, and since when. An admin's alone: no key
/// takes it, because the answer says which commits run on which hosts.
/// </summary>
[ApiController]
[Route("api/serving-builds")]
public class ServingBuildsController(HatchContext db, TimeProvider time) : ControllerBase
{
    /// <summary>How far back a stopped or stale copy is still shown.</summary>
    public static readonly TimeSpan StoppedFor = TimeSpan.FromDays(7);

    /// <summary>The most stopped copies one read lists.</summary>
    public const int StoppedLimit = 50;

    /// <summary>
    /// The copies serving now, newest start first, and the recent ones that
    /// are not: stopped or gone quiet, within the last seven days, newest
    /// first, at most <see cref="StoppedLimit"/>.
    /// </summary>
    [HttpGet]
    [RequireAdmin]
    public async Task<ActionResult<ServingBuildsDto>> Get(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var since = now - StoppedFor;

        var serving = await ServingBuilds.Serving(db.ServingBuilds.AsNoTracking(), now)
            .OrderByDescending(b => b.StartedAt)
            .ToListAsync(ct);

        var servingIds = serving.Select(b => b.Id).ToList();
        var stopped = await db.ServingBuilds.AsNoTracking()
            .Where(b => b.LastBeatAt > since && !servingIds.Contains(b.Id))
            .OrderByDescending(b => b.StartedAt)
            .Take(StoppedLimit)
            .ToListAsync(ct);

        Response.Headers.CacheControl = "no-store";
        return new ServingBuildsDto([.. serving.Select(Map)], [.. stopped.Select(Map)]);
    }

    private static ServingBuildDto Map(EfHatchServingBuild b) => new(
        b.Id, b.Host, b.Revision, b.Sequence, b.BuiltAt, MigrationsOf(b.Migrations), b.ContractStep,
        b.StartedAt, b.LastBeatAt, b.StoppedAt);

    private static Dictionary<string, string> MigrationsOf(string[] entries)
    {
        var map = new Dictionary<string, string>();
        foreach (var entry in entries)
        {
            var at = entry.IndexOf('=');
            if (at > 0) map[entry[..at]] = entry[(at + 1)..];
        }
        return map;
    }
}

/// <summary>The copies serving, and the recent ones that are not.</summary>
public record ServingBuildsDto(IReadOnlyList<ServingBuildDto> Serving, IReadOnlyList<ServingBuildDto> Stopped);

/// <summary>One process start. A null revision is a build from source.</summary>
public record ServingBuildDto(
    Guid Id, string Host, string? Revision, int? Sequence, DateTimeOffset? BuiltAt,
    IReadOnlyDictionary<string, string> Migrations, string? ContractStep,
    DateTimeOffset StartedAt, DateTimeOffset LastBeatAt, DateTimeOffset? StoppedAt);
