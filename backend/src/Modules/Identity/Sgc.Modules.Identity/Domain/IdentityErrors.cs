using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Domain;

/// <summary>The Identity module's expected failures and validation codes. The web app has an FR/HT/EN message for each code.</summary>
internal static class IdentityErrors
{
    /// <summary>
    /// The user is deactivated in this tenant, so sign-in is refused. Keycloak signed them in, so the browser lands on <c>/?error=identity.user.deactivated</c>
    /// instead of an error page. Sign-in ends their sessions at the provider (Phase 1 task D4). It also refuses the change of status that an administrator
    /// sent just before their own deactivation (D5).
    /// </summary>
    public static readonly Error UserDeactivated = Error.Forbidden("identity.user.deactivated", "The user is deactivated in this organization.");

    /// <summary>
    /// The identity provider signed in an account that isn't a user of this tenant: nobody invited it (Phase 1 task D4, ADR-0027).
    /// As for <see cref="UserDeactivated"/>, the browser lands on <c>/?error=identity.user.not_invited</c>, and sign-in ends the account's sessions
    /// at the provider, so that the person can sign in with another account.
    /// </summary>
    public static readonly Error UserNotInvited =
        Error.Forbidden("identity.user.not_invited", "The account isn't a user of this organization: an administrator must invite it.");

    /// <summary>
    /// The session's user has no record in the request's tenant. The session's validation already ends such a session with a 401 (Phase 1 task D5),
    /// another tenant's included: this is left for a user removed between that check and the read.
    /// </summary>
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

    /// <summary>
    /// The user a request names isn't one of the tenant's: they never existed, or they're another tenant's (ADR-0005). Not <see cref="UserNotFound"/>,
    /// which is about the session's own user, and which the web app reads as signed out.
    /// </summary>
    public static readonly Error UserUnknown = Error.NotFound("identity.user.unknown", "This organization has no such user.");

    /// <summary>
    /// An invitation's address is one a user of the tenant has already, whatever the case of its ASCII letters, or the identity provider's account
    /// for it is a user of the tenant already (Phase 1 task D3).
    /// </summary>
    public static readonly Error UserEmailTaken = Error.Conflict("identity.user.email_taken", "A user of this organization has this email address already.");

    /// <summary>
    /// Administrators can't deactivate themselves (Phase 1 task D5): another administrator does it, so that nobody locks themselves out by mistake.
    /// </summary>
    public static readonly Error UserSelfDeactivation =
        Error.Conflict("identity.user.self_deactivation", "You can't deactivate yourself: another administrator can.");

    /// <summary>
    /// The user holds the tenant's last Tenant Admin assignment that counts (Phase 1 task D5, ADR-0028): made directly to an active user, with no end.
    /// The successor is assigned first, then the leaver can be deactivated.
    /// </summary>
    public static readonly Error UserLastTenantAdmin = Error.Conflict(
        "identity.user.last_tenant_admin",
        "The user is the last active user who holds Tenant Admin directly, with no end date. Give it to another active user first.");

    /// <summary>The user is deactivated already (Phase 1 task D5).</summary>
    public static readonly Error UserAlreadyDeactivated = Error.Conflict("identity.user.already_deactivated", "The user is already deactivated.");

    /// <summary>Only a deactivated user can be reactivated (Phase 1 task D5).</summary>
    public static readonly Error UserNotDeactivated = Error.Conflict("identity.user.not_deactivated", "The user isn't deactivated.");

    /// <summary>An invitation in a language the tenant doesn't enable (Phase 1 task D3): the tenant's settings list the languages its users may have.</summary>
    public static readonly Error InvitationLanguageNotEnabled =
        Error.Invalid("identity.invitation.language_not_enabled", "This organization doesn't enable this language.");

    /// <summary>
    /// The invitation can't be sent again: the user isn't invited any more. They signed in, which made them active (D4), or they're deactivated (D5),
    /// which withdraws an invitation (ADR-0027).
    /// </summary>
    public static readonly Error InvitationNotPending =
        Error.Conflict("identity.invitation.not_pending", "Only a user who is invited and hasn't signed in yet can be sent the invitation again.");

    /// <summary>An invitation's language other than <c>fr</c>, <c>ht</c> or <c>en</c>.</summary>
    public const string InvitationLanguageNotSupported = "identity.invitation.language_not_supported";

    /// <summary>The people file to invite from is over 2 MiB (Phase 1 task D7). A whole request over 3 MiB gets 413 from the server instead.</summary>
    public const string InvitationFileTooLarge = "identity.invitation.file_too_large";

    /// <summary>
    /// A line of the people file gives another name or language than the person's first line (Phase 1 task D7). A person has a line per position,
    /// and one invitation: the later line gives the same value, or leaves the cell empty (owner's decision, 2026-12-26).
    /// </summary>
    public const string InvitationConflictingLine = "identity.invitation.conflicting_line";

    /// <summary>A locale other than <c>fr</c>, <c>ht</c> or <c>en</c>.</summary>
    public const string LocaleNotSupported = "identity.preferences.locale_not_supported";

    /// <summary>A theme other than <c>light</c> or <c>dark</c>.</summary>
    public const string ThemeNotSupported = "identity.preferences.theme_not_supported";
}
