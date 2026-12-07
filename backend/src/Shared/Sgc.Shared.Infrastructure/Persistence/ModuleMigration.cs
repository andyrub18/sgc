using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>One module's migrations, registered by <see cref="ModuleDbContextRegistration.AddModuleDbContext{TContext}"/>.</summary>
internal interface IModuleMigration
{
    /// <summary>The module's schema.</summary>
    string Schema { get; }

    /// <summary>Applies the module's pending migrations and returns how many there were.</summary>
    /// <param name="services">A scope's services, which resolve the module's context.</param>
    /// <param name="ct">Cancels the migration.</param>
    Task<int> MigrateAsync(IServiceProvider services, CancellationToken ct);
}

/// <summary>The migrations of <typeparamref name="TContext"/>, which live in the context's assembly.</summary>
internal sealed class ModuleMigration<TContext>(string schema) : IModuleMigration
    where TContext : ModuleDbContext
{
    public string Schema => schema;

    public async Task<int> MigrateAsync(IServiceProvider services, CancellationToken ct)
    {
        var database = services.GetRequiredService<TContext>().Database;
        var pending = (await database.GetPendingMigrationsAsync(ct)).Count();
        await database.MigrateAsync(ct);
        return pending;
    }
}
