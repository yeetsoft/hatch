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
/// <para><c>ExecuteUpdateAsync</c> and <c>ExecuteDeleteAsync</c> run outside the
/// change tracker and never reach these interceptors. Each such call in the
/// code was audited when this was added (HA-3229); none writes a column the
/// review answer reads. One that did would call <see cref="Bump"/> itself.</para>
/// </remarks>
public sealed class BoardVersion
{
    /// <summary>The process's own counter, which the contexts are given.</summary>
    public static BoardVersion Instance { get; } = new();

    private long _version;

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

    /// <summary>Moves the counter. A write that bypasses the change tracker and touches an input calls this itself.</summary>
    public void Bump() => Interlocked.Increment(ref _version);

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
    /// The tables the review answer does not read. Each is here for a reason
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
        typeof(EfHatchIssueEvent), typeof(EfHatchComment), typeof(EfHatchWorkLogEntry), typeof(EfHatchAttachment),
        typeof(EfHatchListAgent), typeof(EfHatchListTodayLine), typeof(EfHatchTodoChange), typeof(EfHatchTodoTime),
        typeof(EfHatchPersonHome), typeof(EfHatchPersonClock), typeof(EfHatchPersonRounding), typeof(EfHatchPersonVisit), typeof(EfHatchWorkSession), typeof(EfHatchWorkSessionEntry),
        typeof(EfHatchProjectLogo), typeof(EfHatchProjectLadder), typeof(EfHatchProjectReportNote), typeof(EfHatchProjectKnownFailure), typeof(EfHatchProjectEvent), typeof(EfHatchArea), typeof(EfHatchAreaLevel), typeof(EfHatchAreaNumber),
        typeof(EfHatchDream), typeof(EfHatchDreamThread), typeof(EfHatchDreamRemand),
        // Search vectors, on their main table's row. Postgres computes them, and nothing saves one.
        typeof(EfHatchIssueSearch), typeof(EfHatchCommentSearch), typeof(EfHatchWorkLogSearch), typeof(EfHatchDreamSearch),
        typeof(EfHatchPitch), typeof(EfHatchPitchVerdict), typeof(EfHatchPitchSeed), typeof(EfHatchScreeningPitch),
        typeof(EfHatchRunnerIdleReason),
        typeof(EfHatchPlaybook), typeof(EfHatchLocalModel), typeof(EfHatchPlaybookProposal), typeof(EfHatchPlaybookProposalChange),
        typeof(EfHatchWipLimit), typeof(EfHatchIssueDependency), typeof(EfHatchIssueRunnerOmission), typeof(EfHatchIssueBreakdown),
        typeof(EfHatchCapability), typeof(EfHatchCapabilityLink), typeof(EfHatchCapabilityVerdict), typeof(EfHatchChangeOutcome),
        typeof(EfHatchChangelogTask), typeof(EfHatchPlaybookFile), typeof(EfHatchDependencyFile), typeof(EfHatchChangelogFile),
        typeof(EfHatchVerdict), typeof(EfHatchGooseRun), typeof(EfHatchGooseSighting), typeof(EfHatchGooseFinding),
        typeof(EfHatchRunner), typeof(EfHatchRunnerConfig), typeof(EfHatchRunnerSession), typeof(EfHatchRunnerState),
        typeof(EfHatchRunnerFailure), typeof(EfHatchRunnerFailureIssue),
        typeof(EfHatchChatWorkspace), typeof(EfHatchChatWorkspaceProject), typeof(EfHatchChatRoom), typeof(EfHatchChatRoomProject),
        typeof(EfHatchChatRoomReportSchedule), typeof(EfHatchChatRoomFlowSchedule), typeof(EfHatchChatRoomReportPost), typeof(EfHatchChatSubject),
        typeof(EfHatchChatRoomReadinessSchedule), typeof(EfHatchChatRoomReadinessArea), typeof(EfHatchChatRoomReadinessPost),
        typeof(EfHatchChatFiledThread), typeof(EfHatchChatFilingReply), typeof(EfHatchChatLeftChannel),
        typeof(EfHatchChatConversation), typeof(EfHatchChatConversationAnswer), typeof(EfHatchChatTakeoverMessage),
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

    /// <summary>Whether this change to this entry moves the counter.</summary>
    internal static bool Counts(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) return false;
        if (!Inputs.Contains(entry.Entity.GetType())) return false;

        return true;
    }

    private sealed class ContextState
    {
        /// <summary>The save now running holds an input.</summary>
        public bool Saving;

        /// <summary>A save inside a caller's transaction held an input, and that transaction has not ended.</summary>
        public bool AwaitingCommit;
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
            if (eventData.Context is { } context) owner.StateOf(context).Saving = false;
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
            owner.StateOf(context).Saving = context.ChangeTracker.Entries().Any(Counts);
        }

        private void Saved(SaveChangesCompletedEventData eventData)
        {
            if (eventData.Context is not { } context) return;

            var state = owner.StateOf(context);
            if (!state.Saving) return;
            state.Saving = false;

            // Inside a transaction somebody began, the rows are not yet committed: the commit bumps.
            if (context.Database.CurrentTransaction is not null) state.AwaitingCommit = true;
            else owner.Bump();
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
            if (!state.AwaitingCommit) return;
            state.AwaitingCommit = false;
            if (bump) owner.Bump();
        }
    }
}
