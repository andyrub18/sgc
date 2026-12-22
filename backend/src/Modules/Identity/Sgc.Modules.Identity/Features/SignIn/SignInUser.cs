using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.SignIn;

/// <summary>
/// Signs a user in to the request's tenant once the provider has (ADR-0006 as ADR-0027 amends it, Phase 1 task D4): finds them by (issuer, subject)
/// and never creates one, activates an invited user at their first sign-in, copies the provider's email and name, and publishes <c>UserSignedIn</c>
/// in the same transaction. <c>SignInEvents.TokenValidated</c> calls it on <c>/signin-oidc</c>, which has the tenant: resolution runs before authentication.
/// </summary>
/// <remarks>
/// Users are invited (D3), or seeded before they sign in in Development (D1), under the configured issuer, <c>IdentityProviderOptions.Issuer</c>.
/// An account the tenant doesn't have is refused, and so is a deactivated user. A refusal ends the account's sessions at the provider
/// (owner's decision, 2026-12-21), or the provider would sign the same account in again at the next attempt, and nobody could sign in with another
/// account from that browser. The admin API ends them, so the ID token never reaches the browser but at sign-out (ADR-0021).
/// </remarks>
internal sealed partial class SignInUser(
    IdentityDbContext db,
    IIdentityProviderAdmin provider,
    ITenantContext tenantContext,
    IOptions<IdentityProviderOptions> providerOptions,
    TimeProvider clock,
    ILogger<SignInUser> logger)
{
    /// <returns>Who signed in; or <c>identity.user.not_invited</c>, or <c>identity.user.deactivated</c>.</returns>
    public async Task<Result<SignedInUser>> HandleAsync(string issuer, string subject, string? email, string? name, CancellationToken ct)
    {
        var signedIn = await DecideAsync(issuer, subject, email, name, ct);
        if (signedIn.Error is { } refused)
        {
            // Outside any transaction: the call may take up to 10 seconds, and no lock or connection waits for it.
            await EndProviderSessionsAsync(subject, ct);
            return refused;
        }

        return signedIn;
    }

    private async Task<Result<SignedInUser>> DecideAsync(string issuer, string subject, string? email, string? name, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Issuer == issuer && candidate.Subject == subject, ct);
        if (user is null)
        {
            LogNotInvited(logger, subject);
            if (providerOptions.Value.Issuer is { } configured && !string.Equals(issuer, configured, StringComparison.Ordinal))
            {
                // Then nobody the tenant invited or seeded can sign in: their issuer is the configured one.
                LogIssuerMismatch(logger, issuer, configured);
            }

            return IdentityErrors.UserNotInvited;
        }

        if (user.Status != UserStatus.Invited)
        {
            // An active user's sign-in leaves the status as it is, so it never writes over a deactivation saved meanwhile:
            // the session's next request reads the status (D5).
            return await SignInAsync(user, email, name, clock.GetUtcNow(), ct);
        }

        // The first sign-in of an invited user activates them. Decided under the tenant's users lock, which a deactivation takes too (D5),
        // on the row as it is once the lock is held: an invitation withdrawn meanwhile isn't undone. A refusal rolls back, and saves nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockUsersAsync(tenantContext.TenantId, ct);
        await db.Entry(user).ReloadAsync(ct);
        var signedIn = await SignInAsync(user, email, name, clock.GetUtcNow(), ct);
        if (signedIn.IsSuccess)
        {
            await transaction.CommitAsync(ct);
        }

        return signedIn;
    }

    private async Task<Result<SignedInUser>> SignInAsync(User user, string? email, string? name, DateTimeOffset now, CancellationToken ct)
    {
        if (user.SignIn(email, name, now) is { IsFailure: true } refused)
        {
            LogSignInRefused(logger, user.Id, refused.Error.Code);
            return refused.Error;
        }

        // Stores UserSignedIn in the outbox with the change (ADR-0010).
        await db.SaveChangesAsync(ct);
        return new SignedInUser(user.Id, user.TenantId);
    }

    // The refusal stands either way. If the provider's sessions remain, its next sign-in from that browser is the same account, refused again,
    // until they expire or the person signs out at the provider.
    private async Task EndProviderSessionsAsync(string subject, CancellationToken ct)
    {
        if ((await provider.EndSessionsAsync(subject, ct)).Error is { } failed)
        {
            LogSessionsNotEnded(logger, subject, failed.Code);
        }
    }

    // The user's id, never their email or name: the log shows who was refused without personal data.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in of user {UserId} refused by SGC after the identity provider: {Code}")]
    private static partial void LogSignInRefused(ILogger logger, UserId userId, string code);

    // The account's id at the provider, as the admin port logs it (D2), never its email or name.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in refused by SGC after the identity provider: the account {Subject} isn't a user of the organization")]
    private static partial void LogNotInvited(ILogger logger, string subject);

    // Two settings' URLs, no personal data.
    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The ID token's issuer {TokenIssuer} isn't the configured issuer {ConfiguredIssuer} (IdentityProvider:Authority): "
            + "the users invited or seeded under the configured one can't sign in")]
    private static partial void LogIssuerMismatch(ILogger logger, string tokenIssuer, string configuredIssuer);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The identity provider's sessions of the refused account {Subject} weren't ended ({Code}): its next sign-in from that browser is the same account")]
    private static partial void LogSessionsNotEnded(ILogger logger, string subject, string code);
}

/// <summary>Who signed in: the claims that the session gets.</summary>
internal sealed record SignedInUser(UserId UserId, TenantId TenantId);
