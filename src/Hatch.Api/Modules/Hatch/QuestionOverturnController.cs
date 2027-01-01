using System.Globalization;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person who disagrees with a decision the loop took without them says so
/// on the look-back question, and the rework is filed for them.
/// </summary>
/// <remarks>
/// <para>A sibling of <see cref="IssueThreadController"/> and key-accepting as
/// it is: whoever may answer a question may overturn it, and the answer is the
/// same comment a press of an option writes. Keeping the recommended option
/// needs nothing here - the page answers with its label through the comments
/// route.</para>
///
/// <para>The answer, its event and the task are one <c>SaveChanges</c>, so a
/// question is never answered against the loop with no rework filed.</para>
///
/// <para>The board's own human-work question is the exception: nothing was built, so overturning it files no
/// task. It takes the board's mark off the ticket instead, and only a person may (<see cref="NotAPersonToLiftSentence"/>).</para>
/// </remarks>
[ApiController]
[Route("api/issues/{key}")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class QuestionOverturnController(
    HatchContext db, RankService ranks, ICallerIdentity caller, TimeProvider time,
    ChatOutbox? chatOutbox = null, ChatLinks? links = null) : ControllerBase
{
    /// <summary>Same bound as <see cref="IssuesController"/>'s, for the same reason.</summary>
    private const int MintAttempts = 5;

    /// <summary>
    /// Answer a look-back question against the loop and file the task that
    /// brings the work in line - see <see cref="QuestionOverturnRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para>Refused with a sentence: an empty or over-long answer, a comment
    /// that is not a question on the issue, a question a person has answered
    /// (whatever else answered it too), a question a key answered at
    /// <c>hold</c>, a question not asked at <c>merge</c> with no answers at
    /// all, and one whose issue has not reached a terminal column with no
    /// answers at all. A question is a look-back - <see cref="Questions.IsLookBack"/>
    /// - either because every answer it has is a key's, at <c>build</c> or
    /// <c>merge</c>, or because, as before, it was asked at <c>merge</c> and
    /// has none at all once its issue reaches a terminal column. Anything
    /// else can still be answered the ordinary way.</para>
    ///
    /// <para>The task is filed under the issue, or under its nearest ancestor
    /// that can take a task where the issue cannot (a task cannot hang under a
    /// task), and under nothing where none can. It lands where a filing lands
    /// today: the leftmost column for a person, the agents' column for a key.
    /// No WIP gate, as there - nothing chose the column.</para>
    /// </remarks>
    [HttpPost("questions/{id:long}/overturn")]
    public async Task<ActionResult<QuestionOverturnDto>> Overturn(
        string key, long id, QuestionOverturnRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).Include(i => i.Status).WithKey(projectKey, number)
            .FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var answer = request.Answer?.Trim();
        if (string.IsNullOrEmpty(answer)) return BadRequest("an overturning answer needs something in it");
        if (answer.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"an answer is at most {EfHatchComment.MaxBodyLength} characters");

        // Tracked: the overturn stamps it, in the same save as the answer.
        var question = await db.Comments.FirstOrDefaultAsync(
            c => c.Id == id && c.IssueId == issue.Id && c.Kind == EfHatchComment.Question, ct);
        if (question is null) return BadRequest($"comment {id} is not a question on {key}");

        // Lifting the board's human-work mark is a person's call, whatever else is true of the question.
        var liftsHumanWork = question.OnAnswer == EfHatchComment.OnAnswerHumanWork;
        if (liftsHumanWork && await caller.IsProgramAsync(ct))
            return StatusCode(StatusCodes.Status403Forbidden, NotAPersonToLiftSentence);

        // One the board settled would otherwise read as a decision to look back on.
        if (question.AskedAgainId is not null && await QuestionAskedAgain.ForAsync(db, issue.Id, id, ct) is { } gone)
            return Conflict(QuestionAskedAgain.Sentence(gone.Key));

        var answers = await db.Comments.AsNoTracking()
            .Where(a => a.AnswersId == id)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.AuthorKind, a.Body })
            .ToListAsync(ct);

        if (!Questions.IsLookBack(question.Level, issue.Status!.IsTerminal, answers.Select(a => a.AuthorKind).ToList(), question.SettledAt is not null))
        {
            if (answers.Any(a => a.AuthorKind != ActorKind.Key))
                return BadRequest($"question {id} is already answered, so there is nothing to overturn");

            if (answers.Count > 0)
                return BadRequest($"question {id} was answered at {QuestionLevels.HoldName}, so it was already decided - there is nothing to look back on");

            if (QuestionLevels.Normalise(question.Level) != QuestionLevels.MergeName)
                return BadRequest($"question {id} was not asked at {QuestionLevels.MergeName}, so the work waited for it - answer it, there is nothing to overturn");

            return BadRequest($"{key} has not closed, so question {id} is not yet a look back - answer it the ordinary way");
        }

        if (liftsHumanWork) return await OverturnHumanWorkAsync(issue, question, id, answer, answers.Select(a => a.AuthorKind).ToList(), ct);

        var status = await FilingColumnAsync(ct);
        if (status is null) return Conflict("this board has no columns to put an issue in");

        var parentId = await ParentForAsync(issue, ct);
        var parentRead = parentId is null
            ? null
            : await db.Issues.Where(i => i.Id == parentId)
                .Select(i => new { Category = (int?)i.Category, Marked = i.SplitAskedAt != null })
                .FirstOrDefaultAsync(ct);
        var parentCategory = parentRead?.Category;
        var actor = await caller.ActorNameAsync(ct);
        var authorKind = await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person;
        var now = time.GetUtcNow();

        // What the board went ahead on where it settled the question, else the recommendation.
        var wentAheadOn = question.SettledOn
            ?? Questions.ReadOptions(question.Options)?.FirstOrDefault(o => o.Recommended)?.Label;
        var programAnswer = answers.Count > 0 ? Questions.FirstLine(answers[0].Body) : null;
        var title = $"Bring {key} in line with the answer";
        var description = Describe(key, id, question.Body, wentAheadOn, programAnswer, answer, actor, now);

        if (authorKind == ActorKind.Person) await SplitUnseen.ClearByAnswerAsync(db, id, ct);

        if (chatOutbox is not null && links is not null)
        {
            var lookBack = Questions.IsLookBack(
                question.Level, issue.Status!.IsTerminal, [..answers.Select(a => a.AuthorKind), authorKind]);
            var content = QuestionChatContent.Build(
                links, id, key, issue.Title, question.Body, Questions.ReadOptions(question.Options),
                QuestionLevels.Normalise(question.Level), actor, answer, lookBack);
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{id}", issue.ProjectId, content, ct);
        }

        for (var attempt = 1; ; attempt++)
        {
            var project = await db.Projects.FirstAsync(p => p.Id == issue.ProjectId, ct);
            var taskNumber = project.NextIssueNumber;

            var comment = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = actor,
                AuthorKind = authorKind,
                Body = answer,
                Kind = EfHatchComment.Answer,
                AnswersId = id,
                CreatedAt = now,
            };
            var answered = new EfHatchIssueEvent
            {
                IssueId = issue.Id,
                Actor = actor,
                Kind = EfHatchIssueEvent.Answered,
                Payload = JsonSerializer.Serialize(IssueEventPayload.Answered(id)),
                At = now,
            };
            var task = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = taskNumber,
                Type = "task",
                Category = Categories.AtFiling(null, "task", parentCategory),
                Title = title,
                TitleStandIn = true,
                Specification = description,
                StatusId = status.Id,
                ParentId = parentId,
                FiledFromId = issue.Id,
                Rank = await ranks.BottomAsync(status.Id, ct),
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            var created = new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.Created,
                Payload = JsonSerializer.Serialize(new { type = task.Type, title }),
                At = now,
            };
            task.Events.Add(created);

            // The mint and the rework in one SaveChanges - NextIssueNumber is a
            // concurrency token, so a second request that read the same number
            // fails here rather than writing a second AER-12.
            project.NextIssueNumber++;
            question.OverturnedAt = now;
            db.Comments.Add(comment);
            db.IssueEvents.Add(answered);
            db.Issues.Add(task);

            // A parent marked to be split has its child now, so the mark has done its work. Read only when marked.
            if (parentRead is { Marked: true } && await db.Issues.FirstOrDefaultAsync(i => i.Id == parentId, ct) is { } markedParent)
                SplitRequests.EndAndRecord(markedParent, SplitRequests.Child, actor, now);
            var breakdown = IssueTextWriters.RecordFiled(db, task);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                Unstage(project, comment, answered, task, created, breakdown);
                await db.Entry(project).ReloadAsync(ct);
                continue;
            }
            catch (DbUpdateException)
            {
                Unstage(project, comment, answered, task, created, breakdown);
                return Conflict("could not mint an issue number - try again");
            }

            var read = (await Questions.ProjectAsync(db, db.Comments.AsNoTracking().Where(c => c.Id == id), ct, time: time))[0];
            return Ok(new QuestionOverturnDto(read, IssueKey.Format(project.Key, taskNumber)));
        }
    }

    /// <summary>
    /// The 403's sentence for a key that tries to overturn the board's human-work question: lifting human work is
    /// a person's, as setting it is (<see cref="IssueHumanWorkController.NotAPersonSentence"/>).
    /// </summary>
    internal const string NotAPersonToLiftSentence = "lifting human work is a person's call, not an agent's";

    /// <summary>
    /// A person overturns the board's human-work question. Nothing was built, so no task is filed and no number is
    /// minted: the answer, its event and <see cref="EfHatchComment.OverturnedAt"/> are one save. The mark comes off
    /// only where it is still the board's: the issue's newest human-work event was the board's, for this question,
    /// and the issue still holds <c>human</c>. A person's own later choice stands.
    /// </summary>
    private async Task<ActionResult<QuestionOverturnDto>> OverturnHumanWorkAsync(
        EfHatchIssue issue, EfHatchComment question, long id, string answer, IReadOnlyList<string?> priorKinds, CancellationToken ct)
    {
        var key = IssueKey.Format(issue.Project!.Key, issue.Number);
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        if (chatOutbox is not null && links is not null)
        {
            var lookBack = Questions.IsLookBack(
                question.Level, issue.Status!.IsTerminal, [..priorKinds, ActorKind.Person]);
            var content = QuestionChatContent.Build(
                links, id, key, issue.Title, question.Body, Questions.ReadOptions(question.Options),
                QuestionLevels.Normalise(question.Level), actor, answer, lookBack);
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{id}", issue.ProjectId, content, ct);
        }

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = actor,
            AuthorKind = ActorKind.Person,
            Body = answer,
            Kind = EfHatchComment.Answer,
            AnswersId = id,
            CreatedAt = now,
        });
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id,
            Actor = actor,
            Kind = EfHatchIssueEvent.Answered,
            Payload = JsonSerializer.Serialize(IssueEventPayload.Answered(id)),
            At = now,
        });
        question.OverturnedAt = now;
        await SplitUnseen.ClearByAnswerAsync(db, id, ct);

        if (await BoardsMarkAsync(issue, id, ct) is { } restore)
            HumanWorkWrites.Stage(issue, restore.Value, actor, now, restore.Local);

        await db.SaveChangesAsync(ct);

        var read = (await Questions.ProjectAsync(db, db.Comments.AsNoTracking().Where(c => c.Id == id), ct, time: time))[0];
        return Ok(new QuestionOverturnDto(read, null));
    }

    /// <summary>
    /// What to put back where the issue's human work is still the board's mark for <paramref name="questionId"/>,
    /// else null. Still the board's means the issue's newest <c>human_work_changed</c> event is the board's with
    /// this question's id, and the issue's own value is still <c>human</c>.
    /// </summary>
    private async Task<(bool? Value, bool Local)?> BoardsMarkAsync(EfHatchIssue issue, long questionId, CancellationToken ct)
    {
        if (HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true) != HumanWorkValues.Human) return null;

        var newest = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .FirstOrDefaultAsync(ct);
        if (newest is null || newest.Actor != DecisionsReport.BoardName || newest.Payload is null) return null;

        try
        {
            using var payload = JsonDocument.Parse(newest.Payload);
            var root = payload.RootElement;
            if (!root.TryGetProperty("questionId", out var asked) || asked.ValueKind != JsonValueKind.Number
                || asked.GetInt64() != questionId) return null;

            var from = root.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            return HumanWorkValues.TryParse(from, out var value, out var local) ? (value, local) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The column a filing lands in: the agents' for a program, the leftmost
    /// for a person - <see cref="IssuesController.CreateIssueAsync"/>'s own
    /// choice, so the two cannot come to disagree.
    /// </summary>
    private async Task<EfHatchStatus?> FilingColumnAsync(CancellationToken ct)
    {
        Task<EfHatchStatus?> Leftmost() =>
            db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstOrDefaultAsync(ct);

        return await caller.IsProgramAsync(ct)
            ? await db.Statuses.FirstOrDefaultAsync(s => s.AgentFiles && !s.IsDeferred && !s.IsTerminal, ct)
              ?? await Leftmost()
            : await Leftmost();
    }

    /// <summary>
    /// The issue itself where it can take a task, else the nearest ancestor
    /// that can, else nothing.
    /// </summary>
    private async Task<long?> ParentForAsync(EfHatchIssue issue, CancellationToken ct)
    {
        var legal = EfHatchIssue.LegalParentTypes["task"];
        var seen = new HashSet<long> { issue.Id };
        var at = issue;

        while (!legal.Contains(at.Type))
        {
            if (at.ParentId is not { } parentId || !seen.Add(parentId)) return null;

            var parent = await db.Issues.AsNoTracking().FirstOrDefaultAsync(i => i.Id == parentId, ct);
            if (parent is null) return null;
            at = parent;
        }

        return at.Id;
    }

    private static string Describe(
        string key, long questionId, string body, string? wentAheadOn, string? programAnswer, string answer, string actor, DateTimeOffset now)
    {
        var decided = programAnswer is not null
            ? $"The loop decided: {programAnswer}"
            : wentAheadOn is null
                ? "No option was recommended, so the work went ahead without a recommendation."
                : $"The loop decided: {wentAheadOn}";

        var quoted = string.Join('\n', body.Replace("\r\n", "\n").Split('\n').Select(l => $"> {l}"));

        return
            $"A decision the loop took on {key} without a person has been overturned.\n\n" +
            $"{decided}\n\n" +
            $"{actor} decided instead: {answer}\n\n" +
            $"Overturned by {actor} on {now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.\n\n" +
            "Bring the work in line with the answer.\n\n" +
            $"It was asked on {key} as question {questionId}, so a session can read it there. The question:\n\n" +
            quoted;
    }

    /// <summary>
    /// Only what this attempt staged: the project goes back to what it was read
    /// as by the reload the caller does next, and everything else is dropped.
    /// </summary>
    private void Unstage(EfHatchProject project, params object?[] staged)
    {
        foreach (var entity in staged.OfType<object>()) db.Entry(entity).State = EntityState.Detached;
        db.Entry(project).State = EntityState.Unchanged;
    }
}
