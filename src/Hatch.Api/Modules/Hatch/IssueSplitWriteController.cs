using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Splits an epic in one call: the blocked tickets move under a new parked epic, which is paused and carries the
/// question, or - where nothing would stay - the epic itself is paused. Everything is written in one transaction, or
/// nothing is. What moves is <see cref="SplitRule"/>'s and is read again here by <see cref="SplitPlans"/>, the same
/// read <see cref="IssueSplitController"/> shows; see docs/hatch.md, "What a split would move".
/// </summary>
/// <remarks>
/// A class of its own, as <see cref="IssueChangeDecisionController"/> is. A key is let in, but only across the
/// line of a claim it already holds: it may split the epic its session is working, never a stranger's - see
/// <see cref="PostSplit"/>.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/split")]
public class IssueSplitWriteController(
    HatchContext db,
    IActorDirectory actors,
    IssueClaims claims,
    Dispatch dispatch,
    RankService ranks,
    ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Makes the split <paramref name="request"/> asks for. Nothing is written where it is refused: <c>404</c> for a
    /// <paramref name="key"/> that names nothing the caller may see; <c>403</c> for an API key with no live claim on
    /// the split ticket or on a ticket under it, where none of those is marked local by <c>hatch start</c>, whichever
    /// of them <paramref name="key"/> names, and for an API key that sends <c>whole</c>; <c>400</c> for a request that
    /// names both a question and words, or neither where something stays, a blank or long title, a named ticket the
    /// plan refuses, a <c>notWaiting</c> ticket that does not wait on the split one, or a question that is not open on
    /// it or on a ticket that moves, a <c>lookAgainOn</c> that is not a date, has a time, is before today, or comes with
    /// <c>whole</c> and no question; <c>403</c> too for an API key that names a <c>lookAgainOn</c>;
    /// <c>409</c> for a plan that is a refusal, a plan that is whole and was asked for
    /// by a key, <c>whole</c> against a plan that says otherwise, a key's second split of a ticket it already moved,
    /// or a stamp that no longer matches.
    /// </summary>
    /// <remarks>
    /// The project row is locked first, so two splits queue and the number is not raced; the second reads a plan
    /// that has already changed and is refused as stale. The mint is never retried inside the transaction, since
    /// Postgres ends it on its first error. Where a ticket the split should have paused does not read as paused
    /// once it is written, everything is rolled back.
    /// </remarks>
    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<SplitResultDto>> PostSplit(string key, SplitRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();
        var asked = await db.Issues.AsNoTracking().BoardsOnly().WithKey(projectKey, number)
            .Select(i => new { i.Id, i.ProjectId }).FirstOrDefaultAsync(ct);
        if (asked is null) return NotFound();

        request ??= new SplitRequest(null, null, null, null, null, "", null, false);

        var cutting = request.Cut is not null;
        if (cutting)
        {
            if (request.Whole) return BadRequest("a cut makes a new half, so it cannot be whole");
            if (SplitCut.Shape(request.Cut) is { } notACut) return BadRequest(notACut);
        }

        var words = string.IsNullOrWhiteSpace(request.Question) ? null : request.Question.Trim();
        if (request.QuestionId is not null && words is not null)
            return BadRequest("name a question or type one, not both");
        if (request.QuestionId is null && words is null && !request.Whole)
            return BadRequest("a split needs the question the new ticket waits for: name one, or type it");
        if (words is { Length: > EfHatchComment.MaxBodyLength })
            return BadRequest($"a question is at most {EfHatchComment.MaxBodyLength} characters");

        string? title = null;
        if (request.Title is not null)
        {
            title = request.Title.Trim();
            if (title.Length == 0) return BadRequest("a title cannot be blank");
            if (title.Length > EfHatchIssue.MaxTitleLength)
                return BadRequest($"a title is at most {EfHatchIssue.MaxTitleLength} characters");
        }

        var writer = await IssueTextWriters.CallerAsync(caller, ct);
        var actor = writer.Name;
        var isKey = writer.Kind == ActorKind.Key;

        // The day to look again is a person's note about a pause a person made, so a key that names one is refused
        // whatever its claim. It is read before the transaction, so a refusal writes nothing.
        if (isKey && !string.IsNullOrWhiteSpace(request.LookAgainOn))
        {
            return new ObjectResult("a key does not choose a day to look again - a person does")
            { StatusCode = StatusCodes.Status403Forbidden };
        }

        if (!LookAgainDay.TryRead(request.LookAgainOn, out var lookAgain, out var unreadable)) return BadRequest(unreadable);
        if (lookAgain is { } chosen)
        {
            if (LookAgainDay.BeforeToday(chosen, time.GetUtcNow()) is { } before) return BadRequest(before);
            // The day is read only where the ticket waits for a question - see EfHatchIssue.LookAgainOn.
            if (request.Whole && request.QuestionId is null && words is null)
                return BadRequest("a day to look again needs a question the ticket waits for: name one, or type it");
        }

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        Task<SplitRead> ReadAgainAsync() => SplitPlans.ReadAsync(
            db, actors, claims, dispatch, time, key, request.Blocked, request.Stays, ct, cutting, request.Cut?.NeedsOnlyWhatStays);

        await LockAsync(asked.ProjectId, ct);
        var read = await ReadAgainAsync();

        // The split ticket can sit in another project than the one asked about. Its number is the one minted, so its
        // project is locked too, and the plan is read again where it is what decides.
        if (!read.NotFound && read.BadRequest is null && read.SplitId != 0)
        {
            var splitProject = await db.Issues.AsNoTracking().Where(i => i.Id == read.SplitId)
                .Select(i => (int?)i.ProjectId).FirstOrDefaultAsync(ct);
            if (splitProject is { } other && other != asked.ProjectId)
            {
                await LockAsync(other, ct);
                read = await ReadAgainAsync();
            }
        }

        // A cut rewrites the text of the ticket asked about, so a person's edit made since is not to be overwritten:
        // both rows are held, in id order, and the plan is read again from what they now say.
        if (cutting && !read.NotFound && await LockRowsAsync([asked.Id, read.SplitId], ct))
            read = await ReadAgainAsync();

        // A key is judged here, before either refusal below says anything: a key with no claim and no local
        // mark learns nothing from a 400 or a 409, only that it may not split at all. It is judged by the whole
        // family, which a rejected or refused read carries too, so it does not matter which of them it asked about.
        long? madeOn = null;
        DateTimeOffset? madeAt = null;
        if (isKey)
        {
            var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
            var checkedAt = time.GetUtcNow();
            var ids = new List<long> { asked.Id, read.SplitId };
            ids.AddRange(read.Under);

            foreach (var id in ids)
            {
                if (tree.Claim(id) is not { } claim || !claims.IsLive(claim, checkedAt) || claim.ClaimedBy != actor) continue;
                madeOn = id;
                madeAt = claim.ClaimedAt;
                break;
            }

            if (madeOn is null
                && !await db.Issues.AsNoTracking().AnyAsync(i => ids.Contains(i.Id) && i.HumanWorkLocal == true, ct))
            {
                return new ObjectResult(
                    "a key may split an epic only where it holds a live claim on it or on a ticket under it, or one of those is marked local")
                { StatusCode = StatusCodes.Status403Forbidden };
            }
        }

        if (read.NotFound) return NotFound();
        if (read.BadRequest is { } why)
        {
            // A ticket the person named may have moved under another split, or closed, since they read the plan. The
            // board answers for that by its stamp, which does not depend on the names: changed means stale, not wrong.
            var board = await SplitPlans.ReadAsync(db, actors, claims, dispatch, time, key, null, null, ct, cutting);
            return board.Plan is { Stamp: { Length: > 0 } stamp } shown && stamp != request.Stamp
                ? Conflict($"{shown.Key} changed since the plan was read: {why}. Read it again.")
                : BadRequest(why);
        }

        var plan = read.Plan!;
        if (plan.Refusal is { } refusal) return Conflict(refusal);

        // A key never raises anything, and pausing an epic whole is a call only a question should settle - a key
        // asks instead of acting.
        if (isKey && (request.Whole || plan.Whole))
        {
            var ask = $"a key may not pause {plan.Key} whole - ask its question instead, with hatch ask";
            return request.Whole ? new ObjectResult(ask) { StatusCode = StatusCodes.Status403Forbidden } : Conflict(ask);
        }

        // A key cannot split the same ticket twice: a retry that already wrote its move is refused rather than
        // moving it again. No filter on time where only the local mark let this key in - madeAt is then null, and
        // every one of this key's own past splits on a ticket this plan would move still counts.
        if (isKey)
        {
            var priorMoves = await db.IssueEvents.AsNoTracking()
                .Where(e => read.Moved.Keys.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.SplitOff && e.Actor == actor)
                .Select(e => new { e.IssueId, e.Payload, e.At })
                .ToListAsync(ct);
            if (priorMoves.FirstOrDefault(e => (madeAt is null || e.At >= madeAt)
                    && SplitOffPayload.Parse(e.Payload)?.Role == "moved") is { } already)
            {
                var name = read.Rows.TryGetValue(already.IssueId, out var row) ? row.Key : plan.Key;
                return Conflict($"{name} was already moved by a split this key made - read the plan again");
            }
        }

        if (plan.Stamp != request.Stamp)
            return Conflict(
                $"{plan.Key} changed since the plan was read: it now moves {read.Moved.Count} tickets and keeps {plan.Stays.Count}. Read it again.");
        if (request.Whole && !plan.Whole)
            return Conflict($"{plan.Key} would keep tickets, so it cannot be paused whole. Read the plan again.");
        if (!request.Whole && plan.Whole)
            return Conflict($"Nothing would stay on {plan.Key}, so it is paused whole: send whole.");

        // A ticket cut in two has no new epic to name: the half is named in the cut.
        if (cutting && plan.NewHalf?.Kind == "ticket" && title is not null)
            return BadRequest("a ticket cut in two has no new epic to title: name the half in cut.moves.title");

        // Who waits on the epic, by key, and which of them a person asked to leave out.
        var waitOnEpic = read.WaitOnEpic.Where(read.Visible).ToDictionary(id => read.Rows[id].Key, id => id, StringComparer.Ordinal);
        var cutWaiters = read.Waiters.Where(w => read.Cut.Contains(w.DependsOnId) && read.Visible(w.IssueId))
            .Select(w => w.IssueId).Distinct().ToDictionary(id => read.Rows[id].Key, id => id, StringComparer.Ordinal);
        // What waits on the ticket being cut waits on its new half too, so each may be left out as well.
        var halfWaiters = cutting ? HalfWaiters(read, asked.Id) : [];
        var halfWaiterKeys = halfWaiters.Where(read.Visible).ToDictionary(id => read.Rows[id].Key, id => id, StringComparer.Ordinal);
        var notWaiting = new HashSet<long>();
        foreach (var text in request.NotWaiting ?? [])
        {
            var named = IssueKey.TryParse(text, out var p, out var n) ? IssueKey.Format(p, n) : text;
            if (waitOnEpic.TryGetValue(named, out var id) || cutWaiters.TryGetValue(named, out id)
                || halfWaiterKeys.TryGetValue(named, out id)) notWaiting.Add(id);
            else return BadRequest($"{text} does not wait on {plan.Key}");
        }

        // ---- Load what is written, tracked ----

        var original = await db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == read.SplitId, ct);
        // The ticket being cut: the split ticket itself where it has nothing under it.
        var target = !cutting ? null
            : asked.Id == original.Id ? original
            : await db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == asked.Id, ct);
        var movedOrder = read.Under.Where(read.Moved.ContainsKey).ToList();
        var movedIds = movedOrder.ToList();
        var moved = (await db.Issues.Where(i => movedIds.Contains(i.Id)).ToListAsync(ct)).ToDictionary(i => i.Id);
        // Top down, so a story cut under another finds its parent already made.
        var cutOrder = read.Under.Where(read.Cut.Contains).OrderBy(id => Depth(id, read)).ToList();
        var cuts = (await db.Issues.Include(i => i.Project).Where(i => cutOrder.Contains(i.Id)).ToListAsync(ct)).ToDictionary(i => i.Id);

        var setBy = await SetterAuthority.CallerAsync(actors, ct);
        var now = time.GetUtcNow();
        var originalKey = plan.Key!;

        // ---- The question, judged before anything is staged ----

        EfHatchComment? old = null;
        if (request.QuestionId is { } questionId)
        {
            old = await db.Comments.FirstOrDefaultAsync(c => c.Id == questionId && c.Kind == EfHatchComment.Question, ct);
            if (old is null) return BadRequest($"there is no question {questionId}");
            if (old.IssueId != original.Id && old.IssueId != target?.Id && !moved.ContainsKey(old.IssueId))
                return BadRequest($"question {questionId} is not on {originalKey} or on a ticket that moves");
            if (old.AskedAgainId is not null || await db.Comments.AnyAsync(a => a.AnswersId == old.Id, ct))
                return BadRequest($"question {questionId} is already answered or set aside");
        }

        var question = old?.Body ?? words;

        // A cut is judged whole before anything is staged, so a refusal leaves nothing tracked to be saved by the next call.
        CutWrite? cutWrite = null;
        if (target is not null)
        {
            if (request.Cut!.Stays!.Title?.Trim() is { Length: > 0 } retitled && retitled != target.Title
                && target.TitleLevel == TitleLevels.Locked && isKey)
            {
                return new ObjectResult("this issue's title is locked - changing it is a person's call, not an agent's")
                {
                    StatusCode = StatusCodes.Status403Forbidden,
                };
            }

            var prepared = PrepareCut(
                read, plan, request.Cut, original, target, cutOrder, cuts, movedOrder, question!, title, halfWaiters, now);
            if (prepared.Refusal is { } refused) return Conflict(refused);
            cutWrite = prepared.Write;
        }

        try
        {
            return request.Whole
                ? await WholeAsync(read, plan, original, moved, old, words, lookAgain, actor, writer.Kind, setBy, now, transaction, ct)
                : await SplitAsync(
                    read, plan, original, movedOrder, moved, cutOrder, cuts, old, words, question, title, notWaiting,
                    lookAgain, actor, writer.Kind, setBy, madeOn, now, transaction, cutWrite, ct);
        }
        catch (DbUpdateException)
        {
            return Conflict("could not write the split - try again");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("question", StringComparison.Ordinal))
        {
            // The question was answered, or set aside, between the read above and the lock on its row.
            return Conflict(e.Message);
        }
    }

    // The epic itself is the parked one: paused, and pointing at the question.
    private async Task<ActionResult<SplitResultDto>> WholeAsync(
        SplitRead read, SplitPlanDto plan, EfHatchIssue original, Dictionary<long, EfHatchIssue> moved,
        EfHatchComment? old, string? words, DateTimeOffset? lookAgain, string actor, string actorKind, Guid? setBy,
        DateTimeOffset now, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction, CancellationToken ct)
    {
        var originalKey = plan.Key!;

        // Before the pause is staged, so the mark to split ends for the reason it did: a split was made.
        SplitRequests.EndAndRecord(original, SplitRequests.Split, actor, now);
        PriorityWrites.Stage(original, PriorityLevels.Paused, setBy, actor, now, bySplit: actorKind == ActorKind.Key);
        original.UpdatedAt = now;
        foreach (var id in read.Under.Where(moved.ContainsKey))
            ClearOwnPriority(moved[id], actor, now);

        // Nothing is made, so there is no ticket to ask the question on but this one.
        EfHatchComment? waits = old;
        if (old is null && words is not null)
        {
            waits = QuestionAsks.Stage(db, original.Id, actor, actorKind, words, null, null, null, null, now);
        }

        original.WaitsForQuestion = waits;
        // After the pause is staged above, since setting a priority clears a day already held.
        if (lookAgain is not null) LookAgainDay.Stage(original, lookAgain, actor, now);
        original.Events.Add(SplitEvent(actor, "original", originalKey, originalKey, now));

        CommentWaiters(read, originalKey, null, waits is null ? null : (old?.Body ?? words), actor, now);

        await db.SaveChangesAsync(ct);

        var paused = new List<long> { original.Id };
        paused.AddRange(moved.Keys);
        if (await UnpausedAsync(paused, read, ct) is { } unpaused) return Conflict(unpaused);

        if (transaction is not null) await transaction.CommitAsync(ct);

        return Created(
            new Uri($"/api/issues/{originalKey}", UriKind.Relative),
            new SplitResultDto(originalKey, originalKey, original.Title, [], [], waits?.Id, true));
    }

    /// <summary>
    /// What a cut writes that an ordinary split does not, composed and checked before anything is staged. The keys are
    /// the ones the mint will hand out, counted ahead of it, so the texts can name them.
    /// </summary>
    private sealed record CutWrite(
        EfHatchIssue Target, string Kind, string TargetKey, string? NewTitle, string OriginalText,
        string HalfTitle, string HalfText, string HalfKey, string? ContainerKey, int StatusId, string Comment,
        SplitTexts.Cut Facts, List<long> Waiters, List<long> Blockers, string StandsAlone)
    {
        /// <summary>The half is the new parked ticket itself: the ticket cut is the one split.</summary>
        public bool Alone => Kind == "ticket";
    }

    /// <summary>
    /// What waits on the ticket cut and should wait on its new half as well: every unfinished ticket with an unmet
    /// wait on it, inside the split ticket or outside it, but never one above it.
    /// </summary>
    private static List<long> HalfWaiters(SplitRead read, long askedId)
    {
        var above = new HashSet<long>();
        for (var at = read.Rows.TryGetValue(askedId, out var row) ? row.ParentId : null; at is { } id && above.Add(id);)
            at = read.Rows.TryGetValue(id, out var parent) ? parent.ParentId : null;

        return read.Unmet
            .Where(e => e.DependsOnId == askedId && !above.Contains(e.IssueId) && read.Rows.ContainsKey(e.IssueId)
                && !read.Column[read.Rows[e.IssueId].StatusId].IsTerminal)
            .Select(e => e.IssueId).Distinct().ToList();
    }

    private static string WaitsFor(string question, IEnumerable<string> blockerKeys)
    {
        var waitsFor = new System.Text.StringBuilder();
        waitsFor.Append("Paused until this is decided: ").Append(question);
        var keys = blockerKeys.ToList();
        if (keys.Count > 0) waitsFor.Append("\n\nIt also waits on ").Append(string.Join(", ", keys)).Append('.');
        return waitsFor.ToString();
    }

    /// <summary>
    /// Composes the texts of a cut and checks them: where each criterion goes, that the Specification sent for each
    /// side still holds the criteria placed on it, and that nothing is too long to save. Reads the tracked rows and
    /// changes none, so a refusal writes nothing.
    /// </summary>
    private (CutWrite? Write, string? Refusal) PrepareCut(
        SplitRead read, SplitPlanDto plan, SplitCutRequest cut, EfHatchIssue original, EfHatchIssue target,
        List<long> cutOrder, Dictionary<long, EfHatchIssue> cuts, List<long> movedOrder, string question, string? title,
        List<long> halfWaiters, DateTimeOffset now)
    {
        var targetKey = read.Rows[target.Id].Key;
        var criteria = plan.Criteria ?? [];
        var stays = cut.Stays!.Criteria!.Distinct().ToList();
        var moves = cut.Moves!.Criteria!.Distinct().ToList();

        if (SplitCut.Placement(targetKey, criteria, stays, moves) is { } misplaced) return (null, misplaced);

        // The keys the mint hands out, in the order it will: the new parked ticket, each second story, then the half.
        var next = new Dictionary<int, int>();
        string Mint(EfHatchProject project)
        {
            var number = next.GetValueOrDefault(project.Id, project.NextIssueNumber);
            next[project.Id] = number + 1;
            return IssueKey.Format(project.Key, number);
        }

        var kind = plan.NewHalf!.Kind;
        var first = Mint(original.Project!);
        foreach (var id in cutOrder) Mint(cuts[id].Project!);
        var alone = kind == "ticket";
        var halfKey = alone ? first : Mint(target.Project!);

        var blockers = read.Unmet.Where(e => e.IssueId == target.Id).Select(e => e.DependsOnId).Distinct().ToList();
        var facts = new SplitTexts.Cut(
            now, question, halfKey, alone ? null : first,
            criteria.Where(c => stays.Contains(c.Number)).ToList(), criteria.Where(c => moves.Contains(c.Number)).ToList(),
            movedOrder.Select(id => read.Rows[id].Key).ToList(), cut.StandsAlone!.Trim(), cut.LeftOnBranch);

        var newTitle = cut.Stays.Title?.Trim() is { Length: > 0 } sent && sent != target.Title ? sent : null;
        var halfTitle = cut.Moves.Title!.Trim();
        var originalText = SplitTexts.OriginalCut(target.Specification, cut.Stays.Specification!, facts);
        var halfText = SplitTexts.NewHalf(
            WaitsFor(question, blockers.Select(id => read.Rows[id].Key)), targetKey, cut.Moves.Specification!);
        var comment = SplitTexts.CutComment(facts, targetKey, newTitle ?? target.Title, halfTitle);

        var refusal = SplitCut.Composed(targetKey, originalText, stays.Count)
            ?? SplitCut.Composed(halfKey, halfText, moves.Count)
            ?? SplitCut.Comment(comment);
        if (refusal is not null) return (null, refusal);

        return (new CutWrite(
            target, kind, targetKey, newTitle, originalText, halfTitle, halfText, halfKey, alone ? null : first,
            read.HalfColumnId ?? target.StatusId, comment, facts, halfWaiters, blockers, facts.StandsAlone), null);
    }

    private async Task<ActionResult<SplitResultDto>> SplitAsync(
        SplitRead read, SplitPlanDto plan, EfHatchIssue original, List<long> movedOrder, Dictionary<long, EfHatchIssue> moved,
        List<long> cutOrder, Dictionary<long, EfHatchIssue> cuts, EfHatchComment? old, string? words, string? question,
        string? title, HashSet<long> notWaiting, DateTimeOffset? lookAgain, string actor, string actorKind, Guid? setBy, long? madeOn, DateTimeOffset now,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction, CutWrite? cutWrite, CancellationToken ct)
    {
        var originalKey = plan.Key!;
        var bottoms = new ColumnBottoms(ranks);
        var target = cutWrite?.Target;
        var alone = cutWrite is { Alone: true };

        // A mark to split ends with the split, on the ticket split and on the one cut. Before any copy is staged
        // and before the pause below, so the reason reads split.
        SplitRequests.EndAndRecord(original, SplitRequests.Split, actor, now);
        if (target is not null) SplitRequests.EndAndRecord(target, SplitRequests.Split, actor, now);

        // Read before anything is written: where a task shares its story's branch decides whether a second story waits.
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        // ---- The new epic, and a second story for each story cut in two ----

        async Task<EfHatchIssue> StageCopyAsync(EfHatchIssue source, string name, int? statusId = null)
        {
            var project = source.Project!;
            var copy = new EfHatchIssue
            {
                ProjectId = source.ProjectId,
                Number = project.NextIssueNumber++,
                Type = source.Type,
                Title = name,
                StatusId = statusId ?? source.StatusId,
                Rank = await bottoms.NextAsync(statusId ?? source.StatusId, ct),
                FiledFromId = source.Id,
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await SplitCopies.StageAsync(db, source, copy, ct);
            // The copy takes the column the source stands in; a half stands where the read put it.
            if (statusId is { } column) copy.StatusId = column;
            copy.Events.Add(IssueMoves.Event(actor, EfHatchIssueEvent.Created, new { type = copy.Type, title = copy.Title }, now));
            db.Issues.Add(copy);
            return copy;
        }

        // Where a ticket is cut alone, the new epic is the half.
        var epic = alone
            ? await StageCopyAsync(original, cutWrite!.HalfTitle, cutWrite.StatusId)
            : await StageCopyAsync(original, title ?? plan.Title!);
        var epicKey = IssueKey.Format(original.Project!.Key, epic.Number);
        // A key's pause has no person behind it: it crosses project lines on the split's mark instead.
        PriorityWrites.Stage(epic, PriorityLevels.Paused, setBy, actor, now, bySplit: actorKind == ActorKind.Key);
        // Nobody knows a session parked this until the Ballot says so.
        if (actorKind == ActorKind.Key) epic.SplitUnseenAt = now;

        var seconds = new Dictionary<long, EfHatchIssue>();
        foreach (var id in cutOrder)
        {
            var cut = cuts[id];
            seconds[id] = await StageCopyAsync(cut, SplitPlans.TitleFor(cut.Title));
        }

        string SecondKey(long id) => IssueKey.Format(cuts[id].Project!.Key, seconds[id].Number);

        // The half of a ticket cut below the split one: a copy of the ticket, hung where it stood.
        var half = cutWrite is null ? null : alone ? epic : await StageCopyAsync(target!, cutWrite.HalfTitle, cutWrite.StatusId);
        var halfKey = half is null ? null : IssueKey.Format(target!.Project!.Key, half.Number);
        if (cutWrite is not null && halfKey != cutWrite.HalfKey)
            throw new InvalidOperationException($"the half was counted as {cutWrite.HalfKey} and is {halfKey}");

        // ---- The texts, written by the board ----

        var movedKeys = movedOrder.Select(id => read.Rows[id].Key).ToList();
        var carried = string.IsNullOrWhiteSpace(original.Specification) ? original.Description : original.Specification;

        var blockers = read.Unmet.Where(e => e.IssueId == original.Id).Select(e => e.DependsOnId).Distinct().ToList();

        if (alone)
        {
            epic.Specification = cutWrite!.HalfText;
        }
        else
        {
            var tickets = movedOrder.Select(id => (read.Rows[id].Key, moved[id].Title)).ToList();
            if (cutWrite is not null) tickets.Add((cutWrite.HalfKey, cutWrite.HalfTitle));
            epic.Specification = SplitTexts.NewEpic(
                WaitsFor(question!, blockers.Select(id => read.Rows[id].Key)), tickets, originalKey, carried);
        }

        epic.SpecificationWrittenBy = null;
        epic.SpecificationWrittenByKind = null;
        IssueTextWriters.RecordFiled(db, epic);

        if (cutWrite is not null && !alone)
        {
            half!.Specification = cutWrite.HalfText;
            half.SpecificationWrittenBy = null;
            half.SpecificationWrittenByKind = null;
            IssueTextWriters.RecordFiled(db, half);
        }

        // Where the ticket cut is the split one, its own text is the cut's, below.
        if (!alone)
        {
            var listed = cutWrite is null ? movedKeys : [.. movedKeys, cutWrite.HalfKey];
            original.Specification = SplitTexts.OriginalSection(original.Specification, now, question!, epicKey, listed);
            original.SpecificationWrittenBy = null;
            original.SpecificationWrittenByKind = null;
            original.UpdatedAt = now;
            if (await db.IssueBreakdowns.FirstOrDefaultAsync(b => b.IssueId == original.Id, ct) is { } breakdown)
                breakdown.Specification = original.Specification;
        }

        var cutComment = cutWrite is null ? null : await ApplyCutAsync(cutWrite, actor, now, ct);

        // The ids. The mint is not retried: Postgres has ended the transaction on a first error.
        await db.SaveChangesAsync(ct);

        // A second story hangs under the new epic, or under the second half of the story it sat under.
        foreach (var id in cutOrder)
            seconds[id].ParentId = cuts[id].ParentId is { } above && seconds.TryGetValue(above, out var parentSecond) ? parentSecond.Id : epic.Id;

        // The half hangs where the ticket it was cut from hung: under the second half of its story, or the new epic.
        if (half is not null && !alone)
            half.ParentId = target!.ParentId is { } over && seconds.TryGetValue(over, out var overSecond) ? overSecond.Id : epic.Id;

        // ---- Moves ----

        // The ticket the work left, and the one it reached, for a moved ticket: the split ticket or the story cut above it.
        (long From, string To) Left(long id)
        {
            var at = read.Rows[id].ParentId;
            while (at is { } above && above != original.Id && !cuts.ContainsKey(above))
                at = read.Rows[above].ParentId;

            return at is { } cut && cuts.ContainsKey(cut) ? (cut, SecondKey(cut)) : (original.Id, epicKey);
        }

        foreach (var id in movedOrder)
        {
            var t = moved[id];
            if (t.ParentId == original.Id)
            {
                t.ParentId = epic.Id;
                t.UpdatedAt = now;
            }
            else if (t.ParentId is { } above && seconds.TryGetValue(above, out var second))
            {
                t.ParentId = second.Id;
                t.UpdatedAt = now;
            }

            ClearOwnPriority(t, actor, now);

            var (left, reached) = Left(id);
            t.Events.Add(SplitEvent(actor, "moved", read.Rows[left].Key, reached, now));
        }

        // ---- The question ----

        EfHatchComment? waits;
        if (old is not null && (old.IssueId == original.Id || old.IssueId == target?.Id))
            waits = await QuestionSetAside.StageAsync(db, old, epic.Id, actor, actorKind, now, ct);
        else if (old is not null)
            waits = old;
        else
            waits = QuestionAsks.Stage(db, epic.Id, actor, actorKind, words!, null, null, null, null, now);

        epic.WaitsForQuestion = waits;
        if (lookAgain is not null) LookAgainDay.Stage(epic, lookAgain, actor, now);

        // ---- What waits on what ----

        var added = new HashSet<(long, long)>();
        void Wait(long waiting, long on, string onKey)
        {
            if (!added.Add((waiting, on))) return;

            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting, DependsOnId = on, CreatedBy = actor, CreatedAt = now });
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = waiting,
                Actor = actor,
                Kind = EfHatchIssueEvent.DependencyAdded,
                Payload = JsonSerializer.Serialize(new { from = (string?)null, to = onKey }),
                At = now,
            });
        }

        // The new epic still waits on whatever the original still waits on, and what waited on the original waits on both.
        foreach (var blocker in blockers) Wait(epic.Id, blocker, read.Rows[blocker].Key);
        foreach (var waiter in read.WaitOnEpic)
            if (!notWaiting.Contains(waiter)) Wait(waiter, epic.Id, epicKey);

        // The half waits on the ticket it was cut from, and on what that still waits on. What waited on the
        // ticket waits on the half too, unless it was said to need only the half that stays.
        if (cutWrite is not null)
        {
            Wait(half!.Id, target!.Id, cutWrite.TargetKey);
            foreach (var blocker in cutWrite.Blockers) Wait(half.Id, blocker, read.Rows[blocker].Key);
            foreach (var waiter in cutWrite.Waiters)
                if (!notWaiting.Contains(waiter)) Wait(waiter, half.Id, cutWrite.HalfKey);
        }

        // A story cut in two is done the same way for its second half.
        foreach (var id in cutOrder)
        {
            var second = seconds[id];
            var secondKey = SecondKey(id);

            foreach (var blocker in read.Unmet.Where(e => e.IssueId == id).Select(e => e.DependsOnId).Distinct())
                Wait(second.Id, blocker, read.Rows[blocker].Key);
            foreach (var waiter in read.Waiters.Where(w => w.DependsOnId == id).Select(w => w.IssueId).Distinct())
                if (!notWaiting.Contains(waiter)) Wait(waiter, second.Id, secondKey);

            // Work begun on the shared branch has to land before the second half starts on top of it.
            if (moved.Values.Any(t => t.StartedAt is not null && tree.SharedStoryOf(t.Id) == id))
                Wait(second.Id, id, read.Rows[id].Key);
        }

        // ---- History ----

        // What left a ticket, kept on the event its sessions are told it from - see SplitOffRead.
        EfHatchIssueEvent LeftBehind(string role, long id, string from, string to, IReadOnlyList<long> left, string? alsoLeft = null) => new()
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.SplitOff,
            Payload = new SplitOffPayload(
                role, from, to, question, epicKey,
                left.Select(t => read.Rows[t].Key).Concat(alsoLeft is null ? [] : [alsoLeft]).ToList(),
                left.Where(t => moved[t].StartedAt is not null && tree.SharedStoryOf(t) == id)
                    .Select(t => read.Rows[t].Key).ToList()).Serialize(),
            At = now,
        };

        var halfAbove = cutWrite is { Alone: false } ? cutWrite.HalfKey : null;

        if (!alone)
            original.Events.Add(LeftBehind("original", original.Id, originalKey, epicKey, movedOrder, halfAbove));

        // The ticket cut says what stays, what moved and why what stays is worth landing - the facts of its comment.
        if (cutWrite is not null)
        {
            target!.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.SplitOff,
                Payload = new SplitOffPayload(
                    alone ? "original" : "cut", cutWrite.TargetKey, cutWrite.HalfKey, question, cutWrite.HalfKey,
                    [cutWrite.HalfKey], null, cutWrite.Facts.Kept, cutWrite.Facts.Moved,
                    cutWrite.Facts.Also, cutWrite.StandsAlone, cutWrite.Facts.LeftOnBranch).Serialize(),
                At = now,
            });
        }

        // The count is kept here so the Ballot card does not drift as tickets move later. It is not `moved`,
        // which is the list of keys that left a ticket. A half counts as set aside.
        // A cut adds what the card says of it: the ticket cut, by id, so a reader who may not see it learns no key,
        // and the comment that records it. The comment's id is there since the save above.
        var setAside = movedOrder.Count + (cutWrite is null ? 0 : 1);
        object made = cutWrite is null
            ? new { role = "new", from = originalKey, to = epicKey, setAside }
            : new
            {
                role = "new", from = originalKey, to = epicKey, setAside,
                cutId = target!.Id,
                criteriaMoved = cutWrite.Facts.Moved.Count,
                criteriaTotal = plan.Criteria!.Count,
                standsAlone = cutWrite.StandsAlone,
                commentId = cutComment!.Id,
            };
        epic.Events.Add(IssueMoves.Event(actor, EfHatchIssueEvent.SplitOff, made, now));

        // A key never raises anything, but the increment that made this split is work done: one event, on the
        // ticket its own claim held, says so. SplitOffRead skips it - it carries no `moved`.
        if (madeOn is { } on)
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = on,
                Actor = actor,
                Kind = EfHatchIssueEvent.SplitOff,
                Payload = new SplitOffPayload("made", originalKey, epicKey).Serialize(),
                At = now,
            });

        foreach (var id in cutOrder)
        {
            cuts[id].Events.Add(LeftBehind(
                "cut", id, read.Rows[id].Key, SecondKey(id), movedOrder.Where(t => IsUnder(t, id, read)).ToList(),
                halfAbove is not null && IsUnder(target!.Id, id, read) ? halfAbove : null));
            seconds[id].Events.Add(SplitEvent(actor, "second", read.Rows[id].Key, SecondKey(id), now));
        }

        if (cutWrite is { Alone: false })
            half!.Events.Add(SplitEvent(actor, "second", cutWrite.TargetKey, cutWrite.HalfKey, now));

        // What waits on the ticket cut is told once, in its own words, and not that a ticket moved under an epic.
        HashSet<long> told = cutWrite is null ? [] : read.Unmet.Where(e => e.DependsOnId == target!.Id).Select(e => e.IssueId).ToHashSet();
        CommentWaiters(read, epicKey, moved, question, actor, now, told);
        if (cutWrite is not null) CommentHalfWaiters(read, cutWrite, notWaiting, question, actor, now);

        await db.SaveChangesAsync(ct);

        // Everything that moved has to read as paused, or none of it is written.
        var paused = new List<long> { epic.Id };
        paused.AddRange(seconds.Values.Select(s => s.Id));
        paused.AddRange(moved.Keys);
        if (half is not null) paused.Add(half.Id);
        if (await UnpausedAsync(paused, read, ct) is { } unpaused) return Conflict(unpaused);

        if (transaction is not null) await transaction.CommitAsync(ct);

        return Created(
            new Uri($"/api/issues/{cutWrite?.HalfKey ?? epicKey}", UriKind.Relative),
            new SplitResultDto(
                originalKey, epicKey, epic.Title, movedKeys,
                cutOrder.Select(id => new SplitSecondDto(read.Rows[id].Key, SecondKey(id))).ToList(),
                waits.Id, false, cutWrite?.HalfKey));
    }

    /// <summary>
    /// Gives the ticket cut the first text, its comment and its events: the Specification it was sent with the
    /// record of the cut, a <c>respecified</c> event holding the old one, and a title only where one was sent.
    /// Its key, column, claim, branch and pull request are not touched, and neither is its description.
    /// </summary>
    /// <returns>The comment, which has its id once the caller has saved.</returns>
    private async Task<EfHatchComment> ApplyCutAsync(CutWrite cut, string actor, DateTimeOffset now, CancellationToken ct)
    {
        var target = cut.Target;

        if (cut.NewTitle is { } retitled)
        {
            target.Events.Add(IssueMoves.Event(actor, EfHatchIssueEvent.Retitled, new { from = target.Title, to = retitled }, now));
            target.Retitle(retitled);
        }

        target.Events.Add(IssueMoves.Event(
            actor, EfHatchIssueEvent.Respecified, new { from = target.Specification, to = cut.OriginalText }, now));
        target.Specification = cut.OriginalText;
        target.SpecificationWrittenBy = null;
        target.SpecificationWrittenByKind = null;
        target.UpdatedAt = now;
        if (await db.IssueBreakdowns.FirstOrDefaultAsync(b => b.IssueId == target.Id, ct) is { } breakdown)
            breakdown.Specification = cut.OriginalText;

        var comment = new EfHatchComment { IssueId = target.Id, Author = actor, Body = cut.Comment, CreatedAt = now };
        db.Comments.Add(comment);
        return comment;
    }

    /// <summary>One comment on each unfinished ticket outside the split one that waits on the ticket cut, and now on its half.</summary>
    private void CommentHalfWaiters(
        SplitRead read, CutWrite cut, HashSet<long> notWaiting, string? question, string actor, DateTimeOffset now)
    {
        var parked = question is null ? $"{cut.HalfKey} is paused." : $"{cut.HalfKey} is paused until this is decided: {question}";

        foreach (var waiter in cut.Waiters.Where(w => !notWaiting.Contains(w) && !read.Under.Contains(w) && w != read.SplitId))
        {
            var body = $"Part of {cut.TargetKey} moved to {cut.HalfKey}. This ticket waits on {cut.TargetKey}, so it now waits on {cut.HalfKey} too. {parked}";
            db.Comments.Add(new EfHatchComment { IssueId = waiter, Author = actor, Body = body, CreatedAt = now });
        }
    }

    /// <summary>One comment on each unfinished ticket elsewhere that waits on something that moves, as a deferral writes its own.</summary>
    private void CommentWaiters(
        SplitRead read, string epicKey, Dictionary<long, EfHatchIssue>? moved, string? question, string actor, DateTimeOffset now,
        IReadOnlySet<long>? told = null)
    {
        var first = read.Waiters.Where(w => told is null || !told.Contains(w.IssueId))
            .GroupBy(w => w.IssueId).Select(g => g.First()).ToList();
        var parked = question is null ? $"{epicKey} is paused." : $"{epicKey} is paused until this is decided: {question}";

        foreach (var (waiter, on) in first)
        {
            var blocker = read.Rows[on].Key;
            var body = read.Cut.Contains(on)
                ? $"Part of {blocker} moved under {epicKey}. This ticket waits on {blocker}, so it now waits on that part too. {parked}"
                : moved is null
                    ? $"{blocker} is on hold. This ticket waits on it. {parked}"
                    : $"{blocker} moved under {epicKey}. This ticket waits on {blocker}, so it now waits for {epicKey}'s work. {parked}";

            db.Comments.Add(new EfHatchComment { IssueId = waiter, Author = actor, Body = body, CreatedAt = now });
        }
    }

    /// <summary>
    /// Reads the tree as written and names the first of <paramref name="ids"/> that does not read as paused, or null
    /// where all do. The caller rolls back on a sentence.
    /// </summary>
    private async Task<string?> UnpausedAsync(List<long> ids, SplitRead read, CancellationToken ct)
    {
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        foreach (var id in ids)
        {
            if (tree.Pause(id) is not null) continue;

            var name = read.Rows.TryGetValue(id, out var row) ? row.Key : tree.KeyOf(id);
            return $"{name} would not read as paused, so nothing was written.";
        }

        return null;
    }

    /// <summary>A priority of its own other than paused goes back to inherit, so the pause above it reaches it.</summary>
    private static void ClearOwnPriority(EfHatchIssue issue, string actor, DateTimeOffset now)
    {
        if (issue.Priority is { } level && level != PriorityLevels.Paused)
            PriorityWrites.Stage(issue, null, null, actor, now);
    }

    private static EfHatchIssueEvent SplitEvent(string actor, string role, string from, string to, DateTimeOffset now) =>
        IssueMoves.Event(actor, EfHatchIssueEvent.SplitOff, new { role, from, to }, now);

    private static int Depth(long id, SplitRead read)
    {
        var depth = 0;
        var at = read.Rows[id].ParentId;
        while (at is { } above && above != read.SplitId && read.Rows.ContainsKey(above) && depth < 1000)
        {
            depth++;
            at = read.Rows[above].ParentId;
        }

        return depth;
    }

    private static bool IsUnder(long id, long above, SplitRead read)
    {
        var at = read.Rows[id].ParentId;
        for (var step = 0; at is { } parent && step < 1000; step++)
        {
            if (parent == above) return true;
            at = read.Rows.TryGetValue(parent, out var row) ? row.ParentId : null;
        }

        return false;
    }

    /// <summary>Holds the rows of <paramref name="ids"/>, in id order; false where nothing is locked, off Postgres or with no row to lock.</summary>
    private async Task<bool> LockRowsAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var held = ids.Where(id => id != 0).Distinct().Order().ToArray();
        if (held.Length == 0 || !db.Database.IsNpgsql()) return false;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM hatch.\"Issues\" WHERE \"Id\" = ANY({held}) ORDER BY \"Id\" FOR UPDATE", ct);
        return true;
    }

    private async Task LockAsync(int projectId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Projects\" WHERE \"Id\" = {projectId} FOR UPDATE", ct);
        }
    }
}
