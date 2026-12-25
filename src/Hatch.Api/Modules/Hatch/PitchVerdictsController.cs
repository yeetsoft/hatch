using System.Globalization;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Takes a verdict on a pitch. A yes from a person who may pre-approve in the
/// pitch's project files it: as a pre-approved epic where the project has no
/// ladder, and where it has one as a new area with a goal, whose climb files
/// the work. A key's yes starts a pitch only on the project's agent allowance,
/// and only as an area. See docs/hatch.md, "Pitch", for what every other verdict does.
/// </summary>
/// <remarks>
/// Apart from <see cref="PitchesController"/> because filing needs
/// what an issue needs to be born. Every verdict is recorded, a key's too, so
/// the route accepts a key and decides inside what the call may change.
/// </remarks>
[ApiController]
[Route("api/pitches/{id:long}/verdicts")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PitchVerdictsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller, IProjectAccess access,
    IActorDirectory actors, RankService ranks, IssueClaims claims, ChatLinkRoster roster) : ControllerBase
{
    /// <summary>The advisory lock's class, so a pitch's id cannot collide with another route's lock.</summary>
    private const int LockClass = 0x706974;

    /// <summary>The class of the lock a yes that makes an area holds on the project, so two cannot take one name.</summary>
    private const int AreaLockClass = 0x706961;

    /// <summary>
    /// The class of the lock a key's yes holds on the project while it counts the day's starts, so calls at once
    /// cannot spend one place twice. Taken before the pitch's lock. No person's call takes it, so it cannot
    /// deadlock with the area lock that follows the pitch's.
    /// </summary>
    private const int AllowanceLockClass = 0x706177;

    /// <summary>The span the agent allowance counts over.</summary>
    private static readonly TimeSpan AllowanceWindow = TimeSpan.FromHours(24);

    /// <summary>What a verdict did to its pitch.</summary>
    private enum Outcome
    {
        /// <summary>A yes filed the pitch, as an epic or as an area.</summary>
        Filed,

        /// <summary>A no turned a waiting pitch down.</summary>
        TurnedDown,

        /// <summary>The verdict was written and the pitch neither filed nor turned down.</summary>
        Recorded,
    }

    /// <summary>The owner a key's yes starts a pitch on the allowance of, and the level it aims at.</summary>
    private sealed record Allowance(Guid OwnerId, string OwnerName, int Level);

    /// <summary>A verdict whose call, reason and same-as issue have passed their checks.</summary>
    private sealed record Checked(string Call, string? Reason, long? SameAsIssueId);

    /// <summary>Answers with the pitch as it now stands, verdicts and all.</summary>
    [HttpPost]
    public async Task<ActionResult<PitchDto>> PostVerdict(long id, PitchVerdictRequest request, CancellationToken ct)
    {
        var (verdict, refusal) = await CheckAsync("", request.Call, request.Reason, request.SameAsKey, ct);
        if (verdict is null) return refusal!;

        // The query filter hides a pitch in a project the caller cannot see,
        // so a hidden pitch and a missing one answer alike.
        var seen = await db.Pitches.AsNoTracking().Include(p => p.Project).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (seen is null) return NotFound();

        var byKey = await caller.IsProgramAsync(ct);
        var actor = await caller.ActorNameAsync(ct);

        if (byKey && await WorkedSourceRefusalAsync(seen, actor, ct) is { } worked)
            return BadRequest(worked);

        // One transaction, so the epic, the pitch and the verdict are written
        // together or not at all.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        var (declined, _) = await DecideAsync(seen, verdict, byKey, actor, "", ct);
        if (declined is not null) return declined;

        if (transaction is not null) await transaction.CommitAsync(ct);

        return await PitchesController.ReadAsync(db, access, id, ct) is { } read ? read : NotFound();
    }

    /// <summary>
    /// Many verdicts in one call, each doing what the single route does with
    /// it. All or nothing: every verdict is checked before one is written, and
    /// a late refusal - a full column - rolls back the ones before it. A key
    /// decides one pitch at a time, so it is refused.
    /// </summary>
    [HttpPost("~/api/pitches/verdicts/batch")]
    public async Task<ActionResult<PitchVerdictBatchResultDto>> PostVerdictBatch(
        PitchVerdictBatchRequest request, CancellationToken ct)
    {
        var byKey = await caller.IsProgramAsync(ct);
        if (byKey) return AreaWrites.Forbidden("a key's call is advice, given one pitch at a time");

        var sent = request.Verdicts ?? [];
        if (sent.Count > PitchVerdictBatchLimits.MaxBatchSize)
            return BadRequest($"a batch is at most {PitchVerdictBatchLimits.MaxBatchSize} verdicts - not {sent.Count}");
        if (sent.Count == 0) return new PitchVerdictBatchResultDto([], 0, 0, 0);

        // Pass one writes nothing: every verdict is looked at in the order sent.
        var verdicts = new List<(long PitchId, Checked Verdict)>(sent.Count);
        var placeOf = new Dictionary<long, int>();
        for (var i = 0; i < sent.Count; i++)
        {
            var place = $"verdict {i + 1}: ";
            var item = sent[i];
            if (item is null) return BadRequest($"{place}a verdict needs a pitch and a call");
            if (item.PitchId is not { } pitchId) return BadRequest($"{place}a verdict needs a pitchId");
            if (!placeOf.TryAdd(pitchId, i + 1))
                return BadRequest($"{place}pitch {pitchId} is already decided by verdict {placeOf[pitchId]} - a batch names a pitch once");

            var (verdict, refusal) = await CheckAsync(place, item.Call, item.Reason, item.SameAsKey, ct);
            if (verdict is null) return refusal!;
            verdicts.Add((pitchId, verdict));
        }

        // The query filter hides a pitch in a project the caller cannot see,
        // so a hidden pitch and a missing one answer alike.
        var ids = placeOf.Keys.ToList();
        var seenById = (await db.Pitches.AsNoTracking().Include(p => p.Project)
            .Where(p => ids.Contains(p.Id)).ToListAsync(ct)).ToDictionary(p => p.Id);

        var hasRow = new Dictionary<int, bool>();
        var ladders = new Dictionary<int, LadderDto>();
        var areaProjects = new SortedSet<int>();
        for (var i = 0; i < verdicts.Count; i++)
        {
            var place = $"verdict {i + 1}: ";
            var (pitchId, verdict) = verdicts[i];
            if (!seenById.TryGetValue(pitchId, out var seen))
                return NotFound($"{place}there is no pitch {pitchId}");

            if (!await FilesAsync(seen.Project!, seen.State, verdict.Call, byKey, ct)) continue;

            if (!ladders.TryGetValue(seen.ProjectId, out var ladder))
                ladders[seen.ProjectId] = ladder = await LadderAsync(seen.ProjectId, ct);
            if (!LadderDto.IsEmpty(ladder))
            {
                if (AimAt(ladder, verdict.Call) is null) return BadRequest($"{place}{NoLevel(seen.Project!, verdict.Call)}");
                areaProjects.Add(seen.ProjectId);
                continue;
            }

            if (!hasRow.TryGetValue(seen.ProjectId, out var found))
                hasRow[seen.ProjectId] = found = await EpicRowAsync(seen.ProjectId, ct) is not null;
            if (!found) return BadRequest($"{place}{NoRow(seen.Project!)}");
        }

        var actor = await caller.ActorNameAsync(ct);

        // Pass two, in one transaction. The pitch locks are taken in id order, so two
        // batches over the same pitches cannot each hold one the other wants, and then
        // the project locks in id order, after every pitch lock, as one verdict takes them.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (db.Database.IsNpgsql())
        {
            foreach (var key in ids.Select(id => unchecked((int)id)).Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, {key})", ct);
            foreach (var projectId in areaProjects)
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AreaLockClass}, {projectId})", ct);
        }

        int filed = 0, turnedDown = 0, recorded = 0;
        for (var i = 0; i < verdicts.Count; i++)
        {
            var (pitchId, verdict) = verdicts[i];
            var (declined, outcome) = await DecideAsync(seenById[pitchId], verdict, byKey, actor, $"verdict {i + 1}: ", ct);

            // Left uncommitted, the transaction rolls back every earlier verdict.
            if (declined is not null) return declined;

            switch (outcome)
            {
                case Outcome.Filed: filed++; break;
                case Outcome.TurnedDown: turnedDown++; break;
                default: recorded++; break;
            }
        }

        if (transaction is not null) await transaction.CommitAsync(ct);

        var pitches = new List<PitchDto>(verdicts.Count);
        foreach (var (pitchId, _) in verdicts)
        {
            if (await PitchesController.ReadAsync(db, access, pitchId, ct) is not { } read) return NotFound();
            pitches.Add(read);
        }

        return new PitchVerdictBatchResultDto(pitches, filed, turnedDown, recorded);
    }

    /// <summary>
    /// The checks a verdict's own fields take, with <paramref name="place"/>
    /// ("" for one verdict, "verdict 3: " in a batch) leading each refusal.
    /// </summary>
    private async Task<(Checked? Verdict, ActionResult? Refusal)> CheckAsync(
        string place, string? call, string? reason, string? sameAsKey, CancellationToken ct)
    {
        if (call is null || !PitchCalls.All.Contains(call))
            return (null, BadRequest($"{place}a call is one of {string.Join(", ", PitchCalls.All)} - not \"{call}\""));

        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmed?.Length > EfHatchPitchVerdict.MaxReasonLength)
            return (null, BadRequest($"{place}a verdict's reason is at most {EfHatchPitchVerdict.MaxReasonLength} characters"));

        // The issue query filter is the scope check: an issue outside the
        // caller's projects answers as a missing one, and nothing is written.
        long? sameAsIssueId = null;
        if (!string.IsNullOrWhiteSpace(sameAsKey))
        {
            var key = sameAsKey.Trim();
            if (!IssueKey.TryParse(key, out var sameAsProject, out var sameAsNumber))
                return (null, BadRequest($"{place}\"{key}\" is not an issue key"));

            sameAsIssueId = await db.Issues.AsNoTracking()
                .WithKey(sameAsProject, sameAsNumber)
                .Select(i => (long?)i.Id)
                .FirstOrDefaultAsync(ct);
            if (sameAsIssueId is null)
                return (null, BadRequest($"{place}there is no issue {IssueKey.Format(sameAsProject, sameAsNumber)}"));
        }

        return (new Checked(call, trimmed, sameAsIssueId), null);
    }

    /// <summary>
    /// Whether this call, from this caller, files the pitch: whether the
    /// caller may pre-approve is the rule for setting pre-approval by hand,
    /// asked rather than copied.
    /// </summary>
    private async Task<bool> FilesAsync(EfHatchProject project, string state, string call, bool byKey, CancellationToken ct) =>
        !byKey && call != PitchCalls.No && state != PitchStates.Filed
            && await IssuePreApprovalController.LevelRefusalAsync(
                db, access, project, null, PreApprovalLevels.PreApproved, ct) is null;

    /// <summary>The row that carries an epic out of its first column, or null.</summary>
    private async Task<EfHatchPlaybook?> EpicRowAsync(int projectId, CancellationToken ct)
    {
        var playbooks = await db.Playbooks.Include(p => p.FromStatus)
            .Where(p => p.ProjectId == null || p.ProjectId == projectId).ToListAsync(ct);
        return Dispatch.MatchWeave(playbooks, projectId);
    }

    private static string NoRow(EfHatchProject project) =>
        $"{project.Key} has no playbook row for an epic - add one on the Playbooks page first";

    private async Task<LadderDto> LadderAsync(int projectId, CancellationToken ct) =>
        LadderWrites.Read(await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == projectId, ct));

    /// <summary>
    /// The level a yes aims a new area at: the lowest that files work, and for a yes with design the lowest that
    /// files with the design mark. Null where the ladder has no such level.
    /// </summary>
    private static int? AimAt(LadderDto ladder, string call)
    {
        for (var level = ReadinessScale.MinLevel; level <= ReadinessScale.MaxLevel; level++)
        {
            if (ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture)) is not { } own) continue;
            if (own.Files is not (LadderFiles.Epic or LadderFiles.Ambition)) continue;
            if (call == PitchCalls.YesDesign && own.Design != true) continue;

            return level;
        }

        return null;
    }

    private static string NoLevel(EfHatchProject project, string call) =>
        call == PitchCalls.YesDesign
            ? $"{project.Key}'s ladder has no level that files work with the design mark, so a yes with design has no goal to set - mark one on the Ladder page first"
            : $"{project.Key}'s ladder has no level that files work, so a yes has no goal to set - have one file an epic or an ambition on the Ladder page first";

    /// <summary>
    /// What a key's yes starts this pitch on, or null where it is advice: the pitch is the project's own and still
    /// waiting, the project gives an allowance with room left today, whoever set it is still an owner, and the ladder
    /// has a level for the call. Read under the allowance's lock.
    /// </summary>
    private async Task<Allowance?> AllowanceAsync(EfHatchPitch pitch, string state, string call, CancellationToken ct)
    {
        if (call == PitchCalls.No || state != PitchStates.Waiting || pitch.SourceKind == PitchSourceKinds.Outside) return null;

        // Read fresh: an owner may have changed it since the pitch was looked up.
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == pitch.ProjectId)
            .Select(p => new { p.AgentAllowancePerDay, p.AgentAllowanceSetBy })
            .SingleAsync(ct);
        if (project is not { AgentAllowancePerDay: > 0, AgentAllowanceSetBy: { } setter }) return null;

        var ladder = await LadderAsync(pitch.ProjectId, ct);
        if (LadderDto.IsEmpty(ladder) || AimAt(ladder, call) is not { } level) return null;

        // A key's request never lists the local person, so the roster is asked, as ClimbJob asks it.
        var statuses = await db.Statuses.AsNoTracking().ToListAsync(ct);
        var local = setter == LocalCaller.PersonId && await roster.IsLiveAsync(setter, ct) ? setter : (Guid?)null;
        var authority = await SetterAuthority.ReadAsync(db, actors, statuses, ct, alsoLive: local);
        if (!authority.Owns(setter, pitch.ProjectId)) return null;

        var since = time.GetUtcNow() - AllowanceWindow;
        var started = await db.PitchVerdicts.AsNoTracking()
            .CountAsync(v => v.Started && v.At > since && v.Pitch!.ProjectId == pitch.ProjectId, ct);
        if (started >= project.AgentAllowancePerDay) return null;

        var name = (await actors.ResolveAsync(ActorKind.Person, setter, ct))?.Name
            ?? (await roster.NamesAsync([setter], ct)).GetValueOrDefault(setter);

        return name is null ? null : new Allowance(setter, name, level);
    }

    /// <summary>
    /// Makes the area a yes files a pitch as, in a project with a ladder: named for the pitch, last at the top level,
    /// with its goal set, which opens the climb that files the work. The writes are the caller's; the climb is raised
    /// by <paramref name="raiser"/>. A refusal from either write comes back for the caller to answer with.
    /// </summary>
    private async Task<(ObjectResult? Refusal, EfHatchArea? Area)> MakeAreaAsync(
        EfHatchPitch pitch, int level, ClimbRaiser raiser, CancellationToken ct)
    {
        // Two different pitches of one title would both find the name free. The in-memory provider has no lock to take.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AreaLockClass}, {pitch.ProjectId})", ct);

        var name = PitchAreaName.Of(pitch.Title);
        var lowered = name.ToLower();
        if (await db.Areas.AsNoTracking().AnyAsync(a => a.ProjectId == pitch.ProjectId && a.Name.ToLower() == lowered, ct))
            name = PitchAreaName.Numbered(pitch.Title, pitch.Id);

        var (notAdded, area) = await AreaWrites.AddAsync(
            db, caller, time, pitch.ProjectId, new AreaCreateRequest(name), byKey: false, ct, pitch.Id);
        if (notAdded is not null) return (notAdded, null);

        var notSet = await AreaWrites.SetGoalAsync(db, caller, time, area!, new AreaGoalRequest(level), raiser, ct);

        return notSet is null ? (null, area) : (notSet, null);
    }

    /// <summary>
    /// Decides one pitch: files it, turns it down or records the verdict. It
    /// runs inside the caller's transaction, takes the pitch's lock itself
    /// (taking it again in one session is free) and ends in a save. A refusal -
    /// a full column, say - comes back for the caller to answer with, leaving
    /// the transaction uncommitted.
    /// </summary>
    private async Task<(ActionResult? Refusal, Outcome Outcome)> DecideAsync(
        EfHatchPitch seen, Checked verdict, bool byKey, string actor, string place, CancellationToken ct)
    {
        var id = seen.Id;
        var call = verdict.Call;
        var reason = verdict.Reason;
        var sameAsIssueId = verdict.SameAsIssueId;

        // Keys' yeses in one project count the day's starts one at a time.
        if (byKey && call != PitchCalls.No && db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AllowanceLockClass}, {seen.ProjectId})", ct);

        // Two yeses at once would both see the pitch unfiled and file two
        // epics. The second waits here until the first has committed. The
        // in-memory provider has no such thing to take.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, {unchecked((int)id)})", ct);

        // Read after the lock: the call that held it may have filed the pitch.
        var state = await db.Pitches.AsNoTracking().Where(p => p.Id == id).Select(p => p.State).SingleAsync(ct);

        var allowance = byKey ? await AllowanceAsync(seen, state, call, ct) : null;

        // A key saying again what it last said is not news: it leaves no row
        // and moves nothing, unless saying it now starts the pitch. Checked
        // after the lock, so two identical posts at once write one. A person's
        // verdict is always written.
        if (byKey && allowance is null)
        {
            var last = await db.PitchVerdicts.AsNoTracking()
                .Where(v => v.PitchId == id && v.ByKey && v.Actor == actor)
                .OrderByDescending(v => v.At).ThenByDescending(v => v.Id)
                .Select(v => new { v.Call, v.Reason, v.SameAsIssueId })
                .FirstOrDefaultAsync(ct);
            if (last is not null && last.Call == call && last.Reason == reason && last.SameAsIssueId == sameAsIssueId)
                return (null, Outcome.Recorded);
        }

        var files = await FilesAsync(seen.Project!, state, call, byKey, ct);

        var level = (int?)null;
        if (files)
        {
            var ladder = await LadderAsync(seen.ProjectId, ct);
            if (!LadderDto.IsEmpty(ladder))
            {
                level = AimAt(ladder, call);
                if (level is null) return (BadRequest($"{place}{NoLevel(seen.Project!, call)}"), Outcome.Recorded);
            }
        }

        // Who the climb is raised by: the person filing, or the owner whose allowance a key is spending.
        ClimbRaiser? raiser = null;
        if (allowance is not null)
        {
            level = allowance.Level;
            raiser = new ClimbRaiser(allowance.OwnerId, allowance.OwnerName, actor);
        }
        else if (level is not null)
        {
            raiser = new ClimbRaiser(await SetterAuthority.CallerAsync(actors, ct), actor);
        }

        var madeArea = false;
        if (level is { } goal)
        {
            var (refused, _) = await MakeAreaAsync(seen, goal, raiser!.Value, ct);
            if (refused is not null) return (Placed(refused, place), Outcome.Recorded);
            madeArea = true;
        }

        long? epicId = null;
        if (files && !madeArea)
        {
            var row = await EpicRowAsync(seen.ProjectId, ct);
            if (row is null) return (BadRequest($"{place}{NoRow(seen.Project!)}"), Outcome.Recorded);

            var issues = new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = ControllerContext };
            var created = await issues.CreateIssueAsync(
                new IssueCreateRequest(seen.ProjectId, "epic", seen.Title, reason, null, null, null,
                    Specification: PitchSpecification.For(seen.SourceKind, seen.Source, seen.Id, seen.Body, seen.Asked),
                    FiledFromKey: seen.SourceKind == PitchSourceKinds.Brainstorm ? seen.Source : null),
                priority: null, ct,
                preApproval: PreApprovalLevels.PreApproved,
                statusId: row.FromStatusId,
                setBy: await SetterAuthority.CallerAsync(actors, ct),
                boardWrote: true,
                design: call == PitchCalls.YesDesign);

            if (created.Result is not CreatedAtActionResult { Value: IssueDto dto })
                return (Placed(created.Result!, place), Outcome.Recorded);

            IssueKey.TryParse(dto.Key, out var projectKey, out var number);
            epicId = await db.Issues.WithKey(projectKey, number).Select(i => i.Id).SingleAsync(ct);
        }

        // Read tracked only now: CreateIssueAsync clears the change tracker
        // when it retries a number collision.
        var pitch = await db.Pitches.SingleAsync(p => p.Id == id, ct);
        var now = time.GetUtcNow();
        var outcome = Outcome.Recorded;

        if (epicId is not null || madeArea)
        {
            // An area is found by its own PitchId, so a pitch filed as one names no issue.
            pitch.State = PitchStates.Filed;
            pitch.IssueId = epicId;
            outcome = Outcome.Filed;
        }
        else if (!byKey && call == PitchCalls.No && state == PitchStates.Waiting)
        {
            pitch.State = PitchStates.TurnedDown;
            outcome = Outcome.TurnedDown;
        }

        // The list sorts decided pitches by this.
        pitch.UpdatedAt = now;

        db.PitchVerdicts.Add(new EfHatchPitchVerdict
        {
            PitchId = id,
            Actor = actor,
            ByKey = byKey,
            Call = call,
            Reason = reason,
            SameAsIssueId = sameAsIssueId,
            At = now,
            Started = allowance is not null,
        });

        await db.SaveChangesAsync(ct);
        return (null, outcome);
    }

    /// <summary>
    /// Why a key may not give a call on this pitch, or null: it holds the live
    /// claim on the issue the pitch was filed from - the brainstorm, or the
    /// issue it was working when it filed. A session does not judge its own idea.
    /// </summary>
    private async Task<string?> WorkedSourceRefusalAsync(EfHatchPitch pitch, string actor, CancellationToken ct)
    {
        var issues = db.Issues.AsNoTracking();
        if (pitch.SourceKind == PitchSourceKinds.Brainstorm && IssueKey.TryParse(pitch.Source, out var projectKey, out var number))
            issues = issues.WithKey(projectKey, number);
        else if (pitch.FiledDuringIssueId is { } filedDuring)
            issues = issues.Where(i => i.Id == filedDuring);
        else
            return null;

        var key = await issues
            .Where(claims.Live(time.GetUtcNow()))
            .Where(i => i.ClaimedBy == actor)
            .Select(i => new { ProjectKey = i.Project!.Key, i.Number })
            .FirstOrDefaultAsync(ct);

        return key is null
            ? null
            : $"you are working {IssueKey.Format(key.ProjectKey, key.Number)}, which this pitch was filed from, so the call is for another session to give";
    }

    /// <summary>A refusal from the issue route, its sentence led by the verdict's place in a batch.</summary>
    private static ActionResult Placed(ActionResult refusal, string place) =>
        place.Length > 0 && refusal is ObjectResult { Value: string sentence } sent
            ? new ObjectResult($"{place}{sentence}") { StatusCode = sent.StatusCode }
            : refusal;
}
