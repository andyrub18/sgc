using System.Net;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The Phase 0 permissions through a real sign-in (task D4): Keycloak's <c>roles</c> claim reaches the session, and <c>sgc-admin</c> holds what readers lack.
/// Every signed-in user reaching their own account is in <see cref="PreferencesTests"/> and <see cref="UserSignInTests"/>.
/// </summary>
[Collection(WithKeycloak.Name)]
public sealed class PermissionTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAdmin_HoldsAPermission_ThatOtherUsersLack()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        using var author = host.Browser();
        await SignInAsync(author, "author@demo.test");

        using var allowed = await admin.SendAsync(SpaRequest(admin, HttpMethod.Get, "/api/v1/probe/managed"), Ct);
        using var refused = await author.SendAsync(SpaRequest(author, HttpMethod.Get, "/api/v1/probe/managed"), Ct);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var problem = await ReadProblemAsync(refused, 403);
        Assert.Equal("authorization.permission_missing", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task TheSessionKeepsTheAdminRole_AsItsRoleClaim()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");

        var principal = host.ReadSessionTicket(admin).Principal;

        Assert.True(principal.IsInRole("sgc-admin"));
        Assert.Contains(principal.FindAll("roles"), claim => claim.Value == "sgc-admin");
    }
}
