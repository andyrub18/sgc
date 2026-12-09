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

    /// <summary>A locale other than <c>fr</c>, <c>ht</c> or <c>en</c>.</summary>
    public const string LocaleNotSupported = "identity.preferences.locale_not_supported";

    /// <summary>A theme other than <c>light</c> or <c>dark</c>.</summary>
    public const string ThemeNotSupported = "identity.preferences.theme_not_supported";
}
