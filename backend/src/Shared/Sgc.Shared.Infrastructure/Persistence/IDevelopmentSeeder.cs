using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// Data a module adds to a development database, such as the <c>demo</c> tenant (Phase 0 task E1).
/// The migration service runs every registered seeder after all the migrations, in the Development environment only.
/// </summary>
/// <remarks>
/// <para>
/// A seeder runs on every start of the migration service, so it adds only what's missing. Each one runs in its own scope,
/// as the role that owns the schemas, and without a tenant.
/// </para>
/// <para>
/// It saves entities through its module's context, never raw SQL, so that EF Core's tenant checks apply: without a tenant, it adds rows
/// of global tables only. A tenant's data comes from an <see cref="IDevelopmentTenantSeeder"/>, which the Host runs inside the development tenant.
/// </para>
/// <para>
/// It saves nothing that raises an integration event: the migration service never runs messaging, since its handlers would run as a role
/// that bypasses row-level security. Saving such an aggregate throws, and that is the intended outcome. An <see cref="IDevelopmentTenantSeeder"/> may raise them.
/// </para>
/// </remarks>
public interface IDevelopmentSeeder
{
    /// <summary>Adds the data that's missing.</summary>
    /// <param name="ct">Cancels the seeding.</param>
    Task SeedAsync(CancellationToken ct);
}

/// <summary>Registers development seeders.</summary>
public static class DevelopmentSeederRegistration
{
    /// <summary>Registers <typeparamref name="TSeeder"/>, scoped, for the migration service to run (<see cref="IDevelopmentSeeder"/>).</summary>
    /// <param name="services">The service collection.</param>
    public static IServiceCollection AddDevelopmentSeeder<TSeeder>(this IServiceCollection services)
        where TSeeder : class, IDevelopmentSeeder
    {
        services.TryAddScoped<TSeeder>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDevelopmentSeed, DevelopmentSeed<TSeeder>>());
        return services;
    }
}

/// <summary>One registered seeder, which <see cref="DatabaseMigration"/> resolves in a scope of its own.</summary>
internal interface IDevelopmentSeed
{
    /// <summary>The seeder's name, for the log.</summary>
    string Name { get; }

    /// <summary>Resolves the seeder from <paramref name="services"/> and runs it.</summary>
    Task SeedAsync(IServiceProvider services, CancellationToken ct);
}

internal sealed class DevelopmentSeed<TSeeder> : IDevelopmentSeed
    where TSeeder : class, IDevelopmentSeeder
{
    public string Name => typeof(TSeeder).Name;

    public Task SeedAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<TSeeder>().SeedAsync(ct);
}
