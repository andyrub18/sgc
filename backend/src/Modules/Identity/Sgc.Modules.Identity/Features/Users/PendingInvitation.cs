using Sgc.Modules.Identity.Contracts;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// The invitation of a user who hasn't signed in yet (Phase 1 task D9), so that an administrator sees the ones whose email never left.
/// </summary>
/// <param name="State">
/// What SGC knows of its email, by the server's clock (E8): <c>sent</c>, <c>sending</c>, <c>notSent</c> or <c>unknown</c>.
/// A browser's clock may be wrong, so the page shows this rather than comparing the dates itself.
/// </param>
/// <param name="RequestedAt">
/// When an administrator last asked for it, by inviting the user or by sending the invitation again;
/// <see langword="null"/> for one asked for before SGC kept the date.
/// </param>
/// <param name="EmailSentAt">
/// When the identity provider's mail server took its email, or <see langword="null"/> while it hasn't. It doesn't say that the email arrived.
/// Without <paramref name="RequestedAt"/>, <see langword="null"/> means that SGC doesn't know.
/// </param>
internal sealed record PendingInvitation(InvitationState State, DateTimeOffset? RequestedAt, DateTimeOffset? EmailSentAt)
{
    /// <summary>
    /// How long an email may still be on its way after the request: the provider's failures are tried again for about 6 minutes
    /// (<c>SendInvitationEmail</c>), and each attempt may last 10 seconds.
    /// </summary>
    public static readonly TimeSpan SendingTime = TimeSpan.FromMinutes(10);

    /// <summary>The invitation of a user who is invited, and <see langword="null"/> for any other: they signed in, or it's withdrawn.</summary>
    public static PendingInvitation? Of(UserStatus status, DateTimeOffset? requestedAt, DateTimeOffset? emailSentAt, DateTimeOffset now) =>
        status == UserStatus.Invited ? new(StateAt(requestedAt, emailSentAt, now), requestedAt, emailSentAt) : null;

    private static InvitationState StateAt(DateTimeOffset? requestedAt, DateTimeOffset? emailSentAt, DateTimeOffset now) =>
        emailSentAt is not null ? InvitationState.Sent
        : requestedAt is null ? InvitationState.Unknown
        : now - requestedAt < SendingTime ? InvitationState.Sending
        : InvitationState.NotSent;
}

/// <summary>What SGC knows of an invitation's email. Computed, never stored (Phase 1 task E8).</summary>
internal enum InvitationState
{
    /// <summary>The identity provider's mail server took it, which doesn't say that it arrived.</summary>
    Sent,

    /// <summary>It was asked for less than <see cref="PendingInvitation.SendingTime"/> ago, and may still leave.</summary>
    Sending,

    /// <summary>It didn't leave: sending the invitation again is the administrator's remedy.</summary>
    NotSent,

    /// <summary>The invitation was asked for before SGC kept the dates: its email may have left or not.</summary>
    Unknown,
}
