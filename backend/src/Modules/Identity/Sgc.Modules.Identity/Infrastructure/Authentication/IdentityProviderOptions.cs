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

    /// <summary>The Host's confidential client, <c>sgc-web</c> in development.</summary>
    public string? ClientId { get; set; }

    /// <summary>The client's secret. Never in a committed file: the AppHost generates it in development.</summary>
    public string? ClientSecret { get; set; }
}
