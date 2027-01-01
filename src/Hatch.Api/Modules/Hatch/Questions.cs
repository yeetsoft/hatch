using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One definition of "open," and one of "waiting on somebody" - used by
/// everything that asks either.
///
/// A question is open when no comment answers it and it was not asked again
/// elsewhere (<see cref="StillOpen"/>) - computed here rather than
/// stored as a flag on the row, so a question cannot be open and answered at
/// the same time because two writes disagreed. Waiting narrows that to a
/// question whose issue stands outside a terminal or deferred column, or one
/// asked at <c>merge</c> on a terminal issue, which the work did not wait for
/// and which stays owed a look back after the board closes the issue: open is
/// the whole record, waiting is what is actually owed. A deferred column is
/// read first and leaves a question out at every level, and a terminal issue a
/// person moved there leaves its look backs out too (<see cref="PersonClosed"/>).
/// <see cref="BoardController"/>, <see cref="Rollup"/>,
/// <see cref="AttentionRead"/> and <see cref="QuestionsController"/>
/// all read Waiting now; <see cref="BuildCheckController"/> still reads
/// Open, on purpose, for the reason it names where it calls in. They share
/// this file so none of them can come to a different answer than the others
/// asking the same question.
/// </summary>
public static class Questions
{
    /// <summary>Every unanswered question in the house.</summary>
    public static IQueryable<EfHatchComment> Open(HatchContext db) => Open(db, ignoreFilters: false);

