using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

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
    /// <param name="driverInterval">The seconds the driver's loop waits between looks, or null where it never said.</param>
    internal static IReadOnlyList<TrainMoverDto> MoversOf(
        string kind, string reason, Dispatch.TrainSlot slot, string? driver, bool standing, string? fixKey, int? driverInterval)
    {
        switch (kind)
        {
            case WorkKinds.Pushback:
                return [driver is null ? Nobody : Driver(driver, driverInterval)];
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
            WorkKinds.Merge => [Driver(driver, driverInterval)],
            WorkKinds.Update => [Driver(driver, driverInterval), Forge],
            _ => waits is null ? [Driver(driver, driverInterval)] : [waits],
        };
    }

    /// <summary>
    /// What the judge and the scan say of one ticket in review, as marks: nothing here is a sentence.
    /// </summary>
    /// <param name="RidesStory">The story whose pull request the ticket rides, or null.</param>
    /// <param name="PullRequestWaiting">Whether the ticket's pull request is written and no runner has opened it.</param>
    /// <param name="HopKind">The scan row's hop, or null where the row is not carried onward.</param>
    /// <param name="Judge">The review judge's answer; empty for a ticket that rides or lands on its trunk.</param>
    /// <param name="BlockedKind">The scan row's blocked kind, one of <see cref="BlockedKinds"/>.</param>
    /// <param name="WaitsOnKeys">The keys of the tickets the scan row waits on.</param>
    internal sealed record ReviewFacts(
        string? RidesStory, bool PullRequestWaiting, string? HopKind, ReviewWork.Judgement Judge,
        string? BlockedKind = null, IReadOnlyList<string>? WaitsOnKeys = null);

    /// <summary>
    /// One of <see cref="TrainStates"/> for a ticket in review. The first rule that matches decides, and each reads a
    /// mark and never the words of a sentence.
    /// </summary>
    internal static string ReviewStateOf(ReviewFacts facts)
    {
        if (facts.RidesStory is not null) return TrainStates.Rides;
        if (facts.PullRequestWaiting) return TrainStates.PullRequestWaiting;
        if (facts.HopKind == HopKinds.Approve) return TrainStates.Boarding;

        var judge = facts.Judge;
        if (judge.WaitsOn is { Count: > 0 }) return TrainStates.HeldTrunk;
        if (judge.Fold is null || judge.BringCurrent) return TrainStates.BeingFixed;

        return judge.Reason switch
        {
            ReviewReasons.Unchecked or ReviewReasons.BuildUnread or ReviewReasons.BuildRunning => TrainStates.WaitingOnChecks,
            ReviewReasons.Clean when judge.WaitsOnApprover && !judge.DeadEnd => TrainStates.NeedsApproval,
            _ => TrainStates.Blocked,
        };
    }

    /// <summary>Who moves a ticket in review next, for the state <see cref="ReviewStateOf"/> gave it.</summary>
    /// <param name="driver">The elected driver's name, or null where there is none.</param>
    /// <param name="fixKey">The ticket a failing trunk names as its fix.</param>
    /// <param name="driverInterval">The seconds the driver's loop waits between looks, or null where it never said.</param>
    internal static IReadOnlyList<TrainMoverDto> ReviewMoversOf(
        ReviewFacts facts, string state, string? driver, string? fixKey, int? driverInterval)
    {
        var judge = facts.Judge;
        switch (state)
        {
            case TrainStates.Rides:
                return RideMovers(facts.RidesStory!);
            case TrainStates.PullRequestWaiting:
                return [driver is null ? Nobody : Driver(driver, driverInterval)];
            case TrainStates.Boarding:
                return [new TrainMoverDto(TrainMovers.Runner, "the next runner's pass")];
            case TrainStates.HeldTrunk:
                return (fixKey ?? facts.WaitsOnKeys?.FirstOrDefault()) is { } fix ? [Ticket(fix), Forge] : [Forge];
            case TrainStates.BeingFixed:
                return judge.BringCurrent
                    ? [driver is null ? Nobody : Driver(driver, driverInterval)]
                    : [new TrainMoverDto(TrainMovers.Runner, "a runner")];
            case TrainStates.WaitingOnChecks:
                return [judge.Reason == ReviewReasons.BuildRunning ? Forge : new TrainMoverDto(TrainMovers.Runner, "a runner")];
            case TrainStates.NeedsApproval:
                return [new TrainMoverDto(TrainMovers.Person, "an owner or approver")];
        }

        if (facts.BlockedKind == BlockedKinds.Person) return [new TrainMoverDto(TrainMovers.Person, "a person")];
        if (facts.WaitsOnKeys is { Count: > 0 } keys) return keys.Select(Ticket).ToList();

        return [Nobody];
    }

    /// <summary>One of <see cref="TrainStates"/> for a ticket in review whose project lands on its trunk, from what the landing judge says.</summary>
    internal static string LandingStateOf(string kind) => kind switch
    {
        WorkKinds.Hold => TrainStates.HeldTrunk,
        WorkKinds.Land => TrainStates.Boarding,
        _ => TrainStates.WaitingOnChecks,
    };

    /// <summary>Who moves a ticket that landed on its trunk next, for the state <see cref="LandingStateOf"/> gave it.</summary>
    internal static IReadOnlyList<TrainMoverDto> LandingMoversOf(
        string state, string? driver, string? fixKey, int? driverInterval) => state switch
    {
        TrainStates.HeldTrunk => fixKey is null ? [Forge] : [Ticket(fixKey), Forge],
        TrainStates.Boarding => [driver is null ? Nobody : Driver(driver, driverInterval)],
        _ => [Forge],
    };

    /// <summary>
    /// One of <see cref="TrainLamps"/> for a project that lands on its trunk, from its review rows. Empty where none
    /// is in review; Standing where a ticket waits for a driver and none can drive; Waiting otherwise.
    /// </summary>
    internal static string LandingLampOf(IReadOnlyList<TrainRowDto> review, bool hasDriver)
    {
        if (review.Count == 0) return TrainLamps.Empty;
        return !hasDriver && review.Any(r => r.State == TrainStates.Boarding) ? TrainLamps.Standing : TrainLamps.Waiting;
    }

    /// <summary>One sentence for the lamp of a project that lands on its trunk and has a ticket in review.</summary>
    internal static string LandingNextOf(string project, string lamp, IReadOnlyList<TrainRowDto> review, string trunk)
    {
        var landed = review.FirstOrDefault(r => r.Landed is not null);

        if (lamp == TrainLamps.Standing)
        {
            var waiting = review.First(r => r.State == TrainStates.Boarding);
            return $"No live runner can drive {project}, so {waiting.Key}, which is on {trunk}, waits for one.";
        }

        return landed is null
            ? $"{review[0].Key} has not been seen on {trunk} yet. It is done when {trunk}'s build passes."
            : $"{landed.Key} is on {trunk}. It is done when {trunk}'s build passes.";
    }

    /// <summary>How a ticket boards a project's train: a person, the loop on a pre-approved ticket, and a passing check where the project has it on.</summary>
    internal static IReadOnlyList<string> BoardsOf(EfHatchProject project) =>
        project.Landing == Landings.Trunk
            ? []
            : project.CheckApprovesMerge
                ? [TrainBoardings.Person, TrainBoardings.PreApproved, TrainBoardings.Check]
                : [TrainBoardings.Person, TrainBoardings.PreApproved];

    /// <summary>A parked ticket waits on the person who set it aside.</summary>
    internal static IReadOnlyList<TrainMoverDto> ParkedMovers => [new TrainMoverDto(TrainMovers.Person, "a person")];

    /// <summary>A ticket that rides a story waits on that story's pull request.</summary>
    internal static IReadOnlyList<TrainMoverDto> RideMovers(string storyKey) => [Ticket(storyKey)];

    /// <summary>The forge or a runner, as the reason a pending row names it; null for a reason that names neither.</summary>
    private static TrainMoverDto? Waiter(string reason) => reason switch
    {
        MergeReasons.BuildRunning or MergeReasons.ForgeCatchingUp or MergeReasons.NoChecksYet or MergeReasons.NoChecksRan => Forge,
        MergeReasons.Unchecked or MergeReasons.BuildUnread => new TrainMoverDto(TrainMovers.Runner, "a runner"),
        _ => null,
    };

    private static TrainMoverDto Driver(string name, int? every) => new(
        TrainMovers.Driver,
        every is { } seconds ? $"{name} looks again every {seconds} seconds" : $"the next time {name} looks");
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
    internal static string NextOf(
        Dispatch.ProjectTrain train, string lamp, string? driver, string? nextInLine, int? mergeIntervalSeconds)
    {
        var project = train.Project.Key;
        if (train.Project.Landing == Landings.Trunk) return $"{project} lands on its trunk, so it has no merge train to wait in.";
        if (lamp == TrainLamps.Empty && train.Parked is { Count: > 0 })
            return $"Every approved ticket on {project} is parked, so there is nothing to merge.";
        if (lamp == TrainLamps.Empty) return $"Nothing is approved on {project}, so there is nothing to merge.";

        var head = train.Rows.FirstOrDefault(r => r.Slot.IsHead);
        var headKey = head is null ? null : IssueKey.Format(head.Issue.Project!.Key, head.Issue.Number);

        switch (lamp)
        {
            case TrainLamps.Moving:
            {
                var within = mergeIntervalSeconds is { } seconds ? $", within {seconds} seconds." : ".";
                return head!.Judgement.Kind == WorkKinds.Merge
                    ? $"{driver} merges {headKey}, the head of {project}'s train{within}"
                    : $"{driver} brings {headKey}, the head of {project}'s train, current with its trunk{within}";
            }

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

    /// <summary>One of <see cref="TrainChecks"/>, for the result of one test of the walk.</summary>
    internal static string CheckOf(WalkResult result) => result switch
    {
        WalkResult.Passed => TrainChecks.Passed,
        WalkResult.Failed => TrainChecks.Failed,
        _ => TrainChecks.NotReached,
    };

    /// <summary>
    /// What one runner's standing on one project's election comes to, in words: whether it drives and why, or why not.
    /// </summary>
    /// <param name="stalledDriver">The project's own <see cref="EfHatchProject.TrainStalledDriver"/>.</param>
    /// <param name="driverCount">How many runners passed the walk's first seven tests, driving or not.</param>
    /// <param name="goneAfterSeconds"><see cref="Runners.GoneAfterSeconds"/>, the bound the <c>not-heard</c> sentence names.</param>
    /// <param name="passedOverAt">When <paramref name="stalledDriver"/> was passed over on the watched head, for the one row that names it.</param>
    /// <param name="driverName">The name of the runner that drives the project today, if any.</param>
    /// <param name="aside">Who set the runner aside and when, where a person has.</param>
    /// <param name="chosen">Who chose the project's driver, where a person has, so a driver the board did not elect by length reads so.</param>
    internal static string WordsOf(
        ElectedRunner runner, string projectKey, string? stalledDriver, int driverCount, int goneAfterSeconds,
        DateTimeOffset? passedOverAt, string? driverName, Runners.RunnerAside? aside = null, ChosenDriver? chosen = null)
    {
        if (runner.Drives)
        {
            if (runner.Name == stalledDriver)
                return $"{PassedOver(passedOverAt)} Nobody else can drive, so the board handed the train back.";

            if (chosen is not null && chosen.Runner == runner.Name)
                return $"Drives. {chosen.By} chose it at {When(chosen.At)}.";

            return driverCount <= 1
                ? $"Drives. It is the only runner that can drive {projectKey}."
                : $"Drives. It has run longest of the {driverCount} that can drive.";
        }

        return runner.Cause switch
        {
            DriverWalk.NotHeard => $"Cannot drive. Not heard from in {Minutes(goneAfterSeconds)}.",
            DriverWalk.NeverHeard => "Cannot drive. It has never been heard from.",
            DriverWalk.NotLoop => "Cannot drive. It does not run as a loop.",
            DriverWalk.Retired => "Cannot drive. It is retired.",
            DriverWalk.AgentDown => "Cannot drive. Its agent is down.",
            DriverWalk.ForgeFails => "Cannot drive. Its forge sign-in fails.",
            DriverWalk.NoCheckout =>
                $"Cannot drive. It holds no checkout of {projectKey}'s {(runner.Bound > 1 ? "repositories" : "repository")}.",
            DriverWalk.Sees => $"Cannot drive. Its key's owner cannot see {projectKey}.",
            DriverWalk.Owns => $"Cannot drive. Its key belongs to nobody who owns or approves {projectKey}.",
            DriverWalk.SetAside when aside is not null =>
                $"Set aside by {aside.By} at {When(aside.At)}. It cannot drive this project until somebody puts it back.",
            DriverWalk.SetAside => "Set aside. It cannot drive this project until somebody puts it back.",
            DriverWalk.TrainStalled => $"{PassedOver(passedOverAt)} {driverName} drives instead.",
            DriverWalk.ForgeLimited => $"Rate limited by its forge until {TimeOf(runner.LimitedUntil!.Value)}. {driverName} drives instead.",
            _ when chosen is not null && driverName is not null && chosen.Runner == driverName =>
                $"Can drive. {driverName} is the chosen driver.",
            _ => $"Can drive. {driverName} has run longer.",
        };
    }

    /// <summary>The runner a person chose to drive a project, who chose it and when.</summary>
    internal sealed record ChosenDriver(string Runner, string By, DateTimeOffset At)
    {
        /// <summary>The project's own choice, or null where nobody is chosen.</summary>
        internal static ChosenDriver? Of(EfHatchProject project) =>
            project.TrainChosenDriver is { } runner && project.TrainChosenAt is { } at
                ? new ChosenDriver(runner, project.TrainChosenBy ?? "", at)
                : null;
    }

    /// <summary>
    /// How long the board has watched a project's head, as one sentence, and when it passes the driver over -
    /// <see cref="TrainWatch.NextPassOverAt"/> - were nothing to move the head first.
    /// </summary>
    internal static TrainWatchDto WatchOf(
        EfHatchProject project, Dispatch.TrainRow? head, bool hasDriver, int trainStallSeconds, IReadOnlyList<StallEvent> headStalls)
    {
        if (project.TrainWatchedIssueId is null)
            return new TrainWatchDto(
                false, $"The board is not watching a head on {project.Key}.", null, null, null, null, null, 0, trainStallSeconds);

        var headKey = head is null ? null : IssueKey.Format(project.Key, head.Issue.Number);
        var readySince = project.TrainReadySince ?? project.TrainWatchedSince;
        var last = headStalls.FirstOrDefault();
        var lastPassedOver = last is null ? null : TrainWatch.StalledPayload(last.Payload).PassedOver;

        Dispatch.TrainHead? trainHead = head is null
            ? null
            : new Dispatch.TrainHead(project.Id, head.Issue.Id, headKey!, head.Judgement.Kind, head.Issue.BroughtCurrentAt);
        var nextPassOverAt = TrainWatch.NextPassOverAt(project, trainHead, hasDriver, TimeSpan.FromSeconds(trainStallSeconds));

        var sentence = readySince is null
            ? $"{project.Key}'s train is watching {headKey ?? "its head"}."
            : lastPassedOver is null
                ? $"{project.Key}'s train has watched {headKey ?? "its head"} since {TimeOf(readySince.Value)}."
                : $"{project.Key}'s train has watched {headKey ?? "its head"} since {TimeOf(readySince.Value)}, " +
                  $"after passing {lastPassedOver} over at {TimeOf(last!.At)}.";

        return new TrainWatchDto(true, sentence, headKey, readySince, lastPassedOver, last?.At, nextPassOverAt, headStalls.Count, trainStallSeconds);
    }

    /// <summary>
    /// "Passed over at 14:05 UTC." - or, where the board holds no stall event for the watched head (the watch was cleared
    /// after the pass-over), just "Passed over.". The attention panel reads this build too, and must not fail on it.
    /// </summary>
    private static string PassedOver(DateTimeOffset? at) => at is { } when ? $"Passed over at {TimeOf(when)}." : "Passed over.";

    /// <summary>A time of day, as every sentence here says one: whole minutes, UTC.</summary>
    private static string TimeOf(DateTimeOffset at) => $"{at.UtcDateTime:HH:mm} UTC";

    /// <summary>A date and time, for what outlives the day, such as a runner set aside: whole minutes, UTC.</summary>
    private static string When(DateTimeOffset at) => $"{at.UtcDateTime:yyyy-MM-dd HH:mm} UTC";

    /// <summary>A window in the unit a person says it in: whole minutes where it is one, seconds otherwise.</summary>
    internal static string Minutes(int seconds) => seconds % 60 == 0
        ? seconds == 60 ? "1 minute" : $"{seconds / 60} minutes"
        : $"{seconds} seconds";

    // ---- The read ----

    /// <summary>
    /// The dialog's answer for this caller: the shared one for their scope where there is a <paramref name="share"/>,
    /// and a build of its own where there is not. <c>GET /api/trains</c> and <c>GET /api/attention</c> both read it,
    /// so the lamp function and the scope are the same for both. A caller that has already read this request's
    /// <see cref="ScanLoad"/> hands it over, so the build folds it rather than reading a second one (HA-2797).
    /// </summary>
    internal static async Task<TrainsDto> AnswerAsync(
        HatchContext db, Dispatch dispatch, Runners runners, IAuthService keys, IActorDirectory actors, ICallerIdentity caller,
        IOptions<AuthOptions> auth, TimeProvider time, TrainShare? share, CancellationToken ct, ScanLoad? load = null)
    {
        if (share is null) return (await BuildAsync(db, dispatch, runners, keys, actors, caller, auth, time, 0, ct, load)).Answer;

        // Who may see which runner is part of the shared answer, so the share key carries RunnerReach's own answer.
        var reach = await RunnerReach.OfAsync(auth.Value.Enabled, caller, actors, ct);
        var reachKey = reach.All ? "*" : reach.PersonId?.ToString() ?? "";

        return await share.GetAsync(
            $"{db.ScopeKey}|{reachKey}",
            token => BuildAsync(db, dispatch, runners, keys, actors, caller, auth, time, (int)share.Life.TotalSeconds, token, load), ct);
    }

    /// <summary>
    /// The answer, and the earliest instant it changes with nothing written: the least of
    /// <see cref="MergeWork.NextFlip"/> over every row's builds and the moment the driver would be heard from no longer.
    /// </summary>
    internal static async Task<TrainShare.Built> BuildAsync(
        HatchContext db, Dispatch dispatch, Runners runners, IAuthService keys, IActorDirectory actors, ICallerIdentity caller,
        IOptions<AuthOptions> auth, TimeProvider time, int shareSeconds, CancellationToken ct, ScanLoad? load = null)
    {
        var now = time.GetUtcNow();
        var walk = await dispatch.ReadTrainsAsync(now, ct);
        var flips = new List<DateTimeOffset?>();
        var roster = await runners.ProjectRosterAsync(db, keys, now, ct);
        var election = await runners.ElectionAsync(db, keys, now, ct);
        var reach = await RunnerReach.OfAsync(auth.Value.Enabled, caller, actors, ct);
        var ownerByName = (await Runner.JoinAsync(db, keys, ct)).ToDictionary(r => r.Name, r => r.OwnerPersonId, StringComparer.Ordinal);
        var asides = await runners.AsidesAsync(db, ct);

        var projects = walk.Trains.Select(t => t.Project).ToList();
        var canonicals = projects.SelectMany(p => p.Repositories.Select(r => r.Canonical)).Distinct(StringComparer.Ordinal).ToList();
        var trunkRows = canonicals.Count == 0
            ? []
            : await db.TrunkBuilds.AsNoTracking().Where(t => canonicals.Contains(t.Canonical)).ToListAsync(ct);

        var watchedIds = projects.Where(p => p.TrainWatchedIssueId is not null).Select(p => p.TrainWatchedIssueId!.Value).Distinct().ToList();
        var stalls = watchedIds.Count == 0
            ? []
            : await db.IssueEvents.AsNoTracking()
                .Where(e => watchedIds.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.DriverStalled)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .Select(e => new StallEvent(e.IssueId, e.Payload, e.At))
                .ToListAsync(ct);

        var arrivals = await ArrivalsAsync(db, projects, ct);
        var actKeys = await ActIssueKeysAsync(db, projects, ct);
        var review = await ReadReviewAsync(db, dispatch, walk, now, load, ct);
        flips.AddRange(review.Flips);
        // A load that was shared stops being handed out at this instant, and nothing is written when it does.
        if (load?.GoodUntil is { } goodUntil) flips.Add(goodUntil);

        // One read of every row's newest events, for approved and review rows of every project together.
        var eventIds = walk.Trains.Where(t => t.Project.Landing != Landings.Trunk).SelectMany(t => t.Rows).Select(r => r.Issue.Id)
            .Concat(review.ByProject.Values.SelectMany(l => l).Select(c => c.Row.Issue.Id))
            .Distinct().ToList();
        var events = await TrainsWhy.EventsAsync(db, eventIds, ct);

        var drivers = walk.Trains.ToDictionary(
            t => t.Project.Id,
            t => roster.TryGetValue(t.Project.Id, out var r) ? r : []);
        var words = await LastWordsAsync(db, walk.Trains, drivers, ct);
        var intervals = await runners.MergeIntervalsOfAsync(
            db, keys, [.. drivers.Values.Where(v => v.Count > 0).Select(v => v[0].Name).Distinct()], now, ct);

        var entries = new List<(string Lamp, TrainDto Train)>();

        foreach (var train in walk.Trains)
        {
            var project = train.Project;
            var live = drivers[project.Id];
            (string Name, DateTimeOffset LastSeenAt)? driver = live.Count > 0 ? live[0] : null;
            int? every = driver is { } elected && intervals.TryGetValue(elected.Name, out var seconds) ? seconds : null;
            var landing = project.Landing == Landings.Trunk;

            // A project that lands on its trunk has no train: its trunk and driver, and nothing to merge.
            var shown = landing ? new Dispatch.ProjectTrain(project, [], []) : train;

            var trunks = TrunksOf(project, trunkRows, walk.Outages, arrivals.GetValueOrDefault(project.Id));
            var fixKey = trunks.Select(t => t.FixKey).FirstOrDefault(k => k is not null);

            var headRow = shown.Rows.FirstOrDefault(r => r.Slot.IsHead);
            var headKey = headRow is null ? null : IssueKey.Format(project.Key, headRow.Issue.Number);

            var candidates = review.ByProject.GetValueOrDefault(project.Id) ?? [];
            // A parked ticket is in no line, so no other row's place reads off it.
            var lined = candidates.Where(c => c.Pause is null).ToList();
            var reviewRows = candidates
                .Select(c =>
                {
                    if (c.Pause is not null) return ParkedReviewRowOf(c);
                    var i = lined.IndexOf(c);
                    return ReviewRowOf(
                        c, i, i == 0 ? null : lined[i - 1], i + 1 < lined.Count ? lined[i + 1] : null,
                        1 + lined.Take(i).Count(o => o.Row.EffectivePriority == c.Row.EffectivePriority), driver?.Name, fixKey, headKey, trunks,
                        events.GetValueOrDefault(c.Row.Issue.Id) ?? [], every);
                })
                .ToList();

            // A merge train's lamp speaks of approved tickets alone. A project that lands on its trunk has none,
            // so its lamp speaks of what is in review.
            var acted = reviewRows.Where(r => r.State != TrainStates.Parked).ToList();
            var lamp = landing ? LandingLampOf(acted, driver is not null) : LampOf(shown, driver is not null);
            var (trunkName, trunkBuild) = TrunkWordsOf(trunks);

            var rows = new List<TrainRowDto>();
            for (var at = 0; at < shown.Rows.Count; at++)
            {
                var row = shown.Rows[at];
                var ahead = at == 0 ? null : shown.Rows[at - 1];
                var behind = at + 1 < shown.Rows.Count ? shown.Rows[at + 1] : null;
                var rank = 1 + shown.Rows.Take(at).Count(o => o.Level == row.Level);
                var issue = row.Issue;
                var key = IssueKey.Format(project.Key, issue.Number);
                var judgement = row.Judgement;
                var tags = new List<string>();
                if (row.Slot.IsHead) tags.Add(TrainTags.Head);
                if (row.FixesTrunk) tags.Add(TrainTags.FixesTrunk);
                if (row.PreApproved) tags.Add(TrainTags.PreApproved);

                var state = StateOf(judgement.Kind, judgement.Reason, row.Slot);
                var checks = TrainsWhy.Checks.Of(
                    TrainsWhy.Walk.Merge, project.Repositories.OrderBy(r => r.SortOrder).ToList(),
                    walk.Verdicts.GetValueOrDefault(issue.Id, []), walk.Builds.GetValueOrDefault(issue.Id, []), trunks);

                rows.Add(new TrainRowDto(
                    row.Slot.Position, key, issue.Title, issue.Type, PriorityLevels.Name(row.Level), row.FromKey, tags,
                    issue.PullRequestUrl,
                    state,
                    Dispatch.MergesRowBlocking(judgement, row.Slot, driver, project, now).Sentence!,
                    MoversOf(judgement.Kind, judgement.Reason, row.Slot, driver?.Name, lamp == TrainLamps.Standing, fixKey, every),
                    Why: TrainsWhy.WhyOf(
                        row.Slot.Position, row.Level, row.FromKey, row.FixesTrunk,
                        ahead is null ? null : new TrainsWhy.Ahead(IssueKey.Format(project.Key, ahead.Issue.Number), ahead.Level, ahead.FixesTrunk),
                        behind is null ? null : new TrainsWhy.Behind(IssueKey.Format(project.Key, behind.Issue.Number), behind.Level, behind.FixesTrunk),
                        rank, "Approved", trunkName, trunkBuild),
                    Steps: TrainsWhy.StepsOf(state, judgement.Reason, row.Slot, driver?.Name, row.Slot.HeadKey, fixKey),
                    Questions: TrainsWhy.ApprovedQuestionsOf(judgement, row.Slot, driver?.Name, project.UpdateBeforeMerge, checks),
                    Events: events.GetValueOrDefault(issue.Id) ?? []));

                flips.Add(MergeWork.NextFlip(
                    walk.Builds.GetValueOrDefault(issue.Id, []), issue.PullRequestHeadSince, issue.PullRequestHeadSha, now));
            }

            rows.AddRange(await RideRowsAsync(db, project, shown.Rides, ct));
            var parked = (shown.Parked ?? []).Select(p => ParkedRowOf(project, p)).ToList();

            var head = headRow;
            words.TryGetValue(project.Id, out var last);
            var act = project.TrainActBy is null
                ? null
                : new ProjectTrainActDto(
                    project.TrainActBy, project.TrainActKind!,
                    project.TrainActIssueId is { } actId ? actKeys.GetValueOrDefault(actId) : null,
                    project.TrainActAt!.Value, project.TrainActElected ?? false, project.TrainOffElectionSince);

            var lampNext = landing && lamp != TrainLamps.Empty
                ? LandingNextOf(project.Key, lamp, acted, trunkName)
                : NextOf(shown, lamp, driver?.Name, live.Count > 1 ? live[1].Name : null, every);

            var dto = new TrainDto(
                project.Key, lamp, lampNext, landing,
                shown.Rows.Count + shown.Rides.Count, trunks,
                new TrainDriverDto(driver?.Name, driver?.LastSeenAt, act, live.Count > 1 ? live[1].Name : null, head is null ? null : last, every),
                rows, reviewRows, reviewRows.Count, BoardsOf(project),
                ElectionOf(project, election, reach, ownerByName, runners, head, driver, stalls, asides.GetValueOrDefault(project.Id) ?? []) with
                {
                    Restart = RestartOf(project, driver?.Name, act, head is null ? null : last, now, runners.GoneAfterSeconds, flips),
                    HearSeconds = runners.GoneAfterSeconds / 3,
                },
                parked);
            entries.Add((lamp, dto));

            if (driver is { } d) flips.Add(d.LastSeenAt.AddSeconds(runners.GoneAfterSeconds));
            foreach (var r in election.GetValueOrDefault(project.Id, []))
                if (r.LastHeardAt is { } heardAt) flips.Add(heardAt.AddSeconds(runners.GoneAfterSeconds));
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
            ordered, new TrainBoundsDto(runners.GoneAfterSeconds, runners.TrainStallSeconds, Math.Max(0, shareSeconds)),
            [.. DriverWalk.Describe.Select(d => new TrainTestDto(d.Id, d.Name))]);

        return new TrainShare.Built(answer, next);
    }

    /// <summary>
    /// One project's election: every runner the caller may see, with its standing in words, and how long the
    /// board has watched the head. <see cref="TrainElectionDto.Press"/> is filled in afterward, by
    /// <see cref="TrainsController"/> - never here, since whether the caller may press is the caller's own and
    /// must not be shared across callers the way the rest of this answer is.
    /// </summary>
    private static TrainElectionDto ElectionOf(
        EfHatchProject project, IReadOnlyDictionary<int, IReadOnlyList<ElectedRunner>> election, (bool All, Guid? PersonId) reach,
        IReadOnlyDictionary<string, Guid?> ownerByName, Runners runners, Dispatch.TrainRow? head,
        (string Name, DateTimeOffset LastSeenAt)? driver, IReadOnlyList<StallEvent> stalls, IReadOnlyList<Runners.RunnerAside> asides)
    {
        var elected = election.GetValueOrDefault(project.Id, []);
        var eligibleCount = elected.Count(r => r.Tests.Take(DriverWalk.Tests.Count).All(s => s.Result == WalkResult.Passed));

        // Those that pass every test now. A runner leaves nobody able to drive when it is the only one of these.
        var able = elected.Where(r => r.Tests.All(s => s.Result == WalkResult.Passed)).Select(r => r.Name).ToList();
        var asideOf = asides.ToDictionary(a => a.Name, StringComparer.Ordinal);
        var chosen = ChosenDriver.Of(project);

        var headStalls = project.TrainWatchedIssueId is { } watched
            ? stalls.Where(s => s.IssueId == watched).ToList()
            : [];

        var stalledAt = project.TrainStalledDriver is { } stalledName
            ? headStalls.FirstOrDefault(s => TrainWatch.StalledPayload(s.Payload).PassedOver == stalledName)?.At
            : null;

        var runnerRows = elected
            .Where(r => reach.All || ownerByName.GetValueOrDefault(r.Name) == reach.PersonId)
            .Select(r => new TrainRunnerDto(
                r.Name, r.RunningSince, r.LastHeardAt, [.. r.Tests.Select(t => CheckOf(t.Result))], r.Drives,
                WordsOf(r, project.Key, project.TrainStalledDriver, eligibleCount, runners.GoneAfterSeconds, stalledAt, driver?.Name, asideOf.GetValueOrDefault(r.Name), chosen),
                LeavesNone: able.Count == 1 && able[0] == r.Name,
                Chosen: chosen is not null && chosen.Runner == r.Name))
            .ToList();

        var watch = WatchOf(project, head, driver is not null, runners.TrainStallSeconds, headStalls);

        // A name is a key's name, so who may see the runner's row may see that it is set aside.
        var listed = asides
            .Where(a => reach.All || (ownerByName.TryGetValue(a.Name, out var owner) && owner == reach.PersonId))
            .Select(a => new TrainAsideDto(a.Name, a.By, a.At))
            .ToList();

        // A name is a key's name, so who may see the runner's row may see that it is chosen.
        TrainChosenDto? chosenDto = null;
        if (chosen is not null && (reach.All || (ownerByName.TryGetValue(chosen.Runner, out var chosenOwner) && chosenOwner == reach.PersonId)))
        {
            var row = elected.FirstOrDefault(r => r.Name == chosen.Runner);

            // A name no runner holds any longer reads as one never heard from, the first test it cannot pass.
            chosenDto = new TrainChosenDto(
                chosen.Runner, chosen.By, chosen.At, row?.Drives ?? false,
                row is null ? DriverWalk.Heard : row.FailedTest,
                row is null
                    ? "Cannot drive. It has never been heard from."
                    : WordsOf(row, project.Key, project.TrainStalledDriver, eligibleCount, runners.GoneAfterSeconds, stalledAt, driver?.Name, asideOf.GetValueOrDefault(row.Name), chosen),
                row?.Drives == true ? null : driver?.Name);
        }

        return new TrainElectionDto(runnerRows, watch, new TrainPressDto(false, null), SetAside: listed, Chosen: chosenDto);
    }

    /// <summary>
    /// The project's newest restart: who asked, which loops heard, and what the driver did after it. Null before the first
    /// press. The driver is silent once it has not heard it in twice <paramref name="goneAfterSeconds"/>; the instant that
    /// becomes true is added to <paramref name="flips"/>, since nothing is written when it does. What the driver did next is
    /// the later of its stored act and its newest comment on the head, either only where it came after the restart.
    /// </summary>
    private static TrainRestartDto? RestartOf(
        EfHatchProject project, string? driverName, ProjectTrainActDto? act, TrainWordsDto? last, DateTimeOffset now,
        int goneAfterSeconds, List<DateTimeOffset?> flips)
    {
        if (project.TrainRestartSeq <= 0 || project.TrainRestartAt is not { } at) return null;

        var heard = TrainRestarts.HeardOf(project);
        var silentAt = at.AddSeconds(2L * goneAfterSeconds);
        var driverHeard = driverName is not null && heard.Any(h => string.Equals(h.Runner, driverName, StringComparison.Ordinal));
        if (driverName is not null && !driverHeard && silentAt > now) flips.Add(silentAt);

        TrainRestartNextDto? next = null;
        if (act is not null && act.At > at)
        {
            var phrase = act.Act switch
            {
                TrainActKinds.Merged => "merged",
                TrainActKinds.BroughtCurrent => "brought current",
                TrainActKinds.PushedBack => "pushed back",
                TrainActKinds.OpenedPullRequest => "opened a pull request for",
                TrainActKinds.Landed => "landed",
                _ => act.Act,
            };
            next = new TrainRestartNextDto("act", $"{act.Runner} {phrase}{(act.IssueKey is null ? "" : " " + act.IssueKey)}", act.At);
        }

        if (last is not null && last.At > at && (next is null || last.At > next.At))
            next = new TrainRestartNextDto("comment", last.Text, last.At);

        return new TrainRestartDto(
            project.TrainRestartSeq, project.TrainRestartBy ?? "", at, heard, driverName is not null && !driverHeard && now >= silentAt, next);
    }

    /// <summary>One ticket in review, as the one scan and the bulk judge read it, before a project's driver is known.</summary>
    /// <param name="Landing">The landing judge's answer, for a ticket of a project that lands on its trunk.</param>
    /// <param name="Merged">The merge checks the board holds for the ticket.</param>
    /// <param name="Built">The build checks the board holds for the ticket.</param>
    /// <param name="Landings">The landings recorded for the ticket.</param>
    /// <param name="TrunkBuilds">The trunk builds the board holds for the repositories it landed in.</param>
    private sealed record ReviewCandidate(
        ScanRow Row, string Sentence, ReviewFacts? Facts, string? LandingKind, string? Landed, bool FixesTrunk, bool PreApproved,
        MergeWork.Judgement? Landing = null, IReadOnlyList<EfHatchMergeCheck>? Merged = null, IReadOnlyList<EfHatchBuildCheck>? Built = null,
        IReadOnlyList<EfHatchLanding>? Landings = null, IReadOnlyList<EfHatchTrunkBuild>? TrunkBuilds = null, string? Pause = null);

    /// <summary>Every project's tickets in review, and the earliest instant any of their judges changes with nothing written.</summary>
    private sealed record ReviewRead(Dictionary<int, List<ReviewCandidate>> ByProject, List<DateTimeOffset?> Flips);

    /// <summary>One <c>driver_stalled</c> event on a watched head, newest first.</summary>
    internal sealed record StallEvent(long IssueId, string? Payload, DateTimeOffset At);

    /// <summary>
    /// Every ticket in review the caller may see. The sentence is the one <c>GET /api/work/queue</c> gives the same row,
    /// taken from one scan of the board and never from a scan a row. The state comes from the review judge, asked of
    /// every row at once, so a board with six tickets in review reads exactly what a board with two does.
    /// </summary>
    private static async Task<ReviewRead> ReadReviewAsync(
        HatchContext db, Dispatch dispatch, Dispatch.TrainWalk walk, DateTimeOffset now, ScanLoad? given, CancellationToken ct)
    {
        var none = new ReviewRead([], []);

        var load = given ?? await dispatch.LoadAsync(ScanCaller.Trains, ct);
        var scan = await dispatch.ScanAsync(
            ScanCaller.Trains, 0, null, null, RepositoryDeclaration.Undeclared, false, ct, markDeadlocks: true, load: load);
        if (scan.Failure is not null || Columns.AwaitingReview(scan.Statuses) is not { } review) return none;

        var rows = scan.Rows.Where(r => r.From.Id == review.Id).ToList();
        if (rows.Count == 0) return none;

        var ids = rows.Select(r => r.Issue.Id).ToList();
        var merges = await dispatch.MergeChecksAsync(ids, ct);
        var builds = await dispatch.BuildChecksAsync(ids, ct);
        var outages = await dispatch.OutagesAsync(builds.Values, ct);

        var landing = rows.Where(r => LandingWork.Applies(r.Issue)).Select(r => r.Issue).ToList();
        var landings = landing.Count > 0 ? await dispatch.LandingsAsync(landing.Select(i => i.Id).ToList(), ct) : [];
        var trunkBuilds = landing.Count > 0
            ? await dispatch.TrunkBuildsAsync(landings.Values.SelectMany(l => l).Select(l => l.Canonical), ct)
            : [];

        var splitQuestions = await SplitRequests.TextsAsync(
            db, rows.Where(r => r.Issue.SplitAskedQuestionId is not null).Select(r => r.Issue.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);
        var fixes = walk.Outages.FixIssueIds;
        var advance = Columns.Advance(scan.Statuses, review) is { MergesPullRequest: true };
        var byProject = new Dictionary<int, List<ReviewCandidate>>();
        var flips = new List<DateTimeOffset?>();

        foreach (var row in rows)
        {
            var issue = row.Issue;
            var key = IssueKey.Format(issue.Project!.Key, issue.Number);
            var bound = issue.Project.Repositories.OrderBy(r => r.SortOrder).ToList();
            var level = scan.Gate.EffectivePreApproval(issue.Id).Level;
            var waitsOnKeys = (row.WaitsOn ?? []).Select(id => KeyOrNull(scan.Family, id)).OfType<string>().ToList();

            ReviewFacts? facts = null;
            string? landingKind = null, landed = null;
            string sentence;
            MergeWork.Judgement? landingJudged = null;
            IReadOnlyList<EfHatchMergeCheck> mergedChecks = [];
            IReadOnlyList<EfHatchBuildCheck> builtChecks = [];
            IReadOnlyList<EfHatchLanding> recordedLandings = [];
            IReadOnlyList<EfHatchTrunkBuild> landingBuilds = [];

            // A rider stays a rider, parked or not: it has no place in any line.
            var rides = scan.Gate.WaitingOn(issue.Id, scan.Statuses);
            // A ticket marked to be split is passed over the same way, and says what it waits on.
            var pause = rides is not null ? null
                : issue.SplitAskedAt is not null
                    ? SplitRequests.Waiting(issue.SplitAskedQuestionId is { } asked ? splitQuestions.GetValueOrDefault(asked) : null)
                : scan.Gate.IsPaused(issue.Id)
                    ? Dispatch.PausedFold(issue.Project.Key, scan.Gate.ProjectLevel(issue.Id), scan.Gate.Effective(issue.Id))!.Sentence
                    : null;

            if (pause is not null)
            {
                sentence = pause;
            }
            else if (rides is { } story)
            {
                facts = new ReviewFacts(story, false, null, default);
                sentence = row.Blocked ?? Dispatch.RidesSentence(story);
            }
            else if (LandingWork.Applies(issue))
            {
                var recorded = landings.GetValueOrDefault(issue.Id, []);
                var judged = LandingWork.Judge(bound, recorded, trunkBuilds, issue.Project.ChecksRequired, now);
                landingKind = judged.Kind;
                landingJudged = judged;
                recordedLandings = recorded;
                landingBuilds = trunkBuilds;
                landed = LandingWork.Counted(bound, recorded).OrderBy(l => l.Canonical, StringComparer.Ordinal)
                    .Select(l => l.ContainedBy ?? l.Sha).FirstOrDefault();
                sentence = row.Blocked ?? row.ClearNote ?? judged.Sentence;
                flips.Add(LandingWork.NextFlip(trunkBuilds, now));
            }
            else
            {
                var merged = merges.GetValueOrDefault(issue.Id, []);
                var built = builds.GetValueOrDefault(issue.Id, []);
                mergedChecks = merged;
                builtChecks = built;
                var judged = ReviewWork.Judge(
                    issue, merged, built, issue.RecordedBranch, level,
                    new ReviewWork.Carry(
                        key, !string.IsNullOrWhiteSpace(issue.PullRequestUrl) || WaitingPullRequest.Has(issue),
                        scan.Family.Children(issue.Id).Count > 0, advance),
                    outages,
                    mayBringCurrent: ReviewWork.MayWorkBranch(issue.Project.RunnersWorkContributions,
                        RecordedBranches.OwnPullRequest(issue.PullRequestUrl, issue.Contribution?.PullRequestUrl),
                        issue.Contribution?.PreApprovedFor is not null));
                facts = new ReviewFacts(
                    null, WaitingPullRequest.Has(issue) && string.IsNullOrWhiteSpace(issue.PullRequestUrl),
                    row.HopKind, judged, row.HumanWork ? BlockedKinds.Person : row.BlockedKind, waitsOnKeys);
                sentence = row.Blocked ?? row.ClearNote ?? judged.Fold ?? judged.Work ?? "";
                flips.Add(MergeWork.NextFlip(built, issue.PullRequestHeadSince, issue.PullRequestHeadSha, now));
            }

            if (!byProject.TryGetValue(issue.ProjectId, out var list)) byProject[issue.ProjectId] = list = [];
            list.Add(new ReviewCandidate(row, sentence, facts, landingKind, landed, fixes.Contains(issue.Id), level == PreApprovalLevels.PreApproved,
                landingJudged, mergedChecks, builtChecks, recordedLandings, landingBuilds, pause));
        }

        // The board's own order, as the merge train takes it: priority, the ticket that fixes the trunk, then the column's.
        foreach (var list in byProject.Values)
            list.Sort((a, b) =>
            {
                var byLevel = b.Row.EffectivePriority.CompareTo(a.Row.EffectivePriority);
                if (byLevel != 0) return byLevel;
                var byFix = (a.FixesTrunk ? 0 : 1).CompareTo(b.FixesTrunk ? 0 : 1);
                if (byFix != 0) return byFix;
                var byRank = a.Row.Issue.Rank.CompareTo(b.Row.Issue.Rank);
                return byRank != 0 ? byRank : a.Row.Issue.Id.CompareTo(b.Row.Issue.Id);
            });

        return new ReviewRead(byProject, flips);
    }

    /// <summary>The key of an issue the scan loaded, or null for an id it did not.</summary>
    private static string? KeyOrNull(FamilyGate family, long id)
    {
        try { return family.KeyOf(id); }
        catch (KeyNotFoundException) { return null; }
    }

    /// <summary>The trunk's name, and its build as the worst across the project's trunks, so one failing repository is not hidden.</summary>
    internal static (string Name, string Build) TrunkWordsOf(IReadOnlyList<TrainTrunkDto> trunks) =>
        (trunks.Select(t => t.Trunk).FirstOrDefault(t => t.Length > 0) ?? "its trunk",
            trunks.Any(t => t.Build == TrainBuilds.Fails) ? TrainBuilds.Fails
            : trunks.Any(t => t.Build == TrainBuilds.Runs) ? TrainBuilds.Runs
            : trunks.Count == 0 || trunks.Any(t => t.Build == TrainBuilds.Unknown) ? TrainBuilds.Unknown
            : TrainBuilds.Passes);

    private static TrainRowDto ReviewRowOf(
        ReviewCandidate c, int index, ReviewCandidate? ahead, ReviewCandidate? behind, int rank, string? driver, string? fixKey, string? headKey,
        IReadOnlyList<TrainTrunkDto> trunks, IReadOnlyList<TrainEventDto> events, int? driverInterval)
    {
        var issue = c.Row.Issue;
        var tags = new List<string>();
        if (c.FixesTrunk) tags.Add(TrainTags.FixesTrunk);
        if (c.PreApproved) tags.Add(TrainTags.PreApproved);

        string state;
        IReadOnlyList<TrainMoverDto> next;
        IReadOnlyList<TrainStepDto> steps;
        IReadOnlyList<TrainQuestionDto> questions;
        var bound = issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList();
        if (c.LandingKind is { } kind)
        {
            state = LandingStateOf(kind);
            next = LandingMoversOf(state, driver, fixKey, driverInterval);
            steps = TrainsWhy.LandingStepsOf(state, next, driver);
            questions = TrainsWhy.LandingQuestionsOf(
                c.Landing!.Value, TrainsWhy.Checks.OfLanding(c.Landings ?? [], c.TrunkBuilds ?? [], trunks));
        }
        else
        {
            state = ReviewStateOf(c.Facts!);
            next = ReviewMoversOf(c.Facts!, state, driver, fixKey, driverInterval);
            steps = TrainsWhy.ReviewStepsOf(state, next, driver, headKey, fixKey);
            var carried = c.Row.Blocked is not null || c.Facts!.HopKind is not null;
            questions = TrainsWhy.ReviewQuestionsOf(
                c.Facts!, state, c.Sentence, carried,
                TrainsWhy.Checks.Of(TrainsWhy.Walk.Review, bound, c.Merged ?? [], c.Built ?? [], trunks));
        }

        return new TrainRowDto(
            null, IssueKey.Format(issue.Project!.Key, issue.Number), issue.Title, issue.Type,
            PriorityLevels.Name(c.Row.EffectivePriority), c.Row.EffectiveFrom, tags, issue.PullRequestUrl,
            state, c.Sentence, next, c.LandingKind is null ? null : c.Landed,
            TrainsWhy.WhyOf(
                index + 1, c.Row.EffectivePriority, c.Row.EffectiveFrom, c.FixesTrunk,
                ahead is null ? null : new TrainsWhy.Ahead(
                    IssueKey.Format(ahead.Row.Issue.Project!.Key, ahead.Row.Issue.Number), ahead.Row.EffectivePriority, ahead.FixesTrunk),
                behind is null ? null : new TrainsWhy.Behind(
                    IssueKey.Format(behind.Row.Issue.Project!.Key, behind.Row.Issue.Number), behind.Row.EffectivePriority, behind.FixesTrunk),
                rank, "review", TrunkWordsOf(trunks).Name, TrunkWordsOf(trunks).Build),
            steps, questions, events);
    }

    /// <summary>A parked ticket in review: the pause's sentence, and no landing, place, why or steps.</summary>
    private static TrainRowDto ParkedReviewRowOf(ReviewCandidate c)
    {
        var issue = c.Row.Issue;
        return new TrainRowDto(
            null, IssueKey.Format(issue.Project!.Key, issue.Number), issue.Title, issue.Type,
            PriorityLevels.Name(c.Row.EffectivePriority), c.Row.EffectiveFrom, [], issue.PullRequestUrl,
            TrainStates.Parked, c.Sentence, ParkedMovers);
    }

    /// <summary>A parked ticket in the merge column: listed apart from the line, with no place in it.</summary>
    private static TrainRowDto ParkedRowOf(EfHatchProject project, Dispatch.TrainPark park) => new(
        null, IssueKey.Format(project.Key, park.Issue.Number), park.Issue.Title, park.Issue.Type,
        PriorityLevels.Name(park.Level), park.FromKey, [], park.Issue.PullRequestUrl,
        TrainStates.Parked, park.Sentence, ParkedMovers);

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
