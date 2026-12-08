using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Task C8 (ADR-0006): the Data Protection keys, which protect the session cookie, live in <c>identity.data_protection_keys</c>,
/// so that every instance of the Host, and the Host after a restart, reads the same keys.
/// </summary>
public sealed class DataProtectionKeysTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ADR-0020: the Host reads keys and adds new ones, but can't change or erase an existing key. Reading alone would let it forge cookies,
    // so this protects the keys' history, not their secrecy.
    [Fact]
    public async Task Migration_CreatesAGlobalKeyTable_ThatTheAppRoleReadsAndAddsTo_ButCantChangeOrEraseAnExistingKey()
    {
        var database = await MigratedDatabaseAsync();

        Assert.Equal(
            [false],
            await PostgresFixture.QueryAsync(
                database.Superuser, "SELECT relrowsecurity FROM pg_class WHERE oid = 'identity.data_protection_keys'::regclass", reader => reader.GetBoolean(0), Ct));

        await PostgresFixture.ExecuteAsync(database.App, "INSERT INTO identity.data_protection_keys (friendly_name, xml) VALUES ('key', '<key />')", Ct);
        Assert.Equal(
            [1L],
            await PostgresFixture.QueryAsync(database.App, "SELECT count(*) FROM identity.data_protection_keys", reader => reader.GetInt64(0), Ct));

        foreach (var sql in (string[])["UPDATE identity.data_protection_keys SET xml = '<changed />'", "DELETE FROM identity.data_protection_keys"])
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(database.App, sql, Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    // Two instances deployed in different folders: Data Protection would otherwise isolate each folder's protected data from the others'.
    [Fact]
    public async Task WhatOneInstanceProtects_AnotherReads_WithTheSameKeyFromTheDatabase()
    {
        var database = await MigratedDatabaseAsync();

        string cookie;
        await using (var first = HostServices(database, "/srv/sgc-a"))
        {
            cookie = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Protect("user 42");
        }

        await using var second = HostServices(database, "/srv/sgc-b");

        Assert.Equal("user 42", second.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Unprotect(cookie));
        Assert.Equal(
            [1L],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT count(*) FROM identity.data_protection_keys", reader => reader.GetInt64(0), Ct));
    }

    // ADR-0020: after a leak, the remedy is to revoke every key. Revocations are new rows, so the Host can still do it.
    [Fact]
    public async Task RevokingEveryKey_WorksAsTheAppRole_AndANewKeyTakesOver()
    {
        var database = await MigratedDatabaseAsync();

        string cookie;
        await using (var first = HostServices(database, "/srv/sgc"))
        {
            cookie = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("session").Protect("user 42");
            first.GetRequiredService<IKeyManager>().RevokeAllKeys(DateTimeOffset.UtcNow, "The key ring leaked.");
        }

        await using var second = HostServices(database, "/srv/sgc");
        var protector = second.GetRequiredService<IDataProtectionProvider>().CreateProtector("session");

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(cookie));
        Assert.Equal("user 43", protector.Unprotect(protector.Protect("user 43")));
    }

    private async Task<TestDatabase> MigratedDatabaseAsync()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var migrationService = Services(database.Migrator, (services, configuration) => services.AddIdentityPersistence(configuration));
        await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: false, Ct);
        return database;
    }

    // The Host's view of the module, as sgc_app: each provider stands for an instance of the Host, or the Host after a restart.
    // The module's authorization services need routing, which a web host always has.
    private static ServiceProvider HostServices(TestDatabase database, string contentRoot) =>
        Services(database.App, (services, configuration) => services
            .AddSingleton<IHostEnvironment>(new Deployment(contentRoot))
            .AddRouting()
            .AddIdentityModule(configuration));

    private static ServiceProvider Services(string connectionString, Action<IServiceCollection, IConfiguration> configure)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)])
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddLogging();
        configure(services, configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private sealed class Deployment(string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Sgc.Host";

        public string ContentRootPath { get; set; } = contentRoot;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
