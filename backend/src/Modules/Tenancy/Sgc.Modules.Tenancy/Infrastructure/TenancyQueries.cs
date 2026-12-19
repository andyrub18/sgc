using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary>The Tenancy module's answers to other modules (<see cref="ITenancyQueries"/>).</summary>
internal sealed class TenancyQueries(ITenantContext tenantContext, TenancyDbContext db) : ITenancyQueries
{
    public async Task<TenantBranding> GetBrandingAsync(CancellationToken ct)
    {
        // tenancy.tenants is global, with no query filter or row-level security: the scope's tenant is the only thing that picks the row (ADR-0005).
        // It throws without a tenant. A request's tenant is active, since resolution found it, and nothing deletes a tenant, so the row is there.
        var tenantId = tenantContext.TenantId;
        return await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new TenantBranding(tenant.DisplayName, tenant.AccentColor))
            .SingleAsync(ct);
    }

    public async Task<string> GetDefaultLocaleAsync(CancellationToken ct)
    {
        // As above: the scope's tenant alone picks the row.
        var tenantId = tenantContext.TenantId;
        return await db.Tenants.AsNoTracking().Where(tenant => tenant.Id == tenantId).Select(tenant => tenant.DefaultLocale).SingleAsync(ct);
    }

    public async Task<TenantLocales> GetLocalesAsync(CancellationToken ct)
    {
        // As above: the scope's tenant alone picks the row.
        var tenantId = tenantContext.TenantId;
        var locales = await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new { tenant.DefaultLocale, tenant.EnabledLocales })
            .SingleAsync(ct);
        return new TenantLocales(locales.DefaultLocale, [.. locales.EnabledLocales]);
    }
}
