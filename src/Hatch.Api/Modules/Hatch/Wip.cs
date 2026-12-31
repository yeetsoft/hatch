using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which columns are in the WIP section, and how much of one slice of the board
/// they may hold at once - the one place that says which columns count, the way
/// <see cref="Columns"/> is the one place that says which columns the board
/// draws.
///
/// <see cref="EfHatchStatus.IsWip"/> is the stored flag; a column keeps it
/// whatever else is true of it. This is where the flag is narrowed to the
/// columns that actually count - the ones that are neither deferred nor
/// terminal - so a flag stranded on a column that has since become either does
/// not silently hold the limit down.
/// </summary>
public static class Wip
{
    /// <summary>
    /// The section as <c>WipController</c>'s read and the board (HA-88) will
    /// share it: the flagged columns that are neither deferred nor terminal, in
    /// board order, and every slice Hatch knows - <see cref="EfHatchWipLimit.Slices"/>,
    /// always both, in that order - with the limit if one is held.
    /// </summary>
    /// <remarks>
    /// A slice held as a multiple of runners is resolved here only where the
    /// caller hands over what a load needs - the actors, the claims, the
    /// dispatcher and the instant - by the same <see cref="LoadAsync"/> the gate
    /// and the board read, so the number read is the number enforced. Without
    /// them the slice carries the stored multiple as its limit and no runners
    /// counted, and the read reads no tree.
    /// </remarks>
    public static async Task<WipSectionDto> SectionAsync(
        HatchContext db, CancellationToken ct,
        IActorDirectory? actors = null, IssueClaims? claims = null, Dispatch? dispatch = null, DateTimeOffset? now = null)
    {
        var limits = await RowsAsync(db, ct);

        var statusIds = await db.Statuses.AsNoTracking()
            .Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => s.Id)
            .ToListAsync(ct);

        WipSection? load = null;
        if (limits.Values.Any(l => l.PerRunner is not null) && actors is not null && claims is not null && dispatch is not null && now is { } at)
        {
            var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
            var fleet = await dispatch.LiveFleetAsync(ct);
            load = await LoadAsync(db, actors, claims, statuses, at, ct, fleet);
        }

        var slices = EfHatchWipLimit.Slices
            .Select(types =>
            {
                var names = EfHatchPlaybook.SplitTypes(types);
                if (!limits.TryGetValue(types, out var held)) return new WipSliceDto(names, null);
                if (held.PerRunner is null) return new WipSliceDto(names, held.Limit);

                var resolved = load?.Slices.FirstOrDefault(s => string.Join(",", s.Types) == types);
                return new WipSliceDto(names, resolved?.Limit ?? held.Limit, held.PerRunner, resolved?.Runners ?? 0);
            })
            .ToList();

