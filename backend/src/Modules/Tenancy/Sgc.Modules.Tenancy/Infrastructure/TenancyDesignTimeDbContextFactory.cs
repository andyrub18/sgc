using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary>Creates the context for <c>dotnet ef migrations</c>, without a database or a tenant.</summary>
internal sealed class TenancyDesignTimeDbContextFactory : IDesignTimeDbContextFactory<TenancyDbContext>
{
    public TenancyDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TenancyDbContext>().UseModulePostgres("Host=design-time", TenancyDbContext.Schema).Options, new TenantContext());
}
