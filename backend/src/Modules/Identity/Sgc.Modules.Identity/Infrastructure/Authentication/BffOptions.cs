namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>The backend-for-frontend session (ADR-0006): the <c>Bff</c> configuration section.</summary>
internal sealed class BffOptions
{
    public const string SectionName = "Bff";

    /// <summary>
    /// The origin the browser uses, such as <c>http://localhost:3000</c> when Vite proxies the Host in development. The redirect URIs sent to the provider
    /// (<c>/signin-oidc</c>, <c>/signout-callback-oidc</c>) are built on it, and it must be one the provider's client accepts.
    /// Unset, they're built on the request's own origin, which is right when the Host serves the SPA itself.
    /// </summary>
    public string? PublicOrigin { get; set; }

    /// <summary>
    /// How long a session lasts without a request: 8 hours by default. The cookie is renewed once half of it has passed,
    /// so an idle session ends between half of it and all of it after the last request.
    /// </summary>
    public TimeSpan SessionIdleTimeout { get; set; } = TimeSpan.FromHours(8);

    /// <summary>How long a session lasts at most after sign-in, however active: 12 hours by default.</summary>
    public TimeSpan SessionAbsoluteTimeout { get; set; } = TimeSpan.FromHours(12);

    /// <summary>
    /// <see cref="PublicOrigin"/> without a trailing slash, or <see langword="null"/> when it isn't set.
    /// Startup validation has already checked that it's an origin.
    /// </summary>
    public string? NormalizedPublicOrigin => string.IsNullOrWhiteSpace(PublicOrigin) ? null : PublicOrigin.TrimEnd('/');

    /// <summary>Whether <paramref name="value"/> is an absolute <c>http</c> or <c>https</c> origin, without a path, query or fragment.</summary>
    public static bool IsOrigin(string? value) =>
        Uri.TryCreate(value?.TrimEnd('/'), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0;
}
