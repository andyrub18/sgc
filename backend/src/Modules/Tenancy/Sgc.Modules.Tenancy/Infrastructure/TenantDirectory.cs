using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary>
/// Finds the tenant of a request (ADR-0005). The tenant resolution middleware asks once per request, before the request has a tenant:
/// <c>tenancy.tenants</c> is global, so it needs none.
/// </summary>
internal sealed class TenantDirectory(TenancyDbContext db) : ITenantDirectory
{
    public async ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct) =>
        await db.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Slug == slug && tenant.Status == TenantStatus.Active)
            .Select(tenant => (TenantId?)tenant.Id)
            .SingleOrDefaultAsync(ct);
}
