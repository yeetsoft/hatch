using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using static global::Hatch.Api.Tests.Hatch.ScopeRouteMatrixTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every Hatch route, asked for a project of kind <c>list</c>, on the real host
/// with the wall up. A list is invisible everywhere but to the routes that take
/// one, and to them only for a member: a lookup of the list or of its issue
/// answers what an id nothing has answers, and no list read carries the list's
/// text or its key - for every kind of caller, the widest scope included. The
/// twin of <see cref="ScopeRouteMatrixTests"/>, for a project that no scope
/// names.
/// </summary>
/// <remarks>
/// <para><b>Two lists, and a new route fails until it is on one.</b>
/// <see cref="ListTaking"/> holds a probe for each route that takes a list: the
/// routes of <c>ListsController</c> and the issue routes that reach a todo, which carry
/// <c>TakesLists</c> and are let through to the caller's own lists and no others. <see cref="ListFree"/>
/// names every other action, and it is
/// spelled out here rather than derived from the matrix's own lists: a route
/// added next year would otherwise classify itself. An action on neither, on
/// both, or named but gone fails <see cref="EveryHatchActionIsOnExactlyOneList"/>,
/// which needs no database.</para>
///
/// <para><b>Three callers.</b> The list's owner as a person, an admin who is
/// not a member of it, and a key the owner holds. Each runs on its own host and
/// database. Both persons are made with no scope row, which reads as the widest
/// scope, <c>all</c>: if any caller could be let through to a list by scope
/// alone, it would be these.</para>
///
/// <para><b>What is asked.</b> Every route in the matrix's
/// <c>ProjectBearing</c> is sent the list's id or key and then an id nothing
/// has. A lookup must answer both the same, and never with a 2xx or a 403 - a
/// 403 says the thing is there. A caller refused before scope is read gets 403
/// for both. A list read must carry neither <see cref="WalledHost.ListMarker"/>
/// nor the list's key, and answers no server error. A write held to an unbound
/// remote answers what a remote nothing binds answers, in status and body shape.
/// There is no visible twin: the matrix already proves each probe reaches its
/// route.</para>
///
/// <para><b>Known leaks.</b> <see cref="KnownLeaks"/> names the routes whose
/// probes are not sent, each with the ticket that fixes it. Reads that step past
/// the query filters - <c>IgnoreQueryFilters</c>, <c>CanSeeProject</c> and
/// <c>ScopeUnbounded</c> - show a list until they are fixed. The table is for
/// that ticket to empty.</para>
///
/// <para>Needs Postgres, and is skipped out loud without it. Run it with
/// <c>make test-api-db</c>.</para>
/// </remarks>
public class ScopeListMatrixTests
{
    /// <summary>One host and one database per caller; the matrix's budget.</summary>
    private const int CaseBudgetSeconds = 90;

    /// <summary>Belt and braces over <see cref="Deadline"/>: past the case's own budget and the whole of its teardown's, so a stalled teardown fails naming its phase before this fires.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10 + WalledHost.TeardownSeconds) * 1000;

    private const string NoRouteTakesAListYet = "it reads no list; only the routes of ListsController take one";

    private const string ListKey = "LLL";

    /// <summary>The list's key as a word, so random bytes in a body cannot match it.</summary>
    private static readonly Regex ListKeyAsAWord = new(@"\bLLL\b", RegexOptions.CultureInvariant);

