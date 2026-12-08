using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Sgc.Shared.Infrastructure.Messaging;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Registers the database check of the Host's readiness (<c>/health/ready</c>, C7).</summary>
public static class DatabaseHealthCheckRegistration
{
    /// <summary>The check's name in the health report.</summary>
    public const string Name = "database";

    /// <summary>
    /// Adds a check that connects to the database and finds Wolverine's schema, without which the Host can't publish or handle a message.
    /// It reads no row, so it needs no tenant.
    /// </summary>
    public static IServiceCollection AddDatabaseHealthCheck(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>(Name, timeout: TimeSpan.FromSeconds(5));
        return services;
    }
}

/// <summary>
/// Connects with the Host's own connection string and checks that the <c>wolverine</c> schema exists. A failure to connect throws,
/// which the health check service reports as unhealthy; the response says only "Unhealthy", and the log has the exception.
/// </summary>
/// <remarks>It opens its own connection, unlike module code (backend.md), because it reads no tenant's data: only the catalog.</remarks>
internal sealed class DatabaseHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString(ModuleDbContextRegistration.ConnectionStringName)
            ?? throw new InvalidOperationException($"The connection string '{ModuleDbContextRegistration.ConnectionStringName}' is not configured.");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT to_regnamespace(@schema) IS NOT NULL", connection);
        command.Parameters.AddWithValue("schema", MessagingRegistration.Schema);

        return await command.ExecuteScalarAsync(cancellationToken) is true
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"The {MessagingRegistration.Schema} schema is missing: the migration service hasn't created it.");
    }
}
