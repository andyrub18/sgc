using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// Access's authz version in a tenant (ADR-0007; Phase 1 task C4), as Organization's (B6): a counter that a change that can alter an access decision
/// bumps, in the transaction of the change, so that the cache of effective assignments (C5) never outlives it. One row per tenant, from its first
/// such change.
/// </summary>
/// <remarks>Nothing saves it through the change tracker: <see cref="AccessAuthzVersioning.BumpAuthzVersionAsync"/> writes it in one statement.</remarks>
internal sealed class AuthzVersion : ITenantOwned
{
    // For EF Core.
    private AuthzVersion()
    {
    }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>
    /// A value of <see cref="AccessAuthzVersioning.Sequence"/>, greater than every version the tenant had before. The values have gaps: they're shared
    /// by every tenant, and a bump rolled back keeps its value from ever being used.
    /// </summary>
    public long Version { get; private set; }
}

/// <summary><c>access.authz_versions</c>, tenant-owned: the query filter and row-level security keep each tenant's counter to itself (ADR-0005).</summary>
internal sealed class AuthzVersionConfiguration : IEntityTypeConfiguration<AuthzVersion>
{
    public void Configure(EntityTypeBuilder<AuthzVersion> builder)
    {
        builder.ToTable("authz_versions");
        builder.HasKey(version => version.TenantId);
    }
}

/// <summary>What changes Access's authz version, and the statements that bump and read it (Phase 1 task C4).</summary>
internal static class AccessAuthzVersioning
{
    /// <summary>
    /// <c>access.authz_version_seq</c>, where each bump takes its value. A sequence never hands a value out twice, even when the transaction that
    /// took it rolls back, which a counter's <c>+ 1</c> would: a cache filled inside an uncommitted change would otherwise be read after its rollback.
    /// </summary>
    public const string Sequence = "authz_version_seq";

    /// <summary>
    /// Whether the changes <paramref name="tracker"/> holds can alter an access decision: a role assignment added, changed or removed (granted,
    /// its end changed, revoked), and a role whose permissions change, which the cache of effective assignments may hold (C5).
    /// Tenant Admin's permissions are read from the catalog, never stored, so a permission a deployment adds is held at once.
    /// A role created or deleted doesn't count: a new role has no assignment, and a role with one can't be deleted. Names and descriptions don't count.
    /// </summary>
    public static bool AreChangedBy(ChangeTracker tracker) =>
        tracker.Entries().Any(entry => entry switch
        {
            { Entity: RoleAssignment, State: EntityState.Added or EntityState.Modified or EntityState.Deleted } => true,
            { Entity: Role, State: EntityState.Modified } => entry.Property(nameof(Role.Permissions)).IsModified,
            _ => false,
        });

    /// <summary>
    /// Gives the tenant a new version from <see cref="Sequence"/>, in one statement. Run it in the transaction of the change: the row stays locked until
    /// the transaction ends, so the version a reader sees never runs ahead of the change it counts. <c>AccessDbContext</c> runs it when it saves
    /// changes that <see cref="AreChangedBy"/> finds.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security matches it: the statement bypasses EF Core's tenant stamping.</param>
    /// <param name="ct">Cancels the statement.</param>
    public static Task BumpAuthzVersionAsync(this AccessDbContext db, TenantId tenant, CancellationToken ct) =>
        // As Organization's: the update takes its value once it holds the row's lock, so it's greater than the value of the bump it waited for.
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO access.authz_versions (tenant_id, version) VALUES ({tenant.Value}, nextval('access.authz_version_seq'))
            ON CONFLICT (tenant_id) DO UPDATE SET version = nextval('access.authz_version_seq')
            """,
            ct);

    /// <summary>The current tenant's version, 0 before its first change. The query filter and row-level security keep it to the tenant.</summary>
    public static async Task<long> ReadAuthzVersionAsync(this AccessDbContext db, CancellationToken ct) =>
        await db.AuthzVersions.AsNoTracking().Select(row => (long?)row.Version).SingleOrDefaultAsync(ct) ?? 0;
}
