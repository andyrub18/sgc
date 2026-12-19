using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Signing in to SGC (task D3, ADR-0006): the user is found by the provider's (issuer, subject), or created at their first sign-in,
/// the session gets <c>sgc:user_id</c> and <c>sgc:tenant_id</c>, and sign-in and sign-out publish their events in the tenant (ADR-0005, ADR-0014).
/// </summary>
/// <remarks>
/// <see cref="BffHost"/> starts in Development, so Identity's seeder adds the realm's accounts to the tenant before anyone signs in (Phase 1 task D1):
/// <c>admin</c>, <c>author</c> and <c>reader@demo.test</c> are found at their first sign-in. <c>outsider@demo.test</c> is the account SGC doesn't know,
/// which its first sign-in creates until task D4 refuses it.
/// </remarks>
[Collection(WithKeycloak.Name)]
public sealed class UserSignInTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheFirstSignIn_OfAUserSgcDoesntKnow_CreatesThem_AndPutsTheirIdsInTheSession()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        var before = host.Clock.GetUtcNow();
        var seeded = await host.UsersAsync();

        await SignInAsync(browser, "outsider@demo.test");

        var user = await UserAsync(host, "outsider@demo.test");
        Assert.Equal(seeded.Count + 1, (await host.UsersAsync()).Count);
        var ticket = host.ReadSessionTicket(browser);
        Assert.Equal(host.TenantId, user.TenantId);
        Assert.Equal(keycloak.Authority, user.Issuer);
        Assert.Equal(JwtPayload(ticket.Properties.GetTokenValue("id_token")!).GetProperty("sub").GetString(), user.Subject);
        Assert.Equal("outsider@demo.test", user.Email);
        Assert.Equal("Externe Démo", user.DisplayName);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.InRange(user.LastSignedInAt!.Value, before.AddMilliseconds(-1), host.Clock.GetUtcNow()); // Postgres keeps microseconds
        Assert.Equal(user.Id.ToString(), ticket.Principal.FindFirstValue(SgcClaimTypes.UserId));
        Assert.Equal(host.TenantId.ToString(), ticket.Principal.FindFirstValue(SgcClaimTypes.TenantId));

        // GET /bff/user returns the record, without preferences yet.
        using var response = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(user.Id.ToString(), body.GetProperty("id").GetString());
        Assert.Equal("Externe Démo", body.GetProperty("displayName").GetString());
        Assert.Equal("outsider@demo.test", body.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("locale").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("theme").ValueKind);
        Assert.False(body.GetProperty("tourCompleted").GetBoolean());
    }

    // Phase 1 task D1: on an empty database, the realm's accounts are users before they sign in, keyed by the realm file's fixed ids,
    // and the administrator's first sign-in finds the seeded user and creates none.
    [Fact]
    public async Task ADevelopmentAccount_IsAUserBeforeItSignsIn_AndItsFirstSignInFindsIt_AndCreatesNone()
    {
        await using var host = await StartHostAsync();
        var seeded = await host.UsersAsync();
        Assert.Equal(
            DevelopmentUsersSeeder.Accounts.Select(account => (keycloak.Authority, account.Subject, (string?)account.Email, account.Name)).Order(),
            seeded.Select(user => (user.Issuer, user.Subject, user.Email, user.DisplayName)).Order());
        Assert.All(seeded, user => Assert.Equal((UserStatus.Active, (DateTimeOffset?)null), (user.Status, user.LastSignedInAt)));
        var admin = seeded.Single(user => user.Email == "admin@demo.test");
        using var browser = host.Browser();

        await SignInAsync(browser, "admin@demo.test");

        var ticket = host.ReadSessionTicket(browser);
        Assert.Equal(admin.Subject, JwtPayload(ticket.Properties.GetTokenValue("id_token")!).GetProperty("sub").GetString());
        Assert.Equal(admin.Id.ToString(), ticket.Principal.FindFirstValue(SgcClaimTypes.UserId));
        var users = await host.UsersAsync();
        Assert.Equal(seeded.Select(user => user.Id.Value).Order(), users.Select(user => user.Id.Value).Order());
        Assert.NotNull(users.Single(user => user.Id == admin.Id).LastSignedInAt);
    }

    [Fact]
    public async Task ALaterSignIn_FindsTheSameUser()
    {
        await using var host = await StartHostAsync();
        using (var first = host.Browser())
        {
            await SignInAsync(first, "author@demo.test");
        }

        var before = await UserAsync(host, "author@demo.test");
        var count = (await host.UsersAsync()).Count;

        using var second = host.Browser();
        await SignInAsync(second, "author@demo.test");

        var user = await UserAsync(host, "author@demo.test");
        Assert.Equal(count, (await host.UsersAsync()).Count);
        Assert.Equal(before.Id, user.Id);
        Assert.True(user.LastSignedInAt > before.LastSignedInAt);
        Assert.Equal(user.Id.ToString(), host.ReadSessionTicket(second).Principal.FindFirstValue(SgcClaimTypes.UserId));
    }

    [Fact]
    public async Task EachUser_GetsTheirOwnRecord()
    {
        await using var host = await StartHostAsync();
        string[] usernames = ["admin@demo.test", "author@demo.test", "outsider@demo.test", "reader@demo.test"];
        foreach (var username in usernames)
        {
            using var browser = host.Browser();
            await SignInAsync(browser, username);
        }

        var users = await host.UsersAsync();
        Assert.Equal(usernames, users.Select(user => user.Email).Order());
        Assert.Equal(usernames.Length, users.Select(user => user.Subject).Distinct().Count());
        Assert.All(users, user => Assert.NotNull(user.LastSignedInAt));
    }

    // ADR-0005 (C7 note): FindFirst returns the first match, so an sgc:* claim from the provider would be read as SGC's own.
    [Fact]
    public async Task SgcClaimsSentByTheProvider_NeverReachTheSession()
    {
        await using var host = await StartHostAsync();
        await using var tenantClaim = await keycloak.AddIdTokenClaimAsync("sgc:tenant_id", Guid.NewGuid().ToString(), Ct);
        await using var userClaim = await keycloak.AddIdTokenClaimAsync("SGC:user_id", Guid.NewGuid().ToString(), Ct);
        using var browser = host.Browser();

        await SignInAsync(browser, "reader@demo.test");

        var ticket = host.ReadSessionTicket(browser);
        var idToken = JwtPayload(ticket.Properties.GetTokenValue("id_token")!);
        Assert.True(idToken.TryGetProperty("sgc:tenant_id", out _), "Keycloak sent the claim.");
        var user = await UserAsync(host, "reader@demo.test");
        Assert.Equal([host.TenantId.ToString()], ticket.Principal.FindAll(SgcClaimTypes.TenantId).Select(claim => claim.Value));
        Assert.Equal([user.Id.ToString()], ticket.Principal.FindAll(SgcClaimTypes.UserId).Select(claim => claim.Value));
    }

    [Fact]
    public async Task SignInAndSignOut_PublishTheirEvents_InTheTenant()
    {
        await using var host = await StartHostAsync(new BffHostOptions { RecordEvents = true });
        using var browser = host.Browser();

        await host.TrackAsync(() => SignInAsync(browser, "reader@demo.test"));

        // The reader was seeded (D1), which raised nothing, and had never signed in: this is their first sign-in.
        var user = await UserAsync(host, "reader@demo.test");
        var (signedIn, signInTenant, signInOrigin) = Assert.Single(host.Events.Handled);
        Assert.Equal(user.Id, Assert.IsType<UserSignedIn>(signedIn).UserId);
        Assert.Equal(user.LastSignedInAt!.Value, ((UserSignedIn)signedIn).OccurredAt, TimeSpan.FromMilliseconds(1));
        Assert.True(((UserSignedIn)signedIn).FirstSignIn);
        Assert.Equal(host.TenantId, signInTenant);
        Assert.Equal(("127.0.0.1", TestBrowser.UserAgent), (signInOrigin.IpAddress, signInOrigin.UserAgent)); // the sign-in callback's origin (ADR-0022)

        await host.TrackAsync(async () =>
        {
            using var signOut = await browser.SendAsync(SpaRequest(browser, HttpMethod.Post, "/bff/logout"), Ct);
            Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        });

        Assert.Equal(2, host.Events.Handled.Count);
        var (signedOut, signOutTenant, signOutOrigin) = host.Events.Handled.Last();
        Assert.Equal(user.Id, Assert.IsType<UserSignedOut>(signedOut).UserId);
        Assert.Equal(host.TenantId, signOutTenant);
        Assert.Equal(("127.0.0.1", TestBrowser.UserAgent), (signOutOrigin.IpAddress, signOutOrigin.UserAgent));

        using var again = host.Browser();
        await host.TrackAsync(() => SignInAsync(again, "reader@demo.test"));

        Assert.Equal(3, host.Events.Handled.Count);
        var signedInAgain = Assert.IsType<UserSignedIn>(host.Events.Handled.Last().Event);
        Assert.Equal(user.Id, signedInAgain.UserId);
        Assert.False(signedInAgain.FirstSignIn);

        // The audit log appended the three to the tenant's chain, in that order (F2b, ADR-0014): by the user, about the user, from each request.
        // Access's development seeder appends its own facts while the Host starts (C3, C7), which this test leaves out.
        var entries = (await host.AuditEntriesAsync()).Where(entry => entry.Action.StartsWith("identity.user.", StringComparison.Ordinal)).ToList();
        Assert.Equal(host.Events.Handled.Select(handled => ((IAuditFact)handled.Event).FactId), entries.Select(entry => entry.Id.Value));
        Assert.Equal(
            [
                ("identity.user.signed_in", """{"firstSignIn":true}"""),
                ("identity.user.signed_out", "{}"),
                ("identity.user.signed_in", """{"firstSignIn":false}"""),
            ],
            entries.Select(entry => (entry.Action, Encoding.UTF8.GetString(CanonicalJson.Canonicalize(entry.Data)))));
        Assert.All(entries, entry =>
        {
            Assert.Equal(((UserId?)user.Id, user.DisplayName), (entry.ActorUserId, entry.ActorDisplay));
            Assert.Equal(("user", user.Id.Value.ToString("D"), (string?)null), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
            Assert.Equal((IPAddress.Loopback, TestBrowser.UserAgent), (entry.Ip, entry.UserAgent));
        });
    }

    [Fact]
    public async Task ADeactivatedUser_IsRefused_WithoutASession()
    {
        await using var host = await StartHostAsync(new BffHostOptions { RecordEvents = true });
        await host.TrackAsync(async () =>
        {
            using var first = host.Browser();
            await SignInAsync(first, "reader@demo.test");
        });

        // Nothing deactivates a user before Phase 1, so the row is changed directly, as the superuser.
        var user = await UserAsync(host, "reader@demo.test");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{user.Id}'", Ct);

        using var browser = host.Browser();
        using var login = await browser.GetAsync("/bff/login?returnUrl=/dashboard", Ct);
        await host.TrackAsync(async () =>
        {
            using var refused = await CompleteSignInAsync(browser, login.Headers.Location!, "reader@demo.test");
            Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
            Assert.Equal("/?error=identity.user.deactivated", refused.Headers.Location!.OriginalString);
        });

        Assert.Null(browser.Cookie("__Host-sgc"));
        Assert.Single(host.Events.Handled); // the first sign-in's: a refused one publishes nothing
        Assert.Equal(user.LastSignedInAt, (await UserAsync(host, "reader@demo.test")).LastSignedInAt);
    }

    // SessionCookieEvents: every session since D3 has both claims, so a session without them (one started before D3) ends.
    [Fact]
    public async Task ASessionWithoutSgcClaims_Ends()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");
        var ticket = host.ReadSessionTicket(browser);

        // The same ticket, encrypted again: still a session.
        browser.SetCookie("__Host-sgc", host.ProtectSessionTicket(ticket));
        using (var same = await browser.GetAsync("/bff/user", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        }

        // Without SGC's claims: no longer one, and the cookie is deleted.
        var signedIn = (ClaimsIdentity)ticket.Principal.Identity!;
        var identity = new ClaimsIdentity(
            ticket.Principal.Claims.Where(claim => !claim.Type.StartsWith(SgcClaimTypes.Prefix, StringComparison.Ordinal)),
            signedIn.AuthenticationType,
            signedIn.NameClaimType,
            signedIn.RoleClaimType);
        browser.SetCookie("__Host-sgc", host.ProtectSessionTicket(new AuthenticationTicket(new ClaimsPrincipal(identity), ticket.Properties, ticket.AuthenticationScheme)));

        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, user.StatusCode);
        Assert.Null(browser.Cookie("__Host-sgc"));
    }

    // ADR-0005: a session cookie decrypts on any tenant's Host (ADR-0020), and the query filter and row-level security still show it no user there.
    [Fact]
    public async Task ASessionOfAnotherTenant_FindsNoUserThere()
    {
        await using var demo = await StartHostAsync();
        using var browser = demo.Browser();
        await SignInAsync(browser, "admin@demo.test");
        var admin = await UserAsync(demo, "admin@demo.test");

        // The same database with a second tenant, and a Host whose requests resolve to it. It seeds the realm's accounts there too,
        // as users of its own: the same (issuer, subject) is another user in another tenant (ADR-0006).
        await using var other = await StartHostAsync(new BffHostOptions { Database = demo.Database, TenantSlug = "other" });
        Assert.NotEqual(demo.TenantId, other.TenantId);
        browser.HostAddress = other.Address;

        // Access's resolver gives a user the tenant doesn't have nothing, not even what every user holds (C7): the permission check refuses
        // before the handler would find no user. Task D5's session validation will end such a session instead (401).
        using (var user = await browser.SendAsync(SpaRequest(browser, HttpMethod.Get, "/bff/user", csrf: false), Ct))
        {
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(user, 403)).GetProperty("code").GetString());
        }

        using (var preferences = await browser.SendAsync(SpaRequest(browser, HttpMethod.Patch, "/api/v1/me/preferences", new { theme = "dark" }), Ct))
        {
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(preferences, 403)).GetProperty("code").GetString());
        }

        Assert.DoesNotContain(admin.Id, (await other.UsersAsync()).Select(user => user.Id));
        Assert.Null((await UserAsync(demo, "admin@demo.test")).Theme);
    }

    // ADR-0005, second layer: raw SQL as sgc_app sees only the rows of the tenant that its connection names, and none without one.
    [Fact]
    public async Task TheUsersTable_IsUnderRowLevelSecurity()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        var table = await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT c.relrowsecurity, c.relforcerowsecurity FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace"
            + " WHERE n.nspname = 'identity' AND c.relname = 'users'",
            reader => (Enabled: reader.GetBoolean(0), Forced: reader.GetBoolean(1)),
            Ct);

        Assert.Equal([(true, true)], table);
        Assert.Equal((await host.UsersAsync()).Count, await CountUsersAsync(host.Database.App, host.TenantId.ToString()));
        Assert.NotEqual(0, await CountUsersAsync(host.Database.App, host.TenantId.ToString()));
        Assert.Equal(0, await CountUsersAsync(host.Database.App, Guid.NewGuid().ToString()));
        Assert.Equal(0, await CountUsersAsync(host.Database.App, tenant: null));
    }

    [Fact]
    public void TheProvidersSgcClaims_AreRemoved_WhateverTheirCase()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "5b1e7a52"),
            new Claim("sgc:tenant_id", Guid.NewGuid().ToString()),
            new Claim("SGC:User_Id", Guid.NewGuid().ToString()),
            new Claim("name", "Ada"),
        ]));

        SessionClaims.RemoveProviderClaims(principal);

        Assert.Equal(["sub", "name"], principal.Claims.Select(claim => claim.Type));
    }

    // As the connections EF Core opens set it (TenantRlsConnectionInterceptor), here from the connection string.
    private static async Task<long> CountUsersAsync(string connectionString, string? tenant)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString) { Options = tenant is null ? null : $"-c app.tenant_id={tenant}" };
        return (await PostgresFixture.QueryAsync(connection.ConnectionString, "SELECT count(*) FROM identity.users", reader => reader.GetInt64(0), Ct)).Single();
    }

    private static async Task<User> UserAsync(BffHost host, string email) => (await host.UsersAsync()).Single(user => user.Email == email);

    private Task<BffHost> StartHostAsync(BffHostOptions? options = null) => BffHost.StartAsync(roles, keycloak, options);
}
