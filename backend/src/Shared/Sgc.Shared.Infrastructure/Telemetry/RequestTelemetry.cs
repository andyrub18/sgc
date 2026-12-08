using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Telemetry;

/// <summary>Ties a request's span to its tenant and its user (C7). ServiceDefaults copies both onto the request's logs.</summary>
internal static class RequestTelemetry
{
    /// <summary>
    /// Tags the request's span with <c>tenant.id</c>, runs the rest of the pipeline, then tags it with <c>user.id</c>:
    /// authentication runs after tenant resolution (ADR-0005), so the user is known only once the rest has run.
    /// </summary>
    public static async Task TrackAsync(HttpContext context, TenantId tenantId, RequestDelegate next)
    {
        // The request's own span, even if a middleware before this one started a child span.
        var span = context.Features.Get<IHttpActivityFeature>()?.Activity;
        span?.SetTag(TelemetryAttributes.TenantId, tenantId.ToString());
        try
        {
            await next(context);
        }
        finally
        {
            if (span is not null && context.User.FindFirst(SgcClaimTypes.UserId)?.Value is { } userId)
            {
                span.SetTag(TelemetryAttributes.UserId, userId);
            }
        }
    }
}
