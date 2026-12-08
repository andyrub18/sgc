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

    public KeycloakFixture()
    {
        Container = new ContainerBuilder(Image)
            .WithCommand("start-dev", "--import-realm")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", Guid.NewGuid().ToString("N")) // generated per run, never used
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
    public string Authority => $"http://{Container.Hostname}:{Container.GetMappedPublicPort(HttpPort)}/realms/sgc-dev";

    public ValueTask InitializeAsync() => new(Container.StartAsync());

    public ValueTask DisposeAsync() => Container.DisposeAsync();
}