        return new WipSectionDto(statusIds, slices);
    }

    /// <summary>
    /// How full the WIP section is right now, or null only where the board has
    /// never turned WIP on at all: no column left flagged (and neither deferred
    /// nor terminal). A slice with no limit row still comes back, with its own
    /// real load and no limit to gate anything with. Every board caller -
    /// <c>BoardController</c> today, the move gate and the dispatcher's fold
    /// later - reads the answer from here rather than counting for itself.
    /// </summary>
    /// <param name="statuses">
    /// The board's own status list, already loaded by the caller: no second
    /// query, and the same entities <see cref="Columns.Target"/> is asked about.
    /// </param>
    /// <param name="now">
    /// The instant every claim on the board is judged against. Callers that also
    /// draw claims elsewhere in the same request should read it once and pass
    /// that same value here, so a card drawn as claimed and the load's
    /// claimed-inbound part agree.
    /// </param>
    /// <param name="fleet">
    /// What every live runner declares, as <see cref="Dispatch.LiveFleetAsync"/> reads it, or
    /// what a <see cref="ScanLoad"/> already holds. Parked work is judged against these
    /// declarations alone - never by running a runner's scan, which folds on a full
    /// WIP slice and so would depend on the load it is part of. Empty parks nothing
    /// for want of a runner.
    /// </param>
    /// <param name="family">
    /// The tree's own structure, if the caller has read one. Read here, from
    /// <paramref name="tree"/>, with no statement of its own, where none is given.
    /// </param>
    public static async Task<WipSection?> LoadAsync(
        HatchContext db, IActorDirectory actors, IssueClaims claims, List<EfHatchStatus> statuses, DateTimeOffset now,
        CancellationToken ct, IReadOnlyList<RunnerDeclaration> fleet, PriorityTree? tree = null, FamilyGate? family = null)
    {
        var section = statuses
            .Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => s.Id)
            .ToList();

        if (section.Count == 0) return null;

        var limits = await RowsAsync(db, ct);

        var sectionIds = section.ToHashSet();
        var feeders = statuses
            .Where(s => !sectionIds.Contains(s.Id) && Columns.Target(statuses, s) is { } target && sectionIds.Contains(target.Id))
            .Select(s => s.Id)
            .ToHashSet();

        var sliceTypes = EfHatchWipLimit.Slices
            .Select(EfHatchPlaybook.SplitTypes)
            .ToList();
        var everyType = sliceTypes.SelectMany(t => t).ToHashSet();

        // Every project, not the caller's: the limit is the house's, and a
        // count that left out a hidden project's cards would let a scoped
        // caller push past it. Only counts leave this method.
        tree ??= await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        family ??= await FamilyGate.ForAsync(db, actors, statuses, ct, tree, structureOnly: true);

        var rows = new List<(long Id, int StatusId, string Type, ClaimSnapshot? Claim)>();
        var parents = new Dictionary<long, long?>();
        foreach (var id in tree.OrderedIds)
        {
            if (!tree.TryGetFamily(id, out var row)) continue;

            parents[id] = row.ParentId;

            // A work ticket is counted by its shape, so the row carries the type it runs as.
            var type = IssueTypeKinds.RunsAs(row.Type, tree.HasChildren(id));
            if (everyType.Contains(type) && (sectionIds.Contains(row.StatusId) || feeders.Contains(row.StatusId)))
                rows.Add((id, row.StatusId, type, tree.Claim(id)));
        }

        var reach = await FleetReach.ReadAsync(db, fleet, statuses, tree, ct);
        var parked = await ParkedAsync(db, claims, statuses, now, ct, reach, tree, family, parents);

        var slices = new List<WipSlice>();
        foreach (var types in sliceTypes)
        {
            var typeSet = types.ToHashSet();
            var ofType = rows.Where(r => typeSet.Contains(r.Type)).ToList();

            // An effectively-paused row - its own level or inherited - or a
            // row in a paused project frees the slot it would otherwise hold:
            // a pause is a person setting work aside, not the section's
            // business to keep room for.
            var unparked = ofType
                .Where(r => (sectionIds.Contains(r.StatusId) || claims.IsLive(r.Claim, now))
                    && tree.Effective(r.Id).Level != PriorityLevels.Paused
                    && tree.ProjectLevel(r.Id) != ProjectPriorities.Paused)
                .Select(r => r.Id)
                .ToHashSet();

            // Parked work frees its slot too, the way a pause does: it waits on
            // a person or on a runner nobody has, and nothing here can move it.
            // Dropped before the line-of-the-tree rule below, so a parked
            // parent's counted child becomes its line's root.
            var counted = unparked.Where(id => parked(id) is null).ToHashSet();

            // A line of the tree costs the section one slot: where an ancestor
            // and a descendant are both counted, only the family's root - the
            // one with no further counted ancestor - is charged against the
            // limit.
            var familyRoots = counted.Where(id => !HasAncestorIn(id, counted, parents)).ToHashSet();

            // The slots this slice gave back: the parked issues the load would
            // have charged - the roots of its old line of the tree, parked or
            // not - so load + parked is the old load, bar a parked root whose
            // own counted descendant keeps the line.
            var parkedRoots = unparked
                .Where(id => parked(id) is not null && !HasAncestorIn(id, unparked, parents))
                .Select(id => (Id: id, Why: parked(id)!))
                .OrderBy(p => Dispatch.TierRank(tree.Effective(p.Id).Level, tree.ProjectLevel(p.Id)))
                .ThenBy(p => tree.Health(p.Id)?.Rank ?? 0)
                .ThenBy(p => p.Id)
                .ToList();

            var claimedInbound = ofType.Count(r =>
                !sectionIds.Contains(r.StatusId) && familyRoots.Contains(r.Id));

            int? limit = null;
            int? perRunner = null;
            int? runners = null;
            if (limits.TryGetValue(string.Join(",", types), out var held))
            {
                limit = held.Limit;
                perRunner = held.PerRunner;

                // A multiple of runners is resolved here, once, so the board, the
                // gate and the dispatcher all hold the slice to the same number.
                // At least one runner is assumed: with none to count, the multiple
                // itself is the limit, rather than a limit of nothing.
                if (perRunner is { } multiple)
                {
                    runners = reach.CountRunners(counted);
                    limit = multiple * Math.Max(1, runners.Value);
                }
            }

            slices.Add(new WipSlice(types, limit, counted, familyRoots.Count, claimedInbound, parents, parkedRoots, perRunner, runners));
        }

        return new WipSection(section, slices, tree.HasChildren);
    }

    /// <summary>Why a parked issue is parked, when a person's own hand is on it: it is human work, its own or inherited.</summary>
    public const string WhyHumanWork = "it is human work";

    /// <summary>Why a parked issue is parked: a person's hold, a stall the board never resumes, or as many let-gos in a row as its resume limit.</summary>
    public const string WhyHeld = "held for a person";

    /// <summary>Why a parked issue is parked: an open question holds it at <c>hold</c>, or it is flagged dangerous and has any open question.</summary>
    public const string WhyQuestion = "an open question holds it";

    /// <summary>Why a parked issue is parked: no live runner could take it, even an idle one.</summary>
    public const string WhyNoRunner = "no live runner can take it";

    /// <summary>Why a parked issue is parked: it has open children, and every one of them is parked.</summary>
    public const string WhyChildren = "every open child is exempt";

    /// <summary>
    /// What the live fleet declares, read once for a load: the runners that
    /// refuse nothing, and - only where one of them judges its <c>has</c> - what
    /// each project's repositories and dependency files need. Asked two things
    /// of an issue: whether no runner can take it (<see cref="WhyNoRunner"/>), and
    /// how many runners could (<see cref="CountRunners"/>) - the one test, the
    /// dispatcher's own rules called rather than copied.
    /// </summary>
    internal sealed class FleetReach
    {
        private readonly IReadOnlyList<RunnerDeclaration> _live;
        private readonly IReadOnlyDictionary<int, DependencyRequirement> _requirements;
        private readonly Dictionary<int, EfHatchStatus> _statusById;
        private readonly PriorityTree _tree;
        private static readonly DependencyRequirement EmptyRequirement = new(null, []);

        private FleetReach(
            IReadOnlyList<RunnerDeclaration> live, IReadOnlyDictionary<int, DependencyRequirement> requirements,
            Dictionary<int, EfHatchStatus> statusById, PriorityTree tree)
        {
            _live = live;
            _requirements = requirements;
            _statusById = statusById;
            _tree = tree;
        }

        /// <summary>The runner test: only a fleet that refuses nothing is asked.</summary>
        public static async Task<FleetReach> ReadAsync(
            HatchContext db, IReadOnlyList<RunnerDeclaration> fleet, List<EfHatchStatus> statuses, PriorityTree tree, CancellationToken ct)
        {
            var live = fleet.Where(d => d.Refusal is null).ToList();
            var requirements = new Dictionary<int, DependencyRequirement>();
            if (live.Any(d => d.Has.Judged))
            {
                var repositories = await db.ProjectRepositories.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                    .OrderBy(r => r.SortOrder).ThenBy(r => r.Id)
                    .Select(r => new { r.ProjectId, r.Canonical, r.BaseBranch })
                    .ToListAsync(ct);
                var files = await db.DependencyFiles.AsNoTracking().ToListAsync(ct);

                foreach (var project in repositories.GroupBy(r => r.ProjectId))
                    requirements[project.Key] = DependencyRequirement.From(project.Select(r => (r.Canonical, r.BaseBranch)).ToList(), files);
            }

            return new FleetReach(live, requirements, statuses.ToDictionary(s => s.Id), tree);
        }

        /// <summary>
        /// Whether a runner lacks what this issue needs: the issue omits it, it
        /// lacks a required tag, or it lacks a dependency the project needs.
        /// Returns the test for one issue, so what depends only on the issue is
        /// worked out once.
        /// </summary>
        private Func<RunnerDeclaration, bool> Lacks(long id, (long? ParentId, string Type, string Key, int StatusId, int ProjectId, Guid? StartedBy) row)
        {
            var omitted = _tree.EffectiveOmittedRunners(id).Select(o => o.Runner).ToHashSet(StringComparer.Ordinal);
            var tags = _tree.EffectiveRunnerTags(id).All;
            var required = _statusById.TryGetValue(row.StatusId, out var column) ? Dispatch.RequiredTags(tags, column) : tags;
            var requirement = _requirements.GetValueOrDefault(row.ProjectId) ?? EmptyRequirement;

            return d => omitted.Contains(d.Name) || Dispatch.LacksTags(required, d.Tags) || Dispatch.LacksNeeds(d.Has, requirement);
        }

        /// <summary>Whether a live fleet exists and not one runner in it can take the issue, even an idle one.</summary>
        public bool NoRunnerCanTake(long id, (long? ParentId, string Type, string Key, int StatusId, int ProjectId, Guid? StartedBy) row)
        {
            if (_live.Count == 0) return false;

            var lacks = Lacks(id, row);
            return _live.All(lacks);
        }

        /// <summary>
        /// How many runners could take at least one of these issues, when free:
        /// a live claim does not exclude one. A runner is its name, so a runner's
        /// beat and its sessions are one. It is bound to a project only where its
        /// declaration names the issue's project, exactly as the dispatcher's
        /// project fold reads it. <paramref name="among"/>, where given, keeps only the
        /// runners of those names: the WIP report asks it of the runners that were not
        /// gone at a past instant.
        /// </summary>
        public int CountRunners(IEnumerable<long> candidates, IReadOnlySet<string>? among = null)
        {
            if (_live.Count == 0) return 0;

            var work = new List<(string Project, Func<RunnerDeclaration, bool> Lacks)>();
            foreach (var id in candidates)
            {
                if (!_tree.TryGetFamily(id, out var row)) continue;

                IssueKey.TryParse(row.Key, out var project, out _);
                work.Add((project, Lacks(id, row)));
            }

            return _live
                .Where(d => among is null || among.Contains(d.Name))
                .GroupBy(d => d.Name, StringComparer.Ordinal)
                .Count(runner => runner.Any(d =>
                    work.Any(w => (d.Projects.Count == 0 || d.Projects.Contains(w.Project)) && !w.Lacks(d))));
        }
    }

    /// <summary>
    /// Which issues are parked, read once for the load: the first reason that
    /// applies to each, in the order <see cref="WhyHumanWork"/>, <see cref="WhyHeld"/>,
    /// <see cref="WhyQuestion"/>, <see cref="WhyNoRunner"/>, <see cref="WhyChildren"/>;
    /// null for an issue that is not. Every rule is the dispatcher's own, called
    /// rather than copied - <see cref="Dispatch.StalledFold"/>, <see cref="Dispatch.QuestionParks"/>,
    /// <see cref="Dispatch.RequiredTags"/> with <see cref="Dispatch.LacksTags"/>, and
    /// <see cref="Dispatch.LacksNeeds"/> - judged off the tree and the fleet's
    /// declarations, never by running a scan.
    /// </summary>
    /// <remarks>
    /// An issue that holds a live claim, or has one anywhere under it, is never
    /// parked: a runner is on it. The statements it may add are fixed: the let-go
    /// trail of the issues stalled past the resume window, and, only where a
    /// live runner judges its <c>has</c>, the repositories and dependency files.
    /// </remarks>
    private static async Task<Func<long, string?>> ParkedAsync(
        HatchContext db, IssueClaims claims, List<EfHatchStatus> statuses, DateTimeOffset now, CancellationToken ct,
        FleetReach reach, PriorityTree tree, FamilyGate family, IReadOnlyDictionary<long, long?> parents)
    {
        var claimedLine = ClaimedLine(claims, tree, parents, now);
        var ownReason = await OwnReasonsAsync(db, claims, now, reach, tree, ct);

        var judged = new Dictionary<long, string?>();
        var visiting = new HashSet<long>();

        string? Judge(long id)
        {
            if (judged.TryGetValue(id, out var known)) return known;
            if (!tree.TryGetFamily(id, out var row)) return null;
            if (!visiting.Add(id)) return null;

            string? why = null;
            if (!claimedLine.Contains(id))
            {
                why = ownReason(id);
                if (why is null)
                {
                    var open = IssueTypeKinds.RunsChildren(row.Type, family.Children(id).Count > 0) ? family.EpicOpenChildren(id, statuses) : family.OpenWorkChildren(id);
                    if (open.Count > 0 && open.All(child => Judge(child) is not null)) why = WhyChildren;
                }
            }

            visiting.Remove(id);
            return judged[id] = why;
        }

        return Judge;
    }

    /// <summary>
    /// Every id with a live claim, and every ancestor of one: a runner is on the issue or on
    /// something under it, so it is neither parked nor stuck.
    /// </summary>
    internal static HashSet<long> ClaimedLine(
        IssueClaims claims, PriorityTree tree, IReadOnlyDictionary<long, long?> parents, DateTimeOffset now)
    {
        var claimedLine = new HashSet<long>();
        foreach (var id in tree.OrderedIds)
        {
            if (!claims.IsLive(tree.Claim(id), now)) continue;

            var at = (long?)id;
            while (at is { } a && claimedLine.Add(a))
                at = parents.GetValueOrDefault(a);
        }

        return claimedLine;
    }

    /// <summary>
    /// The first of an issue's own reasons to be parked - <see cref="WhyHumanWork"/>,
    /// <see cref="WhyHeld"/>, <see cref="WhyQuestion"/>, <see cref="WhyNoRunner"/> - or null,
    /// and null for an id the tree has none for. It takes no account of claims or children.
    /// The one statement it may add is the let-go trail of the issues stalled past the resume window.
    /// </summary>
    internal static async Task<Func<long, string?>> OwnReasonsAsync(
        HatchContext db, IssueClaims claims, DateTimeOffset now, FleetReach reach, PriorityTree tree, CancellationToken ct)
    {
        // Held for a person: a hold, or a stall that never resumes, or has
        // stalled as many times as the board lets it. The let-go trail is read
        // only for the issues stalled past their resume window, where it matters.
        var resumeSeconds = claims.StallResumeSeconds;
        var pastWindow = new List<long>();
        foreach (var id in tree.OrderedIds)
        {
            var (held, stalledAt, _) = tree.Stall(id);
            if (!held && resumeSeconds > 0 && stalledAt is { } at && now - at >= TimeSpan.FromSeconds(resumeSeconds))
                pastWindow.Add(id);
        }

        var letGo = pastWindow.Count == 0
            ? new Dictionary<long, int>()
            : await LetGo.CountsAsync(db, pastWindow, ct, ignoreFilters: true);

        var heldForPerson = new HashSet<long>();
        foreach (var id in tree.OrderedIds)
        {
            var (held, stalledAt, stalledWhy) = tree.Stall(id);
            if (!held && stalledAt is null) continue;

            if (Dispatch.StalledFold(held, stalledAt, stalledWhy, letGo.GetValueOrDefault(id), resumeSeconds, claims.StallResumeLimit, now)?.Kind == BlockedKinds.Person)
                heldForPerson.Add(id);
        }

        return id =>
        {
            if (!tree.TryGetFamily(id, out var row)) return null;
            if (tree.EffectiveHumanWork(id).Human) return WhyHumanWork;
            if (heldForPerson.Contains(id)) return WhyHeld;
            if (Dispatch.QuestionParks(tree.EffectiveQuestion(id), tree.EffectiveDangerous(id).Reason is not null)) return WhyQuestion;
            if (reach.NoRunnerCanTake(id, row)) return WhyNoRunner;
            return null;
        };
    }

    internal static async Task<Dictionary<string, (int Limit, int? PerRunner)>> RowsAsync(HatchContext db, CancellationToken ct) =>
        await db.WipLimits.AsNoTracking().ToDictionaryAsync(w => w.Types, w => (w.Limit, w.PerRunner), ct);

    /// <summary>
    /// Whether any ancestor of <paramref name="id"/> is in <paramref name="set"/> -
    /// the walk that makes a line of the tree one unit rather than one per
    /// counted node on it, the same seen-guarded climb
    /// <see cref="ClaimLineage.Holder"/> makes to find a live claim above.
    /// </summary>
    internal static bool HasAncestorIn(long id, IReadOnlySet<long> set, IReadOnlyDictionary<long, long?> parents)
    {
        var seen = new HashSet<long> { id };
        var at = parents.GetValueOrDefault(id);
        while (at is { } pid && seen.Add(pid))
        {
            if (set.Contains(pid)) return true;
            at = parents.GetValueOrDefault(pid);
        }

        return false;
    }

    /// <summary>
    /// The sentence a refusal or an override names - "the WIP section is full -
    /// 2 of 2 stories, bugs, and work tickets are in it" - built once here from
    /// a slice's own types (<see cref="TypeWords.Slice"/>), so no caller spells
    /// a type name. The dispatcher's fold (HA-90) shares it and adds its own tail.
    /// A slice held as a multiple of runners ends the clause with what it was
    /// resolved from, <c>(3 × 10 runners)</c>.
    /// </summary>
    public static string Sentence(int load, int limit, IReadOnlyList<string> types, int? perRunner = null, int? runners = null) =>
        $"the WIP section is full - {load} of {limit} {TypeWords.Slice(types)} are in it"
        + (perRunner is { } multiple && runners is { } count ? $" ({multiple} × {count} {(count == 1 ? "runner" : "runners")})" : "");

    /// <summary>
    /// The sentence an epic's own limit refuses or overrides with - "E is at
    /// its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section" -
    /// built once here the way <see cref="Sentence"/> is, so the gate's 409
    /// and the dispatcher's fold (HA-112) never spell the epic's numbers
    /// twice. The fold adds its own tail, as it does to <see cref="Sentence"/>.
    /// </summary>
    public static string EpicSentence(string epicKey, int load, int limit, IReadOnlyList<string> types) =>
        $"{epicKey} is at its limit - {load} of {limit} of its {TypeWords.Slice(types)} {(load == 1 ? "is" : "are")} in the WIP section";

    /// <summary>
    /// Reads what each limited project owes onto <paramref name="section"/>, once:
    /// a second call keeps the first answer. Kept out of <see cref="LoadAsync"/>
    /// because the board calls that too and reads the count itself. Reads no
    /// projects table: the limits come from the tree, see <c>limitsFromTree</c>.
    /// </summary>
    /// <param name="tree">Any tree over every project - <see cref="PriorityTree.ForAsync"/> with filters ignored, as the scan builds, or <see cref="PriorityTree.ForReaderAsync"/>. The count uses only its statuses, waiting-on, pre-approval, children and what is parked, which are the same in both.</param>
    public static async Task ReadDecisionsAsync(HatchContext db, WipSection section, PriorityTree tree, CancellationToken ct) =>
        section.Decisions ??= await DecisionsOwed.ReadAsync(db, tree, ct, limitsFromTree: true);

    /// <summary>
    /// The sentence a project's decisions limit refuses or folds with - "HA owes
    /// 6 of 6 decisions - answer the questions on HA-12 and HA-30, or approve
    /// the pull requests on HA-40, first" - and the keys it names, built once
    /// here so the gate's 409 and the dispatcher's fold never word it twice.
    /// At most <see cref="MostKeysNamed"/> keys across both lists, then "and N
    /// more"; a list with none is left out, and a key that waits twice is named
    /// once.
    /// </summary>
    public static (string Sentence, IReadOnlyList<string> Keys) DecisionsSentence(DecisionsOwed.ProjectDecisions d)
    {
        var questions = d.Questions.Distinct().ToList();
        var pullRequests = d.PullRequests.Distinct().ToList();

        var room = MostKeysNamed;
        var namedQuestions = questions.Take(room).ToList();
        room -= namedQuestions.Count;
        var namedPullRequests = pullRequests.Take(room).ToList();
        var more = questions.Count - namedQuestions.Count + pullRequests.Count - namedPullRequests.Count;

        // "and N more" closes the last half named, so the sentence still ends on its key list.
        var halves = new List<string>();
        if (namedQuestions.Count > 0)
            halves.Add($"answer the questions on {JoinKeys(namedQuestions, namedPullRequests.Count == 0 ? more : 0)}");
        if (namedPullRequests.Count > 0)
            halves.Add($"approve the pull requests on {JoinKeys(namedPullRequests, more)}");

        var what = string.Join(", or ", halves);
        var sentence = $"{d.ProjectKey} owes {d.Owed} of {d.Limit} decisions - {what}, first";
        return (sentence, namedQuestions.Concat(namedPullRequests).ToList());
    }

    /// <summary>The most issue keys <see cref="DecisionsSentence"/> names across both lists.</summary>
    public const int MostKeysNamed = 5;

    private static string JoinKeys(IReadOnlyList<string> keys, int more)
    {
        if (more > 0) return $"{string.Join(", ", keys)} and {more} more";
        return keys.Count == 1 ? keys[0] : $"{string.Join(", ", keys.Take(keys.Count - 1))} and {keys[^1]}";
    }

    /// <summary>
    /// Every epic a move or a fold needs the limit of, read once over the
    /// distinct non-null parent ids a caller hands in - a memoizable, bulk-safe
    /// counterpart to <see cref="LoadAsync"/>'s own board-wide reads. A parent
    /// id that is not an epic is simply absent, so a story's story parent (a
    /// task's story) never looks like an epic with a limit - and so is an epic
    /// whose <c>WipLimit</c> is null, which has no limit of its own.
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, EpicLimit>> EpicsAsync(
        HatchContext db, IEnumerable<long?> parentIds, CancellationToken ct)
    {
        var ids = parentIds.Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<long, EpicLimit>();

        var runsChildren = IssueTypeKinds.RunsChildrenTypes;
        // An epic's limit is the same number whoever asks.
        var rows = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(i => ids.Contains(i.Id) && runsChildren.Contains(i.Type) && i.WipLimit != null)
            .Select(i => new { i.Id, i.Project!.Key, i.Number, i.WipLimit })
            .ToListAsync(ct);

        return rows.ToDictionary(
            r => r.Id,
            r => new EpicLimit(r.Id, IssueKey.Format(r.Key, r.Number), r.WipLimit!.Value));
    }

    /// <summary>
    /// The same answer as <see cref="EpicsAsync"/>, read from a tree already in
    /// hand rather than a second query over <c>Issues</c> - for a caller that
    /// built one for the pass anyway, such as <see cref="Dispatch.ScanAsync"/>.
    /// </summary>
    public static IReadOnlyDictionary<long, EpicLimit> Epics(PriorityTree tree, IEnumerable<long?> parentIds)
    {
        var result = new Dictionary<long, EpicLimit>();
        foreach (var id in parentIds.Where(id => id is not null).Select(id => id!.Value).Distinct())
            if (tree.Epic(id) is { } epic) result[id] = epic;

        return result;
    }
}

