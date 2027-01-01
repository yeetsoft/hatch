using System.Globalization;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Once a minute, sends a question that still holds on a project whose owners are all away to one approver
/// who is there, with its buttons - see docs/hatch-in-slack.md, "While you are away". The message is a direct
/// one, remembered as <c>away:{questionId}</c>, so a question is sent once, and it is then kept current.
/// </summary>
/// <remarks>
/// <para><b>What is sent.</b> An unanswered question at <c>hold</c> or <c>build</c> that the board has not
/// settled, on a ticket that is neither finished, set aside nor paused. Outside emergency work, one the
/// question clock will settle is left to the clock.</para>
///
/// <para><b>Who.</b> The approver on the project who is not away, sees it, and has a confirmed link with stuck
/// tickets on in a workspace it is bound to - the oldest such link. Where there is none, emergency work goes
/// to an away owner, the one message that reaches somebody who is away. Any other question waits on the
/// Ballot, and the next minute looks again. Each away owner who is not sent it has it held for them
/// (<see cref="ChatOutbox.HoldAsync"/>).</para>
///
/// <para>A job has no request, so it reads every project and takes no <c>IgnoreQueryFilters</c> of its own.
/// Each question is sent alone, with its own save: a second copy of Hatch sending the same one loses on the
/// unique subject. Never throws, because Quartz re-fires a job that does: a failure is a log line and the next
/// minute tries again.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class AwayQuestionJob(
    HatchContext db, TimeProvider time, ChatOutbox outbox, ChatLinks links, ChatLinkRoster roster,
    IActorDirectory actors, IOptions<AuthOptions> auth, ILogger<AwayQuestionJob> logger) : IAppJob
{
    private const string Prefix = "away:";

    public string Name => "AwayQuestion";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    /// <summary>The subject a question's message to somebody about an away owner is remembered under.</summary>
    internal static string SubjectOf(long questionId) => $"{Prefix}{questionId}";

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        // Apart, so a failure to keep one message current never stops another question being sent.
        await GuardAsync("Keeping the away messages current", () => KeepCurrentAsync(ct), ct);
        await GuardAsync("Sending the questions of away owners", () => SendAsync(ct), ct);
    }

    private async Task GuardAsync(string what, Func<Task> run, CancellationToken ct)
    {
        try
        {
            await run();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "{What} failed - the next sweep tries again", what);
            db.ChangeTracker.Clear();
        }
    }

    private async Task SendAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        // Nobody away is the usual state, and is one read.
        var gone = await db.PersonAways.AsNoTracking().Where(a => a.Until > now).Select(a => a.PersonId).ToListAsync(ct);
        if (gone.Count == 0) return;

        var owned = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.Role == ProjectMemberRole.Owner && gone.Contains(m.PersonId))
            .Select(m => m.ProjectId).Distinct()
            .ToListAsync(ct);
        var projects = await QuestionOwnersAway.ProjectsAsync(db, owned, now, ct);
        if (projects.Count == 0) return;

        var candidates = await db.Comments.AsNoTracking()
            .Where(c => c.Kind == EfHatchComment.Question
                && c.SettledAt == null
                && (c.Level == null || c.Level == QuestionLevels.HoldName || c.Level == QuestionLevels.BuildName)
                && projects.Contains(c.Issue!.ProjectId)
                && !c.Issue.Status!.IsTerminal && !c.Issue.Status.IsDeferred
                // The question a mark to split names is nobody's to answer while the mark stands.
                && c.Issue.SplitAskedQuestionId != c.Id)
            .StillOpen(db.Comments)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.IssueId, c.Issue!.ProjectId, ProjectPriority = c.Issue.Project!.Priority })
            .ToListAsync(ct);

        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var subjects = candidates.Select(c => SubjectOf(c.Id)).ToList();
        var sent = (await db.ChatSubjects.AsNoTracking()
            .Where(s => s.Kind == direct && subjects.Contains(s.Subject))
            .Select(s => s.Subject).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var fresh = candidates
            .Where(c => !sent.Contains(SubjectOf(c.Id)) && c.ProjectPriority != ProjectPriorities.Paused)
            .ToList();
        if (fresh.Count == 0) return;

        var statuses = await db.Statuses.AsNoTracking().ToListAsync(ct);
        var chains = await AncestorChains.ForAsync(db, actors, fresh.Select(c => c.IssueId), statuses, ct);

        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => projects.Contains(m.ProjectId)
                && (m.Role == ProjectMemberRole.Owner || m.Role == ProjectMemberRole.Approver))
            .Select(m => new { m.ProjectId, m.PersonId, m.Role })
            .ToListAsync(ct);
        var people = members.Select(m => m.PersonId).Distinct().ToList();
        var live = await roster.LiveAsync(people, ct);
        var names = await roster.NamesAsync(people.Where(live.Contains).ToList(), ct);
        var away = await QuestionOwnersAway.UntilAsync(db, people, now, ct);

        var bindings = (await db.ChatWorkspaceProjects.AsNoTracking()
            .Where(w => projects.Contains(w.ProjectId))
            .Select(w => new { w.ProjectId, w.WorkspaceId })
            .ToListAsync(ct)).ToLookup(w => w.ProjectId, w => w.WorkspaceId);

        // Read before anything is added: the roster saves when it drops the link of somebody who is gone.
        var confirmed = new Dictionary<int, List<EfHatchChatLink>>();
        foreach (var workspaceId in bindings.SelectMany(w => w).Distinct().OrderBy(w => w))
            confirmed[workspaceId] = await roster.ConfirmedAsync(workspaceId, ct);

        foreach (var candidate in fresh)
        {
            ct.ThrowIfCancellationRequested();

            var level = chains.Effective(candidate.IssueId).Level;
            if (level == PriorityLevels.Paused) continue;
            var emergency = level >= PriorityLevels.Emergency;

            try
            {
                if (await QuestionSettleRead.ReadAsync(db, now, candidate.Id, ct, actors) is not { } read) continue;
                if (read.Facts.Answered || read.Facts.SettledAt is not null) continue;

                // The clock takes it: it can wait.
                if (!emergency && QuestionSettling.Forecast(read.Facts, read.Clock) is { Why: null }) continue;

                var here = members
                    .Where(m => m.ProjectId == candidate.ProjectId && live.Contains(m.PersonId))
                    .ToList();
                var owners = here.Where(m => m.Role == ProjectMemberRole.Owner).Select(m => m.PersonId)
                    .OrderBy(id => names.GetValueOrDefault(id, ""), StringComparer.Ordinal).ThenBy(id => id)
                    .ToList();
                var approvers = here.Where(m => m.Role == ProjectMemberRole.Approver
                        && AwayRule.MayReach(away.TryGetValue(m.PersonId, out var until) ? until : null, now))
                    .Select(m => m.PersonId)
                    .ToList();

                var workspaces = bindings[candidate.ProjectId].ToList();
                var chosen = await OldestLinkAsync(approvers, workspaces, confirmed, candidate.ProjectId, ct);
                var toOwner = chosen is null && emergency;
                if (toOwner) chosen = await OldestLinkAsync(owners, workspaces, confirmed, candidate.ProjectId, ct);

                var subject = SubjectOf(candidate.Id);
                foreach (var owner in owners.Where(o => o != chosen?.PersonId))
                    await outbox.HoldAsync(owner, subject, ct);

                if (chosen is not null)
                {
                    var first = toOwner
                        ? $"You are away until {ChatText.When(away[chosen.PersonId])}. "
                            + "This holds emergency work and nobody else can be sent it."
                        : $"{AwayNames(owners, names, away)}, so this comes to you.";
                    var content = QuestionChatContent.Build(
                        links, candidate.Id, IssueKey.Format(read.ProjectKey, read.Number), read.IssueTitle, read.Body,
                        Questions.ReadOptions(read.Options), QuestionLevels.Normalise(read.Facts.Level));
                    content = content with { Rich = [[new ChatSpan(first)], .. content.Rich ?? []] };

                    await outbox.QueueToLinksAsync(
                        ChatMessageKind.Direct, subject, [chosen.Id], content, ct, cannotWait: toOwner);
                }

                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Sending question {QuestionId} of an away owner failed - the next sweep tries again", candidate.Id);
            }

            db.ChangeTracker.Clear();
        }
    }

    /// <summary>The oldest confirmed link with stuck tickets on among these people who see the project, or null.</summary>
    private async Task<EfHatchChatLink?> OldestLinkAsync(
        IReadOnlyCollection<Guid> people, IReadOnlyCollection<int> workspaces,
        Dictionary<int, List<EfHatchChatLink>> confirmed, int projectId, CancellationToken ct)
    {
        var candidates = workspaces.SelectMany(w => confirmed[w])
            .Where(l => l.StuckTickets && people.Contains(l.PersonId))
            .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id);

        foreach (var link in candidates)
            if (await PersonScope.SeesAsync(db, auth, link.PersonId, projectId, ct))
                return link;

        return null;
    }

    /// <summary><c>Ada is away until 2026-12-26 09:00 UTC</c>, each owner with their own time.</summary>
    private static string AwayNames(
        IReadOnlyList<Guid> owners, Dictionary<Guid, string> names, IReadOnlyDictionary<Guid, DateTimeOffset> away)
    {
        var each = owners
            .Where(o => names.ContainsKey(o) && away.ContainsKey(o))
            .Select(o => $"{TicketMessages.OneLine(names[o])} is away until {ChatText.When(away[o])}")
            .ToList();

        return each.Count switch
        {
            0 => "The project's owners are away",
            1 => each[0],
            _ => $"{string.Join(", ", each.SkipLast(1))} and {each[^1]}",
        };
    }

    /// <summary>
    /// Edits each away message whose question has been answered, or has moved to another level, since it was
    /// written. The first line, saying why it was sent, is kept. A message that would read the same is not
    /// touched, and one whose person has left Hatch or no longer sees the project is left alone.
    /// </summary>
    private async Task KeepCurrentAsync(CancellationToken ct)
    {
        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var rows = await db.ChatMessages.AsNoTracking()
            .Where(m => m.Kind == direct && m.Subject.StartsWith(Prefix) && m.DroppedAt == null && m.LinkId != null)
            .Select(m => new { m.Subject, m.Content, LinkId = m.LinkId!.Value })
            .ToListAsync(ct);
        if (rows.Count == 0) return;

        var ids = rows.Select(r => QuestionIdOf(r.Subject)).OfType<long>().Distinct().ToList();
        var questions = await db.Comments.AsNoTracking()
            .Where(c => ids.Contains(c.Id) && c.Kind == EfHatchComment.Question)
            .Select(c => new
            {
                c.Id, c.Body, c.Options, c.Level, c.SettledAt, c.Issue!.ProjectId,
                ProjectKey = c.Issue.Project!.Key, c.Issue.Number, c.Issue.Title, c.Issue.Status!.IsTerminal,
            })
            .ToDictionaryAsync(c => c.Id, ct);
        var answers = (await db.Comments.AsNoTracking()
            .Where(a => a.AnswersId != null && ids.Contains(a.AnswersId.Value))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { QuestionId = a.AnswersId!.Value, a.Author, a.AuthorKind, a.Body })
            .ToListAsync(ct)).ToLookup(a => a.QuestionId);

        var linkIds = rows.Select(r => r.LinkId).Distinct().ToList();
        var personOf = await db.ChatLinks.AsNoTracking()
            .Where(l => linkIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.PersonId, ct);
        var live = await roster.LiveAsync(personOf.Values.Distinct().ToList(), ct);

        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (QuestionIdOf(row.Subject) is not { } id || !questions.TryGetValue(id, out var question)) continue;
            if (ChatMessageContent.Read(row.Content) is not { Rich: { Count: > 0 } said }) continue;

            try
            {
                if (!personOf.TryGetValue(row.LinkId, out var person) || !live.Contains(person)
                    || !await PersonScope.SeesAsync(db, auth, person, question.ProjectId, ct))
                    continue;

                var given = answers[id].ToList();
                var level = QuestionLevels.Normalise(question.Level);
                var latest = given.LastOrDefault();
                var content = QuestionChatContent.Build(
                    links, id, IssueKey.Format(question.ProjectKey, question.Number), question.Title, question.Body,
                    Questions.ReadOptions(question.Options), level, latest?.Author, latest?.Body,
                    Questions.IsLookBack(level, question.IsTerminal, given.Select(a => a.AuthorKind).ToList(), question.SettledAt is not null));
                content = content with { Rich = [said[0], .. content.Rich ?? []] };
                if (content.Write() == row.Content) continue;

                await outbox.QueueToLinksAsync(ChatMessageKind.Direct, row.Subject, [], content, ct);
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Keeping the message about question {QuestionId} current failed", id);
            }

            db.ChangeTracker.Clear();
        }
    }

    private static long? QuestionIdOf(string subject) =>
        long.TryParse(subject.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
}
