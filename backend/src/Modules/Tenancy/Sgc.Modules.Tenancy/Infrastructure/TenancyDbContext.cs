using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary>The Tenancy module's tables, in the <c>tenancy</c> schema.</summary>
internal sealed class TenancyDbContext(DbContextOptions<TenancyDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "tenancy";

    public DbSet<Tenant> Tenants => Set<Tenant>();
}
