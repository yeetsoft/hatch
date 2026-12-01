using Microsoft.EntityFrameworkCore;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Who last wrote an issue's description and its Specification. The pair on the
/// issue - a name and a kind - says who wrote the text last, and nothing of who
/// wrote it first. Null in both means nobody is named: text written before the
/// pair existed, text the board composed itself, or no text.
/// </summary>
internal static class IssueTextWriters
{
    /// <summary>The caller as a writer: the actor's name, and whether it is a key or a person.</summary>
    internal static async Task<Writer> CallerAsync(ICallerIdentity caller, CancellationToken ct) =>
        new(await caller.ActorNameAsync(ct), await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person);

    /// <summary>
    /// Names <paramref name="writer"/> over the description, or nobody where
    /// <paramref name="description"/> is empty - an empty text has nobody's
    /// words in it.
    /// </summary>
    internal static void SetDescription(EfHatchIssue issue, Writer writer, string description)
    {
        var empty = string.IsNullOrWhiteSpace(description);
        issue.DescriptionWrittenBy = empty ? null : writer.Name;
        issue.DescriptionWrittenByKind = empty ? null : writer.Kind;
    }

    /// <summary>The same for the Specification.</summary>
    internal static void SetSpecification(EfHatchIssue issue, Writer writer, string specification)
    {
        var empty = string.IsNullOrWhiteSpace(specification);
        issue.SpecificationWrittenBy = empty ? null : writer.Name;
        issue.SpecificationWrittenByKind = empty ? null : writer.Kind;
    }

    // ---- The breakdown an issue last had ----
    //
    // One row per issue that has a Specification, in IssueBreakdowns: the
    // description the Specification was written from, the Specification as a
    // session wrote it, and whether a person has changed it since. These stage
    // changes on the context and the caller saves them with the issue.

    /// <summary>
    /// An issue filed with a Specification: both texts as filed, unmarked.
    /// Nothing where the Specification is empty. Returns the row staged, so a
    /// caller that retries a failed mint can detach it with the issue.
    /// </summary>
    internal static EfHatchIssueBreakdown? RecordFiled(HatchContext db, EfHatchIssue issue)
    {
        if (string.IsNullOrWhiteSpace(issue.Specification)) return null;

        var row = new EfHatchIssueBreakdown
        {
            Issue = issue,
            Description = issue.Description,
            Specification = issue.Specification,
        };
        db.IssueBreakdowns.Add(row);
        return row;
    }

    /// <summary>
    /// A key rewrote the Specification while the issue stands left of the
    /// column where code is written: the record takes the new Specification
    /// and <paramref name="description"/>, and the mark is cleared.
    /// </summary>
    internal static async Task RecordKeyRespecifiedAsync(
        HatchContext db, EfHatchIssue issue, string description, CancellationToken ct)
    {
        var row = await db.IssueBreakdowns.FirstOrDefaultAsync(b => b.IssueId == issue.Id, ct);
        if (row is null)
        {
            db.IssueBreakdowns.Add(new EfHatchIssueBreakdown
            {
                Issue = issue,
                Description = description,
                Specification = issue.Specification,
            });
            return;
        }

        row.Description = description;
        row.Specification = issue.Specification;
        row.ChangedByPerson = false;
    }

    /// <summary>A person changed the Specification: the texts stay, the mark is set - where a row exists.</summary>
    internal static async Task MarkChangedByPersonAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var row = await db.IssueBreakdowns.FirstOrDefaultAsync(b => b.IssueId == issueId, ct);
        if (row is not null) row.ChangedByPerson = true;
    }

    /// <summary>The Specification was cleared: the row goes.</summary>
    internal static async Task RemoveBreakdownAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var row = await db.IssueBreakdowns.FirstOrDefaultAsync(b => b.IssueId == issueId, ct);
        if (row is not null) db.IssueBreakdowns.Remove(row);
    }

    /// <summary>
    /// The description a session was handed: where <paramref name="key"/> holds
    /// the issue's live claim, the <c>from</c> of the first saved
    /// <c>redescribed</c> event at or after the claim began - the description
    /// as it stood when the session took the issue, whoever changed it since -
    /// otherwise <paramref name="descriptionBefore"/>, the description held
    /// before this edit.
    /// </summary>
    internal static async Task<string> HandedDescriptionAsync(
        HatchContext db, IssueClaims claims, EfHatchIssue issue, string actor, string descriptionBefore,
        DateTimeOffset now, CancellationToken ct)
    {
        if (issue.ClaimedBy != actor
            || issue.ClaimedAt is not { } claimedAt
            || !claims.IsLive(ClaimSnapshot.Of(issue), now))
            return descriptionBefore;

        var payload = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Redescribed && e.At >= claimedAt)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => e.Payload)
            .FirstOrDefaultAsync(ct);
        if (payload is null) return descriptionBefore;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("from", out var from) && from.ValueKind == System.Text.Json.JsonValueKind.String
                ? from.GetString()!
                : descriptionBefore;
        }
        catch (System.Text.Json.JsonException)
        {
            return descriptionBefore;
        }
    }

    internal readonly record struct Writer(string Name, string Kind);
}
