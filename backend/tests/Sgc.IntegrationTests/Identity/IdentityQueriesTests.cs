using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <see cref="IIdentityQueries.FindDisplayNameAsync"/> (task F2b): the name the audit log records beside an actor's id, and
/// <see cref="IIdentityQueries.FindUserAsync"/> (Phase 1 task B4): a user Organization may give a position to. Both read in the tenant
/// of the caller's scope, so another tenant's user is missing (ADR-0005).
/// </summary>
public sealed class IdentityQueriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static readonly DateTimeOffset _at = new(2026, 12, 9, 9, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindDisplayName_IsTheUsersName_InTheirTenantOnly()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        TenantId acme;
        await using (var acmeHost = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" }))
        {
            acme = acmeHost.TenantId; // the Host adds the tenant
        }

        var user = User.SignInFirstTime("https://keycloak.test/realms/sgc", "marie", email: null, "Marie-Ange Pierre-Louis", _at);
        await demo.TrackAsync(async () =>
        {
            await using var scope = demo.CreateScope(demo.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(user);
            await identity.SaveChangesAsync(Ct);
        });

        Assert.Equal("Marie-Ange Pierre-Louis", await FindDisplayNameAsync(demo, demo.TenantId, user.Id));
        Assert.Null(await FindDisplayNameAsync(demo, acme, user.Id));
        Assert.Null(await FindDisplayNameAsync(demo, demo.TenantId, UserId.New()));
    }

    [Fact]
    public async Task FindUser_IsTheUserWithTheirNameAndWhetherTheyreDeactivated_InTheirTenantOnly()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        TenantId acme;
        await using (var acmeHost = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" }))
        {
            acme = acmeHost.TenantId;
        }

        var marie = User.SignInFirstTime("https://keycloak.test/realms/sgc", "marie", email: null, "Marie-Ange Pierre-Louis", _at);
        var jean = User.SignInFirstTime("https://keycloak.test/realms/sgc", "jean", email: null, "Jean Pierre", _at);
        await demo.TrackAsync(async () =>
        {
            await using var scope = demo.CreateScope(demo.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.AddRange(marie, jean);
            await identity.SaveChangesAsync(Ct);
        });

        // Nothing deactivates a user yet (task D5).
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{jean.Id}'", Ct);

        Assert.Equal(new UserSummary(marie.Id, "Marie-Ange Pierre-Louis", IsDeactivated: false), await FindUserAsync(demo, demo.TenantId, marie.Id));
        Assert.Equal(new UserSummary(jean.Id, "Jean Pierre", IsDeactivated: true), await FindUserAsync(demo, demo.TenantId, jean.Id));
        Assert.Null(await FindUserAsync(demo, acme, marie.Id));
        Assert.Null(await FindUserAsync(demo, demo.TenantId, UserId.New()));
    }

    private static async Task<UserSummary?> FindUserAsync(ApiHost host, TenantId tenant, UserId user)
    {
        await using var scope = host.CreateScope(tenant);
        return await scope.ServiceProvider.GetRequiredService<IIdentityQueries>().FindUserAsync(user, Ct);
    }

    private static async Task<string?> FindDisplayNameAsync(ApiHost host, TenantId tenant, UserId user)
    {
        await using var scope = host.CreateScope(tenant);
        return await scope.ServiceProvider.GetRequiredService<IIdentityQueries>().FindDisplayNameAsync(user, Ct);
    }
}