/// <summary>An epic's own limit, as <see cref="Wip.EpicsAsync"/> reads it for an epic that has one - the key for the sentence, the limit for the gate and the fold.</summary>
public sealed record EpicLimit(long Id, string Key, int Limit);

/// <summary>
/// One reading of the WIP section, as <see cref="Wip.LoadAsync"/> takes it: the
/// section's columns, and every slice Hatch knows, each with its own limit,
/// load and claimed-inbound count. Callers ask it questions rather than
/// re-deriving any of this - <see cref="Inside"/> and <see cref="SliceFor"/>
/// exist so the move gate (HA-89) and the dispatcher's fold (HA-90) never work
/// out the section or the types for themselves.
/// </summary>
public sealed class WipSection
{
    private readonly IReadOnlySet<int> _section;
    private readonly Func<long, bool> _hasChildren;

    internal WipSection(IReadOnlyList<int> statusIds, IReadOnlyList<WipSlice> slices, Func<long, bool> hasChildren)
    {
        _hasChildren = hasChildren;
        StatusIds = statusIds;
        Slices = slices;
        _section = statusIds.ToHashSet();
    }

    public IReadOnlyList<int> StatusIds { get; }
    public IReadOnlyList<WipSlice> Slices { get; }

    /// <summary>
    /// What each project with a decisions limit owes, by project id - null until
    /// <see cref="Wip.ReadDecisionsAsync"/> reads it. Kept apart from the
    /// section's own load on purpose: the board reads the count itself, and
    /// only the move gate and the dispatcher's fold want it here.
    /// </summary>
    internal IReadOnlyDictionary<int, DecisionsOwed.ProjectDecisions>? Decisions { get; set; }

