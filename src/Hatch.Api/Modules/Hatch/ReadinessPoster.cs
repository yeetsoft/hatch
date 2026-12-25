using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a room's readiness post reads and says: one message for each project that has something to post,
/// so whatever posts one cannot disagree with another about which projects those are.
/// </summary>
public sealed class ReadinessPoster(
    DbContextOptions<HatchContext> options, ChatLinks links, IActorDirectory actors, TimeProvider time)
{
    /// <summary>
    /// The messages for the projects <paramref name="carried"/> names, in key order, each reading what moved
    /// since <paramref name="since"/> and leaving out the areas <paramref name="leaveOut"/> names with every
    /// area under one. A project with no area left that has a level gets none, so the list may be empty. The
    /// read is made in a context bounded to those projects, as the progress report's is.
    /// </summary>
    public async Task<List<(int ProjectId, ChatMessageContent Content)>> ComposeAsync(
        IReadOnlyCollection<int> carried, string writtenFor, TimeZoneInfo zone, DateTimeOffset since,
        IReadOnlyCollection<long> leaveOut, CancellationToken ct)
    {
        if (carried.Count == 0) return [];

        var scope = new RequestScope { Current = new VisibleProjects(false, carried.ToHashSet()) };
        await using var bounded = new HatchContext(options, scope);

        var read = await ReadinessReads.ReadAsync(bounded, actors, time, null, since, AmbitionChangeBasis.Given, withProposals: false, ct);

        var messages = new List<(int ProjectId, ChatMessageContent Content)>();
        foreach (var project in read.Projects)
        {
            var narrowed = ReadinessMessage.Narrow(project, leaveOut);
            if (!ReadinessMessage.HasSomething(narrowed)) continue;

            messages.Add((project.Id, ReadinessMessage.Compose(
                read with { Projects = [narrowed] }, writtenFor, zone, links.Readiness(project.Key, since))));
        }

        return messages;
    }
}
