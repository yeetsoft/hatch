using System.Data.Common;
using System.Runtime.CompilerServices;
using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A counter in this process that moves after every commit that wrote
/// something the review answer reads, and stands still for the writes it
/// does not. <see cref="ReviewShare"/> keeps an answer only while the counter
/// is where it was before the answer was built.
/// </summary>
/// <remarks>
/// <para>Two interceptors keep it. One collects, in <c>SavingChanges</c>, whether
/// the save holds a row of a type on <see cref="Inputs"/>, and bumps in
/// <c>SavedChanges</c>. The other bumps on a commit, for a save made inside
/// a transaction a caller began: the save returns before that commit, and a
/// reader that took the new number then would cache the old rows under it.</para>
///
/// <para>Every entity type in <see cref="HatchContext"/> and
/// <see cref="AppDbContext"/> is on <see cref="Inputs"/> or on
/// <see cref="Ignored"/>, and a test fails for one on neither, so a new table
/// has to be classified. The counter is in memory: with more than one replica
/// a write through another one is seen only when the share's life ends.</para>
///
/// <para>A second counter, <see cref="LoadCurrent"/>, moves with the first and also on a write to
/// <see cref="LoadInputs"/>: what the board's tree and a scan's load read beyond the review answer
/// (HA-3890). Each type is on exactly one of <see cref="Inputs"/>, <see cref="LoadInputs"/> and
/// <see cref="Ignored"/>.</para>
///
/// <para><c>ExecuteUpdateAsync</c> and <c>ExecuteDeleteAsync</c> run outside the
/// change tracker and never reach these interceptors. Each such call in the
/// code was audited when this was added (HA-3229), and again for what the load reads (HA-3890):
/// of that, they write only claim columns and runner session rows, which stay out on purpose.
/// One that wrote a column either counter reads would call <see cref="Bump"/> or
/// <see cref="BumpLoad"/> itself.</para>
/// </remarks>
public sealed class BoardVersion
{
    /// <summary>The process's own counter, which the contexts are given.</summary>
    public static BoardVersion Instance { get; } = new();

    private long _version;
    private long _loadVersion;

    private readonly ConditionalWeakTable<DbContext, ContextState> _states = new();

    public BoardVersion()
    {
        Saves = new SaveInterceptor(this);
        Transactions = new TransactionInterceptor(this);
    }

    /// <summary>Both interceptors, for <c>AddInterceptors</c>.</summary>
    public IInterceptor[] Interceptors => [Saves, Transactions];

    internal SaveChangesInterceptor Saves { get; }

    internal DbTransactionInterceptor Transactions { get; }

    /// <summary>Where the counter stands. Read before building anything it is to guard.</summary>
    public long Current => Interlocked.Read(ref _version);

    /// <summary>
    /// A second counter, for what a scan's load and the board's tree read beyond the review answer
    /// (<see cref="LoadInputs"/>). It moves whenever <see cref="Current"/> does, and also on a write to
    /// one of those tables, so a share that reads it ends on both kinds of write.
    /// </summary>
    public long LoadCurrent => Interlocked.Read(ref _loadVersion);

    /// <summary>
    /// Moves both counters. A write that bypasses the change tracker and touches an input of the review
    /// answer calls this itself.
    /// </summary>
    public void Bump()
    {
        Interlocked.Increment(ref _version);
        Interlocked.Increment(ref _loadVersion);
    }

    /// <summary>
    /// Moves <see cref="LoadCurrent"/> alone. A write that bypasses the change tracker and touches one of
    /// <see cref="LoadInputs"/> and none of <see cref="Inputs"/> calls this itself.
    /// </summary>
    public void BumpLoad() => Interlocked.Increment(ref _loadVersion);

