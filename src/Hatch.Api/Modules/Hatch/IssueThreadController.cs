using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What has been said about an issue and what has happened to it - the two
/// lists at the bottom of the detail page.
///
/// A sibling of <see cref="IssuesController"/> rather than four more actions on
/// it: the issue controller is already the module's longest file, and these
/// three verbs share nothing with it but the key lookup.
/// </summary>
[ApiController]
[Route("api/issues/{key}")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueThreadController(
    HatchContext db, ICallerIdentity caller, TimeProvider time,
    ChatOutbox? chatOutbox = null, ChatLinks? links = null, IActorDirectory? actors = null) : ControllerBase
{
    /// <summary>The events a caller who named no limit gets.</summary>
    public const int DefaultEvents = 100;

    /// <summary>The most events one page holds.</summary>
    public const int MaxEvents = 500;

    /// <summary>How many characters of an edit's <c>from</c> and <c>to</c> are answered unless <c>text=full</c>.</summary>
    public const int EditTextCut = 280;

    [HttpGet("comments")]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<IReadOnlyList<CommentDto>>> GetComments(string key, CancellationToken ct)
    {
        if (await IssueAsync(key, ct) is not { } found) return NotFound();
        var issueId = found.Id;

        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.IssueId == issueId)
            // Oldest first: a comment thread is read downwards.
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Author, c.Body, c.Kind, c.AnswersId, c.Options, c.Level, c.CreatedAt, c.DeliveredAt, c.DeliveredTo, c.AuthorKind, c.SentAt, c.SentBy, c.AskedAgainId })
            .ToListAsync(ct);

        var elsewhere = await QuestionAskedAgain.ReadAsync(db, comments.Select(c => c.AskedAgainId), ct);

        return comments
            .Select(c => new CommentDto(c.Id, c.Author, c.Body, c.Kind, c.AnswersId, Questions.ReadOptions(c.Options), c.CreatedAt, c.DeliveredAt, c.DeliveredTo,
                c.Kind == EfHatchComment.Question ? QuestionLevels.Normalise(c.Level) : null, AuthorKind: c.AuthorKind, SentAt: c.SentAt, SentBy: c.SentBy,
                AskedAgain: c.AskedAgainId is { } newer ? elsewhere[newer] : null))
            .ToList();
    }

    /// <summary>
    /// Say something on the issue - a note, a question, the answer to one, or a
    /// message to whichever session is working it.
    /// </summary>
    /// <remarks>
    /// Nothing here refuses an API key an answer, and that is a deliberate gap
    /// rather than an oversight. A key is the operator's own credential - it is
    /// what <c>hatch.sh answer</c> types with - and a spawned agent inherits the
    /// same one from the environment it was started in, so the server cannot
    /// tell the person from the process it dispatched. Pretending otherwise
    /// would be a check that reads like a guarantee and is not one.
    ///
    /// What actually holds the loop shut is a step further out: an open question
    /// blocks <see cref="WorkController"/> from dispatching at all, and the
    /// dispatch is a command the operator types. An agent that answered its own
    /// question would be a session that had already been told to stop.
    /// </remarks>
    [HttpPost("comments")]
    [KeyMayWriteTodo]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<CommentDto>> AddComment(string key, CommentCreateRequest request, CancellationToken ct)
    {
        if (await IssueAsync(key, ct) is not { } found) return NotFound();
        var issueId = found.Id;

        var body = request.Body?.Trim();
        if (string.IsNullOrEmpty(body)) return BadRequest("a comment needs something in it");
        if (body.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"a comment is at most {EfHatchComment.MaxBodyLength} characters");

        // Never taken from the request. A level is set by a person once the
        // question exists, so one sent here is refused rather than dropped.
        if (request.Level is not null)
            return BadRequest("a level is set by a person after the question is asked, not when it is asked");

        var kind = request.Kind?.Trim() ?? EfHatchComment.Note;
        if (!EfHatchComment.IsValidKind(kind))
            return BadRequest($"\"{kind}\" is not a kind of comment - it is \"{EfHatchComment.Question}\", \"{EfHatchComment.Answer}\", \"{EfHatchComment.Message}\", \"{EfHatchComment.Repeat}\", \"{EfHatchComment.Draft}\", or nothing at all");

        // A todo is a person's own list item. A question is the loop's - it blocks dispatch
        // and is announced to a room - and so are an answer and a message, so a todo
        // takes the plain note, a repeat ask or an agent's draft and nothing else, before anything is written.
        if (kind == EfHatchComment.Draft && found.Type != EfHatchIssue.Todo)
            return BadRequest("a draft is an answer to a todo - a board issue takes a plain comment");

        if (found.Type == EfHatchIssue.Todo && kind is not (EfHatchComment.Note or EfHatchComment.Repeat or EfHatchComment.Draft))
            return BadRequest($"a comment on a todo is a plain note or a repeat ask, or an agent's draft - a {kind} belongs to the work on a board issue");

        // A draft is what an agent answers with. A person writes a comment, so a person's draft is refused rather than let
        // through to hand somebody's own todo to somebody else.
        if (kind == EfHatchComment.Draft && !await caller.IsProgramAsync(ct))
            return BadRequest("a draft is an agent's - a person writes a comment");

        // The reverse: asking again is a todo's own thing, and a board issue has no one asking for it.
        if (kind == EfHatchComment.Repeat && found.Type != EfHatchIssue.Todo)
            return BadRequest("only a todo can be asked for again");

        // Who asked and where belong to the repeat ask, as an answersId belongs to an answer.
        if (kind != EfHatchComment.Repeat && (request.AskedBy is not null || request.Meeting is not null))
            return BadRequest($"only a \"{EfHatchComment.Repeat}\" says who asked again and in which meeting - leave askedBy and meeting out");

        // An answer names its question; nothing else may. Checked rather than
        // ignored, because a client that sent both a note and an answersId has
        // misunderstood something, and silently dropping half its request is
        // how it stays misunderstood.
        if (kind != EfHatchComment.Answer && request.AnswersId is not null)
            return BadRequest($"only an \"{EfHatchComment.Answer}\" answers a question");

        // Options belong to the asking. Offering them alongside an answer, or a
        // note, is the same misunderstanding as naming a question on one.
        if (kind != EfHatchComment.Question && request.Options is { Count: > 0 })
            return BadRequest($"only a \"{EfHatchComment.Question}\" offers options");

        if (InvalidOptions(request.Options) is { } optionError) return BadRequest(optionError);
        if (kind == EfHatchComment.Question && await InvalidPicturesAsync(issueId, request.Options, ct) is { } pictureError)
            return BadRequest(pictureError);

        // How hard the recommendation is to undo belongs to the asking, as options do. Said as
        // anything but a grade, or alongside something that is not a question, it is refused
        // rather than dropped, so the asker learns what the board did not take.
        var undo = string.IsNullOrWhiteSpace(request.Undo) ? null : request.Undo.Trim().ToLowerInvariant();
        if (undo is not null && kind != EfHatchComment.Question)
            return BadRequest($"only a \"{EfHatchComment.Question}\" says how hard its recommendation is to undo - leave undo out");
        if (undo is not null && !QuestionUndo.IsValid(undo))
            return BadRequest($"\"{undo}\" is not a grade of undo - it is \"{QuestionUndo.Easy}\", \"{QuestionUndo.Hard}\", or nothing at all");

        // Why the question is a person's belongs to the asking in the same way, and is refused in the same ways.
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim().ToLowerInvariant();
        if (reason is not null && kind != EfHatchComment.Question)
            return BadRequest($"only a \"{EfHatchComment.Question}\" says why it is a person's - leave reason out");
        if (reason is not null && !QuestionReasons.IsValid(reason))
            return BadRequest(
                $"\"{reason}\" is not a reason a question is a person's - it is "
                + string.Join(", ", QuestionReasons.All.Select(r => $"\"{r}\""))
                + ", or nothing at all");

        if (kind == EfHatchComment.Draft) return await PostDraftAsync(key, body, ct);

        if (kind == EfHatchComment.Answer)
        {
            if (request.AnswersId is not { } answersId)
                return BadRequest("an answer needs the id of the question it answers");

            var isProgram = await caller.IsProgramAsync(ct);
            var answerer = new AnsweringActor(
                await caller.ActorNameAsync(ct),
                isProgram ? ActorKind.Key : ActorKind.Person,
                // The route's role gate has already refused a pending person, so every person who gets here may.
                MaySetHumanWork: !isProgram);

            var answer = await new QuestionAnswers(db, time, chatOutbox, links)
                .WriteAsync(issueId, answersId, body, answerer, via: null, ct);

            if (answer is null)
            {
                if (await QuestionAskedAgain.ForAsync(db, issueId, answersId, ct) is { } gone)
                    return Conflict(QuestionAskedAgain.Sentence(gone.Key));

                return BadRequest($"comment {answersId} is not an open question on {key}");
            }

            return new CommentDto(
                answer.Id, answer.Author, answer.Body, answer.Kind, answer.AnswersId,
                Questions.ReadOptions(answer.Options), answer.CreatedAt,
                AuthorKind: answer.AuthorKind);
        }

        AskedByDto? askedBy = null;
        string? meeting = null;
        if (kind == EfHatchComment.Repeat)
        {
            meeting = string.IsNullOrWhiteSpace(request.Meeting) ? null : request.Meeting.Trim();
            if (meeting is { Length: > EfHatchIssue.MaxSourceNameLength })
                return BadRequest($"meeting is at most {EfHatchIssue.MaxSourceNameLength} characters");

            if (request.AskedBy is { } asked)
            {
                // Only a test harness builds this controller without a directory; the host always has one.
                if (actors is null) throw new InvalidOperationException("a repeat ask that names who asked needs the actor directory");

                var (read, error) = await TodoOrigin.ReadAskedByAsync(asked, actors, ct);
                if (error is not null) return BadRequest(error);
                askedBy = read;
            }
        }

        var actor = await caller.ActorNameAsync(ct);
        var authorKind = await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person;
        var now = time.GetUtcNow();

        EfHatchComment comment;
        if (kind == EfHatchComment.Question)
        {
            comment = QuestionAsks.Stage(
                db, issueId, actor, authorKind, body, Questions.WriteOptions(Trimmed(request.Options)), undo, reason, level: null, now);
        }
        else
        {
            comment = new EfHatchComment
            {
                IssueId = issueId,
                Author = actor,
                AuthorKind = authorKind,
                Body = body,
                Kind = kind,
                AnswersId = request.AnswersId,
                Options = Questions.WriteOptions(Trimmed(request.Options)),
                Undo = undo,
                CreatedAt = now,
            };
            db.Comments.Add(comment);

            // The event carries no copy of the body - the comment row is the record,
            // and duplicating it here would mean an edit could make the two disagree.
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId,
                Actor = actor,
                Kind = kind switch
                {
                    EfHatchComment.Message => EfHatchIssueEvent.Messaged,
                    EfHatchComment.Repeat => EfHatchIssueEvent.RepeatAsked,
                    _ => EfHatchIssueEvent.Commented,
                },
                Payload = kind == EfHatchComment.Repeat
                    ? JsonSerializer.Serialize(new { askedBy = TodoOrigin.AskedByPayload(askedBy), meeting })
                    : null,
                At = now,
            });
        }

        if (kind == EfHatchComment.Question)
        {
            // The subject needs the comment's own id, which does not exist
            // until it is saved - mint it, queue the message, then save again,
            // all inside one transaction.
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

            await db.SaveChangesAsync(ct);

            if (chatOutbox is not null && links is not null)
            {
                var forChat = await db.Issues.AsNoTracking().Where(i => i.Id == issueId)
                    .Select(i => new { i.ProjectId, i.Title }).FirstAsync(ct);
                var content = QuestionChatContent.Build(
                    links, comment.Id, key, forChat.Title, comment.Body,
                    Questions.ReadOptions(comment.Options), QuestionLevels.Normalise(comment.Level),
                    settle: await QuestionSettleNotes.ReadAsync(db, now, comment.Id, ct, actors));
                await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{comment.Id}", forChat.ProjectId, content, ct);
            }

            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        return new CommentDto(
            comment.Id, comment.Author, comment.Body, comment.Kind, comment.AnswersId,
            Questions.ReadOptions(comment.Options), comment.CreatedAt,
            Level: kind == EfHatchComment.Question ? QuestionLevels.Normalise(comment.Level) : null,
            AuthorKind: comment.AuthorKind,
            AlsoHolds: kind == EfHatchComment.Question ? await HeldBeneathAsync(issueId, ct) : null);
    }

    /// <summary>
    /// The keys of the open tickets beneath <paramref name="issueId"/> that a question on it holds, or null where there are none.
    /// </summary>
    /// <remarks>
    /// The graph is read past the caller's scope, so the ids it gives are narrowed here by a read that keeps the issues query
    /// filter: a ticket the caller may not see is neither named nor counted.
    /// </remarks>
    private async Task<IReadOnlyList<string>?> HeldBeneathAsync(long issueId, CancellationToken ct)
    {
        var beneath = (await WaitingGraph.LoadAsync(db, ct)).OpenBeneath(issueId, question: true);
        if (beneath.Count == 0) return null;

        var rows = await db.Issues.AsNoTracking()
            .Where(i => beneath.Contains(i.Id))
            .Select(i => new { ProjectKey = i.Project.Key, i.Number })
            .ToListAsync(ct);

        if (rows.Count == 0) return null;

        return rows
            .OrderBy(r => r.ProjectKey, StringComparer.Ordinal).ThenBy(r => r.Number)
            .Select(r => $"{r.ProjectKey}-{r.Number}")
            .ToList();
    }

    /// <summary>
    /// A key's draft on a todo it has: the comment, a <c>drafted</c> event, and the todo handed back to the person the key
    /// belongs to, all in one save. A plain note from the key hands nothing back; the draft is what ends its turn.
    /// </summary>
    /// <remarks>
    /// The todo goes back to the top of the owner's inbox (<see cref="TodoHandBack"/>, the code a person's hand-off runs) - unless
    /// it was done or dropped while the key had it. Then the draft is kept and the owner holds the todo, but it stays in its
    /// column and out of the inbox: a key never reopens a todo. Nothing here reaches a chat room or wakes a runner, and
    /// nothing mails the draft - Hatch keeps it and the person sends it.
    /// </remarks>
    private async Task<ActionResult<CommentDto>> PostDraftAsync(string key, string body, CancellationToken ct)
    {
        // Only a test harness builds this controller without a directory; the host always has one.
        if (actors is null) throw new InvalidOperationException("a draft hands the todo back, which needs the actor directory");

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();
        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();

        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Key } me) return BadRequest("a draft is an agent's - a person writes a comment");
        if (todo.AssigneeApiKeyId != me.Id)
            return BadRequest($"{key} is not yours to draft on - a draft answers a todo you have");

        // Only the owner gives an agent a todo, so the owner is who asked. A key with none, or whose owner is gone, has nobody to answer.
        if (me.OwnerId is not { } ownerId || await actors.ResolveAsync(ActorKind.Person, ownerId, ct) is not { } owner)
            return BadRequest("this key belongs to no one now, so there is no one to hand the todo back to");

        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();
        var open = !await TodoStates.IsClosedAsync(db, todo, ct);

        var comment = new EfHatchComment
        {
            IssueId = todo.Id,
            Author = actor,
            AuthorKind = ActorKind.Key,
            Body = body,
            Kind = EfHatchComment.Draft,
            CreatedAt = now,
        };
        db.Comments.Add(comment);
        todo.Events.Add(new EfHatchIssueEvent { Actor = actor, Kind = EfHatchIssueEvent.Drafted, Payload = null, At = now });

        // A closed todo goes back to its person and stays closed: no inbox time, no event for it, its column untouched.
        await TodoHandBack.HandBackAsync(db, actors, todo, owner, actor, now, inbox: open, ct);
        todo.UpdatedAt = now;

        // Sent through the queue the batch is already in one transaction (and a draft is refused there), so this joins one only if open.
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.SaveChangesAsync(ct);

        // The draft has an id only after the save above; the giver is recorded with it in the same transaction.
        TodoGiving.Give(todo, me, now, comment.Id);
        await db.SaveChangesAsync(ct);

        if (transaction is not null) await transaction.CommitAsync(ct);

        return new CommentDto(
            comment.Id, comment.Author, comment.Body, comment.Kind, comment.AnswersId,
            Questions.ReadOptions(comment.Options), comment.CreatedAt,
            AuthorKind: comment.AuthorKind);
    }

    /// <summary>
    /// A person says an agent's draft on a todo was sent: the draft takes the day and who said it, and the todo's trail takes one
    /// <c>draft_sent</c> event, in one save. Nothing is sent, and the todo stays as it was - open if it was open.
    /// </summary>
    /// <remarks>
    /// Saying it twice, or two people saying it, writes once: the draft is answered as it stands, with no second event and no change to
    /// who said it first. That is why the queue's <c>sent</c> change never clashes. A key is refused by <see cref="TodoKeyRefusalFilter"/>
    /// when it holds the todo, and here by the person check for one it does not.
    /// </remarks>
    [HttpPut("comments/{commentId:long}/sent")]
    [TodoAct(TodoKeyRefusals.Sent)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<CommentDto>> PutCommentSent(string key, long commentId, CancellationToken ct)
    {
        // Only a test harness builds this controller without a directory; the host always has one.
        if (actors is null) throw new InvalidOperationException("saying a draft was sent needs the actor directory");

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();
        var todo = await db.Issues.WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();

        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me)
            return BadRequest("saying a draft was sent is a person's - an agent posts the draft, the person sends it");
        if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == todo.ProjectId && m.PersonId == me.Id, ct))
            return BadRequest("saying a draft was sent is for someone on the todo's list - you are not on it");

        var comment = await db.Comments.FirstOrDefaultAsync(c => c.Id == commentId && c.IssueId == todo.Id, ct);
        if (comment is null || comment.Kind != EfHatchComment.Draft) return BadRequest("only a draft can be marked sent");

        // Said already, by this person or another: the draft stands as it is, and nothing more is written.
        if (comment.SentAt is null)
        {
            var actor = await caller.ActorNameAsync(ct);
            var now = time.GetUtcNow();
            comment.SentAt = now;
            comment.SentBy = actor;
            todo.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.DraftSent,
                Payload = JsonSerializer.Serialize(new { commentId = comment.Id }),
                At = now,
            });
            await db.SaveChangesAsync(ct);
        }

        return new CommentDto(
            comment.Id, comment.Author, comment.Body, comment.Kind, comment.AnswersId,
            Questions.ReadOptions(comment.Options), comment.CreatedAt,
            AuthorKind: comment.AuthorKind, SentAt: comment.SentAt, SentBy: comment.SentBy);
    }

    /// <summary>
    /// Why a set of offered answers cannot be stored, or null when it can.
    /// </summary>
    /// <remarks>
    /// Every rule here is about being readable rather than about being valid
    /// JSON. A label long enough to be a paragraph is a label nobody can press;
    /// two options saying the same thing is a choice nobody can make; and a
    /// recommendation on half the list is not a recommendation. These are the
    /// things that would otherwise arrive as an unusable menu on a ticket
    /// nobody can move.
    /// </remarks>
    private static string? InvalidOptions(IReadOnlyList<QuestionOptionDto>? options)
    {
        if (options is not { Count: > 0 }) return null;

        if (options.Count == 1)
            return "a question with one option is not a question - offer two, or ask in prose";

        if (options.Count > QuestionOptionDto.MaxPerQuestion)
            return $"at most {QuestionOptionDto.MaxPerQuestion} options - a question with more than that is two questions";

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var option in options)
        {
            var label = option.Label?.Trim();
            if (string.IsNullOrEmpty(label)) return "every option needs a label";

            if (label.Length > QuestionOptionDto.MaxLabelLength)
                return $"an option label is at most {QuestionOptionDto.MaxLabelLength} characters - the reasoning goes in its detail";

            // The label is what the answer's body becomes, so two that differ
            // only by case would leave a thread nobody can read back.
            if (!labels.Add(label)) return $"two options are both called \"{label}\"";

            if (option.Detail is { Length: > QuestionOptionDto.MaxDetailLength })
                return $"an option detail is at most {QuestionOptionDto.MaxDetailLength} characters";
        }

        if (options.Count(o => o.Recommended) > 1)
            return "at most one option may be recommended";

        // The option that goes on without a person is the way round the recommendation's chore, so it
        // exists only where there is a chore to go round, and never is the recommendation itself.
        var goesOn = options.Where(o => o.GoesOn).ToList();
        if (goesOn.Count == 0) return null;

        if (goesOn.Count > 1)
            return "at most one option may go on without a person";

        if (goesOn[0].Recommended)
            return $"the recommended option cannot be the one that goes on without a person - \"{goesOn[0].Label.Trim()}\" is both";

        if (goesOn[0].NeedsPerson)
            return $"an option cannot both need a person and go on without one - \"{goesOn[0].Label.Trim()}\" is both";

        return options.Any(o => o.Recommended && o.NeedsPerson)
            ? null
            : "an option that goes on without a person needs a recommended option that needs one - mark the recommendation as needing a person, or drop the fallback";
    }

    /// <summary>An <c>/api/images/&lt;id&gt;</c> link, relative or absolute. No host is checked: the board's address is not this code's to know.</summary>
    private static readonly Regex ImageLink = new(
        @"^(?:https?://[^/]+)?/api/images/(?<id>[0-9a-fA-F-]{36})/?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The image id a picture value names, or null where it is neither a bare id nor an image link.</summary>
    private static Guid? PictureId(string value)
    {
        var text = value.Trim();
        if (Guid.TryParse(text, out var bare)) return bare;
        return ImageLink.Match(text) is { Success: true } link && Guid.TryParse(link.Groups["id"].Value, out var linked)
            ? linked
            : null;
    }

    /// <summary>
    /// Why an option's picture is refused, or null. Shape first, then two options sharing one, then whether the
    /// image exists, then whether it belongs to another project. The images are read once for the whole question,
    /// and not at all where no option carries a picture.
    /// </summary>
    private async Task<string?> InvalidPicturesAsync(long issueId, IReadOnlyList<QuestionOptionDto>? options, CancellationToken ct)
    {
        var named = options?.Where(o => !string.IsNullOrWhiteSpace(o.Picture)).Select(o => o.Picture!).ToList();
        if (named is not { Count: > 0 }) return null;

        var ids = new List<Guid>();
        foreach (var value in named)
        {
            if (PictureId(value) is not { } id) return "an option picture is an image id or an /api/images/<id> link";
            ids.Add(id);
        }

        if (ids.Distinct().Count() != ids.Count) return "two options name the same picture";

        var images = await db.Attachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && ImagesController.ImageContentTypes.Contains(a.ContentType))
            .Select(a => new { a.Id, a.ProjectId })
            .ToListAsync(ct);
        if (images.Count != ids.Count) return "a picture names no image on this board";

        var issueProject = await db.Issues.AsNoTracking().Where(i => i.Id == issueId).Select(i => i.ProjectId).FirstAsync(ct);
        return images.Any(i => i.ProjectId is { } project && project != issueProject)
            ? "a picture is stored under another project"
            : null;
    }

    /// <summary>The options as they will be stored: whitespace off, a picture as a lower-case id, and nothing else changed.</summary>
    private static IReadOnlyList<QuestionOptionDto>? Trimmed(IReadOnlyList<QuestionOptionDto>? options) =>
        options is { Count: > 0 }
            ? options.Select(o => o with
            {
                Label = o.Label.Trim(),
                Detail = string.IsNullOrWhiteSpace(o.Detail) ? null : o.Detail.Trim(),
                Picture = string.IsNullOrWhiteSpace(o.Picture) ? null : PictureId(o.Picture)?.ToString("D"),
            }).ToList()
            : null;

    /// <summary>
    /// The audit trail, newest first - the order it is read in, because the
    /// question is almost always "what just happened to this" - a page at a time.
    /// </summary>
    /// <remarks>
    /// Ordered by <c>At</c> descending, then <c>Id</c> descending. A timed todo
    /// change writes an <c>At</c> earlier than its id suggests, so
    /// <paramref name="before"/> is read back to its own <c>At</c> and
    /// <c>Id</c> and never compared by id alone.
    ///
    /// A page shorter than <paramref name="limit"/> is the last one.
    /// </remarks>
    /// <param name="key">The issue's display key.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <param name="limit">How many events to answer, 1 to <see cref="MaxEvents"/>.</param>
    /// <param name="before">The id of one of this issue's events: only what sorts after it is answered.</param>
    /// <param name="kind">Narrows to these kinds; repeat it to name several. An unknown kind matches nothing.</param>
    /// <param name="text"><c>full</c> answers an edit's texts whole rather than cut to <see cref="EditTextCut"/> characters.</param>
    [HttpGet("events")]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<IReadOnlyList<IssueEventDto>>> GetEvents(
        string key, CancellationToken ct,
        [FromQuery] int limit = DefaultEvents, [FromQuery] long? before = null,
        [FromQuery] List<string>? kind = null, [FromQuery] string? text = null)
    {
        if (limit is < 1 or > MaxEvents)
            return BadRequest($"a limit is between 1 and {MaxEvents} - not {limit}");

        if (text is not (null or "full"))
            return BadRequest($"text is \"full\" or left out - not \"{text}\"");

        if (await IssueAsync(key, ct) is not { } found) return NotFound();
        var issueId = found.Id;

        var narrowed = db.IssueEvents.AsNoTracking().Where(e => e.IssueId == issueId);

        if (before is { } beforeId)
        {
            var mark = await narrowed.Where(e => e.Id == beforeId)
                .Select(e => new { e.At, e.Id })
                .FirstOrDefaultAsync(ct);
            if (mark is null) return BadRequest($"before names one of this issue's events - {beforeId} is not one");

            narrowed = narrowed.Where(e => e.At < mark.At || (e.At == mark.At && e.Id < mark.Id));
        }

        var kinds = (kind ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        if (kinds.Count > 0) narrowed = narrowed.Where(e => kinds.Contains(e.Kind));

        var events = await narrowed
            .OrderByDescending(e => e.At)
            .ThenByDescending(e => e.Id)
            .Take(limit)
            .ToListAsync(ct);

        var names = await ConversationStamps.NamesAsync(actors, events, ct);
        return events.Select(e =>
        {
            var dto = ConversationStamps.Dto(e, names);
            return text == "full" ? dto : dto with { Payload = IssueEventPayload.Cut(e.Kind, dto.Payload) };
        }).ToList();
    }

    private async Task<(long Id, string Type)?> IssueAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        var row = await db.Issues.WithKey(projectKey, number).Select(i => new { i.Id, i.Type }).FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Id, row.Type);
    }
}
