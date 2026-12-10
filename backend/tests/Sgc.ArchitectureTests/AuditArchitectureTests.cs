using System.Reflection;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Features.AppendFact;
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

    [Fact]
    public void AuditFactHandler_HandlesEveryAuditFact_AndNothingElse()
    {
        // Wolverine hands an event only to the handlers it finds: an IAuditFact without its line in AuditFactHandler never reaches the log (ADR-0022).
        // A line for an event that isn't an IAuditFact couldn't append it. MessageHandlerAdaptersTests checks the lines' shape.
        var facts = SgcAssemblies.Paths
            .Select(Assembly.LoadFrom)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IAuditFact).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);
        var handled = typeof(AuditFactHandler)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => method.GetParameters()[0].ParameterType.FullName)
            .Order(StringComparer.Ordinal);

        Assert.NotEmpty(facts);
        Assert.Equal(facts, handled);
    }
}