    /// <summary>
    /// The tables the review answer reads, directly or through the scope and
    /// the priority it is judged under: the rows and their columns, the
    /// checks, contributions and landings, who may set a priority and what
    /// they may see, and the people and keys that are live.
    /// </summary>
    public static readonly IReadOnlySet<Type> Inputs = new HashSet<Type>
    {
        typeof(EfHatchProject), typeof(EfHatchProjectRepository), typeof(EfHatchProjectMember),
        typeof(EfHatchPersonScope), typeof(EfHatchPersonScopeProject),
        typeof(EfHatchStatus), typeof(EfHatchIssue),
        typeof(EfHatchMergeCheck), typeof(EfHatchBuildCheck), typeof(EfHatchContribution),
        typeof(EfHatchLanding), typeof(EfHatchTrunkBuild),
        // A runner set aside from a project's train changes who may drive it, which the read shows.
        typeof(EfHatchProjectRunnerAside),
        // Core schema: a person set a priority, and only a live person's is honoured.
        typeof(EfPerson),
    };

    /// <summary>
    /// The tables the board's tree and a scan's load read beyond <see cref="Inputs"/>: questions (comments), the
    /// work log's answers, dependencies, omissions, playbooks, work-in-progress limits, every runner's own
    /// config, the changelog's tasks, capabilities and their verdicts, and the dependency files. A write to one
    /// moves <see cref="LoadCurrent"/> and not <see cref="Current"/>, so the review answer is not ended by it.
    /// </summary>
    /// <remarks>
    /// Left out on purpose: runner, session and state rows and the key's last-used stamp, which are written every
    /// few seconds and would empty the share each time, and issue events. A runner config whose only change is
    /// its <c>UpdatedAt</c> is not counted either: every heartbeat that carries bounds or tags writes it (see
    /// <see cref="Counts"/>).
    /// </remarks>
    public static readonly IReadOnlySet<Type> LoadInputs = new HashSet<Type>
    {
        typeof(EfHatchComment), typeof(EfHatchWorkLogEntry), typeof(EfHatchIssueDependency), typeof(EfHatchIssueRunnerOmission),
        typeof(EfHatchPlaybook), typeof(EfHatchWipLimit), typeof(EfHatchRunnerConfig), typeof(EfHatchChangelogTask),
        typeof(EfHatchCapability), typeof(EfHatchCapabilityVerdict), typeof(EfHatchDependencyFile),
    };

