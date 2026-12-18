using System.Net;
using Microsoft.AspNetCore.Authentication.OAuth.Claims;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Permissions through a real sign-in (tasks D4, C7): the development realm's administrator holds Tenant Admin, which Access's development seeder
/// gives them, so what the other accounts lack. Every signed-in user reaching their own account is in <see cref="PreferencesTests"/> and <see cref="UserSignInTests"/>.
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
    public async Task TheSession_KeepsNoRoleOfTheIdentityProvider()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");

        // SGC assigns its roles itself (ADR-0007): a provider's own, such as a customer's realm roles, would decide nothing and fill the cookie.
        Assert.DoesNotContain(host.ReadSessionTicket(admin).Principal.Claims, claim => claim.Type == "roles");
        Assert.Contains("roles", host.OpenIdConnectOptions().ClaimActions.OfType<DeleteClaimAction>().Select(action => action.ClaimType));
    }
}
