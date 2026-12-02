using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// HA-2972 fixed the upgrade to leave a ticket whole where part of its history
/// was written under <c>operator</c>, rather than reading it as the board's
/// own. A board that ran the old step - <see cref="IssueTextSplit"/> as it
/// stood at <c>8280d99</c> - has already moved such a ticket's texts, and the
/// step never reads a ticket again once it has moved it. This puts those
/// tickets back.
///
/// <para>Runs straight after <see cref="IssueTextSplit"/>, in the same
/// migrate-mode step, over the real database. It selects by two loose, text-
/// free conditions - a ticket <see cref="IssueTextSplit"/> split and has not
/// yet been put back, or a ticket the old step left whole under a mark that
/// named <c>operator</c> - and only once a batch is loaded does it read the
/// history closely enough to say whether a person changed the ticket since,
/// in which case it is left exactly as it is.</para>
///
/// <para>It never assigns <see cref="EfHatchIssue.UpdatedAt"/> and writes no
/// <c>redescribed</c> or <c>respecified</c> event: one <c>texts_put_back</c>
/// event, by the board, says what moved, beside the <c>texts_split</c> event
/// it answers, which stays. The log names no issue and prints no text.</para>
/// </summary>
internal static class IssueTextPutBack
{
    private const int BatchSize = 100;

