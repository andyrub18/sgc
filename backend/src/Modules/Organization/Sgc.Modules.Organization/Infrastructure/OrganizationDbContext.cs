using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>The Organization module's tables, in the <c>organization</c> schema.</summary>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "organization";

    /// <summary>The current tenant's org units (B2).</summary>
    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();

    /// <summary>The current tenant's positions (B3).</summary>
    public DbSet<Position> Positions => Set<Position>();

    /// <summary>The current tenant's assignments (B4).</summary>
    public DbSet<Assignment> Assignments => Set<Assignment>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        // A path is a column (OrgUnitConfiguration converts it to ltree), but EF Core first discovers its type as an entity, and drops it only
        // when it finalizes the model: after the tenancy rules, which would refuse it as an entity without a tenant.
        modelBuilder.Ignore<OrgUnitPath>();
}
