using Sgc.Modules.Identity.Contracts;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// The invitation of a user who hasn't signed in yet (Phase 1 task D9), so that an administrator sees the ones whose email never left.
/// The provider's failures are tried again for about 6 minutes: an email that hasn't left just after the request may still be on its way.
/// </summary>
/// <param name="RequestedAt">
/// When an administrator last asked for it, by inviting the user or by sending the invitation again;
/// <see langword="null"/> for one asked for before SGC kept the date.
/// </param>
/// <param name="EmailSentAt">
/// When the identity provider's mail server took its email, or <see langword="null"/> while it hasn't. It doesn't say that the email arrived.
/// Without <paramref name="RequestedAt"/>, <see langword="null"/> means that SGC doesn't know.
/// </param>
internal sealed record PendingInvitation(DateTimeOffset? RequestedAt, DateTimeOffset? EmailSentAt)
{
    /// <summary>The invitation of a user who is invited, and <see langword="null"/> for any other: they signed in, or it's withdrawn.</summary>
    public static PendingInvitation? Of(UserStatus status, DateTimeOffset? requestedAt, DateTimeOffset? emailSentAt) =>
        status == UserStatus.Invited ? new(requestedAt, emailSentAt) : null;
}