    /// <summary>
    /// The routes that take a list, with a probe each: the only ones a request is
    /// let through to a list for, and then only to the caller's own. Each request
    /// names the target's key, so the member's reaches the list and everybody
    /// else's reaches what a key no list has would. <c>POST</c> names a key of its
    /// own, one letter past the target's, so that it is a free key for every caller.
    /// </summary>
    internal static readonly (string Name, Probe Probe)[] ListTaking =
    [
        ("ListsController.GetLists", Rows(false, t => Get("/api/lists"))),
        ("ListsController.GetList", Lookup(t => Get($"/api/lists/{t.ProjectKey}"))),
        ("ListsController.GetListFull", Lookup(t => Get($"/api/lists/{t.ProjectKey}/full"))),
        ("ListsController.GetHeard", Lookup(t => Get($"/api/lists/{t.ProjectKey}/heard"))),
        ("ListsController.GetReport", Lookup(t => Get($"/api/lists/{t.ProjectKey}/report?from=2026-01-01&to=2026-02-01"))),
        ("ListsController.GetReportPdf", Lookup(t => Get($"/api/lists/{t.ProjectKey}/report.pdf?from=2026-01-01&to=2026-02-01"))),
        ("ListsController.CreateList", Rows(false, t => Post("/api/lists", new { key = t.ProjectKey + "X", name = "made" })) with { RefusesKey = true }),
        ("ListsController.PatchList", Lookup(t => Patch($"/api/lists/{t.ProjectKey}", new { name = "renamed" }))),
        // For the owner these are a no-op 200 and a 409 on the only owner, so neither takes a row away.
        ("ListsController.PutMember", Lookup(t => Put($"/api/lists/{t.ProjectKey}/members/{t.PersonId}", new { role = "owner" }))),
        ("ListsController.DeleteMember", Lookup(t => Delete($"/api/lists/{t.ProjectKey}/members/{t.PersonId}"))),
        // A member lets a key of their own in. The probe names a key nobody owns: a member reads a 400 that says why, never a 404 or a 403, and everybody else reads the list as one nothing has.
        ("ListsController.PutAgent", Lookup(t => Put($"/api/lists/{t.ProjectKey}/agent", new { apiKeyId = Guid.NewGuid() }))),
        ("ListsController.DeleteAgent", Lookup(t => Delete($"/api/lists/{t.ProjectKey}/agent"))),
        // A todo is the one thing a list holds, and these are the routes that reach it: to a member they answer,
        // and to everybody else - an admin, a removed person, every key - the todo is a key nothing has. The
        // matrix's own issue probes name LLL-1, the list's seeded todo.
        ("ListsController.GetTodos", Lookup(t => Get($"/api/lists/{t.ProjectKey}/todos"))),
        ("ListsController.PutToday", Lookup(t => Put($"/api/lists/{t.ProjectKey}/today", new { }))),
        ("ListsController.AddTodo", Lookup(t => Post($"/api/lists/{t.ProjectKey}/todos", new { title = "a todo" }))),
        // The open todos the caller has: a person's own, a key's held ones and nothing else. Read as rows, so every caller is answered 200
        // and a caller who has none is answered the empty list - the same shape for the list and for one nothing has.
        ("TodosController.GetMine", Rows(false, t => Get("/api/todos/mine"))),
        ("TodosController.PutTodoInbox", Lookup(t => Put($"/api/todos/{t.Key}/inbox", new { }))),
        ("TodosController.PutTodoPlace", Lookup(t => Put($"/api/todos/{t.Key}/place", new { }))),
        ("TodosController.PutTodoState", Lookup(t => Put($"/api/todos/{t.Key}/state", new { state = "open" }))),
        // A body naming a person nobody is: a member reads 400 (not 404 or 403, so isMember's check passes), and
        // everybody else reads the todo as one nothing has, same as every other Lookup.
        ("TodosController.PostTodoHandoff", Lookup(t => Post($"/api/todos/{t.Key}/handoff", new { to = new { kind = "person", id = Guid.NewGuid() } }))),
        // A wait names a board ticket of the seed. To a member it answers the todo, a refusal or a 409 and never a 404; to everybody else the todo is one nothing has.
        ("TodoWaitsController.PutWait", Lookup(t => Put($"/api/todos/{t.Key}/waits/BBB-1", new { }))),
        ("TodoWaitsController.DeleteWait", Lookup(t => Delete($"/api/todos/{t.Key}/waits/BBB-1"))),
        // Answers 200 whoever asks, a refusal for each change in the body: to everybody who is not a member the todo is one nothing has.
        // So it is read as rows, held to the answer for a todo nothing has, and the sentence it refuses with holds no key.
        ("TodoChangesController.PostChanges", Rows(false, t => Post("/api/todos/changes", new { changes = new[] { new { id = Guid.Parse("5a1b7c52-0b4e-4d0e-9a53-6f4c1f6d2e11"), kind = "comment", todo = t.Key, body = "a comment" } } }))),
        // A session names the todos made in it, and a todo reads only to a member of its list. A person's own, Peck's alone, so a key is refused.
        // The seed made no session, so every caller is answered alike. Clock-out comes before clock-in on purpose: with nothing running it is a 409
        // for the list's probe and for the missing one's, where after a clock-in it would be a 200 and then a 409. A session id nothing holds is a 404
        // for the member too, so Get and Patch say so with MemberAnswersNotFound.
        ("MeWorkSessionsController.List", Rows(false, t => Get("/api/me/work-sessions?from=2026-01-01&to=2026-01-02")) with { RefusesKey = true }),
        ("MeWorkSessionsController.MonthTickets", Rows(false, t => Get("/api/me/work-sessions/tickets?month=2026-01")) with { RefusesKey = true }),
        ("MeWorkSessionsController.GetRunning", Rows(false, t => Get("/api/me/work-sessions/running")) with { RefusesKey = true }),
        ("MeWorkSessionsController.Get", Rows(false, t => Get($"/api/me/work-sessions/{Guid.Parse("5a1b7c52-0b4e-4d0e-9a53-6f4c1f6d2e12")}")) with { RefusesKey = true, MemberAnswersNotFound = true }),
        ("MeWorkSessionsController.ClockOut", Rows(false, t => Post("/api/me/work-sessions/clock-out", new { })) with { RefusesKey = true }),
        ("MeWorkSessionsController.ClockIn", Rows(false, t => Post("/api/me/work-sessions/clock-in", new { })) with { RefusesKey = true }),
        ("MeWorkSessionsController.Patch", Rows(false, t => Patch($"/api/me/work-sessions/{Guid.Parse("5a1b7c52-0b4e-4d0e-9a53-6f4c1f6d2e12")}", new { })) with { RefusesKey = true, MemberAnswersNotFound = true }),
        ("IssuesController.GetIssue", Lookup(t => Get($"/api/issues/{t.Key}"))),
        ("IssuesController.PatchIssue", Lookup(t => Patch($"/api/issues/{t.Key}", new { description = "patched" }))),
        ("IssueThreadController.GetComments", Lookup(t => Get($"/api/issues/{t.Key}/comments"))),
        ("IssueThreadController.AddComment", Lookup(t => Post($"/api/issues/{t.Key}/comments", new { body = "a comment" }))),
        ("IssueThreadController.GetEvents", Lookup(t => Get($"/api/issues/{t.Key}/events"))),
        ("IssueThreadController.PutCommentSent", Lookup(t => Put($"/api/issues/{t.Key}/comments/1/sent", new { }))),
        ("IssueTimeController.GetTime", Lookup(t => Get($"/api/issues/{t.Key}/time"))),
        ("AssigneeController.PutIssueAssignee", Lookup(t => Put($"/api/issues/{t.Key}/assignee", new { kind = (string?)null, id = (Guid?)null }))),
        ("IssueAttachmentsController.PostIssueAttachment", Lookup(t => new Req(HttpMethod.Post, $"/api/issues/{t.Key}/attachments", File: PngSignature))),
        ("AttachmentsController.GetAttachment", Lookup(t => Get($"/api/attachments/{t.AttachmentId}"))),
        ("ImagesController.GetImage", Lookup(t => Get($"/api/images/{t.AttachmentId}"))),
        ("IssuesController.DeleteIssue", Lookup(t => Delete($"/api/issues/{t.Key}")) with { Destructive = true, Last = true }),
        ("ListsController.DeleteList", Lookup(t => Delete($"/api/lists/{t.ProjectKey}")) with { Destructive = true, Last = true }),
        // Reads past the filters and carries no TakesLists: an admin's route, which a member is refused.
        ("ListsController.GetAllLists", Rows(false, t => Get("/api/lists/all")) with { AdminOnly = true, RefusesKey = true }),
        // The same for the two an admin cleans up with. The seeded list has a live owner and a live member, so
        // an admin who is not in it is answered 409 and nothing is destroyed.
        ("ListsController.HandListOver", Rows(false, t => Put($"/api/lists/all/{t.ProjectKey}/owner", new { key = t.ProjectKey, personId = t.PersonId })) with { AdminOnly = true, RefusesKey = true }),
        ("ListsController.DeleteListForAdmin", Rows(false, t => Send(HttpMethod.Delete, $"/api/lists/all/{t.ProjectKey}", new { key = t.ProjectKey })) with { AdminOnly = true, RefusesKey = true }),
    ];

    private const string GetAllLists = "ListsController.GetAllLists";
    private const string HandListOver = "ListsController.HandListOver";
    private const string DeleteListForAdmin = "ListsController.DeleteListForAdmin";

    /// <summary>
    /// The routes that an admin alone takes and that carry no <c>TakesLists</c>: each reads past the
    /// filters itself, and a member and a key are refused them with nothing of the list in the answer.
    /// </summary>
    private static readonly string[] AdminRoutes = [GetAllLists, HandListOver, DeleteListForAdmin];

