using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Identity.Domain;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary><c>identity.users</c>, tenant-owned: the query filter and row-level security keep each tenant's users to itself (ADR-0005).</summary>
internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");

        builder.HasKey(user => user.Id);

        // ADR-0006: a user is found by the provider's (issuer, subject), once per tenant. The same person signing in to two tenants is two users.
        builder.HasIndex(user => new { user.TenantId, user.Issuer, user.Subject }).IsUnique();

        // The users list (Phase 1 task D6) reads a tenant's users by name, then id, a page at a time: the index gives them in that order.
        builder.HasIndex(user => new { user.TenantId, user.DisplayName, user.Id });

        builder.Property(user => user.Issuer).HasMaxLength(User.IssuerMaxLength);
        builder.Property(user => user.Subject).HasMaxLength(User.SubjectMaxLength);
        builder.Property(user => user.Email).HasMaxLength(User.EmailMaxLength);
        builder.Property(user => user.DisplayName).HasMaxLength(User.DisplayNameMaxLength);
        builder.Property(user => user.Status).HasConversion<string>();
    }
}
