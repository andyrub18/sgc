using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// The Identity module's message handler for invitations (ADR-0019): asks the identity provider to send an invited user the set-up email,
/// for <see cref="UserInvited"/> and for <see cref="UserInvitationResent"/> (ADR-0027, step 4).
/// </summary>
public static class InvitationEmailHandler
{
    /// <summary>Sends a new invitation's email.</summary>
    public static Task HandleAsync(UserInvited message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<SendInvitationEmail>().HandleAsync(message, ct);

    /// <summary>Sends an invitation's email again, with a new link.</summary>
    public static Task HandleAsync(UserInvitationResent message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<SendInvitationEmail>().HandleAsync(message, ct);
}

/// <summary>
/// Asks the identity provider to send an invited user the email whose link verifies their address and asks for a password
/// (<c>VERIFY_EMAIL</c> and <c>UPDATE_PASSWORD</c>), valid for <c>Identity:InvitationLifetime</c> (ADR-0027, step 4), and records on the user
/// that the email left (Phase 1 task D9), which the administrator sees in the users list.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A user who isn't invited any more gets nothing: they signed in, or they're deactivated, which withdraws the invitation.</item>
/// <item>Run twice, it sends once: an invitation whose email has left gets no other, until an administrator sends it again, which clears the date
/// (owner's decision, 2026-12-26). A failure between the provider's answer and the save sends a second email, with its own link, which breaks nothing.</item>
/// <item>An invitation sent again during the call, which may last 10 seconds, still gets its own email: the first one's date isn't recorded.</item>
/// <item>A provider that fails or can't be reached delays the email: the handler throws, and Wolverine tries again (100 ms, 1 s, then 10 s,
/// 1 min and 5 min), then moves the message to the dead letters. The user keeps no date, and sending the invitation again is the administrator's remedy.</item>
/// <item>A refusal is tried again too: the provider refuses a disabled account, which an invited user has between their reactivation and the call that
/// enables it (<c>SyncProviderAccount</c>, D5). A refusal that lasts ends in the dead letters after the last attempt.</item>
/// <item>A missing account would fail every attempt the same way: the message goes to the dead letters at once.</item>
/// </list>
/// </remarks>
internal sealed partial class SendInvitationEmail(
    IdentityDbContext db, IIdentityProviderAdmin provider, IOptions<InvitationOptions> options, TimeProvider clock, ILogger<SendInvitationEmail> logger)
{
    public Task HandleAsync(UserInvited message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        return SendAsync(message.UserId, ct);
    }

    public Task HandleAsync(UserInvitationResent message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        return SendAsync(message.UserId, ct);
    }

    private async Task SendAsync(UserId userId, CancellationToken ct)
    {
        // The message's tenant (ADR-0005): the query filter keeps it to that tenant's users.
        var user = await db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Subject, candidate.Status, candidate.InvitationRequestedAt, candidate.InvitationEmailSentAt })
            .SingleOrDefaultAsync(ct);
        if (user is null)
        {
            // The event was saved with the user, in the same transaction and tenant: without them, every attempt fails the same way.
            throw new UnprocessableMessageException($"The invited user {userId} isn't one of the message's tenant.");
        }

        if (user.Status != UserStatus.Invited)
        {
            LogNotInvited(logger, userId, user.Status);
            return;
        }

        if (user.InvitationEmailSentAt is not null)
        {
            LogAlreadySent(logger, userId);
            return;
        }

        var sent = await provider.SendSetUpEmailAsync(user.Subject, options.Value.InvitationLifetime, ct);
        if (sent.IsSuccess)
        {
            var recorded = await db.RecordInvitationEmailAsync(userId, user.InvitationRequestedAt, clock.GetUtcNow(), ct);
            LogSent(logger, userId, recorded);
            return;
        }

        throw sent.Error == IdentityErrors.IdentityProviderUserNotFound
            ? new UnprocessableMessageException($"The identity provider has no account for the invited user {userId} ({sent.Error.Code}).")
            : new InvalidOperationException($"The identity provider didn't send the invitation of the user {userId} ({sent.Error!.Code}).");
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "The identity provider took the invitation's email of the user {UserId}. Its date is recorded, unless the invitation was sent again meanwhile: {Recorded}")]
    private static partial void LogSent(ILogger logger, UserId userId, bool recorded);

    [LoggerMessage(Level = LogLevel.Information, Message = "The invitation of the user {UserId} has left already, so it isn't sent a second time")]
    private static partial void LogAlreadySent(ILogger logger, UserId userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "The user {UserId} isn't invited any more ({Status}), so their invitation isn't sent")]
    private static partial void LogNotInvited(ILogger logger, UserId userId, UserStatus status);
}