    /// <summary>
    /// Every route that does not take a list, each for the same reason. A
    /// literal on purpose: see the class remarks.
    /// </summary>
    private static readonly string[] ListFree =
    [
        "ActivityController.GetActivity",
        "AmbitionsController.GetAmbitions",
        "AmbitionsController.GetChanges",
        "ReadinessController.Get",
        "ReadinessController.GetReadinessPdf",
        "ReadinessController.GetAreas",
        "ReadinessController.GetAreaPage",
        "AmbitionsController.GetProgress",
        "AmbitionsController.GetReport",
        "AmbitionsController.GetReportPdf",
        "AssigneeController.GetAssignees",
        "AttachmentsController.DeleteAttachment",
        "AttachmentsController.GetAttachments",
        "AttachmentsController.PostAttachment",
        "AttentionController.GetAttention",
        "BackupController.GetBackup",
        "BackupController.PostBackupRun",
        "SecondTriesController.PostSecondTries",
        "ServingBuildsController.Get",
        "BallotController.GetBallot",
        "WaitingController.GetWaiting",
        "BoardController.GetBoard",
        "BoardController.GetCards",
        "BoardHealthController.GetBoardHealth",
        "BroughtCurrentController.PutBroughtCurrent",
        "BuildCheckController.PutBuildCheck",
        "ChangelogController.GetChangelog",
        "ChangelogController.GetChangelogFile",
        "ChangelogFileController.GetChangelogFiles",
        "ChangelogFileController.PutChangelogFile",
        "ChatController.ConnectWorkspace",
        "ChatController.CreateRoom",
        "ChatController.GetChannels",
        "ChatController.GetDelivery",
        "ChatController.GetLinks",
        "ChatController.GetManifest",
        "ChatController.GetManifestChanges",
        "ChatController.GetRooms",
        "ChatController.GetWorkspaces",
        "ChatController.PatchRoom",
        "ChatController.PostTestMessage",
        "ChatController.PutAppToken",
        "ChatController.PutFilingEmoji",
        "ChatController.PutJoinPublicChannels",
        "ChatController.PutProjects",
        "ChatController.PutFilingColumn",
        "ChatController.PutTypeEmoji",
        "ChatController.RemoveAppToken",
        "ChatController.RemoveLink",
        "ChatController.RemoveRoom",
        "ChatController.RemoveWorkspace",
        "ChatController.ReplaceToken",
        "ChatReportSchedulesController.DeleteReportSchedule",
        "ChatReportSchedulesController.GetNextPost",
        "ChatReportSchedulesController.GetReportSchedules",
        "ChatReportSchedulesController.PostReport",
        "ChatFlowReportController.PostFlowReport",
        "ChatReadinessPostController.PostReadiness",
        "ChatFlowSchedulesController.PutFlowSchedule",
        "ChatFlowSchedulesController.DeleteFlowSchedule",
        "ChatFlowSchedulesController.GetNextFlowPost",
        "ChatFlowSchedulesController.GetFlowSchedules",
        "ChatReportSchedulesController.PutReportSchedule",
        "ChatReadinessSchedulesController.PutReadinessSchedule",
        "ChatReadinessSchedulesController.DeleteReadinessSchedule",
        "ChatReadinessSchedulesController.GetNextReadinessPost",
        "ChatReadinessSchedulesController.GetReadinessSchedules",
        "DiagnosticsController.GetProcess",
        "DiagnosticsController.GetRequests",
        "ConversationTurnsController.Next",
        "ConversationTurnsController.Pieces",
        "ConversationTurnsController.End",
        "ConversationsController.Start",
        "ConversationsController.List",
        "ConversationsController.Get",
        "ConversationsController.Events",
        "ConversationsController.Receipts",
        "ConversationsController.Send",
        "ConversationsController.Stop",
        "ConversationsController.Rename",
        "ConversationsController.Delete",
        "ConversationsController.Seen",
        "ConversationsController.Unseen",
        "ConversationsController.Runners",
        "ConversationTurnsController.Takeover",
        "ConversationTurnsController.Standing",
        "ConversationTurnsController.Returned",
        "ConversationTakeoverController.Take",
        "ConversationTakeoverController.Give",
        "ConversationTakeoverController.Offer",
        "DependencyFileController.GetDependencyFiles",
        "DependencyFileController.PutDependencyFile",
        "DreamShapeController.PostShape",
        "DreamWeaveController.PostWeave",
        "DreamsController.AddDream",
        "DreamsController.DeleteDream",
        "DreamsController.EditDream",
        "DreamsController.GetDreams",
        "GoToController.GetGoTo",
        "GooseActionsController.ListActions",
        "GooseController.GetRun",
        "GooseController.ListFindings",
        "GooseController.ListRuns",
        "GooseFindingBugController.PostBug",
        "PartsController.GetPart",
        "PartsController.PutPart",
        "PartsController.ListThreads",
        "PartsController.PatchThread",
        "PartsController.DeleteThread",
        "PartsController.AskForLook",
        "PartsController.ListPasses",
        "PartsController.ListLooks",
        "PartsController.ListActions",
        "PartsController.PutLevel",
        "PartProposalsController.List",
        "PartProposalsController.Press",
        "PartProposalsController.Undo",
        "PartPassesController.GetPass",
        "PartPassesController.Next",
        "PartPassesController.End",
        "ImportController.Import",
        "ImportController.Preview",
        "ImportController.PreviewText",
        "IssueBrainstormController.GetBrainstorm",
        "IssueBudgetController.GetIssueBudget",
        "IssueBudgetController.PatchIssueBudget",
        "IssueCapabilitiesController.DeleteCapability",
        "IssueCapabilitiesController.GetCapabilities",
        "IssueCapabilitiesController.GetVerdicts",
        "IssueCapabilitiesController.PatchCapability",
        "IssueCapabilitiesController.PostCapability",
        "IssueCapabilitiesController.PostVerdict",
        "IssueCapabilitiesController.PutOrder",
        "CapabilitiesController.DeleteCapability",
        "CapabilitiesController.GetEvents",
        "CapabilitiesController.GetVerdicts",
        "CapabilitiesController.PatchCapability",
        "CapabilitiesController.PostVerdict",
        "ProjectCapabilitiesController.GetCapabilities",
        "ProjectCapabilitiesController.PostCapability",
        "AreasController.DeleteArea",
        "AreasController.DeleteGoal",
        "AreasController.DeleteNote",
        "AreasController.DeleteShape",
        "AreasController.GetAreas",
        "AreasController.GetEvents",
        "AreasController.PatchArea",
        "AreasController.PostArea",
        "AreasController.PostShape",
        "AreasController.PutGoal",
        "AreasController.PutGoals",
        "AreasController.PutNote",
        "AreasController.PutOrder",
        "AreaSlotController.PostSlot",
        "AreaNumbersController.DeleteNumbers",
        "AreaNumbersController.GetNumbers",
        "AreaNumbersController.PostNumbers",
        "AreaNumbersController.PutNumber",
        "IssueChangeDecisionController.PostDecision",
        "IssueSplitWriteController.PostSplit",
        "IssueSplitSeenController.PostSeen",
        "IssueSplitRequestController.PutSplitRequest",
        "IssueSplitRequestController.DeleteSplitRequest",
        "IssueSplitRequestController.PostSplitDeclined",
        "IssueChangesController.GetChanges",
        "IssueChangesController.PostOutcome",
        "IssueClaimController.Heartbeat",
        "IssueClaimController.ReleaseClaim",
        "IssueClaimController.TakeClaim",
        "IssueContributionController.PutIssueContribution",
        "IssueDangerousController.PutIssueDangerous",
        "IssueDependenciesController.AddDependency",
        "IssueDependenciesController.RemoveDependency",
        "IssueDreamsController.GetIssueDreams",
        "IssueDesignController.PutIssueDesign",
        "IssueTrunkFixController.PutIssueTrunkFix",
        "IssueDesignController.PostIssueDesigned",
        "IssueDreamsController.PutIssueDreams",
        "IssueExpediteController.PutIssueExpedite",
        "IssueExpediteController.PutIssuePriority",
        "IssueHumanNoteController.PutIssueHumanNote",
        "IssueHumanWorkController.PutIssueHumanWork",
        "IssueLocalModelController.PutIssueLocalModel",
        "IssueLookAgainController.PutIssueLookAgain",
        "IssueMessagesController.Deliver",
        "IssueNoCodeController.PutIssueNoCode",
        "IssueOnePrController.PutIssueOnePr",
        "IssuePassesController.GetPasses",
        "IssuePlaybookController.PatchIssuePlaybook",
        "IssuePicksController.PatchIssuePicks",
        "IssuePreApprovalController.PutIssueExpress",
        "IssuePreApprovalController.PutIssuePreApproval",
        "IssueReleaseNoteController.PutIssueReleaseNote",
        "IssueRemandController.Remand",
        "IssueRunnerOmissionsController.DeleteOmittedRunner",
        "IssueRunnerOmissionsController.PutOmittedRunner",
        "IssueRunnerTagsController.PutIssueRunnerTags",
        "IssueScreeningController.GetScreening",
        "IssueShapingController.GetShaping",
        "IssueServesController.GetServes",
        "IssueServesController.PutServes",
        "IssueSplitController.GetSplit",
        "IssueStallController.PutHold",
        "IssueStallController.PutStall",
        "IssueStopgapController.PutIssueStopgap",
        "IssueTitleLevelController.PutIssueTitleLevel",
        "IssueWaitingPullRequestController.DeleteWaitingPullRequest",
        "IssueWaitingPullRequestController.PutWaitingPullRequest",
        "IssueWipLimitController.PatchIssueWipLimit",
        "IssueWorkLogController.GetWorkLog",
        "IssueWorkLogController.PostEntry",
        "IssuesController.BulkEdit",
        "IssuesController.CreateIssue",
        "IssuesController.MoveIssue",
        "IssuesController.SearchIssues",
        "LandingController.PutLanding",
        "LocalModelsController.CreateLocalModel",
        "LocalModelsController.DeleteLocalModel",
        "LocalModelsController.GetLocalModels",
        "MeChatController.ConfirmLink",
        "MeChatController.DeleteLink",
        "MeChatController.Get",
        "MeChatController.GetMembers",
        "MeChatController.GetSuggestion",
        "MeChatController.PostLink",
        "MeChatController.PutLink",
        "MeController.GetMe",
        "MeClockController.PutClock",
        "MeWorkSessionsController.Add",
        "MeWorkSessionsController.AddEntry",
        "MeWorkSessionsController.Delete",
        "MeWorkSessionsController.DeleteEntry",
        "MeWorkSessionsController.MonthCsv",
        "MeWorkSessionsController.PatchEntry",
        "MeWorkSessionsController.PutRounding",
        "MeAwayController.DeleteAway",
        "MeAwayController.PutAway",
        "MeHomeController.PutHome",
        "MeReadinessViewsController.DeleteView",
        "MeReadinessViewsController.GetViews",
        "MeReadinessViewsController.PatchView",
        "MeReadinessViewsController.PostView",
        "MeReadinessViewsController.PutOpens",
        "MeVisitController.PutAmbitions",
        "MeVisitController.PutReadiness",
        "MergeCheckController.PutMergeCheck",
        "HolidaysController.GetHolidays",
        "HolidaysController.PatchHolidays",
        "PeckController.GetPeck",
        "PitchesController.AddPitch",
        "PitchesController.AddPitchBatch",
        "PitchesController.GetPitch",
        "PitchesController.GetPitches",
        "PitchesController.GetPitchSources",
        "PitchVerdictsController.PostVerdict",
        "PitchVerdictsController.PostVerdictBatch",
        "PlanController.GetIssuePlan",
        "PlanController.GetPlan",
        "PlaybookFileController.GetPlaybookFiles",
        "PlaybookFileController.PutPlaybookFile",
        "PlaybookProposalsController.ApproveAll",
        "PlaybookProposalsController.GetProposal",
        "PlaybookProposalsController.GetProposals",
        "PlaybookProposalsController.RejectAll",
        "PlaybookProposalsController.SubmitProposal",
        "PlaybooksController.CreatePlaybook",
        "PlaybooksController.DeletePlaybook",
        "PlaybooksController.GetPlaybooks",
        "PlaybooksController.PatchPlaybook",
        "ProjectReportNoteController.GetReportNote",
        "ProjectReportNoteController.PutReportNote",
        "ProjectLadderController.GetHistory",
        "ProjectLadderController.GetLadder",
        "ProjectLadderController.PutLadder",
        "LadderProposalsController.ProposeLadder",
        "LadderProposalsController.GetProposals",
        "LadderProposalsController.GetProposal",
        "LadderProposalsController.ApproveProposal",
        "LadderProposalsController.RejectProposal",
        "ProjectKnownFailuresController.GetKnownFailures",
        "ProjectKnownFailuresController.PostKnownFailure",
        "ProjectKnownFailuresController.RetireKnownFailure",
        "ProjectsController.ClaimProject",
        "ProjectsController.CreateProject",
        "ProjectsController.DeleteLogo",
        "ProjectsController.DeleteMember",
        "ProjectsController.DeleteProject",
        "ProjectsController.GetFeeds",
        "ProjectsController.GetScreenings",
        "ProjectsController.GetLogo",
        "ProjectsController.GetMembers",
        "ProjectsController.GetProjects",
        "ProjectsController.GetRepositories",
        "ProjectsController.PatchProject",
        "ProjectsController.PostReflect",
        "ProjectsController.PutAllowsUnsignedCommits",
        "ProjectsController.PutFilesSecondTryTickets",
        "ProjectsController.PutDecisionsLimit",
        "ProjectsController.PutQuestionClock",
        "ProjectsController.PutBindsTracker",
        "ProjectsController.PutCheckApprovesMerge",
        "ProjectsController.PutFilesContributions",
        "ProjectsController.PutKeysPickModels",
        "ProjectsController.PutLanding",
        "ProjectsController.PutLogo",
        "ProjectsController.PutMember",
        "ProjectsController.PutNoCodeCloses",
        "ProjectsController.PutOnePrPolicy",
        "ProjectsController.PutPlaybooksSource",
        "ProjectsController.PutPriority",
        "ProjectsController.PutReflection",
        "ProjectsController.PutFeed",
        "ProjectsController.PutScreening",
        "ProjectsController.PutShaping",
        "ProjectsController.PutClimbs",
        "ProjectsController.PutAgentAllowance",
        "ProjectsController.PutRepositories",
        "ProjectsController.PutRunnerTags",
        "ProjectsController.PutRunnersWorkContributions",
        "ProjectsController.PutStoriesOnEpics",
        "PullRequestStateController.PutPullRequestState",
        "QuestionClockController.PutQuestionClock",
        "QuestionLevelController.PutQuestionLevel",
        "QuestionOverturnController.Overturn",
        "QuestionPromoteController.Promote",
        "QuestionsController.GetIssueQuestions",
        "QuestionsController.GetQuestions",
        "ReportsController.GetActivityReport",
        "ReportsController.GetChangelogReport",
        "ReportsController.GetConsumption",
        "ReportsController.GetConsumptionCsv",
        "ReportsController.GetCumulativeFlow",
        "ReportsController.GetDecisions",
        "ReportsController.GetFlow",
        "ReportsController.GetRework",
        "ReportsController.GetTimeline",
        "ReportsController.GetVelocity",
        "RunnerController.Download",
        "RunnerController.Get",
        "RunnersController.CreateRunner",
        "RunnersController.DeleteRunnerOrder",
        "RunnersController.DeleteRunnerSessionOrder",
        "RunnersController.DeleteRunnerSessionPause",
        "RunnersController.EndSession",
        "RunnersController.GetRunner",
        "RunnersController.GetRunnerFailures",
        "RunnersController.GetRunnerStates",
        "RunnersController.GetRunners",
        "RunnersController.GiveBack",
        "RunnersController.Heartbeat",
        "RunnersController.PatchRunner",
        "RunnersController.PatchRunnerSession",
        "RunnersController.PauseAll",
        "RunnersController.PostRunnerOrder",
        "RunnersController.PostRunnerSessionOrder",
        "RunnersController.PutConversations",
        "RunnersController.PutRefusedModels",
        "RunnersController.RevokeRunner",
        "RunnersController.RotateRunner",
        "RunnersController.SessionHeartbeat",
        "RunnersController.SetRunnerOwner",
        "RunnersController.StopAll",
        "RunnersController.SuggestRunnerName",
        "ScopesController.GetScope",
        "ScopesController.GetScopes",
        "ScopesController.PutScope",
        "SearchController.GetSearch",
        "SearchController.GetSearchCsv",
        "SettingsController.GetClaudeToken",
        "SettingsController.GetCredential",
        "SettingsController.GetHatchSettings",
        "SettingsController.PutHatchSettings",
        "StatusesController.CreateStatus",
        "StatusesController.DeleteStatus",
        "StatusesController.GetStatuses",
        "StatusesController.PatchStatus",
        "StatusesController.PutAgentFiles",
        "StatusesController.PutExpressSkips",
        "StatusesController.PutImplementation",
        "StatusesController.PutMergesPullRequest",
        "StatusesController.PutParentPulls",
        "StatusesController.PutProtected",
        "StatusesController.PutRunnerTags",
        "TrainsController.Get",
        "TrainsController.SetAside",
        "TrainsController.PutBack",
        "TrainsController.PutDriver",
        "TrainsController.ClearDriver",
        "TrainsController.Restart",
        "TrainsController.RestartHeard",
        "TrunkBuildBugController.PostBug",
        "TrunkBuildController.GetTrunkBuilds",
        "TrunkBuildController.PutTrunkBuild",
        "UtilizationController.Get",
        "VerdictsController.PostVerdict",
        "WipController.GetWip",
        "WipController.PutWip",
        "WipReportController.GetWipReport",
        "TimeSplitController.GetTimeSplit",
        "TimeSplitController.GetWeeks",
        "WorkController.ClosedWork",
        "WorkController.GetFinishedPullRequests",
        "WorkController.GetNextWork",
        "WorkController.GetQueue",
        "WorkController.GetReview",
        "WorkController.GetWork",
        "WorkController.HopWork",
        "WorkController.LandedWork",
        "WorkController.MergedWork",
        "WorkController.PushbackWork",
        "WorkController.EmptiedWork",
        "WorkController.VerdictWork",
        "WorkLogController.GetByPlaybook",
        "WorkLogController.GetHistory",
        "WorkLogController.GetSessions",
    ];

