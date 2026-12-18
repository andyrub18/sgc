using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>The Access module's tables, in the <c>access</c> schema: roles (task C2), what templates gave (C3), role assignments and the authz version (C4).</summary>
/// <remarks>
/// A save whose changes can alter an access decision bumps the tenant's authz version in the same transaction (<see cref="AccessAuthzVersioning"/>),
/// so that no write path can forget it. Such a save needs the caller's transaction, which every write to roles and role assignments has already begun
/// for the roles lock (<see cref="RoleWrites.LockRolesAsync"/>).
/// </remarks>
internal sealed class AccessDbContext : ModuleDbContext
{
    internal const string Schema = "access";

    private readonly ITenantContext _tenantContext;

    public AccessDbContext(DbContextOptions<AccessDbContext> options, ITenantContext tenantContext)
        : base(options, Schema, tenantContext) =>
        _tenantContext = tenantContext;

    /// <summary>The current tenant's roles (C2).</summary>
    public DbSet<Role> Roles => Set<Role>();

    /// <summary>What each template gave the current tenant (C3).</summary>
    public DbSet<RoleTemplateGrant> RoleTemplateGrants => Set<RoleTemplateGrant>();

    /// <summary>The current tenant's role assignments, ended and revoked ones included (C4).</summary>
    public DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

    /// <summary>The current tenant's authz version, one row from its first change that can alter an access decision (C4).</summary>
    public DbSet<AuthzVersion> AuthzVersions => Set<AuthzVersion>();

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The changes can alter an access decision: bumping the authz version needs an asynchronous save.</exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (AccessAuthzVersioning.AreChangedBy(ChangeTracker))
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
        if (AccessAuthzVersioning.AreChangedBy(ChangeTracker))
        {
            // The caller's transaction: its commit makes the change and the new version visible together, and its rollback drops both.
            // Without one, the change would also lack the roles lock that its rules are decided under.
            if (Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(
                    "These changes can alter an access decision, so saving them bumps the authz version in their transaction: begin one first.");
            }

            await this.BumpAuthzVersionAsync(_tenantContext.TenantId, cancellationToken);
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // The authz versions' values (task C4), in the module's schema.
    protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.HasSequence<long>(AccessAuthzVersioning.Sequence);
}
