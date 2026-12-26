using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Infrastructure.Security;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// An invitation from end to end (Phase 1 task D3, ADR-0027), against the pinned Keycloak and the development realm: the administrator invites,
/// Keycloak creates the account and emails the link, and the invited user follows it, chooses a password, is sent back to SGC, and signs in,
/// which makes them active (D4). The endpoint's rules are in <see cref="InvitationsTests"/>, with the identity provider in memory.
/// </summary>
[Collection(WithKeycloak.Name)]
public sealed partial class InvitationFlowTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private const string Realm = "/admin/realms/sgc-dev";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheInvitedUser_FollowsTheEmailsLink_ChoosesAPassword_ComesBackToSgc_AndTheirFirstSignInActivatesThem()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        var email = $"Invited.{Guid.NewGuid():N}@Demo.Test";
        HttpResponseMessage response = null!;

        await host.TrackAsync(async () => response = await admin.SendAsync(
            SpaRequest(admin, HttpMethod.Post, InvitationsTests.Invitations, new { email, firstName = "Marie-Ange", lastName = "O'Neil", language = "en" }), Ct));

        using (response)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        // SGC's user is Keycloak's new account, invited, under the realm's issuer.
        var account = Assert.Single((await AdminGetAsync($"{Realm}/users?email={Uri.EscapeDataString(email)}&exact=true")).EnumerateArray());
        var subject = account.GetProperty("id").GetString();
        var user = Assert.Single(await host.UsersAsync(), candidate => candidate.Subject == subject);
        Assert.Equal((keycloak.Authority, UserStatus.Invited, "Marie-Ange O'Neil", "en"), (user.Issuer, user.Status, user.DisplayName, user.Locale));
        Assert.True(user.InvitationEmailSentAt >= user.InvitationRequestedAt); // Keycloak took the email (task D9)
        Assert.Equal(("Marie-Ange", "O'Neil", false), (account.GetProperty("firstName").GetString(), account.GetProperty("lastName").GetString(), account.GetProperty("emailVerified").GetBoolean()));
        Assert.Contains(await host.AuditEntriesAsync(), entry => entry.Action == "identity.user.invited" && entry.SubjectId == user.Id.ToString());

        // The invited user's own browser, with no Keycloak session.
        var link = LinkOf(Assert.Single(await keycloak.EmailsToAsync(email, 1, Ct)));
        using var invited = host.Browser();
        const string password = "Un-mot-de-passe-solide-2026";
        var lastPage = await SetUpAsync(invited, link, password);

        Assert.Contains($"href=\"{BffHost.PublicOrigin}\"", lastPage, StringComparison.Ordinal); // http://localhost:3000/
        var updated = await AdminGetAsync($"{Realm}/users/{subject}");
        Assert.True(updated.GetProperty("emailVerified").GetBoolean());
        Assert.Empty(updated.GetProperty("requiredActions").EnumerateArray());
        Assert.Contains((await AdminGetAsync($"{Realm}/users/{subject}/credentials")).EnumerateArray(), credential => credential.GetProperty("type").GetString() == "password");

        // The email says that the link works once (task D8): opened again, it no longer leads to a password.
        using (var again = host.Browser())
        using (var usedLink = await FollowWithinKeycloakAsync(again, link))
        {
            Assert.Equal(HttpStatusCode.BadRequest, usedLink.StatusCode);
        }

        // Phase 1 task D4: the invited user signs in to SGC with the password they chose (Keycloak's username is the address, in lowercase),
        // which makes them active. The audit log records a first sign-in, and nothing else.
        using var signedIn = host.Browser();
        await host.TrackAsync(() => SignInAsync(signedIn, email.ToLowerInvariant(), password));

        var active = Assert.Single(await host.UsersAsync(), candidate => candidate.Id == user.Id);
        Assert.Equal((UserStatus.Active, "Marie-Ange O'Neil", "en"), (active.Status, active.DisplayName, active.Locale));
        Assert.NotNull(active.LastSignedInAt);
        Assert.Equal(user.Id.ToString(), host.ReadSessionTicket(signedIn).Principal.FindFirstValue(SgcClaimTypes.UserId));
        var entries = (await host.AuditEntriesAsync()).Where(entry => entry.SubjectId == user.Id.ToString()).ToList();
        Assert.Equal(["identity.user.invited", "identity.user.signed_in"], entries.Select(entry => entry.Action));
        Assert.Equal("""{"firstSignIn":true}""", Encoding.UTF8.GetString(CanonicalJson.Canonicalize(entries[1].Data)));

        // The invitation is over: it can't be sent again.
        using var resend = await admin.SendAsync(SpaRequest(admin, HttpMethod.Post, $"/api/v1/users/{user.Id}/invitation/resend"), Ct);
        Assert.Equal("identity.invitation.not_pending", (await ReadProblemAsync(resend, 409)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnInvitationAgain_SendsASecondEmail_InTheInvitationsLanguage()
    {
        await using var host = await BffHost.StartAsync(roles, keycloak, new BffHostOptions());
        using var admin = host.Browser();
        await SignInAsync(admin, "admin@demo.test");
        var email = $"Invited.{Guid.NewGuid():N}@Demo.Test";
        HttpResponseMessage invitation = null!;
        await host.TrackAsync(async () => invitation = await admin.SendAsync(
            SpaRequest(admin, HttpMethod.Post, InvitationsTests.Invitations, new { email, firstName = "Jean", lastName = "Pierre", language = "ht" }), Ct));
        var id = (await ReadJsonAsync(invitation)).GetProperty("id").GetGuid();
        invitation.Dispose();
        Assert.Single(await keycloak.EmailsToAsync(email, 1, Ct));
        HttpResponseMessage resent = null!;

        await host.TrackAsync(async () => resent = await admin.SendAsync(SpaRequest(admin, HttpMethod.Post, $"/api/v1/users/{id}/invitation/resend"), Ct));

        using (resent)
        {
            Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
        }

        Assert.Equal(["Envitasyon ou pou SGC", "Envitasyon ou pou SGC"], (await keycloak.EmailsToAsync(email, 2, Ct)).Select(received => received.Subject)); // D8
        var user = Assert.Single(await host.UsersAsync(), candidate => candidate.Id.Value == id);
        Assert.True(user.InvitationEmailSentAt >= user.InvitationRequestedAt);
    }

    /// <summary>The link of an invitation's email.</summary>
    internal static Uri LinkOf(ReceivedEmail email) => new(ActionLink().Match(email.Text).Value);

    /// <summary>
    /// Follows the email's link as a browser would: Keycloak's pages that ask to go on, then the password, which it chooses, until the last page,
    /// whose HTML it returns.
    /// </summary>
    internal static async Task<string> SetUpAsync(TestBrowser browser, Uri link, string password)
    {
        var page = await FollowWithinKeycloakAsync(browser, link);
        try
        {
            for (var step = 0; step < 6; step++)
            {
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                var html = await page.Content.ReadAsStringAsync(Ct);
                HttpResponseMessage next;
                if (html.Contains("name=\"password-new\"", StringComparison.Ordinal))
                {
                    var (action, fields) = await TestBrowser.ReadFormAsync(page, Ct);
                    next = await browser.PostFormAsync(action, [.. fields, KeyValuePair.Create("password-new", password), KeyValuePair.Create("password-confirm", password)], Ct);
                    if (next.StatusCode == HttpStatusCode.Found)
                    {
                        var location = new Uri(action, next.Headers.Location!);
                        next.Dispose();
                        next = await FollowWithinKeycloakAsync(browser, location);
                    }
                }
                else if (ProceedLink().Match(html) is { Success: true } proceed)
                {
                    next = await FollowWithinKeycloakAsync(browser, new Uri(page.RequestMessage!.RequestUri!, WebUtility.HtmlDecode(proceed.Groups["url"].Value)));
                }
                else
                {
                    return html;
                }

                page.Dispose();
                page = next;
            }

            Assert.Fail("Keycloak's pages didn't end after six steps.");
            return "";
        }
        finally
        {
            page.Dispose();
        }
    }

    // A read through the Admin API as the bootstrap administrator, which may read anything.
    private async Task<JsonElement> AdminGetAsync(string path)
    {
        using var client = await keycloak.AdminClientAsync(Ct);
        return await client.GetFromJsonAsync<JsonElement>(path, Ct);
    }

    [GeneratedRegex(@"https?://\S+/login-actions/action-token\?\S+")]
    private static partial Regex ActionLink();

    // A link of Keycloak's info page to go on with the actions.
    [GeneratedRegex("""href="(?<url>[^"]*/login-actions/(?:action-token|required-action)[^"]*)"[^>]*>""")]
    private static partial Regex ProceedLink();
}