    /// <summary>
    /// Routes whose probes are not sent, each with the ticket that fixes it: a
    /// read that steps past the query filters shows the list until then. A route
    /// here must be a real action on neither list's behalf - the build fails on
    /// one that is gone, and on one with no ticket.
    /// </summary>
    private static readonly (string Route, string Ticket)[] KnownLeaks =
    [];

    /// <summary>
    /// A new route fails the build until it is classified. The failure names it
    /// and says which list asks the question: does it take a list?
    /// </summary>
    [Fact]
    public void EveryHatchActionIsOnExactlyOneList()
    {
        var actual = HatchActions().Keys.ToHashSet();
        var taking = ListTaking.Select(p => p.Name).ToList();
        var free = ListFree.ToList();
        var problems = new List<string>();

        foreach (var name in taking.Concat(free).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).Order())
            problems.Add($"{name} is listed more than once - a route is on one list, once");

        foreach (var name in actual.Except(taking).Except(free).Order())
            problems.Add($"{name} is on neither list - does it take a list? Add a probe to ListTaking, or the name to ListFree ({NoRouteTakesAListYet} is the reason for every name there today)");

        foreach (var name in taking.Intersect(free).Order())
            problems.Add($"{name} is on both lists - it either takes a list or it does not");

        foreach (var name in taking.Concat(free).Distinct().Except(actual).Order())
            problems.Add($"{name} is listed and is not a Hatch action - it was renamed or removed");

