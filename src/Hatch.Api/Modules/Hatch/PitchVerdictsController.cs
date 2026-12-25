using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Takes a verdict on a pitch. A yes from a person who may pre-approve in the
/// pitch's project files it as a pre-approved epic; see docs/hatch.md,
/// "Pitch", for what every other verdict does.
/// </summary>
/// <remarks>
/// Apart from <see cref="PitchesController"/> because filing an epic needs
/// what an issue needs to be born. Every verdict is recorded, a key's too, so
/// the route accepts a key and decides inside what the call may change.
/// </remarks>
[ApiController]
[Route("api/pitches/{id:long}/verdicts")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PitchVerdictsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller, IProjectAccess access,
    IActorDirectory actors, RankService ranks, IssueClaims claims) : ControllerBase
{
    /// <summary>The advisory lock's class, so a pitch's id cannot collide with another route's lock.</summary>
    private const int LockClass = 0x706974;

    /// <summary>What a verdict did to its pitch.</summary>
    private enum Outcome
    {
        /// <summary>A yes filed the pitch as an epic.</summary>
        Filed,

        /// <summary>A no turned a waiting pitch down.</summary>
        TurnedDown,

        /// <summary>The verdict was written and the pitch neither filed nor turned down.</summary>
        Recorded,
    }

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
        for (var i = 0; i < verdicts.Count; i++)
        {
            var place = $"verdict {i + 1}: ";
            var (pitchId, verdict) = verdicts[i];
            if (!seenById.TryGetValue(pitchId, out var seen))
                return NotFound($"{place}there is no pitch {pitchId}");

            if (!await FilesAsync(seen.Project!, seen.State, verdict.Call, byKey, ct)) continue;
            if (!hasRow.TryGetValue(seen.ProjectId, out var found))
                hasRow[seen.ProjectId] = found = await EpicRowAsync(seen.ProjectId, ct) is not null;
            if (!found) return BadRequest($"{place}{NoRow(seen.Project!)}");
        }

        var actor = await caller.ActorNameAsync(ct);

        // Pass two, in one transaction. The locks are taken in id order, so two
        // batches over the same pitches cannot each hold one the other wants.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (db.Database.IsNpgsql())
        {
            foreach (var key in ids.Select(id => unchecked((int)id)).Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, {key})", ct);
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

        // Two yeses at once would both see the pitch unfiled and file two
        // epics. The second waits here until the first has committed. The
        // in-memory provider has no such thing to take.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, {unchecked((int)id)})", ct);

        // A key saying again what it last said is not news: it leaves no row
        // and moves nothing. Checked after the lock, so two identical posts at
        // once write one. A person's verdict is always written.
        if (byKey)
        {
            var last = await db.PitchVerdicts.AsNoTracking()
                .Where(v => v.PitchId == id && v.ByKey && v.Actor == actor)
                .OrderByDescending(v => v.At).ThenByDescending(v => v.Id)
                .Select(v => new { v.Call, v.Reason, v.SameAsIssueId })
                .FirstOrDefaultAsync(ct);
            if (last is not null && last.Call == call && last.Reason == reason && last.SameAsIssueId == sameAsIssueId)
                return (null, Outcome.Recorded);
        }

        // Read after the lock: the call that held it may have filed the pitch.
        var state = await db.Pitches.AsNoTracking().Where(p => p.Id == id).Select(p => p.State).SingleAsync(ct);

        var files = await FilesAsync(seen.Project!, state, call, byKey, ct);

        long? epicId = null;
        if (files)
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

        if (epicId is not null)
        {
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
