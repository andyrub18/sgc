using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// A real Keycloak with the development realm (<c>deploy/keycloak/sgc-dev-realm.json</c>, task D1), as the AppHost starts it,
/// for the tests that sign in through the backend-for-frontend (task D2) and the contract tests of the admin port (Phase 1 task D2).
/// The clients' secrets are generated per run, as the AppHost does. Mailpit receives the realm's emails, at <c>mailpit:1025</c> on a network
/// of their own, as on the AppHost's.
/// </summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    // The images of the local environment (AppHost.cs): keep them equal.
    internal const string Image = "quay.io/keycloak/keycloak:26.8.2";
    private const string MailpitImage = "axllent/mailpit:v1.34.1";

    private const ushort HttpPort = 8080;
    private const ushort ManagementPort = 9000;
    private const ushort MailpitHttpPort = 8025;

    // Generated per run, for the Admin API calls of the tests only.
    private readonly string _adminPassword = Guid.NewGuid().ToString("N");

    private readonly INetwork _network;

    public KeycloakFixture()
    {
        _network = new NetworkBuilder().Build();

        // The realm sends its emails to the host name mailpit (DevRealmTests), which the network alias gives this container.
        Mailpit = new ContainerBuilder(MailpitImage)
            .WithNetwork(_network)
            .WithNetworkAliases("mailpit")
            .WithPortBinding(MailpitHttpPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(MailpitHttpPort).ForPath("/readyz")))
            .Build();

        Container = new ContainerBuilder(Image)
            .WithCommand("start-dev", "--import-realm")
            .WithNetwork(_network)
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", _adminPassword)
            .WithEnvironment("KC_HEALTH_ENABLED", "true")
            .WithEnvironment("SGC_WEB_CLIENT_SECRET", ClientSecret)
            .WithEnvironment("SGC_ADMIN_API_CLIENT_SECRET", AdminApiClientSecret)
            .WithResourceMapping(FilePath.Of(DevRealmTests.RealmFilePath()), DirectoryPath.Of("/opt/keycloak/data/import"))
            .WithPortBinding(HttpPort, assignRandomHostPort: true)
            .WithPortBinding(ManagementPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(ManagementPort).ForPath("/health/ready")))
            .Build();
    }

    public IContainer Container { get; }

    /// <summary>Mailpit, which receives the realm's emails (<see cref="EmailsToAsync"/>).</summary>
    public IContainer Mailpit { get; }

    /// <summary>The secret of the client <c>sgc-web</c>, which Keycloak reads from <c>SGC_WEB_CLIENT_SECRET</c> on import.</summary>
    public string ClientSecret { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The secret of the client <c>sgc-admin-api</c> (Phase 1 task D2), which Keycloak reads from <c>SGC_ADMIN_API_CLIENT_SECRET</c> on import.</summary>
    public string AdminApiClientSecret { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The realm's issuer, which is also the OpenID Connect authority: Keycloak builds it from the URL it's called on.</summary>
    public string Authority => $"{BaseAddress}/realms/sgc-dev";

    /// <summary>Keycloak's own URL, below which are the realm's issuer (<see cref="Authority"/>) and the Admin API.</summary>
    public string BaseAddress => $"http://{Container.Hostname}:{Container.GetMappedPublicPort(HttpPort)}";

    private string MailpitAddress => $"http://{Mailpit.Hostname}:{Mailpit.GetMappedPublicPort(MailpitHttpPort)}";

    /// <summary>
    /// Makes Keycloak put a claim with a fixed value in the ID tokens of <c>sgc-web</c>, through its Admin API, until the result is disposed:
    /// a provider that sends claims SGC doesn't expect.
    /// </summary>
    public async Task<IAsyncDisposable> AddIdTokenClaimAsync(string name, string value, CancellationToken ct)
    {
        var admin = await AdminClientAsync(ct);
        try
        {
            var clients = await admin.GetFromJsonAsync<JsonElement>("/admin/realms/sgc-dev/clients?clientId=sgc-web", ct);
            using var created = await admin.PostAsJsonAsync(
                $"/admin/realms/sgc-dev/clients/{clients[0].GetProperty("id").GetString()}/protocol-mappers/models",
                new
                {
                    name = $"test {name}",
                    protocol = "openid-connect",
                    protocolMapper = "oidc-hardcoded-claim-mapper",
                    config = new Dictionary<string, string>
                    {
                        ["claim.name"] = name,
                        ["claim.value"] = value,
                        ["jsonType.label"] = "String",
                        ["id.token.claim"] = "true",
                        ["access.token.claim"] = "false",
                        ["userinfo.token.claim"] = "false",
                    },
                },
                ct);
            created.EnsureSuccessStatusCode();
            return new AdminChange(admin, created.Headers.Location!);
        }
        catch
        {
            admin.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The ids Keycloak gave the users with these usernames, read through its Admin API; one it doesn't have is left out.
    /// It asks for each by name: a list of the realm's users comes in pages, and the tests that share this Keycloak add hundreds.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> UserIdsByUsernameAsync(IEnumerable<string> usernames, CancellationToken ct)
    {
        using var admin = await AdminClientAsync(ct);
        var ids = new Dictionary<string, string>();
        foreach (var username in usernames)
        {
            var found = await admin.GetFromJsonAsync<JsonElement>(
                $"/admin/realms/sgc-dev/users?briefRepresentation=true&exact=true&username={Uri.EscapeDataString(username)}", ct);
            foreach (var user in found.EnumerateArray())
            {
                ids.Add(user.GetProperty("username").GetString()!, user.GetProperty("id").GetString()!);
            }
        }

        return ids;
    }

    public async ValueTask InitializeAsync()
    {
        await _network.CreateAsync();
        await Mailpit.StartAsync();
        await Container.StartAsync();
    }

    /// <summary>
    /// The emails Mailpit received for <paramref name="address"/>, oldest first, once there are at least <paramref name="count"/>
    /// or 10 seconds have passed: Keycloak hands an email to Mailpit before it answers, and Mailpit stores it a moment later.
    /// </summary>
    public async Task<IReadOnlyList<ReceivedEmail>> EmailsToAsync(string address, int count, CancellationToken ct)
    {
        using var mailpit = new HttpClient { BaseAddress = new Uri(MailpitAddress) };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (true)
        {
            var found = await mailpit.GetFromJsonAsync<JsonElement>($"/api/v1/search?query={Uri.EscapeDataString($"to:\"{address}\"")}", ct);
            var ids = found.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("ID").GetString()!).ToList();
            if (ids.Count >= count || DateTimeOffset.UtcNow > deadline)
            {
                var emails = new List<ReceivedEmail>();
                foreach (var id in ids)
                {
                    var message = await mailpit.GetFromJsonAsync<JsonElement>($"/api/v1/message/{id}", ct);
                    emails.Add(new ReceivedEmail(
                        message.GetProperty("Subject").GetString()!,
                        message.GetProperty("Text").GetString()!,
                        message.GetProperty("HTML").GetString()!,
                        DateTimeOffset.Parse(message.GetProperty("Date").GetString()!, System.Globalization.CultureInfo.InvariantCulture)));
                }

                return [.. emails.OrderBy(email => email.Date)];
            }

            await Task.Delay(200, ct);
        }
    }

    /// <summary>A client of the Admin API, signed in as the bootstrap administrator of the master realm, for a test to set up or check the realm.</summary>
    internal async Task<HttpClient> AdminClientAsync(CancellationToken ct)
    {
        var admin = new HttpClient { BaseAddress = new Uri(BaseAddress) };
        try
        {
            using var token = await admin.PostAsync(
                "/realms/master/protocol/openid-connect/token",
                new FormUrlEncodedContent(
                [
                    KeyValuePair.Create("grant_type", "password"),
                    KeyValuePair.Create("client_id", "admin-cli"),
                    KeyValuePair.Create("username", "admin"),
                    KeyValuePair.Create("password", _adminPassword),
                ]),
                ct);
            token.EnsureSuccessStatusCode();
            var accessToken = (await token.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("access_token").GetString();
            admin.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            return admin;
        }
        catch
        {
            admin.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Container.DisposeAsync();
        await Mailpit.DisposeAsync();
        await _network.DisposeAsync();
    }

    // Undoes a change made through the Admin API: deletes the resource it created.
    private sealed class AdminChange(HttpClient admin, Uri created) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            using (admin)
            {
                using var deleted = await admin.DeleteAsync(created);
                deleted.EnsureSuccessStatusCode();
            }
        }
    }
}

/// <summary>An email Mailpit received: its subject, its text and HTML bodies, and when it was sent.</summary>
public sealed record ReceivedEmail(string Subject, string Text, string Html, DateTimeOffset Date);
