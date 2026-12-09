using System.Reflection;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.ArchitectureTests;

/// <summary>Audit rules from ADR-0014 and ADR-0022 that the type system alone doesn't enforce.</summary>
public sealed class AuditArchitectureTests
{
    [Fact]
    public void RequestOrigin_IsTheOnlyRequestOrigin()
    {
        // The audit log records the origin read through IRequestOrigin; another implementation could hand it any address.
        var implementations = SgcAssemblies.Paths
            .Select(Assembly.LoadFrom)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => typeof(IRequestOrigin).IsAssignableFrom(type) && !type.IsInterface)
            .ToList();

        Assert.Equal([typeof(RequestOrigin)], implementations);
    }
}
