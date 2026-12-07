using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary><c>tenancy.tenants</c>, a global table: no tenant owns a tenant, so it has no <c>tenant_id</c> and no row-level security (ADR-0005).</summary>
internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants").IsGlobal();

        builder.HasKey(tenant => tenant.Id);
        builder.HasIndex(tenant => tenant.Slug).IsUnique();

        builder.Property(tenant => tenant.Slug).HasMaxLength(Tenant.SlugMaxLength);
        builder.Property(tenant => tenant.DisplayName).HasMaxLength(Tenant.DisplayNameMaxLength);
        builder.Property(tenant => tenant.AccentColor).HasMaxLength(Tenant.AccentColorLength);
        builder.Property(tenant => tenant.Status).HasConversion<string>();
    }
}