    /// <summary>
    /// Whether a project's decisions limit holds an issue of this type out of
    /// the section: the issue counts as a story does, and the project owes as
    /// many decisions as its limit. False where <see cref="Decisions"/> was
    /// never read, so a caller that did not ask is never held.
    /// </summary>
    internal bool HoldsForDecisions(long id, string type, int projectId, out DecisionsOwed.ProjectDecisions decisions)
    {
        decisions = null!;
        if (Decisions is null || !Decisions.TryGetValue(projectId, out var found)) return false;
        if (!found.AtLimit || SliceFor(id, type) is not { } slice || !slice.Counts("story")) return false;

        decisions = found;
        return true;
    }

    /// <summary>Whether a column counts towards the section - <see cref="StatusIds"/>, as a set.</summary>
    public bool Inside(int statusId) => _section.Contains(statusId);

    /// <summary>
    /// The slice that counts this issue, or null for one no slice counts (a task). A
    /// <c>work</c> ticket is chosen by its shape (<see cref="IssueTypeKinds.RunsAs"/>):
    /// the epic slice with children, the story-and-bug slice with none. An id the tree
    /// does not hold - a ticket being filed - has none.
    /// </summary>
    public WipSlice? SliceFor(long id, string type)
    {
        var runsAs = IssueTypeKinds.RunsAs(type, _hasChildren(id));
        return Slices.FirstOrDefault(s => s.Counts(runsAs));
    }

