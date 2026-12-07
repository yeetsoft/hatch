using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Playwright;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The only thing the print view's browser can reach. The page is opened at an
/// address under <c>.invalid</c>, which no network resolves, and every request it
/// makes is answered here: a file of the board's built bundle from disk, the
/// bundle's <c>index.html</c> for a client-side route, or <c>404</c> for the rest,
/// <c>/api/*</c> included. No credential enters the browser, and the page needs
/// no address of anyone's to be printed.
/// </summary>
internal sealed class PrintSandbox(string bundleDirectory, ILogger logger, string mountPrefix = "")
{
    /// <summary>
    /// The origin the page is opened at. <c>.invalid</c> is reserved and never resolves, so
    /// nothing is ever sent anywhere. It is <c>https</c> because the page wants a secure
    /// context (<c>crypto.randomUUID</c>), which a fulfilled request satisfies with no
    /// certificate: the route answers before any connection is made.
    /// </summary>
    public const string Origin = "https://print.invalid";

    /// <summary>The route the print view lives at.</summary>
    public const string PagePath = "/ambitions/print";

    /// <summary>
    /// What <c>index.html</c> itself asks for and the print view has no use for: the
    /// diagnostics post and the web font. Refused all the same, but quietly, so a
    /// normal render logs no warning and a new request does.
    /// </summary>
    private static readonly string[] Expected = ["/api/ui-logs"];

    private static readonly string[] ExpectedHosts = ["fonts.googleapis.com", "fonts.gstatic.com"];

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private static readonly string OriginHost = new Uri(Origin).Host;

    /// <summary>The one API path the sandbox answers: a picture the server read for this render.</summary>
    private static readonly Regex ImagePath = new(
        "^/api/images/(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private readonly string root = Path.GetFullPath(bundleDirectory);

    /// <summary>The prefix a path must carry to be answered, with no trailing slash; empty for the board, mounted at the root.</summary>
    private readonly string prefix = mountPrefix.TrimEnd('/');

    public bool BundleBuilt => File.Exists(Path.Combine(root, "index.html"));

    /// <summary>
    /// Answers every request the context makes. <paramref name="images"/> are the pictures the page may
    /// ask for at <c>/api/images/&lt;id&gt;</c>, answered from memory: nothing else under <c>/api</c> is.
    /// They belong to this context's render alone, since one sandbox serves every render.
    /// </summary>
    public Task InstallAsync(IBrowserContext context, IReadOnlyDictionary<Guid, PrintedImage>? images = null) =>
        context.RouteAsync("**/*", route => HandleAsync(route, images));

    private async Task HandleAsync(IRoute route, IReadOnlyDictionary<Guid, PrintedImage>? images)
    {
        var url = new Uri(route.Request.Url);
        var path = url.AbsolutePath;

        if (string.Equals(url.Host, OriginHost, StringComparison.OrdinalIgnoreCase))
        {
            if (ImageFor(images, path) is { } image)
            {
                await route.FulfillAsync(new()
                {
                    Status = 200,
                    ContentType = image.ContentType,
                    Headers = new Dictionary<string, string> { ["X-Content-Type-Options"] = "nosniff" },
                    BodyBytes = image.Bytes,
                });
                return;
            }

            var served = Serve(path);
            if (served is not null)
            {
                await route.FulfillAsync(new()
                {
                    Status = 200,
                    ContentType = ContentTypeOf(served),
                    BodyBytes = await File.ReadAllBytesAsync(served),
                });
                return;
            }
        }

        if (Expected.Contains(path, StringComparer.Ordinal) || ExpectedHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase))
            logger.LogDebug("The print view's request for {Path} is refused, as expected", path);
        else
            logger.LogWarning("The print view asked for {Path}, which is refused: it may fetch nothing", path);

        await route.FulfillAsync(new() { Status = 404, ContentType = "text/plain", Body = "Not found" });
    }

    /// <summary>The picture for <paramref name="path"/>, where it is <c>/api/images/&lt;id&gt;</c> and the id is one this render holds.</summary>
    private static PrintedImage? ImageFor(IReadOnlyDictionary<Guid, PrintedImage>? images, string path)
    {
        if (images is null || images.Count == 0) return null;

        var match = ImagePath.Match(path);
        return match.Success && Guid.TryParse(match.Groups["id"].Value, out var id) && images.TryGetValue(id, out var image)
            ? image
            : null;
    }

    /// <summary>
    /// The file for <paramref name="path"/>: a file of the bundle by name, or
    /// <c>index.html</c> for a path with no dot in its last segment (a route of the
    /// app, as the host's own fallback does). Null for <c>/api/*</c> and for
    /// anything that would leave the bundle's directory.
    /// </summary>
    private string? Serve(string path)
    {
        if (path.Equals("/api", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            return null;

        if (prefix.Length > 0)
        {
            if (!path.Equals(prefix, StringComparison.Ordinal) && !path.StartsWith(prefix + "/", StringComparison.Ordinal))
                return null;

            path = path[prefix.Length..];
        }

        var relative = Uri.UnescapeDataString(path).TrimStart('/');
        if (relative.Length > 0)
        {
            var candidate = Path.GetFullPath(Path.Combine(root, relative));
            if (candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(candidate))
                return candidate;
        }

        var last = relative[(relative.LastIndexOf('/') + 1)..];
        if (last.Contains('.')) return null;

        var index = Path.Combine(root, "index.html");
        return File.Exists(index) ? index : null;
    }

    private static string ContentTypeOf(string file) =>
        ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream";
}
