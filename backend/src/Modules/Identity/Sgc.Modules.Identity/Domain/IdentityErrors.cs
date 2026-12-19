using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Domain;

/// <summary>The Identity module's expected failures and validation codes. The web app has an FR/HT/EN message for each code.</summary>
internal static class IdentityErrors
{
    /// <summary>
    /// The user is deactivated in this tenant, so sign-in is refused. Keycloak signed them in, so the browser lands on <c>/?error=identity.user.deactivated</c>
    /// instead of an error page.
    /// </summary>
    public static readonly Error UserDeactivated = Error.Forbidden("identity.user.deactivated", "The user is deactivated in this organization.");

    /// <summary>The session's user has no record in the request's tenant: another tenant's session, or a user removed since sign-in.</summary>
    public static readonly Error UserNotFound = Error.NotFound("identity.user.not_found", "The signed-in user doesn't exist in this organization.");

    /// <summary>
    /// The identity provider's admin API (ADR-0027, Phase 1 task D2) failed or couldn't be reached: a network failure, a timeout, a 5xx or a 429,
    /// or it refused SGC's own client (a wrong secret, a missing role or client scope), which the log says. Trying again later may work.
    /// The call may have taken effect anyway, such as a user created before the answer was lost: each caller's retry copes with that.
    /// </summary>
    public static readonly Error IdentityProviderUnavailable =
        Error.Unavailable("identity.provider.unavailable", "The identity provider failed or couldn't be reached. Try again later.");

    /// <summary>The identity provider has no account with the user's subject: removed there by an operator since SGC created it.</summary>
    public static readonly Error IdentityProviderUserNotFound =
        Error.Conflict("identity.provider.user_not_found", "The identity provider has no account for this user.");

    /// <summary>
    /// The identity provider refused the request (a 400): data its own rules don't accept, such as an address or a name, or a set-up email
    /// to a user it has disabled. Its answer isn't returned, and the log keeps only its error key.
    /// </summary>
    public static readonly Error IdentityProviderRefused =
        Error.Conflict("identity.provider.refused", "The identity provider refused the request for this user.");

    /// <summary>A locale other than <c>fr</c>, <c>ht</c> or <c>en</c>.</summary>
    public const string LocaleNotSupported = "identity.preferences.locale_not_supported";

    /// <summary>A theme other than <c>light</c> or <c>dark</c>.</summary>
    public const string ThemeNotSupported = "identity.preferences.theme_not_supported";
}
