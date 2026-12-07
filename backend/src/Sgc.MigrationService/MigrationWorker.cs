using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.MigrationService;

/// <summary>
/// Brings the database up to date (<see cref="DatabaseMigration"/>), then stops the process so the Host can start
/// (it waits for this one to complete). Adds development data in the Development environment only.
/// </summary>
internal sealed partial class MigrationWorker(
    IServiceProvider services,
    IHostEnvironment environment,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            LogStarting(logger, environment.EnvironmentName);
            await DatabaseMigration.RunAsync(services, seedDevelopmentData: environment.IsDevelopment(), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped before the end: some modules may be migrated and others not, so it isn't a success either.
            LogMigrationCanceled(logger);
            Environment.ExitCode = 1;
        }
        catch (Exception exception)
        {
            LogMigrationFailed(logger, exception);
            Environment.ExitCode = 1; // the Host waits for a successful completion
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrating the database in the {Environment} environment")]
    private static partial void LogStarting(ILogger logger, string environment);

    [LoggerMessage(Level = LogLevel.Error, Message = "The database migration was stopped before it completed")]
    private static partial void LogMigrationCanceled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database migration failed")]
    private static partial void LogMigrationFailed(ILogger logger, Exception exception);
}
