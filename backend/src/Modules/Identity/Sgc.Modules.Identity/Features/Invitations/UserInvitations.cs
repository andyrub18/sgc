using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// Invites users, and sends an invitation again (Phase 1 task D3), following ADR-0027's steps. The import of a people file invites through it too (D7).
/// </summary>
internal sealed partial class UserInvitations(
    IdentityDbContext db,
    IIdentityProviderAdmin provider,
    ITenancyQueries tenancy,
    ITenantContext tenantContext,
    IOptions<IdentityProviderOptions> providerOptions,
    TimeProvider clock,
    ILogger<UserInvitations> logger)
{
    /// <summary>
    /// Creates the account at the identity provider, or takes the one it has for the address, then saves the user as invited and raises
    /// <c>UserInvited</c> in one transaction, whose handler asks the provider to send the set-up email.
    /// </summary>
    /// <remarks>
    /// If the provider fails, nothing is saved. If the save fails after the provider created the account, the next attempt takes that account.
    /// </remarks>
    /// <returns>
    /// The user's id; or <c>identity.invitation.language_not_enabled</c>, <c>identity.user.email_taken</c>, or the provider's
    /// <c>identity.provider.unavailable</c> or <c>identity.provider.refused</c>.
    /// </returns>
    public async Task<Result<UserId>> InviteAsync(Invitation invitation, UserId invitedBy, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invitation);
        var issuer = providerOptions.Value.Issuer ?? throw new InvalidOperationException("IdentityProvider:Authority is not configured.");

        var locales = await tenancy.GetLocalesAsync(ct);
        var language = invitation.Language ?? locales.Default;
        if (!locales.Enabled.Contains(language))
        {
            return IdentityErrors.InvitationLanguageNotEnabled;
        }

        // Before the provider, so that an address the tenant has already gets no account there.
        var email = invitation.Email.Trim();
        if (await db.IsEmailTakenAsync(email, ct))
        {
            return IdentityErrors.UserEmailTaken;
        }

        // Outside any transaction: the call may take up to 10 seconds, and no lock or connection waits for it.
        var account = await provider.CreateOrFindUserAsync(
            new NewProviderUser(email, invitation.FirstName.Trim(), invitation.LastName.Trim(), language), ct);
        if (account.Error is { } refused)
        {
            return refused;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockUsersAsync(tenantContext.TenantId, ct);

        // Again under the lock: another invitation of the address may have been saved meanwhile, with the same account.
        // And the account may be a user of the tenant under another address already, which an operator changed at the provider.
        var subject = account.Value.Subject;
        var emailTaken = await db.IsEmailTakenAsync(email, ct) || await db.Users.AnyAsync(user => user.Issuer == issuer && user.Subject == subject, ct);
        var invited = User.Invite(
            issuer,
            subject,
            email,
            invitation.FirstName,
            invitation.LastName,
            language,
            languagePicked: invitation.Language is not null,
            existingAccount: !account.Value.Created,
            emailTaken,
            invitedBy,
            clock.GetUtcNow());
        if (invited.Error is { } taken)
        {
            return taken;
        }

        // Saving publishes UserInvited through the outbox, in the same transaction (ADR-0010).
        db.Users.Add(invited.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogInvited(logger, invited.Value.Id, !account.Value.Created);
        return invited.Value.Id;
    }

    /// <summary>
    /// Raises <c>UserInvitationResent</c> for an invited user, whose handler asks the identity provider for a new link.
    /// </summary>
    /// <returns>Success; or <c>identity.user.unknown</c>, or <c>identity.invitation.not_pending</c> for a user who isn't invited any more.</returns>
    public async Task<Result> ResendAsync(UserId userId, UserId resentBy, CancellationToken ct)
    {
        // The query filter keeps it to the tenant's users: another tenant's is as unknown as one that never existed (ADR-0005).
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, ct);
        if (user is null)
        {
            return IdentityErrors.UserUnknown;
        }

        var resent = user.ResendInvitation(resentBy, clock.GetUtcNow());
        if (resent.IsFailure)
        {
            return resent;
        }

        // Cleared even when it was read as null: the last email may leave between the read and the save, and its date would stop the new one (D9).
        db.Entry(user).Property(candidate => candidate.InvitationEmailSentAt).IsModified = true;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Invited the user {UserId}, with an account the identity provider had already: {ExistingAccount}")]
    private static partial void LogInvited(ILogger logger, UserId userId, bool existingAccount);
}

/// <summary>An invitation, as a request's validator or a people file's reader checked it (Phase 1 tasks D3 and D7).</summary>
/// <param name="Email">A valid address, trimmed or not.</param>
/// <param name="FirstName">The first name, trimmed or not.</param>
/// <param name="LastName">The last name, trimmed or not.</param>
/// <param name="Language">The language, one of <c>Locales.Supported</c>, or <see langword="null"/> for the tenant's default.</param>
internal sealed record Invitation(string Email, string FirstName, string LastName, string? Language);
