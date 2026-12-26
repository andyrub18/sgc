using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The contract of the identity provider's admin port (ADR-0013 rule 5, ADR-0027, Phase 1 task D2) against the pinned Keycloak and the development realm:
/// what each method does in Keycloak, what Keycloak's refusals become, and what the realm lets the client <c>sgc-admin-api</c> do.
/// Run with each Keycloak upgrade, they catch a change of the Admin API here rather than in an invitation, as 26.8.2's audience check would have been.
/// </summary>
/// <remarks>
/// The port is built as the Host builds it (<c>AddIdentityProviderAdmin</c>), with its logs recorded. Each test works on users and clients of its own,
/// with addresses no other test uses, so they share one Keycloak with the sign-in tests.
/// </remarks>
[Collection(WithKeycloak.Name)]
public sealed partial class IdentityProviderAdminTests(KeycloakFixture keycloak)
{
    private const string Realm = "/admin/realms/sgc-dev";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateOrFindUser_CreatesTheUser_WithoutAPassword_AndRequiredToChooseOne()
    {
        await using var port = Port();
        var email = NewAddress();

        var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", "fr"), Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Created);
        var user = await KeycloakUserAsync(result.Value.Subject);
        Assert.Equal(result.Value.Subject, user.GetProperty("id").GetString());

        // Keycloak keeps addresses and usernames in lowercase.
        Assert.Equal(email.ToLowerInvariant(), user.GetProperty("username").GetString());
        Assert.Equal(email.ToLowerInvariant(), user.GetProperty("email").GetString());
        Assert.Equal("Marie", user.GetProperty("firstName").GetString());
        Assert.Equal("Joseph", user.GetProperty("lastName").GetString());
        Assert.True(user.GetProperty("enabled").GetBoolean());
        Assert.False(user.GetProperty("emailVerified").GetBoolean());
        Assert.Equal(["UPDATE_PASSWORD"], user.GetProperty("requiredActions").EnumerateArray().Select(action => action.GetString()));
        Assert.Equal(["fr"], user.GetProperty("attributes").GetProperty("locale").EnumerateArray().Select(locale => locale.GetString()));
        Assert.Empty((await AdminGetAsync($"{Realm}/users/{result.Value.Subject}/credentials")).EnumerateArray());
    }

