using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads <see cref="Waiting"/> for a named person where nobody is calling - a chat listener has no request, so
/// its context would hide nothing and the person would be shown another project's tickets.
/// </summary>
/// <remarks>
/// The read is made in a scope of its own, with <see cref="RequestScope.Current"/> set to the person's own
/// projects (<see cref="PersonScope"/>; every project with the wall off). Every filter, and every word the list
/// says about why something waits, is then narrowed as it is for the person's own request, rather than a
/// house-wide list being filtered afterwards. Nothing is saved.
/// </remarks>
public sealed class WaitingForPerson(
    IServiceScopeFactory scopes, IOptions<AuthOptions> auth, ILogger<WaitingForPerson> logger) : IWaitingForPerson
{
    public async Task<WaitingDto> ReadAsync(Guid personId, CancellationToken ct)
    {
        await using var child = scopes.CreateAsyncScope();
        var services = child.ServiceProvider;
        var db = services.GetRequiredService<HatchContext>();

        // Read while the scope is still unresolved: the context sees everything until it is set.
        var visible = auth.Value.Enabled ? await PersonScope.ReadAsync(db, personId, ct) : VisibleProjects.Everything;
        services.GetRequiredService<RequestScope>().Current = visible;

        var person = await services.GetRequiredService<AppDbContext>().People.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == personId, ct);

        try
        {
            return await services.GetRequiredService<Waiting>().ReadForAsync(personId, person, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone, as every listener's log is: the list names people's tickets.
            logger.LogWarning("The waiting list for a chat run could not be read: {Kind}", ex.GetType().Name);
            throw;
        }
    }
}
