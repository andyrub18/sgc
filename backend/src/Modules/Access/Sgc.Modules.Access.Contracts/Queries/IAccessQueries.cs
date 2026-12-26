using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Queries;

/// <summary>
/// What other modules ask the Access module, in process (ADR-0002; Phase 1 task C4). <c>AddAccessModule</c> registers it, scoped.
/// Every answer is the current tenant's, which the scope sets (ADR-0005).
/// </summary>
public interface IAccessQueries
{
    /// <summary>
    /// Whether <paramref name="userId"/> holds the tenant's last Tenant Admin assignment that counts for last-admin protection (ADR-0028), so that
    /// the Identity module refuses to deactivate them (task D5). One counts when it's made directly to a user whose status is Active, at Tenant scope,
    /// has started and has no end (owner's decision, 2026-12-16). Assignments to positions don't count.
    /// <see langword="true"/> when the user holds one, and no other user does.
    /// </summary>
    /// <remarks>
    /// It reads what has committed. The Access module decides its own refusals under the tenant's roles lock, so a caller that refuses something on
    /// this answer first takes that lock in its own transaction (<see cref="AccessLocks.Roles"/>): a revoke sent at the same moment then waits.
    /// </remarks>
    /// <param name="userId">The user. A user the tenant doesn't have holds nothing.</param>
    /// <param name="ct">Cancels the queries.</param>
    Task<bool> HoldsLastTenantAdminAssignmentAsync(UserId userId, CancellationToken ct);
}