    /// <summary>
    /// The load under one epic - its direct stories and bugs the section
    /// counts - asked of the one slice <see cref="EfHatchWipLimit.StoriesAndBugs"/>
    /// names, always the first of <see cref="EfHatchWipLimit.Slices"/>. HA-112's
    /// own question, answered from the same rows the section-wide slice already
    /// holds: no second query, and no new column.
    /// </summary>
    public int LoadUnder(long epicId) => Slices.First(s => s.Counts("story")).LoadUnder(epicId);

    /// <summary>The issues behind <see cref="LoadUnder"/>, less <paramref name="exceptId"/> - see <see cref="WipSlice.CountedUnder"/>.</summary>
    public IReadOnlyList<long> CountedUnder(long epicId, long exceptId) =>
        Slices.First(s => s.Counts("story")).CountedUnder(epicId, exceptId);

    /// <summary>The section as the board's <c>wip</c> block says it - see <see cref="WipSlice.ToDto"/> for <paramref name="visible"/>.</summary>
    public WipDto ToDto(IReadOnlyDictionary<long, (string Key, string Title)>? visible = null) =>
        new(StatusIds, Slices.Select(s => s.ToDto(visible)).ToList());
}

/// <summary>
/// One slice of the WIP section: the types it counts, its limit (or null for
/// none), and which issues are its load right now.
/// </summary>
public sealed class WipSlice
{
    private readonly IReadOnlySet<string> _types;
    private readonly IReadOnlySet<long> _counted;
    private readonly IReadOnlyDictionary<long, long?> _parents;

