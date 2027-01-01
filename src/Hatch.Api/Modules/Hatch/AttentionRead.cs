using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything <c>GET /api/attention</c> answers, read from a load the caller
/// already holds, so a second reader can ask for the same rows without writing
/// the rules again.
/// </summary>
public sealed class AttentionRead(HatchContext db, IActorDirectory actors, Runners runners, TimeProvider time, Dispatch dispatch, BackupService backup, IAuthService keys, GooseWatch gooseWatch, IOptions<HatchOptions> options, ICallerIdentity caller, RunnerSessions sessions, IOptions<AuthOptions> auth, TrainShare? trainShare = null)
{
    /// <param name="runnerFailuresFor">
    /// The person the runner failures are read for, where nobody is calling: a chat listener has no request, so
    /// the caller names nobody and the person's own runners would be lost. Null asks the caller, as always.
    /// </param>
    public async Task<AttentionDto> ReadAsync(ScanLoad load, CancellationToken ct, EfPerson? runnerFailuresFor = null)
    {
        var exhausted = await ExhaustedRunnersAsync(ct);

        // What is wrong with the runners this reader is sent - whatever the board's shape.
        var runnerFailures = await RunnerFailuresAsync(ct, runnerFailuresFor);

        var statuses = load.Statuses;

        // Only the ancestor walk MergeWork.Judge needs below, for a
        // pre-approved review row - not the full DependencyGate, which this
        // endpoint has no dependency-gating need for.
        var tree = load.Tree;

        // This reader's own view of that tree, read once: the questions below find their
        // ambition in it, and the project line and the human-work list are disclosed through it.
        var reader = tree.WithVisible(await PriorityTree.VisibleIdsAsync(db, ct));

        // A parked issue waits on nobody, so no list below that is about one ticket
        // names it. Off the whole-board tree, so it costs no statement. See
        // PriorityTree.IsParked.
        var parked = tree.OrderedIds.Where(tree.IsParked).ToHashSet();

        // Every open question still waiting on somebody - not one on an issue
        // that has already shipped or been deferred, which nobody is going to
        // answer, and not one on a parked issue, which stays open and waits.
        var waiting = (await Questions.WaitingAsync(db, ct)).NotForSplit();
        if (parked.Count > 0)
        {
            var parkedIds = parked.ToList();
            waiting = waiting.Where(c => !parkedIds.Contains(c.IssueId));
        }

        var questions = await Questions.ProjectAsync(db, waiting, ct, reader, time, actors);

        // Not among the questions above, which leave parked work out: a split a session made that no person has
        // seen, or one whose day to look again has come, is on the Ballot all the same, so the row that opens it
        // counts it. By question, so one that is both counts once.
        var parkedOnBallot = ParkedOnBallot.Cards(
            await ParkedOnBallot.ReadAsync(db, time.GetUtcNow(), ct), parked.Contains).Count;

        // A repository's trunk is nobody's issue, so this does not wait on
        // there being a review column at all - a person's row here even on a
        // board too short to have one. The same failing rule the branch builds
        // use: a check that has failed counts while the rest are still running.
        var failingTrunks = await db.TrunkBuilds.AsNoTracking()
            .Where(TrunkBuildFailing.Where)
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .OrderBy(t => t.Canonical).ThenBy(t => t.Trunk)
            .ToListAsync(ct);

        // The project that binds each trunk, so the File a bug? dialog can ask
        // whether this person may pre-approve there - as /trunk-builds sends it.
        var trunkWinners = await ProjectRepositoryBinding.WinnersAsync(
            db, failingTrunks.Select(t => t.Canonical).Distinct().ToList(), ct);
        var trunkBuilds = failingTrunks
            .Select(t => TrunkBuildProjection.Project(t, trunkWinners.TryGetValue(t.Canonical, out var w) ? w.Key : null))
            .ToList();

        // The same read as the rest, never a second poll of its own - and
        // whatever the board's shape, as the trunk builds are.
        var backupRow = backup.Attention();

        // The queue's own verdict, unnarrowed, so the scan runs the fixpoint over
        // its own rows and this list and the queue's marked rows cannot disagree.
        // Whatever the board's shape: a ring needs no review column to be read.
        var deadlocked = (await dispatch.ScanAsync(ScanCaller.Attention, 0, null, null, RepositoryDeclaration.Undeclared, false, ct, markDeadlocks: true, load: load))
            .Rows
            .Where(r => r.Deadlocked && !parked.Contains(r.Issue.Id))
            .Select(r => new DeadlockedDto(IssueKey.Format(r.Issue.Project!.Key, r.Issue.Number), r.Issue.Title, r.Issue.Type, r.Blocked!))
            .ToList();

        // The moves every live runner's own declaration folds on a model or a
        // development dependency, and nothing else - whatever the board's shape.
        // This class holds Runners, so the cutoff comes from here.
        var waitingOnARunner = await dispatch.WaitingOnARunnerAsync(ScanCaller.Attention, 0, runners.Cutoff(time.GetUtcNow()), ct, load);

        // The issues held only because a level or pull from another project is
        // not honoured, read for this reader: an ancestor they cannot see is
        // never named. Whatever the board's shape, as the list above is.
        var heldAtProjectLine = (await dispatch.HeldAtProjectLineAsync(ScanCaller.Attention, ct, load))
            .Where(h => !parked.Contains(h.Row.Issue.Id))
            .Select(h =>
            {
                var hide = reader.Disclose(h.Row.Issue.Id).Key(DisclosedValues.PreApprovalPassedOver, h.Line.FromKey) is null;
                var projectKey = h.Row.Issue.Project!.Key;
                return new ProjectLineHeldDto(
                    IssueKey.Format(projectKey, h.Row.Issue.Number), h.Row.Issue.Title, h.Row.Issue.Type, projectKey,
                    Dispatch.AcrossSentence(h.Line, projectKey, hide));
            })
            .ToList();

        // A stalled train is a project's, not a column's - whatever the board's shape.
        var trainStalled = await TrainStalledAsync(ct);

        // Which trains stand is the dialog's own answer - its lamp function and its scope - so the
        // train button's pip and the dialog cannot disagree. It adds to no count.
        var standingTrains = (await TrainsRead.AnswerAsync(db, dispatch, runners, keys, actors, caller, auth, time, trainShare, ct, load))
            .Trains.Where(t => t.Lamp == TrainLamps.Standing).Select(t => t.Project).ToList();

        // So is a runner acting on a train it was not elected to drive.
        var unelectedDrivers = await UnelectedDriversAsync(ct);

        // What the goose found, and whether it is still looking - both whatever the board's shape.
        var findings = await FindingsAsync(ct);
        var goose = await GooseAsync(ct);

        // The part reads every project, so only an admin whose scope is not narrowed is told it has stopped.
        var part = await IsAdminAsync(ct) && db.ScopeUnbounded
            ? await PartWatch.JudgeAsync(db, keys, gooseWatch, time.GetUtcNow(), ct)
            : null;

        // The projects whose clear implementation steps one live runner, or none, can take.
        var runnerCapacity = await dispatch.RunnerCapacityAsync(ScanCaller.Attention, 0, runners.Cutoff(time.GetUtcNow()), ct, load);

        // Every issue a person held or the board marked stalled, and every open issue that is
        // human work, both in board order and whatever the board's shape, from one read. Both
        // sets of ids come off the tree - open, and either stalled or human by the same walk
        // that names each - so only those few rows are read and no issue is searched for; the
        // stalled fold is the queue's own, so this list and the queue's rows cannot disagree
        // about who it waits on.
        // The query filter keeps both to what this reader sees; the walk uses the whole tree,
        // since an issue under an ancestor they cannot see is still human work - only the
        // ancestor's name is withheld. A local issue is its own value, not this one.
        var humanWorkIds = tree.OrderedIds
            .Where(id => tree.IsOpen(id) && !parked.Contains(id) && tree.HumanWorkNames(id).Effective == HumanWorkValues.Human)
            .ToHashSet();
        var listedIds = tree.OrderedIds
            .Where(id => tree.IsOpen(id) && !parked.Contains(id) && tree.Stall(id) is var stall && (stall.Held || stall.StalledAt is not null))
            .Union(humanWorkIds)
            .ToList();
        var candidates = await db.Issues.AsNoTracking()
            .Where(i => listedIds.Contains(i.Id))
            .OrderBy(i => i.Status!.SortOrder).ThenBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.Type, i.Title, i.StalledAt, i.StalledWhy, i.Held, i.HumanNoteDo, i.HumanNoteMinutes, i.HumanNoteWith, i.ReadyAt, i.ReadyAtHasTime })
            .ToListAsync(ct);
        var stalledCandidates = candidates.Where(i => i.StalledAt != null || i.Held).ToList();
        var marked = stalledCandidates.Where(i => i.StalledAt is not null).Select(i => i.Id).ToList();
        var letGoCounts = marked.Count > 0 ? await LetGo.CountsAsync(db, marked, ct) : [];
        var stalledNow = time.GetUtcNow();
        var stalled = stalledCandidates.Select(c =>
        {
            var letGo = c.StalledAt is not null ? letGoCounts.GetValueOrDefault(c.Id, 0) : 0;
            var blocking = Dispatch.StalledFold(c.Held, c.StalledAt, c.StalledWhy, letGo, dispatch.StallResumeSeconds, dispatch.StallResumeLimit, stalledNow);
            var kind = blocking is { Kind: BlockedKinds.Person } ? StalledKinds.Person : StalledKinds.Loop;
            return new StalledIssueDto(IssueKey.Format(c.ProjectKey, c.Number), c.Title, c.Type, c.StalledAt, c.StalledWhy, c.Held, letGo, blocking?.Sentence, kind);
        }).ToList();

        // Ready only - not paused, own start date not ahead, nothing open it waits
        // on - the same rule HumanWorkStates.Read gives the board and the cards.
        // Judged at UTC offset 0: /api/attention and the chat reader take no
        // offsetMinutes, so a start date with an hour can read differently here
        // than on the board for some hours on the day a ticket starts.
        var humanWorkToday = Dispatch.DayNumber(time.GetUtcNow(), 0);
        var humanWork = new List<HumanWorkRowDto>();
        foreach (var c in candidates.Where(c => humanWorkIds.Contains(c.Id)
            && HumanWorkStates.Read(load.Dependencies, c.Id, c.ReadyAt, c.ReadyAtHasTime, parked.Contains(c.Id), humanWorkToday, 0).Ready))
        {
            var (_, _, fromKey) = tree.HumanWorkNames(c.Id);
            humanWork.Add(new HumanWorkRowDto(
                IssueKey.Format(c.ProjectKey, c.Number), c.Title, c.Type,
                reader.Disclose(c.Id).Key(DisclosedValues.HumanWork, fromKey),
                c.HumanNoteDo is null && c.HumanNoteMinutes is null && c.HumanNoteWith is null
                    ? null
                    : new HumanNoteDto(c.HumanNoteDo, c.HumanNoteMinutes, c.HumanNoteWith)));
        }

        // A board too short to have a review column has nothing in review, and
        // that is an answer rather than an error: the section draws its empty
        // state and the control stays quiet about a half that cannot exist here.
        if (Columns.AwaitingReview(statuses) is not { } review)
            return new AttentionDto([], 0, questions, [], TrunkBuilds: trunkBuilds, ExhaustedRunners: exhausted, Deadlocked: deadlocked, Backup: backupRow, WaitingOnARunner: waitingOnARunner, TrainStalled: trainStalled, RunnerCapacity: runnerCapacity, Stalled: stalled, StallResumeSeconds: dispatch.StallResumeSeconds, HeldAtProjectLine: heldAtProjectLine, Findings: findings, Goose: goose, RunnerFailures: runnerFailures, UnelectedDrivers: unelectedDrivers, StandingTrains: standingTrains, HumanWork: humanWork, Part: part, ParkedOnBallot: parkedOnBallot);

        // The column's own order, which is the board's: (Rank, Id), the same
        // ordering BoardController slices its columns with, so a row here sits
        // where the eye already found it on the board.
        var read = await AttentionReviews.ReadAsync(db, actors, dispatch, runners, time.GetUtcNow(), tree, statuses, review, ct, load);
        var inReview = read.InReview;
        var bound = read.Bound;
        var landingsByIssue = read.LandingsByIssue;
        var landedBuilds = read.LandedBuilds;
        var conflicted = read.Conflicted;
        var conflicts = read.Conflicts;
        var failed = read.Failed;
        var failingBuilds = read.FailingBuilds;
        var contributionsHeld = read.ContributionsHeld;
        var heldIds = read.HeldIds;
        var reviews = read.Reviews.Select(r => r.Dto).ToList();

        var closesTo = Columns.Closes(statuses, review);
        var family = closesTo is not null ? load.Family : null;

        // A trunk-landing issue stops being "without a pull request" once its
        // landing is recorded: it was never going to have one, and where it
        // stands from there is LandingWork's to say - see landingHeld below.
        var withoutPr = inReview.Count(i =>
            string.IsNullOrWhiteSpace(i.PullRequestUrl)
            && !NoCode.Declared(i.NoCode)
            && !WaitingPullRequest.Has(i.WaitingPrTitle)
            && !(LandingWork.Applies(i.Landing, i.PullRequestUrl) && landingsByIssue.ContainsKey(i.Id))
            && !(family is not null
                && tree.EffectivePreApproval(i.Id).Level == PreApprovalLevels.PreApproved
                && family.Children(i.Id).Count > 0
                && (IssueTypeKinds.RunsChildren(i.Type, hasChildren: true)
                    ? family.EpicFold(i.Id, statuses) is null
                    : family.OpenChildren(i.Id).Count == 0)));

        var reviewsHeldBack = inReview.Count(i => !string.IsNullOrWhiteSpace(i.PullRequestUrl)
            && !NoCode.Declared(i.NoCode)
            && !heldIds.Contains(i.Id)
            && (conflicted.ContainsKey(i.Id) || failed.ContainsKey(i.Id)));

        // Only the ones the judge holds: a landing still waiting on its trunk
        // build, or one that is good to go, is the loop's and not a person's.
        var landingHeld = new List<LandingHeldDto>();
        foreach (var i in inReview.Where(r => LandingWork.Applies(r.Landing, r.PullRequestUrl)))
        {
            var judged = LandingWork.Judge(
                bound.TryGetValue(i.ProjectId, out var landedRepos) ? landedRepos : [],
                landingsByIssue.TryGetValue(i.Id, out var landed) ? landed : [],
                landedBuilds, i.ChecksRequired, time.GetUtcNow());

            if (judged.Kind == WorkKinds.Hold)
                landingHeld.Add(new LandingHeldDto(IssueKey.Format(i.ProjectKey, i.Number), i.Title, i.Type, judged.Sentence));
        }

        // A declared issue the close hop would carry is the board's. One that is
        // neither pre-approved nor in a project whose NoCodeCloses is on stays in
        // review for a person, with the reason it gave: it is not a row in
        // Reviews, whether or not an empty pull request is recorded beside the
        // declaration, and is not "without" one.
        var noCodeHeld = inReview
            .Where(i => NoCode.Declared(i.NoCode)
                && tree.EffectivePreApproval(i.Id).Level != PreApprovalLevels.PreApproved
                && !i.NoCodeCloses)
            .Select(i => new NoCodeHeldDto(IssueKey.Format(i.ProjectKey, i.Number), i.Title, i.Type, i.NoCode!))
            .ToList();

        var approvedHeld = new List<ApprovedHeldDto>();
        var approvedWaiting = new List<ApprovedWaitingDto>();

        if (Columns.Merges(statuses) is { } merges)
        {
            var inMerges = await MergesRow.ReadAsync(db.Issues.AsNoTracking()
                .Where(i => i.StatusId == merges.Id)
                .OrderBy(i => i.Rank).ThenBy(i => i.Id), ct);
            inMerges = inMerges.Where(i => !parked.Contains(i.Id)).ToList();

            var mergeIds = inMerges.Select(i => i.Id).ToList();

            var mergeChecksForMerges = await db.MergeChecks.AsNoTracking()
                .Where(m => mergeIds.Contains(m.IssueId))
                .OrderBy(m => m.Canonical)
                .ToListAsync(ct);
            var mergesByIssueForMerges = mergeChecksForMerges.GroupBy(m => m.IssueId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());

            var buildChecksForMerges = await db.BuildChecks.AsNoTracking()
                .Where(b => mergeIds.Contains(b.IssueId))
                .OrderBy(b => b.Canonical)
                .ToListAsync(ct);
            var buildsByIssueForMerges = buildChecksForMerges.GroupBy(b => b.IssueId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());
            var outagesForMerges = inMerges.Count > 0 ? await TrunkOutages.OpenFixesAsync(db, actors, ct) : TrunkOutageMap.Empty;

            foreach (var issue in inMerges)
            {
                var merged = mergesByIssueForMerges.TryGetValue(issue.Id, out var mv) ? mv : [];
                var built = buildsByIssueForMerges.TryGetValue(issue.Id, out var bv) ? bv : [];

                var j = MergeWork.Judge(
                    issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                    merged, built, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, time.GetUtcNow(), review.Name,
                    pullRequestHeadSince: issue.PullRequestHeadSince, recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
                    outages: outagesForMerges, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number));

                var key = IssueKey.Format(issue.Project!.Key, issue.Number);
                if (j.Kind is WorkKinds.Hold or WorkKinds.Pushback)
                    approvedHeld.Add(new ApprovedHeldDto(key, issue.Title, issue.Type, issue.PullRequestUrl, j.Sentence));
                else
                    approvedWaiting.Add(new ApprovedWaitingDto(key, issue.Title, issue.Type, issue.PullRequestUrl, j.Kind, j.Sentence));
            }
        }

        return new AttentionDto(
            reviews, withoutPr, questions, conflicts, failingBuilds, reviewsHeldBack, trunkBuilds, exhausted,
            approvedHeld, approvedWaiting, landingHeld, noCodeHeld, deadlocked, backupRow, waitingOnARunner, trainStalled, runnerCapacity, stalled, dispatch.StallResumeSeconds,
            ContributionsHeld: contributionsHeld, HeldAtProjectLine: heldAtProjectLine, Findings: findings, Goose: goose, RunnerFailures: runnerFailures, UnelectedDrivers: unelectedDrivers, StandingTrains: standingTrains, HumanWork: humanWork, Part: part, ParkedOnBallot: parkedOnBallot);
    }

    /// <summary>
    /// Every open finding, longest-standing first. The entity's query filter has
    /// already left out another project's findings, and every finding that names
    /// no project, for a caller whose scope is narrowed - so there is no second
    /// filter here to drift from it.
    /// </summary>
    private async Task<IReadOnlyList<AttentionFindingDto>> FindingsAsync(CancellationToken ct)
    {
        var rows = await db.GooseFindings.AsNoTracking()
            .Include(f => f.Project).Include(f => f.BugIssue).ThenInclude(i => i!.Project)
            .Where(f => f.ClosedAt == null)
            .OrderBy(f => f.BeganAt).ThenBy(f => f.Id)
            .ToListAsync(ct);

        return rows.Select(f =>
        {
            var issueKey = GooseFindings.IssueKey(f, f.Project?.Key);
            return new AttentionFindingDto(
                f.Id, f.Check, f.Project?.Key, f.Sentence, f.BeganAt, f.OpenedAt,
                f.BugIssue is { } bug ? IssueKey.Format(bug.Project!.Key, bug.Number) : null,
                issueKey);
        }).ToList();
    }

    /// <summary>
    /// The goose's last sweep and whether it has stopped, by this read's own
    /// clock - <see cref="GooseWatch.JudgeAsync"/>, the one rule.
    /// </summary>
    private Task<AttentionGooseDto> GooseAsync(CancellationToken ct) =>
        GooseWatch.JudgeAsync(db, gooseWatch, options.Value, time.GetUtcNow(), ct);

    /// <summary>
    /// Every runner out of Claude usage that is still being heard from, soonest
    /// reset first. Nothing sweeps this: a reset that has passed, or a runner
    /// that has gone quiet, simply is not in the list the next time somebody
    /// asks - the same lazy expiry the rest of <see cref="Runners"/> uses.
    /// </summary>
    private async Task<IReadOnlyList<ExhaustedRunnerDto>> ExhaustedRunnersAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        var candidates = await db.LegacyRunners.AsNoTracking()
            .Where(r => r.ExhaustedUntil != null)
            .Select(r => new { r.Name, r.Where, r.LastSeenAt, r.ExhaustedUntil })
            .ToListAsync(ct);

        return candidates
            .Where(r => r.ExhaustedUntil!.Value > now && runners.IsHere(r.LastSeenAt, now))
            .OrderBy(r => r.ExhaustedUntil)
            .Select(r => new ExhaustedRunnerDto(r.Name, r.Where, r.ExhaustedUntil!.Value))
            .ToList();
    }

    /// <summary>
    /// Every current failure of the runners this reader is sent, longest-standing
    /// first. What is current is <see cref="RunnerFailures.Current"/>'s - an
    /// ended row and a runner gone quiet are simply not in it - so this writes
    /// no second rule, and nothing sweeps.
    /// </summary>
    /// <remarks>
    /// Narrower than the Runners page, where any signed-in person sees every
    /// runner: a failure is a thing the person who can fix it is told, so an
    /// owned runner is sent to its owner, and one that belongs to nobody to an
    /// admin. The wall off sends all, since nobody there is anybody in particular.
    /// A key is sent what its owner would be.
    /// </remarks>
    private async Task<IReadOnlyList<AttentionRunnerFailureDto>> RunnerFailuresAsync(CancellationToken ct, EfPerson? named = null)
    {
        var open = await db.RunnerFailures.AsNoTracking()
            .Where(f => f.EndedAt == null)
            .ToListAsync(ct);
        if (open.Count == 0) return [];

        var now = time.GetUtcNow();
        var wallOff = !auth.Value.Enabled;
        var principal = wallOff ? null : named?.Id ?? (await actors.PrincipalAsync(ct))?.Id;
        var admin = !wallOff && (named is not null ? named.Role >= PersonRole.Admin : await IsAdminAsync(ct));

        var failures = new List<AttentionRunnerFailureDto>();
        foreach (var runner in await Runner.JoinAsync(db, keys, ct))
        {
            var sent = wallOff
                || (runner.OwnerPersonId is { } owner ? principal == owner : admin || principal is null);
            if (!sent) continue;

            failures.AddRange(RunnerFailures.Current(open, runner, sessions, now)
                .Select(f => new AttentionRunnerFailureDto(runner.Name, f.Where, f.Kind, f.Why, f.BeganAt)));
        }

        return failures
            .OrderBy(f => f.BeganAt).ThenBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Kind, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Whether the reader is an admin: a person's own role, or the calling key's owner's.</summary>
    private async Task<bool> IsAdminAsync(CancellationToken ct) =>
        await caller.PersonAsync(ct) is { Role: >= PersonRole.Admin }
        || await caller.ApiKeyAsync(ct) is { Owner.Role: >= PersonRole.Admin };

    /// <summary>
    /// Every project whose merge train has passed over every runner that could
    /// drive it, with the head issue the newest pass-over was written on. The
    /// head is not on the project: the newest <c>driver_stalled</c> event naming
    /// a runner on the project's roster carries it, and a project with no such
    /// event - its issue was deleted - is left out rather than given a head.
    /// A project with a live eligible runner not yet tried is still being
    /// worked, so it is not listed.
    /// </summary>
    private async Task<IReadOnlyList<TrainStalledDto>> TrainStalledAsync(CancellationToken ct)
    {
        var stalled = await db.Projects.AsNoTracking()
            .Where(p => p.TrainStalledDrivers != "[]")
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name, p.TrainStalledDrivers })
            .ToListAsync(ct);

        if (stalled.Count == 0) return [];

        // Covered only when no live eligible runner is missing from the roster:
        // a project nobody is eligible for has no entry and is covered by
        // whatever it has already passed over.
        var eligible = await runners.EligibleNamesAsync(db, keys, time.GetUtcNow(), ct);
        var covered = stalled
            .Select(p => (Project: p, Roster: RunnerTagColumn.Read(p.TrainStalledDrivers)))
            .Where(p => p.Roster.Count > 0
                && eligible.GetValueOrDefault(p.Project.Id, []).All(name => p.Roster.Contains(name, StringComparer.Ordinal)))
            .ToList();

        if (covered.Count == 0) return [];

        var ids = covered.Select(p => p.Project.Id).ToArray();

        // One row a project: its newest pass-over naming a runner on its roster, however
        // many it has had. The in-memory provider the controller tests run on takes no raw
        // SQL, so there every pass-over is read and the loop below picks the same one.
        var passOvers = db.Database.IsRelational()
            ? db.IssueEvents.FromSqlRaw(NewestPassOverSql, ids)
            : db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.DriverStalled && ids.Contains(e.Issue!.ProjectId));
        var events = await passOvers.AsNoTracking()
            .Select(e => new { e.Id, e.At, e.Payload, e.Issue!.ProjectId, e.Issue.Number, e.IssueId })
            .ToListAsync(ct);

        // In memory: ordering a DateTimeOffset in SQL is not portable across providers.
        var newestFirst = events.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).ToList();

        var rows = new List<(string ProjectKey, string ProjectName, string PassedOver, string? Elected, long IssueId, string HeadKey, DateTimeOffset At)>();
        foreach (var (project, roster) in covered)
        {
            foreach (var e in newestFirst.Where(e => e.ProjectId == project.Id))
            {
                var (passedOver, elected) = TrainWatch.StalledPayload(e.Payload);
                if (passedOver is null || !roster.Contains(passedOver, StringComparer.Ordinal)) continue;

                rows.Add((project.Key, project.Name, passedOver, elected, e.IssueId, IssueKey.Format(project.Key, e.Number), e.At));
                break;
            }
        }

        if (rows.Count == 0) return [];

        // Why it stalled is whatever the head's newest comment says: a driver
        // that skips a head comments the reason on it. Only that one comment is
        // read back for each head, since a comment can run to 100 KB - by a
        // subquery a head, which looks at that head's comments and no others.
        var headIds = rows.Select(r => r.IssueId).ToList();
        var reasons = await db.Issues.AsNoTracking()
            .Where(i => headIds.Contains(i.Id))
            .Select(i => new
            {
                i.Id,
                Body = i.Comments.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Select(c => c.Body).FirstOrDefault(),
            })
            .ToDictionaryAsync(i => i.Id, i => i.Body, ct);

        return rows
            .Select(r => new TrainStalledDto(r.ProjectKey, r.ProjectName, r.PassedOver, r.Elected, r.HeadKey, r.At, reasons.GetValueOrDefault(r.IssueId)))
            .ToList();
    }

    // For each project, one walk of its pass-overs from the newest, stopping at the first
    // that names a runner on its roster. Filtering by the roster here, rather than taking
    // the newest few, gives the same row as reading them all. jsonb_exists is the ? operator,
    // which a parameterised command cannot spell. {0} is the project ids.
    private const string NewestPassOverSql =
        "SELECT n.* FROM " + HatchContext.Schema + "." + "\"Projects\" AS p " +
        "CROSS JOIN LATERAL (" +
        "SELECT e.* FROM " + HatchContext.Schema + "." + "\"IssueEvents\" AS e " +
        "JOIN " + HatchContext.Schema + "." + "\"Issues\" AS i ON i.\"Id\" = e.\"IssueId\" " +
        "WHERE e.\"Kind\" = '" + EfHatchIssueEvent.DriverStalled + "' AND i.\"ProjectId\" = p.\"Id\" " +
        "AND jsonb_exists(p.\"TrainStalledDrivers\", e.\"Payload\"->>'passedOver') " +
        "ORDER BY e.\"At\" DESC, e.\"Id\" DESC LIMIT 1) n " +
        "WHERE p.\"Id\" = ANY({0})";

    /// <summary>
    /// Every project whose merge train a runner that was not its elected
    /// driver has been acting on for longer than the runner-gone bound, read
    /// off the project's stored last-act fields alone (HA-2948): the last act
    /// was not elected, the unbroken run of such acts - first act to newest -
    /// outlasted <see cref="Runners.GoneAfterSeconds"/>, and the newest act is
    /// within <see cref="Runners.RetentionSeconds"/> of now. A lone act never
    /// lists: that is the election moving between a loop's ask and its act.
    /// A run that went quiet and then acts again is still one run, so its
    /// first new act lists at once. The elected driver now is a fact about now,
    /// so it is read fresh and never stored.
    /// </summary>
    private async Task<IReadOnlyList<UnelectedDriverDto>> UnelectedDriversAsync(CancellationToken ct)
    {
        var candidates = await db.Projects.AsNoTracking()
            .Where(p => p.TrainActElected == false && p.TrainOffElectionSince != null)
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name, p.TrainActBy, p.TrainActKind, p.TrainActIssueId, p.TrainActAt, p.TrainOffElectionSince })
            .ToListAsync(ct);

        // In memory: comparing a DateTimeOffset in SQL is not portable across providers.
        var now = time.GetUtcNow();
        var oldest = now.AddSeconds(-Runners.RetentionSeconds);
        var listed = candidates
            .Where(p => p.TrainActBy is not null && p.TrainActKind is not null && p.TrainActAt is { } at && p.TrainOffElectionSince is { } since
                && at >= oldest
                && at - since > TimeSpan.FromSeconds(runners.GoneAfterSeconds))
            .ToList();

        if (listed.Count == 0) return [];

        var drivers = await runners.ProjectDriversAsync(db, keys, now, ct);

        var issueIds = listed.Where(p => p.TrainActIssueId is not null).Select(p => p.TrainActIssueId!.Value).ToList();
        var numbersById = await db.Issues.AsNoTracking().Where(i => issueIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Number }).ToDictionaryAsync(i => i.Id, i => i.Number, ct);

        return listed
            .Select(p => new UnelectedDriverDto(
                p.Key, p.Name, p.TrainActBy!,
                drivers.TryGetValue(p.Id, out var driver) ? driver.Name : null,
                p.TrainActKind!,
                p.TrainActIssueId is { } issueId && numbersById.TryGetValue(issueId, out var number) ? IssueKey.Format(p.Key, number) : null,
                p.TrainActAt!.Value, p.TrainOffElectionSince!.Value))
            .ToList();
    }
}
