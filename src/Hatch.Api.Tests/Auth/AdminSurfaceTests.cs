using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Reflection;

namespace Hatch.Api.Tests.Auth;

/// <summary>
/// The audit, made executable. Which role each verb asks for is a
/// judgement about this house rather than a rule a compiler can derive, so it
/// is written down once - here - and the test is that the code agrees with it.
///
/// It exists because the failure mode is silence. A new endpoint added to
/// PeopleController next year is unguarded by default, which is the correct
/// default (see RequireRoleAttribute on why this is opt-in) and also the
/// reason nobody would notice. This turns "I did not think about it" into a
/// red build with the action's name in it, and the fix is to think about it and
/// then edit one of the two lists below.
///
/// The shape of the judgement, for whoever is editing those lists:
///
/// - **Changing who may do what is guarded.** Creating a person, setting a
///   role, minting an invite or revoking a session - guarded. The routes that
///   let a device become someone at all - redeem, verify, me, sign-out - stay
///   open, because the wall's own allow-list depends on them.
/// - **Reads stay open, with one exception.** The exception is an inventory of
///   credentials: the session list (AuthController.ListGrants,
///   PeopleController.GetSessions).
/// - **Two levels, and the level is not a judgement per action.** Everything
///   under Modules/Hatch asks for User, with `AcceptKey = true` except the
///   person-only routes named in <c>PersonOnly</c>; everything else that is
///   guarded asks for Admin, except the People reads, which ask for User so
///   that a Pending person - who is let into nothing - sees no names either.
///   Two tests below hold the code to that, so a new controller cannot land
///   at the wrong level unnoticed.
/// - **Hatch is the exception, and it is not really one.** It lives under
///   Modules/ for the schema and the migration history, but it is not one of
///   the household's own modules - it is the operator's own tooling wearing a
///   module's clothes, guarded the same way any Admin-only screen is. Every
///   one of its verbs is guarded, reads included, and its bundle 404s for
///   non-admins the same way (AdminAppMiddleware). API keys widen that
///   (docs/hatch.md, "One gate, two lanes"): a second credential through the
///   same gate rather than a second gate.
/// </summary>
public class AdminSurfaceTests
{
    /// <summary>
    /// Every action that asks for a role, as "Controller.Action".
    /// Adding one here without adding the attribute fails, and the reverse
    /// fails too - the list is the audit, not a subset of it.
    /// </summary>
    private static readonly string[] Guarded =
    [
        // Sessions: minting a credential, revoking one, and the inventory of
        // every credential in the household. Redeem, me and sign-out stay open
        // - they are how a device becomes anyone at all.
        "AuthController.ListGrants",
        "AuthController.RevokeGrant",
        "AuthController.LinkGrantPerson",
        "AuthController.CreateInvite",

        // People. The writes above all, because Role is set here: an
        // unguarded PUT would let any enrolled device promote itself, which
        // makes the whole boundary a formality. The reads ask for User only -
        // the board renders a name and a photo - and sit at the end.
        "PeopleController.Create",
        "PeopleController.Update",
        "PeopleController.Delete",
        "PeopleController.PutPhoto",
        "PeopleController.DeletePhoto",
        "PeopleController.GetSessions",
        "PeopleController.GetAll",
        "PeopleController.Get",
        "PeopleController.GetPhoto",

        // Hatch, whole. Reads included, because the board is a list of what
        // the operator is doing and every card title on it - not a fact about
        // the house that a hallway tablet has any business rendering.
        "BoardController.GetBoard",
        "BoardController.GetCards",
        "BoardHealthController.GetBoardHealth",
        "ProjectsController.GetProjects",
        "ProjectsController.GetFeeds",
        "ProjectsController.GetScreenings",
        "ProjectsController.CreateProject",
        "ProjectsController.PatchProject",
        "ProjectsController.DeleteProject",
        "ProjectsController.GetRepositories",
        "ProjectsController.GetLogo",
        "ProjectsController.GetMembers",
        // A project's ladder: a key reads it and its history, an owner writes it. See
        // ProjectLadderController, AcceptsKey and PersonOnly.
        "ProjectLadderController.GetLadder",
        "ProjectLadderController.PutLadder",
        "ProjectLadderController.GetHistory",
        // A project's ladder proposals: a key files and reads them, an owner decides. See
        // LadderProposalsController, AcceptsKey and PersonOnly.
        "LadderProposalsController.ProposeLadder",
        "LadderProposalsController.GetProposals",
        "LadderProposalsController.GetProposal",
        "LadderProposalsController.ApproveProposal",
        "LadderProposalsController.RejectProposal",
        // A project's report note: a key reads it, a person writes it. See
        // ProjectReportNoteController, AcceptsKey and PersonOnly.
        "ProjectReportNoteController.GetReportNote",
        "ProjectReportNoteController.PutReportNote",
        // A project's known failures: a session records, reads and retires them.
        // See ProjectKnownFailuresController.
        "ProjectKnownFailuresController.GetKnownFailures",
        "ProjectKnownFailuresController.PostKnownFailure",
        "ProjectKnownFailuresController.RetireKnownFailure",
        // A pasted image: read by a key named in a brief.
        "ImagesController.GetImage",
        // A stored file: read by a key named in a brief, deleted by a person.
        "AttachmentsController.GetAttachment",
        "AttachmentsController.GetAttachments",
        "AttachmentsController.PostAttachment",
        "AttachmentsController.DeleteAttachment",
        "StatusesController.GetStatuses",
        "StatusesController.CreateStatus",
        "StatusesController.PatchStatus",
        "StatusesController.DeleteStatus",

        // Which columns are in the WIP section, and how much of one slice of
        // the board may sit across them at once, cut the same way as the
        // runner bound below: reading is key-accepting - an agent stalled
        // behind a full section is entitled to know why - and the write accepts
        // no key, because a key that could raise the limit or empty the
        // section could pull more of its own work in overnight. See
        // WipController.
        "WipController.GetWip",
        "WipController.PutWip",
        "IssuesController.GetIssue",
        "IssuesController.SearchIssues",
        "IssuesController.CreateIssue",
        "IssuesController.BulkEdit",
        "IssuesController.PatchIssue",
        "IssuesController.DeleteIssue",
        "IssuesController.MoveIssue",
        "IssueThreadController.GetComments",
        "IssueThreadController.AddComment",
        "IssueThreadController.GetEvents",
        "IssueThreadController.PutCommentSent",
        "IssueTimeController.GetTime",

        // The look-back answer that files its rework: whoever may answer may
        // overturn, so it takes a key as AddComment does.
        "QuestionOverturnController.Overturn",

        // The other end of a message written by AddComment: a session, or the
        // runner spawning one, marking what it has put in front of the model.
        // Key-accepting for the reason AddComment is - the key a spawned agent
        // inherits is the one that reads and delivers.
        "IssueMessagesController.Deliver",

        // Key-accepting like the rest of the module, including the answering.
        // A key is what `hatch.sh answer` types with, and a key is also what a
        // spawned agent inherits - the server cannot tell those apart, so it
        // does not pretend to. What keeps an agent from answering itself out of
        // a block is that the dispatch is refused while a question is open, and
        // the dispatch is a command the operator types. See
        // IssueThreadController.AddComment.
        "QuestionsController.GetQuestions",
        "QuestionsController.GetIssueQuestions",

        // The same two facts as GetQuestions and GetBoard, read together for
        // the nav strip: what is up for review, and what is waiting on an
        // answer. Key-accepting like both of the reads it stands in for, and it
        // widens neither - a key that could not read the board could not read
        // this, and it says strictly less than the board does.
        "AttentionController.GetAttention",

        // The goose's record of its own sweeps. A key reads it like the board;
        // the routes answer nothing to a caller who cannot see every project.
        "GooseController.ListRuns",
        "GooseController.GetRun",

        // The board's part: its settings (an admin's), its notebook (read by a key or a
        // person, written by a person alone), a person's ask for a look, and the record of
        // its looks and passes. See PartsController, AcceptsKey and PersonOnly.
        "PartPassesController.GetPass",
        "PartPassesController.Next",
        "PartPassesController.End",
        "PartsController.AskForLook",
        "PartsController.GetPart",
        "PartsController.ListLooks",
        "PartsController.ListPasses",
        "PartsController.PutPart",
        "PartsController.ListThreads",
        "PartsController.PatchThread",
        "PartsController.DeleteThread",
        "PartsController.ListActions",
        "PartsController.PutLevel",
        "PartProposalsController.List",
        "PartProposalsController.Press",
        "PartProposalsController.Undo",

        // The goose's stored findings - scoped the same way the board's own
        // project-bearing reads are, not all-or-nothing like the two above.
        "GooseController.ListFindings",

        // What the board did by itself: its pauses and its human-work questions,
        // scoped like the findings above, not all-or-nothing.
        "GooseActionsController.ListActions",

        // A person hands a finding to an agent: it files a bug expedited, and
        // may pre-approve it. Person-only - see PersonOnly below.
        "GooseFindingBugController.PostBug",

        // The same questions as GetQuestions, read as a tree of the issues that
        // enclose them. Key-accepting like GetQuestions, and it widens
        // nothing: it reads the same waiting comments, and the issues above
        // them, under the same scope as the board.
        "BallotController.GetBallot",

        // One ranked list of what waits on a person, from reads that are already key-accepting: the attention
        // read, the stuck list, the Ballot's questions. It widens nothing; what it adds is the order, and a count
        // of held tickets that never names one the caller cannot see.
        "WaitingController.GetWaiting",
        "AmbitionsController.GetAmbitions",
        "AmbitionsController.GetChanges",
        "AmbitionsController.GetProgress",
        "AmbitionsController.GetReport",
        "AmbitionsController.GetReportPdf",
        "ImportController.Preview",
        "ImportController.PreviewText",
        "ImportController.Import",
        "WorkController.GetNextWork",
        "WorkController.GetWork",

        // The loop's own write, on the loop's own say-so: it carries an
        // express issue past a column marked ExpressSkips with no session. It
        // inherits the class's AcceptKey rather than a person-only route,
        // because a key is exactly who calls a hop - see
        // IssueExpressController and StatusesController.PutExpressSkips for
        // the person-only edge that decides whether a hop exists at all.
        "WorkController.HopWork",

        // The runner's own write, same as the hop above: applies the verdict a
        // check session recorded under its own claim token, with no session
        // dispatched. Key-accepting like the hop, for the same reason - a key is
        // exactly who calls this once a check has run.
        "WorkController.VerdictWork",

        // The one path that may move an issue into a terminal column without
        // the operator pressing it there themselves - but only because a
        // merged pull request already is that decision, made on the forge and
        // reported back. It refuses everything a hop refuses (wrong column, a
        // claim) plus two of its own (no pull request recorded, or one that
        // does not match), so a key can carry a ticket no further than the
        // operator already agreed it may go.
        "WorkController.MergedWork",

        // The review column's other direction: a merge column judged
        // "pushback" by MergeWork itself, carried back for a person - or the
        // next session - to fix. Key-accepting like MergedWork beside it: a
        // runner's poll is exactly who reads this verdict.
        "WorkController.PushbackWork",

        // An open pull request that changes no files, declared as no code.
        // Key-accepting like its neighbours: the runner that read the forge
        // is who calls it.
        "WorkController.EmptiedWork",

        // MergedWork's trunk-landing counterpart: a landing judged "land" by
        // LandingWork itself, carried to the terminal column after review.
        // Key-accepting like its neighbours: a runner's poll is exactly who
        // calls it, and it refuses everything a hop refuses plus the judge.
        "WorkController.LandedWork",

        // The merge column's own counterpart to MergedWork above: a pull
        // request read as closed rather than merged, for the same board
        // row and the same reason a key may report it - a runner's poll
        // reads the forge, not a person. It moves nothing and takes no
        // claim (see the action's own remark), so there is nothing here
        // for a claimed issue to be refused on.
        "WorkController.ClosedWork",

        // The same walk as GetNextWork, reported instead of acted on. A read,
        // and one a key already holds every part of: it says nothing about the
        // board that `next` and `/issues` do not already say, only in one
        // answer instead of a hundred.
        "WorkController.GetQueue",

        // The finished tickets whose pull request is still recorded as open,
        // for the same runner's poll, which closes the empty ones. A read, and
        // one that says strictly less than the issues do.
        "WorkController.GetFinishedPullRequests",

        // The review column's branches and what the board holds about each, for
        // a runner's poll. A read, and one that says strictly less than the
        // issues do: the verdicts already ride IssueDto.
        "WorkController.GetReview",

        // Every merge train in one read, for the merge trains dialog and for a program that wants
        // the same facts. A read, shared between callers of one scope, that says strictly less
        // than the issues and the runners do: each fact already rides one of them.
        "TrainsController.Get",

        // Restarting a train starts the board's watch of it over and tells every loop to forget what it was refusing:
        // an owner's or an admin's call, made as a person and never by a key, so it is guarded plainly and is in
        // PersonOnly below. The second is the loop's reply that it heard, which only a runner's key can give.
        "TrainsController.Restart",
        "TrainsController.RestartHeard",

        // Pitches: an idea put to a project for a yes or a no. Key-accepting
        // like the module around it, reads included - a brainstorm's session
        // files one with a key. The scope filters hide another project's.
        "PitchesController.GetPitches",
        "PitchesController.GetPitchSources",
        "PitchesController.GetPitch",
        "PitchesController.AddPitch",
        "PitchesController.AddPitchBatch",
        "PitchVerdictsController.PostVerdict",
        "PitchVerdictsController.PostVerdictBatch",

        // The read a meter is drawn from, key-accepting like the rest of the
        // module: it says how far along a subtree is, which is exactly what a
        // key holder asking "what is left under this epic" is entitled to.
        "PlanController.GetIssuePlan",
        "PlanController.GetPlan",

        // Whether Peck is on, for any signed-in person or key. A read of one
        // switch; changing it is SettingsController's, and an admin's.
        "PeckController.GetPeck",

        // Which holidays this installation keeps: read by any signed-in person or key, written by an admin.
        "HolidaysController.GetHolidays",
        "HolidaysController.PatchHolidays",

        // Closed top-level epics, bucketed over a range rather than split by
        // day; key-accepting and open to a person, like GetTimeline.
        "ReportsController.GetChangelogReport",

        // When the work happened, read off the status history: the epics active
        // in a range and the stretches beneath them. Key-accepting and open to a
        // person like WorkLogController's reads - it says what the trail
        // already says, folded into one answer.
        "ReportsController.GetTimeline",

        // How many issues sat in each board column over time, read off the
        // status history; key-accepting and open to a person, like GetTimeline.
        "ReportsController.GetCumulativeFlow",

        // How work moved through the board over a range - counts and
        // durations per column, read off the status history, the questions and
        // the work log; key-accepting and open to a person, like GetTimeline.
        "ReportsController.GetFlow",

        // How many increments and epics shipped in each period of a range -
        // counts only, read off when each issue closed; key-accepting and open
        // to a person, like GetFlow.
        "ReportsController.GetVelocity",

        // How much work came back over a range and the one before it - counts,
        // dollars and issue keys per project, read off the status history, the
        // checks and the work log; key-accepting and open to a person, like GetFlow.
        "ReportsController.GetRework",

        // How many decisions a person owed across a range, and who answered them -
        // counts, seconds and names per project, read off the question and status
        // trails; key-accepting and open to a person, like GetRework.
        "ReportsController.GetDecisions",

        // How full each WIP slice was across a range, how much of it was parked and how many
        // runners sat idle - counts only, house-wide; key-accepting and open to a person, like
        // GetDecisions: it reads the trail, and a runner stalled behind a full section is
        // entitled to know how long it has been so.
        "WipReportController.GetWipReport",
        "TimeSplitController.GetTimeSplit",
        "TimeSplitController.GetWeeks",

        // Each area's level and what stops the next one: a read, key-accepting
        // and open to a person - see ReadinessController.
        "ReadinessController.Get",

        // The same readiness as a Letter-size PDF, named for its project and
        // the read's day: a read, key-accepting and open to a person, like Get.
        "ReadinessController.GetReadinessPdf",

        // A page of area rows and every waiting pitch, as the Readiness read has them: a read,
        // key-accepting and open to a person, like Get.
        "ReadinessController.GetAreas",

        // One area's page, the same read for a single area: a read, key-accepting and open to a person, like Get.
        "ReadinessController.GetAreaPage",

        // One actor's events over a range, counts and rows - key-accepting and
        // open to a person, like GetFlow: it reads the trail, and a runner
        // asks what it did as readily as a person asks what a runner did.
        "ReportsController.GetActivityReport",

        // What each issue - and everything beneath it - consumed in a window:
        // tokens, notional USD and runner time, read off the work log.
        // Key-accepting and open to a person, like WorkLogController's own
        // reads: a script reads this as readily as a page would.
        "ReportsController.GetConsumption",

        // The same filter, uncapped, as a CSV a spreadsheet opens - sharing
        // the JSON route's parsing and its fold, cut the same way.
        "ReportsController.GetConsumptionCsv",

        // My own Claude headroom, off my own runners' heartbeats. Key-accepting
        // like the rest of the module and guarded for the same reason the
        // board is: what it says is how much room is left to work tonight,
        // which is a fact about the caller rather than about the house - and
        // it already narrows to the caller's own runners, the same as `--mine`.
        "UtilizationController.Get",
        "DiagnosticsController.GetRequests",
        "DiagnosticsController.GetProcess",

        // The build on a repository's trunk, key-accepting for the reason
        // BuildCheckController is: a key may read and write it, the same as a
        // branch's build check - it is a fact about a sha that any runner reads
        // the same way. Filing the bug it can surface is key-accepting too, now
        // that the choice a key makes there is gated per project rather than
        // cut outright - see TrunkBuildBugController's own header for why.
        "SecondTriesController.PostSecondTries",
        "TrunkBuildController.GetTrunkBuilds",
        "TrunkBuildController.PutTrunkBuild",
        "TrunkBuildBugController.PostBug",

        // What .hatch/playbooks.yaml parsed to on a repository's trunk,
        // Key-accepting and gated the same as TrunkBuildController: a key
        // reads it the same way a runner's poll does, and a runner's poll
        // writes it the same way. See PlaybookFile.
        "PlaybookFileController.GetPlaybookFiles",
        "PlaybookFileController.PutPlaybookFile",

        // What .hatch/dependencies.json parsed to on a repository's trunk,
        // Key-accepting and gated the same as PlaybookFileController: a key
        // reads it the same way a runner's poll does, and a runner's poll
        // writes it the same way. See DependencyDeclaration.
        "DependencyFileController.GetDependencyFiles",
        "DependencyFileController.PutDependencyFile",
        "ChangelogFileController.GetChangelogFiles",
        "ChangelogFileController.PutChangelogFile",

        // Who is at the browser, so the nav strip can say so and know the
        // role. Guarded like the rest of the module, and key-accepting for
        // consistency: a key reads as nobody and gets a 204.
        "MeController.GetMe",

        // What each ticket cost, one row per agent session. Key-accepting like
        // the rest of the module - and the write is cut a third way, tighter
        // than either of the two below: it refuses a person outright, in the
        // action, because the only honest writer of a meter reading is the
        // dispatcher that read the meter. That check cannot live in the
        // attribute, which is dormant wherever the wall is off. See
        // IssueWorkLogController.NotAKey.
        "IssueWorkLogController.GetWorkLog",
        "IssueWorkLogController.PostEntry",

        // The same log read across issues, for the leaderboard. Key-accepting
        // like the module's other reads and, deliberately unlike the write above
        // it, open to a person: reading what the nights cost is the whole point
        // of the page.
        "WorkLogController.GetByPlaybook",
        "WorkLogController.GetHistory",
        "WorkLogController.GetSessions",

        // The event trail across every issue rather than about one - the
        // module's other cross-issue read, key-accepting and open to a person
        // the same way WorkLogController's reads are: it says nothing about an
        // issue its own thread would refuse to.
        "ActivityController.GetActivity",

        // The search across every issue, its comments and its work log -
        // another cross-issue read, key-accepting and open to a person like
        // IssuesController.SearchIssues, whose cards it returns.
        "SearchController.GetSearch",
        "SearchController.GetSearchCsv",

        // The go-to lookup: the first issues a typed number or key names - a
        // cross-issue read like the search beside it, key-accepting and open to
        // a person, narrowed by the caller's scope the same way.
        "GoToController.GetGoTo",

        // Dreams: a line somebody wanted said, with no issue underneath it at
        // all - key-accepting like the rest of the module, reads included,
        // for the same reason BoardController's is: it is the operator's own
        // list, not a fact about the house.
        "DreamsController.GetDreams",
        // What an epic serves, read and replaced whole. Key-accepting like the
        // module around it, and open in every column - see IssueServesController.
        "IssueServesController.GetServes",
        "IssueServesController.PutServes",

        "DreamsController.AddDream",
        "DreamsController.EditDream",
        "DreamsController.DeleteDream",

        // Choosing a home screen is a person's own, never a key's - see
        // MeHomeController.PutHome. So is the clock: MeClockController.PutClock.
        "MeAwayController.DeleteAway",
        "MeAwayController.PutAway",
        "MeClockController.PutClock",
        "MeHomeController.PutHome",
        "MeReadinessViewsController.DeleteView",
        "MeReadinessViewsController.GetViews",
        "MeReadinessViewsController.PatchView",
        "MeReadinessViewsController.PostView",
        "MeReadinessViewsController.PutOpens",
        "MeVisitController.PutAmbitions",
        "MeVisitController.PutReadiness",
        "MeWorkSessionsController.Add",
        "MeWorkSessionsController.AddEntry",
        "MeWorkSessionsController.ClockIn",
        "MeWorkSessionsController.ClockOut",
        "MeWorkSessionsController.Delete",
        "MeWorkSessionsController.DeleteEntry",
        "MeWorkSessionsController.Get",
        "MeWorkSessionsController.GetRunning",
        "MeWorkSessionsController.List",
        "MeWorkSessionsController.MonthTickets",
        "MeWorkSessionsController.MonthCsv",
        "MeWorkSessionsController.Patch",
        "MeWorkSessionsController.PatchEntry",
        "MeWorkSessionsController.PutRounding",

        // A person's own Slack links, never a key's - see MeChatController.
        "MeChatController.ConfirmLink",
        "MeChatController.DeleteLink",
        "MeChatController.Get",
        "MeChatController.GetMembers",
        "MeChatController.GetSuggestion",
        "MeChatController.PostLink",
        "MeChatController.PutLink",

        // What shipped, a window at a time - key-accepting and open to a
        // person the same way WorkLogController's read is. See
        // ChangelogController.
        "ChangelogController.GetChangelog",

        // The same shipped history, as the YAML file a repository keeps
        // checked in - key-accepting and open to a person for the same
        // reason as the route above. See ChangelogController.
        "ChangelogController.GetChangelogFile",

        // The backup folder's truth and the last attempt's - key-accepting and
        // open to a person like WorkLogController's read is. Running one is
        // the operator's own act, never a key's or a keyless runner's. See
        // BackupController.
        "BackupController.GetBackup",
        "BackupController.PostBackupRun",

        // Playbooks are guarded twice over. Reading one is key-accepting like
        // the rest; writing one accepts no key at all, so an API key is
        // refused - a playbook chooses the next agent's instructions, its
        // model and its budget, and an agent that could edit one could widen
        // its own. See PlaybooksController.
        "PlaybooksController.GetPlaybooks",
        "PlaybooksController.CreatePlaybook",
        "PlaybooksController.PatchPlaybook",
        "PlaybooksController.DeletePlaybook",

        // The board-wide table of local models, guarded the same way: reading
        // it is key-accepting, since a runner's own heartbeat has to know the
        // table to be told which ids it holds; writing it accepts no key at
        // all, the same three-line guard PlaybooksController's own writes
        // carry. See LocalModelsController.
        "LocalModelsController.GetLocalModels",
        "LocalModelsController.CreateLocalModel",
        "LocalModelsController.DeleteLocalModel",

        // What a session proposed changing about a playbook, read back, and
        // the submission that files one - both key-accepting, since the same
        // key that cannot write to /playbooks directly can still ask for a
        // change and see where it landed. Deciding one is a person's own
        // call, like PATCH /playbooks/{id} - no key at all.
        // See PlaybookProposalsController.
        "PlaybookProposalsController.GetProposals",
        "PlaybookProposalsController.GetProposal",
        "PlaybookProposalsController.SubmitProposal",
        "PlaybookProposalsController.RejectAll",
        "PlaybookProposalsController.ApproveAll",

        // The two verbs that say one issue waits on another, and deliberately
        // *unlike* the playbook and the override below: an edge is a statement
        // about the work, not about an agent's budget, so a planning session
        // that has just filed five stories can chain them itself. Key-accepting
        // like the rest of the module. See IssueDependenciesController.
        "IssueDependenciesController.AddDependency",
        "IssueDependenciesController.RemoveDependency",

        // What an issue drew on, read and replaced whole. Key-accepting like
        // the rest of the module - see IssueDreamsController.
        "IssueDreamsController.PutIssueDreams",
        "IssueDreamsController.GetIssueDreams",

        // A file put onto an issue: stored under its project, linked at the end
        // of its description. Key-accepting - see IssueAttachmentsController.
        "IssueAttachmentsController.PostIssueAttachment",

        // A project's areas. Key-accepting like the
        // module around them; the action refuses a key every write - see AreasController.
        "AreaNumbersController.DeleteNumbers",
        "AreaNumbersController.GetNumbers",
        "AreaNumbersController.PostNumbers",
        "AreaNumbersController.PutNumber",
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

        // A capability by its id, and a project's capabilities with or without an
        // ambition. Key-accepting like the module around them; the gate applies in the
        // action, and only where an ambition drives the row - see CapabilityWrites.
        "CapabilitiesController.DeleteCapability",
        "CapabilitiesController.GetEvents",
        "CapabilitiesController.GetVerdicts",
        "CapabilitiesController.PatchCapability",
        "CapabilitiesController.PostVerdict",
        "ProjectCapabilitiesController.GetCapabilities",
        "ProjectCapabilitiesController.PostCapability",

        // An ambition's capabilities. Key-accepting like the module around it,
        // with the write refused in the action once the ambition has reached
        // the implementation column - see IssueCapabilitiesController.
        "IssueCapabilitiesController.DeleteCapability",
        "IssueCapabilitiesController.GetCapabilities",
        "IssueCapabilitiesController.GetVerdicts",
        "IssueCapabilitiesController.PatchCapability",
        "IssueCapabilitiesController.PostCapability",
        "IssueCapabilitiesController.PostVerdict",
        "IssueCapabilitiesController.PutOrder",

        // An ambition's passes, as data: a read alone, key-accepting like the
        // rest of the module. See IssuePassesController.
        "IssuePassesController.GetPasses",

        // An ambition's changes and their outcomes. Key-accepting like the
        // module around it, never gated on the column - see
        // IssueChangesController.
        "IssueChangesController.GetChanges",
        "IssueChangesController.PostOutcome",

        // A person's decision on an epic that serves nothing: shelve it or keep it.
        // A person's only - see IssueChangeDecisionController and PersonOnly.
        "IssueChangeDecisionController.PostDecision",
        "IssueSplitSeenController.PostSeen",

        // Splitting an epic: open to a key across the line of a claim it already holds - see
        // IssueSplitWriteController and AcceptsKey.
        "IssueSplitWriteController.PostSplit",

        // A person marks a ticket to be split and takes the mark back; the session that holds
        // its claim may decline. See IssueSplitRequestController.
        "IssueSplitRequestController.PutSplitRequest",
        "IssueSplitRequestController.DeleteSplitRequest",
        "IssueSplitRequestController.PostSplitDeclined",

        // Shelving a tree into a dream. Key-accepting like the module around
        // it - see IssueRemandController.
        "IssueRemandController.Remand",

        // The lease on an issue, and the one place in the module where a
        // key is accepted *because* the caller is a machine: a mutex only an
        // operator could operate would mutex nothing. All three carry the
        // ordinary guard.
        //
        // The one narrowing is not expressible here. A DELETE with no token is
        // the operator prising a ticket off whoever holds it, and that lane
        // alone refuses an API key - checked in the action, because RoleGate
        // is dormant wherever the wall is off. See
        // IssueClaimController.NotAPerson.
        "IssueClaimController.TakeClaim",
        "IssueClaimController.Heartbeat",
        "IssueClaimController.ReleaseClaim",

        // A runner's verdict on whether an issue's branch merges with the
        // trunk, and key-accepting for the reason the claim is: the caller is a
        // machine, and a verdict only an operator could enter would be one
        // nobody ever entered. It is a fact about two refs that every runner
        // computes the same way, not a statement about an agent's budget; a
        // wrong one costs a stall, which is a question. See MergeCheckController.
        "MergeCheckController.PutMergeCheck",

        // What a repository holds for an issue's branch, cut the same way as
        // the verdict above: a fact about a sha any caller computes the same
        // way, not a statement about an agent's budget. See LandingController.
        "LandingController.PutLanding",
        // Lists: a key is let in so that it reads a 404 for a list, as it does for a key no list has, and not a 403
        // that says the list is there. POST refuses it in the action. See ListsController.
        "ListsController.AddTodo",
        "ListsController.CreateList",
        "ListsController.DeleteAgent",
        "ListsController.DeleteList",
        "ListsController.DeleteMember",
        "ListsController.GetHeard",
        "ListsController.GetList",
        "ListsController.GetListFull",
        "ListsController.GetLists",
        "ListsController.GetReport",
        "ListsController.GetReportPdf",
        "ListsController.GetTodos",
        "ListsController.PatchList",
        "ListsController.PutAgent",
        "ListsController.PutMember",
        "ListsController.PutToday",
        // A todo's state: a key is let in so that it reads a 404 for a todo, which does not exist to it. See TodosController.
        "TodosController.GetMine",
        "TodosController.PostTodoHandoff",
        "TodosController.PutTodoInbox",
        "TodosController.PutTodoPlace",
        "TodosController.PutTodoState",
        "TodoWaitsController.DeleteWait",
        "TodoWaitsController.PutWait",
        // A queue of todo changes: a key is let in for the same reason, and reads each change as one about a todo that does not exist. See TodoChangesController.
        "TodoChangesController.PostChanges",

        // The same for the build on the branch's tip: a fact about a sha that
        // every runner reads the same way, and a wrong one costs a stall,
        // which is a question. See BuildCheckController.
        "BuildCheckController.PutBuildCheck",

        // What the forge says of an issue's recorded pull request, cut the same
        // way: a fact any runner reads the same way from the forge, and a wrong
        // one stalls nothing, since nothing acts on it yet. See
        // PullRequestStateController.
        "PullRequestStateController.PutPullRequestState",

        // The merge train saying it just brought a branch current, cut the same
        // way: a runner reports an update it performed, and a wrong one only
        // moves which row the train's head is on. See BroughtCurrentController.
        "BroughtCurrentController.PutBroughtCurrent",

        // What a check session judged about an issue - pass or fail - and
        // Key-accepting for the same reason the two verdicts above are: the
        // caller is whatever ran the check, and a verdict only an operator
        // could enter would be one an agent session could never record for
        // itself. See VerdictsController.
        "VerdictsController.PostVerdict",

        // A playbook's power routed through a different table, and cut the
        // same way: an issue's model and effort override every playbook that
        // could speak for it, so an agent that could set one could raise its
        // own budget. Reading it is open - it rides IssueDto, which is
        // Key-accepting - and only the write is here. See
        // IssuePlaybookController.
        "IssuePlaybookController.PatchIssuePlaybook",

        // An issue's planning and coding picks. Reading them is open - they ride
        // IssueDto - and only the write is here, key-accepting on the project
        // owner's say. See IssuePicksController.
        "IssuePicksController.PatchIssuePicks",

        // How many of an epic's stories may be in progress at once, cut the
        // same way as the playbook override just above: a key that could
        // raise its own epic's ceiling could pull more of its own stories
        // into progress at once. Reading rides IssueDto, open like the rest.
        // See IssueWipLimitController.
        "IssueWipLimitController.PatchIssueWipLimit",

        // Removing a waiting pull request is a person's alone; a key may only
        // write one. See IssueWaitingPullRequestController and PersonOnly.
        "IssueWaitingPullRequestController.DeleteWaitingPullRequest",

        // What an ambition may cost, cut the same way as the limit just above:
        // a key that could set its own ambition's budget could lift its own
        // ceiling. The read is open to a key - see AcceptsKey. See
        // IssueBudgetController.
        "IssueBudgetController.PatchIssueBudget",
        // What a session handed a brainstorm reads, in one call. Key-accepting and a read. See IssueBrainstormController.
        "IssueBrainstormController.GetBrainstorm",
        // What a session handed a screening reads, in one call. Key-accepting and a read. See IssueScreeningController.
        "IssueScreeningController.GetScreening",
        // What a session handed a shaping reads, in one call. Key-accepting and a read. See IssueShapingController.
        "IssueShapingController.GetShaping",
        // How an epic would be split, for a person or a session. Key-accepting and a read. See IssueSplitController.
        "IssueSplitController.GetSplit",
        "IssueBudgetController.GetIssueBudget",

        // The runners, and the same split drawn a third time. The heartbeat and
        // the read are a dispatcher's - a loop that could not say it was alive
        // would leave a control surface that could only ever be empty - and the
        // PATCH beside them is the operator's, because every field it writes is
        // a bound on how much a runner may spend and how long it may run. An
        // agent that could raise its own --max-spend could raise its own
        // budget. See RunnersController.
        "RunnersController.GetRunner",
        "RunnersController.GetRunnerFailures",
        "RunnersController.GetRunnerStates",
        "RunnersController.GetRunners",
        "RunnersController.Heartbeat",
        "RunnersController.SessionHeartbeat",
        "RunnersController.EndSession",
        "RunnersController.PatchRunner",

        // A refusal only narrows what a runner is told to run, never raises
        // a bound the way every other field on PatchRunner does - so it is
        // key-accepting, the one write on this controller a key may take on
        // its own name. See RunnersController.PutRefusedModels.
        "RunnersController.PutRefusedModels",
        "RunnersController.PostRunnerOrder",
        "RunnersController.DeleteRunnerOrder",
        "RunnersController.PatchRunnerSession",
        "RunnersController.PostRunnerSessionOrder",
        "RunnersController.DeleteRunnerSessionOrder",
        "RunnersController.DeleteRunnerSessionPause",
        "RunnersController.PauseAll",
        "RunnersController.StopAll",
        "RunnersController.CreateRunner",
        "RunnersController.SuggestRunnerName",
        "RunnersController.GiveBack",
        "RunnersController.RevokeRunner",
        "RunnersController.RotateRunner",
        "RunnersController.SetRunnerOwner",
        "RunnersController.PutConversations",

        // What each person may see of the projects: an admin's, and a person's
        // alone, since a key that could write a scope could widen its own
        // owner's view. See ScopesController.
        "ScopesController.GetScopes",
        "ScopesController.GetScope",
        "ScopesController.PutScope",

        // The chat workspaces and the bot tokens behind them: an admin's, and a
        // person's alone, since a key that could read or write one could speak for
        // the install. See ChatController.
        "ChatController.GetWorkspaces",
        "ChatController.ConnectWorkspace",
        "ChatController.ReplaceToken",
        "ChatController.PutAppToken",
        "ChatController.RemoveAppToken",
        "ChatController.RemoveWorkspace",
        "ChatController.GetManifest",
        "ChatController.GetDelivery",
        "ChatController.PutProjects",
        "ChatController.PutFilingColumn",
        "ChatController.PutJoinPublicChannels",
        "ChatController.PutTypeEmoji",
        "ChatController.PutFilingEmoji",
        "ChatController.GetChannels",
        "ChatController.GetManifestChanges",
        "ChatController.GetRooms",
        "ChatController.CreateRoom",
        "ChatController.PatchRoom",
        "ChatController.RemoveRoom",
        "ChatController.PostTestMessage",
        "ChatController.GetLinks",
        "ChatController.RemoveLink",
        "ChatReportSchedulesController.PutReportSchedule",
        "ChatReportSchedulesController.DeleteReportSchedule",
        "ChatReportSchedulesController.GetNextPost",
        "ChatReportSchedulesController.PostReport",
        "ChatFlowReportController.PostFlowReport",
        "ChatReadinessPostController.PostReadiness",
        "ChatFlowSchedulesController.PutFlowSchedule",
        "ChatFlowSchedulesController.DeleteFlowSchedule",
        "ChatFlowSchedulesController.GetNextFlowPost",
        "ChatFlowSchedulesController.GetFlowSchedules",
        "ChatReadinessSchedulesController.PutReadinessSchedule",
        "ChatReadinessSchedulesController.DeleteReadinessSchedule",
        "ChatReadinessSchedulesController.GetNextReadinessPost",
        "ChatReportSchedulesController.GetReportSchedules",
        "ChatReadinessSchedulesController.GetReadinessSchedules",

        // A related edge, cut the same way and for a different reason: under
        // the loop's "people only" rule an assignee is a dispatch gate, so a
        // key that could write one could clear a person's name off a ticket and
        // hand itself work that was reserved. The write is Key-accepting, so
        // a key reads the same 404 a todo gives any route in this list for a
        // caller who is not a member, but the action itself refuses a key's
        // write with the same 403 on anything but a todo. The directory read
        // beside it is Key-accepting too - it is a list of names, and an
        // agent has to be able to say whose ticket it is declining to take.
        // See AssigneeController.
        "AssigneeController.GetAssignees",
        "AssigneeController.PutIssueAssignee",

        // The same edge read from the other side. An assignee holds a ticket
        // off the night shift; priority puts one at the front of it, so a key
        // that could set one could put its own ticket ahead of everything a
        // person filed, every night, with nothing looking wrong on the board.
        // Reading it is open - it rides IssueDto and IssueCardDto, both
        // Key-accepting - and only the write is here. See
        // IssueExpediteController, which cuts both its routes the same way.
        "IssueExpediteController.PutIssuePriority",
        "IssueExpediteController.PutIssueExpedite",
        "IssueLookAgainController.PutIssueLookAgain",

        // The night train's own edge, now three levels instead of a flag: none,
        // express or preapproved (HA-470). Express still decides which gates the
        // loop may pass unattended; preapproved is the approve press given in
        // advance - a key that could set either could carry its own ticket
        // through the night unattended, or approve it in advance. Setting express
        // is gated the way a move into the column that feeds implementation is
        // (IProjectAccess.CanMoveIntoAsync); setting preapproved, on either side
        // of the change, needs an approver (IProjectAccess.CanApproveAsync).
        // Reading it is open, the same as expedite. See IssuePreApprovalController.
        "IssuePreApprovalController.PutIssueExpress",

        // The level by name, same two gates as above - HA-470.
        "IssuePreApprovalController.PutIssuePreApproval",

        // Which kind of model runs a ticket's work. A person's call, not an
        // agent's: a key that could set it could steer its own ticket's cost
        // and quality. No approver is needed - it passes no gate.
        "IssueLocalModelController.PutIssueLocalModel",
        "IssueDesignController.PutIssueDesign",
        "IssueTrunkFixController.PutIssueTrunkFix",
        "IssueTitleLevelController.PutIssueTitleLevel",
        "QuestionClockController.PutQuestionClock",
        "QuestionLevelController.PutQuestionLevel",
        "QuestionPromoteController.Promote",

        // Who works this issue: human, local, agent or inherit. A person's
        // call, with two writes a key may make (local, and lifting it), which
        // the action allows by name - see AcceptsKey. No approver is needed -
        // it passes no gate.
        "IssueHumanWorkController.PutIssueHumanWork",

        // A story's own say over whether its tasks share one branch and one
        // pull request. Unlike its neighbours it is open to a key - it decides
        // how a story is branched, not what the loop reaches for or passes - so
        // it is here and not in PersonOnly. The project's default, which changes
        // how every story is worked, is an owner's: ProjectsController.PutLanding.
        "IssueOnePrController.PutIssueOnePr",

        // Which runners may implement an issue's own work - a statement about
        // the ticket, not a power over the board, open to a key for the same
        // reason one-pr is. IssueRunnerTagsController.
        "IssueRunnerTagsController.PutIssueRunnerTags",

        // Why running an issue and its subtree is dangerous - the same kind of
        // statement about the ticket, open to a key for the same reason.
        // IssueDangerousController.
        "IssueDangerousController.PutIssueDangerous",

        // That the design for a marked issue is done - a statement of fact about
        // the work, said by the session on the row that designs, so open to a key
        // where marking the issue is not. IssueDesignController.
        "IssueDesignController.PostIssueDesigned",

        // That an issue finished with no code, and why - a statement of fact
        // about the work with the reach of recording a pull request through
        // PATCH, which is key-open too. IssueNoCodeController.
        "IssueNoCodeController.PutIssueNoCode",

        // The mark that an issue's plan only buys time, linked to the issue that
        // fixes the cause - a statement about the plan that only withholds the
        // express hop, and gives a key no power over the board.
        // IssueStopgapController.
        "IssueStopgapController.PutIssueStopgap",

        // What a person will do on a human work ticket, and for how long: information
        // and not permission, so open to a key with no claim to hold. It changes nothing
        // about who works the ticket. IssueHumanNoteController.
        "IssueHumanNoteController.PutIssueHumanNote",

        // That an issue's pull request is written and waiting to be opened -
        // the same kind of statement, and a key may write it. Taking it away is
        // a person's: see PersonOnly. IssueWaitingPullRequestController.
        "IssueWaitingPullRequestController.PutWaitingPullRequest",

        // That an issue came from outside, which a runner is the one to see: the
        // pull request, its author and where it originated. Write-once, and no
        // power over the board. IssueContributionController.
        "IssueContributionController.PutIssueContribution",

        // A release note, open to a key only under the issue's live claim: the
        // claim check is in the action, not the attribute, so a key can write the
        // note of the ticket it is working and no other. IssueReleaseNoteController.
        "IssueReleaseNoteController.PutIssueReleaseNote",

        // Which runners are left out of an issue's subtree, and why - a statement
        // about the ticket that narrows who runs it, open to a key for the same
        // reason runner-tags is. IssueRunnerOmissionsController.
        "IssueRunnerOmissionsController.DeleteOmittedRunner",
        "IssueRunnerOmissionsController.PutOmittedRunner",

        // Holding and resuming a ticket - an agent that could hold its own
        // ticket could park it off the board for the night. Stalling is the
        // other write IssueStallController makes, and it is open to a key on
        // purpose: a dispatcher is exactly who leaves that mark, so it carries
        // no attribute at all and never appears here.
        "IssueStallController.PutHold",

        // The column half of the same edge: which columns an express issue is
        // carried past with no session. Reading it is open - it rides
        // StatusDto, which is key-accepting - and only the write is here. See
        // StatusesController.PutExpressSkips.
        "StatusesController.PutExpressSkips",

        // The pull half of the same kind of edge: whether a child standing in
        // a column is carried on to the next one with no session while its
        // parent stands in the implementation column. Reading it is open, the
        // same as ExpressSkips - only the write is here. See
        // StatusesController.PutParentPulls.
        "StatusesController.PutParentPulls",

        // Where an agent's own issues are born. Reading it is open, the same
        // as ExpressSkips and ParentPulls - only the write is here. This one
        // decides a gate the loop must not be able to move for itself: the
        // column its own filing lands in. See StatusesController.PutAgentFiles.
        "StatusesController.PutAgentFiles",

        // The column where code gets written. Reading it is open, the same as
        // ExpressSkips, ParentPulls and AgentFiles - only the write is here.
        // It decides which move a dependency gates, which the loop must not be
        // able to move for itself. See StatusesController.PutImplementation.
        "StatusesController.PutImplementation",

        // Who may move work into this column - an owner or approver of the
        // issue's project, never a key, never a hop, never a dispatch
        // (HA-293's gate). Reading it is open, the same as the flags above -
        // only the write is here. See StatusesController.PutProtected.
        "StatusesController.PutProtected",

        // What the loop does once it's there: whether the runner's poll
        // merges an issue's pull request once it stands here, current and
        // green, with no session (HA-289's epic). Reading it is open, the
        // same as the flags above - only the write is here. See
        // StatusesController.PutMergesPullRequest.
        "StatusesController.PutMergesPullRequest",

        // A column's own runner tags - the operator's to set, same as
        // Protected and MergesPullRequest, since a column has no owner to
        // check instead. Reading it is open, the same as the flags above -
        // only the write is here. See StatusesController.PutRunnerTags.
        "StatusesController.PutRunnerTags",

        // The ordered list of remotes a project is bound to, cut the same
        // way: a runner that could bind one could point every runner on the
        // board at a repository nobody chose. The read beside it
        // (GetRepositories, above with the rest of ProjectsController) is
        // Key-accepting - it is exactly what a dispatch needs to know where to
        // check out. See ProjectsController.
        "ProjectsController.PutRepositories",
        "ProjectsController.PutLogo",
        "ProjectsController.DeleteLogo",
        "ProjectsController.PutMember",
        "ProjectsController.DeleteMember",
        "ProjectsController.ClaimProject",
        "ProjectsController.PutLanding",
        "ProjectsController.PostReflect",
        "ProjectsController.PutPlaybooksSource",
        "ProjectsController.PutReflection",
        "ProjectsController.PutFeed",
        "ProjectsController.PutScreening",
        "ProjectsController.PutShaping",
        "ProjectsController.PutClimbs",
        "ProjectsController.PutAgentAllowance",
        "ProjectsController.PutRunnerTags",
        "ProjectsController.PutBindsTracker",
        "ProjectsController.PutStoriesOnEpics",
        "ProjectsController.PutCheckApprovesMerge",
        "ProjectsController.PutNoCodeCloses",
        "ProjectsController.PutRunnersWorkContributions",
        "ProjectsController.PutFilesContributions",
        "ProjectsController.PutFilesSecondTryTickets",
        "ProjectsController.PutAllowsUnsignedCommits",
        "ProjectsController.PutKeysPickModels",
        "ProjectsController.PutDecisionsLimit",
        "ProjectsController.PutQuestionClock",
        "ProjectsController.PutOnePrPolicy",
        "ProjectsController.PutPriority",

        // A person sets a runner aside from one project's train, and puts it back: who drives a project is for its
        // owners and admins to say, never a key.
        "TrainsController.SetAside",
        "TrainsController.PutBack",
        "TrainsController.PutDriver",
        "TrainsController.ClearDriver",


        // A weave press spends a breakdown session at the largest model -
        // a person's to press, not an agent's. See DreamWeaveController.
        "DreamWeaveController.PostWeave",

        // A shaping press files a draft ambition and spends a shaping session
        // on it - a person's to press, not an agent's. See DreamShapeController.
        "DreamShapeController.PostShape",

        // Putting an area's goal on the board files an ambition for its gap - a
        // person's to press, not an agent's. See AreaSlotController.
        "AreaSlotController.PostSlot",

        // Hatch's own two settings - the Claude subscription token and what to
        // call whoever is sitting at this machine. Cut tighter than the module
        // around it: plain [RequireAdmin], no AcceptKey, so a key is refused
        // the read as well as the write. A key that could write here could set
        // the name every event in the house is signed with, or swap the
        // credential the account's headroom is read through. See
        // Hatch.Api.Modules.Hatch.SettingsController.
        "SettingsController.GetHatchSettings",
        "SettingsController.PutHatchSettings",

        // The one route in that class cut the other way, and the only endpoint
        // in Hatch that hands a live secret back out. It is here because it is
        // still guarded - a household member who is not an administrator is
        // refused - but it sets AcceptKey, unlike its two
        // siblings, because its ordinary caller is a keyless container runner
        // that has to authenticate a claude CLI it starts itself. What keeps
        // that from being a widening is a second gate the attribute cannot
        // express: the action refuses everyone, key or person, wherever the
        // wall is up. See Hatch.Api.Modules.Hatch.SettingsController.
        // GetCredential answers the same for any supported agent, and
        // GetClaudeToken is the older route kept for an older container: both
        // are cut the same way.
        "SettingsController.GetCredential",
        "SettingsController.GetClaudeToken",

        // The runner the image hands out. Not because a binary is a
        // credential - it is the same program anybody may build from this
        // repository - but because a Pending person must still be refused it,
        // the same as every other guarded route. The audience is wider than
        // it was: a person at a browser setting a machine up, and now also a
        // runner's own key, checking its build's sha256. See RunnerController.
        "RunnerController.Get",
        "RunnerController.Download",

        // Every list that exists, for an admin alone: it reads past the filters and carries no TakesLists, so
        // a key is refused. See ListsController.GetAllLists and PersonOnly. The hand-over and the delete are an admin's too.
        "ListsController.GetAllLists",
        "ServingBuildsController.Get",
        "ListsController.HandListOver",
        "ListsController.DeleteListForAdmin",

        // A conversation with a runner: the person routes, then the runner's own.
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
        "ConversationTurnsController.Next",
        "ConversationTurnsController.Pieces",
        "ConversationTurnsController.End",
        "ConversationTurnsController.Takeover",
        "ConversationTurnsController.Standing",
        "ConversationTurnsController.Returned",
        "ConversationTakeoverController.Take",
        "ConversationTakeoverController.Give",
        "ConversationTakeoverController.Offer",
    ];

