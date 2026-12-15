using System.Text.Json;
using Sgc.Modules.Identity.Infrastructure;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The development realm that the AppHost's Keycloak imports (task D1, ADR-0006): <c>deploy/keycloak/sgc-dev-realm.json</c>.
/// Keycloak imports it only when the realm doesn't exist yet, and nothing else reads it, so a mistake would only show up by hand.
/// These tests read the file itself and need no Keycloak.
/// </summary>
public sealed class DevRealmTests
{
    private static readonly string[] _devOrigins = ["http://localhost:3000", "https://localhost:7180", "http://localhost:5180"];

    private static readonly Lazy<JsonDocument> _realm = new(() => JsonDocument.Parse(File.ReadAllText(RealmFilePath())));

    private static JsonElement Root => _realm.Value.RootElement;

    private static JsonElement WebClient => Assert.Single(Root.GetProperty("clients").EnumerateArray());

    [Fact]
    public void TheRealm_IsSgcDev_WithRegistrationDisabled()
    {
        Assert.Equal("sgc-dev", Root.GetProperty("realm").GetString());
        Assert.True(Root.GetProperty("enabled").GetBoolean());

        // ADR-0006: users come from invitations or federation, never from a sign-up page.
        Assert.False(Root.GetProperty("registrationAllowed").GetBoolean());
    }

    [Fact]
    public void TheWebClient_IsConfidential_AndUsesOnlyTheAuthorizationCodeFlowWithPkceS256()
    {
        var client = WebClient;

        Assert.Equal("sgc-web", client.GetProperty("clientId").GetString());
        Assert.False(client.GetProperty("publicClient").GetBoolean());
        Assert.Equal("client-secret", client.GetProperty("clientAuthenticatorType").GetString());
        Assert.True(client.GetProperty("standardFlowEnabled").GetBoolean());
        Assert.False(client.GetProperty("implicitFlowEnabled").GetBoolean());
        Assert.False(client.GetProperty("directAccessGrantsEnabled").GetBoolean());
        Assert.False(client.GetProperty("serviceAccountsEnabled").GetBoolean());
        var attributes = client.GetProperty("attributes");
        Assert.Equal("S256", attributes.GetProperty("pkce.code.challenge.method").GetString());

        // Keycloak 26's other grants are off unless an attribute turns them on.
        foreach (var grant in (string[])["oauth2.device.authorization.grant.enabled", "oidc.ciba.grant.enabled", "standard.token.exchange.enabled"])
        {
            Assert.True(!attributes.TryGetProperty(grant, out var enabled) || enabled.GetString() == "false", $"{grant} is on.");
        }
    }

    [Fact]
    public void TheWebClientSecret_IsTheAppHostsVariable_NeverAValue()
    {
        // The AppHost generates the secret and passes it to Keycloak as SGC_WEB_CLIENT_SECRET, which Keycloak substitutes on import.
        Assert.Equal("${SGC_WEB_CLIENT_SECRET}", WebClient.GetProperty("secret").GetString());
    }

    [Fact]
    public void TheWebClient_RedirectsOnlyToTheDevOrigins_WithoutWildcards()
    {
        var client = WebClient;
        var redirectUris = client.GetProperty("redirectUris").EnumerateArray().Select(uri => uri.GetString()).ToArray();
        var postLogoutRedirectUris = client.GetProperty("attributes").GetProperty("post.logout.redirect.uris").GetString()!.Split("##");

        Assert.Equal(_devOrigins.Select(origin => $"{origin}/signin-oidc"), redirectUris);
        Assert.Equal(_devOrigins.Select(origin => $"{origin}/signout-callback-oidc"), postLogoutRedirectUris);

        // The browser never calls Keycloak from script (ADR-0006: the Host is the client), so no origin is allowed CORS.
        Assert.Empty(client.GetProperty("webOrigins").EnumerateArray());
    }

