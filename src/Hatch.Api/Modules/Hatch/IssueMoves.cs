using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Who a move is made by: the name its events carry, and what that person may do.</summary>
/// <param name="Actor">The name on the events the move writes.</param>
/// <param name="Setter">The person a start is recorded against, or null for a key or for no one.</param>
/// <param name="Approves">Whether the person is an owner or approver of the issue's project. Asked only for a move into a protected column.</param>
/// <param name="IsProgram">A key, which is never let into a protected column.</param>
public sealed record MovingPerson(
    string Actor, Guid? Setter, Func<CancellationToken, Task<bool>> Approves, bool IsProgram = false)
{
    /// <summary>The person is a known owner or approver, or is not.</summary>
    public static MovingPerson Of(string actor, Guid? setter, bool approves) =>
        new(actor, setter, _ => Task.FromResult(approves));
}

/// <summary>How a move came out.</summary>
public abstract record MoveResult
{
    private MoveResult() { }

    /// <summary>The issue is in the column, saved, with what follows from it.</summary>
    public sealed record Moved : MoveResult;

    /// <summary>The issue was not in the column the caller last saw, so nothing moved. <paramref name="Words"/> says where it is.</summary>
    public sealed record Stale(string Words) : MoveResult;

    /// <summary>
    /// A rule refused the move and nothing changed. <paramref name="Status"/> is the HTTP status the move route answers it
    /// with, and <paramref name="Body"/> what it answers (a sentence, or the work-in-progress refusal's own body).
    /// </summary>
    /// <param name="Words">The refusal as one sentence.</param>
    public sealed record Refused(int Status, object Body, string Words) : MoveResult
    {
        public Refused(int status, string words) : this(status, words, words) { }
    }
}

/// <summary>
/// The move of an issue into a column, with every rule that goes with it: the one body that the issue page's
/// move route and a press in a chat run both call, so a door cannot move a ticket differently from another.
/// </summary>
/// <remarks>
/// The route passes its own <c>wipOverride</c> and the neighbours the card was dropped between; a press passes
/// false and none, being a person without an override. What belongs to a request alone
/// (the claim check, whether the caller may override, the column lookup) stays with the route.
/// </remarks>
public sealed class IssueMoves(
    HatchContext db, IActorDirectory actors, IssueClaims claims, RankService ranks, TimeProvider time,
    ChangelogMessages? chat = null, Dispatch? dispatch = null)
{
    /// <summary>
    /// Moves <paramref name="issue"/> (loaded tracked, with its project) into <paramref name="status"/>, in the
    /// order the route always has: the precondition, the protected column, the merge column, the work-in-progress
    /// gate, then the column's side effects, the rank, the save, and the changelog.
    /// </summary>
    /// <param name="fromStatusId">The column the caller last saw the issue in; where it is anywhere else, nothing moves. Null for no precondition.</param>
    /// <param name="named">The key as the caller wrote it, for the sentence that says where the issue is. Null for its own.</param>
    /// <param name="after">The card the issue lands below, or null.</param>
    /// <param name="before">The card the issue lands above, or null.</param>
    public async Task<MoveResult> MoveAsync(
        EfHatchIssue issue, EfHatchStatus status, int? fromStatusId, MovingPerson who, bool wipOverride,
        long? after, long? before, CancellationToken ct, string? named = null)
    {
        var justClosed = new List<EfHatchIssue>();

        if (fromStatusId is { } expected && issue.StatusId != expected)
        {
            var current = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == issue.StatusId, ct);
            return new MoveResult.Stale($"{named ?? await KeyOfAsync(issue, ct)} is in {current?.Name ?? "another column"} now - nothing moved");
        }

        if (issue.StatusId != status.Id)
        {
            if (await ProtectedMoveRefusalAsync(issue.Project!, status, who, ct) is { } forbidden)
                return new MoveResult.Refused(StatusCodes.Status403Forbidden, forbidden);
            if (MergeColumnRefusal(issue, status) is { } mergeRefusal)
                return new MoveResult.Refused(StatusCodes.Status400BadRequest, mergeRefusal);

            var now = time.GetUtcNow();
            var gate = new WipGate(db, actors, claims, now, dispatch);
            var wip = await gate.AdmitAsync(issue, status.Id, issue.Type, issue.ParentId, wipOverride, ct);
            if (wip.Kind == WipVerdictKind.Refused) return new MoveResult.Refused(StatusCodes.Status409Conflict, wip.Refusal!, wip.Refusal!.Error);

            var actor = who.Actor;
            var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
            var from = statuses.FirstOrDefault(s => s.Id == issue.StatusId);
            issue.Events.Add(Event(actor, EfHatchIssueEvent.StatusChanged, IssueEventPayload.StatusChanged(from, status), now));
            if (wip.Kind == WipVerdictKind.Overridden)
                foreach (var over in wip.Overrides)
                    issue.Events.Add(Event(actor, EfHatchIssueEvent.WipOverridden, WipOverriddenPayload(over, status.Name), now));
            issue.UpdatedAt = now;

            Starts.Record(issue, from is not null && Columns.CrossesStart(statuses, from.Id, status.Id), who.Setter, now);

            issue.StatusId = status.Id;
            issue.ClosedAt = Columns.ClosedAt(from, status, now, issue.ClosedAt);
            SplitRequests.EndForMoveAndRecord(issue, status, actor, now);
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

        return new MoveResult.Moved();
    }

    /// <summary>
    /// A live owner or approver of the project, never a program (docs/hatch.md, "Non-goals"). Null when
    /// <paramref name="target"/> is not protected, so an ordinary move skips both checks. The rule is
    /// <see cref="SetterAuthority.MayMoveInto"/>, which <see cref="ProjectAccess.CanMoveIntoAsync"/> calls too,
    /// asked of the person the move is made by and not of the request's caller.
    /// </summary>
    internal static async Task<string?> ProtectedMoveRefusalAsync(
        EfHatchProject project, EfHatchStatus target, MovingPerson who, CancellationToken ct)
    {
        if (!target.IsProtected) return null;

        if (who.IsProgram)
            return "moving work into a protected column is an owner's or approver's call, not an agent's";

        if (SetterAuthority.MayMoveInto(target, await who.Approves(ct))) return null;

        return $"only an owner or approver of {project.Key} may move work into \"{target.Name}\"";
    }

    /// <summary>400 for a move into a column that merges the pull request, when the issue carries none.</summary>
    internal static string? MergeColumnRefusal(EfHatchIssue issue, EfHatchStatus target) =>
        target.MergesPullRequest && string.IsNullOrWhiteSpace(issue.PullRequestUrl)
            ? $"\"{target.Name}\" merges the pull request, and this issue has none recorded"
            : null;

    internal static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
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
    internal static object WipOverriddenPayload(WipOverride over, string to) =>
        over.Project is { } project
            ? new { limit = over.Limit, owed = over.Load, to, project }
            : over.Epic is { } epic
                ? new { limit = over.Limit, load = over.Load, to, epic }
                : new { limit = over.Limit, load = over.Load, to };

    private async Task<string> KeyOfAsync(EfHatchIssue issue, CancellationToken ct) =>
        IssueKey.Format(
            issue.Project?.Key ?? await db.Projects.Where(p => p.Id == issue.ProjectId).Select(p => p.Key).SingleAsync(ct),
            issue.Number);
}
