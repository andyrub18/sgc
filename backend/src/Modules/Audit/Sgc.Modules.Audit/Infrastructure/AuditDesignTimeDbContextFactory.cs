using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Audit.Infrastructure;

/// <summary>Creates the context for <c>dotnet ef migrations</c>, without a database or a tenant.</summary>
internal sealed class AuditDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AuditDbContext>().UseModulePostgres("Host=design-time", AuditDbContext.Schema).Options, new TenantContext());
}
