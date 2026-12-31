using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Once a minute, looks at every failing trunk that names an issue as its fix and acts where no runner has worked that
/// issue for <see cref="TrunkFixQuiet.Window"/>.
/// </summary>
/// <remarks>
/// <para><b>An elected issue is let go.</b> The board chose it (<see cref="TrunkFixReasons.Elected"/>), so the board
/// takes it back: it is let go with <see cref="TrunkFixReasons.Quiet"/>, the trunk's election is closed
/// (<see cref="EfHatchTrunkBuild.ElectionClosed"/>, until a build passes) so no other issue is chosen, a comment on
/// the issue says so, and the bug is filed in its place the way the runner's own call files it. An issue whose build
/// is still running, or that has left review for the merge column or beyond, keeps the fix.</para>
///
/// <para><b>A bug filed for the trunk, or an issue a person named, is never let go by the clock.</b> The people who
/// can act are told instead, once for each spell of quiet: in the rooms that carry the project's problems, and in a
/// comment on the issue.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does: a failure is a log line and the next minute tries
/// again. One trunk that fails does not stop the others.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class TrunkFixSweepJob(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, TimeProvider time,
    ILogger<TrunkFixSweepJob> logger, ChatOutbox? outbox = null) : IAppJob
{
    public string Name => "TrunkFixSweep";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        List<long> rows;
        try
        {
            rows = await db.TrunkBuilds.AsNoTracking()
                .Where(TrunkBuildFailing.Where)
                .Where(t => t.FixIssueId != null)
                .Select(t => t.Id)
                .ToListAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Reading the failing trunks failed - the next sweep tries again");
            return;
        }

        foreach (var id in rows)
        {
            try
            {
                await SweepAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Sweeping trunk build {Id} failed - the next sweep tries again", id);
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task SweepAsync(long id, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var row = await db.TrunkBuilds
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Include(t => t.FixIssue).ThenInclude(i => i!.Status)
            .FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row?.FixIssue is not { } issue || !TrunkBuildFailing.Is(row.Verdict, row.Failing)) return;
        if (!TrunkFixQuiet.IsQuiet(row, issue, now)) return;

        if (row.FixWhy == TrunkFixReasons.Elected)
            await LetGoAsync(row, issue, now, ct);
        else
            await TellAsync(row, issue, now, ct);
    }

    private async Task LetGoAsync(EfHatchTrunkBuild row, EfHatchIssue issue, DateTimeOffset now, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        if (issue.Status is { IsTerminal: true }) return;

        // On its way to merging: it has left review for the column that merges, or one beyond it.
        var review = Columns.AwaitingReview(statuses);
        if (review is not null && issue.StatusId != review.Id && Columns.AtOrPastReview(statuses, issue.StatusId)) return;

        // Its build is still running: the answer is not in yet.
        if (await db.BuildChecks.AsNoTracking().AnyAsync(
                b => b.IssueId == issue.Id && b.Canonical == row.Canonical && b.Verdict == BuildVerdicts.Pending, ct))
            return;

        var key = TrunkOutages.FixKey(row)!;
        var minutes = (int)TrunkFixQuiet.Window.TotalMinutes;
        var trunk = row.Trunk;
        var canonical = row.Canonical;

        TrunkFixes.LetGo(db, row, TrunkFixReasons.Quiet, TrunkFixes.HatchActor, now);
        row.ElectionClosed = true;
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // Saved first: filing may clear the change tracker, and what was decided must outlast a filing that fails.
        var filed = await FileAsync(row.Id, canonical, ct);
        var tail = filed is { } bug
            ? $" {bug} is filed in its place."
            : " No bug was filed: the project has auto-filing off, or no project binds the repository.";
        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = TrunkFixes.HatchActor,
            Body = $"No runner has worked {key} for {minutes} minutes, so it no longer carries the fix for the failing {trunk} build on {canonical}.{tail} "
                + "No other issue is chosen to carry it until the trunk passes.",
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Files the bug as the board, with the project's own auto-heal settings. Null where none was filed.</summary>
    private async Task<string?> FileAsync(long rowId, string canonical, CancellationToken ct)
    {
        var winner = await ProjectRepositoryBinding.WinnerAsync(db, canonical, ct);
        if (winner is not { Id: var projectId, Key: var projectKey }) return null;

        var project = await db.Projects.AsNoTracking().FirstAsync(p => p.Id == projectId, ct);
        if (!project.AutoHealBugEnabled) return null;

        var row = await db.TrunkBuilds.FirstAsync(t => t.Id == rowId, ct);
        var (priority, preApproval, statusId) = TrunkBugFiler.SettingsOf(project);
        var filer = new TrunkBugFiler(db, ranks, actors, claims, time);
        var result = await filer.FileAsync(row, project, projectKey, priority, preApproval, statusId, new BoardIdentity(), null, ct);

        return result.Value is { } dto
            ? dto.Key
            : result.Result is CreatedAtActionResult { Value: IssueDto created } ? created.Key : null;
    }

    private async Task TellAsync(EfHatchTrunkBuild row, EfHatchIssue issue, DateTimeOffset now, CancellationToken ct)
    {
        var last = TrunkFixQuiet.LastWorked(row, issue);

        // Once for each spell of quiet: a runner working it again opens the way to a new notice.
        if (row.FixQuietToldAt is { } told && told >= last) return;

        var key = TrunkOutages.FixKey(row)!;
        var minutes = (int)TrunkFixQuiet.Window.TotalMinutes;
        var named = row.FixWhy == TrunkFixReasons.Filed ? "the bug filed for the trunk" : "the issue a person named";

        if (outbox is not null)
        {
            var projects = await db.ProjectRepositories.IgnoreQueryFilters().BoardsOnly()
                .Where(r => r.Canonical == row.Canonical)
                .Select(r => r.ProjectId)
                .Distinct()
                .ToListAsync(ct);
            if (projects.Count > 0)
            {
                var subject = ChatSubjectKey.Occurrence("trunk-fix-quiet", row.Canonical, row.Trunk, issue.Id, last.ToUnixTimeMilliseconds());
                await outbox.QueueForProjectsAsync(
                    ChatMessageKind.Problem, subject, projects,
                    new ChatMessageContent(
                        $"Nobody is working {key}, the fix for the failing trunk: {row.Canonical} {row.Trunk}",
                        null,
                        [$"No runner has worked {named} for {minutes} minutes", $"Last worked {ChatText.When(last)}"],
                        EfHatchBuildCheck.ReadFailing(row.Failing).Select(f => new ChatLink(f.Name, f.Url)).ToList()),
                    ct);
            }
        }

        row.FixQuietToldAt = now;
        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = TrunkFixes.HatchActor,
            Body = $"No runner has worked this issue for {minutes} minutes, and it is {named} for the failing {row.Trunk} build on {row.Canonical}. "
                + "The board does not let it go: a person has to move it, or name another issue as the fix.",
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Who <see cref="IssuesController.CreateIssueAsync"/> is told is writing, for a filing the board makes with no
    /// request: <see cref="TrunkFixes.HatchActor"/>, and a program, so the bug lands in the column agents file in, as a key's does.
    /// </summary>
    private sealed class BoardIdentity : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(TrunkFixes.HatchActor);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(true);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
    }
}