    /// <summary>
    /// Actions that stay open even though a passing glance would guard them,
    /// each with the reason. These are not exempt from the audit - they are its
    /// most considered entries, and the test asserts they are still open so
    /// that guarding one is a deliberate edit rather than a reflex.
    /// </summary>
    private static readonly string[] DeliberatelyOpen =
    [
        // How a device becomes anyone at all. Gating these is the infinite
        // redirect loop the wall's own allow-list exists to avoid.
        "AuthController.Verify",
        "AuthController.Redeem",
        // Me and sign-out ask the wall for a credential and nothing more, on
        // purpose: a Pending person has to be able to read who they are and to
        // sign out, and both work off the grant alone.
        "AuthController.Me",
        "AuthController.SignOutDevice",
    ];

    [Fact]
    public void TheGuardedSurfaceIsExactlyWhatWasAudited()
    {
        var actual = ActionsWhere(guarded: true);

        // Set comparison rather than sequence: the lists above are grouped for
        // a reader, not sorted for a machine.
        Assert.Equal(Guarded.OrderBy(a => a), actual.OrderBy(a => a));
    }

    /// <summary>
    /// The routes under Modules/Hatch that accept no key, so a key is refused
    /// them: a playbook, an override, a runner bound, an assignee, a priority
    /// and the settings each choose what the next agent may do or spend. Each
    /// still asks for User - a person, not an Admin.
    /// </summary>
    private static readonly string[] PersonOnly =
    [
        "PlaybooksController.CreatePlaybook",
        "PlaybooksController.PatchPlaybook",
        "PlaybooksController.DeletePlaybook",
        "LocalModelsController.CreateLocalModel",
        "LocalModelsController.DeleteLocalModel",
        "PlaybookProposalsController.RejectAll",
        "PlaybookProposalsController.ApproveAll",
        "IssuePlaybookController.PatchIssuePlaybook",
        "IssueWipLimitController.PatchIssueWipLimit",
        "IssueWaitingPullRequestController.DeleteWaitingPullRequest",
        "IssueBudgetController.PatchIssueBudget",
        "IssueChangeDecisionController.PostDecision",
        "IssueSplitSeenController.PostSeen",
        "RunnersController.PatchRunner",
        "RunnersController.PostRunnerOrder",
        "RunnersController.DeleteRunnerOrder",
        "RunnersController.PatchRunnerSession",
        "RunnersController.PostRunnerSessionOrder",
        "RunnersController.DeleteRunnerSessionOrder",
        "RunnersController.DeleteRunnerSessionPause",
        "RunnersController.PauseAll",
        "RunnersController.StopAll",
        "RunnersController.CreateRunner",
        "RunnersController.SuggestRunnerName",
        "RunnersController.GiveBack",
        "RunnersController.RevokeRunner",
        "RunnersController.RotateRunner",
        "RunnersController.SetRunnerOwner",
        "RunnersController.PutConversations",

        // A person's own conversations with a runner they own, never a key's. See ConversationsController.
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

        // What each person may see of the projects: an admin's, and a person's
        // alone, since a key that could write a scope could widen its own
        // owner's view. See ScopesController.
        "ScopesController.GetScopes",
        "ScopesController.GetScope",
        "ScopesController.PutScope",

        // The chat workspaces and the bot tokens behind them: an admin's, and a
        // person's alone, since a key that could read or write one could speak for
        // the install. See ChatController.
        "ChatController.GetWorkspaces",
        "ChatController.ConnectWorkspace",
        "ChatController.ReplaceToken",
        "ChatController.PutAppToken",
        "ChatController.RemoveAppToken",
        "ChatController.RemoveWorkspace",
        "ChatController.GetManifest",
        "ChatController.GetDelivery",
        "ChatController.PutProjects",
        "ChatController.PutFilingColumn",
        "ChatController.PutJoinPublicChannels",
        "ChatController.PutTypeEmoji",
        "ChatController.PutFilingEmoji",
        "ChatController.GetChannels",
        "ChatController.GetManifestChanges",
        "ChatController.GetRooms",
        "ChatController.CreateRoom",
        "ChatController.PatchRoom",
        "ChatController.RemoveRoom",
        "ChatController.PostTestMessage",
        "ChatController.GetLinks",
        "ChatController.RemoveLink",
        "ChatReportSchedulesController.PutReportSchedule",
        "ChatReportSchedulesController.DeleteReportSchedule",
        "ChatReportSchedulesController.GetNextPost",
        "ChatReportSchedulesController.PostReport",
        "ChatFlowReportController.PostFlowReport",
        "ChatReadinessPostController.PostReadiness",
        "ChatFlowSchedulesController.PutFlowSchedule",
        "ChatFlowSchedulesController.DeleteFlowSchedule",
        "ChatFlowSchedulesController.GetNextFlowPost",
        "ChatFlowSchedulesController.GetFlowSchedules",
        "ChatReadinessSchedulesController.PutReadinessSchedule",
        "ChatReadinessSchedulesController.DeleteReadinessSchedule",
        "ChatReadinessSchedulesController.GetNextReadinessPost",

        // Choosing a home screen is a person's own, never a key's or a
        // keyless runner's. See MeHomeController.PutHome. So is the clock:
        // MeClockController.PutClock.
        "MeAwayController.DeleteAway",
        "MeAwayController.PutAway",
        "MeClockController.PutClock",
        "MeHomeController.PutHome",
        "MeReadinessViewsController.DeleteView",
        "MeReadinessViewsController.GetViews",
        "MeReadinessViewsController.PatchView",
        "MeReadinessViewsController.PostView",
        "MeReadinessViewsController.PutOpens",
        "MeVisitController.PutAmbitions",
        "MeVisitController.PutReadiness",
        "MeWorkSessionsController.Add",
        "MeWorkSessionsController.AddEntry",
        "MeWorkSessionsController.ClockIn",
        "MeWorkSessionsController.ClockOut",
        "MeWorkSessionsController.Delete",
        "MeWorkSessionsController.DeleteEntry",
        "MeWorkSessionsController.Get",
        "MeWorkSessionsController.GetRunning",
        "MeWorkSessionsController.List",
        "MeWorkSessionsController.MonthTickets",
        "MeWorkSessionsController.MonthCsv",
        "MeWorkSessionsController.Patch",
        "MeWorkSessionsController.PatchEntry",
        "MeWorkSessionsController.PutRounding",

        // A person's own Slack links, never a key's or a keyless runner's. See MeChatController.
        "MeChatController.ConfirmLink",
        "MeChatController.DeleteLink",
        "MeChatController.Get",
        "MeChatController.GetMembers",
        "MeChatController.GetSuggestion",
        "MeChatController.PostLink",
        "MeChatController.PutLink",

        // Running a backup is the operator's own act, never a key's or a
        // keyless runner's. See BackupController.PostBackupRun.
        "BackupController.PostBackupRun",

        // The part's settings are an admin's, and its notebook is corrected and deleted from by a person alone:
        // a key reads the notebook and writes it only through a pass. See PartsController.
        "PartsController.PutPart",
        "PartsController.PatchThread",
        "PartsController.DeleteThread",
        // Asking the part to look is a person's: it spends one of the day's passes.
        "PartsController.AskForLook",
        // So is an answer to what the part proposed, and a level is an admin's: no key sets how far the part may go.
        "PartsController.PutLevel",
        "PartProposalsController.List",
        "PartProposalsController.Press",
        "PartProposalsController.Undo",
        "WipController.PutWip",
        // The assignee write left this list for the lists: it accepts a key only so that a key reads 404 for
        // a todo, and refuses one itself - 403 key_not_accepted - for every issue a key can see. See
        // AssigneeController.PutIssueAssignee and TheWrite_RefusesAKey_InTheActionRatherThanTheGate.
        "IssueExpediteController.PutIssuePriority",
        "IssueExpediteController.PutIssueExpedite",
        "IssueLookAgainController.PutIssueLookAgain",

        // A key filing work for itself is the loop the goose must never become:
        // the goose says what it saw, and a person decides to act on it. The
        // sibling trunk-build route accepts a key at the project's own auto-heal
        // settings; this one has no setting a key could read, so it takes none.
        "GooseFindingBugController.PostBug",

        // The night train's edge, now three levels instead of a flag - HA-470.
        "IssuePreApprovalController.PutIssueExpress",
        "IssuePreApprovalController.PutIssuePreApproval",
        "IssueLocalModelController.PutIssueLocalModel",
        "IssueDesignController.PutIssueDesign",
        // Marking a ticket to be split, and taking it back - a person's call. IssueSplitRequestController.
        "IssueSplitRequestController.PutSplitRequest",
        "IssueSplitRequestController.DeleteSplitRequest",
        "IssueTrunkFixController.PutIssueTrunkFix",
        "IssueTitleLevelController.PutIssueTitleLevel",
        "QuestionClockController.PutQuestionClock",
        "QuestionLevelController.PutQuestionLevel",
        "QuestionPromoteController.Promote",
        "IssueStallController.PutHold",
        "StatusesController.PutExpressSkips",
        "StatusesController.PutParentPulls",

        // Where an agent's own issues are born, which the loop must not be
        // able to move for itself.
        "StatusesController.PutAgentFiles",

        // The column where code gets written, which the loop must not be able
        // to move for itself.
        "StatusesController.PutImplementation",

        // Who may move work into this column - HA-293's gate.
        "StatusesController.PutProtected",

        // What the loop does once it's there - HA-289's epic.
        "StatusesController.PutMergesPullRequest",

        // A column's own runner tags - the operator's to set, a column
        // having no owner to check instead.
        "StatusesController.PutRunnerTags",
        "ProjectsController.PutRepositories",
        "ProjectsController.PutLogo",
        "ProjectsController.DeleteLogo",
        "ProjectsController.PutMember",
        "ProjectsController.DeleteMember",
        "ProjectsController.ClaimProject",
        "ProjectsController.PutLanding",
        "TrainsController.Restart",
        "ProjectsController.PostReflect",
        "ProjectsController.PutPlaybooksSource",
        "ProjectsController.PutReflection",
        "ProjectsController.PutFeed",
        "ProjectsController.PutScreening",
        "ProjectsController.PutShaping",
        "ProjectsController.PutClimbs",
        "ProjectsController.PutAgentAllowance",
        "ProjectsController.PutRunnerTags",
        "ProjectsController.PutBindsTracker",
        "ProjectsController.PutStoriesOnEpics",
        "ProjectsController.PutCheckApprovesMerge",
        "ProjectsController.PutNoCodeCloses",
        "ProjectsController.PutRunnersWorkContributions",
        "ProjectsController.PutFilesContributions",
        "ProjectsController.PutFilesSecondTryTickets",
        "ProjectsController.PutAllowsUnsignedCommits",
        "ProjectsController.PutKeysPickModels",
        "ProjectsController.PutDecisionsLimit",
        "ProjectsController.PutQuestionClock",
        "ProjectsController.PutOnePrPolicy",
        "ProjectsController.PutPriority",
        "ProjectLadderController.PutLadder",
        "LadderProposalsController.ApproveProposal",
        "LadderProposalsController.RejectProposal",

        // A person sets a runner aside from one project's train, and puts it back: who drives a project is for its
        // owners and admins to say, never a key.
        "TrainsController.SetAside",
        "TrainsController.PutBack",
        "TrainsController.PutDriver",
        "TrainsController.ClearDriver",

        // The words on a project's progress report are a person's own. See
        // ProjectReportNoteController.
        "ProjectReportNoteController.PutReportNote",

        // A weave press spends a breakdown session at the largest model -
        // a person's to press, not an agent's. See DreamWeaveController.
        "DreamWeaveController.PostWeave",

        // A shaping press files a draft ambition and spends a shaping session
        // on it - a person's to press, not an agent's. See DreamShapeController.
        "DreamShapeController.PostShape",

        // Putting an area's goal on the board files an ambition for its gap - a
        // person's to press, not an agent's. See AreaSlotController.
        "AreaSlotController.PostSlot",
        "AttachmentsController.DeleteAttachment",
        "SettingsController.GetHatchSettings",
        "SettingsController.PutHatchSettings",
        // Choosing holidays is an admin's to do, never a key's or a runner's. See HolidaysController.
        "HolidaysController.PatchHolidays",
        // An admin's read of which lists exist: no key's, since a key has no business knowing a list is there.
        "ListsController.GetAllLists",
        "ServingBuildsController.Get",
        "ListsController.HandListOver",
        "ListsController.DeleteListForAdmin",
    ];

