using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Deactivation;

/// <summary>
/// The Identity module's message handler for a change of status (ADR-0019): makes the user's account at the identity provider follow,
/// for <see cref="UserDeactivated"/> and for <see cref="UserReactivated"/> (Phase 1 task D5).
/// </summary>
public static class ProviderAccountHandler
{
    /// <summary>Disables the account and ends its sessions.</summary>
    public static Task HandleAsync(UserDeactivated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<SyncProviderAccount>().HandleAsync(message, ct);

    /// <summary>Enables the account.</summary>
    public static Task HandleAsync(UserReactivated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<SyncProviderAccount>().HandleAsync(message, ct);
}

/// <summary>
/// Makes a user's account at the identity provider follow their status in SGC: a deactivated user's is disabled, which stops their invitation's links too
/// (ADR-0027), and its sessions end; any other user's is enabled. SGC refuses a deactivated user by itself, so nothing waits for it.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>It reads the status rather than trusting the event: each event has its own queue and its own retries, so a deactivation's message may be handled
/// after the reactivation that followed it. It reads the status again after its calls, and starts over if it changed meanwhile: whichever handler
/// calls the provider last leaves the account as the status says.</item>
/// <item>Run twice, it makes the same calls, which change nothing the second time.</item>
/// <item>A provider that fails or can't be reached throws, and Wolverine tries again (100 ms, 1 s, then 10 s, 1 min and 5 min), then moves the message to
/// the dead letters. An account the provider doesn't have, or refuses to change, would fail every attempt the same way: the dead letters at once.</item>
/// </list>
/// </remarks>
internal sealed partial class SyncProviderAccount(IdentityDbContext db, IIdentityProviderAdmin provider, ILogger<SyncProviderAccount> logger)
{
    public Task HandleAsync(UserDeactivated message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        return SyncAsync(message.UserId, ct);
    }

    public Task HandleAsync(UserReactivated message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        return SyncAsync(message.UserId, ct);
    }

    private async Task SyncAsync(UserId userId, CancellationToken ct)
    {
        var (subject, enabled) = await ReadAsync(userId, ct);
        while (true)
        {
            Check(userId, await provider.SetEnabledAsync(subject, enabled, ct));
            if (!enabled)
            {
                Check(userId, await provider.EndSessionsAsync(subject, ct));
            }

            var (_, enabledNow) = await ReadAsync(userId, ct);
            if (enabledNow == enabled)
            {
                LogSynced(logger, userId, enabled);
                return;
            }

            enabled = enabledNow;
        }
    }

    // The account, and whether the user's status in SGC lets it sign in. The message's tenant (ADR-0005): the query filter keeps it to that tenant's users.
    private async Task<(string Subject, bool Enabled)> ReadAsync(UserId userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Subject, candidate.Status })
            .SingleOrDefaultAsync(ct);

        // The event was saved with the user, in the same transaction and tenant: without them, every attempt fails the same way.
        return user is null
            ? throw new UnprocessableMessageException($"The user {userId} isn't one of the message's tenant.")
            : (user.Subject, user.Status != UserStatus.Deactivated);
    }

    private static void Check(UserId userId, Result called)
    {
        if (called.Error is not { } error)
        {
            return;
        }

        throw error.Kind == ErrorKind.Unavailable
            ? new InvalidOperationException($"The account of the user {userId} doesn't follow their status yet: the identity provider failed or couldn't be reached.")
            : new UnprocessableMessageException($"The identity provider refused to change the account of the user {userId} ({error.Code}).");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The identity provider's account of the user {UserId} follows their status: enabled {Enabled}")]
    private static partial void LogSynced(ILogger logger, UserId userId, bool enabled);
}
