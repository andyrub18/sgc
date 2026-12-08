using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Features.Bff;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Sign-in through the backend-for-frontend (task D2, ADR-0006), against a real Keycloak with the development realm (task D1):
/// the authorization code flow with PKCE, the session cookie, sign-out with <c>id_token_hint</c> (ADR-0021), 401 instead of a redirect,
/// and the session's idle and absolute limits. The Host is set up like the real one, except tenant resolution: error handling, then authentication
/// and authorization. Task D3 adds tenant resolution before them, for its upsert at sign-in.
/// </summary>
public sealed class BffAuthenticationTests(RolesDatabase roles, KeycloakFixture keycloak) : IClassFixture<RolesDatabase>, IClassFixture<KeycloakFixture>
{
    // The Vite origin of the development realm's redirect URIs (task D1). TestBrowser maps it to the test Host's real address.
    private static readonly Uri _publicOrigin = new("http://localhost:3000");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SignIn_GoesThroughKeycloakWithPkce_AndStartsASessionInTheHostCookie()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();

        // GET /bff/login: to Keycloak, with a pushed authorization request. The Host sent the parameters (PKCE S256, the redirect URI on the public origin,
        // the state and nonce) straight to Keycloak, so the browser sees only a reference to them, and no library telemetry.
        using var login = await browser.GetAsync("/bff/login?returnUrl=/dashboard", Ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var authorize = login.Headers.Location!;
        Assert.StartsWith($"{keycloak.Authority}/protocol/openid-connect/auth?", authorize.AbsoluteUri, StringComparison.Ordinal);
        var query = QueryOf(authorize);
        Assert.Equal(["client_id", "request_uri"], query.Keys.Order());
        Assert.Equal("sgc-web", query["client_id"]);
        Assert.StartsWith("urn:ietf:params:oauth:request_uri:", query["request_uri"], StringComparison.Ordinal);

        // Keycloak's sign-in page, then its form post back to /signin-oidc on the public origin, which ends at the return URL with the session cookie.
        // The realm requires PKCE S256 and that redirect URI (task D1), so getting there shows that the Host sent both.
        using var signedIn = await CompleteSignInAsync(browser, authorize, "admin@demo.test");
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/dashboard", signedIn.Headers.Location!.OriginalString);

        // __Host-sgc: HttpOnly, Secure, SameSite=Lax, Path=/, no Domain, and no Expires (it ends with the browser or the ticket inside).
        // One cookie, not split into chunks: it keeps the ID token (ADR-0021), so the unused claims are left out to stay under 4 KB.
        // TestBrowser also refuses a renewal or a deletion of a __Host- cookie without Secure and Path=/, as browsers do.
        var attributes = Assert.Single(SessionCookies(signedIn));
        Assert.Contains("path=/", attributes);
        Assert.Contains("secure", attributes);
        Assert.Contains("samesite=lax", attributes);
        Assert.Contains("httponly", attributes);
        Assert.DoesNotContain(attributes, attribute => attribute.StartsWith("domain=", StringComparison.Ordinal));
        Assert.DoesNotContain(attributes, attribute => attribute.StartsWith("expires=", StringComparison.Ordinal));

        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        Assert.Equal("no-store", user.Headers.CacheControl?.ToString());
        using var body = JsonDocument.Parse(await user.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Admin Démo", body.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("admin@demo.test", body.RootElement.GetProperty("email").GetString());
    }

    // ADR-0021: the ID token, for id_token_hint, and no access or refresh token (ADR-0006).
    [Fact]
    public async Task TheSessionTicket_KeepsTheIdToken_AndNoOtherToken()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        var ticket = host.ReadSessionTicket(browser);

        Assert.Equal(["id_token"], ticket.Properties.GetTokens().Select(token => token.Name));
        var idToken = JwtPayload(ticket.Properties.GetTokenValue("id_token")!);
        Assert.Equal(keycloak.Authority, idToken.GetProperty("iss").GetString());
        Assert.Equal("sgc-web", idToken.GetProperty("aud").GetString());
        Assert.Equal("reader@demo.test", idToken.GetProperty("email").GetString());
    }

