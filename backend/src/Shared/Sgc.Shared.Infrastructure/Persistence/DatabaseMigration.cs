using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Telemetry;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// What the migration service does to the database (Phase 0 tasks H1 and H2), as the role that owns the schemas (<c>sgc_migrator</c>).
/// The Host never changes the schema: it waits for the migration service to complete.
/// </summary>
public static partial class DatabaseMigration
{
    /// <summary>
    /// Brings the database up to date, in this order. Running it again changes nothing that's already done.
    /// <list type="number">
    /// <item>Gives the application role the use of everything created from now on (<see cref="DatabaseRoles"/>).</item>
    /// <item>Creates or updates Wolverine's message storage (<see cref="MessagingRegistration.CreateMessageStorageAsync"/>).</item>
    /// <item>Applies the migrations of each module, in the order the modules registered their contexts
    /// (<see cref="ModuleDbContextRegistration.AddModuleDbContext{TContext}"/>). Modules never use each other's tables.</item>
    /// <item>Takes the application role's rights away on the migration history tables, even when a module's migration failed.</item>
    /// <item>With <paramref name="seedDevelopmentData"/>, runs every <see cref="IDevelopmentSeeder"/>, each in a scope of its own.</item>
    /// </list>
    /// </summary>
    /// <param name="services">The migration service's services: configuration with <c>ConnectionStrings:sgc</c>, logging, and the modules.</param>
    /// <param name="seedDevelopmentData">Whether to add development data: true in the Development environment only.</param>
    /// <param name="ct">Cancels the migration. Each step runs in its own transaction.</param>
    public static async Task RunAsync(IServiceProvider services, bool seedDevelopmentData, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);

        // One span for the whole run, so that its queries are recorded (C7).
        using var span = SgcTelemetry.Source.StartActivity("Migrate the database");

        var configuration = services.GetRequiredService<IConfiguration>();
        var loggerFactory = services.GetRequiredService<ILoggerFactory>();
        var logger = loggerFactory.CreateLogger(typeof(DatabaseMigration));
        var connectionString = configuration.GetConnectionString(ModuleDbContextRegistration.ConnectionStringName)
            ?? throw new InvalidOperationException($"The connection string '{ModuleDbContextRegistration.ConnectionStringName}' is not configured.");

        // First: each schema, table and sequence gets the application role's rights when it's created.
        await DatabaseRoles.GrantAppRoleAsync(connectionString, ct);
        LogAppRoleGranted(logger, DatabaseRoles.AppRole);

        await MessagingRegistration.CreateMessageStorageAsync(configuration, loggerFactory, ct);
        LogMessageStorageReady(logger, MessagingRegistration.Schema);

        try
        {
            foreach (var module in services.GetServices<IModuleMigration>())
            {
                await using var scope = services.CreateAsyncScope();
                var applied = await module.MigrateAsync(scope.ServiceProvider, ct);
                LogModuleMigrated(logger, module.Schema, applied);
            }
        }
        finally
        {
            // Even when a module failed or the run was stopped: EF Core commits a module's history table before its migrations,
            // and the application role must never write one. Not cancellable, so that a stopped run still does it.
            await DatabaseRoles.RevokeAppRoleOnMigrationsHistoryAsync(connectionString, CancellationToken.None);
        }

        if (!seedDevelopmentData)
        {
            return;
        }

        // A scope per seeder: seeders share no tenant and no change tracker.
        foreach (var seed in services.GetServices<IDevelopmentSeed>())
        {
            await using var scope = services.CreateAsyncScope();
            await seed.SeedAsync(scope.ServiceProvider, ct);
            LogSeeded(logger, seed.Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Role {AppRole} can use every schema, table and sequence the migration creates")]
    private static partial void LogAppRoleGranted(ILogger logger, string appRole);

    [LoggerMessage(Level = LogLevel.Information, Message = "Message storage is ready in schema {Schema}")]
    private static partial void LogMessageStorageReady(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema {Schema} is up to date ({Applied} migrations applied)")]
    private static partial void LogModuleMigrated(ILogger logger, string schema, int applied);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development data added by {Seeder}")]
    private static partial void LogSeeded(ILogger logger, string seeder);
}
