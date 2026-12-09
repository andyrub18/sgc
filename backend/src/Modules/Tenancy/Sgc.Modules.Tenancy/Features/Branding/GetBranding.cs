using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Modules.Tenancy.Infrastructure;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Tenancy.Features.Branding;

/// <summary><c>GET /api/v1/tenant/branding</c>: the name and the accent color that the UI shows for the request's tenant.</summary>
internal static class GetBranding
{
    public static RouteGroupBuilder MapGetBranding(this RouteGroupBuilder tenant)
    {
        tenant.MapGet("/branding", HandleAsync)
            .RequirePermission(TenancyPermissions.BrandingRead)
            .WithName("GetTenantBranding")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return tenant;
    }

    private static async Task<Ok<BrandingResponse>> HandleAsync(ITenantContext tenantContext, TenancyDbContext db, CancellationToken ct)
    {
        // tenancy.tenants is global, with no query filter or row-level security: the request's tenant is the only thing that picks the row (ADR-0005).
        // Tenant resolution has just found it, and nothing deletes a tenant, so it's there.
        var tenantId = tenantContext.TenantId;
        return TypedResults.Ok(await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new BrandingResponse(tenant.DisplayName, tenant.AccentColor))
            .SingleAsync(ct));
    }
}

/// <summary>The tenant's branding, as the UI shows it.</summary>
/// <param name="DisplayName">The organization's name: 2 to 80 characters, without spaces around it.</param>
/// <param name="AccentColor">The UI's accent color, lowercase <c>#rrggbb</c>, with readable white or near-black text on it.</param>
internal sealed record BrandingResponse(string DisplayName, string AccentColor)
{
    public static BrandingResponse From(Tenant tenant) => new(tenant.DisplayName, tenant.AccentColor);
}
