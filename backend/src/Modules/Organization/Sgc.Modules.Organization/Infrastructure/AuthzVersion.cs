using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// Organization's authz version in a tenant (ADR-0007; Phase 1 task B6): a counter that a change that can alter an access decision bumps,
/// in the transaction of the change, so that Access's cache of effective assignments never outlives it. One row per tenant, from its first such change.
/// </summary>
/// <remarks>Nothing saves it through the change tracker: <see cref="AuthzVersioning.BumpAuthzVersionAsync"/> writes it in one statement.</remarks>
internal sealed class AuthzVersion : ITenantOwned
{
    // For EF Core.
    private AuthzVersion()
    {
    }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>
    /// A value of <see cref="AuthzVersioning.Sequence"/>, greater than every version the tenant had before. The values have gaps: they're shared by
    /// every tenant, and a bump rolled back keeps its value from ever being used.
    /// </summary>
    public long Version { get; private set; }
}

/// <summary><c>organization.authz_versions</c>, tenant-owned: the query filter and row-level security keep each tenant's counter to itself (ADR-0005).</summary>
internal sealed class AuthzVersionConfiguration : IEntityTypeConfiguration<AuthzVersion>
{
    public void Configure(EntityTypeBuilder<AuthzVersion> builder)
    {
        builder.ToTable("authz_versions");
        builder.HasKey(version => version.TenantId);
    }
}

/// <summary>What changes Organization's authz version, and the statements that bump and read it (Phase 1 task B6).</summary>
internal static class AuthzVersioning
{
    /// <summary>
    /// <c>organization.authz_version_seq</c>, where each bump takes its value. A sequence never hands a value out twice, even when the transaction
    /// that took it rolls back, which a counter's <c>+ 1</c> would: a read inside an uncommitted change sees its version, and if that change rolled back,
    /// the next change would commit the same number, so a cache filled from the read would serve rights that were never committed.
    /// </summary>
    public const string Sequence = "authz_version_seq";

    /// <summary>
    /// Whether the changes <paramref name="tracker"/> holds can alter an access decision: an assignment added, changed or removed (started, ended,
    /// withdrawn), a unit whose path changes (a move: the subtree's other paths change in the same transaction, <see cref="OrgStructure.MoveSubtreeAsync"/>),
    /// and a position that moves to another unit, which changes its holders' unit path in <c>IOrganizationQueries.FindOpenAssignmentsAsync</c>.
    /// A removed unit or position counts too, though nothing removes one. Names, codes, titles, statuses, heads and reporting lines don't count.
    /// </summary>
    public static bool AreChangedBy(ChangeTracker tracker) =>
        tracker.Entries().Any(entry => entry switch
        {
            { Entity: Assignment, State: EntityState.Added or EntityState.Modified or EntityState.Deleted } => true,
            { Entity: OrgUnit, State: EntityState.Deleted } or { Entity: Position, State: EntityState.Deleted } => true,
            { Entity: OrgUnit, State: EntityState.Modified } => entry.Property(nameof(OrgUnit.Path)).IsModified,
            { Entity: Position, State: EntityState.Modified } => entry.Property(nameof(Position.UnitId)).IsModified,
            _ => false,
        });

    /// <summary>
    /// Gives the tenant a new version from <see cref="Sequence"/>, in one statement. Run it in the transaction of the change: the row stays locked until
    /// the transaction ends, so the version a reader sees never runs ahead of the change it counts. <c>OrganizationDbContext</c> runs it when it saves
    /// changes that <see cref="AreChangedBy"/> finds; a statement that changes such data outside the change tracker calls it itself.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security matches it: the statement bypasses EF Core's tenant stamping.</param>
    /// <param name="ct">Cancels the statement.</param>
    public static Task BumpAuthzVersionAsync(this OrganizationDbContext db, TenantId tenant, CancellationToken ct) =>
        // The update takes its value once it holds the row's lock, so it's greater than the value of the bump it waited for, which committed first:
        // a value taken before the lock could be smaller. The insert's value, taken before, is the tenant's first, so any value does.
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO organization.authz_versions (tenant_id, version) VALUES ({tenant.Value}, nextval('organization.authz_version_seq'))
            ON CONFLICT (tenant_id) DO UPDATE SET version = nextval('organization.authz_version_seq')
            """,
            ct);

    /// <summary>The current tenant's version, 0 before its first change. The query filter and row-level security keep it to the tenant.</summary>
    public static async Task<long> ReadAuthzVersionAsync(this OrganizationDbContext db, CancellationToken ct) =>
        await db.AuthzVersions.AsNoTracking().Select(row => (long?)row.Version).SingleOrDefaultAsync(ct) ?? 0;
}
