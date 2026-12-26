using System.Text.Json;
using System.Text.RegularExpressions;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The development realm that the AppHost's Keycloak imports (task D1, ADR-0006): <c>deploy/keycloak/sgc-dev-realm.json</c>.
/// Keycloak imports it only when the realm doesn't exist yet, and nothing else reads it, so a mistake would only show up by hand.
/// These tests read the file itself and need no Keycloak.
/// </summary>
public sealed class DevRealmTests
{
    private static readonly string[] _devOrigins = ["http://localhost:3000", "https://localhost:7180", "http://localhost:5180"];

    // Keycloak 26's grants that are off unless an attribute turns them on.
    private static readonly string[] _grantAttributes = ["oauth2.device.authorization.grant.enabled", "oidc.ciba.grant.enabled", "standard.token.exchange.enabled"];

    private static readonly Lazy<JsonDocument> _realm = new(() => JsonDocument.Parse(File.ReadAllText(RealmFilePath())));

    private static JsonElement Root => _realm.Value.RootElement;

    private static JsonElement WebClient => Client("sgc-web");

    private static JsonElement AdminApiClient => Client("sgc-admin-api");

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

        AssertOtherGrantsOff(client);
    }

    [Fact]
    public void TheRealm_HasTheWebClientAndTheAdminApiClient_AndNoOther()
    {
        Assert.Equal(["sgc-admin-api", "sgc-web"], Root.GetProperty("clients").EnumerateArray().Select(client => client.GetProperty("clientId").GetString()).Order());
    }

    // Phase 1 task D2 (ADR-0027): the Host calls the Admin API as this client's service account, and it can do nothing else:
    // no browser flow, no password grant, and no role in its tokens beyond what its scope allows.
    [Fact]
    public void TheAdminApiClient_IsConfidential_WithAServiceAccountAndNoOtherFlow()
    {
        var client = AdminApiClient;

        Assert.False(client.GetProperty("publicClient").GetBoolean());
        Assert.Equal("client-secret", client.GetProperty("clientAuthenticatorType").GetString());
        Assert.True(client.GetProperty("serviceAccountsEnabled").GetBoolean());
        Assert.False(client.GetProperty("standardFlowEnabled").GetBoolean());
        Assert.False(client.GetProperty("implicitFlowEnabled").GetBoolean());
        Assert.False(client.GetProperty("directAccessGrantsEnabled").GetBoolean());
        Assert.False(client.GetProperty("fullScopeAllowed").GetBoolean());
        Assert.Empty(client.GetProperty("redirectUris").EnumerateArray());
        Assert.Empty(client.GetProperty("webOrigins").EnumerateArray());
        Assert.False(client.TryGetProperty("protocolMappers", out _));
        AssertOtherGrantsOff(client);
    }

    // Since Keycloak 26.8.2 the Admin API takes only a token with the scope kc-admin-api, which adds its URL as the audience: every call is a 401
    // without it (IdentityProviderAdminTests). basic adds the subject, and nothing else goes in: no profile, email or roles.
    [Fact]
    public void TheAdminApiClient_HasTheClientScopesKcAdminApiAndBasic_AndNoOther()
    {
        var client = AdminApiClient;

        Assert.Equal(["basic", "kc-admin-api"], client.GetProperty("defaultClientScopes").EnumerateArray().Select(scope => scope.GetString()).Order());
        Assert.Empty(client.GetProperty("optionalClientScopes").EnumerateArray());

        // A realm default would give the Admin API's audience to every client created later.
        Assert.False(Root.TryGetProperty("defaultDefaultClientScopes", out _));
        Assert.False(Root.TryGetProperty("defaultOptionalClientScopes", out _));
    }

    [Fact]
    public void TheAdminApiClientSecret_IsTheAppHostsVariable_NeverAValue()
    {
        // The AppHost generates the secret and passes it to Keycloak as SGC_ADMIN_API_CLIENT_SECRET, which Keycloak substitutes on import.
        Assert.Equal("${SGC_ADMIN_API_CLIENT_SECRET}", AdminApiClient.GetProperty("secret").GetString());
    }

    // ADR-0027: the role manage-users of realm-management and nothing else. The Admin API counts a role that the service account holds and that
    // the client's scope includes, so with fullScopeAllowed off the role is in both: without the scope mapping every call is a 403.
    [Fact]
    public void TheAdminApiServiceAccount_HoldsManageUsersAlone_AndItsClientHasItInScope()
    {
        var account = Assert.Single(Root.GetProperty("users").EnumerateArray(), IsServiceAccount);

        Assert.Equal("service-account-sgc-admin-api", account.GetProperty("username").GetString());
        Assert.Equal("sgc-admin-api", account.GetProperty("serviceAccountClientId").GetString());
        Assert.True(account.GetProperty("enabled").GetBoolean());
        Assert.False(account.TryGetProperty("realmRoles", out _));
        Assert.False(account.TryGetProperty("credentials", out _));
        var clientRoles = account.GetProperty("clientRoles");
        Assert.Equal(["realm-management"], clientRoles.EnumerateObject().Select(roles => roles.Name));
        Assert.Equal(["manage-users"], clientRoles.GetProperty("realm-management").EnumerateArray().Select(role => role.GetString()));

        var scopeMappings = Root.GetProperty("clientScopeMappings");
        Assert.Equal(["realm-management"], scopeMappings.EnumerateObject().Select(mappings => mappings.Name));
        var mapping = Assert.Single(scopeMappings.GetProperty("realm-management").EnumerateArray());
        Assert.Equal("sgc-admin-api", mapping.GetProperty("client").GetString());
        Assert.Equal(["manage-users"], mapping.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        Assert.False(Root.TryGetProperty("scopeMappings", out _));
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
    public void TheWebClientsHomeUrl_IsTheWebAppsOrigin()
    {
        // The invitation's email names the web client without a redirect URI (D3, ADR-0027): Keycloak's last page links to this URL, to sign in.
        Assert.Equal("", WebClient.GetProperty("rootUrl").GetString());
        Assert.Equal($"{_devOrigins[0]}/", WebClient.GetProperty("baseUrl").GetString());
    }

    [Fact]
    public void TheRealm_HasNoRoleOfItsOwn_AndTheWebClientPutsNoneInItsTokens()
    {
        // SGC assigns its roles itself (ADR-0007, Phase 1 task C7): a realm role would decide nothing, and the session would carry it for nothing.
        Assert.False(Root.TryGetProperty("roles", out _));
        Assert.False(WebClient.TryGetProperty("protocolMappers", out _));
    }

    [Fact]
    public void TheRealm_SendsItsEmailsToMailpit()
    {
        var smtp = Root.GetProperty("smtpServer");

        // Aspire puts its containers on one network, where a resource's name is its host name.
        Assert.Equal("mailpit", smtp.GetProperty("host").GetString());
        Assert.Equal("1025", smtp.GetProperty("port").GetString());
    }

    // The invitation's text (Phase 1 task D8, ADR-0027). IdentityProviderAdminTests reads the emails Keycloak makes of it.

    [Fact]
    public void TheRealm_SpeaksSgcsLanguages_FrenchByDefault_AndItsTextsHaveTheSameKeysInEach()
    {
        Assert.True(Root.GetProperty("internationalizationEnabled").GetBoolean());
        Assert.Equal(Locales.Supported, Root.GetProperty("supportedLocales").EnumerateArray().Select(locale => locale.GetString()));
        Assert.Equal(Locales.French, Root.GetProperty("defaultLocale").GetString());

        var texts = Root.GetProperty("localizationTexts");
        Assert.Equal(Locales.Supported, texts.EnumerateObject().Select(language => language.Name));

        // The email, and the name of Haitian Creole in the list of languages on Keycloak's pages, which would show "ht": Keycloak has no text of its own for it.
        // A text applies to Keycloak's pages as well as its emails, so any other key here changes the pages too.
        Assert.All(
            texts.EnumerateObject(),
            language => Assert.Equal(["executeActionsBody", "executeActionsBodyHtml", "executeActionsSubject", "locale_ht"], language.Value.EnumerateObject().Select(text => text.Name).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void EachText_IsWhatKeycloaksMessageFormatExpects()
    {
        foreach (var language in Locales.Supported)
        {
            // An apostrophe alone disappears, and hides the values that follow it: they are doubled.
            Assert.All(["executeActionsSubject", "executeActionsBody", "executeActionsBodyHtml", "locale_ht"], key =>
                Assert.DoesNotContain("'", Text(language, key).Replace("''", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal));

            // Keycloak gives the subject no value.
            Assert.DoesNotContain("{", Text(language, "executeActionsSubject"), StringComparison.Ordinal);

            // The link, the organization ({2}, the realm's display name) and the lifetime: {4}, Keycloak's own words, or in Creole {1}, the minutes.
            var lifetime = language == Locales.HaitianCreole ? CreoleLifetime : "{4}";
            foreach (var key in new[] { "executeActionsBody", "executeActionsBodyHtml" })
            {
                var body = Text(language, key);
                Assert.All(["{0}", "{2}", lifetime], value => Assert.Single(Regex.Matches(body, Regex.Escape(value))));
                Assert.DoesNotContain("{", body.Replace("{0}", "", StringComparison.Ordinal).Replace("{2}", "", StringComparison.Ordinal).Replace(lifetime, "", StringComparison.Ordinal), StringComparison.Ordinal);
            }

            Assert.Contains("<a href=\"{0}\">", Text(language, "executeActionsBodyHtml"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheDevUsers_CanSignIn_WithTheRealmsDefaultRolesOnly()
    {
        var users = Accounts().ToDictionary(user => user.GetProperty("username").GetString()!);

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

        Assert.All(users.Values, user => Assert.Equal(["default-roles-sgc-dev"], user.GetProperty("realmRoles").EnumerateArray().Select(role => role.GetString())));
    }

    // Phase 1 task D1 (ADR-0027): Identity's seeder keys the accounts SGC knows on the ids the file gives them, so the file and the seeder
    // must agree. Keycloak keeps them on import (DevRealmImportTests). The outsider is an account SGC never knows.
    [Fact]
    public void EachUser_HasAFixedId_AndTheAccountsSgcKnows_AreTheSeedersWithTheirIdsAndNames_ButNotTheOutsider()
    {
        var users = Accounts().ToList();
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

        // Access's seeder gives Tenant Admin to one of them (C7).
        Assert.Contains(DevelopmentUsersSeeder.Accounts, account => account.Email == DevelopmentRolesSeeder.AdministratorEmail);
    }

    /// <summary>One of the realm's texts, as the file has it: a pattern of Java's <c>MessageFormat</c>.</summary>
    internal static string Text(string language, string key) => Root.GetProperty("localizationTexts").GetProperty(language).GetProperty(key).GetString()!;

    /// <summary>
    /// The link's lifetime in Creole, from its minutes ({1}): in whole days, rounded down, up to 30. Keycloak words {4} itself, "7 jours" in French since
    /// it has no Creole, and ignores a realm's text for the unit (26.8.2: <c>LinkExpirationFormatterMethod</c> gets the theme's messages only).
    /// </summary>
    internal static string CreoleLifetime { get; } =
        $"{{1,choice,0#mwens pase yon jou|{string.Join('|', Enumerable.Range(1, 30).Select(days => $"{days * 24 * 60}#{days} jou"))}|{31 * 24 * 60}#plis pase 30 jou}}";

    /// <summary>The realm file's accounts, which people sign in with: its users but the admin API client's service account.</summary>
    internal static IEnumerable<JsonElement> Accounts() => Root.GetProperty("users").EnumerateArray().Where(user => !IsServiceAccount(user));

    private static bool IsServiceAccount(JsonElement user) => user.TryGetProperty("serviceAccountClientId", out _);

    private static JsonElement Client(string clientId) =>
        Assert.Single(Root.GetProperty("clients").EnumerateArray(), client => client.GetProperty("clientId").GetString() == clientId);

    private static void AssertOtherGrantsOff(JsonElement client)
    {
        var attributes = client.TryGetProperty("attributes", out var found) ? found : default;
        foreach (var grant in _grantAttributes)
        {
            Assert.True(
                attributes.ValueKind != JsonValueKind.Object || !attributes.TryGetProperty(grant, out var enabled) || enabled.GetString() == "false",
                $"{grant} is on.");
        }
    }

    /// <summary>
    /// A development user's password, read from the realm file, so that the tests don't repeat it (<c>CLAUDE.md</c> rule 9: dev credentials
    /// live only in the realm file and the README).
    /// </summary>
    internal static string Password(string username) =>
        Root.GetProperty("users").EnumerateArray()
            .Single(user => user.GetProperty("username").GetString() == username)
            .GetProperty("credentials")[0].GetProperty("value").GetString()!;

    /// <summary>A development account's fixed id, the subject of its tokens, read from the realm file (Phase 1 task D1).</summary>
    internal static string Subject(string username) =>
        Accounts().Single(user => user.GetProperty("username").GetString() == username).GetProperty("id").GetString()!;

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
