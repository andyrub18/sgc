using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>Creates the context for <c>dotnet ef migrations</c>, without a database or a tenant.</summary>
internal sealed class OrganizationDesignTimeDbContextFactory : IDesignTimeDbContextFactory<OrganizationDbContext>
{
    public OrganizationDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OrganizationDbContext>().UseModulePostgres("Host=design-time", OrganizationDbContext.Schema).Options, new TenantContext());
}
