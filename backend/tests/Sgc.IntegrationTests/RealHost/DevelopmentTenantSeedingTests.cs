using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Infrastructure;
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

    // Phase 1 task D1: Identity's seeder adds the development realm's accounts when the Host starts, keyed by the configured issuer and the realm's
    // fixed ids; and running it again changes nothing, a user it finds included. That it raises nothing is UserTests' (User.CreateActive).
    [Fact]
    public async Task TheDevelopmentUsers_AreSeededAtStart_AndASecondRunChangesNothing()
    {
        await using var host = await HostFactory.StartAsync(roles);

        var seeded = await DevelopmentUsersAsync(host.Database);
        Assert.Equal(DevelopmentUsersSeeder.Accounts.Select(account => account.Subject).Order(), seeded.Select(user => user.Subject).Order());
        Assert.All(seeded, user => Assert.Equal(
            (host.DemoTenantId.Value, "https://keycloak.test/realms/sgc", "Active", (DateTimeOffset?)null),
            (user.TenantId, user.Issuer, user.Status, user.LastSignedInAt)));

        var admin = DevelopmentUsersSeeder.Accounts.Single(account => account.Email == "admin@demo.test");
        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser, $"UPDATE identity.users SET display_name = 'Renamed' WHERE subject = '{admin.Subject}'", Ct);
        await host.TrackAsync(async () =>
        {
            await using var scope = host.CreateScope(host.DemoTenantId);
            await scope.ServiceProvider.GetRequiredService<DevelopmentUsersSeeder>().SeedAsync(Ct);
        });

        var again = await DevelopmentUsersAsync(host.Database);
        Assert.Equal(seeded.Select(user => user.Id).Order(), again.Select(user => user.Id).Order());
        Assert.Equal("Renamed", again.Single(user => user.Subject == admin.Subject).DisplayName);
    }

    // Phase 1 task C3: Access's seeder gives the development tenant its default roles when the Host starts, named in its default language.
    // The step refuses a permission outside the catalog, or one every user holds, so a started Host also shows that the templates' permissions are
    // in the whole catalog of the real Host. What a second run does is DefaultRolesTests'.
    [Fact]
    public async Task TheDefaultRoles_AreSeededAtStart_InTheDevelopmentTenantsLanguage()
    {
        await using var host = await HostFactory.StartAsync(roles);

        var seeded = await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT template_key, name, array_to_string(permissions, ' '), tenant_id FROM access.roles ORDER BY template_key",
            reader => (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetGuid(3)),
            Ct);
        Assert.Equal(
            [
                ("approver", "Approbateur", ""), ("auditor", "Auditeur", "access.roles.read audit.read audit.verify"), ("author", "Auteur", ""),
                ("quality_manager", "Responsable qualité", ""), ("reader", "Lecteur", ""), ("tenant_admin", "Administrateur", ""),
            ],
            seeded.Select(role => (role.Item1, role.Item2, role.Item3)));
        Assert.All(seeded, role => Assert.Equal(host.DemoTenantId.Value, role.Item4));
    }

    // Phase 1 task C7: Access's seeder then gives the development administrator Tenant Admin at Tenant scope, with no end, with its audit fact
    // and no actor. It does so once: a later run gives nothing once an administrator revoked it, as C3 keeps an administrator's removal.
    [Fact]
    public async Task TheDevelopmentAdministrator_GetsTenantAdminAtStart_WithItsFact_AndNeverAgainOnceRevoked()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var admin = DevelopmentUsersSeeder.Accounts.Single(account => account.Email == DevelopmentRolesSeeder.AdministratorEmail);
        var adminId = Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT id FROM identity.users WHERE subject = '{admin.Subject}'", reader => reader.GetGuid(0), Ct));

        var (assignment, templateKey, tenantScope, validTo) = Assert.Single(await AdministratorAssignmentsAsync(host.Database, adminId));
        Assert.Equal(("tenant_admin", true, (DateTimeOffset?)null), (templateKey, tenantScope, validTo));
        var granted = Assert.Single(await RoleAssignmentEntriesAsync(host.Database, assignment, wait: true));
        Assert.Equal(("access.role_assignment.granted", (Guid?)null), granted);

        using var revoke = await host.SendAsync(HttpMethod.Post, $"/api/v1/access/role-assignments/{assignment}/revoke", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        await host.TrackAsync(async () =>
        {
            await using var scope = host.CreateScope(host.DemoTenantId);
            await scope.ServiceProvider.GetRequiredService<DevelopmentRolesSeeder>().SeedAsync(Ct);
        });

        var after = Assert.Single(await AdministratorAssignmentsAsync(host.Database, adminId));
        Assert.Equal(assignment, after.Id);
        Assert.NotNull(after.ValidTo);
        // The only grant the log records is the first run's.
        Assert.Equal(
            [assignment.ToString()],
            await PostgresFixture.QueryAsync(
                host.Database.Superuser,
                "SELECT subject_id FROM audit.entries WHERE action = 'access.role_assignment.granted'",
                reader => reader.GetString(0),
                Ct));
    }

    // Every tenant's users with the development accounts' subjects, read past row-level security.
    private static async Task<List<(Guid Id, Guid TenantId, string Issuer, string Subject, string DisplayName, string Status, DateTimeOffset? LastSignedInAt)>>
        DevelopmentUsersAsync(TestDatabase database)
    {
        var subjects = string.Join(", ", DevelopmentUsersSeeder.Accounts.Select(account => $"'{account.Subject}'"));
        return await PostgresFixture.QueryAsync(
            database.Superuser,
            $"SELECT id, tenant_id, issuer, subject, display_name, status, last_signed_in_at FROM identity.users WHERE subject IN ({subjects})",
            reader => (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.IsDBNull(6) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(6)),
            Ct);
    }

    // The development administrator's role assignments, read past row-level security.
    private static async Task<List<(Guid Id, string TemplateKey, bool TenantScope, DateTimeOffset? ValidTo)>> AdministratorAssignmentsAsync(
        TestDatabase database, Guid adminId) =>
        await PostgresFixture.QueryAsync(
            database.Superuser,
            $"""
             SELECT a.id, r.template_key, a.unit_id IS NULL, a.valid_to
             FROM access.role_assignments a JOIN access.roles r ON r.id = a.role_id
             WHERE a.principal_id = '{adminId}'
             """,
            reader => (reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.IsDBNull(3) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(3)),
            Ct);

    // A role assignment's audit entries, with their actors; with wait, for at most ten seconds until there is one, since a handler appends them.
    private static async Task<List<(string Action, Guid? Actor)>> RoleAssignmentEntriesAsync(TestDatabase database, Guid assignment, bool wait)
    {
        for (var attempt = 0; ; attempt++)
        {
            var entries = await PostgresFixture.QueryAsync(
                database.Superuser,
                $"SELECT action, actor_user_id FROM audit.entries WHERE subject_type = 'role_assignment' AND subject_id = '{assignment}'",
                reader => (reader.GetString(0), reader.IsDBNull(1) ? (Guid?)null : reader.GetGuid(1)),
                Ct);
            if (entries.Count > 0 || !wait || attempt == 99)
            {
                return entries;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }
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