    /// <summary>
    /// The tables neither share reads. Each is here for a reason
    /// a person can check, and the commonest is that the table is written far
    /// more often than the answer changes.
    /// </summary>
    /// <remarks>
    /// <c>EfHatchIssueEvent</c> is the one to look at twice. The answer reads
    /// the newest status change of a row marked brought-current to order the
    /// train, but a status change is always saved with the issue's own
    /// <c>StatusId</c>, which is an input, so the event alone never moves it.
    /// Claims live on the issue row and are written outside the tracker.
    /// </remarks>
    public static readonly IReadOnlySet<Type> Ignored = new HashSet<Type>
    {
        typeof(EfHatchIssueEvent), typeof(EfHatchAttachment),
        typeof(EfHatchListAgent), typeof(EfHatchListTodayLine), typeof(EfHatchTodoChange), typeof(EfHatchTodoTime),
        // Away reaches a question's forecast time only, and it moves with the clock as much as with a write (a
        // time passing ends it), which no version can see. The settle job reads it fresh each sweep.
        typeof(EfHatchPersonAway),
        // What a return message named: read by AwayReturnJob and AwayReturnPressHandler alone, neither a
        // review answer nor the board's own tree or a scan's load.
        typeof(EfHatchAwayReturnDecision),
        typeof(EfHatchPersonReadinessView), typeof(EfHatchPersonReadinessOpens),
        typeof(EfHatchPersonHome), typeof(EfHatchPersonClock), typeof(EfHatchPersonRounding), typeof(EfHatchPersonVisit), typeof(EfHatchWorkSession), typeof(EfHatchWorkSessionEntry),
        typeof(EfHatchProjectLogo), typeof(EfHatchProjectLadder), typeof(EfHatchLadderProposal), typeof(EfHatchProjectReportNote), typeof(EfHatchProjectKnownFailure), typeof(EfHatchSecondTry), typeof(EfHatchProjectEvent), typeof(EfHatchArea), typeof(EfHatchAreaLevel), typeof(EfHatchAreaNumber), typeof(EfHatchAreaClimb), typeof(EfHatchAreaClimbIssue),
        typeof(EfHatchDream), typeof(EfHatchDreamThread), typeof(EfHatchDreamRemand),
        // Search vectors, on their main table's row. Postgres computes them, and nothing saves one.
        typeof(EfHatchIssueSearch), typeof(EfHatchCommentSearch), typeof(EfHatchWorkLogSearch), typeof(EfHatchDreamSearch),
        typeof(EfHatchPitch), typeof(EfHatchPitchVerdict), typeof(EfHatchPitchSeed), typeof(EfHatchScreeningPitch), typeof(EfHatchAreaShaping),
        typeof(EfHatchRunnerIdleReason),
        typeof(EfHatchLocalModel), typeof(EfHatchPlaybookProposal), typeof(EfHatchPlaybookProposalChange),
        typeof(EfHatchIssueBreakdown),
        typeof(EfHatchCapabilityLink), typeof(EfHatchChangeOutcome),
        typeof(EfHatchPlaybookFile), typeof(EfHatchChangelogFile),
        typeof(EfHatchVerdict), typeof(EfHatchGooseRun), typeof(EfHatchGooseSighting), typeof(EfHatchGooseFinding),
        typeof(EfHatchPart), typeof(EfHatchPartThread), typeof(EfHatchPartPass), typeof(EfHatchPartLook), typeof(EfHatchPartLevel), typeof(EfHatchPartProposal),
        // Kept figures of past weeks, written by a read of the weeks alone.
        typeof(EfHatchWaitWeek),
        typeof(EfHatchRunner), typeof(EfHatchRunnerSession), typeof(EfHatchRunnerState),
        typeof(EfHatchRunnerFailure), typeof(EfHatchRunnerFailureIssue),
        typeof(EfHatchChatWorkspace), typeof(EfHatchChatWorkspaceProject), typeof(EfHatchChatRoom), typeof(EfHatchChatRoomProject),
        typeof(EfHatchChatRoomReportSchedule), typeof(EfHatchChatRoomFlowSchedule), typeof(EfHatchChatRoomReportPost), typeof(EfHatchChatSubject), typeof(EfHatchChatHeldMessage),
        typeof(EfHatchChatRoomReadinessSchedule), typeof(EfHatchChatRoomReadinessArea), typeof(EfHatchChatRoomReadinessPost),
        typeof(EfHatchChatFiledThread), typeof(EfHatchChatFilingReply), typeof(EfHatchChatLeftChannel),
        typeof(EfHatchChatConversation), typeof(EfHatchChatConversationAnswer), typeof(EfHatchChatTakeoverMessage),
        typeof(EfHatchChatWaitingRun), typeof(EfHatchChatWaitingRunItem),
        typeof(EfHatchChatMessage), typeof(EfHatchChatMessageFile), typeof(EfHatchChatProblem),
        typeof(EfHatchChatLink), typeof(EfHatchChatLinkSend),
        // A person's talk with an agent on a runner: no ticket, and nothing the review answer reads.
        typeof(EfHatchConversation), typeof(EfHatchConversationTurn), typeof(EfHatchConversationEvent),
        typeof(EfHatchRunnerTakeover),
        // Beats every half minute and says nothing the review answer reads.
        typeof(EfHatchServingBuild),
        // Written once by the migrate step, never by a request; says nothing the review answer reads.
        typeof(EfHatchContractStep),
        // Core schema.
        typeof(EfSiteSetting), typeof(EfOAuthState), typeof(EfAuthGrant), typeof(EfAuthInvite),
        typeof(EfExternalIdentity), typeof(EfPersonPhoto),
        // A key is not a person, and a priority is honoured only for a live person (SetterAuthority.ReadAsync).
        // Its last-used stamp is written by every runner, so counting keys would defeat the share.
        typeof(EfApiKey),
    };

    /// <summary>What a save moves: nothing, <see cref="LoadCurrent"/> alone, or both counters.</summary>
    internal enum Level { None = 0, Load = 1, Both = 2 }

