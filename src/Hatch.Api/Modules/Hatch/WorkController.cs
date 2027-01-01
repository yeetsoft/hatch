using System.Globalization;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// "What should an agent do next, and how?" - answered in one request, and
/// "what would a whole pass do, and what would it skip?" in another.
///
/// Every part of that answer is decided on the server rather than in the
/// shell, for the reason the rank is decided on the server (docs/hatch.md,
/// "Rank computation"): it keeps every client dumb. Which issue is next,
/// which column it is headed for, whether it may go there at all, and which
/// playbook speaks for the move are all questions about rows this process
/// owns, and a script that re-derived them would drift the first time a
/// column was renamed. The walk itself is <see cref="Dispatch"/>; these
/// routes call it and shape what it decides into a response.
/// </summary>
[ApiController]
[Route("api/work")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class WorkController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time,
    IOptions<HatchOptions> hatchOptions, RankService ranks, ICallerIdentity caller, Runners runners,
    IAuthService? keys = null, RunnerSessions? sessions = null, ChangelogMessages? chat = null,
    ChatOutbox? chatOutbox = null, ChatLinks? links = null, ReviewShare? reviewShare = null,
    ISiteSettingsService? siteSettings = null, TreeShare? treeShare = null, LoadShare? loadShare = null) : ControllerBase
{
    private readonly Dispatch _dispatch = new(db, actors, claims, time, keys, sessions, runners, siteSettings, treeShare, loadShare);

    /// <summary>
    /// Null with no key service to elect against - the same guard
    /// <see cref="TrainNotesAsync"/> reads before <see cref="Runners.DrivenByAsync"/>.
    /// </summary>
    private readonly TrainActs? _trainActs = keys is null ? null : new TrainActs(db, runners, keys);

    /// <summary>
    /// The issue an unattended run should pick up: the top of the rightmost
    /// column that still has work an agent may do.
    ///
    /// Rightmost first, and that is a scheduling policy worth saying out loud.
    /// A board worked left to right starts everything and finishes nothing; one
    /// worked right to left pushes whatever is furthest along over the line
    /// before it opens anything new. The second is what a person does when they
    /// mean to ship.
    /// </summary>
    /// <param name="offsetMinutes">
    /// The caller's offset from UTC, so a ready date is read against the
    /// caller's calendar day and not the server's - the same rule the board
    /// follows (schedule.ts). Absent is UTC, which is right for a machine and
    /// close enough for anybody who does not say.
    /// </param>
    /// <param name="ancestorKey">
    /// One corner of the board instead of all of it: the same question asked
    /// only of the issues below this key, at any depth, so an evening can be
    /// pointed at one epic. Absent is the whole board, which is what every
    /// caller before this asked for.
    ///
    /// <para>Nothing else changes - still right to left, still top of the
    /// column down, still folding past a ready date, an open question, a
    /// terminal column, a missing playbook, an unfinished dependency, a full
    /// WIP section, an epic at its own limit, or a branch that
    /// merges cleanly. The load a full section or a full epic is judged
    /// against is always the board's own, never the scope's - see
    /// <see cref="Wip.LoadAsync"/> and <see cref="Wip.EpicsAsync"/>. The
    /// scope narrows the candidates and decides nothing about them.</para>
    ///
    /// <para>The issue itself is not a candidate. "Under AER-1" is a question
    /// about what hangs beneath it, which is how <c>ancestorKey</c> already
    /// reads on the search endpoint.</para>
    /// </param>
    /// <param name="heldToken">
    /// A claim token the caller already holds, so an issue it is itself working
    /// is not folded past on that account. Re-reading the dispatch for a ticket
    /// one already holds is not a conflict. Absent is a caller holding nothing,
    /// which is every caller before the claim existed.
    /// </param>
    /// <param name="remote">
    /// One of the runner's own checkouts, spelled exactly as it has it - raw,
    /// never canonicalised by the caller. Repeatable: a runner may hold more
    /// than one remote. Declaring at least one of <paramref name="remote"/>,
    /// <paramref name="standing"/> or <paramref name="clones"/> opts a caller
    /// into the repository fold; a caller that declares none of the three is
    /// undeclared, and nothing is folded on that account - see
    /// <see cref="RepositoryDeclaration"/>.
    /// </param>
    /// <param name="standing">
    /// The runner has a checkout it was started in, independent of anything
    /// named in <paramref name="remote"/> - what an unbound project is worked
    /// from.
    /// </param>
    /// <param name="clones">
    /// The runner will clone whatever it lacks, so a project bound to
    /// repositories none of which match <paramref name="remote"/> is not
    /// folded on that account either.
    /// </param>
    /// <param name="mine">
    /// Narrows the pass to the caller's own tickets - assigned to the person it
    /// works for, or to its own key - and folds every other one with a sentence
    /// naming whose it is. "Its own" is read off the calling key's owner, never
    /// off anything the caller says about itself (docs/hatch.md, "the one edge
    /// that is deliberately cut"). A caller whose key belongs to nobody is
    /// refused before anything is scanned. It narrows the candidates and
    /// decides nothing else about them - the same contract <paramref
    /// name="ancestorKey"/> carries.
    /// </param>
    /// <param name="tag">
    /// What the caller's runner advertises, repeatable - see
    /// <see cref="TagDeclaration"/>. Absent on a call made with an API key is
    /// that key's own runner config tags (what the session heartbeat answers
    /// with); sent, it replaces them and never joins them. Absent with no key,
    /// or on a key with no config tags, is a caller that declared none, which
    /// still folds a project that requires some; a scan asking
    /// for no runner in particular is <see cref="TagDeclaration.Unjudged"/>
    /// and never reaches this route.
    /// </param>
    /// <param name="project">
    /// The project keys this runner is bound to, repeatable. Absent or empty
    /// folds nothing, which is every caller before this one; a key no
    /// project has is refused with a 400 naming it.
    /// </param>
    /// <param name="dangerous">
    /// False is a runner that refuses dangerous work: an issue flagged
    /// dangerous, or under a flagged ancestor, is folded on every move a
    /// session that runs its code is spawned for. Absent or true folds
    /// nothing, which is every caller before this one. A hop and the move into
    /// implementation are never folded.
    /// </param>
    /// <param name="runner">
    /// The caller's own runner name, when it wants a ticket it let go of
    /// last left to a different live runner: while its own newest release of
    /// an issue was <c>dropped</c> and another live runner could take the
    /// issue, the issue is folded for this caller and no one else. A key's
    /// name is the runner; the query parameter names it for the fold. A name
    /// matching no row is fine - it only means no peer was told apart from
    /// it. Absent folds nothing.
    /// </param>
    /// <param name="model">
    /// The models the caller's runner offers, repeatable - aliases or pinned
    /// ids, see <see cref="RunnerModels.Normalise"/>. A move whose model (the
    /// issue's override, else the matched playbook's) is an alias not listed
    /// is folded with <see cref="ModelFamilies.NotOffered"/>. Absent, with no
    /// <paramref name="agent"/> either, folds nothing; a hop is never folded.
    /// A bad entry is refused with a 400 carrying the same sentence.
    /// </param>
    /// <param name="agent">
    /// The agent the caller's runner drives. A move pinned to another agent's
    /// model id is folded with <see cref="ModelFamilies.WrongAgent"/>. Blank
    /// is absent.
    /// </param>
    /// <param name="has">
    /// The development dependencies the caller's runner has, repeatable - an
    /// <c>id</c> or <c>id@version</c>, see <see cref="DependencySet.Normalise"/>.
    /// A move that runs the issue's code, whose project's bound repositories
    /// declare a dependency none of these satisfies - or whose
    /// <c>.hatch/dependencies.json</c> is invalid - is folded. Absent folds
    /// nothing; a hop is never folded. A bad entry is refused with a 400
    /// carrying the same sentence.
    /// </param>
    /// <param name="specification">
    /// <c>true</c> declares that the caller reads the issue's Specification
    /// beside its description, and is handed both texts as they are. Absent
    /// (or <c>false</c>) is an older runner that reads <c>description</c> alone:
    /// where the issue has a Specification, its text comes under
    /// <c>description</c>, with its writer, and <c>specification</c> is left as
    /// it is.
    /// </param>
    /// <param name="splits">
    /// <c>true</c> declares that the caller's <c>hatch</c> can split a ticket a person marked to be split. Anything
    /// else holds such a ticket.
    /// </param>
    [HttpGet("next")]
    public async Task<ActionResult<WorkDto>> GetNextWork(
        [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? ancestorKey = null,
        [FromQuery] Guid? heldToken = null,
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        [FromQuery] bool? clones = null,
        [FromQuery] bool mine = false,
        CancellationToken ct = default,
        [FromQuery] List<string>? tag = null,
        [FromQuery] List<string>? project = null,
        [FromQuery] bool? dangerous = null,
        [FromQuery] string? runner = null,
        [FromQuery] List<string>? model = null,
        [FromQuery] string? agent = null,
        [FromQuery] List<string>? has = null,
        [FromQuery] string? signing = null,
        [FromQuery] string? signingWhy = null,
        [FromQuery] string? forge = null,
        [FromQuery] string? forgeWhy = null,
        [FromQuery] bool? specification = null,
        [FromQuery] bool? splits = null)
    {
        if (HasDeclaration.From(has, out var hasDeclared) is { } hasRefusal) return BadRequest(hasRefusal);

        if (ModelDeclaration.From(model, agent, out var models) is { } modelRefusal) return BadRequest(modelRefusal);

        var (refusal, tags) = await CallerTagsAsync(tag, dangerous, ct);
        if (refusal is not null) return BadRequest(refusal);

        var repos = RepositoryDeclaration.From(remote, standing, clones);
        var (signs, forges) = await CallerAnswersAsync(signing, signingWhy, forge, forgeWhy, runner, ct);
        var scan = await _dispatch.ScanAsync(
            ScanCaller.Next, offsetMinutes, ancestorKey, heldToken, repos, mine, ct, tags: tags, projects: ProjectKeys(project),
            asking: Asking(runner), models: models, has: hasDeclared, signing: signs, forge: forges, cannotSplit: splits != true);
        if (scan.Failure is not null) return BadRequest(scan.Failure);

        // The first clear row of the queue, and nothing else. Not a second
        // walk that happens to agree with the scan's - the whole point of
        // publishing the scan is that it explains what this line picked, and
        // two loops that could disagree about the order of the board is
        // precisely the bug it exists to expose.
        var clear = scan.Rows.FirstOrDefault(r => r.Blocked is null);
        if (clear is null)
        {
            await KeepIdleReasonAsync(scan.Rows, ancestorKey, ct);
            return NoContent();
        }

        // The scan's rows carry no description. The one issue this answers with
        // gets its own, in one statement.
        await ScanCandidates.LoadDescriptionAsync(db, clear.Issue, ct);

        return await ResolveAsync(clear.Issue, scan.Statuses, scan.Loop, scan.Pace, scan.Gate, scan.Family, scan.Claims, scan.Repos, scan.Wip, scan.Epics, scan.Tags ?? TagDeclaration.Unjudged, scan.Models ?? ModelDeclaration.Unjudged, hasDeclared, Asking(runner), scan.Refusal, scan.Signing ?? signs, scan.Forge ?? forges, ct, readsSpecification: specification == true, cannotSplit: splits != true);
    }

    /// <summary>
    /// Keeps why this runner was handed nothing, for the lane's idle cell: <c>wip</c>
    /// when a row the runner could have taken was held by a WIP limit, else
    /// <c>nothing-clear</c>. Only for a keyed caller, and never for a subtree
    /// answer, which says nothing of the board as a whole.
    /// </summary>
    private async Task KeepIdleReasonAsync(List<ScanRow> rows, string? ancestorKey, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(ancestorKey)) return;
        if (await caller.ApiKeyAsync(ct) is not { } key) return;

        var why = rows.Any(r => r.BlockedKind == BlockedKinds.Wip) ? RunnerLanes.IdleWip : RunnerLanes.IdleNothingClear;
        await RunnerIdleLog.RecordAsync(db, key.Name, why, time.GetUtcNow(), ct);
    }

    /// <summary>
    /// What a whole pass would do, rather than what its first step is: every
    /// issue the dispatcher considers, in the order it considers them, each
    /// carrying the sentence saying why it cannot be advanced - or nothing,
    /// where it can.
    ///
    /// <para><c>next</c> folds past everything blocked in silence, and for one
    /// increment that is right: "nothing to do" is the useful answer and a list
    /// of reasons is noise. For an unattended loop it is backwards. Nobody is
    /// watching, and the one thing worth having afterwards is what the pass
    /// skipped and why - above all a column and type nobody has written a
    /// playbook for, which reads as a finished board and is not one.</para>
    ///
    /// <para>The first entry with no reason is what <see cref="GetNextWork"/>
    /// returns for the same arguments, because it is the same walk. The
    /// arguments mean exactly what they mean there.</para>
    ///
    /// <para>The rows arrive in the dispatcher's order: every emergency
    /// candidate in an unpaused project first, whatever column each sits in;
    /// then an expedited project's candidates, and then every other unpaused
    /// project's, each by issue level from expedited down to economy; and last
    /// whatever is paused itself or sits in a paused project. Inside each tier
    /// it is the rightmost column first and the board's own
    /// <c>(Rank, Id)</c> within a column - the same tuple
    /// <see cref="BoardController"/> serves. So a card's position in the queue
    /// is its position in its column on the board, and nothing between the two
    /// re-sorts.</para>
    /// </summary>
    /// <remarks>
    /// The columns with nowhere to go - a terminal one, and a rightmost one
    /// that is not terminal - are absent rather than listed as blocked. An
    /// issue the dispatcher never reaches is not something the pass skipped,
    /// and shipped work is not a backlog. The review column is listed, because
    /// it has somewhere to go - itself - and every issue in it is either a
    /// conflict to resolve, a failing build to fix, or a row saying why it is
    /// neither.
    /// </remarks>
    /// <param name="asRunner">
    /// Answers off that runner's own row instead of the query string: its
    /// repositories, clone allowance, <paramref name="mine"/> and <paramref
    /// name="ancestorKey"/> come from the row named <see
    /// cref="EfHatchRunner.Name"/>, not from the caller. A browser operator
    /// holds no checkout and must not claim one by hand - this is how a page
    /// asks "what would that runner do" without pretending to be it. May not
    /// be given alongside <paramref name="remote"/>, <paramref
    /// name="standing"/>, <paramref name="clones"/>, <paramref name="mine"/>
    /// or <paramref name="ancestorKey"/>: one caller, one declaration. A name
    /// matching no row inside <see cref="Runners.DropBefore"/> is refused by
    /// name rather than answered as an undeclared caller.
    /// </param>
    /// <param name="tag">
    /// What the caller's runner advertises, repeatable - see
    /// <see cref="TagDeclaration"/>. Ignored, not refused and not validated,
    /// beside <paramref name="asRunner"/>: that row's own
    /// <see cref="EfHatchRunner.Tags"/> is what is read instead, the same way
    /// its repositories, clone allowance, <paramref name="mine"/> and
    /// <paramref name="ancestorKey"/> come off the row and not the query
    /// string.
    /// </param>
    /// <param name="project">
    /// The project keys this runner is bound to, repeatable. Ignored, not
    /// refused and not validated, beside <paramref name="asRunner"/>: that
    /// row's own <see cref="EfHatchRunner.Projects"/> is what is read
    /// instead, the same way <paramref name="tag"/> is.
    /// </param>
    /// <param name="dangerous">
    /// False is a runner that refuses dangerous work - see
    /// <see cref="GetNextWork"/>. Ignored beside <paramref name="asRunner"/>,
    /// exactly as <paramref name="tag"/> is, since the row replaces the whole
    /// declaration: the row's own <see cref="EfHatchRunner.RefusesDangerous"/>
    /// is read instead, where true refuses and null reads as false.
    /// </param>
    /// <param name="runner">
    /// As on <see cref="GetNextWork"/>. Beside <paramref name="asRunner"/>,
    /// which already names the runner, <paramref name="asRunner"/> wins.
    /// </param>
    /// <param name="model">
    /// The models the caller's runner offers, repeatable - see
    /// <see cref="GetNextWork"/>. Ignored, though still validated, beside
    /// <paramref name="asRunner"/>: that row's own <see cref="EfHatchRunner.Models"/>
    /// is read instead, and a row that never reported any folds nothing.
    /// </param>
    /// <param name="agent">
    /// The agent the caller's runner drives - see <see cref="GetNextWork"/>.
    /// Ignored beside <paramref name="asRunner"/>, which reads
    /// <see cref="EfHatchRunner.Agent"/>, exactly as <paramref name="model"/> is.
    /// </param>
    /// <param name="has">
    /// The development dependencies the caller's runner has, repeatable - an
    /// <c>id</c> or <c>id@version</c>, see <see cref="DependencySet.Normalise"/>.
    /// A move that runs the issue's code, whose project's bound repositories
    /// declare a dependency none of these satisfies - or whose
    /// <c>.hatch/dependencies.json</c> is invalid - is folded. Absent folds
    /// nothing; a hop is never folded. A bad entry is refused with a 400
    /// carrying the same sentence. Ignored, though still validated, beside
    /// <paramref name="asRunner"/>: that row's own <see cref="EfHatchRunner.Has"/> is read instead.
    /// </param>
    /// <param name="takers">
    /// Fill each row's <see cref="QueueEntryDto.Takers"/> and
    /// <see cref="QueueEntryDto.Untaken"/> with which live runners could take
    /// it - see <see cref="Dispatch.TakersAsync"/>. False leaves both null,
    /// the one scan a bare read never pays for.
    /// </param>
    /// <param name="descriptions">
    /// Whether each entry's <c>issue.description</c> is filled. True, the default
    /// and what the route always answered, reads every description in one statement
    /// made for this route alone; the scan itself reads none. False leaves the
    /// field empty and makes no such read - for a caller that never shows it.
    /// </param>
    /// <param name="idle">
    /// Answer a list of <see cref="IdleQueueRowDto"/> instead: the whole entry for
    /// a row nothing folded, and for a folded one its key, title, priorities and
    /// sentence alone, with no issue projection. For the runner loop's own poll,
    /// which counts folded rows and never reads one whole. The order and every
    /// other parameter are as for a bare read.
    /// </param>
    /// <param name="splits">
    /// As on <see cref="GetNextWork"/>, and judged only where <paramref name="runner"/> is named: a read that names
    /// no runner, or answers as another's row, says what a pass would do without asking who can split.
    /// </param>
    [HttpGet("queue")]
    public async Task<ActionResult<IReadOnlyList<QueueEntryDto>>> GetQueue(
        [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? ancestorKey = null,
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        [FromQuery] bool? clones = null,
        [FromQuery] bool mine = false,
        // Deliberately last and out of position with mine/ancestorKey: ~185
        // positional calls in WorkControllerTests.cs all end at ct, and a
        // trailing optional parameter leaves every one of them compiling
        // unchanged. Do not move this back beside mine - that reopens the churn.
        CancellationToken ct = default,
        [FromQuery] string? asRunner = null,
        [FromQuery] List<string>? tag = null,
        [FromQuery] List<string>? project = null,
        [FromQuery] bool? dangerous = null,
        [FromQuery] string? runner = null,
        [FromQuery] List<string>? model = null,
        [FromQuery] string? agent = null,
        [FromQuery] List<string>? has = null,
        [FromQuery] bool takers = false,
        [FromQuery] string? signing = null,
        [FromQuery] string? signingWhy = null,
        [FromQuery] string? forge = null,
        [FromQuery] string? forgeWhy = null,
        [FromQuery] bool descriptions = true,
        [FromQuery] bool idle = false,
        [FromQuery] bool? splits = null)
    {
        if (HasDeclaration.From(has, out var hasDeclared) is { } hasRefusal) return BadRequest(hasRefusal);

        if (ModelDeclaration.From(model, agent, out var models) is { } modelRefusal) return BadRequest(modelRefusal);

        var (refusal, tags) = await CallerTagsAsync(tag, dangerous, ct);
        if (refusal is not null) return BadRequest(refusal);

        var projects = ProjectKeys(project);

        // No heldToken here, and deliberately: the queue is a report on what a
        // pass would do, not a pass, and a caller reading it holds nothing.
        RepositoryDeclaration repos;
        RunnerRefusal? asRefusal = null;
        Actor? principal = null;
        var signs = SigningDeclaration.Unjudged;
        var forges = ForgeDeclaration.Unjudged;

        if (!string.IsNullOrWhiteSpace(asRunner))
        {
            if (remote is { Count: > 0 } || standing is not null || clones is not null || mine ||
                !string.IsNullOrWhiteSpace(ancestorKey))
            {
                return BadRequest(
                    "asRunner answers off that runner's own row - remote, standing, clones, mine and " +
                    "ancestorKey may not be given alongside it");
            }

            var now = time.GetUtcNow();
            var joined = keys is not null
                ? await Runner.JoinAsync(db, keys, ct)
                : await db.LegacyRunners.AsNoTracking().Select(r => new Runner(null, null, r)).ToListAsync(ct);
            var found = joined.FirstOrDefault(r => string.Equals(r.Name, asRunner, StringComparison.Ordinal));
            if (found is null || sessions is null || !found.IsLive(runners, sessions, now))
                return BadRequest($"there is no runner named {asRunner}");

            var live = found.Sessions?.Where(s => sessions.IsLive(s, now) && s.Kind == EfHatchRunner.LoopKind).ToList()
                ?? [];
            var declared = await RunnerDeclaration.OfAsync(found, live, actors, ct);
            if (declared.Refusal is { } unowned) return BadRequest(unowned);

            repos = declared.Repos;
            ancestorKey = declared.Under;
            mine = declared.Mine;
            tags = declared.Tags;
            models = declared.Models;
            asRefusal = declared.ToRefusal();
            signs = declared.Signing;
            forges = declared.Forge;
            hasDeclared = declared.Has;
            projects = declared.Projects.ToList();
            principal = declared.Principal;
        }
        else
        {
            repos = RepositoryDeclaration.From(remote, standing, clones);
            (signs, forges) = await CallerAnswersAsync(signing, signingWhy, forge, forgeWhy, runner, ct);
        }

        var load = await _dispatch.SharedLoadAsync(ScanCaller.Queue, ct);

        var scan = await _dispatch.ScanAsync(ScanCaller.Queue, offsetMinutes, ancestorKey, null, repos, mine, ct, principal, markDeadlocks: true, tags: tags, projects: projects,
            asking: Asking(string.IsNullOrWhiteSpace(asRunner) ? runner : asRunner), models: models, has: hasDeclared,
            refusal: asRefusal, signing: signs, forge: forges, load: load,
            cannotSplit: string.IsNullOrWhiteSpace(asRunner) && !string.IsNullOrWhiteSpace(runner) && splits != true);
        if (scan.Failure is not null) return BadRequest(scan.Failure);

        // The load's tree, with this caller's own scope laid over it: the one tree the whole request reads, for the
        // rows' projection and for the idle sentences, rather than one built for each.
        var reader = load.Tree.WithVisible(await PriorityTree.VisibleIdsAsync(db, ct));

        var taken = takers
            ? await _dispatch.TakersAsync(ScanCaller.Queue, offsetMinutes, runners.Cutoff(time.GetUtcNow()), ct, load)
            : null;

        // The rows the answer carries whole. An idle read folds the rest to a stub
        // that names no text, so only these are read for text and projected; any
        // other read carries every row.
        var projected = idle ? scan.Rows.Where(r => r.Blocked is null).ToList() : scan.Rows;

        // The scan's rows carry no description, or only the ones a brief limit
        // asked for. The default answer carries every one, read once here, and an
        // idle read loads text for the whole rows only.
        // Without them, a row whose text the scan did read for its brief limit is
        // emptied too, so the field means one thing whichever rows were read.
        if (descriptions)
            await ScanCandidates.LoadDescriptionsAsync(db, projected.Select(r => r.Issue).ToList(), ct);
        else
            foreach (var row in scan.Rows)
            {
                row.Issue.Description = "";
                row.Issue.Specification = "";
            }

        // One projection for the whole list. The per-issue one would be three
        // queries a row, which is what makes a scan of a board a thing nobody
        // runs twice. An idle read projects only the rows nothing folded.
        var issues = await IssueProjection.ToDtosAsync(
            db, actors, projected.Select(r => r.Issue).ToList(), claims, scan.Claims.Now, ct, tree: reader);

        var notes = await TrainNotesAsync(scan, string.IsNullOrWhiteSpace(asRunner) ? runner : asRunner, ct);

        QueueEntryDto Entry(ScanRow r) => new QueueEntryDto(
            issues[r.Issue.Id],
            StatusesController.ToDto(r.From),
            r.To is null ? null : StatusesController.ToDto(r.To),
            r.Blocked,
            r.Kind,
            r.Hop,
            r.HopKind,
            r.HopUnder,
            r.ClearNote,
            r.Model,
            r.DeniedTools,
            r.BlockedKind,
            r.Deadlocked,
            taken?.GetValueOrDefault(r.Issue.Id)?.Takers,
            taken?.GetValueOrDefault(r.Issue.Id)?.Untaken,
            notes.GetValueOrDefault(r.Issue.Id),
            r.ProjectLevel,
            r.Answering?.Sentence(),
            r.Changing?.Sentence(),
            r.Design);

        if (!idle) return scan.Rows.Select(Entry).ToList();

        var tree = reader;
        return Ok((IReadOnlyList<IdleQueueRowDto>)scan.Rows.Select(r => r.Blocked is null
            ? new IdleQueueRowDto(
                issues[r.Issue.Id].Key, r.Issue.Title, issues[r.Issue.Id].Priority, r.ProjectLevel, null, r.BlockedKind, Entry(r))
            : new IdleQueueRowDto(
                IssueKey.Format(r.Issue.Project!.Key, r.Issue.Number), r.Issue.Title,
                PriorityLevels.Name(tree.Effective(r.Issue.Id).Level), r.ProjectLevel, r.Blocked, r.BlockedKind, null)).ToList());
    }

    /// <summary>
    /// For each merges-column row, why the merge train is not acting on it from
    /// the runner that asked - the first of: no checkout of its repository
    /// there, that runner's last heartbeat having told it it does not drive the
    /// project, or the merged route's own refusal. A row none of those applies
    /// to has no entry, and nor does any row outside the merges column. These
    /// are the quiet ways the loop's train passes a row over, said where a
    /// person is already looking for why a row is not moving.
    /// </summary>
    private async Task<Dictionary<long, string>> TrainNotesAsync(Scan scan, string? asking, CancellationToken ct)
    {
        var notes = new Dictionary<long, string>();
        if (Columns.Merges(scan.Statuses) is not { } merges) return notes;

        var now = time.GetUtcNow();
        // One runner asks, so what it drives is read once, by the first row that needs it.
        IReadOnlySet<string>? driven = null;
        foreach (var row in scan.Rows.Where(r => r.From.Id == merges.Id))
        {
            var issue = row.Issue;
            var project = issue.Project!;

            // A parked row is passed over for its pause, and a marked one for its split: the row already says either.
            if (scan.Gate.IsPaused(issue.Id) || issue.SplitAskedAt is not null) continue;

            if (scan.Repos.IsDeclared && !Dispatch.HoldsCheckout(project.Repositories, scan.Repos))
            {
                notes[issue.Id] = "this runner holds no checkout of its repository, so the merge train here does not read its pull request";
                continue;
            }

            if (!string.IsNullOrWhiteSpace(asking) && keys is not null
                && !(driven ??= await runners.DrivenByAsync(db, keys, asking, now, ct)).Contains(project.Key))
            {
                notes[issue.Id] = $"this runner does not drive {project.Key}'s merge train, so it only reports a merge made by hand";
                continue;
            }

            if (!string.IsNullOrWhiteSpace(issue.PullRequestUrl)
                && MergedGate.Refusal(scan.Statuses, row.From, issue.PullRequestUrl, issue.PullRequestUrl, () => scan.Claims.Held(issue)) is { } refusal)
            {
                notes[issue.Id] = $"the board would refuse its merge - {refusal}";
            }
        }

        return notes;
    }

    /// <summary>
    /// Every issue in the review column or the merges column that the caller
    /// holds a checkout of, and what the board holds about each one's branch -
    /// what a runner's poll asks before it asks git anything.
    /// </summary>
    /// <remarks>
    /// <para>It is not the queue. A verdict is a fact about a branch and not
    /// work, so nothing narrows it: not <c>under</c>, not a claim, an open
    /// question, a ready date or an assignee. An issue another runner is fixing
    /// still has a branch, and a runner that only polled the issues it could
    /// work would leave the board's verdict on the rest to go stale.</para>
    ///
    /// <para>What it does share with the queue is the repository rule, without
    /// the clone allowance: a poll clones nothing, so a repository this runner
    /// has never cloned is not one it can check, and the queue's <em>no runner
    /// has checked</em> is the honest answer for it. A caller that declares
    /// nothing holds no checkout at all, and is answered with nothing.</para>
    /// </remarks>
    [HttpGet("review")]
    public async Task<ActionResult<IReadOnlyList<ReviewCheckDto>>> GetReview(
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        CancellationToken ct = default)
    {
        var repos = RepositoryDeclaration.From(remote, standing, null);
        if (!repos.IsDeclared) return new List<ReviewCheckDto>();

        // Callers with the same scope and the same checkouts share one answer
        // for a few seconds, while nothing it reads has been written (HA-3229).
        if (reviewShare is null) return new ActionResult<IReadOnlyList<ReviewCheckDto>>((await BuildReviewAsync(repos, ct)).Answer);

        return new ActionResult<IReadOnlyList<ReviewCheckDto>>(
            await reviewShare.GetAsync($"{db.ScopeKey}|{repos.Key}", token => BuildReviewAsync(repos, token), ct));
    }

    /// <summary>
    /// The answer to <see cref="GetReview"/>, built from the database, and the
    /// earliest instant a judgement in it would change with nothing written -
    /// see <see cref="MergeWork.NextFlip"/> - which is how long
    /// <see cref="ReviewShare"/> may keep it.
    /// </summary>
    private async Task<ReviewShare.Built> BuildReviewAsync(RepositoryDeclaration repos, CancellationToken ct)
    {
        var builtAt = time.GetUtcNow();
        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        if (Columns.AwaitingReview(statuses) is not { } review) return new ReviewShare.Built([], null);
        var merges = Columns.Merges(statuses);
        var ids = merges is null ? new List<long> { review.Id } : new List<long> { review.Id, merges.Id };

        // A poll with nothing for this caller is two statements: the columns,
        // and the projects that have a row in them. It reads no issue, and
        // builds no tree.
        var projects = (await db.Projects.AsNoTracking()
                .Include(p => p.Repositories)
                .Where(p => p.Kind == ProjectKinds.Board && db.Issues.Any(i => i.ProjectId == p.Id && ids.Contains(i.StatusId)))
                .ToListAsync(ct))
            .Where(p => Dispatch.HoldsCheckout(p.Repositories, repos))
            .ToDictionary(p => p.Id);
        if (projects.Count == 0) return new ReviewShare.Built([], null);

        var flaggedCanonicals = (await db.Projects.AsNoTracking()
                .Where(p => p.RepoSourced).Include(p => p.Repositories).ToListAsync(ct))
            .Select(p => p.Repositories.OrderBy(r => r.SortOrder).FirstOrDefault()?.Canonical)
            .Where(c => c is not null)
            .ToHashSet();

        // Only what the route and its helpers read, and never the description:
        // a poll that loaded whole issues would carry every word of each one
        // across the wire every few seconds.
        var projectIds = projects.Keys.ToList();
        var rows = (await db.Issues.BoardsOnly().AsNoTracking()
                .Where(i => ids.Contains(i.StatusId) && projectIds.Contains(i.ProjectId))
                .OrderBy(i => i.Rank).ThenBy(i => i.Id)
                .Select(i => new
                {
                    i.Id, i.ProjectId, i.Number, i.Type, i.Title, i.Rank, i.StatusId,
                    i.PullRequestUrl, i.PullRequestClosedAt, i.PullRequestMergeState, i.PullRequestHeadSha,
                    i.PullRequestHeadSince, i.PullRequestHeadBranch, i.PullRequestReviewDecision,
                    i.BroughtCurrentAt, i.BroughtCurrentTrunkSha, i.CreatedBy, i.CreatedAt, i.UpdatedAt,
                    i.WaitingPrTitle, i.WaitingPrBody, i.WaitingPrBranch, i.WaitingPrSha,
                    i.WaitingPrRemote, i.WaitingPrRunner, i.WaitingPrWhy, i.WaitingPrAt, i.NoCode,
                    i.SplitAskedAt, i.SplitAskedQuestionId,
                })
                .ToListAsync(ct))
            .Select(i => new EfHatchIssue
            {
                Id = i.Id, ProjectId = i.ProjectId, Project = projects[i.ProjectId], Number = i.Number, Type = i.Type, Title = i.Title,
                Rank = i.Rank, StatusId = i.StatusId, PullRequestUrl = i.PullRequestUrl,
                PullRequestClosedAt = i.PullRequestClosedAt, PullRequestMergeState = i.PullRequestMergeState,
                PullRequestHeadSha = i.PullRequestHeadSha, PullRequestHeadSince = i.PullRequestHeadSince,
                PullRequestHeadBranch = i.PullRequestHeadBranch, PullRequestReviewDecision = i.PullRequestReviewDecision,
                BroughtCurrentAt = i.BroughtCurrentAt, BroughtCurrentTrunkSha = i.BroughtCurrentTrunkSha,
                CreatedBy = i.CreatedBy, CreatedAt = i.CreatedAt, UpdatedAt = i.UpdatedAt,
                WaitingPrTitle = i.WaitingPrTitle, WaitingPrBody = i.WaitingPrBody, WaitingPrBranch = i.WaitingPrBranch,
                WaitingPrSha = i.WaitingPrSha, WaitingPrRemote = i.WaitingPrRemote, WaitingPrRunner = i.WaitingPrRunner,
                WaitingPrWhy = i.WaitingPrWhy, WaitingPrAt = i.WaitingPrAt, NoCode = i.NoCode,
                SplitAskedAt = i.SplitAskedAt, SplitAskedQuestionId = i.SplitAskedQuestionId,
            })
            .ToList();

        // A task waiting on its story's pull request has no branch of its own
        // to check - its work is on the story's, which is checked as the story
        // - so a poll that went looking for one named for the task would find
        // none and report that, for every task, until the story merged. Asked
        // of these rows and their ancestors alone: nothing else bears on it.
        var chains = await AncestorChains.ForAsync(db, actors, rows.Select(i => i.Id), statuses, ct);
        var held = rows
            .Where(i => chains.WaitingOn(i.Id, statuses) is null)
            .ToList();
        // A parked row stays in the answer, so its branch, build and pull request are
        // still read, and is answered so that no runner acts on it. A row marked to be split
        // is passed over the same way.
        var parked = held.Where(i => chains.IsParked(i.Id) || i.SplitAskedAt is not null).Select(i => i.Id).ToHashSet();
        var splitQuestions = await SplitRequests.TextsAsync(
            db, held.Where(i => i.SplitAskedQuestionId is not null).Select(i => i.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);

        // The true head of a project's train may be a row this runner holds
        // no checkout of, so the train is read over every merges-column row
        // in a project held touches - not only held itself.
        var heldProjectIds = held.Select(h => h.ProjectId).ToHashSet();
        var merging = merges is null
            ? []
            : rows.Where(i => i.StatusId == merges.Id && heldProjectIds.Contains(i.ProjectId) && chains.WaitingOn(i.Id, statuses) is null
                && !chains.IsParked(i.Id) && i.SplitAskedAt is null).ToList();

        var checkIds = held.Select(i => i.Id).Union(merging.Select(i => i.Id)).ToList();
        var verdicts = await _dispatch.MergeChecksAsync(checkIds, ct);
        var builds = await _dispatch.BuildChecksAsync(checkIds, ct);

        // The head branch a contribution recorded, for the rows that came from
        // outside; the rest are read off the pull request, below.
        var contributionRows = await db.Contributions.AsNoTracking()
            .Where(c => (c.HeadBranch != null || c.PullRequestUrl != null) && checkIds.Contains(c.IssueId))
            .Select(c => new { c.IssueId, c.HeadBranch, c.PullRequestUrl, PreApproved = c.PreApprovedFor != null })
            .ToListAsync(ct);
        var contributionsByIssue = contributionRows.ToDictionary(c => c.IssueId);
        var preApprovedContributions = contributionRows.Where(c => c.PreApproved).Select(c => c.IssueId).ToHashSet();
        var contributionPullRequests = contributionRows.ToDictionary(c => c.IssueId, c => c.PullRequestUrl);

        // The pull request is the pointer to an issue's change: its contribution's
        // recorded head while that is the pull request recorded, else the one a
        // runner read off the forge. Null only before either is known. A
        // merges-column row this runner holds a checkout of is in both held and
        // merging, so the two are joined by id rather than concatenated.
        var recordedBranches = held.UnionBy(merging, i => i.Id)
            .Select(i =>
            {
                var c = contributionsByIssue.GetValueOrDefault(i.Id);
                return (i.Id, Branch: RecordedBranches.Of(i.PullRequestUrl, c?.PullRequestUrl, c?.HeadBranch, i.PullRequestHeadBranch));
            })
            .Where(r => r.Branch is { Length: > 0 })
            .ToDictionary(r => r.Id, r => r.Branch);

        // A trunk-landing issue in review has no branch for a runner to check;
        // what it reports is where the commit landed and how the trunk's build
        // fares there. Read once for every such row, and for no other.
        var landing = held.Where(i => i.StatusId == review.Id && LandingWork.Applies(i)).ToList();
        var landings = landing.Count > 0
            ? await _dispatch.LandingsAsync(landing.Select(i => i.Id).ToList(), ct)
            : [];
        var trunkBuilds = landing.Count > 0
            ? await _dispatch.TrunkBuildsAsync(landings.Values.SelectMany(l => l).Select(l => l.Canonical), ct)
            : [];

        IReadOnlyDictionary<long, Dispatch.TrainSlot> trainSlots = new Dictionary<long, Dispatch.TrainSlot>();
        if (merging.Count > 0)
        {
            var effective = merging.ToDictionary(i => i.Id, i => chains.Effective(i.Id));
            var outages = await TrunkOutages.OpenFixesAsync(db, actors, ct);
            var judged = merging.ToDictionary(i => i.Id, i => MergeWork.Judge(
                i.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                verdicts.TryGetValue(i.Id, out var mv) ? mv : [],
                builds.TryGetValue(i.Id, out var bv) ? bv : [],
                i.PullRequestClosedAt, i.Project!.ChecksRequired, i.PullRequestMergeState, i.PullRequestHeadSha, time.GetUtcNow(),
                pullRequestHeadSince: i.PullRequestHeadSince, recordedBranch: recordedBranches.GetValueOrDefault(i.Id), updateBeforeMerge: i.Project!.UpdateBeforeMerge,
                outages: outages, issueKey: IssueKey.Format(i.Project!.Key, i.Number)));
            var marked = merging.Where(i => i.BroughtCurrentAt is not null).Select(i => i.Id).ToList();
            var statusChanges = await BroughtCurrent.LatestStatusChangesAsync(db, marked, ct);
            trainSlots = Dispatch.Train(merging.Select(MergesRow.Of).ToList(), judged, effective, verdicts, statusChanges, outages.FixIssueIds);
        }

        // The windows in the two judges that run out on their own, taken over
        // every row judged above.
        var flips = held.UnionBy(merging, i => i.Id)
            .Where(i => merges is not null && i.StatusId == merges.Id)
            .Select(i => MergeWork.NextFlip(builds.GetValueOrDefault(i.Id, []), i.PullRequestHeadSince, i.PullRequestHeadSha, builtAt))
            .Append(landing.Count > 0 ? LandingWork.NextFlip(trunkBuilds, builtAt) : null)
            .Where(f => f is not null)
            .ToList();

        var answerOutages = merging.Count > 0 || held.Any(i => merges is not null && i.StatusId == merges.Id)
            ? await TrunkOutages.OpenFixesAsync(db, actors, ct)
            : TrunkOutageMap.Empty;
        // A review row whose build failed is judged against the trunks' outages, to mark
        // the ones the driver brings current. Read only where some build failed.
        var reviewHeld = held.Where(i => i.StatusId == review.Id && !LandingWork.Applies(i) && !parked.Contains(i.Id)).ToList();
        var reviewOutages = reviewHeld.Count > 0
            ? await _dispatch.OutagesAsync(builds.Where(b => reviewHeld.Any(i => i.Id == b.Key)).Select(b => b.Value), ct)
            : Dispatch.NoOutages;
        // A review row the board would carry into the merges column on its own - a
        // clear approve hop - is marked, so the project's driver makes the hop on
        // its tick rather than waiting for a runner between two sessions. The outages
        // are read only where some row could be one, and the pre-approval comes from
        // the chains read above, never a tree over every issue.
        var approvable = merges is not null && Columns.Advance(statuses, review) is { MergesPullRequest: true }
            ? reviewHeld.Where(i => i.PullRequestUrl is { Length: > 0 }).ToHashSet()
            : [];
        var approvalOutages = approvable.Count > 0
            ? await TrunkOutages.OpenFixesAsync(db, actors, ct)
            : TrunkOutageMap.Empty;
        var answer = held.Select(i =>
        {
            var merged = verdicts.TryGetValue(i.Id, out var mv) ? mv : [];
            var built = builds.TryGetValue(i.Id, out var bv) ? bv : [];
            // No check playbook is handed over, so a row one would carry may be marked;
            // the hop route then refuses it and the driver walks on - cost, never a wrong move.
            var approveHop = approvable.Contains(i)
                && Dispatch.ApprovesMerge(i, review, merges, null, statuses, chains.EffectivePreApproval(i.Id).Level, merged, built, time.GetUtcNow(), approvalOutages);
            var bringCurrent = reviewHeld.Contains(i)
                && ReviewWork.Judge(
                    i, merged, built, recordedBranches.GetValueOrDefault(i.Id), trunks: reviewOutages,
                    mayBringCurrent: ReviewWork.MayWorkBranch(i.Project!.RunnersWorkContributions, RecordedBranches.OwnPullRequest(i.PullRequestUrl, contributionPullRequests.GetValueOrDefault(i.Id)),
                        preApprovedContributions.Contains(i.Id)))
                    is { BringCurrent: true };
            var pause = !parked.Contains(i.Id) ? null
                : i.SplitAskedAt is null ? Dispatch.PausedFold(i.Project!.Key, chains.ProjectLevel(i.Id), chains.Effective(i.Id))!.Sentence
                : SplitRequests.Waiting(i.SplitAskedQuestionId is { } asked ? splitQuestions.GetValueOrDefault(asked) : null);
            var mergeWork = merges is not null && i.StatusId == merges.Id && pause is null
                ? MergeWork.Judge(
                    i.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                    merged, built, i.PullRequestClosedAt, i.Project!.ChecksRequired, i.PullRequestMergeState, i.PullRequestHeadSha, time.GetUtcNow(), review.Name,
                    pullRequestHeadSince: i.PullRequestHeadSince, recordedBranch: recordedBranches.GetValueOrDefault(i.Id), updateBeforeMerge: i.Project!.UpdateBeforeMerge,
                    outages: answerOutages, issueKey: IssueKey.Format(i.Project!.Key, i.Number))
                : (MergeWork.Judgement?)null;
            var landed = landing.Contains(i) ? landings.GetValueOrDefault(i.Id, []) : null;
            var landingWork = landed is null || pause is not null
                ? (MergeWork.Judgement?)null
                : LandingWork.Judge(
                    i.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                    landed, trunkBuilds, i.Project.ChecksRequired, time.GetUtcNow());

            return new ReviewCheckDto(
                IssueKey.Format(i.Project!.Key, i.Number),
                i.Project.Repositories
                    .OrderBy(r => r.SortOrder)
                    .Select((r, at) => new WorkRepositoryDto(r.Remote, r.Canonical, r.BaseBranch, at == 0, repos.Match(r.Canonical),
                        flaggedCanonicals.Contains(r.Canonical) ? PlaybookFile.Path : null))
                    .ToList(),
                merged.Select(IssueMergeChecks.Project).ToList(),
                built.Select(IssueBuildChecks.Project).ToList(),
                i.PullRequestUrl,
                // A parked row says outright that it is not the head: a runner reads a missing
                // slot as the head, and a row with no merge work as one in review.
                pause is not null && merges is not null && i.StatusId == merges.Id ? new MergeWorkDto(WorkKinds.Hold, pause, false)
                    : mergeWork is { } j ? new MergeWorkDto(j.Kind, j.Sentence, trainSlots.GetValueOrDefault(i.Id)?.IsHead ?? true) : null,
                i.Project.Key,
                i.Project.Landing,
                IssueKey.Format(i.Project.Key, i.Number),
                i.Title,
                landed?.Select(IssueLandings.Project).ToList(),
                pause is not null && landed is not null ? new LandingWorkDto(WorkKinds.Hold, pause)
                    : landingWork is { } w ? new LandingWorkDto(w.Kind, w.Sentence) : null,
                i.PullRequestMergeState,
                i.PullRequestReviewDecision,
                i.PullRequestHeadSha,
                i.PullRequestHeadSince,
                recordedBranches.GetValueOrDefault(i.Id),
                pause is null ? WaitingPullRequest.ToDto(i) : null,
                bringCurrent,
                approveHop,
                NoCode.Declared(i));
        }).ToList();

        return new ReviewShare.Built(answer, flips.Count > 0 ? flips.Min() : null);
    }

    /// <summary>How far back a finished ticket's open pull request is looked for. Older ones are a person's.</summary>
    public static readonly TimeSpan FinishedPullRequestWindow = TimeSpan.FromDays(30);

    /// <summary>The most rows <see cref="GetFinishedPullRequests"/> answers with, newest first - the runner reads an open-pull-request list of about this size.</summary>
    public const int FinishedPullRequestLimit = 100;

    /// <summary>
    /// The tickets in a done column, finished lately, whose recorded pull request the board still holds as
    /// open - what a runner looks up in the open-pull-request list it already reads, to close one that
    /// changes no files.
    /// </summary>
    /// <remarks>
    /// <para>The board cannot see the forge, so a merged pull request is listed too: a merge leaves
    /// <see cref="EfHatchIssue.PullRequestClosedAt"/> empty. That is why the window is bounded, and why the
    /// runner never reads a single pull request for a row: one the open list does not hold costs nothing.</para>
    ///
    /// <para>Left out: a pull request that came in as a contribution, one that any ticket outside a done
    /// column also records, and a project that lands on the trunk or whose repositories the caller holds no
    /// checkout of. Four statements however many rows, and no description, tree or share.</para>
    /// </remarks>
    [HttpGet("finished-pull-requests")]
    public async Task<ActionResult<IReadOnlyList<FinishedPullRequestDto>>> GetFinishedPullRequests(
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        CancellationToken ct = default)
    {
        var repos = RepositoryDeclaration.From(remote, standing, null);
        if (!repos.IsDeclared) return new List<FinishedPullRequestDto>();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToList();
        if (terminal.Count == 0) return new List<FinishedPullRequestDto>();

        var since = time.GetUtcNow() - FinishedPullRequestWindow;
        var projects = (await db.Projects.BoardsOnly().AsNoTracking()
                .Include(p => p.Repositories)
                .Where(p => p.Kind == ProjectKinds.Board && p.Landing == Landings.PullRequest
                    && db.Issues.Any(i => i.ProjectId == p.Id && terminal.Contains(i.StatusId) && i.ClosedAt >= since
                        && i.PullRequestUrl != null && i.PullRequestClosedAt == null))
                .ToListAsync(ct))
            .Where(p => Dispatch.HoldsCheckout(p.Repositories, repos))
            .ToDictionary(p => p.Id);
        if (projects.Count == 0) return new List<FinishedPullRequestDto>();

        var projectIds = projects.Keys.ToList();
        var rows = await db.Issues.BoardsOnly().AsNoTracking()
            .Where(i => projectIds.Contains(i.ProjectId) && terminal.Contains(i.StatusId) && i.ClosedAt >= since
                && i.PullRequestUrl != null && i.PullRequestUrl != "" && i.PullRequestClosedAt == null)
            .OrderByDescending(i => i.ClosedAt).ThenByDescending(i => i.Id)
            .Select(i => new { i.Id, i.ProjectId, i.Number, i.PullRequestUrl, i.PullRequestHeadBranch })
            .ToListAsync(ct);
        if (rows.Count == 0) return new List<FinishedPullRequestDto>();

        var ids = rows.Select(r => r.Id).ToList();
        var contributions = (await db.Contributions.AsNoTracking()
                .Where(c => ids.Contains(c.IssueId))
                .Select(c => new { c.IssueId, c.PullRequestUrl, c.HeadBranch })
                .ToListAsync(ct))
            .ToDictionary(c => c.IssueId);

        // A pull request an unfinished ticket also records is that ticket's to decide.
        var urls = rows.Select(r => r.PullRequestUrl!).Distinct().ToList();
        var shared = (await db.Issues.BoardsOnly().AsNoTracking()
                .Where(i => !terminal.Contains(i.StatusId) && i.PullRequestUrl != null && urls.Contains(i.PullRequestUrl))
                .Select(i => i.PullRequestUrl!)
                .Distinct()
                .ToListAsync(ct))
            .Select(u => u.Trim().TrimEnd('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return rows
            .Where(r =>
            {
                var c = contributions.GetValueOrDefault(r.Id);
                return !RecordedBranches.SamePullRequest(r.PullRequestUrl, c?.PullRequestUrl)
                    && !shared.Contains(r.PullRequestUrl!.Trim().TrimEnd('/'));
            })
            .Take(FinishedPullRequestLimit)
            .Select(r =>
            {
                var project = projects[r.ProjectId];
                var c = contributions.GetValueOrDefault(r.Id);
                return new FinishedPullRequestDto(
                    IssueKey.Format(project.Key, r.Number),
                    project.Key,
                    project.Repositories
                        .OrderBy(x => x.SortOrder)
                        .Select((x, at) => new WorkRepositoryDto(x.Remote, x.Canonical, x.BaseBranch, at == 0, repos.Match(x.Canonical)))
                        .ToList(),
                    r.PullRequestUrl!,
                    RecordedBranches.Of(r.PullRequestUrl, c?.PullRequestUrl, c?.HeadBranch, r.PullRequestHeadBranch));
            })
            .ToList();
    }

    /// <summary>
    /// The same answer for an issue somebody named. Blocked or not, it is
    /// returned rather than refused: a person who asked for <c>AER-12</c> is
    /// owed the sentence saying why it cannot move, not a 404.
    /// </summary>
    /// <param name="heldToken">
    /// A claim token the caller already holds - see <see cref="GetNextWork"/>.
    /// A claim is a fact about the issue, so it folds a named dispatch too, and
    /// this is what keeps a runner re-reading its own ticket from being refused
    /// by its own lease.
    /// </param>
    /// <param name="tag">
    /// What the caller's runner advertises, repeatable - see
    /// <see cref="TagDeclaration"/> and <see cref="GetNextWork"/>, including
    /// what an absent one reads off the calling key.
    /// </param>
    /// <param name="dangerous">
    /// False is a runner that refuses dangerous work - see
    /// <see cref="GetNextWork"/>.
    /// </param>
    /// <param name="runner">
    /// The caller's own runner name, when it wants an issue omitted for it
    /// (its own omission or an ancestor's) folded with the same sentence the
    /// scan gives: <see cref="Dispatch.OmissionFold"/>. A key's name is the
    /// runner; the query parameter names it for the fold. A name matching no
    /// row is fine - the omission is matched on the name alone. Absent, or
    /// naming another runner, folds nothing.
    /// </param>
    /// <param name="model">
    /// The models the caller's runner offers, repeatable - see
    /// <see cref="GetNextWork"/>.
    /// </param>
    /// <param name="agent">
    /// The agent the caller's runner drives - see <see cref="GetNextWork"/>.
    /// </param>
    /// <param name="has">
    /// The development dependencies the caller's runner has, repeatable - an
    /// <c>id</c> or <c>id@version</c>, see <see cref="DependencySet.Normalise"/>.
    /// A move that runs the issue's code, whose project's bound repositories
    /// declare a dependency none of these satisfies - or whose
    /// <c>.hatch/dependencies.json</c> is invalid - is folded. Absent folds
    /// nothing; a hop is never folded. A bad entry is refused with a 400
    /// carrying the same sentence.
    /// </param>
    /// <param name="specification">
    /// <c>true</c> declares that the caller reads the issue's Specification
    /// beside its description, and is handed both texts as they are. Absent
    /// (or <c>false</c>) is an older runner that reads <c>description</c> alone:
    /// where the issue has a Specification, its text comes under
    /// <c>description</c>, with its writer, and <c>specification</c> is left as
    /// it is.
    /// </param>
    /// <param name="splits">As on <see cref="GetNextWork"/>.</param>
    [HttpGet("{key}")]
    public async Task<ActionResult<WorkDto>> GetWork(
        string key, [FromQuery] Guid? heldToken = null,
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        [FromQuery] bool? clones = null,
        CancellationToken ct = default,
        [FromQuery] List<string>? tag = null,
        [FromQuery] bool? dangerous = null,
        [FromQuery] string? runner = null,
        [FromQuery] List<string>? model = null,
        [FromQuery] string? agent = null,
        [FromQuery] List<string>? has = null,
        [FromQuery] string? signing = null,
        [FromQuery] string? signingWhy = null,
        [FromQuery] string? forge = null,
        [FromQuery] string? forgeWhy = null,
        [FromQuery] bool? specification = null,
        [FromQuery] bool? splits = null)
    {
        if (HasDeclaration.From(has, out var hasDeclared) is { } hasRefusal) return BadRequest(hasRefusal);

        if (ModelDeclaration.From(model, agent, out var models) is { } modelRefusal) return BadRequest(modelRefusal);

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var (refusal, tags) = await CallerTagsAsync(tag, dangerous, ct);
        if (refusal is not null) return BadRequest(refusal);

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .Include(i => i.Contribution)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var now = time.GetUtcNow();
        var (signs, forges) = await CallerAnswersAsync(signing, signingWhy, forge, forgeWhy, runner, ct);

        // One tree for the whole resolution, handed to every gate below rather
        // than each building its own - the same rows and the same rule, so a
        // named dispatch and a pass cannot disagree about what an issue is
        // waiting on.
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, tree);

        // The decisions a project owes are read beside the load, so a named
        // dispatch folds a held story as a scan does.
        var wipLoad = await Wip.LoadAsync(db, actors, claims, statuses, now, ct, await _dispatch.LiveFleetAsync(ct), tree, family);
        if (wipLoad is not null) await Wip.ReadDecisionsAsync(db, wipLoad, tree, ct);

        return await ResolveAsync(
            issue,
            statuses,
            null,
            null,
            await DependencyGate.ForAsync(db, actors, statuses, ct, tree),
            family,
            new ClaimGate(claims, now, heldToken, await claims.LineageAsync(db, actors, now, ct, tree)),
            RepositoryDeclaration.From(remote, standing, clones),
            wipLoad,
            Wip.Epics(tree, [issue.ParentId]),
            tags,
            models,
            hasDeclared,
            Asking(runner),
            await RefusalAsync(runner, ct),
            signs,
            forges,
            ct,
            askPeers: true,
            readsSpecification: specification == true,
            cannotSplit: splits != true);
    }

    /// <summary>
    /// Carries an express issue, or a child its parent pulls, across the
    /// column it stands in, with no session - the loop's own write, on the
    /// loop's own say-so. Judged fresh as the move is made, with the same
    /// <see cref="Dispatch.Blocked"/> a named dispatch is judged by, so a
    /// stale runner cannot carry an issue the server would no longer carry.
    /// </summary>
    /// <remarks>
    /// Takes no claim: a claim protects a session that runs for minutes, and a
    /// hop is one write. Writes <c>status_changed</c> naming the caller as the
    /// actor and carrying <c>express: true</c> or <c>pulled: true</c>,
    /// whichever of <see cref="HopKinds"/> carried it - the same event a move
    /// writes, so a card that passed a gate with nobody present says so on its
    /// trail.
    /// </remarks>
    /// <param name="runner">
    /// The caller's own runner name, when it wants an issue omitted for it
    /// (its own omission or an ancestor's) refused with the same sentence the
    /// scan gives: <see cref="Dispatch.OmissionFold"/>. A key's name is the
    /// runner; the query parameter names it for the fold. Absent, or naming
    /// another runner, folds nothing.
    /// </param>
    [HttpPost("{key}/hop")]
    public async Task<ActionResult<IssueDto>> HopWork(
        string key,
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        [FromQuery] bool? clones = null,
        CancellationToken ct = default,
        [FromQuery] List<string>? tag = null,
        [FromQuery] string? runner = null)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var (refusal, tags) = await CallerTagsAsync(tag, null, ct);
        if (refusal is not null) return BadRequest(refusal);

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .Include(i => i.Contribution)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (issue.SplitAskedAt is not null)
            return Conflict($"{IssueKey.Format(issue.Project!.Key, issue.Number)} is marked to be split, so no hop carries it");

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);
        var repos = RepositoryDeclaration.From(remote, standing, clones);
        var now = time.GetUtcNow();

        // One tree for the whole hop, handed to every gate below rather than
        // each building its own - see GetWork.
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, tree);

        var inReview = from.Id == Columns.AwaitingReview(statuses)?.Id;
        var merged = inReview ? (await _dispatch.MergeChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []) : [];
        var built = inReview ? (await _dispatch.BuildChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []) : [];

        var outages = await _dispatch.OutagesAsync([built], ct);
        var route = await RouteAsync(issue, from, statuses, merged, built, family.Children(issue.Id).Count > 0, ct, outages);
        var to = route.To;

        // A draft ambition takes the shaping row or none, as the scan and a named
        // dispatch read it, so the move agrees with the queue.
        var (hopMatch, _) = await _dispatch.SettleDraftAsync(route.Match, issue, from, to, statuses, family.Children(issue.Id).Count > 0, ct);

        // A marked issue not yet designed, standing in the design column, takes the
        // designing row instead - after the draft row, as the scan orders them.
        // Read only for an issue that is marked and undesigned: every other issue pays no statement.
        var designingColumn = Dispatch.DesignPending(issue, from, statuses)
            ? await _dispatch.DesigningColumnAsync(issue.Project!, statuses, ct)
            : null;
        var designStands = Dispatch.DesignStands(issue, from, statuses, designingColumn);
        (hopMatch, _) = await _dispatch.SettleDesignAsync(hopMatch, issue, from, to, statuses, family.Children(issue.Id).Count > 0, designingColumn, ct);
        var playbook = hopMatch?.Playbook;

        var landing = inReview && (await _dispatch.LandedAsync([issue], now, ct)).TryGetValue(issue.Id, out var landed) ? landed : (MergeWork.Judgement?)null;

        var wip = await Wip.LoadAsync(db, actors, claims, statuses, now, ct, await _dispatch.LiveFleetAsync(ct), tree, family);
        if (wip is not null) await Wip.ReadDecisionsAsync(db, wip, tree, ct);
        var parent = family.ParentOf(issue.Id);
        var sendBackStreak = Columns.Implementation(statuses) is { } implementation
            ? await SendBackStreak.ForIssueAsync(db, issue.Id, implementation.Name, claims.StallResumeLimit, ct)
            : 0;
        var gate = await DependencyGate.ForAsync(db, actors, statuses, ct, tree);
        var (preApprovalLevel, preApprovalFromKey) = gate.EffectivePreApproval(issue.Id);
        // The column a pass that did nothing sends its ambition back to - null unless it did.
        // Handed to HopKind only where the ambition is not aimed at a question or a change,
        // so a stale runner cannot hop one the scan would answer.
        var idleShaping = await IdleShapingColumnAsync(issue, family, statuses, ct);
        var aimed = idleShaping is not null && await AimedAtQuestionOrChangeAsync(issue, from, family, gate, statuses, ct);
        var fixOutages = await TrunkOutages.OpenFixesAsync(db, actors, ct);
        var hopKind = to is null ? null : Dispatch.HopKind(issue, from, to, family, statuses, wip, parent, playbook, sendBackStreak, claims.StallResumeLimit, preApprovalLevel, merged, built, now,
            await _dispatch.ImplementationPlaybookAsync(statuses, from, issue, family, ct),
            aimed ? null : idleShaping,
            designing: designStands, fixOutages: fixOutages);
        var hop = hopKind is not null;
        var rowTo = hopKind == HopKinds.Approve ? Columns.Advance(statuses, from)
            : hopKind == HopKinds.Close ? Columns.Closes(statuses, from)
            : hopKind == HopKinds.SendBack && issue.Type == "ambition" ? idleShaping
            : to;
        var letGo = await LetGo.ForIssueAsync(db, issue.Id, ct);
        var drivers = keys is not null
            ? await runners.ProjectDriversAsync(db, keys, now, ct)
            : (IReadOnlyDictionary<int, (string Name, DateTimeOffset LastSeenAt)>)new Dictionary<int, (string Name, DateTimeOffset LastSeenAt)>();
        var driver = drivers.TryGetValue(issue.ProjectId, out var d) ? d : ((string Name, DateTimeOffset LastSeenAt)?)null;
        var blocked = Dispatch.Blocked(
            issue, from, rowTo, playbook, letGo, sendBackStreak,
            null, // a hop takes no ready-date fold of its own, and no economy or low fold either - see Dispatch.Blocked's loop parameter
            null,
            gate,
            family,
            new ClaimGate(claims, now, null, await claims.LineageAsync(db, actors, now, ct, tree)),
            Columns.Implementation(statuses),
            await IssueProjection.ToAssigneeAsync(actors, issue.AssigneePersonId, issue.AssigneeApiKeyId, ct),
            repos, merged, built, hopKind, statuses,
            wip,
            Wip.Epics(tree, [issue.ParentId]),
            driver: driver,
            landing: landing,
            tags: tags,
            asking: Asking(runner),
            shaping: idleShaping,
            designMissing: Dispatch.DesignPending(issue, from, statuses) && designingColumn is null,
            trunks: outages,
            fixOutages: fixOutages);

        if (blocked is not null) return Conflict(blocked);
        if (!hop) return Conflict($"{key} is not a hop - a session moves this issue, and a hop does not");

        // An ambition's send-back goes to the column that shapes it; any other
        // send-back goes to the one that feeds implementation.
        var sentBackAmbition = hopKind == HopKinds.SendBack && issue.Type == "ambition";
        var target = hopKind == HopKinds.SendBack && !sentBackAmbition ? Columns.SendBack(statuses)! : rowTo!;
        var passEndedAt = sentBackAmbition ? family.IdlePass(issue.Id, issue.WipLimit, statuses) : null;
        var actor = await caller.ActorNameAsync(ct);

        var preApproved = preApprovalLevel == PreApprovalLevels.PreApproved;
        var closedByNoCodeSetting = hopKind == HopKinds.Close && !preApproved && NoCode.Declared(issue) && issue.Project!.NoCodeCloses;
        var closedBySetting = hopKind == HopKinds.Close && !preApproved && !closedByNoCodeSetting;

        var payload = hopKind switch
        {
            HopKinds.Parent => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("pulled", true))),
            HopKinds.Epic => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("epic", true))),
            HopKinds.Under => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("under", parent?.Key))),
            HopKinds.SendBack when passEndedAt is { } endedAt => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(
                from, target, ("sendback", true), ("passEndedAt", endedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)))),
            HopKinds.SendBack => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(
                from, target, ("sendback", true),
                ("length", IssueBrief.Length(issue)), ("limit", playbook?.BriefLimit))),
            HopKinds.Approve => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("preapproved", true))),
            HopKinds.Close when closedByNoCodeSetting => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("approved", "nocode"), ("nocode", true))),
            HopKinds.Close when closedBySetting => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("approved", "setting"))),
            HopKinds.Close when NoCode.Declared(issue) =>JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("preapproved", true), ("nocode", true))),
            HopKinds.Close => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("preapproved", true))),
            _ => JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("express", true))),
        };

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = payload,
            At = now,
        });

        if (hopKind == HopKinds.Approve)
        {
            var sentence = MergeWork.Judge(
                issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
                merged, built, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, now,
                pullRequestHeadSince: issue.PullRequestHeadSince, recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
                outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number)).Sentence;
            db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = actor,
                Body = preApprovalFromKey is null
                    ? $"Approved by its pre-approval on its own row: {sentence}."
                    : $"Approved by its pre-approval from {preApprovalFromKey}: {sentence}.",
                CreatedAt = now,
            });
        }

        if (passEndedAt is { } passEnded)
        {
            db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = actor,
                Body = $"Sent back to be shaped again: its last pass, on {passEnded.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}, " +
                       "could neither carve an epic nor find every capability holding.",
                CreatedAt = now,
            });
        }

        if (hopKind == HopKinds.Close)
        {
            db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = actor,
                Body = closedByNoCodeSetting
                    ? $"Closed under {key}'s setting, a no-code declaration closes the ticket: finished with no code - {issue.NoCode}."
                    : closedBySetting
                        ? $"Closed under {key}'s setting, a passing check approves the merge: every child is done."
                        : NoCode.Declared(issue)
                            ? preApprovalFromKey is null
                                ? $"Closed by its pre-approval on its own row: finished with no code - {issue.NoCode}."
                                : $"Closed by its pre-approval from {preApprovalFromKey}: finished with no code - {issue.NoCode}."
                            : preApprovalFromKey is null
                                ? "Closed by its pre-approval on its own row: every child is done."
                                : $"Closed by its pre-approval from {preApprovalFromKey}: every child is done.",
                CreatedAt = now,
            });
        }

        // Who started it, by hop kind: an express hop carries the setter of
        // the pre-approval level that carried it, since no person stood
        // behind the hop itself; an epic, under or parent hop carries the
        // parent's own starter, since the parent is who started this family
        // of work. A send-back, approve or close hop crosses nothing - see
        // Columns.CrossesStart - so who it names here is never written.
        var who = hopKind switch
        {
            HopKinds.Epic or HopKinds.Under or HopKinds.Parent => parent?.StartedBy,
            HopKinds.SendBack or HopKinds.Approve or HopKinds.Close => null,
            _ => gate.PreApprovalSetter(issue.Id),
        };
        Starts.Record(issue, Columns.CrossesStart(statuses, from.Id, target.Id), who, now);

        issue.Rank = await ranks.BottomAsync(target.Id, ct);
        issue.StatusId = target.Id;
        issue.ClosedAt = Columns.ClosedAt(from, target, now, issue.ClosedAt);
        SplitRequests.EndForMoveAndRecord(issue, target, actor, now);
        var closedNow = ChangelogTasks.JustClosed(from, target, issue);
        if (NoCode.ClearOnMove(issue, target, statuses, actor, now) is { } cleared)
            issue.Events.Add(cleared);
        foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, target, actor, now, ct))
            issue.Events.Add(ended);
        issue.UpdatedAt = now;
        await TodoReturns.StageAsync(db, [(issue.Id, from, target)], actor, now, ct);
        if (closedNow && chat is not null) await chat.QueueClosedAsync([issue], ct);
        await db.SaveChangesAsync(ct);
        if (closedNow) await ChangelogTasks.FileForAsync(db, actors, ranks, time, [issue], ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// The runner's own write: applies the verdict a check session recorded
    /// under <paramref name="heldToken"/> - a pass moves the issue one column
    /// right, a first fail of its playbook returns it to
    /// <see cref="Columns.Implementation"/>, and a second consecutive fail of
    /// the same playbook, with no pass or answer in between, moves nothing and
    /// asks a person instead. See <see cref="VerdictStreak"/> for the count.
    /// </summary>
    /// <remarks>
    /// Takes no claim of its own: <paramref name="heldToken"/> already names
    /// the live claim this call is made under, compared once rather than
    /// through <see cref="IssueClaimController.Why"/>'s quiet/live
    /// distinction - a retried call against an already-applied token 404s on
    /// the verdict row's own unique index rather than re-applying. Every
    /// branch writes unconditionally, with no gate, matching
    /// <see cref="HopWork"/> and <see cref="MergedWork"/> - no session is
    /// dispatched.
    /// </remarks>
    [HttpPost("{key}/verdict")]
    public async Task<ActionResult<IssueDto>> VerdictWork(
        string key,
        [FromQuery] Guid heldToken,
        [FromQuery] List<string>? remote = null,
        [FromQuery] bool? standing = null,
        [FromQuery] bool? clones = null,
        CancellationToken ct = default)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (issue.ClaimToken is null)
            return Conflict($"{key} holds no live claim, so there is nothing for this token to match");
        if (issue.ClaimToken != heldToken)
            return Conflict($"{key}'s live claim does not match this token");

        var verdict = await db.Verdicts.FirstOrDefaultAsync(
            v => v.IssueId == issue.Id && v.ClaimToken == heldToken && v.AppliedAt == null, ct);
        if (verdict is null) return NotFound("no verdict was recorded under this claim");

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);
        var playbookId = verdict.PlaybookId;

        var priorFails = await VerdictStreak.ForIssueAsync(db, issue.Id, playbookId, ct);
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        // The question branch's chat subject needs its own comment's id, which
        // does not exist until it is saved - so the whole verdict is wrapped
        // in one transaction, with a mint-then-use save in between where a
        // question is actually asked.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        EfHatchComment? question = null;

        if (verdict.Verdict == CheckVerdicts.Pass)
        {
            var approvedColumn = Columns.Approves(statuses, from, issue.Project!.CheckApprovesMerge);
            var approves = approvedColumn is not null && !string.IsNullOrWhiteSpace(issue.PullRequestUrl);

            // The same fold a hop asks: an open question at build holds what
            // would merge the work, and one at hold holds every move. The check
            // has still passed, so the verdict is applied and the issue stays.
            string? questionHold = null;
            if (approves)
            {
                var gate = await DependencyGate.ForAsync(db, actors, statuses, ct);
                questionHold = Dispatch.QuestionFold(issue, from, approvedColumn!, gate, statuses, Columns.Implementation(statuses));
            }

            if (questionHold is not null)
            {
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issue.Id,
                    Author = actor,
                    Body = $"Passed its check and stays in {from.Name} - {questionHold}.",
                    CreatedAt = now,
                });
            }
            else
            {
                var target = approves ? approvedColumn! : Columns.Target(statuses, from)!;

                issue.Events.Add(new EfHatchIssueEvent
                {
                    Actor = actor,
                    Kind = EfHatchIssueEvent.StatusChanged,
                    Payload = approves
                        ? JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("verdict", CheckVerdicts.Pass), ("playbookId", playbookId), ("approved", "check")))
                        : JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("verdict", CheckVerdicts.Pass), ("playbookId", playbookId))),
                    At = now,
                });

                if (approves)
                {
                    var playbook = await db.Playbooks.Include(p => p.FromStatus).Include(p => p.ToStatus)
                        .FirstAsync(p => p.Id == playbookId, ct);
                    db.Comments.Add(new EfHatchComment
                    {
                        IssueId = issue.Id,
                        Author = actor,
                        Body = $"Approved by {playbook.FromStatus!.Name} → {playbook.ToStatus!.Name}'s passing verdict.",
                        CreatedAt = now,
                    });
                }

                issue.Rank = await ranks.BottomAsync(target.Id, ct);
                issue.StatusId = target.Id;
                issue.ClosedAt = Columns.ClosedAt(from, target, now, issue.ClosedAt);
                SplitRequests.EndForMoveAndRecord(issue, target, actor, now);
                if (NoCode.ClearOnMove(issue, target, statuses, actor, now) is { } cleared)
                    issue.Events.Add(cleared);
                foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, target, actor, now, ct))
                    issue.Events.Add(ended);
                await TodoReturns.StageAsync(db, [(issue.Id, from, target)], actor, now, ct);
            }
        }
        else if (priorFails == 0)
        {
            var target = Columns.Implementation(statuses)!;
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.StatusChanged,
                Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, target, ("verdict", CheckVerdicts.Fail), ("playbookId", playbookId))),
                At = now,
            });
            issue.Rank = await ranks.BottomAsync(target.Id, ct);
            issue.StatusId = target.Id;
            issue.ClosedAt = Columns.ClosedAt(from, target, now, issue.ClosedAt);
            SplitRequests.EndForMoveAndRecord(issue, target, actor, now);
            if (NoCode.ClearOnMove(issue, target, statuses, actor, now) is { } cleared)
                issue.Events.Add(cleared);
            foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, target, actor, now, ct))
                issue.Events.Add(ended);
        }
        else
        {
            var previousFindings = await MostRecentVerdictFindingsAsync(issue.Id, ct);

            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.VerdictHeld,
                Payload = JsonSerializer.Serialize(new { verdict = CheckVerdicts.Fail, playbookId }),
                At = now,
            });

            question = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = actor,
                Kind = EfHatchComment.Question,
                Body = $"This check has failed twice in a row with nothing passing in between. " +
                    $"First: \"{previousFindings}\" Second: \"{verdict.Findings}\" - how should {key} proceed?",
                Options = null,
                CreatedAt = now,
            };
            db.Comments.Add(question);

            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.Asked,
                At = now,
            });
        }

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = verdict.Author,
            Kind = EfHatchComment.Verdict,
            Body = verdict.Findings ?? "(no findings)",
            CreatedAt = now,
        });

        verdict.AppliedAt = now;
        issue.UpdatedAt = now;

        if (question is not null)
        {
            await db.SaveChangesAsync(ct);

            if (chatOutbox is not null && links is not null)
            {
                var content = QuestionChatContent.Build(
                    links, question.Id, key, issue.Title, question.Body, null, QuestionLevels.Normalise(question.Level),
                    settle: await QuestionSettleNotes.ReadAsync(db, now, question.Id, ct, actors));
                await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{question.Id}", issue.ProjectId, content, ct);
            }
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// Advances an issue waiting in review whose pull request has merged - one
    /// of two paths (<see cref="LandedWork"/> is the other) that may move work
    /// into a terminal column without the operator pressing it there
    /// themselves, because a merge on the forge <em>is</em> that decision. Uses <see cref="Columns.Advance"/> rather than
    /// <see cref="Columns.Target"/> and carries its own refusals rather than
    /// <see cref="Dispatch.Blocked"/>'s, since <c>Target</c> and <c>Blocked</c>
    /// both exist to keep an unattended pass from shipping anything itself.
    /// </summary>
    /// <remarks>
    /// Takes no claim: like a hop, this is one write and not a session. A
    /// claimed issue still refuses - a session is running on it, and a row must
    /// not move out from under one.
    /// </remarks>
    [HttpPost("{key}/merged")]
    public async Task<ActionResult<IssueDto>> MergedWork(
        string key, PullRequestMergedRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        // Two runners can report one merge at once (the train driver and any
        // runner that sees it on the forge). The issue's StatusId is a
        // concurrency token, so the one that reads second and writes second
        // loses its save whole: nothing written, no changelog task filed.
        // Go round again from a clean tracker - the re-read meets the gate,
        // which answers the loser with its own 409 sentence. A few rounds,
        // not a loop without end: an issue that keeps moving under this
        // request is answered, not chased.
        for (var round = 0; round < MergeRounds; round++)
            if (await MergeOnceAsync(projectKey, number, request, ct) is { } answer)
                return answer;

        return Conflict($"{IssueKey.Format(projectKey, number)} moved while this merge ran, so nothing was written - read it again.");
    }

    /// <summary>How many times <see cref="MergedWork"/> reads the issue afresh after losing a race.</summary>
    private const int MergeRounds = 3;

    /// <summary>
    /// One read, one judgement and one save of a merge. Null when the save
    /// lost its race - the tracker is cleared, nothing was written, and the
    /// caller goes round again. Only that save is caught: a changelog task
    /// filed after it is not a lost merge, and what goes wrong there is
    /// no business of the race.
    /// </summary>
    private async Task<ActionResult<IssueDto>?> MergeOnceAsync(
        string projectKey, int number, PullRequestMergedRequest request, CancellationToken ct)
    {
        var issue = await db.Issues.BoardsOnly().Include(i => i.Project)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);

        var now = time.GetUtcNow();

        // The guards the row and the columns answer alone come first, so a
        // merge refused on them reads nothing more: the claim lineage below
        // reads the whole board, and every runner reports a merge it sees.
        if (MergedGate.RowRefusal(statuses, from, issue.PullRequestUrl, request.Url) is { } early)
            return Conflict(early);

        var claimed = new ClaimGate(claims, now, null, await claims.LineageAsync(db, actors, now, ct));

        // The same guards the queue's train note runs on a read: one function,
        // so the sentence the route answers is the sentence a person was shown.
        if (MergedGate.Refusal(statuses, from, issue.PullRequestUrl, request.Url, () => claimed.Held(issue)) is { } refusal)
            return Conflict(refusal);

        var to = Columns.Closes(statuses, from)!;

        var actor = await caller.ActorNameAsync(ct);
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, to, ("merged", true))),
            At = now,
        });

        // Only the runner that called gh pr merge itself, never one that only
        // saw the merge on the forge or a merge a person clicked - see
        // PullRequestMergedRequest.MadeMerge.
        if (request.MadeMerge == true && _trainActs is not null)
            await _trainActs.RecordAsync(issue.Project!, actor, TrainActKinds.Merged, issue.Id, now, ct);

        // The trunk just moved under every other branch that was checked against it, and the
        // next ticket in a train must not merge from a check older than that.
        await MergedTrunk.MarkBehindAsync(db, issue, request.Url, ct);

        issue.Rank = await ranks.BottomAsync(to.Id, ct);
        issue.StatusId = to.Id;
        issue.ClosedAt = Columns.ClosedAt(from, to, now, issue.ClosedAt);
        SplitRequests.EndForMoveAndRecord(issue, to, actor, now);
        var closedNow = ChangelogTasks.JustClosed(from, to, issue);
        if (NoCode.ClearOnMove(issue, to, statuses, actor, now) is { } cleared)
            issue.Events.Add(cleared);
        foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, to, actor, now, ct))
            issue.Events.Add(ended);
        issue.UpdatedAt = now;

        // The story and every task it carries in with it land in this one save, so the todos waiting on any of them
        // come back together, once.
        var landedHere = new List<(long IssueId, EfHatchStatus? From, EfHatchStatus To)> { (issue.Id, from, to) };

        // A story or bug that shares one pull request takes its waiting tasks with it:
        // their work was pushed to the branch this pull request just merged, and
        // none of them has a pull request of its own to say so. Not done by a
        // person's manual move of the story, which gets the "Closing a subtree"
        // dialog instead - this is the merge's own consequence, so it is the
        // server's. Each task is one event on its own trail, the same status
        // change a merge writes, naming the story.
        if (issue.Type is "story" or "bug")
        {
            var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
            var storyKey = IssueKey.Format(projectKey, number);
            var waitingIds = tree.WaitingUnder(issue.Id, statuses);

            if (waitingIds.Count > 0)
            {
                // Re-read, and re-checked: the tree above was read a moment ago,
                // and a task a person moved, or that gained a pull request of
                // its own, in between is not this merge's to carry.
                var tasks = (await db.Issues.Where(i => waitingIds.Contains(i.Id)).OrderBy(i => i.Rank).ThenBy(i => i.Id).ToListAsync(ct))
                    .Where(i => string.IsNullOrWhiteSpace(i.PullRequestUrl) && Columns.AtOrPastReview(statuses, i.StatusId))
                    .ToList();
                var below = 0;
                foreach (var task in tasks)
                {
                    var taskFrom = statuses.First(s => s.Id == task.StatusId);
                    task.Events.Add(new EfHatchIssueEvent
                    {
                        Actor = actor,
                        Kind = EfHatchIssueEvent.StatusChanged,
                        Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(taskFrom, to, ("merged", true), ("with", storyKey))),
                        At = now,
                    });

                    // Below the story, in the order they were already in; one
                    // save for the story and every task, so a merge is never
                    // reported with only some of them moved.
                    task.Rank = issue.Rank + RankService.Gap * ++below;
                    task.StatusId = to.Id;
                    task.ClosedAt = Columns.ClosedAt(taskFrom, to, now, task.ClosedAt);
                    SplitRequests.EndForMoveAndRecord(task, to, actor, now);
                    if (NoCode.ClearOnMove(task, to, statuses, actor, now) is { } taskCleared)
                        task.Events.Add(taskCleared);
                    foreach (var ended in await Recusals.EndOnMoveAsync(db, task, taskFrom, to, actor, now, ct))
                        task.Events.Add(ended);
                    task.UpdatedAt = now;
                    landedHere.Add((task.Id, taskFrom, to));
                }
            }
        }

        await TodoReturns.StageAsync(db, landedHere, actor, now, ct);

        // Queued with the close, so the message lands or fails with it. The
        // story's waiting tasks that close here are children and post nothing.
        if (closedNow && chat is not null) await chat.QueueClosedAsync([issue], ct);

        // In the same save, so the report that loses the race writes no comment either.
        await StageMembersSectionAsync(issue, request.Body, actor, now, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return null;
        }

        if (closedNow) await ChangelogTasks.FileForAsync(db, actors, ranks, time, [issue], ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// Adds the comment that keeps what members will see: the pull request's
    /// <see cref="MembersSection"/>, unless the issue's description, its
    /// Specification or one of its comments already holds all of it. Only the
    /// issue that records the pull request gets it, not the tasks it carries.
    /// </summary>
    private async Task StageMembersSectionAsync(
        EfHatchIssue issue, string? body, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (MembersSection.Read(body) is not { } section) return;
        if (MembersSection.IsIn(section, issue.Description) || MembersSection.IsIn(section, issue.Specification)) return;

        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.IssueId == issue.Id).Select(c => c.Body).ToListAsync(ct);
        if (comments.Any(c => MembersSection.IsIn(section, c))) return;

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = actor,
            Body = $"What members will see, as merged in {issue.PullRequestUrl!.Trim()}:\n\n{MembersSection.Cut(section)}",
            CreatedAt = now,
        });
    }

    /// <summary>
    /// Carries an issue in the merge column back to the review column, for a
    /// branch <see cref="MergeWork.Judge"/> reads as a conflict or a failed
    /// build - work the merge column itself cannot do anything about, since
    /// no agent runs there (see <see cref="MergeWork"/>'s own remark).
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="MergedWork"/>, this takes no verdict from its
    /// caller: it reads the issue's own stored checks and judges them itself,
    /// and acts only where that judgement is <see cref="WorkKinds.Pushback"/>.
    /// There is no sha to hand the forge the way a merge has one to compare,
    /// so the judgement is the whole guard against a stale poll.
    ///
    /// <para>Takes no claim, and refuses a claimed issue the same way
    /// <see cref="MergedWork"/> does - a session running on the row must not
    /// have it moved out from under it. No WIP gate: the issue is already on
    /// the board, and holding it in a column nothing protects a limit on
    /// leaves it stuck and silent.</para>
    /// </remarks>
    [HttpPost("{key}/pushback")]
    public async Task<ActionResult<IssueDto>> PushbackWork(
        string key, PullRequestPushbackRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .Include(i => i.Contribution)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);

        if (!from.MergesPullRequest)
            return Conflict(
                $"\"{from.Name}\" does not merge the pull request - a pushback only matters to the merge column");

        var recorded = issue.PullRequestUrl?.Trim();
        if (string.IsNullOrEmpty(recorded))
            return Conflict("no pull request is recorded on this issue, so there is nothing for a pushback to confirm");

        var url = request.Url?.Trim() ?? "";
        if (!string.Equals(url, recorded, StringComparison.Ordinal))
            return Conflict($"\"{url}\" is not the pull request recorded on this issue");

        var review = Columns.AwaitingReview(statuses);
        if (review is null)
            return Conflict("there is no review column on this board, so there is nowhere for this to go back to");
        if (review.Id == from.Id)
            return Conflict(
                $"\"{from.Name}\" is the merge column and the review column at once, so there is nowhere to send this back to");

        if (await PausedAsync(issue, statuses, ct) is { } paused) return Conflict(paused);
        if (issue.SplitAskedAt is not null)
            return Conflict(SplitRequests.NothingElseMoves(IssueKey.Format(issue.Project!.Key, issue.Number)));

        var now = time.GetUtcNow();
        var merges = (await _dispatch.MergeChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []);
        var builds = (await _dispatch.BuildChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []);
        var judgement = MergeWork.Judge(
            issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(),
            merges, builds, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, now, review.Name,
            pullRequestHeadSince: issue.PullRequestHeadSince, recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
            outages: await TrunkOutages.OpenFixesAsync(db, actors, ct), issueKey: IssueKey.Format(issue.Project!.Key, issue.Number));

        if (judgement.Kind != WorkKinds.Pushback) return Conflict(judgement.Sentence);

        var claimed = new ClaimGate(claims, now, null, await claims.LineageAsync(db, actors, now, ct));
        if (claimed.Held(issue) is { } holder) return Conflict(holder);

        var actor = await caller.ActorNameAsync(ct);
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, review, ("pushback", true))),
            At = now,
        });

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = actor,
            Body = $"{char.ToUpper(judgement.Sentence[0])}{judgement.Sentence[1..]}.",
            CreatedAt = now,
        });

        if (_trainActs is not null)
            await _trainActs.RecordAsync(issue.Project!, actor, TrainActKinds.PushedBack, issue.Id, now, ct);

        issue.Rank = await ranks.BottomAsync(review.Id, ct);
        issue.StatusId = review.Id;
        issue.ClosedAt = Columns.ClosedAt(from, review, now, issue.ClosedAt);
        SplitRequests.EndForMoveAndRecord(issue, review, actor, now);
        if (NoCode.ClearOnMove(issue, review, statuses, actor, now) is { } cleared)
            issue.Events.Add(cleared);
        foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, review, actor, now, ct))
            issue.Events.Add(ended);
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// Declares a ticket whose pull request has nothing to merge finished with
    /// no code: an open one that changes no files, or one closed unmerged whose
    /// branch adds nothing to the trunk. The pull request stays recorded, and the close hop carries the
    /// ticket as it does any declared one. A ticket in the merge column goes
    /// back to the review column in the same save, since nothing there is left
    /// to merge and the close hop only reads the review column.
    /// </summary>
    /// <remarks>
    /// The board cannot see the forge, so "open, and no changed files" or
    /// "closed unmerged" (<see cref="PullRequestEmptiedRequest.Closed"/>, which
    /// changes only the recorded reason) is the runner's word. Everything the board can see has to agree with it: every
    /// bound repository's merge check reads <see cref="MergeVerdicts.None"/>,
    /// and the one branch among them stands at the head the runner read. Two
    /// named branches may mean code that merged in another repository, so that
    /// is refused.
    ///
    /// <para>Takes no claim and posts no comment. A second call for a ticket
    /// already declared judges the same refusals and then writes nothing.</para>
    /// </remarks>
    [HttpPost("{key}/emptied")]
    public async Task<ActionResult<IssueDto>> EmptiedWork(
        string key, PullRequestEmptiedRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .Include(i => i.Contribution)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);

        var review = Columns.AwaitingReview(statuses);
        if (review is null)
            return Conflict("there is no review column on this board, so there is nowhere for this to finish");
        if (from.Id != review.Id && !from.MergesPullRequest)
            return Conflict(
                $"\"{from.Name}\" is neither the review column nor the merge column - an empty pull request only matters there");
        if (issue.Project!.Landing == Landings.Trunk)
            return Conflict("this project lands on the trunk, so there is no pull request to read as empty");

        var recorded = issue.PullRequestUrl?.Trim();
        if (string.IsNullOrEmpty(recorded))
            return Conflict("no pull request is recorded on this issue, so there is nothing to read as empty");

        var url = request.Url?.Trim() ?? "";
        if (!string.Equals(url, recorded, StringComparison.Ordinal))
            return Conflict($"\"{url}\" is not the pull request recorded on this issue");

        if (RecordedBranches.SamePullRequest(recorded, issue.Contribution?.PullRequestUrl))
            return Conflict("this pull request came in as a contribution, so a person decides what an empty one means");

        var bound = issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList();
        var merges = (await _dispatch.MergeChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []);
        if (bound.FirstOrDefault(r => merges.All(m => m.Canonical != r.Canonical)) is { } unchecked_)
            return Conflict($"no runner has checked {unchecked_.Canonical} for this issue's branch yet");

        var counted = ReviewWork.Counted(bound, merges);
        if (counted.FirstOrDefault(m => m.Verdict != MergeVerdicts.None) is { } holding)
            return Conflict(
                $"the merge check on {holding.Canonical} reads {holding.Verdict}, so the branch is not already in the trunk");

        var named = counted.Where(m => m.Branch is { Length: > 0 }).ToList();
        if (named.Count != 1)
            return Conflict(named.Count == 0
                ? "no merge check names a branch, so there is nothing to show the work is already in the trunk"
                : $"{named.Count} repositories have a branch for this issue, and one of them may hold code that merged elsewhere");

        var branch = named[0];
        var head = request.HeadSha?.Trim() ?? "";
        if (!string.Equals(branch.BranchSha, head, StringComparison.Ordinal))
            return Conflict($"\"{head}\" is not where the merge check read {branch.Branch} - read it again");

        // One tree for every gate below, as HopWork builds it.
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, tree);
        var gate = await DependencyGate.ForAsync(db, actors, statuses, ct, tree);

        if (family.OpenChildren(issue.Id).Count > 0)
            return Conflict("this issue has children that are not done, so it has not finished");
        if (gate.WaitingOn(issue.Id, statuses) is { } storyKey)
            return Conflict($"this task's work is on {storyKey}'s branch, and it waits for that pull request");

        var now = time.GetUtcNow();
        var claimed = new ClaimGate(claims, now, null, await claims.LineageAsync(db, actors, now, ct, tree));
        if (claimed.Held(issue) is { } holder) return Conflict(holder);

        var letGo = await LetGo.ForIssueAsync(db, issue.Id, ct);
        if (Dispatch.StalledFold(issue.Held, issue.StalledAt, issue.StalledWhy, letGo,
                claims.StallResumeSeconds, claims.StallResumeLimit, now) is { } stalled)
            return Conflict(stalled.Sentence);
        if (gate.ProjectLevel(issue.Id) == ProjectPriorities.Paused)
            return Conflict($"project {issue.Project!.Key} is paused - a person set it aside");
        if (gate.Effective(issue.Id).Level == PriorityLevels.Paused)
            return Conflict("this issue is paused - a person set it aside");
        if (gate.EffectiveHumanWork(issue.Id).Human)
            return Conflict("this issue is human work, so a person says when it is finished");
        if (issue.SplitAskedAt is not null)
            return Conflict(SplitRequests.NothingElseMoves(IssueKey.Format(issue.Project!.Key, issue.Number)));
        if (gate.EffectiveQuestion(issue.Id) is not null)
            return Conflict("a question on this issue or above it is still open");

        if (NoCode.Declared(issue))
            return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);

        var actor = await caller.ActorNameAsync(ct);

        if (from.Id != review.Id)
        {
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.StatusChanged,
                Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, review, ("emptied", true))),
                At = now,
            });

            issue.Rank = await ranks.BottomAsync(review.Id, ct);
            issue.StatusId = review.Id;
            issue.ClosedAt = Columns.ClosedAt(from, review, now, issue.ClosedAt);
            SplitRequests.EndForMoveAndRecord(issue, review, actor, now);
            foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, review, actor, now, ct))
                issue.Events.Add(ended);
        }

        issue.Events.Add(NoCode.Declare(
            issue, NoCode.EmptiedReason(recorded, branch.Branch!, branch.Trunk, request.Closed), recorded, actor, now));
        await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// The pause's sentence where a person has parked <paramref name="issue"/>, else
    /// null. Asked of the issue and its ancestors alone.
    /// </summary>
    private async Task<string?> PausedAsync(EfHatchIssue issue, List<EfHatchStatus> statuses, CancellationToken ct)
    {
        var chains = await AncestorChains.ForAsync(db, actors, [issue.Id], statuses, ct);
        return Dispatch.PausedFold(issue.Project!.Key, chains.ProjectLevel(issue.Id), chains.Effective(issue.Id))?.Sentence;
    }

    /// <summary>
    /// The trunk-landing counterpart of <see cref="MergedWork"/>: a path into a
    /// terminal column without the operator pressing it, because the owner's
    /// choice to land on the trunk, judged landed and green, <em>is</em> the
    /// decision to ship. Carries a trunk-landing issue with no pull request
    /// from the review column to the terminal column after it, only where
    /// <see cref="LandingWork.Judge"/> reads <see cref="WorkKinds.Land"/>.
    /// </summary>
    /// <remarks>
    /// Takes no body and trusts nothing from its caller: the landings and
    /// trunk builds are read again here and judged at the moment of the call,
    /// so a stale poll cannot land what the board no longer reads as landed.
    ///
    /// <para>Takes no claim, and refuses a claimed issue the same way
    /// <see cref="MergedWork"/> does. No WIP gate, and none of
    /// <see cref="MergedWork"/>'s carry of a story's waiting tasks - that is
    /// for a pull request several of them share, and a landing has none.</para>
    /// </remarks>
    [HttpPost("{key}/landed")]
    public async Task<ActionResult<IssueDto>> LandedWork(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);

        if (Columns.AwaitingReview(statuses)?.Id != from.Id)
            return Conflict(
                $"\"{from.Name}\" is not the review column - a landing only advances a ticket waiting there");

        if (!LandingWork.Applies(issue))
            return Conflict(issue.Project!.Landing != Landings.Trunk
                ? "this project lands by pull request, so there is no landing to confirm"
                : "a pull request is recorded on this issue, so it lands by merge and not by landing");

        var to = Columns.Closes(statuses, from);
        if (to is null)
            return Conflict($"there is no terminal column after \"{from.Name}\", so there is nowhere for this to go");
        if (await PausedAsync(issue, statuses, ct) is { } paused) return Conflict(paused);

        var now = time.GetUtcNow();
        var repositories = issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList();
        var landings = (await _dispatch.LandingsAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, []);
        var trunkBuilds = await _dispatch.TrunkBuildsAsync(landings.Select(l => l.Canonical), ct);
        var judgement = LandingWork.Judge(repositories, landings, trunkBuilds, issue.Project.ChecksRequired, now);

        if (judgement.Kind != WorkKinds.Land) return Conflict(judgement.Sentence);

        var claimed = new ClaimGate(claims, now, null, await claims.LineageAsync(db, actors, now, ct));
        if (claimed.Held(issue) is { } holder) return Conflict(holder);

        var actor = await caller.ActorNameAsync(ct);
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, to, ("landed", true))),
            At = now,
        });

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = actor,
            Body = LandingWork.Comment(repositories, landings, trunkBuilds),
            CreatedAt = now,
        });

        if (_trainActs is not null)
            await _trainActs.RecordAsync(issue.Project, actor, TrainActKinds.Landed, issue.Id, now, ct);

        issue.Rank = await ranks.BottomAsync(to.Id, ct);
        issue.StatusId = to.Id;
        issue.ClosedAt = Columns.ClosedAt(from, to, now, issue.ClosedAt);
        SplitRequests.EndForMoveAndRecord(issue, to, actor, now);
        var closedNow = ChangelogTasks.JustClosed(from, to, issue);
        if (NoCode.ClearOnMove(issue, to, statuses, actor, now) is { } cleared)
            issue.Events.Add(cleared);
        foreach (var ended in await Recusals.EndOnMoveAsync(db, issue, from, to, actor, now, ct))
            issue.Events.Add(ended);
        issue.UpdatedAt = now;
        await TodoReturns.StageAsync(db, [(issue.Id, from, to)], actor, now, ct);
        if (closedNow && chat is not null) await chat.QueueClosedAsync([issue], ct);
        await db.SaveChangesAsync(ct);
        if (closedNow) await ChangelogTasks.FileForAsync(db, actors, ranks, time, [issue], ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// A runner reporting that the pull request recorded on an issue closed
    /// without merging. Unlike <see cref="MergedWork"/> this does not move the
    /// issue - a closed pull request is not a decision the forge made for the
    /// board, only a fact for a person to act on - so it only records when the
    /// close was first read.
    /// A done column takes it too: the runner closes an empty pull request left
    /// open on a finished ticket, and this takes the ticket off
    /// <see cref="GetFinishedPullRequests"/>.
    /// </summary>
    /// <remarks>
    /// Takes no claim, and deliberately does not mirror <see cref="MergedWork"/>
    /// on that point: a merge-column row is never claimed in practice - no
    /// agent runs there, see <see cref="MergeWork"/>'s own remark - and this
    /// route never moves the issue, so nothing it writes needs to wait for a
    /// session to end.
    /// </remarks>
    [HttpPost("{key}/closed")]
    public async Task<ActionResult<IssueDto>> ClosedWork(
        string key, PullRequestClosedRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.BoardsOnly().Include(i => i.Project)
            .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var statuses = await _dispatch.OrderedStatusesAsync(ct);
        var from = statuses.First(s => s.Id == issue.StatusId);

        if (!from.MergesPullRequest && !from.IsTerminal)
            return Conflict(
                $"\"{from.Name}\" neither merges the pull request nor finishes the ticket - a closed pull request only matters to the merge column and the done columns");

        var recorded = issue.PullRequestUrl?.Trim();
        if (string.IsNullOrEmpty(recorded))
            return Conflict("no pull request is recorded on this issue, so there is nothing for a close to confirm");

        var url = request.Url?.Trim() ?? "";
        if (!string.Equals(url, recorded, StringComparison.Ordinal))
            return Conflict($"\"{url}\" is not the pull request recorded on this issue");

        if (issue.PullRequestClosedAt is null)
        {
            var now = time.GetUtcNow();
            var actor = await caller.ActorNameAsync(ct);
            issue.PullRequestClosedAt = now;
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.PullRequestClosed,
                At = now,
            });
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    // ---- Resolution ----

    /// <summary>
    /// The column an ambition is shaped in, read only where its last pass did
    /// nothing - the one sentence that names it.
    /// </summary>
    private async Task<EfHatchStatus?> IdleShapingColumnAsync(
        EfHatchIssue issue, FamilyGate family, List<EfHatchStatus> statuses, CancellationToken ct) =>
        family.IdlePass(issue.Id, issue.WipLimit, statuses) is null
            ? null
            : await _dispatch.ShapingColumnAsync(issue.Project!, statuses, ct);

    /// <summary>
    /// Whether an ambition standing in the implementation column is aimed at a
    /// question beneath it or a change to work out, as the scan reads it: such an
    /// ambition is answered, never sent back, whatever its last pass did. Reads
    /// the same candidates and the same matching rows the scan does.
    /// </summary>
    private async Task<bool> AimedAtQuestionOrChangeAsync(
        EfHatchIssue issue, EfHatchStatus from, FamilyGate family, DependencyGate gate,
        List<EfHatchStatus> statuses, CancellationToken ct)
    {
        if (!Dispatch.PassStands(issue, from, Columns.Implementation(statuses))) return false;

        var hasChildren = family.Children(issue.Id).Count > 0;
        if ((await WorkOutChanges.ForAsync(db, family, statuses, [issue.Id], ct)).ContainsKey(issue.Id)
            && await _dispatch.MatchWorkingOutAsync(from.Id, issue.Type, hasChildren, issue.ProjectId, ct) is { Playbook: not null })
            return true;

        return (await AnswerQuestions.ForAsync(db, gate, [issue.Id], ct)).ContainsKey(issue.Id)
            && await _dispatch.MatchAnsweringAsync(from.Id, issue.Type, hasChildren, issue.ProjectId, ct) is { Playbook: not null };
    }

    /// <summary>
    /// One issue, rendered as a dispatch: the playbook, the children and the
    /// questions the spawned session is handed, on top of the same refusal the
    /// scan computed.
    /// </summary>
    /// <param name="loop">
    /// The pass this issue came out of, or null for an issue somebody named.
    /// Passed straight through to <see cref="Dispatch.Blocked"/> so that a row
    /// the scan called clear cannot come back blocked here.
    /// </param>
    /// <param name="pace">
    /// The scan's own pace judgements - economy's and low's, off the one
    /// reading - or null where nothing in it needed either. The same guarantee
    /// as <paramref name="loop"/>: a row the scan called clear on pace cannot
    /// come back blocked here.
    /// </param>
    /// <param name="gate">
    /// The unmet dependencies, for the same reason and with the same guarantee:
    /// the scan's own, so a row it called clear cannot come back blocked here.
    /// </param>
    /// <param name="family">
    /// Every issue's children and which are open, with the same guarantee: the
    /// scan's own, so a row it called clear cannot come back blocked here.
    /// </param>
    /// <param name="claimed">
    /// Who holds what, and what this caller holds. Not the loop's policy: a
    /// claim is a fact about the issue, so an issue somebody named by hand is
    /// refused too.
    /// </param>
    /// <param name="wip">
    /// How full the WIP section is, or null where the board has never turned it
    /// on. A fact about the board, not the loop's policy: an issue somebody
    /// named by hand is refused by a full section too.
    /// </param>
    /// <param name="epics">
    /// This issue's own parent's epic limit, if it has one - see
    /// <see cref="Wip.EpicsAsync"/>. The same guarantee as <paramref name="wip"/>:
    /// a fact about the board, so an issue somebody named by hand is held by
    /// its epic's limit too.
    /// </param>
    /// <param name="tags">
    /// What the caller's runner advertises - see <see cref="TagDeclaration"/>.
    /// The scan's own for a loop's dispatch, so a row it called clear on tags
    /// cannot come back blocked here; a caller's own declaration for a named
    /// dispatch.
    /// </param>
    /// <param name="models">
    /// What the caller's runner offers - see <see cref="ModelDeclaration"/>.
    /// The scan's own for a loop's dispatch, for the same reason as
    /// <paramref name="tags"/>.
    /// </param>
    /// <param name="has">
    /// What the caller's runner has - see <see cref="HasDeclaration"/>. The
    /// scan's own for a loop's dispatch, for the same reason as
    /// <paramref name="tags"/>.
    /// </param>
    /// <param name="asking">
    /// The caller's own runner name, for <see cref="Dispatch.OmissionFold"/> -
    /// the same name the scan folded on, so a row it called clear on omission
    /// cannot come back blocked here. Null folds nothing.
    /// </param>
    /// <param name="runnerRefusal">
    /// The models the caller's runner refuses, see <see cref="Dispatch.RefusalFold"/>
    /// - the scan's own for a loop's dispatch, the named runner's or the
    /// calling key's for a named one. Null folds nothing.
    /// </param>
    private async Task<WorkDto> ResolveAsync(
        EfHatchIssue issue, List<EfHatchStatus> statuses, LoopScope? loop, PaceReadings? pace, DependencyGate gate,
        FamilyGate family, ClaimGate claimed, RepositoryDeclaration repos, WipSection? wip,
        IReadOnlyDictionary<long, EpicLimit> epics, TagDeclaration tags, ModelDeclaration models, HasDeclaration has, RunnerAsking? asking,
        RunnerRefusal? runnerRefusal, SigningDeclaration signing, ForgeDeclaration forge, CancellationToken ct,
        bool askPeers = false, bool readsSpecification = false, bool cannotSplit = false)
    {
        var from = statuses.First(s => s.Id == issue.StatusId);

        var ambition = await AmbitionAsync(issue, ct);

        var children = await db.Issues.Where(i => i.ParentId == issue.Id)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                ProjectKey = i.Project!.Key,
                i.Number, i.Type, i.Title, i.StatusId, i.Rank,
                i.ReadyAt, i.ReadyAtHasTime, i.DueAt, i.DueAtHasTime,
                i.AssigneePersonId, i.AssigneeApiKeyId, i.Priority, i.PreApproval, i.LocalModel,
                i.StalledAt, i.StalledWhy, i.Held, i.PullRequestUrl,
                i.PullRequestRecordedBy, i.PullRequestRecordedByKind,
                i.ClosedAt, i.NoCode, i.CreatedBy, i.CreatedAt, i.Category,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        // What the caller is told about each child's links: the gate's tree is
        // read whole, so the reader's scope is laid over it here.
        var reader = gate.ForReader(await PriorityTree.VisibleIdsAsync(db, ct));

        // Whether each open human child is ready, on the caller's day. A paused one says why, so
        // those children alone are read for a pause.
        var offsetMinutes = loop?.OffsetMinutes ?? 0;
        var today = Dispatch.DayNumber(claimed.Now, offsetMinutes);
        var openHuman = children
            .Where(c => statuses.FirstOrDefault(s => s.Id == c.StatusId) is { } column
                && HumanWorkStates.IsOpen(reader, c.Id, column))
            .ToList();
        var parked = openHuman.Count == 0
            ? []
            : await ParkedRead.ForAsync(
                db, actors, reader, statuses,
                openHuman.Select(c => new ParkedRead.Subject(c.Id, c.StatusId, c.CreatedAt)), ct);
        var openHumanIds = openHuman.Select(c => c.Id).ToHashSet();

        var childCards = new List<IssueCardDto>(children.Count);
        foreach (var c in children)
        {
            var (effective, effectiveFrom) = gate.Effective(c.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = gate.EffectivePreApproval(c.Id);
            var passedOver = gate.PassedOver(c.Id);
            var disclosed = reader.Disclose(c.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = gate.EffectiveLocalModel(c.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = gate.HumanWorkNames(c.Id);
            var (onePr, onePrOwn, onePrFrom) = gate.EffectiveOnePr(c.Id);
            var parkedShown = ParkedRead.Shown(parked.GetValueOrDefault(c.Id), disclosed);
            var humanWorkState = openHumanIds.Contains(c.Id)
                ? HumanWorkStates.Shown(HumanWorkStates.Read(
                    gate, c.Id, c.ReadyAt, c.ReadyAtHasTime, parked.ContainsKey(c.Id), today, offsetMinutes), disclosed)
                : null;
            childCards.Add(new IssueCardDto(
                IssueKey.Format(c.ProjectKey, c.Number),
                c.ProjectKey,
                c.Type,
                c.Title,
                c.StatusId,
                c.Rank,
                IssueKey.Format(issue.Project!.Key, issue.Number),
                IssueMoment.Format(c.ReadyAt, c.ReadyAtHasTime),
                IssueMoment.Format(c.DueAt, c.DueAtHasTime),
                Assignee: await IssueProjection.ToAssigneeAsync(actors, c.AssigneePersonId, c.AssigneeApiKeyId, ct),
                Claim: claims.Project(c.Claim, claimed.Now),
                Expedited: effective >= PriorityLevels.Expedited,
                Express: effectivePreApproval >= PreApprovalLevels.Express,
                Priority: PriorityLevels.Name(effective),
                PriorityOwn: PriorityLevels.OwnName(c.Priority),
                PriorityFrom: disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                PreApproval: PreApprovalLevels.Name(effectivePreApproval),
                PreApprovalOwn: PreApprovalLevels.OwnName(c.PreApproval),
                PreApprovalFrom: disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, gate.PullPassedOver(c.Id)),
                PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                LocalModelOwn: LocalModelLevels.Name(c.LocalModel),
                LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                HumanWork: humanWork,
                HumanWorkOwn: humanWorkOwn,
                HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                StalledAt: c.StalledAt,
                StalledWhy: c.StalledWhy,
                Held: c.Held,
                PullRequestUrl: c.PullRequestUrl,
                PullRequestRecordedBy: c.PullRequestRecordedBy,
                PullRequestRecordedByKind: c.PullRequestRecordedByKind,
                OnePr: onePr,
                OnePrOwn: onePrOwn,
                OnePrFrom: disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                ClosedAt: c.ClosedAt,
                NoCode: c.NoCode,
                CreatedBy: c.CreatedBy,
                Category: Categories.Name(c.Category),
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                HasChildren: reader.HasChildren(c.Id),
                FromBeyondScope: disclosed.FromBeyondScope,
                Parked: parkedShown,
                HumanWorkState: humanWorkState));
        }

        // What runners reported about the branch, for an issue in review: the
        // fold and the kind are decided from the same two lists, in one place.
        var review = Columns.AwaitingReview(statuses);
        var inReview = from.Id == review?.Id;
        IReadOnlyList<EfHatchMergeCheck> merged = inReview
            ? (await _dispatch.MergeChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, [])
            : [];
        IReadOnlyList<EfHatchBuildCheck> built = inReview
            ? (await _dispatch.BuildChecksAsync([issue.Id], ct)).GetValueOrDefault(issue.Id, [])
            : [];

        var trunkOutages = await _dispatch.OutagesAsync([built], ct);
        var route = await RouteAsync(issue, from, statuses, merged, built, children.Count > 0, ct, trunkOutages);
        var to = route.To;
        var match = route.Match;
        var playbook = match?.Playbook;

        // A draft ambition is briefed by the row that shapes it or by none - never by
        // an unflagged row, whatever its types. The same rule the scan applies, from
        // the same finder, so `hatch work <key>` agrees with the queue.
        (match, var shaping) = await _dispatch.SettleDraftAsync(match, issue, from, to, statuses, children.Count > 0, ct);

        // A marked issue not yet designed, standing in the design column, is briefed by
        // the row that designs - after the draft row, the order the scan applies.
        // Read only for an issue that is marked and undesigned: every other issue pays no statement.
        var designingColumn = Dispatch.DesignPending(issue, from, statuses)
            ? await _dispatch.DesigningColumnAsync(issue.Project!, statuses, ct)
            : null;
        var designStands = Dispatch.DesignStands(issue, from, statuses, designingColumn);
        (match, _) = await _dispatch.SettleDesignAsync(match, issue, from, to, statuses, children.Count > 0, designingColumn, ct);
        playbook = match?.Playbook;

        // An ambition with a change that qualifies is aimed at the row that works it
        // out, ahead of a question and ahead of its pass - the same rule the scan
        // applies, from the same finder.
        //
        // An ambition with a qualifying question beneath it is aimed at its answering
        // row instead of its pass - the same rule the scan applies, from the same
        // finder, so the queue never promises what this does not hand out. A board
        // with no such row leaves the pass as it was.
        WorkOutChanges.Candidate? changing = null;
        if (Dispatch.PassStands(issue, from, Columns.Implementation(statuses))
            && (await WorkOutChanges.ForAsync(db, family, statuses, [issue.Id], ct)).TryGetValue(issue.Id, out var changed)
            && await _dispatch.MatchWorkingOutAsync(from.Id, issue.Type, children.Count > 0, issue.ProjectId, ct) is { Playbook: not null } workingOutMatch)
        {
            changing = changed;
            match = workingOutMatch;
            playbook = workingOutMatch.Playbook;
        }

        AnswerQuestions.Candidate? answering = null;
        if (changing is null && Dispatch.PassStands(issue, from, Columns.Implementation(statuses))
            && (await AnswerQuestions.ForAsync(db, gate, [issue.Id], ct)).TryGetValue(issue.Id, out var asked)
            && await _dispatch.MatchAnsweringAsync(from.Id, issue.Type, children.Count > 0, issue.ProjectId, ct) is { Playbook: not null } answeringMatch)
        {
            answering = asked;
            match = answeringMatch;
            playbook = answeringMatch.Playbook;
        }

        // A ticket marked to be split takes the row that splits, ahead of every row above, and goes nowhere: the
        // session runs in the column the ticket stands in. Read only for a marked one.
        var marked = issue.SplitAskedAt is not null;
        string? splitQuestion = null;
        if (marked)
        {
            match = await _dispatch.MatchSplittingAsync(issue.Project!, issue.Type, ct);
            playbook = match.Playbook;
            (shaping, answering, changing) = (false, null, null);
            if (issue.SplitAskedQuestionId is { } questionId)
                splitQuestion = (await SplitRequests.TextsAsync(db, [questionId], ct)).GetValueOrDefault(questionId);
        }

        // Both halves in one read: the open ones decide whether an agent is
        // dispatched at all, and the answered ones are what it is dispatched
        // knowing.
        var questions = await Questions.ForIssueAsync(db, issue.Id, ct, time, actors);
        var buildPast = await BuildPastAsync(issue, ct);

        // The split line is the issue page's alone, so a dispatch does not pay for it (HA-4145).
        var issueDto = await IssueProjection.ToDtoAsync(
            db, actors, issue, claims, claimed.Now, ct, offsetMinutes, splitLineage: false);

        // A runner that does not declare it reads the Specification asks for
        // the brief by `description` alone, so where the issue has a
        // Specification that is what it is handed there, with its writer, so
        // the one DTO never names a person over a key's words. The Specification
        // field stays as it is. The queue, `show` and the hop carry no brief.
        if (!readsSpecification && !string.IsNullOrWhiteSpace(issueDto.Specification))
            issueDto = issueDto with
            {
                Description = issueDto.Specification,
                DescriptionWrittenBy = issueDto.SpecificationWrittenBy,
                DescriptionWrittenByKind = issueDto.SpecificationWrittenByKind,
            };

        var landing = inReview && (await _dispatch.LandedAsync([issue], claimed.Now, ct)).TryGetValue(issue.Id, out var landed)
            ? landed
            : (MergeWork.Judgement?)null;

        var repositories = issue.Project!.Repositories
            .OrderBy(r => r.SortOrder)
            .Select((r, i) => new WorkRepositoryDto(r.Remote, r.Canonical, r.BaseBranch, i == 0, repos.Match(r.Canonical)))
            .ToList();

        // Every failing trunk the project's repositories hold, read on a hop too like the known
        // failures, and before the model below: which one this issue fixes decides what it runs on.
        var outages = await OutagesAsync(issue, issueDto.Key, ct);

        var hopParent = family.ParentOf(issue.Id);
        var implementationStatus = Columns.Implementation(statuses);
        var sendBackStreak = implementationStatus is { } implementation
            ? await SendBackStreak.ForIssueAsync(db, issue.Id, implementation.Name, claims.StallResumeLimit, ct)
            : 0;
        var lastCheckFindings = issue.StatusId == implementationStatus?.Id
            && await LastVerdict.ForIssueAsync(db, issue.Id, ct)
                ? await MostRecentVerdictFindingsAsync(issue.Id, ct)
                : null;
        var (branchKey, branchTitle) = await BranchOfAsync(issue, gate, ct);
        // The column a pass that did nothing sends its ambition back to, handed to HopKind
        // only where the ambition is not aimed at a question or a change - as the scan does.
        var idleShaping = await IdleShapingColumnAsync(issue, family, statuses, ct);
        var fixOutages = await TrunkOutages.OpenFixesAsync(db, actors, ct);
        var hopKind = to is null || marked ? null : Dispatch.HopKind(issue, from, to, family, statuses, wip, hopParent, playbook, sendBackStreak, claims.StallResumeLimit, gate.EffectivePreApproval(issue.Id).Level, merged, built, claimed.Now,
            await _dispatch.ImplementationPlaybookAsync(statuses, from, issue, family, ct),
            answering is not null || changing is not null ? null : idleShaping,
            designing: designStands, fixOutages: fixOutages);
        var hop = hopKind is not null;
        var rowTo = marked ? from
            : hopKind == HopKinds.Approve ? Columns.Advance(statuses, from)
            : hopKind == HopKinds.Close ? Columns.Closes(statuses, from)
            : hopKind == HopKinds.SendBack && issue.Type == "ambition" ? idleShaping
            : to;
        var letGo = await LetGo.ForIssueAsync(db, issue.Id, ct);
        // The trail, read once for the send-back and for what a split took away.
        var trail = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.Kind, e.Payload, e.At })
            .ToListAsync(ct);
        var sentBack = SentBack.From(trail.Select(e => (e.Kind, e.Payload)));
        var requirement = has.Judged ? await _dispatch.DependencyRequirementAsync(issue.Project!, ct) : null;
        var drivers = keys is not null
            ? await runners.ProjectDriversAsync(db, keys, claimed.Now, ct)
            : (IReadOnlyDictionary<int, (string Name, DateTimeOffset LastSeenAt)>)new Dictionary<int, (string Name, DateTimeOffset LastSeenAt)>();
        var driver = drivers.TryGetValue(issue.ProjectId, out var d) ? d : ((string Name, DateTimeOffset LastSeenAt)?)null;
        var localModelLevel = gate.EffectiveLocalModel(issue.Id).Level;

        // A named dispatch runs no scan, so the free-runner question the scan asks
        // of a preferring ticket is asked here. A pass has asked it already.
        // A split is no fix of the trunk, and is never left for a peer: none can be judged for it.
        var fixesTrunk = !marked && Dispatch.FixesTrunk(issue, fixOutages);
        var leftFor = askPeers && !hop && !marked && asking is not null
            ? await _dispatch.LeftForLocalAsync(ScanCaller.Next, issue, playbook, localModelLevel, models, asking, fixesTrunk, ct)
            : null;
        var blocked = Dispatch.Blocked(
            issue, from, rowTo, playbook, letGo, sendBackStreak, loop, pace, gate, family, claimed, implementationStatus,
            await IssueProjection.ToAssigneeAsync(actors, issue.AssigneePersonId, issue.AssigneeApiKeyId, ct),
            repos, merged, built, hopKind, statuses, wip, epics, driver: driver, landing: landing, tags: tags, asking: asking, models: models,
            has: has, requirement: requirement, refusal: runnerRefusal, leftFor: leftFor, answering: answering is not null || changing is not null,
            signing: signing, forge: forge, shaping: idleShaping,
            designMissing: Dispatch.DesignPending(issue, from, statuses) && designingColumn is null,
            trunks: trunkOutages, fixOutages: fixOutages, split: (splitQuestion, cannotSplit));

        // The same deferral the scan makes, asked here for a named dispatch: a
        // row left for a runner marked preferred that is free to take it.
        if (blocked is null && askPeers && !hop && !marked && asking is not null
            && await _dispatch.LeftForPreferredAsync(ScanCaller.Next, issue, asking, ct) is { } first)
            blocked = ModelFamilies.LeftForPreferred(IssueKey.Format(issue.Project!.Key, issue.Number), from.Name, first);

        var hopped = hop && blocked is null;
        var kind = marked ? WorkKinds.Split : Dispatch.KindOf(issue, from, rowTo, merged, built, claimed.Now, landing, Dispatch.IsPass(issue, from, rowTo, implementationStatus), answering is not null, changing is not null, trunkOutages, fixOutages);
        var asksReleaseNote = issue.ParentId is null && EfHatchIssue.InChangelog(issue.Type) && !hopped && kind == WorkKinds.Advance
            && rowTo is not null && rowTo.Id == review?.Id;
        var verifies = issue.Type == "epic" && children.Count > 0 && !hopped && kind == WorkKinds.Advance
            && rowTo is not null && rowTo.Id == review?.Id;
        var serving = verifies ? await ServingAsync(issue, ct) : null;
        // The area and level a climb filed the issue for. Not on a hop: no session is spawned for one.
        var climb = !hopped && issueDto.ClimbLevel is { } climbLevel
            ? await IssueClimbLevels.ForWorkAsync(db, climbLevel, issue.ProjectId, ct)
            : null;
        var releaseNoteFor = await ReleaseNoteForAsync(issue.Id, ct);
        var offersNoCode = rowTo is null ? (bool?)null : rowTo.IsTerminal || rowTo.IsDeferred || Columns.AtOrPastReview(statuses, rowTo.Id);

        int? nextBriefLimit = null;
        if (kind == WorkKinds.Advance && !hopped && rowTo is not null && children.Count == 0
            && Columns.Target(statuses, rowTo) is { } beyond)
            nextBriefLimit = (await _dispatch.MatchAsync(rowTo.Id, beyond.Id, issue.Type, false, issue.ProjectId, ct))?.Playbook?.BriefLimit;

        // The values the increment will actually run on, in place rather than
        // beside them - see Dispatch.Resolve. A client that had to remember to
        // check further fields is a client that will one day spawn sonnet on a
        // ticket set to opus - silently. ModelChoice says where each value came
        // from and what the row named, so a printed line can say so. Everything
        // else stays the matched row's own, so the dispatch names the playbook
        // that spoke *and* the values that won. The trunk fix's values are
        // worked out fresh on every dispatch and written nowhere: once the trunk
        // passes, the playbook speaks again.
        //
        // Null on a hop, even where a playbook covers the move, so no client
        // can spawn a session for it by accident - see WorkDto.Hop.
        PlaybookDto? playbookDto = null;
        WorkModelChoiceDto? modelChoice = null;
        string? sessionModel = null;
        var sessionModelIsLocal = false;
        var sessionModelFellBack = false;
        if (!hopped && playbook is not null)
        {
            var baseDto = PlaybooksController.ToDto(playbook);
            var resolved = Dispatch.Resolve(issue, playbook, from, statuses, localModelLevel, models, fixesTrunk);
            (sessionModel, sessionModelIsLocal) = (resolved.Model, resolved.Local);
            sessionModelFellBack = Dispatch.FellBack(playbook, localModelLevel, resolved);
            modelChoice = new WorkModelChoiceDto(
                resolved.ModelFrom, resolved.EffortFrom, playbook.Model, playbook.Effort, resolved.PickSide, resolved.PickBy);

            playbookDto = baseDto with
            {
                Model = resolved.Model ?? playbook.Model,
                Effort = resolved.Effort ?? playbook.Effort,
                Source = match!.Source!,
                ProjectKey = match.Source == "file" ? issue.Project!.Key : baseDto.ProjectKey,
                ProjectName = match.Source == "file" ? issue.Project!.Name : baseDto.ProjectName,
            };
        }

        return new WorkDto(
            issueDto,
            StatusesController.ToDto(from),
            rowTo is null ? null : StatusesController.ToDto(rowTo),
            playbookDto,
            childCards,
            repositories,
            questions,
            blocked,
            IssueUrl(issueDto.Key),
            kind,
            await IssueMessagesController.UnreadAsync(db, issue.Id, ct),
            hopped,
            hopped ? hopKind : null,
            hopped && hopKind == HopKinds.Under ? hopParent?.Key : null,
            letGo,
            inReview,
            sentBack is null || blocked is not null ? null : new SentBackDto(
                sentBack.Value.Length, sentBack.Value.Limit, EfHatchIssue.LegalParentTypes["task"].Contains(issue.Type)),
            statuses.Select(StatusesController.ToDto).ToList(),
            blocked is null && hopKind == HopKinds.Approve
                ? MergeWork.Judge(issue.Project!.Repositories.OrderBy(r => r.SortOrder).ToList(), merged, built, issue.PullRequestClosedAt, issue.Project!.ChecksRequired, issue.PullRequestMergeState, issue.PullRequestHeadSha, claimed.Now, pullRequestHeadSince: issue.PullRequestHeadSince, recordedBranch: issue.RecordedBranch, updateBeforeMerge: issue.Project!.UpdateBeforeMerge,
                    outages: fixOutages, issueKey: IssueKey.Format(issue.Project!.Key, issue.Number)).Sentence
                : null,
            issue.Project!.Landing,
            issue.Project!.ChecksRequired,
            branchKey,
            branchTitle,
            lastCheckFindings,
            implementationStatus?.Name,
            match?.File is null ? null : new PlaybookFileReferenceDto(match.File.Path, match.File.Canonical, match.File.Trunk, match.File.Sha, match.File.Hash),
            asksReleaseNote,
            nextBriefLimit,
            offersNoCode,
            releaseNoteFor,
            sessionModel,
            sessionModelIsLocal,
            sessionModelFellBack,
            buildPast.Count == 0 ? null : buildPast,
            ambition,
            answering is null ? null : AnswerQuestions.ToDto(answering),
            issue.Project!.AllowsUnsignedCommits,
            changing is null ? null : WorkOutChanges.ToDto(changing),
            // What the person gave the draft, read now and stored nowhere. Not on a
            // hop: no session is spawned for one.
            shaping && !hopped ? await ShapeBrief.ReadAsync(db, issue, ct) : null,
            // What a person changed since the last breakdown, for a session sent
            // to break the issue down again. Compared with the entity's own
            // texts: issueDto may hold the Specification under description.
            !hopped && Columns.LeftOfImplementation(statuses, issue.StatusId)
                ? await SinceBreakdown.ReadAsync(db, issue, ct)
                : null,
            await KnownFailuresAsync(issue, ct),
            // The files either text links, for every dispatch that spawns a session.
            // Read from the entity's own texts: issueDto may hold the Specification
            // under description. Not on a hop: no session is spawned for one.
            !hopped ? await ShapeBrief.FilesAsync(db, issue, ct) : null,
            outages,
            modelChoice,
            serving,
            // Where in chat the ticket came from. Not on a hop: no session is spawned for one.
            !hopped && issue.ChatProvider is { } chatProvider
                ? new WorkChatOriginDto(chatProvider, issue.ChatChannelName)
                : null,
            issue.Project!.KeysPickModels,
            climb,
            // What left this ticket in a split. Not on a hop: no session is spawned for one.
            hopped ? null : await SplitOffRead.ForAsync(
                db, trail.Select(e => (e.Kind, e.Payload, e.At)),
                childCards.Select(c => c.Key).ToHashSet(StringComparer.Ordinal), ct),
            // The pause this ticket came back from. Not on a hop: no session is spawned for one.
            hopped ? null : await WhileParkedRead.ForAsync(
                db, actors, time, reader, issue, claimed, trail.Select(e => (e.Kind, e.At)), ct));
    }

    /// <summary>
    /// The capabilities an epic serves, for the session that verifies it - null
    /// where it serves none, not an empty list. The links it can see, by id.
    /// </summary>
    private async Task<IReadOnlyList<WorkServedCapabilityDto>?> ServingAsync(EfHatchIssue issue, CancellationToken ct)
    {
        var rows = await db.CapabilityLinks.AsNoTracking()
            .Where(l => l.IssueId == issue.Id)
            .Where(IssueServesController.VisibleTo(issue.ProjectId))
            .OrderBy(l => l.CapabilityId)
            .Select(l => new { l.CapabilityId, l.Capability!.Name, l.Capability.Statement, l.Capability.HowToTell })
            .ToListAsync(ct);

        if (rows.Count == 0) return null;

        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, rows.Select(r => r.CapabilityId), ct);

        return rows.Select(r => new WorkServedCapabilityDto(
            r.CapabilityId, CapabilityShortName.Of(r.Name, r.Statement), r.Statement, r.HowToTell,
            newest.TryGetValue(r.CapabilityId, out var verdict) ? verdict.Verdict : EfHatchCapabilityVerdict.NotChecked)).ToList();
    }

    /// <summary>
    /// The issue's project's active known failures, newest confirmed first and at most
    /// <see cref="MaxKnownFailures"/> - null where there are none, not an empty list.
    /// Read on a hop too, so the field is the same on every item.
    /// </summary>
    private async Task<IReadOnlyList<KnownFailureDto>?> KnownFailuresAsync(EfHatchIssue issue, CancellationToken ct)
    {
        var rows = await db.ProjectKnownFailures.AsNoTracking()
            .Where(f => f.ProjectId == issue.ProjectId && f.RetiredAt == null)
            .OrderByDescending(f => f.ConfirmedAt).ThenByDescending(f => f.Id)
            .Take(MaxKnownFailures)
            .ToListAsync(ct);

        return rows.Count == 0 ? null : rows.Select(ProjectKnownFailuresController.ToDto).ToList();
    }

    /// <summary>
    /// Every trunk of the issue's project's repositories that is failing, whoever
    /// is fixing it, with <see cref="WorkTrunkOutageDto.IsThisIssue"/> marking the
    /// ones <paramref name="issueKey"/> fixes - null where none is failing, not an
    /// empty list. Read on a hop too, so the field is the same on every item.
    /// </summary>
    private async Task<IReadOnlyList<WorkTrunkOutageDto>?> OutagesAsync(EfHatchIssue issue, string issueKey, CancellationToken ct)
    {
        var canonicals = issue.Project!.Repositories.Select(r => r.Canonical).ToList();
        if (canonicals.Count == 0) return null;

        var rows = await db.TrunkBuilds.AsNoTracking()
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Where(t => canonicals.Contains(t.Canonical))
            .Where(TrunkBuildFailing.Where)
            .OrderBy(t => t.Canonical).ThenBy(t => t.Trunk)
            .ToListAsync(ct);

        if (rows.Count == 0) return null;

        // A parked fix is not named: the session would be told to leave the failure to it.
        var parked = await TrunkOutages.ParkedAsync(
            db, actors, null, rows.Where(r => r.FixIssueId is not null).Select(r => r.FixIssueId!.Value).Distinct().ToList(), ct);

        return rows.Select(row =>
        {
            var fixKey = row.FixIssueId is { } id && parked.Contains(id) ? null : TrunkOutages.FixKey(row);
            return new WorkTrunkOutageDto(
                row.Remote, row.Canonical, row.Trunk, row.Sha,
                EfHatchBuildCheck.ReadFailing(row.Failing),
                row.FailingSince, fixKey, fixKey == issueKey,
                row.OutageChecks is null ? null : EfHatchTrunkBuild.ReadOutageChecks(row.OutageChecks));
        }).ToList();
    }

    /// <summary>The most known failures a work item carries.</summary>
    private const int MaxKnownFailures = 25;

    /// <summary>
    /// The ambition standing above <paramref name="issue"/> at any depth, and
    /// its principles - null where none does, including on the ambition's own
    /// dispatch, since the walk starts at the issue's parent rather than the
    /// issue itself and an ambition takes no parent.
    /// </summary>
    private async Task<WorkAmbitionDto?> AmbitionAsync(EfHatchIssue issue, CancellationToken ct)
    {
        var ambitionId = await IssueServesController.AmbitionAboveAsync(db, issue.ParentId, ct);
        if (ambitionId is null) return null;

        var row = await db.Issues
            .Where(i => i.Id == ambitionId)
            .Select(i => new { ProjectKey = i.Project!.Key, i.Number, i.Title, i.Description, i.Specification })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        return new WorkAmbitionDto(IssueKey.Format(row.ProjectKey, row.Number), row.Title, Principles.Read(row.Description, row.Specification));
    }

    /// <summary>
    /// The open questions on <paramref name="issue"/> and the issues above it
    /// that a session may build past: at <c>build</c> or <c>merge</c>, and
    /// carrying a recommended option to build on. A <c>hold</c> question is
    /// never here - the dispatcher stops before a session exists - and a
    /// question with no recommendation leaves nothing to build on. The walk up
    /// honours the caller's scope, as every other read here does: a question's
    /// body is content, and one in a project the caller cannot see stays there.
    /// </summary>
    private async Task<List<QuestionDto>> BuildPastAsync(EfHatchIssue issue, CancellationToken ct)
    {
        var ids = new List<long> { issue.Id };
        var seen = new HashSet<long> { issue.Id };
        var parentId = issue.ParentId;
        while (parentId is { } id && seen.Add(id))
        {
            ids.Add(id);
            parentId = await db.Issues.AsNoTracking()
                .Where(i => i.Id == id)
                .Select(i => i.ParentId)
                .FirstOrDefaultAsync(ct);
        }

        var open = await Questions.ProjectAsync(db, Questions.Holding(db).Where(c => ids.Contains(c.IssueId)), ct, time: time, actors: actors);
        return open
            .Where(q => QuestionLevels.Rank(q.Level) > 0 && q.Options?.Any(o => o.Recommended) == true)
            .ToList();
    }

    /// <summary>
    /// The key of the issue <paramref name="issueId"/>, a changelog task the
    /// board recorded, was filed for - when that issue has no release note, so
    /// the task's session is the one to write it. Null for anything else.
    /// </summary>
    private async Task<string?> ReleaseNoteForAsync(long issueId, CancellationToken ct)
    {
        var source = await db.ChangelogTasks.AsNoTracking()
            .Where(t => t.IssueId == issueId && t.SourceIssue != null)
            .Select(t => new { ProjectKey = t.SourceIssue!.Project!.Key, t.SourceIssue.Number, t.SourceIssue.ReleaseNote })
            .FirstOrDefaultAsync(ct);
        return source is not null && string.IsNullOrWhiteSpace(source.ReleaseNote)
            ? IssueKey.Format(source.ProjectKey, source.Number)
            : null;
    }

    /// <summary>
    /// The key and title the branch for a dispatch on <paramref name="issue"/>
    /// is named from: its parent's, for a task that shares the parent's branch,
    /// and its own otherwise - see <see cref="WorkDto.BranchKey"/>.
    /// </summary>
    private async Task<(string Key, string Title)> BranchOfAsync(EfHatchIssue issue, DependencyGate gate, CancellationToken ct)
    {
        if (gate.SharedStoryOf(issue.Id) is { } storyId)
        {
            var story = await db.Issues.AsNoTracking()
                .Where(i => i.Id == storyId)
                .Select(i => new { ProjectKey = i.Project!.Key, i.Number, i.Title })
                .FirstOrDefaultAsync(ct);
            if (story is not null) return (IssueKey.Format(story.ProjectKey, story.Number), story.Title);
        }

        return (IssueKey.Format(issue.Project!.Key, issue.Number), issue.Title);
    }

    /// <summary>
    /// The column a move off <paramref name="from"/> is matched against, and
    /// the row that speaks for it - the same question <see cref="Dispatch.ScanAsync"/>
    /// asks per row, asked here for one issue: <see cref="Dispatch.CheckColumn"/>
    /// names the merge column when a check covers this row, <see cref="Dispatch.ReviewTarget"/>
    /// says which column the match is actually read against, and a check row
    /// that matched there (<see cref="EfHatchPlaybook.IsCheck"/>) speaks for the
    /// move itself rather than losing to a second match against its own column.
    /// Null when <paramref name="from"/> has no column after it, the same null
    /// <see cref="Columns.Target"/> gives every other caller.
    /// </summary>
    private async Task<(EfHatchStatus? To, PlaybookMatch? Match)> RouteAsync(
        EfHatchIssue issue, EfHatchStatus from, List<EfHatchStatus> statuses,
        IReadOnlyList<EfHatchMergeCheck> merged, IReadOnlyList<EfHatchBuildCheck> built,
        bool isParent, CancellationToken ct, IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>? trunks = null)
    {
        var checkColumn = Dispatch.CheckColumn(issue, from, statuses, merged, built, trunks);
        var checkMatch = checkColumn is null
            ? null
            : await _dispatch.MatchAsync(from.Id, checkColumn.Id, issue.Type, isParent, issue.ProjectId, ct);

        var to = Dispatch.ReviewTarget(issue, statuses, from, checkColumn, checkMatch?.Playbook);
        if (to is null) return (null, null);

        if (checkMatch?.Playbook is { IsCheck: true }) return (to, checkMatch);

        // A brainstorm or a reflection left of implementation runs to the review column
        // where a row names its type there - the scan's own rule, asked by name here.
        if (checkMatch is null && Columns.ReviewReach(statuses, from) is { } review
            && await _dispatch.MatchAsync(from.Id, review.Id, issue.Type, isParent, issue.ProjectId, ct) is { } reviewMatch
            && Dispatch.RunsToReview(reviewMatch.Playbook, issue.Type))
            return (review, reviewMatch);

        var match = await _dispatch.MatchAsync(from.Id, to.Id, issue.Type, isParent, issue.ProjectId, ct);
        return (to, match);
    }

    /// <summary>
    /// The body of the most recent <see cref="EfHatchComment.Verdict"/> comment
    /// on <paramref name="issueId"/>, or null where it has never had one - the
    /// one read both <see cref="VerdictWork"/> (a second fail, reading the
    /// first's findings) and <see cref="ResolveAsync"/> (a dispatch, reading
    /// the last check's) share.
    /// </summary>
    private Task<string?> MostRecentVerdictFindingsAsync(long issueId, CancellationToken ct) =>
        db.Comments.AsNoTracking()
            .Where(c => c.IssueId == issueId && c.Kind == EfHatchComment.Verdict)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Select(c => c.Body)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The issue's page as a browser would open it, or null when the install
    /// has no usable public origin. The request's own origin is deliberately
    /// not a fallback: behind a proxy only the forwarded scheme is honoured, so
    /// the runner's own address for Hatch is the better default and the CLI
    /// fills it in.
    /// </summary>
    private string? IssueUrl(string key) =>
        HatchOptions.NormalizeBaseUrl(hatchOptions.Value.PublicBaseUrl) is { } origin
            ? $"{origin}/issues/{key}"
            : null;

    // ---- Loading ----

    /// <summary>
    /// The project keys a request named: trimmed, upper-cased (the normal
    /// form of <see cref="EfHatchProject.Key"/>), blanks dropped and
    /// duplicates folded, in the order given - the same normalisation
    /// <see cref="RunnersController"/> applies on its own write.
    /// </summary>
    /// <summary>
    /// What the caller's runner advertises. A <paramref name="tag"/> sent is
    /// the declaration, exactly as <see cref="TagDeclaration.From"/> reads it,
    /// and replaces whatever the key is configured with - never a union. With
    /// none sent, a call made with an API key is judged on that key's own
    /// runner config tags, the list the session heartbeat answers with, so a
    /// queue or a single increment run by hand agrees with a loop under the
    /// same key - a key with no config advertises none. A call with no key
    /// and neither <paramref name="tag"/> nor <paramref name="dangerous"/>
    /// sent is the board's own scan, <see cref="TagDeclaration.Unjudged"/>,
    /// and folds nothing on tags or danger.
    /// </summary>
    private async Task<(string? Refusal, TagDeclaration Tags)> CallerTagsAsync(
        List<string>? tag, bool? dangerous, CancellationToken ct)
    {
        if (tag is { Count: > 0 })
        {
            var refusal = TagDeclaration.From(tag, out var declared, dangerous);
            return (refusal, declared);
        }

        if (await caller.ApiKeyAsync(ct) is not { } key)
        {
            return (null, dangerous is null ? TagDeclaration.Unjudged : TagDeclaration.Of([], dangerous == false));
        }

        var config = await db.RunnerConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.ApiKeyId == key.Id, ct);
        var configured = config is not null ? RunnerTagColumn.Read(config.Tags) : [];

        return (null, TagDeclaration.Of(configured, dangerous == false));
    }

    /// <summary>
    /// Who a scan is answering for, from the name the caller gave: null for
    /// none, otherwise the name with the instant before which a runner counts
    /// as gone.
    /// </summary>
    private RunnerAsking? Asking(string? runner) =>
        string.IsNullOrWhiteSpace(runner) ? null : new RunnerAsking(runner, runners.Cutoff(time.GetUtcNow()));

    /// <summary>
    /// The refusals a named dispatch is judged on: <paramref name="runner"/>'s
    /// when the caller named one, else the calling key's own - the CLI's
    /// <c>work KEY</c> sends no <c>runner</c>, and the key is the runner. Used
    /// for the refusal only: a scan with no asking folds nothing else on a name.
    /// Null for neither, and for a name no key answers to.
    /// </summary>
    private async Task<RunnerRefusal?> RefusalAsync(string? runner, CancellationToken ct) =>
        await _dispatch.RefusedByAsync(
            string.IsNullOrWhiteSpace(runner) ? (await caller.ApiKeyAsync(ct))?.Name : runner, ct);

    /// <summary>
    /// Whose signing and forge a dispatch is judged on, see <see cref="Dispatch.SigningFold"/> and
    /// <see cref="Dispatch.ForgeFold"/>. Each: a word the caller sent wins; else a keyed caller is
    /// judged on its runner's live loops - the one <paramref name="runner"/> names, else the
    /// key's own - and a caller with no key and no word is the board's own scan, not judged.
    /// An install with no project that allows only signed commits does not judge signing. The
    /// runner join is made once for both, and not at all where both words were sent.
    /// </summary>
    private async Task<(SigningDeclaration Signing, ForgeDeclaration Forge)> CallerAnswersAsync(
        string? signing, string? signingWhy, string? forge, string? forgeWhy, string? runner, CancellationToken ct)
    {
        var key = await caller.ApiKeyAsync(ct);
        var name = string.IsNullOrWhiteSpace(runner) ? key?.Name : runner;

        var signWord = RunnersController.NormaliseSigning(signing);
        var forgeWord = RunnersController.NormaliseForge(forge);

        var signs = signWord is not null
            ? new SigningDeclaration(name ?? "", signWord, RunnersController.SigningWhy(signWord, signingWhy), true)
            : null;
        var forges = forgeWord is not null
            ? new ForgeDeclaration(name ?? "", forgeWord, RunnersController.ForgeWhy(forgeWord, forgeWhy))
            : null;

        if (key is null)
            return (signs ?? SigningDeclaration.Unjudged, forges ?? ForgeDeclaration.Unjudged);

        var judgeSigning = signs is null && await db.Projects.AnyAsync(p => !p.AllowsUnsignedCommits, ct);
        if (!judgeSigning && forges is not null) return (signs ?? SigningDeclaration.Unjudged, forges);

        var noSigning = new SigningDeclaration(name ?? "", null, null, true);
        var noForge = new ForgeDeclaration(name ?? "", null, null);
        if (keys is null || sessions is null || name is null)
            return (signs ?? (judgeSigning ? noSigning : SigningDeclaration.Unjudged), forges ?? noForge);

        var now = time.GetUtcNow();
        var found = (await Runner.JoinAsync(db, keys, ct)).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        var live = found?.Sessions?.Where(s => sessions.IsLive(s, now) && s.Kind == EfHatchRunner.LoopKind).ToList() ?? [];

        return (
            signs ?? (judgeSigning ? RunnerDeclaration.SigningOf(name, live) : SigningDeclaration.Unjudged),
            forges ?? RunnerDeclaration.ForgeDeclarationOf(name, live, now));
    }

    internal static List<string> ProjectKeys(IEnumerable<string>? raw) =>
        (raw ?? []).Select(p => p.Trim().ToUpperInvariant()).Where(p => p.Length > 0).Distinct().ToList();
}
