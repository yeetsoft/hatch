using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using System.IO.Compression;

namespace Hatch.Api.Common;

/// <summary>
/// Marks an action whose answer carries a secret, so that it is never
/// compressed. A compressed answer that mixes a secret with text the caller can
/// influence leaks the secret through its length (the BREACH attack), and the
/// cheapest way to rule that out for good is to compress nothing that holds
/// one. <see cref="CompressionGate"/> reads this off the endpoint.
///
/// Put it on a new action the moment it answers with a key, a token, a
/// credential or anything opened from under the secret key.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class NeverCompressedAttribute : Attribute;

/// <summary>
/// The one place that decides whether an answer is compressed. It wraps the
/// framework's own provider and can only say no where the framework said yes:
/// the framework still decides the encoding, the media types and whether the
/// client asked.
///
/// <para>It says no for, in order:</para>
/// <list type="number">
/// <item><description>every path at or under <c>/auth</c> or <c>/api/auth</c> - the sign-in shell and the routes
/// that mint, redeem and list the credentials a person signs in with;</description></item>
/// <item><description>an endpoint marked <see cref="NeverCompressedAttribute"/>;</description></item>
/// <item><description>a controller answer that is not JSON or plain text, which is what keeps every
/// <c>File(...)</c> answer - attachments, images, logos, photos, the runner download, PDFs, CSV - as it is.
/// A static file or the board's fallback has no controller, so only the framework's media type list
/// applies to it;</description></item>
/// <item><description>a download or a partial answer: <c>Content-Disposition</c>, <c>Content-Range</c>, a 206, or
/// <c>Cache-Control: no-store</c> set by the action;</description></item>
/// <item><description>anything but a 2xx - a refusal from the wall, the pool's 503, a 404, a redirect. They are
/// a few hundred bytes and must read exactly as they always did.</description></item>
/// </list>
///
/// Asked when the response starts, not when the request arrives, because the
/// action's own headers and the endpoint are only final by then.
/// </summary>
public sealed class CompressionGate(ResponseCompressionProvider inner) : IResponseCompressionProvider
{
    private const string ArrivedAs = "Hatch.CompressionGate.ArrivedAs";

    private static readonly string[] Text = ["application/json", "application/problem+json", "text/plain"];

    public ICompressionProvider? GetCompressionProvider(HttpContext context) => inner.GetCompressionProvider(context);

    /// <summary>
    /// Asked by the middleware as the request arrives, before anything downstream
    /// has touched it, so it is where the path the caller sent is kept: the
    /// fallback that serves a client-side route rewrites <c>Request.Path</c> to
    /// the bundle's own <c>/index.html</c>, and the <c>/api/hatch</c> rewrite moves
    /// the other way, so by the time the answer starts the path alone can no longer
    /// say what was asked for.
    /// </summary>
    public bool CheckRequestAcceptsCompression(HttpContext context)
    {
        context.Items[ArrivedAs] = context.Request.Path;
        return inner.CheckRequestAcceptsCompression(context);
    }

    public bool ShouldCompressResponse(HttpContext context) => Allows(context) && inner.ShouldCompressResponse(context);

    /// <summary>The rules above, apart from the framework's own.</summary>
    internal static bool Allows(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;

        if (Secret(request.Path)) return false;
        if (context.Items.TryGetValue(ArrivedAs, out var arrived) && arrived is PathString first && Secret(first)) return false;

        if (response.StatusCode is < 200 or >= 300 or StatusCodes.Status206PartialContent) return false;

        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<NeverCompressedAttribute>() is not null) return false;

        if (endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
        {
            var type = MediaTypeHeaderValue.TryParse(response.ContentType, out var parsed) ? parsed.MediaType.Value : null;
            if (type is null || !Text.Contains(type, StringComparer.OrdinalIgnoreCase)) return false;
        }

        var headers = response.Headers;
        if (headers.ContainsKey(HeaderNames.ContentDisposition) || headers.ContainsKey(HeaderNames.ContentRange)) return false;
        if (headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase)) return false;

        return true;
    }

    /// <summary>Rule 1: the sign-in shell and the auth routes, by the path as sent and as it stands now.</summary>
    private static bool Secret(PathString path) =>
        path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/hatch/auth", StringComparison.OrdinalIgnoreCase);
}

public static class CompressionGateExtensions
{
    /// <summary>
    /// Brotli and gzip at the fastest level, for what the framework lists as
    /// text plus the web manifest and problem details, over HTTPS as well: the
    /// API sits behind a proxy that ends TLS, where the request reads as HTTPS.
    /// The framework's provider is registered as usual and <see cref="CompressionGate"/>
    /// is put in front of it.
    /// </summary>
    public static IServiceCollection AddHatchCompression(this IServiceCollection services)
    {
        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            // Gzip first, on purpose. When a client accepts both at the same weight - every
            // browser does, as "gzip, deflate, br" - the framework takes the provider
            // registered first. Brotli at the fastest level packs a script better than gzip
            // does (2.86 MB to 1.17 MB, against 1.33 MB) and a board answer far worse
            // (520 KB to 91 KB, against 18 KB), and the board answer is the one every open
            // tab asks for again every thirty seconds. A client that accepts only
            // Brotli still gets it.
            o.Providers.Add<GzipCompressionProvider>();
            o.Providers.Add<BrotliCompressionProvider>();
            o.MimeTypes = ResponseCompressionDefaults.MimeTypes
                .Concat(["image/svg+xml", "application/manifest+json", "application/problem+json"])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        });
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

        services.RemoveAll<IResponseCompressionProvider>();
        services.AddSingleton<ResponseCompressionProvider>();
        services.AddSingleton<IResponseCompressionProvider>(sp =>
            new CompressionGate(sp.GetRequiredService<ResponseCompressionProvider>()));
        return services;
    }
}
