using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every project's merge train as one answer: <see cref="Dispatch.ReadTrainsAsync"/>'s walk, the
/// runners' election, and the trunk, arrival and last words around them. <see cref="TrainsController"/>
/// calls <see cref="BuildAsync"/>; the rest are pure functions of what the walk read, so a test can
/// say each state, mover and lamp without a database.
/// </summary>
/// <remarks>
/// <para>A state is decided from the judge's kind and <see cref="MergeWork.Judgement.Reason"/>, never from the
/// words of a sentence. The sentence is the board's own, from the same function the work queue
/// calls, so the two cannot differ.</para>
/// </remarks>
internal static class TrainsRead
{
    /// <summary>How many of a project's newest closed tickets are looked through for its last arrival.</summary>
    internal const int ArrivalLookBack = 20;

    // ---- The pure parts ----

    /// <summary>
    /// One of <see cref="TrainStates"/>, for a row the judge answered <paramref name="kind"/> and
    /// <paramref name="reason"/> about, at <paramref name="slot"/>.
    /// </summary>
    internal static string StateOf(string kind, string reason, Dispatch.TrainSlot slot)
    {
        switch (kind)
        {
            case WorkKinds.Pushback:
                return TrainStates.GoingBack;
            case WorkKinds.Hold:
                return reason is MergeReasons.TrunkBuild or MergeReasons.TrunkFailing ? TrainStates.HeldTrunk : TrainStates.HeldPerson;
        }

        if (!slot.IsHead) return TrainStates.InLine;

        return kind switch
        {
            WorkKinds.Merge => TrainStates.Ready,
            WorkKinds.Update => TrainStates.BringingCurrent,
            _ => TrainStates.WaitingOnChecks,
        };
    }

    /// <summary>
    /// Who moves a row next: one or two of <see cref="TrainMovers"/>, with the words to call each.
    /// </summary>
    /// <param name="driver">The elected driver's name, or null where there is none.</param>
    /// <param name="standing">Whether the project's lamp is standing, so its head waits on nobody.</param>
    /// <param name="fixKey">The ticket a failing trunk names as its fix.</param>
    internal static IReadOnlyList<TrainMoverDto> MoversOf(
        string kind, string reason, Dispatch.TrainSlot slot, string? driver, bool standing, string? fixKey)
    {
        switch (kind)
        {
            case WorkKinds.Pushback:
                return [driver is null ? Nobody : Driver(driver)];
            case WorkKinds.Hold when reason is MergeReasons.TrunkBuild or MergeReasons.TrunkFailing:
                return fixKey is null ? [Forge] : [Ticket(fixKey), Forge];
            case WorkKinds.Hold:
                return [new TrainMoverDto(TrainMovers.Person, "a person")];
        }

        var waits = Waiter(reason);

        if (!slot.IsHead)
        {
            var turn = new TrainMoverDto(TrainMovers.Turn, $"its turn behind {slot.HeadKey}");
            return kind == WorkKinds.Pending && waits is not null ? [turn, waits] : [turn];
        }

        if (driver is null || standing) return [Nobody];

        return kind switch
        {
            WorkKinds.Merge => [Driver(driver)],
            WorkKinds.Update => [Driver(driver), Forge],
            _ => waits is null ? [Driver(driver)] : [waits],
        };
    }

    /// <summary>A ticket that rides a story waits on that story's pull request.</summary>
    internal static IReadOnlyList<TrainMoverDto> RideMovers(string storyKey) => [Ticket(storyKey)];

    /// <summary>The forge or a runner, as the reason a pending row names it; null for a reason that names neither.</summary>
    private static TrainMoverDto? Waiter(string reason) => reason switch
    {
        MergeReasons.BuildRunning or MergeReasons.ForgeCatchingUp or MergeReasons.NoChecksYet or MergeReasons.NoChecksRan => Forge,
        MergeReasons.Unchecked or MergeReasons.BuildUnread => new TrainMoverDto(TrainMovers.Runner, "a runner"),
        _ => null,
    };

    private static TrainMoverDto Driver(string name) => new(TrainMovers.Driver, name);
    private static TrainMoverDto Ticket(string key) => new(TrainMovers.Ticket, key);
    private static TrainMoverDto Forge => new(TrainMovers.Forge, "the forge");
    private static TrainMoverDto Nobody => new(TrainMovers.Nobody, "nobody");

