using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Infrastructure.Authentication;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>The identity provider's admin port and its Keycloak adapter (ADR-0027, ADR-0013, Phase 1 task D2).</summary>
internal static class IdentityProviderAdminRegistration
{
    /// <summary>
    /// How long a call of the port may take, all its requests to Keycloak included, and the timeout of the token's request, which no call owns:
    /// long enough for Keycloak to hand the set-up email to its SMTP server before it answers, short enough that an invitation fails
    /// with a message rather than hangs.
    /// </summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Registers <see cref="IIdentityProviderAdmin"/>, and checks <c>IdentityProvider:Admin:*</c> at startup: the client's secret is required (ADR-0027).
    /// The Admin API's URL comes from <c>IdentityProvider:Authority</c>, which <c>AddBffAuthentication</c> binds and checks too.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Nothing calls Keycloak at startup, and no health check does: the Host signs users in and serves every page without the admin API,
    /// and doesn't wait for Keycloak to start. A wrong secret shows at the first call, in the log.</item>
    /// <item>An authority that isn't a Keycloak realm's URL doesn't stop the Host, since signing in works with any OpenID Connect provider (ADR-0006):
    /// the port is then <see cref="UnsupportedIdentityProviderAdmin"/>, which fails every call with an error in the log.</item>
    /// </list>
    /// </remarks>
    public static IServiceCollection AddIdentityProviderAdmin(this IServiceCollection services)
    {
        services.AddOptions<IdentityProviderOptions>()
            .Validate(options => !string.IsNullOrWhiteSpace(options.Admin.ClientId), "IdentityProvider:Admin:ClientId is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Admin.ClientSecret), "IdentityProvider:Admin:ClientSecret is required.")
            .ValidateOnStart();

        // Only Keycloak's adapter resolves these, and only for a realm's URL (below).
        services.AddSingleton(services => KeycloakEndpoints.TryCreate(services.GetRequiredService<IOptions<IdentityProviderOptions>>().Value.Authority, out var endpoints)
            ? endpoints
            : throw new InvalidOperationException("IdentityProvider:Authority isn't the URL of a Keycloak realm."));

        services.AddHttpClient(KeycloakAdminToken.HttpClientName, client => client.Timeout = Timeout);
        services.AddSingleton<KeycloakAdminToken>();
        services.AddHttpClient<KeycloakIdentityProviderAdmin>((services, client) =>
        {
            client.BaseAddress = services.GetRequiredService<KeycloakEndpoints>().AdminApi;
            client.Timeout = Timeout;
        });
        services.AddSingleton<UnsupportedIdentityProviderAdmin>();
        services.AddTransient<IIdentityProviderAdmin>(services =>
            KeycloakEndpoints.TryCreate(services.GetRequiredService<IOptions<IdentityProviderOptions>>().Value.Authority, out _)
                ? services.GetRequiredService<KeycloakIdentityProviderAdmin>()
                : services.GetRequiredService<UnsupportedIdentityProviderAdmin>());

        return services;
    }
}
