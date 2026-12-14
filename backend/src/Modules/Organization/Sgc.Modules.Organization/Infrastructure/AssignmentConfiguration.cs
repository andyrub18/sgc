using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// <c>organization.assignments</c>, tenant-owned: the query filter and row-level security keep each tenant's assignments to itself (ADR-0005).
/// </summary>
/// <remarks>
/// <para>The user belongs to the Identity module, so no foreign key points to them (ADR-0002): the handler asks <c>IIdentityQueries</c> instead.</para>
/// <para>
/// The structure lock serializes the writes that decide whether two assignments overlap (<see cref="OrgStructure.LockAsync"/>).
/// A constraint on overlapping periods would need the <c>btree_gist</c> extension, beyond the four of ADR-0004. The migration adds what needs none:
/// two assignments with no end always overlap, so two deferred exclusion constraints keep, among those, one primary assignment per user and
/// one assignment per user and position. They back the rules, as a unique index backs a unique code.
/// </para>
/// </remarks>
internal sealed class AssignmentConfiguration : IEntityTypeConfiguration<Assignment>
{
    public void Configure(EntityTypeBuilder<Assignment> builder)
    {
        builder.ToTable("assignments", table =>
            table.HasCheckConstraint("ck_assignments_ends_after_start", "ends_at IS NULL OR ends_at >= starts_at"));

        builder.HasKey(assignment => assignment.Id);

        // Restrict: nothing deletes a position, and it must never go while an assignment points to it.
        builder.HasOne<Position>().WithMany().HasForeignKey(assignment => assignment.PositionId).OnDelete(DeleteBehavior.Restrict);

        // A user's assignments: the rules of a new one (B4), and the queries of other modules (B6).
        builder.HasIndex(assignment => new { assignment.TenantId, assignment.UserId });

        builder.Property(assignment => assignment.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Ignore(assignment => assignment.IsWithdrawn);
    }
}
