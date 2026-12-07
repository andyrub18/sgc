using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Shared.Infrastructure;

/// <summary>Registers the infrastructure that every module relies on.</summary>
public static class SharedInfrastructureExtensions
{
    /// <summary>
    /// Adds the shared services. <see cref="TimeProvider"/> is the only clock: code never reads the system clock directly
    /// (an architecture test enforces it). A clock registered earlier, such as a fake one in tests, is kept.
    /// The scoped tenant context is registered too (ADR-0005).
    /// </summary>
    public static IServiceCollection AddSharedInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        return services.AddTenantContext();
    }
}
