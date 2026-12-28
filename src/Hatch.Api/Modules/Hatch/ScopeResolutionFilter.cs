using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Resolves the caller's scope once per request, after the role gate and
/// before the action, so every query the action makes runs against a scope
/// that is already known.
/// </summary>
/// <remarks>
/// Authorization filters run before action filters, so a caller the role gate
/// refuses never costs a scope read. The filter acts on this module's
/// controllers and no others: a route in the core schema has no filtered
/// table to guard. No query filter does I/O - this is the one place that
/// reads, and <see cref="RequestScope"/> is where the answer is kept. The
/// resolver is fetched inside the branch so a core route does not build a
/// context it will never use.
/// </remarks>
public sealed class ScopeResolutionFilter : IAsyncActionFilter
{
    private static readonly string ModuleNamespace = typeof(ScopeResolutionFilter).Namespace!;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is ControllerActionDescriptor { ControllerTypeInfo.Namespace: { } ns }
            && ns == ModuleNamespace)
        {
            var services = context.HttpContext.RequestServices;
            var ct = context.HttpContext.RequestAborted;
            await services.GetRequiredService<ICallerScope>().ResolveAsync(ct);

            // A turn of a conversation names it in a header; the stamp is kept only where it is the key's own.
            // Asked only of a request that sends the header, so every other request builds nothing for it.
            if (context.HttpContext.Request.Headers.ContainsKey(ConversationStamps.Header))
                await ConversationStamps.ResolveAsync(
                    context.HttpContext, services.GetRequiredService<ICallerIdentity>(),
                    services.GetRequiredService<HatchContext>(), services.GetRequiredService<RequestScope>(), ct);

            // A route that asks for lists is let through to the caller's own, and
            // to no other. Read after the scope, and never from it.
            if (context.ActionDescriptor.EndpointMetadata.OfType<TakesListsAttribute>().Any())
            {
                var scope = services.GetRequiredService<RequestScope>();
                scope.AllowedLists = await services.GetRequiredService<ListMemberships>().IdsAsync(ct);
                // Cached by the settings service, so asking once per request costs nothing.
                scope.PeckOn = (await services.GetRequiredService<ISiteSettingsService>().GetAsync(ct)).PeckEnabled;
            }

            // A route that reads the todos a key holds fills them for a key, after the rest. A person gets none.
            if (context.ActionDescriptor.EndpointMetadata.OfType<TakesHeldTodosAttribute>().Any()
                && await services.GetRequiredService<IActorDirectory>().MeAsync(ct) is { Kind: ActorKind.Key } key)
            {
                var scope = services.GetRequiredService<RequestScope>();
                var held = await ListAgents.HeldByAsync(
                    services.GetRequiredService<HatchContext>(), services.GetRequiredService<IActorDirectory>(), key.Id, ct);
                scope.HeldTodos = held.Todos;
                scope.HeldLists = held.Lists;
                scope.HeldFiles = held.Files;
            }
        }

        await next();
    }
}