    [Fact]
    public void TheWebClient_PutsTheRealmRolesInTheIdToken_AsRoles()
    {
        // Task D4 maps the realm role sgc-admin to every permission. The Host keeps no access token (ADR-0006), so the role comes in the ID token.
        var mapper = Assert.Single(WebClient.GetProperty("protocolMappers").EnumerateArray());
        var config = mapper.GetProperty("config");

        Assert.Equal("oidc-usermodel-realm-role-mapper", mapper.GetProperty("protocolMapper").GetString());
        Assert.Equal("roles", config.GetProperty("claim.name").GetString());
        Assert.Equal("true", config.GetProperty("multivalued").GetString());
        Assert.Equal("true", config.GetProperty("id.token.claim").GetString());
    }

    [Fact]
    public void TheRealm_SendsItsEmailsToMailpit()
    {
        var smtp = Root.GetProperty("smtpServer");

        // Aspire puts its containers on one network, where a resource's name is its host name.
        Assert.Equal("mailpit", smtp.GetProperty("host").GetString());
        Assert.Equal("1025", smtp.GetProperty("port").GetString());
    }

    [Fact]
    public void TheDevUsers_CanSignIn_AndOnlyTheAdminHasSgcAdmin()
    {
        var users = Root.GetProperty("users").EnumerateArray().ToDictionary(user => user.GetProperty("username").GetString()!);

        Assert.Equal(["admin@demo.test", "author@demo.test", "outsider@demo.test", "reader@demo.test"], users.Keys.Order());
        foreach (var (username, user) in users)
        {
            Assert.Equal(username, user.GetProperty("email").GetString());
            Assert.True(user.GetProperty("enabled").GetBoolean());
            Assert.True(user.GetProperty("emailVerified").GetBoolean());
            var credential = Assert.Single(user.GetProperty("credentials").EnumerateArray());
            Assert.Equal("password", credential.GetProperty("type").GetString());
            Assert.False(credential.GetProperty("temporary").GetBoolean());
        }

        var admins = users.Where(user => user.Value.GetProperty("realmRoles").EnumerateArray().Any(role => role.GetString() == "sgc-admin")).Select(user => user.Key);
        Assert.Equal(["admin@demo.test"], admins);
    }

    // Phase 1 task D1 (ADR-0027): Identity's seeder keys the accounts SGC knows on the ids the file gives them, so the file and the seeder
    // must agree. Keycloak keeps them on import (DevRealmImportTests). The outsider is an account SGC never knows.
    [Fact]
    public void EachUser_HasAFixedId_AndTheAccountsSgcKnows_AreTheSeedersWithTheirIdsAndNames_ButNotTheOutsider()
    {
        var users = Root.GetProperty("users").EnumerateArray().ToList();
        var ids = users.Select(user => user.GetProperty("id").GetString()!).ToList();
        Assert.All(ids, id => Assert.True(Guid.TryParseExact(id, "D", out var guid) && guid.ToString() == id, $"'{id}' isn't a lowercase UUID."));
        Assert.Equal(ids.Count, ids.Distinct().Count());

        var known = users
            .Where(user => user.GetProperty("username").GetString() != "outsider@demo.test")
            .Select(user => new DevelopmentAccount(
                user.GetProperty("id").GetString()!,
                user.GetProperty("email").GetString()!,
                $"{user.GetProperty("firstName").GetString()} {user.GetProperty("lastName").GetString()}"));
        Assert.Equal(DevelopmentUsersSeeder.Accounts.OrderBy(account => account.Email), known.OrderBy(account => account.Email));
        Assert.DoesNotContain(DevelopmentUsersSeeder.Accounts, account => account.Email == "outsider@demo.test");
    }

    /// <summary>
    /// A development user's password, read from the realm file, so that the tests don't repeat it (<c>CLAUDE.md</c> rule 9: dev credentials
    /// live only in the realm file and the README).
    /// </summary>
    internal static string Password(string username) =>
        Root.GetProperty("users").EnumerateArray()
            .Single(user => user.GetProperty("username").GetString() == username)
            .GetProperty("credentials")[0].GetProperty("value").GetString()!;

    /// <summary>The realm file, found above the test's output folder. <see cref="KeycloakFixture"/> imports it too.</summary>
    internal static string RealmFilePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "deploy", "keycloak", "sgc-dev-realm.json");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException($"deploy/keycloak/sgc-dev-realm.json not found above {AppContext.BaseDirectory}.");
    }
}
