using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// Data a module adds to the development tenant, such as its users or its roles (Phase 1 task A2).
/// The Host runs every registered one when it starts, in the Development environment only, inside the tenant that <c>Tenancy:DefaultTenantSlug</c> names.
/// </summary>
/// <remarks>
/// <para>
/// It runs on every start of the Host, so it adds only what's missing. Each one runs in its own scope, whose tenant is set as a request's is:
/// its module's context filters and stamps that tenant, and row-level security applies, since the Host connects as <c>sgc_app</c>.
/// </para>
/// <para>
/// It saves through its module's context, as a request's handler does, and may raise integration events: the outbox publishes them,
/// and the audit log records its audit facts, with no actor and no request origin. It may ask other modules' Contracts, which the Host has.
/// </para>
/// <para>
/// Seeders run in the order of their registration, which is the order of the modules in the Host's <c>Program.cs</c>.
/// Global data, such as the tenant itself, comes from an <see cref="IDevelopmentSeeder"/>, which the migration service runs before the Host starts.
/// </para>
/// </remarks>
public interface IDevelopmentTenantSeeder
{
    /// <summary>Adds the data that's missing in the development tenant.</summary>
    /// <param name="ct">Cancels the seeding: the Host is stopping.</param>
    Task SeedAsync(CancellationToken ct);
}

/// <summary>Registers seeders of the development tenant.</summary>
public static class DevelopmentTenantSeederRegistration
{
    /// <summary>
    /// Registers <typeparamref name="TSeeder"/>, scoped, for the Host to run in the development tenant (<see cref="IDevelopmentTenantSeeder"/>),
    /// and the hosted service that runs the seeders. Call it in the module's <c>Add&lt;Name&gt;Module</c>, never in <c>Add&lt;Name&gt;Persistence</c>:
    /// the migration service connects as a role that bypasses row-level security, so it never runs these (an architecture test checks it).
    /// </summary>
    /// <remarks>
    /// Hosted services start in the order of their registration, and the web server after them all. Modules register after messaging,
    /// so the seeders run once Wolverine has started, and before the Host serves its first request.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    public static IServiceCollection AddDevelopmentTenantSeeder<TSeeder>(this IServiceCollection services)
        where TSeeder : class, IDevelopmentTenantSeeder
    {
        services.TryAddScoped<TSeeder>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDevelopmentTenantSeed, DevelopmentTenantSeed<TSeeder>>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DevelopmentTenantSeeding>());
        return services;
    }
}

/// <summary>One registered seeder of the development tenant, which <see cref="DevelopmentTenantSeeding"/> resolves in a scope of its own.</summary>
internal interface IDevelopmentTenantSeed
{
    /// <summary>The seeder's name, for the log and the span.</summary>
    string Name { get; }

    /// <summary>Resolves the seeder from <paramref name="services"/>, whose tenant is set, and runs it.</summary>
    Task SeedAsync(IServiceProvider services, CancellationToken ct);
}

internal sealed class DevelopmentTenantSeed<TSeeder> : IDevelopmentTenantSeed
    where TSeeder : class, IDevelopmentTenantSeeder
{
    public string Name => typeof(TSeeder).Name;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<TSeeder>().SeedAsync(ct);
}
