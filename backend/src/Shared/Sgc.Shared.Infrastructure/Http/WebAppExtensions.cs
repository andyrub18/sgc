using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// The web app (ADR-0012, ADR-0025, task I6). In production the Host serves the SPA that the image's build put in <c>wwwroot</c>, on the API's own origin,
/// so the session cookie needs no CORS (ADR-0006). In development Vite serves it, and the Host has no <c>wwwroot</c>.
/// </summary>
public static class WebAppExtensions
{
    /// <summary>A file whose name changes with its content never changes: a browser keeps it a year without asking again.</summary>
    private const string CacheForAYear = "public, max-age=31536000, immutable";

    private const string IndexFile = "/index.html";

    // Vite names each file under assets/ after its content (G1), so nothing else goes there (web/public/assets would be cached unnamed).
    private const string ContentNamedAssets = "assets/";

    // The setting that MapStaticAssets reads (StaticAssetDevelopmentRuntimeHandler).
    private const string ReloadStaticAssetsAtRuntime = "ReloadStaticAssetsAtRuntime";

    /// <summary>
    /// Serves the SPA when the web root holds one: the files in <c>wwwroot</c>, and <c>index.html</c> for its pages (<see cref="IsAPageRequest"/>),
    /// which the SPA's router handles (<c>/fr/dashboard</c>). Without <c>index.html</c>, as in development, it does nothing,
    /// so an unknown path stays a 404 problem. Call it after every other middleware and endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The files are those the publish lists (<c>MapStaticAssets</c>), compressed with Brotli and gzip and served with ETags.
    /// <c>index.html</c> and <c>theme-init.js</c> are revalidated on each load (<c>no-cache</c>), so a new build reaches users at once;
    /// Vite's <c>assets/</c> are cached for a year. None of these files requires a permission: they hold no tenant data,
    /// and the browser loads them before signing in (ADR-0024).
    /// </para>
    /// <para>
    /// A middleware serves the pages rather than a fallback endpoint (<c>MapFallbackToFile</c>), because routing checks methods before
    /// a route's constraints, under <c>/api</c> too: a fallback limited to GET would answer 405 to a POST on any unknown path,
    /// and one that takes every method would turn the 405 of a known route into a 404.
    /// </para>
    /// </remarks>
    public static WebApplication UseWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (!app.Environment.WebRootFileProvider.GetFileInfo(IndexFile).Exists)
        {
            return app;
        }

        // Run from a build rather than a publish, MapStaticAssets would also serve what was added to wwwroot since, through a fallback limited
        // to GET (see above), and without caching headers. Vite serves the SPA in development, so the Host serves alike from both.
        app.Configuration[ReloadStaticAssetsAtRuntime] = "false";
        app.MapStaticAssets().Add(CacheContentNamedAssetsForAYear);

        app.UseWhen(IsAPageRequest, page => page
            .Use((context, next) =>
            {
                context.Request.Path = IndexFile;
                return next(context);
            })
            .UseStaticFiles(new StaticFileOptions { OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache" }));
        return app;
    }

    /// <summary>
    /// A request for a page of the SPA: a GET or HEAD that no endpoint matched, outside <c>/api</c>, <c>/bff</c> and <c>/health</c>, whatever their case,
    /// for a path without a file extension. So an unknown API route stays a 404 problem, and so do a missing file
    /// and a health check at a wrong path, which would otherwise pass on the page's 200.
    /// </summary>
    internal static bool IsAPageRequest(HttpContext context)
    {
        var request = context.Request;
        return context.GetEndpoint() is null
               && (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
               && !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
               && !request.Path.StartsWithSegments("/bff", StringComparison.OrdinalIgnoreCase)
               && !request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
               && !Path.HasExtension(request.Path.Value);
    }

    /// <summary>
    /// A convention for the static assets under <c>assets/</c>, which gives them <see cref="CacheForAYear"/>.
    /// <c>MapStaticAssets</c> caches for good only the copies it names with its own fingerprint, which the SPA never requests,
    /// and writes <c>Cache-Control: no-cache</c> for the others before any convention runs: so this one overrides the header as the response starts.
    /// </summary>
    internal static void CacheContentNamedAssetsForAYear(EndpointBuilder endpoint)
    {
        if (endpoint is not RouteEndpointBuilder { RoutePattern.RawText: { } route, RequestDelegate: { } serve }
            || !route.TrimStart('/').StartsWith(ContentNamedAssets, StringComparison.Ordinal))
        {
            return;
        }

        endpoint.RequestDelegate = context =>
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status206PartialContent or StatusCodes.Status304NotModified)
                {
                    context.Response.Headers.CacheControl = CacheForAYear;
                }

                return Task.CompletedTask;
            });
            return serve(context);
        };
    }
}
