using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A file put onto an issue: stored under the issue's project and linked at the
/// end of its description, in one save.
/// </summary>
[ApiController]
[Route("api/issues/{key}/attachments")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueAttachmentsController(HatchContext db, TimeProvider time, ICallerIdentity caller) : ControllerBase
{
    /// <summary>
    /// Uploads one file onto the issue. The issue is looked up before the file
    /// is judged, so an unknown or out-of-scope key is a 404 whatever the
    /// request holds, short of a body the server cuts off for its size:
    /// <see cref="RefuseOversizeUploadAttribute"/> refuses that one before the
    /// lookup. Two uploads at once can race on the description, as two edits of
    /// it can.
    /// </summary>
    /// <remarks>
    /// <paramref name="file"/> is nullable for the reason given on
    /// <see cref="AttachmentsController.PostAttachment"/>.
    /// </remarks>
    [HttpPost]
    [RequestSizeLimit(AttachmentsController.MaxBytes + 64 * 1024)]
    [RefuseOversizeUpload]
    public async Task<ActionResult<AttachmentDto>> PostIssueAttachment(string key, IFormFile? file, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var now = time.GetUtcNow();
        var (row, refusal) = await AttachmentsController.ReadAsync(file, issue.ProjectId, await caller.PersonIdAsync(ct), now, ct);
        if (row is null) return BadRequest(refusal);

        var from = issue.Description;
        var to = Append(from, AmbitionShape.Link(new ShapeFile(row.Id, row.FileName, row.ContentType)));
        if (to.Length > EfHatchIssue.MaxDescriptionLength)
            return BadRequest($"That file's link would make the description longer than {EfHatchIssue.MaxDescriptionLength} characters.");

        var actor = await caller.ActorNameAsync(ct);

        db.Attachments.Add(row);
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.Redescribed,
            Payload = JsonSerializer.Serialize(new { from, to }),
            At = now,
        });
        issue.Description = to;
        IssueTextWriters.SetDescription(issue, await IssueTextWriters.CallerAsync(caller, ct), to);
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return AttachmentsController.ToDto(row);
    }

    /// <summary>
    /// <paramref name="block"/> after <paramref name="value"/>, with one blank
    /// line between. Must agree with <c>appendBlock</c> in the web app's
    /// <c>lib/descriptionImage.ts</c>, which does not handle CRLF either.
    /// </summary>
    internal static string Append(string value, string block)
    {
        if (string.IsNullOrWhiteSpace(value)) return block;
        if (value.EndsWith("\n\n", StringComparison.Ordinal)) return value + block;
        if (value.EndsWith('\n')) return value + "\n" + block;
        return value + "\n\n" + block;
    }
}
