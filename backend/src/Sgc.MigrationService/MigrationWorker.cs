using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.MigrationService;

/// <summary>
/// Changes the database schema, then stops the process so the Host can start (it waits for this one to complete).
/// The Host never changes the schema itself. Runs as the role that owns the schemas (<c>sgc_migrator</c>): gives the application role
/// the use of everything it creates (H1), then creates Wolverine's message storage (C5).
/// The module migrations and the development data arrive with Phase 0 task H2.
/// </summary>
internal sealed partial class MigrationWorker(
    IConfiguration configuration,
    ILoggerFactory loggerFactory,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // First: each schema, table and sequence gets the application role's grants when it's created.
            var connectionString = configuration.GetConnectionString(ModuleDbContextRegistration.ConnectionStringName)
                ?? throw new InvalidOperationException($"The connection string '{ModuleDbContextRegistration.ConnectionStringName}' is not configured.");
            await DatabaseRoles.GrantAppRoleAsync(connectionString, stoppingToken);
            LogAppRoleGranted(logger, DatabaseRoles.AppRole);

            await MessagingRegistration.CreateMessageStorageAsync(configuration, loggerFactory, stoppingToken);
            LogMessageStorageReady(logger, MessagingRegistration.Schema);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogMigrationFailed(logger, exception);
            Environment.ExitCode = 1; // the Host waits for a successful completion
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Message storage is ready in schema {Schema}")]
    private static partial void LogMessageStorageReady(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Role {AppRole} can use every schema, table and sequence the migration creates")]
    private static partial void LogAppRoleGranted(ILogger logger, string appRole);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database migration failed")]
    private static partial void LogMigrationFailed(ILogger logger, Exception exception);
}
