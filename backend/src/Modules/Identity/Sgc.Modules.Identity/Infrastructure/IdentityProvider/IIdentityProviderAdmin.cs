using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// The identity provider's admin API, as the invitations, a refused sign-in and a deactivation need it (ADR-0027, ADR-0013, Phase 1 tasks D2, D4 and D5).
/// Keycloak's adapter is <see cref="KeycloakIdentityProviderAdmin"/>. A user is named by their subject: the provider's id for them, the <c>sub</c> of their tokens,
/// which SGC keeps as <c>User.Subject</c>.
/// </summary>
/// <remarks>
/// Each method makes one attempt, and returns a failure of the provider as an <see cref="Error"/> from <c>IdentityErrors</c>:
/// <c>identity.provider.unavailable</c> (it failed, couldn't be reached, or refused SGC's own client), <c>identity.provider.user_not_found</c>
/// and <c>identity.provider.refused</c>. Trying again is the caller's choice: Wolverine's retries for a message handler, the user for an endpoint.
/// The provider's answer never reaches the caller. A canceled <see cref="CancellationToken"/> still throws.
/// </remarks>
internal interface IIdentityProviderAdmin
{
    /// <summary>
    /// Creates the user, without a password, required to choose one, with their address unverified. When the provider already has a user
    /// with that address (an earlier invitation that failed halfway), returns that user instead, unchanged.
    /// </summary>
    Task<Result<ProviderUser>> CreateOrFindUserAsync(NewProviderUser user, CancellationToken ct);

    /// <summary>
    /// Asks the provider to send the user its account set-up email: one link that verifies the address and asks for a password,
    /// valid for <paramref name="lifespan"/>, whose last page links back to SGC. Refused for a user the provider has disabled.
    /// </summary>
    Task<Result> SendSetUpEmailAsync(string subject, TimeSpan lifespan, CancellationToken ct);

    /// <summary>Enables or disables the user. A disabled user can't sign in, and their set-up links stop working until they're enabled again.</summary>
    Task<Result> SetEnabledAsync(string subject, bool enabled, CancellationToken ct);

    /// <summary>
    /// Ends the user's sessions at the provider, so that signing in to SGC again asks for their password, and another account may sign in from
    /// the same browser after SGC refused one (D4). SGC's own session is SGC's.
    /// </summary>
    Task<Result> EndSessionsAsync(string subject, CancellationToken ct);
}

/// <summary>A user to create: the address is also their username, and the locale the language of the provider's emails and pages.</summary>
internal sealed record NewProviderUser(string Email, string FirstName, string LastName, string Locale);

/// <summary>A user of the provider: their subject, and whether this call created them or found them.</summary>
internal sealed record ProviderUser(string Subject, bool Created);