    internal WipSlice(
        IReadOnlyList<string> types, int? limit, IReadOnlySet<long> counted,
        int load, int claimedInbound, IReadOnlyDictionary<long, long?> parents,
        IReadOnlyList<(long Id, string Why)>? parked = null, int? perRunner = null, int? runners = null)
    {
        ParkedIssues = parked ?? [];
        PerRunner = perRunner;
        Runners = runners;
        Types = types;
        Limit = limit;
        Load = load;
        ClaimedInbound = claimedInbound;
        _types = types.ToHashSet();
        _counted = counted;
        _parents = parents;
    }

    public IReadOnlyList<string> Types { get; }
    public int? Limit { get; }

    /// <summary>The multiple of runners <see cref="Limit"/> was resolved from, or null where it is a fixed number.</summary>
    public int? PerRunner { get; }

    /// <summary>How many live runners <see cref="PerRunner"/> was resolved against; null where there is no multiple.</summary>
    public int? Runners { get; }

    public int Load { get; }
    public int ClaimedInbound { get; }

    /// <summary>
    /// The parked issues this slice gave their slots back for, in queue order -
    /// tier, rank, id - each with the first reason that applies. One per line of
    /// the tree: a parked issue under a counted ancestor held no slot of its own and is not listed.
    /// </summary>
    public IReadOnlyList<(long Id, string Why)> ParkedIssues { get; }