    /// <summary>
    /// Every unanswered question in the house. <paramref name="ignoreFilters"/> reads every
    /// project's, boards only, and looks answers up the same way: query-wide, so an answer
    /// in a project the reader cannot see still answers.
    /// </summary>
    private static IQueryable<EfHatchComment> Open(HatchContext db, bool ignoreFilters)
    {
        var comments = Comments(db, ignoreFilters);
        return comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question)
            .StillOpen(comments);
    }

    /// <summary>
    /// These questions less each one a mark to split its ticket names (<see cref="EfHatchIssue.SplitAskedQuestionId"/>):
    /// a person has said "not now" to it, so while the mark stands nobody is asked it. Only that question; the
    /// ticket's others wait as before. <c>hatch questions</c>, Search and the ticket page still list it.
    /// </summary>
    public static IQueryable<EfHatchComment> NotForSplit(this IQueryable<EfHatchComment> questions) =>
        questions.Where(c => c.Issue!.SplitAskedQuestionId != c.Id);

    /// <summary>
    /// The questions among these that are open: nothing in <paramref name="comments"/> answers them, and none was
    /// set aside and asked again elsewhere (<see cref="EfHatchComment.AskedAgainId"/>). The one place that says so.
    /// </summary>
    public static IQueryable<EfHatchComment> StillOpen(
        this IQueryable<EfHatchComment> questions, IQueryable<EfHatchComment> comments) =>
        questions.Where(c => c.AskedAgainId == null && !comments.Any(a => a.AnswersId == c.Id));

    private static IQueryable<EfHatchComment> Comments(HatchContext db, bool ignoreFilters) =>
        ignoreFilters ? db.Comments.IgnoreQueryFilters().BoardsOnly() : db.Comments;

    /// <summary>
    /// Every unanswered question outside a terminal or deferred column, every unanswered <c>merge</c> question on a terminal (not deferred) issue, and every <c>build</c> or <c>merge</c> question a key alone has answered on an issue outside a deferred column - the one a person is actually still owed. An operator who defers a ticket is asked nothing more about it; moving it back out brings its questions back.
    /// </summary>
    /// <remarks>
    /// A look back on a terminal issue a person moved there is dropped too: the operator who moves a ticket to Done has said they are finished with it. When the board carried it there - a merged pull request, a close hop - the look back stays until a person answers it. See <see cref="PersonClosed"/>. Moving the issue back out of the terminal column brings the question back, and the issue's own page lists it throughout, since <see cref="ForIssueAsync"/> never reads this. Async because who closed an issue is read from its events, not from the question's row.
    /// </remarks>
    /// <param name="ignoreFilters">
    /// Reads every project's questions, boards only, as <see cref="WaitingLevelsAsync"/> does -
    /// for a count that is the house's and not the reader's.
    /// </param>
    /// <param name="issueIds">
    /// Only these issues' questions, or every issue's when null. Narrowed before the
    /// terminal look-back read below, so a read of one subtree does not read the house's.
    /// </param>
    public static async Task<IQueryable<EfHatchComment>> WaitingAsync(
        HatchContext db, CancellationToken ct, bool ignoreFilters = false, IReadOnlyCollection<long>? issueIds = null)
    {
        // Narrowed inside each half of the union, not over it: a filter on the
        // union reads every question in the house to throw most of them away.
        var only = issueIds?.ToList();
        var open = Open(db, ignoreFilters);
        var programAnswered = ProgramAnswered(db, ignoreFilters);
        if (only is not null)
        {
            open = open.Where(c => only.Contains(c.IssueId));
            programAnswered = programAnswered.Where(c => only.Contains(c.IssueId));
        }

        var waiting = open.Where(c => !c.Issue!.Status!.IsDeferred)
            .Where(c => !c.Issue!.Status!.IsTerminal || c.Level == QuestionLevels.MergeName)
            .Union(programAnswered.Where(c => !c.Issue!.Status!.IsDeferred));

        // Only a terminal issue can be person-closed, and few of them hold a look back.
        var terminal = await waiting
            .Where(c => c.Issue!.Status!.IsTerminal)
            .Select(c => c.IssueId)
            .Distinct()
            .ToListAsync(ct);

        var personClosed = await PersonClosed.IdsAsync(db, terminal, ct, ignoreFilters);
        return personClosed.Count == 0 ? waiting : waiting.Where(c => !personClosed.Contains(c.IssueId));
    }

    /// Every unanswered question outside a terminal column - what can still hold work, so a merge question awaiting its look back on a closed issue is not here.
    public static IQueryable<EfHatchComment> Holding(HatchContext db) =>
        Open(db).Where(c => !c.Issue!.Status!.IsTerminal);

    /// <summary>
    /// Every <c>build</c> or <c>merge</c> question with at least one answer, none of them a
    /// person's - the loop decided alone, on an open or a closed issue, and nobody has looked
    /// back on it yet. A null <see cref="EfHatchComment.AuthorKind"/> counts as a person's, so a
    /// row answered before the column existed stays answered rather than reopening as a look
    /// back.
    /// </summary>
    private static IQueryable<EfHatchComment> ProgramAnswered(HatchContext db, bool ignoreFilters = false)
    {
        var comments = Comments(db, ignoreFilters);
        return comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question && c.AskedAgainId == null)
            .Where(c => c.Level == QuestionLevels.BuildName || c.Level == QuestionLevels.MergeName)
            .Where(c => comments.Any(a => a.AnswersId == c.Id))
            .Where(c => !comments.Any(a => a.AnswersId == c.Id && a.AuthorKind != ActorKind.Key));
    }

    /// <summary>
    /// Whether a question is a look back: the work already went ahead on it, and what is left
    /// is to keep or overturn it after the fact. <see cref="ProjectAsync"/> and
    /// <see cref="QuestionOverturnController"/> both read this, so neither can decide a question
    /// is a look back the other does not.
    /// </summary>
    /// <remarks>
    /// True at <c>build</c> or <c>merge</c> when every answer given is a key's and there is at
    /// least one, whatever column the issue stands in - the loop decided and only a program
    /// spoke on it. Also true, as before, at <c>merge</c> with no answers once the issue has
    /// reached a terminal column - the work went ahead on the recommendation with nobody
    /// answering at all. And true at <c>build</c> or <c>merge</c> with no answers when
    /// <paramref name="settled"/>: the board moved the question to that level itself
    /// (<see cref="QuestionSettleJob"/>), so what is left is to keep or overturn its decision.
    /// </remarks>
    /// <param name="settled">Whether <see cref="EfHatchComment.SettledAt"/> is set. Read only where there are no answers.</param>
    public static bool IsLookBack(
        string? level, bool issueIsTerminal, IReadOnlyList<string?> answerAuthorKinds, bool settled = false)
    {
        var normalised = QuestionLevels.Normalise(level);
        if (normalised == QuestionLevels.HoldName) return false;

        if (answerAuthorKinds.Count > 0) return answerAuthorKinds.All(k => k == ActorKind.Key);

        return settled || (normalised == QuestionLevels.MergeName && issueIsTerminal);
    }

    /// <summary>
    /// Whether a question the board settled at <c>build</c> still holds a merge: settled, at
    /// <c>build</c>, with no answer, and its issue not left behind (<see cref="QuestionDto.Obviated"/>).
    /// The work was built on the board's decision and stands in review, but nothing merges until a
    /// person keeps or overturns it, so <see cref="Waiting"/> lists it.
    /// </summary>
    public static bool HoldsMerge(QuestionDto question) =>
        question.SettledAt is not null
        && question.AskedAgain is null
        && question.Level == QuestionLevels.BuildName
        && question.Answers.Count == 0
        && !question.Obviated;

    /// <summary>
    /// Where the question <paramref name="questionId"/> stands, or null when
    /// there is no such question. Answers are read oldest first, so the latest is
    /// the last. <paramref name="ignoreFilters"/> reads past the request's
    /// project filters, as <see cref="WaitingLevelsAsync"/> does: a caller that
    /// has judged who may answer by other means must not have the question
    /// vanish because of whose request it runs in.
    /// </summary>
    public static async Task<QuestionStanding?> StandingAsync(
        HatchContext db, long questionId, CancellationToken ct, bool ignoreFilters = false)
    {
        var comments = ignoreFilters ? db.Comments.IgnoreQueryFilters().BoardsOnly() : db.Comments;

        var question = await comments.AsNoTracking()
            .Where(c => c.Id == questionId && c.Kind == EfHatchComment.Question)
            .Select(c => new { c.IssueId, c.Level, c.SettledAt, c.AskedAgainId, IsTerminal = c.Issue!.Status!.IsTerminal })
            .FirstOrDefaultAsync(ct);
        if (question is null) return null;

        var answers = await comments.AsNoTracking()
            .Where(a => a.AnswersId == questionId)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Author, a.AuthorKind })
            .ToListAsync(ct);
        var latest = answers.LastOrDefault();

        var stand = question.AskedAgainId is not null ? QuestionStand.SetAside
            : IsLookBack(question.Level, question.IsTerminal, answers.Select(a => a.AuthorKind).ToList(), question.SettledAt is not null) ? QuestionStand.LookBack
            : answers.Count == 0 ? QuestionStand.Unanswered
            : QuestionStand.Answered;

        return new QuestionStanding(stand, question.IssueId, latest?.Author, latest?.AuthorKind);
    }

    /// <summary>
    /// What the work went ahead on for a look-back: the first line of the first answer a key
    /// gave, or else the option the board settled on, or else the label of the option
    /// recommended. Null where none is there.
    /// <see cref="Ballot"/> and the Ambitions page's changes read both say it from here, so
    /// they cannot word one decision two ways.
    /// </summary>
    public static string? WentAheadOn(QuestionDto question)
    {
        var programAnswer = question.Answers.FirstOrDefault(a => a.AuthorKind == ActorKind.Key);
        return programAnswer is not null
            ? FirstLine(programAnswer.Body)
            : question.SettledOn ?? question.Options?.FirstOrDefault(o => o.Recommended)?.Label;
    }

    /// <summary>The first non-blank line of a comment body, trimmed. Empty where the body is all blank.</summary>
    public static string FirstLine(string body) =>
        body.Split('\n').Select(l => l.TrimEnd('\r').Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    /// <summary>How many questions each issue is waiting on. Issues waiting on none are absent rather than zero. <paramref name="issueIds"/> narrows it to those issues, as <see cref="WaitingAsync"/> does.</summary>
    public static async Task<Dictionary<long, int>> WaitingCountsAsync(
        HatchContext db, CancellationToken ct, IReadOnlyCollection<long>? issueIds = null) =>
        await (await WaitingAsync(db, ct, issueIds: issueIds))
            .GroupBy(c => c.IssueId)
            .Select(g => new { IssueId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.IssueId, x => x.Count, ct);

    /// <summary>
    /// The strictest level each issue is waiting at, and how many of its
    /// questions stand at that level. Issues waiting on none are absent.
    /// </summary>
    /// <remarks>
    /// The count is of the strictest level alone, so a sentence saying "1
    /// question at build" never counts a question that would have let the
    /// work merge. A row with no level reads as <see cref="QuestionLevels.HoldName"/>.
    /// <paramref name="ignoreFilters"/> reads every project's questions, as the
    /// dispatcher's tree reads every project's issues. <paramref name="holdIds"/>, where
    /// given, is filled with the id of each question counted at hold.
    /// </remarks>
    public static async Task<Dictionary<long, (string Level, int Count)>> WaitingLevelsAsync(
        HatchContext db, CancellationToken ct, bool ignoreFilters = false, ICollection<long>? holdIds = null)
    {
        // Query-wide, so the answer lookup inside Open is unscoped too: an
        // ancestor's question in a project the reader cannot see still holds.
        var waiting = ignoreFilters
            ? db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(c => c.Kind == EfHatchComment.Question)
                .StillOpen(db.Comments)
                .Where(c => !c.Issue!.Status!.IsTerminal)
            // Holding, not Waiting: a merge question on a closed ancestor is owed a look back, not a hold on its children.
            : Holding(db);

        var rows = await waiting
            .Select(c => new { c.Id, c.IssueId, c.Level })
            .ToListAsync(ct);

        if (holdIds is not null)
            foreach (var row in rows.Where(r => QuestionLevels.Normalise(r.Level) == QuestionLevels.HoldName))
                holdIds.Add(row.Id);

        return rows
            .GroupBy(r => r.IssueId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var level = QuestionLevels.Strictest(g.Select(r => r.Level));
                    return (level, g.Count(r => QuestionLevels.Normalise(r.Level) == level));
                });
    }

    /// <summary>
    /// The stored options as a list, or null for a question asked in prose.
    /// </summary>
    /// <remarks>
    /// A row that will not parse reads as absent rather than throwing the
    /// question away - the same rule the event trail follows for its payload.
    /// The body is the question; the options are how it is offered, and a
    /// question that loses its menu is still answerable in the box below it.
    /// </remarks>
    public static IReadOnlyList<QuestionOptionDto>? ReadOptions(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;

        try
        {
            var options = JsonSerializer.Deserialize<List<QuestionOptionDto>>(stored, Json);
            return options is { Count: > 0 } ? options : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What goes in the column, or null when nothing was offered.</summary>
    public static string? WriteOptions(IReadOnlyList<QuestionOptionDto>? options) =>
        options is { Count: > 0 } ? JsonSerializer.Serialize(options, Json) : null;

    /// <summary>
    /// camelCase, matching the wire. The column is read by the browser through
    /// the same DTO it is written from, and a jsonb column whose casing
    /// disagreed with its own API would be a trap laid for whoever queries it
    /// in SQL one day.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Every question ever asked about one issue, answers attached, oldest first.</summary>
    public static Task<List<QuestionDto>> ForIssueAsync(
        HatchContext db, long issueId, CancellationToken ct, TimeProvider? time = null, IActorDirectory? actors = null) =>
        ProjectAsync(db, db.Comments.AsNoTracking()
            .Where(c => c.IssueId == issueId && c.Kind == EfHatchComment.Question), ct, time: time, actors: actors);

    /// <summary>
    /// Questions with their answers attached, in two queries rather than one
    /// per question: the house-wide list is read when the board is stuck, which
    /// is exactly when there are most of them.
    /// </summary>
    /// <remarks>
    /// Oldest first, everywhere, because that is answering order - the question
    /// that has been waiting longest is the one holding something up longest.
    /// </remarks>
    /// <param name="reader">
    /// A tree already read for this request, for the reader whose scope this is. Where it holds an
    /// issue the ambition is found in memory, with no statement a level; the issues it does not
    /// hold (a list's) are read from the database together, a statement a level. Null reads every
    /// one that way.
    /// </param>
    /// <param name="time">
    /// The clock that says whether a project's owners are away right now; null reads the system's.
    /// </param>
    /// <param name="actors">
    /// Read only for a parked level set across a project line; null reads none of those.
    /// </param>
    public static async Task<List<QuestionDto>> ProjectAsync(
        HatchContext db, IQueryable<EfHatchComment> questions, CancellationToken ct, PriorityTree? reader = null,
        TimeProvider? time = null, IActorDirectory? actors = null)
    {
        var rows = await questions
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new Row(
                c.Id, c.Body, c.Author, c.Options, c.Level, c.Undo, c.SettledAt, c.OverturnedAt, c.SettledOn, c.ClockStoppedAt, c.SettledWaitMinutes,
                c.PersonLevelAt, c.CreatedAt, c.IssueId, c.Issue!.ClosedAt, c.Issue!.Project!.Key, c.Issue!.Number, c.Issue!.Title,
                c.Issue!.Status!.IsTerminal, c.Issue!.Status!.IsDeferred, c.Issue!.Project!.QuestionClockEasyMinutes,
                c.Issue!.Project!.QuestionClockHardMinutes, c.Issue!.Project!.QuestionClockLevel,
                c.Issue!.ProjectId, c.Issue!.Project!.QuestionClockAwayEasyMinutes, c.Issue!.Project!.QuestionClockAwayHardMinutes,
                c.Issue!.Project!.Priority, c.AskedAgainId, c.Issue!.Project!.QuestionClockHardLevel, c.Reason,
                c.Issue!.SplitAskedQuestionId == c.Id))
            .ToListAsync(ct);

        if (rows.Count == 0) return [];

        var now = (time ?? TimeProvider.System).GetUtcNow();

        // Which of these questions' projects have every owner away: one read for the distinct projects, never one per question.
        var awayProjects = rows.Any(r => r.ClockAwayEasyMinutes is not null || r.ClockAwayHardMinutes is not null)
            ? await QuestionOwnersAway.ProjectsAsync(db, rows.Select(r => r.ProjectId), now, ct)
            : [];

        // One walk for all the issues the tree does not hold, and one key read for all the
        // ambitions it cannot name - a house-wide list sends neither once per question.
        var ambitionIds = new Dictionary<long, long?>();
        var unread = new List<long>();
        foreach (var issueId in rows.Select(r => r.IssueId).Distinct())
        {
            if (reader is not null && reader.TryAmbitionAtOrAbove(issueId, out var inMemory)) ambitionIds[issueId] = inMemory;
            else unread.Add(issueId);
        }

        foreach (var (issueId, ambitionId) in await IssueServesController.AmbitionsAboveAsync(db, unread, ct))
            ambitionIds[issueId] = ambitionId;

        var ambitionKeys = new Dictionary<long, string?>();
        foreach (var ambitionId in ambitionIds.Values.Where(id => id is not null).Select(id => id!.Value).Distinct())
            ambitionKeys[ambitionId] = reader?.KeyOf(ambitionId);

        var unnamed = ambitionKeys.Where(k => k.Value is null).Select(k => k.Key).ToList();
        if (unnamed.Count > 0)
        {
            var named = await db.Issues.Where(i => unnamed.Contains(i.Id))
                .Select(i => new { i.Id, i.Project!.Key, i.Number })
                .ToListAsync(ct);
            foreach (var found in named) ambitionKeys[found.Id] = IssueKey.Format(found.Key, found.Number);
        }

        var elsewhere = await QuestionAskedAgain.ReadAsync(db, rows.Select(r => r.AskedAgainId), ct);

        var ids = rows.Select(r => r.Id).ToList();
        var answers = await db.Comments.AsNoTracking()
            .Where(c => c.AnswersId != null && ids.Contains(c.AnswersId.Value))
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Author, c.Body, c.Kind, c.AnswersId, c.Options, c.CreatedAt, c.AuthorKind })
            .ToListAsync(ct);

        var closedAt = rows.ToDictionary(r => r.Id, r => r.IssueClosedAt);
        var byQuestion = answers
            .Select(a => new CommentDto(
                a.Id, a.Author, a.Body, a.Kind, a.AnswersId, ReadOptions(a.Options), a.CreatedAt,
                AnsweredAfter: closedAt[a.AnswersId!.Value] is { } closed && a.CreatedAt > closed,
                AuthorKind: a.AuthorKind))
            .GroupBy(a => a.AnswersId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CommentDto>)g.ToList());

        // The danger walk is asked only for a question whose forecast would otherwise reach the
        // dangerous check: unanswered, not yet settled, its clock running, no level set by a person, with an
        // option the board could go ahead on. Anything else's forecast is decided before dangerous ever matters,
        // so it is left out of the walk and reads as not dangerous. No candidates, no statement.
        var dangerCandidates = rows
            .Where(r => !byQuestion.ContainsKey(r.Id) && r.AskedAgainId is null && r.SettledAt is null && r.ClockStoppedAt is null && r.PersonLevelAt is null)
            .Where(r => r.ClockLevel is QuestionLevels.BuildName or QuestionLevels.MergeName)
            .Where(r => QuestionSettling.Taken(ReadOptions(r.Options)) is not null)
            .Select(r => r.IssueId)
            .Distinct()
            .ToList();
        var dangerousIssueIds = dangerCandidates.Count > 0
            ? await QuestionDanger.AmongAsync(db, dangerCandidates, ct)
            : new HashSet<long>();

        QuestionSettling.Facts FactsOf(Row r) => new(
            r.Level, r.Undo, r.Options, r.CreatedAt, Answered: false, r.SettledAt, r.IssueIsTerminal, r.IssueIsDeferred,
            dangerousIssueIds.Contains(r.IssueId), r.ClockStoppedAt is not null, r.PersonLevelAt, Splitting: r.Splitting);

        QuestionSettling.Clock ClockOf(Row r) => QuestionSettling.ClockFor(
            r.ClockEasyMinutes, r.ClockHardMinutes, r.ClockAwayEasyMinutes, r.ClockAwayHardMinutes, r.ClockLevel,
            r.ClockHardLevel, awayProjects.Contains(r.ProjectId));

        // The pause is asked only for the questions that would otherwise settle, once for all of them.
        var parking = await QuestionParking.ReadAsync(
            db, actors,
            rows.Where(r => !byQuestion.ContainsKey(r.Id) && r.AskedAgainId is null && QuestionSettling.Forecast(FactsOf(r), ClockOf(r)) is { Why: null })
                .Select(r => new QuestionParking.Asked(r.Id, r.IssueId, r.CreatedAt, r.ProjectPriority))
                .ToList(),
            now, ct);

        return rows.Select(r =>
        {
            var answered = byQuestion.TryGetValue(r.Id, out var found) ? found : [];

            return new QuestionDto(
                r.Id,
                IssueKey.Format(r.IssueProjectKey, r.IssueNumber),
                r.IssueTitle,
                r.Body,
                r.Author,
                r.CreatedAt,
                ReadOptions(r.Options),
                answered,
                r.IssueIsTerminal || r.IssueIsDeferred,
                QuestionLevels.Normalise(r.Level),
                LookBack: r.AskedAgainId is null
                    && IsLookBack(r.Level, r.IssueIsTerminal, answered.Select(a => a.AuthorKind).ToList(), r.SettledAt is not null),
                AmbitionKey: ambitionIds[r.IssueId] is { } ambitionId ? ambitionKeys.GetValueOrDefault(ambitionId) : null,
                Undo: r.Undo,
                Reason: r.Reason,
                SettledAt: r.SettledAt,
                // The board's settle stands only above hold: a level lowered since is a person's.
                SettledOn: r.SettledAt is not null && QuestionLevels.Normalise(r.Level) != QuestionLevels.HoldName
                    ? r.SettledOn
                    : null,
                OverturnedAt: r.OverturnedAt,
                AskedAgain: r.AskedAgainId is { } newer ? elsewhere[newer] : null,
                Settle: answered.Count > 0 || r.AskedAgainId is not null ? null : SettleDto(
                    r,
                    parking.TryGetValue(r.Id, out var parked)
                        ? FactsOf(r) with { Parked = parked.Parked, Paused = parked.Paused }
                        : FactsOf(r),
                    ClockOf(r)));
        }).ToList();
    }

    /// <summary>
    /// What <see cref="QuestionDto.Settle"/> reads for one unanswered question - see
    /// <see cref="QuestionSettling.Forecast"/>. Null where the question has already settled with
    /// no column to say its wait, or where it is obviated: in either case there is nothing to say.
    /// </summary>
    private static QuestionSettleDto? SettleDto(Row r, QuestionSettling.Facts facts, QuestionSettling.Clock clock)
    {
        var recommended = ReadOptions(r.Options)?.FirstOrDefault(o => o.Recommended);
        var needsPerson = recommended?.NeedsPerson ?? false;

        if (r.SettledAt is not null)
            return new QuestionSettleDto(null, null, needsPerson, null, null, null, r.SettledWaitMinutes);

        if (QuestionSettling.Forecast(facts, clock) is not { } forecast) return null;

        return forecast.Why is null
            ? new QuestionSettleDto(forecast.At, forecast.Option, needsPerson, null, null, null, null)
            : new QuestionSettleDto(null, null, needsPerson, forecast.Why, QuestionSettling.Sentence(forecast.Why), r.ClockStoppedAt, null);
    }

    /// <summary>One question's row, with its issue and project's clock read alongside it.</summary>
    private sealed record Row(
        long Id, string Body, string Author, string? Options, string? Level, string? Undo,
        DateTimeOffset? SettledAt, DateTimeOffset? OverturnedAt, string? SettledOn, DateTimeOffset? ClockStoppedAt, int? SettledWaitMinutes, DateTimeOffset? PersonLevelAt,
        DateTimeOffset CreatedAt, long IssueId, DateTimeOffset? IssueClosedAt, string IssueProjectKey,
        int IssueNumber, string IssueTitle, bool IssueIsTerminal, bool IssueIsDeferred,
        int? ClockEasyMinutes, int? ClockHardMinutes, string? ClockLevel,
        int ProjectId, int? ClockAwayEasyMinutes, int? ClockAwayHardMinutes, string ProjectPriority, long? AskedAgainId,
        string? ClockHardLevel, string? Reason, bool Splitting);
}

/// <summary>Where a question stands: nobody has answered it, somebody has, the work went ahead on it and what is left is a look back, or it was set aside and asked again elsewhere.</summary>
public enum QuestionStand { Unanswered, Answered, LookBack, SetAside }

/// <summary>What <see cref="Questions.StandingAsync"/> reads. See that method.</summary>
/// <param name="Stand">Where the question stands.</param>
/// <param name="IssueId">The issue the question is on.</param>
/// <param name="LatestAuthor">Who wrote the latest answer, or null where there is none - a closed <c>merge</c> question nobody answered is a look back with no latest.</param>
/// <param name="LatestAuthorKind">An <see cref="ActorKind"/> of the latest answer's author, or null where there is no answer or the row predates the column.</param>
public record QuestionStanding(QuestionStand Stand, long IssueId, string? LatestAuthor, string? LatestAuthorKind);
