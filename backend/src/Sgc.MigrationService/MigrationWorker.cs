using Sgc.Shared.Infrastructure.Messaging;

namespace Sgc.MigrationService;

/// <summary>
/// Changes the database schema, then stops the process so the Host can start (it waits for this one to complete).
/// The Host never changes the schema itself. Creates Wolverine's message storage (C5); the module migrations,
/// the database roles and the development data arrive with Phase 0 task H2.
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

    [LoggerMessage(Level = LogLevel.Critical, Message = "The database migration failed")]
    private static partial void LogMigrationFailed(ILogger logger, Exception exception);
}
