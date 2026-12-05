using Hatch.Api.Services.Settings;

namespace Hatch.Api.Common;

/// <summary>
/// While Peck is off, every address under <c>/peck/</c> is not found: the page,
/// a deep link, the manifest, an icon, a script. The answer is the one a Hatch
/// built without Peck's bundle gives - a <c>404</c>, <c>no-store</c>, nothing in
/// it - so off cannot be told from absent.
/// </summary>
/// <remarks>
/// <para>Registered directly after <see cref="AdminAppMiddleware"/>, so the
/// wall's and the role gate's refusals win: a browser that is not signed in is
/// still sent to sign in. Before the static handlers, because a path check in
/// middleware is the only place that covers both Peck's files and the fallback
/// that answers its deep links.</para>
///
/// <para>The <c>/apps</c> mount reaches Peck's files too. The rewriter redirects
/// the old address to <c>/peck/</c>, but its pattern is one spelling, and the
/// mount reads more than one: a doubled slash, and, where the file system does
/// not mind, another case or a path that walks in from a sibling directory. So
/// what is checked there is the file the address resolves to rather than the
/// address.</para>
///
/// <para><c>no-store</c>, so an answer given while Peck was off does not
/// outlive turning it on. Settings are read for these paths alone.</para>
/// </remarks>
public class PeckOffMiddleware(RequestDelegate next, IWebHostEnvironment environment)
{
    private readonly string apps = Path.GetFullPath(Path.Combine(environment.WebRootPath, "apps"));

    public async Task InvokeAsync(HttpContext context, ISiteSettingsService siteSettings)
    {
        if (!IsPecks(context.Request.Path) || (await siteSettings.GetAsync(context.RequestAborted)).PeckEnabled)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.Headers.CacheControl = "no-store";
    }

    private bool IsPecks(PathString path)
    {
        if (path.StartsWithSegments("/peck", StringComparison.OrdinalIgnoreCase)) return true;
        if (!path.StartsWithSegments("/apps", StringComparison.OrdinalIgnoreCase, out var rest)) return false;

        // Resolved as PhysicalFileProvider resolves it: leading separators
        // dropped, then whatever the platform makes of the rest.
        var asked = (rest.Value ?? "").TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (asked.Contains('\0')) return false;

        var file = Path.GetFullPath(Path.Combine(apps, asked));
        var peck = Path.Combine(apps, "peck");

        return file.Equals(peck, StringComparison.OrdinalIgnoreCase)
            || file.StartsWith(peck + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
