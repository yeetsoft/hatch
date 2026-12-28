using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which projects a caller may see: all of them, or exactly the ones named.
/// <see cref="ProjectIds"/> is empty when <see cref="Unbounded"/> is true and
/// means nothing there - ask <see cref="Unbounded"/> first.
/// </summary>
public record VisibleProjects(bool Unbounded, IReadOnlySet<int> ProjectIds)
{
    public static VisibleProjects Everything { get; } = new(true, new HashSet<int>());
    public static VisibleProjects Nothing { get; } = new(false, new HashSet<int>());

    public bool Sees(int projectId) => Unbounded || ProjectIds.Contains(projectId);

    /// <summary>
    /// <see cref="ProjectIds"/> as an array - what a query filter hands EF,
    /// which turns an array into one parameter where a set it would have to
    /// enumerate. Built on each call and not kept: a field on a record is part
    /// of its equality.
    /// </summary>
    public int[] Ids => [.. ProjectIds];
}

/// <summary>
/// The one question a filter asks about the caller's scope: everything, or
/// only this set of projects. <see cref="ScopeResolutionFilter"/> asks it once
/// per request and <see cref="RequestScope"/> carries the answer to
/// <see cref="HatchContext"/>, whose query filters are what enforce it.
/// </summary>
public interface ICallerScope
{
    Task<VisibleProjects> ResolveAsync(CancellationToken ct);
}

/// <summary>
/// The caller's resolved scope, held for one request. Scoped, so the filter
/// that resolves it and the <see cref="HatchContext"/> that reads it are the
/// same instance for as long as the request lives.
/// </summary>
/// <remarks>
/// <see cref="Effective"/> is the fail-closed rule: a request that reaches a
/// filtered table before anyone resolved its scope throws rather than
/// answering unbounded. Work with no request behind it - a Quartz job, a
/// hosted service - has no HTTP context and is unbounded, as it always was.
/// </remarks>
public sealed class RequestScope(IHttpContextAccessor? accessor = null)
{
    /// <summary>What the filter resolved, or null before it has.</summary>
    public VisibleProjects? Current { get; set; }

    /// <summary>
    /// The conversation this request is a turn of, set by <see cref="ConversationStamps"/> only where its runner key is the
    /// calling key. <see cref="HatchContext"/> stamps each event it adds with it. Null everywhere else.
    /// </summary>
    public Guid? ConversationId { get; set; }

    /// <summary>The conversation's person; null where the wall is off. Set with <see cref="ConversationId"/>.</summary>
    public Guid? ForPersonId { get; set; }

    /// <summary>
    /// True while <see cref="CallerScope"/> is reading its own rows through
    /// the context, so that read sees every project instead of asking for the
    /// answer it is in the middle of finding.
    /// </summary>
    public bool Resolving { get; set; }

    /// <summary>
    /// The projects of kind <see cref="Hatch.Contracts.ProjectKinds.List"/> this
    /// request may read. A list is not part of any scope, so a caller who sees
    /// every project sees none but these. Empty unless the action carries
    /// <see cref="TakesListsAttribute"/>, in which case
    /// <see cref="ScopeResolutionFilter"/> fills it with the lists the caller is
    /// a member of (<see cref="ListMemberships"/>).
    /// </summary>
    public IReadOnlySet<int> AllowedLists { get; set; } = new HashSet<int>();

    /// <summary>
    /// The todos a key holds, by issue id: assigned to it, in a list it still reaches (<see cref="ListAgents"/>). Filled by
    /// <see cref="ScopeResolutionFilter"/> only on an action that carries <see cref="TakesHeldTodosAttribute"/>, and only for a
    /// key; for a person, and on every other route, it is empty. A todo here is read through the query filters and no other
    /// todo in its list is.
    /// </summary>
    public IReadOnlySet<long> HeldTodos { get; set; } = new HashSet<long>();

    /// <summary>The lists the held todos are in. A todo's project must read for its row to survive an Include, so each is shown to the project filter - and to nothing that names a list as a whole.</summary>
    public IReadOnlySet<int> HeldLists { get; set; } = new HashSet<int>();

    /// <summary>The files the held todos link in their description or Specification, by attachment id.</summary>
    public IReadOnlySet<Guid> HeldFiles { get; set; } = new HashSet<Guid>();

    /// <summary>
    /// Whether Peck is on for this request: <see cref="ScopeResolutionFilter"/> reads it from the site settings on
    /// a route that takes lists. True where nothing has said otherwise, so a request that never asked for lists
    /// is not told Peck is off. What a read of a ticket asks before it names a todo - see <see cref="HatchContext.ServesLists"/>.
    /// </summary>
    public bool PeckOn { get; set; } = true;

