using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// Phase 1 task A2 on the real Host: a seeder of the development tenant saves a tenant-owned row in that tenant, the integration event it raises
/// goes through the outbox to the audit log, and row-level security hides the row from another tenant.
/// <c>DevelopmentTenantSeedingTests</c> (Sgc.Shared.Tests) tests when the seeders run, in which order, and what stops the Host.
/// </summary>
public sealed class DevelopmentTenantSeedingTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASeeder_SavesARowOfTheDevelopmentTenant_AndItsAuditFact_AndAnotherTenantDoesntSeeTheRow()
    {
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions
        {
            ConfigureServices = services => services.AddDevelopmentTenantSeeder<FirstUserSeeder>(),
        });

        var (userId, tenantId) = Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT id, tenant_id FROM identity.users WHERE subject = '{FirstUserSeeder.Subject}'",
            reader => (reader.GetGuid(0), reader.GetGuid(1)),
            Ct));
        Assert.Equal(host.DemoTenantId.Value, tenantId);

        // The audit module's handler appended the fact, in the seeder's tenant, once the outbox handed it over: no request, so no origin.
        var entry = await AuditEntryAsync(host.Database, userId);
        Assert.Equal((host.DemoTenantId.Value, "identity.user.signed_in", (string?)null), entry);

        // Row-level security, as the Host's role reads: the row is the demo tenant's, and another tenant doesn't see it.
        Assert.Equal(1, await CountSeededUsersAsync(host.Database, host.DemoTenantId));
        Assert.Equal(0, await CountSeededUsersAsync(host.Database, TenantId.New()));
    }

    // The fact is appended by a handler, after the Host has started: wait for it, for at most ten seconds.
    private static async Task<(Guid TenantId, string Action, string? Ip)> AuditEntryAsync(TestDatabase database, Guid userId)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var entries = await PostgresFixture.QueryAsync(
                database.Superuser,
                $"SELECT tenant_id, action, ip FROM audit.entries WHERE subject_type = 'user' AND subject_id = '{userId}'",
                reader => (reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetValue(2).ToString()),
                Ct);
            if (entries.Count > 0)
            {
                return Assert.Single(entries);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }

        throw new TimeoutException($"No audit entry for the user {userId} after ten seconds.");
    }

    // As the connections EF Core opens set it (TenantRlsConnectionInterceptor), here from the connection string.
    private static async Task<long> CountSeededUsersAsync(TestDatabase database, TenantId tenant)
    {
        var connection = new NpgsqlConnectionStringBuilder(database.App) { Options = $"-c app.tenant_id={tenant}" };
        return Assert.Single(await PostgresFixture.QueryAsync(
            connection.ConnectionString,
            $"SELECT count(*) FROM identity.users WHERE subject = '{FirstUserSeeder.Subject}'",
            reader => reader.GetInt64(0),
            Ct));
    }

    /// <summary>Adds a user to the development tenant once, through a domain method that raises an audited event (<c>UserSignedIn</c>).</summary>
    private sealed class FirstUserSeeder(IdentityDbContext db, TimeProvider clock) : IDevelopmentTenantSeeder
    {
        public const string Subject = "seeded-first-user";

        public async Task SeedAsync(CancellationToken ct)
        {
            if (await db.Users.AnyAsync(user => user.Subject == Subject, ct))
            {
                return;
            }

            db.Users.Add(User.SignInFirstTime("https://keycloak.test/realms/sgc", Subject, "seeded@demo.test", "Seeded User", clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
        }
    }
}