    /// <summary>
    /// One of <see cref="TrainLamps"/>. Empty where nothing is approved. Standing where the board passed a driver
    /// over on the head and the head is still there, or where some ticket is neither held nor going back and no runner
    /// can drive the project. Moving where the head is ready to merge or to bring current and a driver is live.
    /// Waiting in every other case.
    /// </summary>
    internal static string LampOf(Dispatch.ProjectTrain train, bool hasDriver)
    {
        if (train.Rows.Count == 0 && train.Rides.Count == 0) return TrainLamps.Empty;

        var head = train.Rows.FirstOrDefault(r => r.Slot.IsHead);
        var stalled = RunnerTagColumn.Read(train.Project.TrainStalledDrivers).Count > 0;
        if (head is not null && stalled && train.Project.TrainWatchedIssueId == head.Issue.Id) return TrainLamps.Standing;

        if (!hasDriver && train.Rows.Any(r => r.Judgement.Kind is not (WorkKinds.Hold or WorkKinds.Pushback))) return TrainLamps.Standing;

        if (head is { Judgement.Kind: WorkKinds.Merge or WorkKinds.Update } && hasDriver) return TrainLamps.Moving;

        return TrainLamps.Waiting;
    }

    /// <summary>One sentence for the lamp: what happens next, and what it waits on.</summary>
    internal static string NextOf(Dispatch.ProjectTrain train, string lamp, string? driver, string? nextInLine)
    {
        var project = train.Project.Key;
        if (train.Project.Landing == Landings.Trunk) return $"{project} lands on its trunk, so it has no merge train to wait in.";
        if (lamp == TrainLamps.Empty) return $"Nothing is approved on {project}, so there is nothing to merge.";

        var head = train.Rows.FirstOrDefault(r => r.Slot.IsHead);
        var headKey = head is null ? null : IssueKey.Format(head.Issue.Project!.Key, head.Issue.Number);

        switch (lamp)
        {
            case TrainLamps.Moving:
                return head!.Judgement.Kind == WorkKinds.Merge
                    ? $"{driver} merges {headKey}, the head of {project}'s train."
                    : $"{driver} brings {headKey}, the head of {project}'s train, current with its trunk.";

            case TrainLamps.Standing when head is not null && driver is null:
                return $"No live runner can drive {project}, so {headKey} stands ready and waits for one.";

            case TrainLamps.Standing when head is not null:
                var passed = string.Join(", ", RunnerTagColumn.Read(train.Project.TrainStalledDrivers));
                return string.IsNullOrEmpty(passed)
                    ? $"{headKey} has stood ready on {project}'s train and {driver} has not moved it."
                    : $"{headKey} has stood ready on {project}'s train; the board passed {passed} over and waits on {driver ?? "another runner"}.";

            case TrainLamps.Standing:
                return $"No live runner can drive {project}, so its approved tickets wait for one.";
        }

        if (head is null)
        {
            var count = train.Rows.Count + train.Rides.Count;
            return $"None of {project}'s {count} approved {(count == 1 ? "ticket" : "tickets")} can merge yet: each is held, going back or riding a story.";
        }

        var driverWords = driver is null ? "no driver" : $"driver {driver}";
        var line = nextInLine is null ? "" : $", {nextInLine} next in line";
        return $"{headKey} heads {project}'s train and waits - {head.Judgement.Sentence} ({driverWords}{line}).";
    }

    /// <summary>The build a trunk's stored row says, as one of <see cref="TrainBuilds"/>.</summary>
    internal static string BuildOf(EfHatchTrunkBuild? row)
    {
        if (row is null) return TrainBuilds.Unknown;
        if (TrunkBuildFailing.Is(row.Verdict, row.Failing)) return TrainBuilds.Fails;
        return row.Verdict == BuildVerdicts.Pending ? TrainBuilds.Runs : TrainBuilds.Passes;
    }

    // ---- The read ----