    public VisibleProjects Effective()
    {
        if (Resolving) return VisibleProjects.Everything;
        if (Current is { } current) return current;
        if (accessor?.HttpContext is null) return VisibleProjects.Everything;

        throw new InvalidOperationException(
            "A request reached the Hatch data before its scope was resolved. "
            + "ScopeResolutionFilter resolves it for every Hatch controller; a route outside one must resolve ICallerScope itself.");
    }
}

/// <summary>
/// Which projects a named person sees - the rule <see cref="CallerScope"/>
/// applies to the caller, written once so the two cannot disagree: no scope
/// row or <c>all</c> is every project, <c>none</c> is nothing, <c>some</c> is
/// the projects named, less any that are gone. The wall being off is
/// <see cref="SeesAsync"/>'s to say, since it is a fact about the house and not
/// about the person.
/// </summary>
public static class PersonScope
{
    /// <summary>
    /// Reads <paramref name="personId"/>'s scope row. The join to the projects
    /// ignores the context's query filters, so the answer is the same inside a
    /// request as outside one: which projects a person sees is not for the
    /// reader's own scope to narrow. <c>some</c> joins to <c>db.Projects</c> so a project that
    /// is gone cannot linger in the answer, whether or not the provider cascades
    /// the delete.
    /// </summary>
    public static async Task<VisibleProjects> ReadAsync(HatchContext db, Guid personId, CancellationToken ct)
    {
        var row = await db.PersonScopes.AsNoTracking().FirstOrDefaultAsync(s => s.PersonId == personId, ct);
        if (row is null or { Mode: PersonScopeMode.All or PersonScopeMode.None }) return Read(row?.Mode, new HashSet<int>());

        var ids = await db.PersonScopeProjects.AsNoTracking()
            .Where(p => p.PersonId == personId)
            .Join(db.Projects.IgnoreQueryFilters(), p => p.ProjectId, project => project.Id, (p, _) => p.ProjectId)
            .ToListAsync(ct);
        return Read(row.Mode, ids.ToHashSet());
    }

    /// <summary>Whether <paramref name="personId"/> sees <paramref name="projectId"/>. With the wall off a person sees everything.</summary>
    public static async Task<bool> SeesAsync(
        HatchContext db, IOptions<AuthOptions> auth, Guid personId, int projectId, CancellationToken ct) =>
        !auth.Value.Enabled || (await ReadAsync(db, personId, ct)).Sees(projectId);

    /// <summary>The rule on rows already read: <paramref name="mode"/> is a scope row's mode, or null for no row.</summary>
    public static bool Sees(string? mode, IReadOnlySet<int> chosen, int projectId) => Read(mode, chosen).Sees(projectId);

    private static VisibleProjects Read(string? mode, IReadOnlySet<int> chosen) => mode switch
    {
        null or PersonScopeMode.All => VisibleProjects.Everything,
        PersonScopeMode.None => VisibleProjects.Nothing,
        _ => new VisibleProjects(false, chosen),
    };
}

/// <summary>
/// Answers about the caller, never about an arbitrary person, as
/// <see cref="ProjectAccess"/> does. The rules, in order:
/// no HTTP context is unbounded; a wall that is off is unbounded; a person
/// reads their row and no row is <c>all</c>; a key reads its live owner's row,
/// and a key with no live owner is unbounded.
/// </summary>
/// <remarks>
/// A wall that is up with no person and no key never reaches a Hatch route,
/// so a null principal here is only a key without a live owner.
/// <c>some</c> joins to <c>db.Projects</c> so a project that is gone cannot
/// linger in the answer, whether or not the provider cascades the delete.
/// </remarks>
public class CallerScope(
    HatchContext db, IActorDirectory actors, IHttpContextAccessor accessor, IOptions<AuthOptions> auth,
    RequestScope? request = null) : ICallerScope
{
    private VisibleProjects? resolved;

    /// <summary>
    /// Reads once, then remembers. The read goes through the same context the
    /// filters guard, so <see cref="RequestScope.Resolving"/> is up while it
    /// runs and its own queries see everything; the answer is then put on the
    /// request for every later query to read.
    /// </summary>
    public async Task<VisibleProjects> ResolveAsync(CancellationToken ct)
    {
        if (resolved is not null) return resolved;

        if (request is not null) request.Resolving = true;
        try
        {
            resolved = await ReadAsync(ct);
        }
        finally
        {
            if (request is not null) request.Resolving = false;
        }

        if (request is not null) request.Current = resolved;
        return resolved;
    }

    private async Task<VisibleProjects> ReadAsync(CancellationToken ct)
    {
        if (accessor.HttpContext is null) return VisibleProjects.Everything;
        if (!auth.Value.Enabled) return VisibleProjects.Everything;
        if (await actors.PrincipalAsync(ct) is not { } principal) return VisibleProjects.Everything;

        return await PersonScope.ReadAsync(db, principal.Id, ct);
    }
}
