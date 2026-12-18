using Sgc.Modules.Access.Features.RoleAssignments;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Features.Explain;

/// <summary>Why a user holds a permission now, or not (Phase 1 task C8).</summary>
/// <param name="Permission">The permission's name.</param>
/// <param name="Reach">Its reach (ADR-0028), which says how it's held.</param>
/// <param name="Unit">
/// The org unit it was asked on, with its current code and name, or <see langword="null"/>: the endpoint's question, or a permission that doesn't depend on a unit.
/// </param>
/// <param name="Held">Whether the user holds it there now, as the resolver decides.</param>
/// <param name="Basis">What the answer rests on.</param>
/// <param name="RoleAssignments">
/// The role assignments in force whose role holds the permission, made to the user or to a position they hold, those that give it first,
/// then by the start of what each gives the user. None for an EveryUser permission.
/// </param>
internal sealed record PermissionExplanation(
    string Permission,
    PermissionReach Reach,
    OrgUnitReference? Unit,
    bool Held,
    ExplanationBasis Basis,
    IReadOnlyList<ExplainedRoleAssignment> RoleAssignments);

/// <summary>What an explanation rests on.</summary>
internal enum ExplanationBasis
{
    /// <summary>The role assignments listed: the permission is held when one of them gives it.</summary>
    RoleAssignments = 1,

    /// <summary>An EveryUser permission: every active user of the tenant holds it, and no role (ADR-0028).</summary>
    EveryUser = 2,

    /// <summary>The user is deactivated, and holds nothing: not even the EveryUser permissions.</summary>
    Deactivated = 3,
}

/// <summary>A role assignment in force whose role holds the permission, and what it gives the user.</summary>
/// <param name="RoleAssignment">The role assignment, as the role assignments' list shows it.</param>
/// <param name="PositionAssignment">
/// For one made to a position, the user's assignment to that position it counts through; <see langword="null"/> for one made to the user.
/// </param>
/// <param name="GivesFrom">When it starts giving the user its role, in UTC: for a position, the later of the two starts.</param>
/// <param name="GivesTo">When it stops, excluded, in UTC, or <see langword="null"/>: for a position, the earlier of the two ends.</param>
/// <param name="Gives">Whether it gives the permission where the question asks.</param>
/// <param name="Reason">Why it doesn't, or <see langword="null"/> when it does.</param>
internal sealed record ExplainedRoleAssignment(
    RoleAssignmentResponse RoleAssignment,
    PositionAssignmentResponse? PositionAssignment,
    DateTimeOffset GivesFrom,
    DateTimeOffset? GivesTo,
    bool Gives,
    NotGivenReason? Reason);

/// <summary>A user's assignment to a position, as the explanation of a role assignment made to that position shows it.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="Kind">Primary or acting: both give the position's roles.</param>
/// <param name="PositionUnit">The position's org unit, with its current code and name.</param>
/// <param name="StartsAt">When the user started holding the position, in UTC.</param>
/// <param name="EndsAt">When they stop, excluded, in UTC, or <see langword="null"/> when it has no end.</param>
internal sealed record PositionAssignmentResponse(
    AssignmentId Id, AssignmentKind Kind, OrgUnitReference PositionUnit, DateTimeOffset StartsAt, DateTimeOffset? EndsAt);
