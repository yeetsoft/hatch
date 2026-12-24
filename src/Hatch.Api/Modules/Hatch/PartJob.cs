using System.Text.Json;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The part's clock. Every minute it looks at the board and decides, with code
/// alone, whether the part is due to think: a person asked, a time in its
/// notebook has come, or something it watches has changed. When it is, it
/// writes an <see cref="EfHatchPartPass"/> holding the text a model is to be
/// given; a runner takes it from there. When it is not, the look is counted in
/// an <see cref="EfHatchPartLook"/>, and nothing calls a model.
///
/// <para>At most one pass is open, none is made sooner than the gap unless a
/// person asked, and no more than the day's number in any 24 hours. A pass
/// nobody finished in <see cref="EfHatchPartPass.Deadline"/> ends as lost. A
/// lost or failed pass handled nothing, so what woke it wakes the next one; a
/// refused one is not repeated.</para>
///
/// <para>Nothing written here is on the waiting list or a finding, and what the
/// part writes to a ticket is under an actor starting <see cref="PartActions.ActorPrefix"/>,
/// which the events it wakes for leave out: its own work never wakes it. A proposal
/// open past <see cref="EfHatchPartProposal.Lifetime"/> is ended in each look.</para>
///
/// <para>Two looks never run at once, on this instance or another, as
/// <see cref="GooseJob"/>'s sweeps do not. A job's context has no request, so it
/// reads every project. Never throws, because Quartz re-fires a job that does.</para>
/// </summary>
[DisallowConcurrentExecution]
public class PartJob(
    HatchContext db, Waiting waiting, IPartLock gate, IOptions<HatchOptions> options, TimeProvider time,
    ILogger<PartJob> logger, PartProposals proposals, RunnerWake? wake = null,
    PartProposalMessages? messages = null, IAuthService? keys = null) : IAppJob
{
    public const int IntervalSeconds = 60;

    /// <summary>Why a pass nobody finished ended.</summary>
    public const string LostWhy = "nobody finished it in 15 minutes";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Name => "Part";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var tally = ScanTally.Begin("part");
            try
            {
                await LookAsync(ct);
            }
            finally
            {
                tally.Tally.Log(logger);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The part's look failed - the next one tries again");
        }
    }

    private async Task LookAsync(CancellationToken ct)
    {
        // A part that is off takes no lock and writes nothing, not even a look.
        if (!await db.Parts.AnyAsync(p => p.Name == EfHatchPart.Board && p.ApiKeyId != null, ct)) return;

        await using var held = await gate.TryAcquireAsync(db, ct);
        if (held is null)
        {
            logger.LogDebug("Another look by the part is in progress - skipping this one");
            return;
        }

        var part = await db.Parts.FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board && p.ApiKeyId != null, ct);
        if (part is null) return;

        var now = time.GetUtcNow();
        await EndLostAsync(part, now, ct);
        await proposals.ExpireAsync(now, ct);

        // Told in chat only after the part's own look has ended what is over, so a message never outlives its proposal.
        if (messages is not null) await messages.SweepAsync(now, ct);

        // Stamped before anything is cleared, so a part older than this column keeps the oldest pass it still has.
        part.FirstPassAt ??= await db.PartPasses
            .Where(p => p.PartId == part.Id)
            .MinAsync(p => (DateTimeOffset?)p.CreatedAt, ct);

        await PruneAsync(part, now, ct);

        var newest = await db.PartPasses.AsNoTracking()
            .Where(p => p.PartId == part.Id)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Select(p => new { p.CreatedAt, p.EndedAt })
            .FirstOrDefaultAsync(ct);

        if (await StoppedAsync(part, newest?.CreatedAt, newest is { EndedAt: null }, now, ct)
            || !await PassIfDueAsync(part, now, ct))
        {
            await CountAsync(part, newest?.CreatedAt, now, ct);
        }
    }

    private async Task EndLostAsync(EfHatchPart part, DateTimeOffset now, CancellationToken ct)
    {
        var overdue = now - EfHatchPartPass.Deadline;

        // Written on its own, so the open pass is gone before another is added.
        await PartPassEnds.LoseAsync(
            db, db.PartPasses.Where(p => p.PartId == part.Id && p.CreatedAt <= overdue), now, LostWhy, ct);
    }

    /// <summary>
    /// Passes and looks past the days the goose's runs are kept, zero keeping
    /// all. The newest handled pass stays however old: it is what "since" means.
    /// </summary>
    private async Task PruneAsync(EfHatchPart part, DateTimeOffset now, CancellationToken ct)
    {
        var keepDays = GooseSettings.KeepDays(options.Value);
        if (keepDays == 0) return;

        var cutoff = now.AddDays(-keepDays);
        var kept = (await SeenAsync(part, ct))?.Id;

        // RemoveRange rather than ExecuteDelete, which the in-memory provider the tests use refuses.
        db.PartPasses.RemoveRange(await db.PartPasses
            .Where(p => p.PartId == part.Id && p.EndedAt != null && p.CreatedAt < cutoff && p.Id != kept)
            .ToListAsync(ct));
        db.PartLooks.RemoveRange(await db.PartLooks
            .Where(l => l.PartId == part.Id && l.LastAt < cutoff)
            .ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The cheap stops, none of which reads the waiting list.</summary>
    private async Task<bool> StoppedAsync(
        EfHatchPart part, DateTimeOffset? newestAt, bool open, DateTimeOffset now, CancellationToken ct)
    {
        if (open) return true;

        var dayAgo = now.AddDays(-1);
        if (await db.PartPasses.CountAsync(p => p.PartId == part.Id && p.CreatedAt > dayAgo, ct) >= part.PassesPerDay)
            return true;

        return part.AskedAt is null && newestAt is { } at && now - at < TimeSpan.FromMinutes(part.GapMinutes);
    }

    private sealed record Handled(long Id, DateTimeOffset CreatedAt, string Seen, long SeenEventId);

    /// <summary>The newest pass that handled what it was given: one that ended done or refused.</summary>
    private Task<Handled?> SeenAsync(EfHatchPart part, CancellationToken ct) =>
        db.PartPasses.AsNoTracking()
            .Where(p => p.PartId == part.Id && (p.Outcome == EfHatchPartPass.Done || p.Outcome == EfHatchPartPass.Refused))
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Select(p => new Handled(p.Id, p.CreatedAt, p.Seen, p.SeenEventId))
            .FirstOrDefaultAsync(ct);

    /// <summary>Writes a pass where one is due, and says whether it did.</summary>
    private async Task<bool> PassIfDueAsync(EfHatchPart part, DateTimeOffset now, CancellationToken ct)
    {
        var seen = await SeenAsync(part, ct);

        // Read before the list, so whatever happens while the list is read is still unseen next time.
        var lastEventId = await db.IssueEvents
            .OrderByDescending(e => e.Id).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct) ?? 0;

        var list = await waiting.ReadAsync(false, [], ct);
        var ids = list.Items
            .Select(i => $"{i.Kind} {i.Key ?? i.Title}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var before = seen is null ? [] : ReadSeen(seen.Seen);
        var joined = ids.Except(before, StringComparer.Ordinal).ToList();
        var left = before.Except(ids, StringComparer.Ordinal).ToList();

        var (threads, notes) = await PartNotebook.ReadOpenAsync(db, part.Id, ct);
        var due = threads.Count(t => t.LookAt <= now && (seen is null || t.LookAt > seen.CreatedAt));

        // With no pass handled there is no "since": the list's own items say what is new.
        var findings = new List<PartFindingNote>();
        var events = new List<PartEventNote>();
        if (seen is not null)
        {
            findings = await FindingsSinceAsync(seen.CreatedAt, ct);
            events = await EventsSinceAsync(threads, seen.SeenEventId, ct);
        }

        var wakes = new List<PartWake>();
        if (part.AskedAt is not null) wakes.Add(new(PartWake.Person, "a person asked"));
        if (due > 0) wakes.Add(new(PartWake.Time, due == 1 ? "a thread is due" : $"{due} threads are due"));
        if (joined.Count > 0) wakes.Add(new(PartWake.Change, Count(joined.Count, "item", "joined")));
        if (left.Count > 0) wakes.Add(new(PartWake.Change, Count(left.Count, "item", "left")));
        if (findings.Count > 0) wakes.Add(new(PartWake.Change, Count(findings.Count, "goose finding", "changed")));
        if (events.Count > 0) wakes.Add(new(PartWake.Change, "a watched ticket changed"));
        if (wakes.Count == 0) return false;

        var (head, text) = PartTexts.Glance(new PartGlance(
            now, wakes, joined, left, findings, events, list.Items, notes, await StatesAsync(threads, events, now, ct),
            await PausesAsync(now, ct)));

        db.PartPasses.Add(new EfHatchPartPass
        {
            PartId = part.Id,
            CreatedAt = now,
            WokeBy = PartWake.Write(wakes),
            Head = head,
            GlanceText = text,
            GlanceModel = part.GlanceModel,
            NotebookBefore = PartTexts.Notes(notes),
            Seen = JsonSerializer.Serialize(ids, Json),
            SeenEventId = lastEventId,
        });

        part.FirstPassAt ??= now;
        part.AskedAt = null;
        part.AskedBy = null;
        await db.SaveChangesAsync(ct);
        wake?.Raise(part.ApiKeyId!.Value, RunnerWaitKind.Passes);
        return true;
    }

    private async Task<List<PartFindingNote>> FindingsSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        var rows = await db.GooseFindings.AsNoTracking()
            .Where(f => f.OpenedAt > since || f.ClosedAt > since)
            .OrderByDescending(f => f.ClosedAt ?? f.OpenedAt).ThenByDescending(f => f.Id)
            .Select(f => new { f.Id, ProjectKey = f.Project == null ? null : f.Project.Key, f.Check, f.Sentence, f.ClosedAt })
            .ToListAsync(ct);

        return rows.Select(f => new PartFindingNote(f.Id, f.ProjectKey, f.Check, f.Sentence, f.ClosedAt is not null)).ToList();
    }

    /// <summary>
    /// What is paused now, longest first: each project at <see cref="ProjectPriorities.Paused"/> and each live runner
    /// session the board has paused, as the subject a proposal to lift it names. Not a reason to wake: it is read when a pass is.
    /// </summary>
    private async Task<List<PartPause>> PausesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var pauses = new List<PartPause>();

        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.Priority == ProjectPriorities.Paused)
            .OrderBy(p => p.Key)
            .Select(p => new { p.Key, p.PriorityAt, p.CreatedAt })
            .ToListAsync(ct);
        pauses.AddRange(projects.Select(p => new PartPause(
            PartSubjects.OfProject(p.Key), $"level: {ProjectPriorities.Paused}", p.PriorityAt ?? p.CreatedAt)));

        var sessions = await db.RunnerSessions.AsNoTracking()
            .Where(s => s.EndedAt == null && s.AgentDownKind == RunnerAgentDownKinds.BoardPaused && s.AgentDownUntil > now)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);
        if (sessions.Count > 0)
        {
            var names = keys is null
                ? new Dictionary<Guid, string>()
                : (await keys.ListApiKeysAsync(ct)).ToDictionary(k => k.Id, k => k.Name);

            // When the board paused it is kept on the failure it opened beside the pause, one per runner and place.
            var began = (await db.RunnerFailures.AsNoTracking()
                .Where(f => f.Kind == RunnerFailureKinds.BoardPaused && f.EndedAt == null)
                .Select(f => new { f.ApiKeyId, f.Where, f.BeganAt })
                .ToListAsync(ct))
                .GroupBy(f => (f.ApiKeyId, Where: f.Where ?? ""))
                .ToDictionary(g => g.Key, g => g.Min(f => f.BeganAt));

            foreach (var session in sessions.Where(s => names.ContainsKey(s.ApiKeyId)))
            {
                var name = names[session.ApiKeyId];
                pauses.Add(new PartPause(
                    PartSubjects.OfRunner(name, session.Id), $"runner {name}, session {session.Id}",
                    began.TryGetValue((session.ApiKeyId, session.Where ?? ""), out var at) ? at : null));
            }
        }

        return pauses;
    }

    /// <summary>What happened to the tickets the open threads name, newest first, as many as a text holds.</summary>
    private async Task<List<PartEventNote>> EventsSinceAsync(
        List<EfHatchPartThread> threads, long since, CancellationToken ct)
    {
        var keys = threads
            .Where(t => t.Issue is { Project: not null })
            .GroupBy(t => t.IssueId!.Value)
            .ToDictionary(g => g.Key, g => IssueKey.Format(g.First().Issue!.Project!.Key, g.First().Issue!.Number));
        if (keys.Count == 0) return [];

        var ids = keys.Keys.ToList();
        var rows = await db.IssueEvents.AsNoTracking()
            .Where(e => e.Id > since && ids.Contains(e.IssueId) && !e.Actor.StartsWith(PartActions.ActorPrefix))
            .OrderByDescending(e => e.Id)
            .Take(PartTexts.MaxChanges)
            .Select(e => new { e.IssueId, e.Kind, e.Actor, e.At })
            .ToListAsync(ct);

        return rows.Select(e => new PartEventNote(keys[e.IssueId], e.Kind, e.Actor, e.At)).ToList();
    }

    /// <summary>Where the tickets the events name stand now, so a text can say a ticket is paused or waits on an answer.</summary>
    private async Task<Dictionary<string, PartTicketState>> StatesAsync(
        List<EfHatchPartThread> threads, List<PartEventNote> events, DateTimeOffset now, CancellationToken ct)
    {
        var named = events.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var states = new Dictionary<string, PartTicketState>(StringComparer.Ordinal);

        foreach (var thread in threads.Where(t => t.Issue is { Project: not null }).DistinctBy(t => t.IssueId))
        {
            var issue = thread.Issue!;
            var key = IssueKey.Format(issue.Project!.Key, issue.Number);
            if (!named.Contains(key)) continue;

            states[key] = new PartTicketState(
                PriorityLevels.OwnName(issue.Priority),
                (await QuestionAsks.OpenAskedAtAsync(db, issue.Id, ct)).Select(at => now - at).ToList());
        }

        return states;
    }

    private async Task CountAsync(EfHatchPart part, DateTimeOffset? newestAt, DateTimeOffset now, CancellationToken ct)
    {
        var row = await db.PartLooks
            .Where(l => l.PartId == part.Id)
            .OrderByDescending(l => l.LastAt).ThenByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);

        if (row is null || newestAt > row.LastAt)
        {
            db.PartLooks.Add(new EfHatchPartLook { PartId = part.Id, FirstAt = now, LastAt = now, Looks = 1 });
        }
        else
        {
            row.LastAt = now;
            row.Looks++;
        }

        await db.SaveChangesAsync(ct);
    }

    private static string Count(int count, string what, string did) =>
        count == 1 ? $"1 {what} {did}" : $"{count} {what}s {did}";

    private static List<string> ReadSeen(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>Keeps two looks by the part from running at once, on this instance or another - see <see cref="IGooseLock"/>.</summary>
public interface IPartLock
{
    /// <summary>Takes the lock, or returns null when another look holds it. Disposing what is returned releases it.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct);
}

/// <summary>A Postgres session advisory lock - see <see cref="PostgresAdvisoryLock"/>.</summary>
public sealed class PostgresPartLock : IPartLock
{
    /// <summary>The lock's key, arbitrary but fixed - "part" in ASCII. Advisory locks are per database.</summary>
    private const long Key = 0x70617274;

    public Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct)
    {
        var connectionString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The Hatch context has no connection string to take the part's lock on");

        return PostgresAdvisoryLock.TryAcquireAsync(connectionString, Key, ct);
    }
}