    /// <summary>
    /// The audit of what an API key may reach: every action whose attribute
    /// sets AcceptKey, which is the only thing that lets a key in. Adding
    /// a route here is a decision about what an agent may do unattended, not a
    /// bookkeeping step - make it on purpose.
    /// </summary>
    private static readonly string[] AcceptsKey =
    [
        // The runner's side of a conversation. See ConversationTurnsController.
        "ConversationTurnsController.Next",
        "ConversationTurnsController.Pieces",
        "ConversationTurnsController.End",
        "ConversationTurnsController.Takeover",
        "ConversationTurnsController.Standing",
        "ConversationTurnsController.Returned",
        "ConversationTakeoverController.Take",
        "ConversationTakeoverController.Give",
        "ConversationTakeoverController.Offer",
        "ActivityController.GetActivity",
        "AssigneeController.GetAssignees",
        "AssigneeController.PutIssueAssignee",
        // Like the assignee write: the gate lets a key in and the action refuses all but two of its writes.
        "IssueHumanWorkController.PutIssueHumanWork",
        "AttachmentsController.GetAttachment",
        "AttachmentsController.GetAttachments",
        "AttachmentsController.PostAttachment",
        "AttentionController.GetAttention",
        "GooseActionsController.ListActions",
        "GooseController.GetRun",
        "GooseController.ListFindings",
        "GooseController.ListRuns",
        "PartPassesController.GetPass",
        "PartPassesController.Next",
        "PartPassesController.End",
        "PartsController.GetPart",
        "PartsController.ListLooks",
        "PartsController.ListPasses",
        "PartsController.ListThreads",
        // The levels and their record: a key reads them as it reads the part's other record.
        "PartsController.ListActions",
        "BackupController.GetBackup",
        "BallotController.GetBallot",
        "WaitingController.GetWaiting",
        "AmbitionsController.GetAmbitions",
        "AmbitionsController.GetChanges",
        "AmbitionsController.GetProgress",
        "AmbitionsController.GetReport",
        "AmbitionsController.GetReportPdf",
        "BoardController.GetBoard",
        "BoardController.GetCards",
        "BoardHealthController.GetBoardHealth",
        "BroughtCurrentController.PutBroughtCurrent",
        "BuildCheckController.PutBuildCheck",
        "ChangelogController.GetChangelog",
        "ChangelogController.GetChangelogFile",
        "DependencyFileController.GetDependencyFiles",
        "DependencyFileController.PutDependencyFile",
        "ChangelogFileController.GetChangelogFiles",
        "ChangelogFileController.PutChangelogFile",
        "DreamsController.AddDream",
        "DreamsController.DeleteDream",
        "DreamsController.EditDream",
        "DreamsController.GetDreams",
        "ImagesController.GetImage",
        "ImportController.Import",
        "ImportController.Preview",
        "ImportController.PreviewText",
        "AreaNumbersController.DeleteNumbers",
        "AreaNumbersController.GetNumbers",
        "AreaNumbersController.PostNumbers",
        "AreaNumbersController.PutNumber",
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
        "CapabilitiesController.DeleteCapability",
        "CapabilitiesController.GetEvents",
        "CapabilitiesController.GetVerdicts",
        "CapabilitiesController.PatchCapability",
        "CapabilitiesController.PostVerdict",
        "ProjectCapabilitiesController.GetCapabilities",
        "ProjectCapabilitiesController.PostCapability",
        "IssueCapabilitiesController.DeleteCapability",
        "IssueCapabilitiesController.GetCapabilities",
        "IssueCapabilitiesController.GetVerdicts",
        // What a session handed a brainstorm reads: a read, open to a key because the session on the brainstorm row is the one that wants it.
        "IssueBrainstormController.GetBrainstorm",
        "IssueBudgetController.GetIssueBudget",
        "IssueCapabilitiesController.PatchCapability",
        "IssueCapabilitiesController.PostCapability",
        "IssueCapabilitiesController.PostVerdict",
        "IssueCapabilitiesController.PutOrder",
        "IssueChangesController.GetChanges",
        "IssueChangesController.PostOutcome",
        "IssueClaimController.Heartbeat",
        "IssueClaimController.ReleaseClaim",
        "IssueClaimController.TakeClaim",
        "IssueContributionController.PutIssueContribution",
        "IssueDangerousController.PutIssueDangerous",
        "IssueDependenciesController.AddDependency",
        "IssueDependenciesController.RemoveDependency",
        "IssueDesignController.PostIssueDesigned",
        "IssueDreamsController.GetIssueDreams",
        "IssueDreamsController.PutIssueDreams",
        "IssueAttachmentsController.PostIssueAttachment",
        "IssueScreeningController.GetScreening",
        "IssueShapingController.GetShaping",
        "IssueSplitController.GetSplit",
        // The one split-mark route a key reaches: a session declining, on the claim it holds.
        "IssueSplitRequestController.PostSplitDeclined",
        // Open to a key across the line of a claim it already holds - see IssueSplitWriteController.
        "IssueSplitWriteController.PostSplit",
        "IssueServesController.GetServes",
        "IssueServesController.PutServes",
        "IssueMessagesController.Deliver",
        "IssueNoCodeController.PutIssueNoCode",
        "IssueStopgapController.PutIssueStopgap",
        "IssueHumanNoteController.PutIssueHumanNote",
        // Open to a key, on a narrower rule than a person's: the project's owner
        // turns it on, and a key may only set or lower. See IssuePicksController.
        "IssuePicksController.PatchIssuePicks",
        "IssueWaitingPullRequestController.PutWaitingPullRequest",
        "IssueOnePrController.PutIssueOnePr",
        "IssuePassesController.GetPasses",
        "IssueReleaseNoteController.PutIssueReleaseNote",
        "IssueRemandController.Remand",
        "IssueRunnerOmissionsController.DeleteOmittedRunner",
        "IssueRunnerOmissionsController.PutOmittedRunner",
        "IssueRunnerTagsController.PutIssueRunnerTags",
        "IssueThreadController.AddComment",
        "IssueThreadController.GetComments",
        "IssueThreadController.GetEvents",
        "IssueThreadController.PutCommentSent",
        "IssueTimeController.GetTime",
        "IssueWorkLogController.GetWorkLog",
        "IssueWorkLogController.PostEntry",
        "IssuesController.BulkEdit",
        "IssuesController.CreateIssue",
        "IssuesController.DeleteIssue",
        "IssuesController.GetIssue",
        "IssuesController.MoveIssue",
        "IssuesController.PatchIssue",
        "IssuesController.SearchIssues",
        "LandingController.PutLanding",
        // Lists: a key is let in so that it reads a 404 for a list, as it does for a key no list has, and not a 403
        // that says the list is there. POST refuses it in the action. See ListsController.
        "ListsController.AddTodo",
        "ListsController.CreateList",
        "ListsController.DeleteAgent",
        "ListsController.DeleteList",
        "ListsController.DeleteMember",
        "ListsController.GetHeard",
        "ListsController.GetList",
        "ListsController.GetListFull",
        "ListsController.GetLists",
        "ListsController.GetReport",
        "ListsController.GetReportPdf",
        "ListsController.GetTodos",
        "ListsController.PatchList",
        "ListsController.PutAgent",
        "ListsController.PutMember",
        "ListsController.PutToday",
        // A todo's state: a key is let in so that it reads a 404 for a todo, which does not exist to it. See TodosController.
        "TodosController.GetMine",
        "TodosController.PostTodoHandoff",
        "TodosController.PutTodoInbox",
        "TodosController.PutTodoPlace",
        "TodosController.PutTodoState",
        "TodoWaitsController.DeleteWait",
        "TodoWaitsController.PutWait",
        // A queue of todo changes: a key is let in for the same reason, and reads each change as one about a todo that does not exist. See TodoChangesController.
        "TodoChangesController.PostChanges",
        "LocalModelsController.GetLocalModels",
        "MeController.GetMe",
        "MergeCheckController.PutMergeCheck",
        "HolidaysController.GetHolidays",
        "PeckController.GetPeck",
        "PitchesController.AddPitch",
        "PitchesController.AddPitchBatch",
        "PitchVerdictsController.PostVerdict",
        "PitchVerdictsController.PostVerdictBatch",
        "PitchesController.GetPitch",
        "PitchesController.GetPitches",
        "PitchesController.GetPitchSources",
        "PlanController.GetIssuePlan",
        "PlanController.GetPlan",
        "PlaybookFileController.GetPlaybookFiles",
        "PlaybookFileController.PutPlaybookFile",
        "PlaybookProposalsController.GetProposal",
        "PlaybookProposalsController.GetProposals",
        "PlaybookProposalsController.SubmitProposal",
        "PlaybooksController.GetPlaybooks",
        "ProjectKnownFailuresController.GetKnownFailures",
        "ProjectKnownFailuresController.PostKnownFailure",
        "ProjectKnownFailuresController.RetireKnownFailure",
        "ProjectReportNoteController.GetReportNote",
        "ProjectsController.CreateProject",
        "ProjectsController.DeleteProject",
        "ProjectsController.GetFeeds",
        "ProjectsController.GetScreenings",
        "ProjectLadderController.GetHistory",
        "ProjectLadderController.GetLadder",
        "LadderProposalsController.GetProposal",
        "LadderProposalsController.GetProposals",
        "LadderProposalsController.ProposeLadder",
        "ProjectsController.GetLogo",
        "ProjectsController.GetMembers",
        "ProjectsController.GetProjects",
        "ProjectsController.GetRepositories",
        "ProjectsController.PatchProject",
        "PullRequestStateController.PutPullRequestState",
        "QuestionOverturnController.Overturn",
        "QuestionsController.GetIssueQuestions",
        "QuestionsController.GetQuestions",
        "ReadinessController.Get",
        "ReadinessController.GetAreaPage",
        "ReadinessController.GetAreas",
        "ReadinessController.GetReadinessPdf",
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
        "RunnersController.GetRunner",
        "RunnersController.GetRunnerFailures",
        "RunnersController.GetRunnerStates",
        "RunnersController.GetRunners",
        "RunnersController.Heartbeat",
        "RunnersController.SessionHeartbeat",
        "RunnersController.EndSession",
        "RunnersController.PutRefusedModels",
        "SearchController.GetSearch",
        "SearchController.GetSearchCsv",
        "GoToController.GetGoTo",
        "SettingsController.GetClaudeToken",
        "SettingsController.GetCredential",
        "StatusesController.CreateStatus",
        "StatusesController.DeleteStatus",
        "StatusesController.GetStatuses",
        "StatusesController.PatchStatus",
        "TrunkBuildBugController.PostBug",
        "SecondTriesController.PostSecondTries",
        "TrunkBuildController.GetTrunkBuilds",
        "TrunkBuildController.PutTrunkBuild",
        "TrainsController.Get",
        "TrainsController.RestartHeard",
        "UtilizationController.Get",
        "DiagnosticsController.GetRequests",
        "DiagnosticsController.GetProcess",
        "VerdictsController.PostVerdict",
        "WipController.GetWip",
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
        "ChatReportSchedulesController.GetReportSchedules",
        "ChatReadinessSchedulesController.GetReadinessSchedules",
    ];