    /// <summary>How many issues <see cref="ParkedIssues"/> holds.</summary>
    public int Parked => ParkedIssues.Count;

    /// <summary>Whether an issue type counts towards this slice - <see cref="Types"/>, as a set.</summary>
    public bool Counts(string type) => _types.Contains(type);

    /// <summary>
    /// Whether this issue is counted against <see cref="Load"/>: directly - in
    /// the section, or outside it and holding a live claim whose next column is
    /// in the section - or because a line of the tree costs the section one
    /// slot and an ancestor of this issue is counted, directly or (within one
    /// request) by <paramref name="alsoAdmitted"/>, the moves a batch has
    /// already let through but not yet saved.
    /// </summary>
    public bool Counted(EfHatchIssue issue, IReadOnlyCollection<long>? alsoAdmitted = null) =>
        _counted.Contains(issue.Id)
        || Wip.HasAncestorIn(issue.Id, _counted, _parents)
        || (alsoAdmitted is { Count: > 0 } && Wip.HasAncestorIn(issue.Id, alsoAdmitted.ToHashSet(), _parents));

    /// <summary>
    /// How many of this slice's counted issues are this epic's direct children -
    /// the load HA-112 holds an epic's own limit against. Direct children only,
    /// by construction: <see cref="_parents"/> holds one level, so a bug under
    /// a story under the epic carries the story's id, never the epic's.
    /// </summary>
    public int LoadUnder(long epicId) => _counted.Count(id => _parents.GetValueOrDefault(id) == epicId);

