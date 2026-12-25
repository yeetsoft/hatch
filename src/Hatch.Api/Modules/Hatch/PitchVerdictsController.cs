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

    /// <summary>Answers with the pitch as it now stands, verdicts and all.</summary>
    [HttpPost]
    public async Task<ActionResult<PitchDto>> PostVerdict(long id, PitchVerdictRequest request, CancellationToken ct)
    {
        var call = request.Call;
        if (call is null || !PitchCalls.All.Contains(call))
            return BadRequest($"a call is one of {string.Join(", ", PitchCalls.All)} - not \"{call}\"");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason?.Length > EfHatchPitchVerdict.MaxReasonLength)
            return BadRequest($"a verdict's reason is at most {EfHatchPitchVerdict.MaxReasonLength} characters");

        // The query filter hides a pitch in a project the caller cannot see,
        // so a hidden pitch and a missing one answer alike.
        var seen = await db.Pitches.AsNoTracking().Include(p => p.Project).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (seen is null) return NotFound();

        // The issue query filter is the scope check: an issue outside the
        // caller's projects answers as a missing one, and nothing is written.
        long? sameAsIssueId = null;
        if (!string.IsNullOrWhiteSpace(request.SameAsKey))
        {
            var sameAsKey = request.SameAsKey.Trim();
            if (!IssueKey.TryParse(sameAsKey, out var sameAsProject, out var sameAsNumber))
                return BadRequest($"\"{sameAsKey}\" is not an issue key");

            sameAsIssueId = await db.Issues.AsNoTracking()
                .WithKey(sameAsProject, sameAsNumber)
                .Select(i => (long?)i.Id)
                .FirstOrDefaultAsync(ct);
            if (sameAsIssueId is null)
                return BadRequest($"there is no issue {IssueKey.Format(sameAsProject, sameAsNumber)}");
        }

        var byKey = await caller.IsProgramAsync(ct);
        var actor = await caller.ActorNameAsync(ct);

        if (byKey && await WorkedSourceRefusalAsync(seen, actor, ct) is { } refusal)
            return BadRequest(refusal);

        // One transaction, so the epic, the pitch and the verdict are written
        // together or not at all.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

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
                return await PitchesController.ReadAsync(db, access, id, ct) is { } same ? same : NotFound();
        }

        // Read after the lock: the call that held it may have filed the pitch.
        var state = await db.Pitches.AsNoTracking().Where(p => p.Id == id).Select(p => p.State).SingleAsync(ct);

        // Whether this yes files is the rule for setting pre-approval by hand,
        // asked rather than copied.
        var files = !byKey && call != PitchCalls.No && state != PitchStates.Filed
            && await IssuePreApprovalController.LevelRefusalAsync(
                db, access, seen.Project!, null, PreApprovalLevels.PreApproved, ct) is null;

        long? epicId = null;
        if (files)
        {
            var playbooks = await db.Playbooks.Include(p => p.FromStatus)
                .Where(p => p.ProjectId == null || p.ProjectId == seen.ProjectId).ToListAsync(ct);
            var row = Dispatch.MatchWeave(playbooks, seen.ProjectId);
            if (row is null)
                return BadRequest($"{seen.Project!.Key} has no playbook row for an epic - add one on the Playbooks page first");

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

            // A refusal - a full column, say - leaves the transaction uncommitted.
            if (created.Result is not CreatedAtActionResult { Value: IssueDto dto }) return created.Result!;

            IssueKey.TryParse(dto.Key, out var projectKey, out var number);
            epicId = await db.Issues.WithKey(projectKey, number).Select(i => i.Id).SingleAsync(ct);
        }

        // Read tracked only now: CreateIssueAsync clears the change tracker
        // when it retries a number collision.
        var pitch = await db.Pitches.SingleAsync(p => p.Id == id, ct);
        var now = time.GetUtcNow();

        if (epicId is not null)
        {
            pitch.State = PitchStates.Filed;
            pitch.IssueId = epicId;
        }
        else if (!byKey && call == PitchCalls.No && state == PitchStates.Waiting)
        {
            pitch.State = PitchStates.TurnedDown;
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
        if (transaction is not null) await transaction.CommitAsync(ct);

        return await PitchesController.ReadAsync(db, access, id, ct) is { } read ? read : NotFound();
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
}