    /// <summary>Hatch routes that are the operator's, mirroring <see cref="UserOutsideHatch"/>.</summary>
    private static readonly string[] AdminInHatch =
    [
        // Admin and a key, both: the table of routes and the process's pressure are
        // the install's, not a project's, and a session holding a key reads them
        // without the logs or the database.
        "DiagnosticsController.GetRequests",
        "DiagnosticsController.GetProcess",
        // The board's part is set by an admin alone, and by no key.
        "PartsController.PutPart",
        // So is how far it may go on its own with each kind of action.
        "PartsController.PutLevel",
        "RunnersController.SetRunnerOwner",
        "ScopesController.GetScopes",
        "ScopesController.GetScope",
        "ScopesController.PutScope",
        "ChatController.GetWorkspaces",
        "ChatController.ConnectWorkspace",
        "ChatController.ReplaceToken",
        "ChatController.PutAppToken",
        "ChatController.RemoveAppToken",
        "ChatController.RemoveWorkspace",
        "ChatController.GetManifest",
        "ChatController.GetDelivery",
        "ChatController.PutProjects",
        "ChatController.PutFilingColumn",
        "ChatController.PutJoinPublicChannels",
        "ChatController.PutTypeEmoji",
        "ChatController.PutFilingEmoji",
        "ChatController.GetChannels",
        "ChatController.GetManifestChanges",
        "ChatController.GetRooms",
        "ChatController.CreateRoom",
        "ChatController.PatchRoom",
        "ChatController.RemoveRoom",
        "ChatController.PostTestMessage",
        "ChatController.GetLinks",
        "ChatController.RemoveLink",
        "ChatReportSchedulesController.PutReportSchedule",
        "ChatReportSchedulesController.DeleteReportSchedule",
        "ChatReportSchedulesController.GetNextPost",
        "ChatReportSchedulesController.PostReport",
        "ChatFlowReportController.PostFlowReport",
        "ChatReadinessPostController.PostReadiness",
        "ChatFlowSchedulesController.PutFlowSchedule",
        "ChatFlowSchedulesController.DeleteFlowSchedule",
        "ChatFlowSchedulesController.GetNextFlowPost",
        "ChatFlowSchedulesController.GetFlowSchedules",
        "ChatReadinessSchedulesController.PutReadinessSchedule",
        "ChatReadinessSchedulesController.DeleteReadinessSchedule",
        "ChatReadinessSchedulesController.GetNextReadinessPost",
        "ListsController.GetAllLists",
        "ServingBuildsController.Get",
        "ListsController.HandListOver",
        "ListsController.DeleteListForAdmin",
    ];