    /// <summary>
    /// The ids behind <see cref="LoadUnder"/>, sorted, less <paramref name="exceptId"/> -
    /// the epic's other counted children, any one of which leaving frees a slot
    /// under its limit.
    /// </summary>
    public IReadOnlyList<long> CountedUnder(long epicId, long exceptId) =>
        _counted.Where(id => id != exceptId && _parents.GetValueOrDefault(id) == epicId).Order().ToList();

    /// <summary>
    /// The family roots <see cref="Load"/> is made of, less the one this issue
    /// is itself charged to, sorted: the issues any one of which leaving frees
    /// a slot for it. Roots only, since a counted descendant of a root takes no
    /// slot of its own and its leaving frees nothing. The root this issue is
    /// charged to is the topmost counted id on its own line, this issue
    /// included - the one <see cref="Counted"/> makes the fold subtract.
    /// </summary>
    public IReadOnlyList<long> Holders(EfHatchIssue issue)
    {
        long? own = null;
        var seen = new HashSet<long>();
        long? at = issue.Id;
        while (at is { } id && seen.Add(id))
        {
            if (_counted.Contains(id)) own = id;
            at = _parents.GetValueOrDefault(id);
        }

        return _counted
            .Where(id => id != own && !Wip.HasAncestorIn(id, _counted, _parents))
            .Order().ToList();
    }

    /// <summary>
    /// The slice as the board's <c>wip</c> block says it. <paramref name="visible"/> maps an id to the key and
    /// title of each card the reader may see: the count is the whole house's, the list leaves out the rest.
    /// </summary>
    public WipSliceLoadDto ToDto(IReadOnlyDictionary<long, (string Key, string Title)>? visible = null) => new(
        Types, Limit, Load, ClaimedInbound, Parked,
        ParkedIssues
            .Where(p => visible is not null && visible.ContainsKey(p.Id))
            .Select(p => new ParkedIssueDto(visible![p.Id].Key, visible[p.Id].Title, p.Why))
            .ToList(),
        PerRunner, Runners);
}
