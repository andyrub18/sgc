using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>
/// The Host connects as <c>sgc_app</c> only (task H3): the check it runs at startup accepts that role, as the init scripts create it,
/// and refuses any connection that row-level security might not apply to.
/// </summary>
public sealed class AppRoleCheckTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAppRole_PassesTheCheck_InADatabaseTheMigratorBuilt()
    {
        var database = await MigratedDatabaseAsync();

        Assert.Equal(["sgc_app"], await PostgresFixture.QueryAsync(database.App, "SELECT current_user::text", reader => reader.GetString(0), Ct));
        Assert.Empty(await DatabaseRoles.FindAppRoleProblemsAsync(database.App, Ct));
    }

    [Fact]
    public async Task TheMigrator_FailsTheCheck()
    {
        var database = await MigratedDatabaseAsync();

        var problems = await DatabaseRoles.FindAppRoleProblemsAsync(database.Migrator, Ct);

        Assert.Collection(
            problems,
            problem => Assert.Equal("it is connected as sgc_migrator, not sgc_app", problem),
            problem => Assert.Equal("sgc_migrator skips row-level security as, or through, sgc_migrator (superuser or BYPASSRLS)", problem),
            problem => Assert.StartsWith("sgc_migrator owns ", problem, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASuperuser_FailsTheCheck()
    {
        var database = await roles.CreateDatabaseAsync(Ct);

        var problems = await DatabaseRoles.FindAppRoleProblemsAsync(database.Superuser, Ct);

        // A superuser is a member of every role, so the second problem lists sgc_migrator too.
        Assert.Collection(
            problems,
            problem => Assert.Equal("it is connected as postgres, not sgc_app", problem),
            problem => Assert.StartsWith("postgres skips row-level security as, or through, postgres", problem, StringComparison.Ordinal),
            problem => Assert.StartsWith("postgres owns ", problem, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAppRoleThatOwnsATable_FailsTheCheck()
    {
        // An owner can turn row-level security off on its table, or drop its policy.
        var database = await roles.CreateDatabaseAsync(Ct);
        await PostgresFixture.ExecuteAsync(database.Superuser, "CREATE TABLE public.stray (id int); ALTER TABLE public.stray OWNER TO sgc_app", Ct);

        Assert.Equal(
            ["sgc_app owns 1 schemas, tables or other objects, directly or through a role it belongs to"],
            await DatabaseRoles.FindAppRoleProblemsAsync(database.App, Ct));
    }

    [Fact]
    public async Task AnAppRoleThatCanBecomeTheMigrator_FailsTheCheck()
    {
        var database = await MigratedDatabaseAsync();

        // Roles belong to the whole container: take the membership back, whatever happens.
        await PostgresFixture.ExecuteAsync(database.Superuser, "GRANT sgc_migrator TO sgc_app", Ct);
        try
        {
            var problems = await DatabaseRoles.FindAppRoleProblemsAsync(database.App, Ct);

            Assert.Collection(
                problems,
                problem => Assert.Equal("sgc_app skips row-level security as, or through, sgc_migrator (superuser or BYPASSRLS)", problem),
                problem => Assert.StartsWith("sgc_app owns ", problem, StringComparison.Ordinal));
        }
        finally
        {
            await PostgresFixture.ExecuteAsync(database.Superuser, "REVOKE sgc_migrator FROM sgc_app", CancellationToken.None);
        }
    }

    [Fact]
    public async Task AHost_StartsOnlyAsTheAppRole_AndChecksBeforeAnyOtherServiceStarts()
    {
        var database = await MigratedDatabaseAsync();

        var refused = new StartProbe();
        using (var host = HostWithCheck(database.Migrator, refused))
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
            Assert.Contains("it is connected as sgc_migrator, not sgc_app", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Password", failure.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(refused.Started); // Wolverine and the web server would not have started either

        var accepted = new StartProbe();
        using (var host = HostWithCheck(database.App, accepted))
        {
            await host.StartAsync(Ct);
            Assert.True(accepted.Started);
            await host.StopAsync(Ct);
        }
    }

    // A database as the migration service leaves it: default privileges for sgc_app, then a schema and a table owned by sgc_migrator.
    private async Task<TestDatabase> MigratedDatabaseAsync()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        await PostgresFixture.ExecuteAsync(database.Migrator, "CREATE SCHEMA shelf; CREATE TABLE shelf.items (id int PRIMARY KEY)", Ct);
        return database;
    }

    private static IHost HostWithCheck(string connectionString, StartProbe probe)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)]);
        // The probe registers first, as the web server does in the Host: the check must still run before it starts.
        builder.Services.AddLogging().AddSingleton(probe).AddHostedService<StartProbeService>().AddAppRoleCheck();
        return builder.Build();
    }

    /// <summary>Whether a hosted service registered before the check started.</summary>
    internal sealed class StartProbe
    {
        public bool Started { get; set; }
    }

    internal sealed class StartProbeService(StartProbe probe) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            probe.Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
