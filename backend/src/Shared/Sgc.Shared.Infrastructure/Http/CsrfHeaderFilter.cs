using Microsoft.AspNetCore.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// Refuses a request without the header <c>X-CSRF: 1</c> (ADR-0006): every <c>/api</c> request, and the BFF's <c>POST /bff/logout</c>.
/// A cross-site page can't send a custom header without a CORS preflight, which the Host never allows, so the header proves that the SPA sent the request.
/// </summary>
/// <remarks>
/// <see cref="ApiExtensions.MapApiGroup"/> adds it to every API group, before request validation, so validation never reads a forged request.
/// Other endpoints add it with <see cref="ApiExtensions.RequireCsrfHeader{TBuilder}"/>.
/// Like every endpoint filter, it runs after parameter binding: a request whose route, query or body doesn't bind gets 400 <c>http.bad_request</c> instead.
/// Either way, the handler never runs.
/// </remarks>
internal sealed class CsrfHeaderFilter : IEndpointFilter
{
    public const string HeaderName = "X-CSRF";

    public const string HeaderValue = "1";

    public static readonly CsrfHeaderFilter Instance = new();

    // A 403: the request may be well formed, but nothing shows that the SPA sent it. The web app tells it apart from a missing permission by its code.
    internal static readonly Error HeaderMissing = Error.Forbidden("csrf.header_missing", "This request needs the header X-CSRF: 1.");

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        return context.HttpContext.Request.Headers[HeaderName] == HeaderValue
            ? next(context)
            : ValueTask.FromResult<object?>(HeaderMissing.ToProblem());
    }

    /// <summary>The endpoint metadata that shows the filter runs on an endpoint.</summary>
    internal sealed class Required
    {
        public static readonly Required Instance = new();
    }
}