        foreach (var (name, probe) in ListTaking)
            if (probe.Builds.Length == 0) problems.Add($"{name} has no request to send");

        foreach (var (route, ticket) in KnownLeaks)
        {
            if (!actual.Contains(route)) problems.Add($"{route} is a known leak and is not a Hatch action - it was renamed or removed");
            if (string.IsNullOrWhiteSpace(ticket)) problems.Add($"{route} is a known leak and names no ticket");
            if (!ProjectBearing.Any(p => p.Name == route)) problems.Add($"{route} is a known leak and has no probe in ProjectBearing to skip");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // ---- The matrix ----

    [SkippableTheory(Timeout = CaseTimeoutMs)]
    [InlineData("member person")]
    [InlineData("admin person")]
    [InlineData("member key")]
    public async Task EveryRoute_ReadsTheListAsAbsent_ToEveryKindOfCaller(string caller)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the wall, the scope and the filters run on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        var member = await host.AddPersonAsync("list owner", PersonRole.User);
        var admin = await host.AddPersonAsync("list admin", PersonRole.Admin);
        await host.MakeOwnerOfListAsync(member);

        var isKey = caller == "member key";
        var owner = caller == "admin person" ? admin : member;
        using var client = isKey
            ? await host.AsKeyAsync(await host.MintKeyLetIntoListAsync("list-matrix", member))
            : await host.AsPersonAsync(owner);

        var acceptsKey = HatchActions();
        var leaks = KnownLeaks.Select(l => l.Route).ToHashSet();
        var onList = ListTarget(host, owner);
        var missing = MissingTarget(host, owner);
        var failures = new List<string>();

        async Task<(HttpStatusCode Status, string Body)> SendAsync(string phase, Req req)
        {
            using var message = new HttpRequestMessage(req.Method, req.Path);
            if (req.Json is not null) message.Content = new StringContent(req.Json, Encoding.UTF8, "application/json");
            if (req.Raw is not null) message.Content = new ByteArrayContent(req.Raw);
            if (req.File is not null) message.Content = new MultipartFormDataContent { { new ByteArrayContent(req.File), "file", "probe.png" } };

            using var response = await deadline.BoundAsync(phase, () => client.SendAsync(message));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        bool Refused(string name, Probe probe) =>
            probe.RefusesPerson ? !isKey
            : isKey ? !acceptsKey[name] || probe.RefusesKey
            : probe.AdminOnly && owner.Role != PersonRole.Admin;

        string Say(string name, Req req, HttpStatusCode status) => $"{caller}: {name} {req.Method} {req.Path} answered {(int)status}";

        // The routes that take a list answer its member, so they are asked in the test below; here is every
        // route that does not, and each of those must read the list as absent.
        var taking = ListTaking.Select(p => p.Name).ToHashSet();
        var probes = ProjectBearing.Where(p => !leaks.Contains(p.Name) && !taking.Contains(p.Name)).ToList();

        // A lookup of the list or its issue, held to what an id nothing has
        // answers.
        foreach (var (name, probe) in probes.Where(p => p.Probe.Kind == Kind.Lookup))
        {
            var build = probe.Builds[0];
            var gone = build(missing);
            var (goneStatus, _) = await SendAsync($"{name} (nonexistent)", gone);

            var req = build(onList);
            var (status, _) = await SendAsync($"{name} (list)", req);

            if (Refused(name, probe))
            {
                if (status != HttpStatusCode.Forbidden || goneStatus != HttpStatusCode.Forbidden)
                    failures.Add($"{Say(name, req, status)}, and {(int)goneStatus} for an id nothing has - this caller is refused before scope is read, so both should be 403");
                continue;
            }

            if (status != goneStatus)
                failures.Add($"{Say(name, req, status)} for the list, but {(int)goneStatus} for one nothing has - they must read the same");
            else if ((int)status is >= 200 and < 300)
                failures.Add($"{Say(name, req, status)} for the list - a list answered as though it were there");
            else if (status == HttpStatusCode.Forbidden)
                failures.Add($"{Say(name, req, status)} for the list - a 403 says the list exists");
        }

        // A list read: nothing of the list in the body.
        foreach (var (name, probe) in probes.Where(p => p.Probe.Kind == Kind.List))
        {
            for (var i = 0; i < probe.Builds.Length; i++)
            {
                // The unbound remote first: a write is held to what it answers.
                (HttpStatusCode Status, string Body)? unbound = null;
                if (probe.LikeUnbound)
                    unbound = await SendAsync($"{name} (unbound)", probe.Builds[i](missing));

                var req = probe.Builds[i](onList);
                var (status, body) = await SendAsync($"{name} (list {i})", req);

                if (unbound is { } gone)
                {
                    if ((int)gone.Status >= 500) failures.Add($"{caller}: {name} answered {(int)gone.Status} for a remote nothing binds - a server error");
                    if (status != gone.Status)
                        failures.Add($"{Say(name, req, status)} for the list's remote, but {(int)gone.Status} for one nothing binds - they must read the same");
                    else
                    {
                        var listShape = BodyShape(body);
                        var unboundShape = BodyShape(gone.Body);
                        if (!listShape.SequenceEqual(unboundShape))
                            failures.Add($"{Say(name, req, status)} for the list's remote, with a body shaped [{string.Join(", ", listShape)}] where an unbound remote's is [{string.Join(", ", unboundShape)}]");
                    }
                }

                if ((int)status >= 500) failures.Add($"{Say(name, req, status)} - a list read is a server error");
                if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal))
                    failures.Add($"{Say(name, req, status)} and its body holds {WalledHost.ListMarker}");
                if (ListKeyAsAWord.IsMatch(body))
                    failures.Add($"{Say(name, req, status)} and its body holds the list's key");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The routes that carry <c>TakesLists</c> are exactly the ones probed in
    /// <see cref="ListTaking"/>: a route that is let through to lists without a
    /// probe, or probed without being let through, fails here and names itself.
    /// </summary>
    [Fact]
    public void TheActionsThatTakeLists_AreExactlyThoseInListTaking()
    {
        var carrying = typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0)
                .Where(m => m.IsDefined(typeof(TakesListsAttribute), true) || t.IsDefined(typeof(TakesListsAttribute), true))
                .Select(m => $"{t.Name}.{m.Name}"))
            .Order()
            .ToList();

        // The admin routes are probed here but carry no TakesLists on purpose: they are let through to
        // nothing, and read the list themselves, for an admin alone.
        Assert.Equal(ListTaking.Select(p => p.Name).Where(n => !AdminRoutes.Contains(n)).Order().ToList(), carrying);
    }

