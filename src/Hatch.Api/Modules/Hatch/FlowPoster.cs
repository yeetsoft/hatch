using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What <see cref="FlowPoster.ComposeAsync"/> found.</summary>
public enum FlowOutcome
{
    /// <summary>The room carries no project, or none of the ones it carries is left.</summary>
    CarriesNone,

    /// <summary>Nothing changed column in the room's projects in the last 48 hours and nothing is stuck.</summary>
    Quiet,

    /// <summary>There is a message to queue.</summary>
    Composed,
}

/// <summary>The message a flow report makes, or why there is none.</summary>
/// <param name="Content">The message, set only under <see cref="FlowOutcome.Composed"/>.</param>
public sealed record ComposedFlow(FlowOutcome Outcome, ChatMessageContent? Content = null);

/// <summary>
/// What a room's flow report reads: the velocity of the room's projects, as the velocity route reads it,
/// and the tickets the goose counts as stuck in them. Which projects a room carries is
/// <see cref="ReportPoster.CarriedAsync"/>'s; this takes the period's end and the zone and reads no
/// request, so the route that posts one now and a job that posts them on a schedule cannot disagree.
/// </summary>
public sealed class FlowPoster(
    DbContextOptions<HatchContext> options, ChatLinks links, IServiceScopeFactory scopes, IOptions<HatchOptions> hatch)
{
    /// <summary>The week the mean is over.</summary>
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>How far back a change of column keeps a board from being quiet.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromHours(48);

    /// <summary>
    /// Reads the flow report for the projects <paramref name="carried"/> names, for the
    /// <paramref name="everyHours"/> that end at <paramref name="end"/>, and composes the message. The
    /// velocity is read in a context bounded to those projects, as the report file is: the caller's own
    /// would hide some.
    /// </summary>
    public async Task<ComposedFlow> ComposeAsync(
        IReadOnlyCollection<int> carried, int everyHours, TimeZoneInfo zone, DateTimeOffset end, CancellationToken ct)
    {
        if (carried.Count == 0) return new ComposedFlow(FlowOutcome.CarriesNone);

        var scope = new RequestScope { Current = new VisibleProjects(false, carried.ToHashSet()) };
        await using var bounded = new HatchContext(options, scope);

        var projects = await bounded.Projects.AsNoTracking().OrderBy(p => p.Key).Select(p => new { p.Id, p.Key, p.Name }).ToListAsync(ct);
        if (projects.Count == 0) return new ComposedFlow(FlowOutcome.CarriesNone);

        // As the velocity route reads it: the seven days that end here, from the first ticket's creation if it came later.
        var keys = projects.Select(p => p.Key).ToList();
        var first = await bounded.Issues.AsNoTracking().BoardsOnly()
            .Where(i => keys.Contains(i.Project!.Key))
            .MinAsync(i => (DateTimeOffset?)i.CreatedAt, ct);
        var start = RangeBounds.ClampStart(end - Week, end, first);
        var shipped = await VelocityRead.ReadAsync(bounded, start, end, keys, ct);
        var velocity = VelocityRead.Fold(shipped, start, end, everyHours * 60);

        var stuck = await StuckAsync(carried, ct);

        // Quiet is no move in 48 hours and nothing stuck. With the goose off, only the first half counts.
        var since = end - Quiet;
        var moved = await bounded.IssueEvents.AsNoTracking().BoardsOnly()
            .AnyAsync(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.At >= since && e.At <= end, ct);
        if (!moved && (stuck is null || stuck.Count == 0)) return new ComposedFlow(FlowOutcome.Quiet);

        var content = FlowMessage.Compose(
            projects.Select(p => new ReportMessage.Project(p.Key, p.Name)).ToList(), everyHours, end, zone, velocity, stuck, links.CumulativeFlow(keys));

        return new ComposedFlow(FlowOutcome.Composed, content);
    }

    /// <summary>
    /// The stuck tickets in the carried projects, past the goose's bound, longest stuck first; null where
    /// the goose is not counting. Read in a scope of its own that sees every project: the caller's would
    /// hide a carried project, or a blocker whose absence changes a reason. Nothing is saved.
    /// </summary>
    private async Task<List<FlowStuck>?> StuckAsync(IReadOnlyCollection<int> carried, CancellationToken ct)
    {
        var bound = GooseSettings.StuckBound(hatch.Value);
        if (bound == TimeSpan.Zero) return null;

        await using var child = scopes.CreateAsyncScope();
        child.ServiceProvider.GetRequiredService<RequestScope>().Current = VisibleProjects.Everything;

        var read = await child.ServiceProvider.GetRequiredService<StuckList>().ReadAsync(ct);
        if (read is null) return [];

        var rows = read.Rows
            .Where(r => carried.Contains(r.ProjectId) && read.Now - r.Began >= bound)
            .OrderBy(r => r.Began)
            .ThenBy(r => r.Key, StringComparer.Ordinal)
            .ToList();

        var untitled = rows.Where(r => r.Title is null).Select(r => r.IssueId).ToList();
        var titles = untitled.Count == 0
            ? []
            : await child.ServiceProvider.GetRequiredService<HatchContext>().Issues.AsNoTracking()
                .Where(i => untitled.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Title, ct);

        return rows.Select(r => new FlowStuck(r.Key, r.Title ?? titles.GetValueOrDefault(r.IssueId), r.Reason, read.Now - r.Began)).ToList();
    }
}
