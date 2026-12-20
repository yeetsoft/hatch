using System.Globalization;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Issues: the create, the read, the edit, the delete, and the drag.
///
/// Two things here are worth reading before changing anything. Every mutation
/// writes an <see cref="EfHatchIssueEvent"/>, from the first release, because
/// an event log is the one feature that cannot be added retroactively - turned
/// on in March it answers nothing about February. And the create path mints its
/// own number under optimistic concurrency rather than reaching for a sequence,
/// so it stays testable in memory and its failure mode is a retry rather than a
/// duplicated key (docs/hatch.md, "Issue numbering").
/// </summary>
[ApiController]
[Route("api/issues")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssuesController(
    HatchContext db,
    RankService ranks,
    IActorDirectory actors,
    IssueClaims claims,
    ICallerIdentity caller,
    TimeProvider time,
    IProjectAccess access,
    ChangelogMessages? chat = null,
    Runners? runners = null,
    IAuthService? keys = null,
    Dispatch? dispatch = null) : ControllerBase
{
    /// <summary>Null with no key service to elect against - see <see cref="WorkController"/>'s own field of the same shape.</summary>
    private readonly TrainActs? _trainActs = runners is null || keys is null ? null : new TrainActs(db, runners, keys);

    /// <summary>
    /// How many times a create will re-read the project and try again. Five is
    /// far past what two humans and an agent can produce; the point of a bound
    /// is that a pathological loop ends in a 409 rather than in a spinning
    /// request.
    /// </summary>
    private const int MintAttempts = 5;

    /// <summary>
    /// The parentless issues this request just closed, filled by
    /// <see cref="StageEditAsync"/> and read after the save - see
    /// <see cref="ChangelogTasks"/>. A controller lives for one request, and a
    /// retried attempt clears it before staging again.
    /// </summary>
    private readonly List<EfHatchIssue> justClosed = [];

    /// <summary>
    /// How many issues one bulk edit may name. Far past a board's worth of
    /// cards, and low enough that a request built by a loop somewhere cannot
    /// turn into a write nobody is watching.
    /// </summary>
    private const int MaxBulkKeys = 500;

    // ---- Reading ----

    [HttpGet("{key}")]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<IssueDto>> GetIssue(string key, CancellationToken ct)
    {
        var issue = await LoadAsync(key, ct);
        return issue is null ? NotFound() : await ToDtoAsync(issue, ct);
    }

    /// <summary>
    /// The issues matching a filter, as cards. What the bulk-edit page runs
    /// before it changes anything, and what a script asks when "every task
    /// under this epic" is the set it means.
    ///
    /// Every parameter is optional and they combine with AND. No parameters at
    /// all is the whole board, which is the honest answer to an empty filter -
    /// there is no page size here, because a household's tracker holds hundreds
    /// of rows and a paged answer would be a second thing for every caller to
    /// get right.
    /// </summary>
    /// <param name="parentKey">
    /// The direct parent. The empty string means "no parent at all", which is
    /// the one filter that cannot be written any other way and is exactly how
    /// the orphans get found.
    /// </param>
    /// <param name="filedFromKey">
    /// The issues filed from this one - see <see cref="EfHatchIssue.FiledFromId"/>.
    /// The empty string means "filed from nothing", the way an empty
    /// <paramref name="parentKey"/> means no parent.
    /// </param>
    /// <param name="ancestorKey">
    /// Anything below this issue at any depth - the epic's stories and their
    /// tasks - and not the issue itself, because "under AER-1" is a question
    /// about what hangs beneath it.
    /// </param>
    /// <param name="text">
    /// A dumb case-insensitive substring of the title, plus the issue a key
    /// names outright, so pasting <c>AER-12</c> into a search box finds
    /// <c>AER-12</c>.
    /// </param>
    /// <param name="pullRequestUrl">
    /// Exact match against the pull request the issue holds, whether it was
    /// recorded with <c>hatch pr</c> or came in on a contribution record - see
    /// <see cref="EfHatchContribution"/>. So a filer can ask whether a pull
    /// request is already here without listing the board.
    /// </param>
    /// <param name="originInstance">
    /// Exact match against the instance a contribution record names as the
    /// origin, ignoring a trailing slash. Records only: an issue with no record
    /// has no origin.
    /// </param>
    /// <param name="originKey">Exact match against the key a contribution record names on its origin instance. Usually given with <paramref name="originInstance"/>, since a key means nothing without it.</param>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IssueCardDto>>> SearchIssues(
        [FromQuery] List<int>? projectId,
        [FromQuery] string? type,
        [FromQuery] int? statusId,
        [FromQuery] string? parentKey,
        [FromQuery] string? ancestorKey,
        [FromQuery] string? text,
        [FromQuery] string? filedFromKey,
        CancellationToken ct,
        [FromQuery] string? pullRequestUrl = null,
        [FromQuery] string? originInstance = null,
        [FromQuery] string? originKey = null)
    {
        if (type is not null && !EfHatchIssue.IsBoardType(type))
            return BadRequest($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"");

        var query = db.Issues.AsNoTracking().AsQueryable();

        var projectIds = (projectId ?? []).Distinct().ToList();
        if (projectIds.Count > 0) query = query.Where(i => projectIds.Contains(i.ProjectId));
        if (type is not null) query = query.Where(i => i.Type == type);
        if (statusId is { } status) query = query.Where(i => i.StatusId == status);

        if (parentKey is not null)
        {
            if (parentKey.Length == 0)
            {
                query = query.Where(i => i.ParentId == null);
            }
            else
            {
                var parent = await LoadAsync(parentKey, ct);
                if (parent is null) return BadRequest($"there is no {parentKey}");
                query = query.Where(i => i.ParentId == parent.Id);
            }
        }

        if (filedFromKey is not null)
        {
            if (filedFromKey.Length == 0)
            {
                query = query.Where(i => i.FiledFromId == null);
            }
            else
            {
                var source = await LoadAsync(filedFromKey, ct);
                if (source is null) return BadRequest($"there is no {filedFromKey}");
                // A todo is filed from a ticket at birth (a person pulled it in), and a list's todos are
                // the list's: the query filters show a member their own list's, so this says board rows only.
                query = query.Where(i => i.FiledFromId == source.Id && i.Project!.Kind == ProjectKinds.Board);
            }
        }

        if (!string.IsNullOrWhiteSpace(pullRequestUrl))
        {
            var url = pullRequestUrl.Trim();
            query = query.Where(i => i.PullRequestUrl == url
                || (i.Contribution != null && i.Contribution.PullRequestUrl == url));
        }

        if (!string.IsNullOrWhiteSpace(originInstance))
        {
            var instance = IssueContributions.NormalizeInstance(originInstance);
            query = query.Where(i => i.Contribution != null && i.Contribution.OriginInstance == instance);
        }

        if (!string.IsNullOrWhiteSpace(originKey))
        {
            var origin = originKey.Trim();
            query = query.Where(i => i.Contribution != null && i.Contribution.OriginKey == origin);
        }

        if (!string.IsNullOrWhiteSpace(ancestorKey))
        {
            var ancestor = await LoadAsync(ancestorKey, ct);
            if (ancestor is null) return BadRequest($"there is no {ancestorKey}");

            // The shared walk, not a second one - a filter and a meter that
            // disagreed about what is under an epic would be a bug nobody
            // notices until the two are on the same screen.
            var descendants = await Rollup.DescendantIdsAsync(db, ancestor.Id, ct);
            query = query.Where(i => descendants.Contains(i.Id));
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            var needle = text.Trim().ToLowerInvariant();

            // A key typed into a search box is a lookup, not a substring - and
            // it is resolved here rather than left to the title match because
            // the key is computed at the edge and is not a column to compare
            // against.
            long? named = IssueKey.TryParse(needle, out var keyProject, out var number)
                ? await db.Issues.WithKey(keyProject, number).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct)
                : null;

            query = query.Where(i => i.Title.ToLower().Contains(needle) || (named != null && i.Id == named));
        }

        return await CardsAsync(query.OrderBy(i => i.Project!.Key).ThenBy(i => i.Number), ct);
    }

    /// <summary>
    /// The cards for a query, in the order the query gives them. What a search answers,
    /// and what a list answers for its todos, so a card reads the same wherever it is drawn.
    /// </summary>
    internal async Task<List<IssueCardDto>> CardsAsync(IQueryable<EfHatchIssue> query, CancellationToken ct)
    {
        var rows = await query
            .Select(i => new
            {
                i.Id,
                i.ProjectId,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                ParentProjectKey = i.Parent == null ? null : i.Parent.Project!.Key,
                ParentNumber = i.Parent == null ? (int?)null : i.Parent.Number,
                i.ReadyAt,
                i.ReadyAtHasTime,
                i.DueAt,
                i.DueAtHasTime,
                i.AssigneePersonId,
                i.AssigneeApiKeyId,
                i.GivenByPersonId,
                i.GivenByApiKeyId,
                i.GivenAt,
                i.GivenCommentId,
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.Design,
                i.DesignedAt,
                i.DesignDoneAt,
                i.RunnerTags,
                i.Dangerous,
                i.StalledAt,
                i.StalledWhy,
                i.Held,
                i.PullRequestUrl,
                i.PullRequestRecordedBy,
                i.PullRequestRecordedByKind,
                i.ClosedAt,
                i.InboxAt,
                i.NoCode,
                i.CreatedBy,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        var now = time.GetUtcNow();
        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);

        var contributions = await IssueContributions.ForIssuesAsync(db, rows.Select(r => r.Id).ToList(), ct);
        var trunkFixes = await TrunkOutages.FixesAsync(db, rows.Select(r => r.Id).ToList(), ct);
        var columns = rows.Any(r => r.Type == EfHatchIssue.Todo)
            ? await db.Statuses.AsNoTracking().ToDictionaryAsync(s => s.Id, ct)
            : new Dictionary<int, EfHatchStatus>();

        // A todo held by a key reads as nobody's once the key no longer reaches its list; asked once for the whole page.
        var assignees = await IssueProjection.AssigneesOfAsync(db, actors,
            rows.Select(r => new IssueProjection.AssigneeRow(r.Id, r.ProjectId, r.Type == EfHatchIssue.Todo, r.AssigneePersonId, r.AssigneeApiKeyId)), ct);

        var cards = new List<IssueCardDto>(rows.Count);
        foreach (var i in rows)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);
            var (effectiveRunnerTags, effectiveRunnerTagsFrom) = priorities.EffectiveRunnerTags(i.Id);
            var (dangerous, dangerousFrom) = priorities.EffectiveDangerous(i.Id);
            var omittedRunnersOwn = priorities.OwnOmittedRunners(i.Id);
            var omittedRunners = priorities.EffectiveOmittedRunners(i.Id);
            var disclosed = priorities.Disclose(i.Id);

            cards.Add(new IssueCardDto(
                IssueKey.Format(i.ProjectKey, i.Number),
                i.ProjectKey,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ParentNumber is { } n ? IssueKey.Format(i.ParentProjectKey!, n) : null,
                IssueMoment.Format(i.ReadyAt, i.ReadyAtHasTime),
                IssueMoment.Format(i.DueAt, i.DueAtHasTime),
                // A search result is a card, and a card that read one way here
                // and another on the board is the divergence IssueCardDto's own
                // docstring exists to prevent.
                Assignee: assignees[i.Id],
                Given: await IssueProjection.ToGivenAsync(
                    actors, assignees[i.Id] is not null,
                    i.GivenByPersonId, i.GivenByApiKeyId, i.GivenAt, i.GivenCommentId, ct),
                Claim: claims.Project(i.Claim, now),
                Expedited: effective >= PriorityLevels.Expedited,
                Express: effectivePreApproval >= PreApprovalLevels.Express,
                Priority: PriorityLevels.Name(effective),
                PriorityOwn: PriorityLevels.OwnName(i.Priority),
                RunnerTagsOwn: RunnerTagColumn.Read(i.RunnerTags),
                RunnerTags: effectiveRunnerTags,
                RunnerTagsFrom: disclosed.Tags(effectiveRunnerTagsFrom),
                DangerousOwn: i.Dangerous,
                Dangerous: dangerous,
                DangerousFrom: disclosed.Key(DisclosedValues.Dangerous, dangerousFrom),
                OmittedRunnersOwn: omittedRunnersOwn,
                OmittedRunners: disclosed.Omissions(omittedRunners),
                PriorityFrom: disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                PreApproval: PreApprovalLevels.Name(effectivePreApproval),
                PreApprovalOwn: PreApprovalLevels.OwnName(i.PreApproval),
                PreApprovalFrom: disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, priorities.PullPassedOver(i.Id)),
                PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                LocalModelOwn: LocalModelLevels.Name(i.LocalModel),
                LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                HumanWork: humanWork,
                HumanWorkOwn: humanWorkOwn,
                HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                StalledAt: i.StalledAt,
                StalledWhy: i.StalledWhy,
                Held: i.Held,
                PullRequestUrl: i.PullRequestUrl,
                PullRequestRecordedBy: i.PullRequestRecordedBy,
                PullRequestRecordedByKind: i.PullRequestRecordedByKind,
                OnePr: onePr,
                OnePrOwn: onePrOwn,
                OnePrFrom: disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                ClosedAt: i.ClosedAt,
                NoCode: NoCode.OnCard(i.NoCode, i.Id, priorities),
                Contribution: contributions.GetValueOrDefault(i.Id),
                TrunkFix: trunkFixes.GetValueOrDefault(i.Id),
                CreatedBy: i.CreatedBy,
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                FromBeyondScope: disclosed.FromBeyondScope,
                State: i.Type == EfHatchIssue.Todo && columns.TryGetValue(i.StatusId, out var column) ? TodoStates.Of(column) : null,
                InboxAt: i.InboxAt,
                Design: i.Design,
                DesignedAt: i.DesignedAt,
                DesignDoneAt: i.DesignDoneAt));
        }

        return cards;
    }

    // ---- Creating ----

    /// <summary>
    /// Files an issue. With no <c>statusId</c> it lands in the leftmost column
    /// (a program's agent-files column, where one is ticked) and at the bottom
    /// of it, both decided here - so no client has to know what the inbox is
    /// called this week. A named <c>statusId</c> lands it in that column
    /// instead, through the gates a move there meets.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<IssueDto>> CreateIssue(IssueCreateRequest request, CancellationToken ct)
    {
        // The gate lives here and not in CreateIssueAsync, which the trunk's
        // failing-build bug also calls with levels it chose itself and no
        // person at the wheel.
        if (await CreateLevelRefusal(request, ct) is { } notAPerson) return notAPerson;

        // Only a filing that names a pick asks anything about picks.
        IssuePicksRequest? picks = null;
        if (request.PlanningModel is not null || request.PlanningEffort is not null
            || request.CodingModel is not null || request.CodingEffort is not null)
        {
            picks = new IssuePicksRequest(request.PlanningModel, request.PlanningEffort, request.CodingModel, request.CodingEffort);
            var program = await caller.IsProgramAsync(ct);
            if (!program && await PlaybookWrites.Refusal(caller, Request, ct) is { } notABrowser) return notABrowser;

            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.ProjectId, ct);
            if (project is null) return NotFound();

            if (program && !project.KeysPickModels) return PickWrites.Off(project.Key);
            if (PickWrites.Invalid(picks) is { } invalidPick) return BadRequest(invalidPick);
            if (program && PickWrites.KeyRefusal(picks, null) is { } forbiddenPick) return forbiddenPick;
        }

        int? priority = null;
        if (request.Priority is { } priorityName && !PriorityLevels.TryParseOwn(priorityName, out priority))
            return BadRequest(IssueExpediteController.UnknownPriority(priorityName));

        int? preApproval = null;
        if (request.PreApproval is { } levelName && !PreApprovalLevels.TryParseOwn(levelName, out preApproval))
            return BadRequest(IssuePreApprovalController.UnknownLevel(levelName));

        // Only a named level is a question - an absent one, or inherit, asks
        // nothing: there is nothing to lower
        // from at birth. A priority-only filing skips the lookup and keeps
        // CreateIssueAsync's own 404.
        if (preApproval is not null)
        {
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.ProjectId, ct);
            if (project is null) return NotFound();

            if (await IssuePreApprovalController.LevelRefusalAsync(db, access, project, null, preApproval, ct) is { } forbidden)
                return forbidden;
        }

        var localModel = LocalModelLevels.None;
        if (request.LocalModel is { } localModelName && !LocalModelLevels.TryParse(localModelName, out localModel))
            return BadRequest(IssueLocalModelController.UnknownLevel(localModelName));

        var titleLevel = TitleLevels.Tidy;
        if (request.TitleLevel is { } titleLevelName && !TitleLevels.TryParse(titleLevelName, out titleLevel))
            return BadRequest(IssueTitleLevelController.UnknownLevel(titleLevelName));

        bool? humanWork = null;
        var humanWorkLocal = false;
        if (request.HumanWork is { } humanWorkName && !HumanWorkValues.TryParse(humanWorkName, out humanWork, out humanWorkLocal))
            return BadRequest(IssueHumanWorkController.UnknownValue(humanWorkName));

        // The caller's person id, written beside whichever level the filing
        // names - the filing is the setting - so the level can cross a project
        // line on this person's authority (SetterAuthority).
        return await CreateIssueAsync(request, priority, ct, preApproval, localModel: localModel, titleLevel: titleLevel, humanWork: humanWork, humanWorkLocal: humanWorkLocal, design: request.Design == true, setBy: await SetterAuthority.CallerAsync(actors, ct), picks: picks);
    }

    /// <summary>
    /// The whole of <see cref="CreateIssue"/>, plus the two things a key must
    /// never set for itself: <paramref name="priority"/>, and - when
    /// <paramref name="preApproval"/> or <paramref name="statusId"/> is given -
    /// the preapproval level and the column a person chose. Internal, and called
    /// only from <see cref="TrunkBuildBugController"/> - the bug a failing
    /// trunk's button files is born expedited the way an issue can be born at
    /// whatever level the caller names (<see cref="EfHatchIssue.PreApproval"/>),
    /// in the same save and with no second event, because expediting at birth is
    /// not a change from anything. <paramref name="setBy"/> is the person who
    /// chose the levels, written only beside a priority that is set (inherit
    /// excepted) or a pre-approval above none: the trunk-failure bug and the
    /// weave file with neither, so theirs never cross a project line.
    /// <paramref name="boardWrote"/> says the request's
    /// Specification is text the board composed itself, so no writer is named
    /// over it; a description in the same request is a person's, and still
    /// names the caller. <paramref name="titleStandIn"/> says the board composed
    /// the title itself, and marks the issue (<see cref="EfHatchIssue.TitleStandIn"/>);
    /// it is its own argument because <paramref name="boardWrote"/> speaks of the
    /// Specification and a shaped draft's description is the person's own words.
    /// <paramref name="filedFromTodoId"/> is the todo the issue is filed from, for the queue's file change: set, it stands in
    /// for the request's <c>FiledFromKey</c>, which can never name a todo.
    /// <paramref name="humanWork"/> is who works the issue, born with it beside the title level, in the same save and with no
    /// <c>human_work_changed</c> event; null is inherit, and the callers that choose no level leave it so.
    /// <paramref name="design"/> is the mark a person filed the issue with; when it is
    /// true the same save also writes one <c>design_changed</c> event, the one
    /// level that gets a trail at birth.
    /// <paramref name="picks"/> are the picks a filing named, already judged by
    /// <see cref="CreateIssue"/>; they are saved in the same save, with their events.
    /// </summary>
    internal async Task<ActionResult<IssueDto>> CreateIssueAsync(
        IssueCreateRequest request, int? priority, CancellationToken ct, int? preApproval = null, int? statusId = null, int localModel = LocalModelLevels.None, Guid? setBy = null, bool boardWrote = false, bool titleStandIn = false, long? filedFromTodoId = null, int titleLevel = TitleLevels.Tidy, bool? humanWork = null, bool humanWorkLocal = false, bool design = false, IssuePicksRequest? picks = null)
    {
        var title = request.Title?.Trim();
        if (Invalid(title, request.Description, request.Type, specification: request.Specification) is { } invalid)
            return BadRequest(invalid);

        // Who is writing, read once. A key's text is its Specification, so a key
        // that sends both texts is refused before anything is minted; a person's
        // two texts each go to their own field. The board's own text arrives as
        // the Specification and names nobody; a description beside it is a
        // person's words, as typed, and names the caller.
        var writer = await IssueTextWriters.CallerAsync(caller, ct);
        var description = request.Description ?? "";
        var specification = request.Specification ?? "";
        if (!boardWrote && writer.Kind == ActorKind.Key)
        {
            if (!string.IsNullOrWhiteSpace(description) && !string.IsNullOrWhiteSpace(specification))
                return BadRequest("a key's text is its Specification - send one of description or specification, not both");
            if (!string.IsNullOrWhiteSpace(description)) specification = description;
            description = "";
        }

        if (!ReadMoment(request.ReadyAt, "readyAt", out var readyAt, out var momentError)) return BadRequest(momentError);
        if (!ReadMoment(request.DueAt, "dueAt", out var dueAt, out momentError)) return BadRequest(momentError);

        // A todo is never named in a request (ResolveFiledFromAsync refuses it); the queue's file change, which has read
        // the todo itself, hands over its id instead.
        var filedFrom = filedFromTodoId is null ? await ResolveFiledFromAsync(db, request.FiledFromKey, null, ct) : (null, null);
        if (filedFrom.Error is { } filedFromError) return BadRequest(filedFromError);

        bool? onePr = null;
        if (request.OnePr is { } onePrText && !IssueOnePrController.TryParse(onePrText, out onePr))
            return BadRequest(IssueOnePrController.UnknownValue(onePrText));
        if (request.OnePr is not null && request.Type is not ("story" or "bug"))
            return BadRequest(IssueOnePrController.NotAStoryOrBug($"this is a {request.Type}"));
        if (onePr is not null
            && await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.ProjectId, ct)
                is { OnePullRequestPolicy: OnePullRequestPolicies.Enforced } enforced)
            return Conflict(IssueOnePrController.EnforcedRefusal(enforced.Key, $"this {request.Type}"));

        EfHatchStatus? status;
        if ((statusId ?? request.StatusId) is { } chosen)
        {
            // The person chose this column, so a refusal here is meaningful
            // and actionable (choose another) - unlike the fallback below,
            // which never asks the gate at all, because nothing chose that
            // column and there is nowhere else to send the issue instead.
            status = await db.Statuses.FirstOrDefaultAsync(s => s.Id == chosen, ct);
            if (status is null) return BadRequest($"there is no column {chosen}");
            if (status.IsDeferred) return BadRequest($"\"{status.Name}\" is deferred - an issue is not born there");
            if (status.IsTerminal) return BadRequest($"\"{status.Name}\" is a done column - an issue is not born there");

            var statusProject = await db.Projects.FirstOrDefaultAsync(p => p.Id == request.ProjectId, ct);
            if (statusProject is null) return NotFound();
            if (await ProtectedMoveRefusalAsync(statusProject, status, ct) is { } forbidden)
                return new ObjectResult(forbidden) { StatusCode = StatusCodes.Status403Forbidden };

            var chosenParent = await ResolveParentAsync(request.ParentKey, statusProject.Id, request.Type, null, ct);
            if (chosenParent.Error is { } parentError) return BadRequest(parentError);

            var gate = new WipGate(db, actors, claims, time.GetUtcNow(), dispatch);
            var probe = new EfHatchIssue
            {
                ProjectId = statusProject.Id, Number = 0, Type = request.Type, Title = "", StatusId = 0, Rank = 0,
                CreatedBy = "", CreatedAt = default, UpdatedAt = default,
            };
            var wip = await gate.AdmitAsync(probe, status.Id, request.Type, chosenParent.Issue?.Id, false, ct);
            if (wip.Kind == WipVerdictKind.Refused) return Conflict(wip.Refusal);
        }
        else
        {
            // Who is a program is ICallerIdentity's own narrowing - an API key,
            // or a keyless runner that named itself - asked once, the way
            // IssueWorkLogController and IssueClaimController do, so this
            // cannot come to disagree with them about what an agent is.
            //
            // A stranded tick is not read: a ticked column that has since been
            // made deferred or terminal does not count, exactly as IsWip does
            // not where the column became either (Wip.cs) - filing falls back
            // to the leftmost column instead of landing in a column nobody
            // can see.
            //
            // The leftmost read is unchanged and stays the fallback, so a
            // board with nothing ticked, or a person filing, behaves exactly
            // as it does today. Never gated by WIP: nothing chose this column,
            // so there is nowhere else to send the issue if it were full.
            status = await caller.IsProgramAsync(ct)
                ? await db.Statuses.FirstOrDefaultAsync(s => s.AgentFiles && !s.IsDeferred && !s.IsTerminal, ct)
                  ?? await Leftmost(ct)
                : await Leftmost(ct);
        }
        if (status is null) return Conflict("this board has no columns to put an issue in");

        Task<EfHatchStatus?> Leftmost(CancellationToken token) =>
            db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstOrDefaultAsync(token);

        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        for (var attempt = 1; ; attempt++)
        {
            var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == request.ProjectId, ct);
            if (project is null) return NotFound();

            var parent = await ResolveParentAsync(request.ParentKey, project.Id, request.Type, null, ct);
            if (parent.Error is { } error) return BadRequest(error);

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber,
                Type = request.Type,
                Title = title!,
                TitleStandIn = titleStandIn,
                Description = description,
                Specification = specification,
                StatusId = status.Id,
                ParentId = parent.Issue?.Id,
                FiledFromId = filedFromTodoId ?? filedFrom.Issue?.Id,
                Rank = await ranks.BottomAsync(status.Id, ct),
                ReadyAt = readyAt?.At,
                ReadyAtHasTime = readyAt?.HasTime ?? false,
                DueAt = dueAt?.At,
                DueAtHasTime = dueAt?.HasTime ?? false,
                PreApproval = preApproval,
                PreApprovalSetBy = preApproval is null ? null : setBy,
                LocalModel = localModel,
                TitleLevel = titleLevel,
                Design = design,
                DesignedAt = design ? now : null,
                HumanWork = humanWork,
                HumanWorkLocal = humanWorkLocal ? true : null,
                OnePullRequest = onePr,
                Priority = priority,
                PrioritySetBy = priority is null ? null : setBy,
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };

            IssueTextWriters.SetDescription(issue, writer, issue.Description);
            if (!boardWrote) IssueTextWriters.SetSpecification(issue, writer, issue.Specification);

            // The mint and the issue in one SaveChanges. NextIssueNumber is a
            // concurrency token, so a second request that read the same number
            // fails here rather than writing a second AER-12 - and the unique
            // index on (ProjectId, Number) is the backstop under that.
            project.NextIssueNumber++;
            object createdPayload = new { type = issue.Type, title = issue.Title };
            issue.Events.Add(Event(actor, EfHatchIssueEvent.Created, createdPayload, now));
            // Staged on this attempt's own issue, so a retried mint stages it again.
            if (picks is not null) PickWrites.Stage(issue, picks, actor, now);
            if (design) issue.Events.Add(Event(actor, EfHatchIssueEvent.DesignChanged, new { from = false, to = true }, now));
            db.Issues.Add(issue);
            IssueTextWriters.RecordFiled(db, issue);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                // Someone took the number between our read and our write. Drop
                // everything this attempt staged - including the failed insert,
                // which would otherwise be retried alongside the next one - and
                // read the project again.
                db.ChangeTracker.Clear();
                continue;
            }
            catch (DbUpdateException)
            {
                return Conflict("could not mint an issue number - try again");
            }

            return CreatedAtAction(nameof(GetIssue), new { key = await KeyOfAsync(issue, ct) }, await ToDtoAsync(issue, ct));
        }
    }

    // ---- Editing ----

    /// <summary>
    /// Changes whichever fields the body names - null means "leave this alone",
    /// with the one exception the DTO spells out: an empty
    /// <see cref="IssuePatchRequest.ParentKey"/> clears the parent.
    ///
    /// One event per changed field, and nothing at all for a field re-sent
    /// unchanged. An audit trail that logs a no-op edit is one nobody reads.
    /// </summary>
    [HttpPatch("{key}")]
    [TodoAct(TodoKeyRefusals.Edit)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PatchIssue(string key, IssuePatchRequest request, CancellationToken ct)
    {
        justClosed.Clear();
        var issue = await LoadAsync(key, ct);
        if (issue is null) return NotFound();

        // A todo has a title, two texts and a due date, and nothing else a card
        // has: no column, no parent, no pull request. Each field it has not got
        // is refused by name, before any other check, so none is half applied.
        if (issue.Type == EfHatchIssue.Todo && TodoPatchRefusal(request) is { } todoRefusal) return BadRequest(todoRefusal);
        if (issue.Type != EfHatchIssue.Todo && (request.AskedBy is not null || request.Source is not null))
            return BadRequest(TodoOrigin.OnlyATodo);
        if (issue.Type != EfHatchIssue.Todo && request.NeedsTicket is not null)
            return BadRequest(TodoOrigin.OnlyATodoNeedsATicket);
        if (issue.Type != EfHatchIssue.Todo && request.LeftOutOfReport is not null)
            return BadRequest(TodoOrigin.OnlyATodoLeftOut);

        if (await OverrideRefusal(request.WipOverride, ct) is { } notAPerson) return notAPerson;
        if (await ProjectMoveRefusal(request.ProjectId, ct) is { } notAPersonMove) return notAPersonMove;
        if (await DescriptionRefusal(request.Description, issue, ct) is { } notAPersonDescription) return notAPersonDescription;
        if (await TitleRefusal(request.Title, issue, ct) is { } notAPersonTitle) return notAPersonTitle;

        if (Invalid(request.Title?.Trim(), request.Description, request.Type, required: false, specification: request.Specification?.Trim()) is { } invalid)
            return BadRequest(invalid);

        if (!ReadEdit(request, out var edit, out var editError)) return BadRequest(editError);

        if (request.AskedBy is not null)
        {
            var (askedBy, refusal) = await TodoOrigin.ReadAskedByAsync(request.AskedBy, actors, ct);
            if (refusal is not null) return BadRequest(refusal);
            edit = edit with { SetAskedBy = true, AskedBy = askedBy };
        }

        if (request.Source is not null)
        {
            if (!TodoOrigin.ReadSource(request.Source, out var source, out var refusal)) return BadRequest(refusal);
            edit = edit with { SetSource = true, Source = source };
        }

        if (request.NeedsTicket is { } needsTicket)
            edit = edit with { SetNeedsTicket = true, NeedsTicket = needsTicket };

        if (request.LeftOutOfReport is { } leftOut)
            edit = edit with { SetLeftOutOfReport = true, LeftOutOfReport = leftOut };

        var actor = await caller.ActorNameAsync(ct);
        var who = await SetterAuthority.CallerAsync(actors, ct);
        var now = time.GetUtcNow();

        // Decided once, against the issue as LoadAsync first returned it.
        // StageEditAsync still re-validates the target on every re-entry, so
        // an unknown target refuses on attempt one with no retry wasted on
        // it - this flag only chooses which of the two paths below wraps the
        // call.
        var movingRequested = edit.ProjectId is { } targetId && targetId != issue.ProjectId;

        if (!movingRequested)
        {
            var gate = new WipGate(db, actors, claims, now, dispatch);
            var (changed, error, conflict, full, _, forbidden) = await StageEditAsync(
                issue, edit, actor, who, now, new ColumnBottoms(ranks), gate, request.WipOverride, ct);
            if (forbidden is not null) return new ObjectResult(forbidden) { StatusCode = StatusCodes.Status403Forbidden };
            if (full is not null) return Conflict(full);
            if (conflict is not null) return Conflict(conflict);
            if (error is not null) return BadRequest(error);

            if (changed && chat is not null) await chat.QueueClosedAsync(justClosed, ct);
            if (changed) await db.SaveChangesAsync(ct);
            await ChangelogTasks.FileForAsync(db, actors, ranks, time, justClosed, ct);

            return await ToDtoAsync(issue, ct);
        }

        // A real move mints a new number in the target project, which can
        // race the same way CreateIssueAsync's mint can - so it gets the same
        // retry, copied from CreateIssueAsync (:257-323) exactly.
        // ChangeTracker.Clear() drops every tracked entity, including the
        // issue already loaded above, so the reload and the staging are
        // inside the loop, not just the save.
        for (var attempt = 1; ; attempt++)
        {
            justClosed.Clear();
            issue = await LoadAsync(key, ct);
            if (issue is null) return NotFound();

            var gate = new WipGate(db, actors, claims, now, dispatch);
            var (changed, error, conflict, full, _, forbidden) = await StageEditAsync(
                issue, edit, actor, who, now, new ColumnBottoms(ranks), gate, request.WipOverride, ct);
            if (forbidden is not null) return new ObjectResult(forbidden) { StatusCode = StatusCodes.Status403Forbidden };
            if (full is not null) return Conflict(full);
            if (conflict is not null) return Conflict(conflict);
            if (error is not null) return BadRequest(error);

            if (changed && chat is not null) await chat.QueueClosedAsync(justClosed, ct);

            try
            {
                if (changed) await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                db.ChangeTracker.Clear();
                continue;
            }
            catch (DbUpdateException)
            {
                return Conflict("could not mint an issue number - try again");
            }

            await ChangelogTasks.FileForAsync(db, actors, ranks, time, justClosed, ct);
            return await ToDtoAsync(issue, ct);
        }
    }

    /// <summary>
    /// One edit, applied to many issues. The board's other half: a filter finds
    /// a hundred cards, and this moves them.
    ///
    /// Three properties hold it together. Anything wrong with the <em>edit</em>
    /// - an unknown type, a date that is not a date, a column that does not
    /// exist - refuses the whole request, because that is a request nobody
    /// meant. Anything wrong with one <em>issue</em> - a parent it may not hang
    /// under, a key naming nothing - is reported against that key and leaves it
    /// untouched, because the other ninety-nine were fine. And an issue already
    /// holding every named value is reported as unchanged rather than as
    /// edited, so re-applying a bulk edit writes no events at all.
    /// </summary>
    /// <remarks>
    /// The whole batch is one <c>SaveChanges</c>, so a database that refuses
    /// the write takes nothing with it - there is no half-applied bulk edit to
    /// discover afterwards.
    /// </remarks>
    [HttpPost("bulk")]
    public async Task<ActionResult<IssueBulkResultDto>> BulkEdit(IssueBulkEditRequest request, CancellationToken ct)
    {
        justClosed.Clear();
        if (await LevelFieldsRefusal(request, ct) is { } notAPersonLevels) return notAPersonLevels;
        if (await ProjectMoveRefusal(request.ProjectId, ct) is { } notAPersonMove) return notAPersonMove;
        if (request.ProjectId is { } targetId && !await db.Projects.AnyAsync(p => p.Id == targetId, ct))
            return BadRequest($"there is no project {targetId}");

        // Deduplicated rather than refused: a client that sent AER-1 twice meant
        // it once, and reporting the second as a failure would be a refusal
        // about nothing.
        var keys = (request.Keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (keys.Count == 0) return BadRequest("name at least one issue to edit");
        if (keys.Count > MaxBulkKeys)
            return BadRequest($"a bulk edit covers at most {MaxBulkKeys} issues at once - this one named {keys.Count}");

        var patch = new IssuePatchRequest(
            null, null, request.Type, request.StatusId, request.ParentKey, request.ReadyAt, request.DueAt, null,
            request.ProjectId, request.MoveDescendants, FiledFromKey: request.FiledFromKey);

        if (Invalid(null, null, request.Type, required: false) is { } invalid) return BadRequest(invalid);
        if (!ReadEdit(patch, out var edit, out var editError)) return BadRequest(editError);

        // The three levels ride only on the bulk request, never on the patch,
        // so ReadEdit does not know them. Each is a name, and "inherit" is the
        // clear: the parsers refuse "" and anything unknown, in the single
        // route's sentence.
        if (request.Priority is not null)
        {
            if (!PriorityLevels.TryParseOwn(request.Priority, out var priority))
                return BadRequest(IssueExpediteController.UnknownPriority(request.Priority));
            edit = edit with { SetPriority = true, Priority = priority };
        }

        if (request.PreApproval is not null)
        {
            if (!PreApprovalLevels.TryParseOwn(request.PreApproval, out var preApproval))
                return BadRequest(IssuePreApprovalController.UnknownLevel(request.PreApproval));
            edit = edit with { SetPreApproval = true, PreApproval = preApproval };
        }

        if (request.HumanWork is not null)
        {
            if (!HumanWorkValues.TryParse(request.HumanWork, out var humanWork, out var humanWorkLocal))
                return BadRequest(IssueHumanWorkController.UnknownValue(request.HumanWork));
            edit = edit with { SetHumanWork = true, HumanWork = humanWork, HumanWorkLocal = humanWorkLocal };
        }

        if (edit.IsEmpty) return BadRequest("a bulk edit has to change something");

        var actor = await caller.ActorNameAsync(ct);
        var who = await SetterAuthority.CallerAsync(actors, ct);
        var now = time.GetUtcNow();

        // One tracker for the batch: fifty issues sent to the same column are
        // fifty appends, and nothing is saved between them - see ColumnBottoms.
        var bottoms = new ColumnBottoms(ranks);

        // And the same for the WIP load: two stories in one bulk request aimed
        // at one free slot must not both be admitted. Bulk takes no override.
        var gate = new WipGate(db, actors, claims, now, dispatch);

        // Resolves every named key, orders a move's named ancestors ahead of
        // their own named descendants, then stages each through
        // StageEditAsync - fresh lists every call, so a retried attempt below
        // never sees a prior attempt's results.
        async Task<(List<string> Changed, List<string> Unchanged, List<IssueBulkFailureDto> Failures, List<(string From, string To)> Rekeyed)> ResolveAndStageAsync()
        {
            justClosed.Clear();
            var changed = new List<string>();
            var unchanged = new List<string>();
            var failures = new List<IssueBulkFailureDto>();
            var rekeyedPairs = new List<(string From, string To)>();

            var resolved = new List<(string Key, EfHatchIssue Issue)>();
            foreach (var key in keys)
            {
                var issue = await LoadAsync(key, ct);
                if (issue is null) failures.Add(new IssueBulkFailureDto(key, $"there is no {key}"));
                else resolved.Add((key, issue));
            }

            // A move can rekey a named descendant before the loop reaches that
            // descendant's own turn - EF's identity map then hands StageEditAsync
            // back the same, already-moved, already-tracked instance, which mints
            // it a second, bogus re-key. Staging every named ancestor ahead of any
            // named descendant it actually carries avoids that: by the
            // descendant's turn it is already in the target project, and
            // StageEditAsync's own "already there" check no-ops it. Skipped for an
            // ordinary bulk edit, so nothing about today's cost or ordering
            // changes for the common case.
            if (edit.ProjectId is not null)
            {
                var parentIds = await db.Issues.AsNoTracking()
                    .Select(i => new { i.Id, i.ParentId })
                    .ToDictionaryAsync(i => i.Id, i => i.ParentId, ct);
                var resolvedIds = resolved.Select(r => r.Issue.Id).ToHashSet();

                int AncestorCount(long id)
                {
                    var count = 0;
                    for (var at = parentIds.GetValueOrDefault(id); at is { } parentId; at = parentIds.GetValueOrDefault(parentId))
                    {
                        if (resolvedIds.Contains(parentId)) count++;
                    }

                    return count;
                }

                resolved = resolved.OrderBy(r => AncestorCount(r.Issue.Id)).ToList();
            }

            foreach (var (key, issue) in resolved)
            {
                var (moved, error, conflict, full, rekeyedByThis, forbidden) =
                    await StageEditAsync(issue, edit, actor, who, now, bottoms, gate, wipOverride: false, ct);
                if (forbidden is not null) failures.Add(new IssueBulkFailureDto(key, forbidden));
                else if (full is not null) failures.Add(new IssueBulkFailureDto(key, full.Error));
                else if (conflict is not null) failures.Add(new IssueBulkFailureDto(key, conflict));
                else if (error is not null) failures.Add(new IssueBulkFailureDto(key, error));
                else if (moved) changed.Add(await KeyOfAsync(issue, ct));
                else unchanged.Add(await KeyOfAsync(issue, ct));

                rekeyedPairs.AddRange(rekeyedByThis);
            }

            return (changed, unchanged, failures, rekeyedPairs);
        }

        List<string> changed;
        List<string> unchanged;
        List<IssueBulkFailureDto> failures;
        List<(string From, string To)> rekeyedPairs;

        if (edit.ProjectId is null)
        {
            (changed, unchanged, failures, rekeyedPairs) = await ResolveAndStageAsync();
            if (changed.Count > 0 && chat is not null) await chat.QueueClosedAsync(justClosed, ct);
            if (changed.Count > 0) await db.SaveChangesAsync(ct);
        }
        else
        {
            // A move mints a new number in the target project, which can race
            // the same way CreateIssueAsync's and PatchIssue's own move can -
            // so it gets the same retry, at the scale of the whole batch.
            // ChangeTracker.Clear() drops every tracked entity the aborted
            // attempt touched, so resolving, ordering and staging are all
            // redone inside the loop, not just the save - and ResolveAndStageAsync
            // starts every attempt with fresh lists, so a retried attempt
            // never double-reports a key the aborted one already counted.
            for (var attempt = 1; ; attempt++)
            {
                (changed, unchanged, failures, rekeyedPairs) = await ResolveAndStageAsync();
                if (changed.Count > 0 && chat is not null) await chat.QueueClosedAsync(justClosed, ct);

                try
                {
                    if (changed.Count > 0) await db.SaveChangesAsync(ct);
                    break;
                }
                catch (DbUpdateException) when (attempt < MintAttempts)
                {
                    db.ChangeTracker.Clear();
                }
                catch (DbUpdateException)
                {
                    return Conflict("could not mint an issue number - try again");
                }
            }
        }

        await ChangelogTasks.FileForAsync(db, actors, ranks, time, justClosed, ct);

        return new IssueBulkResultDto(
            changed, unchanged, failures, rekeyedPairs.Select(p => new IssueBulkRekeyedDto(p.From, p.To)).ToList());
    }

    /// <summary>
    /// Applies an edit to one issue, in two halves that must stay in this
    /// order: everything that can be refused is looked up first, and only then
    /// is anything on the issue touched.
    ///
    /// That ordering is what makes the bulk path safe. Both paths share one
    /// <c>SaveChanges</c> per request, so an edit that mutated a title and then
    /// discovered an illegal parent would leave the title change staged and
    /// written on behalf of a request that was refused.
    /// </summary>
    /// <returns>
    /// Whether anything changed, the sentence to refuse with if it could not be
    /// applied, a second sentence for the one refusal that is a plain
    /// <c>409</c> rather than a <c>400</c> - a live claim somewhere in a moving
    /// set - the WIP refusal, separate because it carries numbers rather than a
    /// sentence alone, and lastly the <c>{from, to}</c> pairs for every issue a
    /// project move actually moved - the root and every descendant carried with
    /// it, named by the caller or not. Empty unless a move happened.
    /// </returns>
    private async Task<(bool Changed, string? Error, string? Conflict, WipRefusalDto? Full, IReadOnlyList<(string From, string To)> Rekeyed, string? Forbidden)> StageEditAsync(
        EfHatchIssue issue, IssueEdit edit, string actor, Guid? who, DateTimeOffset now, ColumnBottoms bottoms,
        WipGate gate, bool wipOverride, CancellationToken ct)
    {
        List<(string From, string To)> rekeyed = [];

        // ---- What could be refused ----

        // Resolved first, ahead of the parent lookup below, which needs to
        // know the target project before it runs. Naming the issue's own
        // project is read as no opinion at all - the same no-op a bulk edit
        // re-sending a value already held falls through as.
        EfHatchProject? targetProject = null;
        if (edit.ProjectId is { } targetProjectId)
        {
            // A board only: this route takes lists, so a member's own list is in view here, and an
            // issue is never moved onto one - a list holds todos and nothing else.
            var found = await db.Projects.FirstOrDefaultAsync(p => p.Id == targetProjectId && p.Kind == ProjectKinds.Board, ct);
            if (found is null) return (false, $"there is no project {targetProjectId}", null, null, [], null);
            if (found.Id != issue.ProjectId) targetProject = found;
        }

        List<long>? movingIds = null;
        if (targetProject is not null)
        {
            movingIds = (edit.MoveDescendants ?? true)
                ? [issue.Id, ..await Rollup.DescendantIdsInProjectAsync(db, issue.Id, issue.ProjectId, ct)]
                : [issue.Id];

            var holders = await db.Issues
                .Where(i => movingIds.Contains(i.Id))
                .Select(i => new
                {
                    i.Id,
                    Claim = new ClaimSnapshot(
                        i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                        i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                        i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
                })
                .ToListAsync(ct);

            var held = holders.Where(h => claims.IsLive(h.Claim, now)).ToList();
            if (held.Count > 0)
            {
                var names = new List<string>(held.Count);
                foreach (var h in held) names.Add((await KeyOfAsync(h.Id, ct))!);
                return (false, null, $"{string.Join(", ", names)} - nothing moved", null, [], null);
            }
        }

        EfHatchStatus? status = null;
        if (edit.StatusId is { } statusId && statusId != issue.StatusId)
        {
            status = await db.Statuses.FirstOrDefaultAsync(s => s.Id == statusId, ct);
            if (status is null) return (false, $"there is no column {statusId}", null, null, [], null);

            // The project this status change is judged against: the one the issue
            // is moving into, when this same edit also moves projects, else the
            // one it already stands in - an issue's approval authority follows
            // where it is going to live, not where it is leaving.
            var statusProject = targetProject ?? issue.Project!;
            if (await ProtectedMoveRefusalAsync(statusProject, status, ct) is { } forbidden)
                return (false, null, null, null, [], forbidden);
            if (MergeColumnRefusal(issue, status) is { } mergeRefusal)
                return (false, mergeRefusal, null, null, [], null);
        }

        // Present-but-empty is the clear; absent is no opinion. See
        // IssuePatchRequest. A move is no exception: an issue that changes
        // project keeps the parent it has unless this same request names
        // another or sends the empty string, since a parent may stand in
        // another project.
        var parentKey = edit.ParentKey;
        (EfHatchIssue? Issue, string? Error) parent = (null, null);
        if (parentKey is not null)
        {
            var parentProjectId = targetProject?.Id ?? issue.ProjectId;
            parent = await ResolveParentAsync(parentKey, parentProjectId, edit.Type ?? issue.Type, issue.Id, ct);
            if (parent.Error is { } parentError) return (false, parentError, null, null, [], null);
        }
        else if (((edit.Type == "task" && issue.Type != "task") || targetProject is not null) && issue.ParentId is { } keptParentId)
        {
            // A retype to task, or a move to another project, keeps the parent
            // the issue has, which the parent walk above never reads - so the
            // shared-pull-request rule is asked here, of the parent it keeps:
            // a task cannot move away from a story whose tasks share one pull
            // request.
            var kept = await db.Issues.Include(i => i.Project).FirstOrDefaultAsync(i => i.Id == keptParentId, ct);
            if (kept is not null
                && SharedPullRequestRefusal(
                    kept, (await KeyOfAsync(kept, ct))!, targetProject?.Id ?? issue.ProjectId, edit.Type ?? issue.Type) is { } sharedKept)
                return (false, sharedKept, null, null, [], null);
        }

        if (edit.Type is { } retype && retype != issue.Type
            && await RetypeRefusalAsync(issue, retype, parentKey, parent.Issue, ct) is { } retypeRefusal)
            return (false, retypeRefusal, null, null, [], null);

        if (parentKey is not null && await ReparentServesRefusalAsync(issue, parent.Issue, ct) is { } servesRefusal)
            return (false, servesRefusal, null, null, [], null);

        if (targetProject is not null && await MovedStoryRefusalAsync(movingIds!, issue, targetProject, ct) is { } crossing)
            return (false, null, crossing, null, [], null);

        (EfHatchIssue? Issue, string? Error) filedFrom = (null, null);
        if (edit.FiledFromKey is not null)
        {
            filedFrom = await ResolveFiledFromAsync(db, edit.FiledFromKey, issue.Id, ct);
            if (filedFrom.Error is { } filedFromError) return (false, filedFromError, null, null, [], null);
        }

        // Pre-approval is asked the single route's own gate, of the project the
        // issue will stand in - the one it moves into, when this same edit also
        // moves it, as the column gate above does. Before the WIP admission,
        // which stays last.
        if (edit.SetPreApproval && edit.PreApproval != issue.PreApproval
            && await IssuePreApprovalController.LevelRefusalAsync(db, access, targetProject ?? issue.Project!, issue.PreApproval, edit.PreApproval, ct) is { } preForbidden)
            return (false, null, null, null, [], (string)preForbidden.Value!);

        // Asked last, and only when the column is actually changing, so a
        // board with no limit set pays no read and nothing after this can
        // refuse the edit once the gate has admitted it.
        WipVerdict? wip = null;
        if (status is not null)
        {
            // The parent the card is left with after this edit: the one it is
            // being reparented to, when it is, otherwise its own - the same
            // rule the type is already judged by just above.
            var parentId = edit.ParentKey is not null ? parent.Issue?.Id : issue.ParentId;
            wip = await gate.AdmitAsync(issue, status.Id, edit.Type ?? issue.Type, parentId, wipOverride, ct);
            if (wip.Kind == WipVerdictKind.Refused) return (false, null, null, wip.Refusal, [], null);
        }

        // ---- What is written ----

        var events = new List<EfHatchIssueEvent>();

        // Asked only when a text is changing, so an edit of anything else pays no read.
        var writer = edit.Description is not null || edit.Specification is not null
            ? await IssueTextWriters.CallerAsync(caller, ct)
            : default;

        // The description as it stands before this request, taken ahead of the
        // description block: one request may change both texts, and the
        // breakdown records the description the Specification was written from.
        var descriptionBefore = issue.Description;

        if (edit.Title is { Length: > 0 } title && title != issue.Title)
        {
            events.Add(Event(actor, EfHatchIssueEvent.Retitled, new { from = issue.Title, to = title }, now));
            issue.Retitle(title);
        }

        if (edit.Description is { } description && description != issue.Description)
        {
            events.Add(Event(actor, EfHatchIssueEvent.Redescribed, new { from = issue.Description, to = description }, now));
            issue.Description = description;
            IssueTextWriters.SetDescription(issue, writer, description);
            // A person's change to the description takes the left-whole mark
            // off. A key cannot reach here: DescriptionRefusal has refused it.
            issue.ClearLeftWhole();
            // The design answered the old description, so it is to be done
            // again. A Specification write does not reach here.
            issue.DesignDoneAt = null;
        }

        // The specification is a text of its own: a change writes its own event,
        // never a redescribed one, and neither a key nor a person is refused.
        if (edit.Specification is { } specification && specification != issue.Specification)
        {
            events.Add(Event(actor, EfHatchIssueEvent.Respecified, new { from = issue.Specification, to = specification }, now));
            issue.Specification = specification;
            IssueTextWriters.SetSpecification(issue, writer, specification);

            // What Hatch remembers of the last breakdown - see IssueTextWriters.
            // Judged by the column the issue stood in when the request arrived:
            // the column change, if any, is staged further down.
            if (string.IsNullOrWhiteSpace(specification))
                await IssueTextWriters.RemoveBreakdownAsync(db, issue.Id, ct);
            else if (writer.Kind == ActorKind.Key)
            {
                var board = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
                if (Columns.LeftOfImplementation(board, issue.StatusId))
                {
                    var handed = await IssueTextWriters.HandedDescriptionAsync(db, claims, issue, actor, descriptionBefore, now, ct);
                    await IssueTextWriters.RecordKeyRespecifiedAsync(db, issue, handed, ct);
                }
            }
            else
                await IssueTextWriters.MarkChangedByPersonAsync(db, issue.Id, ct);
        }

        if (edit.Type is { } type && type != issue.Type)
        {
            events.Add(Event(actor, EfHatchIssueEvent.Retyped, new { from = issue.Type, to = type }, now));
            issue.Type = type;
        }

        if (status is not null)
        {
            // The whole ordered board, read once: the from row needs two of
            // its flags below, NoCode.ClearOnMove needs the same board to walk,
            // and Columns.CrossesStart needs it to say whether this move starts
            // the issue - one query rather than three for the same move.
            var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
            var from = statuses.FirstOrDefault(s => s.Id == issue.StatusId);
            events.Add(Event(actor, EfHatchIssueEvent.StatusChanged, IssueEventPayload.StatusChanged(from, status), now));

            Starts.Record(issue, from is not null && Columns.CrossesStart(statuses, from.Id, status.Id), who, now);

            issue.StatusId = status.Id;
            issue.ClosedAt = Columns.ClosedAt(from, status, now, issue.ClosedAt);
            if (ChangelogTasks.JustClosed(from, status, issue)) justClosed.Add(issue);
            if (NoCode.ClearOnMove(issue, status, statuses, actor, now) is { } cleared)
                events.Add(cleared);
            events.AddRange(await Recusals.EndOnMoveAsync(db, issue, from, status, actor, now, ct));
            // A column change through PATCH has no neighbours to sit between,
            // so the card goes to the bottom of the new column. The board sends
            // its drops to `move`, which does have them.
            issue.Rank = await bottoms.NextAsync(status.Id, ct);

            if (wip is { Kind: WipVerdictKind.Overridden } overridden)
                foreach (var over in overridden.Overrides)
                    events.Add(Event(actor, EfHatchIssueEvent.WipOverridden, WipOverriddenPayload(over, status.Name), now));

            // Newly shelved - not shuffled between two deferred columns. See
            // Deferrals: the issues waiting on this one are about to wait
            // indefinitely, and they are told on their own tickets.
            if (status.IsDeferred && from?.IsDeferred != true)
                await Deferrals.NoteAsync(db, [issue.Id], status, actor, now, ct);

            // Landing - terminal or deferred - sends back every todo that was waiting on this one, in this save.
            await TodoReturns.StageAsync(db, [(issue.Id, from, status)], actor, now, ct);
        }

        // Both dates read present-but-empty as the clear, the same way ParentKey
        // does. The comparison is on the formatted string rather than on the
        // instant and the flag separately: those two are one fact, and comparing
        // them apart is how "2026-09-12" re-sent unchanged ends up logged as an
        // edit against the midnight it is stored as.
        if (edit.SetReady)
        {
            var from = IssueMoment.Format(issue.ReadyAt, issue.ReadyAtHasTime);
            var to = IssueMoment.Format(edit.ReadyAt?.At, edit.ReadyAt?.HasTime ?? false);

            if (to != from)
            {
                events.Add(Event(actor, EfHatchIssueEvent.ReadyChanged, new { from, to }, now));
                issue.ReadyAt = edit.ReadyAt?.At;
                issue.ReadyAtHasTime = edit.ReadyAt?.HasTime ?? false;
            }
        }

        if (edit.SetDue)
        {
            var from = IssueMoment.Format(issue.DueAt, issue.DueAtHasTime);
            var to = IssueMoment.Format(edit.DueAt?.At, edit.DueAt?.HasTime ?? false);

            if (to != from)
            {
                events.Add(Event(actor, EfHatchIssueEvent.DueChanged, new { from, to }, now));
                issue.DueAt = edit.DueAt?.At;
                issue.DueAtHasTime = edit.DueAt?.HasTime ?? false;
            }
        }

        if (edit.SetAskedBy)
        {
            // A person since deleted is no part of what the todo reads as holding,
            // so sending back the name alone is not a change - see IssueProjection.
            var heldPerson = (await actors.ResolveAsync(ActorKind.Person, issue.AskedByPersonId, ct))?.Id;

            if (edit.AskedBy?.Name != issue.AskedByName || edit.AskedBy?.PersonId != heldPerson)
            {
                var from = TodoOrigin.AskedByPayload(issue.AskedByName is { } was ? new(was, issue.AskedByPersonId) : null);
                events.Add(Event(actor, EfHatchIssueEvent.AskedByChanged, new { from, to = TodoOrigin.AskedByPayload(edit.AskedBy) }, now));
                issue.AskedByName = edit.AskedBy?.Name;
                issue.AskedByPersonId = edit.AskedBy?.PersonId;
            }
        }

        if (edit.SetSource)
        {
            var held = issue.SourceKind is { } kind ? new SourceDto(kind, issue.SourceQuote, issue.SourceLink, issue.SourceName) : null;

            if (edit.Source != held)
            {
                events.Add(Event(
                    actor, EfHatchIssueEvent.SourceChanged,
                    new { from = TodoOrigin.SourcePayload(held), to = TodoOrigin.SourcePayload(edit.Source) }, now));
                issue.SourceKind = edit.Source?.Kind;
                issue.SourceQuote = edit.Source?.Quote;
                issue.SourceLink = edit.Source?.Link;
                issue.SourceName = edit.Source?.Name;
            }
        }

        if (edit.SetNeedsTicket && edit.NeedsTicket != issue.NeedsTicket)
        {
            events.Add(Event(actor, EfHatchIssueEvent.NeedsTicketChanged, new { from = issue.NeedsTicket, to = edit.NeedsTicket }, now));
            issue.NeedsTicket = edit.NeedsTicket;
        }

        if (edit.SetLeftOutOfReport && edit.LeftOutOfReport != issue.LeftOutOfReport)
        {
            events.Add(Event(actor, EfHatchIssueEvent.LeftOutOfReportChanged, new { from = issue.LeftOutOfReport, to = edit.LeftOutOfReport }, now));
            issue.LeftOutOfReport = edit.LeftOutOfReport;
        }

        // The three levels: each writes its own setting and nothing below it,
        // with the single route's event and payload. Who set a priority or a
        // pre-approval level is recorded as the single route records it, and
        // cleared on inherit.
        if (edit.SetPriority && edit.Priority != issue.Priority)
        {
            events.Add(Event(
                actor, EfHatchIssueEvent.PriorityChanged,
                new { from = PriorityLevels.OwnName(issue.Priority), to = PriorityLevels.OwnName(edit.Priority) }, now));
            issue.Priority = edit.Priority;
            issue.PrioritySetBy = edit.Priority is null ? null : who;
        }

        if (edit.SetPreApproval && edit.PreApproval != issue.PreApproval)
        {
            events.Add(Event(
                actor, EfHatchIssueEvent.PreApprovalChanged,
                new { from = PreApprovalLevels.OwnName(issue.PreApproval), to = PreApprovalLevels.OwnName(edit.PreApproval) }, now));
            issue.PreApproval = edit.PreApproval;
            issue.PreApprovalSetBy = edit.PreApproval is null ? null : who;
        }

        if (edit.SetHumanWork && (edit.HumanWork != issue.HumanWork || edit.HumanWorkLocal != (issue.HumanWorkLocal == true)))
        {
            events.Add(Event(
                actor, EfHatchIssueEvent.HumanWorkChanged,
                new { from = HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true), to = HumanWorkValues.Name(edit.HumanWork, edit.HumanWorkLocal) }, now));
            issue.HumanWork = edit.HumanWork;
            issue.HumanWorkLocal = edit.HumanWorkLocal ? true : null;
        }

        // Present-but-empty clears, the same as the dates. The event is what
        // makes the trail hold every pull request the issue ever had, while the
        // column holds the one it is being reviewed at now.
        if (edit.SetPullRequest && edit.PullRequestUrl != issue.PullRequestUrl)
        {
            events.Add(Event(
                actor,
                EfHatchIssueEvent.PullRequestChanged,
                new { from = issue.PullRequestUrl, to = edit.PullRequestUrl },
                now));

            // A pull request is a branch: the issue did not finish with no code.
            if (!string.IsNullOrWhiteSpace(edit.PullRequestUrl) && NoCode.Declared(issue))
                events.Add(NoCode.SetAside(issue, new { pullRequest = edit.PullRequestUrl }, actor, now));

            // Read before the clear below empties it: whether this patch is the
            // loop recording the pull request it just opened from the issue's
            // own waiting text, never a person's hatch pr and never a bulk edit -
            // see IssuePatchRequest.OpenedWaitingPullRequest.
            var openedFromWaiting = edit.OpenedWaitingPullRequest == true
                && !string.IsNullOrWhiteSpace(edit.PullRequestUrl)
                && WaitingPullRequest.Has(issue)
                && _trainActs is not null
                && await caller.IsProgramAsync(ct);

            // The pull request is open now, so the waiting one is spent.
            if (!string.IsNullOrWhiteSpace(edit.PullRequestUrl)
                && WaitingPullRequest.ClearOnRecord(issue, edit.PullRequestUrl, actor, now) is { } spent)
                events.Add(spent);

            if (openedFromWaiting)
                await _trainActs!.RecordAsync(issue.Project!, actor, TrainActKinds.OpenedPullRequest, issue.Id, now, ct);

            issue.PullRequestUrl = edit.PullRequestUrl;
            issue.PullRequestClosedAt = null;
            issue.PullRequestMergeState = null;
            issue.PullRequestReviewDecision = null;
            issue.PullRequestHeadSha = null;
            issue.PullRequestHeadBranch = null;
            issue.PullRequestHeadSince = null;
            issue.PullRequestReadAt = null;

            if (string.IsNullOrWhiteSpace(edit.PullRequestUrl))
            {
                issue.PullRequestRecordedBy = null;
                issue.PullRequestRecordedByKind = null;
            }
            else
            {
                issue.PullRequestRecordedBy = actor;
                issue.PullRequestRecordedByKind = await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person;
            }
        }

        if (parentKey is not null && parent.Issue?.Id != issue.ParentId)
        {
            var from = issue.ParentId is null ? null : await KeyOfAsync(issue.ParentId.Value, ct);
            var to = parent.Issue is null ? null : await KeyOfAsync(parent.Issue, ct);
            events.Add(Event(actor, EfHatchIssueEvent.ParentChanged, new { from, to }, now));
            issue.ParentId = parent.Issue?.Id;
        }

        if (edit.FiledFromKey is not null && filedFrom.Issue?.Id != issue.FiledFromId)
        {
            var from = issue.FiledFromId is null ? null : await KeyOfAsync(issue.FiledFromId.Value, ct);
            var to = filedFrom.Issue is null ? null : await KeyOfAsync(filedFrom.Issue, ct);
            events.Add(Event(actor, EfHatchIssueEvent.FiledFromChanged, new { from, to }, now));
            issue.FiledFromId = filedFrom.Issue?.Id;
        }

        if (targetProject is not null)
        {
            var target = targetProject;

            // Rank-then-id - the same "board order" convention
            // IssueClaims.LineageAsync, Rollup's NodesAsync and Dispatch
            // already use. The identity map hands back the same tracked
            // instance for issue.Id that LoadAsync already attached, so the
            // root is not double-tracked.
            var moving = await db.Issues
                .Where(i => movingIds!.Contains(i.Id))
                .OrderBy(i => i.Rank).ThenBy(i => i.Id)
                .ToListAsync(ct);

            // Every member shares one project before the move - captured
            // from the root now, since re-deriving a moving issue's old key
            // after its own fields change below would read the new project
            // instead.
            var oldProjectKey = issue.Project!.Key;
            var oldKeys = moving.ToDictionary(m => m.Id, m => IssueKey.Format(oldProjectKey, m.Number));

            foreach (var m in moving)
            {
                m.Number = target.NextIssueNumber++;
                m.ProjectId = target.Id;

                // EF does not refresh an already-loaded reference navigation
                // just because the FK scalar changed - IssueProjection's
                // ToDtosAsync fallback would otherwise hand back the old
                // project's key in the response DTO despite ProjectId
                // already being correct underneath.
                m.Project = target;
                m.UpdatedAt = now;

                var newKey = IssueKey.Format(target.Key, m.Number);
                object payload = m.Id == issue.Id
                    ? new { from = oldKeys[m.Id], to = newKey, descendants = moving.Count - 1 }
                    : new { from = oldKeys[m.Id], to = newKey };
                m.Events.Add(Event(actor, EfHatchIssueEvent.ProjectChanged, payload, now));
                rekeyed.Add((oldKeys[m.Id], newKey));
            }

            // A capability belongs to a project, so an ambition's go with it. Done for the rows
            // an older build wrote with no project too: they now say where they are.
            var movedIds = moving.Select(m => m.Id).ToList();
            foreach (var held in await db.Capabilities.Where(c => c.IssueId != null && movedIds.Contains(c.IssueId.Value)).ToListAsync(ct))
                held.ProjectId = target.Id;

            // A story or bug that carries an override and has nothing started
            // under it goes back to inheriting, so the invariant "every override
            // under an enforced project is locked" holds across a move too. In
            // memory: the status is whatever this edit has already staged.
            if (target.OnePullRequestPolicy == OnePullRequestPolicies.Enforced)
                OnePrLock.ReturnToInherit(
                    OnePrLock.OverriddenAndUnstartedAmong(
                        moving, await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct)),
                    actor, now, "the story moved into a project that enforces its one-PR default with nothing under it started");
        }

        if (events.Count == 0 && targetProject is null) return (false, null, null, null, rekeyed, null);

        foreach (var e in events) issue.Events.Add(e);
        issue.UpdatedAt = now;
        return (true, null, null, null, rekeyed, null);
    }

    /// <summary>
    /// Removes an issue, its comments, and its events. The accepted MVP gap,
    /// written down in the plan: a deleted issue takes its audit trail with it.
    ///
    /// Its children are outdented rather than deleted. Losing a parent is an
    /// outdent; deleting an epic should not quietly take eleven stories off the
    /// board.
    /// </summary>
    [HttpDelete("{key}")]
    [TodoAct(TodoKeyRefusals.Delete)]
    [TakesLists]
    public async Task<IActionResult> DeleteIssue(string key, CancellationToken ct)
    {
        var issue = await LoadAsync(key, ct);
        if (issue is null) return NotFound();

        var children = await db.Issues.Where(i => i.ParentId == issue.Id).ToListAsync(ct);
        foreach (var child in children) child.ParentId = null;

        // Provenance, not structure: the database's SetNull would clear these
        // anyway; done here for the providers that do not apply it, and with
        // no event, since nothing about the issues filed from it was edited.
        var filed = await db.Issues.Where(i => i.FiledFromId == issue.Id).ToListAsync(ct);
        foreach (var other in filed) other.FiledFromId = null;

        // An ambition's capabilities stay on its project, with no ambition and so no
        // position, and their verdicts and history with them. The database's SetNull
        // clears the ambition anyway; done here for the providers that do not apply it.
        foreach (var capability in await db.Capabilities.Where(c => c.IssueId == issue.Id).ToListAsync(ct))
        {
            capability.IssueId = null;
            capability.Position = null;
            capability.ProjectId = issue.ProjectId;
        }

        // The same for a stopgap whose cause this was: it is left with no
        // cause, so express stops carrying it until a person approves.
        var covered = await db.Issues.Where(i => i.StopgapCauseId == issue.Id).ToListAsync(ct);
        foreach (var other in covered) other.StopgapCauseId = null;

        // A work-session line about a todo goes with it. The database's cascade is the guarantee; this is
        // for the providers that do not apply one.
        if (issue.Type == EfHatchIssue.Todo)
            db.WorkSessionEntries.RemoveRange(await db.WorkSessionEntries.Where(e => e.TodoId == issue.Id).ToListAsync(ct));

        db.Issues.Remove(issue);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---- The drag ----

    /// <summary>
    /// Where a card landed. The client names the neighbours it can see and
    /// never a rank - the server computes the number, which is what keeps the
    /// board, a script, and Claude all moving a card the same way.
    /// </summary>
    /// <remarks>
    /// A move within a column writes no event. Tidying a column is board
    /// hygiene rather than work, and logging it would bury the status changes
    /// that matter under a hundred lines of dragging.
    ///
    /// <c>FromStatusId</c> is a precondition on what the caller last saw: a
    /// card that is anywhere else is a 409 and nothing is written. The board
    /// is up to thirty seconds behind and the loop moves cards all night, so an
    /// undo names the column it is taking the card out of.
    /// </remarks>
    [HttpPost("{key}/move")]
    [TodoAct(TodoKeyRefusals.Move)]
    public async Task<ActionResult<IssueDto>> MoveIssue(string key, IssueMoveRequest request, CancellationToken ct)
    {
        justClosed.Clear();
        var issue = await LoadAsync(key, ct);
        if (issue is null) return NotFound();

        if (await CheckClaimMoveRefusalAsync(issue, key, ct) is { } checkRefusal) return Conflict(checkRefusal);

        if (await OverrideRefusal(request.WipOverride, ct) is { } notAPerson) return notAPerson;

        var status = await db.Statuses.FirstOrDefaultAsync(s => s.Id == request.StatusId, ct);
        if (status is null) return BadRequest($"there is no column {request.StatusId}");

        if (request.FromStatusId is { } expected && issue.StatusId != expected)
        {
            var current = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == issue.StatusId, ct);
            return Conflict($"{key} is in {current?.Name ?? "another column"} now - nothing moved");
        }

        var after = await NeighbourIdAsync(request.AfterKey, ct);
        var before = await NeighbourIdAsync(request.BeforeKey, ct);

        var changedColumn = issue.StatusId != status.Id;
        if (changedColumn)
        {
            if (await ProtectedMoveRefusalAsync(issue.Project!, status, ct) is { } forbidden)
                return new ObjectResult(forbidden) { StatusCode = StatusCodes.Status403Forbidden };
            if (MergeColumnRefusal(issue, status) is { } mergeRefusal) return BadRequest(mergeRefusal);

            var now = time.GetUtcNow();
            var gate = new WipGate(db, actors, claims, now, dispatch);
            var wip = await gate.AdmitAsync(issue, status.Id, issue.Type, issue.ParentId, request.WipOverride, ct);
            if (wip.Kind == WipVerdictKind.Refused) return Conflict(wip.Refusal);

            var actor = await caller.ActorNameAsync(ct);
            var who = await SetterAuthority.CallerAsync(actors, ct);
            var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
            var from = statuses.FirstOrDefault(s => s.Id == issue.StatusId);
            issue.Events.Add(Event(actor, EfHatchIssueEvent.StatusChanged, IssueEventPayload.StatusChanged(from, status), now));
            if (wip.Kind == WipVerdictKind.Overridden)
                foreach (var over in wip.Overrides)
                    issue.Events.Add(Event(actor, EfHatchIssueEvent.WipOverridden, WipOverriddenPayload(over, status.Name), now));
            issue.UpdatedAt = now;

            Starts.Record(issue, from is not null && Columns.CrossesStart(statuses, from.Id, status.Id), who, now);

            issue.StatusId = status.Id;
            issue.ClosedAt = Columns.ClosedAt(from, status, now, issue.ClosedAt);
            if (ChangelogTasks.JustClosed(from, status, issue)) justClosed.Add(issue);
            if (NoCode.ClearOnMove(issue, status, statuses, actor, now) is { } cleared)
                issue.Events.Add(cleared);
            foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, status, actor, now, ct))
                issue.Events.Add(ended);

            // The board has no deferred column to drop onto, so this endpoint
            // is not how a ticket is usually shelved - but it is an endpoint,
            // and a note owed to whoever is waiting is not owed less because
            // the move came in through a different door. Same call, same rule.
            if (status.IsDeferred && from?.IsDeferred != true)
                await Deferrals.NoteAsync(db, [issue.Id], status, actor, now, ct);

            // Same door-independent rule: landing sends back the todos that waited on this ticket.
            await TodoReturns.StageAsync(db, [(issue.Id, from, status)], actor, now, ct);
        }

        // The rank is computed after the column is set, and both are saved in
        // one call - so a renumbered column and the card that caused it can
        // never land separately.
        issue.Rank = await ranks.PlaceAsync(status.Id, issue.Id, after, before, ct);
        if (chat is not null) await chat.QueueClosedAsync(justClosed, ct);
        await db.SaveChangesAsync(ct);
        await ChangelogTasks.FileForAsync(db, actors, ranks, time, justClosed, ct);

        return await ToDtoAsync(issue, ct);
    }

    // ---- Loading ----

    /// <summary>
    /// The issue a display key names, tracked. Any key that does not resolve -
    /// malformed, an unknown project, a number nobody minted - is the same 404,
    /// because there is nothing useful to tell apart between them.
    /// </summary>
    private async Task<EfHatchIssue?> LoadAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
    }

    /// <summary>A neighbour named by the client, or null when it named none - or one that has since gone.</summary>
    private async Task<long?> NeighbourIdAsync(string? key, CancellationToken ct)
    {
        if (key is null || !IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.WithKey(projectKey, number).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
    }

    // ---- Parenting ----

    /// <summary>
    /// The issue a key says this one was filed from. Provenance only, so the
    /// one rule is that it exists, and it is not the issue itself: no project
    /// check, no type pairing, no cycle walk - A filed from B and B from A
    /// is harmless, nothing reads the chain.
    /// </summary>
    /// <param name="key">Null for "no opinion", empty for "filed from nothing".</param>
    /// <param name="selfId">The issue being edited, when it already exists.</param>
    internal static async Task<(EfHatchIssue? Issue, string? Error)> ResolveFiledFromAsync(
        HatchContext db, string? key, long? selfId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return (null, null);
        if (!IssueKey.TryParse(key, out var projectKeyPart, out var number))
            return (null, $"\"{key}\" is not an issue key");

        var source = await db.Issues.Include(i => i.Project)
            .WithKey(projectKeyPart, number).FirstOrDefaultAsync(ct);
        // A todo is none of the board's: this route takes lists, so it is in view, and reads as absent.
        // So is anything that stands in a list.
        if (source is null || source.Type == EfHatchIssue.Todo || source.Project!.Kind != ProjectKinds.Board) return (null, $"there is no {key}");
        if (source.Id == selfId) return (null, "an issue cannot be filed from itself");
        return (source, null);
    }

    /// <summary>
    /// The parent a key names, checked against every rule that makes a
    /// hierarchy a hierarchy: it exists, the type pairing is legal, and it is not
    /// below the issue being parented. A parent may stand in another project,
    /// except that a task cannot hang under a story or bug that shares one pull
    /// request across its tasks (<see cref="SharedPullRequestRefusal"/>).
    /// </summary>
    /// <param name="parentKey">Null for "no opinion", empty for "no parent".</param>
    /// <param name="selfId">The issue being parented, when it already exists - what the cycle walk is looking for.</param>
    private async Task<(EfHatchIssue? Issue, string? Error)> ResolveParentAsync(
        string? parentKey, int projectId, string type, long? selfId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(parentKey)) return (null, null);
        if (!IssueKey.TryParse(parentKey, out var projectKeyPart, out var number))
            return (null, $"\"{parentKey}\" is not an issue key");

        var parent = await db.Issues.Include(i => i.Project)
            .WithKey(projectKeyPart, number).FirstOrDefaultAsync(ct);
        if (parent is null) return (null, $"there is no {parentKey}");

        if (parent.Id == selfId) return (null, "an issue cannot be its own parent");

        if (EfHatchIssue.LegalParentTypes.TryGetValue(type, out var parents) && parents.Length == 0)
            return (null, $"{Article(type)} {type} takes no parent");

        if (EfHatchIssue.LegalParentTypes.TryGetValue(type, out var legal) && !legal.Contains(parent.Type))
            return (null,
                $"{Article(type)} {type} hangs under {string.Join(" or ", legal.Select(t => $"{Article(t)} {t}"))}, "
                + $"not {Article(parent.Type)} {parent.Type}");

        if (SharedPullRequestRefusal(parent, parentKey, projectId, type) is { } shared) return (null, shared);

        if (await AllHoldRefusalAsync(parent, parentKey, type, selfId, ct) is { } allHold) return (null, allHold);
        if (await SpentBudgetRefusalAsync(parent, parentKey, type, selfId, ct) is { } spent) return (null, spent);

        // Walk up from the proposed parent. Reaching the issue being parented
        // means the link would close a loop - which is not merely untidy: the
        // detail page follows parents, and a loop is a page that never finishes
        // rendering.
        if (selfId is { } self)
        {
            var seen = new HashSet<long>();
            var ancestor = parent.ParentId;
            while (ancestor is { } id && seen.Add(id))
            {
                if (id == self) return (null, $"{parentKey} is already below this issue");
                ancestor = await db.Issues.Where(i => i.Id == id).Select(i => i.ParentId).FirstOrDefaultAsync(ct);
            }
        }

        return (parent, null);
    }

    /// <summary>
    /// The refusal for a retype that would leave the hierarchy with a link the
    /// type table does not allow, and that no parent check has looked at: an
    /// issue becoming an ambition while it has a parent or a child that is not
    /// an epic, an ambition becoming a type its epics cannot hang under, and an
    /// issue under an ambition becoming a type that cannot, and an ambition that
    /// holds capabilities becoming anything else. A type that takes no parent
    /// (an ambition, a brainstorm, a screening) is refused to an issue that has one, and a
    /// brainstorm or a screening, which take no children, to an issue that has any. Other retypes are
    /// left to the person making them. Null when none of these applies.
    /// </summary>
    /// <param name="parentKey">The patch's own <c>parentKey</c>: null keeps the parent, empty clears it, else <paramref name="named"/> is the one it is given.</param>
    private async Task<string?> RetypeRefusalAsync(
        EfHatchIssue issue, string newType, string? parentKey, EfHatchIssue? named, CancellationToken ct)
    {
        EfHatchIssue? parentAfter = parentKey is null
            ? issue.ParentId is { } keptId ? await db.Issues.Include(i => i.Project).FirstOrDefaultAsync(i => i.Id == keptId, ct) : null
            : named;

        if (issue.Type == "ambition" && newType != "ambition")
        {
            var held = await db.Capabilities.CountAsync(c => c.IssueId == issue.Id, ct);
            if (held > 0)
                return $"{await KeyOfAsync(issue, ct)} holds {held} {(held == 1 ? "capability" : "capabilities")}, "
                    + "so it cannot stop being an ambition";
        }

        if (EfHatchIssue.LegalParentTypes.TryGetValue(newType, out var noParents) && noParents.Length == 0 && parentAfter is not null)
            return $"{Article(newType)} {newType} takes no parent, and {await KeyOfAsync(parentAfter, ct)} is above {await KeyOfAsync(issue, ct)}";

        if (newType == "ambition" || newType == "brainstorm" || newType == "screening" || issue.Type == "ambition")
        {
            var children = await db.Issues.Include(i => i.Project)
                .Where(i => i.ParentId == issue.Id).OrderBy(i => i.Number).ToListAsync(ct);
            foreach (var child in children)
            {
                if (EfHatchIssue.LegalParentTypes.TryGetValue(child.Type, out var legal) && legal.Contains(newType)) continue;
                return $"{await KeyOfAsync(child, ct)} is {Article(child.Type)} {child.Type}, "
                    + $"which cannot hang under {Article(newType)} {newType}";
            }
        }

        if (parentAfter?.Type == "ambition"
            && EfHatchIssue.LegalParentTypes.TryGetValue(newType, out var parentLegal) && !parentLegal.Contains("ambition"))
            return $"{Article(newType)} {newType} cannot hang under {Article(parentAfter.Type)} {parentAfter.Type}, "
                + $"and {await KeyOfAsync(issue, ct)} hangs under {await KeyOfAsync(parentAfter, ct)}";

        return null;
    }

    /// <summary>
    /// The refusal for a reparent that would leave an epic serving a capability
    /// of an ambition it no longer hangs beneath. Judged for the issue and every
    /// issue below it, since an epic keeps its ambition by way of whatever it
    /// hangs from: the ambition the new parent leads to (none, when the parent
    /// is cleared) is the only one a link below may name. Null when nothing
    /// served is left behind. See <see cref="IssueServesController"/>.
    /// </summary>
    /// <param name="parent">The parent the patch names, null when it clears the parent.</param>
    private async Task<string?> ReparentServesRefusalAsync(EfHatchIssue issue, EfHatchIssue? parent, CancellationToken ct)
    {
        var subtree = new List<long> { issue.Id };
        var frontier = new List<long> { issue.Id };
        while (frontier.Count > 0)
        {
            frontier = await db.Issues.Where(i => i.ParentId != null && frontier.Contains(i.ParentId.Value))
                .Select(i => i.Id).ToListAsync(ct);
            frontier = frontier.Except(subtree).ToList();
            subtree.AddRange(frontier);
        }

        var links = await db.CapabilityLinks.AsNoTracking()
            .Where(l => subtree.Contains(l.IssueId) && l.Capability!.IssueId != null)
            .OrderBy(l => l.Issue!.Project!.Key).ThenBy(l => l.Issue!.Number).ThenBy(l => l.CapabilityId)
            .Select(l => new { l.IssueId, l.CapabilityId, AmbitionId = l.Capability!.IssueId!.Value, l.Capability!.Statement })
            .ToListAsync(ct);
        if (links.Count == 0) return null;

        var ambitionId = await IssueServesController.AmbitionAboveAsync(db, parent?.Id, ct);
        var held = links.FirstOrDefault(l => l.AmbitionId != ambitionId);
        if (held is null) return null;

        return $"{await KeyOfAsync(held.IssueId, ct)} serves capability {held.CapabilityId} ({held.Statement}) "
            + $"of {await KeyOfAsync(held.AmbitionId, ct)}, and would no longer hang beneath it";
    }

    /// <summary>
    /// The refusal for moving a story or bug into a project where its one-PR setting
    /// reads true while a task of its would stand in another project. A task
    /// carried with it moves into the target, and one already in the target stops
    /// being across a line; one left behind (<c>moveDescendants: false</c>) or in a
    /// third project stays under the story, and is counted. Read off the setting
    /// the story will have after the move, as the write below works it out: an
    /// enforced target returns an unstarted override to inherit. Null when
    /// nothing crosses.
    /// </summary>
    private async Task<string?> MovedStoryRefusalAsync(
        IReadOnlyList<long> movingIds, EfHatchIssue root, EfHatchProject target, CancellationToken ct)
    {
        var moving = await db.Issues.Where(i => movingIds.Contains(i.Id)).ToListAsync(ct);
        var stories = moving.Where(m => m.Type is "story" or "bug").ToList();
        if (stories.Count == 0) return null;

        var returned = new HashSet<long>();
        if (target.OnePullRequestPolicy == OnePullRequestPolicies.Enforced)
        {
            var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
            returned = OnePrLock.OverriddenAndUnstartedAmong(moving, statuses).Select(m => m.Id).ToHashSet();
        }

        foreach (var story in stories)
        {
            var reads = returned.Contains(story.Id) ? target.OnePullRequest : story.OnePullRequest ?? target.OnePullRequest;
            if (!reads) continue;

            var count = await OnePrLock.CrossProjectTaskCountAsync(db, [story.Id], ct, exceptProjectId: target.Id, movingIds: movingIds);
            if (count > 0)
                return OnePrLock.CrossProjectRefusal(IssueKey.Format(root.Project!.Key, story.Number), count);
        }

        return null;
    }

    /// <summary>
    /// The refusal for a task that would stand in another project from a story or
    /// bug whose tasks share one pull request: one pull request is one branch in
    /// one repository, and a project owns its repositories. Null for every other
    /// pairing. <paramref name="parent"/> must have its project loaded.
    /// </summary>
    private static string? SharedPullRequestRefusal(EfHatchIssue parent, string parentKey, int projectId, string type) =>
        type == "task" && parent.Type is "story" or "bug" && parent.ProjectId != projectId
        && (parent.OnePullRequest ?? parent.Project!.OnePullRequest)
            ? $"{parentKey} shares one pull request across its tasks, so they stay in {parent.Project!.Key}"
            : null;

    /// <summary>
    /// Whether this is a program carving a new epic under an ambition: the type
    /// is an epic, the parent is an ambition, the caller is a key, and the epic
    /// is not already under that parent. An epic that already hangs under the
    /// ambition may re-send its own parent key, since nothing about its parent
    /// is changing. The guards the two refusals for an ambition share.
    /// </summary>
    private async Task<bool> IsProgramCarvingAsync(EfHatchIssue parent, string type, long? selfId, CancellationToken ct)
    {
        if (type != "epic" || parent.Type != "ambition") return false;
        if (!await caller.IsProgramAsync(ct)) return false;

        if (selfId is { } self)
        {
            var currentParentId = await db.Issues.Where(i => i.Id == self).Select(i => i.ParentId).FirstOrDefaultAsync(ct);
            if (currentParentId == parent.Id) return false;
        }

        return true;
    }

    /// <summary>
    /// The refusal for a key filing or moving an epic under an ambition whose
    /// every capability's newest verdict is holds: nothing is left to carve.
    /// A capability with no verdict yet, or an ambition with no capabilities
    /// at all, is never refused, and a person never is. An epic that already
    /// hangs under the ambition may re-send its own <paramref name="parentKey"/>
    /// with no refusal, since nothing about its parent is changing.
    /// </summary>
    private async Task<string?> AllHoldRefusalAsync(
        EfHatchIssue parent, string parentKey, string type, long? selfId, CancellationToken ct)
    {
        if (!await IsProgramCarvingAsync(parent, type, selfId, ct)) return null;

        var ids = await db.Capabilities.Where(c => c.IssueId == parent.Id).Select(c => c.Id).ToListAsync(ct);
        if (ids.Count == 0) return null;

        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, ids, ct);
        var allHold = ids.All(id => newest.TryGetValue(id, out var v) && v.Verdict == EfHatchCapabilityVerdict.Holds);
        return allHold ? $"every capability of {parentKey} holds, and nothing is left to carve" : null;
    }

    /// <summary>
    /// The refusal for a key filing or moving an epic under an ambition whose
    /// budget is spent: the second way an ambition stops carving. An ambition
    /// with no budget is never refused, whatever it has cost, and a person never
    /// is. The sum is <see cref="AmbitionBudget.ReadAsync"/>'s, the one the
    /// budget route reads. Work already in flight is untouched: only a new epic
    /// is refused, and one already under the ambition may re-send its parent.
    /// </summary>
    private async Task<string?> SpentBudgetRefusalAsync(
        EfHatchIssue parent, string parentKey, string type, long? selfId, CancellationToken ct)
    {
        if (!await IsProgramCarvingAsync(parent, type, selfId, ct)) return null;
        if (parent.BudgetUsd is not { } budget) return null;

        var read = await AmbitionBudget.ReadAsync(db, parent, ct);
        if (!read.Spent) return null;

        return $"the budget of {parentKey} is spent - "
            + $"${read.SpentUsd.ToString("F2", CultureInfo.InvariantCulture)} of ${budget.ToString("F2", CultureInfo.InvariantCulture)}"
            + " - so no epic is filed under it until a person raises it";
    }

    // ---- The one narrowing ----

    /// <summary>
    /// A person, not a key. Overriding the WIP limit is the operator's call to
    /// make, the same way the limit itself is - see <see cref="WipController.NotAPerson"/>.
    /// Checked in the action rather than left to <c>RoleGate</c>, for
    /// <see cref="IssueClaimController.NotAPerson"/>'s reason: this route has to
    /// go on accepting a key, and <c>RoleGate</c> is dormant wherever the wall is
    /// off, where a keyless runner is a program too. Refuses whatever the load,
    /// and even where no limit is set, so an agent can never learn from the
    /// answer when the flag would have mattered.
    /// </summary>
    private async Task<ObjectResult?> OverrideRefusal(bool wipOverride, CancellationToken ct) =>
        wipOverride && await caller.IsProgramAsync(ct)
            ? new ObjectResult("overriding the WIP limit is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;

    /// <summary>
    /// A key, not a person, and only while the issue's live claim is under a
    /// check playbook - see <see cref="VerdictsController.PostVerdict"/> for
    /// the same <c>ClaimPlaybookId</c> read. A check session judges an issue;
    /// it does not move the ticket itself. Unconditional on
    /// <c>changedColumn</c>, unlike <see cref="ProtectedMoveRefusalAsync"/> -
    /// this is about what the claim is for, not where the move lands, so it
    /// refuses a same-column reorder too.
    /// </summary>
    private async Task<string?> CheckClaimMoveRefusalAsync(EfHatchIssue issue, string key, CancellationToken ct)
    {
        if (!await caller.IsProgramAsync(ct)) return null;
        if (issue.ClaimPlaybookId is not { } playbookId) return null;
        if (!claims.IsLive(ClaimSnapshot.Of(issue), time.GetUtcNow())) return null;

        var isCheck = await db.Playbooks.AsNoTracking()
            .Where(p => p.Id == playbookId).Select(p => p.IsCheck).FirstOrDefaultAsync(ct);
        return isCheck ? $"{key}'s live claim is a check's - a session judges here, it does not move the ticket" : null;
    }

    /// <summary>
    /// A person, not a key. Moving an issue to another project is the
    /// operator's call, the same way overriding the WIP limit is - see
    /// <see cref="OverrideRefusal"/>. Fires on the raw presence of
    /// <c>projectId</c>, before the target project is even looked up, the
    /// same way <see cref="OverrideRefusal"/> fires on the raw
    /// <c>wipOverride: true</c>.
    /// </summary>
    private async Task<ObjectResult?> ProjectMoveRefusal(int? projectId, CancellationToken ct) =>
        projectId is not null && await caller.IsProgramAsync(ct)
            ? new ObjectResult("moving an issue to another project is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;

    /// <summary>
    /// A person, not a key. Setting an issue's priority, pre-approval or human
    /// work is a person's call by the single routes, and a bulk edit is no way
    /// round them. Fires on the raw presence of any of the three, whatever the
    /// value, before any issue is looked up, so an agent learns nothing from the
    /// answer and nothing is written.
    /// </summary>
    private async Task<ObjectResult?> LevelFieldsRefusal(IssueBulkEditRequest request, CancellationToken ct) =>
        (request.Priority is not null || request.PreApproval is not null || request.HumanWork is not null) && await caller.IsProgramAsync(ct)
            ? new ObjectResult("setting an issue's priority, pre-approval or human work is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;

    /// <summary>
    /// A person, not a key. The description is the person's own words, so a
    /// key never changes it - a session writes the Specification instead. Fires
    /// only on a description that differs, character for character, from the
    /// one the issue holds (the comparison the edit itself makes), so a key
    /// that sends the held text back unchanged is not refused. The held
    /// description is never null: an issue with none holds <c>""</c>, so
    /// sending text to it differs and clearing one differs. Placed after the
    /// load, so a key that cannot see the issue still gets 404, and before
    /// anything is staged, so a refusal writes nothing.
    /// </summary>
    private async Task<ObjectResult?> DescriptionRefusal(string? description, EfHatchIssue issue, CancellationToken ct) =>
        description is not null && description != issue.Description && await caller.IsProgramAsync(ct)
            ? new ObjectResult("changing an issue's description is a person's call, not an agent's - a session writes \"specification\"")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;

    /// <summary>
    /// A person, not a key, when the issue's title is locked. A person who locks
    /// a title has made it theirs, so a key never retitles it - not even a
    /// stand-in (<see cref="EfHatchIssue.TitleStandIn"/>). Only at
    /// <see cref="TitleLevels.Locked"/>: at rewrite and tidy the session is
    /// trusted with the title, and a person is never refused, whatever the level.
    /// Fires only on a title the edit would actually change, compared the way
    /// <see cref="StageEditAsync"/> compares it - trimmed, a blank one ignored -
    /// so a key that sends the held title back, padded or not, is not refused.
    /// Placed after the load, so a key that cannot see the issue still gets 404,
    /// and before anything is staged, so a refusal writes nothing.
    /// </summary>
    private async Task<ObjectResult?> TitleRefusal(string? title, EfHatchIssue issue, CancellationToken ct) =>
        issue.TitleLevel == TitleLevels.Locked
        && title?.Trim() is { Length: > 0 } sent && sent != issue.Title
        && await caller.IsProgramAsync(ct)
            ? new ObjectResult("this issue's title is locked - changing it is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;

    /// <summary>
    /// A person, not a key. Choosing the level an issue is born at is the
    /// operator's call, the same way setting it later is - see
    /// <see cref="OverrideRefusal"/>. Fires on the raw presence of
    /// <c>priority</c>, <c>preApproval</c>, <c>localModel</c>, <c>titleLevel</c> or <c>design</c>,
    /// even as <c>normal</c>, <c>none</c>, <c>tidy</c> or <c>false</c>, and on <c>humanWork</c>
    /// unless it is exactly <c>human</c> or <c>local</c>: a key may narrow what the loop picks up
    /// and never widen it, so it may mark a story it files as a person's, or as local.
    /// Fires before anything is parsed or the project is looked up, so an
    /// agent learns nothing from the answer (an unknown name or a different
    /// case is a 403, never a 400). When <c>humanWork</c> is the only one
    /// refused, the body is the human-work route's own sentence; with any other
    /// level named, the combined one.
    /// </summary>
    private async Task<ObjectResult?> CreateLevelRefusal(IssueCreateRequest request, CancellationToken ct)
    {
        var otherLevel = request.Priority is not null || request.PreApproval is not null || request.LocalModel is not null || request.TitleLevel is not null || request.Design is not null;
        var humanWorkRefused = request.HumanWork is not null && request.HumanWork != HumanWorkValues.Human && request.HumanWork != HumanWorkValues.Local;
        if (!otherLevel && !humanWorkRefused) return null;
        if (!await caller.IsProgramAsync(ct)) return null;

        return new ObjectResult(otherLevel
            ? "choosing an issue's priority, pre-approval, local-model, title level or design mark is a person's call, not an agent's"
            : IssueHumanWorkController.NotAPersonSentence)
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };
    }

    /// <summary>
    /// A live owner or approver of the project, never a program (docs/hatch.md,
    /// "Non-goals"). Null when <paramref name="target"/> is not protected, so
    /// an ordinary move skips both checks.
    /// </summary>
    private async Task<string?> ProtectedMoveRefusalAsync(EfHatchProject project, EfHatchStatus target, CancellationToken ct)
    {
        if (!target.IsProtected) return null;

        if (await caller.IsProgramAsync(ct))
            return "moving work into a protected column is an owner's or approver's call, not an agent's";

        if (await access.CanMoveIntoAsync(project.Id, target, ct)) return null;

        return $"only an owner or approver of {project.Key} may move work into \"{target.Name}\"";
    }

    /// <summary>400 for a move into a column that merges the pull request, when the issue carries none.</summary>
    private static string? MergeColumnRefusal(EfHatchIssue issue, EfHatchStatus target) =>
        target.MergesPullRequest && string.IsNullOrWhiteSpace(issue.PullRequestUrl)
            ? $"\"{target.Name}\" merges the pull request, and this issue has none recorded"
            : null;

    // ---- Mapping ----

    /// <summary>
    /// "an epic", "a story". These sentences are read on screen by the person
    /// who just tried the thing, and "a epic" reads as a bug in everything
    /// around it.
    /// </summary>
    private static string Article(string noun) =>
        noun.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(noun[0])) ? "an" : "a";

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };

    /// <summary>
    /// One <c>wip_overridden</c> event's payload for one limit stepped over -
    /// <c>epic</c> present only when <paramref name="over"/> names one, so the
    /// section's own event never carries a null <c>epic</c> where it could
    /// simply carry none. A project's decisions limit writes <c>owed</c> and
    /// <c>project</c> in place of <c>load</c> and <c>epic</c>.
    /// </summary>
    private static object WipOverriddenPayload(WipOverride over, string to) =>
        over.Project is { } project
            ? new { limit = over.Limit, owed = over.Load, to, project }
            : over.Epic is { } epic
                ? new { limit = over.Limit, load = over.Load, to, epic }
                : new { limit = over.Limit, load = over.Load, to };

    private async Task<string> KeyOfAsync(EfHatchIssue issue, CancellationToken ct) =>
        IssueKey.Format(
            issue.Project?.Key ?? await db.Projects.Where(p => p.Id == issue.ProjectId).Select(p => p.Key).SingleAsync(ct),
            issue.Number);

    private Task<string?> KeyOfAsync(long issueId, CancellationToken ct) =>
        IssueProjection.KeyOfAsync(db, issueId, ct);

    private Task<IssueDto> ToDtoAsync(EfHatchIssue issue, CancellationToken ct) =>
        IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);

    /// <summary>
    /// A patch with its dates already read, and with the difference between
    /// "no opinion" and "clear this" made into a flag rather than left as a
    /// null that means two things.
    /// </summary>
    /// <param name="SetReady">Whether the body mentioned <c>readyAt</c> at all. False leaves the date alone; true with a null <paramref name="ReadyAt"/> clears it.</param>
    /// <param name="SetPullRequest">The same flag for <c>pullRequestUrl</c>, read the same way.</param>
    /// <param name="SetAskedBy">The same flag for <c>askedBy</c>: true with a null <paramref name="AskedBy"/> clears it.</param>
    /// <param name="SetSource">The same flag for <c>source</c>.</param>
    /// <param name="SetNeedsTicket">The same flag for <c>needsTicket</c>, which has no clear: a boolean is set to true or to false.</param>
    /// <param name="SetLeftOutOfReport">The same flag for <c>leftOutOfReport</c>, which has no clear either.</param>
    private sealed record IssueEdit(
        string? Title,
        string? Description,
        string? Type,
        int? StatusId,
        string? ParentKey,
        bool SetReady,
        IssueMoment? ReadyAt,
        bool SetDue,
        IssueMoment? DueAt,
        bool SetPullRequest,
        string? PullRequestUrl,
        int? ProjectId,
        bool? MoveDescendants,
        string? FiledFromKey,
        string? Specification = null,
        bool? OpenedWaitingPullRequest = null,
        bool SetAskedBy = false,
        AskedByDto? AskedBy = null,
        bool SetSource = false,
        SourceDto? Source = null,
        bool SetNeedsTicket = false,
        bool NeedsTicket = false,
        bool SetLeftOutOfReport = false,
        bool LeftOutOfReport = false,
        bool SetPriority = false,
        int? Priority = null,
        bool SetPreApproval = false,
        int? PreApproval = null,
        bool SetHumanWork = false,
        bool? HumanWork = null,
        bool HumanWorkLocal = false)
    {
        /// <summary>Whether this edit names nothing at all - the request a bulk edit refuses rather than reports as a hundred no-ops.</summary>
        public bool IsEmpty =>
            Title is null && Description is null && Type is null && StatusId is null
            && ParentKey is null && FiledFromKey is null && Specification is null && !SetReady && !SetDue && !SetPullRequest && ProjectId is null
            && !SetAskedBy && !SetSource && !SetNeedsTicket && !SetLeftOutOfReport
            && !SetPriority && !SetPreApproval && !SetHumanWork;
    }

    /// <summary>
    /// Turns a patch body into an <see cref="IssueEdit"/>, or says what is
    /// wrong with it. Both edit paths go through here, so a date that is not a
    /// date is refused in the same words whether one issue or fifty were named.
    /// </summary>
    private static bool ReadEdit(IssuePatchRequest request, out IssueEdit edit, out string? error)
    {
        edit = null!;

        if (!ReadMoment(request.ReadyAt, "readyAt", out var readyAt, out error)) return false;
        if (!ReadMoment(request.DueAt, "dueAt", out var dueAt, out error)) return false;
        if (!ReadPullRequestUrl(request.PullRequestUrl, out var pullRequestUrl, out error)) return false;

        edit = new IssueEdit(
            request.Title?.Trim(),
            request.Description,
            request.Type,
            request.StatusId,
            request.ParentKey,
            request.ReadyAt is not null,
            readyAt,
            request.DueAt is not null,
            dueAt,
            request.PullRequestUrl is not null,
            pullRequestUrl,
            request.ProjectId,
            request.MoveDescendants,
            request.FiledFromKey,
            request.Specification?.Trim(),
            request.OpenedWaitingPullRequest);

        return true;
    }

    /// <summary>
    /// Reads the pull request URL off a request body. Absent and empty both
    /// arrive here as "no URL", which the patch path - having already checked
    /// the field was present - reads as the clear.
    ///
    /// Absolute <c>http</c> or <c>https</c> is the whole rule, and it is a rule
    /// about the link opening rather than about whose forge it points at. A
    /// relative path and a bare <c>github.com/o/r/pull/1</c> are both refused,
    /// because a field whose only job is to be clicked should not hold
    /// something that does not go anywhere; a self-hosted forge on a private
    /// address is accepted, because Hatch has no opinion about where an
    /// operator reviews code (docs/ethos.md).
    /// </summary>
    /// <summary>What a refused pull request URL is told to be instead, in the words the refusal uses.</summary>
    private const string ExpectedPullRequestUrl =
        "an absolute http or https address, like https://example.com/owner/repo/pull/12";

    internal static bool ReadPullRequestUrl(string? text, out string? url, out string? error)
    {
        url = null;
        error = null;

        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return true;

        if (trimmed.Length > EfHatchIssue.MaxPullRequestUrlLength)
        {
            error = $"a pull request url is at most {EfHatchIssue.MaxPullRequestUrlLength} characters";
            return false;
        }

        if (!IsWebAddress(trimmed))
        {
            error = $"\"{trimmed}\" is not a pull request url - give {ExpectedPullRequestUrl}";
            return false;
        }

        url = trimmed;
        return true;
    }

    /// <summary>Whether this is an absolute <c>http</c> or <c>https</c> address, which is what a link that is only there to be opened has to be.</summary>
    internal static bool IsWebAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// Reads one of the two dates off a request body. Absent and empty both
    /// arrive here as "no moment" - which the create path reads as "never had
    /// one" and the patch path, having already checked the field was present,
    /// reads as the clear.
    ///
    /// Formal validity is the only thing checked. A date in the past is a
    /// fact, not a mistake, and a ready date after a due date is a mix-up worth
    /// seeing on the card rather than one worth refusing the whole edit for.
    /// </summary>
    internal static bool ReadMoment(string? text, string field, out IssueMoment? moment, out string? error)
    {
        moment = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text)) return true;

        if (!IssueMoment.TryParse(text, out var parsed))
        {
            error = $"\"{text}\" is not {field} - give {IssueMoment.Expected}";
            return false;
        }

        moment = parsed;
        return true;
    }

    /// <summary>
    /// Why a patch cannot be applied to a todo, or null when it names only what
    /// a todo has: <c>title</c>, <c>description</c>, <c>specification</c>,
    /// <c>dueAt</c>, <c>askedBy</c> and <c>source</c>. The first field it names
    /// that a todo has not got is the one told.
    /// </summary>
    private static string? TodoPatchRefusal(IssuePatchRequest request)
    {
        if (request.Type is not null) return "a todo stays a todo - its type is not changed";
        if (request.ParentKey is not null) return "a todo takes no parent - it is one item on its list";
        if (request.ProjectId is not null) return "a todo stays on its list - it is not moved to another project";
        if (request.StatusId is not null) return "a todo has no column - it is open until it is done";
        if (request.ReadyAt is not null) return "a todo is never held back - it has no ready date";
        if (request.PullRequestUrl is not null) return "a todo has no pull request";
        if (request.FiledFromKey is not null) return "a todo is not filed from another issue";
        if (request.MoveDescendants is not null) return "a todo has no descendants to move";
        if (request.WipOverride) return "a todo is not held to a work-in-progress limit, so there is nothing to override";
        if (request.OpenedWaitingPullRequest is not null) return "a todo has no pull request to wait on";
        return null;
    }

    /// <summary>What a request that files or retypes an issue as a todo is told: a todo is made one way.</summary>
    internal const string TodoIsAddedToAList = "a todo is added to a list, with POST /api/lists/{key}/todos - it is not filed or retyped as an issue";

    /// <summary>
    /// The field rules, shared by create and patch. <paramref name="required"/>
    /// is what separates them: a create needs a title and a type, a patch may
    /// mention neither.
    /// </summary>
    private static string? Invalid(string? title, string? description, string? type, bool required = true, string? specification = null)
    {
        if (required && string.IsNullOrEmpty(title)) return "an issue needs a title";
        if (title is { Length: > EfHatchIssue.MaxTitleLength })
            return $"a title is at most {EfHatchIssue.MaxTitleLength} characters";
        if (description is { Length: > EfHatchIssue.MaxDescriptionLength })
            return $"a description is at most {EfHatchIssue.MaxDescriptionLength} characters";
        if (specification is { Length: > EfHatchIssue.MaxSpecificationLength })
            return $"a specification is at most {EfHatchIssue.MaxSpecificationLength} characters";
        if (type == EfHatchIssue.Todo) return TodoIsAddedToAList;
        if (required || type is not null)
            if (!EfHatchIssue.IsBoardType(type))
                return $"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"";
        return null;
    }
}