    /// <summary>Which counters this change to this entry moves.</summary>
    internal static Level Counts(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) return Level.None;

        var type = entry.Entity.GetType();
        // An event lifts its issue's ActivityAt (HatchContext.ApplyActivity), so a save that only adds one writes the
        // issue row too. Events are left out of both counters on purpose, so a shared board's ActivityAt can lag until
        // the next change that counts. It only orders the board's own matches until the server answers.
        if (entry.State == EntityState.Modified && entry.Entity is EfHatchIssue
            && entry.Properties.Where(p => p.IsModified).All(p => p.Metadata.Name == nameof(EfHatchIssue.ActivityAt)))
            return Level.None;

        if (Inputs.Contains(type)) return Level.Both;
        if (!LoadInputs.Contains(type)) return Level.None;

        // A heartbeat that carries bounds or tags stamps the config row every time, whether or not
        // anything in it changed. That stamp is read by nobody the share serves.
        if (entry.State == EntityState.Modified && entry.Entity is EfHatchRunnerConfig
            && entry.Properties.Where(p => p.IsModified).All(p => p.Metadata.Name == nameof(EfHatchRunnerConfig.UpdatedAt)))
            return Level.None;

        return Level.Load;
    }

    private void Move(Level level)
    {
        if (level == Level.Both) Bump();
        else if (level == Level.Load) BumpLoad();
    }

    private sealed class ContextState
    {
        /// <summary>The highest level of any row the save now running holds.</summary>
        public Level Saving;

        /// <summary>The highest level a save inside a caller's transaction held, until that transaction ends.</summary>
        public Level AwaitingCommit;
    }

    private ContextState StateOf(DbContext context) => _states.GetValue(context, _ => new ContextState());

    private sealed class SaveInterceptor(BoardVersion owner) : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Collect(eventData);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Collect(eventData);
            return ValueTask.FromResult(result);
        }

        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            Saved(eventData);
            return result;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Saved(eventData);
            return ValueTask.FromResult(result);
        }

        public override void SaveChangesFailed(DbContextErrorEventData eventData)
        {
            if (eventData.Context is { } context) owner.StateOf(context).Saving = Level.None;
        }

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            SaveChangesFailed(eventData);
            return Task.CompletedTask;
        }

        private void Collect(DbContextEventData eventData)
        {
            if (eventData.Context is not { } context) return;

            // Entries() detects changes, so what is Modified here is what the save will write.
            owner.StateOf(context).Saving = context.ChangeTracker.Entries().Select(Counts).DefaultIfEmpty(Level.None).Max();
        }

        private void Saved(SaveChangesCompletedEventData eventData)
        {
            if (eventData.Context is not { } context) return;

            var state = owner.StateOf(context);
            var level = state.Saving;
            if (level == Level.None) return;
            state.Saving = Level.None;

            // Inside a transaction somebody began, the rows are not yet committed: the commit moves the
            // counters, at the higher of the levels its saves held.
            if (context.Database.CurrentTransaction is not null) state.AwaitingCommit = (Level)Math.Max((int)state.AwaitingCommit, (int)level);
            else owner.Move(level);
        }
    }

    private sealed class TransactionInterceptor(BoardVersion owner) : DbTransactionInterceptor
    {
        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Ended(eventData, bump: true);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Ended(eventData, bump: true);
            return Task.CompletedTask;
        }

        public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Ended(eventData, bump: false);

        public override Task TransactionRolledBackAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Ended(eventData, bump: false);
            return Task.CompletedTask;
        }

        public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Ended(eventData, bump: false);

        public override Task TransactionFailedAsync(
            DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            Ended(eventData, bump: false);
            return Task.CompletedTask;
        }

        private void Ended(DbContextEventData eventData, bool bump)
        {
            if (eventData.Context is not { } context) return;

            var state = owner.StateOf(context);
            var level = state.AwaitingCommit;
            if (level == Level.None) return;
            state.AwaitingCommit = Level.None;
            if (bump) owner.Move(level);
        }
    }
}
