using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Jobs;
using Hatch.Api.Modules.Hatch.TodoChangeKinds;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything Hatch puts into DI, so Program.cs stays one line for the module.
/// </summary>
public static class HatchModule
{
    public static IServiceCollection AddHatchModule(this IServiceCollection services, IConfiguration configuration)
    {
        // TryAdd: Program.cs already registers its own instance, built off
        // the same configuration, before this runs - a host built without
        // Program.cs (a module-only test, say) still resolves one.
        services.TryAddSingleton(DatabaseConnections.From(configuration));

        services.AddModuleContext<HatchContext>(configuration, HatchContext.Schema);

        // Scoped, because it holds the scoped contexts it walks. Migrate mode
        // runs it after every migration; serving mode never does.
        services.AddScoped<IModuleMigrationStep, IssueTextSplitStep>();

        // Gives each area there before the ledger a first row. Idempotent, and ahead of ContractStepsStep.
        services.AddScoped<IModuleMigrationStep, AreaLevelFirstRowsStep>();

        // The module's destructive contract steps, run apart from EF's own
        // migrations - see IModuleContractStep. Registered after every other
        // IModuleMigrationStep above, so one applies only once the steps ahead
        // of it have already run.
        services.AddScoped<IModuleMigrationStep, ContractStepsStep>();

        // Scoped, because it reads and rewrites rows through the request's own
        // context - a renumbered column and the card that caused it have to
        // land in one SaveChanges.
        services.AddScoped<RankService>();

        // The queue of todo changes and the kind of change it takes. Scoped, since the queue holds the request's own context
        // and builds the controllers whose routes each kind writes through. A kind is one class here: adding one adds a line,
        // and the queue does not change.
        services.AddScoped<TodoChangeQueue>();
        services.AddScoped<ITodoChangeKind, MakeTodoChange>();
        services.AddScoped<ITodoChangeKind, EditTodoChange>();
        services.AddScoped<ITodoChangeKind, StateTodoChange>();
        services.AddScoped<ITodoChangeKind, PlaceTodoChange>();
        services.AddScoped<ITodoChangeKind, CommentTodoChange>();
        services.AddScoped<ITodoChangeKind, AssignTodoChange>();
        services.AddScoped<ITodoChangeKind, HandoffTodoChange>();
        services.AddScoped<ITodoChangeKind, PickTodoChange>();
        services.AddScoped<ITodoChangeKind, TimeTodoChange>();
        services.AddScoped<ITodoChangeKind, ClockTodoChange>();
        services.AddScoped<ITodoChangeKind, TodayTodoChange>();
        services.AddScoped<ITodoChangeKind, FileTodoChange>();
        services.AddScoped<ITodoChangeKind, WaitTodoChange>();
        services.AddScoped<ITodoChangeKind, UnwaitTodoChange>();
        services.AddScoped<ITodoChangeKind, SentTodoChange>();

        // Scoped for the same reason: it holds a scoped HatchContext. Not for
        // WorkController's sake - it builds its own from its own primary-ctor
        // params, so WorkControllerTests.cs never has to change - but for
        // every other consumer of "what would a pass do" that takes it through
        // ordinary DI instead.
        services.AddScoped<Dispatch>();

        // Scoped, because it adds rows to the request's own context and never saves:
        // a queued message lands or fails with the write that caused it. Its links
        // read an options value and hold nothing, so they are a singleton.
        services.AddScoped<ChatOutbox>();
        services.AddScoped<ChatLinkRoster>();
        services.AddScoped<ChatProblemWatch>();
        services.AddScoped<FindingMessages>();
        services.AddScoped<TrunkBuildMessages>();
        services.AddScoped<RunnerFailureMessages>();
        services.AddScoped<TicketMessages>();
        services.AddScoped<StuckOwnerMessages>();
        services.AddScoped<StuckList>();
        services.AddScoped<AttentionRead>();
        services.AddScoped<Waiting>();
        services.AddScoped<AwayReturnReader>();
        services.AddScoped<ChangelogMessages>();

        // Scoped, for the context it reads. The Assistant page and a chat handler both call it, each with its own person.
        services.AddScoped<ConversationService>();
        services.AddSingleton<RequestTable>();

        // The requests running now, and the once-a-second look at them (HA-3893): a request that never ends is named while it runs.
        services.AddSingleton<RequestsInFlight>();
        services.AddSingleton<IRequestWatchCheck, LongRequestCheck>();

        // The heap near its ceiling names the requests in flight (HA-3894). Looked at each beat, and after each full collection.
        services.AddSingleton<IHeapReading, GcHeapReading>();
        services.AddSingleton<IRequestWatchCheck>(sp =>
        {
            var check = ActivatorUtilities.CreateInstance<HeapPressureCheck>(sp);
            check.ListenForCollections();
            return check;
        });

        // One line a minute on how the copy stands, so the log shows it up to a crash (HA-3895).
        services.AddSingleton<IProcessPressure>(sp => sp.GetRequiredService<ProcessPressure>());
        services.AddSingleton<IRequestWatchCheck, PressureLogCheck>();
        services.AddHostedService<RequestWatch>();

        // Wakes a runner's waiting conversation-turns polls at once on this copy; another copy is seen at the next look.
        services.AddSingleton<RunnerWake>();
        services.AddSingleton<ControlGroupReader>();
        // One per app: the contexts' interceptor (AddModuleContext and Program.cs) and the count ProcessPressure reads.
        services.AddSingleton<ConnectionTimer>();
        services.AddSingleton<ProcessPressure>();

        // The counter the contexts' interceptors move (see AddModuleContext and Program.cs, which hand them the same
        // instance), and the one answer to the merge train's poll that callers with the same scope share (HA-3229).
        services.AddSingleton(BoardVersion.Instance);
        services.AddSingleton<ReviewShare>();
        services.AddSingleton<TrainShare>();
        // The board's one tree and the scan's one load, for the four reads that each built their own (HA-3890).
        services.AddSingleton<TreeShare>();
        services.AddSingleton<LoadShare>();
        services.AddSingleton<ChatLinks>();

        // Singleton, because it is a pure function with a class around it: it
        // reads a string and returns a tree, and touches neither the database
        // nor the clock.
        services.AddSingleton<PlanImportParser>();

        // The claim's TTL, and the one class that judges a lease against it.
        // Bound here rather than in Program.cs because a module owns its own
        // registrations (Modules/README.md).
        //
        // Singleton for the reason above it: IssueClaims reads an options value
        // and holds nothing else, and every judgement it makes takes the
        // instant it is judging against rather than reading a clock.
        //
        // Validated on start because a malformed Android asset link must stop
        // the API rather than reach /.well-known/assetlinks.json and fail
        // Android's own, invisible verification later.
        services.AddOptions<HatchOptions>()
            .Bind(configuration.GetSection(HatchOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<HatchOptions>, AssetLinksValidation>();

        // The secret key, checked on the same terms: a key that is set and
        // unusable stops the API at start, and one that is not set only warns
        // (SecretKeyWarning). The cipher is parsed once here and holds the
        // parsed keys. The protector is what stores a secret under it.
        services.AddSingleton<IValidateOptions<HatchOptions>, SecretKeyValidation>();
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<HatchOptions>>().Value;
            return SecretCipher.From(options.SecretKey, options.PreviousSecretKey);
        });
        services.AddSingleton<SecretProtector>();
        services.AddHostedService<SecretKeyWarning>();
        // With a key set, brings every stored secret under it at start (SecretReseal).
        services.AddHostedService<SecretReseal>();
        services.AddSingleton<IssueClaims>();

        // The one list of model families a pinned id is judged against - a
        // pure value with nothing configurable yet, so the default is the
        // whole of it.
        services.AddSingleton(ModelFamilies.Default);

        // The runner's two horizons, on the same terms and for the same reason:
        // a configured number, no clock, no database, and every judgement taking
        // the instant it is judging against.
        services.AddSingleton<Runners>();

        // A session's own judgement, on the same terms as Runners beside it,
        // and built on it rather than beside it: liveness is the same horizon
        // a beat already draws.
        services.AddSingleton<RunnerSessions>();

        // Every change of a runner's state, written by the calls that touch the
        // runner. A singleton on RunnerSessions' terms: it holds only the limit,
        // and takes the scoped context and key service on each call.
        services.AddSingleton<RunnerStateLog>();

        // The board's own horizon, on the same terms as Runners above it.
        services.AddSingleton<DoneHorizon>();

        // What each column's stays normally last, kept five minutes so a board
        // refetched after every action does not walk every issue each time.
        services.AddSingleton<ColumnNormals>();
        services.AddSingleton<WaitHistory>();

        // Scoped, the same reason as Dispatch beside it: it holds a scoped
        // HatchContext, taken through DI here rather than constructed, via the
        // Dispatch it decides alongside.
        services.AddScoped<Preemption>();

        // Scoped on the same terms: the rules of a takeover, over the caller's HatchContext.
        services.AddScoped<RunnerTakeovers>();
        services.AddScoped<TakeoverAsks>();

        // Scoped, the same reason as Dispatch and Preemption above it: it
        // holds a scoped HatchContext.
        services.AddScoped<IProjectAccess, ProjectAccess>();
        services.AddScoped<DriverPress>();
        services.AddScoped<ICallerScope, CallerScope>();
        services.AddScoped<QuestionAnswers>();
        services.AddScoped<QuestionPresses>();
        services.AddScoped<IChatPressHandler, QuestionPressHandler>();
        services.AddScoped<IChatPressHandler, QuestionClockPressHandler>();
        services.AddScoped<IChatPressHandler, AwayReturnPressHandler>();
        services.AddScoped<IChatPressHandler, ChatFixPressHandler>();
        services.AddScoped<IChatPressHandler, ChatSharePressHandler>();
        services.AddScoped<IChatPressHandler, ChatConversationPress>();
        services.AddScoped<IChatPressHandler, ChatTakeoverPress>();
        services.AddScoped<ChatTakeoverRelay>();
        services.AddScoped<ChatFilingFixes>();
        services.AddScoped<ChatMentionFiler>();
        services.AddScoped<IChatMentionHandler, ChatMentionFiler>();
        services.AddScoped<IChatMessageHandler, ChatMentionFiler>();
        services.AddScoped<IChatMessageHandler, ChatChannelMessageFiler>();
        // Before the direct message filer: every handler runs for every message, in this order, and the
        // filer stands aside for what a conversation takes.
        services.AddScoped<ChatConversationRouter>();
        services.AddScoped<ChatConversationStarter>();
        services.AddScoped<IChatMessageHandler, ChatConversationFiler>();
        services.AddScoped<IChatMessageHandler, ChatDirectMessageFiler>();
        // A run: a message that only says how long the person has, "stop", and any other reply in an open run's
        // thread (offered back as an answer). The router says a conversation takes all three, so the filers above
        // stand aside for them. Registered last: "stop" ends a run, and a filer
        // that decided after it would find no run to stand aside for and file the word as a ticket.
        services.AddScoped<IWaitingForPerson, WaitingForPerson>();
        services.AddScoped<IWaitingFinisher, QuestionFinisher>();
        services.AddScoped<IWaitingFinisher, ProseQuestionFinisher>();
        // The four that move a ticket, all by the one body the issue page's move route runs.
        services.AddScoped<IssueMoves>();
        services.AddScoped<IWaitingFinisher, ReviewFinisher>();
        services.AddScoped<IWaitingFinisher, CloseFinisher>();
        services.AddScoped<IWaitingFinisher, HumanWorkFinisher>();
        services.AddScoped<IWaitingFinisher, AmbitionFinisher>();
        // A stalled ticket resumes or becomes human work, and a goose finding gets its bug: the writes the issue page makes.
        services.AddScoped<FindingBugFiler>();
        services.AddScoped<TrunkBugFiler>();
        services.AddScoped<IWaitingFinisher, StalledFinisher>();
        services.AddScoped<IWaitingFinisher, FindingFinisher>();
        services.AddScoped<ChatWaitingRun>();
        services.AddScoped<ChatWaitingRunReply>();
        services.AddScoped<RunTypedWords>();
        services.AddScoped<RunAsk>();
        services.AddScoped<IChatMessageHandler, ChatWaitingRunStarter>();
        services.AddScoped<IChatPressHandler, ChatWaitingRunPress>();
        // A part's proposal told in chat: what it says and who gets it, and the press of its buttons.
        services.AddScoped<PartProposalMessages>();
        services.AddScoped<IChatPressHandler, PartProposalPress>();
        services.AddScoped<IChatReactionHandler, ChatReactionFiler>();
        services.AddScoped<IChatCommandHandler, ChatCommandHandler>();
        // One for the process: it remembers, for ten minutes, the messages already answered with cards.
        services.AddSingleton<ChatLinkCardsReplied>();
        services.AddScoped<IChatLinkHandler, ChatLinkCards>();
        // By its own type too: the listener asks for it to sweep.
        services.AddScoped<ChatChannelJoiner>();
        services.AddScoped<IChatChannelHandler>(sp => sp.GetRequiredService<ChatChannelJoiner>());

        // Scoped, so the filter that resolves the caller's scope and the
        // HatchContext whose query filters read it share one holder for the
        // life of a request. A context built outside a request is handed
        // the same holder and finds it empty with no HTTP context, which is
        // unbounded - that is how a job reads everything.
        services.AddScoped<RequestScope>();
        services.AddScoped<ListMemberships>();
        services.AddScoped<ListAgents>();
        services.Configure<MvcOptions>(o => o.Filters.Add<ScopeResolutionFilter>());

        // A key that writes to a todo it holds is told why it may not, before the route can answer it 404 or 400.
        services.Configure<MvcOptions>(o => o.Filters.Add<TodoKeyRefusalFilter>());

        // The loser of a race to move an issue (StatusId is a concurrency
        // token) is answered with a 409 rather than a 500.
        services.Configure<MvcOptions>(o => o.Filters.Add<ConcurrentMoveFilter>());

        // The container runner's entrypoint authenticates the `claude` CLI it
        // starts with this - the one thing the pasted token still does. The
        // credential is its own interface so that where the token lives is one
        // class rather than a decision spread through a reader, and it reads
        // through ISiteSettingsService, which is a singleton with its own
        // cache.
        services.AddSingleton<IAgentCredential, SiteSettingAgentCredential>();

        // Scoped, the same reason as RankService and Dispatch above it: it
        // holds a scoped HatchContext. Registered here rather than in
        // Program.cs's four house jobs, because this one reads Hatch's own
        // context and is a module's own, not the house's.
        services.AddScoped<IAppJob, ReflectionCadenceJob>();

        // Files a brainstorm where a project's feed is on and it runs low on waiting
        // epics. Scoped for the same reason as ReflectionCadenceJob, and a module's own.
        services.AddScoped<IAppJob, FeedJob>();

        // Files the epic for the next level of each placed climb. Scoped for the same reason as FeedJob, and a
        // module's own.
        services.AddScoped<IAppJob, ClimbJob>();

        // Files a screening of the unread pitches from outside where a project screens
        // them. Scoped for the same reason as FeedJob, and a module's own.
        services.AddScoped<IAppJob, ScreeningJob>();

        // Files the shapings that owners asked for, at the pace each project sets. Scoped for
        // the same reason as FeedJob, and a module's own.
        services.AddScoped<IAppJob, ShapingJob>();

        // Scoped like ReflectionCadenceJob, though it holds only singletons: a
        // module's own job, not one of Program.cs's house jobs. Its "on start,
        // then daily" is JobsInit's, not a trigger of its own.
        services.AddScoped<IAppJob, BackupJob>();

        // Which builds are serving: a singleton writer, a hosted beat and a daily prune.
        services.AddScoped<IAppJob, ServingBuildsPruneJob>();

        // Numbers on areas: a daily prune of the values past the days Hatch keeps.
        services.AddScoped<IAppJob, AreaNumbersPruneJob>();

        // Singletons, both: the status must outlive the scoped job that
        // writes to it between runs, and the service itself holds only
        // options and a lock - nothing scoped to a request.
        services.AddSingleton<BackupStatus>();
        services.AddSingleton<IBackupProcess, SystemBackupProcess>();
        services.AddSingleton<BackupService>();

        // Scoped like the two jobs above. The lock is a singleton because it
        // holds no state, only takes a connection of its own per sweep.
        services.AddScoped<IAppJob, GooseJob>();
        services.AddScoped<PartNotebook>();
        services.AddScoped<PartProposals>();
        services.AddSingleton<IGooseLock, PostgresGooseLock>();
        services.AddSingleton<GooseWatch>();

        // Settles the questions that waited past their project's time, once a minute. Scoped like the goose:
        // it holds a database context, and its locking is the row's own, not a singleton's.
        services.AddScoped<IAppJob, QuestionSettleJob>();

        // Takes back a trunk's elected fix that no runner works, and tells people of a named one that nobody works, once a minute.
        services.AddScoped<IAppJob, TrunkFixSweepJob>();

        // Sends a question whose project's owners are all away to an approver who is there, once a minute.
        services.AddScoped<IAppJob, AwayQuestionJob>();

        // Tells a person back from being away what they missed, once a minute.
        services.AddScoped<IAppJob, AwayReturnJob>();

        // The part's own clock, set up as the goose's is.
        services.AddScoped<IAppJob, PartJob>();
        services.AddSingleton<IPartLock, PostgresPartLock>();

        // The chat sender, set up the same way: a scoped job, and a stateless
        // lock that takes a connection of its own per tick.
        services.AddScoped<IAppJob, ChatSendJob>();
        services.AddSingleton<IChatSendLock, PostgresChatSendLock>();

        // The progress report's own job, once a minute: the sender ticks every few seconds and has a
        // budget to keep. The poster is shared with the route that posts a report now.
        services.AddScoped<ReportPoster>();
        services.AddScoped<ReadinessPoster>();
        services.AddScoped<FlowPoster>();
        services.AddScoped<FlowChartFile>();
        services.AddScoped<IAppJob, ChatReportJob>();
        services.AddScoped<IAppJob, ChatReadinessJob>();
        services.AddScoped<IAppJob, ChatFlowJob>();

        // Edits the reply to a ticket filed from chat when the ticket's title, type or key changes.
        services.AddScoped<IAppJob, ChatFiledReplySyncJob>();

        // Answers in the chat thread of a conversation that has one, as the answer grows.
        services.AddScoped<IAppJob, ChatConversationRelayJob>();

        // The chat listener, which runs for the life of the server: one hosted
        // service, and a lock that holds one connection of its own while it listens.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IChatListenLock, PostgresChatListenLock>();
        services.AddHostedService<ChatListenService>();

        // Registered by Program.cs as the host comes up, then kept beating here.
        services.AddSingleton<ServingBuilds>();
        services.AddHostedService<ServingBuildBeat>();

        // Scoped like Dispatch: it holds a scoped HatchContext, and its one
        // cached ReadySnapshot is meant to live no longer than the sweep that
        // built it - see ReadyWork's own remarks.
        services.AddScoped<ReadyWork>();

        // The sweep's own checks, in registration order - a sweep with none
        // still records a run, so this list is additive and never required.
        services.AddScoped<IGooseCheck, TrainReadyCheck>();
        services.AddScoped<IGooseCheck, TrainNoDriverCheck>();
        services.AddScoped<IGooseCheck, ReadyUnclaimedCheck>();
        services.AddScoped<IGooseCheck, ReadyNoRunnerCheck>();
        services.AddScoped<IGooseCheck, WipHoldingCheck>();
        services.AddScoped<IGooseCheck, RepeatClaimsCheck>();
        services.AddScoped<IGooseCheck, QuestionsWaitingCheck>();
        services.AddScoped<IGooseCheck, StandingStillCheck>();
        services.AddScoped<IGooseCheck, HopWaitingCheck>();
        services.AddScoped<IGooseCheck, ChatSendsFailingCheck>();
        services.AddScoped<IGooseCheck, ChatListenFailingCheck>();
        services.AddScoped<IGooseCheck, GooseStuckCheck>();

        return services;
    }
}