    private static readonly string[] UserOutsideHatch =
    [
        "PeopleController.GetAll",
        "PeopleController.Get",
        "PeopleController.GetPhoto",
    ];

    [Fact]
    public void EveryGuardedActionAsksForTheLevelItWasAuditedAt()
    {
        foreach (var (name, method) in GuardedActions())
        {
            var attribute = RequiredRole(method)!;
            var expected = (IsHatch(method) && !AdminInHatch.Contains(name)) || UserOutsideHatch.Contains(name) ? PersonRole.User : PersonRole.Admin;

            Assert.True(expected == attribute.Minimum, $"{name} asks for {attribute.Minimum}, audited at {expected}");
        }
    }

    [Fact]
    public void HatchRoutesAcceptTheKeyExactlyWhereTheyDidBefore()
    {
        foreach (var (name, method) in GuardedActions())
        {
            var accepts = RequiredRole(method)!.AcceptKey;
            var expected = IsHatch(method) && !PersonOnly.Contains(name);

            Assert.True(expected == accepts, $"{name} accepts a key: {accepts}, audited at {expected}");
        }
    }

    [Fact]
    public void TheRoutesThatAcceptAKeyAreExactlyTheCheckedInList()
    {
        var actual = GuardedActions()
            .Where(a => RequiredRole(a.Method)!.AcceptKey)
            .Select(a => a.Name)
            .ToHashSet();

        foreach (var name in actual.Except(AcceptsKey).OrderBy(n => n, StringComparer.Ordinal))
        {
            Assert.Fail($"{name} accepts a key, and is not in the audited list");
        }

        foreach (var name in AcceptsKey.Except(actual).OrderBy(n => n, StringComparer.Ordinal))
        {
            Assert.Fail($"{name} is in the audited list of routes that accept a key, and does not");
        }
    }

