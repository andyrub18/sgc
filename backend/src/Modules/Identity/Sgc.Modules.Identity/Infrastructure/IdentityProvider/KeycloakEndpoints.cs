using System.Diagnostics.CodeAnalysis;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// The two URLs of a Keycloak realm that the admin port calls, derived from the realm's issuer (<c>IdentityProvider:Authority</c>):
/// its token endpoint, and its Admin REST API with a final slash, so that a relative path such as <c>users</c> goes below it.
/// </summary>
/// <remarks>
/// Both come from the issuer's base URL, and they must: since Keycloak 26.8.2 an Admin API token carries the Admin API's URL as its audience,
/// computed from the URL the token was asked on (or the realm's public URL), and the Admin API refuses a token for another one.
/// </remarks>
internal sealed record KeycloakEndpoints(Uri TokenEndpoint, Uri AdminApi)
{
    private const string RealmsSegment = "/realms/";

    /// <summary>
    /// The endpoints of the realm whose issuer is <paramref name="authority"/>, an http or https URL whose path ends in <c>/realms/{realm}</c>,
    /// such as <c>https://id.example.org/realms/sgc</c> or, behind a path, <c>https://example.org/auth/realms/sgc</c>.
    /// </summary>
    public static bool TryCreate(string? authority, [NotNullWhen(true)] out KeycloakEndpoints? endpoints)
    {
        endpoints = null;

        // On Linux, Uri.TryCreate also reads "/realms/sgc" as an absolute file:// URL: the scheme check refuses it.
        if (!Uri.TryCreate(authority?.TrimEnd('/'), UriKind.Absolute, out var issuer)
            || (issuer.Scheme != Uri.UriSchemeHttp && issuer.Scheme != Uri.UriSchemeHttps)
            || issuer.Query.Length > 0 || issuer.Fragment.Length > 0 || issuer.UserInfo.Length > 0)
        {
            return false;
        }

        // The path as it was written, escapes included, so the realm's name goes into both URLs as it is.
        var path = issuer.AbsolutePath;
        var at = path.LastIndexOf(RealmsSegment, StringComparison.Ordinal);
        if (at < 0)
        {
            return false;
        }

        var realm = path[(at + RealmsSegment.Length)..];
        if (realm.Length == 0 || realm.Contains('/', StringComparison.Ordinal))
        {
            return false;
        }

        var origin = issuer.GetLeftPart(UriPartial.Authority);
        endpoints = new KeycloakEndpoints(
            new Uri($"{origin}{path}/protocol/openid-connect/token"),
            new Uri($"{origin}{path[..at]}/admin/realms/{realm}/"));
        return true;
    }
}
