using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one thing in Hatch that knows whether an issue is actionable - every
/// fold, in one order, with the sentence for each. <c>WorkController</c>'s two
/// work endpoints are both built on the same <see cref="ScanAsync"/>, and
/// anything else that needs to ask "what would a pass do" asks it here rather
/// than re-deriving a second opinion: two walks that could disagree about the
/// order of the board is precisely the bug this class exists to prevent.
/// </summary>
public sealed class Dispatch(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time,
    IAuthService? keys = null, RunnerSessions? sessions = null, Runners? runners = null,
    ISiteSettingsService? siteSettings = null, TreeShare? treeShare = null, LoadShare? loadShare = null)
{
    /// <summary>The seconds a stalled issue resumes itself after, as <see cref="IssueClaims"/> reads it.</summary>
    public int StallResumeSeconds => claims.StallResumeSeconds;

    /// <summary>How many times in a row a stalled issue resumes before the board holds it for a person, as <see cref="IssueClaims"/> reads it.</summary>
    public int StallResumeLimit => claims.StallResumeLimit;

    // ---- What a fold shares with every other fold of this request (HA-2797) ----
    //
    // A repo-sourced project's own resolution, a project's dependency
    // requirement and the calling key's own pace are each a property of the
    // project or the account, never of the declaration folding against it -
    // so every fold of one Dispatch (one request, AddScoped) shares the one
    // answer rather than reading it again for every peer. A board-wide
    // candidate read (below) is the same, keyed by the only two things that
    // narrow it - scope and within - so two folds with the same subtree and
    // the same visible projects (the ordinary case: an unbound peer) share
    // their one read, and a scope-narrowed or within-narrowed fold simply
    // reads its own, exactly as it always has.

    private readonly Dictionary<int, RepoSourcedPlaybooks?> repoSourced = [];
    private readonly Dictionary<int, IReadOnlyList<EfHatchPlaybook>> repoSourcedRows = [];
    private readonly Dictionary<int, DependencyRequirement> requirements = [];

    // Keyed by the load's own identity, never its value: a caller that builds
    // a fresh ScanLoad for each of two logical scans (the ordinary case for a
    // test harness that scans, changes the board, then scans again on the same
    // Dispatch) must read fresh candidates for the second - only two folds
    // handed the very same load, as every peer of one request is, share this.
    private readonly Dictionary<ScanLoad, Dictionary<string, Task<FoldBundle>>> foldBundles = new(ReferenceEqualityComparer.Instance);
    private Task<PaceReadings>? paceCache;
    private Task<EconomyPace>? usageCache;

    // A named runner's own config row - its refused models and whether it is
    // preferred - is one more thing this request shares rather than re-reads:
    // a peer's fold asks RefusedByAsync or IsPreferredAsync no differently
    // than the asker's own scan does, so the first of either to ask a given
    // name reads RunnerConfigs once and every later ask of that name, by
    // either method, is answered from here. A caller holding a ScanLoad
    // already paid for every config in one statement (HA-2797) - see
    // ScanLoad.RunnerConfigsByKeyId - so that answers it with none at all.
    private readonly Dictionary<string, Task<(bool KeyFound, EfHatchRunnerConfig? Config)>> runnerConfigCache = new(StringComparer.Ordinal);

    private Task<(bool KeyFound, EfHatchRunnerConfig? Config)> RunnerConfigAsync(string name, ScanLoad? load, CancellationToken ct)
    {
        if (runnerConfigCache.TryGetValue(name, out var cached)) return cached;
        return runnerConfigCache[name] = ReadRunnerConfigAsync(name, load, ct);
    }

    private async Task<(bool KeyFound, EfHatchRunnerConfig? Config)> ReadRunnerConfigAsync(string name, ScanLoad? load, CancellationToken ct)
    {
        if (keys is null) return (false, null);

        var key = (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal));
        if (key is null) return (false, null);

        if (load is not null) return (true, load.RunnerConfigsByKeyId.GetValueOrDefault(key.Id));

        return (true, await db.RunnerConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.ApiKeyId == key.Id, ct));
    }

    // ---- The walk ----

    /// <summary>
    /// The one pass over the board that both work endpoints are built on: the
    /// expedited candidates right to left and top of the column down, then
    /// everything else the same way, every issue judged once.
    /// </summary>
    /// <remarks>
    /// Everything a row is judged against is read once here rather than once
    /// per row - the statuses, the scope, which dependencies are unmet, how
    /// many questions each issue is waiting on, and the whole playbook matrix.
    /// A board's worth of rows against a handful of queries, because a scan that
    /// cost a query a row would be a scan nobody leaves running.
    /// </remarks>
    /// <param name="principalOverride">
    /// Whose tickets <paramref name="mine"/> means, already resolved - so
    /// <see cref="IActorDirectory.PrincipalAsync"/> is not asked again. Null,
    /// every caller before this one, keeps today's live-caller resolution
    /// exactly as it was. For a caller answering on a named runner's behalf,
    /// the row's own owner is not whoever the HTTP caller happens to be.
    /// </param>
    /// <param name="markDeadlocks">
    /// Mark the rows <see cref="Deadlocks.Find"/> says no pass will ever clear,
    /// and start their sentence <c>deadlocked - </c>. Judged over the whole
    /// board, whatever <paramref name="ancestorKey"/>, <paramref name="mine"/>
    /// or <paramref name="repos"/> narrow this scan to, so a narrowed scan
    /// pays for a second, unnarrowed one. So does a judged scan when some
    /// project requires tags, when the runner refuses dangerous work, or when
    /// <paramref name="projects"/> is bound: the tag, danger and project folds
    /// all precede the dependency and family folds, so a row any of them folds
    /// loses its <c>WaitsOn</c> and would hide a ring; the second scan is
    /// unjudged and unbound. Only the queue asks.
    /// </param>
    /// <param name="tags">
    /// What the caller's runner advertises, see <see cref="TagDeclaration"/>.
    /// Null is <see cref="TagDeclaration.Unjudged"/>: a scan answering for the
    /// board and not for a runner folds nothing on tags, or on danger.
    /// </param>
    /// <param name="models">
    /// What the caller's runner offers, see <see cref="ModelDeclaration"/>.
    /// Null is <see cref="ModelDeclaration.Unjudged"/>: a scan answering for
    /// the board and not for a runner folds nothing on models.
    /// </param>
    /// <param name="has">
    /// The development dependencies the caller's runner has, see
    /// <see cref="HasDeclaration"/>. Null is <see cref="HasDeclaration.Unjudged"/>:
    /// a scan answering for the board, or for a runner that sent none, folds
    /// nothing on dependencies and reads no dependency file.
    /// </param>
    /// <param name="projects">
    /// The project keys this runner is bound to, repeatable - see
    /// <see cref="ProjectFold"/>. Null or empty folds nothing: a scan
    /// answering for the board and not for a bound runner judges every
    /// project.
    /// </param>
    /// <param name="asking">
    /// The runner the scan is answering for, by name, when the caller said.
    /// A ticket that runner let go of last is folded for it - and only for it
    /// - while some other live runner could take the ticket; see
    /// <see cref="LetGo.By"/>. Null, every caller before this one, folds
    /// nothing. Its name also keeps a ticket omitted from that runner off its
    /// rows, see <see cref="OmissionFold"/>.
    /// </param>
    /// <param name="foldLetGo">
    /// False for a scan that names <paramref name="asking"/> only so the
    /// omission fold can read that runner's own omissions: the let-go deferral
    /// is not applied, so a peer's scan never starts peer scans of its own.
    /// </param>
    /// <param name="refusal">
    /// The models the asking runner's key refuses, see <see cref="RefusalFold"/>,
    /// and the columns it works, see <see cref="ColumnFold"/>.
    /// Null reads them off <paramref name="asking"/>'s name - none where that is
    /// null too, so a board-wide scan refuses nothing. A peer's scan passes its
    /// own, and an empty list with a rule of <c>all</c> says fold nothing and look nothing up.
    /// </param>
    /// <param name="within">
    /// The projects a scan may take candidates from, over and above the
    /// caller's own scope: a peer's scan passes what its owner can see, so a
    /// peer scoped out of a project is not judged able to take its tickets.
    /// Null, every other caller, narrows nothing.
    /// </param>
    public async Task<Scan> ScanAsync(
        ScanCaller caller,
        int offsetMinutes, string? ancestorKey, Guid? heldToken, RepositoryDeclaration repos, bool mine,
        CancellationToken ct, Actor? principalOverride = null, bool markDeadlocks = false,
        TagDeclaration? tags = null, IReadOnlyList<string>? projects = null, RunnerAsking? asking = null,
        bool foldLetGo = true, ModelDeclaration? models = null, HasDeclaration? has = null,
        RunnerRefusal? refusal = null, VisibleProjects? within = null, SigningDeclaration? signing = null,
        ForgeDeclaration? forge = null, ScanLoad? load = null, bool cannotSplit = false)
    {
        // The count is kept apart from the walk, so the walk reads as it always
        // did. Real time, not the clock the walk judges by: a faked clock must
        // not make a scan look free. A nested scan, run from inside this one,
        // has a frame of its own and takes its commands with it.
        var frame = ScanFrame.Push(caller);
        var started = Stopwatch.GetTimestamp();
        Scan? scan = null;
        try
        {
            scan = await ScanCoreAsync(
                caller, offsetMinutes, ancestorKey, heldToken, repos, mine, ct, principalOverride, markDeadlocks,
                tags, projects, asking, foldLetGo, models, has, refusal, within, signing, forge, load, cannotSplit);
            return scan;
        }
        finally
        {
            frame.Pop();
            var elapsed = Stopwatch.GetTimestamp() - started;
            ScanMetrics.ScanFinished(
                caller, Stopwatch.GetElapsedTime(0, elapsed).TotalMilliseconds, scan?.Rows.Count ?? 0, frame.Statements);
            ScanTally.Current?.RecordScan(caller, frame.Parent is null, elapsed);
        }
    }

    /// <summary>
    /// The one load every scan folds, read once for the caller and shared with
    /// every peer scan and within-request re-scan it triggers (HA-2797). Recorded
    /// the same way a scan is, so the counter from HA-2792 reports loads apart
    /// from folds.
    /// </summary>
    public Task<ScanLoad> LoadAsync(ScanCaller caller, CancellationToken ct) =>
        ReadLoadAsync(caller, time.GetUtcNow(), ct);

    /// <summary>
    /// The load for a read that can be a few seconds old (HA-3890): the one in hand when nothing it reads has been
    /// written, the one being built when a caller is already building it, else a new one, built on the tree
    /// <see cref="TreeShare"/> holds. Only <c>GET work/queue</c> and <c>GET attention</c> ask for it. Anything that
    /// acts on a row - a take, a verdict, a hop, <c>work/next</c> - reads <see cref="LoadAsync"/>, which is always new.
    /// </summary>
    /// <remarks>
    /// What depends on who asks is applied here, after the share (<see cref="ForCallerAsync"/>), so one load serves
    /// every caller and each gets the answer it would get alone.
    /// </remarks>
    public async Task<ScanLoad> SharedLoadAsync(ScanCaller caller, CancellationToken ct)
    {
        if (treeShare is null || loadShare is null || loadShare.Life <= TimeSpan.Zero) return await LoadAsync(caller, ct);

        var shared = await loadShare.GetAsync(LoadShare.Key, async (_, token) =>
        {
            var tree = await treeShare.ReadAsync(db, actors, token);
            var load = await ReadLoadAsync(caller, time.GetUtcNow(), token, tree.Tree, tree.EndsAt, forCaller: false);
            return new AnswerShare<ScanLoad>.Built(load, tree.EndsAt);
        }, ct);

        return await ForCallerAsync(shared, time.GetUtcNow(), ct);
    }

    /// <summary>
    /// The two parts of a load that follow the caller's scope, laid over a load that does not: the claim lineage
    /// (<see cref="HatchContext.CanSeeProject"/> and no statement) and the playbooks of the projects the caller
    /// sees. The clock is the caller's own. A fresh load goes through here too, so the two cannot drift.
    /// </summary>
    private async Task<ScanLoad> ForCallerAsync(ScanLoad load, DateTimeOffset now, CancellationToken ct) =>
        load with
        {
            Now = now,
            Lineage = await claims.LineageAsync(db, actors, now, ct, load.Tree),
            Playbooks = load.Playbooks.Where(p => p.ProjectId is not { } projectId || db.CanSeeProject(projectId)).ToList(),
        };

    /// <summary>Reads and records one <see cref="ScanLoad"/>, for <see cref="LoadAsync"/> and the one a plain scan reads for itself.</summary>
    private async Task<ScanLoad> ReadLoadAsync(
        ScanCaller caller, DateTimeOffset now, CancellationToken ct,
        PriorityTree? tree = null, DateTimeOffset? goodUntil = null, bool forCaller = true)
    {
        // Pushed so the tree PriorityTree.ForAsync builds inside this read is
        // tagged by this caller - the same tag a scan's own tree carries -
        // whether or not a scan frame already named it (a plain scan pushes
        // one of its own before reading its load).
        var frame = ScanFrame.Push(caller);
        try
        {
            var load = await ScanLoad.ReadAsync(this, db, actors, claims, now, ct, tree, goodUntil);
            ScanMetrics.LoadFinished(caller);
            ScanTally.Current?.RecordLoad(caller);
            return forCaller ? await ForCallerAsync(load, now, ct) : load;
        }
        finally
        {
            frame.Pop();
        }
    }

    private async Task<Scan> ScanCoreAsync(
        ScanCaller caller,
        int offsetMinutes, string? ancestorKey, Guid? heldToken, RepositoryDeclaration repos, bool mine,
        CancellationToken ct, Actor? principalOverride, bool markDeadlocks,
        TagDeclaration? tags, IReadOnlyList<string>? projects, RunnerAsking? asking,
        bool foldLetGo, ModelDeclaration? models, HasDeclaration? has,
        RunnerRefusal? refusal, VisibleProjects? within, SigningDeclaration? signing,
        ForgeDeclaration? forge, ScanLoad? load, bool cannotSplit)
    {
        tags ??= TagDeclaration.Unjudged;
        models ??= ModelDeclaration.Unjudged;
        has ??= HasDeclaration.Unjudged;
        signing ??= SigningDeclaration.Unjudged;
        forge ??= ForgeDeclaration.Unjudged;

        // Judged here, on the one entry every caller shares - the same place
        // ancestorKey's own unknown key is refused - so a refused scan never
        // reaches the walk below.
        if (projects is { Count: > 0 })
        {
            var knownProjects = await db.Projects.Select(p => p.Key).ToListAsync(ct);
            var unknownProjects = projects.Where(k => !knownProjects.Contains(k)).ToList();
            if (unknownProjects.Count > 0)
                return Scan.Refused($"there is no project {string.Join(", ", unknownProjects)}");
        }

        // The scope, resolved once before the columns are walked. Null is the
        // whole board; a list is the subtree, and an empty one is a childless
        // issue, which is honestly "nothing under it" and falls out as an empty
        // queue and a 204.
        List<long>? scope = null;
        if (!string.IsNullOrWhiteSpace(ancestorKey))
        {
            if (!IssueKey.TryParse(ancestorKey, out var ancestorProject, out var ancestorNumber))
                return Scan.Refused($"there is no {ancestorKey}");

            var ancestorId = await db.Issues.BoardsOnly().WithKey(ancestorProject, ancestorNumber)
                .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
            if (ancestorId is null) return Scan.Refused($"there is no {ancestorKey}");

            // The walk in Rollup, not a second one written here - a scope and a
            // meter that disagreed about what is under an epic would be a bug
            // nobody notices until the two are on the same screen.
            scope = await Rollup.DescendantIdsAsync(db, ancestorId.Value, ct);
        }

        var now = load?.Now ?? time.GetUtcNow();

        // Resolved once for the pass, and only when asked: a plain scan has no
        // reason to touch either. A caller whose key belongs to nobody is
        // refused here, before anything is scanned, the same way an unknown
        // ancestorKey is refused above.
        Actor? principal = null;
        Guid? callerKeyId = null;
        if (mine)
        {
            if (principalOverride is not null)
            {
                principal = principalOverride;
            }
            else
            {
                principal = await actors.PrincipalAsync(ct);
                if (await actors.MeAsync(ct) is { Kind: ActorKind.Key } me) callerKeyId = me.Id;
                if (principal is null)
                    return Scan.Refused("this key belongs to nobody, so it has no tickets of its own - an admin sets its owner on the API Keys page");
            }
        }

        var loop = new LoopScope(DayNumber(now, offsetMinutes), offsetMinutes, mine, principal, callerKeyId);

        // Everything a fold reads that is the same for every caller and every
        // runner - see ScanLoad. Read only now, past every refusal above, so a
        // refused scan never pays for it - and only when the caller passed none
        // of its own to share.
        var scanLoad = load ?? await ReadLoadAsync(caller, now, ct);

        // Answered from scanLoad's own RunnerConfigsByKeyId (HA-2797), never a
        // query of their own: a caller sharing a load already paid for every
        // config in the one statement above, and a caller building its own
        // just did.
        refusal ??= await RefusedByAsync(asking?.Name, ct, scanLoad);

        // A runner marked preferred is never told a row is left for another
        // one. Peer scans pass foldLetGo false, so they pay no query.
        var askerPreferred = foldLetGo && asking is not null && await IsPreferredAsync(asking.Name, ct, scanLoad);

        var declaration = new ScanDeclaration(tags, models, has, signing, forge, refusal, asking, foldLetGo, projects, repos, cannotSplit);

        return await FoldAsync(scanLoad, declaration, caller, offsetMinutes, heldToken, mine, markDeadlocks, scope, within, loop, askerPreferred, ct);
    }

    private async Task<Scan> FoldAsync(
        ScanLoad load, ScanDeclaration declaration, ScanCaller caller, int offsetMinutes, Guid? heldToken, bool mine,
        bool markDeadlocks, List<long>? scope, VisibleProjects? within, LoopScope loop, bool askerPreferred, CancellationToken ct)
    {
        var (tags, models, has, signing, forge, refusal, asking, foldLetGo, projects, repos, cannotSplit) = declaration;
        var now = load.Now;
        var statuses = load.Statuses;
        var tree = load.Tree;
        var gate = load.Dependencies;
        var family = load.Family;
        var wip = load.Wip;
        var playbooks = load.Playbooks;
        var claimed = new ClaimGate(claims, now, heldToken, load.Lineage);
        var boardWidePlaybooks = playbooks.Where(p => p.ProjectId == null).ToList();

        // Every board-wide read a fold needs that is not a function of its own
        // declaration - the candidates, their briefs, the merge and build
        // verdicts, who is landed, assigned, answering or working out a
        // change, the merge train's own order and the let-go/send-back trail -
        // shared with every other fold of this Dispatch that shares the same
        // scope and within (HA-2797), so a board of peers folds once each in
        // memory rather than reading all of this again per peer.
        var bundle = await FoldBundleAsync(load, scope, within, ct);
        var candidates = bundle.Candidates;
        var byColumn = bundle.ByColumn;
        var epics = bundle.Epics;
        var review = bundle.Review;
        var merges = bundle.Merges;
        var verdicts = bundle.Verdicts;
        var builds = bundle.Builds;
        var landed = bundle.Landed;
        var assignees = bundle.Assignees;
        var implementation = bundle.Implementation;
        var answerings = bundle.Answerings;
        var changings = bundle.Changings;
        var effective = bundle.Effective;
        var trainSlots = bundle.TrainSlots;
        var drivers = bundle.Drivers;
        var letGoCounts = bundle.LetGoCounts;
        var sendBackStreaks = bundle.SendBackStreaks;
        var outages = bundle.Outages;
        var fixOutages = bundle.FixOutages;

        // The whole walk, once per tier, each tier right to left: first every
        // emergency candidate in a project that is not paused; then, for an
        // expedited project and then for every other unpaused one, its
        // expedited candidates, its normal ones, its low ones and its economy
        // ones; last, every candidate that is paused itself or sits in a
        // paused project. So an emergency bug in the leftmost column of any
        // project is listed above an expedited project's economy story in the
        // rightmost one, which is listed above a normal project's expedited
        // one, while inside each tier the order is the board's own -
        // rightmost column first, and (Rank, Id) within a column.
        //
        // One pass per tier over the same columns rather than a sort of the
        // finished rows, because the published scan is the explanation of
        // what `next` picked: a comparator applied afterwards would be a
        // second opinion about the order, and passes that could disagree is
        // precisely the bug this endpoint exists to expose.
        //
        // Priority reorders and gates nothing. Every row is judged by the same
        // Blocked below whichever pass reaches it, so an emergency or
        // expedited issue that is blocked is folded with exactly the sentence
        // it is folded with today - it is simply folded sooner.
        var rows = new List<ScanRow>();

        // Resolved only when some candidate actually reads at economy or low
        // level - a pass with nothing at either tier has no reason to read an
        // account's usage at all. One read, judged twice - see PaceReadingsAsync.
        PaceReadings? pace = null;
        if (effective.Values.Any(e => e.Level is PriorityLevels.Economy or PriorityLevels.Low))
            pace = await PaceReadingsAsync(ct);

        // The tickets this runner let go of last, with nothing since to clear
        // the record. Only a caller that named itself pays the query.
        var letGoBy = asking is null || !foldLetGo ? [] : await LetGo.ByAsync(db, asking.Name, ct);
        PeerScans? peers = null;

        // Set only after a tier's own loop below has finished, so two clear rows in
        // the same tier never park each other - only a strictly higher tier's clear
        // row, remembered here on a previous iteration, can. Never reassigned once
        // set: the first clear row in the whole (top-down) walk is also the only one
        // the park sentence ever needs to name. A row that is folded parks nothing,
        // whatever folds it: most folds stand for days, and a tier parked behind one
        // is a tier that never runs (HA-312).
        string? parkedByKey = null;
        string? parkedByLevel = null;
        string? parkedByProjectKey = null;
        string? parkedByProjectLevel = null;
        var parkedByEmergency = false;

        // Whether any row was folded on its model: the fold precedes the
        // dependency and family folds, so such a row loses its WaitsOn and
        // would hide a ring, as a tag or danger fold does.
        var modelFolded = false;

        // Whether any code-gated row was folded on a dependency its runner
        // lacks: it sits ahead of the dependency-edge fold, so it hides a ring
        // the same way. Each project's requirement is read on first sight, and
        // shared with every other fold of this Dispatch (HA-2797): the
        // requirement is the project's own, never the declaration's.
        var hasFolded = false;

        // A ticket marked to be split is walked ahead of every tier, emergency included, in whatever column it
        // stands, so the next pass takes it. It parks no tier, and the tier passes below leave it out.
        foreach (var status in Enumerable.Reverse(statuses))
        {
            if (!byColumn.TryGetValue(status.Id, out var column)) continue;

            foreach (var issue in column.Where(i => i.SplitAskedAt is not null))
            {
                if (!repoSourced.TryGetValue(issue.ProjectId, out var projectRepoSourced))
                {
                    await ResolveRepoSourcedOnceAsync(issue.Project!, ct);
                    projectRepoSourced = repoSourced[issue.ProjectId];
                }

                var row = MatchSplitting(
                    projectRepoSourced is null ? playbooks : repoSourcedRows[issue.ProjectId].Concat(boardWidePlaybooks).ToList(),
                    issue.Type, issue.ProjectId);
                var localLevel = gate.EffectiveLocalModel(issue.Id).Level;
                var resolved = Resolve(issue, row, status, statuses, localLevel, models, fixesTrunk: false);
                var usage = row is not null && IsHeavy(issue, row, status, statuses, localLevel, fixesTrunk: false, models)
                    ? await UsageHoldAsync(ct)
                    : null;
                var letGo = issue.StalledAt is not null ? letGoCounts?.GetValueOrDefault(issue.Id, 0) ?? 0 : 0;

                var blocking = SplitBlocked(
                    issue, status, row, letGo, loop, pace, gate, claimed, assignees[issue.Id], repos, statuses,
                    tags, projects, asking, models, refusal, usage,
                    issue.SplitAskedQuestionId is { } asked ? bundle.SplitQuestions.GetValueOrDefault(asked) : null,
                    cannotSplit);
                var (level, fromKey) = effective[issue.Id];

                rows.Add(new ScanRow(
                    issue, status, status, blocking.Sentence, blocking.Kind, WorkKinds.Split,
                    Hop: false, HopKind: null, HopUnder: null,
                    ClearNote: blocking.Sentence is not null ? null
                        : issue.StalledAt is { } stalledAt ? ResumedClearNote(stalledAt, claimed.Now, claimed.Claims!.StallResumeSeconds)
                        : level == PriorityLevels.Economy ? pace?.Economy.ClearNote
                        : level == PriorityLevels.Low ? pace?.Low.ClearNote
                        : null,
                    level,
                    fromKey,
                    Model: resolved.Model,
                    DeniedTools: row is null ? null : EfHatchPlaybook.ReadDeniedTools(row.DeniedTools) ?? [],
                    ProjectLevel: gate.ProjectLevel(issue.Id),
                    ModelIsLocal: resolved.Local,
                    Stuck: blocking.Sentence is not null && blocking.Stuck));
            }
        }

        foreach (var (tierHolds, tierIsEmergency) in ProjectTiers())
        {
            string? firstClearThisTier = null;
            string? firstClearLevel = null;
            string? firstClearProjectKey = null;
            string? firstClearProjectLevel = null;

            foreach (var status in Enumerable.Reverse(statuses))
            {
                if (Columns.Target(statuses, status) is not { } to) continue;
                if (!byColumn.TryGetValue(status.Id, out var column)) continue;

                foreach (var issue in column)
                {
                    // Walked above, ahead of every tier.
                    if (issue.SplitAskedAt is not null) continue;
                    if (!tierHolds(effective[issue.Id].Level, gate.ProjectLevel(issue.Id))) continue;

                    if (!repoSourced.TryGetValue(issue.ProjectId, out var projectRepoSourced))
                    {
                        await ResolveRepoSourcedOnceAsync(issue.Project!, ct);
                        projectRepoSourced = repoSourced[issue.ProjectId];
                    }

                    var candidatePlaybooks = projectRepoSourced is null
                        ? playbooks
                        : repoSourcedRows[issue.ProjectId].Concat(boardWidePlaybooks).ToList();

                    var merged = verdicts.TryGetValue(issue.Id, out var found) ? found : [];
                    var built = builds.TryGetValue(issue.Id, out var foundBuilds) ? foundBuilds : [];
                    var checkColumn = CheckColumn(issue, status, statuses, merged, built, outages);   // null off the review column
                    var checkRow = checkColumn is null
                        ? null
                        : Match(candidatePlaybooks, status.Id, checkColumn.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId);
                    var rowTarget = ReviewTarget(issue, statuses, status, checkColumn, checkRow) ?? to;

                    // A brainstorm or a reflection standing left of implementation is
                    // aimed at the review column where a row naming its type runs
                    // there; with no such row it keeps the route above.
                    EfHatchPlaybook? reviewRow = null;
                    if (checkRow is null && Columns.ReviewReach(statuses, status) is { } reviewReach
                        && Match(candidatePlaybooks, status.Id, reviewReach.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId) is { } reviewMatch
                        && RunsToReview(reviewMatch, issue.Type))
                    {
                        rowTarget = reviewReach;
                        reviewRow = reviewMatch;
                    }

                    var playbook = checkRow is { IsCheck: true }
                        ? checkRow
                        : reviewRow ?? Match(candidatePlaybooks, status.Id, rowTarget.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId);

                    // A draft ambition is matched by the row that shapes it or by none:
                    // never by an unflagged row, whatever its types. Where it stands is
                    // its state: once it stands in the to-column nothing aims at it, and
                    // a person who moves it back gets it shaped again. No row reads as
                    // "waits for a person to start it" in Blocked.
                    playbook = DraftRow(playbook, candidatePlaybooks, issue, status, rowTarget.Id, statuses, family.Children(issue.Id).Count > 0);

                    // A marked issue not yet designed, standing in the design column, is
                    // aimed at the row that designs: after the draft row, so a marked
                    // draft ambition is designed first and shaped after. Once it is
                    // designed, or where it stands elsewhere, it keeps the row above.
                    var designingColumn = DesigningColumn(candidatePlaybooks, statuses, issue.ProjectId);
                    var designStands = DesignStands(issue, status, statuses, designingColumn);
                    playbook = DesignRow(playbook, candidatePlaybooks, issue, status, rowTarget.Id, statuses, family.Children(issue.Id).Count > 0, designingColumn);

                    // An ambition with a change that qualifies is aimed at the row that
                    // works it out, ahead of a question and ahead of its pass. A board
                    // with no such row carries on as it always has.
                    WorkOutChanges.Candidate? changing = null;
                    if (PassStands(issue, status, implementation) && changings.TryGetValue(issue.Id, out var changed)
                        && MatchWorkingOut(candidatePlaybooks, status.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId) is { } workingOutRow)
                    {
                        changing = changed;
                        playbook = workingOutRow;
                    }

                    // An ambition with a question beneath it that qualifies is aimed at
                    // its answering row, before the pass. A board with no such row
                    // runs the pass as it always has.
                    AnswerQuestions.Candidate? answering = null;
                    if (changing is null && PassStands(issue, status, implementation) && answerings.TryGetValue(issue.Id, out var asked)
                        && MatchAnswering(candidatePlaybooks, status.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId) is { } answeringRow)
                    {
                        answering = asked;
                        playbook = answeringRow;
                    }

                    var parent = family.ParentOf(issue.Id);
                    var sendBackStreak = sendBackStreaks?.GetValueOrDefault(issue.Id, 0) ?? 0;
                    // The column a pass that did nothing sends its ambition back to: read
                    // for every row, but handed to HopKind only where the ambition is not
                    // aimed at a question or a change, which are answered, not sent back.
                    var shapingColumn = ShapingColumn(candidatePlaybooks, statuses, issue.ProjectId);
                    var hopKind = HopKind(issue, status, rowTarget, family, statuses, wip, parent, playbook, sendBackStreak, claimed.Claims!.StallResumeLimit, gate.EffectivePreApproval(issue.Id).Level, merged, built, claimed.Now,
                        status.ParentPulls ? ImplementationPlaybook(candidatePlaybooks, statuses, issue, family) : null,
                        answering is not null || changing is not null ? null : shapingColumn,
                        designing: designStands, fixOutages: fixOutages);
                    var hop = hopKind is not null;
                    var hopUnder = hopKind == HopKinds.Under ? parent?.Key : null;
                    var rowTo = hopKind == HopKinds.Approve ? Columns.Advance(statuses, status)
                        : hopKind == HopKinds.Close ? Columns.Closes(statuses, status)
                        : hopKind == HopKinds.SendBack && issue.Type == "ambition" ? shapingColumn
                        : rowTarget;
                    MergeWork.Judgement? landing = landed.TryGetValue(issue.Id, out var landedJudgement) ? landedJudgement : null;
                    var letGo = issue.StalledAt is not null ? letGoCounts?.GetValueOrDefault(issue.Id, 0) ?? 0 : 0;
                    DependencyRequirement? requirement = null;
                    if (has.Judged && !requirements.TryGetValue(issue.ProjectId, out requirement))
                    {
                        requirement = await DependencyRequirementAsync(issue.Project!, ct);
                        requirements[issue.ProjectId] = requirement;
                    }

                    var localLevel = gate.EffectiveLocalModel(issue.Id).Level;
                    var fixesTrunk = FixesTrunk(issue, fixOutages);
                    var resolved = Resolve(issue, playbook, status, statuses, localLevel, models, fixesTrunk);

                    // A preferred local model some other runner is free to run: the
                    // move is left for it, so the cloud never waits on a GPU but
                    // never spends a move a free one could have taken. A peer's own
                    // scan asks nobody, so the peers never ask each other in turn.
                    (string Runner, string Model)? leftFor = null;
                    if (!hop && foldLetGo && asking is not null && PreferredElsewhere(issue, playbook, localLevel, models, fixesTrunk) is { } preferred)
                    {
                        peers ??= new PeerScans(this, caller, asking, now, offsetMinutes, load);
                        if (await peers.FreeLocalAsync(issue.Id, preferred, ct) is { } free)
                            leftFor = (free, preferred);
                    }

                    // A heavy row is held while the session window is used past the
                    // threshold. Asked only for a row a pass would run: a hop is the
                    // loop's own move and spends no session.
                    var usage = !hop && playbook is not null && IsHeavy(issue, playbook, status, statuses, localLevel, fixesTrunk, models)
                        ? await UsageHoldAsync(ct)
                        : null;

                    var blocking = BlockedWithKind(
                        issue, status, rowTo, playbook, letGo, sendBackStreak, loop, pace, gate, family, claimed,
                        implementation, assignees[issue.Id], repos, merged, built, hopKind, statuses, wip, epics,
                        trainSlots.GetValueOrDefault(issue.Id),
                        drivers.TryGetValue(issue.ProjectId, out var driver) ? driver : null,
                        landing, projectRepoSourced, tags: tags, projects: projects, asking: asking, models: models,
                        has: has, requirement: requirement, refusal: refusal, leftFor: leftFor, answering: answering is not null || changing is not null,
                        signing: signing, forge: forge, shaping: shapingColumn,
                        designMissing: DesignPending(issue, status, statuses) && designingColumn is null,
                        trunks: outages, fixOutages: fixOutages, usage: usage);
                    if (!hop && (ModelFold(issue, status, playbook, models, statuses, fixesTrunk, localLevel, leftFor) is not null
                                  || RefusalFold(issue, status, playbook, refusal, statuses, fixesTrunk, localLevel, models) is not null
                                  || ColumnFold(issue, status, refusal, statuses) is not null
                                  || SigningFold(issue, signing) is not null
                                  || forge.Fails))
                        modelFolded = true;
                    if (requirement is not null && rowTo is not null
                        && CodeGated(issue, status, rowTo, hop, implementation, merged, built, outages)
                        && DependencyFold(issue, has, requirement) is not null)
                        hasFolded = true;

                    var blocked = blocking.Sentence;
                    var kind = blocking.Kind;

                    // A ticket this runner let go of is left for another one
                    // while another could take it. Before the tier park below,
                    // so a folded row parks nothing.
                    if (blocked is null && !hop && asking is not null && letGoBy.TryGetValue(issue.Id, out var by))
                    {
                        peers ??= new PeerScans(this, caller, asking, now, offsetMinutes, load);
                        if (await peers.CouldTakeAsync(issue.Id, ct))
                        {
                            blocked = $"{by.Runner} let this go {Minutes((int)(now - by.At).TotalSeconds)} ago, " +
                                      "and another live runner could take it - it is left for them while one can";
                            kind = BlockedKinds.Other;
                        }
                    }

                    // A row left for a runner marked preferred that is live,
                    // idle and able to take it. Said last, so every fold that is
                    // the asker's own comes first; never on a hop, and never to
                    // a preferred asker. A peer's own scan asks nobody.
                    if (blocked is null && !hop && foldLetGo && asking is not null && !askerPreferred)
                    {
                        peers ??= new PeerScans(this, caller, asking, now, offsetMinutes, load);
                        if (await peers.PreferredFreeAsync(issue.Id, ct) is { } preferredRunner)
                        {
                            blocked = ModelFamilies.LeftForPreferred(IssueKey.Format(issue.Project!.Key, issue.Number), status.Name, preferredRunner);
                            kind = BlockedKinds.Other;
                        }
                    }

                    var sentence = blocked;

                    // Nothing at a lower tier is picked up while a strictly
                    // higher one still has clear work - a hop is exempt from
                    // being parked itself, but still becomes the row that
                    // parks the tiers below it.
                    if (blocked is null && !hop && parkedByKey is not null)
                    {
                        // Across projects the sentence names the project; within
                        // one, or under an emergency, it names the level.
                        var rowProjectLevel = gate.ProjectLevel(issue.Id);
                        sentence = !parkedByEmergency && ProjectBand(parkedByProjectLevel!) != ProjectBand(rowProjectLevel)
                            ? parkedByProjectLevel == ProjectPriorities.Expedited
                                ? $"{parkedByKey} is in {parkedByProjectLevel} project {parkedByProjectKey} and is clear - " +
                                  $"nothing in a project at {rowProjectLevel} is picked up while an {parkedByProjectLevel} project has work available"
                                : $"{parkedByKey} is in project {parkedByProjectKey} and is clear - " +
                                  $"nothing in a project at {rowProjectLevel} is picked up while another project has work available"
                            : $"{parkedByKey} ranks {parkedByLevel} and is clear - " +
                              $"nothing at {PriorityLevels.Name(effective[issue.Id].Level)} is picked up while higher-ranking work is available";
                        kind = BlockedKinds.Turn;
                    }

                    // The first clear row of this tier. Independent of the park
                    // above: a row already parked was clear before the park
                    // replaced its sentence, and still counts as clear for the
                    // tier below it.
                    if (firstClearThisTier is null && blocked is null)
                    {
                        firstClearThisTier = IssueKey.Format(issue.Project!.Key, issue.Number);
                        firstClearLevel = PriorityLevels.Name(effective[issue.Id].Level);
                        firstClearProjectKey = issue.Project!.Key;
                        firstClearProjectLevel = gate.ProjectLevel(issue.Id);
                    }

                    rows.Add(new ScanRow(
                        issue, status, rowTo, sentence, kind,
                        KindOf(issue, status, rowTo, merged, built, claimed.Now, landing, IsPass(issue, status, rowTo, implementation), answering is not null, changing is not null, outages, fixOutages),
                        hop && sentence is null,
                        sentence is null ? hopKind : null,
                        sentence is null ? hopUnder : null,
                        sentence is null && hopKind == HopKinds.Approve
                            ? MergeWork.Judge(issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(), merged, built, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, claimed.Now, pullRequestHeadSince: issue.PullRequestHeadSince, recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge, outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number)).Sentence
                            : sentence is null && issue.StalledAt is not null
                            ? ResumedClearNote(issue.StalledAt.Value, claimed.Now, claimed.Claims!.StallResumeSeconds)
                            : sentence is null && effective[issue.Id].Level == PriorityLevels.Economy ? pace?.Economy.ClearNote
                            : sentence is null && effective[issue.Id].Level == PriorityLevels.Low ? pace?.Low.ClearNote
                            : null,
                        effective[issue.Id].Level,
                        effective[issue.Id].FromKey,
                        Model: resolved.Model,
                        DeniedTools: playbook is null ? null : EfHatchPlaybook.ReadDeniedTools(playbook.DeniedTools) ?? [],
                        WaitsOn: blocking.WaitsOn,
                        AnyOf: blocking.AnyOf,
                        ProjectLevel: gate.ProjectLevel(issue.Id),
                        ModelIsLocal: resolved.Local,
                        Across: blocking.Across,
                        Answering: answering,
                        DeadEnd: blocking.DeadEnd,
                        WaitsOnApprover: sentence is not null && blocking.WaitsOnApprover,
                        Stuck: sentence is not null && blocking.Stuck,
                        HumanWork: sentence is not null && blocking.HumanWork,
                        Changing: changing,
                        Design: sentence is null && designStands ? DesignStages.Designing
                            : issue.Design && issue.DesignDoneAt is not null ? DesignStages.Designed
                            : null));
                }
            }

            if (parkedByKey is null && firstClearThisTier is not null)
            {
                parkedByKey = firstClearThisTier;
                parkedByLevel = firstClearLevel;
                parkedByProjectKey = firstClearProjectKey;
                parkedByProjectLevel = firstClearProjectLevel;
                parkedByEmergency = tierIsEmergency;
            }
        }

        if (markDeadlocks)
        {
            // The fixpoint is whole-board and runner-independent: a subtree, a
            // "mine" fold or a wrong checkout would each hide an edge of the
            // ring. A live claim is movable whoever holds it, so the token
            // still passes through.
            var whole = scope is not null || mine || repos.IsDeclared
                || (tags.Judged && candidates.Any(i => tree.EffectiveRunnerTags(i.Id).All.Count > 0))
                || (tags.Judged && statuses.Any(s => byColumn.ContainsKey(s.Id) && RunnerTagColumn.Read(s.RunnerTags).Count > 0))
                || (tags.RefusesDangerous && candidates.Any(i => tree.EffectiveDangerous(i.Id).Reason is not null))
                || modelFolded
                || hasFolded
                || projects is { Count: > 0 }
                || (asking is not null && candidates.Any(i => tree.EffectiveOmittedRunners(i.Id).Any(o => o.Runner == asking.Name)))
                ? (await ScanAsync(caller, offsetMinutes, null, heldToken, RepositoryDeclaration.Undeclared, false, ct, load: load)).Rows
                : rows;
            var dead = Deadlocks.Find(whole);

            // Marked after the loop and not inline, which is the same thing: a
            // deadlocked row has a non-empty WaitsOn or is a dead end, and both
            // only a non-null fold produces, so the tier-park rewrite never
            // touched it and its sentence is never null. BlockedKind stays what
            // the fold said.
            for (var i = 0; i < rows.Count; i++)
                if (dead.Contains(rows[i].Issue.Id))
                    rows[i] = rows[i] with { Deadlocked = true, Blocked = $"deadlocked - {rows[i].Blocked}" };
        }

        return new Scan(statuses, rows, loop, gate, family, claimed, repos, wip, epics, null, pace, tags, models, refusal, signing, forge);
    }

    /// <summary>
    /// <see cref="FoldAsync"/>'s own board-wide read, shared with every other
    /// fold of this Dispatch that shares the same <paramref name="scope"/> and
    /// <paramref name="within"/> (HA-2797) - the ordinary case for a peer, which
    /// declares neither. A fold that does declare one of its own simply reads
    /// its own bundle, under its own key, exactly as it always has.
    /// </summary>
    private Task<FoldBundle> FoldBundleAsync(ScanLoad load, List<long>? scope, VisibleProjects? within, CancellationToken ct)
    {
        if (!foldBundles.TryGetValue(load, out var byKey))
            foldBundles[load] = byKey = new Dictionary<string, Task<FoldBundle>>(StringComparer.Ordinal);

        var key = FoldBundleKey(scope, within);
        if (!byKey.TryGetValue(key, out var bundle))
            byKey[key] = bundle = BuildFoldBundleAsync(load, scope, within, ct);
        return bundle;
    }

    private static string FoldBundleKey(List<long>? scope, VisibleProjects? within)
    {
        var scopePart = scope is null ? "*" : string.Join(",", scope.OrderBy(id => id));
        var withinPart = within is null || within.Unbounded ? "*" : string.Join(",", within.Ids.OrderBy(id => id));
        return scopePart + "|" + withinPart;
    }

    private async Task<FoldBundle> BuildFoldBundleAsync(ScanLoad load, List<long>? scope, VisibleProjects? within, CancellationToken ct)
    {
        var now = load.Now;
        var statuses = load.Statuses;
        var tree = load.Tree;
        var gate = load.Dependencies;
        var family = load.Family;
        var playbooks = load.Playbooks;
        var boardWidePlaybooks = playbooks.Where(p => p.ProjectId == null).ToList();

        // The columns a pass looks in at all: the ones with a column to go to -
        // the next one to their right, or, for the review column, itself. No
        // type filter - which types a move applies to is the
        // playbook's to say, and a row no playbook covers is folded with the
        // sentence naming that rather than dropped before it is judged.
        var walkable = statuses.Where(s => Columns.Target(statuses, s) is not null).Select(s => s.Id).ToList();

        var query = db.Issues.BoardsOnly().Where(i => walkable.Contains(i.StatusId));
        if (scope is not null) query = query.Where(i => scope.Contains(i.Id));

        // A peer's own scope, narrowing candidates and nothing else - as
        // ancestorKey does. The caller's own is the context's query filter.
        if (within is { Unbounded: false })
        {
            var visible = within.Ids;
            query = query.Where(i => visible.Contains(i.ProjectId));
        }

        // Untracked and without the descriptions: a scan judges by columns and
        // reads a description only for its length, see ScanCandidates.
        var read = await ScanCandidates.ReadAsync(db, query.OrderBy(i => i.Rank).ThenBy(i => i.Id), ct);
        // A shared load's tree can be a few seconds older than the rows: an issue filed since is not in it, and the
        // family gate indexes the tree directly. It is left out until the next load holds it.
        if (load.GoodUntil is not null) read.Issues.RemoveAll(i => !tree.TryGet(i.Id, out _));
        var candidates = read.Issues;

        foreach (var project in candidates.Where(i => i.Project is not null).Select(i => i.Project!).DistinctBy(p => p.Id))
            await ResolveRepoSourcedOnceAsync(project, ct);

        // Every Match and ImplementationPlaybook call below draws from this list, so
        // the smallest limit in it is a ceiling no matched playbook's limit is under.
        await ScanCandidates.LoadBriefsAsync(db, read, projectId =>
        {
            var list = repoSourced.GetValueOrDefault(projectId) is null
                ? playbooks.Where(p => p.ProjectId == null || p.ProjectId == projectId)
                : repoSourcedRows[projectId].Concat(boardWidePlaybooks);
            return list.Where(p => p.BriefLimit is not null).Select(p => p.BriefLimit).Min();
        }, ct);

        // The walk takes each tier in this order, so the issue a failing trunk
        // names goes first among its own priority. OrderBy is stable: rank and
        // id still decide within each group, and a tier filters by level, so
        // fixes first across levels never crosses a tier. The priority is not
        // touched. `candidates` stays in rank order for everything else.
        var fixes = load.FixIssueIds;
        var walked = fixes.Count == 0 ? candidates : candidates.OrderBy(i => fixes.Contains(i.Id) ? 0 : 1).ToList();
        var byColumn = walked.GroupBy(i => i.StatusId).ToDictionary(g => g.Key, g => g.ToList());

        // Every epic a candidate's own parent might be, read once for the
        // whole pass - HA-112's own limit, beside the section-wide one.
        var epics = Wip.Epics(tree, candidates.Select(i => i.ParentId));

        // What runners have found about the branches of the issues in review
        // and the issues waiting to merge, read once for the pass and
        // grouped, the way `open` is. Only those two columns are asked
        // about: they are the only moves a verdict gates.
        var review = Columns.AwaitingReview(statuses);
        var merges = Columns.Merges(statuses);
        var checkedIds = (review is not null && byColumn.TryGetValue(review.Id, out var inReview) ? inReview : [])
            .Concat(merges is not null && byColumn.TryGetValue(merges.Id, out var inMerges) ? inMerges : [])
            .Select(i => i.Id).ToList();
        // The words a marked ticket's row says it waits to be split at: read only where some candidate is marked.
        var splitQuestions = await SplitRequests.TextsAsync(
            db, candidates.Where(i => i.SplitAskedQuestionId is not null).Select(i => i.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);

        var verdicts = checkedIds.Count > 0 ? await MergeChecksAsync(checkedIds, ct) : [];
        var builds = checkedIds.Count > 0 ? await BuildChecksAsync(checkedIds, ct) : [];
        var outages = await OutagesAsync(builds.Values, ct);
        var fixOutages = load.FixOutages;
        var landed = review is not null && byColumn.TryGetValue(review.Id, out var inReviewRows)
            ? await LandedAsync(inReviewRows, now, ct)
            : [];

        // Blocked is static and has no db, so the assignees are resolved here
        // and handed in, the way `open` and `gate` already are. One memoized
        // read for the whole pass, whatever the board holds.
        var assignees = new Dictionary<long, AssigneeDto?>();
        foreach (var issue in candidates)
            assignees[issue.Id] = await IssueProjection.ToAssigneeAsync(
                actors, issue.AssigneePersonId, issue.AssigneeApiKeyId, ct);

        var implementation = Columns.Implementation(statuses);

        // The open question each ambition standing in the implementation column is
        // aimed at, if one qualifies - read once for the whole pass, and only for
        // the ambitions that could use it. See AnswerQuestions.
        var answerings = await AnswerQuestions.ForAsync(
            db, gate,
            implementation is null
                ? []
                : candidates.Where(i => i.Type == "ambition" && i.StatusId == implementation.Id).Select(i => i.Id).ToList(),
            ct);

        // The change each ambition standing in the implementation column is aimed
        // at, if one qualifies - read once, beside the questions. See WorkOutChanges.
        var changings = await WorkOutChanges.ForAsync(
            db, family, statuses,
            implementation is null
                ? []
                : candidates.Where(i => i.Type == "ambition" && i.StatusId == implementation.Id).Select(i => i.Id).ToList(),
            ct);

        var effective = candidates.ToDictionary(i => i.Id, i => gate.Effective(i.Id));

        // The merges column's own order and head, named once for the whole
        // pass - see Train. MergeWork.Judge is asked again inside Blocked
        // below for its own sentence; that is not a second opinion about the
        // order, since both calls read the same verdicts and builds fetched
        // above.
        IReadOnlyDictionary<long, TrainSlot> trainSlots = new Dictionary<long, TrainSlot>();
        IReadOnlyDictionary<int, (string Name, DateTimeOffset LastSeenAt)> drivers = new Dictionary<int, (string Name, DateTimeOffset LastSeenAt)>();
        if (merges is not null && byColumn.TryGetValue(merges.Id, out var inTrain))
        {
            // A task waiting on its story's pull request has none of its own to
            // merge, so it has no place in the train - and left in, a row with no
            // checks at all would be elected head over a real pull request.
            // A parked row is not in the line either: it is never the head, and takes no position. Nor is one
            // marked to be split, which nothing merges while the mark stands.
            var merging = inTrain.Where(i => !family.IsWaiting(i.Id) && !gate.IsPaused(i.Id) && i.SplitAskedAt is null).Select(MergesRow.Of).ToList();
            (_, trainSlots) = await ReadTrainAsync(merging, effective, verdicts, builds, fixOutages, fixes, now, ct);

            if (keys is not null && runners is not null)
                drivers = await runners.ProjectDriversAsync(db, keys, now, ct);
        }

        // A review row whose pull request is written and waiting is opened by its project's driver, so
        // its sentence names the driver - or says there is none - just as a merges row's does.
        // The same for a review row marked to be brought current, which the driver does:
        // only read where some trunk's outage has ended, so a board with none pays nothing.
        if (drivers.Count == 0 && keys is not null && runners is not null
            && (candidates.Any(i => WaitingPullRequest.Has(i) && string.IsNullOrWhiteSpace(i.PullRequestUrl))
                || outages.Values.Any(o => !o.Open && o.Ended is not null)))
            drivers = await runners.ProjectDriversAsync(db, keys, now, ct);

        // Resolved only when some candidate is actually marked - a pass with
        // nothing stalled has no reason to read any issue's trail at all.
        Dictionary<long, int>? letGoCounts = null;
        var marked = candidates.Where(i => i.StalledAt is not null).Select(i => i.Id).ToList();
        if (marked.Count > 0) letGoCounts = await LetGo.CountsAsync(db, marked, ct);

        // Unconditional on the implementation column existing - nothing as cheap
        // as StalledAt pre-filters which candidates could be mid-round-trip.
        Dictionary<long, int>? sendBackStreaks = implementation is null
            ? null
            : await SendBackStreak.CountsAsync(db, candidates.Select(i => i.Id).ToList(), implementation.Name, claims.StallResumeLimit, ct);

        return new FoldBundle(
            candidates, byColumn, epics, review, merges, verdicts, builds, landed, assignees,
            implementation, answerings, changings, effective, trainSlots, drivers, letGoCounts, sendBackStreaks, outages, fixOutages,
            splitQuestions);
    }

    /// <summary>
    /// The outage on each trunk a failed build in <paramref name="builds"/> was
    /// taken against, for <see cref="ReviewWork"/>
    /// to say a failure is the trunk's. Read only where some build failed, so a
    /// board with none pays no statement for it.
    /// </summary>
    internal async Task<IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>> OutagesAsync(
        IEnumerable<IReadOnlyList<EfHatchBuildCheck>> builds, CancellationToken ct)
    {
        var canonicals = builds
            .SelectMany(list => list)
            .Where(b => b.Verdict == BuildVerdicts.Failed)
            .Select(b => b.Canonical)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return canonicals.Count == 0 ? NoOutages : await TrunkOutages.ForAsync(db, canonicals, actors, ct);
    }

    /// <summary>No trunk has an outage: what a judge is handed where nothing was read.</summary>
    internal static readonly IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage> NoOutages =
        new Dictionary<(string Canonical, string Trunk), TrunkOutage>();

    /// <summary>
    /// A repo-sourced project's own resolution - the primary repository, its
    /// trunk, and the .hatch/playbooks.yaml copy on it - never varies by issue,
    /// transition or declaration, so it is resolved once per project for this
    /// Dispatch rather than once per candidate or once per fold, the first time
    /// a project is met.
    /// </summary>
    private async Task ResolveRepoSourcedOnceAsync(EfHatchProject project, CancellationToken ct)
    {
        if (repoSourced.ContainsKey(project.Id)) return;
        var (resolved, fileRows, _) = await ResolveRepoSourcedAsync(db, project, ct);
        repoSourced[project.Id] = resolved;
        repoSourcedRows[project.Id] = fileRows;
    }

    /// <summary>
    /// The calling key's own account, read the same way <see cref="UtilizationController.Get"/>
    /// does - the freshest whole reading across its runners and sessions - and judged twice:
    /// economy's stricter arithmetic and low's laxer one. Resolved lazily by
    /// <see cref="ScanAsync"/>, only when some candidate actually reads at
    /// economy or low level, and read once per request (HA-2797) however many
    /// folds ask - it is the calling key's own account, never a peer's, so
    /// every fold of this Dispatch reads the same answer.
    /// </summary>
    private Task<PaceReadings> PaceReadingsAsync(CancellationToken ct) => paceCache ??= PaceReadingsCoreAsync(ct);

    private async Task<PaceReadings> PaceReadingsCoreAsync(CancellationToken ct)
    {
        var principal = await actors.PrincipalAsync(ct);
        if (principal is null)
        {
            var noAccount = EconomyPace.Behind("economy - this key belongs to nobody, so there is no account to read usage for");
            var noAccountLow = EconomyPace.Behind("low - this key belongs to nobody, so there is no account to read usage for");
            return new PaceReadings(noAccount, noAccountLow);
        }

        var reading = await Utilization.ReadAsync(db, keys, principal.Id, time.GetUtcNow(), ct);
        if (reading is null)
        {
            var noReading = EconomyPace.Behind("economy - no usage reading for this account yet; a runner's first session gives one");
            var noReadingLow = EconomyPace.Behind("low - no usage reading for this account yet; a runner's first session gives one");
            return new PaceReadings(noReading, noReadingLow);
        }

        return new PaceReadings(Utilization.Pace(reading, time.GetUtcNow()), Utilization.SessionPace(reading, time.GetUtcNow()));
    }

    /// <summary>
    /// Whether the calling key's account has used the session window past the
    /// board's heavy-row threshold, read once per request like
    /// <see cref="PaceReadingsAsync"/>. Unlike that one, a key that belongs to
    /// nobody and an account with no reading hold nothing: a heavy row waits on
    /// a reading that says the window is used up, never on the lack of one.
    /// </summary>
    private Task<EconomyPace> UsageHoldAsync(CancellationToken ct) => usageCache ??= UsageHoldCoreAsync(ct);

    private async Task<EconomyPace> UsageHoldCoreAsync(CancellationToken ct)
    {
        var principal = await actors.PrincipalAsync(ct);
        if (principal is null) return EconomyPace.Clear(null);

        var now = time.GetUtcNow();
        var reading = await Utilization.ReadAsync(db, keys, principal.Id, now, ct);
        if (reading is null) return EconomyPace.Clear(null);

        var threshold = siteSettings is null
            ? SiteSettingsSnapshot.DefaultHeavyRowThreshold
            : (await siteSettings.GetAsync(ct)).HeavyRowThreshold;

        return Utilization.SessionRoom(reading, threshold, now);
    }

    /// <summary>
    /// Why a row that carries no <see cref="ScanRow.Blocked"/> is clear at all -
    /// see <see cref="QueueEntryDto.ClearNote"/>: its own mark resumed.
    /// </summary>
    private static string ResumedClearNote(DateTimeOffset stalledAt, DateTimeOffset now, int resumeSeconds) =>
        $"it stalled {Minutes((int)(now - stalledAt).TotalSeconds)} ago and resumes itself after {Minutes(resumeSeconds)}";

    /// <summary>
    /// The peers of the runner a scan is answering for, and what each would do
    /// with the board - read once per scan, and only when a deferral is in
    /// question. A peer is another runner that is here, running, and has
    /// budget left; it could take a ticket when a scan on its own declaration
    /// finds the ticket clear, or parked only behind higher-ranking work. The
    /// peer's scan names no asker, so it defers nothing: the question is
    /// whether the ticket is takeable, not who would be asked next.
    /// </summary>
    private sealed class PeerScans(Dispatch dispatch, ScanCaller caller, RunnerAsking asking, DateTimeOffset now, int offsetMinutes, ScanLoad? load = null)
    {
        private List<Peer>? _peers;
        private readonly Dictionary<string, HashSet<long>> _takeable = [];
        private HashSet<(string Runner, string Where)>? _holding;

        public async Task<bool> CouldTakeAsync(long issueId, CancellationToken ct)
        {
            _peers ??= await dispatch.LivePeersAsync(now, asking.LiveSince, asking.Name, ct, load);

            foreach (var peer in _peers)
            {
                if ((await TakeableAsync(peer, ct)).Contains(issueId)) return true;
            }

            return false;
        }

        /// <summary>
        /// The name of the first peer that is free to run <paramref name="localModel"/>
        /// for <paramref name="issueId"/>, or null. Free is read from the peer's
        /// last beat and its claim: it is live (the peer filter drops a paused or
        /// stopping one), its agent is the model's and its list names it, it is
        /// not pulling a model, and it holds no live claim. Its own scan then has
        /// to find the ticket takeable, so tags, omissions, refusals, <c>has</c>,
        /// projects, column rule and scope all fold it with no second copy of the rules. With
        /// no runner store, none is free.
        /// </summary>
        public async Task<string?> FreeLocalAsync(long issueId, string localModel, CancellationToken ct)
        {
            if (!dispatch.HasRunnerStore) return null;

            _peers ??= await dispatch.LivePeersAsync(now, asking.LiveSince, asking.Name, ct, load);
            _holding ??= await dispatch.HoldingAsync(now, ct);

            foreach (var peer in _peers)
            {
                if (!RunsLocally(peer.Declaration.Models, localModel) || peer.Pulling || _holding.Contains((peer.Name, peer.Where))) continue;
                if ((await TakeableAsync(peer, ct)).Contains(issueId)) return peer.Name;
            }

            return null;
        }

        /// <summary>
        /// The name of the first peer marked preferred that is free to take
        /// <paramref name="issueId"/>, or null: live (the peer filter drops a
        /// paused, exhausted, agent-down, out-of-bounds or gone one), not
        /// pulling a model, holding no live claim at its checkout, and finding
        /// the ticket takeable on its own declaration, so every rule of its own
        /// folds it with no second copy. With no runner store, none is free.
        /// </summary>
        public async Task<string?> PreferredFreeAsync(long issueId, CancellationToken ct)
        {
            if (!dispatch.HasRunnerStore) return null;

            _peers ??= await dispatch.LivePeersAsync(now, asking.LiveSince, asking.Name, ct, load);
            _holding ??= await dispatch.HoldingAsync(now, ct);

            foreach (var peer in _peers)
            {
                if (!peer.Declaration.Preferred || peer.Pulling || _holding.Contains((peer.Name, peer.Where))) continue;
                if ((await TakeableAsync(peer, ct)).Contains(issueId)) return peer.Name;
            }

            return null;
        }

        private async Task<HashSet<long>> TakeableAsync(Peer peer, CancellationToken ct)
        {
            if (!_takeable.TryGetValue(peer.Id, out var ids))
            {
                ids = await dispatch.TakeableByAsync(caller, peer, offsetMinutes, load, ct);
                _takeable[peer.Id] = ids;
            }

            return ids;
        }
    }

    private bool HasRunnerStore => runners is not null;

    /// <summary>Every runner and checkout holding a live claim, as <see cref="Runners.HeldAsync"/> reads them.</summary>
    private async Task<HashSet<(string Runner, string Where)>> HoldingAsync(DateTimeOffset now, CancellationToken ct) =>
        (await runners!.HeldAsync(db, claims, now, ct)).Keys.ToHashSet();

    /// <summary>
    /// One peer a scan could defer to, or count as waiting: a beat and a
    /// session of the same key are two of these, never one, because a key's
    /// own several sessions can each hold a different ticket at a different
    /// checkout. <see cref="Id"/> is the identity <see cref="PeerScans"/> and
    /// <see cref="WaitingOnARunnerAsync"/> both key their own memoised scans
    /// on - <c>"beat:" + Name</c> or <c>"session:" + session id</c>, never
    /// <c>(Name, Where)</c>, since a beat and a session of one process can
    /// share a <c>Where</c>.
    /// <see cref="Where"/> is the checkout it runs at, the other half of the key
    /// <see cref="Runners.HeldAsync"/> reads a claim by.
    /// <see cref="LastSeenAt"/> is the beat's own heartbeat for a beat peer, or
    /// the session's for a session peer - <see cref="ReadyBoardAsync"/>'s own
    /// need; every other reader of this record has never asked for it.
    /// </summary>
    private sealed record Peer(string Id, string Name, string Where, RunnerDeclaration Declaration, DateTimeOffset LastSeenAt, bool Pulling = false);

    /// <summary>
    /// Every peer that is here, running, and has budget left, excluding
    /// <paramref name="excludeName"/> by key name - the loop sends only its
    /// own key name as <c>runner</c>, never its <c>where</c>, so a caller
    /// cannot otherwise be told apart from its own sibling sessions. A key
    /// contributes a beat peer when its beat passes the live filter, plus one
    /// session peer per live session, additively - exactly
    /// <see cref="Runner.IsLive"/>'s own reading of the two, carried into who
    /// counts as a peer.
    /// </summary>
    private async Task<List<Peer>> LivePeersAsync(DateTimeOffset now, DateTimeOffset liveSince, string? excludeName, CancellationToken ct, ScanLoad? load = null) =>
        await PeersOfAsync(load?.Joined ?? await JoinRunnersAsync(load?.RunnerConfigsByKeyId, ct), now, liveSince, excludeName, ct);

    /// <summary>
    /// Every runner <see cref="Runner.JoinAsync"/> knows of - keys, beats, sessions
    /// and configs, four reads - or, with no key store, the bare heartbeat table.
    /// <paramref name="configs"/> is every key's config where the caller already
    /// read them. One join per scan: a <see cref="ScanLoad"/> holds it.
    /// </summary>
    private async Task<List<Runner>> JoinRunnersAsync(IReadOnlyDictionary<Guid, EfHatchRunnerConfig>? configs, CancellationToken ct) =>
        keys is not null
            ? await Runner.JoinAsync(db, keys, ct, configs)
            : (await db.LegacyRunners.AsNoTracking().ToListAsync(ct)).Select(r => new Runner(null, null, r)).ToList();

    /// <summary>
    /// <see cref="LivePeersAsync"/>'s fold over a join already read: who is live
    /// at <paramref name="now"/>, and what each declares. No database read of its
    /// own beyond resolving an owner a declaration names.
    /// </summary>
    private async Task<List<Peer>> PeersOfAsync(
        IReadOnlyList<Runner> joined, DateTimeOffset now, DateTimeOffset liveSince, string? excludeName, CancellationToken ct)
    {
        var peers = new List<Peer>();
        foreach (var runner in joined)
        {
            if (string.Equals(runner.Name, excludeName, StringComparison.Ordinal)) continue;

            if (runner.Beat is { } beat && IsLiveBeat(beat, now, liveSince))
                peers.Add(new Peer($"beat:{runner.Name}", runner.Name, beat.Where ?? "", await RunnerDeclaration.OfAsync(beat, actors, ct, runner.Config), beat.LastSeenAt, beat.Pulling));

            if (sessions is null || runner.Sessions is null) continue;
            foreach (var session in runner.Sessions)
            {
                if (!IsLiveSession(session, runner.Config, now, liveSince)) continue;
                peers.Add(new Peer($"session:{session.Id}", runner.Name, session.Where ?? "", await RunnerDeclaration.OfAsync(runner, [session], actors, ct, now), session.LastSeenAt, session.Pulling));
            }
        }

        return peers;
    }

    /// <summary>A beat as a peer: here, running, and has budget left - the filter every peer read has always drawn.</summary>
    private static bool IsLiveBeat(EfHatchRunner beat, DateTimeOffset now, DateTimeOffset liveSince) =>
        beat.RetiredAt == null
        && beat.LastSeenAt >= liveSince
        && beat.Kind == EfHatchRunner.LoopKind
        && beat.State == EfHatchRunner.Running
        && (beat.ExhaustedUntil == null || beat.ExhaustedUntil <= now)
        && (beat.AgentDownUntil == null || beat.AgentDownUntil <= now)
        && (beat.UntilAt == null || beat.UntilAt > now)
        && (beat.MaxRuns == null || (beat.Runs ?? 0) < beat.MaxRuns);

    /// <summary>A session as a peer: the same filter <see cref="IsLiveBeat"/> draws for a beat, its bounds narrowed against the key's own config.</summary>
    private static bool IsLiveSession(EfHatchRunnerSession session, EfHatchRunnerConfig? config, DateTimeOffset now, DateTimeOffset liveSince)
    {
        if (session.EndedAt != null || session.LastSeenAt < liveSince) return false;
        if (session.Kind != EfHatchRunner.LoopKind || session.State != EfHatchRunner.Running) return false;
        if (session.ExhaustedUntil is { } exhaustedUntil && exhaustedUntil > now) return false;
        if (session.AgentDownUntil is { } agentDownUntil && agentDownUntil > now) return false;

        // A loop stood down for a takeover still beats as running, but a conversation has its machine: it can take no ticket.
        if (session.HoldingTakeoverId is not null) return false;

        var bounds = RunnerSessions.Effective(config, session);
        if (bounds.UntilAt.Value is { } untilAt && untilAt <= now) return false;
        if (bounds.MaxRuns.Value is { } maxRuns && (session.Runs ?? 0) >= maxRuns) return false;

        return true;
    }

    /// <summary>
    /// The issues a scan on <paramref name="peer"/>'s own declaration finds
    /// clear, or parked only behind higher-ranking work. A peer whose
    /// declaration is refused - <c>Mine</c> with no owner - takes none.
    /// </summary>
    private async Task<HashSet<long>> TakeableByAsync(ScanCaller caller, Peer peer, int offsetMinutes, ScanLoad? load, CancellationToken ct)
    {
        var declared = peer.Declaration;
        if (declared.Refusal is not null) return [];

        var scan = await ScanAsync(
            caller, offsetMinutes, declared.Under, null, declared.Repos, declared.Mine, ct, declared.Principal,
            tags: declared.Tags, projects: declared.Projects,
            asking: new RunnerAsking(peer.Name, time.GetUtcNow()), foldLetGo: false, models: declared.Models,
            has: declared.Has, refusal: declared.ToRefusal(),
            within: await PeerWithinAsync(peer, ct), signing: declared.Signing, forge: declared.Forge, load: load);
        if (scan.Failure is not null) return [];

        return scan.Rows
            .Where(r => r.Blocked is null || r.BlockedKind == BlockedKinds.Turn)
            .Select(r => r.Issue.Id)
            .ToHashSet();
    }

    /// <summary>
    /// <see cref="TakeableByAsync"/> with the peer's models and dependencies left
    /// unjudged, and its signing and forge with them: what it would take if it never folded
    /// on any of the four. Every other
    /// field stays the peer's own, its column rule included - a row stuck on
    /// columns is not stuck on a toolchain.
    /// </summary>
    private async Task<HashSet<long>> TakeableIgnoringToolchainByAsync(ScanCaller caller, Peer peer, int offsetMinutes, ScanLoad? load, CancellationToken ct)
    {
        var declared = peer.Declaration;
        if (declared.Refusal is not null) return [];

        var scan = await ScanAsync(
            caller, offsetMinutes, declared.Under, null, declared.Repos, declared.Mine, ct, declared.Principal,
            tags: declared.Tags, projects: declared.Projects,
            asking: new RunnerAsking(peer.Name, time.GetUtcNow()), foldLetGo: false, models: ModelDeclaration.Unjudged,
            has: HasDeclaration.Unjudged,
            refusal: new RunnerRefusal(peer.Name, [], declared.StatusMode, declared.StatusIds),
            within: await PeerWithinAsync(peer, ct), signing: SigningDeclaration.Unjudged,
            forge: ForgeDeclaration.Unjudged, load: load);
        if (scan.Failure is not null) return [];

        return scan.Rows
            .Where(r => r.Blocked is null || r.BlockedKind == BlockedKinds.Turn)
            .Select(r => r.Issue.Id)
            .ToHashSet();
    }

    /// <summary>
    /// The issues whose next move is clear, that no live peer can take, because
    /// every live peer's own declaration folds them on a model or on a
    /// development dependency - and on nothing else. Empty where no peer is
    /// live. A peer that never declared models or dependencies is never
    /// counted as lacking them. Ordered by tier, then rank.
    /// </summary>
    public async Task<IReadOnlyList<WaitingOnARunnerDto>> WaitingOnARunnerAsync(
        ScanCaller caller, int offsetMinutes, DateTimeOffset liveSince, CancellationToken ct, ScanLoad? load = null)
    {
        var now = time.GetUtcNow();
        var fleet = (await LivePeersAsync(now, liveSince, null, ct, load)).Where(p => p.Declaration.Refusal is null).ToList();

        if (fleet.Count == 0) return [];
        var declared = fleet.Select(f => f.Declaration).ToList();

        // A fleet that judges neither can never fold on a toolchain, so no
        // issue is stuck on one - and an unprofiled fleet is spared the scans.
        // Signing is a third thing a row can be stuck on, but only where some
        // project allows only signed commits, so an install that never uses
        // the setting reads nothing more than it did. A forge that fails is a fourth, and
        // a runner that says so cannot take a step that ends in a pull request.
        var signedOnly = await db.Projects.AnyAsync(p => !p.AllowsUnsignedCommits, ct);
        if (declared.Any(d => !d.Models.Judged && !d.Has.Judged && d.Refused.Count == 0
                              && d.Forge.State != RunnerForge.Fails
                              && (!signedOnly || d.Signing.State == RunnerSigning.Works))) return [];

        // Read lazily, past both early returns above: a call that stops there
        // must not pay for a load it never uses.
        var scanLoad = load ?? await ReadLoadAsync(caller, now, ct);

        HashSet<long>? stuck = null;
        foreach (var peer in fleet)
        {
            var ids = await TakeableIgnoringToolchainByAsync(caller, peer, offsetMinutes, scanLoad, ct);
            if (stuck is null) stuck = ids;
            else stuck.IntersectWith(ids);
            if (stuck.Count == 0) return [];
        }

        foreach (var peer in fleet)
        {
            stuck!.ExceptWith(await TakeableByAsync(caller, peer, offsetMinutes, scanLoad, ct));
            if (stuck.Count == 0) return [];
        }

        var board = await ScanAsync(caller, offsetMinutes, null, null, RepositoryDeclaration.Undeclared, false, ct, load: scanLoad);
        var rows = board.Rows.ToDictionary(r => r.Issue.Id);

        var listed = new List<WaitingOnARunnerDto>();
        foreach (var row in stuck!
                     .Where(rows.ContainsKey)
                     .Select(id => rows[id])
                     .OrderByDescending(r => r.EffectivePriority)
                     .ThenBy(r => scanLoad.FixIssueIds.Contains(r.Issue.Id) ? 0 : 1)
                     .ThenBy(r => r.Issue.Rank)
                     .ThenBy(r => r.Issue.Id))
        {
            if (await MissingAcrossFleetAsync(row, declared, board, ct) is not { } missing) continue;

            listed.Add(new WaitingOnARunnerDto(
                IssueKey.Format(row.Issue.Project!.Key, row.Issue.Number), row.Issue.Title, row.Issue.Type, row.From.Name, missing));
        }

        return listed;
    }

    /// <summary>
    /// The reader's visible issues the loop would carry now were every inherited
    /// level and pull honoured, and does not, because the walk passed it over at
    /// a project line - and which line. Only a row held for nothing but that is
    /// listed: one folded earlier (a claim, a dependency, a full column) or
    /// parked behind a higher tier is not. Ordered as
    /// <see cref="WaitingOnARunnerAsync"/> orders: priority, the issue fixing a failing trunk, rank, id.
    /// </summary>
    public async Task<IReadOnlyList<AcrossHold>> HeldAtProjectLineAsync(ScanCaller caller, CancellationToken ct, ScanLoad? load = null)
    {
        var scanLoad = load ?? await ReadLoadAsync(caller, time.GetUtcNow(), ct);
        var board = await ScanAsync(caller, 0, null, null, RepositoryDeclaration.Undeclared, false, ct, load: scanLoad);

        return board.Rows
            .Where(r => !r.Hop && r.Across is not null && r.BlockedKind == BlockedKinds.Person)
            .OrderByDescending(r => r.EffectivePriority)
            .ThenBy(r => scanLoad.FixIssueIds.Contains(r.Issue.Id) ? 0 : 1)
            .ThenBy(r => r.Issue.Rank)
            .ThenBy(r => r.Issue.Id)
            .Select(r => new AcrossHold(r, r.Across!))
            .ToList();
    }

    /// <summary>
    /// A peer's own takeable rows, as a <see cref="Scan"/> rather than the
    /// ids <see cref="TakeableByAsync"/> narrows to - <see cref="TakersAsync"/>
    /// needs a row's own <see cref="ScanRow.Blocked"/> sentence for a peer
    /// that cannot take it, not only the ones that can.
    /// </summary>
    private async Task<Scan> PeerRowsAsync(ScanCaller caller, Peer peer, int offsetMinutes, ScanLoad? load, CancellationToken ct)
    {
        var declared = peer.Declaration;
        return await ScanAsync(
            caller, offsetMinutes, declared.Under, null, declared.Repos, declared.Mine, ct, declared.Principal,
            tags: declared.Tags, projects: declared.Projects,
            asking: new RunnerAsking(peer.Name, time.GetUtcNow()), foldLetGo: false, models: declared.Models,
            has: declared.Has, refusal: declared.ToRefusal(),
            within: await PeerWithinAsync(peer, ct), signing: declared.Signing, forge: declared.Forge, load: load);
    }

    private readonly Dictionary<Guid, VisibleProjects> peerScopes = [];

    /// <summary>
    /// Why a peer's scan has no row for <paramref name="issue"/> at all: its
    /// owner cannot see the issue's project, or - the other reason a row goes
    /// missing - it is outside the subtree the peer runs under.
    /// </summary>
    private async Task<string> OutsideScopeAsync(Peer peer, EfHatchIssue issue, CancellationToken ct)
    {
        if (await PeerWithinAsync(peer, ct) is { } within && !within.Sees(issue.ProjectId))
            return $"its owner cannot see {issue.Project?.Key ?? "the project"}";

        return string.IsNullOrWhiteSpace(peer.Declaration.Under)
            ? "outside its scope"
            : $"outside its scope: {peer.Declaration.Under}";
    }

    /// <summary>
    /// The projects a peer's owner can see, read once per owner for this
    /// <see cref="Dispatch"/>. Null, unbounded, for a peer that belongs to
    /// nobody, a <see cref="Runners"/> this was built without, and a wall that
    /// is down - the rules <see cref="CallerScope"/> answers a key by.
    /// </summary>
    private async Task<VisibleProjects?> PeerWithinAsync(Peer peer, CancellationToken ct)
    {
        if (runners is null || peer.Declaration.OwnerPersonId is not { } owner) return null;
        if (peerScopes.TryGetValue(owner, out var known)) return known;

        var scopes = await runners.OwnerScopesAsync(db, [owner], ct);
        var scope = scopes.GetValueOrDefault(owner, VisibleProjects.Everything);
        peerScopes[owner] = scope;
        return scope;
    }

    /// <summary>
    /// <see cref="TakersAsync"/>'s answer for one row: the live runners -
    /// named once each, a beat and its sessions sharing a name - that could
    /// take it right now, and why each of the rest cannot.
    /// </summary>
    public sealed record StepTakers(IReadOnlyList<string> Takers, IReadOnlyList<RunnerReasonDto> Untaken);

    /// <summary>
    /// <see cref="StepTakers"/> plus, for <see cref="ReadyBoardAsync"/> alone,
    /// which peers - by <see cref="Peer.Id"/>, not by name - take the row: a
    /// name's several sessions may hold different checkouts, and only
    /// <see cref="Runners.HeldAsync"/>'s own key, the pair, says which of them
    /// is idle.
    /// </summary>
    private sealed record StepReadiness(IReadOnlyList<string> Takers, IReadOnlyList<RunnerReasonDto> Untaken, IReadOnlyList<string> TakenByPeerIds);

    /// <summary>
    /// For every row the board judges actionable, which live runners could
    /// take it, and why each that cannot cannot - the queue's
    /// <c>takers=true</c> read. Keyed by issue id; every judged row gets an
    /// entry, including one with no takers at all. Empty where no live
    /// runner exists, or where the board scan itself fails.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, StepTakers>> TakersAsync(
        ScanCaller caller, int offsetMinutes, DateTimeOffset liveSince, CancellationToken ct, ScanLoad? load = null) =>
        (await TakersWithRowsAsync(caller, offsetMinutes, liveSince, ct, load)).Takers;

    /// <summary>
    /// <see cref="TakersAsync"/>'s body, with the undeclared board scan it ran
    /// handed back too, so a caller that needs the rows does not scan twice.
    /// The board is null where no live runner exists or the scan failed.
    /// </summary>
    private async Task<(Scan? Board, Dictionary<long, StepTakers> Takers)> TakersWithRowsAsync(
        ScanCaller caller, int offsetMinutes, DateTimeOffset liveSince, CancellationToken ct, ScanLoad? load = null)
    {
        var now = time.GetUtcNow();
        var fleet = (await LivePeersAsync(now, liveSince, null, ct, load)).Where(p => p.Declaration.Refusal is null).ToList();
        if (fleet.Count == 0) return (null, new Dictionary<long, StepTakers>());

        var board = await ScanAsync(caller, offsetMinutes, null, null, RepositoryDeclaration.Undeclared, false, ct, load: load);
        if (board.Failure is not null) return (null, new Dictionary<long, StepTakers>());

        // A split row is left out: who can split is said by a runner as it asks, so no peer can be judged for it.
        var judged = board.Rows
            .Where(r => (r.Blocked is null || r.BlockedKind == BlockedKinds.Turn) && r.Kind != WorkKinds.Split)
            .Select(r => r.Issue.Id)
            .ToList();
        if (judged.Count == 0) return (null, new Dictionary<long, StepTakers>());

        var scans = new Dictionary<string, Scan>();
        foreach (var peer in fleet)
            scans[peer.Id] = await PeerRowsAsync(caller, peer, offsetMinutes, load, ct);

        var readiness = await ReadinessAsync(board, judged, fleet, scans, ct);
        return (board, readiness.ToDictionary(p => p.Key, p => new StepTakers(p.Value.Takers, p.Value.Untaken)));
    }

    /// <summary>
    /// <see cref="TakersWithRowsAsync"/>'s and <see cref="ReadyBoardAsync"/>'s
    /// shared half: for each of <paramref name="ids"/>, which of
    /// <paramref name="fleet"/>'s names take it, why each name that does not
    /// cannot - one representative peer's own sentence, the way
    /// <see cref="TakersAsync"/> has always read it - and which peers, by id,
    /// take it at all, additive across a name's several sessions.
    /// </summary>
    private async Task<Dictionary<long, StepReadiness>> ReadinessAsync(
        Scan board, IReadOnlyList<long> ids, List<Peer> fleet, Dictionary<string, Scan> scans, CancellationToken ct)
    {
        var groups = fleet
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .Select(g => g.ToList())
            .ToList();

        var boardRows = board.Rows.GroupBy(r => r.Issue.Id).ToDictionary(g => g.Key, g => g.First());

        bool Takes(Peer peer, long id)
        {
            var scan = scans[peer.Id];
            return scan.Failure is null && scan.Rows.Any(r =>
                r.Issue.Id == id && (r.Blocked is null || r.BlockedKind == BlockedKinds.Turn));
        }

        var result = new Dictionary<long, StepReadiness>();
        foreach (var id in ids)
        {
            var takers = new List<string>();
            var takenByPeerIds = new List<string>();
            var untaken = new List<RunnerReasonDto>();

            foreach (var group in groups)
            {
                var taking = group.Where(peer => Takes(peer, id)).ToList();

                if (taking.Count > 0)
                {
                    takers.Add(group[0].Name);
                    takenByPeerIds.AddRange(taking.Select(p => p.Id));
                    continue;
                }

                var first = group[0];
                var firstScan = scans[first.Id];
                var reason = firstScan.Failure
                    ?? firstScan.Rows.FirstOrDefault(r => r.Issue.Id == id)?.Blocked
                    ?? await OutsideScopeAsync(first, boardRows[id].Issue, ct);
                untaken.Add(new RunnerReasonDto(first.Name, reason));
            }

            takers.Sort(StringComparer.Ordinal);
            result[id] = new StepReadiness(
                takers,
                takers.Count < 2
                    ? untaken.OrderBy(u => u.Runner, StringComparer.Ordinal).ToList()
                    : [],
                takenByPeerIds);
        }

        return result;
    }

    /// <summary>
    /// The projects whose clear implementation steps no live runner, or only
    /// one, can take - the union of <see cref="TakersAsync"/>'s takers over a
    /// project's steps has at most one name. Each row names the steps, the
    /// taker if any, and why each other live runner cannot. Empty where no
    /// runner is live. Ordered by project key.
    /// </summary>
    public async Task<IReadOnlyList<RunnerCapacityDto>> RunnerCapacityAsync(
        ScanCaller caller, int offsetMinutes, DateTimeOffset liveSince, CancellationToken ct, ScanLoad? load = null)
    {
        var (board, takers) = await TakersWithRowsAsync(caller, offsetMinutes, liveSince, ct, load);
        if (board is null || Columns.Implementation(board.Statuses) is not { } implementation) return [];

        var listed = new List<RunnerCapacityDto>();
        foreach (var project in board.Rows
                     .Where(r => r.From.Id == implementation.Id && !r.Hop && takers.ContainsKey(r.Issue.Id))
                     .GroupBy(r => r.Issue.Project!.Key)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var steps = project.OrderBy(r => r.Issue.Rank).ThenBy(r => r.Issue.Id).ToList();
            var union = steps
                .SelectMany(s => takers[s.Issue.Id].Takers)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            if (union.Count > 1) continue;

            // A project is listed only when every step has fewer than two
            // takers, so every step carries its Untaken; the first step's, less
            // any runner that takes a later one, is already in name order.
            var reasons = takers[steps[0].Issue.Id].Untaken.Where(u => !union.Contains(u.Runner)).ToList();

            listed.Add(new RunnerCapacityDto(
                project.Key, steps.Count,
                steps.Take(10).Select(s => IssueKey.Format(project.Key, s.Issue.Number)).ToList(),
                union, reasons));
        }

        return listed;
    }

    /// <summary>One ready step, as <see cref="ReadyBoardAsync"/> reads it - see <see cref="ReadyBoard"/>.</summary>
    public sealed record ReadyStep(
        long IssueId, int ProjectId, string ProjectKey, string Key, long Rank,
        IReadOnlyList<string> Takers, IReadOnlyList<string> TakenByPeerIds, IReadOnlyList<RunnerReasonDto> Untaken);

    /// <summary>One live, non-refusing peer, as <see cref="ReadyBoardAsync"/> names it - <see cref="Id"/> is <see cref="Peer.Id"/>, the key <see cref="Runners.HeldAsync"/> is not keyed by, so a caller joins on <see cref="Name"/> and <see cref="Where"/> instead.</summary>
    public sealed record ReadyPeer(string Id, string Name, string Where, DateTimeOffset LastSeenAt);

    /// <summary>One runner <see cref="Runner.JoinAsync"/> knows of at all, live or not, and the newest of its beat's or any of its sessions' heartbeats.</summary>
    public sealed record KnownRunner(string Name, DateTimeOffset? LastSeenAt);

    /// <summary>
    /// <see cref="ReadyBoardAsync"/>'s answer: every ready step the board holds,
    /// who could take each, the live fleet those takers are drawn from, and
    /// every runner this Hatch has ever heard from - live or not, since
    /// <c>ready-no-runner</c> names a quiet one too. <see cref="Scan"/> is the
    /// whole scan the steps were kept from, folded rows included, so a check that
    /// watches the rest of the board reads it rather than scanning again; null
    /// where the scan failed.
    /// </summary>
    public sealed record ReadyBoard(IReadOnlyList<ReadyStep> Steps, IReadOnlyList<ReadyPeer> LivePeers, IReadOnlyList<KnownRunner> KnownRunners, Scan? Scan = null);

    /// <summary>
    /// Every ready step on the whole board - HA-2497's own read, shared by
    /// <see cref="ReadyWork"/> so its two checks never scan twice or disagree
    /// with each other, or with <see cref="TakersAsync"/>, about what "ready"
    /// means. A ready step is a row the walk calls clear, or parked only
    /// behind higher-ranking work - the same reading <see cref="TakersAsync"/>
    /// gives "judged" - that is not a hop and whose <see cref="ScanRow.Kind"/>
    /// is <see cref="WorkKinds.Advance"/>, <see cref="WorkKinds.Conflicts"/> or
    /// <see cref="WorkKinds.Build"/>: the merges column's own kinds
    /// (<see cref="WorkKinds.Merge"/>, <see cref="WorkKinds.Update"/>,
    /// <see cref="WorkKinds.Pushback"/>, <see cref="WorkKinds.Hold"/>) are the
    /// train's, not a session's to claim.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="TakersAsync"/>, this scans the board whether or not a
    /// peer is live at all - a board nobody is watching is exactly the case
    /// <c>ready-no-runner</c> exists to catch - and, for every step, names
    /// which peers (by id, not only by name) take it, so <see cref="ReadyWork"/>
    /// can tell an idle peer from a busy one of the same name at a different
    /// checkout.
    /// </remarks>
    public async Task<ReadyBoard> ReadyBoardAsync(ScanCaller caller, DateTimeOffset liveSince, CancellationToken ct, ScanLoad? load = null)
    {
        var now = time.GetUtcNow();
        var fleet = (await LivePeersAsync(now, liveSince, null, ct, load)).Where(p => p.Declaration.Refusal is null).ToList();

        var board = await ScanAsync(caller, 0, null, null, RepositoryDeclaration.Undeclared, false, ct, load: load);
        var known = await KnownRunnersAsync(ct, load);
        if (board.Failure is not null) return new ReadyBoard([], [], known);

        var ready = board.Rows
            .Where(r => !r.Hop && (r.Blocked is null || r.BlockedKind == BlockedKinds.Turn)
                && r.Kind is WorkKinds.Advance or WorkKinds.Conflicts or WorkKinds.Build)
            .ToList();

        var scans = new Dictionary<string, Scan>();
        foreach (var peer in fleet)
            scans[peer.Id] = await PeerRowsAsync(caller, peer, 0, load, ct);

        var readiness = await ReadinessAsync(board, ready.Select(r => r.Issue.Id).ToList(), fleet, scans, ct);

        var steps = ready.Select(r =>
        {
            var found = readiness[r.Issue.Id];
            return new ReadyStep(
                r.Issue.Id, r.Issue.ProjectId, r.Issue.Project!.Key, IssueKey.Format(r.Issue.Project!.Key, r.Issue.Number), r.Issue.Rank,
                found.Takers, found.TakenByPeerIds, found.Untaken);
        }).ToList();

        var livePeers = fleet.Select(p => new ReadyPeer(p.Id, p.Name, p.Where, p.LastSeenAt)).ToList();

        return new ReadyBoard(steps, livePeers, known, board);
    }

    /// <summary>
    /// Every runner <see cref="Runner.JoinAsync"/> knows of, live or not, with
    /// the newest of its beat's own heartbeat and any of its sessions' - not
    /// <see cref="Runner.LastSeenAt"/>, which never looks at a session. Falls
    /// back to the bare heartbeat table with no key store, as
    /// <see cref="LivePeersAsync"/> does.
    /// </summary>
    private async Task<IReadOnlyList<KnownRunner>> KnownRunnersAsync(CancellationToken ct, ScanLoad? load = null)
    {
        var joined = load?.Joined ?? await JoinRunnersAsync(load?.RunnerConfigsByKeyId, ct);

        return joined.Select(r => new KnownRunner(r.Name, r.LastSeenAt)).ToList();
    }

    /// <summary>
    /// What no live runner has, for one row: the model it runs on, and the
    /// development dependencies its project's repositories ask for, and a runner
    /// that signs its commits where the project allows only signed ones, and a runner whose
    /// forge works where the move ends in a pull request. Each check
    /// reads only the declarations that judged that capability, and is skipped
    /// where none did. Null where one runner is short on one thing and another on
    /// another - a split fleet - since neither sentence is true of all of them.
    /// </summary>
    private async Task<string?> MissingAcrossFleetAsync(
        ScanRow row, IReadOnlyList<RunnerDeclaration> declared, Scan board, CancellationToken ct)
    {
        var parts = new List<string>();

        // A runner that refuses models judges them, though it may never have
        // declared any: it offers what it does not refuse, and what it declared.
        var withModels = declared.Where(d => d.Models.Judged || d.Refused.Count > 0).ToList();
        if (withModels.Count > 0 && !string.IsNullOrWhiteSpace(row.Model))
        {
            var model = row.Model;
            if (ModelFamilies.Aliases.Contains(model))
            {
                if (!withModels.Any(d => !RunnerModels.Refuses(d.Refused, model)
                                         && (!d.Models.Judged || d.Models.Has.Count == 0 || d.Models.Has.Contains(model))))
                    parts.Add(row.ModelIsLocal ? RequiresLocally(model) : $"no live runner offers {model}");
            }
            else if (ModelFamilies.Default.AgentOf(model) is { } owner)
            {
                var ofAgent = withModels.Where(d => d.Models.Agent is null || d.Models.Agent == owner).ToList();
                if (ofAgent.Count == 0)
                    parts.Add(row.ModelIsLocal ? RequiresLocally(model) : $"pinned to {model} - no live runner's agent is {owner}");
                else if (ofAgent.All(d => RunnerModels.Refuses(d.Refused, model))
                         || ofAgent.All(d => !Offers(d.Models, model, owner)))
                    parts.Add(row.ModelIsLocal ? RequiresLocally(model) : $"no live runner offers {model}");
            }
        }

        var withHas = declared.Where(d => d.Has.Judged).ToList();
        if (withHas.Count > 0)
        {
            var requirement = await DependencyRequirementAsync(row.Issue.Project!, ct);
            if (requirement.Invalid is { } invalid)
            {
                parts.Add(invalid);
            }
            else
            {
                var needed = NeededPhrases(
                    requirement.Needs.OrderBy(n => n.Id, StringComparer.Ordinal).ThenBy(n => n.Version, StringComparer.Ordinal)
                        .Select(n => (n.Id, n.Version)),
                    withHas);

                if (needed.Count > 0) parts.Add($"no live runner has {Listed(needed)}");
            }
        }

        // Here a live runner that never said counts as not signing, on purpose:
        // a project that allows only signed commits wants a runner known to sign.
        if (!row.Issue.Project!.AllowsUnsignedCommits && !declared.Any(d => d.Signing.State == RunnerSigning.Works))
            parts.Add("no live runner signs its commits");

        // Unlike signing, a runner that never said is not judged here: only a fleet that
        // has all said its forge fails has nobody who can open the pull request.
        if (declared.All(d => d.Forge.Fails)
            && ForgeNeed(
                row.Issue, row.From, row.To, row.Hop, row.Kind == WorkKinds.Build,
                Columns.Implementation(board.Statuses), board.Gate, board.Family) != ForgeNeeds.None)
            parts.Add("no live runner can open a pull request");

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static string RequiresLocally(string model) => $"requires {model} locally - no live runner lists it";

    /// <summary>
    /// Which of <paramref name="needs"/> no peer in <paramref name="withHas"/>
    /// satisfies, each as a phrase naming the id and, where declared, the
    /// minimum version - shared so <see cref="MissingAcrossFleetAsync"/> and
    /// <see cref="FleetLacksAsync"/> judge a version the same way. The caller
    /// orders <paramref name="needs"/>; this does not.
    /// </summary>
    private static List<string> NeededPhrases(IEnumerable<(string Id, string? Version)> needs, IReadOnlyList<RunnerDeclaration> withHas)
    {
        var needed = new List<string>();
        foreach (var need in needs)
        {
            if (withHas.Any(d => d.Has.VersionsOf(need.Id).Any(v => DependencyVersion.Satisfies(need.Version, v)))) continue;
            needed.Add(need.Version is null ? need.Id : $"{need.Id} {need.Version} or newer");
        }

        return needed;
    }

    /// <summary>
    /// What no live peer has, of a set of dependencies parsed from a branch's
    /// own edit to <see cref="DependencyDeclaration.Path"/> - not the trunk's,
    /// which <see cref="MissingAcrossFleetAsync"/> reads instead. A peer that
    /// declared which repositories it binds and does not bind
    /// <paramref name="canonical"/> is never asked, the same restriction
    /// <see cref="TakeableByAsync"/> scans under. Null where no live peer is
    /// relevant, where none judges <c>Has</c> at all, or where every need is
    /// met.
    /// </summary>
    public async Task<string?> FleetLacksAsync(
        IReadOnlyList<DeclaredDependency> needs, string canonical, DateTimeOffset liveSince, CancellationToken ct)
    {
        if (needs.Count == 0) return null;

        return FleetLacks(needs, canonical, await FleetDeclarationsAsync(liveSince, ct));
    }

    /// <summary>
    /// What every live peer has declared - the one read <see cref="FleetLacksAsync"/> makes,
    /// for a pass that asks it of several cards and so reads it once, then judges each with
    /// <see cref="FleetLacks"/>.
    /// </summary>
    public async Task<IReadOnlyList<RunnerDeclaration>> FleetDeclarationsAsync(DateTimeOffset liveSince, CancellationToken ct) =>
        (await LivePeersAsync(time.GetUtcNow(), liveSince, null, ct)).Select(p => p.Declaration).ToList();

    /// <summary>
    /// The live fleet as <see cref="FleetDeclarationsAsync"/> reads it, at the
    /// cutoff <see cref="Runners"/> draws now - for a caller that holds no
    /// <see cref="ScanLoad"/> and so reads the fleet for itself, once. Empty with
    /// no runner store, as the load's own reading is.
    /// </summary>
    public async Task<IReadOnlyList<RunnerDeclaration>> LiveFleetAsync(CancellationToken ct) =>
        runners is null ? [] : await FleetDeclarationsAsync(runners.Cutoff(time.GetUtcNow()), ct);

    /// <summary>
    /// The one read of the fleet a <see cref="ScanLoad"/> makes: the join once, with
    /// the configs the load has already read, and every live peer's declaration
    /// at <paramref name="now"/>. Empty with no runner store. Returns the join as
    /// well, so <see cref="LivePeersAsync"/> and <see cref="KnownRunnersAsync"/>
    /// read it from the load rather than again.
    /// </summary>
    internal async Task<(IReadOnlyList<Runner>? Joined, IReadOnlyList<RunnerDeclaration> Fleet)> ReadFleetAsync(
        DateTimeOffset now, IReadOnlyDictionary<Guid, EfHatchRunnerConfig> configs, CancellationToken ct)
    {
        if (runners is null) return (null, []);

        var joined = await JoinRunnersAsync(configs, ct);
        var peers = await PeersOfAsync(joined, now, runners.Cutoff(now), null, ct);
        return (joined, peers.Select(p => p.Declaration).ToList());
    }

    /// <summary>
    /// <see cref="FleetLacksAsync"/>'s judgement against declarations already in hand: no
    /// database, and the same answer for the same peers.
    /// </summary>
    public static string? FleetLacks(
        IReadOnlyList<DeclaredDependency> needs, string canonical, IReadOnlyList<RunnerDeclaration> peers)
    {
        if (needs.Count == 0) return null;

        var fleet = peers
            .Where(d => d.Refusal is null && (!d.Repos.IsDeclared || d.Repos.Match(canonical) is not null))
            .ToList();

        var withHas = fleet.Where(d => d.Has.Judged).ToList();
        if (withHas.Count == 0) return null;

        var needed = NeededPhrases(
            needs.OrderBy(n => n.Id, StringComparer.Ordinal).ThenBy(n => n.Version, StringComparer.Ordinal)
                .Select(n => (n.Id, n.Version)),
            withHas);

        return needed.Count == 0 ? null : $"no live runner has {Listed(needed)}";
    }

    /// <summary>
    /// What a review row says when the pull request written for it is still waiting to be opened: the
    /// project's driver opens it, so the sentence names the driver, or says no live runner is eligible
    /// to be one - the same words a merges row has. Any other row keeps <paramref name="sentence"/>.
    /// </summary>
    private static string WaitingToBeOpened(
        EfHatchIssue issue, string sentence, (string Name, DateTimeOffset LastSeenAt)? driver, DateTimeOffset now) =>
        !WaitingPullRequest.Has(issue) || !string.IsNullOrWhiteSpace(issue.PullRequestUrl)
            ? sentence
            : driver is { } d
                ? $"{sentence} - its pull request is written and waits for the driver, last heard from {Minutes((int)(now - d.LastSeenAt).TotalSeconds)} ago, to open it"
                : "its pull request is written and waits, and no live runner is eligible to drive this project's merges";

    /// <summary>
    /// What a review row marked to be brought current says: the project's driver does it, so the
    /// sentence names the driver, or says no live runner is eligible to be one. No session is sent.
    /// </summary>
    internal static string BringingCurrent(
        string sentence, (string Name, DateTimeOffset LastSeenAt)? driver, DateTimeOffset now) =>
        driver is { } d
            ? $"{sentence} - for the driver, last heard from {Minutes((int)(now - d.LastSeenAt).TotalSeconds)} ago, to do"
            : $"{sentence} - no live runner is eligible to drive this project's merges";

    /// <summary>
    /// What an actionable merges row says about who acts on it. The elected driver stays the answer
    /// to who should drive; the runner that last acted on the train (the act HA-2948 stores) is named
    /// beside it, and only when it is not that driver, by name. A project nobody has acted on, or one
    /// whose last act was the driver's own, reads exactly as it did before.
    /// </summary>
    private static string MergesDriverSentence(
        string sentence, (string Name, DateTimeOffset LastSeenAt)? driver, EfHatchProject project, DateTimeOffset now)
    {
        var actor = project.TrainActBy;
        var differs = actor is not null && project.TrainActAt is not null
            && !string.Equals(actor, driver?.Name, StringComparison.Ordinal);
        var acted = differs ? Ago(now - project.TrainActAt!.Value) : null;

        if (driver is { } d)
        {
            var heard = $"{Minutes((int)(now - d.LastSeenAt).TotalSeconds)} ago";
            return differs
                ? $"{sentence} - elected driver {d.Name}, last heard from {heard}, but {actor} last acted on this train {acted}"
                : $"{sentence} - for the driver, last heard from {heard}";
        }

        return differs
            ? $"no live runner is eligible to drive this project's merges; {actor} last acted on this train {acted}"
            : "no live runner is eligible to drive this project's merges";
    }

    private static string Minutes(int seconds)
    {
        var minutes = seconds / 60;
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    /// <summary>How long ago, for a sentence: minutes under an hour, hours under a day, days after; "less than a minute ago" under one.</summary>
    internal static string Ago(TimeSpan elapsed)
    {
        static string Count(long n, string unit) => n == 1 ? $"1 {unit} ago" : $"{n} {unit}s ago";

        if (elapsed.TotalMinutes < 1) return "less than a minute ago";
        if (elapsed.TotalHours < 1) return Count((long)elapsed.TotalMinutes, "minute");
        if (elapsed.TotalDays < 1) return Count((long)elapsed.TotalHours, "hour");
        return Count((long)elapsed.TotalDays, "day");
    }

    // ---- The train ----

    /// <summary>
    /// One project's merges column, in order: where a row sits, whether it is
    /// the one the train is acting on next, and if not, the key of the one
    /// that is.
    /// </summary>
    public sealed record TrainSlot(int Position, bool IsHead, string? HeadKey);

    /// <summary>
    /// One project's merges column, judged and ordered: <see cref="ScanAsync"/>'s
    /// own walk calls this for the sentence <see cref="Blocked"/> still asks
    /// <see cref="MergeWork.Judge"/> for on its own, and <see cref="TrainHeadsAsync"/>
    /// calls it for nothing else - an extraction, not a second opinion about
    /// either the judgement or the order: both callers read the same
    /// <paramref name="verdicts"/> and <paramref name="builds"/>, fetched once
    /// by whichever of them is doing the fetching.
    /// </summary>
    private async Task<(Dictionary<long, MergeWork.Judgement> Judged, IReadOnlyDictionary<long, TrainSlot> Slots)> ReadTrainAsync(
        IReadOnlyList<MergesRow> merging,
        IReadOnlyDictionary<long, (int Level, string? FromKey)> effective,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchMergeCheck>> verdicts,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchBuildCheck>> builds,
        TrunkOutageMap fixOutages,
        IReadOnlySet<long> fixes, DateTimeOffset now, CancellationToken ct)
    {
        var judged = merging.ToDictionary(i => i.Id, i => MergeWork.Judge(
            i.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
            verdicts.TryGetValue(i.Id, out var v) ? v : [],
            builds.TryGetValue(i.Id, out var b) ? b : [],
            i.PullRequestClosedAt, i.Project!.ChecksRequired, i.PullRequestMergeState, i.PullRequestHeadSha, now,
            pullRequestHeadSince: i.PullRequestHeadSince, recordedBranch: i.RecordedBranch, updateBeforeMerge: i.Project!.UpdateBeforeMerge,
            outages: fixOutages, issueKey: IssueKey.Format(i.Project!.Key, i.Number)));
        var brought = merging.Where(i => i.BroughtCurrentAt is not null).Select(i => i.Id).ToList();
        var statusChanges = await BroughtCurrent.LatestStatusChangesAsync(db, brought, ct);

        return (judged, Train(merging, judged, effective, verdicts, statusChanges, fixes));
    }

    /// <summary>
    /// The order of a project's merges-column rows, and which one each
    /// project's train is acting on next - named once per pass rather than
    /// asked per row, so two rows in the same column never disagree about
    /// whose turn it is. One dictionary however many projects
    /// <paramref name="merging"/> spans, so a caller holding two projects'
    /// worth of rows calls this once, not once per project.
    /// </summary>
    /// <remarks>
    /// Ordered within each project the same way every tier in <see cref="ScanAsync"/>
    /// already is: <paramref name="effective"/>'s own level, descending, then
    /// the issue a failing trunk names as its fix (<paramref name="fixes"/>, ahead of
    /// the rest of its own level and nowhere else), then <c>Rank</c>, then <c>Id</c>. The head is the first row in that order
    /// whose <see cref="MergeWork.Judgement.Kind"/> is not
    /// <see cref="WorkKinds.Hold"/> or <see cref="WorkKinds.Pushback"/>; every
    /// other slot in its project carries that head's key, and a project with
    /// no eligible row gets every slot <c>IsHead: false</c> and every
    /// <c>HeadKey</c> null - the honest answer for a merges column that is
    /// all holds.
    ///
    /// The exception is a row carrying a <see cref="EfHatchIssue.BroughtCurrentAt"/>
    /// mark that still counts (see <see cref="HoldsMark"/>): the latest such
    /// row is the head wherever it sits, so a build the train just started
    /// is not thrown away when an earlier row becomes eligible again.
    ///
    /// <paramref name="judged"/> is the same judgement <see cref="Blocked"/>
    /// asks <see cref="MergeWork.Judge"/> for again below, on the same
    /// verdicts and builds - not a second opinion about the order, which is
    /// precisely the thing the comment on <see cref="ScanAsync"/>'s own six
    /// passes warns against. The duplication is deliberate: threading the
    /// judgement through instead would make this method's answer depend on
    /// which row <see cref="Blocked"/> happened to be judging at the time.
    /// </remarks>
    public static IReadOnlyDictionary<long, TrainSlot> Train(
        IReadOnlyList<MergesRow> merging,
        IReadOnlyDictionary<long, MergeWork.Judgement> judged,
        IReadOnlyDictionary<long, (int Level, string? FromKey)> effective,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchMergeCheck>> verdicts,
        IReadOnlyDictionary<long, DateTimeOffset> statusChanges,
        IReadOnlySet<long> fixes)
    {
        var slots = new Dictionary<long, TrainSlot>();

        foreach (var project in merging.GroupBy(i => i.ProjectId))
        {
            var ordered = project
                .OrderByDescending(i => effective[i.Id].Level)
                .ThenBy(i => fixes.Contains(i.Id) ? 0 : 1)
                .ThenBy(i => i.Rank)
                .ThenBy(i => i.Id)
                .ToList();

            // A row the train has brought current keeps the head over an
            // earlier row, so the build that bringing it started is not thrown
            // away when that earlier row becomes eligible again.
            var head = ordered
                .Where(i => HoldsMark(i, judged[i.Id], verdicts, statusChanges))
                .OrderByDescending(i => i.BroughtCurrentAt)
                .FirstOrDefault()
                ?? ordered.FirstOrDefault(i => judged[i.Id].Kind is not (WorkKinds.Hold or WorkKinds.Pushback));
            var headKey = head is null ? null : IssueKey.Format(head.Project!.Key, head.Number);

            for (var position = 0; position < ordered.Count; position++)
            {
                var isHead = head is not null && ordered[position].Id == head.Id;
                slots[ordered[position].Id] = new TrainSlot(position + 1, isHead, isHead ? null : headKey);
            }
        }

        return slots;
    }

    /// <summary>
    /// Whether <paramref name="issue"/> carries a <see cref="EfHatchIssue.BroughtCurrentAt"/>
    /// mark that still counts: its judgement is neither a hold nor a pushback,
    /// the mark names the trunk sha the issue's own clean merge check reads
    /// (the one <see cref="MergeWork.Judge"/> reads), and the mark is later than
    /// the issue's last change of column - an earlier visit's mark is not this one's.
    /// </summary>
    private static bool HoldsMark(
        MergesRow issue,
        MergeWork.Judgement judgement,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchMergeCheck>> verdicts,
        IReadOnlyDictionary<long, DateTimeOffset> statusChanges)
    {
        if (issue.BroughtCurrentAt is not { } at || issue.BroughtCurrentTrunkSha is not { } markSha) return false;
        if (judgement.Kind is WorkKinds.Hold or WorkKinds.Pushback) return false;
        if (statusChanges.TryGetValue(issue.Id, out var entered) && at <= entered) return false;

        var clean = ReviewWork.Counted(
                issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                verdicts.TryGetValue(issue.Id, out var v) ? v : [])
            .Where(m => m.Verdict == MergeVerdicts.Clean)
            .FirstOrDefault();

        return clean is not null && string.Equals(clean.TrunkSha, markSha, StringComparison.Ordinal);
    }

    /// <summary>
    /// One project's head of its merge train, for <see cref="RunnersController"/>'s
    /// own stall watch - see <see cref="TrainWatch.Observe"/>. Not a fact
    /// <see cref="ScanAsync"/>'s own walk hands out, because a plain scan folds
    /// a project with no eligible row off its own walk entirely; this reads
    /// every project's merges column on its own instead, judges it exactly as
    /// <see cref="ScanAsync"/> does, and says only which row is the head.
    /// </summary>
    /// <param name="Sentence">
    /// The sentence <see cref="TrainReadyCheck"/> stores on the finding it
    /// opens for this head, filled only when <paramref name="Kind"/> is
    /// <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/> - empty
    /// for every other kind, which that check never watches. Read here rather
    /// than composed again by the check, so the two can never disagree about
    /// what a person is told.
    /// </param>
    /// <param name="Behind">How many other rows share this head's project's merges column.</param>
    public sealed record TrainHead(
        int ProjectId, long IssueId, string Key, string Kind, DateTimeOffset? BroughtCurrentAt,
        string Sentence = "", int Behind = 0);

    /// <summary>
    /// One row of a project's merges column as the train walk read it: the issue,
    /// where it sits, the judge's answer, and the two facts that put it where it is.
    /// </summary>
    /// <param name="Level">The row's effective pre-approval level, which orders it.</param>
    /// <param name="FromKey">The ancestor that level came from, or null where it is the row's own.</param>
    /// <param name="FixesTrunk">Whether a failing trunk names this row as its fix.</param>
    /// <param name="PreApproved">Whether the row's effective pre-approval is <see cref="PreApprovalLevels.PreApproved"/>.</param>
    public sealed record TrainRow(
        MergesRow Issue, TrainSlot Slot, MergeWork.Judgement Judgement, int Level, string? FromKey, bool FixesTrunk, bool PreApproved);

    /// <summary>
    /// A task in the merges column that rides its story's pull request: it has no place in the train, and waits on the story.
    /// <paramref name="Level"/> and <paramref name="FromKey"/> are its effective priority, as a judged row's are.
    /// </summary>
    public sealed record TrainRide(long IssueId, string StoryKey, int Level = 0, string? FromKey = null);

    /// <summary>
    /// A row in the merges column that a person parked: it is not in the line. <paramref name="Sentence"/> is the pause's own.
    /// </summary>
    public sealed record TrainPark(MergesRow Issue, string Sentence, int Level, string? FromKey);

    /// <summary>One project's train: its rows in <see cref="Train"/>'s order, then the tasks riding a story, and apart from both the parked rows.</summary>
    public sealed record ProjectTrain(
        EfHatchProject Project, IReadOnlyList<TrainRow> Rows, IReadOnlyList<TrainRide> Rides, IReadOnlyList<TrainPark>? Parked = null);

    /// <summary>
    /// What one walk of the merges column read, for every project that has anything
    /// in it - <see cref="TrainHeadsAsync"/> takes its heads from it, and
    /// <see cref="ReadTrainsAsync"/> answers it whole.
    /// </summary>
    /// <param name="Verdicts">The merge checks read for the rows, by issue id.</param>
    /// <param name="Builds">The build checks read for the rows, by issue id.</param>
    /// <param name="Outages">The trunks' open fixes, as the judge read them.</param>
    public sealed record TrainWalk(
        IReadOnlyList<ProjectTrain> Trains,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchMergeCheck>> Verdicts,
        IReadOnlyDictionary<long, IReadOnlyList<EfHatchBuildCheck>> Builds,
        TrunkOutageMap Outages)
    {
        public static readonly TrainWalk Empty = new([], new Dictionary<long, IReadOnlyList<EfHatchMergeCheck>>(),
            new Dictionary<long, IReadOnlyList<EfHatchBuildCheck>>(), TrunkOutageMap.Empty);
    }

    /// <summary>
    /// Every project whose merges column has a head, judged and ordered the
    /// same way <see cref="ScanAsync"/> judges its own walk - read-only, and
    /// asked on every heartbeat, so it pays for nothing a scan already would
    /// not.
    /// </summary>
    public async Task<IReadOnlyList<TrainHead>> TrainHeadsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var walk = await TrainWalkAsync(now, ct);

        return walk.Trains
            .SelectMany(t => t.Rows.Where(r => r.Slot.IsHead).Select(r =>
            {
                var issue = r.Issue;
                var kind = r.Judgement.Kind;
                var key = IssueKey.Format(issue.Project!.Key, issue.Number);
                var sentence = kind is WorkKinds.Merge or WorkKinds.Update
                    ? $"{issue.Project!.Key}'s merge train is standing: {key} is ready to merge and has not"
                    : "";

                return new TrainHead(issue.ProjectId, issue.Id, key, kind, issue.BroughtCurrentAt, sentence, t.Rows.Count - 1);
            }))
            .ToList();
    }

    /// <summary>
    /// Every project the caller sees and its train: <see cref="TrainHeadsAsync"/>'s own
    /// walk, plus the projects with nothing in their merges column, each with no
    /// rows and no rides. Only this read lists the projects, so the heartbeat that
    /// asks for the heads pays nothing more. The trunks' open fixes are read here too
    /// where the walk judged no row and so read none.
    /// </summary>
    public async Task<TrainWalk> ReadTrainsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var walk = await TrainWalkAsync(now, ct);

        var seen = walk.Trains.Select(t => t.Project.Id).ToHashSet();
        var idle = (await db.Projects.AsNoTracking()
                .Include(p => p.Repositories)
                .Where(p => p.Kind == ProjectKinds.Board)
                .OrderBy(p => p.Id).ToListAsync(ct))
            .Where(p => !seen.Contains(p.Id))
            .Select(p => new ProjectTrain(p, [], []));

        // A walk with no judged row reads no outage, since nothing is judged against it; a trunk that is failing
        // with an open fix is still the trunk's fact, and an idle project's trunk shows it.
        var outages = walk.Trains.All(t => t.Rows.Count == 0) ? await TrunkOutages.OpenFixesAsync(db, actors, ct) : walk.Outages;

        return walk with { Trains = walk.Trains.Concat(idle).OrderBy(t => t.Project.Id).ToList(), Outages = outages };
    }

    /// <summary>
    /// The one walk of every project's merges column: the rows judged and ordered the
    /// way <see cref="ScanAsync"/> does, with the tasks riding a story kept apart. A board
    /// with no merges column, or nothing in it, answers <see cref="TrainWalk.Empty"/>.
    /// </summary>
    private async Task<TrainWalk> TrainWalkAsync(DateTimeOffset now, CancellationToken ct)
    {
        var statuses = await OrderedStatusesAsync(ct);
        if (Columns.Merges(statuses) is not { } merges) return TrainWalk.Empty;

        var inTrain = await MergesRow.ReadAsync(db.Issues.BoardsOnly().AsNoTracking()
            .Where(i => i.StatusId == merges.Id)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id), ct);
        if (inTrain.Count == 0) return TrainWalk.Empty;

        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        // The same fold ScanAsync's own FamilyGate wraps as IsWaiting, read
        // directly rather than through it: a merges column is a handful of
        // rows, and FamilyGate.ForAsync reads the whole board to answer the
        // same question this already has the tree for. WaitingIds also holds
        // tasks in other columns at or past review; only this column's are its.
        var waiting = tree.WaitingIds(statuses);
        // A row marked to be split is passed over as a parked one is, and says what it waits on.
        bool Passed(MergesRow i) => tree.IsPaused(i.Id) || i.SplitAskedAt is not null;

        var merging = inTrain.Where(i => !waiting.ContainsKey(i.Id) && !Passed(i)).ToList();
        var splitQuestions = await SplitRequests.TextsAsync(
            db, inTrain.Where(i => i.SplitAskedQuestionId is not null).Select(i => i.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);
        var parkedByProject = inTrain
            .Where(i => !waiting.ContainsKey(i.Id) && Passed(i))
            .GroupBy(i => i.ProjectId)
            .ToDictionary(g => g.Key, g => g.Select(i =>
            {
                var effective = tree.Effective(i.Id);
                var sentence = i.SplitAskedAt is null
                    ? PausedFold(i.Project!.Key, tree.ProjectLevel(i.Id), effective)!.Sentence!
                    : SplitRequests.Waiting(i.SplitAskedQuestionId is { } asked ? splitQuestions.GetValueOrDefault(asked) : null);
                return new TrainPark(i, sentence, effective.Level, effective.FromKey);
            }).ToList());

        var verdicts = new Dictionary<long, IReadOnlyList<EfHatchMergeCheck>>();
        var builds = new Dictionary<long, IReadOnlyList<EfHatchBuildCheck>>();
        var fixOutages = TrunkOutageMap.Empty;
        var rowsByProject = new Dictionary<int, List<TrainRow>>();

        // Nothing to judge when every row rides a story or is parked: no check, outage or order is read.
        if (merging.Count > 0)
        {
            var effective = merging.ToDictionary(i => i.Id, i => tree.Effective(i.Id));

            var ids = merging.Select(i => i.Id).ToList();
            foreach (var (id, read) in await MergeChecksAsync(ids, ct)) verdicts[id] = read;
            foreach (var (id, read) in await BuildChecksAsync(ids, ct)) builds[id] = read;

            fixOutages = await TrunkOutages.OpenFixesAsync(db, actors, ct);
            var fixes = fixOutages.FixIssueIds;
            var (judged, slots) = await ReadTrainAsync(merging, effective, verdicts, builds, fixOutages, fixes, now, ct);

            foreach (var issue in merging)
            {
                var (level, fromKey) = effective[issue.Id];
                if (!rowsByProject.TryGetValue(issue.ProjectId, out var rows)) rowsByProject[issue.ProjectId] = rows = [];

                rows.Add(new TrainRow(
                    issue, slots[issue.Id], judged[issue.Id], level, fromKey, fixes.Contains(issue.Id),
                    tree.EffectivePreApproval(issue.Id).Level == PreApprovalLevels.PreApproved));
            }
        }

        var ridesByProject = inTrain
            .Where(i => waiting.ContainsKey(i.Id))
            .OrderBy(i => i.Id)
            .GroupBy(i => i.ProjectId)
            .ToDictionary(g => g.Key, g => g.Select(i =>
            {
                var (level, fromKey) = tree.Effective(i.Id);
                return new TrainRide(i.Id, waiting[i.Id], level, fromKey);
            }).ToList());

        // Projects in the order their first judged row appears, as the heads have always come;
        // a project with only riders or parked rows follows them.
        var trains = inTrain
            .OrderBy(i => waiting.ContainsKey(i.Id) || Passed(i) ? 1 : 0)
            .GroupBy(i => i.ProjectId)
            .Select(g => new ProjectTrain(
                g.First().Project!,
                rowsByProject.TryGetValue(g.Key, out var rows) ? rows.OrderBy(r => r.Slot.Position).ToList() : [],
                ridesByProject.TryGetValue(g.Key, out var rides) ? rides : [],
                parkedByProject.TryGetValue(g.Key, out var parked) ? parked : []))
            .ToList();

        return new TrainWalk(trains, verdicts, builds, fixOutages);
    }

    // ---- The loop's own policy ----
    //
    // One rule that is not a fact about an issue but a decision about what an
    // unattended run may start: the ready date. It is asked in Blocked like
    // every other fold - a scan that could not name it would be a scan with
    // holes in it - but only when a LoopScope is present, which is to say only
    // when the pass is asking. A person who names a ticket is giving an
    // instruction; housekeeping does not overrule it.

    // ---- Dependencies ----

    /// <summary>
    /// Why an unattended run - or anybody - should not start writing this yet:
    /// the issues it waits on that are not done.
    /// </summary>
    private static string WaitingOn(IReadOnlyList<UnmetEdge> edges)
    {
        var keys = edges.Select(e => e.BlockerKey).ToList();
        var list = keys.Count == 1
            ? keys[0]
            : $"{string.Join(", ", keys.Take(keys.Count - 1))} and {keys[^1]}";

        var subject = edges[0].HolderKey is { } holder ? $"{holder} above this" : "this";

        return keys.Count == 1
            ? $"{list} is not done, and {subject} cannot be implemented until it is"
            : $"{list} are not done, and {subject} cannot be implemented until they are";
    }

    /// <summary>
    /// Why an unattended run - or anybody - should not start writing this yet:
    /// the project it is under is bound to a checkout this runner does not
    /// have. Every session spawns in the primary repository's checkout - the
    /// first by sort order - so it is the primary that has to match, and a
    /// runner holding only a later one is refused with its own sentence. Null
    /// when the caller declared nothing at all (see
    /// <see cref="RepositoryDeclaration"/>), when the project binds nothing
    /// and the caller has a standing checkout, when the project's primary
    /// repository matches a remote the caller declared, or when the caller
    /// says it will clone what it lacks.
    /// </summary>
    private static string? RepositoryFold(EfHatchIssue issue, RepositoryDeclaration repos)
    {
        if (!repos.IsDeclared) return null;

        var bound = issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList();

        if (bound.Count == 0)
            return repos.Standing
                ? null
                : $"{IssueKey.Format(issue.Project.Key, issue.Number)} is bound to no repository - bind one on the Projects page, or run the loop inside a checkout";

        if (repos.Match(bound[0].Canonical) is not null) return null;
        if (repos.Clones) return null;

        if (bound.Skip(1).Any(r => repos.Match(r.Canonical) is not null))
            return $"its primary repository is {bound[0].Remote}, and this runner has no checkout of it";

        return $"bound to {Listed(bound.Select(r => r.Remote).ToList())}, and this runner has no checkout of it";
    }

    /// <summary><c>a</c>, <c>a and b</c>, <c>a, b and c</c>.</summary>
    private static string Listed(IReadOnlyList<string> items) =>
        items.Count == 1
            ? items[0]
            : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>
    /// Whether a session spawned for this move runs the issue's code: every
    /// session spawned out of the implementation column, or the review
    /// self-move only while it is conflict or build work. Not the move into
    /// implementation or a hop - nothing is spawned for either, and
    /// <paramref name="hop"/> already says so.
    /// </summary>
    private static bool CodeGated(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to, bool hop, EfHatchStatus? implementation,
        IReadOnlyList<EfHatchMergeCheck> verdicts, IReadOnlyList<EfHatchBuildCheck> builds, IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null) =>
        !hop && (from.Id == implementation?.Id
                 || (to.Id == from.Id && ReviewWork.Judge(issue, verdicts, builds, trunks: trunks).Fold is null));

    /// <summary>
    /// The tags a move out of <paramref name="from"/> asks of a runner: the issue's
    /// effective tags, and the column's own after them. The one place the union is
    /// made, so <see cref="TagFold"/> and the WIP load's runner test never differ.
    /// </summary>
    internal static List<string> RequiredTags(IReadOnlyList<string> effective, EfHatchStatus from)
    {
        var columnTags = RunnerTagColumn.Read(from.RunnerTags);
        return columnTags.Count == 0
            ? effective.ToList()
            : effective.Concat(columnTags).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Whether a runner that declared <paramref name="t"/> lacks a tag in
    /// <paramref name="required"/>. A declaration that is not judged is never
    /// counted as lacking what it did not declare.
    /// </summary>
    internal static bool LacksTags(IReadOnlyList<string> required, TagDeclaration t) =>
        t.Judged && required.Count > 0 && !required.All(t.Has.Contains);

    /// <summary>
    /// Why this caller's runner is not the one for the issue: the union of the
    /// project's, its ancestors', its own and <paramref name="from"/>'s own tags
    /// requires tags the caller did not declare. Asked of every move a runner
    /// is handed, in every column and on every hop - a tag says which runner
    /// may work the ticket, not only which may write its code. Null when the
    /// scan is <see cref="TagDeclaration.Unjudged"/>, when the union is empty, or
    /// when every tag in it is declared. Names the column by name only when the
    /// column's own tags are part of why it folded, so a column with none of
    /// its own reads exactly as it did before this fold existed.
    /// </summary>
    internal static string? TagFold(EfHatchIssue issue, EfHatchStatus from, TagDeclaration tags, DependencyGate gate)
    {
        if (!tags.Judged) return null;

        var columnTags = RunnerTagColumn.Read(from.RunnerTags);
        var required = RequiredTags(gate.EffectiveRunnerTags(issue.Id).All, from);
        if (!LacksTags(required, tags)) return null;

        var has = tags.Has.Count == 0 ? "none" : Listed(tags.Has);
        var key = IssueKey.Format(issue.Project!.Key, issue.Number);
        return columnTags.Count > 0
            ? $"{key} in {from.Name} is worked only by a runner advertising {Listed(required)} - this runner advertises {has}"
            : $"{key} is worked only by a runner advertising {Listed(required)} - this runner advertises {has}";
    }

    /// <summary>
    /// Why this caller's runner is not the one for the issue: the issue's own
    /// omissions or an ancestor's name it. The sentence says who omitted it and
    /// where - "recused itself" when the omission was the runner's own, and
    /// " on {key}" when it was inherited. Null for a caller that named no runner.
    /// </summary>
    private static string? OmissionFold(EfHatchIssue issue, DependencyGate gate, string? runner, DateTimeOffset now)
    {
        if (runner is null) return null;
        var omission = gate.EffectiveOmittedRunners(issue.Id)
            .FirstOrDefault(o => string.Equals(o.Runner, runner, StringComparison.Ordinal));
        if (omission is null) return null;

        var key = IssueKey.Format(issue.Project!.Key, issue.Number);
        var ago = Minutes((int)(now - omission.At).TotalSeconds);
        var prefix = string.Equals(omission.By, runner, StringComparison.Ordinal)
            ? "it recused itself" : $"{omission.By} omitted it";
        var fromPart = omission.FromKey is null ? "" : $" on {omission.FromKey}";
        var reasonPart = string.IsNullOrEmpty(omission.Reason) ? "" : $" ({omission.Reason})";
        return $"{key} is not worked by {runner} - {prefix}{fromPart} {ago} ago{reasonPart}";
    }

    /// <summary>
    /// Whether an open question holds every move of the issue, whatever the column:
    /// it is at <see cref="QuestionLevels.HoldName"/>, or the issue is flagged
    /// dangerous, which holds at any level. <see cref="QuestionFold"/>'s own two
    /// whole-issue tests, so the WIP load's reading of a question never differs.
    /// </summary>
    internal static bool QuestionParks((string Level, int Count, string? FromKey)? q, bool dangerous) =>
        q is not null && (dangerous || q.Value.Level == QuestionLevels.HoldName);

    /// <summary>
    /// Why an open question holds this move, or null where it does not. Read
    /// from the issue or its nearest strictest ancestor: at
    /// <see cref="QuestionLevels.HoldName"/> every move is held; at
    /// <see cref="QuestionLevels.BuildName"/> the work is dispatched and built,
    /// and only what would merge or close it is held. A dangerous issue is
    /// held at any level, before the level is read. <see cref="QuestionLevels.MergeName"/>
    /// holds nothing here.
    /// </summary>
    internal static string? QuestionFold(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to, DependencyGate gate,
        List<EfHatchStatus> statuses, EfHatchStatus? implementation)
    {
        if (gate.EffectiveQuestion(issue.Id) is not { } question)
            return null;

        var plural = question.Count == 1 ? "" : "s";
        var key = question.FromKey ?? IssueKey.Format(issue.Project!.Key, issue.Number);

        if (gate.EffectiveDangerous(issue.Id).Reason is { } reason)
            return $"{question.Count} unanswered question{plural} on {key}, and it is flagged dangerous ({reason}) - a person answers before any of it moves";

        if (QuestionParks(question, false))
            return question.FromKey is null
                ? $"{question.Count} unanswered question{plural} - it is waiting on a person, not on an agent"
                : $"{question.Count} unanswered question{plural} on {question.FromKey} - it is waiting on a person, not on an agent";

        if (question.Level == QuestionLevels.BuildName && HoldsAtBuild(issue, from, to, statuses, implementation))
            return $"{question.Count} unanswered question{plural} at build on {key} - it is built, and a person answers before it merges";

        return null;
    }

    /// <summary>
    /// A move a question at build holds: out of review into the merges column or
    /// a terminal one (the approve hop, the close hop, a passing check's
    /// advance), or, where work lands on the trunk, into the implementation
    /// column, since building is landing there. A self-move in review is built
    /// work - a conflict or a red build to fix - and goes ahead.
    /// </summary>
    private static bool HoldsAtBuild(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to, List<EfHatchStatus> statuses, EfHatchStatus? implementation)
    {
        if (Columns.AwaitingReview(statuses)?.Id == from.Id && to.Id != from.Id && (to.MergesPullRequest || to.IsTerminal))
            return true;

        return issue.Project!.Landing == Landings.Trunk && to.Id == implementation?.Id;
    }

    /// <summary>
    /// Why this caller's runner will not run the issue's code: the runner
    /// refuses dangerous work, and the issue or an ancestor is flagged
    /// dangerous. Null for a runner that does not refuse it, which includes
    /// <see cref="TagDeclaration.Unjudged"/>, and for an issue with no flag
    /// live on it.
    /// </summary>
    private static string? DangerFold(EfHatchIssue issue, TagDeclaration tags, DependencyGate gate) =>
        tags.RefusesDangerous && gate.EffectiveDangerous(issue.Id).Reason is { } reason
            ? $"{IssueKey.Format(issue.Project!.Key, issue.Number)} is flagged dangerous ({reason}) - this runner refuses dangerous work"
            : null;

    /// <summary>
    /// Whether a runner that declared <paramref name="has"/> cannot meet
    /// <paramref name="r"/>: its project's file is invalid, or a need is
    /// unmet by every version the runner lists. <see cref="DependencyFold"/>'s own
    /// test, so the WIP load's runner test and the fold never differ. A runner
    /// that is not judged never lacks anything.
    /// </summary>
    internal static bool LacksNeeds(HasDeclaration has, DependencyRequirement r) =>
        has.Judged
        && (r.Invalid is not null
            || r.Needs.Any(n => !has.VersionsOf(n.Id).Any(v => DependencyVersion.Satisfies(n.Version, v))));

    /// <summary>A declared need as a sentence: a version is a minimum, so it reads <c>or newer</c>.</summary>
    private static string NeedPhrase(DependencyNeed need) =>
        need.Version is null ? need.Id : $"{need.Id} {need.Version} or newer";

    /// <summary>
    /// Why this caller's runner cannot run the issue's code: a bound
    /// repository declares a development dependency the runner's
    /// <c>?has=</c> does not satisfy, or one of the declaring files is invalid.
    /// Null for a scan that is <see cref="HasDeclaration.Unjudged"/>, and when
    /// every need is met. A need is met when any version the runner lists for
    /// its id is at least the declared one; a declared version is a minimum,
    /// and a bare need is met by the id at any version.
    /// </summary>
    internal static string? DependencyFold(EfHatchIssue issue, HasDeclaration has, DependencyRequirement requirement)
    {
        if (!LacksNeeds(has, requirement)) return null;
        if (requirement.Invalid is { } invalid) return invalid;

        var needed = new List<string>();
        var offered = new List<string>();
        var declaredBy = new List<string>();
        foreach (var need in requirement.Needs
                     .OrderBy(n => n.Id, StringComparer.Ordinal)
                     .ThenBy(n => n.Version, StringComparer.Ordinal))
        {
            var versions = has.VersionsOf(need.Id);
            if (versions.Any(v => DependencyVersion.Satisfies(need.Version, v))) continue;

            needed.Add(NeedPhrase(need));
            offered.Add(versions.Count == 0
                ? $"no {need.Id}"
                : Listed(versions.Select(v => v is null ? need.Id : $"{need.Id} {v}").ToList()));
            if (!declaredBy.Contains(need.Canonical)) declaredBy.Add(need.Canonical);
        }

        return needed.Count == 0
            ? null
            : $"{IssueKey.Format(issue.Project!.Key, issue.Number)} needs {Listed(needed)} " +
              $"({Listed(declaredBy)}'s {DependencyDeclaration.Path}) - this runner has {Listed(offered)}";
    }

    /// <summary>
    /// What a move runs on: the model, whether it is the row's local one, the
    /// effort, where each came from (<see cref="ModelSources"/>), and which pick
    /// lowered one, set only where a source is <see cref="ModelSources.Pick"/>.
    /// </summary>
    internal readonly record struct Resolution(
        string? Model, bool Local, string? Effort, string ModelFrom, string EffortFrom, string? PickSide, string? PickBy);

    /// <summary>
    /// The model and effort a move runs on. Each takes the first of these that
    /// speaks: the issue's own override; the project's trunk-bug choice where
    /// <paramref name="fixesTrunk"/>; for the model, the row's local model where
    /// the move runs locally; the issue's pick for this side of the board, where
    /// strictly lower than the row; and the row as written.
    /// </summary>
    /// <remarks>
    /// <para>A move runs locally where the ticket's live level is
    /// <see cref="LocalModelLevels.Require"/> and the row names a local model, or
    /// is <see cref="LocalModelLevels.Prefer"/> and <paramref name="asker"/> is a
    /// runner that can run it - see <see cref="RunsLocally"/>. A local run costs
    /// the account nothing, so it ignores both picks.</para>
    /// <para>A pick only lowers. A row pinned to another agent's id, or naming no
    /// tier, runs as written. With no playbook, only the override answers.</para>
    /// </remarks>
    internal static Resolution Resolve(
        EfHatchIssue issue, EfHatchPlaybook? playbook, EfHatchStatus from, List<EfHatchStatus> statuses,
        int localModelLevel, ModelDeclaration? asker, bool fixesTrunk)
    {
        var overrideModel = string.IsNullOrWhiteSpace(issue.ModelOverride) ? null : issue.ModelOverride;
        var overrideEffort = string.IsNullOrWhiteSpace(issue.EffortOverride) ? null : issue.EffortOverride;

        var model = playbook?.Model;
        var effort = playbook?.Effort;
        var modelFrom = ModelSources.Row;
        var effortFrom = ModelSources.Row;
        var local = false;
        string? pickSide = null;
        string? pickBy = null;

        if (playbook is not null && fixesTrunk)
        {
            (model, modelFrom) = (issue.Project!.AutoHealBugModel, ModelSources.Trunk);
            (effort, effortFrom) = (issue.Project!.AutoHealBugEffort, ModelSources.Trunk);
        }
        else if (playbook is not null && overrideModel is null && !string.IsNullOrWhiteSpace(playbook.LocalModel)
                 && (localModelLevel == LocalModelLevels.Require
                     || (localModelLevel == LocalModelLevels.Prefer && RunsLocally(asker, playbook.LocalModel))))
        {
            (model, modelFrom, local) = (playbook.LocalModel, ModelSources.Local, true);
        }
        else if (playbook is not null && RowTier(playbook.Model) is { } rowTier)
        {
            var side = Columns.LeftOfImplementation(statuses, from.Id) ? PickSides.Planning
                : Columns.AtOrPastImplementation(statuses, from.Id) ? PickSides.Coding
                : null;
            var (picked, pickedEffort, by) = side switch
            {
                PickSides.Planning => (issue.PlanningModel, issue.PlanningEffort, issue.PlanningPickBy),
                PickSides.Coding => (issue.CodingModel, issue.CodingEffort, issue.CodingPickBy),
                _ => (null, null, null),
            };

            if (overrideModel is null && ModelLadder.TierOf(picked) is { } tier && tier < rowTier)
                (model, modelFrom, pickSide, pickBy) = (picked, ModelSources.Pick, side, by);

            if (overrideEffort is null && ModelLadder.EffortRank(pickedEffort) is { } rank
                && ModelLadder.EffortRank(playbook.Effort) is { } rowRank && rank < rowRank)
                (effort, effortFrom, pickSide, pickBy) = (pickedEffort, ModelSources.Pick, side, by);
        }

        if (overrideModel is not null) (model, modelFrom) = (overrideModel, ModelSources.Override);
        if (overrideEffort is not null) (effort, effortFrom) = (overrideEffort, ModelSources.Override);

        return new Resolution(model, local, effort, modelFrom, effortFrom, pickSide, pickBy);
    }

    /// <summary>
    /// The tier a pick is compared with: that of an alias or a pinned Claude id.
    /// Null for another agent's id and for one naming no tier.
    /// </summary>
    private static int? RowTier(string? model) =>
        model is not null && (ModelFamilies.Aliases.Contains(model) || ModelFamilies.Default.AgentOf(model) == "claude")
            ? ModelLadder.TierOf(model)
            : null;

    /// <summary>Whether <paramref name="issue"/> is the named fix of a failing trunk in its own project's repositories.</summary>
    internal static bool FixesTrunk(EfHatchIssue issue, TrunkOutageMap? fixOutages) =>
        fixOutages?.IsFixing(issue.Id, issue.Project!.Repositories.Select(r => r.Canonical)) == true;

    /// <summary>
    /// Whether a move spends a lot of the session window: it runs on opus or
    /// fable, at xhigh or max effort, both as <see cref="Resolve"/> answers. A
    /// local model costs the account nothing, so it is never heavy.
    /// </summary>
    internal static bool IsHeavy(
        EfHatchIssue issue, EfHatchPlaybook playbook, EfHatchStatus from, List<EfHatchStatus> statuses,
        int localModelLevel, bool fixesTrunk, ModelDeclaration? asker = null)
    {
        var resolved = Resolve(issue, playbook, from, statuses, localModelLevel, asker, fixesTrunk);
        var model = resolved.Model;
        if (resolved.Local || string.IsNullOrWhiteSpace(model)) return false;

        var heavyModel = model is "opus" or "fable"
            || (ModelFamilies.Default.AgentOf(model) == "claude"
                && (model.Contains("opus", StringComparison.Ordinal) || model.Contains("fable", StringComparison.Ordinal)));

        return heavyModel && resolved.Effort is "xhigh" or "max";
    }

    /// <summary>
    /// Whether a runner declaring <paramref name="declared"/> serves the local
    /// <paramref name="model"/> itself: it is judged, its agent is the one the
    /// id belongs to, and its own list names the id.
    /// </summary>
    internal static bool RunsLocally(ModelDeclaration? declared, string model) =>
        declared is { Judged: true, Agent: { } agent }
        && ModelFamilies.Default.AgentOf(model) == agent
        && declared.Has.Contains(model);

    /// <summary>
    /// The local model a preferring ticket's move would rather run on, where
    /// the asker is a judged runner that cannot run it itself - the only case
    /// another runner being free to run it changes what the asker is told.
    /// Null for any other level, a row with no local model, an issue with its
    /// own model, one fixing a failing trunk, and an asker that runs the model
    /// or declared nothing.
    /// </summary>
    internal static string? PreferredElsewhere(
        EfHatchIssue issue, EfHatchPlaybook? playbook, int localModelLevel, ModelDeclaration models, bool fixesTrunk) =>
        localModelLevel == LocalModelLevels.Prefer && models.Judged && !fixesTrunk
        && string.IsNullOrWhiteSpace(issue.ModelOverride)
        && playbook?.LocalModel is { Length: > 0 } preferred
        && !RunsLocally(models, preferred)
            ? preferred
            : null;

    /// <summary>
    /// <see cref="PreferredElsewhere"/>, answered for a caller that has no scan
    /// of its own - a named dispatch: the runner free to take the preferred
    /// move and the model, or null where none is, or none is in question.
    /// </summary>
    public async Task<(string Runner, string Model)?> LeftForLocalAsync(
        ScanCaller caller, EfHatchIssue issue, EfHatchPlaybook? playbook, int localModelLevel, ModelDeclaration models, RunnerAsking asking,
        bool fixesTrunk, CancellationToken ct)
    {
        if (PreferredElsewhere(issue, playbook, localModelLevel, models, fixesTrunk) is not { } preferred) return null;

        var free = await new PeerScans(this, caller, asking, time.GetUtcNow(), 0).FreeLocalAsync(issue.Id, preferred, ct);
        return free is null ? null : (free, preferred);
    }

    /// <summary>
    /// The name of a runner marked preferred that is free to take
    /// <paramref name="issue"/>, for a caller that has no scan of its own - a
    /// named dispatch. Null where <paramref name="asking"/> is itself marked
    /// preferred, or where no such runner is free.
    /// </summary>
    public async Task<string?> LeftForPreferredAsync(ScanCaller caller, EfHatchIssue issue, RunnerAsking asking, CancellationToken ct)
    {
        if (await IsPreferredAsync(asking.Name, ct)) return null;

        return await new PeerScans(this, caller, asking, time.GetUtcNow(), 0).PreferredFreeAsync(issue.Id, ct);
    }

    /// <summary>
    /// True where a preferring ticket's move runs on the row's own side though
    /// the row names a local model: the level is
    /// <see cref="LocalModelLevels.Prefer"/>, the row names a local model, and
    /// <paramref name="resolved"/> took its model from the row or a pick.
    /// </summary>
    internal static bool FellBack(EfHatchPlaybook? playbook, int localModelLevel, Resolution resolved) =>
        localModelLevel == LocalModelLevels.Prefer
        && !string.IsNullOrWhiteSpace(playbook?.LocalModel)
        && resolved.ModelFrom is ModelSources.Row or ModelSources.Pick;

    /// <summary>
    /// Why this caller's runner cannot spawn the move: the model it runs on -
    /// see <see cref="Resolve"/> - is an alias the
    /// runner does not offer, or a pinned id of an agent other than the
    /// runner's. Null for a scan that is <see cref="ModelDeclaration.Unjudged"/>,
    /// and for a move that names no model. <paramref name="playbook"/> is the
    /// row the move matched, the review row on a review self-move.
    /// </summary>
    internal static string? ModelFold(
        EfHatchIssue issue, EfHatchStatus from, EfHatchPlaybook? playbook, ModelDeclaration models,
        List<EfHatchStatus> statuses, bool fixesTrunk,
        int localModelLevel = LocalModelLevels.None, (string Runner, string Model)? leftFor = null)
    {
        if (!models.Judged) return null;

        var resolved = Resolve(issue, playbook, from, statuses, localModelLevel, models, fixesTrunk);
        var (model, local) = (resolved.Model, resolved.Local);
        if (string.IsNullOrWhiteSpace(model)) return null;

        // A preferred local model that another runner is free to run: this
        // asker cannot run it itself, so the move is left for that runner
        // rather than spent on the row's ordinary model.
        if (localModelLevel == LocalModelLevels.Prefer && !local && leftFor is { } left
            && resolved.ModelFrom is not (ModelSources.Override or ModelSources.Trunk))
            return ModelFamilies.LeftForLocal(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, left.Runner, left.Model);

        // A required local model is not an alias: only a runner of its agent
        // can serve it, and any other - a cloud runner above all - is told
        // why, in the ticket's own words, rather than that the id is pinned.
        if (local && models.Agent is not null && ModelFamilies.Default.AgentOf(model) is { } localOwner && localOwner != models.Agent)
            return ModelFamilies.LocalRequired(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, model, models.Agent);

        if (ModelFamilies.Aliases.Contains(model))
            return models.Has.Count > 0 && !models.Has.Contains(model)
                ? ModelFamilies.NotOffered(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, model, models.Agent)
                : null;

        if (models.Agent is null || ModelFamilies.Default.AgentOf(model) is not { } owner) return null;
        if (owner != models.Agent) return ModelFamilies.Default.WrongAgent(model, models.Agent);

        return Offers(models, model, owner)
            ? null
            : ModelFamilies.NotOffered(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, model, models.Agent);
    }

    /// <summary>
    /// Whether a runner of <paramref name="owner"/>, the agent of the pinned id
    /// <paramref name="pinned"/>, may be handed it. False only when its list
    /// names pinned ids of that agent and this one is not among them: a list
    /// of aliases, or none, was never a list of ids, so it is judged by agent
    /// alone. A runner with no agent has none to match and offers it.
    /// </summary>
    internal static bool Offers(ModelDeclaration declared, string pinned, string owner) =>
        declared.Agent != owner
        || declared.Has.Contains(pinned)
        || !declared.Has.Any(m => ModelFamilies.Default.AgentOf(m) == owner);

    /// <summary>
    /// Why the asking runner will not take the move: the model it runs on - see
    /// <see cref="Resolve"/> - is one the runner
    /// refuses, see <see cref="RunnerModels.Refuses"/>. Null for a scan with no
    /// refusal, for a runner that refuses nothing, and for a move that names no
    /// model.
    /// </summary>
    internal static string? RefusalFold(
        EfHatchIssue issue, EfHatchStatus from, EfHatchPlaybook? playbook, RunnerRefusal? refusal,
        List<EfHatchStatus> statuses, bool fixesTrunk,
        int localModelLevel = LocalModelLevels.None, ModelDeclaration? models = null)
    {
        if (refusal is null || refusal.Models.Count == 0) return null;

        var model = Resolve(issue, playbook, from, statuses, localModelLevel, models, fixesTrunk).Model;
        return RunnerModels.Refuses(refusal.Models, model)
            ? ModelFamilies.Refused(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, model!, refusal.Runner)
            : null;
    }

    /// <summary>
    /// Why the asking runner will not take a move out of this column: its column
    /// rule - <c>only</c> the listed columns, or every column <c>except</c> them -
    /// leaves <paramref name="from"/> out. Null for a scan with no refusal, a rule
    /// of <c>all</c>, and a column the rule works. An id that names no column is
    /// dropped before the rule is judged, so it changes nothing; the columns are
    /// named in the order <paramref name="statuses"/> keeps, the board's.
    /// </summary>
    internal static string? ColumnFold(
        EfHatchIssue issue, EfHatchStatus from, RunnerRefusal? refusal, IReadOnlyList<EfHatchStatus> statuses)
    {
        if (refusal is null || refusal.StatusMode == RunnerStatusMode.All) return null;

        var listed = (refusal.StatusIds ?? []).ToHashSet();
        var named = statuses.Where(s => listed.Contains(s.Id)).ToList();
        var folded = refusal.StatusMode switch
        {
            RunnerStatusMode.Only => named.All(s => s.Id != from.Id),
            RunnerStatusMode.Except => named.Any(s => s.Id == from.Id),
            _ => false,
        };
        if (!folded) return null;

        var names = string.Join(", ", named.Select(s => s.Name));
        var works = refusal.StatusMode == RunnerStatusMode.Only
            ? (named.Count == 0 ? "it works no column" : $"it works only {names}")
            : $"it works every column except {names}";
        return $"{IssueKey.Format(issue.Project!.Key, issue.Number)} in {from.Name} is not worked by {refusal.Runner} - {works}";
    }

    /// <summary>
    /// Why the asking runner will not take a move on a project that allows only
    /// signed commits: it does not sign, signing fails on it, or it has not said.
    /// Null for a caller that is not judged, for a project that allows unsigned
    /// commits, and for a runner whose signing <c>works</c>. A word that is not
    /// one of <see cref="RunnerSigning.Words"/> reads as no answer.
    /// </summary>
    internal static string? SigningFold(EfHatchIssue issue, SigningDeclaration? signing)
    {
        if (signing is null || !signing.Judged || issue.Project!.AllowsUnsignedCommits) return null;
        if (signing.State == RunnerSigning.Works) return null;

        var key = IssueKey.Format(issue.Project.Key, issue.Number);
        var runner = string.IsNullOrWhiteSpace(signing.Runner) ? "this runner" : signing.Runner;
        var head = $"{key} allows only signed commits - ";
        return signing.State switch
        {
            RunnerSigning.Off => $"{head}{runner} does not sign its commits",
            RunnerSigning.Fails => $"{head}signing fails on {runner}" +
                (string.IsNullOrWhiteSpace(signing.Why) ? "" : $" ({signing.Why})"),
            _ => $"{head}{runner} has not said whether it signs",
        };
    }

    /// <summary>What a move needs the forge for, as <see cref="ForgeNeed"/> judges it.</summary>
    internal enum ForgeNeeds
    {
        /// <summary>Nothing the forge has to answer.</summary>
        None,

        /// <summary>The step ends in a pull request the runner has to open.</summary>
        PullRequest,

        /// <summary>The review self-move is build work, read from the failing check's log through <c>gh</c>.</summary>
        Build,
    }

    /// <summary>
    /// Whether a move needs the forge, and for what. A step out of the
    /// implementation column into another one, in a project that lands by pull
    /// request, for a ticket that opens its own pull request; or the review
    /// self-move while it is build work. Never a hop, never a project that lands
    /// on its trunk, never a ticket that rides its story's one pull request, and
    /// never a story whose children are still the work.
    /// </summary>
    internal static ForgeNeeds ForgeNeed(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to, bool hop, bool reviewBuild,
        EfHatchStatus? implementation, DependencyGate gate, FamilyGate family)
    {
        if (hop || to is null) return ForgeNeeds.None;
        if (issue.Project!.Landing == Landings.Trunk) return ForgeNeeds.None;

        if (to.Id == from.Id)
            return reviewBuild && !IsPass(issue, from, to, implementation) ? ForgeNeeds.Build : ForgeNeeds.None;

        if (implementation is null || from.Id != implementation.Id) return ForgeNeeds.None;
        var hasChildren = family.Children(issue.Id).Count > 0;
        if (IssueTypeKinds.RunsChildren(issue.Type, hasChildren) || gate.SharedStoryOf(issue.Id) is not null) return ForgeNeeds.None;

        var leaf = !hasChildren
            || (issue.Type is "story" or "bug"
                && gate.EffectiveOnePr(issue.Id).OnePr
                && family.OpenWorkChildren(issue.Id).Count == 0);
        return leaf ? ForgeNeeds.PullRequest : ForgeNeeds.None;
    }

    /// <summary>
    /// Why the asking runner is not handed a move that needs the forge: its forge
    /// sign-in fails. Null for a caller that is not judged, for a runner that
    /// said <c>works</c> or nothing - only <c>fails</c> folds, because every
    /// runner in service was older than the check - and for a move that needs
    /// no forge.
    /// </summary>
    internal static string? ForgeFold(
        EfHatchIssue issue, ForgeDeclaration? forge, EfHatchStatus from, EfHatchStatus? to, bool hop, bool reviewBuild,
        EfHatchStatus? implementation, DependencyGate gate, FamilyGate family)
    {
        if (forge is null || !forge.Fails) return null;

        var need = ForgeNeed(issue, from, to, hop, reviewBuild, implementation, gate, family);
        if (need == ForgeNeeds.None) return null;

        var key = IssueKey.Format(issue.Project!.Key, issue.Number);
        var runner = string.IsNullOrWhiteSpace(forge.Runner) ? "this runner" : forge.Runner;
        var said = string.IsNullOrWhiteSpace(forge.Why) ? "" : $" (gh said: {forge.Why})";
        return need == ForgeNeeds.PullRequest
            ? $"{key} ends in a pull request - {runner} cannot reach its forge{said}"
            : $"{key}'s failing build cannot be read by {runner} - it cannot reach its forge{said}";
    }

    /// <summary>
    /// The models the key named <paramref name="name"/> refuses, read once for a
    /// pass. Null for no name, no key store, and a name no key answers to - a
    /// board-wide scan or an unknown runner refuses nothing. <paramref name="load"/>,
    /// where a caller already holds one, answers this from the one statement it
    /// already paid for (HA-2797) rather than a second one of its own.
    /// </summary>
    public async Task<RunnerRefusal?> RefusedByAsync(string? name, CancellationToken ct, ScanLoad? load = null)
    {
        if (name is null || keys is null) return null;

        var (keyFound, config) = await RunnerConfigAsync(name, load, ct);
        if (!keyFound) return null;

        return config is null
            ? new RunnerRefusal(name, [])
            : new RunnerRefusal(name, RunnerTagColumn.Read(config.RefusedModels), config.StatusMode, RunnerStatusIdsColumn.Read(config.StatusIds));
    }

    /// <summary>
    /// True when the key named <paramref name="name"/> is marked preferred.
    /// False for no name, no key store, a name no key answers to, and a key
    /// with no config row. <paramref name="load"/> is <see cref="RefusedByAsync"/>'s own.
    /// </summary>
    internal async Task<bool> IsPreferredAsync(string? name, CancellationToken ct, ScanLoad? load = null)
    {
        if (name is null || keys is null) return false;

        var (_, config) = await RunnerConfigAsync(name, load, ct);
        return config?.Preferred ?? false;
    }

    /// <summary>
    /// Why this caller's runner is not the one for the issue: the issue's own
    /// project is outside the list the runner is bound to. Null when
    /// <paramref name="projects"/> is null or empty - a caller that declared
    /// no binding at all - or when the issue's project is in the list.
    /// Unconditional on <c>hop</c>, as <see cref="TagFold"/> is: a hop in a
    /// project this runner does not drive is folded the same as any other move
    /// in it.
    /// </summary>
    private static string? ProjectFold(EfHatchIssue issue, IReadOnlyList<string>? projects)
    {
        if (projects is null || projects.Count == 0) return null;

        var key = issue.Project!.Key;
        if (projects.Contains(key)) return null;

        return $"{IssueKey.Format(key, issue.Number)} is in project {key} - this runner is bound to {Listed(projects)}";
    }

    /// <summary>
    /// Why a move into the WIP section is not this issue's to make: the move
    /// leaves outside it and lands inside it, a slice counts the type, and
    /// either that slice's load or - for a story or a bug under an epic - the
    /// load under that epic, neither counting this issue, is already at or
    /// over its limit. Null where the board has never turned WIP on, where the
    /// move does not cross into the section, where no slice counts the type,
    /// or where neither limit is over (the section-wide slice may simply have
    /// no row).
    /// </summary>
    /// <param name="epics">
    /// Every epic a candidate in this pass or this named dispatch might stand
    /// under, with its own limit - see <see cref="Wip.EpicsAsync"/>; an epic with no
    /// limit is absent, and folds nothing. The
    /// section's sentence wins where both limits are over, the more general
    /// fact, said first.
    /// </param>
    internal static (string Sentence, IReadOnlyList<long> Holders, string Kind)? WipFold(
        WipSection? wip, EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to,
        IReadOnlyDictionary<long, EpicLimit> epics) =>
        WipFoldOf(wip, issue, from, to, epics) is { } fold
            ? (fold.Sentence, fold.Holders, fold.Decisions ? BlockedKinds.Person : BlockedKinds.Wip)
            : null;

    /// <summary>
    /// <see cref="WipFold"/>'s reading, with the limits it found over kept
    /// apart: <see cref="WipFoldReading.Slice"/> and its holders where the
    /// section's slice is over, <see cref="WipFoldReading.Epic"/> and its
    /// holders where the issue's epic is. The goose's <c>wip-holding</c> check
    /// reads it, so it never works out a second time what the dispatcher folded.
    /// </summary>
    internal static WipFoldReading? WipFoldOf(
        WipSection? wip, EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to,
        IReadOnlyDictionary<long, EpicLimit> epics)
    {
        if (wip is null) return null;
        if (wip.Inside(from.Id)) return null;
        if (!wip.Inside(to.Id)) return null;
        if (wip.SliceFor(issue.Id, issue.Type) is not { } slice) return null;

        // The holders are the issues any one of which leaving would clear the
        // fold; where both limits are over, both sets.
        string? sentence = null;
        var holders = new HashSet<long>();
        WipSlice? overSlice = null;
        IReadOnlyList<long> sliceHolders = [];
        EpicLimit? overEpic = null;
        IReadOnlyList<long> epicHolders = [];

        if (slice.Limit is { } limit)
        {
            var room = slice.Load - (slice.Counted(issue) ? 1 : 0);
            if (room >= limit)
            {
                sentence = $"{Wip.Sentence(room, limit, slice.Types, slice.PerRunner, slice.Runners)} - nothing more is pulled in until something leaves";
                sliceHolders = slice.Holders(issue);
                holders.UnionWith(sliceHolders);
                overSlice = slice;
            }
        }

        if (slice.Counts("story") && issue.ParentId is { } parentId && epics.TryGetValue(parentId, out var epic))
        {
            var epicRoom = wip.LoadUnder(epic.Id) - (slice.Counted(issue) ? 1 : 0);
            if (epicRoom >= epic.Limit)
            {
                sentence ??= $"{Wip.EpicSentence(epic.Key, epicRoom, epic.Limit, slice.Types)} - nothing more of it is pulled in until one leaves";
                epicHolders = wip.CountedUnder(epic.Id, issue.Id);
                holders.UnionWith(epicHolders);
                overEpic = epic;
            }
        }

        // A project that owes as many decisions as its limit starts nothing
        // more, whatever the section and the epic say: said last, so theirs
        // is the sentence where more than one is over. It waits on a person's
        // answer, not on work leaving, so it has no holders.
        var decisions = false;
        if (sentence is null && wip.HoldsForDecisions(issue.Id, issue.Type, issue.ProjectId, out var owing))
        {
            sentence = $"{Wip.DecisionsSentence(owing).Sentence} - nothing more is started until they are answered";
            decisions = true;
        }

        return sentence is null
            ? null
            : new WipFoldReading(sentence, holders.Order().ToList(), overSlice, sliceHolders, overEpic, epicHolders, decisions);
    }

    /// <summary>
    /// Why this issue is held or stalled, read the same way by every caller:
    /// <see cref="BlockedWithKind"/>'s own <c>issue.Held</c> and
    /// <c>issue.StalledAt</c> checks, and nowhere else. Null for an issue that
    /// is neither held nor stalled, for one stalled but past the window and
    /// under the board's resume limit, and for one whose resume window has not
    /// yet closed (<paramref name="letGo"/> below <paramref name="resumeLimit"/>) -
    /// the caller resumes it rather than folding it.
    /// </summary>
    internal static Blocking? StalledFold(
        bool held, DateTimeOffset? stalledAt, string? stalledWhy,
        int letGo, int resumeSeconds, int resumeLimit, DateTimeOffset now)
    {
        if (held)
            return new Blocking("held - a person told the loop to leave this alone until they say otherwise", BlockedKinds.Person) { Stuck = false };

        if (stalledAt is { } at)
        {
            var why = stalledWhy is { Length: > 0 } w ? $" ({w})" : "";

            if (resumeSeconds <= 0)
                return new Blocking($"stalled{why} - this board never resumes a marked ticket unattended; a person moves it", BlockedKinds.Person) { Stuck = true };

            if (now - at < TimeSpan.FromSeconds(resumeSeconds))
                return new Blocking($"stalled {Minutes((int)(now - at).TotalSeconds)} ago{why} and resumes itself after {Minutes(resumeSeconds)}", BlockedKinds.Other) { Stuck = false };

            if (letGo >= resumeLimit)
                return new Blocking($"stalled {letGo} times in a row, at this board's limit of {resumeLimit} - held for a person now, not resumed again", BlockedKinds.Person) { Stuck = true };
        }

        return null;
    }

    /// <summary>
    /// The verdicts on these issues, grouped by issue - one query for however
    /// many, and ordered by repository so the sentence a fold prints is stable.
    /// </summary>
    public async Task<Dictionary<long, IReadOnlyList<EfHatchMergeCheck>>> MergeChecksAsync(
        List<long> issueIds, CancellationToken ct) =>
        (await db.MergeChecks.AsNoTracking()
            .Where(m => issueIds.Contains(m.IssueId))
            .OrderBy(m => m.Canonical)
            .ToListAsync(ct))
        .GroupBy(m => m.IssueId)
        .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());

    /// <summary>The build verdicts on these issues, grouped by issue - one query, ordered by repository as the merge checks are.</summary>
    public async Task<Dictionary<long, IReadOnlyList<EfHatchBuildCheck>>> BuildChecksAsync(
        List<long> issueIds, CancellationToken ct) =>
        (await db.BuildChecks.AsNoTracking()
            .Where(b => issueIds.Contains(b.IssueId))
            .OrderBy(b => b.Canonical)
            .ToListAsync(ct))
        .GroupBy(b => b.IssueId)
        .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());

    /// <summary>The landings recorded for these issues, grouped by issue - one query, ordered by repository as the checks are.</summary>
    public async Task<Dictionary<long, IReadOnlyList<EfHatchLanding>>> LandingsAsync(
        List<long> issueIds, CancellationToken ct) =>
        (await db.Landings.AsNoTracking()
            .Where(l => issueIds.Contains(l.IssueId))
            .OrderBy(l => l.Canonical)
            .ToListAsync(ct))
        .GroupBy(l => l.IssueId)
        .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchLanding>)g.ToList());

    /// <summary>The trunk builds the board holds for these repositories - one query.</summary>
    public async Task<IReadOnlyList<EfHatchTrunkBuild>> TrunkBuildsAsync(
        IEnumerable<string> canonicals, CancellationToken ct)
    {
        var wanted = canonicals.Distinct().ToList();
        return await db.TrunkBuilds.AsNoTracking()
            .Where(t => wanted.Contains(t.Canonical))
            .ToListAsync(ct);
    }

    /// <summary>
    /// What <see cref="LandingWork"/> makes of each of these review rows, for
    /// the ones it applies to - a trunk-landing issue with no pull request - and
    /// nothing for the rest. Landings and trunk builds are read once however
    /// many rows there are, and not at all when none applies.
    /// </summary>
    public async Task<Dictionary<long, MergeWork.Judgement>> LandedAsync(
        IEnumerable<EfHatchIssue> reviewIssues, DateTimeOffset now, CancellationToken ct)
    {
        var landing = reviewIssues.Where(LandingWork.Applies).ToList();
        if (landing.Count == 0) return [];

        var landings = await LandingsAsync(landing.Select(i => i.Id).ToList(), ct);
        var trunkBuilds = await TrunkBuildsAsync(
            landings.Values.SelectMany(l => l).Select(l => l.Canonical), ct);

        return landing.ToDictionary(i => i.Id, i => LandingWork.Judge(
            i.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
            landings.TryGetValue(i.Id, out var l) ? l : [],
            trunkBuilds, i.Project.ChecksRequired, now));
    }

    /// <summary>
    /// The fourteen-entry walk order the scan parks lower tiers behind: emergency
    /// first, then each issue level crossed with its project's band - an
    /// expedited project, then a normal one, then a low one - and paused, issue
    /// or project, last. Each tier is a test over an issue's own level and its
    /// project's. The band for "normal" takes any level that is neither of the
    /// others (see <see cref="ProjectBand"/>), so an unknown value could never
    /// drop a row from the scan. The one list both <see cref="ScanAsync"/> and
    /// <see cref="TierRank"/> read, so the walk and the board can never disagree
    /// on the order.
    /// </summary>
    public static List<(Func<int, string, bool> Holds, bool Emergency)> ProjectTiers()
    {
        var tiers = new List<(Func<int, string, bool> Holds, bool Emergency)>
        {
            ((l, p) => l == PriorityLevels.Emergency && p != ProjectPriorities.Paused, true),
        };
        foreach (var band in new[] { ProjectPriorities.Expedited, ProjectPriorities.Normal, ProjectPriorities.Low })
            foreach (var issueLevel in new[] { PriorityLevels.Expedited, PriorityLevels.Normal, PriorityLevels.Low, PriorityLevels.Economy })
                tiers.Add((
                    (l, p) => l == issueLevel && p != ProjectPriorities.Paused && ProjectBand(p) == band,
                    false));
        tiers.Add(((l, p) => l == PriorityLevels.Paused || p == ProjectPriorities.Paused, false));
        return tiers;
    }

    /// <summary>
    /// The band of the walk a project at <paramref name="level"/> is in:
    /// expedited and low are their own, and anything else - normal, or a value
    /// the walk does not know - is normal.
    /// </summary>
    public static string ProjectBand(string level) =>
        level is ProjectPriorities.Expedited or ProjectPriorities.Low ? level : ProjectPriorities.Normal;

    /// <summary>
    /// The index into <see cref="ProjectTiers"/> of the first tier an issue at
    /// <paramref name="issueLevel"/> in a project at <paramref name="projectLevel"/>
    /// falls into - lower ranks first, matching the scan's own walk.
    /// </summary>
    public static int TierRank(int issueLevel, string projectLevel)
    {
        var tiers = ProjectTiers();
        for (var i = 0; i < tiers.Count; i++)
            if (tiers[i].Holds(issueLevel, projectLevel))
                return i;
        return tiers.Count;
    }

    /// <summary>
    /// What a move is for. Derived rather than stored: a review dispatch is
    /// exactly the one that starts and ends in the same column, and nothing
    /// compares column names to say so. Which of the two review kinds it is - a
    /// conflict to resolve or a failing build to fix - is what runners have
    /// reported about the branch, and <see cref="ReviewWork"/> says. A column
    /// ticked <see cref="EfHatchStatus.MergesPullRequest"/> is asked the same
    /// way, of <see cref="MergeWork"/> instead - it is never itself a review
    /// dispatch, since nothing claims or works an issue sitting there. A
    /// trunk-landing issue in review has no branch to conflict or fail, so
    /// <paramref name="landing"/>, when <see cref="LandingWork"/> judged it,
    /// names the kind instead.
    /// </summary>
    public static string KindOf(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to,
        IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds, DateTimeOffset now,
        MergeWork.Judgement? landing = null, bool pass = false, bool answering = false, bool changing = false,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null,
        TrunkOutageMap? fixOutages = null) =>
        pass && changing
            ? WorkKinds.Change
            : pass && answering
            ? WorkKinds.Answer
            : from.MergesPullRequest
            ? MergeWork.Judge(
                issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                merges, builds, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, now,
                pullRequestHeadSince: issue.PullRequestHeadSince, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
                outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number)).Kind
            : to is not null && to.Id == from.Id && !pass
                ? landing?.Kind ?? ReviewWork.Judge(issue, merges, builds, trunks: trunks).Kind
                : WorkKinds.Advance;

    /// <summary>
    /// The merge column a passing check would carry this row into, or null
    /// where none would: a project with the setting off, an issue with no
    /// pull request recorded, or a branch <see cref="ReviewWork"/> finds
    /// nothing for an agent to fix on - the same rule <see cref="WorkController"/>
    /// applies when a check's verdict actually lands (WorkController.cs:831-832),
    /// asked here of the row rather than of a recorded verdict. The pull
    /// request test comes first so <see cref="Columns.Approves"/>, the
    /// cheaper of the two, short-circuits before the branch is judged.
    /// </summary>
    public static EfHatchStatus? CheckColumn(
        EfHatchIssue issue, EfHatchStatus from, List<EfHatchStatus> statuses,
        IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null) =>
        !string.IsNullOrWhiteSpace(issue.PullRequestUrl)
        // An empty pull request declared as no code has nothing for a check to read.
        && !NoCode.Declared(issue)
        && Columns.Approves(statuses, from, issue.Project!.CheckApprovesMerge) is { } approved
        // A row waiting on the trunk's fix is not one a passing check carries on:
        // its branch is not green, it is waiting on someone else's. Nor is one marked
        // to be brought current, whose build failed.
        && ReviewWork.Judge(issue, merges, builds, trunks: trunks) is { Fold: not null, WaitsOn: null, BringCurrent: false }
            ? approved
            : null;

    /// <summary>
    /// Where a review row's match against the playbook table is read against:
    /// <paramref name="checkColumn"/> when the row that matched is itself a
    /// check (<see cref="EfHatchPlaybook.IsCheck"/>), since such a row names
    /// the merge column rather than the review column it was matched under;
    /// <see cref="Columns.Target"/> otherwise, exactly as every other move is.
    /// </summary>
    public static EfHatchStatus? ReviewTarget(
        EfHatchIssue issue, List<EfHatchStatus> statuses, EfHatchStatus from, EfHatchStatus? checkColumn, EfHatchPlaybook? checkRow) =>
        checkRow is { IsCheck: true } ? checkColumn
        : PassStands(issue, from, Columns.Implementation(statuses)) ? from
        : Columns.Target(statuses, from);

    /// <summary>
    /// Whether the row matched on the review edge is one a brainstorm or a
    /// reflection of <paramref name="type"/> runs on: its types name that type
    /// (<see cref="Columns.ReachesReview"/>). The one test the scan and a named
    /// dispatch both ask, after <see cref="Columns.ReviewReach"/> has said where
    /// the review edge is, so the two cannot come to different answers.
    /// </summary>
    internal static bool RunsToReview(EfHatchPlaybook? row, string type) =>
        row is not null && Columns.ReachesReview(row.Types, type);

    /// <summary>
    /// Whether an ambition standing in the implementation column is aimed at
    /// that column itself, the way the review column is aimed at itself: its
    /// work there is a pass over the epics under it, not a move to another
    /// column. Asked of the issue and its column alone, so the target is
    /// settled before any row has been matched.
    /// </summary>
    public static bool PassStands(EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? implementation) =>
        issue.Type == "ambition"
        && implementation is not null && from.Id == implementation.Id;

    /// <summary>
    /// Whether an ambition stands in a column left of the implementation column,
    /// where a draft waits to be shaped and then to be started. The one question
    /// the scan, a named dispatch and the waiting fold all ask. A deferred column
    /// is nobody's to shape, and the implementation column onward is the pass's.
    /// </summary>
    public static bool ShapeStands(EfHatchIssue issue, EfHatchStatus from, List<EfHatchStatus> statuses) =>
        issue.Type == "ambition"
        && Columns.Implementation(statuses) is not null
        && !from.IsDeferred
        && !Columns.AtOrPastImplementation(statuses, from.Id);

    /// <summary>
    /// Whether an issue is marked for design, not yet designed, and stands in a
    /// column left of the implementation column: the one question the design
    /// row, the design fold and a named dispatch all ask. A deferred column is
    /// nobody's to design in.
    /// </summary>
    public static bool DesignPending(EfHatchIssue issue, EfHatchStatus from, List<EfHatchStatus> statuses) =>
        issue.Design
        && issue.DesignDoneAt is null
        && !from.IsDeferred
        && Columns.Implementation(statuses) is not null
        && !Columns.AtOrPastImplementation(statuses, from.Id);

    /// <summary>
    /// Whether the issue is to be designed where it stands: <see cref="DesignPending"/>,
    /// and the column it stands in is the one <paramref name="designing"/> names -
    /// the design column. A marked issue in any other column waits there on the
    /// ordinary row, and a board with no design row has no column to stand in.
    /// </summary>
    public static bool DesignStands(EfHatchIssue issue, EfHatchStatus from, List<EfHatchStatus> statuses, EfHatchStatus? designing) =>
        DesignPending(issue, from, statuses) && designing?.Id == from.Id;

    /// <summary>
    /// What a person does to start a draft ambition. The waiting fold and the
    /// Ambitions page's sentence both end on it.
    /// </summary>
    public static string MoveItInto(string column) => $"move it into \"{column}\"";

    /// <summary>
    /// Whether this move is an ambition's pass: <see cref="PassStands"/> and
    /// the target <see cref="ReviewTarget"/> gave is the column itself. The
    /// one question the self-move folds and kinds ask, so a pass is never read
    /// as the review column's own self-move.
    /// </summary>
    public static bool IsPass(EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to, EfHatchStatus? implementation) =>
        to is not null && to.Id == from.Id && PassStands(issue, from, implementation);

    /// <summary>
    /// Whether this move is the one a check playbook covers: a move off the
    /// review column, into the merge column a passing check would carry it
    /// to, matched by a row itself ticked <see cref="EfHatchPlaybook.IsCheck"/>.
    /// A move <see cref="Blocked"/>'s protected fold must let through rather
    /// than refuse to the operator alone, the same way <see cref="HopKinds.Approve"/>
    /// already does for a pre-approved issue.
    /// </summary>
    public static bool ChecksInto(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus to, EfHatchPlaybook? playbook, List<EfHatchStatus> statuses) =>
        to.Id != from.Id
        && playbook is { IsCheck: true }
        && Columns.Approves(statuses, from, issue.Project!.CheckApprovesMerge)?.Id == to.Id;

    /// <summary>
    /// The words a human-work fold uses, for the issue's own and for one inherited from an ancestor.
    /// </summary>
    internal sealed record HumanWorkSentence(string Own, string Inherited)
    {
        /// <summary>The inherited sentence, naming the ancestor.</summary>
        public string From(string key) => string.Format(Inherited, key);
    }

    /// <summary>The fold's words for human work - a person does this one.</summary>
    internal static readonly HumanWorkSentence HumanWorkWords = new(
        "human work - a person does this one, and no runner picks it up",
        "human work from {0} - a person does this one, and no runner picks it up");

    /// <summary>The fold's words for local work - the mark <see cref="HumanWorkValues.Local"/> names.</summary>
    internal static readonly HumanWorkSentence LocalWorkWords = new(
        "worked locally - somebody is working this outside the runners, and no runner picks it up",
        "worked locally from {0} - somebody is working this outside the runners, and no runner picks it up");

    /// <summary>
    /// Why an agent should not be spawned for this issue, or null when it
    /// should. Every fold in one place and in one order, so that the scan
    /// prints the same sentence the walk acted on.
    /// </summary>
    /// <remarks>
    /// <para>The order is what it costs to change the answer, most fundamental
    /// first: a terminal column, no column after this one, a column that
    /// merges a pull request, a terminal next column, a live claim, a ready
    /// date, an assignee, an unanswered question,
    /// a repository the caller has no checkout of, tags the caller's runner
    /// lacks, an unmet dependency, an open child, a full WIP section or an epic at its own limit, the verdict on an
    /// issue's branch, and last a missing playbook. A column with nowhere an
    /// agent may go is a fact about the board and no argument alters it; a
    /// ready date needs time; a question needs a person; a repository needs a
    /// clone; a runner that cannot do the work is a fact before what the work
    /// waits on, and needs a different runner; a dependency needs other work to land; an open child needs its
    /// own session or its own close; a full section or a full epic each need
    /// other work to leave; a clean branch with a build that passes, is
    /// running or has not been read needs nothing at all; a column that
    /// merges a pull request needs whatever <see cref="MergeWork"/> itself
    /// names, which is never nothing - it is why that fold sits ahead of
    /// every later one, none of which apply to a column nothing is ever
    /// claimed or worked in; and a missing playbook needs the operator,
    /// which is last because it is only worth saying about an issue that is
    /// otherwise a candidate.</para>
    ///
    /// <para>An epic's own "open child" rule sits beside the generic one and
    /// reads differently in two ways: it ignores a deferred child entirely
    /// rather than counting it open, because shelving a story is the
    /// operator's call and not a gap the epic should be held for; and it
    /// reaches the epic wherever it stands in the WIP section, not only the
    /// column where code is written, because an epic is never itself the
    /// thing being implemented.</para>
    ///
    /// <para>The verdict is asked only of the review column, which is
    /// dispatched to itself (<see cref="Columns.Target"/>) and only when its
    /// branch conflicts with the trunk or the build on its tip has failed -
    /// <see cref="ReviewWork"/> has the order and the reasons, and says which of
    /// the two it is. There is no "the next column is
    /// terminal" for it: an issue in review is not advanced, it is fixed, and
    /// only the operator moves it on. The repository fold applies to that move
    /// as it does to the implementation move - a session on a branch needs a
    /// checkout of the repository the branch is in - and dependencies do not: a
    /// pull request that exists is not held back by what its ticket once waited
    /// on.</para>
    ///
    /// <para>A column ticked <see cref="EfHatchStatus.MergesPullRequest"/> is
    /// folded the same way and for the same reason, but ahead of the
    /// terminal and protected checks rather than in their place: such a
    /// column is always followed by one of those two, so without this fold
    /// first its generic sentence would fire and <see cref="MergeWork"/>'s
    /// own would never be seen. Nothing claims or works an issue sitting
    /// there either, so every fold below - the claim, the stalled window,
    /// mine, the assignee, the open question - is short-circuited past the
    /// same way the terminal check already short-circuits past them.</para>
    ///
    /// <para>The claim sits above all of those and below the column checks, for
    /// a different reason than the rest of the order. It is the only fold that
    /// says <em>this is being worked right now</em>; everything after it is
    /// about whether the issue could be worked at all. Printing "no playbook
    /// covers this" about a ticket another runner is three minutes into is a
    /// true sentence about the wrong thing. The claim may be a relative's: a
    /// live claim on an ancestor or a descendant folds here too, in the same
    /// place and for the same reason, because a parent's session builds what
    /// its children describe.</para>
    ///
    /// <para>The issue's type is not in that list, and deliberately: which
    /// types a move applies to is the playbook row's to state, and a constant
    /// here saying it a second time is what shadowed the matrix. A type an
    /// unattended run does not pick up is a transition no playbook covers for
    /// that type, and it is folded with the sentence that names the fix.</para>
    ///
    /// <para>Two of them are load-bearing rules rather than missing
    /// configuration: only the operator decides that something shipped, so a
    /// transition into a terminal column is not an agent's to make; and an
    /// issue holding an unanswered question is waiting on a person, so
    /// dispatching another agent at it would only produce a second session
    /// asking the same thing or guessing at the answer.</para>
    /// </remarks>
    /// <param name="letGo">
    /// How many increments in a row let this issue go without moving it - see
    /// <see cref="LetGo.Count"/>. Read only when the issue is marked - a
    /// stalled issue past its own resume window is held rather than resumed
    /// once this reaches <see cref="IssueClaims.StallResumeLimit"/>.
    /// </param>
    /// <param name="sendBackStreak">
    /// How many times in a row a send-back hop has bounced this issue - see
    /// <see cref="SendBackStreak.Count"/>. A send-back is immediate, so unlike
    /// <paramref name="letGo"/> there is no window to wait out: an issue this
    /// would otherwise send back is held instead once this reaches
    /// <see cref="IssueClaims.StallResumeLimit"/>, the same config key the
    /// stalled fold above already reads.
    /// </param>
    /// <param name="loop">
    /// The pass's own policy, or null when somebody named this ticket by hand.
    /// The one fold it adds is a decision about what an unattended run may
    /// *start*, as opposed to what may move, and a person who names a ticket is
    /// giving an instruction that housekeeping does not overrule.
    /// </param>
    /// <param name="gate">
    /// What is unfinished that this issue waits on. Not the loop's policy - a
    /// dependency is a fact about the work, so an issue somebody named by hand
    /// is refused too, and somebody who disagrees removes the edge.
    /// </param>
    /// <param name="family">
    /// Every issue's children and which of them are open - see
    /// <see cref="FamilyGate"/>. Not the loop's policy: a story's tasks are the
    /// work, so a named dispatch is folded by an open one too, and somebody who
    /// disagrees closes or defers the child.
    /// </param>
    /// <param name="claimed">
    /// Who is holding this issue, and what the caller holds itself. Not the
    /// loop's policy either, and for the same reason: a second agent sent at a
    /// ticket somebody is mid-increment on is the failure the claim exists to
    /// prevent, whoever asked for it.
    /// </param>
    /// <param name="implementation">
    /// The column a dependency gates the move into, and the only one it gates.
    /// The repository fold below is wider: it applies to every move a session
    /// is spawned for, and to a hop only when it lands here.
    /// </param>
    /// <param name="repos">
    /// What the caller told the dispatcher about its own checkouts. A fact
    /// about the work rather than the pass's policy, so a named dispatch is
    /// refused by it too - see <see cref="RepositoryFold"/>.
    /// </param>
    /// <param name="hopKind">
    /// Which of <see cref="HopKinds"/> carried this hop, or null where this
    /// issue is not one - see <see cref="EfHatchIssue.PreApproval"/>. Checked
    /// last, after every other fold, because a hop answers only "does this
    /// column still need a session" and every other reason to hold the issue
    /// back still applies to it exactly as it applies to any other issue. One
    /// kind, <see cref="HopKinds.Approve"/>, bypasses the protected-column fold
    /// below as well - every other kind is folded by it exactly as a non-hop
    /// issue is.
    /// </param>
    /// <param name="statuses">
    /// The board, for the same sibling check <see cref="FamilyGate.SharedBranchSibling"/>
    /// runs to decide <paramref name="hop"/> - needed again here so the
    /// ParentPulls fold below can name which of its two reasons applies,
    /// without re-deriving the rule <see cref="FamilyGate.Pulls"/> already
    /// encodes.
    /// </param>
    /// <param name="wip">
    /// How full the WIP section is, or null where the board has never turned it
    /// on - see <see cref="Wip.LoadAsync"/>. A fact about the board, not the
    /// loop's policy, so a named dispatch is folded by it too. Read once per
    /// pass and once per named dispatch, always over the whole board, whatever
    /// a scope narrows the candidates to.
    /// </param>
    /// <param name="epics">
    /// Every epic this issue's own parent might be, with its own limit - see
    /// <see cref="Wip.EpicsAsync"/>. A fact about the board, like
    /// <paramref name="wip"/>, and read the same way: once per pass over
    /// whichever parent ids the candidates hold, once per named dispatch over
    /// this issue's own.
    /// </param>
    /// <param name="train">
    /// This row's place in its project's merges column, or null - see
    /// <see cref="Train"/>. Trailing and defaulted so the two single-issue
    /// callers (a hop, or a named dispatch) need no change: neither ever
    /// loads a merges-column row's siblings, since a merges-column row is
    /// never a hop or a session target. Only <see cref="ScanAsync"/>'s own
    /// call passes it.
    /// </param>
    /// <param name="landing">
    /// What <see cref="LandingWork"/> makes of this row, or null where it does
    /// not apply - see <see cref="LandedAsync"/>. Handed in, as the verdicts
    /// are, because this has no db. When set, and the move is the review
    /// column's own, its sentence is the fold.
    /// </param>
    /// <param name="repoSourced">
    /// Null for a project whose playbooks are written on the board - today's
    /// path, byte for byte. Set for a repo-sourced one, see
    /// <see cref="ResolveRepoSourcedAsync"/>: a <see cref="RepoSourcedPlaybooks.Fold"/>
    /// folds every move of the project regardless of what <paramref name="playbook"/>
    /// matched, and a <see cref="RepoSourcedPlaybooks.Trunk"/> with no match
    /// names the file in the fallback sentence instead of only the Playbooks
    /// page.
    /// </param>
    /// <param name="projects">
    /// The project keys this runner is bound to, or null/empty for a caller
    /// that declared no binding - see <see cref="ProjectFold"/>. Checked
    /// after the open-question fold and before the repository fold: a column
    /// or tag sentence about a project this runner does not drive would
    /// mislead, so the project fold runs first.
    /// </param>
    /// <param name="asking">
    /// The runner the caller is answering for, by name, or null for a caller
    /// that named none - see <see cref="OmissionFold"/>. Only its name is read
    /// here.
    /// </param>
    public static string? Blocked(
        EfHatchIssue issue,
        EfHatchStatus from,
        EfHatchStatus? to,
        EfHatchPlaybook? playbook,
        int letGo,
        int sendBackStreak,
        LoopScope? loop,
        PaceReadings? pace,
        DependencyGate gate,
        FamilyGate family,
        ClaimGate claimed,
        EfHatchStatus? implementation,
        AssigneeDto? assignee,
        RepositoryDeclaration repos,
        IReadOnlyList<EfHatchMergeCheck> verdicts,
        IReadOnlyList<EfHatchBuildCheck> builds,
        string? hopKind,
        List<EfHatchStatus> statuses,
        WipSection? wip,
        IReadOnlyDictionary<long, EpicLimit> epics,
        TrainSlot? train = null,
        (string Name, DateTimeOffset LastSeenAt)? driver = null,
        MergeWork.Judgement? landing = null,
        RepoSourcedPlaybooks? repoSourced = null,
        TagDeclaration? tags = null,
        IReadOnlyList<string>? projects = null,
        RunnerAsking? asking = null,
        ModelDeclaration? models = null,
        HasDeclaration? has = null,
        DependencyRequirement? requirement = null,
        RunnerRefusal? refusal = null,
        (string Runner, string Model)? leftFor = null,
        bool answering = false,
        SigningDeclaration? signing = null,
        ForgeDeclaration? forge = null,
        EfHatchStatus? shaping = null,
        bool designMissing = false,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null,
        TrunkOutageMap? fixOutages = null,
        (string? Question, bool CannotSplit) split = default) =>
        BlockedWithKind(
            issue, from, to, playbook, letGo, sendBackStreak, loop, pace, gate, family, claimed,
            implementation, assignee, repos, verdicts, builds, hopKind, statuses, wip, epics, train, driver, landing,
            repoSourced, tags, projects, asking, models, has, requirement, refusal, leftFor, answering, signing, forge, shaping,
            designMissing, trunks, fixOutages, split: split).Sentence;

    /// <summary>
    /// The hold for a child whose parent is in progress in another project but may not pull
    /// across a project line: the one sentence for every reason, since the
    /// person reading the queue moves it either way.
    /// </summary>
    private static string PullNotHonoured(string parentKey, string projectKey) =>
        AcrossSentence(new AcrossLine(parentKey, false, null), projectKey, false);

    /// <summary>
    /// The one place the two cross-project holds are worded: a level the walk
    /// passed over (<see cref="AcrossLine.IsLevel"/>) and a pull it did not
    /// honour. The queue asks with the ancestor's key; a reader who cannot see
    /// that ancestor asks with <paramref name="hideKey"/> and is told it is in
    /// another project instead. Both always name <paramref name="projectKey"/>,
    /// the project whose approver is needed.
    /// </summary>
    public static string AcrossSentence(AcrossLine line, string projectKey, bool hideKey) =>
        line.IsLevel
            ? $"{(line.Level == PreApprovalLevels.PreApproved ? "pre-approved" : "express")} on {(hideKey ? "an ancestor in another project" : line.FromKey)}, not honoured in {projectKey} - " +
              "its setter has no say there, so a person moves it"
            : $"{(hideKey ? "its parent in another project" : line.FromKey)} is in progress, but the person who started it has no say in {projectKey}, so a person moves it";

    /// <summary>
    /// The pull hold's <see cref="AcrossLine"/> where honouring the pull would
    /// carry the issue - <see cref="HopKind"/> asked again with the parent's
    /// starter given their say - and null where it would not (a child in
    /// Backlog, which no hop leaves, is held, but not for the line alone).
    /// </summary>
    private static AcrossLine? PullAcross(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to, FamilyGate.Parent parent, FamilyGate family,
        EfHatchPlaybook? playbook, int sendBackStreak, WipSection? wip, DependencyGate gate,
        IReadOnlyList<EfHatchMergeCheck> verdicts, IReadOnlyList<EfHatchBuildCheck> builds, ClaimGate claimed, List<EfHatchStatus> statuses,
        TrunkOutageMap? fixOutages) =>
        // No shaping column handed over: only a child under a parent asks this, never an
        // ambition's pass, which is the one thing the send-back of HA-3168 reads it for.
        HopKind(issue, from, to, family.WithPullsHonoured(), statuses, wip, parent, playbook, sendBackStreak,
            claimed.Claims!.StallResumeLimit, gate.EffectivePreApproval(issue.Id).Level, verdicts, builds, claimed.Now,
            designing: playbook is { Designs: true }, fixOutages: fixOutages) is not null
            ? new AcrossLine(parent.Key, false, null)
            : null;

    /// <summary>
    /// What a task that rides its story's pull request says while it waits: the
    /// one sentence <see cref="BlockedWithKind"/> and the train read both give for it.
    /// </summary>
    internal static string RidesSentence(string storyKey) =>
        $"waiting on {storyKey}'s pull request - its work is pushed to its parent's branch, and the parent opens the one pull request";

    /// <summary>
    /// What a paused issue says, or null where nothing has paused it: the one
    /// sentence the queue, the review read and the train read all give. The
    /// project's pause is said ahead of the issue's own.
    /// </summary>
    internal static Blocking? PausedFold(string projectKey, string projectLevel, (int Level, string? FromKey) priority)
    {
        if (projectLevel == ProjectPriorities.Paused)
            return new Blocking($"project {projectKey} is paused - a person set it aside, and nothing in it picks up until they set it back", BlockedKinds.Person) { Stuck = false };

        if (priority.Level != PriorityLevels.Paused) return null;

        return new Blocking(priority.FromKey is null
            ? "paused - a person set it aside, and nothing picks it up until they set it back"
            : $"paused from {priority.FromKey} - a person set it aside, and nothing picks it up until they set it back", BlockedKinds.Person) { Stuck = false };
    }

    /// <summary>
    /// What a row in the merges column says, given <see cref="MergeWork.Judge"/>'s
    /// judgement of it: the judge's sentence, with the turn it is waiting for or the
    /// driver acting on it where those apply, and the kind that goes with it. The one
    /// place the queue and the train read both take it from.
    /// </summary>
    internal static Blocking MergesRowBlocking(
        MergeWork.Judgement judgement,
        TrainSlot? train,
        (string Name, DateTimeOffset LastSeenAt)? driver,
        EfHatchProject project,
        DateTimeOffset now)
    {
        // A held or pushed-back row already explains itself, and so does
        // the head's own row - its kind word (merge/update/pending) says
        // it is the one being acted on. Only a row that would otherwise
        // read as actionable but is not the head gains the clause.
        if (train is { IsHead: false } slot
            && judgement.Kind is WorkKinds.Merge or WorkKinds.Update or WorkKinds.Pending)
            return new Blocking($"{judgement.Sentence} - waiting its turn behind {slot.HeadKey}, " +
                   $"position {slot.Position} in the train", BlockedKinds.Turn) { Stuck = false };

        // A held or pushed-back row already explains itself - held,
        // conflicted, a closed pull request, a catch-up timeout - the
        // same reason the rides sentence is not repeated here. Only
        // a row that reads as actionable names who is acting on it.
        // With a live runner driving the train, the head is being worked: the
        // board reads it as Building. With none, nothing carries it, so it
        // stays blocked.
        if (judgement.Kind is WorkKinds.Merge or WorkKinds.Update or WorkKinds.Pending)
            return new Blocking(
                MergesDriverSentence(judgement.Sentence, driver, project, now),
                driver is null ? BlockedKinds.Other : BlockedKinds.Working) { Stuck = driver is null };

        return new Blocking(judgement.Sentence, BlockedKinds.Other)
        {
            Stuck = judgement.Kind == WorkKinds.Hold
                && judgement.Reason is not (MergeReasons.TrunkBuild or MergeReasons.TrunkFailing),
        };
    }

    /// <summary>
    /// What holds a ticket marked to be split, in the order it is said: a live claim, a stall or hold, a pause,
    /// no row that splits, a protected column, and then what is about the runner asking. A person asked for the
    /// split and it writes no code, so nothing else holds it - not a question, a dependency, a ready date, human
    /// work, an assignee, a full column or an idle pull request.
    /// </summary>
    /// <param name="row">The row <see cref="MatchSplitting"/> found, or null.</param>
    /// <param name="question">The words of the question the mark names, or null where it is gone.</param>
    /// <param name="cannotSplit">
    /// True where the runner asking was judged and did not say its <c>hatch</c> can split. A read that judges no
    /// runner passes false.
    /// </param>
    internal static Blocking SplitBlocked(
        EfHatchIssue issue, EfHatchStatus from, EfHatchPlaybook? row, int letGo, LoopScope? loop, PaceReadings? pace,
        DependencyGate gate, ClaimGate claimed, AssigneeDto? assignee, RepositoryDeclaration repos,
        List<EfHatchStatus> statuses, TagDeclaration? tags, IReadOnlyList<string>? projects, RunnerAsking? asking,
        ModelDeclaration? models, RunnerRefusal? refusal, EconomyPace? usage, string? question, bool cannotSplit)
    {
        var key = IssueKey.Format(issue.Project!.Key, issue.Number);

        var held = claimed.HeldWithKind(issue);
        if (held.Sentence is { } holder)
            return new Blocking(holder, held.Kind) { Stuck = false };

        if (StalledFold(issue.Held, issue.StalledAt, issue.StalledWhy, letGo,
                claimed.Claims!.StallResumeSeconds, claimed.Claims!.StallResumeLimit, claimed.Now) is { } stalled)
            return stalled;

        var (level, fromKey) = gate.Effective(issue.Id);
        if (PausedFold(issue.Project!.Key, gate.ProjectLevel(issue.Id), (level, fromKey)) is { } paused)
            return paused;

        if (row is null)
            return new Blocking($"{key} is marked to be split, and no row splits here - add one on the Playbooks page, or take the request back",
                BlockedKinds.Other) { Stuck = true };

        if (from.IsProtected)
            return new Blocking(SplitRefusals.Protected(key, from.Name, "split"), BlockedKinds.Person) { Stuck = true };

        if (loop is not null)
        {
            if (level == PriorityLevels.Economy && pace?.Economy.Fold is { } economyFold)
                return new Blocking(economyFold, BlockedKinds.Other) { Stuck = false };

            if (level == PriorityLevels.Low && pace?.Low.Fold is { } lowFold)
                return new Blocking(lowFold, BlockedKinds.Other) { Stuck = false };

            // A --mine pass takes only its own. A plain pass is not kept off a person's ticket: they asked.
            if (loop.Mine
                && !((assignee is { Kind: ActorKind.Person } person && loop.Principal is { Kind: ActorKind.Person } p && person.Id == p.Id)
                     || (assignee is { Kind: ActorKind.Key } && assignee.Id == loop.CallerKeyId)))
                return new Blocking(assignee is null
                    ? "assigned to nobody - a --mine pass takes only your own"
                    : $"assigned to {assignee.Name}, not to you", BlockedKinds.Other) { Stuck = false };
        }

        var localLevel = gate.EffectiveLocalModel(issue.Id).Level;
        var runner =
            RepositoryFold(issue, repos)
            ?? ProjectFold(issue, projects)
            ?? TagFold(issue, from, tags ?? TagDeclaration.Unjudged, gate)
            ?? OmissionFold(issue, gate, asking?.Name, claimed.Now)
            ?? ModelFold(issue, from, row, models ?? ModelDeclaration.Unjudged, statuses, fixesTrunk: false, localLevel)
            ?? RefusalFold(issue, from, row, refusal, statuses, fixesTrunk: false, localLevel, models)
            ?? ColumnFold(issue, from, refusal, statuses);
        if (runner is not null) return new Blocking(runner, BlockedKinds.Other) { Stuck = false };

        if (loop is not null && usage?.Fold is { } usageFold)
            return new Blocking(usageFold, BlockedKinds.Usage) { Stuck = false };

        if (cannotSplit)
            return new Blocking(
                $"{SplitRequests.Waiting(question)} - only a runner whose hatch says it can split takes it",
                BlockedKinds.Other) { Stuck = false };

        return new Blocking(null, null) { Stuck = false };
    }

    /// <summary>
    /// <see cref="Blocked"/>'s own answer, plus which of <see cref="BlockedKinds"/>
    /// it is - null exactly where the sentence is. Every return point tags a
    /// kind from HA-937's table: <see cref="BlockedKinds.Person"/> and
    /// <see cref="BlockedKinds.Family"/> where a person or a relative holds the
    /// row, <see cref="BlockedKinds.Other"/> only where the table says other.
    /// </summary>
    public static Blocking BlockedWithKind(
        EfHatchIssue issue,
        EfHatchStatus from,
        EfHatchStatus? to,
        EfHatchPlaybook? playbook,
        int letGo,
        int sendBackStreak,
        LoopScope? loop,
        PaceReadings? pace,
        DependencyGate gate,
        FamilyGate family,
        ClaimGate claimed,
        EfHatchStatus? implementation,
        AssigneeDto? assignee,
        RepositoryDeclaration repos,
        IReadOnlyList<EfHatchMergeCheck> verdicts,
        IReadOnlyList<EfHatchBuildCheck> builds,
        string? hopKind,
        List<EfHatchStatus> statuses,
        WipSection? wip,
        IReadOnlyDictionary<long, EpicLimit> epics,
        TrainSlot? train = null,
        (string Name, DateTimeOffset LastSeenAt)? driver = null,
        MergeWork.Judgement? landing = null,
        RepoSourcedPlaybooks? repoSourced = null,
        TagDeclaration? tags = null,
        IReadOnlyList<string>? projects = null,
        RunnerAsking? asking = null,
        ModelDeclaration? models = null,
        HasDeclaration? has = null,
        DependencyRequirement? requirement = null,
        RunnerRefusal? refusal = null,
        (string Runner, string Model)? leftFor = null,
        bool answering = false,
        SigningDeclaration? signing = null,
        ForgeDeclaration? forge = null,
        EfHatchStatus? shaping = null,
        bool designMissing = false,
        IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null,
        TrunkOutageMap? fixOutages = null,
        EconomyPace? usage = null,
        (string? Question, bool CannotSplit) split = default)
    {
        var hop = hopKind is not null;

        if (from.IsTerminal)
            return new Blocking($"\"{from.Name}\" is where work ends - there is nothing after it", BlockedKinds.Other) { Stuck = false };

        // Said before the column-after test, which would otherwise refuse this
        // with "there is nowhere for this to go" - true, and no use to somebody
        // reading a queue trying to work out why a ticket they filed is not
        // moving. Nothing comes off the shelf on a pass's say-so: a deferred
        // ticket is waiting on a person deciding it is work again.
        if (from.IsDeferred)
            return new Blocking($"\"{from.Name}\" is deferred - a person puts it back on the board, not a pass", BlockedKinds.Person) { Stuck = false };

        if (to is null)
            return new Blocking($"there is no column after \"{from.Name}\", so there is nowhere for this to go", BlockedKinds.Other) { Stuck = true };

        // A marked ticket is held by its own short list and nothing below - see SplitBlocked.
        if (issue.SplitAskedAt is not null)
            return SplitBlocked(
                issue, from, playbook, letGo, loop, pace, gate, claimed, assignee, repos, statuses, tags, projects, asking,
                models, refusal, usage, split.Question, split.CannotSplit);

        // A task whose work is pushed to its parent's branch has nothing left for
        // an agent to do and no pull request of its own to merge: it waits for the
        // parent's. Said ahead of the merges column's judgement and the review
        // column's conflict and build checks, both of which read a branch named
        // for this issue's own key and would find none.
        if (gate.WaitingOn(issue.Id, statuses) is { } storyKey)
            return new Blocking(
                RidesSentence(storyKey),
                BlockedKinds.Family,
                gate.SharedStoryOf(issue.Id) is { } storyId ? [storyId] : null) { Stuck = false };

        if (from.MergesPullRequest)
        {
            // A parked row is not in the line, so it says the pause and nothing
            // of what the judge would have it do.
            if (PausedFold(issue.Project!.Key, gate.ProjectLevel(issue.Id), gate.Effective(issue.Id)) is { } set)
                return set;

            var judgement = MergeWork.Judge(
                issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                verdicts, builds, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, claimed.Now,
                Columns.AwaitingReview(statuses)?.Name, pullRequestHeadSince: issue.PullRequestHeadSince,
                recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
                outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number));

            return MergesRowBlocking(judgement, train, driver, issue.Project!, claimed.Now);
        }

        // A trunk-landing review row has no branch, so it is never conflict or
        // build work for a session, and like a merge-column row it is never an
        // agent's: the sentence is the judge's, whatever else (a claim, an
        // assignee) would also fold it. Only the review self-move reaches this -
        // a hop out of the column carries another column as its target.
        if (landing is { } landed && to.Id == from.Id && !IsPass(issue, from, to, implementation))
            return new Blocking(landed.Sentence, BlockedKinds.Other) { Stuck = true };

        // A level the walk passed over at a project line, where it would have
        // carried this issue: said in its own words, ahead of the sentences
        // below that would read as an ordinary protected or done column, so the
        // person reading the queue learns the level exists and why it did not
        // count. Only the three arms that read a level are asked again - the
        // others did not fire, and do not depend on it. A story, bug or task
        // left of implementation under a parent in another project is held for
        // that, below, whatever its level, so the sentence would blame the wrong
        // thing there.
        // Asks only whether an express, approve or close arm would have fired, so it hands
        // HopKind no shaping column: an ambition's send-back (HA-3168) is none of the three.
        if (!hop && gate.PassedOver(issue.Id).PreApproval is { } passedOver
            && !(IssueTypeKinds.RunsAs(issue.Type, family.Children(issue.Id).Count > 0) is "story" or "bug" or "task"
                 && family.ParentOf(issue.Id) is { } pullParent && FamilyGate.PullHeld(pullParent, issue.ProjectId, from, statuses, family.Authority))
            && HopKind(issue, from, to, family, statuses, wip, family.ParentOf(issue.Id), playbook, sendBackStreak,
                claimed.Claims!.StallResumeLimit, passedOver.Level, verdicts, builds, claimed.Now,
                designing: playbook is { Designs: true }, fixOutages: fixOutages) is HopKinds.Express or HopKinds.Approve or HopKinds.Close)
        {
            var across = new AcrossLine(passedOver.Key, true, passedOver.Level);
            return new Blocking(AcrossSentence(across, issue.Project!.Key, false), BlockedKinds.Person, Across: across) { Stuck = true };
        }

        if (to.IsTerminal && hopKind != HopKinds.Close)
            return new Blocking($"the next column is \"{to.Name}\", and only the operator moves work there", BlockedKinds.Person) { Stuck = true };

        // The second exemption, beside the Approve hop: a check's own claim
        // on the review column runs the session that reads this, and
        // IssuesController refuses a key's move into a protected column no
        // matter who asks it - the only write this check ever makes is
        // VerdictWork's, once the verdict it reported comes back a pass. So
        // a row ChecksInto covers is not a person's to open the gate on; it
        // is this check's own, read back rather than refused.
        if (to.IsProtected && hopKind != HopKinds.Approve && !ChecksInto(issue, from, to, playbook, statuses))
            return new Blocking($"the next column is \"{to.Name}\", and only its approvers move work there", BlockedKinds.Person) { Stuck = true };

        var held = claimed.HeldWithKind(issue);
        if (held.Sentence is { } holder)
            return new Blocking(holder, held.Kind) { Stuck = false };

        if (StalledFold(issue.Held, issue.StalledAt, issue.StalledWhy, letGo,
                claimed.Claims!.StallResumeSeconds, claimed.Claims!.StallResumeLimit, claimed.Now) is { } stalled)
            return stalled;

        // A person paused the whole project, or this issue. Beside the claim and
        // stall folds, so a hop still holds; a merge-column row is asked the
        // same ahead of the judge, above.
        var (pausedLevel, pausedFrom) = gate.Effective(issue.Id);
        if (PausedFold(issue.Project!.Key, gate.ProjectLevel(issue.Id), (pausedLevel, pausedFrom)) is { } paused)
            return paused;

        if (gate.EffectiveHumanWork(issue.Id) is { Human: true } human)
        {
            // Local is human work with a mark: same kind, same place, its own words.
            if (gate.EffectiveHumanWorkIsLocal(issue.Id))
                return new Blocking(human.FromKey is null
                    ? LocalWorkWords.Own
                    : LocalWorkWords.From(human.FromKey), BlockedKinds.Person) { Stuck = false, HumanWork = true };

            // Human work that cannot be started yet says what it waits on, in the words an
            // agent's row gets for the same hold, behind "human work, ". Still held, so no
            // runner is offered it. The rule is HumanWorkStates', the one the card reads
            // (the pause is folded above). A named dispatch takes no loop and so judges no date.
            var reading = HumanWorkStates.Read(
                gate, issue.Id, issue.ReadyAt, issue.ReadyAtHasTime, paused: false,
                loop?.Today ?? long.MaxValue, loop?.OffsetMinutes ?? 0);
            if (reading.StartsAt is not null)
                return new Blocking($"human work, not workable until {reading.StartsAt}", BlockedKinds.Other) { Stuck = false, HumanWork = true };

            if (reading.Unmet.Count > 0)
            {
                var waiting = Blocking.Waiting(
                    "human work, " + WaitingOn(reading.Unmet), BlockedKinds.Dependency,
                    reading.Unmet.Select(e => e.BlockerId).ToList(), anyOf: false, stuck: false);
                return waiting with { HumanWork = true };
            }

            var humanWords = HumanWorkWords;
            return new Blocking(human.FromKey is null
                ? humanWords.Own
                : humanWords.From(human.FromKey), BlockedKinds.Person) { Stuck = false, HumanWork = true };
        }

        if (loop is not null)
        {
            if (IsWaiting(issue, loop.Today, loop.OffsetMinutes))
                return new Blocking($"not workable until {IssueMoment.Format(issue.ReadyAt, issue.ReadyAtHasTime)}", BlockedKinds.Other) { Stuck = false };

            // Loop policy, not a fact about the issue - a hop is exempt, the
            // same way it is exempt from needing a playbook, and a named
            // dispatch (work/{key}) never sees loop at all. Two gates, same
            // shape, each reading its own level's judgement off the one pace
            // reading. Both windows reset on their own, so both are the
            // board's to clear.
            if (!hop && pausedLevel == PriorityLevels.Economy && pace?.Economy.Fold is { } economyFold)
                return new Blocking(economyFold, BlockedKinds.Other) { Stuck = false };

            if (!hop && pausedLevel == PriorityLevels.Low && pace?.Low.Fold is { } lowFold)
                return new Blocking(lowFold, BlockedKinds.Other) { Stuck = false };

            if (loop.Mine)
            {
                // "Mine held" (docs/hatch.md): this is a new, separate fold
                // beside the person-assignee one below, not a rewrite of it -
                // plain go-to-work keeps skipping a person's own tickets
                // exactly as it always has.
                var isMine =
                    (assignee is { Kind: ActorKind.Person } person && loop.Principal is { Kind: ActorKind.Person } p && person.Id == p.Id) ||
                    (assignee is { Kind: ActorKind.Key } && assignee.Id == loop.CallerKeyId);
                if (!isMine)
                    return new Blocking(assignee is null
                        ? "assigned to nobody - a --mine pass takes only your own"
                        : $"assigned to {assignee.Name}, not to you", BlockedKinds.Other) { Stuck = false };
            }
            else if (assignee?.Kind == ActorKind.Person)
            {
                // A person's name on a ticket takes it off the night shift, and
                // only a person's: an issue assigned to a key is exactly the
                // thing an agent should pick up, and one whose assignee no
                // longer resolves is not assigned at all - the liveness rule
                // reaching the dispatcher without a line of its own.
                return new Blocking($"assigned to {assignee.Name} - an unattended pass leaves a person's work alone", BlockedKinds.Person) { Stuck = false };
            }
        }

        if (QuestionFold(issue, from, to, gate, statuses, implementation) is { } questionBlock)
            return new Blocking(questionBlock, BlockedKinds.Person) { Stuck = true };

        // A marked issue that is not yet designed, on a board with no row that
        // designs: nothing would design it, and the ordinary breakdown must not
        // run on it unseen. Said by the person who marked it, who can add the row
        // or take the mark off.
        if (designMissing)
            return new Blocking(
                $"{IssueKey.Format(issue.Project!.Key, issue.Number)} is marked for design, and no row designs here - add one on the Playbooks page, or untick Design",
                BlockedKinds.Other) { Stuck = true };

        // Ahead of the repository and tag folds, both of which speak about a
        // project this runner drives - a sentence naming either would mislead
        // about one it does not. Unconditional on hop, as the tag fold below
        // is: a hop in a project outside the bound is still none of this
        // runner's business.
        if (ProjectFold(issue, projects) is { } projectBlock) return new Blocking(projectBlock, BlockedKinds.Other) { Stuck = false };

        // A repository matters wherever a session is spawned, because every
        // session runs in the primary repository's checkout: every move but a
        // hop, which runs no session and needs no checkout - unless it lands in
        // the implementation column, where the fold has always applied.
        // Dependencies gate the move into implementation, and a parent pull out
        // of a ParentPulls column - a pull request that already exists is not
        // held back by what its ticket once waited on.
        var pass = IsPass(issue, from, to, implementation);
        var conflicts = to.Id == from.Id && !pass;

        if (!hop || to.Id == implementation?.Id)
        {
            if (RepositoryFold(issue, repos) is { } repoBlock) return new Blocking(repoBlock, BlockedKinds.Other) { Stuck = false };
        }

        // Every move, hops included: the scan hands a runner a hop's ticket
        // whether or not a session is spawned for it. The one exemption is a
        // review self-move the review judge already folds - nothing is handed
        // to any runner on that row, and its own sentence says why.
        var ownContribution = RecordedBranches.OwnPullRequest(issue.PullRequestUrl, issue.Contribution?.PullRequestUrl);
        var contributionPreApproved = issue.Contribution?.PreApprovedFor is not null;
        var judged = conflicts
            ? ReviewWork.Judge(
                issue, verdicts, builds, issue.RecordedBranch, gate.EffectivePreApproval(issue.Id).Level,
                new ReviewWork.Carry(
                    IssueKey.Format(issue.Project!.Key, issue.Number),
                    !string.IsNullOrWhiteSpace(issue.PullRequestUrl) || WaitingPullRequest.Has(issue),
                    family.Children(issue.Id).Count > 0,
                    Columns.Advance(statuses, from) is { MergesPullRequest: true }),
                trunks,
                mayBringCurrent: ReviewWork.MayWorkBranch(issue.Project!.RunnersWorkContributions, ownContribution, contributionPreApproved))
            : (ReviewWork.Judgement?)null;
        var contributionHeld = judged is { } reviewJudged
            && ReviewWork.HeldContribution(issue.Project!.RunnersWorkContributions, ownContribution, reviewJudged, contributionPreApproved);
        var reviewIdle = judged is { Fold: not null } || contributionHeld;
        if (!reviewIdle && TagFold(issue, from, tags ?? TagDeclaration.Unjudged, gate) is { } tagBlock)
            return new Blocking(tagBlock, BlockedKinds.Other) { Stuck = false };

        // Beside the tag fold, for the same reasons: every move, hops included,
        // and not on an idle review self-move the review judge folds itself.
        if (!reviewIdle && OmissionFold(issue, gate, asking?.Name, claimed.Now) is { } omissionBlock)
            return new Blocking(omissionBlock, BlockedKinds.Other) { Stuck = false };

        // After the tag fold, so a runner that is wrong on both hears about the
        // tags; before the dependencies, which it cannot be asked to wait on.
        if (CodeGated(issue, from, to, hop, implementation, verdicts, builds, trunks)
            && DangerFold(issue, tags ?? TagDeclaration.Unjudged, gate) is { } dangerBlock)
            return new Blocking(dangerBlock, BlockedKinds.Other) { Stuck = false };

        // A move the runner cannot spawn. Not a hop, which spawns nothing, and
        // not an idle review self-move, which the review judge speaks for.
        var fixesTrunk = FixesTrunk(issue, fixOutages);
        if (!hop && !reviewIdle && ModelFold(issue, from, playbook, models ?? ModelDeclaration.Unjudged, statuses, fixesTrunk, gate.EffectiveLocalModel(issue.Id).Level, leftFor) is { } modelBlock)
            return new Blocking(modelBlock, BlockedKinds.Other) { Stuck = false };

        // Beside the model fold, and gated as it is: a runner that refuses the
        // model is never dispatched a move on it, from any door.
        if (!hop && !reviewIdle && RefusalFold(issue, from, playbook, refusal, statuses, fixesTrunk, gate.EffectiveLocalModel(issue.Id).Level, models) is { } refusalBlock)
            return new Blocking(refusalBlock, BlockedKinds.Other) { Stuck = false };

        // Beside the refusal fold, and gated as it is: a runner that does not
        // work the column is never dispatched a move out of it, from any door.
        if (!hop && !reviewIdle && ColumnFold(issue, from, refusal, statuses) is { } columnBlock)
            return new Blocking(columnBlock, BlockedKinds.Other) { Stuck = false };

        // Beside the column fold, and gated as it is: a project that allows
        // only signed commits is not worked by a runner that has not said it
        // signs them, from any door.
        if (!hop && !reviewIdle && SigningFold(issue, signing) is { } signingBlock)
            return new Blocking(signingBlock, BlockedKinds.Other) { Stuck = false };

        // After the signing fold: a runner whose forge sign-in fails is not handed
        // a move that ends in a pull request, nor the build work in review that
        // reads a failing check through gh. Never a hop, which runs no session.
        if (!hop && !reviewIdle
            && ForgeFold(
                issue, forge, from, to, hop, judged is { Kind: WorkKinds.Build }, implementation, gate, family) is { } forgeBlock)
            return new Blocking(forgeBlock, BlockedKinds.Other) { Stuck = false };

        // After the model and refusal folds, before the dependencies: a runner that cannot
        // build the ticket's code is not asked to wait on what blocks it. The
        // move into implementation runs no code, so CodeGated leaves it out.
        if (CodeGated(issue, from, to, hop, implementation, verdicts, builds, trunks)
            && DependencyFold(issue, has ?? HasDeclaration.Unjudged, requirement ?? new DependencyRequirement(null, [])) is { } hasBlock)
            return new Blocking(hasBlock, BlockedKinds.Other) { Stuck = false };

        if (to.Id == implementation?.Id
            || (from.ParentPulls && family.ParentPulling(issue, to, statuses)))
        {
            if (gate.Unmet(issue.Id) is { Count: > 0 } waitingOn)
                return Blocking.Waiting(WaitingOn(waitingOn), BlockedKinds.Dependency, waitingOn.Select(e => e.BlockerId).ToList(), anyOf: false, stuck: false);
        }

        if (to.Id == implementation?.Id
            && family.SharedBranchSiblingId(issue, statuses) is { } siblingId)
            return new Blocking(FamilyGate.SharedBranchHold(family.KeyOf(siblingId)), BlockedKinds.Family, [siblingId]) { Stuck = false };

        // The mirror of the dependency fold above: that one gates the move in,
        // this one gates the move out. An issue standing in the implementation
        // column with a child that is not yet closed is not itself the work -
        // its children are - so it is folded rather than carried into review.
        // An epic has its own version of this rule, just below, with its own
        // sentence and its own scope - this one is guarded off epics so the
        // two do not both speak for the same issue.
        var hasChildren = family.Children(issue.Id).Count > 0;
        var runsChildren = IssueTypeKinds.RunsChildren(issue.Type, hasChildren);
        var runsAs = IssueTypeKinds.RunsAs(issue.Type, hasChildren);
        if (!runsChildren && from.Id == implementation?.Id
            && family.OpenWorkChildren(issue.Id) is { Count: > 0 } openChildren)
            return new Blocking("its children are the work, and some are still open", BlockedKinds.Family, openChildren) { Stuck = false };

        // An epic is verified by its own stories, not merely cleared off one
        // column: it is held wherever it stands at or past the implementation
        // column, not only while leaving it, and a deferred child does not
        // count against it the way OpenChildren does for everything else
        // above - the operator shelving a story is not a gap in the epic
        // (HA-114, Taken here). Never on the move to itself: an epic in
        // review is folded by a conflict or a failing build, not by this.
        //
        // An ambition's pass in the implementation column is the one exception:
        // it is not verified by its epics but run beside them, so the epic fold
        // gives way to the room rule - clear while fewer epics are open than it
        // allows, folded with that count otherwise. It reads the ambition's own
        // limit, which does not depend on the WIP section.
        //
        // An ambition aimed at a question or a change skips that rule: neither opens
        // an epic or starts work beside the others, so a full room or a settled pass
        // must not hold a question, or a change, that is waiting to be looked at.
        if (pass)
        {
            if (!answering && family.PassFold(issue.Id, issue.WipLimit, statuses, claimed.Now, shaping) is { } passBlock)
                return Blocking.Waiting(passBlock.Sentence, passBlock.Kind, passBlock.Open, anyOf: false, stuck: false);
        }
        else if (runsChildren && !conflicts && wip is not null
            && !(hopKind == HopKinds.SendBack && issue.Type == "ambition")   // sent back to be shaped: its open epics keep running, not a reason to hold it (HA-3168)
            && Columns.AtOrPastImplementation(statuses, from.Id)
            && family.EpicFold(issue.Id, statuses) is { } epicBlock)
            return Blocking.Waiting(epicBlock, BlockedKinds.Family, family.EpicOpenChildren(issue.Id, statuses), anyOf: false, stuck: false);

        // A full section, or an epic at its own limit, needs other work to
        // leave, so it is said after a dependency, which needs other work to
        // land, and before a missing playbook, which needs the operator - see
        // Wip.LoadAsync.
        if (WipFold(wip, issue, from, to, epics) is { } full)
            return full.Kind == BlockedKinds.Person
                ? new Blocking(full.Sentence, BlockedKinds.Person) { Stuck = false }
                : Blocking.Waiting(full.Sentence, BlockedKinds.Wip, full.Holders, anyOf: true, stuck: false);

        // Last before the playbook, and after the repository: a question needs a
        // person, a repository needs a clone, and a clean branch with a build
        // that is passing, running or unread needs nothing at all - so it is the
        // least useful thing to say about an issue that is folded for a reason
        // somebody can act on.
        //
        // A clean, checked branch with a merge column after review is the one
        // exception: there is something to say about it, and it is not the
        // review judge's sentence, because nothing is idle - a check's own
        // verdict would carry the row on if a playbook covered the move it
        // actually makes. The missing-playbook sentence below says that for
        // every other move; this says it for the one this project's setting
        // adds, before the move is ever asked about generically.
        //
        // A branch that fails only as the trunk does waits on the issue fixing the
        // trunk, as a dependency does: it is not idle, and no check carries it.
        if (judged is { Fold: { } trunkBlock, WaitsOn: { Count: > 0 } trunkFixes })
            return Blocking.Waiting(trunkBlock, BlockedKinds.Dependency, trunkFixes, anyOf: false, stuck: false);

        if (judged is { Fold: { } reviewBlock })
        {
            // A review row that only a person can move on - finished with no
            // code, or clean and waiting on an owner or approver - is theirs,
            // not blocked. A dead end, and a row waiting on the driver to open
            // its pull request, are nobody's yet, so they stay blocked.
            var waitsOnDriver = WaitingPullRequest.Has(issue) && string.IsNullOrWhiteSpace(issue.PullRequestUrl);
            var waitsOnPerson = !waitsOnDriver && judged is { DeadEnd: false }
                && (judged is { WaitsOnApprover: true } || NoCode.Declared(issue.NoCode));
            return CheckColumn(issue, from, statuses, verdicts, builds, trunks) is { } merge
                ? new Blocking(
                    $"a passing check would carry it into \"{merge.Name}\", but no check playbook covers \"{from.Name}\" to \"{merge.Name}\" for {An(issue.Type)} - " +
                    (repoSourced is { Trunk: { } checkTrunk }
                        ? $"add one to .hatch/playbooks.yaml on {checkTrunk}, or a board-wide one on the Playbooks page"
                        : "add one on the Playbooks page"),
                    BlockedKinds.Other) { Stuck = true }
                : new Blocking(
                    judged is { BringCurrent: true }
                        ? BringingCurrent(reviewBlock, driver, claimed.Now)
                        : WaitingToBeOpened(issue, reviewBlock, driver, claimed.Now),
                    waitsOnPerson ? BlockedKinds.Person : BlockedKinds.Other,
                    DeadEnd: judged is { DeadEnd: true }, WaitsOnApprover: judged is { WaitsOnApprover: true }) { Stuck = true };
        }

        // A contribution's branch the project has not asked a runner to work:
        // conflict or build work the judge would dispatch, held for a person.
        // A person's own to act on, not a fault in the setup, hence its kind.
        if (contributionHeld) return new Blocking(ReviewWork.ContributionHeld, BlockedKinds.Person) { Stuck = true };

        // A story, bug or task standing left of the implementation column
        // stops where it stands until its own parent reaches it - whatever
        // that column is ticked, not only the ones ticked ParentPulls. Asked
        // above the hop, so the hold beats one: an express issue in a column
        // ticked ExpressSkips, and a story under an epic that has not itself
        // reached the implementation column, are both folded here rather than
        // carried. "epic" is deliberately not in this list - an epic reads its
        // own parent two folds above, with its own sentence. A review
        // self-move can't reach this: the review column is always at or past
        // implementation, so the guard below excludes it already.
        // Work under a parent a person sent back to be broken down again waits
        // until that parent is moved on: the breakdown session is next, and
        // nothing is built from the old Specification meanwhile. Any type, any
        // depth, from any column but the one that merges. Asked above the
        // hop and the "parent has not reached" fold below, so a hop is held
        // too and a child in the backlog reads this sentence. The claim, hold,
        // stall and question folds sit above, so a child a session holds keeps
        // the claim's sentence.
        if (!from.MergesPullRequest
            && Columns.SendBack(statuses) is { } feeder
            && family.SentBackAncestor(issue.Id, statuses) is { } sentBack)
            return new Blocking(FamilyGate.SentBackHold(sentBack.Key, feeder.Name), BlockedKinds.Family, [sentBack.Id]) { Stuck = false };

        if (runsAs is "story" or "bug" or "task"
            && issue.ParentId is not null
            && !Columns.AtOrPastImplementation(statuses, from.Id)
            && family.ParentOf(issue.Id) is { } heldParent
            && FamilyGate.PullHeld(heldParent, issue.ProjectId, from, statuses, family.Authority))
            return new Blocking(
                PullNotHonoured(heldParent.Key, issue.Project!.Key), BlockedKinds.Person,
                Across: PullAcross(issue, from, to, heldParent, family, playbook, sendBackStreak, wip, gate, verdicts, builds, claimed, statuses, fixOutages)) { Stuck = true };

        if (runsAs is "story" or "bug" or "task"
            && issue.ParentId is { } holdParentId
            && !Columns.AtOrPastImplementation(statuses, from.Id)
            && !family.ParentPulling(issue, to, statuses))
            return new Blocking("its parent has not reached the implementation column, so nothing pulls it forward yet", BlockedKinds.Family, [holdParentId]) { Stuck = false };

        // The hop answers condition 8 and nothing else: an express issue in a
        // column marked ExpressSkips needs no playbook, because the loop
        // carries it on itself rather than spawning a session for it. Every
        // fold above still applies exactly as it applies to any other issue.
        if (hop) return new Blocking(null, null) { Stuck = false };

        // A stopgap with no cause issue, which express would have carried on
        // this very move but for the mark: said in its own words so the person
        // reading the queue learns why, and that a person's approval is what
        // moves it. Asked only where the express arm's own conditions hold -
        // a move that crosses, not into the check's merge column, not a pass -
        // and after `hop`, so a story under a running epic that hops by the
        // "under" arm is not blocked by it.
        if (Stopgap.Holds(issue)
            && to is not null && to.Id != from.Id
            && !(to.IsProtected && Columns.AwaitingReview(statuses)?.Id == from.Id)
            && !IsPass(issue, from, to, implementation)
            && from.ExpressSkips
            && gate.EffectivePreApproval(issue.Id).Level >= PreApprovalLevels.Express)
            return new Blocking(Stopgap.Sentence, BlockedKinds.Person) { Stuck = true };

        // Reached only when hop is false and an epic is otherwise entering the
        // implementation column - one of HopKind's own epic branch conditions
        // has failed: its own parent, or its children. Asked in that order -
        // is anything above it running, then has it anything under it - so a
        // sub-epic whose parent epic is not running never reads as merely
        // childless, and no epic is ever silently "no playbook covers
        // this" (HA-113, HA-202, HA-1069).
        //
        // Not a draft ambition: it has no epics under it yet because its pass
        // carves them once a person starts it, so "nothing is filed under it"
        // would be the wrong sentence. The waiting fold below speaks for it.
        //
        // Nor an epic on the design row: that session designs it where it stands, and
        // the epic's own breakdown runs once it is designed.
        if (runsChildren && !ShapeStands(issue, from, statuses) && playbook is not { Designs: true } && wip is not null && !Columns.AtOrPastImplementation(statuses, from.Id)
            && to is not null && Columns.AtOrPastImplementation(statuses, to.Id))
        {
            var epicParent = family.ParentOf(issue.Id);

            if (epicParent is { } heldEpicParent
                && FamilyGate.PullHeld(heldEpicParent, issue.ProjectId, from, statuses, family.Authority))
                return new Blocking(
                    PullNotHonoured(heldEpicParent.Key, issue.Project!.Key), BlockedKinds.Person,
                    Across: PullAcross(issue, from, to, heldEpicParent, family, playbook, sendBackStreak, wip, gate, verdicts, builds, claimed, statuses, fixOutages)) { Stuck = true };

            if (epicParent is not null
                && (!epicParent.RunsChildren || !Columns.AtOrPastImplementation(statuses, epicParent.StatusId)))
                return new Blocking(
                    epicParent.Type == "work"
                        ? "its parent is not running, so nothing pulls it in"
                        : "its parent epic is not running, so nothing pulls it in",
                    BlockedKinds.Family, [issue.ParentId!.Value]) { Stuck = false };

            return new Blocking(FamilyGate.NothingUnder, BlockedKinds.Family) { Stuck = true };
        }

        // A column that pulls its children is never "no playbook covers
        // this" - this names the one of FamilyGate.Pulls's two conditions
        // still unmet here. The other - a parent that has not reached the
        // implementation column - is the fold above, for every story, bug or
        // task before it can ever reach this one, so this can now only ever
        // speak for a sibling on the story's shared branch, still in flight.
        // A childless issue in such a column (e.g. plain Backlog) has nothing
        // to pull, so it falls through unchanged.
        if (from.ParentPulls && family.ParentPulling(issue, to, statuses)
            && family.SharedBranchSiblingId(issue, statuses) is { } sharedId)
            return new Blocking(FamilyGate.SharedBranchHold(family.KeyOf(sharedId)), BlockedKinds.Family, [sharedId]) { Stuck = false };

        if (SendBackEligible(issue, from, family, statuses, playbook) && sendBackStreak >= claimed.Claims!.StallResumeLimit)
            return new Blocking($"sent back {sendBackStreak} times in a row, at this board's limit of " +
                   $"{claimed.Claims!.StallResumeLimit} - held for a person now, not sent back again", BlockedKinds.Person) { Stuck = true };

        if (playbook?.BriefLimit is { } limit && family.Children(issue.Id).Count == 0 && IssueBrief.Length(issue) > limit)
            return new Blocking($"its brief is {IssueBrief.Length(issue).ToString("N0", CultureInfo.InvariantCulture)} characters, " +
                   $"and this move is spawned on at most {limit.ToString("N0", CultureInfo.InvariantCulture)} - cut it into tasks first", BlockedKinds.Other) { Stuck = true };

        if (repoSourced is { Fold: { } fold }) return new Blocking(fold, BlockedKinds.Other) { Stuck = true };

        // A draft ambition with no row for its move is not missing a playbook:
        // starting it is a person's move into the implementation column.
        if (playbook is null && ShapeStands(issue, from, statuses) && implementation is { } start)
            return new Blocking($"waits for a person to start it - {MoveItInto(start.Name)}", BlockedKinds.Person) { Stuck = true };

        // A heavy row waits while the session window is used past the threshold.
        // Last, so any other reason keeps its own sentence; not stuck, since the
        // window resets by itself.
        if (loop is not null && playbook is not null && usage?.Fold is { } usageFold)
            return new Blocking(usageFold, BlockedKinds.Usage) { Stuck = false };

        return playbook is null
            ? new Blocking(repoSourced is { Trunk: { } trunk }
                ? $"no playbook covers \"{from.Name}\" to \"{to.Name}\" for {An(issue.Type)} - add one to .hatch/playbooks.yaml on {trunk}, or a board-wide one on the Playbooks page"
                : $"no playbook covers \"{from.Name}\" to \"{to.Name}\" for {An(issue.Type)} - add one on the Playbooks page", BlockedKinds.Other) { Stuck = true }
            : new Blocking(null, null) { Stuck = false };
    }

    /// <summary>
    /// Whether moving <paramref name="issue"/> out of the review column into the
    /// merges column is a clear approve hop: pre-approved, a pull request
    /// recorded, no check playbook claiming the move, and the judge saying the
    /// pull request is ready to merge or to be brought current. This is
    /// <see cref="HopKinds.Approve"/>'s whole condition, so
    /// <see cref="HopKind"/> and the review read that tells a project's driver
    /// which rows to approve (<c>ReviewCheckDto.ApproveHop</c>) share one
    /// definition.
    /// </summary>
    public static bool ApprovesMerge(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to, EfHatchPlaybook? playbook,
        List<EfHatchStatus> statuses, int effectivePreApproval,
        IReadOnlyList<EfHatchMergeCheck> verdicts, IReadOnlyList<EfHatchBuildCheck> builds, DateTimeOffset now,
        TrunkOutageMap? fixOutages = null) =>
        Columns.AwaitingReview(statuses)?.Id == from.Id
        && Columns.Advance(statuses, from) is { MergesPullRequest: true }
        && effectivePreApproval == PreApprovalLevels.PreApproved
        && issue.PullRequestUrl is { Length: > 0 }
        && !(to is not null && ChecksInto(issue, from, to, playbook, statuses))
        && MergeWork.Judge(
               issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
               verdicts, builds, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, now,
               pullRequestHeadSince: issue.PullRequestHeadSince, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
               outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number)).Kind is WorkKinds.Merge or WorkKinds.Update;

    /// <summary>
    /// Whether this issue crosses the column it stands in with no session, and
    /// which of <see cref="HopKinds"/> carried it. Asked by the scan, a named
    /// dispatch and the write itself, so the three cannot disagree about what a
    /// hop is.
    /// </summary>
    /// <remarks>
    /// Asked in order: an express issue in a ticked column; an epic still
    /// short of the implementation column, carried on every move right while
    /// it stays short of it, with something filed under it and its own direct
    /// parent a running epic; a story or bug in a ticked column whose parent
    /// is a running epic; a child a ParentPulls column pulls (HA-149); a
    /// childless issue whose brief is over its
    /// playbook's BriefLimit, with <see cref="Columns.SendBack"/> naming a
    /// column strictly left of the one it stands in (HA-394); and last, a
    /// pre-approved issue standing in the review column whose branch
    /// <see cref="MergeWork.Judge"/> would merge or bring current, with a
    /// mergeable column to carry it to (HA-560), unless a check playbook row
    /// already covers that exact move (<see cref="ChecksInto"/> true of the
    /// same <paramref name="to"/> and <paramref name="playbook"/>), in which
    /// case the check's own plain advance carries it instead and this kind
    /// does not fire (HA-1592) - asked last so nothing that is
    /// already one of the first five changes meaning. A top-level epic is
    /// carried by the second arm only on the move that lands it in the
    /// implementation column, so the move off the backlog stays a person's
    /// (HA-1069); a sub-epic whose parent is not a running epic is never carried
    /// by it (HA-202). Beside the merge arm stands the close arm (HA-472): a
    /// pre-approved issue, or one in a project whose CheckApprovesMerge is on,
    /// in review with no pull request and a column to close to, whose children
    /// are all done; or a declared issue (<see cref="NoCode"/>) in review with a
    /// column to close to, carried when it is pre-approved or its project's
    /// NoCodeCloses is on - the merge setting (CheckApprovesMerge) alone never
    /// carries a childless one, and a declared issue with open children still
    /// waits for them. A declared issue has a pull request only where the board
    /// read it as changing no files (<c>POST work/{key}/emptied</c>). The order
    /// matters only where a board ticks both ExpressSkips and ParentPulls on
    /// the same column and an epic stands exactly in the implementation
    /// column - see HA-113's own decision on the overlap. Never on a move that
    /// ends where it starts: a review self-move is never a hop for the first
    /// three, by construction. No arm but <see cref="HopKinds.Approve"/> ever
    /// names a protected column that is the review column's own merge
    /// column: <paramref name="to"/> reaching one there is a check's claim
    /// carrying its verdict, not a hop, so the express, epic, under and
    /// parent arms are withheld from it exactly as they are from a review
    /// self-move - a mid-board protected column elsewhere on the board is
    /// untouched by this and keeps whichever arm already named it.
    /// </remarks>
    public static string? HopKind(
        EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to, FamilyGate family,
        List<EfHatchStatus> statuses, WipSection? wip, FamilyGate.Parent? parent,
        EfHatchPlaybook? playbook, int sendBackStreak, int sendBackStreakLimit, int effectivePreApproval,
        IReadOnlyList<EfHatchMergeCheck> verdicts, IReadOnlyList<EfHatchBuildCheck> builds, DateTimeOffset now,
        EfHatchPlaybook? implementationPlaybook = null, EfHatchStatus? shaping = null, bool designing = false,
        TrunkOutageMap? fixOutages = null)
    {
        // A marked issue waiting to be designed is a session on the design row,
        // never a hop: no arm below may carry it, and no send-back either.
        if (designing) return null;

        // The one carry an ambition's pass allows: a pass that did nothing sends
        // it back to be shaped again (HA-3168). Asked before the pass is ruled out
        // below, and only where the caller says the ambition is not aimed at a
        // question or a change - those are answered, not sent back.
        if (IdleSendBack(issue, from, family, statuses, shaping) is not null) return HopKinds.SendBack;

        // An ambition's pass is a session on the column it stands in, never a
        // hop: no arm below may carry it anywhere.
        if (IsPass(issue, from, to, Columns.Implementation(statuses))) return null;

        // For the review column a protected `to` that differs from `from` can
        // only be the check's own merge column, because Columns.Target
        // self-dispatches review before any protected next column - so this
        // is never the mid-board protected column a board ticks elsewhere.
        var intoCheck = to is { IsProtected: true } && Columns.AwaitingReview(statuses)?.Id == from.Id;
        var crosses = to is not null && to.Id != from.Id && !intoCheck;

        // A stopgap with no cause issue is not carried here: a person approves
        // the plan first (Stopgap). The arms below are unchanged - a story or
        // bug under a running epic still follows its parent.
        if (crosses && effectivePreApproval >= PreApprovalLevels.Express && from.ExpressSkips && !Stopgap.Holds(issue)) return HopKinds.Express;

        if (crosses && wip is not null)
        {
            var hasChildren = family.Children(issue.Id).Count > 0;

            // A sub-epic follows its running parent epic on every move right; a
            // top-level epic is carried only by the move that lands it in the
            // implementation column - the move off the backlog is a person's, and
            // this is the rest of the way (HA-1069).
            if (IssueTypeKinds.RunsChildren(issue.Type, hasChildren) && !Columns.AtOrPastImplementation(statuses, from.Id) && wip.Inside(to!.Id)
                && hasChildren
                && (parent is null
                    ? Columns.AtOrPastImplementation(statuses, to.Id)
                    : parent is { } parentEpic && family.Honours(issue, parentEpic, to) && parentEpic.RunsChildren && Columns.AtOrPastImplementation(statuses, parentEpic.StatusId)))
                return HopKinds.Epic;

            if (IssueTypeKinds.RunsAs(issue.Type, hasChildren) is "story" or "bug" && from.ExpressSkips
                && parent is { } p && family.Honours(issue, p, to) && p.RunsChildren && Columns.AtOrPastImplementation(statuses, p.StatusId))
                return HopKinds.Under;
        }

        if (from.ParentPulls && family.Pulls(issue, to, statuses) && !PullWithheld(issue, from, parent, family, statuses, implementationPlaybook) && !intoCheck)
            return HopKinds.Parent;

        if (SendBackEligible(issue, from, family, statuses, playbook) && sendBackStreak < sendBackStreakLimit)
            return HopKinds.SendBack;

        if (ApprovesMerge(issue, from, to, playbook, statuses, effectivePreApproval, verdicts, builds, now, fixOutages))
            return HopKinds.Approve;

        if (Columns.AwaitingReview(statuses)?.Id == from.Id
            && Columns.Closes(statuses, from) is not null
            && ((effectivePreApproval == PreApprovalLevels.PreApproved || issue.Project!.CheckApprovesMerge) && family.Children(issue.Id).Count > 0 && issue.PullRequestUrl is not { Length: > 0 }
                || NoCode.Declared(issue) && (effectivePreApproval == PreApprovalLevels.PreApproved || issue.Project!.NoCodeCloses))
            && (IssueTypeKinds.RunsChildren(issue.Type, family.Children(issue.Id).Count > 0)
                ? family.EpicFold(issue.Id, statuses) is null
                : family.OpenChildren(issue.Id).Count == 0))
            return HopKinds.Close;

        return null;
    }

    /// <summary>
    /// Whether a column ticked ParentPulls, being asked about a child it could
    /// otherwise pull, holds it back for a session instead. Only the column that
    /// feeds the implementation column (<see cref="Columns.SendBack"/>) ever
    /// does: the analysis that column's playbook runs is what cuts a story into
    /// tasks and plans a task, and a pull skips it. So a story under a running
    /// epic is analysed, not carried (a task under a story was already planned
    /// by that story's own pass); and so is a child whose brief is over the
    /// limit that would send it straight back from the implementation column,
    /// which a pull would only carry it into and out of again. A changelog task
    /// the board filed itself is neither: its brief is written, so it is carried
    /// whatever its parent's type and whatever its brief's length. Every other
    /// ParentPulls column pulls as it always has.
    /// </summary>
    private static bool PullWithheld(
        EfHatchIssue issue, EfHatchStatus from, FamilyGate.Parent? parent, FamilyGate family,
        List<EfHatchStatus> statuses, EfHatchPlaybook? implementationPlaybook)
    {
        if (Columns.SendBack(statuses)?.Id != from.Id) return false;
        if (family.IsChangelogTask(issue.Id)) return false;
        if (parent is { RunsChildren: true }) return true;

        return Columns.Implementation(statuses) is { } implementation
            && SendBackEligible(issue, implementation, family, statuses, implementationPlaybook);
    }

    /// <summary>
    /// The playbook the implementation column's own move would run for this
    /// issue - the one whose <see cref="EfHatchPlaybook.BriefLimit"/>
    /// <see cref="SendBackEligible"/> reads once the issue stands there. Null
    /// where the board has no implementation column, or nothing covers it.
    /// </summary>
    public static EfHatchPlaybook? ImplementationPlaybook(
        List<EfHatchPlaybook> playbooks, List<EfHatchStatus> statuses, EfHatchIssue issue, FamilyGate family) =>
        Columns.Implementation(statuses) is { } implementation && Columns.Target(statuses, implementation) is { } onward
            ? Match(playbooks, implementation.Id, onward.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId)
            : null;

    /// <summary>
    /// Whether this issue, standing in <paramref name="from"/>, is the one
    /// case <see cref="HopKind"/> and <see cref="Blocked"/> must agree on
    /// exactly: a childless issue whose brief is over its playbook's
    /// <see cref="EfHatchPlaybook.BriefLimit"/>, with <see cref="Columns.SendBack"/>
    /// naming a column strictly left of the one it stands in (HA-394). Neither
    /// caller asks this on its own, so the two cannot drift onto different
    /// issues as this ticket's send-back limit is checked against it.
    /// </summary>
    private static bool SendBackEligible(
        EfHatchIssue issue, EfHatchStatus from, FamilyGate family,
        List<EfHatchStatus> statuses, EfHatchPlaybook? playbook)
    {
        if (playbook?.BriefLimit is not { } limit) return false;
        if (family.Children(issue.Id).Count != 0) return false;
        if (IssueBrief.Length(issue) <= limit) return false;
        if (Columns.SendBack(statuses) is not { } sendBack) return false;

        var board = Columns.Board(statuses);
        return board.FindIndex(s => s.Id == sendBack.Id) < board.FindIndex(s => s.Id == from.Id);
    }

    /// <summary>
    /// The column the board may carry an ambition back to for shaping: the one
    /// the shaping row names, when it is not protected (no hop moves a ticket into
    /// one), not terminal, not deferred, and strictly left of the implementation
    /// column. Null for any other, and for none.
    /// </summary>
    public static EfHatchStatus? SendBackColumn(EfHatchStatus? shaping, List<EfHatchStatus> statuses) =>
        shaping is { IsProtected: false, IsTerminal: false, IsDeferred: false }
        && Columns.Implementation(statuses) is not null
        && !Columns.AtOrPastImplementation(statuses, shaping.Id)
            ? shaping
            : null;

    /// <summary>
    /// The column an ambition's last pass sends it back to, or null where it is
    /// not sent back (HA-3168). Non-null only for an ambition whose pass stands,
    /// whose last pass did nothing with room for another epic
    /// (<see cref="FamilyGate.IdlePass"/>), and where <paramref name="shaping"/>
    /// is a column <see cref="SendBackColumn"/> accepts. Any other case is
    /// HA-3167's hold for a person. Neither the brief-length rule
    /// (<see cref="SendBackEligible"/>) nor the send-back streak is read: a second
    /// hop needs a person's start in between, because the hop's own event is newer
    /// than the pass, so that pass is no longer the settled one.
    /// </summary>
    public static EfHatchStatus? IdleSendBack(
        EfHatchIssue issue, EfHatchStatus from, FamilyGate family, List<EfHatchStatus> statuses, EfHatchStatus? shaping)
    {
        if (!PassStands(issue, from, Columns.Implementation(statuses))) return null;
        if (SendBackColumn(shaping, statuses) is not { } column) return null;

        return family.IdlePass(issue.Id, issue.WipLimit, statuses) is null ? null : column;
    }

    /// <summary>
    /// A type with its article, because "a epic" in a sentence a person reads
    /// at a terminal is a typo they have to look past. The four types are
    /// enough for the crude rule to be the right one.
    /// </summary>
    private static string An(string type) =>
        "aeiou".Contains(char.ToLowerInvariant(type[0])) ? $"an {type}" : $"a {type}";

    /// <summary>
    /// A repo-sourced project's own resolution, independent of any issue or
    /// transition: its primary repository, that repository's trunk, and the
    /// <c>.hatch/playbooks.yaml</c> copy read off it. The first element is
    /// null for a project without the setting on - today's path - and
    /// otherwise doubles as the fold <see cref="Blocked"/> needs, whether or
    /// not a good copy was found. The second element is the copy's own rows,
    /// resolved into the same transient, never-persisted shape a candidate
    /// list hands to <see cref="Match"/> - empty wherever the first element
    /// folds every move, and empty too for a good copy that simply names
    /// nothing of its own (<c>playbooks: []</c>).
    /// </summary>
    private static async Task<(RepoSourcedPlaybooks? RepoSourced, IReadOnlyList<EfHatchPlaybook> Rows, PlaybookFileReference? File)> ResolveRepoSourcedAsync(
        HatchContext db, EfHatchProject project, CancellationToken ct)
    {
        if (!project.RepoSourced) return (null, [], null);

        var primary = project.Repositories.OrderBy(r => r.SortOrder).FirstOrDefault();
        if (primary is null)
            return (new RepoSourcedPlaybooks(
                $"{project.Key} is repo-sourced but is bound to no repository - bind one on the Projects page", null), [], null);

        string trunk;
        if (primary.BaseBranch is { Length: > 0 } baseBranch)
        {
            trunk = baseBranch;
        }
        else
        {
            var trunks = await db.PlaybookFiles.AsNoTracking()
                .Where(f => f.Canonical == primary.Canonical)
                .Select(f => f.Trunk)
                .Distinct()
                .ToListAsync(ct);

            if (trunks.Count != 1)
                return (new RepoSourcedPlaybooks(
                    $"{project.Key} names no base branch and more than one .hatch/playbooks.yaml trunk exists " +
                    $"for {primary.Canonical} - set the base branch on the Projects page", null), [], null);

            trunk = trunks[0];
        }

        var file = await db.PlaybookFiles.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Canonical == primary.Canonical && f.Trunk == trunk, ct);

        if (file is null)
            return (new RepoSourcedPlaybooks(
                $"no runner has read .hatch/playbooks.yaml on {trunk} of {primary.Remote} yet", null), [], null);

        if (file.State == EfHatchPlaybookFile.AbsentState)
            return (new RepoSourcedPlaybooks($".hatch/playbooks.yaml is missing on {trunk} at {file.Sha}", null), [], null);

        if (file.State == EfHatchPlaybookFile.InvalidState)
            return (new RepoSourcedPlaybooks($"{file.Problem} - fix it on the trunk", null), [], null);

        var rows = EfHatchPlaybookFile.ReadRows(file.Rows)
            .Select((row, i) => new EfHatchPlaybook
            {
                Id = i - 1_000_000_000,
                ProjectId = project.Id,
                Project = null,
                FromStatusId = row.FromStatusId,
                ToStatusId = row.ToStatusId,
                Types = string.Join(",", row.Types),
                Shape = row.Shape,
                Prompt = row.Prompt,
                Model = row.Model,
                Effort = row.Effort,
                Budget = row.Budget,
                BriefLimit = row.BriefLimit,
                QuietLimitSeconds = row.QuietLimitSeconds,
                MaxRunSeconds = row.MaxRunSeconds,
                LocalModel = row.LocalModel,
                DeniedTools = EfHatchPlaybook.WriteDeniedTools(row.DeniedTools),
                IsCheck = row.IsCheck,
                CreatedAt = file.CheckedAt,
                UpdatedAt = file.CheckedAt,
            })
            .ToList();

        return (new RepoSourcedPlaybooks(null, trunk), rows, new PlaybookFileReference(PlaybookFile.Path, file.Canonical, trunk, file.Sha, file.Hash!));
    }

    /// <summary>
    /// What the project's bound repositories declare in
    /// <c>.hatch/dependencies.json</c>, read off the copies runners have
    /// reported. A repository's trunk is its base branch, else the one trunk
    /// the reported rows hold for it; none or several reads as unread and the
    /// repository is skipped, as is one whose file is absent. An invalid file
    /// answers at once with its own sentence: what it would have asked of a
    /// runner is not known.
    /// </summary>
    public async Task<DependencyRequirement> DependencyRequirementAsync(EfHatchProject project, CancellationToken ct)
    {
        var repositories = project.Repositories.OrderBy(r => r.SortOrder).ToList();
        if (repositories.Count == 0) return new DependencyRequirement(null, []);

        var canonicals = repositories.Select(r => r.Canonical).Distinct().ToList();
        var files = await db.DependencyFiles.AsNoTracking()
            .Where(f => canonicals.Contains(f.Canonical))
            .ToListAsync(ct);

        return DependencyRequirement.From(repositories.Select(r => (r.Canonical, r.BaseBranch)).ToList(), files);
    }

    /// <summary>
    /// The playbook that speaks for this move. A row naming the issue's own
    /// project beats a row naming every project, whatever either names for
    /// type or shape; only once that is settled does a row naming the issue's
    /// type beat a row naming only its shape, which beats a bare row naming
    /// neither, and ties go to the older row - so adding a specific rule never
    /// requires editing the general one.
    /// </summary>
    /// <remarks>
    /// One dispatch, not a loop over a pass's worth of candidates, so
    /// <see cref="ResolveRepoSourcedAsync"/> is asked fresh rather than
    /// through a cache - and for the same reason, a repo-sourced project's
    /// own table rows are excluded from the query itself rather than
    /// filtered afterward, so one can never be loaded as a candidate here
    /// even if one somehow exists on the table.
    /// </remarks>
    public async Task<PlaybookMatch?> MatchAsync(int from, int to, string type, bool isParent, int projectId, CancellationToken ct) =>
        (await MatcherAsync(from, to, [projectId], ct)).Match(type, isParent, projectId);

    /// <summary>
    /// <see cref="MatchAsync"/> for a pass's worth of cards on one edge: the projects' own rows
    /// (with their repositories) and the edge's playbooks are read once, each repo-sourced
    /// project is resolved once, and the answer for a card is then arithmetic - the same
    /// <see cref="Match"/> and <see cref="SourceOf"/> <see cref="MatchAsync"/> runs, which is
    /// built on this, so the two cannot drift. A project that is repo-sourced keeps its file
    /// rows beside the table rows that name no project, as <see cref="ReadRowsAsync"/> does.
    /// </summary>
    public async Task<PlaybookMatcher> MatcherAsync(int from, int to, IReadOnlyCollection<int> projectIds, CancellationToken ct)
    {
        var wanted = projectIds.Distinct().ToList();
        var projects = (await db.Projects.AsNoTracking()
                .Include(p => p.Repositories)
                .Where(p => wanted.Contains(p.Id))
                .ToListAsync(ct))
            .ToDictionary(p => p.Id);

        var tableRows = await db.Playbooks.AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .Include(p => p.Project)
            .Where(p => p.FromStatusId == from && p.ToStatusId == to)
            .ToListAsync(ct);

        var byProject = new Dictionary<int, (List<EfHatchPlaybook> Rows, PlaybookFileReference? File)>();
        foreach (var id in wanted)
        {
            if (!projects.TryGetValue(id, out var project))
            {
                byProject[id] = (tableRows, null);
                continue;
            }

            var (repoSourced, fileRows, file) = await ResolveRepoSourcedAsync(db, project, ct);
            byProject[id] = (
                fileRows.Concat(repoSourced is not null ? tableRows.Where(p => p.ProjectId == null) : tableRows).ToList(),
                file);
        }

        return new PlaybookMatcher(from, to, byProject);
    }

    /// <summary>
    /// <see cref="MatchAsync"/>'s read for the answering row: the flagged row on
    /// the edge from a column to itself, which is the only edge it is seeded on.
    /// Null where nothing flagged covers the type.
    /// </summary>
    public async Task<PlaybookMatch?> MatchAnsweringAsync(int column, string type, bool isParent, int projectId, CancellationToken ct)
    {
        var (rows, file) = await ReadRowsAsync(column, column, projectId, ct);
        var playbook = MatchAnswering(rows, column, type, isParent, projectId);
        return new PlaybookMatch(playbook, SourceOf(playbook), file);
    }

    /// <summary>
    /// <see cref="MatchAnsweringAsync"/>'s twin for the row that works out a
    /// change: the flagged row on the edge from a column to itself.
    /// </summary>
    public async Task<PlaybookMatch?> MatchWorkingOutAsync(int column, string type, bool isParent, int projectId, CancellationToken ct)
    {
        var (rows, file) = await ReadRowsAsync(column, column, projectId, ct);
        var playbook = MatchWorkingOut(rows, column, type, isParent, projectId);
        return new PlaybookMatch(playbook, SourceOf(playbook), file);
    }

    /// <summary>
    /// <see cref="MatchWorkingOutAsync"/>'s twin for the row that shapes a draft
    /// ambition: the flagged row on the edge from one column to the next.
    /// </summary>
    public async Task<PlaybookMatch?> MatchShapingAsync(int from, int to, string type, bool isParent, int projectId, CancellationToken ct)
    {
        var (rows, file) = await ReadRowsAsync(from, to, projectId, ct);
        var playbook = MatchShaping(rows, from, to, type, isParent, projectId);
        return new PlaybookMatch(playbook, SourceOf(playbook), file);
    }

    /// <summary>
    /// <see cref="MatchShapingAsync"/>'s twin for the row that designs a marked
    /// issue: the flagged row on the edge from one column to the next.
    /// </summary>
    public async Task<PlaybookMatch?> MatchDesigningAsync(int from, int to, string type, bool isParent, int projectId, CancellationToken ct)
    {
        var (rows, file) = await ReadRowsAsync(from, to, projectId, ct);
        var playbook = MatchDesigning(rows, from, to, type, isParent, projectId);
        return new PlaybookMatch(playbook, SourceOf(playbook), file);
    }

    /// <summary>
    /// The rows <see cref="MatchAsync"/>, <see cref="MatchAnsweringAsync"/>,
    /// <see cref="MatchWorkingOutAsync"/> and <see cref="MatchShapingAsync"/>
    /// choose among: the project's file rows, then the table's rows for the edge.
    /// </summary>
    private async Task<(List<EfHatchPlaybook> Rows, PlaybookFileReference? File)> ReadRowsAsync(int from, int to, int projectId, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking()
            .Include(p => p.Repositories)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct);

        var (repoSourced, fileRows, file) = project is null
            ? ((RepoSourcedPlaybooks?)null, (IReadOnlyList<EfHatchPlaybook>)[], (PlaybookFileReference?)null)
            : await ResolveRepoSourcedAsync(db, project, ct);

        var query = db.Playbooks.AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .Include(p => p.Project)
            .Where(p => p.FromStatusId == from && p.ToStatusId == to);

        if (repoSourced is not null) query = query.Where(p => p.ProjectId == null);

        var tableRows = await query.ToListAsync(ct);

        return (fileRows.Concat(tableRows).ToList(), file);
    }

    /// <summary>
    /// The playbooks <see cref="Match"/> and its siblings choose among for
    /// <paramref name="project"/>, from <paramref name="load"/> rather than a
    /// query of its own - the same rows <see cref="FoldAsync"/>'s own
    /// <c>ResolveRepoSourcedOnceAsync</c> builds, resolved once per distinct
    /// project a caller meets rather than once per candidate (HA-2797, for
    /// <see cref="AttentionReviews"/>'s own per-card match).
    /// </summary>
    public async Task<List<EfHatchPlaybook>> PlaybooksForAsync(ScanLoad load, EfHatchProject project, CancellationToken ct)
    {
        var (repoSourced, fileRows, _) = await ResolveRepoSourcedAsync(db, project, ct);
        return repoSourced is null
            ? load.Playbooks
            : fileRows.Concat(load.Playbooks.Where(p => p.ProjectId == null)).ToList();
    }

    /// <summary>
    /// The playbook a claim names: a table row by its id, or a repo-sourced
    /// project's file row by the transient id <see cref="ResolveRepoSourcedAsync"/>
    /// gave it - always negative. Null for an id that is neither.
    /// </summary>
    /// <remarks>
    /// A table row is looked up by id alone, with no project filter - the same
    /// as the claim's check has always been. A file row is resolved under the
    /// issue's own project, so a negative id is null for a project that is not
    /// repo-sourced, and for a position that project's own file does not have.
    /// </remarks>
    public async Task<EfHatchPlaybook?> ClaimPlaybookAsync(int projectId, int id, CancellationToken ct)
    {
        if (id > 0) return await db.Playbooks.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (id == 0) return null;

        var project = await db.Projects.AsNoTracking()
            .Include(p => p.Repositories)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return null;

        var (_, rows, _) = await ResolveRepoSourcedAsync(db, project, ct);
        return rows.FirstOrDefault(r => r.Id == id);
    }

    /// <summary>
    /// <see cref="ImplementationPlaybook"/> for one issue, read the way
    /// <see cref="MatchAsync"/> reads a playbook, and only asked where a parent
    /// pull could ever consult it: out of a ParentPulls column.
    /// </summary>
    public async Task<EfHatchPlaybook?> ImplementationPlaybookAsync(
        List<EfHatchStatus> statuses, EfHatchStatus from, EfHatchIssue issue, FamilyGate family, CancellationToken ct) =>
        from.ParentPulls && Columns.Implementation(statuses) is { } implementation && Columns.Target(statuses, implementation) is { } onward
            ? (await MatchAsync(implementation.Id, onward.Id, issue.Type, family.Children(issue.Id).Count > 0, issue.ProjectId, ct))?.Playbook
            : null;

    /// <summary>
    /// The layer a matched row came from, decided from the row itself rather
    /// than from which query produced it: a transient id inside
    /// <see cref="ResolveRepoSourcedAsync"/>'s range is a file row, a real id
    /// naming a project is today's own-project-row case, and anything else is
    /// the board. Null only where there is no row to speak of at all.
    /// </summary>
    internal static string? SourceOf(EfHatchPlaybook? playbook) => playbook switch
    {
        null => null,
        { Id: < 0 } => "file",
        { ProjectId: not null } => "project",
        _ => "board",
    };

    /// <summary>
    /// The same rule against rows already in hand, which is how a scan matches
    /// a whole board's worth of transitions without a query a row. The matrix
    /// is small enough to read whole and the tie-break is arithmetic. A row that
    /// <see cref="EfHatchPlaybook.AnswersQuestions"/>, <see cref="EfHatchPlaybook.WorksOutChanges"/>
    /// <see cref="EfHatchPlaybook.ShapesAmbition"/>, <see cref="EfHatchPlaybook.Designs"/> or <see cref="EfHatchPlaybook.Splits"/> is never returned: it is
    /// reached by name, not by matching, and an operator who leaves its types
    /// empty must not have it cover everything.
    /// </summary>
    public static EfHatchPlaybook? Match(List<EfHatchPlaybook> playbooks, int from, int to, string type, bool isParent, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits && p.FromStatusId == from && p.ToStatusId == to && p.Covers(type, isParent)
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The mirror of <see cref="Match"/> for the row an ambition's question is
    /// answered by: only rows that <see cref="EfHatchPlaybook.AnswersQuestions"/>,
    /// on the edge from <paramref name="column"/> to itself, with the same
    /// tie-break. Null where the board has none, and the ambition runs its pass
    /// as it always has.
    /// </summary>
    public static EfHatchPlaybook? MatchAnswering(List<EfHatchPlaybook> playbooks, int column, string type, bool isParent, int projectId) =>
        playbooks
            .Where(p => p.AnswersQuestions && p.FromStatusId == column && p.ToStatusId == column && p.Covers(type, isParent)
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The mirror of <see cref="MatchAnswering"/> for the row that works out an
    /// ambition's change: only rows that <see cref="EfHatchPlaybook.WorksOutChanges"/>,
    /// on the edge from <paramref name="column"/> to itself, with the same
    /// tie-break. Null where the board has none, and the ambition runs as it
    /// always has.
    /// </summary>
    public static EfHatchPlaybook? MatchWorkingOut(List<EfHatchPlaybook> playbooks, int column, string type, bool isParent, int projectId) =>
        playbooks
            .Where(p => p.WorksOutChanges && p.FromStatusId == column && p.ToStatusId == column && p.Covers(type, isParent)
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The mirror of <see cref="MatchAnswering"/> for the row that shapes a draft
    /// ambition: only rows that <see cref="EfHatchPlaybook.ShapesAmbition"/>, on
    /// the edge from <paramref name="from"/> to <paramref name="to"/>, with the
    /// same tie-break. It covers an ambition and nothing else, so a flagged row
    /// with its types left empty never reaches an epic, a story, a task or a bug.
    /// Null where the board has none.
    /// </summary>
    public static EfHatchPlaybook? MatchShaping(List<EfHatchPlaybook> playbooks, int from, int to, string type, bool isParent, int projectId) =>
        type != "ambition" ? null : playbooks
            .Where(p => p.ShapesAmbition && p.FromStatusId == from && p.ToStatusId == to && p.Covers(type, isParent)
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The mirror of <see cref="MatchShaping"/> for the row that designs a ticket
    /// before it is broken down: only rows that <see cref="EfHatchPlaybook.Designs"/>,
    /// on the edge from <paramref name="from"/> to <paramref name="to"/>, covering
    /// the type and shape, with the same tie-break. No type is refused, since any
    /// ticket may be marked for design. Null where the board has none.
    /// </summary>
    public static EfHatchPlaybook? MatchDesigning(List<EfHatchPlaybook> playbooks, int from, int to, string type, bool isParent, int projectId) =>
        playbooks
            .Where(p => p.Designs && p.FromStatusId == from && p.ToStatusId == to && p.Covers(type, isParent)
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The row a draft ambition takes, where <see cref="ShapeStands"/> is true:
    /// the shaping row for its move or none at all, never what
    /// <see cref="Match"/> found. An unflagged row covers every type when its
    /// types are left empty, an ambition included, but a draft is shaped by
    /// the flagged row and started by a person, so no other row is aimed at it.
    /// Null here reads as "waits for a person to start it" in
    /// <see cref="Blocked"/>. Any other issue keeps <paramref name="matched"/>.
    /// The one rule the scan, a named dispatch and the hop write all apply.
    /// A draft with <see cref="NothingToShape"/> takes none.
    /// </summary>
    public static EfHatchPlaybook? DraftRow(
        EfHatchPlaybook? matched, List<EfHatchPlaybook> playbooks, EfHatchIssue issue,
        EfHatchStatus from, int to, List<EfHatchStatus> statuses, bool isParent) =>
        !ShapeStands(issue, from, statuses) ? matched
        : NothingToShape(issue.CreatedBy, issue.StartedAt) ? null
        : MatchShaping(playbooks, from.Id, to, issue.Type, isParent, issue.ProjectId);

    /// <summary>
    /// Whether an ambition is one a climb filed and nobody has started yet. The board files it with its
    /// capabilities already on it, so no shaping row is aimed at it, even where it stands in the column that
    /// shapes. That is where a marked one waits once it is designed. Once it has been started it is shaped
    /// again like any other. Only a climb files an ambition as <see cref="ReflectionCadenceJob.Actor"/>.
    /// </summary>
    public static bool NothingToShape(string createdBy, DateTimeOffset? startedAt) =>
        createdBy == ReflectionCadenceJob.Actor && startedAt is null;

    /// <summary>
    /// The row a marked, undesigned issue takes in the design column, where
    /// <see cref="DesignStands"/> is true: the designing row for its move. The
    /// ordinary row sits on the same edge, and <see cref="Match"/> never returns
    /// a designing row, so this is the only way one is aimed at an issue. Any
    /// other issue keeps <paramref name="matched"/>. The one rule the scan, a
    /// named dispatch and the hop write all apply.
    /// </summary>
    public static EfHatchPlaybook? DesignRow(
        EfHatchPlaybook? matched, List<EfHatchPlaybook> playbooks, EfHatchIssue issue,
        EfHatchStatus from, int to, List<EfHatchStatus> statuses, bool isParent, EfHatchStatus? designing) =>
        DesignStands(issue, from, statuses, designing)
            ? MatchDesigning(playbooks, from.Id, to, issue.Type, isParent, issue.ProjectId)
            : matched;

    /// <summary>
    /// <see cref="DesignRow"/> for a caller holding a <see cref="PlaybookMatch"/>
    /// rather than the rows: <paramref name="designing"/> says the design row
    /// stands, and the match is its own lookup's.
    /// </summary>
    public async Task<(PlaybookMatch? Match, bool Designing)> SettleDesignAsync(
        PlaybookMatch? matched, EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to,
        List<EfHatchStatus> statuses, bool isParent, EfHatchStatus? designingColumn, CancellationToken ct)
    {
        if (to is null || !DesignStands(issue, from, statuses, designingColumn)) return (matched, false);
        var designingMatch = await MatchDesigningAsync(from.Id, to.Id, issue.Type, isParent, issue.ProjectId, ct);
        return (designingMatch, designingMatch?.Playbook is not null);
    }

    /// <summary>
    /// <see cref="DraftRow"/> for a caller holding a <see cref="PlaybookMatch"/>
    /// rather than the rows: a draft is matched by the shaping row's own lookup
    /// or by none, and <paramref name="shaping"/> says it was the shaping row.
    /// </summary>
    public async Task<(PlaybookMatch? Match, bool Shaping)> SettleDraftAsync(
        PlaybookMatch? matched, EfHatchIssue issue, EfHatchStatus from, EfHatchStatus? to,
        List<EfHatchStatus> statuses, bool isParent, CancellationToken ct)
    {
        if (to is null || !ShapeStands(issue, from, statuses)) return (matched, false);
        if (NothingToShape(issue.CreatedBy, issue.StartedAt)) return (null, false);
        var shapingMatch = await MatchShapingAsync(from.Id, to.Id, issue.Type, isParent, issue.ProjectId, ct);
        return (shapingMatch, shapingMatch?.Playbook is not null);
    }

    /// <summary>
    /// The row that splits a marked ticket: only rows that <see cref="EfHatchPlaybook.Splits"/> and cover the type,
    /// with the tie-break <see cref="MatchDesigning"/> takes. A split runs wherever the ticket stands, so the row's
    /// from and to columns are never read, and a marked ticket has no children, so it is matched as a leaf.
    /// Null where the board has none.
    /// </summary>
    public static EfHatchPlaybook? MatchSplitting(List<EfHatchPlaybook> playbooks, string type, int projectId) =>
        playbooks
            .Where(p => p.Splits && p.Covers(type, false) && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// <see cref="MatchSplitting"/> for a caller holding no rows, read as <see cref="DesigningColumnAsync"/>
    /// reads its own. Asked only for a marked ticket.
    /// </summary>
    public async Task<PlaybookMatch> MatchSplittingAsync(EfHatchProject project, string type, CancellationToken ct)
    {
        var (repoSourced, fileRows, file) = await ResolveRepoSourcedAsync(db, project, ct);

        var query = db.Playbooks.AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .Include(p => p.Project)
            .Where(p => p.Splits);
        if (repoSourced is not null) query = query.Where(p => p.ProjectId == null);

        var playbook = MatchSplitting(fileRows.Concat(await query.ToListAsync(ct)).ToList(), type, project.Id);
        return new PlaybookMatch(playbook, SourceOf(playbook), file);
    }

    /// <summary>
    /// The playbook that would run a reflection for this project, out of rows
    /// with no from/to to pin since filing is not a transition. Shape
    /// (<see cref="EfHatchPlaybook.Covers"/>'s <c>isParent</c> half) is not
    /// checked - the same guard <c>SeedReflectionPlaybook</c>'s migration
    /// takes, since a reflection may be filed as a leaf or a parent. Null when
    /// nothing covers it.
    /// </summary>
    public static EfHatchPlaybook? MatchReflection(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("reflection"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The playbook that would run a brainstorm for this project - the ranking
    /// a brainstorm will be filed under. The same body as
    /// <see cref="MatchReflection"/> with the brainstorm type in its place:
    /// no from/to to pin since filing is not a transition, and shape not
    /// checked. Null when nothing covers it.
    /// </summary>
    public static EfHatchPlaybook? MatchBrainstorm(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("brainstorm"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The playbook that would run a screening for this project - the row a
    /// screening is filed under. The same body as <see cref="MatchBrainstorm"/>
    /// with the screening type in its place. Null when nothing covers it.
    /// </summary>
    public static EfHatchPlaybook? MatchScreening(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("screening"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The playbook that would run a shaping for this project - the row a
    /// shaping is filed under. The same body as <see cref="MatchBrainstorm"/>
    /// with the shaping type in its place. Null when nothing covers it. Not
    /// <see cref="MatchShapingAsync"/>, which finds the row that shapes an ambition.
    /// </summary>
    public static EfHatchPlaybook? MatchAreaShaping(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("shaping"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The playbook a weave press files its epic into the column of: the row
    /// covering <c>epic</c> whose from-column sits leftmost on the board, since
    /// that is where an epic is born. Ties on the column break as
    /// <see cref="MatchReflection"/> ranks them. Shape is not checked, for the
    /// same reason. Callers load <see cref="EfHatchPlaybook.FromStatus"/> and
    /// read <see cref="EfHatchPlaybook.FromStatusId"/> off the row. Null when
    /// nothing covers it.
    /// </summary>
    public static EfHatchPlaybook? MatchWeave(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition && !p.Designs && !p.Splits
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("epic"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderBy(p => p.FromStatus!.SortOrder)
            .ThenByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The playbook row a shaping press files its draft ambition into the
    /// from-column of: the rows that <see cref="EfHatchPlaybook.ShapesAmbition"/>
    /// and cover <c>ambition</c> (types left empty, or naming it), on this
    /// project or the board. A project's own row comes first, then the more
    /// specific, then the lower id - as <see cref="MatchShaping"/> ranks them.
    /// No edge is pinned, since filing is not a transition, and shape is not
    /// checked, as <see cref="MatchWeave"/> does not. Null where none.
    /// </summary>
    public static EfHatchPlaybook? MatchShapingPress(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => p.ShapesAmbition
                        && (p.Types.Length == 0 || EfHatchPlaybook.SplitTypes(p.Types).Contains("ambition"))
                        && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The column an ambition is shaped in: the from-column of the row
    /// <see cref="MatchShapingPress"/> picks. Null where no row shapes ambitions.
    /// </summary>
    public static EfHatchStatus? ShapingColumn(List<EfHatchPlaybook> playbooks, List<EfHatchStatus> statuses, int projectId) =>
        MatchShapingPress(playbooks, projectId) is { } row ? statuses.FirstOrDefault(s => s.Id == row.FromStatusId) : null;

    /// <summary>
    /// <see cref="ShapingColumn"/> for a caller holding no rows: a repo-sourced
    /// project's file rows, then the table's shaping rows - only the board's own
    /// for such a project, as <see cref="MatcherAsync"/> reads them.
    /// </summary>
    public async Task<EfHatchStatus?> ShapingColumnAsync(EfHatchProject project, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        var (repoSourced, fileRows, _) = await ResolveRepoSourcedAsync(db, project, ct);

        var query = db.Playbooks.AsNoTracking().Where(p => p.ShapesAmbition);
        if (repoSourced is not null) query = query.Where(p => p.ProjectId == null);

        return ShapingColumn(fileRows.Concat(await query.ToListAsync(ct)).ToList(), statuses, project.Id);
    }

    /// <summary>
    /// The playbooks <see cref="LadderChecks.Check"/> weighs a ladder's
    /// coverage against: a repo-sourced project's file rows beside the
    /// board-wide and the project's own table rows, read as
    /// <see cref="ShapingColumnAsync"/> reads its own. <paramref name="project"/>
    /// is loaded with <c>Include(Repositories)</c>, as <see cref="ResolveRepoSourcedAsync"/>
    /// needs.
    /// </summary>
    /// <remarks>
    /// A file row carries no <see cref="EfHatchPlaybook.FromStatus"/> -
    /// <see cref="ResolveRepoSourcedAsync"/> builds it without one - but
    /// <see cref="MatchWeave"/> reads <c>FromStatus.SortOrder</c> to find the
    /// leftmost column covering an epic, so it is set here from the live
    /// statuses before the row is handed to a check. No existing caller of
    /// <see cref="ResolveRepoSourcedAsync"/> combines a file row with
    /// <see cref="MatchWeave"/> this way.
    /// </remarks>
    public Task<List<EfHatchPlaybook>> PlaybooksForLadderAsync(EfHatchProject project, CancellationToken ct) =>
        PlaybooksForLadderAsync(db, project, ct);

    /// <summary><see cref="PlaybooksForLadderAsync(EfHatchProject, CancellationToken)"/> for a caller holding a context and no dispatcher.</summary>
    public static async Task<List<EfHatchPlaybook>> PlaybooksForLadderAsync(HatchContext db, EfHatchProject project, CancellationToken ct)
    {
        var (repoSourced, fileRows, _) = await ResolveRepoSourcedAsync(db, project, ct);

        IQueryable<EfHatchPlaybook> query = db.Playbooks.AsNoTracking().Include(p => p.FromStatus);
        if (repoSourced is not null) query = query.Where(p => p.ProjectId == null);

        var tableRows = await query.ToListAsync(ct);
        if (fileRows.Count == 0) return tableRows;

        var statuses = await db.Statuses.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        foreach (var row in fileRows)
        {
            if (statuses.TryGetValue(row.FromStatusId, out var status)) row.FromStatus = status;
        }

        return fileRows.Concat(tableRows).ToList();
    }

    /// <summary>
    /// The row that designs, as <see cref="MatchShapingPress"/> finds the row that
    /// shapes: the rows that <see cref="EfHatchPlaybook.Designs"/> on this project
    /// or the board, a project's own first, then the more specific, then the
    /// lower id. No edge and no type is pinned, since any ticket may be marked.
    /// Null where none.
    /// </summary>
    public static EfHatchPlaybook? MatchDesigningPress(List<EfHatchPlaybook> playbooks, int projectId) =>
        playbooks
            .Where(p => p.Designs && (p.ProjectId == null || p.ProjectId == projectId))
            .OrderByDescending(p => p.ProjectId is not null)
            .ThenByDescending(p => p.Specificity)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// The column a marked issue is designed in: the from-column of the row
    /// <see cref="MatchDesigningPress"/> picks. Null where no row designs.
    /// </summary>
    public static EfHatchStatus? DesigningColumn(List<EfHatchPlaybook> playbooks, List<EfHatchStatus> statuses, int projectId) =>
        MatchDesigningPress(playbooks, projectId) is { } row ? statuses.FirstOrDefault(s => s.Id == row.FromStatusId) : null;

    /// <summary>
    /// <see cref="DesigningColumn"/> for a caller holding no rows, read as
    /// <see cref="ShapingColumnAsync"/> reads its own.
    /// </summary>
    public async Task<EfHatchStatus?> DesigningColumnAsync(EfHatchProject project, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        var (repoSourced, fileRows, _) = await ResolveRepoSourcedAsync(db, project, ct);

        var query = db.Playbooks.AsNoTracking().Where(p => p.Designs);
        if (repoSourced is not null) query = query.Where(p => p.ProjectId == null);

        return DesigningColumn(fileRows.Concat(await query.ToListAsync(ct)).ToList(), statuses, project.Id);
    }

    // ---- Dates ----

    /// <summary>
    /// Whether the issue is still waiting for its ready date, by the board's
    /// rule: workable from the start of the day it names, whatever hour was
    /// set, in the caller's zone.
    /// </summary>
    internal static bool IsWaiting(EfHatchIssue issue, long today, int offsetMinutes) =>
        IsWaiting(issue.ReadyAt, issue.ReadyAtHasTime, today, offsetMinutes);

    /// <summary>The same rule, for a read that holds the two columns and not the row.</summary>
    internal static bool IsWaiting(DateTimeOffset? readyAt, bool hasTime, long today, int offsetMinutes)
    {
        if (readyAt is not { } ready) return false;

        // A bare date is read in UTC, where its components are the ones that
        // were typed; an instant is read in the caller's zone, where the hour
        // somebody meant is the hour they meant. IssueMoment.cs holds the other
        // half of this contract.
        var day = hasTime ? DayNumber(ready, offsetMinutes) : DayNumber(ready, 0);
        return day > today;
    }

    internal static long DayNumber(DateTimeOffset at, int offsetMinutes) =>
        (long)Math.Floor((at.ToUnixTimeSeconds() + (offsetMinutes * 60L)) / 86_400.0);

    // ---- Loading ----

    public Task<List<EfHatchStatus>> OrderedStatusesAsync(CancellationToken ct) =>
        db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

    // ---- Which checkout the caller holds ----

    /// <summary>
    /// Whether a caller's declared repositories give it a checkout of a
    /// project's: the project's own repositories matched against the
    /// caller's, or - for a project that binds none - whatever a standing
    /// checkout already means. One rule, shared by <see cref="WorkController.GetReview"/>'s
    /// own eligibility and <see cref="Runners.DriversAsync"/>'s election, so
    /// the two can never disagree about which projects a runner can act on.
    /// </summary>
    public static bool HoldsCheckout(ICollection<EfHatchProjectRepository> bound, RepositoryDeclaration repos) =>
        bound.Count == 0 ? repos.Standing : bound.Any(r => repos.Match(r.Canonical) is not null);
}

/// <summary>
/// A repo-sourced project's own resolution - see
/// <see cref="Dispatch.ResolveRepoSourcedAsync"/>. Non-null means the
/// project is repo-sourced, which doubles as the flag <see cref="Dispatch.Blocked"/>
/// needs: a non-null <see cref="Fold"/> folds every move of the project
/// regardless of what any playbook matched, and a non-null <see cref="Trunk"/>
/// (independent of <see cref="Fold"/>) means the <c>.hatch/playbooks.yaml</c>
/// copy resolved to a real trunk, which is all the fallback sentence needs
/// to name the file. Null means the project does not have the setting on at
/// all - today's path, byte for byte.
/// </summary>
public sealed record RepoSourcedPlaybooks(string? Fold, string? Trunk);

/// <summary>
/// The repo copy a dispatch was judged against - see
/// <see cref="Dispatch.ResolveRepoSourcedAsync"/>. Carried whenever the
/// project is repo-sourced and a copy was found, whether or not any of its
/// rows is the one that matched.
/// </summary>
public sealed record PlaybookFileReference(string Path, string Canonical, string Trunk, string Sha, string Hash);

/// <summary>
/// <see cref="Dispatch.MatchAsync"/>'s own return: the row that matched, if
/// any, which layer it came from, and the repo copy the dispatch was judged
/// against. <see cref="Source"/> is null only where <see cref="Playbook"/> is.
/// </summary>
public sealed record PlaybookMatch(EfHatchPlaybook? Playbook, string? Source, PlaybookFileReference? File);

/// <summary>
/// <see cref="Dispatch.MatchAsync"/> for many cards on one edge, read once - see
/// <see cref="Dispatch.MatcherAsync"/>. Holds every candidate row for each project asked about.
/// </summary>
public sealed class PlaybookMatcher
{
    private readonly int _from;
    private readonly int _to;
    private readonly Dictionary<int, (List<EfHatchPlaybook> Rows, PlaybookFileReference? File)> _byProject;

    internal PlaybookMatcher(int from, int to, Dictionary<int, (List<EfHatchPlaybook> Rows, PlaybookFileReference? File)> byProject)
    {
        _from = from;
        _to = to;
        _byProject = byProject;
    }

    /// <summary>
    /// What <see cref="Dispatch.MatchAsync"/> answers for a card of this type and shape in
    /// <paramref name="projectId"/>. Throws for a project the matcher was not built for, so a
    /// card is never judged against rows read for another.
    /// </summary>
    public PlaybookMatch Match(string type, bool isParent, int projectId)
    {
        if (!_byProject.TryGetValue(projectId, out var read))
            throw new InvalidOperationException($"this matcher was not read for project {projectId}");

        var playbook = Dispatch.Match(read.Rows, _from, _to, type, isParent, projectId);
        return new PlaybookMatch(playbook, Dispatch.SourceOf(playbook), read.File);
    }
}

/// <summary>
/// One dependency a project's repository declares in
/// <c>.hatch/dependencies.json</c>: its id, the version it asks for when it
/// asks for one, and the repository that declared it.
/// </summary>
public sealed record DependencyNeed(string Id, string? Version, string Canonical);

/// <summary>
/// What a project's bound repositories ask of a runner - see
/// <see cref="Dispatch.DependencyRequirementAsync"/>. <see cref="Invalid"/> is
/// the sentence for a repository whose file is invalid on its trunk, which
/// folds the move for any runner that sent <c>?has=</c>; otherwise
/// <see cref="Needs"/> is every entry the parsed files declare.
/// </summary>
public sealed record DependencyRequirement(string? Invalid, IReadOnlyList<DependencyNeed> Needs)
{
    /// <summary>
    /// What a project's repositories, taken in their sort order, ask of a runner,
    /// from the dependency files already read for them - <see cref="Dispatch.DependencyRequirementAsync"/>'s
    /// own loop, with no database, so the WIP load builds its requirements with the
    /// same rules. A repository's trunk is its base branch, else the one trunk
    /// the rows hold for it; none or several reads as unread and it is skipped, as
    /// is one whose file is absent. The first invalid file answers at once.
    /// </summary>
    internal static DependencyRequirement From(
        IReadOnlyList<(string Canonical, string? BaseBranch)> reposInSortOrder, IReadOnlyList<EfHatchDependencyFile> files)
    {
        var needs = new List<DependencyNeed>();
        foreach (var repo in reposInSortOrder)
        {
            var held = files.Where(f => f.Canonical == repo.Canonical).ToList();
            var trunks = held.Select(f => f.Trunk).Distinct().ToList();
            var trunk = repo.BaseBranch is { Length: > 0 } baseBranch ? baseBranch : trunks.Count == 1 ? trunks[0] : null;
            if (trunk is null) continue;

            var file = held.FirstOrDefault(f => f.Trunk == trunk);
            if (file is null || file.State == EfHatchDependencyFile.AbsentState) continue;

            if (file.State == EfHatchDependencyFile.InvalidState)
                return new DependencyRequirement(
                    $"{repo.Canonical}'s {DependencyDeclaration.Path} is invalid at {file.Sha} ({file.Problem}) - fix it on the trunk", []);

            foreach (var entry in EfHatchDependencyFile.ReadEntries(file.Entries))
                if (!needs.Any(n => n.Id == entry.Id && n.Version == entry.Version))
                    needs.Add(new DependencyNeed(entry.Id, entry.Version, repo.Canonical));
        }

        return new DependencyRequirement(null, needs);
    }
}

/// <summary>One issue the pass looked at, and what it decided.</summary>
public sealed record ScanRow(
    EfHatchIssue Issue, EfHatchStatus From, EfHatchStatus? To, string? Blocked, string? BlockedKind, string Kind, bool Hop,
    string? HopKind = null, string? HopUnder = null, string? ClearNote = null,
    int EffectivePriority = PriorityLevels.Normal, string? EffectiveFrom = null,
    string? Model = null, IReadOnlyList<string>? DeniedTools = null,
    IReadOnlyList<long>? WaitsOn = null, bool AnyOf = false, bool Deadlocked = false,
    string? ProjectLevel = null, bool ModelIsLocal = false, AcrossLine? Across = null,
    AnswerQuestions.Candidate? Answering = null, bool DeadEnd = false, bool WaitsOnApprover = false,
    WorkOutChanges.Candidate? Changing = null, string? Design = null, bool Stuck = false, bool HumanWork = false);

/// <summary>
/// What <see cref="Dispatch.WipFoldOf"/> found: the fold's sentence and the issues
/// any one of which leaving would clear it, and each limit that is over on its
/// own - the section's <see cref="Slice"/> with <see cref="SliceHolders"/>, an
/// epic's own <see cref="Epic"/> with <see cref="EpicHolders"/>. A limit that is
/// not over is null, with no holders. <see cref="Decisions"/> is set only where
/// a project's decisions limit is the whole reason: the sentence then waits on a
/// person, and every other field is empty.
/// </summary>
internal sealed record WipFoldReading(
    string Sentence, IReadOnlyList<long> Holders,
    WipSlice? Slice, IReadOnlyList<long> SliceHolders,
    EpicLimit? Epic, IReadOnlyList<long> EpicHolders, bool Decisions = false);

/// <summary>A row <see cref="Dispatch.HeldAtProjectLineAsync"/> lists, and the line it stands at.</summary>
public sealed record AcrossHold(ScanRow Row, AcrossLine Line);

/// <summary>
/// The project line a hold stands at: the ancestor whose level or pull was not
/// honoured, whether it is a level (<see cref="Level"/> then says which, one of
/// <see cref="PreApprovalLevels"/>) or a pull. See <see cref="Dispatch.AcrossSentence"/>.
/// </summary>
public sealed record AcrossLine(string FromKey, bool IsLevel, int? Level = null);

/// <summary>
/// <see cref="Dispatch.BlockedWithKind"/>'s answer: the sentence and its kind,
/// both null where the row is clear, and - for a fold that waits on other
/// issues - their ids. <see cref="WaitsOn"/> is null where the fold waits on no
/// issue (a person, a clock, a build); <see cref="AnyOf"/> is true where any
/// one of them leaving is enough (a WIP limit), false where all must (a
/// dependency). <see cref="DeadEnd"/> is true for a review row that waits on no
/// issue and never will be carried: <see cref="Deadlocks.Find"/> counts it as
/// stuck, and so everything waiting on it. <see cref="WaitsOnApprover"/> is true
/// for a review row that is clean and idle only until an owner or approver
/// approves it - the review judge's own mark, so nothing reads the sentence.
/// <see cref="Stuck"/> is the same kind of mark for every reason: true where
/// nothing on the board will move the issue, or it waits on a person.
/// </summary>
public sealed record Blocking(string? Sentence, string? Kind, IReadOnlyList<long>? WaitsOn = null, bool AnyOf = false, AcrossLine? Across = null, bool DeadEnd = false, bool WaitsOnApprover = false)
{
    /// <summary>
    /// True where nothing on the board will move the issue, or it waits on a
    /// person. Set once, where the reason is decided, so nothing reads a
    /// sentence's words to learn it. Required, so a branch that forgets to say
    /// fails the build.
    /// </summary>
    public required bool Stuck { get; init; }

    /// <summary>
    /// True where the human-work fold answered, whatever kind it gave: a ready ticket says
    /// <see cref="BlockedKinds.Person"/>, a blocked one the kind of what it waits on. Readers
    /// that mean human work ask this, not the kind.
    /// </summary>
    public bool HumanWork { get; init; }

    /// <summary>A fold on a list that could in principle be empty: empty means it waits on no issue, so null.</summary>
    public static Blocking Waiting(string sentence, string kind, IReadOnlyList<long> ids, bool anyOf, bool stuck) =>
        new(sentence, kind, ids.Count > 0 ? ids : null, anyOf) { Stuck = stuck };
}

/// <summary>
/// A finished pass, or the argument it would not accept. A refusal carries
/// the sentence and nothing else; both endpoints turn it into the same 400.
/// </summary>
public sealed record Scan(
    List<EfHatchStatus> Statuses, List<ScanRow> Rows, LoopScope? Loop, DependencyGate Gate,
    FamilyGate Family, ClaimGate Claims, RepositoryDeclaration Repos, WipSection? Wip,
    IReadOnlyDictionary<long, EpicLimit> Epics, string? Failure, PaceReadings? Pace = null,
    TagDeclaration? Tags = null, ModelDeclaration? Models = null, RunnerRefusal? Refusal = null,
    SigningDeclaration? Signing = null, ForgeDeclaration? Forge = null)
{
    public static Scan Refused(string why) =>
        new(
            [], [], null, DependencyGate.None, FamilyGate.None, ClaimGate.None, RepositoryDeclaration.Undeclared, null,
            new Dictionary<long, EpicLimit>(), why);
}

/// <summary>
/// The claims on the board, judged against one instant - and the one token
/// whose own claim does not count as somebody else's.
/// </summary>
/// <remarks>
/// Built once per pass and once per named dispatch. An issue's own claim
/// comes out of the rows the scan already materialised: <see cref="Dispatch.ScanAsync"/>
/// loads whole <see cref="EfHatchIssue"/> entities, so the seven claim
/// columns arrive for free. A relative's claim is the
/// <see cref="ClaimLineage"/>, two queries a pass rather than two a row -
/// the tree and the live claims, read against the same instant.
///
/// <para>The issue's own claim is named first. The relative's is named only
/// where the issue has none live, so a fold that printed one sentence
/// yesterday prints the same one today.</para>
/// </remarks>
public sealed record ClaimGate(IssueClaims? Claims, DateTimeOffset Now, Guid? HeldToken, ClaimLineage Lineage)
{
    /// <summary>A gate that folds nothing, for a refused scan - so <c>Scan.Claims</c> is never null.</summary>
    public static readonly ClaimGate None = new(null, default, null, ClaimLineage.Empty);

    /// <summary>
    /// The sentence naming who is working this right now, or null - which
    /// is a dead claim, no claim at all, or a live one this caller holds
    /// itself. Failing all of that, who is working a line of the tree
    /// through it: an ancestor, or a descendant, the caller does not hold.
    /// </summary>
    public string? Held(EfHatchIssue issue) => HeldWithKind(issue).Sentence;

    /// <summary>
    /// <see cref="Held"/>'s own answer, plus which of <see cref="BlockedKinds"/>
    /// it is: <see cref="BlockedKinds.Working"/> off the live-claim branch,
    /// <see cref="BlockedKinds.Family"/> off the relative's, both null
    /// wherever <see cref="Held"/> itself returns null.
    /// </summary>
    public (string? Sentence, string? Kind) HeldWithKind(EfHatchIssue issue)
    {
        if (Claims is null) return (null, null);

        var claim = ClaimSnapshot.Of(issue);
        if (Claims.IsLive(claim, Now))
            return claim.Token == HeldToken ? (null, null) : (Claims.Sentence(claim, Now), BlockedKinds.Working);

        var holder = Lineage.Holder(issue.Id, HeldToken);
        return holder is null ? (null, null) : (holder, BlockedKinds.Family);
    }
}

/// <summary>
/// What the loop is asking of the board this pass: which day it is in the
/// caller's zone. Absent when somebody named a ticket by hand - see
/// <see cref="Dispatch.Blocked"/>.
/// </summary>
/// <param name="Mine">Whether this pass takes only the caller's own tickets.</param>
/// <param name="Principal">
/// Whose tickets "own" means, resolved once for the pass. Always non-null
/// when <paramref name="Mine"/> is true - <see cref="Dispatch.ScanAsync"/> refuses
/// the scan before this is ever constructed with one and the other not.
/// </param>
/// <param name="CallerKeyId">The calling key's own id, when the caller is a key - a ticket assigned to it is the caller's own too.</param>
public sealed record LoopScope(long Today, int OffsetMinutes, bool Mine, Actor? Principal, Guid? CallerKeyId);

// ---- Which checkout the runner has ----

/// <summary>
/// What a caller told the dispatcher about its own checkouts, or nothing
/// at all. <see cref="Undeclared"/> is the sentinel that keeps "declared
/// nothing" distinct from "declared, and happens to have none of the
/// three set" - a request carrying none of <c>remote</c>, <c>standing</c>
/// or <c>clones</c> opts out of the fold entirely, which is what keeps an
/// older CLI and the issue page working unchanged.
/// </summary>
public sealed record RepositoryDeclaration(IReadOnlyDictionary<string, string>? ByCanonical, bool Standing, bool Clones)
{
    public static readonly RepositoryDeclaration Undeclared = new(null, false, false);

    public bool IsDeclared => ByCanonical is not null;

    /// <summary>
    /// What this declaration says, as one string, so two callers that declare
    /// the same checkouts in a different order have the same one. What
    /// <see cref="ReviewShare"/> keys an answer on, beside the caller's scope.
    /// </summary>
    public string Key => ByCanonical is null
        ? "undeclared"
        : $"standing={Standing};clones={Clones};" + string.Join(";", ByCanonical.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));

    public static RepositoryDeclaration From(IReadOnlyList<string>? remotes, bool? standing, bool? clones)
    {
        if ((remotes is null || remotes.Count == 0) && standing is null && clones is null)
            return Undeclared;

        var byCanonical = new Dictionary<string, string>();
        foreach (var raw in remotes ?? [])
        {
            var (canonical, _) = RemoteIdentity.Canonical(raw);
            if (canonical is not null) byCanonical.TryAdd(canonical, raw);
        }

        return new RepositoryDeclaration(byCanonical, standing ?? false, clones ?? false);
    }

    /// <summary>The declared remote, spelled as the caller sent it, that canonicalises to this - or null.</summary>
    public string? Match(string canonical) =>
        ByCanonical is not null && ByCanonical.TryGetValue(canonical, out var raw) ? raw : null;
}

/// <summary>
/// The runner a scan is answering for: its name, and the instant before which
/// a runner's last sighting means it is gone (<see cref="Runners.Cutoff"/>).
/// </summary>
public sealed record RunnerAsking(string Name, DateTimeOffset LiveSince);

/// <summary>
/// The models the asking runner's key refuses, see <see cref="RunnerModels.Refuses"/>,
/// and the column rule it works under, see <see cref="Dispatch.ColumnFold"/>. An empty
/// <see cref="Models"/> and a <see cref="StatusMode"/> of <c>all</c> fold
/// nothing, and are what a scan passes to say "no refusal, and do not look one up".
/// </summary>
public sealed record RunnerRefusal(
    string Runner, IReadOnlyList<string> Models,
    string StatusMode = RunnerStatusMode.All, IReadOnlyList<int>? StatusIds = null);

/// <summary>
/// The tags a caller's runner advertises, or that the scan answers for no
/// runner at all. A caller that sends nothing has declared none, so
/// <see cref="Of"/> with an empty list is a real declaration; only
/// <see cref="Unjudged"/> - the board's own scans, which no runner asked
/// for - folds nothing on tags. It also says whether the runner refuses
/// dangerous work (<c>?dangerous=false</c>); that is independent of the tags,
/// and <see cref="Unjudged"/> never refuses it.
/// </summary>
public sealed record TagDeclaration(IReadOnlyList<string> Has, bool Judged, bool RefusesDangerous = false)
{
    public static readonly TagDeclaration Unjudged = new([], false);

    /// <summary>A caller's declaration, already normalised.</summary>
    public static TagDeclaration Of(IReadOnlyList<string> tags, bool refusesDangerous = false) =>
        new(tags, true, refusesDangerous);

    /// <summary>
    /// <paramref name="raw"/> run through <see cref="RunnerTags.Normalise"/>:
    /// null is a caller that sent nothing, which is <c>Of([])</c>. Returns the
    /// refusal sentence, or null; on a refusal the declaration is <c>Of([])</c>.
    /// <paramref name="dangerous"/> false is a runner that refuses dangerous
    /// work; null and true refuse nothing.
    /// </summary>
    public static string? From(IReadOnlyList<string>? raw, out TagDeclaration declaration, bool? dangerous = null)
    {
        var refusal = RunnerTags.Normalise(raw, out var normalised);
        declaration = Of(refusal is null ? normalised : [], dangerous == false);
        return refusal;
    }
}

/// <summary>
/// Whether the asking runner signs its commits, as <see cref="Dispatch.SigningFold"/> judges it.
/// Only a <see cref="Judged"/> declaration folds anything: the board's own scan, which
/// asks as no runner, is <see cref="Unjudged"/>. <see cref="State"/> is one of
/// <see cref="RunnerSigning.Words"/>, or null for a runner that has not said.
/// </summary>
public sealed record SigningDeclaration(string Runner, string? State, string? Why, bool Judged)
{
    public static readonly SigningDeclaration Unjudged = new("", null, null, false);
}

/// <summary>
/// Whether the asking runner can reach its forge, as <see cref="Dispatch.ForgeFold"/> judges it.
/// <see cref="State"/> is one of <see cref="RunnerForge.Words"/>, or null for a runner that has
/// not said. Only <c>fails</c> folds anything: a runner that said nothing, and the board's own
/// scan, are not judged, so every runner older than the check keeps working as it did.
/// </summary>
public sealed record ForgeDeclaration(string Runner, string? State, string? Why)
{
    public static readonly ForgeDeclaration Unjudged = new("", null, null);

    /// <summary>Whether the runner said its forge sign-in fails.</summary>
    public bool Fails => State == RunnerForge.Fails;
}

/// <summary>
/// The models and agent a caller's runner offers, or that the scan answers for
/// no runner at all. Only a declaration that names something is
/// <see cref="Judged"/>: a runner that never reported models or an agent is
/// <see cref="Unjudged"/> and folds nothing, rather than reading as "offers
/// none". A judged declaration with no models still judges a pinned id against
/// <see cref="Agent"/>, and folds no alias.
/// </summary>
public sealed record ModelDeclaration(IReadOnlyList<string> Has, string? Agent, bool Judged)
{
    public static readonly ModelDeclaration Unjudged = new([], null, false);

    /// <summary>A stored row's declaration, taken as it is.</summary>
    public static ModelDeclaration Of(IReadOnlyList<string>? has, string? agent) =>
        new(has ?? [], string.IsNullOrWhiteSpace(agent) ? null : agent, (has?.Count ?? 0) > 0 || !string.IsNullOrWhiteSpace(agent));

    /// <summary>
    /// <paramref name="raw"/> and <paramref name="agent"/> run through
    /// <see cref="RunnerModels.Normalise"/>. Returns the refusal sentence, or
    /// null; on a refusal the declaration is <see cref="Unjudged"/>.
    /// </summary>
    public static string? From(IReadOnlyList<string>? raw, string? agent, out ModelDeclaration declaration)
    {
        agent = string.IsNullOrWhiteSpace(agent) ? null : agent;
        var refusal = RunnerModels.Normalise(raw, agent, out var normalised);
        declaration = refusal is null ? Of(normalised, agent) : Unjudged;
        return refusal;
    }
}

/// <summary>
/// The development dependencies a caller's runner has - the <c>id</c> or
/// <c>id@version</c> strings of <c>?has=</c> - or that the scan answers for no
/// runner at all. Opt-in, unlike <see cref="TagDeclaration"/>: only a caller
/// that sent some is <see cref="Judged"/>, and one that sent none folds
/// nothing rather than reading as "has none".
/// </summary>
public sealed record HasDeclaration(IReadOnlyList<string> Has, bool Judged)
{
    public static readonly HasDeclaration Unjudged = new([], false);

    /// <summary>A caller's declaration, already normalised.</summary>
    public static HasDeclaration Of(IReadOnlyList<string> has) => new(has, true);

    /// <summary>
    /// <paramref name="raw"/> run through <see cref="DependencySet.Normalise"/>:
    /// null is a caller that sent nothing, which is <see cref="Unjudged"/>.
    /// Returns the refusal sentence, or null; on a refusal the declaration is
    /// <see cref="Unjudged"/>.
    /// </summary>
    public static string? From(IReadOnlyList<string>? raw, out HasDeclaration declaration)
    {
        if (raw is null)
        {
            declaration = Unjudged;
            return null;
        }

        var refusal = DependencySet.Normalise(raw, out var normalised);
        declaration = refusal is null ? Of(normalised) : Unjudged;
        return refusal;
    }

    /// <summary>
    /// The versions this declaration lists for <paramref name="id"/>, null
    /// where it lists the id bare. Empty when it does not list the id at all.
    /// </summary>
    internal IReadOnlyList<string?> VersionsOf(string id)
    {
        var versions = new List<string?>();
        foreach (var entry in Has)
        {
            var at = entry.IndexOf('@');
            if ((at < 0 ? entry : entry[..at]) == id)
                versions.Add(at < 0 ? null : entry[(at + 1)..]);
        }

        return versions;
    }
}

// ---- Priority ----

/// <summary>A level the walk passed over at a project line: what it was, and the key of the ancestor that carries it.</summary>
public readonly record struct PassedOverLevel(int Level, string Key);

/// <summary>The names <see cref="Disclosure.FromBeyondScope"/> lists - the value whose from-key was blanked.</summary>
public static class DisclosedValues
{
    public const string Priority = "priority";
    public const string PreApproval = "preApproval";
    public const string LocalModel = "localModel";
    public const string HumanWork = "humanWork";
    public const string OnePr = "onePr";
    public const string Dangerous = "dangerous";
    public const string PreApprovalPassedOver = "preApprovalPassedOver";
    public const string PriorityPassedOver = "priorityPassedOver";
    public const string PullPassedOver = "pullPassedOver";
    public const string Parked = "parked";
    public const string WaitsFor = "waitsFor";
    public const string SplitLineage = "splitLineage";
    public const string HumanWorkWaitsOn = "humanWorkWaitsOn";
}

/// <summary>
/// What one reader is told about the links of one issue - see
/// <see cref="PriorityTree.Disclose"/>. A value that came from an ancestor in
/// a project the reader cannot see still applies; what leaves is the value and
/// a flag that it came from outside the scope, never the ancestor's key.
/// </summary>
public sealed class Disclosure
{
    private readonly HashSet<string>? visibleKeys;
    private readonly List<string> beyond = [];

    internal Disclosure(HashSet<string>? visibleKeys, bool parentBeyondScope, bool childBeyondScope)
    {
        this.visibleKeys = visibleKeys;
        ParentBeyondScope = parentBeyondScope;
        ChildBeyondScope = childBeyondScope;
    }

    /// <summary>The issue has a parent in a project the reader cannot see.</summary>
    public bool ParentBeyondScope { get; }

    /// <summary>Some child of the issue is in a project the reader cannot see.</summary>
    public bool ChildBeyondScope { get; }

    /// <summary>The value names whose from-key was blanked, in the order they were asked - see <see cref="DisclosedValues"/>.</summary>
    public IReadOnlyList<string> FromBeyondScope => beyond.Count == 0 ? [] : beyond;

    private bool Hidden(string key) => visibleKeys is not null && !visibleKeys.Contains(key);

    /// <summary>Whether the reader may be told this key.</summary>
    public bool Sees(string key) => !Hidden(key);

    /// <summary>The from-key of <paramref name="value"/>, or null where it names an issue the reader cannot see - and then the value is recorded in <see cref="FromBeyondScope"/>.</summary>
    public string? Key(string value, string? fromKey)
    {
        if (fromKey is null || !Hidden(fromKey)) return fromKey;

        if (!beyond.Contains(value)) beyond.Add(value);
        return null;
    }

    /// <summary>The runner-tag sources, each from an issue the reader cannot see with its key blank and <c>BeyondScope</c> set. The tags themselves stay.</summary>
    public IReadOnlyList<RunnerTagSourceDto> Tags(IReadOnlyList<RunnerTagSourceDto> from) =>
        visibleKeys is null || !from.Any(s => s.Kind == RunnerTagSourceKinds.Issue && Hidden(s.Key))
            ? from
            : from.Select(s => s.Kind == RunnerTagSourceKinds.Issue && Hidden(s.Key) ? s with { Key = "", BeyondScope = true } : s).ToList();

    /// <summary>The omissions, each from an issue the reader cannot see with its key blank - not null, which means the issue's own - and <c>BeyondScope</c> set.</summary>
    public IReadOnlyList<RunnerOmissionDto> Omissions(IReadOnlyList<RunnerOmissionDto> list) =>
        visibleKeys is null || !list.Any(o => o.FromKey is { } key && Hidden(key))
            ? list
            : list.Select(o => o.FromKey is { } key && Hidden(key) ? o with { FromKey = "", BeyondScope = true } : o).ToList();
}

// ---- The load and the fold ----

/// <summary>
/// What a scan reads that is the same for every caller and every runner,
/// whatever it is deciding: the board's tree, who holds a live claim along
/// it, what stands in each issue's way, the family and WIP sections, the
/// playbook matrix, and every runner's own config row. Holds nothing of a
/// caller's own declaration - see <see cref="ScanDeclaration"/> - so a peer's
/// scan (HA-2797) can share one load with nothing in it to narrow for
/// itself, and still answer <see cref="Dispatch.RefusedByAsync"/> or
/// <see cref="Dispatch.IsPreferredAsync"/> for any name from
/// <see cref="RunnerConfigsByKeyId"/> rather than a fold of its own.
/// </summary>
/// <param name="Joined">
/// Every runner <see cref="Runner.JoinAsync"/> knows of, read once with the load, so
/// a peer read and the known-runners read never join the key, runner, session and
/// config tables a second time in one scan. Null where there is no runner store.
/// </param>
/// <param name="Fleet">
/// What every live runner declares, read once from <paramref name="Joined"/> at the
/// cutoff <see cref="Runners"/> draws; empty where there is no runner store. The
/// WIP load's runner test judges against it, and never runs a runner's scan.
/// </param>
/// <param name="GoodUntil">
/// Set on a load that was shared (<see cref="LoadShare"/>): the instant it stops being handed out, and so the
/// latest a reader of it may go on saying what it said. Null on a load read for one caller. A load that is shared
/// may also lack an issue filed after its tree was built, so a fold drops a candidate its tree does not hold.
/// </param>
public sealed record ScanLoad(
    DateTimeOffset Now,
    List<EfHatchStatus> Statuses,
    PriorityTree Tree,
    ClaimLineage Lineage,
    DependencyGate Dependencies,
    FamilyGate Family,
    WipSection? Wip,
    List<EfHatchPlaybook> Playbooks,
    IReadOnlyDictionary<Guid, EfHatchRunnerConfig> RunnerConfigsByKeyId,
    TrunkOutageMap FixOutages,
    IReadOnlyList<Runner>? Joined,
    IReadOnlyList<RunnerDeclaration> Fleet,
    DateTimeOffset? GoodUntil = null)
{
    /// <summary>Every issue a trunk names as its fix, from the one read of <see cref="FixOutages"/>.</summary>
    public IReadOnlySet<long> FixIssueIds => FixOutages.FixIssueIds;

    /// <summary>
    /// Reads every table above, each once, from the one tree. <paramref name="now"/>
    /// is read by the caller before this, past every refusal a scan might
    /// already answer with, so a refused scan never pays for any of it.
    /// </summary>
    public static async Task<ScanLoad> ReadAsync(
        Dispatch dispatch, HatchContext db, IActorDirectory actors, IssueClaims claims, DateTimeOffset now, CancellationToken ct,
        PriorityTree? shared = null, DateTimeOffset? goodUntil = null)
    {
        // One instant for the whole pass. A scan in which the clock moved
        // between two rows could fold one card and not its neighbour for a
        // reason nobody could reconstruct afterwards.
        // Read once for the pass: the claim lineage, the dependency gate and the
        // family gate all answer one-PR questions from it. Read whole, whatever
        // the calling key's owner may see: a level on a hidden ancestor still
        // applies, and a parent is never closed over a child the key cannot
        // see. The issue dispatched is still one the key can see - the
        // candidates come through the filter, in the fold.
        var tree = shared ?? await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        // The tree's own read, not a second query: it already ordered every
        // status by (SortOrder, Id) to build itself.
        var statuses = tree.Statuses;

        var gate = await DependencyGate.ForAsync(db, actors, statuses, ct, tree);
        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, tree);

        // Every runner's own config, whole and unfiltered, the same one
        // statement Runner.JoinAsync reads for the fleet - tens of rows,
        // never thousands - so RefusedByAsync and IsPreferredAsync answer
        // any name from here rather than a query apiece.
        var runnerConfigs = await db.RunnerConfigs.AsNoTracking().ToDictionaryAsync(c => c.ApiKeyId, ct);

        // The fleet, once, ahead of the WIP load that judges parked work
        // against it: the join reads the key, runner and session tables here
        // and nowhere else in this scan - a peer read takes it from the load.
        var (joined, fleet) = await dispatch.ReadFleetAsync(now, runnerConfigs, ct);

        // Qualified: an unqualified Wip here would resolve to this record's own
        // Wip property rather than the static class of the same name.
        var wip = await global::Hatch.Api.Modules.Hatch.Wip.LoadAsync(db, actors, claims, statuses, now, ct, fleet, tree, family);
        if (wip is not null) await global::Hatch.Api.Modules.Hatch.Wip.ReadDecisionsAsync(db, wip, tree, ct);
        // Every board's and the board-wide rows, whoever asks: the caller's own scope is laid over them
        // afterwards (Dispatch.ForCallerAsync), so the one read serves every caller of a shared load.
        var playbooks = await db.Playbooks.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .ToListAsync(ct);

        // The issues a failing trunk names as its fix, in the one statement
        // the whole request shares: the walk, both listings and the train all
        // put these first among their own priority, so they read one answer.
        var fixOutages = await TrunkOutages.OpenFixesAsync(db, actors, ct, tree);

        // The lineage follows the caller's scope, so it is laid over afterwards too: see Dispatch.ForCallerAsync.
        return new ScanLoad(now, statuses, tree, ClaimLineage.Empty, gate, family, wip, playbooks, runnerConfigs, fixOutages, joined, fleet, goodUntil);
    }
}

/// <summary>
/// One caller's own declaration, bundled so <see cref="Dispatch.FoldAsync"/>
/// takes a load and a declaration rather than ten loose parameters. Nothing
/// here is read from the database - it is what the caller said, or
/// <c>Unjudged</c> where it said nothing - so it carries no table <see cref="ScanLoad"/>
/// already holds.
/// </summary>
internal sealed record ScanDeclaration(
    TagDeclaration Tags, ModelDeclaration Models, HasDeclaration Has, SigningDeclaration Signing,
    ForgeDeclaration Forge, RunnerRefusal? Refusal, RunnerAsking? Asking, bool FoldLetGo,
    IReadOnlyList<string>? Projects, RepositoryDeclaration Repos, bool CannotSplit);

/// <summary>
/// What <see cref="Dispatch.FoldAsync"/> reads that is a function of the board's
/// scope alone - never of a declaration - so <see cref="Dispatch.FoldBundleAsync"/>
/// shares one of these between every fold of one Dispatch that shares the same
/// scope and within (HA-2797): the candidates and their briefs, the merge and
/// build verdicts, who is landed, assigned, answering a question or working out
/// a change, the merge train's own order and head, and the let-go and send-back
/// trail. Nothing here is a <see cref="Dispatch.BlockedWithKind"/> judgement -
/// that still runs once per declaration, from this shared reading.
/// </summary>
internal sealed record FoldBundle(
    List<EfHatchIssue> Candidates,
    Dictionary<int, List<EfHatchIssue>> ByColumn,
    IReadOnlyDictionary<long, EpicLimit> Epics,
    EfHatchStatus? Review,
    EfHatchStatus? Merges,
    Dictionary<long, IReadOnlyList<EfHatchMergeCheck>> Verdicts,
    Dictionary<long, IReadOnlyList<EfHatchBuildCheck>> Builds,
    Dictionary<long, MergeWork.Judgement> Landed,
    Dictionary<long, AssigneeDto?> Assignees,
    EfHatchStatus? Implementation,
    Dictionary<long, AnswerQuestions.Candidate> Answerings,
    Dictionary<long, WorkOutChanges.Candidate> Changings,
    Dictionary<long, (int Level, string? FromKey)> Effective,
    IReadOnlyDictionary<long, Dispatch.TrainSlot> TrainSlots,
    IReadOnlyDictionary<int, (string Name, DateTimeOffset LastSeenAt)> Drivers,
    Dictionary<long, int>? LetGoCounts,
    Dictionary<long, int>? SendBackStreaks,
    IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage> Outages,
    TrunkOutageMap FixOutages,
    IReadOnlyDictionary<long, string> SplitQuestions);

/// <summary>
/// The parent/key/priority of every issue, read once, and the question
/// "what priority is live here" answered against it by walking to the
/// nearest ancestor - including the issue itself - that is not Normal.
/// </summary>
public sealed class PriorityTree
{
    /// <summary>An empty tree, for a caller that needs the shape but has nothing loaded - so <c>DependencyGate.None</c> needs no dictionary literal of its own.</summary>
    public static readonly PriorityTree Empty = new(new());

    private readonly Dictionary<long, (long? ParentId, string Key, int? Priority, int? PreApproval)> _rows;

    // The one-PR walk needs two things the other two do not: each issue's type,
    // to find the nearest story, and each story's own override. Kept beside
    // _rows rather than widening its tuple, which every other walk destructures.
    private readonly Dictionary<long, (string Type, bool? OnePr, bool ProjectOnePr, int StatusId, bool HasPr, bool Terminal)> _onePr;

    // Each issue's own runner tags and its project's - the project's read once
    // per issue here rather than re-derived per ancestor. Tags cross a project
    // line, so an ancestor in another project still contributes its own, but
    // the project's tags are the issue's own project's alone.
    private readonly Dictionary<long, (IReadOnlyList<string> Own, IReadOnlyList<string> Project)> _runnerTags;

    // Each issue's own dangerous reason, null where it is not flagged. Kept
    // beside _rows rather than widening its tuple, as _runnerTags is.
    private readonly Dictionary<long, string?> _dangerous;

    // The strictest level each issue's own waiting questions stand at, and how
    // many stand at it - Questions.WaitingLevelsAsync. Always loaded by ForAsync:
    // a tree built without it would honour no question, and that is the unsafe
    // way to fail. An issue with no entry has none.
    private readonly Dictionary<long, (string Level, int Count)> _questions;

    // The issues whose mark to split names a waiting hold question. That one waits on nobody, so the count of
    // what waits on a person takes it off - see VisibleHoldQuestions. Only ForAsync reads it.
    private readonly HashSet<long> _splitHolds;

    // Each issue's own local-model level - LocalModelLevels. Kept beside
    // _dangerous rather than widening _rows; an issue with no entry reads as none.
    private readonly Dictionary<long, int> _localModels;

    // Each issue's own human-work override - EfHatchIssue.HumanWork. Null,
    // including an issue with no entry, reads as inherit.
    private readonly Dictionary<long, bool?> _humanWork;

    // The issues whose own human work is the local mark - EfHatchIssue.HumanWorkLocal.
    // Only ever an issue that is also true in _humanWork.
    private readonly HashSet<long> _humanWorkLocal;

    // Each issue's project id. The walks that carry a level down the parent
    // chain stop at a project line with it: an ancestor in another project is
    // skipped, not read. An issue with no entry reads as in the same project.
    private readonly Dictionary<long, int> _projects;

    // Who set each issue's pre-approval and priority, null where nobody did.
    // Kept beside _rows rather than widening its tuple, as _projects is. PrioritySetBySplit marks a pause a
    // session made by splitting: it has no person behind it yet crosses a project line - see HonoursAcross.
    private readonly Dictionary<long, (Guid? PreApprovalSetBy, Guid? PrioritySetBy, bool PrioritySetBySplit)> _setters;

    // Who first started each issue, null where nobody has, or nobody live did -
    // what PullPassedOver hands FamilyGate.Parent as its own StartedBy. Kept
    // beside _rows rather than widening its tuple, as _projects is.
    private readonly Dictionary<long, Guid?> _startedBy;

    // When each issue was first started, null where it never was - kept beside
    // _startedBy, which a key's crossing clears while still setting this.
    private readonly Dictionary<long, DateTimeOffset?> _startedAt;

    // Whether each issue is held, and when and why it was stalled - lifted at
    // the one read so the WIP load judges a hold or a stall off the tree, not
    // from a second read of Issues. An id with no entry is neither.
    private readonly Dictionary<long, (bool Held, DateTimeOffset? StalledAt, string? StalledWhy)> _stalls;

    // The statuses PullPassedOver and FamilyGate.PullHeld both read, to find
    // the issue's own row among them - read once here rather than per call.
    private readonly List<EfHatchStatus> _statuses;

    /// <summary>
    /// The statuses this tree was built with, in board order - the same read
    /// <see cref="ScanLoad.ReadAsync"/> takes rather than querying Statuses a
    /// second time once a tree already carries it.
    /// </summary>
    public List<EfHatchStatus> Statuses => _statuses;

    // What those people may do, read once. A level on an ancestor in another
    // project is honoured only while its setter passes it; see HonoursAcross.
    private readonly SetterAuthority _authority;

    /// <summary>What those people may do - handed to <see cref="FamilyGate"/> for a pull across a project line.</summary>
    internal SetterAuthority Authority => _authority;

    // Each issue's project's level - ProjectPriorities. Kept beside _dangerous
    // rather than widening _rows; an issue with no entry reads as normal.
    private readonly Dictionary<long, string> _projectLevels;

    // Each issue's own runner omissions - one-to-many, so loaded by a second
    // query rather than riding the single-row projection _dangerous does.
    private readonly Dictionary<long, IReadOnlyList<(string Runner, string? Reason, string By, DateTimeOffset At)>> _omissions;

    // Every issue id that some other issue names as its parent - built once
    // here rather than walked per issue, since HasChildren asks only whether
    // the set contains the id, never which children.
    private readonly HashSet<long> _parents;

    // The ids a reader's scope holds, or null where every row read is seen -
    // a tree read whole for the dispatcher, or built by hand. Only a display
    // path sets it; see ForReaderAsync and Disclose.
    private readonly HashSet<long>? _visible;

    // The ids of parents with at least one child outside _visible, and the
    // display keys of the rows inside it - both built once beside _parents,
    // since Disclose asks of each issue and each key.
    private readonly HashSet<long> _hiddenChildParents;
    private readonly HashSet<string>? _visibleKeys;

    // Every id, in the (Rank, Id) order the single read below is made in -
    // board order, so a caller that used to read Issues again for that order
    // (IssueClaims.LineageAsync, FamilyGate.ForAsync) can walk this instead.
    private readonly List<long> _order;

    // Each issue's own nine claim columns, lifted the same way IssueClaims.cs
    // does - so Wip.LoadAsync and IssueClaims.LineageAsync read a claim off
    // the tree rather than from Issues a second and a third time. An id with
    // no live claim at all still carries one, its Token null.
    private readonly Dictionary<long, ClaimSnapshot> _claims;

    // Each epic's own WIP limit, by its id - Wip.EpicsAsync's filter, read
    // once here instead of by a second query over the same table.
    private readonly Dictionary<long, EpicLimit> _epics;

    /// <summary>
    /// What the board health strip needs of each issue beyond the rest of this tree:
    /// the board rank, who made it and when, its project key and number, and whether
    /// it names a pull request url (not <c>NoCode</c>, which <c>HasPr</c> also counts).
    /// Lifted at the same read as everything else, so a health poll reads <c>Issues</c>
    /// once.
    /// </summary>
    internal sealed record HealthFacts(
        long Rank, DateTimeOffset CreatedAt, string CreatedBy, string ProjectKey, int Number, bool HasPullRequestUrl);

    // The decisions limit of each project that has one and an issue in this tree,
    // by project id - lifted from the join this tree's one Issues read already
    // makes to Projects, so the scan and the move gate learn the limits without a
    // second Projects statement. Null for a tree built by hand.
    private readonly Dictionary<int, (string Key, int Limit)>? _decisionsLimits;

    /// <summary>
    /// Each project's decisions limit, for the projects that have one and an issue in this
    /// tree; null where the tree was built by hand. A project with no issue owes nothing,
    /// so it is not missed by the callers that read this - see <see cref="DecisionsOwed.ReadAsync"/>.
    /// </summary>
    internal IReadOnlyDictionary<int, (string Key, int Limit)>? DecisionsLimits => _decisionsLimits;

    // Each issue's health facts. An id with no entry (a tree built by hand) has none.
    private readonly Dictionary<long, HealthFacts> _health;

    /// <summary>This issue's health facts, or null for an id the tree has none for.</summary>
    internal HealthFacts? Health(long id) => _health.GetValueOrDefault(id);

    internal PriorityTree(
        Dictionary<long, (long?, string, int?, int?)> rows,
        Dictionary<long, (string, bool?, bool, int, bool, bool)>? onePr = null,
        Dictionary<long, (IReadOnlyList<string>, IReadOnlyList<string>)>? runnerTags = null,
        Dictionary<long, string?>? dangerous = null,
        Dictionary<long, IReadOnlyList<(string Runner, string? Reason, string By, DateTimeOffset At)>>? omissions = null,
        Dictionary<long, string>? projectLevels = null,
        Dictionary<long, int>? localModels = null,
        Dictionary<long, bool?>? humanWork = null,
        HashSet<long>? humanWorkLocal = null,
        Dictionary<long, int>? projects = null,
        Dictionary<long, (Guid?, Guid?, bool)>? setters = null,
        SetterAuthority? authority = null,
        HashSet<long>? visible = null,
        Dictionary<long, Guid?>? startedBy = null,
        List<EfHatchStatus>? statuses = null,
        Dictionary<long, (string Level, int Count)>? questions = null,
        List<long>? order = null,
        Dictionary<long, ClaimSnapshot>? claims = null,
        Dictionary<long, EpicLimit>? epics = null,
        Dictionary<long, HealthFacts>? health = null,
        Dictionary<long, DateTimeOffset?>? startedAt = null,
        Dictionary<long, (bool Held, DateTimeOffset? StalledAt, string? StalledWhy)>? stalls = null,
        Dictionary<int, (string Key, int Limit)>? decisionsLimits = null,
        HashSet<long>? splitHolds = null)
    {
        _splitHolds = splitHolds ?? [];
        _decisionsLimits = decisionsLimits;
        _stalls = stalls ?? new();
        _health = health ?? new();
        _startedAt = startedAt ?? new();
        _rows = rows;
        _questions = questions ?? new();
        _visible = visible;
        _setters = setters ?? new();
        _authority = authority ?? SetterAuthority.Nobody;
        _projects = projects ?? new();
        _startedBy = startedBy ?? new();
        _statuses = statuses ?? [];
        _localModels = localModels ?? new();
        _humanWork = humanWork ?? new();
        _humanWorkLocal = humanWorkLocal ?? new();
        _projectLevels = projectLevels ?? new();
        _onePr = onePr ?? new();
        _runnerTags = runnerTags ?? new();
        _dangerous = dangerous ?? new();
        _omissions = omissions ?? new();
        _order = order ?? rows.Keys.ToList();
        _claims = claims ?? new();
        _epics = epics ?? new();
        _parents = rows.Values
            .Where(r => r.Item1 is not null)
            .Select(r => r.Item1!.Value)
            .ToHashSet();
        _hiddenChildParents = visible is null
            ? []
            : rows.Where(r => r.Value.Item1 is not null && !visible.Contains(r.Key))
                .Select(r => r.Value.Item1!.Value)
                .ToHashSet();
        _visibleKeys = visible?.Where(rows.ContainsKey).Select(id => rows[id].Item2).ToHashSet(StringComparer.Ordinal);
    }

    // The same rows, read for one reader: what WithVisible returns. Every
    // dictionary is shared - none is written after construction.
    private PriorityTree(PriorityTree whole, HashSet<long> visible)
    {
        _rows = whole._rows;
        _decisionsLimits = whole._decisionsLimits;
        _onePr = whole._onePr;
        _runnerTags = whole._runnerTags;
        _dangerous = whole._dangerous;
        _questions = whole._questions;
        _splitHolds = whole._splitHolds;
        _localModels = whole._localModels;
        _humanWork = whole._humanWork;
        _humanWorkLocal = whole._humanWorkLocal;
        _projects = whole._projects;
        _setters = whole._setters;
        _authority = whole._authority;
        _projectLevels = whole._projectLevels;
        _omissions = whole._omissions;
        _parents = whole._parents;
        _startedBy = whole._startedBy;
        _startedAt = whole._startedAt;
        _stalls = whole._stalls;
        _statuses = whole._statuses;
        _order = whole._order;
        _claims = whole._claims;
        _epics = whole._epics;
        _health = whole._health;
        _visible = visible;
        _hiddenChildParents = whole._rows.Where(r => r.Value.ParentId is not null && !visible.Contains(r.Key))
            .Select(r => r.Value.ParentId!.Value)
            .ToHashSet();
        _visibleKeys = visible.Where(whole._rows.ContainsKey).Select(id => whole._rows[id].Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The ids of the issues the context's scope holds, or null for a context
    /// that reads every project, where nothing is to be disclosed.
    /// </summary>
    public static async Task<HashSet<long>?> VisibleIdsAsync(HatchContext db, CancellationToken ct) =>
        db.ScopeUnbounded ? null : (await db.Issues.AsNoTracking().Select(i => i.Id).ToListAsync(ct)).ToHashSet();

    /// <summary>This tree's rows read for a reader whose scope holds <paramref name="visible"/>; this tree itself when that is null.</summary>
    public PriorityTree WithVisible(HashSet<long>? visible) => visible is null ? this : new(this, visible);

    /// <param name="ignoreFilters">
    /// Read every project, not the caller's. Only the house-wide counts in
    /// <see cref="Wip"/> and <see cref="DependencyGate"/> ask for it: they
    /// judge rows their own query already read across the house, and a tree
    /// missing a hidden issue would read it as unpaused and unblocked.
    /// </param>
    /// <param name="actors">
    /// Who is live, for the setters of levels found across a project line.
    /// Required, not optional: a tree built without it would honour nothing
    /// across a line and say nothing about why.
    /// </param>
    public static Task<PriorityTree> ForAsync(HatchContext db, IActorDirectory actors, CancellationToken ct, bool ignoreFilters = false) =>
        ForAsync(db, actors, ct, ignoreFilters, visible: null, boardsOnly: ignoreFilters);

    /// <summary>
    /// The tree a display path reads: every project, so a level that came from
    /// an ancestor in a project the reader cannot see still applies, and the
    /// ids the reader's own scope holds beside it, so <see cref="Disclose"/>
    /// can blank what would name a hidden issue. An unbounded context skips
    /// the second read and discloses nothing. It adds no opt-out of its own:
    /// the whole read is <see cref="ForAsync"/>'s, and the scoped read is an
    /// ordinary filtered query.
    /// </summary>
    public static async Task<PriorityTree> ForReaderAsync(HatchContext db, IActorDirectory actors, CancellationToken ct)
    {
        return await ForAsync(db, actors, ct, ignoreFilters: true, await VisibleIdsAsync(db, ct), boardsOnly: false);
    }

    /// <summary>
    /// A tree that answers <see cref="PriorityChain"/> and <see cref="ProjectOf"/> and nothing else, for a
    /// read that looks back at pauses. It reads every board issue's parent,
    /// priority and setter, over every project, and who may set a level across
    /// a project line. It reads no question, claim or omission, so its cost
    /// does not grow with the history. Every other answer it gives is wrong.
    /// </summary>
    internal static async Task<PriorityTree> ForChainsAsync(
        HatchContext db, IActorDirectory actors, IReadOnlyList<EfHatchStatus> statuses, CancellationToken ct)
    {
        ScanTally.Current?.RecordTreeBuild();
        ScanMetrics.TreeBuilt(ScanFrame.Current?.Caller.Name ?? ScanTally.Current?.Route ?? "unrouted");

        var rows = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Select(i => new { i.Id, i.ParentId, i.Priority, i.ProjectId, i.PrioritySetBy, i.PrioritySetBySplit })
            .ToListAsync(ct);

        return new PriorityTree(
            rows.ToDictionary(r => r.Id, r => (r.ParentId, "", r.Priority, (int?)null)),
            projects: rows.ToDictionary(r => r.Id, r => r.ProjectId),
            setters: rows.ToDictionary(r => r.Id, r => ((Guid?)null, r.PrioritySetBy, r.PrioritySetBySplit)),
            authority: await SetterAuthority.ReadAsync(db, actors, statuses.ToList(), ct));
    }

    /// <summary>
    /// The tree one issue's own answer needs: itself, every ancestor above it,
    /// and its direct children - named only so <see cref="Disclose"/> can tell
    /// a hidden child from none. One statement a level of the ancestor chain,
    /// as <see cref="AncestorChains.ForAsync"/> reads, rather than every issue
    /// on the board - what <see cref="IssueProjection.ToDtoAsync"/> reads
    /// instead of <see cref="ForReaderAsync"/> for the single-issue case.
    /// </summary>
    /// <param name="ownProjectRunnerTags">
    /// The issue's own project's runner tags column, already read by the
    /// caller rather than read again here - <see cref="EffectiveRunnerTags"/>
    /// only ever reads the issue's own project's tags, never an ancestor's.
    /// </param>
    /// <param name="childrenInFull">
    /// Read each direct child with the same columns as the issue and its
    /// ancestors, and its own children as names only - so every level a child
    /// card shows, and whether one of its children is beyond the reader's scope,
    /// is answered as the whole tree would answer it. What the rollup card of
    /// <see cref="PlanController.GetIssuePlan"/> draws a row per child from.
    /// Off, the children are names only, as the single-issue read wants.
    /// </param>
    /// <param name="unmet">
    /// Filled with the unmet edges of the issue and its ancestors where any of them marks human work,
    /// and then each blocker is loaded with its own ancestors too: what <see cref="DependencyGate.From"/>
    /// needs to judge the shared-branch exception, and <see cref="Disclose"/> to say whether the reader
    /// may see the blocker. Null reads neither.
    /// </param>
    public static async Task<PriorityTree> ForFamilyAsync(
        HatchContext db, IActorDirectory actors, List<EfHatchStatus> statuses, long issueId,
        string ownProjectRunnerTags, CancellationToken ct, bool childrenInFull = false, List<UnmetRow>? unmet = null)
    {
        ScanTally.Current?.RecordTreeBuild();
        ScanMetrics.TreeBuilt(ScanFrame.Current?.Caller.Name ?? ScanTally.Current?.Route ?? "unrouted");

        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();
        var loaded = new Dictionary<long, FamilyRow>();
        var wanted = new List<long> { issueId };
        var blockersAsked = unmet is null;

        while (wanted.Count > 0)
        {
            var level = wanted;

            var read = await ReadFamilyRowsAsync(db.Issues.IgnoreQueryFilters().Where(i => level.Contains(i.Id)), terminal, ct);

            foreach (var r in read) loaded[r.Id] = r;

            wanted = read
                .Where(r => r.ParentId is { } parent && !loaded.ContainsKey(parent))
                .Select(r => r.ParentId!.Value)
                .Distinct()
                .ToList();

            // Once the chain is whole: the blockers, walked up by this same loop.
            if (wanted.Count > 0 || blockersAsked) continue;
            blockersAsked = true;
            if (!loaded.Values.Any(r => r.HumanWork == true)) continue;

            unmet!.AddRange(await DependencyGate.UnmetRowsAsync(db, terminal.ToList(), loaded.Keys.ToList(), ct));
            wanted = unmet.Select(r => r.DependsOnId).Where(id => !loaded.ContainsKey(id)).Distinct().ToList();
        }

        // Issues named only, so Disclose can tell a hidden one from none: the
        // children, or - for a caller that draws a card per child, who reads
        // them in full beside the ancestors - their own children.
        var named = new List<(long Id, long ParentId, string Key)>();
        var namedOf = new List<long> { issueId };

        if (childrenInFull)
        {
            var kids = await ReadFamilyRowsAsync(db.Issues.IgnoreQueryFilters().Where(i => i.ParentId == issueId), terminal, ct);
            foreach (var k in kids) loaded[k.Id] = k;
            namedOf = kids.Select(k => k.Id).ToList();
        }

        if (namedOf.Count > 0)
        {
            var stubs = await db.Issues.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.ParentId != null && namedOf.Contains(i.ParentId.Value))
                .Select(i => new { i.Id, ParentId = i.ParentId!.Value, ProjectKey = i.Project!.Key, i.Number })
                .ToListAsync(ct);
            named.AddRange(stubs.Select(c => (c.Id, c.ParentId, IssueKey.Format(c.ProjectKey, c.Number))));
        }

        // Who may set a level across a project line is only asked when the
        // ancestor chain crosses one, so a family that stays in one project
        // reads no more - the same test AncestorChains.ForAsync makes.
        var authority = loaded.Values.Select(r => r.ProjectId).Distinct().Count() > 1
            ? await SetterAuthority.ReadAsync(db, actors, statuses, ct)
            : SetterAuthority.Nobody;

        var omissionRows = await db.RunnerOmissions.IgnoreQueryFilters().AsNoTracking()
            .Where(o => loaded.Keys.Contains(o.IssueId))
            .Select(o => new { o.IssueId, o.RunnerName, o.Reason, o.By, o.At })
            .ToListAsync(ct);

        var candidates = loaded.Keys.Concat(named.Select(c => c.Id)).ToHashSet();
        var visible = db.ScopeUnbounded
            ? null
            : (await db.Issues.AsNoTracking().Where(i => candidates.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct)).ToHashSet();

        var rows = loaded.ToDictionary(
            r => r.Key, r => ((long?)r.Value.ParentId, r.Value.Display, r.Value.Priority, r.Value.PreApproval));
        foreach (var c in named)
            rows.TryAdd(c.Id, (c.ParentId, c.Key, null, null));

        var ownTags = (IReadOnlyList<string>)RunnerTagColumn.Read(ownProjectRunnerTags);
        var noTags = (IReadOnlyList<string>)Array.Empty<string>();

        return new PriorityTree(
            rows,
            loaded.ToDictionary(r => r.Key, r => (r.Value.Type, r.Value.OnePr, r.Value.ProjectOnePr, r.Value.StatusId, r.Value.HasPr, r.Value.Terminal)),
            loaded.ToDictionary(r => r.Key, r => ((IReadOnlyList<string>)RunnerTagColumn.Read(r.Value.RunnerTags), r.Key == issueId ? ownTags : noTags)),
            loaded.ToDictionary(r => r.Key, r => r.Value.Dangerous),
            omissionRows
                .GroupBy(o => o.IssueId)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<(string Runner, string? Reason, string By, DateTimeOffset At)>)
                        g.Select(o => (o.RunnerName, o.Reason, o.By, o.At)).ToList()),
            localModels: loaded.ToDictionary(r => r.Key, r => r.Value.LocalModel),
            humanWork: loaded.ToDictionary(r => r.Key, r => r.Value.HumanWork),
            humanWorkLocal: loaded.Where(r => r.Value.HumanWorkLocal == true).Select(r => r.Key).ToHashSet(),
            projects: loaded.ToDictionary(r => r.Key, r => r.Value.ProjectId),
            setters: loaded.ToDictionary(r => r.Key, r => (r.Value.PreApprovalSetBy, r.Value.PrioritySetBy, r.Value.PrioritySetBySplit)),
            authority: authority,
            visible: visible,
            startedBy: loaded.ToDictionary(r => r.Key, r => r.Value.StartedBy),
            statuses: statuses,
            startedAt: loaded.ToDictionary(r => r.Key, r => r.Value.StartedAt));
    }

    /// <summary>
    /// <see cref="ForFamilyAsync"/>'s rows for the issues <paramref name="which"/> names: the
    /// same columns <see cref="ForAsync"/>'s own read carries, for an ancestor chain
    /// rather than the whole board. Handed a query already past the filters, so each
    /// opt-out stays at the call that makes it.
    /// </summary>
    private static async Task<List<FamilyRow>> ReadFamilyRowsAsync(
        IQueryable<EfHatchIssue> which, HashSet<int> terminal, CancellationToken ct) =>
        (await which.AsNoTracking()
            .Select(i => new
            {
                i.Id, i.ParentId, i.Priority, i.PreApproval, ProjectKey = i.Project!.Key, i.Number,
                i.Type, i.OnePullRequest, ProjectOnePr = i.Project!.OnePullRequest,
                i.StatusId, HasPr = (i.PullRequestUrl != null && i.PullRequestUrl != "") || (i.NoCode != null && i.NoCode != ""),
                i.ProjectId, i.PreApprovalSetBy, i.PrioritySetBy, i.PrioritySetBySplit,
                i.LocalModel, i.HumanWork, i.HumanWorkLocal, i.Dangerous, i.RunnerTags, i.StartedBy, i.StartedAt,
            })
            .ToListAsync(ct))
        .Select(r => new FamilyRow(
            r.Id, r.ParentId, r.Priority, r.PreApproval, IssueKey.Format(r.ProjectKey, r.Number),
            r.Type, r.OnePullRequest, r.ProjectOnePr, r.StatusId, r.HasPr, terminal.Contains(r.StatusId),
            r.ProjectId, r.PreApprovalSetBy, r.PrioritySetBy, r.PrioritySetBySplit,
            r.LocalModel, r.HumanWork, r.HumanWorkLocal, r.Dangerous, r.RunnerTags, r.StartedBy, r.StartedAt))
        .ToList();

    private sealed record FamilyRow(
        long Id, long? ParentId, int? Priority, int? PreApproval, string Display,
        string Type, bool? OnePr, bool ProjectOnePr, int StatusId, bool HasPr, bool Terminal,
        int ProjectId, Guid? PreApprovalSetBy, Guid? PrioritySetBy, bool PrioritySetBySplit,
        int LocalModel, bool? HumanWork, bool? HumanWorkLocal, string? Dangerous, string RunnerTags,
        Guid? StartedBy, DateTimeOffset? StartedAt);

    private static async Task<PriorityTree> ForAsync(HatchContext db, IActorDirectory actors, CancellationToken ct, bool ignoreFilters, HashSet<long>? visible, bool boardsOnly)
    {
        // The one funnel every build passes through, scan or not, so it is
        // counted here and nowhere else. Outside a scan the tag is the route.
        ScanTally.Current?.RecordTreeBuild();
        ScanMetrics.TreeBuilt(ScanFrame.Current?.Caller.Name ?? ScanTally.Current?.Route ?? "unrouted");

        // A build that reads past the caller's scope is board-only unless the
        // reader asks for lists: the dispatcher and every count pass over the
        // issues of a list, while a display path keeps them so a list issue shown
        // to a caller whose scope names it finds itself in the tree.
        var issues = ignoreFilters ? db.Issues.IgnoreQueryFilters() : db.Issues;
        var omissions = ignoreFilters ? db.RunnerOmissions.IgnoreQueryFilters() : db.RunnerOmissions;
        if (boardsOnly)
        {
            issues = issues.BoardsOnly();
            omissions = omissions.BoardsOnly();
        }

        // (Rank, Id): board order, kept on _order below so a caller that used
        // to read Issues a second time purely for that order - the claim
        // lineage, the family gate - can walk this tree instead.
        var rows = await issues.AsNoTracking()
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id, i.ParentId, i.Priority, i.PreApproval, ProjectKey = i.Project!.Key, i.Number,
                i.Type, i.OnePullRequest, ProjectOnePr = i.Project!.OnePullRequest,
                i.StatusId, HasPr = (i.PullRequestUrl != null && i.PullRequestUrl != "") || (i.NoCode != null && i.NoCode != ""), Terminal = i.Status!.IsTerminal,
                i.Rank, i.CreatedAt, i.CreatedBy, i.PullRequestUrl,
                i.RunnerTags, ProjectRunnerTags = i.Project!.RunnerTags, i.Dangerous, ProjectPriority = i.Project!.Priority,
                i.LocalModel, i.HumanWork, i.HumanWorkLocal, i.ProjectId, i.PreApprovalSetBy, i.PrioritySetBy, i.PrioritySetBySplit, i.StartedBy, i.StartedAt, i.WipLimit,
                i.Held, i.StalledAt, i.StalledWhy,
                i.SplitAskedQuestionId,
                ProjectDecisionsLimit = i.Project!.DecisionsLimit,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var authority = await SetterAuthority.ReadAsync(db, actors, statuses, ct);
        var holdQuestions = new HashSet<long>();
        var questions = await Questions.WaitingLevelsAsync(db, ct, ignoreFilters, holdQuestions);

        var omissionRows = await omissions.AsNoTracking()
            .Select(o => new { o.IssueId, o.RunnerName, o.Reason, o.By, o.At })
            .ToListAsync(ct);

        var runsChildren = IssueTypeKinds.RunsChildrenTypes;

        return new PriorityTree(
            rows.ToDictionary(
                r => r.Id,
                r => ((long?)r.ParentId, IssueKey.Format(r.ProjectKey, r.Number), r.Priority, r.PreApproval)),
            rows.ToDictionary(r => r.Id, r => (r.Type, r.OnePullRequest, r.ProjectOnePr, r.StatusId, r.HasPr, r.Terminal)),
            rows.ToDictionary(r => r.Id, r => ((IReadOnlyList<string>)RunnerTagColumn.Read(r.RunnerTags), (IReadOnlyList<string>)RunnerTagColumn.Read(r.ProjectRunnerTags))),
            rows.ToDictionary(r => r.Id, r => r.Dangerous),
            omissionRows
                .GroupBy(o => o.IssueId)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<(string Runner, string? Reason, string By, DateTimeOffset At)>)
                        g.Select(o => (o.RunnerName, o.Reason, o.By, o.At)).ToList()),
            rows.ToDictionary(r => r.Id, r => r.ProjectPriority),
            rows.ToDictionary(r => r.Id, r => r.LocalModel),
            rows.ToDictionary(r => r.Id, r => r.HumanWork),
            rows.Where(r => r.HumanWorkLocal == true).Select(r => r.Id).ToHashSet(),
            rows.ToDictionary(r => r.Id, r => r.ProjectId),
            rows.ToDictionary(r => r.Id, r => (r.PreApprovalSetBy, r.PrioritySetBy, r.PrioritySetBySplit)),
            authority,
            visible,
            rows.ToDictionary(r => r.Id, r => (Guid?)r.StartedBy),
            statuses,
            questions,
            rows.Select(r => r.Id).ToList(),
            rows.ToDictionary(r => r.Id, r => r.Claim),
            rows.Where(r => runsChildren.Contains(r.Type) && r.WipLimit is not null)
                .ToDictionary(r => r.Id, r => new EpicLimit(r.Id, IssueKey.Format(r.ProjectKey, r.Number), r.WipLimit!.Value)),
            rows.ToDictionary(r => r.Id, r => new HealthFacts(r.Rank, r.CreatedAt, r.CreatedBy, r.ProjectKey, r.Number, !string.IsNullOrWhiteSpace(r.PullRequestUrl))),
            rows.ToDictionary(r => r.Id, r => r.StartedAt),
            rows.ToDictionary(r => r.Id, r => (r.Held, r.StalledAt, r.StalledWhy)),
            rows.Where(r => r.ProjectDecisionsLimit is not null)
                .GroupBy(r => r.ProjectId)
                .ToDictionary(g => g.Key, g => (g.First().ProjectKey, g.First().ProjectDecisionsLimit!.Value)),
            rows.Where(r => r.SplitAskedQuestionId is { } named && holdQuestions.Contains(named)).Select(r => r.Id).ToHashSet());
    }

    /// <summary>
    /// What a reader may be told about the links of one issue: whether its
    /// parent, or some child, sits outside the reader's scope, and each
    /// from-key run through the reader's scope. A tree built with no visible
    /// set discloses nothing, and every key passes unchanged.
    /// </summary>
    public Disclosure Disclose(long id) => new(
        _visibleKeys,
        _visible is not null && TryGet(id, out var row) && row.ParentId is { } parent && _rows.ContainsKey(parent) && !_visible.Contains(parent),
        _hiddenChildParents.Contains(id));

    internal bool TryGet(long id, out (long? ParentId, string Key, int? Priority, int? PreApproval) row) => _rows.TryGetValue(id, out row);

    /// <summary>
    /// Every issue the reader may see that has an open hold-level question on it, with how
    /// many. Hold is the strictest level, so an issue whose strictest level is hold has a
    /// count of exactly its hold questions. Closed issues are already out of the question
    /// read, and a parked issue (<see cref="IsParked"/>) is left out, as the Ballot leaves it,
    /// and so is the question a mark to split names.
    /// What the Ambitions page counts as waiting on the reader, with no query of its own.
    /// </summary>
    internal IEnumerable<(long IssueId, int Count)> VisibleHoldQuestions() =>
        _questions
            .Where(q => q.Value.Level == QuestionLevels.HoldName && (_visible is null || _visible.Contains(q.Key)) && !IsParked(q.Key))
            .Select(q => (q.Key, Count: q.Value.Count - (_splitHolds.Contains(q.Key) ? 1 : 0)))
            .Where(q => q.Count > 0);

    /// <summary>Every id this tree holds, in board order - (Rank, Id) as read. What <see cref="IssueClaims.LineageAsync"/>, <see cref="FamilyGate.ForAsync"/> and <see cref="Wip.LoadAsync"/> walk instead of reading <c>Issues</c> a second time.</summary>
    public IReadOnlyList<long> OrderedIds => _order;

    /// <summary>This issue's own nine claim columns, lifted at the same read as everything else - null for an id the tree has none for.</summary>
    internal ClaimSnapshot? Claim(long id) => _claims.GetValueOrDefault(id);

    /// <summary>The project this issue sits in, or 0 for an id the tree has none for - a tree built by hand never crosses a line.</summary>
    internal int ProjectOf(long id) => _projects.GetValueOrDefault(id);

    /// <summary>This epic's own WIP limit, or null where it has none or is not a type that runs children - <see cref="Wip.EpicsAsync"/>'s filter, read once at construction.</summary>
    internal EpicLimit? Epic(long id) => _epics.GetValueOrDefault(id);

    /// <summary>
    /// The row <see cref="FamilyGate.ForAsync"/> and <see cref="Wip.LoadAsync"/>
    /// each used to read off <c>Issues</c> a second time: this issue's parent,
    /// type, key, column, project and who first started it. False for an id
    /// the tree has none for.
    /// </summary>
    internal bool TryGetFamily(long id, out (long? ParentId, string Type, string Key, int StatusId, int ProjectId, Guid? StartedBy) row)
    {
        if (_rows.TryGetValue(id, out var r) && _onePr.TryGetValue(id, out var o))
        {
            row = (r.ParentId, o.Type, r.Key, o.StatusId, _projects.GetValueOrDefault(id), _startedBy.GetValueOrDefault(id));
            return true;
        }

        row = default;
        return false;
    }

    /// <summary>Whether this issue is held by a person, and when and why it was stalled - what <see cref="StalledFold"/> reads. Neither for an id the tree has none for.</summary>
    internal (bool Held, DateTimeOffset? StalledAt, string? StalledWhy) Stall(long id) =>
        _stalls.GetValueOrDefault(id);

    /// <summary>When this issue was first started, or null where it never was or the tree has no row for it.</summary>
    internal DateTimeOffset? StartedAt(long id) => _startedAt.GetValueOrDefault(id);

    /// <summary>Whether two issues sit in one project. An issue the tree has no project for reads as the same, so a tree built by hand never crosses a line.</summary>
    private bool SameProject(long a, long b) =>
        !_projects.TryGetValue(a, out var pa) || !_projects.TryGetValue(b, out var pb) || pa == pb;

    /// <summary>
    /// The level of the project this issue sits in - one of
    /// <see cref="ProjectPriorities.All"/>. Not inherited: a project's level is
    /// its own, read from the issue's own project and never from an ancestor's.
    /// </summary>
    public string ProjectLevel(long issueId) =>
        _projectLevels.TryGetValue(issueId, out var level) ? level : ProjectPriorities.Normal;

    /// <summary>
    /// Whether a person has set this issue aside: its project is paused, or the
    /// priority live on it (its own or an ancestor's) is. It reads the column of
    /// nothing, so a row already in a column that is not done is parked - see
    /// <see cref="IsParked"/>. Only a tree built with the project levels answers it.
    /// </summary>
    public bool IsPaused(long issueId) =>
        ProjectLevel(issueId) == ProjectPriorities.Paused || Effective(issueId).Level == PriorityLevels.Paused;

    /// <summary>Whether this issue is parked: <see cref="IsPaused"/> in a column that is not done.</summary>
    public bool IsParked(long issueId) =>
        IsPaused(issueId) && !(_onePr.TryGetValue(issueId, out var row) && row.Terminal);

    /// <summary>
    /// Whether the level on <paramref name="id"/> may be read by
    /// <paramref name="issueId"/>. Inside one project always: no test is made.
    /// Across a project line only on the setter's authority - a person on
    /// record who is live, in scope of the descendant's project, and able to
    /// set the same level there - so a level with no setter, and every level
    /// set before setters were recorded, never crosses. The one exception is a
    /// pause a session made by splitting (<see cref="EfHatchIssue.PrioritySetBySplit"/>):
    /// it crosses with no setter, until the priority changes. Judged against the
    /// rows read with this tree, so it is live.
    /// </summary>
    private bool HonoursAcross(long id, long issueId, bool preApproval)
    {
        if (SameProject(id, issueId)) return true;
        if (!_projects.TryGetValue(issueId, out var project) || !TryGet(id, out var row)) return false;

        var (preApprovalSetBy, prioritySetBy, bySplit) = _setters.GetValueOrDefault(id);

        return preApproval
            ? _authority.HonoursPreApproval(row.PreApproval!.Value, preApprovalSetBy, project)
            : (bySplit && row.Priority == PriorityLevels.Paused) || _authority.HonoursPriority(prioritySetBy, project);
    }

    /// <summary>
    /// The nearest ancestor whose level the walk passed over at a project
    /// line, per level: its key and the level it carries. Null where nothing
    /// was passed over. Only a level above none (or normal) counts, and only
    /// one the walk reached: an ancestor beyond the level that was honoured is
    /// never looked at.
    /// </summary>
    public (PassedOverLevel? PreApproval, PassedOverLevel? Priority) PassedOver(long issueId) =>
        (PassedOverOf(issueId, true), PassedOverOf(issueId, false));

    private PassedOverLevel? PassedOverOf(long issueId, bool preApproval)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (TryGet(id, out var row))
            {
                if (preApproval)
                {
                    if (row.PreApproval is { } own)
                    {
                        if (HonoursAcross(id, issueId, true)) return null;
                        if (own != PreApprovalLevels.None) return new PassedOverLevel(own, row.Key);
                        // A real None that is not honoured is skipped, not reported -
                        // the same as the walk treats it, which carries on past it.
                    }
                }
                else if (row.Priority is { } level)
                {
                    if (HonoursAcross(id, issueId, false)) return null;
                    if (level != PriorityLevels.Normal) return new PassedOverLevel(level, row.Key);
                    // A real Normal that is not honoured is skipped, not reported -
                    // the same as Effective treats it, which carries on past it.
                }
            }

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return null;
    }

    /// <summary>
    /// The key of this issue's parent where the parent is across a project
    /// line, in progress, and may not pull it - <see cref="FamilyGate.PullHeld"/>,
    /// the very test the queue's hold is made of - or null where nothing was
    /// withheld. See <see cref="IssueDto.PullPassedOver"/>.
    /// </summary>
    public string? PullPassedOver(long issueId)
    {
        if (!TryGet(issueId, out var row) || row.ParentId is not { } parentId) return null;
        if (SameProject(issueId, parentId)) return null;
        if (!_onePr.TryGetValue(issueId, out var own) || !_onePr.TryGetValue(parentId, out var parentOnePr)) return null;
        if (!TryGet(parentId, out var parentRow)) return null;
        if (_statuses.FirstOrDefault(s => s.Id == own.StatusId) is not { } from) return null;

        var parent = new FamilyGate.Parent(parentRow.Key, parentOnePr.Type, parentOnePr.StatusId, true,
            _projects.GetValueOrDefault(parentId), _startedBy.GetValueOrDefault(parentId), _startedAt.GetValueOrDefault(parentId));
        return FamilyGate.PullHeld(parent, _projects.GetValueOrDefault(issueId), from, _statuses, _authority)
            ? parentRow.Key : null;
    }

    /// <summary>
    /// The priority live on this issue: its own, if set, or the nearest
    /// ancestor's that is set - a real Normal stops the walk the same as any
    /// other level; only inherit (no own level) passes through. <c>FromKey</c>
    /// is null when the level found is the issue's own, or when no ancestor
    /// sets one. An ancestor in another project counts only on its setter's
    /// authority; see <see cref="HonoursAcross"/>.
    /// </summary>
    public (int Level, string? FromKey) Effective(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (TryGet(id, out var row) && row.Priority is { } level && HonoursAcross(id, issueId, false))
                return (level, id == issueId ? null : row.Key);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return (PriorityLevels.Normal, null);
    }

    /// <summary>The pause that holds an issue - see <see cref="PriorityTree.Pause"/>: its kind, and the issue whose level it is (none for a project's).</summary>
    internal readonly record struct PauseSource(string Kind, long? IssueId);

    /// <summary>
    /// The pause that holds this issue, or null where none does. The project's is named first, then the
    /// issue's own, then an ancestor's - the order the dispatcher reads them. An ancestor's counts as
    /// <see cref="Effective"/> finds it: the nearest honoured link that sets a level, and only where that
    /// level is paused. Paused here is paused there, so the two cannot disagree.
    /// <paramref name="projectPaused"/> answers whether the issue's project is paused where this tree holds no
    /// project levels (the family tree does not); null reads the tree's own.
    /// </summary>
    internal PauseSource? Pause(long issueId, Func<long, bool>? projectPaused = null)
    {
        if (projectPaused?.Invoke(issueId) ?? ProjectLevel(issueId) == ProjectPriorities.Paused) return new PauseSource(ParkedPauses.Project, null);

        foreach (var (id, priority) in PriorityChain(issueId))
        {
            if (priority is not { } level) continue;
            if (level != PriorityLevels.Paused) return null;
            return new PauseSource(id == issueId ? ParkedPauses.Own : ParkedPauses.Ancestor, id);
        }

        return null;
    }

    /// <summary>The person who set this issue's own priority, or null where nobody is recorded - every level set before setters were kept.</summary>
    internal Guid? PrioritySetter(long id) => _setters.GetValueOrDefault(id).PrioritySetBy;

    /// <summary>
    /// The issues whose own priority can decide this one's, nearest first: the
    /// issue itself, then each ancestor <see cref="Effective"/> would read a
    /// level from - one in another project only where its level today is
    /// honoured. Each comes with its own level today, null where it sets none.
    /// A read of the past walks <see cref="PriorityHistoryChain"/> instead.
    /// </summary>
    internal IReadOnlyList<(long Id, int? Priority)> PriorityChain(long issueId)
    {
        var chain = new List<(long, int?)>();
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (!TryGet(id, out var row)) break;
            if (HonoursAcross(id, issueId, false)) chain.Add((id, row.Priority));
            at = row.ParentId;
        }

        return chain;
    }

    /// <summary>
    /// One link of <see cref="PriorityHistoryChain"/>: the issue, whether it is in another project than the
    /// issue the walk started at, whether the level on its row is honoured there today, and that level where it is.
    /// </summary>
    internal readonly record struct HistoryLink(long Id, int? Priority, bool Across, bool HonouredToday);

    /// <summary>
    /// The issue and every ancestor above it, nearest first, for reading the past: unlike
    /// <see cref="PriorityChain"/>, an ancestor in another project stays in the walk though its level today is
    /// not honoured, since a lifted pause leaves no level and no setter on the row. <see cref="PauseTrail"/>
    /// judges each past level of such a link by who set it.
    /// </summary>
    internal IReadOnlyList<HistoryLink> PriorityHistoryChain(long issueId)
    {
        var chain = new List<HistoryLink>();
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (!TryGet(id, out var row)) break;
            var honoured = HonoursAcross(id, issueId, false);
            chain.Add(new HistoryLink(id, honoured ? row.Priority : null, !SameProject(id, issueId), honoured));
            at = row.ParentId;
        }

        return chain;
    }

    /// <summary>
    /// Whether a priority set by <paramref name="setter"/> may be honoured on <paramref name="issueId"/> across a
    /// project line, as of today's authority - see <see cref="SetterAuthority.HonoursPriority"/>.
    /// </summary>
    internal bool HonoursSetter(Guid? setter, long issueId) =>
        _projects.TryGetValue(issueId, out var project) && _authority.HonoursPriority(setter, project);

    /// <summary>
    /// The pre-approval live on this issue: its own, if set, or the nearest
    /// ancestor's that is set - a real None is a level and stops the walk;
    /// only inherit passes through. <c>FromKey</c> is null when the level
    /// found is the issue's own, or when nothing above it is set. An
    /// ancestor in another project counts only on its setter's authority; see
    /// <see cref="HonoursAcross"/>.
    /// </summary>
    public (int Level, string? FromKey) EffectivePreApproval(long issueId)
    {
        var (level, fromKey, _) = EffectivePreApprovalRow(issueId);
        return (level, fromKey);
    }

    /// <summary>
    /// Who set the pre-approval <see cref="EffectivePreApproval"/> honours -
    /// <see cref="PreApprovalSetBy"/> of the same row the walk settled on, so
    /// the two can never name a different row. Null where the honoured level
    /// has no setter, including where nothing above is set.
    /// </summary>
    public Guid? PreApprovalSetter(long issueId)
    {
        var (_, _, rowId) = EffectivePreApprovalRow(issueId);
        return rowId is { } id ? _setters.GetValueOrDefault(id).PreApprovalSetBy : null;
    }

    /// <summary>
    /// The walk <see cref="EffectivePreApproval"/> and <see cref="PreApprovalSetter"/>
    /// both read: the level, the key it is from, and the id of the row that
    /// carries it - null for every one of the three where nothing is set
    /// anywhere up the chain.
    /// </summary>
    private (int Level, string? FromKey, long? RowId) EffectivePreApprovalRow(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (TryGet(id, out var row) && row.PreApproval is { } own && HonoursAcross(id, issueId, true))
                return (own, id == issueId ? null : row.Key, id);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return (PreApprovalLevels.None, null, null);
    }

    /// <summary>
    /// The local-model level live on this issue: its own, if set, or the
    /// nearest ancestor's that is not None. <c>FromKey</c> is null when the
    /// level found is the issue's own, or when the walk never leaves None.
    /// </summary>
    public (int Level, string? FromKey) EffectiveLocalModel(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_localModels.TryGetValue(id, out var level) && level != LocalModelLevels.None)
                return (level, id == issueId || !TryGet(id, out var row) ? null : row.Key);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return (LocalModelLevels.None, null);
    }

    /// <summary>
    /// Who works this issue, live: its own override, if set, or the nearest
    /// ancestor's that is not inherit. <c>Own</c> is this issue's own
    /// override. <c>FromKey</c> is null when the value found is the issue's
    /// own, or when the walk never leaves inherit - with nothing set at all,
    /// <c>Human</c> is false (agent). Unlike a level, the walk stops at an
    /// explicit <c>false</c> (agent) the same as at <c>true</c> (human), so a
    /// child can opt back out from under a human ancestor.
    /// </summary>
    public (bool Human, bool? Own, string? FromKey) EffectiveHumanWork(long issueId)
    {
        _humanWork.TryGetValue(issueId, out var own);
        var (human, _, fromKey) = HumanWorkWalk(issueId);
        return (human, own, fromKey);
    }

    /// <summary>
    /// The walk <see cref="EffectiveHumanWork"/> makes, and the id it stopped at
    /// (null where nothing was set), so a caller can ask whether that issue is
    /// local. Reading the mark here, off the stopping issue, is what lets a
    /// child under a local parent read local, and a child set to agent not.
    /// </summary>
    private (bool Human, long? StoppedAt, string? FromKey) HumanWorkWalk(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_humanWork.TryGetValue(id, out var value) && value is { } human)
                return (human, id, id == issueId || !TryGet(id, out var row) ? null : row.Key);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return (false, null, null);
    }

    /// <summary>Whether the value <see cref="EffectiveHumanWork"/> found is the local one.</summary>
    public bool EffectiveHumanWorkIsLocal(long issueId) =>
        HumanWorkWalk(issueId) is { Human: true, StoppedAt: { } at } && _humanWorkLocal.Contains(at);

    /// <summary>
    /// <see cref="EffectiveHumanWork"/> and this issue's own override as wire
    /// names - <see cref="HumanWorkValues"/> - for a DTO: <c>human</c>,
    /// <c>local</c>, <c>agent</c>, or for <c>Own</c> also <c>inherit</c>.
    /// <c>FromKey</c> is as <see cref="EffectiveHumanWork"/> has it.
    /// </summary>
    public (string Effective, string Own, string? FromKey) HumanWorkNames(long issueId)
    {
        _humanWork.TryGetValue(issueId, out var own);
        var (human, stoppedAt, fromKey) = HumanWorkWalk(issueId);
        return (
            HumanWorkValues.Name(human, stoppedAt is { } at && _humanWorkLocal.Contains(at)),
            HumanWorkValues.Name(own, _humanWorkLocal.Contains(issueId)),
            fromKey);
    }

    /// <summary>
    /// The runner tags live on this issue: the project's own, then each
    /// ancestor's own root-most to nearest, then the issue's own - each
    /// deduplicated against what came before, so first occurrence wins.
    /// <c>From</c> names every non-empty contributor in that same order,
    /// excluding the issue's own row even when it carries tags.
    /// </summary>
    public (IReadOnlyList<string> All, IReadOnlyList<RunnerTagSourceDto> From) EffectiveRunnerTags(long issueId)
    {
        var seen = new HashSet<long>();
        var chain = new List<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            chain.Add(id);
            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        chain.Reverse();

        var all = new List<string>();
        var from = new List<RunnerTagSourceDto>();
        var has = new HashSet<string>(StringComparer.Ordinal);

        void Add(IReadOnlyList<string> tags)
        {
            foreach (var tag in tags)
                if (has.Add(tag)) all.Add(tag);
        }

        if (_runnerTags.TryGetValue(issueId, out var self))
        {
            Add(self.Project);
            if (self.Project.Count > 0 && TryGet(issueId, out var selfRow)
                && IssueKey.TryParse(selfRow.Key, out var projectKey, out _))
                from.Add(new RunnerTagSourceDto(RunnerTagSourceKinds.Project, projectKey, self.Project));
        }

        foreach (var id in chain)
        {
            if (!_runnerTags.TryGetValue(id, out var tags)) continue;

            Add(tags.Own);

            if (id != issueId && tags.Own.Count > 0 && TryGet(id, out var row))
                from.Add(new RunnerTagSourceDto(RunnerTagSourceKinds.Issue, row.Key, tags.Own));
        }

        return (all, from);
    }

    /// <summary>
    /// The runners this issue's own rows omit, by runner name (ordinal) for a
    /// stable read. Empty where it has none; <c>FromKey</c> is always null.
    /// </summary>
    public IReadOnlyList<RunnerOmissionDto> OwnOmittedRunners(long issueId)
    {
        if (!_omissions.TryGetValue(issueId, out var own)) return [];

        return own
            .OrderBy(x => x.Runner, StringComparer.Ordinal)
            .Select(x => new RunnerOmissionDto(x.Runner, x.Reason, x.By, x.At, null))
            .ToList();
    }

    /// <summary>
    /// The runners omitted on this issue: each ancestor's own rows root-most
    /// first, then the issue's own, deduplicated by runner name (ordinal) so
    /// the root-most contributor wins. <c>FromKey</c> is null for an entry the
    /// issue itself carries, else the ancestor's key.
    /// </summary>
    public IReadOnlyList<RunnerOmissionDto> EffectiveOmittedRunners(long issueId)
    {
        var seen = new HashSet<long>();
        var chain = new List<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            chain.Add(id);
            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        chain.Reverse();

        var all = new List<RunnerOmissionDto>();
        var has = new HashSet<string>(StringComparer.Ordinal);

        foreach (var id in chain)
        {
            if (!_omissions.TryGetValue(id, out var own)) continue;

            var fromKey = id == issueId ? null : TryGet(id, out var row) ? row.Key : null;

            foreach (var o in own.OrderBy(x => x.Runner, StringComparer.Ordinal))
                if (has.Add(o.Runner))
                    all.Add(new RunnerOmissionDto(o.Runner, o.Reason, o.By, o.At, fromKey));
        }

        return all;
    }

    /// <summary>
    /// The dangerous reason live on this issue: its own, if it carries one, or
    /// the nearest ancestor's. <c>FromKey</c> is null when the reason found is
    /// the issue's own, or when the walk finds none.
    /// </summary>
    public (string? Reason, string? FromKey) EffectiveDangerous(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_dangerous.TryGetValue(id, out var reason) && !string.IsNullOrEmpty(reason) && TryGet(id, out var row))
                return (reason, id == issueId ? null : row.Key);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return (null, null);
    }

    /// <summary>
    /// The nearest ambition strictly above this issue, at any depth, or null where
    /// none stands above it - an ambition is not its own ambition. The walk does
    /// not stop at a project line, as <see cref="EffectiveDangerous"/> does not.
    /// </summary>
    public long? AmbitionAbove(long issueId)
    {
        var seen = new HashSet<long> { issueId };
        var at = TryGet(issueId, out var own) ? own.ParentId : null;

        while (at is { } id && seen.Add(id))
        {
            if (_onePr.TryGetValue(id, out var row) && row.Type == "ambition") return id;
            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return null;
    }

    /// <summary>
    /// The ambition this issue stands on or hangs beneath, as
    /// <see cref="IssueServesController.AmbitionAboveAsync"/> reads it from the database: an
    /// ambition answers with itself, and the walk ends in null at a row this reader's scope
    /// hides. False where the walk reaches a row this tree does not hold (a list's issue, which
    /// a board-only tree leaves out), so the caller can read that one the old way; the id is
    /// then not an answer.
    /// </summary>
    internal bool TryAmbitionAtOrAbove(long issueId, out long? ambitionId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_visible is not null && !_visible.Contains(id)) { ambitionId = null; return true; }

            if (!_onePr.TryGetValue(id, out var row) || !_rows.TryGetValue(id, out var found))
            {
                ambitionId = null;
                return false;
            }

            if (row.Type == "ambition") { ambitionId = id; return true; }
            at = found.ParentId;
        }

        ambitionId = null;
        return true;
    }

    /// <summary>The display key of an issue this tree holds, or null for one it does not.</summary>
    internal string? KeyOf(long id) => _rows.TryGetValue(id, out var row) ? row.Key : null;

    /// <summary>Whether this issue is neither in a terminal column nor a deferred one. False for an id the tree has none for.</summary>
    internal bool IsOpen(long id) =>
        _onePr.TryGetValue(id, out var row)
        && !row.Terminal
        && !_statuses.Any(s => s.Id == row.StatusId && s.IsDeferred);

    /// <summary>
    /// The strictest open question on this issue or any ancestor: its level, the
    /// number of questions at that level, and the key it was found on, which is
    /// null for the issue's own. A tie in level keeps the nearer issue. Like
    /// <see cref="EffectiveDangerous"/> the walk does not stop at a project line.
    /// A question asked on an ambition holds only the ambition itself -
    /// <see cref="QuestionLevels.Reaches"/> - unless this issue is dangerous, its
    /// own flag or an ancestor's, in which case the ambition's question still
    /// reaches it.
    /// </summary>
    public (string Level, int Count, string? FromKey)? EffectiveQuestion(long issueId)
    {
        var dangerous = EffectiveDangerous(issueId).Reason is not null;
        var seen = new HashSet<long>();
        long? at = issueId;
        (string Level, int Count, string? FromKey)? best = null;

        while (at is { } id && seen.Add(id))
        {
            if (_questions.TryGetValue(id, out var q) && TryGet(id, out var row)
                && QuestionLevels.Reaches(_onePr.TryGetValue(id, out var onePrRow) ? onePrRow.Type : "", id == issueId, dangerous)
                && (best is null || QuestionLevels.Rank(q.Level) < QuestionLevels.Rank(best.Value.Level)))
                best = (q.Level, q.Count, id == issueId ? null : row.Key);

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return best;
    }

    /// <summary>
    /// Whether the tasks of a story or a bug share one branch and pull request,
    /// live on this issue: the nearest story or bug at or above it, and that
    /// parent's own override if it carries one, else its project's default. An
    /// issue with no story or bug above it - an epic, or a task filed straight
    /// under one - is off, because there is no pull request it could share.
    /// </summary>
    /// <remarks>
    /// <c>Own</c> is this issue's own override, which only a story or a bug
    /// carries. <c>FromKey</c> is the story or bug the value was read from, and
    /// is null when that is the issue itself or when there is none at all; with
    /// a null <c>FromKey</c> and a null <c>Own</c>, the value came from the
    /// project. Derived at read and never copied, the same as
    /// <see cref="EffectivePreApproval"/>.
    /// </remarks>
    public (bool OnePr, bool? Own, string? FromKey) EffectiveOnePr(long issueId)
    {
        _onePr.TryGetValue(issueId, out var self);
        var own = self.Type is "story" or "bug" ? self.OnePr : null;

        if (SharerAbove(issueId) is not { } story) return (false, own, null);

        var row = _onePr[story];
        return (row.OnePr ?? row.ProjectOnePr, own, story == issueId ? null : _rows[story].Key);
    }

    /// <summary>Whether any issue names this one as its parent, whatever its own column.</summary>
    public bool HasChildren(long issueId) => _parents.Contains(issueId);

    /// <summary>
    /// The ids of the <c>work</c> tickets that have a child, whatever the reader's scope. A query cannot call
    /// <see cref="IssueTypeKinds.RunsAs"/>, so the board hands this list to SQL to tell a work ticket that runs as
    /// an epic from one that runs as a story.
    /// </summary>
    public List<long> WorkWithChildren() =>
        _parents.Where(id => _onePr.TryGetValue(id, out var row) && row.Type == "work").ToList();

    /// <summary>
    /// The nearest story or bug at or above an issue, or null. The one walk
    /// every one-PR question is asked through, so they cannot come to pick
    /// different parents.
    /// </summary>
    private long? SharerAbove(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_onePr.TryGetValue(id, out var row) && row.Type is "story" or "bug") return id;

            at = TryGet(id, out var found) ? found.ParentId : null;
        }

        return null;
    }

    /// <summary>
    /// The story or bug whose pull request this task is waiting on, or null - a
    /// task under a story or bug that shares one pull request, that has pushed
    /// to the parent's branch and stands in the review column or past it, with no pull
    /// request of its own.
    /// </summary>
    /// <remarks>
    /// Such a task is finished as far as its parent is concerned - the next
    /// sibling is pulled, an edge between siblings clears, and the parent moves
    /// on to open the one pull request - and it is not finished as far as the
    /// board is concerned: it ends in a terminal column only when that pull
    /// request merges. A task with a pull request of its own is not waiting on
    /// the parent's, and neither is one that declared itself finished with no
    /// code (<see cref="NoCode"/>): it has nothing on the parent's branch, so it
    /// closes on its pre-approval or waits in review on its own. See <see cref="SharedStoryOf"/> for who shares, and
    /// <c>docs/hatch.md</c>, "One pull request".
    /// </remarks>
    public string? WaitingOn(long issueId, List<EfHatchStatus> statuses) =>
        _onePr.TryGetValue(issueId, out var row)
        && SharedStoryOf(issueId) is { } story
        && Columns.AtOrPastReview(statuses, row.StatusId)
            ? _rows[story].Key
            : null;

    /// <summary>
    /// Every task waiting on a story's or bug's pull request, with that parent's key -
    /// <see cref="WaitingOn"/> asked of the whole board, with the column test
    /// worked out once instead of once a task.
    /// </summary>
    public Dictionary<long, string> WaitingIds(List<EfHatchStatus> statuses)
    {
        var lane = Columns.AtOrPastReviewIds(statuses);
        var waiting = new Dictionary<long, string>();
        if (lane.Count == 0) return waiting;

        foreach (var (id, row) in _onePr)
            if (row.Type == "task" && !row.HasPr && lane.Contains(row.StatusId) && SharedStoryOf(id) is { } story)
                waiting[id] = _rows[story].Key;

        return waiting;
    }

    /// <summary>
    /// Every task waiting on this story's or bug's pull request - see <see cref="WaitingOn"/>.
    /// What a merged story or bug takes to its own terminal column with it.
    /// </summary>
    public IReadOnlyList<long> WaitingUnder(long storyId, List<EfHatchStatus> statuses) =>
        !_rows.TryGetValue(storyId, out var story)
            ? []
            : WaitingIds(statuses).Where(r => r.Value == story.Key).Select(r => r.Key).Order().ToList();

    /// <summary>
    /// The story or bug a task shares the pull request of, by its row and with no
    /// regard to where the task stands - the question the claim lineage, the
    /// dependency gate and the branch a dispatch is named for ask about tasks
    /// that are not yet, or no longer, waiting. Null for anything that is not a
    /// task under a story or bug that shares, for a task that already has a
    /// pull request of its own, and for a task whose parent is in a terminal
    /// column: that parent's pull request has merged, so there is none left to share.
    /// </summary>
    public long? SharedStoryOf(long issueId)
    {
        if (!_onePr.TryGetValue(issueId, out var self) || self.Type != "task" || self.HasPr) return null;
        if (SharerAbove(issueId) is not { } story) return null;

        var row = _onePr[story];
        return !row.Terminal && (row.OnePr ?? row.ProjectOnePr) ? story : null;
    }
}

// ---- Dependencies ----

/// <summary>
/// Every unmet dependency on the board, read once, and the question "what
/// stands in this issue's way" answered against it.
///
/// <para>Unmet means the issue waited on is not in a terminal column.
/// Merged, not merely up for review - anything softer and the second story
/// starts on top of the first one's unmerged branch, which is the failure
/// the whole feature exists to prevent.</para>
/// </summary>
/// <remarks>
/// One gate serves the whole pass and another serves a single named issue,
/// and they cannot come to disagree about what "unmet" means because there
/// is one definition and both call it. Two board-wide reads for a single
/// dispatch is the deliberate trade: the table is small, and a scan that
/// could disagree with a named dispatch is precisely the bug the queue
/// endpoint exists to expose.
/// </remarks>
public sealed class DependencyGate
{
    /// <summary>A gate that blocks nothing, for a refused scan - so <c>Scan.Gate</c> is never null and no call site needs a <c>!</c>.</summary>
    public static readonly DependencyGate None = new([], PriorityTree.Empty);

    private readonly Dictionary<long, List<(long Id, string Key)>> _unmetByIssue;
    private readonly PriorityTree _tree;

    private DependencyGate(
        Dictionary<long, List<(long Id, string Key)>> unmetByIssue, PriorityTree tree)
    {
        _unmetByIssue = unmetByIssue;
        _tree = tree;
    }

    public static async Task<DependencyGate> ForAsync(
        HatchContext db, IActorDirectory actors, List<EfHatchStatus> statuses, CancellationToken ct, PriorityTree? tree = null)
    {
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToList();
        var unmet = await UnmetRowsAsync(db, terminal, holderIds: null, ct);

        tree ??= await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        return From(unmet, statuses, tree);
    }

    /// <summary>
    /// The edges whose far end is not in a terminal column, and nothing else: every
    /// one on the board, or those <paramref name="holderIds"/> hold. Ordered by the
    /// blocker's key so the sentence a fold prints is stable between two passes over
    /// an unchanged board.
    /// </summary>
    internal static Task<List<UnmetRow>> UnmetRowsAsync(
        HatchContext db, List<int> terminalIds, List<long>? holderIds, CancellationToken ct)
    {
        // Every edge in the house: a blocker in a project the caller cannot see
        // still blocks. What leaves is an id and a key, as before.
        var edges = db.Dependencies.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(d => !terminalIds.Contains(d.DependsOn!.StatusId));
        if (holderIds is not null) edges = edges.Where(d => holderIds.Contains(d.IssueId));

        return edges
            .OrderBy(d => d.DependsOn!.Project!.Key).ThenBy(d => d.DependsOn!.Number)
            .Select(d => new UnmetRow(d.IssueId, d.DependsOnId, d.DependsOn!.Project!.Key, d.DependsOn!.Number))
            .ToListAsync(ct);
    }

    /// <summary>The gate over edges already read, judged against <paramref name="tree"/>.</summary>
    internal static DependencyGate From(List<UnmetRow> rows, List<EfHatchStatus> statuses, PriorityTree tree)
    {
        // The one exception to "satisfied means done": a task under a story or
        // bug that shares one pull request, waiting on its pull request,
        // satisfies an edge from a sibling task under the same parent. Building on a
        // sibling's unmerged commits is the point of a shared branch, and the
        // sibling it waits on can only reach a terminal column once the whole
        // parent does - so holding the edge would hold the parent for ever.
        // Edges to or from anything outside that parent stay as strict as ever.
        var unmet = rows.Where(r => !SharesBranch(tree, statuses, r.IssueId, r.DependsOnId));

        return new DependencyGate(
            unmet.GroupBy(r => r.IssueId).ToDictionary(
                g => g.Key,
                g => g.Select(r => (r.DependsOnId, IssueKey.Format(r.ProjectKey, r.Number))).ToList()),
            tree);
    }

    /// <summary>
    /// Whether an edge is met by a shared branch: the issue waited on is a task waiting on its
    /// story's pull request, and the one waiting is a sibling under the same story.
    /// </summary>
    internal static bool SharesBranch(PriorityTree tree, List<EfHatchStatus> statuses, long issueId, long dependsOnId) =>
        tree.WaitingOn(dependsOnId, statuses) is not null
        && tree.SharedStoryOf(issueId) is { } story
        && tree.SharedStoryOf(dependsOnId) == story;

    /// <summary>
    /// The unmet edges standing in this issue's way: its own, or - where it
    /// has none - the nearest ancestor's that does. Empty when nothing is
    /// in the way.
    /// </summary>
    /// <remarks>
    /// The nearest holder, and only it. Naming every holder in a tree would
    /// be a paragraph where a fold gets a sentence, and it would still be a
    /// sentence about the nearest one afterwards: clearing that holder is
    /// what the reader has to do next, and the pass after it says what is
    /// behind it. One walk rather than the rule written twice, which is
    /// also how an ancestor's dependency reaches everything below it.
    /// </remarks>
    public IReadOnlyList<UnmetEdge> Unmet(long issueId)
    {
        var seen = new HashSet<long>();
        long? at = issueId;

        while (at is { } id && seen.Add(id))
        {
            if (_unmetByIssue.TryGetValue(id, out var blockers))
            {
                var holder = id == issueId ? null : _tree.TryGet(id, out var row) ? row.Key : null;
                return blockers.Select(b => new UnmetEdge(b.Key, holder, b.Id)).ToList();
            }

            at = _tree.TryGet(id, out var found) ? found.ParentId : null;
        }

        return [];
    }

    /// <summary>The priority live on this issue - see <see cref="PriorityTree.Effective"/>.</summary>
    /// <summary>The gate's tree read for a reader whose scope holds <paramref name="visible"/> - see <see cref="PriorityTree.WithVisible"/>.</summary>
    public PriorityTree ForReader(HashSet<long>? visible) => _tree.WithVisible(visible);

    public (int Level, string? FromKey) Effective(long issueId) => _tree.Effective(issueId);

    /// <summary>The level of this issue's project - see <see cref="PriorityTree.ProjectLevel"/>.</summary>
    public string ProjectLevel(long issueId) => _tree.ProjectLevel(issueId);

    /// <summary>Whether a person has set this issue aside - see <see cref="PriorityTree.IsPaused"/>.</summary>
    public bool IsPaused(long issueId) => _tree.IsPaused(issueId);

    /// <summary>The pre-approval live on this issue - see <see cref="PriorityTree.EffectivePreApproval"/>.</summary>
    public (int Level, string? FromKey) EffectivePreApproval(long issueId) => _tree.EffectivePreApproval(issueId);

    /// <summary>Who set the pre-approval live on this issue - see <see cref="PriorityTree.PreApprovalSetter"/>.</summary>
    public Guid? PreApprovalSetter(long issueId) => _tree.PreApprovalSetter(issueId);

    /// <summary>The levels passed over at a project line - see <see cref="PriorityTree.PassedOver"/>.</summary>
    public (PassedOverLevel? PreApproval, PassedOverLevel? Priority) PassedOver(long issueId) => _tree.PassedOver(issueId);

    /// <summary>The key of the parent across a project line that may not pull this issue - see <see cref="PriorityTree.PullPassedOver"/>.</summary>
    public string? PullPassedOver(long issueId) => _tree.PullPassedOver(issueId);

    /// <summary>The local-model level live on this issue - see <see cref="PriorityTree.EffectiveLocalModel"/>.</summary>
    public (int Level, string? FromKey) EffectiveLocalModel(long issueId) => _tree.EffectiveLocalModel(issueId);

    /// <summary>Who works this issue, live - see <see cref="PriorityTree.EffectiveHumanWork"/>.</summary>
    public (bool Human, bool? Own, string? FromKey) EffectiveHumanWork(long issueId) => _tree.EffectiveHumanWork(issueId);

    /// <summary>Whether that value is local - see <see cref="PriorityTree.EffectiveHumanWorkIsLocal"/>.</summary>
    public bool EffectiveHumanWorkIsLocal(long issueId) => _tree.EffectiveHumanWorkIsLocal(issueId);

    /// <summary>The wire names, for a DTO - see <see cref="PriorityTree.HumanWorkNames"/>.</summary>
    public (string Effective, string Own, string? FromKey) HumanWorkNames(long issueId) => _tree.HumanWorkNames(issueId);

    /// <summary>Whether one pull request is shared across the story or bug this issue sits under - see <see cref="PriorityTree.EffectiveOnePr"/>.</summary>
    public (bool OnePr, bool? Own, string? FromKey) EffectiveOnePr(long issueId) => _tree.EffectiveOnePr(issueId);

    /// <summary>The runner tags live on this issue - see <see cref="PriorityTree.EffectiveRunnerTags"/>.</summary>
    public (IReadOnlyList<string> All, IReadOnlyList<RunnerTagSourceDto> From) EffectiveRunnerTags(long issueId) => _tree.EffectiveRunnerTags(issueId);

    /// <summary>The dangerous reason live on this issue - see <see cref="PriorityTree.EffectiveDangerous"/>.</summary>
    public (string? Reason, string? FromKey) EffectiveDangerous(long issueId) => _tree.EffectiveDangerous(issueId);
    public long? AmbitionAbove(long issueId) => _tree.AmbitionAbove(issueId);

    /// <summary>The strictest open question on this issue or an ancestor - see <see cref="PriorityTree.EffectiveQuestion"/>.</summary>
    public (string Level, int Count, string? FromKey)? EffectiveQuestion(long issueId) => _tree.EffectiveQuestion(issueId);

    /// <summary>The runners this issue's own rows omit - see <see cref="PriorityTree.OwnOmittedRunners"/>.</summary>
    public IReadOnlyList<RunnerOmissionDto> OwnOmittedRunners(long issueId) => _tree.OwnOmittedRunners(issueId);

    /// <summary>The runners omitted on this issue - see <see cref="PriorityTree.EffectiveOmittedRunners"/>.</summary>
    public IReadOnlyList<RunnerOmissionDto> EffectiveOmittedRunners(long issueId) => _tree.EffectiveOmittedRunners(issueId);

    /// <summary>The story or bug whose pull request this task is waiting on, or null - see <see cref="PriorityTree.WaitingOn"/>.</summary>
    public string? WaitingOn(long issueId, List<EfHatchStatus> statuses) => _tree.WaitingOn(issueId, statuses);

    /// <summary>The story or bug this task shares the branch and pull request of, or null - see <see cref="PriorityTree.SharedStoryOf"/>.</summary>
    public long? SharedStoryOf(long issueId) => _tree.SharedStoryOf(issueId);
}

/// <summary>
/// One thing being waited on. <see cref="HolderKey"/> is null when the edge
/// is the issue's own, and the ancestor's key when it is not.
/// <see cref="BlockerId"/> is the blocker's issue id, for the fold that names
/// who it waits on.
/// </summary>
public sealed record UnmetEdge(string BlockerKey, string? HolderKey, long BlockerId);

/// <summary>One dependency edge whose far end is not done, as <see cref="DependencyGate.UnmetRowsAsync"/> reads it.</summary>
public sealed record UnmetRow(long IssueId, long DependsOnId, string ProjectKey, int Number);

// ---- Human work ----

/// <summary>
/// Whether open human work can be started. One test and one reading for the board, the cards, the issue
/// and the work read, so they cannot disagree. A ticket is blocked while it is paused, while its own start
/// date is ahead, or while <see cref="DependencyGate.Unmet"/> names something.
/// </summary>
internal static class HumanWorkStates
{
    /// <summary>What was found, before a reader's scope is laid over it.</summary>
    internal sealed record Reading(bool Paused, string? StartsAt, IReadOnlyList<UnmetEdge> Unmet)
    {
        public bool Ready => !Paused && StartsAt is null && Unmet.Count == 0;
    }

    /// <summary>Human work, and not local, in a column that is neither done nor deferred.</summary>
    public static bool IsOpen(PriorityTree tree, long id, EfHatchStatus column) =>
        !column.IsTerminal && !column.IsDeferred
        && tree.EffectiveHumanWork(id).Human && !tree.EffectiveHumanWorkIsLocal(id);

    /// <param name="paused">Whether <see cref="ParkedRead.ForAsync"/> found the ticket, which reads the project's pause too.</param>
    public static Reading Read(
        DependencyGate gate, long id, DateTimeOffset? readyAt, bool hasTime, bool paused, long today, int offsetMinutes) =>
        new(paused,
            Dispatch.IsWaiting(readyAt, hasTime, today, offsetMinutes) ? IssueMoment.Format(readyAt, hasTime) : null,
            gate.Unmet(id));

    /// <summary>
    /// What this reader is told. A blocker they may not see still blocks and gives no key. Call it before the
    /// DTO is built: it can add to <see cref="Disclosure.FromBeyondScope"/>.
    /// </summary>
    public static HumanWorkStateDto Shown(Reading reading, Disclosure disclosed)
    {
        var waitsOn = reading.Unmet.Where(e => disclosed.Sees(e.BlockerKey)).Select(e => e.BlockerKey).ToList();
        var from = reading.Unmet.Count == 0
            ? null
            : disclosed.Key(DisclosedValues.HumanWorkWaitsOn, reading.Unmet[0].HolderKey);

        return new HumanWorkStateDto(reading.Ready, reading.StartsAt, waitsOn, from, waitsOn.Count < reading.Unmet.Count);
    }
}

// ---- Family ----

/// <summary>
/// Every issue's direct children, read once as <c>(Id, ParentId, StatusId)</c>
/// in board order, and which of them are open - the input to the fold that
/// keeps an issue with unfinished children out of review.
/// </summary>
public sealed class FamilyGate
{
    /// <summary>A gate that folds nothing, for a refused scan - so <c>Scan.Family</c> is never null.</summary>
    public static readonly FamilyGate None = new([], [], [], [], [], [], [], [], SetterAuthority.Nobody, [], [], []);

    /// <summary>
    /// The sentence for an issue with nothing filed under it at all - shared
    /// by every fold that reaches a childless parent, written once here.
    /// </summary>
    public const string NothingUnder = "nothing is filed under it - an epic runs its stories, and it has none";

    /// <summary>
    /// One issue's own parent, as <see cref="ParentOf"/> answers it - see HA-113.
    /// <c>OtherProject</c> is true where the parent sits in a different project
    /// from the child, which a pull crosses only on the starter's say - see
    /// <see cref="PullHeld"/>. <c>ProjectId</c> and <c>StartedBy</c> are
    /// trailing and optional so an existing construction still compiles; the
    /// pull across a line reads both - see HA-2481 and HA-2482.
    /// </summary>
    public sealed record Parent(string Key, string Type, int StatusId, bool OtherProject = false, int ProjectId = 0, Guid? StartedBy = null, DateTimeOffset? StartedAt = null)
    {
        /// <summary>Whether this parent runs its children as an epic does. Being a parent, it has one.</summary>
        public bool RunsChildren => IssueTypeKinds.RunsChildren(Type, hasChildren: true);
    }

    private readonly Dictionary<long, List<long>> _children;
    private readonly HashSet<long> _open;
    private readonly Dictionary<long, int> _statusById;
    private readonly Dictionary<long, (long? ParentId, string Type, string Key, int StatusId, int ProjectId, Guid? StartedBy)> _byId;
    private readonly HashSet<long> _waiting;
    private readonly Dictionary<long, long> _sharedStory;
    private readonly HashSet<long> _changelogTasks;
    private readonly Dictionary<long, int> _projectById;
    private readonly SetterAuthority _authority;

    // When each issue was first started, copied off the tree - what
    // SentBackAncestor reads. An issue with no entry was never started.
    private Dictionary<long, DateTimeOffset?> _startedAt = new();

    // Each ambition whose last pass ended after the room last changed, and when
    // that pass ended - the ones PassFold leaves alone until room opens again.
    private readonly Dictionary<long, DateTimeOffset> _settledPass;

    // Each settled ambition's own verdict: whether every capability holds, and
    // whether its budget is spent - what PassFold folds a settled pass with
    // instead of today's sentence. An ambition with no settled pass has no
    // entry, and PassFold never looks for one.
    private readonly Dictionary<long, (bool Complete, bool BudgetSpent)> _finished;

    // The settled ambitions, neither complete nor budget spent, whose pass
    // filed nothing and asked nothing - see IdlePassesAsync.
    private readonly HashSet<long> _idle;

    // Set only on the copy WithPullsHonoured returns: every pull across a
    // project line reads as honoured, for the question "would this carry now".
    private bool _honourAcross;

    // Set where ForAsync was told to read structure only: no changelog tasks and no
    // settled passes were read, so the two members that need them refuse to answer.
    private bool _structureOnly;

    /// <summary>What a parent's starter may do across a project line - see <see cref="PullHeld"/>.</summary>
    public SetterAuthority Authority => _authority;

    private FamilyGate(
        Dictionary<long, List<long>> children, HashSet<long> open, Dictionary<long, int> statusById,
        Dictionary<long, (long? ParentId, string Type, string Key, int StatusId, int ProjectId, Guid? StartedBy)> byId, HashSet<long> waiting,
        Dictionary<long, long> sharedStory, HashSet<long> changelogTasks, Dictionary<long, int> projectById,
        SetterAuthority authority, Dictionary<long, DateTimeOffset> settledPass,
        Dictionary<long, (bool Complete, bool BudgetSpent)> finished, HashSet<long> idle)
    {
        _projectById = projectById;
        _authority = authority;
        _settledPass = settledPass;
        _finished = finished;
        _idle = idle;
        _children = children;
        _open = open;
        _statusById = statusById;
        _byId = byId;
        _waiting = waiting;
        _sharedStory = sharedStory;
        _changelogTasks = changelogTasks;
    }

    /// <param name="structureOnly">
    /// Read the tree's structure and nothing else: the children, which of them are open, who is
    /// waiting on a story's pull request, and the shared stories - everything <see cref="IsLeaf"/>
    /// needs. The two reads beside it (<c>ChangelogTasks</c>, and the work log for the settled
    /// passes) are skipped, and the members that would have used them,
    /// <see cref="IsChangelogTask"/>, <see cref="PassFold"/> and <see cref="IdlePass"/>, throw
    /// <see cref="InvalidOperationException"/> so an empty set is never read as an answer.
    /// The board health poll asks for this; it asks only leaf-ness.
    /// </param>
    public static async Task<FamilyGate> ForAsync(
        HatchContext db, IActorDirectory actors, List<EfHatchStatus> statuses, CancellationToken ct, PriorityTree? tree = null,
        bool structureOnly = false)
    {
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();

        // Every project, not the caller's: a child in a project the caller
        // cannot see still counts toward its parent's fold, so an epic is not
        // closed over work the caller merely cannot read. Off the tree's own
        // read rather than a second one over Issues - it already carries every
        // row in (Rank, Id) order, unfiltered.
        tree ??= await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        var projectById = new Dictionary<long, int>();
        var children = new Dictionary<long, List<long>>();
        var open = new HashSet<long>();
        var statusById = new Dictionary<long, int>();
        var byId = new Dictionary<long, (long?, string, string, int, int, Guid?)>();
        foreach (var id in tree.OrderedIds)
        {
            if (!tree.TryGetFamily(id, out var row)) continue;

            if (!terminal.Contains(row.StatusId)) open.Add(id);
            statusById[id] = row.StatusId;
            projectById[id] = row.ProjectId;
            byId[id] = row;

            if (row.ParentId is not { } parent) continue;
            if (!children.TryGetValue(parent, out var siblings)) children[parent] = siblings = [];
            siblings.Add(id);
        }

        // Every task waiting on its story's pull request, found once for the
        // pass - see PriorityTree.WaitingOn. A board that shares no pull request
        // anywhere has an empty set and every rule below is exactly as it was.
        var waiting = tree.WaitingIds(statuses).Keys.ToHashSet();

        // Which tasks share a parent's branch, and which parent - read off the
        // same tree, for the fold that keeps two of them off the branch at once.
        var sharedStory = new Dictionary<long, long>();
        foreach (var id in byId.Keys)
            if (tree.SharedStoryOf(id) is { } story) sharedStory[id] = story;

        // Every task the board filed for a changelog, found once for the pass:
        // its brief is the board's own, so a parent pull carries it unanalysed.
        var changelogTasks = structureOnly
            ? []
            : (await db.ChangelogTasks.AsNoTracking().Select(t => t.IssueId).ToListAsync(ct)).ToHashSet();

        var settledPass = structureOnly ? [] : await SettledPassesAsync(db, statuses, children, ct);
        var finished = settledPass.Count == 0
            ? new Dictionary<long, (bool Complete, bool BudgetSpent)>()
            : await FinishedAmbitionsAsync(db, settledPass.Keys, children, ct);

        // A finished ambition has nothing a pass could have done, so only the
        // rest are asked whether theirs did anything.
        var unfinished = settledPass
            .Where(p => finished.TryGetValue(p.Key, out var f) && !f.Complete && !f.BudgetSpent)
            .ToDictionary(p => p.Key, p => p.Value);
        var idle = unfinished.Count == 0 ? [] : await IdlePassesAsync(db, statuses, unfinished, children, ct);

        return new FamilyGate(children, open, statusById, byId, waiting, sharedStory, changelogTasks, projectById, tree.Authority, settledPass, finished, idle)
        {
            _structureOnly = structureOnly,
            _startedAt = byId.Keys.ToDictionary(id => id, id => tree.StartedAt(id)),
        };
    }

    /// <summary>
    /// Every ambition whose last worked pass is newer than anything that has
    /// opened room since, with when that pass ended - read once for the board.
    /// A pass is a work log row that ran from the implementation column to
    /// itself for an ambition and was released <c>worked</c>; a <c>dropped</c>
    /// one failed and is retried by the stall path, so it never counts. A row
    /// that names a question is a session that answered it, and one that names a
    /// change is a session that worked it out - neither is a pass, so neither
    /// ever counts. Room
    /// opens when a direct child epic moves into a terminal or deferred column,
    /// and when the ambition's own limit, budget, column or capabilities change. A
    /// pass's own writes - a verdict on a capability, a comment, a claim, a
    /// child's <c>serves_changed</c> or <c>created</c> - are not in that list,
    /// so they cannot reopen it.
    /// </summary>
    internal static async Task<Dictionary<long, DateTimeOffset>> SettledPassesAsync(
        HatchContext db, List<EfHatchStatus> statuses, Dictionary<long, List<long>> children, CancellationToken ct)
    {
        var settled = new Dictionary<long, DateTimeOffset>();
        if (Columns.Implementation(statuses) is not { } implementation) return settled;

        var passes = (await db.WorkLog.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(w => w.IssueType == "ambition" && w.Outcome == ClaimOutcomes.Worked && w.QuestionId == null && w.ChangeEventId == null
                    && w.PlaybookFromStatusId == implementation.Id && w.PlaybookToStatusId == implementation.Id)
                .GroupBy(w => w.IssueId)
                .Select(g => new { IssueId = g.Key, EndedAt = g.Max(w => w.EndedAt) })
                .ToListAsync(ct))
            .ToDictionary(p => p.IssueId, p => p.EndedAt);
        if (passes.Count == 0) return settled;

        // Each ambition's own events and its direct children's, newer than the
        // oldest pass: one read, then sorted out per ambition.
        var ambitionOf = new Dictionary<long, long>();
        foreach (var ambitionId in passes.Keys)
        {
            ambitionOf[ambitionId] = ambitionId;
            if (children.TryGetValue(ambitionId, out var epics))
                foreach (var epicId in epics) ambitionOf[epicId] = ambitionId;
        }

        var ids = ambitionOf.Keys.ToList();
        var since = passes.Values.Min();
        var kinds = new[]
        {
            EfHatchIssueEvent.StatusChanged, EfHatchIssueEvent.WipLimitChanged, EfHatchIssueEvent.BudgetChanged,
            EfHatchIssueEvent.CapabilityAdded, EfHatchIssueEvent.CapabilityEdited, EfHatchIssueEvent.CapabilityRemoved,
        };
        var events = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.At > since && ids.Contains(e.IssueId) && kinds.Contains(e.Kind))
            .Select(e => new { e.IssueId, e.Kind, e.Payload, e.At })
            .ToListAsync(ct);

        var closing = statuses.Where(s => s.IsTerminal || s.IsDeferred).Select(s => s.Id).ToHashSet();
        var opened = new Dictionary<long, DateTimeOffset>();
        foreach (var e in events)
        {
            var ambitionId = ambitionOf[e.IssueId];
            if (e.IssueId != ambitionId && !(e.Kind == EfHatchIssueEvent.StatusChanged && MovedInto(e.Payload, closing)))
                continue;

            if (!opened.TryGetValue(ambitionId, out var newest) || e.At > newest) opened[ambitionId] = e.At;
        }

        foreach (var (ambitionId, endedAt) in passes)
            if (!opened.TryGetValue(ambitionId, out var at) || at <= endedAt)
                settled[ambitionId] = endedAt;

        return settled;
    }

    /// <summary>
    /// For every settled ambition, whether every capability it has holds as
    /// its newest verdict, and whether its budget is spent - what
    /// <see cref="PassFold"/> folds a settled pass with instead of today's
    /// sentence. Three reads for every ambition together, never one each: the
    /// capabilities, their newest verdicts, and the spend. An ambition with no
    /// capabilities is never complete, whatever its verdicts.
    /// </summary>
    internal static async Task<Dictionary<long, (bool Complete, bool BudgetSpent)>> FinishedAmbitionsAsync(
        HatchContext db, IReadOnlyCollection<long> ambitionIds, Dictionary<long, List<long>> children, CancellationToken ct)
    {
        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.IssueId != null && ambitionIds.Contains(c.IssueId.Value))
            .Select(c => new { c.Id, IssueId = c.IssueId!.Value })
            .ToListAsync(ct);

        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);

        var complete = capabilities
            .GroupBy(c => c.IssueId)
            .ToDictionary(
                g => g.Key,
                g => g.All(c => newest.TryGetValue(c.Id, out var v) && v.Verdict == EfHatchCapabilityVerdict.Holds));

        var budgetById = await db.Issues.AsNoTracking()
            .Where(i => ambitionIds.Contains(i.Id))
            .Select(i => new { i.Id, i.BudgetUsd })
            .ToDictionaryAsync(i => i.Id, i => i.BudgetUsd, ct);

        var spent = await AmbitionBudget.SpentAsync(db, ambitionIds.ToList(), ct, children);

        return ambitionIds.ToDictionary(
            id => id,
            id => (
                Complete: complete.TryGetValue(id, out var ok) && ok,
                BudgetSpent: AmbitionBudget.IsSpent(
                    budgetById.GetValueOrDefault(id),
                    spent.TryGetValue(id, out var sum) ? sum.Spent : 0m)));
    }

    /// <summary>
    /// Which of these settled passes did nothing: between its work log row's
    /// start and end no issue was filed directly under the ambition, and no
    /// question was asked on the ambition or on one of those issues.
    /// <paramref name="candidates"/> is each ambition with when its pass ended,
    /// as <see cref="SettledPassesAsync"/> answered it. Three reads for all of
    /// them together: the pass rows, for when each started; the issues filed
    /// since the earliest start; and the questions asked since then. The start
    /// and end are the runner's clock, as the Passes section windows by them.
    /// </summary>
    internal static async Task<HashSet<long>> IdlePassesAsync(
        HatchContext db, List<EfHatchStatus> statuses, Dictionary<long, DateTimeOffset> candidates,
        Dictionary<long, List<long>> children, CancellationToken ct)
    {
        if (Columns.Implementation(statuses) is not { } implementation) return [];

        var ambitionIds = candidates.Keys.ToList();
        var endings = candidates.Values.Distinct().ToList();
        var rows = await db.WorkLog.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(w => w.IssueType == "ambition" && w.Outcome == ClaimOutcomes.Worked && w.QuestionId == null && w.ChangeEventId == null
                && w.PlaybookFromStatusId == implementation.Id && w.PlaybookToStatusId == implementation.Id
                && ambitionIds.Contains(w.IssueId) && endings.Contains(w.EndedAt))
            .Select(w => new { w.IssueId, w.StartedAt, w.EndedAt })
            .ToListAsync(ct);

        // The row that ended when the settled pass did - another ambition's row
        // may share an ending, so the pair is matched here.
        var windows = rows
            .Where(r => candidates[r.IssueId] == r.EndedAt)
            .GroupBy(r => r.IssueId)
            .ToDictionary(g => g.Key, g => (From: g.Min(r => r.StartedAt), To: candidates[g.Key]));
        if (windows.Count == 0) return [];

        var ambitionOf = new Dictionary<long, long>();
        foreach (var ambitionId in windows.Keys)
            if (children.TryGetValue(ambitionId, out var kids))
                foreach (var kid in kids) ambitionOf[kid] = ambitionId;

        var childIds = ambitionOf.Keys.ToList();
        var askedOn = childIds.Concat(windows.Keys).ToList();
        var since = windows.Values.Min(w => w.From);

        var filed = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(i => childIds.Contains(i.Id) && i.CreatedAt >= since)
            .Select(i => new { i.Id, i.CreatedAt })
            .ToListAsync(ct);
        var asked = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question && askedOn.Contains(c.IssueId) && c.CreatedAt >= since)
            .Select(c => new { c.IssueId, c.CreatedAt })
            .ToListAsync(ct);

        var idle = windows.Keys.ToHashSet();
        foreach (var (ambitionId, at) in filed.Select(i => (ambitionOf[i.Id], i.CreatedAt))
                     .Concat(asked.Select(c => (ambitionOf.GetValueOrDefault(c.IssueId, c.IssueId), c.CreatedAt))))
        {
            var (from, to) = windows[ambitionId];
            if (at >= from && at <= to) idle.Remove(ambitionId);
        }

        return idle;
    }

    /// <summary>Whether a <c>status_changed</c> payload's <c>toId</c> is one of these columns; a payload without one is not.</summary>
    private static bool MovedInto(string? payload, HashSet<int> columns)
    {
        if (string.IsNullOrEmpty(payload)) return false;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("toId", out var to)
                && to.ValueKind == JsonValueKind.Number && to.TryGetInt32(out var id) && columns.Contains(id);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the board filed this issue itself as a changelog task - see
    /// <c>ChangelogTasks</c>.
    /// </summary>
    public bool IsChangelogTask(long issueId) =>
        _structureOnly
            ? throw new InvalidOperationException("this gate was read for structure only and did not read the changelog tasks")
            : _changelogTasks.Contains(issueId);

    /// <summary>
    /// Whether this issue is a task waiting on its story's pull request - see
    /// <see cref="PriorityTree.WaitingOn"/>.
    /// </summary>
    public bool IsWaiting(long issueId) => _waiting.Contains(issueId);

    /// <summary>
    /// The direct children whose work is not yet done: <see cref="OpenChildren"/>
    /// less the ones waiting on the story's pull request, which are finished as
    /// far as the story is concerned. Asked by the fold that holds a story out of
    /// review while its children are the work; <see cref="OpenChildren"/> itself
    /// still counts a waiting task, because it has not merged - which is what
    /// keeps a story from being closed over a pull request nobody has opened.
    /// </summary>
    public IReadOnlyList<long> OpenWorkChildren(long issueId) =>
        OpenChildren(issueId).Where(id => !_waiting.Contains(id)).ToList();

    /// <summary>
    /// Whether no child of this issue is work the dispatcher counts as open: an
    /// epic is read as <see cref="EpicOpenChildren"/> reads it, anything else as
    /// <see cref="OpenWorkChildren"/> does. A task waiting on its story's pull
    /// request is not a leaf, since it moves when the story does.
    /// </summary>
    public bool IsLeaf(long issueId, string type, List<EfHatchStatus> statuses)
    {
        if (IsWaiting(issueId)) return false;

        return IssueTypeKinds.RunsChildren(type, Children(issueId).Count > 0)
            ? EpicOpenChildren(issueId, statuses).Count == 0
            : OpenWorkChildren(issueId).Count == 0;
    }

    /// <summary>The direct children of this issue, in board order.</summary>
    public IReadOnlyList<long> Children(long issueId) =>
        _children.TryGetValue(issueId, out var kids) ? kids : [];

    /// <summary>
    /// This issue's own parent - its key, type and column - or null where it
    /// has none, or where its parent id does not resolve against the issues
    /// loaded for this pass. Read off the same rows <see cref="Children"/> and
    /// <see cref="OpenChildren"/> already hold, not a second query.
    /// </summary>
    public Parent? ParentOf(long issueId)
    {
        if (!_byId.TryGetValue(issueId, out var row) || row.ParentId is not { } parentId) return null;
        return _byId.TryGetValue(parentId, out var p) ? new Parent(p.Key, p.Type, p.StatusId, !SameProject(issueId, parentId), p.ProjectId, p.StartedBy, _startedAt.GetValueOrDefault(parentId)) : null;
    }

    /// <summary>
    /// The direct children whose column is not terminal. A deferred child
    /// counts as open - <see cref="Deferrals"/> and <c>EfHatchIssueDependency</c>
    /// already hold that a shelved blocker does not satisfy a gate, and this is
    /// the same rule, not a new one.
    /// </summary>
    public IReadOnlyList<long> OpenChildren(long issueId) =>
        Children(issueId).Where(_open.Contains).ToList();

    /// <summary>
    /// Why an epic should not move on: how many of its direct children are
    /// not yet done, counting a deferred one out entirely rather than as open
    /// - the rollup's own rule (<c>Rollup.cs</c>: a shelved child is neither
    /// finished nor outstanding) applied to direct children only, which is
    /// the opposite of what <see cref="OpenChildren"/> does for every other
    /// fold. Null where every counted child is terminal, including where
    /// every child is deferred and none are counted at all.
    /// </summary>
    public string? EpicFold(long issueId, List<EfHatchStatus> statuses)
    {
        var children = Children(issueId);
        if (children.Count == 0) return NothingUnder;

        var (counted, openIds) = EpicCounts(children, statuses);
        var open = openIds.Count;

        if (open == 0) return null;

        var rule = _byId.TryGetValue(issueId, out var row) && row.Type == "work"
            ? "a work ticket is verified once its children are"
            : "an epic is verified once its stories are";

        return counted == 1
            ? $"its only child is not done - {rule}"
            : $"{open} of its {counted} children {(open == 1 ? "is" : "are")} not done - {rule}";
    }

    /// <summary>
    /// Why an ambition's pass should not run: how many of its epics are open
    /// against how many it runs at once. Open is counted the way
    /// <see cref="EpicFold"/> counts it - not terminal, a deferred epic left
    /// out. The limit is the ambition's own <paramref name="limit"/>, and null
    /// reads as one. Null where fewer are open than the limit, which includes
    /// an ambition with no epics at all: its pass has nothing to wait on -
    /// unless a pass has already run on this room. A pass that did nothing is
    /// sent back by the board where <paramref name="shaping"/> is a column it may
    /// carry it to (<see cref="Dispatch.SendBackColumn"/>), and a person's
    /// otherwise: the sentence names the column, or says that no row shapes ambitions.
    /// </summary>
    public (string Sentence, string Kind, IReadOnlyList<long> Open)? PassFold(
        long issueId, int? limit, List<EfHatchStatus> statuses, DateTimeOffset now, EfHatchStatus? shaping)
    {
        if (_structureOnly)
            throw new InvalidOperationException("this gate was read for structure only and did not read the settled passes");

        var openIds = EpicOpenChildren(issueId, statuses);
        var allowed = limit ?? 1;
        if (openIds.Count >= allowed)
        {
            var open = openIds.Count;
            return ($"{open} of its epics {(open == 1 ? "is" : "are")} open, and it runs {allowed} at once - the next pass runs when one closes", BlockedKinds.Family, openIds);
        }

        // Room is open, but a pass has already run on this room and taken what
        // it could: the next waits for something to change the room, unless
        // every capability already holds or the budget is spent, in which
        // case nothing a pass could do is left - a person's move, not the
        // room's. Budget spent is said first, as AmbitionStage.Of orders the two.
        if (!_settledPass.TryGetValue(issueId, out var endedAt)) return null;

        if (_finished.TryGetValue(issueId, out var finished))
        {
            if (finished.BudgetSpent)
                return ("its budget is spent - a person raises it or clears it before the next pass", BlockedKinds.Family, openIds);
            if (finished.Complete)
                return ("every capability holds, so a pass has nothing left to do - a person closes it", BlockedKinds.Family, openIds);
        }

        // A pass that filed nothing and asked nothing would do the same again,
        // and no epic closing changes that, so it waits on no other issue.
        if (_idle.Contains(issueId))
        {
            var next = shaping is null
                ? "no row shapes ambitions here, so a person reshapes it"
                : Dispatch.SendBackColumn(shaping, statuses) is not null
                    ? $"the board sends it back to \"{shaping.Name}\" to be shaped again"
                    : $"move it back to \"{shaping.Name}\" to be shaped again";
            return ($"its last pass, {Dispatch.Ago(now - endedAt)}, could neither carve an epic nor find every capability holding - {next}", BlockedKinds.Person, []);
        }

        return ($"a pass ran on it {Dispatch.Ago(now - endedAt)} and nothing has opened room since - the next runs when an epic under it closes or a person changes it", BlockedKinds.Family, openIds);
    }

    /// <summary>
    /// When this ambition's last pass ended, where it did nothing and there is
    /// room for another epic - the case <see cref="PassFold"/> reaches its idle
    /// sentence for, and <see cref="Dispatch.IdleSendBack"/> carries back to be
    /// shaped. Null otherwise, and null for a finished ambition (its budget spent,
    /// or every capability holding), which <see cref="PassFold"/> speaks for first:
    /// there is nothing to shape again.
    /// </summary>
    public DateTimeOffset? IdlePass(long issueId, int? limit, List<EfHatchStatus> statuses)
    {
        if (_structureOnly)
            throw new InvalidOperationException("this gate was read for structure only and did not read the settled passes");

        if (_finished.TryGetValue(issueId, out var finished) && (finished.BudgetSpent || finished.Complete)) return null;

        return _idle.Contains(issueId) && EpicOpenChildren(issueId, statuses).Count < (limit ?? 1)
            ? _settledPass[issueId]
            : null;
    }

    /// <summary>
    /// The direct children <see cref="EpicFold"/> counts as not done: not
    /// terminal, and not deferred. Empty where the epic has no children, and
    /// where it has no open one.
    /// </summary>
    public IReadOnlyList<long> EpicOpenChildren(long issueId, List<EfHatchStatus> statuses) =>
        EpicCounts(Children(issueId), statuses).Open;

    /// <summary>How many of these children an epic counts (every one but a deferred one), and which of them are not yet terminal.</summary>
    private (int Counted, IReadOnlyList<long> Open) EpicCounts(IReadOnlyList<long> children, List<EfHatchStatus> statuses)
    {
        var counted = 0;
        var open = new List<long>();
        foreach (var childId in children)
        {
            if (!_statusById.TryGetValue(childId, out var statusId)) continue;
            if (statuses.FirstOrDefault(s => s.Id == statusId) is not { } status) continue;
            if (status.IsDeferred) continue;

            counted++;
            if (!status.IsTerminal) open.Add(childId);
        }

        return (counted, open);
    }

    /// <summary>Whether the parent's own column has reached Columns.Implementation.</summary>
    public bool ParentStarted(long parentId, List<EfHatchStatus> statuses) =>
        _statusById.TryGetValue(parentId, out var statusId)
        && Columns.AtOrPastImplementation(statuses, statusId);

    /// <summary>Whether two issues the pass loaded sit in one project; an id it never loaded reads as the same.</summary>
    private bool SameProject(long a, long b) =>
        !_projectById.TryGetValue(a, out var pa) || !_projectById.TryGetValue(b, out var pb) || pa == pb;

    /// <summary>
    /// Whether a parent across a project line is in progress but may not carry
    /// its child: the child stands left of the implementation column and the
    /// parent has started, yet the parent's starter could not have moved the
    /// child into the column a pull would carry it to - no say in the child's
    /// project, or nothing to carry it into, or a protected column they do not
    /// approve for, or nobody recorded as the starter. The one place the answer
    /// is written, for the queue's hold, its passed-over guard and the card
    /// alike, so none of them can disagree.
    /// </summary>
    public static bool PullHeld(
        Parent parent, int childProjectId, EfHatchStatus from, List<EfHatchStatus> statuses, SetterAuthority authority) =>
        parent.OtherProject
        && !from.IsTerminal && !from.IsDeferred
        && Columns.AtOrPastImplementation(statuses, parent.StatusId)
        && !Columns.AtOrPastImplementation(statuses, from.Id)
        && (Columns.Target(statuses, from) is not { } into || !authority.MayPull(parent.StartedBy, childProjectId, into));

    /// <summary>
    /// Whether this issue's own parent may carry it into <paramref name="into"/>.
    /// Inside one project always, with no test of who started the parent; across
    /// a line only where <paramref name="into"/> is a column and the parent's
    /// starter may pull into it - see <see cref="SetterAuthority.MayPull"/>.
    /// </summary>
    public bool Honours(EfHatchIssue issue, Parent parent, EfHatchStatus? into) =>
        !parent.OtherProject
        || _honourAcross
        || (into is not null && _authority.MayPull(parent.StartedBy, issue.ProjectId, into));

    /// <summary>
    /// A copy that honours every pull across a project line, whoever started
    /// the parent - so <see cref="Dispatch.HopKind"/> can say what would carry
    /// a child were the line not there. The rows it reads are shared.
    /// </summary>
    public FamilyGate WithPullsHonoured()
    {
        var copy = (FamilyGate)MemberwiseClone();
        copy._honourAcross = true;
        return copy;
    }

    /// <summary>
    /// <see cref="ParentStarted"/> for this issue's own parent, where that
    /// parent may carry it into <paramref name="into"/>: a parent in the same
    /// project always, one across a line on its starter's say - see
    /// <see cref="Honours"/>.
    /// </summary>
    public bool ParentPulling(EfHatchIssue issue, EfHatchStatus? into, List<EfHatchStatus> statuses) =>
        issue.ParentId is { } parentId
        && ParentOf(issue.Id) is { } parent
        && ParentStarted(parentId, statuses)
        && Honours(issue, parent, into);

    /// <summary>The key of an issue the pass loaded - an id <see cref="SharedBranchSiblingId"/> returned.</summary>
    public string KeyOf(long issueId) => _byId[issueId].Key;

    /// <summary>
    /// The key of the first sibling in flight on the parent's shared branch, or
    /// null where this issue shares none or no sibling is. In flight is judged
    /// by the sibling's own row: at or past the implementation column, not
    /// terminal, and not waiting on the parent's pull request. Whether the
    /// sibling has a pull request of its own does not matter - this issue is
    /// the one that would go on the parent's branch. This is also the only
    /// thing that holds a parent pull (see <see cref="Pulls"/>): under a story
    /// or bug with sharing off, or an epic, there is no shared branch, and
    /// dependencies order the siblings instead.
    /// </summary>
    public string? SharedBranchSibling(EfHatchIssue issue, List<EfHatchStatus> statuses) =>
        SharedBranchSiblingId(issue, statuses) is { } id ? _byId[id].Key : null;

    /// <summary>The id of the sibling <see cref="SharedBranchSibling"/> names, or null where it names none.</summary>
    public long? SharedBranchSiblingId(EfHatchIssue issue, List<EfHatchStatus> statuses)
    {
        if (!_sharedStory.TryGetValue(issue.Id, out var storyId)) return null;

        var started = Columns.AtOrPastImplementationIds(statuses);
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();

        foreach (var siblingId in Children(storyId))
        {
            if (siblingId == issue.Id) continue;
            if (!_statusById.TryGetValue(siblingId, out var siblingStatusId)) continue;
            if (!started.Contains(siblingStatusId) || terminal.Contains(siblingStatusId)) continue;
            if (_waiting.Contains(siblingId)) continue;

            return siblingId;
        }

        return null;
    }

    /// <summary>
    /// The nearest ancestor of this issue, at any depth, that was sent back to
    /// be broken down again: not an ambition, started, and standing strictly
    /// left of the column that feeds implementation, where only a person's
    /// move puts a started issue. Null where there is none. Walks the parent
    /// ids with a seen set, the way <see cref="PriorityTree.EffectiveQuestion"/>
    /// does, so a cycle ends the walk.
    /// </summary>
    public (long Id, string Key)? SentBackAncestor(long issueId, List<EfHatchStatus> statuses)
    {
        var seen = new HashSet<long> { issueId };
        long? at = _byId.TryGetValue(issueId, out var own) ? own.ParentId : null;

        while (at is { } id && seen.Add(id) && _byId.TryGetValue(id, out var row))
        {
            if (row.Type != "ambition"
                && _startedAt.GetValueOrDefault(id) is not null
                && Columns.LeftOfSendBack(statuses, row.StatusId))
                return (id, row.Key);

            at = row.ParentId;
        }

        return null;
    }

    /// <summary>The sentence work under a parent sent back to be broken down again waits with.</summary>
    public static string SentBackHold(string parent, string column) =>
        $"{parent} was sent back to be broken down again, so this waits until it is moved back to \"{column}\"";

    /// <summary>The sentence a sibling in flight on the shared branch holds an issue back with.</summary>
    public static string SharedBranchHold(string sibling) =>
        $"{sibling}, sharing its parent's branch, is already in flight - one sibling at a time";

    /// <summary>
    /// Whether this issue's column may carry it one column right with no
    /// session - see HA-149: its parent has started, and no sibling is in
    /// flight on the story's shared branch.
    /// </summary>
    public bool Pulls(EfHatchIssue issue, EfHatchStatus? into, List<EfHatchStatus> statuses) =>
        ParentPulling(issue, into, statuses)
        && SharedBranchSibling(issue, statuses) is null;
}

// ---- Deadlocks ----

/// <summary>
/// The rows no pass will ever clear on its own - HA-1014's "deadlocked,
/// defined" made a function, over the <see cref="ScanRow.WaitsOn"/> /
/// <see cref="ScanRow.AnyOf"/> edges <see cref="Dispatch.BlockedWithKind"/>
/// already found for its own sentence. The single definition HA-1019's
/// queue and HA-1021's attention read both call - keyed by
/// <see cref="EfHatchIssue"/>.Id, so either can test an id straight against
/// the result with no lookup of its own.
/// </summary>
public static class Deadlocks
{
    public static IReadOnlySet<long> Find(IEnumerable<ScanRow> rows)
    {
        var byId = rows.ToDictionary(r => r.Issue.Id);

        var movable = new HashSet<long>(
            byId.Values.Where(r => !r.DeadEnd && (r.WaitsOn is null || r.WaitsOn.Count == 0)).Select(r => r.Issue.Id));

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var row in byId.Values)
            {
                if (movable.Contains(row.Issue.Id) || row.WaitsOn is null || row.WaitsOn.Count == 0) continue;

                var clear = row.AnyOf
                    ? row.WaitsOn.Any(id => movable.Contains(id) || !byId.ContainsKey(id))
                    : row.WaitsOn.All(id => movable.Contains(id) || !byId.ContainsKey(id));

                if (clear && movable.Add(row.Issue.Id)) changed = true;
            }
        }

        return byId.Keys.Where(id => !movable.Contains(id)).ToHashSet();
    }
}
