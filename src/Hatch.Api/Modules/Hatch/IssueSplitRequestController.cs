using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's mark on a ticket to be split - see <see cref="EfHatchIssue.SplitAskedAt"/>. A person sets it, takes it
/// back, and a session that holds the ticket's claim may decline it. What the board does with a marked ticket is
/// <see cref="Dispatch"/>'s.
/// </summary>
/// <remarks>
/// <para>Its own controller, cut the way <see cref="IssueDesignController"/> is: no class-level attribute, so the
/// writes below inherit no key acceptance. Deciding that a ticket wants splitting is a person's call, not an agent's;
/// only the decline is open to a key, and only one that holds the claim.</para>
///
/// <para>The mark names a question - an open one on the ticket, or one filed in the same save from words - which is
/// what a split is asked to answer. It ends by itself: see <see cref="SplitRequests"/>, which every write that ends
/// it goes through. Setting it resumes a stalled or held ticket.</para>
///
/// <para>Reading is open: <see cref="IssueDto"/> and <see cref="IssueCardDto"/> carry the mark, the question's id
/// and its words.</para>
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueSplitRequestController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Mark the ticket to be split - see <see cref="SplitRequestBody"/>.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NotAPerson"/> first and unconditionally. A ticket already marked is returned as it is,
    /// whatever the body, and nothing is written: to change the question, take the mark back and set it again.</para>
    ///
    /// <para>Refused, in one sentence and with <c>409</c>, on a ticket that is finished, set aside, parked, in a
    /// protected column or that has tickets under it - in the words <see cref="SplitRefusals"/> gives the split
    /// itself.</para>
    /// </remarks>
    [HttpPut("{key}/split-request")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PutSplitRequest(string key, SplitRequestBody request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).Include(i => i.Status).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var now = time.GetUtcNow();
        if (issue.SplitAskedAt is not null)
            return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);

        var words = request.Words?.Trim();
        if ((request.QuestionId is null) == string.IsNullOrEmpty(words))
            return BadRequest("send either questionId or words, and not both");
        if (words is { Length: > EfHatchComment.MaxBodyLength })
            return BadRequest($"a question is at most {EfHatchComment.MaxBodyLength} characters");

        var canonical = IssueKey.Format(issue.Project!.Key, issue.Number);
        var column = issue.Status!;
        if (column.IsDeferred) return Conflict(SplitRefusals.SetAside(canonical, "split"));
        if (column.IsTerminal) return Conflict(SplitRefusals.Finished(canonical, "split"));
        if (column.IsProtected) return Conflict(SplitRefusals.Protected(canonical, column.Name, "split"));

        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        if (tree.IsParked(issue.Id)) return Conflict(SplitRefusals.Parked(canonical, "split"));

        if (await db.Issues.IgnoreQueryFilters().BoardsOnly().AnyAsync(c => c.ParentId == issue.Id, ct))
            return Conflict(SplitRefusals.HasChildrenToMark(canonical));

        var actor = await caller.ActorNameAsync(ct);

        EfHatchComment question;
        if (request.QuestionId is { } questionId)
        {
            // Open: on this ticket, not set aside, and with no answer yet.
            var open = await db.Comments.FirstOrDefaultAsync(
                c => c.Id == questionId && c.IssueId == issue.Id && c.Kind == EfHatchComment.Question
                    && c.AskedAgainId == null && !db.Comments.Any(a => a.AnswersId == c.Id), ct);
            if (open is null) return BadRequest($"{questionId} is not an open question on {canonical}");
            question = open;
        }
        else
        {
            question = QuestionAsks.Stage(db, issue.Id, actor, ActorKind.Person, words!, null, null, null, null, now);
        }

        issue.SplitAskedAt = now;
        issue.SplitAskedQuestion = question;
        issue.UpdatedAt = now;

        // A person asked again, so a stall or a hold from before lets go in the same save. One made after counts.
        IssueHolds.Stage(issue, false, actor, now);

        // The question's id is not known until it is saved, so the event is written after the save, in the same
        // transaction where the provider has one.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.SaveChangesAsync(ct);
        issue.Events.Add(IssueMoves.Event(actor, EfHatchIssueEvent.SplitAsked, new { questionId = question.Id }, now));
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// Take the mark back. An unmarked ticket writes nothing.
    /// </summary>
    [HttpDelete("{key}/split-request")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> DeleteSplitRequest(string key, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var now = time.GetUtcNow();
        if (SplitRequests.End(issue, SplitRequests.Withdrawn, await caller.ActorNameAsync(ct), now) is { } ended)
        {
            issue.Events.Add(ended);
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// A session says it will not split the ticket, and why.
    /// </summary>
    /// <remarks>
    /// <para>For a key that holds the live claim on the ticket. A token that is sent must match, as
    /// <see cref="IssueReleaseNoteController"/> proves it; with none - a session never holds one - the claim held
    /// under the calling key's own name is proof, as a split proves it. A person holds no claim and is refused. Adds one comment
    /// with the reason and one <c>split_declined</c> event, clears the mark, and leaves the question open: the
    /// person still wants it answered.</para>
    /// </remarks>
    [HttpPost("{key}/split-request/declined")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PostSplitDeclined(
        string key, SplitDeclinedRequest request, [FromQuery] Guid? heldToken, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (!await caller.IsProgramAsync(ct))
            return StatusCode(StatusCodes.Status403Forbidden, "declining a split is a session's, for the ticket it holds the claim on; a person takes the mark back");

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        if (!claims.IsLive(ClaimSnapshot.Of(issue), now))
            return Conflict($"{key} holds no live claim, so there is nothing for this token to match");

        // A session never holds the token - only its runner does - so the key's own name on the live claim is proof
        // enough, as it is for a split. A token that is sent must still match.
        if (heldToken is null)
        {
            if (!string.Equals(issue.ClaimedBy, actor, StringComparison.Ordinal))
                return Conflict($"{key}'s live claim is held by another key, so this one cannot decline for it");
        }
        else if (issue.ClaimToken != heldToken)
        {
            return Conflict($"{key}'s live claim does not match this token");
        }

        if (issue.SplitAskedAt is null) return Conflict($"{key} is not marked to be split, so there is nothing to decline");

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason)) return BadRequest("a decline needs its reason");
        if (reason.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"a reason is at most {EfHatchComment.MaxBodyLength} characters");

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = actor,
            AuthorKind = ActorKind.Key,
            Body = reason,
            Kind = EfHatchComment.Note,
            CreatedAt = now,
        });

        // The comment row is the record of the words; the event says only that the mark was declined.
        issue.Events.Add(IssueMoves.Event(actor, EfHatchIssueEvent.SplitDeclined, null, now));
        issue.SplitAskedAt = null;
        issue.SplitAskedQuestionId = null;
        issue.SplitAskedQuestion = null;
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// A person, not a key - see <see cref="IssueDesignController"/>.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("marking a ticket to be split is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
