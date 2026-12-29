using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Takes the tests a run of a repository's checks passed only on a second try, and keeps one open bug for a test
/// that does it in two runs within seven days. See <see cref="EfHatchSecondTry"/>.
/// </summary>
/// <remarks>
/// A key may write here: the caller is a runner reading finished runs. Filing goes through
/// <see cref="IssuesController.CreateIssueAsync"/>, as <see cref="FindingBugFiler"/> does, so the bug's number,
/// rank, first column and <c>created</c> event are the ordinary ones.
/// </remarks>
[ApiController]
[Route("api/second-tries")]
public class SecondTriesController(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    IProjectAccess access, TimeProvider time) : ControllerBase
{
    /// <summary>How far back a second run counts.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>The most bugs one project has filed for it in <see cref="FiledWindow"/>.</summary>
    public const int MaxFiled = 3;

    /// <summary>The span <see cref="MaxFiled"/> counts over.</summary>
    public static readonly TimeSpan FiledWindow = TimeSpan.FromHours(24);

    /// <summary>The first of the two keys a project's advisory lock is taken on - arbitrary but fixed.</summary>
    private const int LockClass = 0x327274;

    /// <summary>
    /// Records each case once per run and answers what became of it, one of <see cref="SecondTryOutcomes"/> per
    /// case. A name sent twice counts once. A repository no project binds and one bound by a project the caller
    /// cannot see answer the same <c>400</c>.
    /// </summary>
    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<SecondTryOutcomeDto>>> PostSecondTries(
        SecondTriesRequest request, CancellationToken ct)
    {
        var (canonical, error) = RemoteIdentity.Canonical(Clean(request.Remote));
        if (canonical is null) return BadRequest(error);

        if (request.Cases is not { Count: > 0 and <= SecondTriesRequest.MaxCases })
            return BadRequest($"a request names 1 to {SecondTriesRequest.MaxCases} cases");

        var cases = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var item in request.Cases)
        {
            var name = Clean(item?.Name).Trim();
            if (name.Length == 0) return BadRequest("a case needs a name");
            if (name.AsSpan().IndexOfAny("\r\n\u0085\u2028\u2029") >= 0) return BadRequest("a case's name is one line");
            if (name.Length > SecondTryCase.MaxName)
                return BadRequest($"a case's name is at most {SecondTryCase.MaxName} characters");

            var failed = Clean(item!.Error);
            cases.TryAdd(name, string.IsNullOrWhiteSpace(failed) ? null : SecondTries.Cut(failed, SecondTryCase.MaxError));
        }