    /// <summary>
    /// Splitting an epic is open to a key across the line of a claim it already holds - see
    /// IssueSplitWriteController. Every other route that sets or lifts a priority stays a person's, raising
    /// nothing a key could set: the gate refuses a key on each, named here one at a time so a route moved into
    /// <see cref="AcceptsKey"/> later has to pass this test to leave the list below.
    /// </summary>
    [Theory]
    [InlineData(typeof(IssueExpediteController), nameof(IssueExpediteController.PutIssuePriority), "PUT", "/api/issues/AER-1/priority")]
    [InlineData(typeof(IssueExpediteController), nameof(IssueExpediteController.PutIssueExpedite), "PUT", "/api/issues/AER-1/expedite")]
    [InlineData(typeof(IssueLookAgainController), nameof(IssueLookAgainController.PutIssueLookAgain), "PUT", "/api/issues/AER-1/look-again")]
    [InlineData(typeof(ProjectsController), nameof(ProjectsController.PutPriority), "PUT", "/api/projects/1/priority")]
    [InlineData(typeof(IssuePreApprovalController), nameof(IssuePreApprovalController.PutIssuePreApproval), "PUT", "/api/issues/AER-1/pre-approval")]
    [InlineData(typeof(IssuePreApprovalController), nameof(IssuePreApprovalController.PutIssueExpress), "PUT", "/api/issues/AER-1/express")]
    [InlineData(typeof(IssueSplitSeenController), nameof(IssueSplitSeenController.PostSeen), "POST", "/api/issues/AER-1/split/seen")]
    [InlineData(typeof(IssueChangeDecisionController), nameof(IssueChangeDecisionController.PostDecision), "POST", "/api/issues/AER-1/changes/outcomes/1/decision")]
    public async Task AKey_IsRefusedOnEveryOtherPriorityOrPreApprovalRoute(Type controller, string methodName, string httpMethod, string path)
    {
        var method = controller.GetMethod(methodName)!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>() ?? controller.GetCustomAttribute<RequireRoleAttribute>()!;
        Assert.False(attribute.AcceptKey);

        var apiKey = new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "Claude", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("hatch_ak_secret"), CreatedAt = DateTimeOffset.UtcNow,
        };
        var context = new DefaultHttpContext();
        context.SetApiKey(apiKey);
        var options = Options.Create(new AuthOptions { Enabled = true });
        var caller = new CallerIdentity(
            new HttpContextAccessor { HttpContext = context }, new StubAuthService(null), options, new StubSiteSettings());
        var gate = new RoleGate(caller, options, NullLogger<RoleGate>.Instance);

