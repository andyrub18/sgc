namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// The OpenID Connect provider the Host signs users in with (ADR-0006): the <c>IdentityProvider</c> configuration section.
/// In development the AppHost sets it to the Keycloak realm <c>sgc-dev</c> and its client <c>sgc-web</c> (task D1).
/// </summary>
internal sealed class IdentityProviderOptions
{
    public const string SectionName = "IdentityProvider";

    /// <summary>The issuer's URL, such as <c>http://localhost:8180/realms/sgc-dev</c>. Plain HTTP only in Development.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// The issuer that the provider's tokens name (<c>iss</c>), which keys each user with their subject: <see cref="Authority"/> without a final slash,
    /// as Keycloak writes it. Keycloak names the realm by the URL the Host reaches it on, which is that setting. If its hostname setting ever makes
    /// the tokens' <c>iss</c> differ, key users on that issuer instead, or their first sign-in won't find them: sign-in refuses them as not invited,
    /// and logs an error naming both issuers (Phase 1 task D4).
    /// </summary>
    public string? Issuer => Authority?.TrimEnd('/');

    /// <summary>The Host's confidential client, <c>sgc-web</c> in development.</summary>
    public string? ClientId { get; set; }

    /// <summary>The client's secret. Never in a committed file: the AppHost generates it in development.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>The client the Host calls the provider's admin API as (ADR-0027, Phase 1 task D2): <c>IdentityProvider:Admin</c>.</summary>
    public IdentityProviderAdminOptions Admin { get; set; } = new();
}

/// <summary>
/// The realm's client <c>sgc-admin-api</c> (ADR-0027): confidential, with a service account that may manage users and nothing else.
/// The Host gets its tokens with the client credentials grant, and calls the Admin API with them (<c>KeycloakIdentityProviderAdmin</c>).
/// </summary>
internal sealed class IdentityProviderAdminOptions
{
    /// <summary>The service account's client, <c>sgc-admin-api</c> unless the realm names it otherwise.</summary>
    public string? ClientId { get; set; } = "sgc-admin-api";

    /// <summary>
    /// The client's secret, as sensitive as a realm administrator's password: <c>manage-users</c> can set any user's password.
    /// Never in a committed file, never logged: the AppHost generates it in development.
    /// </summary>
    public string? ClientSecret { get; set; }
}
