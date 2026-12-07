namespace Sgc.MigrationService;

/// <summary>
/// Runs the database migrations, then stops the process so the Host can start (it waits for this one to complete).
/// The migrations themselves arrive with Phase 0 task H2.
/// </summary>
internal sealed partial class MigrationWorker(IHostApplicationLifetime lifetime, ILogger<MigrationWorker> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogNothingToMigrate(logger);
        lifetime.StopApplication();
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No migrations to apply yet")]
    private static partial void LogNothingToMigrate(ILogger logger);
}
