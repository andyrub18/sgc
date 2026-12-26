using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using static Sgc.IntegrationTests.Identity.DeactivationTests;
using static Sgc.IntegrationTests.Identity.InvitationFlowTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// A deactivation from end to end (Phase 1 task D5), against the pinned Keycloak: the user's sessions end at their next request, on every instance
/// of the Host, their account can't sign in at Keycloak, and an invitation's link stops working, until they're reactivated.
/// The endpoints' rules are in <see cref="DeactivationTests"/>.
/// </summary>
/// <remarks>Each test invites an account of its own: the tests share one Keycloak, so a development account it disabled would fail the others.</remarks>
[Collection(WithKeycloak.Name)]
public sealed class DeactivationFlowTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private const string Password = "Un-mot-de-passe-solide-2026";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The Done-when of task D5: two Hosts on one database stand for two instances.
    [Fact]
    public async Task ADeactivatedUsersNextRequest_Gets401_OnEveryInstance_AndKeycloakRefusesThem_UntilTheyreReactivated()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        await using var second = await BffHost.StartAsync(roles, keycloak, new BffHostOptions { Database = host.Database });
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        var (user, link) = await InviteAsync(host, admin);
        using (var setUp = host.Browser())
        {
            await SetUpAsync(setUp, link, Password);
        }

        using var browser = host.Browser();
        using var elsewhere = second.Browser();
        await SignInAsync(browser, user.Email!, Password);
        await SignInAsync(elsewhere, user.Email!, Password);
        Assert.Equal(HttpStatusCode.OK, await CurrentUserAsync(browser));
        Assert.Equal(HttpStatusCode.OK, await CurrentUserAsync(elsewhere));

        await SendAsync(host, admin, DeactivatePath(user.Id));

        // Without waiting: SGC ends the sessions itself, whether Keycloak followed or not. The cookies are deleted.
        Assert.Equal(HttpStatusCode.Unauthorized, await CurrentUserAsync(browser));
        Assert.Equal(HttpStatusCode.Unauthorized, await CurrentUserAsync(elsewhere));
        Assert.Null(browser.Cookie("__Host-sgc"));
        Assert.Null(elsewhere.Cookie("__Host-sgc"));
        Assert.Equal(HttpStatusCode.OK, await CurrentUserAsync(admin));

        // Keycloak followed: the account is disabled, without a session, and its sign-in form refuses the right password.
        Assert.False(await IsEnabledAsync(user));
        Assert.Equal(0, (await AdminGetAsync($"users/{user.Subject}/sessions")).GetArrayLength());
        using (var login = await browser.GetAsync("/bff/login", Ct))
        using (var form = await FollowWithinKeycloakAsync(browser, login.Headers.Location!))
        {
            var (action, _) = await TestBrowser.ReadFormAsync(form, Ct);
            using var refused = await browser.PostFormAsync(
                action, [KeyValuePair.Create("username", user.Email!), KeyValuePair.Create("password", Password)], Ct);
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            var page = await refused.Content.ReadAsStringAsync(Ct);
            Assert.Contains("kc-form-login", page, StringComparison.Ordinal);
            Assert.DoesNotContain("/signin-oidc\"", page, StringComparison.Ordinal);
        }

        await SendAsync(host, admin, ReactivatePath(user.Id));

        Assert.True(await IsEnabledAsync(user));
        using var again = host.Browser();
        await SignInAsync(again, user.Email!, Password);
        Assert.Equal(HttpStatusCode.OK, await CurrentUserAsync(again));
        Assert.Equal(UserStatus.Active, (await host.UsersAsync()).Single(candidate => candidate.Id == user.Id).Status);
    }

    // ADR-0027: deactivating an invited user withdraws the invitation.
    [Fact]
    public async Task AWithdrawnInvitationsLink_StopsWorking_AndWorksAgainOnceTheUserIsReactivated()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        var (user, link) = await InviteAsync(host, admin);

        await SendAsync(host, admin, DeactivatePath(user.Id));

        using (var withdrawn = host.Browser())
        using (var page = await FollowWithinKeycloakAsync(withdrawn, link))
        {
            Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        }

        await SendAsync(host, admin, ReactivatePath(user.Id));

        Assert.Equal(UserStatus.Invited, (await host.UsersAsync()).Single(candidate => candidate.Id == user.Id).Status);
        using var invited = host.Browser();
        await SetUpAsync(invited, link, Password);
        await SignInAsync(invited, user.Email!, Password);
        Assert.Equal(UserStatus.Active, (await host.UsersAsync()).Single(candidate => candidate.Id == user.Id).Status);
    }

    // Invites a new user, whose Keycloak username is the address, and reads the link of their email.
    private async Task<(User User, Uri Link)> InviteAsync(BffHost host, TestBrowser admin)
    {
        var email = $"invited.{Guid.NewGuid():N}@demo.test";
        HttpResponseMessage response = null!;
        await host.TrackAsync(async () => response = await admin.SendAsync(
            SpaRequest(admin, HttpMethod.Post, InvitationsTests.Invitations, new { email, firstName = "Marie-Ange", lastName = "Joseph" }), Ct));
        using (response)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        var user = Assert.Single(await host.UsersAsync(), candidate => candidate.Email == email);
        return (user, LinkOf(Assert.Single(await keycloak.EmailsToAsync(email, 1, Ct))));
    }

    // Sends the change as the administrator, and waits until Keycloak followed.
    private static async Task SendAsync(BffHost host, TestBrowser admin, string path) =>
        await host.TrackAsync(async () =>
        {
            using var response = await admin.SendAsync(SpaRequest(admin, HttpMethod.Post, path), Ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        });

    private static async Task<HttpStatusCode> CurrentUserAsync(TestBrowser browser)
    {
        using var response = await browser.GetAsync("/bff/user", Ct);
        return response.StatusCode;
    }

    private async Task<bool> IsEnabledAsync(User user) => (await AdminGetAsync($"users/{user.Subject}")).GetProperty("enabled").GetBoolean();

    // A read through the Admin API as the bootstrap administrator, which may read anything.
    private async Task<JsonElement> AdminGetAsync(string path)
    {
        using var client = await keycloak.AdminClientAsync(Ct);
        return await client.GetFromJsonAsync<JsonElement>($"/admin/realms/sgc-dev/{path}", Ct);
    }
}