    [Fact]
    public async Task SignOut_EndsTheSessionAndKeycloaks_WithoutKeycloaksConfirmationPage()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "author@demo.test");
        var idToken = host.ReadSessionTicket(browser).Properties.GetTokenValue("id_token");

        // Without X-CSRF, the session stays.
        using (var forged = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Post, browser.Resolve("/bff/logout")), Ct))
        {
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(forged, 403)).GetProperty("code").GetString());
            Assert.NotNull(browser.Cookie(BffAuthentication.CookieName));
        }

        // With it: the cookie is deleted, and the answer is Keycloak's end-session URL with the ID token as the hint.
        using var signOut = await browser.SendAsync(SignOutRequest(browser), Ct);
        Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        Assert.Null(browser.Cookie(BffAuthentication.CookieName));
        using var body = JsonDocument.Parse(await signOut.Content.ReadAsStringAsync(Ct));
        var endSession = new Uri(body.RootElement.GetProperty("redirectUrl").GetString()!);
        var query = QueryOf(endSession);
        Assert.StartsWith($"{keycloak.Authority}/protocol/openid-connect/logout?", endSession.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(idToken, query["id_token_hint"]);
        Assert.Equal("http://localhost:3000/signout-callback-oidc", query["post_logout_redirect_uri"]);
        Assert.Equal("sgc-web", query["client_id"]);

        // Keycloak ends its session and comes straight back, without asking, then the Host sends the browser to the landing page.
        using var keycloakSignOut = await browser.GetAsync(endSession, Ct);
        Assert.Equal(HttpStatusCode.Found, keycloakSignOut.StatusCode);
        Assert.Equal("http://localhost:3000/signout-callback-oidc", keycloakSignOut.Headers.Location!.GetLeftPart(UriPartial.Path));
        using var callback = await browser.GetAsync(keycloakSignOut.Headers.Location, Ct);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/", callback.Headers.Location!.OriginalString);

        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, user.StatusCode);

        // Signing in again shows Keycloak's sign-in page: its session is over too.
        using var login = await browser.GetAsync("/bff/login", Ct);
        using var page = await FollowWithinKeycloakAsync(browser, login.Headers.Location!);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("kc-form-login", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutASession_RequestsGet401_NeverARedirect()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();

        using var user = await browser.SendAsync(JsonRequest(HttpMethod.Get, browser.Resolve("/bff/user")), Ct);
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(user, 401)).GetProperty("code").GetString());

        // On /api, authorization runs before the group's CSRF filter: no session is a 401, with or without X-CSRF.
        using var api = await browser.SendAsync(JsonRequest(HttpMethod.Get, browser.Resolve("/api/v1/probe")), Ct);
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(api, 401)).GetProperty("code").GetString());

        // Signing out without a session sends the browser home.
        using var signOut = await browser.SendAsync(SignOutRequest(browser), Ct);
        Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        using var body = JsonDocument.Parse(await signOut.Content.ReadAsStringAsync(Ct));
        Assert.Equal("/", body.RootElement.GetProperty("redirectUrl").GetString());
    }

    [Fact]
    public async Task SignIn_ReturnsOnlyToALocalPath()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        // A signed-in user goes straight to the return URL, so the Location header shows how it was read.
        foreach (var (returnUrl, expected) in (ValueTuple<string, string>[])
                 [
                     ("/documents?page=2", "/documents?page=2"),
                     ("//evil.test", "/"),
                     ("https://evil.test/", "/"),
                     ("/\\evil.test", "/"),
                     ("/été", "/"),
                 ])
        {
            using var login = await browser.GetAsync($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}", Ct);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.Equal(expected, login.Headers.Location!.OriginalString);
        }
    }

    // Without a session, the return URL travels in the sign-in state, and the handler redirects to it after /signin-oidc without checking it again.
    // A non-ASCII one would fail there, after the user typed their password: Kestrel refuses it in the Location header.
    [Theory]
    [InlineData("//evil.test")]
    [InlineData("https://evil.test/")]
    [InlineData("/été")]
    public async Task SignIn_LandsOnTheLandingPage_WhenTheReturnUrlIsntALocalPath(string returnUrl)
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();

        using var login = await browser.GetAsync($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}", Ct);
        using var signedIn = await CompleteSignInAsync(browser, login.Headers.Location!, "reader@demo.test");

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/", signedIn.Headers.Location!.OriginalString);
        Assert.NotNull(browser.Cookie(BffAuthentication.CookieName));
    }

    // The Host has never reached its provider, as after a restart while Keycloak is down: the session still ends, and the browser goes home.
    [Fact]
    public async Task SignOut_EndsTheSession_WhenTheProviderCantBeReached()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        // A second Host on the same database, so with the same Data Protection keys, and a provider at an address nothing listens on.
        await using var restarted = await StartHostAsync(host.Database, authority: "http://127.0.0.1:9/realms/sgc-dev");
        browser.HostAddress = restarted.Address;
        using (var user = await browser.GetAsync("/bff/user", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        }

        using var signOut = await browser.SendAsync(SignOutRequest(browser), Ct);

        Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        Assert.Null(browser.Cookie(BffAuthentication.CookieName));
        using var body = JsonDocument.Parse(await signOut.Content.ReadAsStringAsync(Ct));
        Assert.Equal("/", body.RootElement.GetProperty("redirectUrl").GetString());
    }

    // No front-channel logout: a link to /signout-oidc, on any page, leaves the session as it is.
    [Fact]
    public async Task FrontChannelSignOut_IsOff()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        using (var frontChannel = await browser.GetAsync("/signout-oidc", Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, frontChannel.StatusCode);
        }

        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/", "/")]
    [InlineData("/dashboard", "/dashboard")]
    [InlineData("/ht/settings/branding?tab=1#top", "/ht/settings/branding?tab=1#top")]
    [InlineData("//evil.test", "/")]
    [InlineData("/\\evil.test", "/")]
    [InlineData("/\t/evil.test", "/")]
    [InlineData("/dashboard\r\nSet-Cookie: x=1", "/")]
    [InlineData("https://evil.test", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("dashboard", "/")]
    [InlineData("/été", "/")]
    [InlineData("/%C3%A9t%C3%A9", "/%C3%A9t%C3%A9")]
    [InlineData("/dashboard\u007f", "/")]
    public void LocalReturnUrl_KeepsOnlyAPathOnThisSite(string? returnUrl, string expected) =>
        Assert.Equal(expected, BffEndpoints.LocalReturnUrl(returnUrl));

    [Fact]
    public void LocalReturnUrl_RefusesAVeryLongValue() =>
        Assert.Equal("/", BffEndpoints.LocalReturnUrl("/" + new string('a', 2048)));

    [Fact]
    public async Task TheSession_EndsAfterEightHoursWithoutARequest()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        host.Clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(1));

        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, user.StatusCode);
    }

    [Fact]
    public async Task TheSession_IsRenewedWhileActive_ButEndsTwelveHoursAfterSignIn()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "reader@demo.test");

        // Seven hours in, past half of the idle time: the request renews the cookie for another eight hours.
        host.Clock.Advance(TimeSpan.FromHours(7));
        using (var renewed = await browser.GetAsync("/bff/user", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
            Assert.NotEmpty(SessionCookies(renewed));
        }

        // Just before twelve hours, the session goes on.
        host.Clock.Advance(TimeSpan.FromHours(4) + TimeSpan.FromMinutes(58));
        using (var stillOpen = await browser.GetAsync("/bff/user", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, stillOpen.StatusCode);
        }

        // Just after, minutes after the last request, so well within the idle time: past the absolute limit, the session ends and the cookie is deleted.
        host.Clock.Advance(TimeSpan.FromMinutes(3));
        using var user = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, user.StatusCode);
        Assert.Null(browser.Cookie(BffAuthentication.CookieName));
    }

    private static async Task SignInAsync(TestBrowser browser, string username)
    {
        using var login = await browser.GetAsync("/bff/login?returnUrl=/dashboard", Ct);
        using var signedIn = await CompleteSignInAsync(browser, login.Headers.Location!, username);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.NotNull(browser.Cookie(BffAuthentication.CookieName));
    }

    // Keycloak's sign-in form, then the page that posts the code back to /signin-oidc on the public origin.
    private static async Task<HttpResponseMessage> CompleteSignInAsync(TestBrowser browser, Uri authorize, string username)
    {
        using var page = await FollowWithinKeycloakAsync(browser, authorize);
        var (signInAction, _) = await TestBrowser.ReadFormAsync(page, Ct);
        using var formPost = await browser.PostFormAsync(
            signInAction, [KeyValuePair.Create("username", username), KeyValuePair.Create("password", DevRealmTests.Password(username))], Ct);

        var (callback, fields) = await TestBrowser.ReadFormAsync(formPost, Ct);
        Assert.Equal("http://localhost:3000/signin-oidc", callback.AbsoluteUri);
        return await browser.PostFormAsync(callback, fields, Ct);
    }

    // Keycloak redirects within itself (to its sign-in page, after a pushed authorization request) before it answers.
    private static async Task<HttpResponseMessage> FollowWithinKeycloakAsync(TestBrowser browser, Uri url)
    {
        var response = await browser.GetAsync(url, Ct);
        for (var hops = 0; response.StatusCode == HttpStatusCode.Found && hops < 5; hops++)
        {
            var next = new Uri(url, response.Headers.Location!);
            if (next.GetLeftPart(UriPartial.Authority) != url.GetLeftPart(UriPartial.Authority))
            {
                break;
            }

            response.Dispose();
            response = await browser.GetAsync(next, Ct);
        }

        return response;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, int expectedStatus)
    {
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }

    private static HttpRequestMessage SignOutRequest(TestBrowser browser)
    {
        var request = JsonRequest(HttpMethod.Post, browser.Resolve("/bff/logout"));
        request.Headers.Add("X-CSRF", "1");
        return request;
    }

    private static HttpRequestMessage JsonRequest(HttpMethod method, Uri url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    // The session cookie's Set-Cookie headers (several if ASP.NET Core split it into chunks), each as its lowercase attributes.
    // The name is written out, not BffAuthentication.CookieName, so that renaming the cookie without the __Host- prefix fails.
    private static List<string[]> SessionCookies(HttpResponseMessage response) =>
        (response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        .Where(header => header.StartsWith("__Host-sgc=", StringComparison.Ordinal))
        .Select(header => header.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(attribute => attribute.ToLowerInvariant()).ToArray())
        .ToList();

    private static Dictionary<string, string> QueryOf(Uri url) =>
        url.Query.TrimStart('?').Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));

    private static JsonElement JwtPayload(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=')));
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    // A Host on a new database, or on the given one, already migrated. The provider is Keycloak unless the test gives another authority.
    private async Task<BffHost> StartHostAsync(TestDatabase? existing = null, string? authority = null)
    {
        var database = existing ?? await roles.CreateDatabaseAsync(Ct);
        if (existing is null)
        {
            await using var migrationService = new ServiceCollection()
                .AddSingleton<IConfiguration>(Settings(database.Migrator))
                .AddLogging()
                .AddIdentityPersistence(Settings(database.Migrator))
                .BuildServiceProvider();
            await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: false, Ct);
        }

        var clock = new TestClock();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddConfiguration(Settings(database.App, authority));
        builder.Host.UseDefaultServiceProvider(options => (options.ValidateScopes, options.ValidateOnBuild) = (true, true));
        builder.Services
            .AddSingleton<TimeProvider>(clock)
            .AddErrorHandling()
            .AddApi()
            .AddIdentityModule(builder.Configuration);

        var app = builder.Build();
        app.UseErrorHandling();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapIdentityEndpoints();
        app.MapApiGroup("probe").MapGet("/", () => "ok").RequireAuthorization();
        await app.StartAsync(Ct);

        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
        return new BffHost(app, database, address, clock);
    }

    private IConfiguration Settings(string connectionString, string? authority = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString),
                new("IdentityProvider:Authority", authority ?? keycloak.Authority),
                new("IdentityProvider:ClientId", "sgc-web"),
                new("IdentityProvider:ClientSecret", keycloak.ClientSecret),
                new("Bff:PublicOrigin", _publicOrigin.GetLeftPart(UriPartial.Authority)),
            ])
            .Build();

    private sealed class BffHost(WebApplication app, TestDatabase database, Uri address, TestClock clock) : IAsyncDisposable
    {
        public TestDatabase Database { get; } = database;

        public Uri Address { get; } = address;

        public TestClock Clock { get; } = clock;

        public TestBrowser Browser() => new(_publicOrigin, Address);

        // The ticket inside the browser's session cookie, decrypted with the Host's Data Protection keys.
        public AuthenticationTicket ReadSessionTicket(TestBrowser browser)
        {
            var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(BffAuthentication.CookieScheme);
            var context = new DefaultHttpContext();
            context.Request.Headers.Cookie = browser.CookieHeader;
            var cookie = options.CookieManager.GetRequestCookie(context, BffAuthentication.CookieName);
            return options.TicketDataFormat.Unprotect(cookie) ?? throw new InvalidOperationException("The session cookie can't be read.");
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync(Ct);
            await app.DisposeAsync();
        }
    }

    // A clock that starts now, for Keycloak's tokens, and moves forward when a test says so.
    private sealed class TestClock : TimeProvider
    {
        private TimeSpan _offset;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

        public void Advance(TimeSpan by) => _offset += by;
    }
}
