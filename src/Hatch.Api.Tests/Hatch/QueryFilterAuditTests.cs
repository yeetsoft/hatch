using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every <c>IgnoreQueryFilters()</c> in the API, listed with the reason it is
/// there, the way <c>AdminSurfaceTests</c> lists what stays open. A call
/// anywhere else fails the build until somebody writes the sentence.
/// </summary>
/// <remarks>
/// An opt-out reads rows the caller's scope does not hold, so each one has to
/// answer for what it lets out: a count, a rank, an id, bytes of a file the
/// same for every caller - never a hidden row's content. The list is the
/// reviewer's whole attention for that question.
/// </remarks>
public class QueryFilterAuditTests
{
    /// <summary>What a method that reads past the filters does about a list's rows.</summary>
    private enum ListRule
    {
        /// <summary>It narrows the read to boards with <c>.BoardsOnly(</c>, so a list's row never leaves it.</summary>
        LeftOut,

        /// <summary>It reads a list on purpose, and its sentence says what of the list leaves.</summary>
        Reads,
    }

    /// <summary>
    /// <c>File.Method</c>, how many calls it holds, what it does about a list,
    /// and why each may see every project. The count is exact: a second call in
    /// a listed method is a new decision and needs its own sentence. The list
    /// rule is per method, not per call: a <c>LeftOut</c> method holds
    /// <c>.BoardsOnly(</c>, a <c>Reads</c> one has a sentence naming the list.
    /// </summary>
    private static readonly Dictionary<string, (int Calls, ListRule List, string Why)> Sites = new()
    {
        ["ListFullRead.ReadNamedTicketsAsync"] = (1, ListRule.LeftOut,
            "A wait on a ticket of a board the caller cannot see still shows that the todo waits and whether it "
            + "landed, so a todo that waits on it does not read as free. The read carries no key, title or column "
            + "of it, and narrows to boards, so a list's todo is never read this way."),
        ["IssueWipLimitController.PatchIssueWipLimit"] = (1, ListRule.LeftOut,
            "Whether a work ticket has any child, which decides whether it takes a limit on its children at once. A child "
            + "in a project the caller cannot see still counts, as it does in the WIP load, so a scoped read would refuse a "
            + "limit the load then applies. What leaves is that a child exists, which the ticket already tells every reader "
            + "of it, never its key or title. List: the read is narrowed to boards, so a list's todo is never read this way."),
        ["IssueSplitRequestController.PutSplitRequest"] = (1, ListRule.LeftOut,
            "Whether a ticket has any child, which decides whether it may be marked to be split. A child in a project the "
            + "caller cannot see still counts, as it does for the split the mark asks for, so a scoped read would mark a "
            + "ticket that already has tickets under it. What leaves is that a child exists, which the ticket already tells "
            + "every reader of it, never its key or title. List: the read is narrowed to boards, so a list's todo is never "
            + "read this way."),
        ["WorkSessions.ResolveAsync"] = (1, ListRule.LeftOut,
            "A key in a work session's purpose or a note can name a ticket of a board the caller cannot see, so "
            + "the session still says one was named rather than silently dropping it. The read carries only the "
            + "project key and the number already in the text, never the ticket's title, type or column, and "
            + "narrows to boards, so a list's todo is never read this way."),
        ["SplitPlans.ReadAsync"] = (1, ListRule.LeftOut,
            "Every dependency edge of the boards, for the plan of a split (HA-4139). A ticket in a project the reader "
            + "cannot see still waits on one that would move, so a plan that left its edge out would offer a split that "
            + "leaves it behind. What leaves of a hidden ticket is a count, a refusal that names nothing, and its part "
            + "in an opaque digest, never a key or title. List: the read is narrowed to boards, so a list's edge never leaves it."),
        ["ListReport.ReadTicketsAsync"] = (1, ListRule.LeftOut,
            "The tickets a list's todos sent to engineering are counted whether or not the reader may see them, so a "
            + "report does not read short to a member scoped out of a board. The read takes ids, times and the column's "
            + "two flags, and no key, title, type or column name, which come from a second read through the filters. "
            + "What leaves of a hidden ticket is a count, a blank row and whether it had landed. It narrows to boards, "
            + "so a list's todo is never read this way."),
        ["AncestorChains.ForAsync"] = (1, ListRule.LeftOut,
            "A merge-train poll's rows and the issues above them, read a level at a time for the priority and "
            + "one-pull-request walks. A level on an ancestor in a project the caller cannot see still applies, "
            + "and a story there still holds the pull request its task waits on, so a read that left one out "
            + "would rank two callers' trains differently. It reads only the poll's own ids and their parents; "
            + "what leaves is a level, a flag and a key the route already holds, never the hidden issue's content."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["QuestionDanger.AmongAsync"] = (1, ListRule.LeftOut,
            "Whether a question's issue or an ancestor is flagged dangerous, read for the sweep and for a question's "
            + "own forecast alike. An ancestor's flag in a project the caller cannot see still makes the question wait "
            + "for a person, so a scoped read that left it out would forecast a settling the sweep would then refuse. "
            + "The walk's own ids are already the caller's; only the levels of parents above them take the filters off. "
            + "What leaves is a boolean per id, never a hidden ancestor's title or key."
            + " List: the walk is narrowed to boards, so a list's ancestor never leaves it."),
        ["WaitingGraph.LoadAsync"] = (2, ListRule.LeftOut,
            "The open tickets that cannot move until something clears, and the dependency edges between them, read across the "
            + "whole house: a ticket in a project the caller cannot see is still held, so a count that left it out would say "
            + "a different number to two readers of one waiting item. What leaves is a count, never a key, title or column of "
            + "a hidden ticket. Both reads narrow to boards, so a list's todo is never read this way."),
        ["LetGo.CountsAsync"] = (1, ListRule.LeftOut,
            "How many times in a row each stalled issue has been let go, for the WIP load (HA-3456), which is the "
            + "house's and not the reader's: a stall on an issue in a project the caller cannot see still parks it, "
            + "so a count that left its trail out would read the load differently for two callers. It reads only the "
            + "trail of the ids it is handed, from the one tree, and what leaves is the load's count of parked issues, "
            + "never a key, title or event. List: the read is narrowed to boards, so a list's events never leave it."),
        ["Wip.ReadAsync"] = (1, ListRule.LeftOut,
            "The repositories every board binds, to build each project's dependency requirement for the WIP load "
            + "(HA-3456), which is the house's and not the reader's: a project the caller cannot see still asks its "
            + "runners for what its repositories declare, and a load that left it out would park less for a scoped "
            + "caller than for an unscoped one. What is read is a canonical name and a base branch, and what leaves "
            + "is a count of parked issues and of runners, never a key or title. List: the read is narrowed to boards, so a list's "
            + "repository never leaves it."),
        ["Questions.WaitingLevelsAsync"] = (1, ListRule.LeftOut,
            "The strictest open question per issue, read for the priority tree. A question on an ancestor in a "
            + "project the caller cannot see still holds the work beneath it, so a read that left it out would "
            + "honour no question there. What leaves is a level and a count, which the dispatcher folds into a "
            + "sentence naming the ancestor's key, as it does for a dangerous reason."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Questions.Comments"] = (1, ListRule.LeftOut,
            "The questions and answers of every board, read for a count that is the house's and not the reader's: what "
            + "a limited project owes is the same whoever asks, and a question or its answer in a project the reader "
            + "cannot see still stands. Nothing leaves but the issue key of each waiting question, and only for a "
            + "project the reader may see."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["PersonClosed.IdsAsync"] = (2, ListRule.LeftOut,
            "Which terminal issues a person moved into their column, read for the same house-wide count of waiting "
            + "questions, so a look back on an issue a person closed in a project the reader cannot see is left out "
            + "as it is for them. The reads take ids that came from a board and return a set of ids, never a row."
            + " List: the reads are narrowed to boards, so a list's issue never leaves them."),
        ["DecisionsOwed.ReadAsync"] = (1, ListRule.LeftOut,
            "The projects that have a decisions limit, read past the filters so the count is the house's: a project "
            + "the reader cannot see still owes what it owes, and a caller narrows what it shows to the projects the "
            + "reader sees. What leaves is a key, a limit and the issue keys of what is owed, only for a visible project."
            + " List: the read is narrowed to boards, so a list never leaves it."),
        ["DecisionsOwed.WaitingOnApproverAsync"] = (3, ListRule.LeftOut,
            "The tickets in review of the limited projects and the merge and build verdicts on them, judged as the "
            + "merge train judges them, so the count of pull requests waiting on an approver is the house's and not "
            + "the reader's. The verdicts are read by the ids of the board issues just read. What leaves is the key of "
            + "each ticket waiting, only for a project the reader may see."
            + " List: the issue read is narrowed to boards, so a list's issue never leaves it."),
        ["Questions.StandingAsync"] = (1, ListRule.LeftOut,
            "Where one question stands, read only when the caller asks it to. A caller that has already judged "
            + "who may answer by other means - the named person's own scope - must not have the question "
            + "vanish because of whose request it runs in. What leaves is a standing: the issue's id, the "
            + "latest answer's author and its kind, to a caller that holds the question's id already."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["CallerScope.ReadAsync"] = (1, ListRule.Reads,
            "The projects a named person's scope row chooses, joined to the projects that exist so one that is "
            + "gone cannot linger. Which projects a person sees is not for the reader's own scope to narrow: "
            + "a person scoped to one project asking about another person must not read that person's list "
            + "short. What leaves is a set of project ids that the caller then asks about one project."
            + " List: a person's scope names boards, never a list, so a list is not in the set that leaves."),
        ["AnswerQuestions.ForAsync"] = (2, ListRule.LeftOut,
            "The open question an ambition is aimed at, and the work log rows that name a question already "
            + "answered. A question on an issue in a project the caller cannot see still stands beneath the "
            + "ambition, and a session that answered it still counts, so a read that left either out would aim "
            + "two callers at different questions or at one twice. What leaves is the question's key, title and "
            + "body, and only to the caller who is dispatched the ambition above it."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["WorkOutChanges.ForAsync"] = (2, ListRule.LeftOut,
            "The epics an ambition's change is weighed against, and the capabilities each serves. An epic in a "
            + "project the caller cannot see still stands beneath the ambition, so a read that left one out would "
            + "aim two callers at different changes, or at none. What leaves is the epic's key, title, column and "
            + "the positions it serves, and only to the caller who is dispatched the ambition above it."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["OnePrLock.CrossProjectTaskCountAsync"] = (1, ListRule.LeftOut,
            "How many tasks of a story stand in another project. A task in a project the caller cannot see still "
            + "keeps its story from sharing one pull request, so a count that left it out would let a scoped caller "
            + "turn the setting on over it. What leaves is a number, never the hidden task's key."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Wip.EpicsAsync"] = (1, ListRule.LeftOut,
            "An epic's own limit, which is one number whoever asks. Returns the limit and the key it prints."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["RankService.InColumn"] = (1, ListRule.Reads,
            "Rank placement: the column PlaceAsync and BottomAsync read. A column is shared by every project, so a rank placed against only the visible "
            + "cards could land on a hidden card's rank, and a renumber would reorder the two sets against each "
            + "other. What leaves is a rank."
            + " List: a list's issue holds a rank in its column as a board's does, so a rank placed without it could collide; what leaves is a rank, and a list is read for that alone."),
        ["BoardHealthTrail.ReadAsync"] = (3, ListRule.Reads,
            "The newest event of each issue and kind before a time, probed from Issues. The opt-out is query-wide, so "
            + "the probe reaches issues in projects the caller cannot see; it returns only the instants, which the method "
            + "keeps in memory, and the rows at those instants are then read through the caller's own filter, so what "
            + "leaves is the same as the filtered read it replaced. The filter in the probe would join Issues again for "
            + "every issue and kind and so cost a read of Issues per probe. Three calls, one reason: the probe is "
            + "written in two shapes so that a read with no closing time sends the statement it always did, and the "
            + "one with a closing time (HA-2784) adds the first event after it, which is again an instant and nothing "
            + "else."
            + " List: only instants leave, and the rows at those instants are read through the caller's own filter, which hides a list from a caller whose scope does not name it."),
        ["Dispatch.ReadAsync"] = (1, ListRule.LeftOut,
            "The playbooks a scan load carries: every board's and the board-wide rows, whoever asks, so that one load "
            + "serves every caller of the shared copy (HA-3890). The caller's own scope is laid over them afterwards, in "
            + "Dispatch.ForCallerAsync, by the same test the query filter opens with, so what a fold sees of a playbook "
            + "is what the filtered read gave it before."
            + " List: the read is narrowed to boards, so a list's playbook never leaves it."),
        ["Dispatch.ForAsync"] = (2, ListRule.LeftOut,
            "The priority tree every projection leans on. A level on an ancestor there still applies, and a hidden "
            + "issue missing from the tree would read as unpaused and unblocked. The dispatcher reads the tree "
            + "whole, whatever the calling key's owner may see; the projections read it whole too, with the "
            + "reader's own scope laid over it, so what leaves is a level or a flag that a value came from outside "
            + "the scope, never a hidden key. The family gate and the work-in-progress count no longer open their "
            + "own: both take the one tree, and a child or a row in a project the caller cannot see still counts "
            + "through it."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Dispatch.UnmetRowsAsync"] = (1, ListRule.LeftOut,
            "The dependency gate's own edges, the whole board's or one issue's chain. A blocker in a project the caller "
            + "cannot see still blocks. What leaves is an id and a key, and a read that shows a key drops one the "
            + "reader cannot see."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Preemption.AnyOpenEmergencyAsync"] = (2, ListRule.LeftOut,
            "Whether any open issue is at emergency level, on its own row or an ancestor's: the emergency rows, "
            + "then their children a generation at a time. A level on an ancestor in a project the caller cannot "
            + "see still applies to the work beneath it, as the priority tree the scan builds reads it, so a "
            + "filtered read could say no where the scan would have found an emergency issue. What leaves is one "
            + "bool, no row and no key."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Dispatch.SettledPassesAsync"] = (2, ListRule.LeftOut,
            "The family gate's read of which ambitions have had a pass that nothing has since opened room for: "
            + "the work log and the events of the ambitions and their direct epics. An epic in a project the caller "
            + "cannot see still opens or fails to open its ambition's room, so a read that left it out would fold "
            + "or clear the ambition differently for two callers. What leaves is an id and the time a pass ended, "
            + "folded into the one sentence every caller is told."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Dispatch.IdlePassesAsync"] = (3, ListRule.LeftOut,
            "The family gate's read of which settled passes did nothing: the pass rows, then the issues filed and "
            + "the questions asked under each ambition while it ran. An epic or a question in a project the caller "
            + "cannot see still means the pass did something, so a read that left it out would hold the ambition for "
            + "a person for one caller and not for another. What leaves is an id, folded into the one sentence every "
            + "caller is told."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ProjectRepositoryBinding.WinnersAsync"] = (1, ListRule.LeftOut,
            "Which project a repository belongs to. The winner is the same project whoever asks, or two callers "
            + "would file the same outage's bug under different projects. What leaves is an id and a key."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ChangelogFiles.ProjectAsync"] = (3, ListRule.LeftOut,
            "The changelog file, which is the same bytes for every caller - a trunk's own file is judged against "
            + "it, and a scoped caller who got fewer entries would see a file forever behind. It reads every "
            + "project's repositories, closed issues and tree, and returns the entries of a file."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["AmbitionBudget.SpentAsync"] = (1, ListRule.LeftOut,
            "What an ambition has cost: the work log of every issue in its tree (read by DescendantsAsync). A budget is a fact about "
            + "the ambition, not about who asks, so a scoped caller whose scope hides one of its epics must read "
            + "the same figure as everyone else - and the later refusal that stops work on it must not be talked "
            + "past by a narrower read. What leaves is a sum, a count and a flag; no row and no key does."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["AmbitionBudget.DescendantsAsync"] = (1, ListRule.LeftOut,
            "The issue tree an ambition's cost is summed over, and an area's (HA-3929). Which issues sit beneath "
            + "another is a fact about the work, not about who asks, so a scoped caller whose scope hides one of "
            + "them must read the same figure as everyone else. What leaves is never a row: the caller sums over "
            + "the ids and only the sum leaves."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ReadinessReads.CostsAsync"] = (1, ListRule.LeftOut,
            "The work log of every issue an area counts (HA-3929): what each area's work has cost is a fact about "
            + "the work, so a scoped reader must read the same figure as everyone else, and a session in a project "
            + "they cannot see still counts. What leaves is a sum and a count for each area and project, never a "
            + "row, key or title."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["QuestionTrail.ReadAsync"] = (2, ListRule.LeftOut,
            "The questions and answers of every board project, when the caller asks for every project's (HA-3498). The WIP "
            + "report is the house's, as the limit it reads against is, so a scoped reader must get the same counts as "
            + "anyone else, and only counts leave. A caller that does not ask reads on its own filters. Two calls, one "
            + "reason: the comments and the events they are paired with."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["WipReportRead.ReadAsync"] = (1, ListRule.LeftOut,
            "The level each question holds today, for the WIP report (HA-3498), which is the house's and not the "
            + "reader's: a question on an issue in a project the caller cannot see still parks it. What is read is a "
            + "level for a question id the report already holds, and what leaves is a count of parked issues, never a "
            + "key, title or body."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["TimeSplitRead.ReadAsync"] = (2, ListRule.LeftOut,
            "The level each question holds today, for the time split (HA-3510), which reads the house's trail and not the "
            + "reader's: a question on an issue in a project the caller cannot see still parks a ticket they can. What is "
            + "read is a level for a question id the report already holds, and what leaves is seconds, counts, and the key "
            + "and title of a ticket in a project the caller sees, never a question or its body."
            + " The second call reads the category of the finished tickets, when a category is asked for: the rows it "
            + "narrows are the house's, so a scoped caller must read the same figure as everyone else, and what leaves "
            + "is a count or a number of seconds, never the category itself."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["ColumnNormals.ReadAsync"] = (1, ListRule.LeftOut,
            "Every issue, to work out how long a column's stays normally last. A column "
            + "is shared by every project, as its WIP count is, so a scoped reader must get the same normal as "
            + "anyone else - and the first reader to ask fills the cache for everyone. What leaves is a duration, "
            + "never a row."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["PauseTrail.ReadAsync"] = (1, ListRule.LeftOut,
            "the priority changes of cards past normal on the board, of the issues in flight in the board health read, "
            + "and of the stays a column's normal and the flow report's dwell are worked out from, and of the tickets "
            + "the time split counts (and of a project with a decisions limit, its every issue), and of all their "
            + "ancestors, read past the caller's scope because a hidden parent can pause a visible card; only "
            + "seconds worked out from them, and whether a card was paused, leave"
            + " List: the read is narrowed to boards, so a list's event never leaves it."),
        ["ParkedRead.ForAsync"] = (1, ListRule.LeftOut,
            "The question each parked ticket, or the ancestor that pauses it, waits for (HA-4145). A hidden parent can "
            + "park a visible card, and a question can be asked on a ticket the caller cannot see, and either way the card "
            + "still says it waits. What leaves of a hidden ticket is that one fact: ParkedRead.Shown sends its key and the "
            + "question's words only where the caller may see the ticket."
            + " List: the read is narrowed to boards, so a list's ticket never leaves it."),
        ["WhileParkedRead.ForAsync"] = (1, ListRule.LeftOut,
            "The question a ticket that has come back from a pause waited for, its own or the nearest ancestor's "
            + "(HA-4153). A hidden parent can have paused a visible ticket, so the chain is read past the caller's scope "
            + "for one question id. The question itself is then read through the caller's own comments, so a hidden one "
            + "leaves as the fact that the ticket waited, with no key or words."
            + " List: the read is narrowed to boards, so a list's ticket never leaves it."),
        ["PauseTrail.ProjectSpansAsync"] = (2, ListRule.LeftOut,
            "When each project was paused, for the cards, issues and stays whose age leaves paused time out (HA-3747), "
            + "and for the time split, which charges parked time to no reason (HA-4130). "
            + "Two calls: the projects, and each one's level changes in the same statement. "
            + "A project the caller cannot see still pauses a card they can, so the read is over every board project and "
            + "its level changes; only seconds worked out from them, and whether a card was paused, leave, never a "
            + "project's name or an event."
            + " List: the read is narrowed to boards, so a list's project never leaves it."),
        ["Dispatch.ForChainsAsync"] = (1, ListRule.LeftOut,
            "Every issue's parent, priority and setter, for the chain a pause reaches a finished stay through "
            + "(HA-3746). A parent in a project the caller cannot see still pauses a stay they can, and only the "
            + "flow report's dwell figures leave; no row and no key does."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["Dispatch.ForFamilyAsync"] = (4, ListRule.Reads,
            "One issue's own family for a single-issue read (HA-3797): itself, every ancestor above it, its direct "
            + "children, and the runner omissions of the ancestor chain, past the filters the way ForReaderAsync "
            + "already is - a level set on an ancestor in a project the caller cannot see still applies, and "
            + "where the chain holds human work, each open blocker and its ancestors the same way (HA-4182), "
            + "so a hidden blocker still blocks and gives no key. Disclose can still blank a parent or a child beyond the caller's own scope. What leaves of a hidden "
            + "row is a level, a flag and a key, the same as ForReaderAsync, never its title or column. "
            + "A rollup read (HA-3798) asks for the children in full, and then names their own children the way "
            + "it otherwise names the children, so the same flags and keys leave. "
            + "List: no list's row is ever read this way, since a todo never sets ParentId and so can never stand "
            + "as this issue's ancestor or its child."),
        ["BoardHealthTrail.Events"] = (1, ListRule.LeftOut,
            "The events a column's normal is worked out from, when the caller asks for every project's "
            + "(HA-2786). A column is shared by every project, so a scoped reader must get the same normal as "
            + "anyone else, and only a duration leaves. A caller that does not ask reads on its own filters."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["BoardHealthTrail.Issues"] = (1, ListRule.LeftOut,
            "The issues the thirty-day read of status changes is driven from, when the caller asks for every "
            + "project's (HA-2786). A column is shared by every project, so a scoped reader must get the same "
            + "normal as anyone else, and only a duration leaves. A caller that does not ask reads on its own filters."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["TrunkBuildController.PutTrunkBuild"] = (1, ListRule.Reads,
            "Whether a row for this repository and trunk is stored, so a put naming a repository only a hidden "
            + "project binds is answered as a fresh row and not by the unique index failing. What is read is an "
            + "id, so the response reads as an insert would."
            + " List: an id alone is read, no list content, and a list holds no trunk of its own that this could reveal."),
        ["TrunkFixSweepJob.TellAsync"] = (1, ListRule.LeftOut,
            "The projects that bind the repository whose fix has sat quiet, so the notice reaches the people who "
            + "can act in each one. The sweep runs on the clock with no caller, and which projects a person may see "
            + "decides nothing here: the notice names the trunk and the ticket. The read narrows to boards, so a "
            + "list is never told."),
        ["TrunkOutage.OpenFixesAsync"] = (1, ListRule.Reads,
            "The trunks that name an issue as their fix, so the order of the board, the walk and "
            + "the merge train does not depend on which repositories the caller can see (HA-3324), and the merge "
            + "judge can say a row waits for the fix (HA-3327). What is read is the trunk's own verdict columns and "
            + "the fix's id and key; the judge asks only about the trunks of a row's own repositories, and only an "
            + "issue the caller can already see is ever ordered by an id."
            + " List: ids alone are read, no list content, and a list is ordered by the same set without any of it leaving."),
        ["MergedTrunk.MarkBehindAsync"] = (1, ListRule.Reads,
            "The other clean merge checks on the repository and trunk a reported merge moved, so every project that "
            + "binds the repository sees its next ticket as behind the trunk, and not only the projects the caller can "
            + "see (HA-3413). The one write is HoldsTrunk set false on a row that said true: no key, title or column of "
            + "the hidden issue is read or leaves, and the route answers only the merged issue the caller already holds."
            + " List: a list has no repository of its own, so a check on one is only ever marked, and nothing of it leaves."),
        ["PlaybookFileController.PutPlaybookFile"] = (1, ListRule.Reads,
            "Whether a row for this repository and trunk is stored, so a put naming a repository only a hidden "
            + "project binds is answered as a fresh row and not by the unique index failing. What is read is an "
            + "id, so the response reads as an insert would."
            + " List: an id alone is read, no list content, and a list holds no playbook file of its own that this could reveal."),
        ["DependencyFileController.PutDependencyFile"] = (1, ListRule.Reads,
            "Whether a row for this repository and trunk is stored, so a put naming a repository only a hidden "
            + "project binds is answered as a fresh row and not by the unique index failing. What is read is an "
            + "id, so the response reads as an insert would."
            + " List: an id alone is read, no list content, and a list holds no dependency file of its own that this could reveal."),
        ["HatchContext.OnModelCreating"] = (2, ListRule.Reads,
            "Inside the playbook proposal filter, reading the proposal's changes. A change's filter reads its "
            + "proposal and the proposal's filter reads its changes, and EF overflows the stack on the loop. The "
            + "playbook rule is written out in the filter beside it, so the opt-out lets nothing hidden through. "
            + "Two calls, one reason: one asks whether any change edits the playbook of a list the request has "
            + "not been let through to, which hides the proposal, and one whether any change edits a playbook "
            + "the caller sees."
            + " List: the read is of a proposal's changes, so a list is read for the one rule written in the filter beside it, which hides a list's playbook proposal from a caller not let through to it."),
        ["ProjectAccess.ReadAsync"] = (3, ListRule.Reads,
            "The member, scope and scope-project rows of every person, read once per priority tree. Whether a level "
            + "set in another project may be honoured is a fact about the person who set it and not about whoever "
            + "is reading, so a filter on the caller's own scope would make one level read two ways. Nothing leaves "
            + "but yes or no, asked of an issue the caller already has."
            + " List: the rows are about people and not issues, and nothing about a list's content leaves - only yes or no about an issue the caller already holds."),
        ["ProjectsController.KeyTakenAsync"] = (1, ListRule.Reads,
            "Whether a project key is taken. A key is unique across the house, so a hidden project's key is "
            + "just as taken as a visible one, and a filtered read would let a scoped caller through to the "
            + "unique index. What leaves is one bool, no row."
            + " List: a list's key is taken for a board too, so a list is read here on purpose and only as a bool."),
        ["ListsController.KeyTakenAsync"] = (1, ListRule.Reads,
            "Whether a list or board key is taken, for a create or a rekey. A key is unique across lists and "
            + "boards, so a project the caller cannot see holds its key just as much as one they can, and a "
            + "filtered read would let a caller through to the unique index. What leaves is one bool, no row."
            + " List: a list's key is taken for a board and for another list, so a list is read here on purpose and only as a bool."),
        ["ListsController.ReadEveryListAsync"] = (2, ListRule.Reads,
            "The admin's read of which lists exist: every list project and the member rows of those lists, past "
            + "the filters, since a list is hidden from everyone who is not in it and an admin must still know it "
            + "is there. What leaves is key, name, created time and member ids and names, never anything in a list: "
            + "both reads are projected to those columns, so no issue, playbook or dream row is read."
            + " List: the read is of lists on purpose, to tell an admin which exist, and it is projected to key, name, created time and member ids and names."),
        ["ListsController.ReadForCleanupAsync"] = (2, ListRule.Reads,
            "The list an admin hands over or deletes, and its member rows, past the filters, since a list is "
            + "hidden from everyone who is not in it and an admin who is not must still be able to clean one up. "
            + "It reads the list's own row and its member rows only: nothing leaves, since no answer carries "
            + "them - the route answers a status, or the list's key, name and members as GET /api/lists/all "
            + "already does, and never an issue, playbook or dream."
            + " List: the read is of the list itself on purpose, so an admin who is not a member can still hand it over or delete it; nothing of it leaves, since no answer carries its row."),
        ["ListsController.PlaybooksNamingAsync"] = (1, ListRule.Reads,
            "How many playbooks name a list an admin is deleting: a playbook of a list is hidden from an admin who "
            + "is not in it, and its foreign key would refuse the delete. Nothing leaves but the count, in a "
            + "sentence that says the list is still named."
            + " List: the read is of a playbook naming the list on purpose, so the delete can be refused before it hits the foreign key; nothing of the list leaves, only a count."),
        ["ListsController.RemoveWithContentsAsync"] = (6, ListRule.Reads,
            "The ids of a list's issues, their comments and events, the list's attachments and its members' today lines, past the filters, "
            + "so an admin who is not a member can delete a list that has no live member without reading it. Each "
            + "read selects ids only (a comment also its answer's id, to order the delete): no title, body, "
            + "description or file is read, and nothing leaves - the route answers 204."
            + " List: the read is of the list's own issues, comments, events and attachments on purpose, so an admin who is not a member can delete it; only ids are read, and nothing leaves - the route answers 204. A today line is read as its own id and the todo it sits under, to be removed with the list."),
        ["ListAgents.ReadRowsAsync"] = (2, ListRule.Reads,
            "The agent rows of the lists asked about, and the member rows of those lists, past the filters: a key a member "
            + "let in is read for a request that has not been let through to the list, since a key is let through to none, "
            + "and this is the one read that decides whether the key reaches. A row counts only while its key is live, "
            + "still its member's and the member is still in the list. What leaves is a key's id and name, to a caller who "
            + "holds the list or the key already; no todo and no other member's row is read."
            + " List: the read is of the lists' own agent and member rows on purpose, since a list's agent is part of who is in it; only ids leave, and a key's name."),
        ["ListAgents.HeldByAsync"] = (1, ListRule.Reads,
            "The todos assigned to one key, in the lists that key still reaches, past the filters: the read that decides "
            + "which todos a key may see on the routes marked TakesHeldTodos, so it cannot be filtered by the answer it is "
            + "finding. It is keyed on the calling key's own id and on the lists its agent rows still reach, so another "
            + "key's todo and every unassigned or person-held todo in the list are not read. What leaves is the set of "
            + "that key's todo ids, their lists, the file ids their text links and their display keys - never a title or a body."
            + " List: the read is of the key's own todos in lists it reaches on purpose, and leaves ids only; the list itself, its members and every other todo in it are not read."),
        ["HqlFields.ReachedAsync"] = (1, ListRule.Reads,
            "The ids of every list, past the filters, to ask which of them each key still reaches (ListAgents.ReachingAsync), "
            + "so that an HQL assignee clause holds a todo of a key only where the card does: a request that has not been "
            + "let through to a list is hidden from it, and this is the read that says which lists there are to ask about. "
            + "The ids go no further than the condition the clause puts on issues the reader's own filters already narrow; "
            + "no title, member or todo is read, and the answer carries none."
            + " List: the read is of the lists' ids alone on purpose, so the reach can be asked of every list; the ids feed a condition and never leave."),
        ["ListMemberships.IdsAsync"] = (1, ListRule.Reads,
            "The ids of the lists the caller is a member of: the read that decides which lists a request is let "
            + "through to, so it cannot be filtered by the answer it is finding. It is keyed on the caller's own "
            + "person id and asks for member rows of lists alone, so what leaves is the caller's own list ids - "
            + "never another person's, and nothing for a key or anybody who is not a person."
            + " List: the read is of lists alone and is the caller's own, so it leaves only the lists the caller is a member of."),
        ["GooseFindings.FiledFromAFindingAsync"] = (1, ListRule.LeftOut,
            "Whether an issue was filed as the bug for some finding, asked board-wide so every check agrees on "
            + "the answer regardless of the caller's own scope - a job's context already reads every project, "
            + "but a later caller must get the same answer a job would. What leaves is one bool, no row."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ChangelogMessages.ContentAsync"] = (1, ListRule.LeftOut,
            "The key of the project an issue belongs to, read so the message can name and link the issue. A "
            + "column made terminal loads no project, and a patch that moves one changes it after the issue was "
            + "loaded; the writer's scope may hide the project, and the message must name the same key whoever "
            + "closed the issue. What leaves is one key string, no row."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ChatOutbox.ChangeAsync"] = (1, ListRule.LeftOut,
            "The rows already queued for a thing, read so a change edits them instead of adding a second. Who "
            + "hears a thing is the rooms' to say and not the writer's, so a writer whose scope hides the project "
            + "must still find the rows its own earlier write queued, or a repeat would add a duplicate. Nothing "
            + "leaves: the rows are edited in place and never returned."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ChatOutbox.RoomsAsync"] = (3, ListRule.LeftOut,
            "The rooms that carry a project, read with the bindings and the rooms' chosen projects. A room is the "
            + "install's and not the writer's, so a scoped writer must queue for the same rooms as anyone else, or "
            + "the same change would reach different rooms by who made it. What leaves is a room id and its "
            + "workspace id, which become the queued row's."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["StuckOwnerMessages.PlanAsync"] = (2, ListRule.LeftOut,
            "Who owns a project, which workspaces carry it and the title of a ticket the goose has watched past its "
            + "bound, read in a sweep with no request and no caller scope at all. A project's owner is told by one "
            + "rule whoever the sweep runs as, so a scoped read would pick different people. What leaves is a person's "
            + "id, a workspace id and one title, which become one queued direct message to the owner of that very ticket."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["StuckOwnerMessages.LiveOwnersAsync"] = (1, ListRule.Reads,
            "Who owns each of the projects asked about, read with no request and no caller scope at all by a sweep and by the "
            + "part's pass alike, so a project's owner is found by one rule whoever the job runs as. What leaves is a person's "
            + "id and name. List: a membership belongs to a project, board or list, and the read names the projects it is given, "
            + "which the callers took from board tickets only."),
        ["PartProposals.PlanAsync"] = (2, ListRule.Reads,
            "A pass of the part proposes on tickets, projects, findings and runners of every project, and who may press is decided "
            + "afterwards by the person's own scope, so the proposals open or refused on a subject are read with no request behind "
            + "them. What is kept is the proposal's own row; nothing is returned to the caller but a sentence naming what was dropped."
            + " List: a proposal is only ever made about a board's subject (PartTargets.ResolveAsync narrows to boards), so no list is read or named."),
        ["PartTargets.ResolveAsync"] = (4, ListRule.LeftOut,
            "What a proposal is about - a ticket, a project, a goose finding or a runner's session - read to see whether it is there "
            + "and to change it for a person whose own scope is asked by the action before it is changed, the presser's project scope "
            + "being the person's and not the request's. What leaves is the change in that person's name, and a sentence naming what is "
            + "gone. List: the ticket read is narrowed to boards, and a project is read only where its kind is a board, so a list never leaves it."),
        ["PartProposalMessages.ProjectIdsAsync"] = (1, ListRule.Reads,
            "The ids of the board projects a set of proposals with no ticket belong to, by their keys, read in the part's own look "
            + "with no request and no caller scope, to choose the person's own link in a workspace the project is bound to. What leaves "
            + "is nothing: the id picks a link. List: only a project whose kind is a board is asked for, so a list's project is never read."),
        ["PartActions.ColumnAsync"] = (1, ListRule.LeftOut,
            "The ids of the cards in a ticket's column, read to find the ticket's neighbours when the part proposes moving it "
            + "within the column, and again when a person presses. A column is shared by every project, so its order is one order "
            + "whoever asks, and a scoped read would find different neighbours for different people. What is kept is the ids of "
            + "the neighbours, in the proposal's own row; no key, title or column of another ticket leaves."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["QuestionAskedAgain.ReadAsync"] = (1, ListRule.LeftOut,
            "Which ticket holds the question asked in a set-aside one's place, read past the filters so a reader who "
            + "may not see it is told it was asked elsewhere rather than nothing. What leaves is an issue id, and the "
            + "key is then read through the filters, so a hidden ticket is named to nobody."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["QuestionAskedAgain.ForAsync"] = (2, ListRule.LeftOut,
            "Whether the question a caller has already reached was set aside, and, for a press with no request behind "
            + "it, the project the newer one is in, which the presser's own scope is then asked about. What leaves is "
            + "an id and a project id, and the key only where ReadAsync may name it."
            + " List: both reads are narrowed to boards, so a list's comment never leaves them."),
        ["QuestionAsks.OpenBodiesAsync"] = (1, ListRule.LeftOut,
            "The words of a board ticket's unanswered questions, read when the part proposes asking one and again when a person "
            + "presses, to see that the same question is not already open. The ticket's own comments are one thread whoever asks, "
            + "and the person who may press is decided by their own scope. What is kept is a count in the proposal's own row; no "
            + "comment leaves."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["QuestionAsks.OpenAskedAtAsync"] = (1, ListRule.LeftOut,
            "When a board ticket's unanswered questions were asked, read for the longer look and the glance the part is given, "
            + "so it can say how long work has waited on an answer. A ticket's comments are one thread whoever asks, and what "
            + "leaves is a list of ages, never a comment."
            + " List: the read is narrowed to boards, so a list's comment never leaves it."),
        ["PartProposals.ReadAsync"] = (1, ListRule.Reads,
            "A proposal and its ticket, read for the person who pressed it, whose project scope the press asks before it "
            + "changes anything. What leaves is the proposal as it now stands, its ticket's key and title included. "
            + "List: proposals are made only on board tickets, and the route that returns one answers not found to a caller "
            + "whose scope is not every project, so a list's ticket is never named."),
        ["PartProposals.ExpireAsync"] = (1, ListRule.Reads,
            "The open proposals and their tickets, read in the part's own look with no request and no caller scope, so each "
            + "ends by one rule whoever the job runs as. Nothing leaves: a row is ended in place. "
            + "List: proposals are made only on board tickets, and nothing about a list's ticket is returned."),
        ["PartProposals.ClaimAsync"] = (2, ListRule.Reads,
            "The one conditional update that moves a proposal out of a state, by its id: it is a press, an undo or the part's "
            + "own end, and who may do it was asked before. Nothing but whether it did so leaves. "
            + "List: the row names a board ticket only, and nothing of a list's ticket is read or returned."),
        ["PartProposalMessages.TellProposalsAsync"] = (2, ListRule.Reads,
            "The part's open proposals and those that ended in the last week, with their tickets and projects, and the direct "
            + "messages already queued about them, read in the part's own look with no request and no caller scope. Each proposal "
            + "is told to its own person by one rule whoever the job runs as. What leaves is the proposal's sentence, its reason and "
            + "its state, in a direct message to the person it was made for, or the admin who set the level that did it. "
            + "List: proposals are made only on board tickets, and the message read is narrowed to boards, so nothing of a list's ticket is read or named."),
        ["PartProposalMessages.TellSaysAsync"] = (1, ListRule.LeftOut,
            "The ticket a pass said something about, by its key, read in the part's own look with no request and no caller scope, "
            + "so that a saying goes under its ticket's thread whoever the job runs as. What leaves is the key and the title, in a "
            + "reply under a message already sent to the person the ticket was told to."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["PartProposalMessages.ProposalMessagesAsync"] = (2, ListRule.Reads,
            "The proposals on a ticket and the direct messages queued about them, read in the part's own look with no request and "
            + "no caller scope, to find the message a saying, a later proposal or the stuck check's message about the ticket goes under. Nothing leaves but a message row's id "
            + "and link, which become the parent of one reply to the person that message was already sent to. "
            + "List: proposals are made only on board tickets, and the message read is narrowed to boards, so no list's row is named."),
        ["PartProposalMessages.TicketMessagesAsync"] = (1, ListRule.LeftOut,
            "The stuck check's direct messages about a set of tickets, read in the part's own look with no request and no caller "
            + "scope, to find the message a proposal, a saying or the stuck check's own message goes under. What leaves is a row's id and link, which become the "
            + "parent of one reply to the person that message was already sent to."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["PartProposalMessages.LinkPickerAsync"] = (1, ListRule.LeftOut,
            "The workspaces a set of projects is bound to, read in the part's own look with no request and no caller scope, so a "
            + "person is given a proposal by one rule whoever the job runs as, the same read the stuck check makes for an owner. "
            + "What leaves is a workspace id, which chooses the person's own link."
            + " List: the read is narrowed to boards, so a list's project never leaves it."),
        ["PartProposalPress.HandleAsync"] = (1, ListRule.LeftOut,
            "The queued row that proves a press is on a proposal's own direct message, matched to the presser's own member, "
            + "conversation and message. A press has no request behind it, so the filters would hide nothing from it anyway. "
            + "Only whether one exists leaves it, to the check that turns a press on any other message away before anything is done."
            + " List: the read is narrowed to boards, so no row about a list's issue is counted."),
        ["StuckOwnerMessages.RoomsAsync"] = (3, ListRule.LeftOut,
            "A project's key and name, the rooms of the workspaces it is bound to and the projects each room has chosen, "
            + "read in a sweep with no request and no caller scope at all. The blockers channel is chosen by one rule "
            + "whoever the sweep runs as, so a scoped read would pick different rooms. What leaves is one room id, the "
            + "room that ticket's own project is bound to and named for."
            + " List: the project read is narrowed to boards, so a list's key and name never leave it."),
        ["StuckOwnerMessages.Kept"] = (1, ListRule.LeftOut,
            "The messages already queued about a stuck ticket, read in a sweep with no request and no caller scope at all, "
            + "so each is kept true whoever the sweep runs as. The rows are changed in place and never returned."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["StuckOwnerMessages.ReconcileAsync"] = (1, ListRule.LeftOut,
            "The title, number and project of each ticket a message was already sent about, read in a sweep with no "
            + "request and no caller scope. What leaves goes back into that ticket's own message: to the room of its "
            + "project, or to the person told of it, and only after PersonScope says they still see the project."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["TicketMessages.EndedLineAsync"] = (1, ListRule.LeftOut,
            "The last answer or move on a ticket whose message was already sent, read in a sweep with no request and no "
            + "caller scope. What leaves is who did it, the column's name and the time, into that ticket's own message."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["ChatRoomCarriage.ReadAsync"] = (2, ListRule.Reads,
            "The rooms' bound and chosen project rows, read for every schedule that hangs off a room, twice - once through the caller's scope, once past it - "
            + "so a row can say whether its room carries more than the caller may see. What leaves is one bool, "
            + "never a hidden project's id or key: the keys a row names come from the scoped read alone."
            + " List: a list the caller cannot see is a project the room carries beyond the caller's scope, so the read keeps it - a list's id counts toward the room carrying more than the caller sees, and nothing about the list itself leaves."),
        ["ReadinessPostReader.LastComposedAsync"] = (1, ListRule.Reads,
            "A readiness post is a slot, one message for each project a room carries, and it counts as the room's last only "
            + "where every message of it was sent. A message names its project and the message table is filtered, so a caller "
            + "who cannot see one project would read that project's message as missing, the slot as unsent, and a wrong "
            + "instant. The read goes past the filters so a slot reads the same whoever asks. What leaves is one instant for "
            + "the room, never a message, a subject or a project."
            + " List: a project that is a list holds a message in a slot as a board's does, and is kept so the slot is whole; only the instant leaves, so nothing about the list does."),
        ["ChatReadinessSchedulesController.DeleteReadinessSchedule"] = (1, ListRule.Reads,
            "The areas a room's readiness schedule leaves out, read past the area filter so that removing the schedule "
            + "removes the whole list and not only the part the caller can see: the list belongs to the schedule, and a "
            + "schedule saved again starts with none left out. Nothing is returned; the rows are deleted."
            + " List: a left-out area of a project that is a list is removed with the rest, and nothing about it is read out."),
        ["ChatReadinessJob.LeftOutAsync"] = (1, ListRule.Reads,
            "The areas a room's readiness schedule leaves out, read past the area filter because a job has no caller:"
            + " every one the room leaves out is left out of its scheduled post, whoever may see it. Only ids are read,"
            + " to leave out of a post and to tell whether an admin changed them while it was composed, and none reaches"
            + " a response."
            + " List: a left-out area of a project that is a list is read as an id with the rest, and nothing about it leaves."),
        ["ReadinessChatFile.LeftOutOfAsync"] = (1, ListRule.Reads,
            "Which of the areas a room leaves out belong to one of its projects, read past the area filter so that the "
            + "project's file leaves out what its message does, whoever may see those areas. The ids come from the room's "
            + "own left-out list, only ids are read, and none reaches the response: they narrow a PDF of that project alone."
            + " List: a left-out area of a project that is a list is read as an id with the rest, and nothing about it leaves."),
        ["ChatReadinessPostController.PostReadiness"] = (1, ListRule.Reads,
            "The areas a room's readiness schedule leaves out, read past the area filter so that a post now leaves out "
            + "the hidden ones too: a caller who sees less does not publish what the schedule keeps back. Only the areas "
            + "the room's own schedule left out are read, as ids to leave out, and none reaches the response."
            + " List: a left-out area of a project that is a list is read as an id with the rest, names nothing in a post that reads boards alone, and nothing about it leaves."),
        ["ReportPoster.CarriedAsync"] = (2, ListRule.Reads,
            "The project ids a room carries, read past the caller's scope - its workspace's bound projects, or its "
            + "own chosen ones - so a room that carries none (a conflict) can be told from one that carries only what "
            + "the caller may not see (not found), and so the report posted to the room covers all it carries. What "
            + "leaves is the ids, to a context bounded to them; none reaches the response."
            + " List: a room that carries only a list must read as one the caller cannot see and not as one that carries none, so a list's id is kept; the report is then composed in a context bounded to these ids, which hides the list, so no list content leaves."),
        ["QuestionPresses.AnswerForAsync"] = (1, ListRule.LeftOut,
            "The question a press names. A press is handled by the listener with no request behind it, so the context "
            + "would hide no project from it anyway; the read goes past the filters so that stays true whoever runs it. "
            + "Who may answer is decided apart, by PersonScope for the linked person, before anything is written. What "
            + "leaves is a case and the issue key."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["QuestionPresses.StopClockAsync"] = (1, ListRule.LeftOut,
            "The question a press on Stop the clock names, read past the filters for the same reason as an answer's "
            + "press. Who may stop it is decided apart, by PersonScope for the linked person, before anything is "
            + "written. What leaves is a case and the issue key."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["QuestionPresses.AlreadyAnsweredAsync"] = (1, ListRule.LeftOut,
            "The answers a question already has, for the reply to a press that came too late. Both presses reach it "
            + "only after the person is known to see the project, or after the stop has found an answer on a question "
            + "they may see. What leaves is the latest answer."
            + " List: the question was read narrowed to boards, and this read is too."),
        ["QuestionPresses.OursAsync"] = (1, ListRule.LeftOut,
            "The queued row that proves Hatch sent the message a press was made on, matched on its room and message. "
            + "Only whether one exists leaves it, to the check that turns a press on any other message away before "
            + "anything says more about the question. A press has no request behind it, so the filters would hide "
            + "nothing from it anyway."
            + " List: the read is narrowed to boards, so no row about a list's issue is counted."),
        ["QuestionPresses.InTicketMessageAsync"] = (1, ListRule.LeftOut,
            "The queued row that proves a press is on a direct message to the presser carrying a question's buttons - a "
            + "ticket's own, or the one about an away owner - matched to the presser's own link, conversation and message. It is a press's ownership check outside a room, read past the "
            + "filters for the same reason. What leaves is a yes or a no."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["AwayReturnPressHandler.HandleAsync"] = (1, ListRule.LeftOut,
            "The return message's own row, read so Keep all's edit can be built from what it already said. A press "
            + "has no request behind it, so the filters would hide nothing from it anyway; the read narrows to boards "
            + "on purpose regardless. What leaves is the edited message's own content, queued back to the same link."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["AwayReturnPressHandler.KeepOneAsync"] = (1, ListRule.LeftOut,
            "One decision's question, read past the filters for the same reason QuestionPresses.AnswerForAsync "
            + "reads its own: who may keep it is decided apart, by PersonScope for the linked person, before "
            + "anything is written. What leaves is the label the answer is written with."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["AwayReturnPressHandler.OursAsync"] = (1, ListRule.LeftOut,
            "The queued row that proves a press is on the return message Hatch sent, matched to the presser's own "
            + "link, conversation and message - a press's ownership check outside a room, read past the filters for "
            + "the same reason QuestionPresses.OursAsync does. What leaves is a yes or a no."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["FindingMessages.LinksAsync"] = (1, ListRule.LeftOut,
            "The key of the project a finding belongs to, read so the finding's own issue link can be checked "
            + "against it. A finding is the install's and not the writer's, and a job's context reads every "
            + "project anyway, so a later caller must build the same message a job would. What leaves is a key "
            + "that is only ever shown in a message to a room, never returned to the caller."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["TrunkBuildMessages.QueueAsync"] = (1, ListRule.LeftOut,
            "The ids of the projects that bind a repository, read so a failing trunk reaches every room that "
            + "carries any of them. A repository's trunk is nobody's issue and the rooms are the install's, so a "
            + "scoped writer must reach the same rooms anyone else would - the rule the trunk row's own visibility "
            + "follows. What leaves is a list of project ids, handed to the queue and never returned to the caller."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["GooseJob.SweepAsync"] = (1, ListRule.LeftOut,
            "The goose's own retention prune of closed findings, on a timer with no request and no caller scope "
            + "at all - the same reason the run pruning beside it reads every project. Nothing leaves the "
            + "process; a row is only ever deleted, never returned."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["VelocityRead.ReadAsync"] = (1, ListRule.LeftOut,
            "Which of the issues the velocity read has counted as shipped are the parent of something, to tell an "
            + "increment from a story or epic that holds others. A child rides in any project, so an epic reads the "
            + "same to every caller, and a child in a project the caller cannot see must still make its parent not "
            + "an increment. The read takes only ids the caller's own scoped read already returned, and what leaves "
            + "is a count, never a child's key, title or column."
            + " List: the read is narrowed to boards, so a list's issue never leaves it."),
        ["StatusesController.DeleteStatus"] = (1, ListRule.Reads,
            "Whether a column still holds an issue of a list, which the filter hides from a caller whose scope does not name the list: a delete would then reach the foreign key and answer a 500. List: it counts a list's issues and names none, so what leaves is a number in the refusal."),
        ["StatusesController.PatchStatus"] = (1, ListRule.Reads,
            "The issues of a list standing in a column that is ticked or unticked as done, so a list's issue closes and reopens with its column whichever caller makes the change. List: it reads the list's issues to set their closing time and returns none; they are never announced or filed for."),
        ["SplitRequests.EndInColumnAsync"] = (1, ListRule.Reads,
            "The marked tickets standing in a column that has just been ticked done or deferred, past the filters, because the column "
            + "is every project's and a caller who cannot see one must not leave its tickets marked to be split. It is narrowed to that "
            + "column and a set mark, and it only takes the mark off; no value is read out. "
            + "List: a list's ticket would be read only to take its mark off; nothing of the list leaves."),
        ["TodoReturns.ReturnAsync"] = (3, ListRule.Reads,
            "The open todos of a list that wait on a ticket that has just landed, the tickets each of them waits on, and the todos themselves, "
            + "past the filters. Whoever moves the ticket need not be in the list the todo is in, and a todo that never heard its ticket landed "
            + "is the failure this is for. Each read is of ids and columns until the todos are loaded to be sent back, and nothing is handed back "
            + "to the caller: the route answers what it answered before."
            + " List: it reads a list's todos on purpose, and only to set the todo's own inbox time and write its own inbox event, which names no title and no ticket; nothing of the list leaves."),
        ["TodayLines.StepUpAsync"] = (2, ListRule.Reads,
            "The today lines that sit under a todo that is leaving the rank, and the todo above it, past the filters when the caller asks for it: "
            + "a todo sent back by a ticket landing is moved by someone who may not be in its list, and a line left under a todo that has left "
            + "the rank would point at nothing. Only ids are read, and nothing leaves."
            + " List: it reads a list's lines and todos on purpose, only to move each line to the todo above or take it away; nothing of the list leaves."),
        ["SplitUnseen.ClearByAnswerAsync"] = (1, ListRule.Reads,
            "The tickets waiting for one question that a session's split marked as not yet seen, past the filters when a person "
            + "answers it: a person may answer from the Ballot without seeing the project the split made its epic in, and the mark "
            + "would stay on. It is narrowed to the one question's id and a set mark, and it only takes the mark off; no value is read out. "
            + "List: it reads a list's ticket on purpose, only to take the mark off; nothing of the list leaves."),
        ["TimeTodoChange.ApplyAsync"] = (2, ListRule.Reads,
            "The caller's own kept stretches of time, on any todo, so a minute is kept once. A stretch kept on a todo of a list the "
            + "caller has since left still counts, and the filter would hide it, so the same minute would be kept twice. The reads "
            + "are narrowed to the caller's own person id and select only a start and a counted length. "
            + "List: it reads the caller's own stretches in a list's todos for their times and returns none; what leaves is a number of seconds kept."),
        ["AreaNumbersPruneJob.RunAsync"] = (1, ListRule.Reads,
            "The daily job that deletes every area number more than 400 days old, in every project. A job has no caller whose "
            + "projects are visible, so the filter would leave it nothing to delete. It reads no value out: it hands the query to a "
            + "delete and logs a count, so nothing of a project the caller cannot see leaves. "
            + "List: area numbers belong to a project, board or list, and the job deletes them all alike; what leaves is a count in the log."),
        ["WorkSessions.FocusOfAsync"] = (1, ListRule.Reads,
            "A session's Focus time (HA-3254), read from the caller's own kept stretches on any todo, so a stretch kept on a todo "
            + "of a list the caller has since left still counts inside the session it falls in - the filter would hide it, which "
            + "is how such a stretch is told apart to name the 'todos you can no longer see' row rather than being lost. The read "
            + "is narrowed to the caller's own person id and selects only a todo id, a start and a counted length. "
            + "List: it reads the caller's own stretches in a list's todos for their times; what leaves is a number of seconds, "
            + "and the todo's name once a second, filtered read finds it is one the caller still sees."),
        ["GoToController.RecentAsync"] = (1, ListRule.Reads,
            "The newest issues of the board, read without the scope filter, because that filter's join to the projects makes "
            + "Postgres gather and sort a whole small project before it takes the newest (HA-4092). The read yields ids only, as "
            + "candidates for a go-to lookup: they are read again through the caller's own filters, which apply every scope rule, "
            + "and nothing is listed or counted from the window itself, so an id outside the caller's scope never leaves. "
            + "List: ids alone are read and each is read back through the filters, so a list's issue the caller cannot see is dropped there."),
    };

    private static readonly Regex Call = new(@"\.IgnoreQueryFilters\(", RegexOptions.Compiled);

    /// <summary>A line that opens a method: modifiers, a return type (which may be a tuple, so it may hold parentheses), a name, an open parenthesis.</summary>
    private static readonly Regex Method = new(
        @"^\s+(?:(?:public|private|internal|protected|static|async|override|sealed|virtual|unsafe)\s+)+[^=;]*?\b(\w+)\s*(?:<[^>]*>)?\s*\(",
        RegexOptions.Compiled);

    [Fact]
    public void EveryCallSite_IsListedWithItsReason_AndItsCount()
    {
        var found = FindSites();

        var unlisted = found.Keys.Where(k => !Sites.ContainsKey(k)).OrderBy(k => k).ToList();
        Assert.True(
            unlisted.Count == 0,
            "IgnoreQueryFilters() is called in " + string.Join(", ", unlisted)
            + ", which QueryFilterAuditTests.Sites does not list. An opt-out reads rows outside the caller's scope: "
            + "list the method with the sentence that says why it may, or take the call out.");

        foreach (var (site, (calls, _, _)) in Sites)
            if (found.TryGetValue(site, out var actual))
                Assert.True(actual == calls, $"{site} holds {actual} IgnoreQueryFilters() calls and the list says {calls}");
    }

    [Fact]
    public void EveryListedSite_StillHoldsACall()
    {
        var found = FindSites();

        foreach (var site in Sites.Keys)
            Assert.True(found.ContainsKey(site), $"{site} is listed and holds no IgnoreQueryFilters() call any more - take it off the list");
    }

    [Fact]
    public void EveryListedSite_SaysWhy()
    {
        foreach (var (site, (_, _, why)) in Sites)
            Assert.True(why.Length > 40, $"{site} needs a sentence saying why it may see every project");
    }

    [Fact]
    public void EveryLeftOutSite_NarrowsToBoards()
    {
        foreach (var (site, (_, _, _)) in Sites.Where(s => s.Value.List == ListRule.LeftOut))
            Assert.True(
                Bodies().TryGetValue(site, out var body) && body.Contains(".BoardsOnly(", StringComparison.Ordinal),
                $"{site} is listed as leaving a list's rows out and its body holds no .BoardsOnly( - narrow the read, or list it as Reads with the sentence saying what of a list leaves");
    }

    [Fact]
    public void EveryReadsSite_NamesTheList()
    {
        foreach (var (site, (_, _, why)) in Sites.Where(s => s.Value.List == ListRule.Reads))
            Assert.True(
                why.Contains("list", StringComparison.OrdinalIgnoreCase),
                $"{site} reads a list's rows on purpose, so its sentence must say what of a list leaves");
    }

    /// <summary>
    /// <c>File.Method</c> to the text of the method, from the line that opens it to
    /// the line that opens the next, for every method that holds a call.
    /// </summary>
    private static Dictionary<string, string> Bodies()
    {
        var bodies = new Dictionary<string, string>();

        foreach (var file in ApiSources())
        {
            var lines = File.ReadAllLines(file);
            var opens = new List<(int Line, string Name)>();
            for (var i = 0; i < lines.Length; i++)
                if (!lines[i].TrimStart().StartsWith("//") && Method.Match(lines[i]) is { Success: true } m)
                    opens.Add((i, m.Groups[1].Value));

            for (var n = 0; n < opens.Count; n++)
            {
                var end = n + 1 < opens.Count ? opens[n + 1].Line : lines.Length;
                var text = string.Join(Environment.NewLine, lines[opens[n].Line..end]);
                if (!Call.IsMatch(text)) continue;

                var key = $"{Path.GetFileNameWithoutExtension(file)}.{opens[n].Name}";
                bodies[key] = bodies.GetValueOrDefault(key) + text;
            }
        }

        return bodies;
    }

    /// <summary><c>File.Method</c> to the number of calls it holds, across the API's own source.</summary>
    private static Dictionary<string, int> FindSites()
    {
        var found = new Dictionary<string, int>();

        foreach (var file in ApiSources())
        {
            var lines = File.ReadAllLines(file);

            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//") || !Call.IsMatch(lines[i])) continue;

                var method = "(outside a method)";
                for (var j = i; j >= 0; j--)
                    if (Method.Match(lines[j]) is { Success: true } m && !lines[j].TrimStart().StartsWith("//"))
                    {
                        method = m.Groups[1].Value;
                        break;
                    }

                var key = $"{Path.GetFileNameWithoutExtension(file)}.{method}";
                found[key] = found.GetValueOrDefault(key) + Call.Matches(lines[i]).Count;
            }
        }

        return found;
    }

    /// <summary>The API's own source files, less generated and migration code.</summary>
    private static IEnumerable<string> ApiSources() =>
        Directory.EnumerateFiles(Path.Combine(ApiRoot(), "src", "Hatch.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"));

    private static string ApiRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src", "Hatch.Api", "Hatch.Api.csproj")))
                return directory.FullName;

        throw new DirectoryNotFoundException($"Could not find src/Hatch.Api above {AppContext.BaseDirectory}.");
    }
}