        var verdict = await gate.EvaluateAsync(httpMethod, path, null, attribute.Minimum, attribute.AcceptKey, default);

        Assert.False(verdict.IsAllowed);
        Assert.Equal(RoleDecision.KeyNotAccepted, verdict.Reason);
    }

    /// <summary>
    /// A method-level attribute does not replace a class-level one - MVC runs
    /// both - so "the method wins" would be a claim about something that does
    /// not happen. Nothing may carry both.
    /// </summary>
    [Fact]
    public void NoActionCarriesARoleOnBothTheMethodAndItsController()
    {
        foreach (var (name, method) in GuardedActions())
        {
            Assert.False(
                method.GetCustomAttribute<RequireRoleAttribute>() is not null
                && method.DeclaringType!.GetCustomAttribute<RequireRoleAttribute>() is not null,
                $"{name} carries a role on the method and the class");
        }
    }

    [Fact]
    public void TheConsideredExceptionsAreStillOpen()
    {
        var open = ActionsWhere(guarded: false).ToHashSet();

        foreach (var action in DeliberatelyOpen)
        {
            Assert.Contains(action, open);
        }
    }

    /// <summary>
    /// Guards the lists themselves: every name in them has to be a real action,
    /// or a rename turns an audited endpoint into an unaudited one and both
    /// tests above keep passing while the entry sits there meaning nothing.
    /// </summary>
    [Fact]
    public void EveryNameInBothListsStillNamesAnAction()
    {
        var all = ActionsWhere(guarded: true).Concat(ActionsWhere(guarded: false)).ToHashSet();

        foreach (var action in Guarded.Concat(DeliberatelyOpen).Concat(AcceptsKey))
        {
            Assert.Contains(action, all);
        }
    }

    private static IEnumerable<(string Name, MethodInfo Method)> AllActions() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m => ($"{t.Name}.{m.Name}", m)));

    private static IEnumerable<(string Name, MethodInfo Method)> GuardedActions() =>
        AllActions().Where(a => RequiredRole(a.Method) is not null);

    private static IEnumerable<string> ActionsWhere(bool guarded) =>
        AllActions().Where(a => (RequiredRole(a.Method) is not null) == guarded).Select(a => a.Name);

    private static bool IsHatch(MethodInfo action) =>
        action.DeclaringType!.Namespace == "Hatch.Api.Modules.Hatch";

    /// <summary>An attribute on the controller covers every action in it - which is how SettingsController is guarded whole.</summary>
    private static RequireRoleAttribute? RequiredRole(MethodInfo action) =>
        action.GetCustomAttribute<RequireRoleAttribute>()
        ?? action.DeclaringType!.GetCustomAttribute<RequireRoleAttribute>();
}
