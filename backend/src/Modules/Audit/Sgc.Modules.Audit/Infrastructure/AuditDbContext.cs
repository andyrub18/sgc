using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Audit.Infrastructure;

/// <summary>The Audit module's table, in the <c>audit</c> schema.</summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "audit";

    /// <summary>The current tenant's audit log (ADR-0014), which the module only appends to and reads.</summary>
    public DbSet<AuditEntry> Entries => Set<AuditEntry>();
}
