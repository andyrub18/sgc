using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>Task C7: the Host's readiness checks its database, as the Host connects to it: as <c>sgc_app</c>.</summary>
public sealed class DatabaseHealthCheckTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADatabaseTheMigrationServicePrepared_IsHealthy()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using (var migrationService = Services(database.Migrator))
        {
            await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: false, Ct);
        }

        var entry = await CheckAsync(database.App);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
    }

    [Fact]
    public async Task ADatabaseWithoutWolverinesSchema_IsUnhealthy()
    {
        var database = await roles.CreateDatabaseAsync(Ct);

        var entry = await CheckAsync(database.App);

        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.Equal("The wolverine schema is missing: the migration service hasn't created it.", entry.Description);
    }

    [Fact]
    public async Task ADatabaseThatCantBeReached_IsUnhealthy()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        var unreachable = new NpgsqlConnectionStringBuilder(database.App) { Host = "127.0.0.1", Port = 1, Timeout = 2 }.ConnectionString;

        var entry = await CheckAsync(unreachable);

        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.IsType<NpgsqlException>(entry.Exception, exactMatch: false);
    }

    private static async Task<HealthReportEntry> CheckAsync(string connectionString)
    {
        await using var services = Services(connectionString, services => services.AddDatabaseHealthCheck());
        var report = await services.GetRequiredService<HealthCheckService>().CheckHealthAsync(Ct);
        return report.Entries[DatabaseHealthCheckRegistration.Name];
    }

    private static ServiceProvider Services(string connectionString, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)])
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddLogging();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
