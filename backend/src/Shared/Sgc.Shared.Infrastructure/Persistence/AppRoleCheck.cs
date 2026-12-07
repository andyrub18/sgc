using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Registers the check that the Host's database connection is the application role's.</summary>
public static class AppRoleCheckRegistration
{
    /// <summary>
    /// Refuses to start the host unless <c>ConnectionStrings:sgc</c> connects as <see cref="DatabaseRoles.AppRole"/>,
    /// which owns nothing and is always subject to row-level security (ADR-0005, Phase 0 task H3).
    /// The check runs before any hosted service starts, Wolverine and the web server included. Only the Host calls this:
    /// the migration service connects as the role that owns the schemas.
    /// </summary>
    /// <param name="services">The service collection.</param>
    public static IServiceCollection AddAppRoleCheck(this IServiceCollection services) => services.AddHostedService<AppRoleCheck>();
}

/// <summary>Checks the database role while the host is starting, before any hosted service's <c>StartAsync</c>.</summary>
internal sealed partial class AppRoleCheck(IConfiguration configuration, ILogger<AppRoleCheck> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString(ModuleDbContextRegistration.ConnectionStringName)
            ?? throw new InvalidOperationException($"The connection string '{ModuleDbContextRegistration.ConnectionStringName}' is not configured.");

        var problems = await DatabaseRoles.FindAppRoleProblemsAsync(connectionString, cancellationToken);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The Host connects to the database as {DatabaseRoles.AppRole} only, which owns nothing and is always subject to row-level security (ADR-0005), "
                + $"but {string.Join("; ", problems)}. Check ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}.");
        }

        LogAppRoleChecked(logger, DatabaseRoles.AppRole);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "The database connection is {AppRole}'s: it owns nothing, and row-level security applies to it")]
    private static partial void LogAppRoleChecked(ILogger logger, string appRole);
}
