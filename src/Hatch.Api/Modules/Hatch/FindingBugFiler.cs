using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>How filing a bug for a finding came out.</summary>
public abstract record FindingBug
{
    private FindingBug() { }

    /// <summary>A bug was filed just now.</summary>
    public sealed record Filed(IssueDto Bug) : FindingBug;

    /// <summary>The finding had a bug already, filed by somebody else a moment ago; nothing was filed.</summary>
    public sealed record Existing(IssueDto Bug) : FindingBug;

    /// <summary>Nothing was filed. <paramref name="Result"/> is what the route answers; <paramref name="Words"/> is the same as one sentence.</summary>
    public sealed record Refused(ActionResult Result, string Words) : FindingBug;
}

/// <summary>
/// Files the bug for a goose finding, once: the body the finding's bug route and a press of <em>File a bug</em> in a
/// chat run both call, so a door cannot file one differently from another.
/// </summary>
/// <remarks>
/// <para>Filing goes through <see cref="IssuesController.CreateIssueAsync"/>, so the bug's number, rank, first column
/// and <c>created</c> event are the ordinary ones. That body asks <see cref="ICallerIdentity"/> who is writing; the
/// route hands over its own, and a press, which has no request, hands over <see cref="PersonIdentity"/>, which answers
/// for the linked person alone.</para>
/// <para>What belongs to a request alone - the role, the project key, the priority and pre-approval a person named -
/// stays with the route. A press files with the finding's own project, expedited, with no pre-approval and in no
/// chosen column: the route's defaults.</para>
/// </remarks>
public sealed class FindingBugFiler(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, TimeProvider time,
    IOptions<HatchOptions> options)
{
    /// <summary>The first of the two keys the finding's advisory lock is taken on - arbitrary but fixed. Goose's own sweep lock is one bigint key, so the two key spaces never meet.</summary>
    private const int LockClass = 0x676F6F;

    /// <summary>A press: files the bug for <paramref name="findingId"/> in <paramref name="project"/> as the person <paramref name="who"/> names.</summary>
    public Task<FindingBug> FileAsync(long findingId, MovingPerson who, EfHatchProject project, int priority, CancellationToken ct) =>
        FileAsync(findingId, new PersonIdentity(who), project, priority, preApproval: null, statusId: null, context: null, ct);

    /// <summary>
    /// Files the bug as <paramref name="caller"/>, or answers the bug the finding already has and files nothing: a
    /// second press, or a second call at the same moment, never gets a second bug.
    /// </summary>
    internal async Task<FindingBug> FileAsync(
        long findingId, ICallerIdentity caller, EfHatchProject project, int priority, int? preApproval, int? statusId,
        ControllerContext? context, CancellationToken ct)
    {
        var finding = await db.GooseFindings.AsNoTracking().FirstOrDefaultAsync(f => f.Id == findingId, ct);
        if (finding is null) return new FindingBug.Refused(new NotFoundResult(), "The finding is gone.");

        // Two calls at once would both see no bug and file two. The lock is
        // Postgres's, on a connection held for the whole call, and not a
        // transaction: CreateIssueAsync retries a number collision after a
        // failed save, which an aborted transaction cannot. The in-memory
        // provider has no such thing to take.
        var locked = db.Database.IsNpgsql();
        if (locked)
        {
            await db.Database.OpenConnectionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_lock({LockClass}, {unchecked((int)findingId)})", ct);
        }

        try
        {
            // Read afresh: the call that held the lock before this one may have
            // stored its bug after the caller's first read.
            var filedId = await db.GooseFindings.AsNoTracking()
                .Where(f => f.Id == findingId).Select(f => f.BugIssueId).FirstOrDefaultAsync(ct);
            if (filedId is { } filed)
            {
                var existing = await db.Issues.AsNoTracking().Include(i => i.Project).FirstOrDefaultAsync(i => i.Id == filed, ct);
                if (existing is null) return new FindingBug.Refused(new NotFoundResult(), "The bug filed for the finding is gone.");
                return new FindingBug.Existing(await IssueProjection.ToDtoAsync(db, actors, existing, claims, time.GetUtcNow(), ct));
            }

            var issues = new IssuesController(db, ranks, actors, claims, caller, time, new ProjectAccess(db, actors))
            {
                ControllerContext = context ?? new ControllerContext(),
            };
            var created = await issues.CreateIssueAsync(
                new IssueCreateRequest(
                    project.Id, "bug", FindingBugs.Title(finding), null, null, null, null,
                    Specification: FindingBugs.Description(finding, options.Value)),
                priority, ct,
                preApproval: preApproval,
                statusId: statusId, boardWrote: true, titleStandIn: true);

            if (created.Result is not CreatedAtActionResult { Value: IssueDto dto })
                return new FindingBug.Refused(created.Result!, SentenceOf(created.Result));

            // CreateIssueAsync clears the change tracker when it retries a
            // number collision, so the finding is read again before it is written.
            IssueKey.TryParse(dto.Key, out var dtoProjectKey, out var number);
            var bugId = await db.Issues.WithKey(dtoProjectKey, number).Select(i => i.Id).SingleAsync(ct);
            var stored = await db.GooseFindings.SingleAsync(f => f.Id == findingId, ct);
            stored.BugIssueId = bugId;
            await db.SaveChangesAsync(ct);

            return new FindingBug.Filed(dto);
        }
        finally
        {
            if (locked)
            {
                try
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_unlock({LockClass}, {unchecked((int)findingId)})", CancellationToken.None);
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }
        }
    }

    /// <summary>What a refusing result says, as one sentence.</summary>
    private static string SentenceOf(ActionResult? result) => result is ObjectResult { Value: string words }
        ? words
        : "Hatch could not file the bug.";

    /// <summary>
    /// Who <see cref="IssuesController.CreateIssueAsync"/> is told is writing, for a press: the linked person, who
    /// is never a program. It holds no grant, key or request, so it answers only the questions a filing asks.
    /// </summary>
    private sealed class PersonIdentity(MovingPerson who) : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(who.Setter);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(who.Actor);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
    }
}
