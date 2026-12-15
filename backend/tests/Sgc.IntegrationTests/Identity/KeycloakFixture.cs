using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// A real Keycloak with the development realm (<c>deploy/keycloak/sgc-dev-realm.json</c>, task D1), as the AppHost starts it,
/// for the tests that sign in through the backend-for-frontend (task D2). The client secret is generated per run, as the AppHost does.
/// </summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    // The image of the local environment (AppHost.cs): keep the two equal.
    internal const string Image = "quay.io/keycloak/keycloak:26.8.2";

    private const ushort HttpPort = 8080;
    private const ushort ManagementPort = 9000;

    // Generated per run, for the Admin API calls of the tests only.
    private readonly string _adminPassword = Guid.NewGuid().ToString("N");

    public KeycloakFixture()
    {
        Container = new ContainerBuilder(Image)
            .WithCommand("start-dev", "--import-realm")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", _adminPassword)
            .WithEnvironment("KC_HEALTH_ENABLED", "true")
            .WithEnvironment("SGC_WEB_CLIENT_SECRET", ClientSecret)
            .WithResourceMapping(FilePath.Of(DevRealmTests.RealmFilePath()), DirectoryPath.Of("/opt/keycloak/data/import"))
            .WithPortBinding(HttpPort, assignRandomHostPort: true)
            .WithPortBinding(ManagementPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(ManagementPort).ForPath("/health/ready")))
            .Build();
    }

    public IContainer Container { get; }

    /// <summary>The secret of the client <c>sgc-web</c>, which Keycloak reads from <c>SGC_WEB_CLIENT_SECRET</c> on import.</summary>
    public string ClientSecret { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The realm's issuer, which is also the OpenID Connect authority: Keycloak builds it from the URL it's called on.</summary>
    public string Authority => $"{BaseAddress}/realms/sgc-dev";

    private string BaseAddress => $"http://{Container.Hostname}:{Container.GetMappedPublicPort(HttpPort)}";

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

    /// <summary>The realm's users as Keycloak stores them, read through its Admin API: each one's id and username.</summary>
    public async Task<IReadOnlyDictionary<string, string>> UserIdsByUsernameAsync(CancellationToken ct)
    {
        using var admin = await AdminClientAsync(ct);
        var users = await admin.GetFromJsonAsync<JsonElement>("/admin/realms/sgc-dev/users?briefRepresentation=true&max=100", ct);
        return users.EnumerateArray().ToDictionary(user => user.GetProperty("username").GetString()!, user => user.GetProperty("id").GetString()!);
    }

    public ValueTask InitializeAsync() => new(Container.StartAsync());

    // A client of the Admin API, signed in as the bootstrap administrator of the master realm.
    private async Task<HttpClient> AdminClientAsync(CancellationToken ct)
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

    public ValueTask DisposeAsync() => Container.DisposeAsync();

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
