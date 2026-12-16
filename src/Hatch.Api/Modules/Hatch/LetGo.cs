using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The runner that let an issue go last, and when - see <see cref="LetGo.By"/>.</summary>
public sealed record LetGoBy(string Runner, DateTimeOffset At);

/// <summary>
/// One definition of "let go", used by everything that asks - see
/// <see cref="WorkDto.LetGo"/> for what the count means. Two callers ask
/// the same thing for different reasons: <see cref="WorkController"/> for a
/// single named issue, and <see cref="Dispatch.ScanAsync"/> for however many a
/// pass is judging at once.
/// </summary>
public static class LetGo
{
    /// <summary>
    /// How many increments in a row let this ticket go without moving it: its
    /// releases, newest first, whose outcome was <see cref="ClaimOutcomes.Dropped"/>,
    /// counted back to the first release whose outcome was
    /// <see cref="ClaimOutcomes.Worked"/> or <see cref="ClaimOutcomes.Recused"/>,
    /// a status change, a person's resume, or an answer a person wrote -
    /// whichever comes first. A release with no outcome or an outcome of
    /// <see cref="ClaimOutcomes.Unservable"/>, <see cref="ClaimOutcomes.Abandoned"/>,
    /// <see cref="ClaimOutcomes.Unstarted"/> or <see cref="ClaimOutcomes.UsageLimited"/> (or preempted), a hold, an
    /// answer written by a lapse, and a drop marked as having spent nothing
    /// (see <see cref="SpentNothing"/>), are skipped rather than counted or
    /// stopped at.
    /// </summary>
    public static int Count(IEnumerable<(string Kind, string? Payload)> eventsNewestFirst)
    {
        var letGo = 0;
        foreach (var e in eventsNewestFirst)
        {
            if (e.Kind == EfHatchIssueEvent.StatusChanged || e.Kind == EfHatchIssueEvent.Resumed) break;

            if (e.Kind == EfHatchIssueEvent.ClaimReleased)
            {
                var outcome = ReleaseOutcome(e.Payload);
                if (outcome == ClaimOutcomes.Dropped)
                {
                    if (IsSpentNothing(e.Payload)) continue; // the session spent nothing: neither a drop nor a stop
                    letGo++;
                    continue;
                }
                if (outcome == ClaimOutcomes.Worked || outcome == ClaimOutcomes.Recused) break;
                if (outcome == ClaimOutcomes.Unservable) continue; // unservable: skipped over, as preempted is
                if (outcome == ClaimOutcomes.Abandoned) continue; // abandoned: the loop died, the increment did not choose
                if (outcome == ClaimOutcomes.Unstarted) continue; // unstarted: the agent never ran, so there was nothing to let go
                if (outcome == ClaimOutcomes.UsageLimited) continue; // usage-limited: the account ran out of usage, the increment did not choose
                continue; // no outcome: skipped over, neither counted nor stopped at
            }

            if (e.Kind == EfHatchIssueEvent.Answered)
            {
                if (!IsLapsedAnswer(e.Payload)) break;
                continue; // an answer written by a lapse: skipped over, the same as a bare release
            }
        }

        return letGo;
    }