    // ADR-0027: an invitation that failed after Keycloak created the user (or whose answer was lost) is tried again, and must reuse that user.
    [Fact]
    public async Task CreateOrFindUser_FindsTheUserAnEarlierCallCreated_WhateverTheCaseOfTheAddress_AndChangesNothing()
    {
        await using var port = Port();
        var email = NewAddress();
        var first = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", "fr"), Ct);

        var again = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email.ToUpperInvariant(), "Jean", "Pierre", "en"), Ct);

        Assert.True(again.IsSuccess);
        Assert.Equal(first.Value.Subject, again.Value.Subject);
        Assert.False(again.Value.Created);
        var user = await KeycloakUserAsync(first.Value.Subject);
        Assert.Equal("Marie", user.GetProperty("firstName").GetString());
        Assert.Equal(["fr"], user.GetProperty("attributes").GetProperty("locale").EnumerateArray().Select(locale => locale.GetString()));
    }

    [Fact]
    public async Task CreateOrFindUser_WithDataKeycloakRefuses_IsRefused_AndCreatesNoUser()
    {
        await using var port = Port();
        var email = NewAddress();

        // Keycloak's user profile keeps a name to 255 characters.
        var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, new string('a', 256), "Joseph", "fr"), Ct);

        Assert.Equal("identity.provider.refused", result.Error?.Code);
        Assert.Empty((await AdminGetAsync($"{Realm}/users?email={Uri.EscapeDataString(email)}&exact=true")).EnumerateArray());

        // The log names the field and Keycloak's key, never the value, which Keycloak's answer quotes in its params.
        Assert.Contains(port.Logs.Entries, entry => entry.Message.Contains("firstName error-invalid-length-too-long", StringComparison.Ordinal));
        Assert.DoesNotContain(port.Logs.Entries, entry => entry.Message.Contains(new string('a', 256), StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateOrFindUser_RefusesANameWithACharacterTheInvitationRefuses_AndTakesOneWithEveryOther()
    {
        // The invitation refuses these characters itself (InviteUser.PersonName, D3), with a field's code: they must be the ones Keycloak's
        // validator person-name-prohibited-characters refuses, or an invitation would fail with identity.provider.refused, or refuse a name for nothing.
        await using var port = Port();
        char[] candidates = [.. Enumerable.Range(0x20, 0x7F - 0x20).Select(code => (char)code), .. "§éÉèçñÑüßøÆœ’«»"];
        var refused = candidates.Where(character => !InviteUser.PersonName().IsMatch($"A{character}b")).ToList();

        Assert.Equal("<>&\"$%!#?§;*~/\\|^=[]{}()".Order(), refused.Order());
        foreach (var character in refused)
        {
            var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(NewAddress(), $"Marie{character}", "Joseph", "fr"), Ct);
            Assert.True(result.Error?.Code == "identity.provider.refused", $"Keycloak took '{character}'.");
        }

        var taken = new string([.. candidates.Except(refused)]).Trim();
        var accepted = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(NewAddress(), taken, taken, "fr"), Ct);
        Assert.True(accepted.IsSuccess, accepted.Error?.Code);
        var user = await KeycloakUserAsync(accepted.Value.Subject);
        Assert.Equal((taken, taken), (user.GetProperty("firstName").GetString(), user.GetProperty("lastName").GetString()));
    }

    [Fact]
    public async Task CreateOrFindUser_TakesEveryAddressSgcTakes_AndRefusesTheOnesItRefusesForKeycloak()
    {
        // An address that a people file's dry run accepts (D7) mustn't fail with identity.provider.refused in the commit: every character that
        // EmailAddress.IsValid takes, in the local part and in the domain, and the longest address, are ones that Keycloak takes.
        await using var port = Port();
        var characters = Enumerable.Range(0x21, 0x180 - 0x21).Select(code => (char)code).ToList();
        var label = new string('b', 63);
        string[] taken =
        [
            .. characters.Select(character => $"a{character}b{Guid.NewGuid():N}@demo.test").Where(EmailAddress.IsValid),
            .. characters.Select(character => $"{Guid.NewGuid():N}@a{character}b.test").Where(EmailAddress.IsValid),
            $"{Guid.NewGuid():N}{new string('a', 32)}@{label}.{label}.{new string('c', 62)}",
        ];

        // 82 characters in the local part, the dot included. In the domain, 64, and the accented letters. Then the longest address.
        Assert.Equal(82, taken.Count(address => address.EndsWith("@demo.test", StringComparison.Ordinal)));
        Assert.InRange(taken.Length, 82 + 64 + 100, 82 + 64 + 200);
        foreach (var address in taken)
        {
            var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(address, "Marie", "Joseph", "fr"), Ct);
            Assert.True(result.IsSuccess, $"Keycloak refused {address}.");
        }

        var local = Guid.NewGuid().ToString("N");
        string[] refused =
        [
            .. "\"(),:;<>[\\]é".Select(character => $"{local}{character}b@demo.test"),
            $".{local}@demo.test", $"{local}.@demo.test", $"{local}..b@demo.test",
            $"{local}@-demo.test", $"{local}@demo-.test", $"{local}@de_mo.test", $"{local}@пример.test", $"{local}@İdemo.test",
            $"{local}{new string('a', 33)}@demo.test", $"{local}@b{label}.test", $"{local}{new string('a', 32)}@{label}.{label}.{label}",
        ];
        foreach (var address in refused)
        {
            Assert.False(EmailAddress.IsValid(address), address);
            var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(address, "Marie", "Joseph", "fr"), Ct);
            Assert.True(result.Error?.Code == "identity.provider.refused", $"Keycloak took {address}.");
        }
    }

    [Fact]
    public async Task SendSetUpEmail_SendsOneEmail_WhoseLinkVerifiesTheAddressAndSetsThePassword_ForTheLifespan()
    {
        await using var port = Port();
        var email = NewAddress();
        var user = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", "en"), Ct);
        var sentAt = DateTimeOffset.UtcNow;

        var result = await port.Admin.SendSetUpEmailAsync(user.Value.Subject, TimeSpan.FromHours(2), Ct);

        Assert.True(result.IsSuccess);
        var received = Assert.Single(await keycloak.EmailsToAsync(email, 1, Ct));

        // The link goes to Keycloak's action page, and carries the action token alone.
        var link = new Uri(ActionLink().Match(received.Text).Value);
        Assert.StartsWith($"{keycloak.Authority}/login-actions/action-token?", link.AbsoluteUri, StringComparison.Ordinal);
        var key = QueryHelpers.ParseQuery(link.Query)["key"].ToString();

        // The action token: the two actions, for this user, for the web client, whose home URL Keycloak's last page links back to (ADR-0027),
        // until the lifespan ends.
        var token = Payload(key);
        Assert.Equal("execute-actions", token.GetProperty("typ").GetString());
        Assert.Equal(user.Value.Subject, token.GetProperty("sub").GetString());
        Assert.Equal("sgc-web", token.GetProperty("azp").GetString());
        Assert.Equal(["VERIFY_EMAIL", "UPDATE_PASSWORD"], token.GetProperty("rqac").EnumerateArray().Select(action => action.GetString()));
        var expires = DateTimeOffset.FromUnixTimeSeconds(token.GetProperty("exp").GetInt64());
        Assert.InRange(expires, sentAt.AddHours(2).AddMinutes(-1), sentAt.AddHours(2).AddMinutes(1));
    }

    // Phase 1 task D8: the realm's texts (DevRealmTests checks the file), in the user's language, down to the link's lifetime.
    [Theory]
    [InlineData("fr", "Votre invitation à SGC", "7 jours")]
    [InlineData("ht", "Envitasyon ou pou SGC", "7 jou")]
    [InlineData("en", "Your SGC invitation", "7 days")]
    public async Task SendSetUpEmail_IsTheInvitation_InTheUsersLanguage(string language, string subject, string lifetime)
    {
        var received = await SetUpEmailAsync(language, TimeSpan.FromDays(7));

        var link = ActionLink().Match(received.Text).Value;
        Assert.Equal(subject, received.Subject);
        Assert.Equal(Expected("executeActionsBody"), received.Text.ReplaceLineEndings("\n").Trim());

        // Keycloak wraps the HTML in a page of the same language, and cleans it: the link gets a rel.
        var html = WebUtility.HtmlDecode(received.Html);
        Assert.Contains($"<html lang=\"{language}\"", html, StringComparison.Ordinal);
        Assert.Contains(Expected("executeActionsBodyHtml"), html.Replace(" rel=\"nofollow\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        string Expected(string key) => DevRealmTests.Text(language, key)
            .Replace("''", "'", StringComparison.Ordinal)
            .Replace("{0}", link, StringComparison.Ordinal)
            .Replace("{2}", "SGC (développement)", StringComparison.Ordinal)
            .Replace(language == "ht" ? DevRealmTests.CreoleLifetime : "{4}", lifetime, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(12, "mwens pase yon jou")]
    [InlineData(24, "1 jou")]
    [InlineData(36, "1 jou")]
    [InlineData(30 * 24, "30 jou")]
    [InlineData(31 * 24, "plis pase 30 jou")]
    public async Task SendSetUpEmail_InCreole_GivesTheLinksLifetimeInWholeDays_RoundedDown(int hours, string lifetime)
    {
        var received = await SetUpEmailAsync("ht", TimeSpan.FromHours(hours));

        Assert.Contains($" nan {lifetime}.", received.Text, StringComparison.Ordinal);
        Assert.Contains($" nan {lifetime}.", received.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendSetUpEmail_ToADisabledUser_IsRefused_AndSendsNothing()
    {
        await using var port = Port();
        var email = NewAddress();
        var user = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", "fr"), Ct);
        await port.Admin.SetEnabledAsync(user.Value.Subject, enabled: false, Ct);

        var result = await port.Admin.SendSetUpEmailAsync(user.Value.Subject, TimeSpan.FromDays(7), Ct);

        Assert.Equal("identity.provider.refused", result.Error?.Code);

        // Keycloak sends before it answers: once a later email has arrived, a refused one would have arrived first.
        var later = NewAddress();
        var other = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(later, "Jean", "Pierre", "fr"), Ct);
        await port.Admin.SendSetUpEmailAsync(other.Value.Subject, TimeSpan.FromDays(7), Ct);
        Assert.Single(await keycloak.EmailsToAsync(later, 1, Ct));
        Assert.Empty(await keycloak.EmailsToAsync(email, 0, Ct));
    }

    // Keycloak's PUT on a user has no partial form of its own: in 24.0.2, one that sent some fields cleared the names and the address.
    // The adapter sends `enabled` alone, so this guards each upgrade.
    [Fact]
    public async Task SetEnabled_ChangesOnlyEnabled_AndKeepsTheNamesTheAddressAndTheLocale()
    {
        await using var port = Port();
        var email = NewAddress();
        var user = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", "fr"), Ct);
        var before = await KeycloakUserAsync(user.Value.Subject);

        var disabled = await port.Admin.SetEnabledAsync(user.Value.Subject, enabled: false, Ct);
        var whileDisabled = await KeycloakUserAsync(user.Value.Subject);
        var enabled = await port.Admin.SetEnabledAsync(user.Value.Subject, enabled: true, Ct);
        var after = await KeycloakUserAsync(user.Value.Subject);

        Assert.True(disabled.IsSuccess);
        Assert.False(whileDisabled.GetProperty("enabled").GetBoolean());
        Assert.True(enabled.IsSuccess);
        Assert.True(after.GetProperty("enabled").GetBoolean());
        foreach (var state in (JsonElement[])[whileDisabled, after])
        {
            foreach (var property in (string[])["username", "email", "firstName", "lastName", "emailVerified", "requiredActions", "attributes"])
            {
                Assert.Equal(before.GetProperty(property).GetRawText(), state.GetProperty(property).GetRawText());
            }
        }
    }

    [Fact]
    public async Task EndSessions_EndsTheUsersSessionsAtKeycloak()
    {
        await using var port = Port();
        var email = NewAddress();
        var password = Guid.NewGuid().ToString("N");
        var subject = await CreateUserWithPasswordAsync(email, password);
        await SignInWithPasswordAsync(email, password);
        Assert.Single((await AdminGetAsync($"{Realm}/users/{subject}/sessions")).EnumerateArray());

        var result = await port.Admin.EndSessionsAsync(subject, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty((await AdminGetAsync($"{Realm}/users/{subject}/sessions")).EnumerateArray());
    }

    public static TheoryData<string> CallsOnAUser => ["send", "enable", "disable", "end sessions"];

    [Theory]
    [MemberData(nameof(CallsOnAUser))]
    public async Task ACallOnAUser_KeycloakDoesntHave_IsUserNotFound(string call)
    {
        await using var port = Port();
        var unknown = Guid.NewGuid().ToString();

        var result = call switch
        {
            "send" => await port.Admin.SendSetUpEmailAsync(unknown, TimeSpan.FromDays(7), Ct),
            "enable" => await port.Admin.SetEnabledAsync(unknown, enabled: true, Ct),
            "disable" => await port.Admin.SetEnabledAsync(unknown, enabled: false, Ct),
            _ => await port.Admin.EndSessionsAsync(unknown, Ct),
        };

        Assert.Equal("identity.provider.user_not_found", result.Error?.Code);
    }

    // ADR-0027: manage-users and nothing else. Keycloak's own check of 2026-12-12 found these refused; the realm must keep them so.
    [Fact]
    public async Task TheServiceAccount_ManagesUsers_AndIsRefusedClientsRolesTheRealmItsTextsAndMoreRights()
    {
        var token = await ClientTokenAsync("sgc-admin-api", keycloak.AdminApiClientSecret);
        var serviceAccount = Payload(token).GetProperty("sub").GetString();
        var realmManagement = (await AdminGetAsync($"{Realm}/clients?clientId=realm-management"))[0].GetProperty("id").GetString();
        var realmAdmin = await AdminGetAsync($"{Realm}/clients/{realmManagement}/roles/realm-admin");
        using var http = new HttpClient { BaseAddress = new Uri(keycloak.BaseAddress) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http.GetAsync($"{Realm}/users?max=1", Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(http.GetAsync($"{Realm}/clients", Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(http.GetAsync($"{Realm}/roles", Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(http.PutAsJsonAsync(Realm, new { displayName = "Changed" }, Ct)));
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await StatusAsync(http.PutAsync($"{Realm}/localization/fr/executeActionsSubject", new StringContent("Changed", Encoding.UTF8, "text/plain"), Ct)));
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await StatusAsync(http.PostAsJsonAsync($"{Realm}/users/{serviceAccount}/role-mappings/clients/{realmManagement}", new[] { realmAdmin }, Ct)));
    }

    // Keycloak 26.8.2: a token without the client scope kc-admin-api, and so without the Admin API's audience, gets 401 on every call.
    // Two clients that differ by that scope alone show that it's what makes the difference.
    [Fact]
    public async Task TheAdminApi_RefusesATokenWithoutTheClientScopeKcAdminApi()
    {
        var secret = Guid.NewGuid().ToString("N");
        await using var without = await AddServiceAccountClientAsync(secret, ["basic"]);
        await using var with = await AddServiceAccountClientAsync(secret, ["basic", "kc-admin-api"]);
        using var http = new HttpClient { BaseAddress = new Uri(keycloak.BaseAddress) };

        foreach (var (client, status) in (ValueTuple<TemporaryClient, HttpStatusCode>[])[(without, HttpStatusCode.Unauthorized), (with, HttpStatusCode.OK)])
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Realm}/users?max=1");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await ClientTokenAsync(client.ClientId, secret));
            Assert.Equal(status, await StatusAsync(http.SendAsync(request, Ct)));
        }
    }

    [Fact]
    public async Task AClientWithoutTheClientScopeKcAdminApi_IsUnavailable_AndTheLogSaysWhatToCheck()
    {
        var secret = Guid.NewGuid().ToString("N");
        await using var client = await AddServiceAccountClientAsync(secret, ["basic"]);
        await using var port = Port(options =>
        {
            options.Admin.ClientId = client.ClientId;
            options.Admin.ClientSecret = secret;
        });

        var result = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(NewAddress(), "Marie", "Joseph", "fr"), Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Contains(
            port.Logs.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains($"refused CreateUser with 401 to the client {client.ClientId}", StringComparison.Ordinal)
                && entry.Message.Contains("kc-admin-api", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWrongSecret_IsUnavailable_AndTheLogSaysWhatToCheck_WithoutTheSecret()
    {
        var wrong = Guid.NewGuid().ToString("N");
        await using var port = Port(options => options.Admin.ClientSecret = wrong);

        var result = await port.Admin.EndSessionsAsync(Guid.NewGuid().ToString(), Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Contains(
            port.Logs.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains("refused the credentials of the client sgc-admin-api (401", StringComparison.Ordinal)
                && entry.Message.Contains("IdentityProvider:Admin:ClientSecret", StringComparison.Ordinal));
        Assert.DoesNotContain(port.Logs.Entries, entry => entry.Message.Contains(wrong, StringComparison.Ordinal));
    }

    // The search by address puts it in the query string, which the HTTP client's logs, their scopes and its spans' url.full leave out since .NET 9,
    // as the logs leave out header values. The adapter's own logs name the operation, the status and the subject.
    [Fact]
    public async Task NoLogOrSpan_HoldsTheAddressTheNamesTheSecretOrAToken()
    {
        var urls = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.GetTagItem("url.full") is string url)
                {
                    urls.Enqueue(url);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        await using var port = Port();
        var email = NewAddress();
        var user = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Ysaline", "Beauvoir", "fr"), Ct);
        await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Ysaline", "Beauvoir", "fr"), Ct);
        await port.Admin.SendSetUpEmailAsync(user.Value.Subject, TimeSpan.FromDays(7), Ct);
        await port.Admin.SetEnabledAsync(user.Value.Subject, enabled: false, Ct);
        await port.Admin.SetEnabledAsync(user.Value.Subject, enabled: true, Ct);
        await port.Admin.EndSessionsAsync(user.Value.Subject, Ct);

        var entries = port.Logs.Entries.ToList();
        var scopes = port.Logs.Scopes.Select(scope => scope.Scope).ToList();

        // The HTTP client's own logs, scopes and spans are among those checked, the search by address included.
        Assert.Contains(entries, entry => entry.Category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal) && entry.Message.Contains("/users?*", StringComparison.Ordinal));
        Assert.Contains(scopes, scope => scope.Contains("/users?*", StringComparison.Ordinal));
        Assert.Contains(urls, url => url.EndsWith("/users?*", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Message.Contains(user.Value.Subject, StringComparison.Ordinal));
        foreach (var secretOrPersonal in (string[])[email, "Ysaline", "Beauvoir", keycloak.AdminApiClientSecret, "Bearer ", "eyJ"])
        {
            Assert.DoesNotContain(entries, entry => entry.Message.Contains(secretOrPersonal, StringComparison.OrdinalIgnoreCase)
                || entry.Exception?.ToString().Contains(secretOrPersonal, StringComparison.OrdinalIgnoreCase) == true);
            Assert.DoesNotContain(scopes, scope => scope.Contains(secretOrPersonal, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(urls, url => url.Contains(secretOrPersonal, StringComparison.OrdinalIgnoreCase));
        }
    }

    // Mixed case, which Keycloak lowers; the domain is the development realm's.
    private static string NewAddress() => $"Contract.{Guid.NewGuid():N}@Demo.Test";

    // The port as the Host builds it, against the fixture's Keycloak, with every log entry recorded.
    private TestPort Port(Action<IdentityProviderOptions>? configure = null)
    {
        var logs = new LogRecorder();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.Configure<IdentityProviderOptions>(options =>
        {
            options.Authority = keycloak.Authority;
            options.ClientId = "sgc-web";
            options.Admin.ClientSecret = keycloak.AdminApiClientSecret;
            configure?.Invoke(options);
        });
        services.AddIdentityProviderAdmin();
        return new TestPort(services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }), logs);
    }

    // The set-up email of a new user whose language this is.
    private async Task<ReceivedEmail> SetUpEmailAsync(string language, TimeSpan lifespan)
    {
        await using var port = Port();
        var email = NewAddress();
        var user = await port.Admin.CreateOrFindUserAsync(new NewProviderUser(email, "Marie", "Joseph", language), Ct);
        Assert.True((await port.Admin.SendSetUpEmailAsync(user.Value.Subject, lifespan, Ct)).IsSuccess);
        return Assert.Single(await keycloak.EmailsToAsync(email, 1, Ct));
    }

    private async Task<JsonElement> KeycloakUserAsync(string subject) => await AdminGetAsync($"{Realm}/users/{subject}");

    // A read through the Admin API as the bootstrap administrator, which may read anything.
    private async Task<JsonElement> AdminGetAsync(string path)
    {
        using var admin = await keycloak.AdminClientAsync(Ct);
        return await admin.GetFromJsonAsync<JsonElement>(path, Ct);
    }

    private async Task<string> CreateUserWithPasswordAsync(string email, string password)
    {
        using var admin = await keycloak.AdminClientAsync(Ct);
        using var created = await admin.PostAsJsonAsync(
            $"{Realm}/users",
            new
            {
                username = email,
                email,
                firstName = "Marie",
                lastName = "Joseph",
                enabled = true,
                emailVerified = true,
                credentials = new[] { new { type = "password", value = password, temporary = false } },
            },
            Ct);
        created.EnsureSuccessStatusCode();
        return created.Headers.Location!.Segments[^1];
    }

    // A Keycloak session for the user, without a browser: the password grant of the realm's own admin-cli, a public client that allows it.
    private async Task SignInWithPasswordAsync(string username, string password)
    {
        using var http = new HttpClient();
        using var signedIn = await http.PostAsync(
            new Uri($"{keycloak.Authority}/protocol/openid-connect/token"),
            new FormUrlEncodedContent(
            [
                KeyValuePair.Create("grant_type", "password"),
                KeyValuePair.Create("client_id", "admin-cli"),
                KeyValuePair.Create("username", username),
                KeyValuePair.Create("password", password),
            ]),
            Ct);
        signedIn.EnsureSuccessStatusCode();
    }

    // A service account's access token, as the adapter asks for it.
    private async Task<string> ClientTokenAsync(string clientId, string secret)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{keycloak.Authority}/protocol/openid-connect/token"))
        {
            Content = new FormUrlEncodedContent([KeyValuePair.Create("grant_type", "client_credentials")]),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));
        using var response = await http.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!;
    }

    // A client like sgc-admin-api, with these client scopes: a service account that holds manage-users, which the client has in scope.
    // Deleted when the result is disposed.
    private async Task<TemporaryClient> AddServiceAccountClientAsync(string secret, string[] clientScopes)
    {
        var clientId = $"contract-{Guid.NewGuid():N}";
        var admin = await keycloak.AdminClientAsync(Ct);
        try
        {
            using var created = await admin.PostAsJsonAsync(
                $"{Realm}/clients",
                new
                {
                    clientId,
                    publicClient = false,
                    secret,
                    standardFlowEnabled = false,
                    serviceAccountsEnabled = true,
                    fullScopeAllowed = false,
                    defaultClientScopes = clientScopes,
                },
                Ct);
            created.EnsureSuccessStatusCode();
            var id = created.Headers.Location!.Segments[^1];

            var realmManagement = (await admin.GetFromJsonAsync<JsonElement>($"{Realm}/clients?clientId=realm-management", Ct))[0].GetProperty("id").GetString();
            var manageUsers = await admin.GetFromJsonAsync<JsonElement>($"{Realm}/clients/{realmManagement}/roles/manage-users", Ct);
            var serviceAccount = (await admin.GetFromJsonAsync<JsonElement>($"{Realm}/clients/{id}/service-account-user", Ct)).GetProperty("id").GetString();
            using var granted = await admin.PostAsJsonAsync($"{Realm}/users/{serviceAccount}/role-mappings/clients/{realmManagement}", new[] { manageUsers }, Ct);
            granted.EnsureSuccessStatusCode();
            using var scoped = await admin.PostAsJsonAsync($"{Realm}/clients/{id}/scope-mappings/clients/{realmManagement}", new[] { manageUsers }, Ct);
            scoped.EnsureSuccessStatusCode();
            return new TemporaryClient(admin, clientId, new Uri($"{Realm}/clients/{id}", UriKind.Relative));
        }
        catch
        {
            admin.Dispose();
            throw;
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        return response.StatusCode;
    }

    // A JWT's payload, unverified: the tests only read what Keycloak put in it.
    private static JsonElement Payload(string jwt) =>
        JsonDocument.Parse(Base64UrlTextEncoder.Decode(jwt.Split('.')[1])).RootElement.Clone();

    [GeneratedRegex(@"https?://\S+/login-actions/action-token\?\S+")]
    private static partial Regex ActionLink();

    private sealed class TestPort(ServiceProvider services, LogRecorder logs) : IAsyncDisposable
    {
        public IIdentityProviderAdmin Admin { get; } = services.GetRequiredService<IIdentityProviderAdmin>();

        public LogRecorder Logs => logs;

        public ValueTask DisposeAsync() => services.DisposeAsync();
    }

    private sealed class TemporaryClient(HttpClient admin, string clientId, Uri location) : IAsyncDisposable
    {
        public string ClientId => clientId;

        public async ValueTask DisposeAsync()
        {
            using (admin)
            {
                using var deleted = await admin.DeleteAsync(location);
                deleted.EnsureSuccessStatusCode();
            }
        }
    }
}