    /// <summary>
    /// The routes that read the todos a key holds, and so carry <c>TakesHeldTodos</c>: a key that was let into a list sees a todo it has
    /// through these and no others. Spelled out here so that a route gains the marker, and so shows a key its todos, only by being added.
    /// </summary>
    private static readonly string[] HeldTodoRoutes =
    [
        "AttachmentsController.GetAttachment",
        "ImagesController.GetImage",
        "IssuesController.GetIssue",
        "IssueThreadController.AddComment",
        "IssueThreadController.GetComments",
        "IssueThreadController.GetEvents",
        "TodoChangesController.PostChanges",
        "TodosController.GetMine",
    ];

    /// <summary>
    /// The actions that carry <c>TakesHeldTodos</c> are exactly <see cref="HeldTodoRoutes"/>, and each also takes lists - the marker
    /// fills the held set for a key and lets a person through as before. The board's reads and the dispatcher carry neither, which is
    /// what keeps a key's todo out of every one of them.
    /// </summary>
    [Fact]
    public void TheActionsThatTakeHeldTodos_AreExactlyTheRoutesAKeyReadsATodoThrough()
    {
        var carrying = typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0)
                .Where(m => m.IsDefined(typeof(TakesHeldTodosAttribute), true) || t.IsDefined(typeof(TakesHeldTodosAttribute), true))
                .Select(m => (Name: $"{t.Name}.{m.Name}", AlsoTakesLists: m.IsDefined(typeof(TakesListsAttribute), true) || t.IsDefined(typeof(TakesListsAttribute), true))))
            .OrderBy(r => r.Name, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(HeldTodoRoutes.Order(StringComparer.Ordinal).ToList(), carrying.Select(r => r.Name).ToList());
        Assert.All(carrying, r => Assert.True(r.AlsoTakesLists, $"{r.Name} takes held todos and not lists - a person would read nothing"));
    }

    /// <summary>
    /// The routes that take a list, asked five ways. The owner's request reaches
    /// the list: neither a 404 nor a 403, and the delete is a 409 because the
    /// seeded list holds an issue. An admin who is not a member, and a key, are
    /// answered exactly what a key no list has is answered - the status and the
    /// shape of the body - and the list's text and key are in none of it.
    /// A plain member reads the list and is refused every write with a 403, and a
    /// person who was added and then taken off is answered as a stranger is.
    /// </summary>
    [SkippableTheory(Timeout = CaseTimeoutMs)]
    [InlineData("member person")]
    [InlineData("admin person")]
    [InlineData("member key")]
    [InlineData("plain member")]
    [InlineData("removed person")]
    public async Task TheRoutesThatTakeLists_ReachTheMembersList_AndNoOnesElse(string caller)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the wall, the scope and the filters run on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        var member = await host.AddPersonAsync("list owner", PersonRole.User);
        var admin = await host.AddPersonAsync("list admin", PersonRole.Admin);
        var other = await host.AddPersonAsync("list reader", PersonRole.User);
        await host.MakeOwnerOfListAsync(member);

        var isKey = caller == "member key";
        var isMember = caller == "member person";
        var isPlain = caller == "plain member";
        var person = caller switch { "admin person" => admin, "plain member" or "removed person" => other, _ => member };

        if (isPlain) await host.MakeMemberOfListAsync(other);

        if (caller == "removed person")
        {
            // Added and then taken off through the owner's own calls, as a person would.
            using var owner = await host.AsPersonAsync(member);
            using var added = await deadline.BoundAsync("adding the person", () => owner.PutAsync(
                $"/api/lists/{ListKey}/members/{other.Id}", new StringContent("{\"role\":\"member\"}", Encoding.UTF8, "application/json")));
            Assert.True(added.StatusCode == HttpStatusCode.OK, $"PUT member answered {(int)added.StatusCode}");
            using var taken = await deadline.BoundAsync("taking the person off", () => owner.DeleteAsync($"/api/lists/{ListKey}/members/{other.Id}"));
            Assert.True(taken.StatusCode == HttpStatusCode.OK, $"DELETE member answered {(int)taken.StatusCode}");
        }

        using var client = isKey
            ? await host.AsKeyAsync(await host.MintKeyLetIntoListAsync("list-takes", member))
            : await host.AsPersonAsync(person);

        var onList = ListTarget(host, person);
        var missing = MissingTarget(host, person);
        var failures = new List<string>();

        async Task<(HttpStatusCode Status, string Body)> SendAsync(string phase, Req req)
        {
            using var message = new HttpRequestMessage(req.Method, req.Path);
            if (req.Json is not null) message.Content = new StringContent(req.Json, Encoding.UTF8, "application/json");
            if (req.File is not null) message.Content = new MultipartFormDataContent { { new ByteArrayContent(req.File), "file", "probe.png" } };

            using var response = await deadline.BoundAsync(phase, () => client.SendAsync(message));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        // Deletes last, as the matrix does: a delete takes the rows the others read. The read of every
        // list goes first, since a create probe by an admin makes lists of the admin's own, and the
        // answer is held to the one list the seed made.
        foreach (var (name, probe) in ListTaking.OrderBy(p => p.Name != GetAllLists).ThenBy(p => p.Probe.Destructive || p.Probe.Last))
        {
            var req = probe.Builds[0](onList);
            var (status, body) = await SendAsync($"{name} (list)", req);
            var (goneStatus, goneBody) = await SendAsync($"{name} (nonexistent)", probe.Builds[0](missing));
            var said = $"{caller}: {name} {req.Method} {req.Path} answered {(int)status}";

            // The one route that says a list exists, to an admin: the opposite of every check below.
            if (AdminRoutes.Contains(name))
            {
                if (isKey)
                {
                    if (status != HttpStatusCode.Forbidden || !body.Contains("key_not_accepted", StringComparison.Ordinal))
                        failures.Add($"{said} - a key is refused key_not_accepted");
                }
                else if (caller != "admin person")
                {
                    if (status != HttpStatusCode.Forbidden || !body.Contains("not_admin", StringComparison.Ordinal))
                        failures.Add($"{said} - a person who is not an admin is refused not_admin");
                    if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal) || ListKeyAsAWord.IsMatch(body))
                        failures.Add($"{said} and its refusal holds the list's text or key");
                }
                else if (name != GetAllLists)
                {
                    // The seeded list has a live owner, so the admin who is not in it is refused and nothing
                    // is changed or destroyed; a key no list has is answered 404. No answer holds the list's text.
                    if (status != HttpStatusCode.Conflict)
                        failures.Add($"{said} - an admin who is not a member is refused 409, since the list has a live owner");
                    if (goneStatus != HttpStatusCode.NotFound)
                        failures.Add($"{said} for the list, but {(int)goneStatus} for a key no list has - that is a 404");
                    if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal) || goneBody.Contains(WalledHost.ListMarker, StringComparison.Ordinal))
                        failures.Add($"{said} and an answer holds the list's text");
                }
                else
                {
                    if (status != HttpStatusCode.OK)
                    {
                        failures.Add($"{said} - an admin is answered 200");
                        continue;
                    }

                    using var doc = System.Text.Json.JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    if (root.ValueKind != System.Text.Json.JsonValueKind.Array || root.GetArrayLength() != 1)
                    {
                        failures.Add($"{said} - the body is an array of the one list: {body}");
                        continue;
                    }

                    var row = root[0];
                    var props = row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
                    string[] expected = ["createdAt", "hasLiveOwner", "key", "members", "name"];
                    if (!props.SequenceEqual(expected))
                        failures.Add($"{said} - the list's properties are [{string.Join(", ", props)}], and only [{string.Join(", ", expected)}] may leave");
                    if (row.GetProperty("key").GetString() != ListKey) failures.Add($"{said} - the key is {ListKey}");
                    if (row.GetProperty("name").GetString() != "L") failures.Add($"{said} - the name is L");
                    if (row.GetProperty("members").GetArrayLength() != 1 || row.GetProperty("members")[0].GetProperty("role").GetString() != "owner")
                        failures.Add($"{said} - the owner is listed");
                    if (!row.GetProperty("hasLiveOwner").GetBoolean()) failures.Add($"{said} - the list has a live owner");
                    if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal))
                        failures.Add($"{said} and its body holds the list's text");
                }

                continue;
            }

            if (isMember)
            {
                if (status is HttpStatusCode.Forbidden || (status is HttpStatusCode.NotFound && !probe.MemberAnswersNotFound))
                    failures.Add($"{said} - the member's own list must be reached");
                if (name == "ListsController.DeleteList" && status != HttpStatusCode.Conflict)
                    failures.Add($"{said} - the seeded list holds an issue, so a delete is a 409");
                if (name == "ListsController.GetLists" && !ListKeyAsAWord.IsMatch(body))
                    failures.Add($"{said} - the member's own list is missing from the answer");
                if (name == "ListsController.GetList" && !ListKeyAsAWord.IsMatch(body))
                    failures.Add($"{said} - the list's key is missing from the answer");
                continue;
            }

            if (isPlain)
            {
                // A plain member reads the list and its members, and every write is theirs to be refused.
                if (name is "ListsController.GetLists" or "ListsController.GetList")
                {
                    if (status != HttpStatusCode.OK) failures.Add($"{said} - a plain member reads the list");
                    else if (!ListKeyAsAWord.IsMatch(body)) failures.Add($"{said} - the list's key is missing from the answer");
                }
                else if (name is "ListsController.PatchList" or "ListsController.DeleteList" or "ListsController.PutMember" or "ListsController.DeleteMember")
                {
                    if (status != HttpStatusCode.Forbidden) failures.Add($"{said} - a plain member may not change the list or who is on it: 403");
                    else if (string.IsNullOrWhiteSpace(body)) failures.Add($"{said} - a 403 says why in a sentence");
                }

                continue;
            }

            if (status != goneStatus)
                failures.Add($"{said} for the list, but {(int)goneStatus} for one nothing has - they must read the same");
            else if (!BodyShape(body).SequenceEqual(BodyShape(goneBody)))
                failures.Add($"{said} for the list, with a body shaped [{string.Join(", ", BodyShape(body))}] where a missing one's is [{string.Join(", ", BodyShape(goneBody))}]");

            if (probe.Kind == Kind.Lookup && status != HttpStatusCode.NotFound)
                failures.Add($"{said} - a list that is not theirs must read as one nothing has: 404");
            if (name == "ListsController.GetLists" && (status != HttpStatusCode.OK || BodyShape(body).Count != 0))
                failures.Add($"{said} - a caller with no lists is answered an empty list");
            if (name == "ListsController.CreateList" && isKey && status != HttpStatusCode.Forbidden)
                failures.Add($"{said} - a key is refused a list");
            if (body.Contains(WalledHost.ListMarker, StringComparison.Ordinal) || ListKeyAsAWord.IsMatch(body))
                failures.Add($"{said} and its body holds the list's text or key");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The control: an admin whose scope is everything reads a board's issue and
    /// not the list's, and the project list holds no list. Without it every 404
    /// above could be a list nobody put there.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnUnboundedAdmin_ReadsABoardsIssue_AndNotTheLists()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);
        var admin = await host.AddPersonAsync("list admin", PersonRole.Admin);
        using var client = await host.AsPersonAsync(admin);

        using var board = await deadline.BoundAsync("a board's issue", () => client.GetAsync("/api/issues/BBB-1"));
        var boardBody = await board.Content.ReadAsStringAsync();
        Assert.True(board.StatusCode == HttpStatusCode.OK, $"GET /api/issues/BBB-1 answered {(int)board.StatusCode}");
        Assert.Contains(WalledHost.HiddenMarker, boardBody);

        using var list = await deadline.BoundAsync("the list's issue", () => client.GetAsync($"/api/issues/{ListKey}-1"));
        Assert.True(list.StatusCode == HttpStatusCode.NotFound, $"GET /api/issues/{ListKey}-1 answered {(int)list.StatusCode}");

        using var projects = await deadline.BoundAsync("the project list", () => client.GetAsync("/api/projects"));
        var projectsBody = await projects.Content.ReadAsStringAsync();
        Assert.True(projects.StatusCode == HttpStatusCode.OK, $"GET /api/projects answered {(int)projects.StatusCode}");
        Assert.DoesNotMatch(ListKeyAsAWord, projectsBody);
    }

    /// <summary>What a request about the list names, built from the seed.</summary>
    private static Target ListTarget(WalledHost host, WalledPerson person)
    {
        var ids = host.Ids;
        var seed = host.Seed;

        // The list has no build row, so its trunk build is an id nothing has.
        return new(
            ListKey, seed.List.Project, seed.List.Dream, ids.PlaybookList, ids.ProposalsList, 999_999, seed.List.Finding,
            ScopeSeed.CanonicalList, ids.Todo, ids.Done, person.Id, ids.ChatWorkspaceId, ids.ChatRoomId, ids.ChatRoomOnlyList, seed.List.Attachment);
    }

    /// <summary>What a request about an id nothing has names.</summary>
    private static Target MissingTarget(WalledHost host, WalledPerson person)
    {
        var ids = host.Ids;

        return new("ZZZ", 999_999, 999_999, 999_999, [999_999], 999_999, 999_999, "host/zzz", ids.Todo, ids.Done, person.Id, ids.ChatWorkspaceId, ids.ChatRoomId, 999_999);
    }
}