    /// <summary>
    /// The answer, and the earliest instant it changes with nothing written: the least of
    /// <see cref="MergeWork.NextFlip"/> over every row's builds and the moment the driver would be heard from no longer.
    /// </summary>
    internal static async Task<TrainShare.Built> BuildAsync(
        HatchContext db, Dispatch dispatch, Runners runners, IAuthService keys, TimeProvider time, int shareSeconds, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var walk = await dispatch.ReadTrainsAsync(now, ct);
        var roster = await runners.ProjectRosterAsync(db, keys, now, ct);

        var projects = walk.Trains.Select(t => t.Project).ToList();
        var canonicals = projects.SelectMany(p => p.Repositories.Select(r => r.Canonical)).Distinct(StringComparer.Ordinal).ToList();
        var trunkRows = canonicals.Count == 0
            ? []
            : await db.TrunkBuilds.AsNoTracking().Where(t => canonicals.Contains(t.Canonical)).ToListAsync(ct);

        var arrivals = await ArrivalsAsync(db, projects, ct);
        var actKeys = await ActIssueKeysAsync(db, projects, ct);

        var drivers = walk.Trains.ToDictionary(
            t => t.Project.Id,
            t => roster.TryGetValue(t.Project.Id, out var r) ? r : []);
        var words = await LastWordsAsync(db, walk.Trains, drivers, ct);

        var flips = new List<DateTimeOffset?>();
        var entries = new List<(string Lamp, TrainDto Train)>();

        foreach (var train in walk.Trains)
        {
            var project = train.Project;
            var live = drivers[project.Id];
            (string Name, DateTimeOffset LastSeenAt)? driver = live.Count > 0 ? live[0] : null;
            var landing = project.Landing == Landings.Trunk;

            // A project that lands on its trunk has no train: its trunk and driver, and nothing to merge.
            var shown = landing ? new Dispatch.ProjectTrain(project, [], []) : train;
            var lamp = landing ? TrainLamps.Empty : LampOf(shown, driver is not null);

            var trunks = TrunksOf(project, trunkRows, walk.Outages, arrivals.GetValueOrDefault(project.Id));
            var fixKey = trunks.Select(t => t.FixKey).FirstOrDefault(k => k is not null);

            var rows = new List<TrainRowDto>();
            foreach (var row in shown.Rows)
            {
                var issue = row.Issue;
                var key = IssueKey.Format(project.Key, issue.Number);
                var judgement = row.Judgement;
                var tags = new List<string>();
                if (row.Slot.IsHead) tags.Add(TrainTags.Head);
                if (row.FixesTrunk) tags.Add(TrainTags.FixesTrunk);
                if (row.PreApproved) tags.Add(TrainTags.PreApproved);

                rows.Add(new TrainRowDto(
                    row.Slot.Position, key, issue.Title, issue.Type, PriorityLevels.Name(row.Level), row.FromKey, tags,
                    issue.PullRequestUrl,
                    StateOf(judgement.Kind, judgement.Reason, row.Slot),
                    Dispatch.MergesRowBlocking(judgement, row.Slot, driver, project, now).Sentence!,
                    MoversOf(judgement.Kind, judgement.Reason, row.Slot, driver?.Name, lamp == TrainLamps.Standing, fixKey)));

                flips.Add(MergeWork.NextFlip(
                    walk.Builds.GetValueOrDefault(issue.Id, []), issue.PullRequestHeadSince, issue.PullRequestHeadSha, now));
            }

            rows.AddRange(await RideRowsAsync(db, project, shown.Rides, ct));

            var head = shown.Rows.FirstOrDefault(r => r.Slot.IsHead);
            words.TryGetValue(project.Id, out var last);
            var act = project.TrainActBy is null
                ? null
                : new ProjectTrainActDto(
                    project.TrainActBy, project.TrainActKind!,
                    project.TrainActIssueId is { } actId ? actKeys.GetValueOrDefault(actId) : null,
                    project.TrainActAt!.Value, project.TrainActElected ?? false, project.TrainOffElectionSince);

            var dto = new TrainDto(
                project.Key, lamp, NextOf(shown, lamp, driver?.Name, live.Count > 1 ? live[1].Name : null), landing,
                shown.Rows.Count + shown.Rides.Count, trunks,
                new TrainDriverDto(driver?.Name, driver?.LastSeenAt, act, live.Count > 1 ? live[1].Name : null, head is null ? null : last),
                rows);
            entries.Add((lamp, dto));

            if (driver is { } d) flips.Add(d.LastSeenAt.AddSeconds(runners.GoneAfterSeconds));
        }

        var order = TrainLamps.All.ToList();
        var ordered = entries
            .OrderBy(e => order.IndexOf(e.Lamp))
            .ThenBy(e => e.Train.Project, StringComparer.Ordinal)
            .Select(e => e.Train)
            .ToList();

        var coming = flips.Where(f => f is { } at && at > now).Select(f => f!.Value).ToList();
        DateTimeOffset? next = coming.Count > 0 ? coming.Min() : null;
        var answer = new TrainsDto(
            ordered, new TrainBoundsDto(runners.GoneAfterSeconds, runners.TrainStallSeconds, Math.Max(0, shareSeconds)));

        return new TrainShare.Built(answer, next);
    }

