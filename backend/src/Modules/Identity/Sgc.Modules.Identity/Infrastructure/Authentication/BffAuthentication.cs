using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// The backend-for-frontend authentication (task D2, ADR-0006): an encrypted session cookie, and OpenID Connect with the provider to sign in.
/// The browser never holds a token. The session cookie keeps only the ID token, for sign-out (ADR-0021).
/// </summary>
internal static class BffAuthentication
{
    /// <summary>
    /// The session cookie. <c>__Host-</c> makes the browser refuse it unless it's <c>Secure</c>, has <c>Path=/</c> and no <c>Domain</c>,
    /// so no other host, a sibling subdomain included, can set or overwrite it.
    /// </summary>
    public const string CookieName = "__Host-sgc";

    public const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;

    public const string OpenIdConnectScheme = OpenIdConnectDefaults.AuthenticationScheme;

    /// <summary>Registers the cookie and OpenID Connect schemes, and their options checked at startup. Authorization is registered by <c>AddIdentityModule</c>.</summary>
    public static IServiceCollection AddBffAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IdentityProviderOptions>()
            .Bind(configuration.GetSection(IdentityProviderOptions.SectionName))
            .Validate(options => IsHttpUrl(options.Authority), "IdentityProvider:Authority must be an absolute URL.")
            .Validate<IHostEnvironment>(
                (options, environment) => environment.IsDevelopment() || IsHttps(options.Authority),
                "IdentityProvider:Authority must use HTTPS outside Development.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientId), "IdentityProvider:ClientId is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientSecret), "IdentityProvider:ClientSecret is required.")
            .ValidateOnStart();

        services.AddOptions<BffOptions>()
            .Bind(configuration.GetSection(BffOptions.SectionName))
            .Validate(
                options => string.IsNullOrWhiteSpace(options.PublicOrigin) || BffOptions.IsOrigin(options.PublicOrigin),
                "Bff:PublicOrigin must be an http or https origin, without a path, such as http://localhost:3000.")
            .Validate<IHostEnvironment>(
                (options, environment) => environment.IsDevelopment() || string.IsNullOrWhiteSpace(options.PublicOrigin) || IsHttps(options.PublicOrigin),
                "Bff:PublicOrigin must use HTTPS outside Development.")
            .Validate(
                options => options.SessionIdleTimeout > TimeSpan.Zero && options.SessionIdleTimeout <= options.SessionAbsoluteTimeout,
                "Bff:SessionIdleTimeout must be positive and no longer than Bff:SessionAbsoluteTimeout.")
            .ValidateOnStart();

        services.AddScoped<SessionCookieEvents>();
        services.AddScoped<SignInEvents>();

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieScheme;

                // Only GET /bff/login challenges OpenID Connect. Everywhere else a missing session is a 401 (SessionCookieEvents).
                options.DefaultChallengeScheme = CookieScheme;
                options.DefaultForbidScheme = CookieScheme;
            })
            .AddCookie()
            .AddOpenIdConnect();

        services.AddOptions<CookieAuthenticationOptions>(CookieScheme).Configure<IOptions<BffOptions>, TimeProvider>(ConfigureCookie);
        services.AddOptions<OpenIdConnectOptions>(OpenIdConnectScheme)
            .Configure<IOptions<IdentityProviderOptions>, IHostEnvironment, TimeProvider>(ConfigureOpenIdConnect);

        return services;
    }

    // On Linux, Uri.TryCreate also reads "/realms/sgc" as an absolute file:// URL.
    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // Outside Development the code and the secret travel to and from these URLs, and the __Host- cookie needs HTTPS anyway.
    private static bool IsHttps(string? value) => value?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

    private static void ConfigureCookie(CookieAuthenticationOptions options, IOptions<BffOptions> bff, TimeProvider clock)
    {
        options.TimeProvider = clock;
        options.EventsType = typeof(SessionCookieEvents);

        options.Cookie.Name = CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;

        // A session cookie (no Expires): the ticket inside carries the expiry, renewed while the user is active.
        options.ExpireTimeSpan = bff.Value.SessionIdleTimeout;
        options.SlidingExpiration = true;
    }

    private static void ConfigureOpenIdConnect(
        OpenIdConnectOptions options, IOptions<IdentityProviderOptions> provider, IHostEnvironment environment, TimeProvider clock)
    {
        var settings = provider.Value;

        options.TimeProvider = clock;
        options.EventsType = typeof(SignInEvents);
        options.SignInScheme = CookieScheme;
        options.SignOutScheme = CookieScheme;

        options.Authority = settings.Authority;
        options.ClientId = settings.ClientId;
        options.ClientSecret = settings.ClientSecret;

        // ADR-0006: a confidential client with the authorization code flow and PKCE (S256), which the provider requires (task D1).
        // The parameters go straight to the provider in a pushed authorization request (RFC 9126) when it offers one, as Keycloak does,
        // so the browser's URL carries only a reference to them.
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.UsePkce = true;
        options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.UseIfAvailable;
        options.Scope.Clear();
        options.Scope.Add(OpenIdConnectScope.OpenId);
        options.Scope.Add(OpenIdConnectScope.OpenIdProfile);
        options.Scope.Add(OpenIdConnectScope.Email);

        // ADR-0021: the events keep the ID token alone. SaveTokens would also keep the access and refresh tokens.
        options.SaveTokens = false;
        options.GetClaimsFromUserInfoEndpoint = false;

        // The ID token's claims keep their names (sub, email, name) instead of the long WS-Federation URIs.
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "name";

        // The session cookie also keeps the ID token (ADR-0021), so it leaves out the claims SGC never reads.
        // Each one is stored with the issuer's URL, and the cookie would otherwise pass 4 KB and be split in two.
        // Roles among them: SGC assigns its own (ADR-0007, Phase 1 task C7), and an identity provider's realm roles decide nothing.
        foreach (var unused in (string[])["typ", "jti", "auth_time", "given_name", "family_name", "preferred_username", "email_verified", "roles"])
        {
            options.ClaimActions.DeleteClaim(unused);
        }

        // In development the provider is Keycloak over plain HTTP on localhost; everywhere else startup refuses an HTTP authority.
        options.RequireHttpsMetadata = !environment.IsDevelopment();

        // No library name and version in the requests to the provider.
        options.DisableTelemetry = true;

        options.CallbackPath = "/signin-oidc";
        options.SignedOutCallbackPath = "/signout-callback-oidc";

        // No front-channel logout (/signout-oidc): the realm doesn't configure it, and that GET would end the session from any page that links to it,
        // with only the sid claim to check.
        options.RemoteSignOutPath = PathString.Empty;
    }
}
