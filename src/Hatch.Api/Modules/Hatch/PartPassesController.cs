using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The part's passes: the runner the part names takes one and ends it, and a
/// caller with the whole board in scope reads one - see
/// <see cref="EfHatchPartPass"/>. Its texts hold what was seen in every
/// project, so a caller whose scope is narrower is told there is nothing here.
/// </summary>
/// <remarks>
/// As <see cref="ConversationTurnsController"/> does, every change that must
/// happen once is a conditional <c>UPDATE</c> that repeats "and still as I read
/// it", so a pass is taken once, ended once and its tokens counted once.
/// </remarks>
[ApiController]
[Route("api/parts/passes")]
public class PartPassesController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, PartNotebook notebook, PartProposals plans,
    RunnerWake? wake = null) : ControllerBase
{
    /// <summary>The outcome a runner gives a stage its model answered.</summary>
    public const string Answered = "answered";

    /// <summary>The longest answer taken, and as much of an error as is kept.</summary>
    public const int MaxAnswerLength = 100_000;

    private const string NotAKey = "a pass is the runner's key's";
    private const string NotTheRunner = "the part is off, or this key is not its runner";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The oldest open pass nobody has taken, taken. With <c>wait</c> (seconds, at most
    /// <see cref="ConversationsController.MaxWaitSeconds"/>) it holds the request until there is one;
    /// where there is none, 204.
    /// </summary>
    [HttpGet("next")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [HeldOpen(ConversationsController.MaxWaitSeconds)]
    public async Task<ActionResult<PartPassDto>> Next([FromQuery] int wait = 0, CancellationToken ct = default)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);
        if (!db.ScopeUnbounded) return NotFound();
        if (await OwnPartAsync(key.Id, ct) is null) return StatusCode(403, NotTheRunner);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Clamp(wait, 0, ConversationsController.MaxWaitSeconds));

        while (true)
        {
            // Taken before the look, so a pass made during it is not missed.
            var watched = wake?.Watch(key.Id, RunnerWaitKind.Passes);
            if (await TakeAsync(key.Id, ct) is { } pass) return pass;

            var left = limit - waited.Elapsed;
            if (left <= TimeSpan.Zero) return NoContent();

            try { await RunnerWake.PauseAsync(watched, left, ct); }
            catch (OperationCanceledException) { return NoContent(); }
        }
    }

    /// <summary>
    /// Ends the pass's current stage with what the runner got. A good answer changes the notebook and
    /// may queue a longer look; a bad one is kept, changes nothing and says why. A pass that has ended,
    /// or has moved past <c>stage</c>, answers as it stands and changes nothing.
    /// </summary>
    [HttpPost("{id:long}/end")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<PartPassEndDto>> End(
        long id, [FromBody] PartPassEndRequest? request, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);
        if (!db.ScopeUnbounded) return NotFound();
        if (await OwnPartAsync(key.Id, ct) is not { } part) return StatusCode(403, NotTheRunner);

        if (request?.Stage is not (EfHatchPartPass.Glance or EfHatchPartPass.Look))
            return BadRequest($"stage is {EfHatchPartPass.Glance} or {EfHatchPartPass.Look}");
        if (request.Outcome is not (Answered or EfHatchPartPass.Failed or EfHatchPartPass.Lost))
            return BadRequest($"outcome is {Answered}, {EfHatchPartPass.Failed} or {EfHatchPartPass.Lost}");
        if (request.Tokens < 0 || request.Cost < 0) return BadRequest("tokens and cost are not negative");
        if (request.Outcome == Answered && string.IsNullOrWhiteSpace(request.Answer))
            return BadRequest($"{Answered} needs an answer");
        if (request.Answer?.Length > MaxAnswerLength) return BadRequest($"an answer is at most {MaxAnswerLength} characters");

        var pass = await db.PartPasses.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.PartId == part.Id, ct);
        if (pass is null) return NotFound();
        if (pass.EndedAt is not null || pass.Stage != request.Stage) return State(pass);
        if (pass.TakenAt is null) return Conflict("the pass has not been taken");

        // The in-memory provider has no transactions, and no case ends a pass on it.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        // The claim locks the row until the commit, so a second call waits here and then finds nothing to claim.
        if (await ClaimAsync(pass.Id, request, ct) == 0) return await StateAfterRollbackAsync(transaction, pass.Id, ct);

        var now = time.GetUtcNow();
        if (request.Outcome != Answered)
        {
            var error = Stored(request.Error?.Trim());
            return await CloseAsync(
                transaction, pass.Id, request.Outcome, string.IsNullOrEmpty(error) ? null : error, now, ct);
        }

        var (answer, refusal) = PartAnswer.Parse(request.Answer!);
        if (answer is not null) refusal = await ApplyAsync(part, answer.Notebook, now, ct);
        if (refusal is not null)
            return await CloseAsync(transaction, pass.Id, EfHatchPartPass.Refused, Stored(refusal), now, ct);

        var (_, notes) = await PartNotebook.ReadOpenAsync(db, part.Id, ct);
        var after = PartTexts.Notes(notes);
        var say = JsonSerializer.Serialize(answer!.Say, Json);
        var proposals = JsonSerializer.Serialize(answer.Propose, Json);
        var read = JsonSerializer.Serialize(answer.Read, Json);

        var open = db.PartPasses.Where(p => p.Id == pass.Id && p.EndedAt == null);
        var again = pass.Stage == EfHatchPartPass.Glance && answer.Read.Count > 0;
        int written;
        string? dropped = null;
        if (again)
        {
            var text = PartTexts.Look(pass.Head, after, await TicketsAsync(answer.Read, ct));
            written = await open.ExecuteUpdateAsync(s => s
                .SetProperty(p => p.NotebookAfter, after)
                .SetProperty(p => p.Say, say)
                .SetProperty(p => p.Proposals, proposals)
                .SetProperty(p => p.Read, read)
                .SetProperty(p => p.Stage, EfHatchPartPass.Look)
                .SetProperty(p => p.TakenAt, (DateTimeOffset?)null)
                .SetProperty(p => p.LookModel, part.LookModel)
                .SetProperty(p => p.LookText, text), ct);
        }
        else
        {
            // A longer look's own read is not followed, so what the glance asked for stays on the record.
            var asked = pass.Stage == EfHatchPartPass.Look ? pass.Read : read;

            // In the pass's own transaction: its proposals stand with its end, or not at all. What it dropped is its Why.
            dropped = await plans.PlanAsync(pass.Id, answer.Propose, now, ct);
            written = await open.ExecuteUpdateAsync(s => s
                .SetProperty(p => p.NotebookAfter, after)
                .SetProperty(p => p.Say, say)
                .SetProperty(p => p.Proposals, proposals)
                .SetProperty(p => p.Why, dropped)
                .SetProperty(p => p.Read, asked)
                .SetProperty(p => p.EndedAt, (DateTimeOffset?)now)
                .SetProperty(p => p.Outcome, EfHatchPartPass.Done), ct);
        }

        // Ended by somebody else first, so nothing of this answer stands.
        if (written == 0) return await StateAfterRollbackAsync(transaction, pass.Id, ct);

        if (transaction is not null) await transaction.CommitAsync(ct);
        if (again) wake?.Raise(key.Id, RunnerWaitKind.Passes);

        return new PartPassEndDto(again ? null : EfHatchPartPass.Done, dropped, again);
    }

    /// <summary>Everything about one pass, its texts exactly as stored.</summary>
    [HttpGet("{id:long}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<PartPassDetailDto>> GetPass(long id, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var pass = await db.PartPasses.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (pass is null) return NotFound();

        var row = PartPassRows.Map(new PartPassRow(
            pass.Id, pass.CreatedAt, pass.WokeBy, pass.Stage, pass.TakenAt, pass.EndedAt, pass.Outcome, pass.Why,
            pass.GlanceModel, pass.GlanceTokens, pass.GlanceCost, pass.LookModel, pass.LookTokens, pass.LookCost));

        return Ok(new PartPassDetailDto(
            row, pass.Head, pass.GlanceText, pass.GlanceAnswer, pass.LookText, pass.LookAnswer,
            pass.NotebookBefore, pass.NotebookAfter, pass.Say, pass.Proposals, pass.Read,
            JsonSerializer.Deserialize<List<string>>(pass.Seen) ?? [], pass.SeenEventId));
    }

    /// <summary>The part, where <paramref name="apiKeyId"/> is its runner; null where it is off or another's.</summary>
    private Task<EfHatchPart?> OwnPartAsync(Guid apiKeyId, CancellationToken ct) =>
        db.Parts.AsNoTracking().FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board && p.ApiKeyId == apiKeyId, ct);

    /// <summary>One look of <see cref="Next"/>. Only an update that counts one row has taken the pass.</summary>
    private async Task<PartPassDto?> TakeAsync(Guid apiKeyId, CancellationToken ct)
    {
        // Read again at each look: the part may be switched off or handed on while the request waits.
        if (await OwnPartAsync(apiKeyId, ct) is not { } part) return null;

        var overdue = time.GetUtcNow() - EfHatchPartPass.Deadline;
        var candidates = await db.PartPasses.AsNoTracking()
            .Where(p => p.PartId == part.Id && p.EndedAt == null && p.TakenAt == null && p.CreatedAt > overdue)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Stage, p.GlanceModel, p.GlanceText, p.LookText })
            .Take(5)
            .ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            var now = (DateTimeOffset?)time.GetUtcNow();
            var free = db.PartPasses.Where(p =>
                p.Id == candidate.Id && p.Stage == candidate.Stage && p.TakenAt == null && p.EndedAt == null);
            var look = candidate.Stage == EfHatchPartPass.Look;

            // A longer look runs on the model the part names now, and the record says which that was.
            var taken = look
                ? await free.ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.TakenAt, now)
                    .SetProperty(p => p.LookModel, part.LookModel), ct)
                : await free.ExecuteUpdateAsync(s => s.SetProperty(p => p.TakenAt, now), ct);
            if (taken != 1) continue;

            return look
                ? new PartPassDto(candidate.Id, candidate.Stage, part.LookModel, candidate.LookText!)
                : new PartPassDto(candidate.Id, candidate.Stage, candidate.GlanceModel, candidate.GlanceText);
        }

        return null;
    }

    /// <summary>
    /// Writes the stage's answer, tokens and cost where the pass is still open, taken, at that stage and
    /// unanswered. The answer is kept whatever it says, and before anything is made of it.
    /// </summary>
    private Task<int> ClaimAsync(long id, PartPassEndRequest request, CancellationToken ct)
    {
        var open = db.PartPasses.Where(p =>
            p.Id == id && p.EndedAt == null && p.Stage == request.Stage && p.TakenAt != null);
        var answer = request.Outcome == Answered ? Stored(request.Answer) : null;
        var tokens = request.Tokens;
        var cost = request.Cost;

        return request.Stage == EfHatchPartPass.Glance
            ? open.Where(p => p.GlanceAnswer == null).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.GlanceAnswer, answer)
                .SetProperty(p => p.GlanceTokens, tokens)
                .SetProperty(p => p.GlanceCost, cost), ct)
            : open.Where(p => p.LookAnswer == null).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.LookAnswer, answer)
                .SetProperty(p => p.LookTokens, tokens)
                .SetProperty(p => p.LookCost, cost), ct);
    }

    /// <summary>Applies the answer's changes to the notebook and saves them, or says why not and saves nothing.</summary>
    private async Task<string?> ApplyAsync(
        EfHatchPart part, IReadOnlyList<PartOp> ops, DateTimeOffset now, CancellationToken ct)
    {
        // Held to the commit, so a person's correction made meanwhile is written after these and stands.
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"PartThreads\" WHERE \"PartId\" = {part.Id} FOR NO KEY UPDATE", ct);
        }

        if (await notebook.ApplyAsync(part, ops, now, ct) is { } refusal) return refusal;

        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Ends the claimed pass, commits, and answers how it now stands.</summary>
    private async Task<ActionResult<PartPassEndDto>> CloseAsync(
        IDbContextTransaction? transaction, long id, string outcome, string? why, DateTimeOffset now, CancellationToken ct)
    {
        var ended = await db.PartPasses.Where(p => p.Id == id && p.EndedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.EndedAt, (DateTimeOffset?)now)
                .SetProperty(p => p.Outcome, outcome)
                .SetProperty(p => p.Why, why), ct);
        if (ended == 0) return await StateAfterRollbackAsync(transaction, id, ct);

        if (transaction is not null) await transaction.CommitAsync(ct);
        return new PartPassEndDto(outcome, why, false);
    }

    private async Task<ActionResult<PartPassEndDto>> StateAfterRollbackAsync(
        IDbContextTransaction? transaction, long id, CancellationToken ct)
    {
        if (transaction is not null) await transaction.RollbackAsync(ct);

        return State(await db.PartPasses.AsNoTracking().FirstAsync(p => p.Id == id, ct));
    }

    private static PartPassEndDto State(EfHatchPartPass pass) =>
        new(pass.Outcome, pass.Why, pass.EndedAt is null && pass.Stage == EfHatchPartPass.Look);

    /// <summary>The tickets a glance asked to read, in the order it asked, each once.</summary>
    private async Task<List<(string Key, PartTicket? Ticket)>> TicketsAsync(
        IReadOnlyList<string> keys, CancellationToken ct)
    {
        var tickets = new List<(string Key, PartTicket? Ticket)>();
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            tickets.Add((key, await TicketAsync(key, ct)));
        }

        return tickets;
    }

    private async Task<PartTicket?> TicketAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        var issue = await db.Issues.BoardsOnly().AsNoTracking()
            .Include(i => i.Status)
            .WithKey(projectKey, number)
            .FirstOrDefaultAsync(ct);
        if (issue is null) return null;

        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.IssueId == issue.Id)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Take(PartTexts.MaxTicketComments)
            .Select(c => new PartTicketComment(c.Id, c.Author, c.Kind, c.CreatedAt, c.Body, c.AnswersId))
            .ToListAsync(ct);
        var events = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id)
            .OrderByDescending(e => e.Id)
            .Take(PartTexts.MaxTicketEvents)
            .Select(e => new PartTicketEvent(e.Kind, e.Actor, e.At))
            .ToListAsync(ct);
        comments.Reverse();
        events.Reverse();

        var state = new PartTicketState(
            PriorityLevels.OwnName(issue.Priority),
            (await QuestionAsks.OpenAskedAtAsync(db, issue.Id, ct)).Select(at => time.GetUtcNow() - at).ToList());

        return new PartTicket(issue.Title, issue.Status!.Name, IssueBrief.Text(issue), comments, events, state);
    }

    // Postgres keeps no zero character in a text, and a long error is not worth the whole of it.
    private static string? Stored(string? text)
    {
        if (text is null) return null;

        var kept = text.Length > MaxAnswerLength ? text[..MaxAnswerLength] : text;
        return kept.Replace('\0', '\uFFFD');
    }
}

