using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// <c>access.roles</c>, tenant-owned: the query filter and row-level security keep each tenant's roles to itself (ADR-0005).
/// </summary>
/// <remarks>
/// The migration adds what EF Core can't model: the unique index on <c>(tenant_id, lower(name COLLATE "C"))</c>, which backs the names' rule.
/// </remarks>
internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles");

        builder.HasKey(role => role.Id);

        builder.Property(role => role.Name).HasMaxLength(Role.NameMaxLength);

        // The list's order (GET /roles): the tenant's roles by name, then id, which the keyset cursor follows.
        builder.HasIndex(role => new { role.TenantId, role.Name, role.Id });
        builder.Property(role => role.Description).HasMaxLength(Role.DescriptionMaxLength);

        // A text[]: the names are the catalog's, which lives in code, so there's nothing to join. Task C5 reads them in SQL.
        builder.PrimitiveCollection(role => role.Permissions);

        // One role per template key in a tenant: one Tenant Admin (ADR-0028), and one role for each template that still carries its key (C3).
        builder.Property(role => role.TemplateKey).HasMaxLength(Role.TemplateKeyMaxLength);
        builder.HasIndex(role => new { role.TenantId, role.TemplateKey }).IsUnique().HasFilter("template_key IS NOT NULL");

        // The version that a change of the role gives back (E9, RoleVersions). The roles lock already keeps two writes apart.
        builder.HasXminConcurrencyToken();
    }
}
