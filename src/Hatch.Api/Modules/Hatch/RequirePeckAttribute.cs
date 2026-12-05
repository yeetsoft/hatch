using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Marks a route - or a whole controller - that exists only for Peck. While
/// Peck is off it refuses with a <c>403</c> that says an admin can turn it on.
/// </summary>
/// <remarks>
/// A resource filter, so the role gate, an authorization filter, answers first:
/// a caller who may not use the route at all learns that and nothing about
/// Peck. A <c>403</c> rather than the <c>404</c> the pages under <c>/peck/</c>
/// answer with (<see cref="Hatch.Api.Common.PeckOffMiddleware"/>), for
/// <see cref="Hatch.Api.Common.RequireRoleAttribute"/>'s reason: a caller of the
/// API is owed the sentence. <c>PeckRouteTests</c> fails a route of Peck's that
/// does not wear it.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePeckAttribute : Attribute, IAsyncResourceFilter
{
    /// <summary>What a refusal says.</summary>
    internal const string Off = "Peck is off; an admin can turn it on in Settings";

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        // Resolved from the request, as RequireRoleAttribute does: an
        // attribute's constructor takes only compile-time constants.
        var settings = context.HttpContext.RequestServices.GetRequiredService<ISiteSettingsService>();
        if (!(await settings.GetAsync(context.HttpContext.RequestAborted)).PeckEnabled)
        {
            context.Result = new ObjectResult(new AuthErrorDto(Off)) { StatusCode = StatusCodes.Status403Forbidden };
            return;
        }

        await next();
    }
}
