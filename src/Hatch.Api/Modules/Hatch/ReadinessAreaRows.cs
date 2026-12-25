using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rows <c>GET /api/readiness/areas</c> answers: one for each area of the projects in scope, narrowed, ordered and paged
/// here in memory, and one for each waiting pitch. The database is read once, by <see cref="ReadinessReads.StandAsync"/>,
/// for every area, so the statements sent do not grow with the areas or with the page asked for.
/// </summary>
internal static class ReadinessAreaRows
{
    /// <summary>The most rows one page holds.</summary>
    internal const int MostPerPage = 200;

    /// <summary>The rows a page holds where <c>limit</c> is left out.</summary>
    internal const int DefaultPerPage = 50;

    internal const string WaitingOnPerson = "waiting-on-person";
    internal const string Climbing = "climbing";
    internal const string WaitingToClimb = "waiting-to-climb";
    internal const string AtRest = "at-rest";
    internal const string HasProposal = "has-proposal";
    internal const string StartedByAgent = "started-by-agent";
    internal const string MuchUsedAtRest = "much-used-at-rest";

    /// <summary>The narrowings <c>filter</c> takes.</summary>
    internal static readonly IReadOnlyList<string> Filters =
        [WaitingOnPerson, Climbing, WaitingToClimb, AtRest, HasProposal, StartedByAgent, MuchUsedAtRest];

    /// <summary>The orderings <c>order</c> takes; the first is the default.</summary>
    internal static readonly IReadOnlyList<string> Orders = ["name", "level", "goal", "cost", "moved"];

    /// <summary>How the caller narrowed, ordered and paged the rows, once <see cref="Refusal"/> has passed it.</summary>
    internal sealed record Ask(
        IReadOnlyList<string> Filters, string? Used, string? Search, string Order, bool Desc, int Offset, int Limit);

