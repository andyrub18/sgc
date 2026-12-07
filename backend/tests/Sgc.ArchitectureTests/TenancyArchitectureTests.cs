using System.Reflection;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.ArchitectureTests;

/// <summary>Tenant isolation rules from ADR-0005 that the type system alone doesn't enforce.</summary>
public sealed class TenancyArchitectureTests
{
    [Fact]
    public void TenantContext_IsTheOnlyTenantContext()
    {
        // Every DbContext reads the tenant through ITenantContext; another implementation could hand them any tenant.
        var implementations = SgcAssemblies.Paths
            .Select(Assembly.LoadFrom)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => typeof(ITenantContext).IsAssignableFrom(type) && !type.IsInterface)
            .ToList();

        Assert.Equal([typeof(TenantContext)], implementations);
    }
}