/// <summary>Ends the passes nobody is to finish: overdue, or made for a runner the part no longer names.</summary>
internal static class PartPassEnds
{
    /// <summary>
    /// Ends as lost whichever of <paramref name="passes"/> is still open, and writes it at once. A pass
    /// something else ended first stays as it was: the condition is part of the <c>UPDATE</c>, so a
    /// runner's answer being written at the same moment is not overwritten.
    /// </summary>
    public static async Task LoseAsync(
        HatchContext db, IQueryable<EfHatchPartPass> passes, DateTimeOffset now, string why, CancellationToken ct)
    {
        var open = passes.Where(p => p.EndedAt == null);
        if (db.Database.IsRelational())
        {
            await open.ExecuteUpdateAsync(s => s
                .SetProperty(p => p.EndedAt, (DateTimeOffset?)now)
                .SetProperty(p => p.Outcome, EfHatchPartPass.Lost)
                .SetProperty(p => p.Why, why), ct);
            return;
        }

        // The in-memory provider refuses ExecuteUpdate, and has no second writer to race.
        foreach (var pass in await open.ToListAsync(ct))
        {
            pass.EndedAt = now;
            pass.Outcome = EfHatchPartPass.Lost;
            pass.Why = why;
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>A pass's row as the database is asked for it: every column but the texts.</summary>
internal sealed record PartPassRow(
    long Id, DateTimeOffset CreatedAt, string WokeBy, string Stage, DateTimeOffset? TakenAt, DateTimeOffset? EndedAt,
    string? Outcome, string? Why, string? GlanceModel, long GlanceTokens, decimal GlanceCost,
    string? LookModel, long LookTokens, decimal LookCost);

/// <summary>The one projection every list of passes is read through, so none of them loads a text.</summary>
internal static class PartPassRows
{
    public static IQueryable<PartPassRow> Of(IQueryable<EfHatchPartPass> passes) => passes.Select(p => new PartPassRow(
        p.Id, p.CreatedAt, p.WokeBy, p.Stage, p.TakenAt, p.EndedAt, p.Outcome, p.Why,
        p.GlanceModel, p.GlanceTokens, p.GlanceCost, p.LookModel, p.LookTokens, p.LookCost));

    public static PartPassRowDto Map(PartPassRow p) => new(
        p.Id, p.CreatedAt, PartWake.Read(p.WokeBy).Select(w => new PartWakeDto(w.Kind, w.Sentence)).ToList(),
        p.Stage, p.TakenAt, p.EndedAt, p.Outcome, p.Why,
        p.GlanceModel, p.GlanceTokens, p.GlanceCost, p.LookModel, p.LookTokens, p.LookCost);
}
