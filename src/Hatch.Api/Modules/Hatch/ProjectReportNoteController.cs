using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The report note on a project: the few sentences a person writes for its progress report.
/// See <see cref="EfHatchProjectReportNote"/>. The progress reads carry it on their rows
/// where it was written inside the row's period.
/// </summary>
/// <remarks>
/// The attributes are on each action, as <see cref="ProjectsController"/> has them: a key
/// may read the note, and only a person may write it. Any person whose scope holds the
/// project may, whatever their role on it.
/// </remarks>
[ApiController]
[Route("api/projects")]
public class ProjectReportNoteController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>The project's note, or all three fields null where none is written.</summary>
    [HttpGet("{id:int}/report-note")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<ProjectReportNoteDto>> GetReportNote(int id, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        var note = await db.ProjectReportNotes.AsNoTracking().FirstOrDefaultAsync(n => n.ProjectId == id, ct);

        return ToDto(note);
    }

    /// <summary>
    /// Saves the note, trimmed; null, empty or whitespace clears it. Every save stamps who and
    /// when, also where the words are the ones already held: pressing Save says they still stand.
    /// </summary>
    /// <remarks>
    /// Person only, and checked in the action as well as declared in the attribute:
    /// <c>RoleGate</c> is off wherever the wall is, and a keyless runner that named itself is
    /// refused here too.
    /// </remarks>
    [HttpPut("{id:int}/report-note")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectReportNoteDto>> PutReportNote(
        int id, ProjectReportNoteRequest request, CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
        {
            return new ObjectResult("a project's report note is a person's to write, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };
        }

        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        var text = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (text is { Length: > ProjectReportNoteRequest.MaxLength })
            return BadRequest($"a report note is at most {ProjectReportNoteRequest.MaxLength} characters");

        var note = await db.ProjectReportNotes.FirstOrDefaultAsync(n => n.ProjectId == id, ct);

        if (text is null)
        {
            if (note is not null) db.ProjectReportNotes.Remove(note);
            note = null;
        }
        else
        {
            var by = await caller.ActorNameAsync(ct);
            var now = time.GetUtcNow();

            if (note is null)
            {
                note = new EfHatchProjectReportNote { ProjectId = id, Note = text, WrittenBy = by, WrittenAt = now };
                db.ProjectReportNotes.Add(note);
            }
            else
            {
                note.Note = text;
                note.WrittenBy = by;
                note.WrittenAt = now;
            }
        }

        await db.SaveChangesAsync(ct);

        return ToDto(note);
    }

    private static ProjectReportNoteDto ToDto(EfHatchProjectReportNote? note) =>
        new(note?.Note, note?.WrittenBy, note?.WrittenAt);
}
