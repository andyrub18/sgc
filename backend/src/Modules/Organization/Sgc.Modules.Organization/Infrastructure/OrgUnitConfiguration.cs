using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// <c>organization.org_units</c>, tenant-owned: the query filter and row-level security keep each tenant's org chart to itself (ADR-0005).
/// </summary>
/// <remarks>
/// The migration adds what EF Core can't model: the unique index on <c>(tenant_id, lower(code))</c> among active units.
/// </remarks>
internal sealed class OrgUnitConfiguration : IEntityTypeConfiguration<OrgUnit>
{
    public void Configure(EntityTypeBuilder<OrgUnit> builder)
    {
        builder.ToTable("org_units");

        builder.HasKey(unit => unit.Id);

        // Restrict: nothing deletes a unit, and a parent must never go while a unit points to it.
        builder.HasOne<OrgUnit>().WithMany().HasForeignKey(unit => unit.ParentId).OnDelete(DeleteBehavior.Restrict);

        // The head is one of the unit's own positions (B3). The structure lock and OrgUnit.SetHead keep it so; the key keeps it a position.
        builder.HasOne<Position>().WithMany().HasForeignKey(unit => unit.HeadPositionId).OnDelete(DeleteBehavior.Restrict);

        // ltree (ADR-0004), through the provider's LTree. GiST serves <@ and @>: a subtree (B5) and the scope of a role assignment (C6) in one query.
        builder.Property(unit => unit.Path)
            .HasConversion(path => new LTree(path.Value), stored => OrgUnitPath.FromStored(stored.ToString()));
        builder.HasIndex(unit => unit.Path).HasMethod("gist");

        builder.Property(unit => unit.Code).HasMaxLength(OrgUnit.CodeMaxLength);
        builder.Property(unit => unit.Name).HasMaxLength(OrgUnit.NameMaxLength);
        builder.Property(unit => unit.Type).HasMaxLength(OrgUnit.TypeMaxLength);
        builder.Property(unit => unit.Status).HasConversion<string>();
    }
}
