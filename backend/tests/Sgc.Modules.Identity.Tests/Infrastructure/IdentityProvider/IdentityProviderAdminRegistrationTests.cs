using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Tests.Infrastructure.IdentityProvider;

/// <summary>
/// Which adapter the port gets: Keycloak's for a realm's URL, and otherwise one that fails every call, since signing in works with any
/// OpenID Connect provider (ADR-0006) while inviting needs Keycloak (ADR-0027).
/// </summary>
public sealed class IdentityProviderAdminRegistrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("https://id.example.test/realms/sgc")]
    [InlineData("https://example.test/auth/realms/sgc/")]
    public void ARealmsUrl_GetsKeycloaksAdapter(string authority)
    {
        using var services = Services(authority, new RecordingLogger<UnsupportedIdentityProviderAdmin>());

        Assert.IsType<KeycloakIdentityProviderAdmin>(services.GetRequiredService<IIdentityProviderAdmin>());
    }

    [Theory]
    [InlineData("https://login.example.test/2b1e7f5c-0b2d-4f8e-9c51-0d4a6c1f3e77/v2.0")]
    [InlineData("https://id.example.test/application/o/sgc/")]
    [InlineData("https://id.example.test/realms/")]
    public async Task AnotherProvidersUrl_GetsAnAdapterThatFailsEveryCall_WithAnErrorThatNamesTheCause(string authority)
    {
        var logger = new RecordingLogger<UnsupportedIdentityProviderAdmin>();
        using var services = Services(authority, logger);
        var admin = services.GetRequiredService<IIdentityProviderAdmin>();

        Error?[] errors =
        [
            (await admin.CreateOrFindUserAsync(new NewProviderUser("marie.joseph@demo.test", "Marie", "Joseph", "fr"), Ct)).Error,
            (await admin.SendSetUpEmailAsync("6b3ecb02", TimeSpan.FromDays(7), Ct)).Error,
            (await admin.SetEnabledAsync("6b3ecb02", enabled: false, Ct)).Error,
            (await admin.EndSessionsAsync("6b3ecb02", Ct)).Error,
        ];

        Assert.IsType<UnsupportedIdentityProviderAdmin>(admin);
        Assert.All(errors, error => Assert.Equal("identity.provider.unavailable", error?.Code));
        Assert.Equal(4, logger.Entries.Count);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Contains("IdentityProvider:Authority isn't a realm's URL", entry.Message, StringComparison.Ordinal);
        });
        Assert.Contains(logger.Entries, entry => entry.Message.StartsWith("DisableUser needs the Admin API of a Keycloak realm", StringComparison.Ordinal));
    }

    private static ServiceProvider Services(string authority, RecordingLogger<UnsupportedIdentityProviderAdmin> logger)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton<ILogger<UnsupportedIdentityProviderAdmin>>(logger);
        services.Configure<IdentityProviderOptions>(options =>
        {
            options.Authority = authority;
            options.ClientId = "sgc-web";
            options.Admin.ClientSecret = "admin-secret";
        });
        services.AddIdentityProviderAdmin();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