    private sealed record Closed(int ProjectId, string ProjectKey, long Id, int Number, DateTimeOffset At);

    /// <summary>One entry for each repository the project binds, in the project's own order. Only the primary carries the arrival.</summary>
    private static IReadOnlyList<TrainTrunkDto> TrunksOf(
        EfHatchProject project, IReadOnlyList<EfHatchTrunkBuild> stored, TrunkOutageMap outages,
        TrainArrivalDto? arrival)
    {
        var trunks = new List<TrainTrunkDto>();
        var first = true;
        foreach (var repo in project.Repositories.OrderBy(r => r.SortOrder))
        {
            // A repository that names no branch follows its remote's default, which only the runner's report names.
            var row = repo.BaseBranch is { } branch
                ? stored.FirstOrDefault(t => t.Canonical == repo.Canonical && t.Trunk == branch)
                : stored.Where(t => t.Canonical == repo.Canonical).OrderByDescending(t => t.CheckedAt).FirstOrDefault();
            var trunk = repo.BaseBranch ?? row?.Trunk ?? "";

            trunks.Add(new TrainTrunkDto(
                repo.Canonical, trunk, BuildOf(row), row?.Sha,
                row is null ? [] : EfHatchBuildCheck.ReadFailing(row.Failing).Select(f => f.Name).ToList(),
                outages.For(repo.Canonical, trunk)?.FixIssueKey,
                first ? arrival : null));
            first = false;
        }

        return trunks;
    }

