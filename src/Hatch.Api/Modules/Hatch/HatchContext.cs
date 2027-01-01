using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Hatch's slice of the Hatch database: the <c>hatch</c> schema, its own
/// migration history, fifty tables.
/// </summary>
public class HatchContext : DbContext, IModuleContext
{
    public const string Schema = "hatch";

    private readonly RequestScope? request;

    /// <summary>
    /// A context with no scope at all, unbounded explicitly: what the tests,
    /// the design-time factory and anything else that builds one by hand get.
    /// A second constructor rather than an optional parameter because
    /// <see cref="ModuleDesignTimeFactory{TContext}"/> builds it by reflection
    /// with the options alone.
    /// </summary>
    public HatchContext(DbContextOptions<HatchContext> options) : base(options)
    {
    }

    /// <summary>
    /// A context that belongs to a request, or to a job with no request: it
    /// reads <paramref name="request"/> for the caller's scope. With a request
    /// behind it and no scope resolved, its first query on a filtered table
    /// throws - see <see cref="RequestScope.Effective"/>.
    /// </summary>
    public HatchContext(DbContextOptions<HatchContext> options, RequestScope? request) : base(options)
    {
        this.request = request;
    }

    // What the query filters below read. Instance members, because EF turns a
    // member of the context into a parameter it re-reads at each execution,
    // which is how one cached model serves every caller. They are the only way
    // a filter reaches the scope, and neither does I/O: the answer was put on
    // the request by ScopeResolutionFilter before the action ran.
    private VisibleProjects Scope => request?.Effective() ?? VisibleProjects.Everything;
    private bool Unbounded => Scope.Unbounded;
    private int[] Visible => Scope.Ids;

    /// <summary>
    /// Whose rows this context reads, as a string: <c>*</c> for every board, or
    /// the visible project ids, sorted. Two contexts with the same key have the
    /// same query filters on boards, so an answer built through one is the
    /// answer through the other (<see cref="ReviewShare"/>).
    /// </summary>
    public string ScopeKey => Unbounded ? "*" : string.Join(",", Visible.Order());
    private int[] Lists => request?.AllowedLists.ToArray() ?? [];

    // What a key holds, on a route that asked for it (TakesHeldTodos) and nowhere else. Arrays, as above, so EF parameterises them.
    private long[] HeldTodos => request?.HeldTodos.ToArray() ?? [];
    private int[] HeldLists => request?.HeldLists.ToArray() ?? [];
    private Guid[] HeldFiles => request?.HeldFiles.ToArray() ?? [];

    /// <summary>
    /// Whether this context reads every project - the same answer the query
    /// filters open with. For the one reader that needs to know whether a
    /// second, scoped read would add anything: <see cref="PriorityTree.ForReaderAsync"/>.
    /// </summary>
    public bool ScopeUnbounded => Unbounded;

    /// <summary>
    /// Whether this request has been let through to at least one list and Peck is on: a request is behind the
    /// context, Peck is on, and <see cref="RequestScope.AllowedLists"/> is not empty. A read of a ticket names the
    /// todos tied to it only when this is true. Work with no request behind it serves none.
    /// </summary>
    public bool ServesLists => request is { PeckOn: true, AllowedLists.Count: > 0 };

    /// <summary>
    /// Whether this context's own scope reaches a project - the same test the
    /// query filters open with, for a reader that built a row off a house-wide
    /// tree rather than a filtered query and has to apply the scope itself:
    /// see <see cref="IssueClaims.LineageAsync"/>.
    /// </summary>
    /// <remarks>
    /// It tests a board's id and says nothing of a list, which a scope names
    /// apart (<c>AllowedLists</c>). Its two users, <see cref="IssueClaims.LineageAsync"/>
    /// and <see cref="BoardHealthTrail.IssuesFrom"/>, take their rows from a
    /// tree built with <see cref="BoardRows.BoardsOnly(IQueryable{EfHatchIssue})"/>,
    /// so no list's issue reaches the test and it needs no list branch.
    /// </remarks>
    public bool CanSeeProject(int projectId) => Unbounded || Visible.Contains(projectId);

    /// <summary>
    /// Set for the span of one <c>SaveChanges</c>(Async) by a timed todo change - see <see cref="TodoChangeQueue"/>, which
    /// clears it in its own <c>finally</c> whatever the outcome. Null for every other write, which leaves the override below
    /// doing nothing but call the base: a board issue, reached through any route but the queue, is never rewritten by it.
    /// </summary>
    internal DateTimeOffset? HappenedAt { get; set; }

    /// <summary>
    /// Saves, and where an issue's <see cref="EfHatchIssue.ActivityAt"/> has something to lift - an issue above one this
    /// save touched, or one it added an event to without loading - lifts it in the same transaction, one begun here
    /// unless the caller has one open. See <see cref="ApplyActivity"/>.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyHappenedAt();
        ApplyConversation();
        var activity = ApplyActivity();
        if (!activity.Any || !Database.IsNpgsql()) return base.SaveChanges(acceptAllChangesOnSuccess);

