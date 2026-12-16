using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>Creates the context for <c>dotnet ef migrations</c>, without a database or a tenant.</summary>
internal sealed class AccessDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AccessDbContext>
{
    public AccessDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AccessDbContext>().UseModulePostgres("Host=design-time", AccessDbContext.Schema).Options, new TenantContext());
}
