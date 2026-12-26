using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>
/// The reads and the lock that the users' writes need: an invitation's rules (Phase 1 task D3), and a change of status (D4, D5).
/// And the date an invitation's email left (D9), which takes no lock.
/// </summary>
internal static class UserWrites
{
    /// <summary>
    /// Serializes the writes that decide whether an address is free in the tenant, or a user's status, until the transaction ends:
    /// two invitations of one address sent at the same moment save one user, and an invited user's first sign-in (D4) and their deactivation (D5)
    /// never undo each other. Take it, then read, decide and save.
    /// </summary>
    /// <remarks>
    /// No unique index on the address backs the rule (owner's decision, 2026-12-19): sign-in copies the address the identity provider sends,
    /// and an address changed there could match a pending invitee's. The unique (issuer, subject) index backs the race anyway, since two invitations
    /// of one address get the same account at the provider. It needs a transaction (<c>Database.BeginTransactionAsync</c>).
    /// </remarks>
    public static Task LockUsersAsync(this IdentityDbContext db, TenantId tenant, CancellationToken ct) =>
        db.LockTenantAsync("identity.users", tenant, ct);

    /// <summary>
    /// Whether <paramref name="userId"/> is an active user of the tenant: what a session needs at each request, and what whoever changes another user's
    /// status needs again once the users lock is held. Their request may have waited for the deactivation that ended their own rights (Phase 1 task D5).
    /// </summary>
    public static Task<bool> IsActiveUserAsync(this IdentityDbContext db, UserId userId, CancellationToken ct) =>
        db.Users.AnyAsync(user => user.Id == userId && user.Status == UserStatus.Active, ct);

    /// <summary>
    /// Records that the email of the invitation asked for at <paramref name="requestedAt"/> left at <paramref name="sentAt"/> (Phase 1 task D9).
    /// One statement, which writes this date only: what was saved while the provider sent the email, such as a first sign-in or a deactivation, stays.
    /// </summary>
    /// <returns>
    /// Whether it's recorded. It isn't when an administrator sent the invitation again meanwhile: that one has its own email, whose handler would
    /// take the date for its own and send nothing.
    /// </returns>
    public static async Task<bool> RecordInvitationEmailAsync(
        this IdentityDbContext db, UserId userId, DateTimeOffset? requestedAt, DateTimeOffset sentAt, CancellationToken ct) =>
        await db.Users
            .Where(user => user.Id == userId && user.InvitationRequestedAt == requestedAt)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.InvitationEmailSentAt, sentAt), ct) > 0;

    /// <summary>Whether a user of the tenant has <paramref name="email"/>, whatever the case of its ASCII letters (<see cref="EmailAddress.Fold"/>).</summary>
    public static Task<bool> IsEmailTakenAsync(this IdentityDbContext db, string email, CancellationToken ct)
    {
        var folded = EmailAddress.Fold(email.Trim());

        // lower(email COLLATE "C"): the "C" collation lowers ASCII letters only, as EmailAddress.Fold does, whatever the database's locale.
        // Npgsql translates ToLower() to lower(), and it never runs in .NET, so the analyzers' culture rules don't apply.
#pragma warning disable CA1304, CA1311, CA1862
        return db.Users.AnyAsync(user => user.Email != null && EF.Functions.Collate(user.Email, "C").ToLower() == folded, ct);
#pragma warning restore CA1304, CA1311, CA1862
    }
}
