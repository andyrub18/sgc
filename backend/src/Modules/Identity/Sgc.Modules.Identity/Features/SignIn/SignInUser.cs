using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.SignIn;

/// <summary>
/// Signs a user in to the request's tenant once the provider has (ADR-0006, JIT provisioning): finds them by (issuer, subject),
/// or creates them at their first sign-in, copies the provider's email and name, and publishes <c>UserSignedIn</c> in the same transaction.
/// <c>SignInEvents.TokenValidated</c> calls it on <c>/signin-oidc</c>, which has the tenant: resolution runs before authentication.
/// </summary>
/// <remarks>
/// Every user the provider signs in is created: nothing invites users before Phase 1. Two first sign-ins of the same user at the same instant
/// both try to create them; the unique index refuses the second, whose browser lands on <c>/</c>, and signing in again finds the user.
/// </remarks>
internal sealed partial class SignInUser(IdentityDbContext db, TimeProvider clock, ILogger<SignInUser> logger)
{
    public async Task<Result<SignedInUser>> HandleAsync(string issuer, string subject, string? email, string? name, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Issuer == issuer && candidate.Subject == subject, ct);
        if (user is null)
        {
            user = User.SignInFirstTime(issuer, subject, email, name, now);
            db.Users.Add(user);
        }
        else if (user.SignIn(email, name, now) is { IsFailure: true } refused)
        {
            LogSignInRefused(logger, user.Id, refused.Error.Code);
            return refused.Error;
        }

        // Stamps the tenant on a new user (ADR-0005), and stores UserSignedIn in the outbox with the change (ADR-0010).
        await db.SaveChangesAsync(ct);
        return new SignedInUser(user.Id, user.TenantId);
    }

    // The user's id, never their email or name: the log shows who was refused without personal data.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in of user {UserId} refused by SGC after the identity provider: {Code}")]
    private static partial void LogSignInRefused(ILogger logger, UserId userId, string code);
}

/// <summary>Who signed in: the claims that the session gets.</summary>
internal sealed record SignedInUser(UserId UserId, TenantId TenantId);
