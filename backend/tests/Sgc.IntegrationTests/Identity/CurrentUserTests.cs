using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Tenancy.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <c>GET /bff/user</c>'s summary for the SPA's shell (task D5, ADR-0006): besides the user's record (<see cref="UserSignInTests"/>), the request's tenant's
/// branding and the permissions the user holds. Both are worked out on each request, never kept in the session.
/// </summary>
[Collection(WithKeycloak.Name)]
public sealed class CurrentUserTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Permissions_AreTheCatalogsPermissionsTheUserHolds_InOrdinalOrder()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak);
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        using var author = host.Browser();
        await SignInAsync(author, "author@demo.test");

        // The admin holds Tenant Admin (Access's development seeder, C7), so the Host's whole catalog, the probe's permission included;
        // another user, with no role, the EveryUser ones (ADR-0028): not audit.read, which is the Auditor's (ADR-0007), but their own account (D4)
        // and the users' lookup (Phase 1 task D6).
        Assert.Equal(host.Catalog().Names.Order(StringComparer.Ordinal), Permissions(await CurrentUserAsync(admin)));
        Assert.Contains(BffHost.ProbeManagePermission, host.Catalog().Names);
        Assert.Equal(
            [IdentityPermissions.ManageOwnAccount, IdentityPermissions.LookUpUsers, OrganizationPermissions.Read, TenancyPermissions.BrandingRead],
            Permissions(await CurrentUserAsync(author)));

        // Nothing of the summary goes into the session: its claims are the ones sign-in puts there.
        Assert.DoesNotContain(host.ReadSessionTicket(admin).Principal.Claims, claim => claim.Value.Contains(TenancyPermissions.BrandingRead, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tenant_IsTheRequestsTenantsBranding_AsItIsNow()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak);
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        Assert.Equal(("Organisation démo", "#1d4ed8"), Tenant(await CurrentUserAsync(browser)));

        // A change made elsewhere (another instance of the Host, an administrator's PUT) shows on the next call, in the same session.
        await host.SetBrandingAsync("Banque Acme", "#f59e0b");

        Assert.Equal(("Banque Acme", "#f59e0b"), Tenant(await CurrentUserAsync(browser)));
    }

    [Fact]
    public async Task Tenant_OnEachTenantsHost_IsThatTenantsBranding()
    {
        // Two Hosts on one database, each resolving every request to its own tenant. Only acme's branding changes.
        await using var demo = await BffHost.StartAsync(roles, keycloak);
        await using var acme = await BffHost.StartAsync(roles, keycloak, new BffHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await acme.SetBrandingAsync("Banque Acme", "#f59e0b");
        using var demoBrowser = demo.Browser();
        await SignInAsync(demoBrowser, "reader@demo.test");
        using var acmeBrowser = acme.Browser();
        await SignInAsync(acmeBrowser, "reader@demo.test");

        Assert.Equal(("Organisation démo", "#1d4ed8"), Tenant(await CurrentUserAsync(demoBrowser)));
        Assert.Equal(("Banque Acme", "#f59e0b"), Tenant(await CurrentUserAsync(acmeBrowser)));
    }

    private static async Task<JsonElement> CurrentUserAsync(TestBrowser browser)
    {
        using var response = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static string?[] Permissions(JsonElement user) => [.. user.GetProperty("permissions").EnumerateArray().Select(permission => permission.GetString())];

    private static (string?, string?) Tenant(JsonElement user)
    {
        var tenant = user.GetProperty("tenant");
        return (tenant.GetProperty("displayName").GetString(), tenant.GetProperty("accentColor").GetString());
    }
}
