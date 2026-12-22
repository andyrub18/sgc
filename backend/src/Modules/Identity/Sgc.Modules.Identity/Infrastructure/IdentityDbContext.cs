using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>The Identity module's tables, in the <c>identity</c> schema.</summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext), IDataProtectionKeyContext
{
    internal const string Schema = "identity";

    /// <summary>
    /// The Data Protection keys (C8, ADR-0006): every instance of the Host and every restart reads the same keys, so a session cookie that one
    /// protected, another can read. Data Protection only reads them and adds new ones.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>The users of the current tenant: invited (Phase 1 task D3), or seeded in Development (D1). A sign-in never creates one (D4).</summary>
    public DbSet<User> Users => Set<User>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // ADR-0020: Data Protection has one key ring for the whole application, which it reads without a tenant.
        // So a session cookie isn't bound to a tenant by its encryption: the user's tenant claim is (Phase 5).
        modelBuilder.Entity<DataProtectionKey>().IsGlobal();
    }
}
