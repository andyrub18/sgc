using Sgc.Modules.Access.Contracts.Queries;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>The Access module's answers to other modules (<see cref="IAccessQueries"/>; Phase 1 task C4), in the scope's tenant.</summary>
internal sealed class AccessQueries(AccessDbContext db, IIdentityQueries identity, TimeProvider clock) : IAccessQueries
{
    public async Task<bool> HoldsLastTenantAdminAssignmentAsync(UserId userId, CancellationToken ct)
    {
        var counting = await db.CountingAdminAssignmentsAsync(identity, clock.GetUtcNow(), ct);
        return counting.Count > 0 && counting.All(assignment => assignment.PrincipalId == userId.Value);
    }
}
