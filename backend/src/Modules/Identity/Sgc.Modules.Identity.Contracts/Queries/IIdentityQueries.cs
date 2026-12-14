using System.Security.Claims;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Queries;

/// <summary>What other modules ask the Identity module, in process (ADR-0002). <c>AddIdentityModule</c> registers it, scoped.</summary>
public interface IIdentityQueries
{
    /// <summary>
    /// The signed-in user's id in SGC, from the session (<c>sgc:user_id</c>, ADR-0006), or <see langword="null"/> without a session
    /// or with one that has no valid id. Behind <c>RequirePermission</c> the session always has it: the session cookie ends a session without it (D3).
    /// </summary>
    /// <param name="principal">The request's user.</param>
    UserId? FindUserId(ClaimsPrincipal principal);

    /// <summary>
    /// The current name of <paramref name="userId"/> in the current tenant, as the UI shows it, or <see langword="null"/> when the tenant has no such user.
    /// The audit log records it with each entry, so that the entry still reads the same after a rename (F2b).
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<string?> FindDisplayNameAsync(UserId userId, CancellationToken ct);

    /// <summary>
    /// <paramref name="userId"/> in the current tenant, with their name and whether they're deactivated, or <see langword="null"/> when the tenant
    /// has no such user: they never existed, or they're another tenant's. Organization asks it before it gives a user a position (Phase 1 task B4).
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<UserSummary?> FindUserAsync(UserId userId, CancellationToken ct);

    /// <summary>
    /// Those of <paramref name="userIds"/> that the current tenant has, by id, in one query: an id the tenant doesn't have is left out.
    /// Organization asks it once for a page of holders, rather than once per holder (Phase 1 task B5). No ids, no query.
    /// </summary>
    /// <param name="userIds">The users. An id given twice counts once.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyDictionary<UserId, UserSummary>> FindUsersAsync(IReadOnlyCollection<UserId> userIds, CancellationToken ct);
}