    /// <summary>
    /// For each project, the newest of its 20 most recently closed tickets whose latest status change says it merged on its own.
    /// A ticket that closed with its story, or by a person moving it, is not an arrival.
    /// </summary>
    private static async Task<Dictionary<int, TrainArrivalDto>> ArrivalsAsync(
        HatchContext db, IReadOnlyList<EfHatchProject> projects, CancellationToken ct)
    {
        var closed = new List<Closed>();
        foreach (var project in projects.Where(p => p.Landing != Landings.Trunk && p.Repositories.Count > 0))
        {
            var recent = await db.Issues.BoardsOnly().AsNoTracking()
                .Where(i => i.ProjectId == project.Id && i.ClosedAt != null)
                .OrderByDescending(i => i.ClosedAt).ThenByDescending(i => i.Id)
                .Take(ArrivalLookBack)
                .Select(i => new { i.Id, i.Number, At = i.ClosedAt!.Value })
                .ToListAsync(ct);
            closed.AddRange(recent.Select(i => new Closed(project.Id, project.Key, i.Id, i.Number, i.At)));
        }

        if (closed.Count == 0) return [];

        var ids = closed.Select(c => c.Id).ToList();
        var changes = await db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged)
            .Select(e => new { e.IssueId, e.Payload, e.At, e.Id })
            .ToListAsync(ct);
        var latest = changes
            .GroupBy(e => e.IssueId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).First().Payload);

        var byProject = projects.ToDictionary(p => p.Id);
        var arrivals = new Dictionary<int, TrainArrivalDto>();
        foreach (var group in closed.GroupBy(c => c.ProjectId))
        {
            var project = byProject[group.Key];
            var found = group
                .Where(c => latest.TryGetValue(c.Id, out var payload) && Ballot.MarkedMergedAlone(payload))
                .OrderByDescending(c => c.At).ThenByDescending(c => c.Id)
                .FirstOrDefault();
            if (found is null) continue;

            var by = project.TrainActKind == TrainActKinds.Merged && project.TrainActIssueId == found.Id ? project.TrainActBy : null;
            arrivals[group.Key] = new TrainArrivalDto(IssueKey.Format(found.ProjectKey, found.Number), by, found.At);
        }

        return arrivals;
    }

    /// <summary>The key of the ticket each project's stored last act was on, in one query.</summary>
    private static async Task<Dictionary<long, string>> ActIssueKeysAsync(
        HatchContext db, IReadOnlyList<EfHatchProject> projects, CancellationToken ct)
    {
        var wanted = projects.Where(p => p.TrainActIssueId is not null).Select(p => p.TrainActIssueId!.Value).Distinct().ToList();
        if (wanted.Count == 0) return [];

        var keyOf = projects.ToDictionary(p => p.Id, p => p.Key);
        return (await db.Issues.AsNoTracking().Where(i => wanted.Contains(i.Id))
                .Select(i => new { i.Id, i.ProjectId, i.Number }).ToListAsync(ct))
            .ToDictionary(i => i.Id, i => IssueKey.Format(keyOf[i.ProjectId], i.Number));
    }

    /// <summary>
    /// The driver's newest comment on each project's head, cut to an excerpt, in one query for every head.
    /// A draft is not words anybody has said.
    /// </summary>
    private static async Task<Dictionary<int, TrainWordsDto>> LastWordsAsync(
        HatchContext db, IReadOnlyList<Dispatch.ProjectTrain> trains,
        Dictionary<int, IReadOnlyList<(string Name, DateTimeOffset LastSeenAt)>> drivers, CancellationToken ct)
    {
        var wanted = new List<(int ProjectId, long IssueId, string Driver)>();
        foreach (var train in trains)
        {
            if (train.Project.Landing == Landings.Trunk) continue;
            var head = train.Rows.FirstOrDefault(r => r.Slot.IsHead);
            if (head is null || drivers[train.Project.Id] is not { Count: > 0 } live) continue;
            wanted.Add((train.Project.Id, head.Issue.Id, live[0].Name));
        }

        if (wanted.Count == 0) return [];

        var issueIds = wanted.Select(w => w.IssueId).Distinct().ToList();
        var names = wanted.Select(w => w.Driver).Distinct().ToList();
        var comments = await db.Comments.AsNoTracking()
            .Where(c => issueIds.Contains(c.IssueId) && names.Contains(c.Author) && c.Kind != EfHatchComment.Draft)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Select(c => new { c.IssueId, c.Author, c.Body, c.CreatedAt })
            .ToListAsync(ct);

        var words = new Dictionary<int, TrainWordsDto>();
        foreach (var (projectId, issueId, driver) in wanted)
        {
            var newest = comments.FirstOrDefault(c => c.IssueId == issueId && c.Author == driver);
            if (newest is not null) words[projectId] = new TrainWordsDto(Ballot.Excerpt(newest.Body), newest.CreatedAt);
        }

        return words;
    }

    /// <summary>The tasks that ride a story's pull request: no place, and the story is who moves them.</summary>
    private static async Task<IReadOnlyList<TrainRowDto>> RideRowsAsync(
        HatchContext db, EfHatchProject project, IReadOnlyList<Dispatch.TrainRide> rides, CancellationToken ct)
    {
        if (rides.Count == 0) return [];

        var ids = rides.Select(r => r.IssueId).ToList();
        var issues = (await db.Issues.BoardsOnly().AsNoTracking()
                .Where(i => ids.Contains(i.Id))
                .Select(i => new { i.Id, i.Number, i.Title, i.Type, i.PullRequestUrl })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id);

        var rows = new List<TrainRowDto>();
        foreach (var ride in rides)
        {
            if (!issues.TryGetValue(ride.IssueId, out var issue)) continue;
            rows.Add(new TrainRowDto(
                null, IssueKey.Format(project.Key, issue.Number), issue.Title, issue.Type, PriorityLevels.Name(ride.Level), ride.FromKey, [],
                issue.PullRequestUrl, TrainStates.Rides, Dispatch.RidesSentence(ride.StoryKey), RideMovers(ride.StoryKey)));
        }

        return rows;
    }
}
