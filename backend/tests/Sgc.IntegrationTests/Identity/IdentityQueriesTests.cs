using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <see cref="IIdentityQueries.FindDisplayNameAsync"/> (task F2b): the name the audit log records beside an actor's id, and
/// <see cref="IIdentityQueries.FindUserAsync"/> (Phase 1 task B4): a user Organization may give a position to, and
/// <see cref="IIdentityQueries.FindUsersByEmailAsync"/> (B8): the people of an import's people file. They read in the tenant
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

        Assert.Equal(new UserSummary(marie.Id, "Marie-Ange Pierre-Louis", UserStatus.Active), await FindUserAsync(demo, demo.TenantId, marie.Id));
        Assert.Equal(new UserSummary(jean.Id, "Jean Pierre", UserStatus.Deactivated), await FindUserAsync(demo, demo.TenantId, jean.Id));
        Assert.Null(await FindUserAsync(demo, acme, marie.Id));
        Assert.Null(await FindUserAsync(demo, demo.TenantId, UserId.New()));
    }

    [Fact]
    public async Task FindUsers_IsTheTenantsUsersAmongTheIds_ByIdInOneQuery_LeavingOutTheOthers()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = User.SignInFirstTime("https://keycloak.test/realms/sgc", "marie", email: null, "Marie-Ange Pierre-Louis", _at);
        var jean = User.SignInFirstTime("https://keycloak.test/realms/sgc", "jean", email: null, "Jean Pierre", _at);
        var rose = User.SignInFirstTime("https://keycloak.test/realms/sgc", "rose", email: null, "Rose Michel", _at);
        await demo.TrackAsync(async () =>
        {
            await using var scope = demo.CreateScope(demo.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.AddRange(marie, jean);
            await identity.SaveChangesAsync(Ct);
        });
        await acme.TrackAsync(async () =>
        {
            await using var scope = acme.CreateScope(acme.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(rose);
            await identity.SaveChangesAsync(Ct);
        });
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{jean.Id}'", Ct);

        await using var scope = demo.CreateScope(demo.TenantId);
        var queries = scope.ServiceProvider.GetRequiredService<IIdentityQueries>();
        var found = await queries.FindUsersAsync([marie.Id, jean.Id, marie.Id, rose.Id, UserId.New()], Ct);

        Assert.Equal(
            [new UserSummary(jean.Id, "Jean Pierre", UserStatus.Deactivated), new UserSummary(marie.Id, "Marie-Ange Pierre-Louis", UserStatus.Active)],
            found.Values.OrderBy(user => user.DisplayName, StringComparer.Ordinal));
        Assert.All(found, pair => Assert.Equal(pair.Key, pair.Value.Id));
        Assert.Empty(await queries.FindUsersAsync([], Ct));
    }

    [Fact]
    public async Task FindUsersByEmail_IsTheTenantsUsersByAddress_WhateverTheCase_WithEveryUserOfAnAddressTwoShare()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = User.SignInFirstTime("https://keycloak.test/realms/sgc", "marie", "Marie.Joseph@Demo.test", "Marie Joseph", _at);
        var jean = User.SignInFirstTime("https://keycloak.test/realms/sgc", "jean", "jean.pierre@demo.test", "Jean Pierre", _at);

        // Jean's old address, which he changed at the identity provider without signing in since, and which Rose has now.
        var jeanBefore = User.SignInFirstTime("https://keycloak.test/realms/sgc", "jean-old", "rose.michel@demo.test", "Jean Pierre", _at);
        var rose = User.SignInFirstTime("https://keycloak.test/realms/sgc", "rose", "rose.michel@demo.test", "Rose Michel", _at);
        var noAddress = User.SignInFirstTime("https://keycloak.test/realms/sgc", "nobody", email: null, "Sans Adresse", _at);
        var elise = User.SignInFirstTime("https://keycloak.test/realms/sgc", "elise", "Élise.Dorval@Demo.test", "Élise Dorval", _at);
        var elsewhere = User.SignInFirstTime("https://keycloak.test/realms/sgc", "paul", "paul.denis@demo.test", "Paul Denis", _at);
        await demo.TrackAsync(async () =>
        {
            await using var scope = demo.CreateScope(demo.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.AddRange(marie, jean, jeanBefore, rose, noAddress, elise);
            await identity.SaveChangesAsync(Ct);
        });
        await acme.TrackAsync(async () =>
        {
            await using var scope = acme.CreateScope(acme.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(elsewhere);
            await identity.SaveChangesAsync(Ct);
        });
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{jean.Id}'", Ct);

        await using var scope = demo.CreateScope(demo.TenantId);
        var queries = scope.ServiceProvider.GetRequiredService<IIdentityQueries>();
        var found = await queries.FindUsersByEmailAsync(
            ["marie.joseph@demo.test", " JEAN.PIERRE@demo.test ", "Rose.Michel@demo.test", "paul.denis@demo.test", "nobody@demo.test", "", "marie.joseph@demo.test"],
            Ct);

        Assert.Equal(3, found.Count);
        Assert.Equal([new UserSummary(marie.Id, "Marie Joseph", UserStatus.Active)], found["marie.joseph@demo.test"]);
        Assert.Equal([new UserSummary(jean.Id, "Jean Pierre", UserStatus.Deactivated)], found["Jean.Pierre@demo.test"]);
        Assert.Equal(new[] { jeanBefore.Id.Value, rose.Id.Value }.Order(), found["ROSE.MICHEL@DEMO.TEST"].Select(user => user.Id.Value));
        Assert.False(found.ContainsKey("paul.denis@demo.test"));
        Assert.Empty(await queries.FindUsersByEmailAsync([], Ct));

        // The case of ASCII letters only, whatever the database's locale, as EmailAddress.Fold: this database's would lower É too.
        Assert.Equal("élise", Assert.Single(await PostgresFixture.QueryAsync(demo.Database.Superuser, "SELECT lower('Élise')", reader => reader.GetString(0), Ct)));
        var elises = await queries.FindUsersByEmailAsync(["Élise.dorval@DEMO.test"], Ct);
        Assert.Equal([new UserSummary(elise.Id, "Élise Dorval", UserStatus.Active)], Assert.Single(elises).Value);
        Assert.True(elises.ContainsKey("ÉLISE.DORVAL@demo.test"));
        Assert.Empty(await queries.FindUsersByEmailAsync(["élise.dorval@demo.test"], Ct));
        Assert.Empty(await queries.FindUsersByEmailAsync(["", "  "], Ct));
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
