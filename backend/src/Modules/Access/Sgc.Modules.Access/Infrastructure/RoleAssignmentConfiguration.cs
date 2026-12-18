using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Access.Domain;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// <c>access.role_assignments</c>, tenant-owned: the query filter and row-level security keep each tenant's role assignments to itself (ADR-0005).
/// </summary>
/// <remarks>
/// <para>
/// The principal and the unit belong to the Identity and Organization modules, so no foreign key points to them (ADR-0002): the handler asks
/// their Contracts instead. The role is the module's own: a foreign key keeps a role that an assignment points to, ended ones included.
/// </para>
/// <para>
/// The tenant's roles lock serializes the writes that decide whether two grants overlap (<see cref="RoleWrites.LockRolesAsync"/>). A unique index
/// backs that rule where it needs no range type: two grants with no end always overlap, so among those, one per role, principal and scope.
/// </para>
/// </remarks>
internal sealed class RoleAssignmentConfiguration : IEntityTypeConfiguration<RoleAssignment>
{
    public void Configure(EntityTypeBuilder<RoleAssignment> builder)
    {
        builder.ToTable("role_assignments", table =>
        {
            table.HasCheckConstraint("ck_role_assignments_valid_to_after_valid_from", "valid_to IS NULL OR valid_to >= valid_from");
            table.HasCheckConstraint("ck_role_assignments_sub_units_need_a_unit", "unit_id IS NOT NULL OR NOT include_sub_units");
        });

        builder.HasKey(assignment => assignment.Id);

        // Restrict: a role that an assignment points to is never deleted (task C4). DeleteRole refuses it first, under the roles lock.
        builder.HasOne<Role>().WithMany().HasForeignKey(assignment => assignment.RoleId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(assignment => assignment.PrincipalType).HasConversion<string>().HasMaxLength(16);
        builder.Ignore(assignment => assignment.IsWithdrawn);

        // The list (GET /role-assignments) and each of its filters, in the list's order: the latest start first, then id.
        builder.HasIndex(assignment => new { assignment.TenantId, assignment.RoleId, assignment.ValidFrom, assignment.Id });
        builder.HasIndex(assignment => new { assignment.TenantId, assignment.PrincipalId, assignment.ValidFrom, assignment.Id });
        builder.HasIndex(assignment => new { assignment.TenantId, assignment.UnitId, assignment.ValidFrom, assignment.Id });
        builder.HasIndex(assignment => new { assignment.TenantId, assignment.ValidFrom, assignment.Id });

        // Two grants with no end of the same role, to the same principal, on the same scope: NULLS NOT DISTINCT, so that Tenant scope counts too.
        builder.HasIndex(assignment => new
        {
            assignment.TenantId,
            assignment.RoleId,
            assignment.PrincipalType,
            assignment.PrincipalId,
            assignment.UnitId,
            assignment.IncludeSubUnits,
        })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("valid_to IS NULL")
            .HasDatabaseName("ux_role_assignments_one_open_grant");
    }
}