    internal static async Task RunAsync(HatchContext db, DateTimeOffset now, ILogger logger, CancellationToken ct)
    {
        var counts = new Counts();
        long after = 0;
        var batch = 0;

        while (true)
        {
            var ids = await db.Issues.AsNoTracking()
                .Where(i => i.Id > after
                    && (i.CreatedBy == CallerIdentity.Unattributed
                        || db.IssueEvents.Any(e => e.IssueId == i.Id && e.Kind == EfHatchIssueEvent.Redescribed && e.Actor == CallerIdentity.Unattributed))
                    && ((db.IssueEvents.Any(e => e.IssueId == i.Id && e.Kind == EfHatchIssueEvent.TextsSplit)
                            && !db.IssueEvents.Any(e => e.IssueId == i.Id && e.Kind == EfHatchIssueEvent.TextsPutBack))
                        || i.LeftWholeReason == LeftWholeReasons.PersonAfterSession
                        || (i.LeftWholeReason == LeftWholeReasons.SharedName && i.LeftWholeName == CallerIdentity.Unattributed)))
                .OrderBy(i => i.Id)
                .Select(i => i.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (ids.Count == 0) break;

            batch++;
            try
            {
                await WalkAsync(db, ids, now, counts, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(
                    e, "Putting old issue texts back failed in batch {Batch}, issue ids {First} to {Last}. The batches before it are saved, and the next migrate-mode start takes the rest.",
                    batch, ids[0], ids[^1]);
                throw;
            }

            db.ChangeTracker.Clear();
            after = ids[^1];
        }

        if (counts.Read == 0)
        {
            logger.LogInformation("Putting old issue texts back: there was nothing to read.");
            return;
        }

        logger.LogInformation(
            "Putting old issue texts back: put back {PutBack}, left because changed {Changed}, marks changed {MarksChanged}.",
            counts.PutBack, counts.Changed, counts.MarksChanged);
    }

    private static async Task WalkAsync(HatchContext db, List<long> ids, DateTimeOffset now, Counts counts, CancellationToken ct)
    {
        var issues = await db.Issues.Where(i => ids.Contains(i.Id)).ToListAsync(ct);

        var splits = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.TextsSplit)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .Select(e => new { e.IssueId, e.At, e.Id, e.Payload })
                .ToListAsync(ct))
            .GroupBy(e => e.IssueId)
            .ToDictionary(g => g.Key, g => g.First());

        var putBack = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.TextsPutBack)
                .Select(e => e.IssueId)
                .ToListAsync(ct))
            .ToHashSet();

        var edits = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && (e.Kind == EfHatchIssueEvent.Redescribed || e.Kind == EfHatchIssueEvent.Respecified))
                .OrderBy(e => e.At).ThenBy(e => e.Id)
                .Select(e => new { e.IssueId, e.Actor, e.Kind, e.At, e.Id })
                .ToListAsync(ct))
            .ToLookup(e => e.IssueId);

        var rows = await db.IssueBreakdowns.Where(b => ids.Contains(b.IssueId)).ToDictionaryAsync(b => b.IssueId, ct);

        foreach (var issue in issues)
        {
            counts.Read++;
            rows.TryGetValue(issue.Id, out var row);
            var theseEdits = edits[issue.Id].ToList();

            if (splits.TryGetValue(issue.Id, out var split) && !putBack.Contains(issue.Id))
            {
                if (!TryParsePayload(split.Payload, out var from, out var to))
                {
                    counts.Changed++;
                    continue;
                }

                var splitAt = (split.At, split.Id);
                var operatorWroteBefore = issue.CreatedBy == CallerIdentity.Unattributed
                    || theseEdits.Any(e => e.Kind == EfHatchIssueEvent.Redescribed && e.Actor == CallerIdentity.Unattributed && IsBefore((e.At, e.Id), splitAt));
                if (!operatorWroteBefore) continue;

                var laterEdit = theseEdits.Any(e => IsAfter((e.At, e.Id), splitAt));
                var textsDiffer = !string.Equals(issue.Description, to.Description, StringComparison.Ordinal)
                    || !string.Equals(issue.Specification, to.Specification, StringComparison.Ordinal);

                if (laterEdit || textsDiffer)
                {
                    counts.Changed++;
                    continue;
                }

                PutBack(db, issue, row, from, now);
                counts.PutBack++;
                continue;
            }

            if (issue.LeftWholeReason == LeftWholeReasons.PersonAfterSession
                || (issue.LeftWholeReason == LeftWholeReasons.SharedName && issue.LeftWholeName == CallerIdentity.Unattributed))
            {
                var operatorWrote = issue.CreatedBy == CallerIdentity.Unattributed
                    || theseEdits.Any(e => e.Kind == EfHatchIssueEvent.Redescribed && e.Actor == CallerIdentity.Unattributed);
                if (!operatorWrote) continue;

                issue.LeftWholeReason = LeftWholeReasons.UnknownWriter;
                issue.LeftWholeName = CallerIdentity.Unattributed;
                counts.MarksChanged++;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The description goes back to <paramref name="from"/>'s, naming no
    /// writer. The Specification follows only where <paramref name="from"/>
    /// held none - the split filled it, so it is blank again, naming no
    /// writer; one already held keeps what it has, since the split never
    /// touched it. The breakdown row follows the Specification: made where
    /// one is held and none exists, refreshed where one is held and a row
    /// does, removed where none is held. The ticket is marked left whole for
    /// the unknown writer <c>operator</c>, and one event says it all.
    /// </summary>
    private static void PutBack(HatchContext db, EfHatchIssue issue, EfHatchIssueBreakdown? row, Texts from, DateTimeOffset now)
    {
        var before = new Texts(issue.Description, issue.Specification);

        issue.Description = from.Description;
        issue.DescriptionWrittenBy = null;
        issue.DescriptionWrittenByKind = null;

        if (string.IsNullOrWhiteSpace(from.Specification))
        {
            issue.Specification = from.Specification;
            issue.SpecificationWrittenBy = null;
            issue.SpecificationWrittenByKind = null;
        }

        issue.LeftWholeReason = LeftWholeReasons.UnknownWriter;
        issue.LeftWholeName = CallerIdentity.Unattributed;

        if (string.IsNullOrWhiteSpace(issue.Specification))
        {
            if (row is not null) db.IssueBreakdowns.Remove(row);
        }
        else if (row is null)
        {
            db.IssueBreakdowns.Add(new EfHatchIssueBreakdown
            {
                Issue = issue,
                Description = issue.Description,
                Specification = issue.Specification,
            });
        }
        else
        {
            row.Description = issue.Description;
        }

        var payload = new { from = before, to = new Texts(issue.Description, issue.Specification) };
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = ReflectionCadenceJob.Actor,
            Kind = EfHatchIssueEvent.TextsPutBack,
            Payload = JsonSerializer.Serialize(payload, Camel),
            At = now,
        });
    }

    private static bool IsBefore((DateTimeOffset At, long Id) a, (DateTimeOffset At, long Id) b) =>
        a.At < b.At || (a.At == b.At && a.Id < b.Id);

    private static bool IsAfter((DateTimeOffset At, long Id) a, (DateTimeOffset At, long Id) b) =>
        a.At > b.At || (a.At == b.At && a.Id > b.Id);

    /// <summary>The split event's <c>from</c> and <c>to</c>, each a description and a Specification. False where either will not parse.</summary>
    private static bool TryParsePayload(string? payload, out Texts from, out Texts to)
    {
        from = to = new Texts("", "");
        if (payload is null) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            return TrySide(doc.RootElement, "from", out from) && TrySide(doc.RootElement, "to", out to);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TrySide(JsonElement root, string property, out Texts texts)
    {
        texts = new Texts("", "");
        if (!root.TryGetProperty(property, out var side) || side.ValueKind != JsonValueKind.Object) return false;
        if (!side.TryGetProperty("description", out var d) || d.ValueKind != JsonValueKind.String) return false;
        if (!side.TryGetProperty("specification", out var s) || s.ValueKind != JsonValueKind.String) return false;

        texts = new Texts(d.GetString()!, s.GetString()!);
        return true;
    }

    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Texts(string Description, string Specification);

    private sealed class Counts
    {
        public int Read, PutBack, Changed, MarksChanged;
    }
}
