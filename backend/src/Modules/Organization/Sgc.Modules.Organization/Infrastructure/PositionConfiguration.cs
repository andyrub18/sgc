using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// <c>organization.positions</c>, tenant-owned: the query filter and row-level security keep each tenant's positions to itself (ADR-0005).
/// </summary>
/// <remarks>
/// The migration adds what EF Core can't model: the unique index on <c>(tenant_id, lower(code))</c> among active positions.
/// </remarks>
internal sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.ToTable("positions");

        builder.HasKey(position => position.Id);

        // Restrict: nothing deletes a unit or a position, and neither may go while a position points to it.
        builder.HasOne<OrgUnit>().WithMany().HasForeignKey(position => position.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Position>().WithMany().HasForeignKey(position => position.ReportsToId).OnDelete(DeleteBehavior.Restrict);

        // The list of positions (B5) reads a tenant's positions by title, then id, a page at a time: the index gives them in that order.
        builder.HasIndex(position => new { position.TenantId, position.Title, position.Id });

        builder.Property(position => position.Code).HasMaxLength(Position.CodeMaxLength);
        builder.Property(position => position.Title).HasMaxLength(Position.TitleMaxLength);
        builder.Property(position => position.Status).HasConversion<string>();
    }
}
