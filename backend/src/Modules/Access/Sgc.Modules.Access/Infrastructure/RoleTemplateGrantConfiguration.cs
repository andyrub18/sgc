using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Access.Domain;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// <c>access.role_template_grants</c>, tenant-owned: what each template has given each tenant (task C3). The query filter and row-level security
/// keep each tenant's to itself (ADR-0005).
/// </summary>
internal sealed class RoleTemplateGrantConfiguration : IEntityTypeConfiguration<RoleTemplateGrant>
{
    public void Configure(EntityTypeBuilder<RoleTemplateGrant> builder)
    {
        builder.ToTable("role_template_grants");

        builder.HasKey(grant => grant.Id);

        // One grant per template in a tenant: the step reads it under the roles lock, and the index backs it.
        builder.Property(grant => grant.TemplateKey).HasMaxLength(Role.TemplateKeyMaxLength);
        builder.HasIndex(grant => new { grant.TenantId, grant.TemplateKey }).IsUnique();

        // A text[], as a role's permissions are.
        builder.PrimitiveCollection(grant => grant.Permissions);
    }
}