    /// <summary>The sentence refusing the arguments, or null where they are all good.</summary>
    internal static string? Refusal(IReadOnlyList<string> filters, string? used, string? order, int offset, int limit)
    {
        var known = string.Join(", ", Filters);
        foreach (var token in filters)
            if (!Filters.Contains(token, StringComparer.OrdinalIgnoreCase))
                return $"filter '{token}' is not one of: {known}";

        if (filters.Contains(MuchUsedAtRest, StringComparer.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(used))
            return $"filter {MuchUsedAtRest} needs used, the name of the number that counts as use";

        if (order is not null && !Orders.Contains(order, StringComparer.OrdinalIgnoreCase))
            return $"order '{order}' is not one of: {string.Join(", ", Orders)}";

        if (offset < 0) return "offset is not below 0";
        if (limit is < 1 or > MostPerPage) return $"limit is from 1 to {MostPerPage}";

        return null;
    }

    /// <summary>One area row with what the narrowings and the orders ask of it, beside the row itself.</summary>
    private sealed record Item(ReadinessRowDto Row, int Index, bool AtRest, decimal? Used);

    internal static ReadinessAreaListDto Page(ReadinessReads.Stood stood, Ask ask)
    {
        var read = stood.Read;
        var filters = ask.Filters.Select(f => f.Trim().ToLowerInvariant()).ToHashSet();
        var used = string.IsNullOrWhiteSpace(ask.Used) ? null : ask.Used.Trim();

        var items = new List<Item>();
        var proposals = new List<ReadinessRowDto>();
        var index = 0;

        foreach (var project in read.Projects)
        {
            var byId = project.Areas.ToDictionary(a => a.Id);
            var started = (project.StartedByAgents ?? [])
                .Where(s => s.AreaId is not null)
                .GroupBy(s => s.AreaId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            var projectItems = project.Areas.Select(area =>
            {
                var heading = area.Level is null;
                var rest = !heading && (area.Climb is null || area.Climb.State == "at_rest");
                var number = used is null
                    ? null
                    : area.Numbers?.FirstOrDefault(n => string.Equals(n.Name, used, StringComparison.OrdinalIgnoreCase))?.Value;
                var moved = heading ? null : stood.History[area.Id].Select(h => (DateTimeOffset?)h.At).LastOrDefault();

                var row = new ReadinessRowDto(
                    "area", area.Id, project.Key, area.ParentId, area.Name,
                    Path: PathOf(area, byId), Heading: heading, Level: area.Level, LevelName: area.LevelName, StageName: area.StageName,
                    Goal: area.Goal is { } g ? new ReadinessRowGoalDto(g.Level, g.LevelName, g.By, g.Met, g.PastDate) : null,
                    Climb: area.Climb, Shaping: area.Shaping,
                    WaitsOn: heading ? null : WaitsOn(area, stood.WaitWhy.GetValueOrDefault(area.Id)),
                    StartedByAgent: started.TryGetValue(area.Id, out var s) ? new ReadinessRowStartDto(s.PitchId, s.Title, s.Key, s.Call, s.At, s.Reason) : null,
                    Numbers: area.Numbers ?? [],
                    Cost: area.Cost is { } c ? new ReadinessCostDto(c.SpentUsd, c.UnpricedSessions) : null,
                    MovedAt: moved,
                    Drafts: DraftsOf(area));

                return new Item(row, index++, rest, number);
            }).ToList();

            // Much used is the top quarter of the project's areas that hold the number, ties at the cutoff in.
            var held = projectItems.Where(i => i.Used is not null).Select(i => i.Used!.Value).OrderDescending().ToList();
            var cutoff = held.Count == 0 ? (decimal?)null : held[(held.Count + 3) / 4 - 1];
            items.AddRange(filters.Contains(MuchUsedAtRest)
                ? projectItems.Select(i => i with { Used = i.AtRest && i.Used is { } u && cutoff is { } c && u >= c ? u : null })
                : projectItems);

            // A project with no ladder names no level, so its pitches carry none.
            var ladderless = project.Ladder is null;
            var waiting = project.Proposals ?? stood.LadderlessPitches.GetValueOrDefault(project.Id) ?? [];
            foreach (var pitch in waiting)
                proposals.Add(new ReadinessRowDto(
                    "proposal", pitch.Id, project.Key, null, pitch.Title,
                    Level: ladderless ? null : pitch.Level, LevelName: ladderless ? null : pitch.LevelName,
                    Proposal: new ReadinessRowProposalDto(pitch.SourceKind, pitch.Source, pitch.Asked, pitch.CreatedAt, pitch.Agents)));
        }

        // A waiting pitch belongs to no area until a yes, so asking for areas with a proposal is asking for the proposals.
        var matched = filters.Contains(HasProposal) ? [] : items.Where(i => Matches(i, filters, ask.Search)).ToList();
        var ordered = Sorted(matched, ask.Order.ToLowerInvariant(), ask.Desc);

        var rows = ordered.Skip(ask.Offset).Take(ask.Limit).Select(i => i.Row).ToList();

        return new ReadinessAreaListDto(read.ReadAt, matched.Count, rows, proposals, ProjectsOf(stood, rows.Concat(proposals)));
    }

    /// <summary>
    /// What a bulk change needs to know of each project with a row in <paramref name="shown"/>, in the read's order. A project
    /// with no ladder carries its id and key alone.
    /// </summary>
    private static List<ReadinessAreaProjectDto> ProjectsOf(ReadinessReads.Stood stood, IEnumerable<ReadinessRowDto> shown)
    {
        var keys = shown.Select(r => r.ProjectKey).ToHashSet();

        return stood.Read.Projects.Where(p => keys.Contains(p.Key)).Select(p =>
        {
            // Only a laddered project is in the standing.
            var standing = stood.Standing.GetValueOrDefault(p.Id);

            return new ReadinessAreaProjectDto(
                p.Id, p.Key, standing?.AreasClimbingAtOnce, standing?.AreasClimbing,
                p.Ladder is null ? null : p.LevelCosts,
                p.Ladder is null ? null : stood.Read.LevelCostDays);
        }).ToList();
    }

    /// <summary>The area's drafted capabilities counted at each level, lowest first, or null where it holds none.</summary>
    private static IReadOnlyList<ReadinessRowDraftDto>? DraftsOf(ReadinessAreaDto area)
    {
        var drafts = area.Capabilities.Where(c => c.Draft)
            .GroupBy(c => c.Level).OrderBy(g => g.Key)
            .Select(g => new ReadinessRowDraftDto(g.Key, g.Count())).ToList();

        return drafts.Count == 0 ? null : drafts;
    }

    /// <summary>The names of the areas above this one, top first, from the areas of its project by id.</summary>
    internal static IReadOnlyList<string> PathOf(ReadinessAreaDto area, Dictionary<long, ReadinessAreaDto> byId)
    {
        var path = new List<string>();
        var seen = new HashSet<long> { area.Id };
        var at = area;
        while (at.ParentId is { } parent && seen.Add(parent) && byId.TryGetValue(parent, out var above))
        {
            path.Insert(0, above.Name);
            at = above;
        }

        return path;
    }

    /// <summary>
    /// Whether the area waits on a person, by the first of these that holds: its climb waits for shaping with no ask filed, or
    /// for a closed issue, or for a playbook row; a capability in its goal's gap waits on a person; its goal's day has passed.
    /// </summary>
    private static ReadinessWaitsOnDto? WaitsOn(ReadinessAreaDto area, string? why)
    {
        if (area.Climb is { State: "waiting" } climb
            && (why is ClimbWait.Closed or ClimbWait.NoRow || (why == ClimbWait.Shaping && area.Shaping is null)))
            return new ReadinessWaitsOnDto("person", climb.Reason ?? "Its climb waits for somebody.");

        if (area.Goal is { } goal && goal.Gap.Any(g => area.Capabilities.Any(c => c.Id == g.CapabilityId && c.WaitsOnPerson)))
            return new ReadinessWaitsOnDto("person", "A question, a hold or a flag on its work waits for somebody.");

        if (area.Goal is { PastDate: true })
            return new ReadinessWaitsOnDto("person", "Its goal's day has passed.");

        return null;
    }

    private static bool Matches(Item item, HashSet<string> filters, string? search)
    {
        var row = item.Row;
        var state = row.Climb?.State;

        if (filters.Contains(WaitingOnPerson) && row.WaitsOn is null) return false;
        if (filters.Contains(Climbing) && state != "climbing") return false;
        if (filters.Contains(WaitingToClimb) && state != "waiting") return false;
        if (filters.Contains(AtRest) && !item.AtRest) return false;
        if (filters.Contains(StartedByAgent) && row.StartedByAgent is null) return false;
        if (filters.Contains(MuchUsedAtRest) && item.Used is null) return false;

        return string.IsNullOrWhiteSpace(search)
            || row.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
            || (row.Path ?? []).Any(n => n.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// By <paramref name="order"/>. The default, <c>name</c>, is the chart's: project key, then the tree. The others put a row
    /// with nothing to compare last, whichever way they run, and break a tie by that same chart order.
    /// </summary>
    private static List<Item> Sorted(List<Item> items, string order, bool desc)
    {
        if (order == "name") return desc ? items.OrderByDescending(i => i.Index).ToList() : items.OrderBy(i => i.Index).ToList();

        var sorted = order switch
        {
            "level" => By(items, i => i.Row.Level, desc),
            "goal" => By(items, i => i.Row.Goal?.Level, desc),
            "cost" => By(items, i => i.Row.Cost?.SpentUsd, desc),
            _ => By(items, i => i.Row.MovedAt, desc),
        };

        return sorted;
    }

    private static List<Item> By<T>(List<Item> items, Func<Item, T?> key, bool desc) where T : struct, IComparable<T>
    {
        var list = items.ToList();
        list.Sort((a, b) =>
        {
            var (x, y) = (key(a), key(b));
            if (x is null != y is null) return x is null ? 1 : -1;

            var compared = x is null ? 0 : x.Value.CompareTo(y!.Value);
            if (desc) compared = -compared;

            return compared != 0 ? compared : a.Index.CompareTo(b.Index);
        });

        return list;
    }
}
