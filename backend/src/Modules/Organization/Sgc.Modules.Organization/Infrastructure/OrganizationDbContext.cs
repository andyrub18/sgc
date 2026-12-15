using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>The Organization module's tables, in the <c>organization</c> schema.</summary>
/// <remarks>
/// A save whose changes can alter an access decision bumps the tenant's authz version in the same transaction (<see cref="AuthzVersioning"/>; task B6),
/// so that no write path can forget it: the handlers, and the import (B7, B8). Such a save needs the caller's transaction, which every write to
/// the structure has already begun for the structure lock (<see cref="OrgStructure.LockAsync"/>).
/// </remarks>
internal sealed class OrganizationDbContext : ModuleDbContext
{
    internal const string Schema = "organization";

    private readonly ITenantContext _tenantContext;

    public OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, ITenantContext tenantContext)
        : base(options, Schema, tenantContext) =>
        _tenantContext = tenantContext;

    /// <summary>The current tenant's org units (B2).</summary>
    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();

    /// <summary>The current tenant's positions (B3).</summary>
    public DbSet<Position> Positions => Set<Position>();

    /// <summary>The current tenant's assignments (B4).</summary>
    public DbSet<Assignment> Assignments => Set<Assignment>();

    /// <summary>The current tenant's committed imports of the org chart (B7).</summary>
    public DbSet<OrgChartImport> ChartImports => Set<OrgChartImport>();

    /// <summary>The current tenant's authz version, one row from its first change that can alter an access decision (B6).</summary>
    public DbSet<AuthzVersion> AuthzVersions => Set<AuthzVersion>();

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The changes can alter an access decision: bumping the authz version needs an asynchronous save.</exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (AuthzVersioning.AreChangedBy(ChangeTracker))
        {
            throw new InvalidOperationException(
                "These changes can alter an access decision, so saving them bumps the authz version: use SaveChangesAsync, in a transaction.");
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The changes can alter an access decision, and no transaction is open: nothing is saved.</exception>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (AuthzVersioning.AreChangedBy(ChangeTracker))
        {
            // The caller's transaction: its commit makes the change and the new version visible together, and its rollback drops both.
            // Without one, the change would also lack the structure lock that its rules are decided under.
            if (Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(
                    "These changes can alter an access decision, so saving them bumps the authz version in their transaction: begin one first.");
            }

            await this.BumpAuthzVersionAsync(_tenantContext.TenantId, cancellationToken);
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        // A path is a column (OrgUnitConfiguration converts it to ltree), but EF Core first discovers its type as an entity, and drops it only
        // when it finalizes the model: after the tenancy rules, which would refuse it as an entity without a tenant.
        modelBuilder.Ignore<OrgUnitPath>();

        // The authz versions' values (task B6), in the module's schema.
        modelBuilder.HasSequence<long>(AuthzVersioning.Sequence);
    }
}
