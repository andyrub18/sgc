using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>
/// Sets the request's tenant once, before authentication (ADR-0005). A request for an unknown tenant gets 404.
/// </summary>
internal sealed partial class TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
{
    public async Task InvokeAsync(
        HttpContext context,
        ITenantResolutionStrategy strategy,
        ITenantDirectory directory,
        TenantContext tenantContext)
    {
        var slug = strategy.ResolveSlug(context);
        var tenantId = slug is null ? null : await directory.FindBySlugAsync(slug, context.RequestAborted);
        if (tenantId is null)
        {
            LogUnknownTenant(logger, slug);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        tenantContext.Set(tenantId.Value);
        await next(context);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No active tenant for slug {Slug}")]
    private static partial void LogUnknownTenant(ILogger logger, string? slug);
}
