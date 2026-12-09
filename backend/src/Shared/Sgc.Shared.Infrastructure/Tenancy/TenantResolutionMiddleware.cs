using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Telemetry;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>
/// Sets the request's tenant once, before authentication (ADR-0005). A request for an unknown tenant gets a 404 problem.
/// It also records the request's origin (<see cref="RequestOrigin"/>, ADR-0022), first, so that a request refused here has one too,
/// and ties the request's telemetry to the tenant and the user (<see cref="RequestTelemetry"/>, C7).
/// </summary>
internal sealed partial class TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
{
    internal static readonly Error TenantNotFound = Error.NotFound("tenancy.tenant.not_found", "No active tenant matches this request.");

    public async Task InvokeAsync(
        HttpContext context,
        ITenantResolutionStrategy strategy,
        ITenantDirectory directory,
        TenantContext tenantContext,
        RequestOrigin origin)
    {
        origin.Capture(context);

        var slug = strategy.ResolveSlug(context);
        var tenantId = slug is null ? null : await directory.FindBySlugAsync(slug, context.RequestAborted);
        if (tenantId is null)
        {
            LogUnknownTenant(logger, slug);
            await TenantNotFound.ToProblem().ExecuteAsync(context);
            return;
        }

        tenantContext.Set(tenantId.Value);
        await RequestTelemetry.TrackAsync(context, tenantId.Value, next);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No active tenant for slug {Slug}")]
    private static partial void LogUnknownTenant(ILogger logger, string? slug);
}