        var runId = request.RunId ?? "";
        if (runId.Length is 0 or > SecondTriesRequest.MaxRunId || !runId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            return BadRequest($"a runId is 1 to {SecondTriesRequest.MaxRunId} letters, digits, - _ or .");

        var runUrl = Clean(request.RunUrl);
        if (runUrl.Length > SecondTriesRequest.MaxRunUrl
            || !Uri.TryCreate(runUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return BadRequest($"a runUrl is an absolute http or https link of at most {SecondTriesRequest.MaxRunUrl} characters");

        var branch = Clean(request.Branch).ReplaceLineEndings(" ").Trim();
        branch = SecondTries.Cut(branch, SecondTriesRequest.MaxBranch);

        // The winner is read past scope, so the project is read again through the filter.
        var winner = await ProjectRepositoryBinding.WinnerAsync(db, canonical, ct);
        var project = winner is { } bound
            ? await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == bound.Id, ct)
            : null;
        if (project is null) return BadRequest($"no project binds {canonical}");

        if (!project.FilesSecondTryTickets)
            return cases.Keys.Select(name => new SecondTryOutcomeDto(name, SecondTryOutcomes.Off)).ToList();

        // Two reports at once would both find no ticket and file two. The lock is Postgres's, on a connection held
        // for the whole call, and not a transaction: CreateIssueAsync retries a number collision after a failed
        // save, which an aborted transaction cannot. The in-memory provider has no such thing to take.
        var locked = db.Database.IsNpgsql();
        if (locked)
        {
            await db.Database.OpenConnectionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_lock({LockClass}, {project.Id})", ct);
        }

        try
        {
            var outcomes = new List<SecondTryOutcomeDto>(cases.Count);
            foreach (var (name, failed) in cases)
            {
                var row = new EfHatchSecondTry
                {
                    ProjectId = project.Id,
                    Canonical = canonical,
                    Case = name,
                    RunId = runId,
                    RunUrl = runUrl,
                    Branch = branch.Length == 0 ? null : branch,
                    Error = failed,
                    // Npgsql refuses any other offset.
                    RanAt = request.RanAt.ToUniversalTime(),
                    RecordedAt = time.GetUtcNow(),
                };
                outcomes.Add(await TakeAsync(row, ct));
            }

            return outcomes;
        }
        finally
        {
            if (locked)
            {
                try
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_unlock({LockClass}, {project.Id})", CancellationToken.None);
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }
        }
    }

    /// <summary>One case of one run.</summary>
    private async Task<SecondTryOutcomeDto> TakeAsync(EfHatchSecondTry row, CancellationToken ct)
    {
        var (projectId, name) = (row.ProjectId, row.Case);

        var stored = await db.SecondTries.AsNoTracking()
            .Where(s => s.Canonical == row.Canonical && s.Case == name && s.RunId == row.RunId)
            .Select(s => new { s.IssueId })
            .FirstOrDefaultAsync(ct);
        if (stored is not null)
        {
            return new SecondTryOutcomeDto(name, SecondTryOutcomes.Known,
                stored.IssueId is { } linked ? await KeyOfAsync(linked, ct) : null);
        }

        // Saved before anything else: CreateIssueAsync clears the change tracker on a number collision.
        db.SecondTries.Add(row);
        await db.SaveChangesAsync(ct);

        // An earlier run of this case is on a ticket that is still open.
        var openId = await db.SecondTries.AsNoTracking()
            .Where(s => s.ProjectId == projectId && s.Case == name && s.IssueId != null && !s.Issue!.Status!.IsTerminal)
            .OrderByDescending(s => s.RecordedAt).ThenByDescending(s => s.Id)
            .Select(s => s.IssueId)
            .FirstOrDefaultAsync(ct);
        if (openId is { } open)
            return await AddAsync(open, name, [row.Id], ct);

        // Runs that count: within the window, and since the case's last ticket closed.
        var since = time.GetUtcNow() - Window;
        var closed = await db.SecondTries.AsNoTracking()
            .Where(s => s.ProjectId == projectId && s.Case == name && s.IssueId != null)
            .OrderByDescending(s => s.RecordedAt).ThenByDescending(s => s.Id)
            .Select(s => s.Issue!.ClosedAt)
            .FirstOrDefaultAsync(ct);

        var recent = db.SecondTries.AsNoTracking()
            .Where(s => s.ProjectId == projectId && s.Case == name && s.RanAt >= since);
        if (closed is { } after) recent = recent.Where(s => s.RanAt > after);
        var runs = await recent.ToListAsync(ct);

        if (runs.Select(s => (s.Canonical, s.RunId)).Distinct().Count() < 2)
            return new SecondTryOutcomeDto(name, SecondTryOutcomes.Recorded);

        var ids = runs.Select(s => s.Id).ToList();
        if (await NamingIssueAsync(projectId, name, ct) is { } naming)
            return await AddAsync(naming, name, ids, ct);

        var filedSince = time.GetUtcNow() - FiledWindow;
        var filed = await db.SecondTries.CountAsync(s => s.ProjectId == projectId && s.Filed && s.RecordedAt > filedSince, ct);
        // The rows stay unlinked, so a later run files.
        if (filed >= MaxFiled) return new SecondTryOutcomeDto(name, SecondTryOutcomes.Capped);

        var issues = new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = ControllerContext };
        var created = await issues.CreateIssueAsync(
            new IssueCreateRequest(
                projectId, "bug", SecondTries.Title(name), null, null, null, null,
                Specification: SecondTries.Specification(name, runs)),
            PriorityLevels.Normal, ct, boardWrote: true, titleStandIn: true);

        if (created.Result is not CreatedAtActionResult { Value: IssueDto dto })
        {
            // A refused mint is still staged, and the next case's save would try it again.
            db.ChangeTracker.Clear();
            return new SecondTryOutcomeDto(name, SecondTryOutcomes.Recorded);
        }

        IssueKey.TryParse(dto.Key, out var projectKey, out var number);
        var bugId = await db.Issues.WithKey(projectKey, number).Select(i => i.Id).SingleAsync(ct);
        foreach (var linked in await db.SecondTries.Where(s => ids.Contains(s.Id)).ToListAsync(ct))
        {
            linked.IssueId = bugId;
            if (linked.Id == row.Id) linked.Filed = true;
        }
        await db.SaveChangesAsync(ct);

        return new SecondTryOutcomeDto(name, SecondTryOutcomes.Filed, dto.Key);
    }

    /// <summary>Comments the runs <paramref name="ids"/> on a ticket and links them to it.</summary>
    private async Task<SecondTryOutcomeDto> AddAsync(long issueId, string name, IReadOnlyList<long> ids, CancellationToken ct)
    {
        var rows = await db.SecondTries.Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        var issue = await db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == issueId, ct);
        var now = time.GetUtcNow();

        db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id,
            Author = TrunkFixes.HatchActor,
            Body = SecondTries.Comment(name, rows),
            CreatedAt = now,
        });
        issue.UpdatedAt = now;
        foreach (var row in rows) row.IssueId = issue.Id;
        await db.SaveChangesAsync(ct);

        return new SecondTryOutcomeDto(name, SecondTryOutcomes.Added, IssueKey.Format(issue.Project!.Key, issue.Number));
    }

    /// <summary>The open issue of the project that already names the test - a bug before anything else, then the newest - or null.</summary>
    private async Task<long?> NamingIssueAsync(int projectId, string name, CancellationToken ct)
    {
        var shortName = SecondTries.ShortName(name);
        var candidates = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId && !i.Status!.IsTerminal
                && (i.Title.Contains(shortName) || i.Description.Contains(shortName) || i.Specification.Contains(shortName)))
            .OrderByDescending(i => i.Type == "bug").ThenByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)
            .Select(i => new { i.Id, i.Title, i.Description, i.Specification })
            .ToListAsync(ct);

        return candidates.FirstOrDefault(i =>
            SecondTries.Names(i.Title, shortName)
            || SecondTries.Names(i.Description, shortName)
            || SecondTries.Names(i.Specification, shortName))?.Id;
    }

    private async Task<string?> KeyOfAsync(long issueId, CancellationToken ct)
    {
        var found = await db.Issues.AsNoTracking()
            .Where(i => i.Id == issueId)
            .Select(i => new { i.Project!.Key, i.Number })
            .FirstOrDefaultAsync(ct);

        return found is null ? null : IssueKey.Format(found.Key, found.Number);
    }

    /// <summary>The text without NULs, which Postgres will not store; empty for none.</summary>
    private static string Clean(string? text) => text?.Replace("\0", "") ?? "";
}