        using var own = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        var saved = base.SaveChanges(acceptAllChangesOnSuccess);
        if (Seeds(activity) is { Count: > 0 } seeds) Database.ExecuteSql(Climb(seeds));
        own?.Commit();
        return saved;
    }

    /// <inheritdoc cref="SaveChanges(bool)"/>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyHappenedAt();
        ApplyConversation();
        var activity = ApplyActivity();
        if (!activity.Any || !Database.IsNpgsql()) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        await using var own = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (Seeds(activity) is { Count: > 0 } seeds) await Database.ExecuteSqlAsync(Climb(seeds), cancellationToken);
        if (own is not null) await own.CommitAsync(cancellationToken);
        return saved;
    }

    /// <summary>
    /// What a save has left to lift once it is written: the issues this context tracks whose parents have to hear of
    /// them, and the times for issues an event was added to that it does not track.
    /// </summary>
    private readonly record struct Activity(List<EfHatchIssue> Climbers, Dictionary<long, DateTimeOffset> Untracked)
    {
        public bool Any => Climbers.Count > 0 || Untracked.Count > 0;
    }

    /// <summary>
    /// Keeps <see cref="EfHatchIssue.ActivityAt"/>: for every issue this save adds, changes <see cref="EfHatchIssue.UpdatedAt"/>
    /// on, or adds an event for, it becomes the greatest of what it holds and that change's time - so it never moves backward,
    /// and a new issue has its creation time. Runs after <see cref="ApplyHappenedAt"/>, so it sees the time an event keeps.
    /// About ninety places build an event; none of them knows. Returns what <see cref="Climb"/> writes with one statement
    /// once the save has gone through: every issue above one that is new, moved in time or reparented takes its time, and so
    /// does an issue this context does not track.
    /// </summary>
    private Activity ApplyActivity()
    {
        var issues = new Dictionary<long, EfHatchIssue>();
        var saving = new List<(EntityEntry Entry, EfHatchIssue Issue)>();
        var lifts = new List<(EfHatchIssue? Issue, long IssueId, DateTimeOffset At)>();

        foreach (var entry in ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case EfHatchIssue added when entry.State == EntityState.Added:
                    issues[added.Id] = added;
                    saving.Add((entry, added));
                    if (added.ActivityAt < added.CreatedAt) added.ActivityAt = added.CreatedAt;
                    break;
                case EfHatchIssue modified when entry.State is EntityState.Modified or EntityState.Unchanged:
                    issues[modified.Id] = modified;
                    saving.Add((entry, modified));
                    if (entry.State == EntityState.Modified
                        && entry.OriginalValues.GetValue<DateTimeOffset>(nameof(EfHatchIssue.UpdatedAt)) != modified.UpdatedAt
                        && modified.ActivityAt < modified.UpdatedAt)
                    {
                        modified.ActivityAt = modified.UpdatedAt;
                    }

                    break;
                case EfHatchIssueEvent addedEvent when entry.State == EntityState.Added:
                    lifts.Add((addedEvent.Issue, addedEvent.IssueId, addedEvent.At));
                    break;
            }
        }

        var untracked = new Dictionary<long, DateTimeOffset>();
        foreach (var (issue, issueId, at) in lifts)
        {
            // The issue the event names first: new issues share an id of 0 until the save.
            if ((issue ?? issues.GetValueOrDefault(issueId)) is { } tracked)
            {
                if (tracked.ActivityAt < at) tracked.ActivityAt = at;
            }
            else if (issueId > 0)
            {
                Latest(untracked, issueId, at);
            }
        }

        // Read after the events have lifted, so an event alone climbs too. It is the times that are compared, not the
        // state: an issue lifted just now still says Unchanged.
        var climbers = new List<EfHatchIssue>();
        foreach (var (entry, issue) in saving)
        {
            if (issue.ParentId is null && issue.Parent is null) continue;
            if (entry.State == EntityState.Added
                || entry.OriginalValues.GetValue<DateTimeOffset>(nameof(EfHatchIssue.ActivityAt)) != issue.ActivityAt
                || entry.Property(nameof(EfHatchIssue.ParentId)).IsModified)
            {
                climbers.Add(issue);
            }
        }

        return new Activity(climbers, untracked);
    }

    /// <summary>
    /// Where the climb starts, built after the save: a new issue's parent, or a new parent's id, is only real by then.
    /// A tracked issue starts at its parent, an untracked one at itself, each id once with its greatest time.
    /// </summary>
    private Dictionary<long, DateTimeOffset> Seeds(Activity activity)
    {
        var seeds = new Dictionary<long, DateTimeOffset>(activity.Untracked);
        foreach (var issue in activity.Climbers)
        {
            if (Entry(issue).Property(i => i.ParentId).CurrentValue is { } parentId) Latest(seeds, parentId, issue.ActivityAt);
        }

        return seeds;
    }

    private static void Latest(Dictionary<long, DateTimeOffset> times, long id, DateTimeOffset at)
    {
        if (!times.TryGetValue(id, out var held) || held < at) times[id] = at;
    }

    /// <summary>
    /// The one statement that moves each seed and every issue above it forward to the seed's time, never back and never
    /// downward. The climb passes through an ancestor already ahead, and <c>UNION</c> ends it on a parent cycle. Where the
    /// provider is not Postgres there is no such statement and nothing is lifted.
    /// </summary>
    private static FormattableString Climb(Dictionary<long, DateTimeOffset> seeds)
    {
        var ids = seeds.Keys.ToArray();
        var times = seeds.Values.ToArray();
        return $"""
            WITH RECURSIVE climb(id, at) AS (
                SELECT v.id, v.at FROM unnest({ids}::bigint[], {times}::timestamptz[]) AS v(id, at)
              UNION
                SELECT i."ParentId", c.at FROM climb AS c JOIN hatch."Issues" AS i ON i."Id" = c.id
                WHERE i."ParentId" IS NOT NULL
            )
            UPDATE hatch."Issues" AS i SET "ActivityAt" = l.at
            FROM (SELECT id, max(at) AS at FROM climb GROUP BY id) AS l
            WHERE i."Id" = l.id AND i."ActivityAt" < l.at
            """;
    }

    /// <summary>
    /// Stamps every event this save adds with the conversation the request named, where
    /// <see cref="ConversationStamps"/> found it to be the calling key's own. A context built by hand, or a request outside a
    /// conversation, has none and changes nothing. About ninety places build an event; none of them knows.
    /// </summary>
    private void ApplyConversation()
    {
        if (request?.ConversationId is not { } conversationId) return;

        foreach (var entry in ChangeTracker.Entries<EfHatchIssueEvent>())
        {
            if (entry.State != EntityState.Added) continue;
            entry.Entity.ConversationId = conversationId;
            entry.Entity.ForPersonId = request.ForPersonId;
        }
    }

    /// <summary>
    /// Rewrites what a timed todo change staged, before it reaches the database. An added event's
    /// <see cref="EfHatchIssueEvent.At"/> becomes the time it happened, with the server's own clock moved to
    /// <see cref="EfHatchIssueEvent.ArrivedAt"/> beside it; an added comment's <see cref="EfHatchComment.CreatedAt"/> and a
    /// newly made issue's <see cref="EfHatchIssue.CreatedAt"/> become it outright, so a later change in the same request
    /// clamps against the time it was made rather than the moment it arrived; and an issue whose
    /// <see cref="EfHatchIssue.ClosedAt"/> just became non-null takes it as that too - one already closed keeps its own,
    /// the same as <see cref="Columns.ClosedAt"/>; and a draft whose <see cref="EfHatchComment.SentAt"/> was just set takes it too. Everything else - <c>UpdatedAt</c>, <c>InboxAt</c>, every other payload -
    /// is the server's, unchanged.
    /// </summary>
    private void ApplyHappenedAt()
    {
        if (HappenedAt is not { } happenedAt) return;

        foreach (var entry in ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case EfHatchIssueEvent addedEvent when entry.State == EntityState.Added:
                    addedEvent.ArrivedAt = addedEvent.At;
                    addedEvent.At = happenedAt;
                    break;
                case EfHatchComment addedComment when entry.State == EntityState.Added:
                    addedComment.CreatedAt = happenedAt;
                    break;
                case EfHatchIssue addedIssue when entry.State == EntityState.Added:
                    addedIssue.CreatedAt = happenedAt;
                    break;
                case EfHatchComment sentComment when entry.State == EntityState.Modified
                    && sentComment.SentAt is not null
                    && entry.OriginalValues.GetValue<DateTimeOffset?>(nameof(EfHatchComment.SentAt)) is null:
                    sentComment.SentAt = happenedAt;
                    break;
                case EfHatchIssue modifiedIssue when entry.State == EntityState.Modified
                    && modifiedIssue.ClosedAt is not null
                    && entry.OriginalValues.GetValue<DateTimeOffset?>(nameof(EfHatchIssue.ClosedAt)) is null:
                    modifiedIssue.ClosedAt = happenedAt;
                    break;
            }
        }
    }

    public DbSet<EfHatchProject> Projects => Set<EfHatchProject>();
    public DbSet<EfHatchProjectRepository> ProjectRepositories => Set<EfHatchProjectRepository>();
    public DbSet<EfHatchProjectMember> ProjectMembers => Set<EfHatchProjectMember>();
    public DbSet<EfHatchListAgent> ListAgents => Set<EfHatchListAgent>();
    public DbSet<EfHatchListTodayLine> ListTodayLines => Set<EfHatchListTodayLine>();
    public DbSet<EfHatchTodoChange> TodoChanges => Set<EfHatchTodoChange>();
    public DbSet<EfHatchTodoTime> TodoTimes => Set<EfHatchTodoTime>();
    public DbSet<EfHatchPersonScope> PersonScopes => Set<EfHatchPersonScope>();
    public DbSet<EfHatchPersonScopeProject> PersonScopeProjects => Set<EfHatchPersonScopeProject>();
    public DbSet<EfHatchPersonHome> PersonHomes => Set<EfHatchPersonHome>();
    public DbSet<EfHatchPersonReadinessView> PersonReadinessViews => Set<EfHatchPersonReadinessView>();
    public DbSet<EfHatchPersonReadinessOpens> PersonReadinessOpens => Set<EfHatchPersonReadinessOpens>();
    public DbSet<EfHatchPersonAway> PersonAways => Set<EfHatchPersonAway>();
    public DbSet<EfHatchAwayReturnDecision> AwayReturnDecisions => Set<EfHatchAwayReturnDecision>();
    public DbSet<EfHatchPersonClock> PersonClocks => Set<EfHatchPersonClock>();
    public DbSet<EfHatchPersonRounding> PersonRoundings => Set<EfHatchPersonRounding>();
    public DbSet<EfHatchPersonVisit> PersonVisits => Set<EfHatchPersonVisit>();
    public DbSet<EfHatchWorkSession> WorkSessions => Set<EfHatchWorkSession>();
    public DbSet<EfHatchWorkSessionEntry> WorkSessionEntries => Set<EfHatchWorkSessionEntry>();
    public DbSet<EfHatchProjectLogo> ProjectLogos => Set<EfHatchProjectLogo>();
    public DbSet<EfHatchProjectLadder> ProjectLadders => Set<EfHatchProjectLadder>();
    public DbSet<EfHatchLadderProposal> LadderProposals => Set<EfHatchLadderProposal>();
    public DbSet<EfHatchProjectReportNote> ProjectReportNotes => Set<EfHatchProjectReportNote>();
    public DbSet<EfHatchProjectKnownFailure> ProjectKnownFailures => Set<EfHatchProjectKnownFailure>();
    public DbSet<EfHatchSecondTry> SecondTries => Set<EfHatchSecondTry>();
    public DbSet<EfHatchProjectEvent> ProjectEvents => Set<EfHatchProjectEvent>();
    public DbSet<EfHatchProjectRunnerAside> ProjectRunnerAsides => Set<EfHatchProjectRunnerAside>();
    public DbSet<EfHatchAttachment> Attachments => Set<EfHatchAttachment>();
    public DbSet<EfHatchStatus> Statuses => Set<EfHatchStatus>();
    public DbSet<EfHatchIssue> Issues => Set<EfHatchIssue>();
    public DbSet<EfHatchComment> Comments => Set<EfHatchComment>();
    public DbSet<EfHatchConversation> Conversations => Set<EfHatchConversation>();
    public DbSet<EfHatchConversationTurn> ConversationTurns => Set<EfHatchConversationTurn>();
    public DbSet<EfHatchConversationEvent> ConversationEvents => Set<EfHatchConversationEvent>();
    public DbSet<EfHatchRunnerTakeover> RunnerTakeovers => Set<EfHatchRunnerTakeover>();
    public DbSet<EfHatchDream> Dreams => Set<EfHatchDream>();
    public DbSet<EfHatchIssueEvent> IssueEvents => Set<EfHatchIssueEvent>();
    public DbSet<EfHatchPlaybook> Playbooks => Set<EfHatchPlaybook>();
    public DbSet<EfHatchLocalModel> LocalModels => Set<EfHatchLocalModel>();
    public DbSet<EfHatchPlaybookProposal> PlaybookProposals => Set<EfHatchPlaybookProposal>();
    public DbSet<EfHatchPlaybookProposalChange> PlaybookProposalChanges => Set<EfHatchPlaybookProposalChange>();
    public DbSet<EfHatchWipLimit> WipLimits => Set<EfHatchWipLimit>();
    public DbSet<EfHatchIssueDependency> Dependencies => Set<EfHatchIssueDependency>();
    public DbSet<EfHatchIssueRunnerOmission> RunnerOmissions => Set<EfHatchIssueRunnerOmission>();
    public DbSet<EfHatchIssueBreakdown> IssueBreakdowns => Set<EfHatchIssueBreakdown>();
    public DbSet<EfHatchDreamThread> DreamThreads => Set<EfHatchDreamThread>();
    public DbSet<EfHatchDreamRemand> DreamRemands => Set<EfHatchDreamRemand>();
    public DbSet<EfHatchPitch> Pitches => Set<EfHatchPitch>();
    public DbSet<EfHatchPitchVerdict> PitchVerdicts => Set<EfHatchPitchVerdict>();
    public DbSet<EfHatchPitchSeed> PitchSeeds => Set<EfHatchPitchSeed>();
    public DbSet<EfHatchScreeningPitch> ScreeningPitches => Set<EfHatchScreeningPitch>();
    public DbSet<EfHatchAreaShaping> AreaShapings => Set<EfHatchAreaShaping>();
    public DbSet<EfHatchArea> Areas => Set<EfHatchArea>();
    public DbSet<EfHatchAreaLevel> AreaLevels => Set<EfHatchAreaLevel>();
    public DbSet<EfHatchAreaNumber> AreaNumbers => Set<EfHatchAreaNumber>();
    public DbSet<EfHatchAreaClimb> AreaClimbs => Set<EfHatchAreaClimb>();
    public DbSet<EfHatchAreaClimbIssue> AreaClimbIssues => Set<EfHatchAreaClimbIssue>();
    public DbSet<EfHatchCapability> Capabilities => Set<EfHatchCapability>();
    public DbSet<EfHatchCapabilityLink> CapabilityLinks => Set<EfHatchCapabilityLink>();
    public DbSet<EfHatchCapabilityVerdict> CapabilityVerdicts => Set<EfHatchCapabilityVerdict>();
    public DbSet<EfHatchChangeOutcome> ChangeOutcomes => Set<EfHatchChangeOutcome>();
    public DbSet<EfHatchWorkLogEntry> WorkLog => Set<EfHatchWorkLogEntry>();
    public DbSet<EfHatchMergeCheck> MergeChecks => Set<EfHatchMergeCheck>();
    public DbSet<EfHatchBuildCheck> BuildChecks => Set<EfHatchBuildCheck>();
    public DbSet<EfHatchLanding> Landings => Set<EfHatchLanding>();
    public DbSet<EfHatchContribution> Contributions => Set<EfHatchContribution>();
    public DbSet<EfHatchTrunkBuild> TrunkBuilds => Set<EfHatchTrunkBuild>();
    public DbSet<EfHatchChangelogTask> ChangelogTasks => Set<EfHatchChangelogTask>();
    public DbSet<EfHatchPlaybookFile> PlaybookFiles => Set<EfHatchPlaybookFile>();
    public DbSet<EfHatchDependencyFile> DependencyFiles => Set<EfHatchDependencyFile>();
    public DbSet<EfHatchChangelogFile> ChangelogFiles => Set<EfHatchChangelogFile>();
    public DbSet<EfHatchVerdict> Verdicts => Set<EfHatchVerdict>();

    /// <summary>The goose's record of its sweeps. Belongs to no project, so it has no query filter.</summary>
    public DbSet<EfHatchGooseRun> GooseRuns => Set<EfHatchGooseRun>();

    /// <summary>The board's part. Belongs to no project, so it has no query filter.</summary>
    public DbSet<EfHatchPart> Parts => Set<EfHatchPart>();

    /// <summary>What the part is watching - see <see cref="EfHatchPartThread"/>. Filtered by its ticket's project, where it has one.</summary>
    public DbSet<EfHatchPartThread> PartThreads => Set<EfHatchPartThread>();

    /// <summary>Each time the part was due to think - see <see cref="EfHatchPartPass"/>.</summary>
    public DbSet<EfHatchPartPass> PartPasses => Set<EfHatchPartPass>();

    /// <summary>The looks that made no pass - see <see cref="EfHatchPartLook"/>.</summary>
    public DbSet<EfHatchPartLook> PartLooks => Set<EfHatchPartLook>();

    /// <summary>How far the part may go on its own with each kind of action - see <see cref="EfHatchPartLevel"/>.</summary>
    public DbSet<EfHatchPartLevel> PartLevels => Set<EfHatchPartLevel>();

    /// <summary>What the part proposed a person could do, and what came of it - see <see cref="EfHatchPartProposal"/>. Filtered by its ticket's project.</summary>
    public DbSet<EfHatchPartProposal> PartProposals => Set<EfHatchPartProposal>();

    /// <summary>The kept figures of finished weeks - see <see cref="EfHatchWaitWeek"/>.</summary>
    public DbSet<EfHatchWaitWeek> WaitWeeks => Set<EfHatchWaitWeek>();

    /// <summary>When a <see cref="FindingCheck"/>'s condition began, before it stands long enough to open a <see cref="GooseFindings"/> row.</summary>
    public DbSet<EfHatchGooseSighting> GooseSightings => Set<EfHatchGooseSighting>();

    /// <summary>The goose's stored findings - see <see cref="EfHatchGooseFinding"/>.</summary>
    public DbSet<EfHatchGooseFinding> GooseFindings => Set<EfHatchGooseFinding>();

    /// <summary>
    /// The processes that have spoken to this Hatch lately, and what the board
    /// would like each to do next. Keyed on the name a runner already calls
    /// itself by, and related to nothing: a runner is an identity a checkout
    /// computes, not a row that belongs to an issue.
    /// </summary>
    public DbSet<EfHatchRunner> LegacyRunners => Set<EfHatchRunner>();

    /// <summary>
    /// What the board has chosen for each runner key, as against
    /// <see cref="LegacyRunners"/>, which is what the processes report. Keyed by the
    /// API key's id, with no foreign key into the core schema.
    /// </summary>
    public DbSet<EfHatchRunnerConfig> RunnerConfigs => Set<EfHatchRunnerConfig>();
    public DbSet<EfHatchRunnerSession> RunnerSessions => Set<EfHatchRunnerSession>();

    /// <summary>Every change of a runner's state, with its instant - see <see cref="EfHatchRunnerState"/>.</summary>
    public DbSet<EfHatchRunnerState> RunnerStates => Set<EfHatchRunnerState>();

    /// <summary>Why a runner was handed nothing - see <see cref="EfHatchRunnerIdleReason"/>.</summary>
    public DbSet<EfHatchRunnerIdleReason> RunnerIdleReasons => Set<EfHatchRunnerIdleReason>();

    /// <summary>What a runner could not do, one row per failure - see <see cref="EfHatchRunnerFailure"/>.</summary>
    public DbSet<EfHatchRunnerFailure> RunnerFailures => Set<EfHatchRunnerFailure>();

    /// <summary>The tickets let go for a runner failure - see <see cref="EfHatchRunnerFailureIssue"/>.</summary>
    public DbSet<EfHatchRunnerFailureIssue> RunnerFailureIssues => Set<EfHatchRunnerFailureIssue>();

    /// <summary>The chat workspaces Hatch is connected to - see <see cref="EfHatchChatWorkspace"/>.</summary>
    public DbSet<EfHatchChatWorkspace> ChatWorkspaces => Set<EfHatchChatWorkspace>();

    /// <summary>The projects a chat workspace is bound to - see <see cref="EfHatchChatWorkspaceProject"/>.</summary>
    public DbSet<EfHatchChatWorkspaceProject> ChatWorkspaceProjects => Set<EfHatchChatWorkspaceProject>();

    /// <summary>The channels set up as rooms - see <see cref="EfHatchChatRoom"/>.</summary>
    public DbSet<EfHatchChatRoom> ChatRooms => Set<EfHatchChatRoom>();

    /// <summary>The projects a room is scoped to - see <see cref="EfHatchChatRoomProject"/>.</summary>
    public DbSet<EfHatchChatRoomProject> ChatRoomProjects => Set<EfHatchChatRoomProject>();

    /// <summary>When a room's progress report posts - see <see cref="EfHatchChatRoomReportSchedule"/>.</summary>
    public DbSet<EfHatchChatRoomReportSchedule> ChatRoomReportSchedules => Set<EfHatchChatRoomReportSchedule>();

    /// <summary>When a room's flow report posts - see <see cref="EfHatchChatRoomFlowSchedule"/>.</summary>
    public DbSet<EfHatchChatRoomFlowSchedule> ChatRoomFlowSchedules => Set<EfHatchChatRoomFlowSchedule>();

    /// <summary>Each scheduled progress report, and the period it covered - see <see cref="EfHatchChatRoomReportPost"/>.</summary>
    public DbSet<EfHatchChatRoomReportPost> ChatRoomReportPosts => Set<EfHatchChatRoomReportPost>();

    /// <summary>When a room's readiness posts - see <see cref="EfHatchChatRoomReadinessSchedule"/>.</summary>
    public DbSet<EfHatchChatRoomReadinessSchedule> ChatRoomReadinessSchedules => Set<EfHatchChatRoomReadinessSchedule>();

    /// <summary>The areas a room's readiness schedule leaves out - see <see cref="EfHatchChatRoomReadinessArea"/>.</summary>
    public DbSet<EfHatchChatRoomReadinessArea> ChatRoomReadinessAreas => Set<EfHatchChatRoomReadinessArea>();

    /// <summary>Each scheduled readiness message, and the instants it read and was composed - see <see cref="EfHatchChatRoomReadinessPost"/>.</summary>
    public DbSet<EfHatchChatRoomReadinessPost> ChatRoomReadinessPosts => Set<EfHatchChatRoomReadinessPost>();

    /// <summary>Things Hatch has announced to chat, heard by any room or none - see <see cref="EfHatchChatSubject"/>.</summary>
    public DbSet<EfHatchChatSubject> ChatSubjects => Set<EfHatchChatSubject>();

    /// <summary>Direct messages not sent because their person was away - see <see cref="EfHatchChatHeldMessage"/>.</summary>
    public DbSet<EfHatchChatHeldMessage> ChatHeldMessages => Set<EfHatchChatHeldMessage>();

    /// <summary>The threads a ticket was lately filed from - see <see cref="EfHatchChatFiledThread"/>.</summary>
    public DbSet<EfHatchChatFiledThread> ChatFiledThreads => Set<EfHatchChatFiledThread>();

    /// <summary>The replies to tickets filed from chat, found by a button press - see <see cref="EfHatchChatFilingReply"/>.</summary>
    public DbSet<EfHatchChatFilingReply> ChatFilingReplies => Set<EfHatchChatFilingReply>();

    /// <summary>The chat threads that carry on a conversation - see <see cref="EfHatchChatConversation"/>.</summary>
    public DbSet<EfHatchChatConversation> ChatConversations => Set<EfHatchChatConversation>();

    /// <summary>Each turn's answer in such a thread - see <see cref="EfHatchChatConversationAnswer"/>.</summary>
    public DbSet<EfHatchChatConversationAnswer> ChatConversationAnswers => Set<EfHatchChatConversationAnswer>();

    /// <summary>The runs a person starts in a direct message thread by saying how long they have - see <see cref="EfHatchChatWaitingRun"/>.</summary>
    public DbSet<EfHatchChatWaitingRun> ChatWaitingRuns => Set<EfHatchChatWaitingRun>();

    /// <summary>The messages of such a run, each the proof a button on it is Hatch's - see <see cref="EfHatchChatWaitingRunItem"/>.</summary>
    public DbSet<EfHatchChatWaitingRunItem> ChatWaitingRunItems => Set<EfHatchChatWaitingRunItem>();

    /// <summary>The message in such a thread that offers a takeover and follows it - see <see cref="EfHatchChatTakeoverMessage"/>.</summary>
    public DbSet<EfHatchChatTakeoverMessage> ChatTakeoverMessages => Set<EfHatchChatTakeoverMessage>();

    /// <summary>The channels somebody removed the app from - see <see cref="EfHatchChatLeftChannel"/>.</summary>
    public DbSet<EfHatchChatLeftChannel> ChatLeftChannels => Set<EfHatchChatLeftChannel>();

    /// <summary>Messages queued for rooms - see <see cref="EfHatchChatMessage"/>.</summary>
    public DbSet<EfHatchChatMessage> ChatMessages => Set<EfHatchChatMessage>();

    /// <summary>The files that go under queued messages - see <see cref="EfHatchChatMessageFile"/>.</summary>
    public DbSet<EfHatchChatMessageFile> ChatMessageFiles => Set<EfHatchChatMessageFile>();

    /// <summary>Problems that belong to no project, and whether each is still standing - see <see cref="EfHatchChatProblem"/>.</summary>
    public DbSet<EfHatchChatProblem> ChatProblems => Set<EfHatchChatProblem>();

    /// <summary>A person's Slack member in a workspace, waiting or confirmed - see <see cref="EfHatchChatLink"/>.</summary>
    public DbSet<EfHatchChatLink> ChatLinks => Set<EfHatchChatLink>();

    /// <summary>The confirmation messages a person has sent, kept an hour to count them - see <see cref="EfHatchChatLinkSend"/>.</summary>
    public DbSet<EfHatchChatLinkSend> ChatLinkSends => Set<EfHatchChatLinkSend>();

    /// <summary>One row per process start, saying which build serves - see <see cref="EfHatchServingBuild"/>.</summary>
    public DbSet<EfHatchServingBuild> ServingBuilds => Set<EfHatchServingBuild>();

    /// <summary>Destructive contract steps already applied - see <see cref="EfHatchContractStep"/>.</summary>
    public DbSet<EfHatchContractStep> ContractSteps => Set<EfHatchContractStep>();

    /// <summary>
    /// EF warns, at every start, that <c>PersonScopeProjects</c> is the required
    /// end of a relationship to a filtered <c>Projects</c>. It is the one table
    /// left unfiltered on purpose: the people-and-scopes routes read and rewrite
    /// it, and a filter would let an admin whose own scope is narrowed drop other
    /// people's entries for projects they cannot see. The warning is silenced
    /// because the guard is <c>QueryFilterModelAuditTests</c>, which names that
    /// table with the reason and fails on any other that reaches a project bare.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(w =>
            w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

    /// <summary>
    /// Every <see cref="DateTimeOffset"/> is written at offset zero, whatever a
    /// caller sent: Npgsql refuses any other offset (HA-3772). Here rather than in
    /// a JSON converter so no route, query string or job can meet it again.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        var issue = modelBuilder.Entity<EfHatchIssue>();

        // Dollars and cents, the scale MaxSpend has.
        issue.Property(i => i.BudgetUsd).HasPrecision(18, 2);

        // Restrict, not cascade: a project or a status is deleted through an
        // endpoint that first refuses while anything still points at it (409
        // with a reason). Cascade here would turn that considered refusal into
        // a delete that silently takes the board's contents with it - and the
        // guard is the kind of thing a future code path can forget, while the
        // constraint is not.
        issue.HasOne(i => i.Project)
            .WithMany(p => p.Issues)
            .HasForeignKey(i => i.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        issue.HasOne(i => i.Status)
            .WithMany()
            .HasForeignKey(i => i.StatusId)
            .OnDelete(DeleteBehavior.Restrict);

        // Deleting an epic orphans its stories rather than deleting them.
        // Losing a parent is an outdent; losing an epic should not quietly take
        // eleven stories off the board.
        // An issue belongs to a person, or to a key, or to nobody - never to
        // both. The controller clears one column when it writes the other and
        // refuses a request naming both with a sentence, so this is the backstop
        // and never the error a caller sees. Tests run on the in-memory
        // provider, which ignores check constraints; the controller guard is
        // therefore the one under test, which is the honest split.
        issue.ToTable(t => t.HasCheckConstraint(
            "CK_Issues_OneAssignee",
            "num_nonnulls(\"AssigneePersonId\", \"AssigneeApiKeyId\") <= 1"));

        // Who gave the todo away: the same split as the assignee above, and the
        // same backstop - TodoGiving is what is under test.
        issue.ToTable(t => t.HasCheckConstraint(
            "CK_Issues_OneGiver",
            "num_nonnulls(\"GivenByPersonId\", \"GivenByApiKeyId\") <= 1"));

        issue.HasOne(i => i.Parent)
            .WithMany(i => i.Children)
            .HasForeignKey(i => i.ParentId)
            .OnDelete(DeleteBehavior.SetNull);

        issue.HasOne(i => i.FiledFrom)
            .WithMany(i => i.Filed)
            .HasForeignKey(i => i.FiledFromId)
            .OnDelete(DeleteBehavior.SetNull);
        issue.HasIndex(i => i.FiledFromId);

        issue.HasOne(i => i.StopgapCause)
            .WithMany()
            .HasForeignKey(i => i.StopgapCauseId)
            .OnDelete(DeleteBehavior.SetNull);
        issue.HasIndex(i => i.StopgapCauseId);

        // The question a parked ticket waits for. SetNull, so deleting the question leaves the ticket parked
        // and asking nothing. Partial and concurrent for the reason Comments.AskedAgainId is: almost no
        // ticket holds one, and the table holds rows.
        issue.HasOne(i => i.WaitsForQuestion)
            .WithMany()
            .HasForeignKey(i => i.WaitsForQuestionId)
            .OnDelete(DeleteBehavior.SetNull);
        issue.HasIndex(i => i.WaitsForQuestionId)
            .HasFilter("\"WaitsForQuestionId\" IS NOT NULL")
            .IsCreatedConcurrently();

        // The question a person's mark to split names. SetNull, so deleting the question leaves the mark
        // without one. Partial and concurrent for the reason WaitsForQuestionId's is.
        issue.HasOne(i => i.SplitAskedQuestion)
            .WithMany()
            .HasForeignKey(i => i.SplitAskedQuestionId)
            .OnDelete(DeleteBehavior.SetNull);
        issue.HasIndex(i => i.SplitAskedQuestionId)
            .HasFilter("\"SplitAskedQuestionId\" IS NOT NULL")
            .IsCreatedConcurrently();

        // The split a session made and no person has seen yet. Partial and concurrent for the reason
        // WaitsForQuestionId's is: almost no ticket holds one, and the table holds rows.
        issue.HasIndex(i => i.SplitUnseenAt)
            .HasFilter("\"SplitUnseenAt\" IS NOT NULL")
            .IsCreatedConcurrently();

        // The claim heartbeat's one cheap question - is any open issue at
        // emergency level - reads only these rows (Preemption), so the index
        // holds only them: nearly every issue is normal and has no entry.
        issue.HasIndex(i => i.Priority)
            .HasFilter($"\"Priority\" = {(global::Hatch.Contracts.PriorityLevels.Emergency)}");

        // Runners.HeldAsync reads the claims in force - a handful of rows among every issue - on every runner
        // read, so the index holds only claimed rows. A claim heartbeat writes neither column, so it costs a
        // beat nothing. The query filters ClaimRunner for not-null as well: that is what lets the planner use it.
        issue.HasIndex(i => i.ClaimRunner)
            .HasFilter("\"ClaimToken\" IS NOT NULL")
            .IsCreatedConcurrently();

        // Mirrors EfHatchProject.RunnerTags' own default below, for the same
        // reason: EnsureCreated must leave the same empty-array default a
        // migrated row carries.
        issue.Property(i => i.RunnerTags).HasColumnType("jsonb").HasDefaultValue("[]");

        // Go to lists issues most recently active first: "ORDER BY ActivityAt DESC, Id DESC LIMIT n" walks this index
        // for a number or a key prefix, and for a common title word. The default keeps a row the old build inserts
        // non-null while a migration is running; the save (ApplyActivity) sets it for every row the new build writes.
        issue.Property(i => i.ActivityAt).HasDefaultValueSql("now()");
        issue.HasIndex(i => new { i.ActivityAt, i.Id })
            .IsDescending(true, true)
            .IsCreatedConcurrently();

        // The same order within one project: without it, Go to reads a project nobody has touched lately by walking
        // the whole board past every newer issue (GoToController.OfOne, which says how the query has to be written).
        issue.HasIndex(i => new { i.ProjectId, i.ActivityAt, i.Id })
            .IsDescending(false, true, true)
            .IsCreatedConcurrently();

        modelBuilder.Entity<EfHatchStatus>(e =>
        {
            // Mirrors EfHatchProject.RunnerTags' own default below, for the same
            // reason: EnsureCreated must leave the same empty-array default a
            // migrated row carries.
            e.Property(s => s.RunnerTags).HasColumnType("jsonb").HasDefaultValue("[]");
        });

        // Comments and events, on the other hand, have no meaning without their
        // issue - and this is the accepted MVP gap written down in the plan: a
        // deleted issue takes its audit trail with it.
        modelBuilder.Entity<EfHatchComment>(e =>
        {
            e.HasOne(c => c.Issue)
                .WithMany(i => i.Comments)
                .HasForeignKey(c => c.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            // An answer points at the question it settles, on the same issue.
            //
            // NoAction rather than the Restrict used everywhere else, and the
            // difference is load-bearing here: deleting an issue cascades to
            // every comment on it, question and answer together, and PostgreSQL
            // checks a RESTRICT immediately - the answer row would be seen
            // pointing at a question mid-delete and the whole delete would fail.
            // NO ACTION is checked once the statement is finished, by which
            // point both rows have gone and there is nothing to complain about.
            e.HasOne(c => c.Answers)
                .WithMany(c => c.AnsweredBy)
                .HasForeignKey(c => c.AnswersId)
                .OnDelete(DeleteBehavior.NoAction);

            // A question set aside points at the one asked in its place, on any
            // ticket. SetNull, so deleting the newer question opens the older.
            e.HasOne(c => c.AskedAgain)
                .WithMany()
                .HasForeignKey(c => c.AskedAgainId)
                .OnDelete(DeleteBehavior.SetNull);

            // Partial, for the delete's own sake: almost no comment points at one.
            // Concurrent, since the table holds rows.
            e.HasIndex(c => c.AskedAgainId).HasFilter("\"AskedAgainId\" IS NOT NULL").IsCreatedConcurrently();

            // jsonb for the reason the event payload is - see
            // EfHatchComment.Options.
            e.Property(c => c.Options).HasColumnType("jsonb");

            // QuestionTrail.ReadAsync's two reads of the thread (HA-2782). Each
            // index holds only the rows its read wants - the questions, the
            // answers - so a long thread of ordinary comments costs the reads
            // nothing, and a write of an ordinary comment pays nothing.
            //
            // Named in the model, not only in the database: both are on the
            // same column, and EF would otherwise read the second HasIndex as
            // the first and keep only one.
            e.HasIndex([nameof(EfHatchComment.CreatedAt)], "IX_Comments_Questions")
                .HasFilter($"\"Kind\" = '{EfHatchComment.Question}'");
            e.HasIndex([nameof(EfHatchComment.CreatedAt)], "IX_Comments_Answers")
                .HasFilter("\"AnswersId\" IS NOT NULL");
        });

        // One row per decision shown on a return message, keyed by the message's own subject so a second
        // AwayReturnJob run for the same spell never doubles a row, and Keep all reads back exactly what was shown.
        modelBuilder.Entity<EfHatchAwayReturnDecision>()
            .HasIndex(d => new { d.Subject, d.QuestionId })
            .IsUnique();

        // A conversation's turns and lines go with it. Its person and its key are
        // not foreign keys: a key lives in another store, and a person's id is
        // only ever compared, as the runners' owner ids are.
        modelBuilder.Entity<EfHatchConversationTurn>(e =>
        {
            e.HasOne(t => t.Conversation)
                .WithMany()
                .HasForeignKey(t => t.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(t => t.Cost).HasPrecision(18, 8);

            // The database holds the refusal of a second send: one open turn
            // per conversation, however two requests race.
            e.HasIndex(t => t.ConversationId)
                .IsUnique()
                .HasFilter($"\"State\" <> '{EfHatchConversationTurn.Ended}'");
        });

        modelBuilder.Entity<EfHatchRunnerTakeover>(e =>
        {
            e.HasOne(t => t.Conversation)
                .WithMany()
                .HasForeignKey(t => t.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            // One open takeover per runner, however two presses race.
            e.HasIndex(t => t.ApiKeyId)
                .IsUnique()
                .HasFilter("\"EndedAt\" IS NULL");
        });

        modelBuilder.Entity<EfHatchConversation>().Property(c => c.Cost).HasPrecision(18, 8);

        modelBuilder.Entity<EfHatchConversationEvent>()
            .HasOne<EfHatchConversation>()
            .WithMany()
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EfHatchIssueEvent>(e =>
        {
            e.HasOne(x => x.Issue)
                .WithMany(i => i.Events)
                .HasForeignKey(x => x.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            // jsonb rather than text: the payload shape differs per kind, and
            // the day someone asks "which issues moved out of review twice"
            // that is a query against this column rather than a migration.
            e.Property(x => x.Payload).HasColumnType("jsonb");

            // LetGo.ByAsync's prefilter: the release events whose payload
            // contains { outcome, runner }, read on every next and queue that
            // names its runner. A GIN index over only the release events, so
            // every other kind's write pays nothing for it and it stays small.
            // The filter is the read's own Kind predicate, written as the
            // literal EF inlines, so Postgres can prove the read implies it.
            e.HasIndex(x => x.Payload)
                .HasMethod("gin")
                .HasOperators("jsonb_path_ops")
                .HasFilter($"\"Kind\" = '{EfHatchIssueEvent.ClaimReleased}'");

            // What a conversation wrote, read by the conversation. Most events have none,
            // so the index holds only the ones that do. Concurrent: the table has rows.
            e.HasIndex(x => x.ConversationId)
                .HasFilter("\"ConversationId\" IS NOT NULL")
                .IsCreatedConcurrently();
        });

        // Restrict for the same reason issues restrict: a column is deleted
        // through an endpoint that refuses while anything still points at it,
        // and cascade here would let deleting "review" quietly take the
        // instructions for reaching it as well.
        modelBuilder.Entity<EfHatchPlaybook>(e =>
        {
            e.HasOne(p => p.FromStatus)
                .WithMany()
                .HasForeignKey(p => p.FromStatusId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(p => p.ToStatus)
                .WithMany()
                .HasForeignKey(p => p.ToStatusId)
                .OnDelete(DeleteBehavior.Restrict);

            // Same argument as FromStatus/ToStatus above: a project is deleted
            // through an endpoint that refuses while a playbook still names it,
            // and cascade here would let that deletion quietly take the row
            // with it instead.
            e.HasOne(p => p.Project)
                .WithMany()
                .HasForeignKey(p => p.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            // Matches the PlaybookShape migration's own defaultValue, so a
            // database built straight from this model - EnsureCreated, as the
            // test suite's own database does - gets the same column default a
            // sequential migration run leaves behind, and an INSERT that never
            // names Shape still gets one.
            e.Property(p => p.Shape).HasDefaultValue(EfHatchPlaybook.AnyShape);

            // Matches AddPlaybookIsCheck's own defaultValue, for the same
            // reason as Shape above: EnsureCreated must leave the same column
            // default a sequential migration run would.
            e.Property(p => p.IsCheck).HasDefaultValue(false);

            // Matches AddPlaybookAnswersQuestions' own defaultValue, for the
            // same reason as IsCheck above.
            e.Property(p => p.AnswersQuestions).HasDefaultValue(false);

            // Matches AddPlaybookWorksOutChanges' own defaultValue, for the
            // same reason as AnswersQuestions above.
            e.Property(p => p.WorksOutChanges).HasDefaultValue(false);

            // Matches AddPlaybookShapesAmbition's own defaultValue, for the
            // same reason as WorksOutChanges above.
            e.Property(p => p.ShapesAmbition).HasDefaultValue(false);

            // Matches AddPlaybookDesigns' own defaultValue, for the same
            // reason as ShapesAmbition above.
            e.Property(p => p.Designs).HasDefaultValue(false);

            // Matches AddPlaybookSplits' own defaultValue, for the same
            // reason as Designs above.
            e.Property(p => p.Splits).HasDefaultValue(false);

            // jsonb rather than text, the same reason EfHatchComment.Options is:
            // the stored shape is a list, not a scalar, and the day somebody
            // asks "which rows deny Bash" that is a query against this column
            // rather than a migration.
            e.Property(p => p.DeniedTools).HasColumnType("jsonb");
        });

        // SetNull on the ticket: a proposal is a record of what was asked for,
        // and it outlives the issue that prompted it.
        modelBuilder.Entity<EfHatchPlaybookProposal>(e =>
        {
            e.HasOne(p => p.Issue)
                .WithMany()
                .HasForeignKey(p => p.IssueId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A change has no meaning without its proposal, so deleting the
        // proposal takes them. The playbook is the other way round: deleting
        // one leaves the change standing with a null PlaybookId, because Before
        // still says what it was and the proposal should still read afterwards.
        modelBuilder.Entity<EfHatchPlaybookProposalChange>(e =>
        {
            e.HasOne(c => c.Proposal)
                .WithMany(p => p.Changes)
                .HasForeignKey(c => c.ProposalId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(c => c.Playbook)
                .WithMany()
                .HasForeignKey(c => c.PlaybookId)
                .OnDelete(DeleteBehavior.SetNull);

            // jsonb for the reason EfHatchPlaybook.DeniedTools is: the stored
            // shape is a document, and "which proposals touch the prompt" is a
            // query against these columns rather than a migration.
            e.Property(c => c.Before).HasColumnType("jsonb");
            e.Property(c => c.Patch).HasColumnType("jsonb");
        });

        // Cascade from both ends, which is the one place in this module where
        // that is obviously right: an edge has no meaning without either issue,
        // so deleting either takes the edges pointing at it in both directions.
        // No inverse navigation on the issue for either end - two collections
        // told apart only by name, and nothing reads them.
        modelBuilder.Entity<EfHatchIssueDependency>(e =>
        {
            e.HasOne(d => d.Issue)
                .WithMany()
                .HasForeignKey(d => d.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(d => d.DependsOn)
                .WithMany()
                .HasForeignKey(d => d.DependsOnId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchPersonVisit>().HasKey(v => new { v.PersonId, v.Page });

        // A person has at most one running session, on every device: the index
        // covers only the rows with no end, so ended sessions are as many as they
        // like and two clock-ins at once cannot both land.
        modelBuilder.Entity<EfHatchWorkSession>(e =>
        {
            e.Property(w => w.Id).ValueGeneratedNever();
            e.HasIndex(w => w.PersonId)
                .IsUnique()
                .HasDatabaseName("IX_WorkSessions_PersonId_Running")
                .HasFilter("\"EndedAt\" IS NULL");
            e.HasIndex(w => new { w.PersonId, w.StartedAt });
        });

        // A session's log goes with the session.
        modelBuilder.Entity<EfHatchWorkSessionEntry>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne(x => x.WorkSession)
                .WithMany(w => w.Entries)
                .HasForeignKey(x => x.WorkSessionId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.WorkSessionId, x.At });

            // A line about a todo goes with the todo, as a stretch of time on it does. Reopening
            // the todo leaves the line; deleting it takes the line.
            e.HasOne(x => x.Todo)
                .WithMany()
                .HasForeignKey(x => x.TodoId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TodoId);
        });

        // An edge has no meaning without either row, so deleting either takes
        // it, in both directions. No inverse navigation on the dream or the
        // issue for either end - two collections told apart only by name, and
        // nothing reads them.
        modelBuilder.Entity<EfHatchDreamThread>(e =>
        {
            e.HasKey(t => new { t.DreamId, t.IssueId });

            e.HasOne(t => t.Dream)
                .WithMany()
                .HasForeignKey(t => t.DreamId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(t => t.Issue)
                .WithMany()
                .HasForeignKey(t => t.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A part's thread goes with its part, and with its ticket where it has
        // one. A free-standing thing has no ticket and no cascade from one.
        modelBuilder.Entity<EfHatchPartThread>(e =>
        {
            e.HasOne(t => t.Part)
                .WithMany()
                .HasForeignKey(t => t.PartId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(t => t.Issue)
                .WithMany()
                .HasForeignKey(t => t.IssueId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A part's passes and looks go with it. At most one open pass a part,
        // which the database holds, so two servers cannot each make one.
        modelBuilder.Entity<EfHatchPartPass>(e =>
        {
            e.HasOne(p => p.Part)
                .WithMany()
                .HasForeignKey(p => p.PartId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(p => p.PartId).IsUnique().HasFilter("\"EndedAt\" IS NULL");
        });

        // A proposal goes with its ticket. Its pass is not a foreign key: passes are pruned by age.
        modelBuilder.Entity<EfHatchPartProposal>().Property(p => p.Args).HasDefaultValue("{}");
        modelBuilder.Entity<EfHatchPartProposal>().HasOne(p => p.Issue)
            .WithMany()
            .HasForeignKey(p => p.IssueId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EfHatchPartLook>().HasOne(l => l.Part)
            .WithMany()
            .HasForeignKey(l => l.PartId)
            .OnDelete(DeleteBehavior.Cascade);

        // One row a project and week, and it goes with its project.
        modelBuilder.Entity<EfHatchWaitWeek>(e =>
        {
            e.HasKey(w => new { w.ProjectId, w.WeekStart });

            e.HasOne(w => w.Project)
                .WithMany()
                .HasForeignKey(w => w.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade both ways, as for a thread: a remand means nothing without
        // the dream or the issue. Deleting the dream removes the rows and moves
        // no issue; deleting an issue removes its row and leaves the dream.
        modelBuilder.Entity<EfHatchDreamRemand>(e =>
        {
            e.HasKey(r => new { r.DreamId, r.IssueId });

            e.HasOne(r => r.Dream)
                .WithMany()
                .HasForeignKey(r => r.DreamId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.Issue)
                .WithMany()
                .HasForeignKey(r => r.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade: a breakdown means nothing once the issue it describes is gone.
        modelBuilder.Entity<EfHatchIssueBreakdown>(e =>
        {
            e.HasOne(b => b.Issue)
                .WithOne()
                .HasForeignKey<EfHatchIssueBreakdown>(b => b.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade: an omission means nothing once the issue it names is gone.
        modelBuilder.Entity<EfHatchIssueRunnerOmission>(e =>
        {
            e.HasKey(o => new { o.IssueId, o.RunnerName });

            e.HasOne(o => o.Issue)
                .WithMany(i => i.RunnerOmissions)
                .HasForeignKey(o => o.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Two places, because a spend cap is dollars and cents and the default
        // scale would refuse the number an operator types into the box.
        modelBuilder.Entity<EfHatchRunner>().Property(r => r.MaxSpend).HasPrecision(18, 2);
        // The same scale CostUsd has: what a runner reports having spent is
        // priced per token, and the CLI rounds it for display.
        modelBuilder.Entity<EfHatchRunner>().Property(r => r.Spent).HasPrecision(18, 8);

        modelBuilder.Entity<EfHatchRunnerConfig>(e =>
        {
            // Mirrors EfHatchProject.RunnerTags' own default below, for the same
            // reason: EnsureCreated must leave the same empty-array default a
            // migrated row carries.
            e.Property(c => c.Tags).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(c => c.RefusedModels).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(c => c.StatusMode).HasDefaultValue("all");
            e.Property(c => c.StatusIds).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(c => c.Preferred).HasDefaultValue(false);
            // The same scale EfHatchRunner.MaxSpend has.
            e.Property(c => c.MaxSpend).HasPrecision(18, 2);
        });

        modelBuilder.Entity<EfHatchRunnerSession>().Property(s => s.MaxSpend).HasPrecision(18, 2);
        modelBuilder.Entity<EfHatchRunnerSession>().Property(s => s.Spent).HasPrecision(18, 8);
        modelBuilder.Entity<EfHatchRunnerSession>().Property(s => s.Usage).HasColumnType("jsonb");

        // jsonb for the reason EfHatchWorkLogEntry.ModelUsage below is.
        modelBuilder.Entity<EfHatchRunner>().Property(r => r.Usage).HasColumnType("jsonb");

        // Cascade with the issue, as the work log does: a stretch against a todo nobody kept is a row about nothing.
        modelBuilder.Entity<EfHatchTodoTime>()
            .HasOne(t => t.Issue)
            .WithMany()
            .HasForeignKey(t => t.IssueId)
            .OnDelete(DeleteBehavior.Cascade);

        // Cascade with the issue, the way comments and events do and for the
        // same reason: a meter reading for a ticket nobody kept is a row about
        // nothing. What the account spent in total is a separate record and
        // does not depend on this one surviving.
        modelBuilder.Entity<EfHatchWorkLogEntry>(e =>
        {
            e.HasOne(w => w.Issue)
                .WithMany(i => i.WorkLog)
                .HasForeignKey(w => w.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            // Eight places, because a short session costs a fraction of a cent
            // and the default scale would round a night of them to nothing.
            e.Property(w => w.CostUsd).HasPrecision(18, 8);

            // jsonb for the reason the event payload is - see
            // EfHatchWorkLogEntry.ModelUsage.
            e.Property(w => w.ModelUsage).HasColumnType("jsonb");
            e.Property(w => w.Reads).HasColumnType("jsonb");

            // Read by the dispatcher for the rows that name a question; no foreign key,
            // so a deleted comment never breaks the log.
            e.HasIndex(w => w.QuestionId);

            // Read by AmbitionChanges for the rows that name a change; no
            // foreign key, for the same reason.
            e.HasIndex(w => w.ChangeEventId);

            // FamilyGate.SettledPassesAsync's read: an ambition's worked
            // passes, which ran from the implementation column to itself and
            // named no question or change. The index holds only those rows -
            // a few, whatever the log's size - and carries the columns the
            // read judges, so it is answered without the table. The playbook
            // ids are parameters in the read, so they are included rather than
            // filtered on; the rest are the literals EF inlines.
            e.HasIndex(w => w.IssueId)
                .IncludeProperties(w => new { w.EndedAt, w.PlaybookFromStatusId, w.PlaybookToStatusId })
                .HasFilter($"\"IssueType\" = 'ambition' AND \"Outcome\" = '{ClaimOutcomes.Worked}' AND \"QuestionId\" IS NULL AND \"ChangeEventId\" IS NULL")
                .HasDatabaseName("IX_WorkLogEntries_SettledPasses");

            // BoardHealthController.LanesAsync's read of failed sessions from a
            // time on (HA-2782). EF writes the filter as "IsError" AND ..., so
            // the index is filtered the same way and Postgres can prove it.
            // Failed sessions are few, so it stays small whatever the log's size.
            e.HasIndex(w => w.CreatedAt)
                .HasFilter("\"IsError\"")
                .HasDatabaseName("IX_WorkLogEntries_FailedSessions");
        });

        // Matches AddProjectLanding's own defaultValue, for the same reason as
        // IsCheck above: EnsureCreated must leave the same column default a
        // sequential migration run would. RunnerTags' default is mirrored for
        // the same reason: an empty array, not null, is what a fresh
        // EnsureCreated row and a migrated one must agree on.
        modelBuilder.Entity<EfHatchProject>(e =>
        {
            e.Property(p => p.Landing).HasDefaultValue(global::Hatch.Contracts.Landings.PullRequest);
            e.Property(p => p.ChecksRequired).HasDefaultValue(true);
            e.Property(p => p.UpdateBeforeMerge).HasDefaultValue(true);
            e.Property(p => p.OnePullRequest).HasDefaultValue(false);
            e.Property(p => p.OnePullRequestPolicy).HasDefaultValue(global::Hatch.Contracts.OnePullRequestPolicies.Optional);
            e.Property(p => p.Priority).HasDefaultValue(global::Hatch.Contracts.ProjectPriorities.Normal);
            e.Property(p => p.Kind).HasDefaultValue(global::Hatch.Contracts.ProjectKinds.Board);

            // At most one project binds the tracker's own repository. The
            // controller clears the old holder first; this is what makes a race
            // between two writers fail instead of leaving two.
            e.Property(p => p.BindsTracker).HasDefaultValue(false);
            e.HasIndex(p => p.BindsTracker).IsUnique().HasFilter("\"BindsTracker\" = true");
            e.Property(p => p.RunnerTags).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(p => p.TrainStalledDrivers).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(p => p.FeedBatchSize).HasDefaultValue(ProjectFeed.DefaultBatchSize);
            e.Property(p => p.FeedDailyLimit).HasDefaultValue(ProjectFeed.DefaultDailyLimit);
            e.Property(p => p.ShapingDailyLimit).HasDefaultValue(ProjectShaping.DefaultDailyLimit);
            e.Property(p => p.AreasClimbingAtOnce).HasDefaultValue(ProjectClimbs.DefaultAtOnce);
            e.Property(p => p.FeedBrief).HasDefaultValue("");
            e.Property(p => p.FeedColumnIds).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(p => p.TrainRestartHeard).HasDefaultValue("[]");
            e.Property(p => p.StoriesOnEpics).HasDefaultValue(false);
            e.Property(p => p.CheckApprovesMerge).HasDefaultValue(false);
            e.Property(p => p.NoCodeCloses).HasDefaultValue(false);
            e.Property(p => p.RunnersWorkContributions).HasDefaultValue(false);
            e.Property(p => p.FilesContributions).HasDefaultValue(false);
            e.Property(p => p.AllowsUnsignedCommits).HasDefaultValue(true);
            e.Property(p => p.FilesSecondTryTickets).HasDefaultValue(true);
            e.Property(p => p.KeysPickModels).HasDefaultValue(true);
            e.Property(p => p.ScreensPitches).HasDefaultValue(true);

            e.Property(p => p.AutoHealBugEnabled).HasDefaultValue(false);
            e.Property(p => p.AutoHealBugPriority).HasDefaultValue(global::Hatch.Contracts.PriorityLevels.Emergency);
            e.Property(p => p.AutoHealBugPreApproval).HasDefaultValue(global::Hatch.Contracts.PreApprovalLevels.Express);
            e.Property(p => p.AutoHealBugModel).HasDefaultValue(global::Hatch.Contracts.TrunkBugDefaults.Model);
            e.Property(p => p.AutoHealBugEffort).HasDefaultValue(global::Hatch.Contracts.TrunkBugDefaults.Effort);

            // Restrict for the same reason EfHatchPlaybook.FromStatus/ToStatus
            // are: a column is deleted through an endpoint that refuses while
            // anything still points at it, and cascade here would let
            // deleting a column quietly take this setting with it instead.
            // No navigation property either direction - the same one-sided
            // shape EfHatchProjectLogo's FK below uses.
            e.HasOne<EfHatchStatus>().WithMany().HasForeignKey(p => p.AutoHealBugStatusId).OnDelete(DeleteBehavior.Restrict);

            e.HasOne(p => p.ReflectNowIssue)
                .WithMany()
                .HasForeignKey(p => p.ReflectNowIssueId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Cascade with the project: a project can only be deleted empty of
        // issues, and its bindings are not a reason to keep it around, so they
        // go with it rather than blocking the delete the way issues do.
        modelBuilder.Entity<EfHatchProjectRepository>(e =>
        {
            e.HasOne(r => r.Project)
                .WithMany(p => p.Repositories)
                .HasForeignKey(r => r.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade off the project for the same reason: a logo means nothing
        // without the project it is on. No inverse navigation - nothing walks
        // from a project to its logo through EF, the read path is a plain
        // query (the same unread-from-one-side style EfHatchIssueDependency's
        // two edges already use).
        modelBuilder.Entity<EfHatchProjectLogo>()
            .HasOne(l => l.Project)
            .WithOne()
            .HasForeignKey<EfHatchProjectLogo>(l => l.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // A ladder goes with its project, as the logo does. Stages and Levels
        // are jsonb for the same reason ProjectEvents.Payload is.
        modelBuilder.Entity<EfHatchProjectLadder>(e =>
        {
            e.Property(x => x.Stages).HasColumnType("jsonb");
            e.Property(x => x.Levels).HasColumnType("jsonb");
            e.HasOne(l => l.Project)
                .WithOne()
                .HasForeignKey<EfHatchProjectLadder>(l => l.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A ladder proposal goes with its project. SetNull on the ticket: a proposal is a record of what was
        // asked for, and it outlives the issue that prompted it.
        modelBuilder.Entity<EfHatchLadderProposal>(e =>
        {
            e.Property(x => x.Proposed).HasColumnType("jsonb");
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.HasOne(p => p.Project)
                .WithMany()
                .HasForeignKey(p => p.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Issue)
                .WithMany()
                .HasForeignKey(p => p.IssueId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A report note goes with its project, as the logo does.
        modelBuilder.Entity<EfHatchProjectReportNote>()
            .HasOne(n => n.Project)
            .WithOne()
            .HasForeignKey<EfHatchProjectReportNote>(n => n.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // Known failures go with their project. Many per project, so no
        // one-to-one; the index serves "this project's active ones".
        modelBuilder.Entity<EfHatchProjectKnownFailure>(e =>
        {
            e.HasOne(f => f.Project)
                .WithMany()
                .HasForeignKey(f => f.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(f => new { f.ProjectId, f.RetiredAt });
        });

        // Second tries go with their project. A deleted ticket leaves its runs behind, unlinked.
        modelBuilder.Entity<EfHatchSecondTry>(e =>
        {
            e.HasOne(s => s.Project)
                .WithMany()
                .HasForeignKey(s => s.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Issue)
                .WithMany()
                .HasForeignKey(s => s.IssueId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A pitch is put to one project and goes with it. A verdict goes with
        // its pitch. The issue a yes filed may be deleted without the pitch.
        modelBuilder.Entity<EfHatchPitch>(e =>
        {
            e.HasOne(p => p.Project)
                .WithMany()
                .HasForeignKey(p => p.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Issue)
                .WithMany()
                .HasForeignKey(p => p.IssueId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(p => p.FiledDuringIssue)
                .WithMany()
                .HasForeignKey(p => p.FiledDuringIssueId)
                .OnDelete(DeleteBehavior.SetNull);
            // The table holds rows, so the index is built without blocking writes.
            e.HasIndex(p => p.FiledDuringIssueId).IsCreatedConcurrently();
            // A pitch put once has been asked once, including every one that
            // was there before the column was.
            e.Property(p => p.Asked).HasDefaultValue(1);
            // One pitch per idea per source, which is what lets a repeat
            // sent in bulk raise a count rather than make a second pitch.
            e.HasIndex(p => new { p.ProjectId, p.Source, p.MatchHash })
                .IsUnique()
                .HasFilter($"\"SourceKind\" = '{PitchSourceKinds.Outside}'")
                .IsCreatedConcurrently();
        });
        modelBuilder.Entity<EfHatchPitchVerdict>(e =>
        {
            e.HasOne(v => v.Pitch)
                .WithMany()
                .HasForeignKey(v => v.PitchId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(v => v.SameAsIssue)
                .WithMany()
                .HasForeignKey(v => v.SameAsIssueId)
                .OnDelete(DeleteBehavior.SetNull);
            // The table holds rows, so the index is built without blocking writes.
            e.HasIndex(v => v.SameAsIssueId).IsCreatedConcurrently();
        });
        // A link goes with either pitch it joins. The seed's own state is not
        // read or written through it.
        modelBuilder.Entity<EfHatchPitchSeed>(e =>
        {
            e.HasKey(l => new { l.PitchId, l.SeedId });
            e.HasOne(l => l.Pitch)
                .WithMany()
                .HasForeignKey(l => l.PitchId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Seed)
                .WithMany()
                .HasForeignKey(l => l.SeedId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => l.SeedId);
        });

        // A row goes with the screening or the pitch it joins. It never changes the pitch.
        modelBuilder.Entity<EfHatchScreeningPitch>(e =>
        {
            e.HasKey(l => new { l.IssueId, l.PitchId });
            e.HasOne(l => l.Issue)
                .WithMany()
                .HasForeignKey(l => l.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Pitch)
                .WithMany()
                .HasForeignKey(l => l.PitchId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => l.PitchId);
        });

        // A row goes with its area or its ticket, and with its project.
        modelBuilder.Entity<EfHatchAreaShaping>(e =>
        {
            e.HasOne(s => s.Project)
                .WithMany()
                .HasForeignKey(s => s.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Area)
                .WithMany()
                .HasForeignKey(s => s.AreaId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Issue)
                .WithMany()
                .HasForeignKey(s => s.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.AreaId);
            e.HasIndex(s => s.IssueId);
        });

        // A runner set aside goes with its project. One row per project and
        // runner, so a repeated press is a no-op the controller can see.
        modelBuilder.Entity<EfHatchProjectRunnerAside>(e =>
        {
            e.HasOne(r => r.Project)
                .WithMany()
                .HasForeignKey(r => r.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => new { r.ProjectId, r.Runner }).IsUnique();
        });

        // Cascade off the project, same reasoning as its repository bindings:
        // a project's memberships are not a reason to keep it around. No
        // inverse navigation - the read path is a plain query against
        // db.ProjectMembers, the same shape EfHatchProjectLogo above uses.
        modelBuilder.Entity<EfHatchProjectMember>()
            .HasOne(m => m.Project)
            .WithMany()
            .HasForeignKey(m => m.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // The key a member let into a list goes with the list. No inverse navigation, as ProjectMembers has none.
        modelBuilder.Entity<EfHatchListAgent>()
            .HasOne(a => a.Project)
            .WithMany()
            .HasForeignKey(a => a.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // A member's today line goes with the list, and with the todo it sits under: the line steps up before a todo
        // leaves the rank (TodayLines), so the cascade off the todo only ever catches a todo deleted outright.
        modelBuilder.Entity<EfHatchListTodayLine>()
            .HasOne(l => l.Project)
            .WithMany()
            .HasForeignKey(l => l.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<EfHatchListTodayLine>()
            .HasOne(l => l.AfterTodo)
            .WithMany()
            .HasForeignKey(l => l.AfterTodoId)
            .OnDelete(DeleteBehavior.Cascade);

        // A deleted project leaves every chosen list it was on, the same
        // cascade ProjectMembers takes. No inverse navigation, for the same reason.
        modelBuilder.Entity<EfHatchPersonScopeProject>()
            .HasOne(m => m.Project)
            .WithMany()
            .HasForeignKey(m => m.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // A workspace's bound projects: cascades off the workspace and off the
        // project, the same reasoning as PersonScopeProjects. The pair is also
        // an alternate key, which ChatRoomProjects' composite foreign key below
        // points at.
        modelBuilder.Entity<EfHatchChatWorkspaceProject>(e =>
        {
            e.HasAlternateKey(p => new { p.WorkspaceId, p.ProjectId });

            e.HasOne(p => p.Workspace)
                .WithMany()
                .HasForeignKey(p => p.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(p => p.Project)
                .WithMany()
                .HasForeignKey(p => p.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A deleted column sends the workspace back to the column marked for filing.
        modelBuilder.Entity<EfHatchChatWorkspace>(e =>
        {
            e.HasOne<EfHatchStatus>()
                .WithMany()
                .HasForeignKey(w => w.FilingStatusId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(w => w.FilingStatusId).IsCreatedConcurrently();
        });

        // Cascade both ways: a follow-up reply has nothing to land on once the
        // workspace or the ticket is gone.
        modelBuilder.Entity<EfHatchChatFiledThread>(e =>
        {
            e.HasOne(t => t.Workspace)
                .WithMany()
                .HasForeignKey(t => t.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(t => t.Issue)
                .WithMany()
                .HasForeignKey(t => t.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade both ways, as above. The ticket is null while the reply asks which project.
        modelBuilder.Entity<EfHatchChatFilingReply>(e =>
        {
            e.HasOne(r => r.Workspace)
                .WithMany()
                .HasForeignKey(r => r.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.Issue)
                .WithMany()
                .HasForeignKey(r => r.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A thread's row goes with its workspace or its conversation, and its answers with it.
        modelBuilder.Entity<EfHatchChatConversation>(e =>
        {
            e.HasOne(t => t.Workspace)
                .WithMany()
                .HasForeignKey(t => t.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(t => t.Conversation)
                .WithMany()
                .HasForeignKey(t => t.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchChatWaitingRun>(e =>
        {
            e.HasOne(r => r.Workspace)
                .WithMany()
                .HasForeignKey(r => r.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.Link)
                .WithMany()
                .HasForeignKey(r => r.LinkId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchChatWaitingRunItem>(e =>
        {
            e.HasOne(i => i.Run)
                .WithMany(r => r.Items)
                .HasForeignKey(i => i.RunId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchChatConversationAnswer>(e =>
        {
            e.HasOne(a => a.ChatConversation)
                .WithMany()
                .HasForeignKey(a => a.ChatConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Said, or the filtered index below would stand in for it and cover only chat-sent turns.
            e.HasIndex(a => a.ChatConversationId);

            // One chat message is one turn, so an event the service repeats is taken once.
            e.HasIndex(a => new { a.ChatConversationId, a.SourceMessageId })
                .IsUnique()
                .HasFilter("\"SourceMessageId\" IS NOT NULL");
        });

        modelBuilder.Entity<EfHatchChatTakeoverMessage>(e =>
        {
            e.HasOne(m => m.ChatConversation)
                .WithMany()
                .HasForeignKey(m => m.ChatConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            // One message per offer, and one per takeover; a null is a row not yet tied to either.
            e.HasIndex(m => new { m.ChatConversationId, m.OfferEventId })
                .IsUnique()
                .HasFilter("\"OfferEventId\" IS NOT NULL");
            e.HasIndex(m => m.TakeoverId)
                .IsUnique()
                .HasFilter("\"TakeoverId\" IS NOT NULL");
        });

        modelBuilder.Entity<EfHatchChatLeftChannel>()
            .HasOne(l => l.Workspace)
            .WithMany()
            .HasForeignKey(l => l.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EfHatchChatRoom>()
            .HasOne(r => r.Workspace)
            .WithMany()
            .HasForeignKey(r => r.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);

        // A room's chosen projects: RoomId cascades off the room, and the pair
        // (WorkspaceId, ProjectId) is a composite foreign key into
        // ChatWorkspaceProjects' own pair, cascading - unbinding a project from
        // the workspace takes it out of every room that had chosen it, so a
        // race cannot leave a chosen project that is not bound.
        modelBuilder.Entity<EfHatchChatRoomProject>(e =>
        {
            e.HasOne(p => p.Room)
                .WithMany()
                .HasForeignKey(p => p.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne<EfHatchChatWorkspaceProject>()
                .WithMany()
                .HasForeignKey(p => new { p.WorkspaceId, p.ProjectId })
                .HasPrincipalKey(w => new { w.WorkspaceId, w.ProjectId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A room's report schedule goes with its room, as a report note goes with
        // its project. The key is also the foreign key, so a room holds one.
        modelBuilder.Entity<EfHatchChatRoomReportSchedule>(e =>
        {
            e.HasOne(r => r.Room)
                .WithOne()
                .HasForeignKey<EfHatchChatRoomReportSchedule>(r => r.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint(
                "CK_ChatRoomReportSchedules_Every", "\"Every\" IN (1, 2, 4)"));
        });

        // A room's flow schedule goes with its room, as its report schedule does.
        modelBuilder.Entity<EfHatchChatRoomFlowSchedule>(e =>
        {
            e.HasOne(r => r.Room)
                .WithOne()
                .HasForeignKey<EfHatchChatRoomFlowSchedule>(r => r.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint(
                "CK_ChatRoomFlowSchedules_EveryHours", "\"EveryHours\" IN (1, 2, 3, 4, 6, 8, 12, 24)"));
        });

        // A scheduled post goes with its room, as its schedule does.
        modelBuilder.Entity<EfHatchChatRoomReportPost>(e =>
        {
            e.HasOne(p => p.Room)
                .WithMany()
                .HasForeignKey(p => p.RoomId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A room's readiness schedule goes with its room, as its report schedule does.
        modelBuilder.Entity<EfHatchChatRoomReadinessSchedule>(e =>
        {
            e.HasOne(r => r.Room)
                .WithOne()
                .HasForeignKey<EfHatchChatRoomReadinessSchedule>(r => r.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.ToTable(t => t.HasCheckConstraint(
                "CK_ChatRoomReadinessSchedules_Every", "\"Every\" IN (1, 2, 4)"));
        });

        // A left-out area goes with its room, and with the area: removing an area takes it off every list.
        modelBuilder.Entity<EfHatchChatRoomReadinessArea>(e =>
        {
            e.HasKey(a => new { a.RoomId, a.AreaId });

            e.HasOne(a => a.Room)
                .WithMany()
                .HasForeignKey(a => a.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(a => a.Area)
                .WithMany()
                .HasForeignKey(a => a.AreaId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A scheduled readiness message goes with its room, and with its project.
        modelBuilder.Entity<EfHatchChatRoomReadinessPost>(e =>
        {
            e.HasOne(p => p.Room)
                .WithMany()
                .HasForeignKey(p => p.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(p => p.Project)
                .WithMany()
                .HasForeignKey(p => p.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A queued message: RoomId cascades off the room, and the pair
        // (WorkspaceId, ProjectId) is a composite foreign key into
        // ChatWorkspaceProjects' own pair, cascading - unbinding a project takes
        // what is waiting about it in that workspace. ProjectId is nullable, and
        // Postgres skips a composite key with a null part, so a project-less
        // message survives unbinding. The partial index serves the sender's
        // "what is waiting" read.
        modelBuilder.Entity<EfHatchChatMessage>(e =>
        {
            e.HasOne(m => m.Room)
                .WithMany()
                .HasForeignKey(m => m.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            // A direct message goes with the link it is for. Exactly one of
            // the two destinations is set.
            e.HasOne(m => m.Link)
                .WithMany()
                .HasForeignKey(m => m.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            // A reply outlives its parent's row: where that is deleted, it is only no longer a reply.
            e.HasOne<EfHatchChatMessage>()
                .WithMany()
                .HasForeignKey(m => m.ParentId)
                .OnDelete(DeleteBehavior.SetNull);

            // Built without blocking the table's writes: it holds rows (docs/migrations.md).
            e.HasIndex(m => m.ParentId).IsCreatedConcurrently();

            e.ToTable(t => t.HasCheckConstraint(
                "CK_ChatMessages_OneDestination", "(\"RoomId\" IS NULL) <> (\"LinkId\" IS NULL)"));

            e.HasOne<EfHatchChatWorkspaceProject>()
                .WithMany()
                .HasForeignKey(m => new { m.WorkspaceId, m.ProjectId })
                .HasPrincipalKey(w => new { w.WorkspaceId, w.ProjectId })
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(m => m.PendingSince)
                .HasDatabaseName("IX_ChatMessages_PendingSince")
                .HasFilter("\"DroppedAt\" IS NULL AND \"SentRevision\" < \"Revision\"");
        });

        // A message's file goes with it. The key is also the foreign key, so a
        // message holds one.
        modelBuilder.Entity<EfHatchChatMessageFile>()
            .HasOne(f => f.Message)
            .WithOne()
            .HasForeignKey<EfHatchChatMessageFile>(f => f.MessageId)
            .OnDelete(DeleteBehavior.Cascade);

        // One open problem per kind, even across instances: the index covers only
        // the rows that have not ended, so the same kind may begin again once the
        // last one has ended.
        modelBuilder.Entity<EfHatchChatProblem>(e =>
        {
            e.HasIndex(p => p.Kind)
                .IsUnique()
                .HasDatabaseName("IX_ChatProblems_Kind_Open")
                .HasFilter("\"EndedAt\" IS NULL");
        });

        // The serving read and the prune both look at the last beat.
        modelBuilder.Entity<EfHatchServingBuild>().HasIndex(b => b.LastBeatAt);

        // A link is a workspace's, and goes with it. A member may be confirmed for
        // one person only: the index covers the confirmed rows, so two people may
        // each wait on one member and the first to confirm holds it.
        modelBuilder.Entity<EfHatchChatLink>(e =>
        {
            e.HasOne(l => l.Workspace)
                .WithMany()
                .HasForeignKey(l => l.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(l => new { l.WorkspaceId, l.MemberId })
                .IsUnique()
                .HasDatabaseName("IX_ChatLinks_WorkspaceId_MemberId_Confirmed")
                .HasFilter("\"ConfirmedAt\" IS NOT NULL");

            e.Property(l => l.RunnerFailures).HasDefaultValue(true);
            e.Property(l => l.StuckTickets).HasDefaultValue(true);
        });

        // A verdict is about an issue and means nothing without it, the same
        // as its events: deleting the issue takes them.
        modelBuilder.Entity<EfHatchMergeCheck>(e =>
        {
            e.HasOne(m => m.Issue)
                .WithMany(i => i.MergeChecks)
                .HasForeignKey(m => m.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // The same for the build's verdict. jsonb for the failing checks, for
        // the reason EfHatchComment.Options is.
        modelBuilder.Entity<EfHatchBuildCheck>(e =>
        {
            e.HasOne(b => b.Issue)
                .WithMany(i => i.BuildChecks)
                .HasForeignKey(b => b.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(b => b.Failing).HasColumnType("jsonb");
        });

        modelBuilder.Entity<EfHatchLanding>(e =>
        {
            e.HasOne(l => l.Issue)
                .WithMany(i => i.Landings)
                .HasForeignKey(l => l.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchContribution>(e =>
        {
            e.HasOne(c => c.Issue)
                .WithOne(i => i.Contribution)
                .HasForeignKey<EfHatchContribution>(c => c.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade with the issue, the same as MergeChecks/BuildChecks above.
        // Restrict on Playbook/Status, the same as EfHatchPlaybook's own
        // FromStatus/ToStatus: a referenced playbook or status refuses
        // deletion rather than take a kept verdict with it.
        modelBuilder.Entity<EfHatchVerdict>(e =>
        {
            e.HasOne(v => v.Issue)
                .WithMany(i => i.Verdicts)
                .HasForeignKey(v => v.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(v => v.Playbook)
                .WithMany()
                .HasForeignKey(v => v.PlaybookId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(v => v.Status)
                .WithMany()
                .HasForeignKey(v => v.StatusId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // A trunk build is nobody's issue, so it does not cascade with one -
        // SetNull instead, the way an outdent orphans a story rather than
        // deleting it: the bug that was filed for this outage outlives the row
        // that attached it.
        modelBuilder.Entity<EfHatchTrunkBuild>(e =>
        {
            e.HasOne(t => t.FixIssue)
                .WithMany()
                .HasForeignKey(t => t.FixIssueId)
                .OnDelete(DeleteBehavior.SetNull);

            e.Property(t => t.Failing).HasColumnType("jsonb");
            e.Property(t => t.OutageChecks).HasColumnType("jsonb");
            e.Property(t => t.EndedChecks).HasColumnType("jsonb");
        });

        // The record goes with the task, but outlives the issue that filed it:
        // SetNull, so a deleted source leaves the task out of the changelog file.
        modelBuilder.Entity<EfHatchChangelogTask>(e =>
        {
            e.HasOne(t => t.Issue)
                .WithMany()
                .HasForeignKey(t => t.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(t => t.SourceIssue)
                .WithMany()
                .HasForeignKey(t => t.SourceIssueId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A dream outlives the project it leaned toward - SetNull, the same
        // shape as EfHatchTrunkBuild.FixIssueId above.
        modelBuilder.Entity<EfHatchDream>(e =>
        {
            e.HasOne(d => d.Project)
                .WithMany()
                .HasForeignKey(d => d.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A sighting is deleted outright once its condition is gone (FindingCheck.RunAsync),
        // never orphaned by a deleted project - SetNull, the same shape as
        // EfHatchDream.ProjectId above.
        modelBuilder.Entity<EfHatchGooseSighting>(e =>
        {
            e.HasOne(s => s.Project)
                .WithMany()
                .HasForeignKey(s => s.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A finding outlives the project its condition was about, the same
        // shape as EfHatchDream.ProjectId above, and outlives the bug filed
        // from it too - SetNull, the same shape as EfHatchTrunkBuild.FixIssueId.
        // At most one finding is open (ClosedAt null) for a given Check and
        // Subject: a filtered unique index, the same shape as EfHatchProject's
        // own BindsTracker above.
        modelBuilder.Entity<EfHatchGooseFinding>(e =>
        {
            e.HasOne(f => f.Project)
                .WithMany()
                .HasForeignKey(f => f.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(f => f.BugIssue)
                .WithMany()
                .HasForeignKey(f => f.BugIssueId)
                .OnDelete(DeleteBehavior.SetNull);

            e.Property(f => f.Evidence).HasColumnType("jsonb");

            e.HasIndex(f => new { f.Check, f.Subject }).IsUnique().HasFilter("\"ClosedAt\" IS NULL");
        });

        // At most one open row for a key, checkout and kind - the database
        // holds it, so two racing beats cannot both open one.
        modelBuilder.Entity<EfHatchRunnerFailure>(e =>
            e.HasIndex(f => new { f.ApiKeyId, f.Where, f.Kind }).IsUnique().HasFilter("\"EndedAt\" IS NULL"));

        // A release links its ticket to the failure it named, once. Either end
        // going takes the link with it.
        modelBuilder.Entity<EfHatchRunnerFailureIssue>(e =>
        {
            e.HasIndex(l => new { l.FailureId, l.IssueId }).IsUnique();

            e.HasOne<EfHatchRunnerFailure>()
                .WithMany()
                .HasForeignKey(l => l.FailureId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(l => l.Issue)
                .WithMany()
                .HasForeignKey(l => l.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // An attachment that names a project is that project's - cascading,
        // not the SetNull a dream's own FK above is: there is no meaning to
        // an attachment surviving the deletion of the project it was
        // uploaded for, the same lean EfHatchProjectRepository's own FK takes.
        modelBuilder.Entity<EfHatchAttachment>(e =>
        {
            e.HasOne(a => a.Project)
                .WithMany()
                .HasForeignKey(a => a.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchCapability>(e =>
        {
            // The project owns the capability; the ambition only drives it. Deleting the
            // ambition leaves the row on its project, loose.
            e.HasOne(c => c.Project)
                .WithMany()
                .HasForeignKey(c => c.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(c => c.Issue)
                .WithMany()
                .HasForeignKey(c => c.IssueId)
                .OnDelete(DeleteBehavior.SetNull);

            // A capability has an area and a level together, or neither: an older build's insert
            // leaves both null. The area is Restrict, so one that holds a capability cannot go.
            e.HasOne(c => c.Area)
                .WithMany()
                .HasForeignKey(c => c.AreaId)
                .OnDelete(DeleteBehavior.Restrict);

            e.Property(c => c.PlacedByKey).HasDefaultValue(false);

            e.ToTable(t => t.HasCheckConstraint(
                "CK_Capabilities_AreaAndLevel",
                "(\"AreaId\" IS NULL) = (\"Level\" IS NULL) AND (\"Level\" IS NULL OR \"Level\" BETWEEN 1 AND 9)"));

            e.HasIndex(c => new { c.IssueId, c.Position });
            e.HasIndex(c => c.ProjectId).IsCreatedConcurrently();
            e.HasIndex(c => c.AreaId).IsCreatedConcurrently();
        });

        // An area goes with its project. Its parent is NoAction, not Restrict: Postgres checks
        // Restrict per row, so a project delete reaching a parent and its child could trip it.
        // A parent that still has areas under it is refused by AreaWrites, with a count.
        modelBuilder.Entity<EfHatchArea>(e =>
        {
            e.HasOne(a => a.Project)
                .WithMany()
                .HasForeignKey(a => a.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(a => a.Parent)
                .WithMany()
                .HasForeignKey(a => a.ParentId)
                .OnDelete(DeleteBehavior.NoAction);

            e.HasOne(a => a.Pitch)
                .WithMany()
                .HasForeignKey(a => a.PitchId)
                .OnDelete(DeleteBehavior.SetNull);
            // A pitch makes one area. The table holds rows, so the index is built without blocking writes.
            e.HasIndex(a => a.PitchId).IsUnique().IsCreatedConcurrently();
        });

        // An area's level history goes with the area. The capability it names is a plain id.
        modelBuilder.Entity<EfHatchAreaLevel>(e =>
        {
            e.HasOne(l => l.Area)
                .WithMany()
                .HasForeignKey(l => l.AreaId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(l => new { l.AreaId, l.At, l.Id });
        });

        // An area's numbers go with the area, and so with its project: ProjectId is a plain id.
        // One row per area, name and day; the other index is for counting a project's names.
        modelBuilder.Entity<EfHatchAreaNumber>(e =>
        {
            e.HasOne(n => n.Area)
                .WithMany()
                .HasForeignKey(n => n.AreaId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(n => n.Value).HasPrecision(19, 4);
            e.HasIndex(n => new { n.AreaId, n.Name, n.Day }).IsUnique();
            e.HasIndex(n => new { n.ProjectId, n.Name });
        });

        // An area's climbs go with the area. One is open at a time: the filtered unique index holds that.
        // ProjectId is a plain id, as on the level history.
        modelBuilder.Entity<EfHatchAreaClimb>(e =>
        {
            e.HasOne(c => c.Area)
                .WithMany()
                .HasForeignKey(c => c.AreaId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(c => c.AreaId).IsUnique().HasFilter("\"EndedAt\" IS NULL");
        });

        // The issues a climb filed go with the climb. The issue is a plain id: its own life is its own.
        modelBuilder.Entity<EfHatchAreaClimbIssue>(e =>
        {
            e.HasOne(i => i.Climb)
                .WithMany()
                .HasForeignKey(i => i.ClimbId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(i => new { i.ClimbId, i.Level }).IsUnique();
        });

        // History goes with its project, and with nothing narrower: the capability
        // and the area it names are plain ids, so a removed capability's trail stays.
        modelBuilder.Entity<EfHatchProjectEvent>(e =>
        {
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade both ways, as for a thread: a link means nothing without the
        // epic or the capability. Deleting either removes the row alone.
        modelBuilder.Entity<EfHatchCapabilityLink>(e =>
        {
            e.HasKey(l => new { l.CapabilityId, l.IssueId });

            e.HasOne(l => l.Capability)
                .WithMany()
                .HasForeignKey(l => l.CapabilityId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(l => l.Issue)
                .WithMany()
                .HasForeignKey(l => l.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EfHatchCapabilityVerdict>(e =>
        {
            e.HasOne(v => v.Capability)
                .WithMany()
                .HasForeignKey(v => v.CapabilityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Cascade both ways, as EfHatchCapabilityLink's FKs are: an outcome
        // means nothing without the ambition it changed or the epic it is
        // about. Unlike that link, this row keeps its own Id - two outcomes
        // can share an ambition and an epic across different changes - so the
        // pair is a unique index, not the primary key.
        modelBuilder.Entity<EfHatchChangeOutcome>(e =>
        {
            e.HasOne(o => o.Issue)
                .WithMany()
                .HasForeignKey(o => o.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(o => o.Epic)
                .WithMany()
                .HasForeignKey(o => o.EpicId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(o => new { o.IssueId, o.ChangeEventId, o.EpicId }).IsUnique();
        });

        modelBuilder.Entity<EfHatchPlaybookFile>(e =>
        {
            e.Property(f => f.Rows).HasColumnType("jsonb");
        });

        modelBuilder.Entity<EfHatchDependencyFile>(e =>
        {
            e.Property(f => f.Entries).HasColumnType("jsonb");
        });

        // ---- Scope: no row that belongs to a project leaves this context for a
        // caller whose scope does not hold that project, and no row that belongs
        // to a list leaves it for a request that has not been let through to
        // that list. One place, so the model audit can fail on an entity that
        // reaches a project and says nothing.
        //
        // The rule on a project, by its kind and id, is the same everywhere:
        //
        //     (kind == Board && (Unbounded || Visible.Contains(id)))
        //     || (kind == List && Lists.Contains(id))
        //
        // It is spelled out in each filter because EF cannot translate a call to
        // a helper. A board reads as the caller's scope says, so a caller with
        // everything - and a job, a test, the design-time factory - reads every
        // board. A list ignores scope: only RequestScope.AllowedLists shows it,
        // to an unbounded caller too. A hidden project reads as one that does
        // not exist.
        //
        // A key reads one more thing, and only on a route marked TakesHeldTodos: the
        // todos it holds (RequestScope.HeldTodos). Where a filter names a todo it adds
        // || HeldTodos.Contains(issue id) to the list branch - Issue, Comment,
        // IssueEvent and Dependency; Project adds HeldLists, so the todo's project
        // survives an Include, and Attachment adds HeldFiles for the files a held todo
        // links. No other table, and no other list read: a held set is empty for a
        // person and on every route without the marker, so the board's reads and the
        // dispatcher never see it.
        //
        // The kind is compared with ==, never != List: a navigation to a project
        // that is filtered out reads null, and null passes !=.
        //
        // Through-issue predicates are written on the issue's own ProjectId
        // rather than leaning on the Issue filter being applied to the
        // navigation: the rule should read the same whichever way EF composes
        // it.
        //
        // Deliberately unfiltered: Statuses, WipLimits, PersonHomes, PersonReadinessViews, PersonReadinessOpens, PersonAways, AwayReturnDecisions, PersonClocks, PersonRoundings, PersonVisits, WorkSessions, WorkSessionEntries
        // (a line is the person's own and must survive its todo leaving their sight, so a filter would hide it; the title is read through the filtered Issues),
        // the runner tables (RunnerFailures among them), ChatWorkspaces and
        // ChatLeftChannels and ChatRooms and ChatRoomReportSchedules and ChatRoomFlowSchedules and ChatRoomReportPosts and
        // ChatRoomReadinessSchedules and ChatRoomReadinessPosts (ids and instants; a slot is a fact about the room) and
        // ChatSubjects and ChatHeldMessages and ChatMessageFiles and ChatProblems and ChatLinks and
        // ChatLinkSends and ChatConversations and ChatConversationAnswers and ChatWaitingRuns and ChatWaitingRunItems and ChatTakeoverMessages and ServingBuilds and
        // ContractSteps (none names a project), PersonScopes and
        // PersonScopeProjects (the resolver reads them), and the core schema.
        const string Board = global::Hatch.Contracts.ProjectKinds.Board;
        const string List = global::Hatch.Contracts.ProjectKinds.List;

        modelBuilder.Entity<EfHatchProject>().HasQueryFilter(e =>
            (e.Kind == Board && (Unbounded || Visible.Contains(e.Id)))
            || (e.Kind == List && (Lists.Contains(e.Id) || HeldLists.Contains(e.Id))));
        modelBuilder.Entity<EfHatchIssue>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && (Lists.Contains(e.ProjectId) || HeldTodos.Contains(e.Id))));
        modelBuilder.Entity<EfHatchProjectRepository>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectMember>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchListAgent>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchListTodayLine>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectLogo>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectLadder>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchLadderProposal>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectReportNote>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectKnownFailure>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchSecondTry>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectEvent>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchArea>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchWaitWeek>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        // No navigation to its project (the area's is the same one), so the rule is asked of the project's own row.
        modelBuilder.Entity<EfHatchAreaLevel>().HasQueryFilter(e =>
            Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));
        modelBuilder.Entity<EfHatchAreaNumber>().HasQueryFilter(e =>
            Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));
        modelBuilder.Entity<EfHatchAreaClimb>().HasQueryFilter(e =>
            Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));
        modelBuilder.Entity<EfHatchAreaClimbIssue>().HasQueryFilter(e =>
            Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));
        modelBuilder.Entity<EfHatchPitch>().HasQueryFilter(e =>
            e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchPitchVerdict>().HasQueryFilter(e =>
            e.Pitch!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Pitch!.ProjectId)));
        modelBuilder.Entity<EfHatchPitchSeed>().HasQueryFilter(e =>
            e.Pitch!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Pitch!.ProjectId)));
        modelBuilder.Entity<EfHatchScreeningPitch>().HasQueryFilter(e =>
            e.Pitch!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Pitch!.ProjectId)));
        modelBuilder.Entity<EfHatchAreaShaping>().HasQueryFilter(e =>
            e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)));
        modelBuilder.Entity<EfHatchProjectRunnerAside>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));
        // A left-out area is read through its area, so a caller reads, and replaces, only the areas of projects they may see.
        modelBuilder.Entity<EfHatchChatRoomReadinessArea>().HasQueryFilter(e =>
            (e.Area!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Area!.ProjectId)))
            || (e.Area!.Project!.Kind == List && Lists.Contains(e.Area!.ProjectId)));
        modelBuilder.Entity<EfHatchChatWorkspaceProject>().HasQueryFilter(e =>
            (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId)));

        // Neither of these has a navigation to its project, so the rule is asked
        // of the project's own row. A message with no project is everyone's.
        modelBuilder.Entity<EfHatchChatRoomProject>().HasQueryFilter(e =>
            Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));
        modelBuilder.Entity<EfHatchChatMessage>().HasQueryFilter(e =>
            e.ProjectId == null
            || Projects.Any(p => p.Id == e.ProjectId
                && ((p.Kind == Board && (Unbounded || Visible.Contains(p.Id)))
                    || (p.Kind == List && Lists.Contains(p.Id)))));

        // A global playbook, a dream leaning toward no project, and an
        // unlinked attachment are visible to everyone.
        modelBuilder.Entity<EfHatchPlaybook>().HasQueryFilter(e =>
            e.ProjectId == null
            || (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId.Value)));
        modelBuilder.Entity<EfHatchDream>().HasQueryFilter(e =>
            e.ProjectId == null
            || (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
            || (e.Project!.Kind == List && Lists.Contains(e.ProjectId.Value)));
        modelBuilder.Entity<EfHatchAttachment>().HasQueryFilter(e =>
            e.ProjectId == null
            || (e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
            || (e.Project!.Kind == List && (Lists.Contains(e.ProjectId.Value) || HeldFiles.Contains(e.Id))));

        modelBuilder.Entity<EfHatchComment>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && (Lists.Contains(e.Issue!.ProjectId) || HeldTodos.Contains(e.IssueId))));
        modelBuilder.Entity<EfHatchIssueEvent>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && (Lists.Contains(e.Issue!.ProjectId) || HeldTodos.Contains(e.IssueId))));
        modelBuilder.Entity<EfHatchWorkLogEntry>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchTodoTime>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchMergeCheck>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchBuildCheck>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchLanding>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchVerdict>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchContribution>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchIssueRunnerOmission>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchIssueBreakdown>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchChatFiledThread>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchChatFilingReply>().HasQueryFilter(e =>
            e.Issue == null
            || (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchRunnerFailureIssue>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchIssueDependency>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && (Lists.Contains(e.Issue!.ProjectId) || HeldTodos.Contains(e.IssueId))));
        modelBuilder.Entity<EfHatchDreamThread>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        // A proposal about a project, a runner or a finding has no ticket, so no project to filter by. Every route that reads one already asks for the unbounded caller.
        modelBuilder.Entity<EfHatchPartProposal>().HasQueryFilter(e =>
            e.IssueId == null
            || (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchPartThread>().HasQueryFilter(e =>
            e.IssueId == null
            || (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        // A capability belongs to a project; an older build's row has none and reads as its ambition's.
        modelBuilder.Entity<EfHatchCapability>().HasQueryFilter(e =>
            (e.ProjectId != null
                && ((e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
                    || (e.Project!.Kind == List && Lists.Contains(e.ProjectId.Value))))
            || (e.ProjectId == null
                && ((e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
                    || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)))));
        modelBuilder.Entity<EfHatchCapabilityLink>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchCapabilityVerdict>().HasQueryFilter(e =>
            (e.Capability!.ProjectId != null
                && ((e.Capability!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Capability!.ProjectId.Value)))
                    || (e.Capability!.Project!.Kind == List && Lists.Contains(e.Capability!.ProjectId.Value))))
            || (e.Capability!.ProjectId == null
                && ((e.Capability!.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Capability!.Issue!.ProjectId)))
                    || (e.Capability!.Issue!.Project!.Kind == List && Lists.Contains(e.Capability!.Issue!.ProjectId)))));
        modelBuilder.Entity<EfHatchDreamRemand>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchChangelogTask>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));
        modelBuilder.Entity<EfHatchChangeOutcome>().HasQueryFilter(e =>
            (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue!.ProjectId)))
            || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue!.ProjectId)));

        // Unlike EfHatchPlaybook/EfHatchDream/EfHatchAttachment above, a
        // finding or a sighting with no project is nobody's - a check that
        // names no project (none exists yet) is read only by a caller whose
        // scope is everything, not by every caller the way a global playbook is.
        modelBuilder.Entity<EfHatchGooseSighting>().HasQueryFilter(e =>
            (e.ProjectId == null && Unbounded)
            || (e.ProjectId != null
                && ((e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
                    || (e.Project!.Kind == List && Lists.Contains(e.ProjectId.Value)))));
        modelBuilder.Entity<EfHatchGooseFinding>().HasQueryFilter(e =>
            (e.ProjectId == null && Unbounded)
            || (e.ProjectId != null
                && ((e.Project!.Kind == Board && (Unbounded || Visible.Contains(e.ProjectId.Value)))
                    || (e.Project!.Kind == List && Lists.Contains(e.ProjectId.Value)))));

        // A proposal belongs to its issue. With no issue, it belongs to the
        // playbooks its changes edit: an unbounded caller reads it, as does a
        // caller who sees one of those playbooks. A proposal with neither is
        // nobody's, and only an unbounded caller reads it. Either way, one change
        // editing the playbook of a list this request has not been let through
        // to hides the whole proposal.
        //
        // The changes are read with IgnoreQueryFilters, and that is the one
        // opt-out inside the model itself: a change's filter reads its proposal
        // and the proposal's filter reads its changes, and EF applies each
        // target's filter without a guard against the loop - it overflows the
        // stack. The playbook rule is written out here instead, so nothing
        // hidden is let through by the opt-out.
        //
        // The opt-out is query-wide: an Include of a proposal's changes loads
        // every one of them. That is why the list rule is on the proposal, issue
        // or none, and not left to the change's own filter.
        modelBuilder.Entity<EfHatchPlaybookProposal>().HasQueryFilter(e =>
            !PlaybookProposalChanges.IgnoreQueryFilters().Any(c => c.ProposalId == e.Id && c.Playbook != null
                && c.Playbook.ProjectId != null
                && c.Playbook.Project!.Kind == List && !Lists.Contains(c.Playbook.ProjectId.Value))
            && (e.IssueId != null
                ? (e.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Issue.ProjectId)))
                    || (e.Issue!.Project!.Kind == List && Lists.Contains(e.Issue.ProjectId))
                : Unbounded
                    || PlaybookProposalChanges.IgnoreQueryFilters().Any(c => c.ProposalId == e.Id && c.Playbook != null
                        && (c.Playbook.ProjectId == null
                            || (c.Playbook.Project!.Kind == Board && Visible.Contains(c.Playbook.ProjectId.Value))
                            || (c.Playbook.Project!.Kind == List && Lists.Contains(c.Playbook.ProjectId.Value))))));

        // PlaybookId, not Playbook, says whether a change names a playbook: a
        // hidden playbook's navigation reads null.
        modelBuilder.Entity<EfHatchPlaybookProposalChange>().HasQueryFilter(e =>
            e.Proposal!.IssueId != null
                ? ((e.Proposal.Issue!.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Proposal.Issue.ProjectId)))
                    || (e.Proposal.Issue!.Project!.Kind == List && Lists.Contains(e.Proposal.Issue.ProjectId)))
                  && (e.PlaybookId == null
                    || (e.Playbook != null
                        && (e.Playbook.ProjectId == null
                            || e.Playbook.Project!.Kind == Board
                            || (e.Playbook.Project!.Kind == List && Lists.Contains(e.Playbook.ProjectId.Value)))))
                : (e.PlaybookId == null && Unbounded)
                  || (e.Playbook != null
                    && (e.Playbook.ProjectId == null
                        || (e.Playbook.Project!.Kind == Board && (Unbounded || Visible.Contains(e.Playbook.ProjectId.Value)))
                        || (e.Playbook.Project!.Kind == List && Lists.Contains(e.Playbook.ProjectId.Value)))));

        // Keyed on a repository rather than a project: visible when any
        // visible project binds that canonical. Unbounded stays outside the
        // Any, unlike everywhere above: a verdict about a repository no project
        // binds is still read by the attention panel and the trunk landings. So
        // an unbounded caller also reads these four for a repository only a list
        // binds, which no route can make. Add no IgnoreQueryFilters here: a
        // scoped ExecuteDelete loses its whole WHERE to one.
        modelBuilder.Entity<EfHatchTrunkBuild>().HasQueryFilter(e =>
            Unbounded || ProjectRepositories.Any(r => r.Canonical == e.Canonical
                && ((r.Project!.Kind == Board && Visible.Contains(r.ProjectId))
                    || (r.Project!.Kind == List && Lists.Contains(r.ProjectId)))));
        modelBuilder.Entity<EfHatchPlaybookFile>().HasQueryFilter(e =>
            Unbounded || ProjectRepositories.Any(r => r.Canonical == e.Canonical
                && ((r.Project!.Kind == Board && Visible.Contains(r.ProjectId))
                    || (r.Project!.Kind == List && Lists.Contains(r.ProjectId)))));
        modelBuilder.Entity<EfHatchDependencyFile>().HasQueryFilter(e =>
            Unbounded || ProjectRepositories.Any(r => r.Canonical == e.Canonical
                && ((r.Project!.Kind == Board && Visible.Contains(r.ProjectId))
                    || (r.Project!.Kind == List && Lists.Contains(r.ProjectId)))));
        modelBuilder.Entity<EfHatchChangelogFile>().HasQueryFilter(e =>
            Unbounded || ProjectRepositories.Any(r => r.Canonical == e.Canonical
                && ((r.Project!.Kind == Board && Visible.Contains(r.ProjectId))
                    || (r.Project!.Kind == List && Lists.Contains(r.ProjectId)))));


        // Search documents, each a STORED generated tsvector column. These
        // carry a weight per source column, which HasGeneratedTsVectorColumn
        // has no overload to express, so the SQL is spelled out rather than
        // built from a lambda.
        //
        // Guarded by provider because a tsvector has no InMemory equivalent,
        // and this module's unit tests run on InMemory.
        //
        // The vectors sit on split entities, mapped to the same table as the
        // entity they belong to (EF table splitting, one-to-one on the key), so
        // a whole load of the main entity never selects them: only a search
        // reads one, through the main entity's Search navigation. The computed
        // SQL, index names and index method are those the column always had,
        // so the table does not change. The navigation is marked required: EF then
        // sends a plain primary-key LEFT JOIN of the table to itself for a read of a
        // vector, not a guarded subquery. EF has no join-free read of a split
        // column; Postgres 18 drops that join where the match must be true, and the
        // searches that cannot rely on it (a title clause under an "or", a rank
        // order) are written to read the table once. SearchIndexPlanTests holds the
        // plans (HA-3880).
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<EfHatchIssueSearch>(e =>
            {
                e.ToTable("Issues");
                e.HasKey(s => s.Id);
                e.HasOne<EfHatchIssue>().WithOne(i => i.Search).HasForeignKey<EfHatchIssueSearch>(s => s.Id);
                modelBuilder.Entity<EfHatchIssue>().Navigation(i => i.Search).IsRequired();

                e.Property(s => s.SearchVector)
                    .HasComputedColumnSql(
                        """setweight(to_tsvector('english', "Title"), 'A') || setweight(to_tsvector('english', "Description"), 'B') || setweight(to_tsvector('english', "PreviousTitles"), 'B') || setweight(to_tsvector('english', "Specification"), 'B')""",
                        stored: true);
                e.HasIndex(s => s.SearchVector)
                    .HasMethod("GIN");

                e.Property(s => s.TitleVector)
                    .HasComputedColumnSql("""to_tsvector('english', "Title")""", stored: true);
                e.HasIndex(s => s.TitleVector)
                    .HasMethod("GIN");
            });

            modelBuilder.Entity<EfHatchCommentSearch>(e =>
            {
                e.ToTable("Comments");
                e.HasKey(s => s.Id);
                e.HasOne<EfHatchComment>().WithOne(c => c.Search).HasForeignKey<EfHatchCommentSearch>(s => s.Id);
                modelBuilder.Entity<EfHatchComment>().Navigation(c => c.Search).IsRequired();

                e.Property(s => s.SearchVector)
                    .HasComputedColumnSql(
                        """setweight(to_tsvector('english', "Body"), 'C')""",
                        stored: true);
                e.HasIndex(s => s.SearchVector)
                    .HasMethod("GIN");
            });

            modelBuilder.Entity<EfHatchWorkLogSearch>(e =>
            {
                e.ToTable("WorkLogEntries");
                e.HasKey(s => s.Id);
                e.HasOne<EfHatchWorkLogEntry>().WithOne(w => w.Search).HasForeignKey<EfHatchWorkLogSearch>(s => s.Id);
                modelBuilder.Entity<EfHatchWorkLogEntry>().Navigation(w => w.Search).IsRequired();

                e.Property(s => s.SearchVector)
                    .HasComputedColumnSql(
                        """setweight(to_tsvector('english', coalesce("Title", '')), 'D') || setweight(to_tsvector('english', coalesce("Summary", '')), 'D')""",
                        stored: true);
                e.HasIndex(s => s.SearchVector)
                    .HasMethod("GIN");
            });

            modelBuilder.Entity<EfHatchDreamSearch>(e =>
            {
                e.ToTable("Dreams");
                e.HasKey(s => s.Id);
                e.HasOne<EfHatchDream>().WithOne(d => d.Search).HasForeignKey<EfHatchDreamSearch>(s => s.Id);
                modelBuilder.Entity<EfHatchDream>().Navigation(d => d.Search).IsRequired();

                e.Property(s => s.SearchVector)
                    .HasComputedColumnSql(
                        """setweight(to_tsvector('english', "Body"), 'A')""",
                        stored: true);
                e.HasIndex(s => s.SearchVector)
                    .HasMethod("GIN");
            });
        }
        else
        {
            modelBuilder.Ignore<EfHatchIssueSearch>();
            modelBuilder.Ignore<EfHatchCommentSearch>();
            modelBuilder.Ignore<EfHatchWorkLogSearch>();
            modelBuilder.Ignore<EfHatchDreamSearch>();
            modelBuilder.Entity<EfHatchIssue>().Ignore(i => i.Search);
            modelBuilder.Entity<EfHatchComment>().Ignore(c => c.Search);
            modelBuilder.Entity<EfHatchWorkLogEntry>().Ignore(w => w.Search);
            modelBuilder.Entity<EfHatchDream>().Ignore(d => d.Search);
        }

        base.OnModelCreating(modelBuilder);
    }
}
