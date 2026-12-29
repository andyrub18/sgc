using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;

namespace Sgc.Modules.Access.Features.RoleAssignments;

/// <summary>
/// A role assignment that a change or a revoke loads, tracked, with its role and its principal's and unit's current names, which its event names,
/// the other grants of the same role, principal and scope, which a later end mustn't overlap, and whether it's the tenant's last Tenant Admin
/// assignment that counts (ADR-0028). Load it under the roles lock.
/// </summary>
internal sealed record ExistingRoleAssignment(
    RoleAssignment Assignment,
    Role Role,
    RoleAssignmentPrincipal Principal,
    OrgUnitReference? Unit,
    IReadOnlyList<RoleAssignment> SameGrants,
    bool IsLastAdmin)
{
    /// <summary>The tenant's role assignment <paramref name="id"/>, or <see langword="null"/> when the tenant has none.</summary>
    /// <param name="db">The module's context, inside the roles lock.</param>
    /// <param name="id">The role assignment.</param>
    /// <param name="identity">The Identity module's queries: the user's name, and the users' status for last-admin protection.</param>
    /// <param name="organization">The Organization module's queries: the position's and the unit's names.</param>
    /// <param name="now">The instant that last-admin protection counts at.</param>
    /// <param name="ct">Cancels the queries.</param>
    public static async Task<ExistingRoleAssignment?> FindAsync(
        AccessDbContext db,
        RoleAssignmentId id,
        IIdentityQueries identity,
        IOrganizationQueries organization,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // The query filter reads the request's tenant only, so another tenant's assignment is as missing as one that never existed (ADR-0005).
        var assignment = await db.RoleAssignments.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (assignment is null)
        {
            return null;
        }

        // The foreign key keeps the role.
        var role = await db.Roles.SingleAsync(candidate => candidate.Id == assignment.RoleId, ct);
        var names = await RoleAssignmentNames.ReadAsync([assignment], identity, organization, ct);
        var principal = names.Principal(assignment);
        var sameGrants = await db.SameGrantsAsync(role.Id, principal.ToReference(), assignment.UnitId, assignment.IncludeSubUnits, ct);

        // Only Tenant Admin's assignments can count, so the others skip the queries.
        var isLastAdmin = role.IsBuiltIn && await db.CountingAdminAssignmentsAsync(identity, now, ct) is [var only] && only.Id == assignment.Id;
        return new ExistingRoleAssignment(assignment, role, principal, names.Unit(assignment), sameGrants, isLastAdmin);
    }
}