    /// <summary>The single-issue query <see cref="Count"/> is run against, for a named dispatch.</summary>
    public static async Task<int> ForIssueAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var events = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issueId)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.Kind, e.Payload })
            .ToListAsync(ct);

        return Count(events.Select(e => (e.Kind, e.Payload)));
    }

    /// <summary>
    /// The same count for however many issues a scan is judging at once - one
    /// query over the marked issues' events, grouped, with <see cref="Count"/>
    /// run once a group. Issues absent from <paramref name="issueIds"/> cost
    /// nothing; a scan asks only for the ones it marked.
    /// </summary>
    /// <param name="ignoreFilters">
    /// Read the trail whatever the caller's scope hides, for a count that is the
    /// house's rather than the reader's - the WIP load's, which judges every
    /// project's stalled issues. Never part of anything a reader is shown.
    /// </param>
    public static async Task<Dictionary<long, int>> CountsAsync(
        HatchContext db, IReadOnlyList<long> issueIds, CancellationToken ct, bool ignoreFilters = false)
    {
        var trail = ignoreFilters ? db.IssueEvents.IgnoreQueryFilters().BoardsOnly() : db.IssueEvents;
        var events = await trail.AsNoTracking()
            .Where(e => issueIds.Contains(e.IssueId))
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.IssueId, e.Kind, e.Payload })
            .ToListAsync(ct);

        return events
            .GroupBy(e => e.IssueId)
            .ToDictionary(g => g.Key, g => Count(g.Select(e => (e.Kind, e.Payload))));
    }

    /// <summary>
    /// Who let this ticket go most recently, if nothing has happened to it
    /// since that would make the drop stale. Walks the trail newest first: a
    /// release with outcome <see cref="ClaimOutcomes.Dropped"/> that names its
    /// runner is the record; the first release that is anything else (worked,
    /// preempted, recused, unservable, unstarted, usage-limited, no outcome), the first status change, or the first
    /// answer a person wrote, or the first resume, means there is none. Takes,
    /// lapses, holds, clears, comments and drops marked as having spent nothing
    /// (see <see cref="SpentNothing"/>) are stepped over. A drop with no
    /// runner - one written before the payload carried it - records nothing.
    /// </summary>
    public static LetGoBy? By(IEnumerable<(string Kind, string? Payload, DateTimeOffset At)> eventsNewestFirst)
    {
        foreach (var e in eventsNewestFirst)
        {
            if (e.Kind == EfHatchIssueEvent.StatusChanged || e.Kind == EfHatchIssueEvent.Resumed) return null;

            if (e.Kind == EfHatchIssueEvent.ClaimReleased)
            {
                var outcome = ReleaseOutcome(e.Payload);
                if (outcome == ClaimOutcomes.Dropped && IsSpentNothing(e.Payload)) continue; // stepped over, as Count does
                if (outcome == ClaimOutcomes.Dropped && ReleaseRunner(e.Payload) is { } runner)
                    return new LetGoBy(runner, e.At);
                return null;
            }

            if (e.Kind == EfHatchIssueEvent.Answered && !IsLapsedAnswer(e.Payload)) return null;
        }

        return null;
    }

    /// <summary>
    /// <see cref="By"/> for every issue <paramref name="runner"/> let go of and
    /// has not been followed on since. One prefilter query finds the issues
    /// whose trail holds a drop by that runner at all; only their trails are
    /// loaded.
    /// </summary>
    public static async Task<Dictionary<long, LetGoBy>> ByAsync(HatchContext db, string runner, CancellationToken ct)
    {
        var releases = db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.ClaimReleased);

        // Postgres has no LIKE for jsonb, which is what the string match below
        // becomes against that column; it has containment, @>, which InMemory
        // has not. Either way the prefilter only has to be a superset of the
        // fold that follows.
        IQueryable<EfHatchIssueEvent> drops;
        if (db.Database.IsNpgsql())
        {
            var contained = JsonSerializer.Serialize(new { outcome = ClaimOutcomes.Dropped, runner });
            drops = releases.Where(e => EF.Functions.JsonContains(e.Payload!, contained));
        }
        else
        {
            var named = "\"runner\":" + JsonSerializer.Serialize(runner);
            drops = releases.Where(e => e.Payload!.Contains("\"outcome\":\"dropped\"") && e.Payload.Contains(named));
        }

        var ids = await drops
            .Select(e => e.IssueId)
            .Distinct()
            .ToListAsync(ct);

        var by = new Dictionary<long, LetGoBy>();
        if (ids.Count == 0) return by;

        var events = await db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.IssueId))
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.IssueId, e.Kind, e.Payload, e.At })
            .ToListAsync(ct);

        foreach (var group in events.GroupBy(e => e.IssueId))
        {
            // The prefilter matched on the runner's name anywhere in a drop's
            // payload; the newest drop may be another runner's, which moves
            // the record to them.
            if (By(group.Select(e => (e.Kind, e.Payload, e.At))) is { } found
                && string.Equals(found.Runner, runner, StringComparison.Ordinal))
                by[group.Key] = found;
        }

        return by;
    }

    /// <summary>A release's own outcome, or null where it did not say - see <see cref="ClaimOutcomes"/>.</summary>
    internal static string? ReleaseOutcome(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("outcome", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The runner a release names, or null where it did not - older releases never did.</summary>
    private static string? ReleaseRunner(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("runner", out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(value.GetString())
                    ? value.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether a release's payload carries the board's mark that its claim spent nothing.</summary>
    internal static bool IsSpentNothing(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty(SpentNothing.Marker, out var value)
                && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Whether an <c>answered</c> event's payload marks it as written by a lapse rather than by a person.</summary>
    internal static bool IsLapsedAnswer(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("lapsed", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
