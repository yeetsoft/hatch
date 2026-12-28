using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What dispatch reads that a report does not, written onto the report seed's board
/// (<see cref="ReadCostSeed"/>). Shared by <see cref="DispatchReadCostTests"/> and
/// <see cref="IdleRunnerMinuteTests"/>, so the two count their reads against the same board.
/// </summary>
internal static class DispatchBoard
{
    /// <summary>The tag only <c>runner-0</c> declares.</summary>
    public const string Gpu = "gpu";

    /// <summary>What dispatch reads that a report does not. Everything is a function of an issue's place in the list, so both boards are built the same way.</summary>
    public static async Task SeedAsync(HatchContext db, ReadCostSeed.Board board, IReadOnlyList<EfHatchIssue> issues, DateTimeOffset now)
    {
        // Without playbooks every row is blocked at once and a scan stops early.
        db.Playbooks.AddRange(Playbook(board.Todo, board.Doing, now), Playbook(board.Doing, board.Review, now));

        var tasks = issues.Select((issue, index) => (issue, index)).Where(t => t.issue.Type == "task").ToList();

        // A tag only runner-0 has, on a third of the tasks in progress: the rows a
        // task can be pulled from. A task in to do waits for its story to start,
        // and is never judged for a peer.
        foreach (var (issue, _) in tasks.Where(t => t.issue.StatusId == board.Doing).Where((_, n) => n % 3 == 0))
            issue.RunnerTags = RunnerTagColumn.Write([Gpu]);

        // A dependency on a tenth of the tasks, onto an earlier issue in another column.
        var made = new HashSet<(long, long)>();
        foreach (var (issue, index) in tasks.Where((_, n) => n % 10 == 5))
        {
            for (var j = index - 1 - index % 7; j >= 0; j--)
            {
                if (issues[j].StatusId == issue.StatusId) continue;
                db.Dependencies.Add(new EfHatchIssueDependency { IssueId = issue.Id, DependsOnId = issues[j].Id, CreatedBy = ReadCostSeed.Actor, CreatedAt = now });
                made.Add((issue.Id, issues[j].Id));
                break;
            }
        }

        // One ring, so the attention read has a deadlock to find: a story A in to
        // do waits on a story B in progress, B waits on its own open child C, and
        // C waits on A. Made from issues already on the board, in the first
        // project, which the seed leaves in none of these places: A loses its
        // parent, B moves to in progress, and C moves under B.
        // Members that nothing else holds: a question or a date on the issue or
        // above it is judged before a dependency is, and would hide the ring.
        var position = issues.Select((issue, n) => (issue.Id, n)).ToDictionary(t => t.Id, t => t.n);
        var byId = issues.ToDictionary(i => i.Id);
        bool Free(EfHatchIssue issue)
        {
            for (EfHatchIssue? at = issue; at is not null; at = at.ParentId is { } up ? byId[up] : null)
                if (position[at.Id] % 20 is 7 or 13) return false;
            return true;
        }

        var inA = issues.Where(i => i.ProjectId == board.ProjectA).ToList();
        var a = inA.First(i => i.Type == "story" && i.StatusId == board.Todo && position[i.Id] % 20 is not (7 or 13));
        var b = inA.First(i => i.Type == "story" && i.StatusId == board.Inbox && Free(i));
        var c = inA.First(i => i.Type == "task" && i.StatusId == board.Todo && position[i.Id] % 20 is not (7 or 13) && !made.Any(m => m.Item1 == i.Id));
        a.ParentId = null;
        b.StatusId = board.Doing;
        c.ParentId = b.Id;
        foreach (var (waiting, waitedOn) in new[] { (a, b), (c, a) })
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = waitedOn.Id, CreatedBy = ReadCostSeed.Actor, CreatedAt = now });

        for (var i = 0; i < issues.Count; i++)
        {
            // The report seed notes only the first hundred issues, and a brief
            // reads an issue's notes, so the row a read picks would cost more on
            // the small board for want of anything but size. One note on every
            // issue the seed left without one makes the boards alike.
            if (i >= ReadCostSeed.Small.OldComments)
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issues[i].Id, Author = "ann", Body = "a note", Kind = EfHatchComment.Note, CreatedAt = now.AddDays(-100).AddHours(i),
                });

            // An open question on one issue in twenty, never answered.
            if (i % 20 == 7)
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issues[i].Id, Author = ReadCostSeed.Actor, Body = "which of the two?", Kind = EfHatchComment.Question,
                    CreatedAt = now.AddDays(-2),
                });

            // Not ready yet, on one in twenty.
            if (i % 20 == 13) issues[i].ReadyAt = now.AddDays(3);
        }

        // The report seed asks its sixty questions of the sixty issues after the
        // epics, whatever the size of the board, so on a small board the first
        // task in progress has one and on a large board it has none - and a
        // read that resolves it reads its questions. Every task in progress that
        // has none is given one, answered, so the row a read picks looks the same
        // on both boards.
        var asked = (await db.Comments.Where(c => c.Kind == EfHatchComment.Question).Select(c => c.IssueId).ToListAsync()).ToHashSet();
        var questions = tasks.Select(t => t.issue)
            .Where(t => t.StatusId == board.Doing && !asked.Contains(t.Id))
            .Select(t => new EfHatchComment
            {
                IssueId = t.Id, Author = ReadCostSeed.Actor, Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = now.AddDays(-5),
            }).ToList();
        db.Comments.AddRange(questions);
        await db.SaveChangesAsync();

        db.Comments.AddRange(questions.Select(q => new EfHatchComment
        {
            IssueId = q.IssueId, Author = "ann", Body = "that way", Kind = EfHatchComment.Answer, AnswersId = q.Id, CreatedAt = now.AddDays(-5).AddMinutes(30),
        }));
    }

    private static EfHatchPlaybook Playbook(int from, int to, DateTimeOffset now) => new()
    {
        FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet", Effort = "high",
        DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = now, UpdatedAt = now,
    };
}
