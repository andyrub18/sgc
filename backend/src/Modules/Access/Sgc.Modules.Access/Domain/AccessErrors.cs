using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// The Access module's expected failures and validation codes, each starting with <c>access.</c>.
/// The web app has an FR/HT/EN message for each code.
/// </summary>
internal static class AccessErrors
{
    /// <summary>The tenant has no role with this id: it never existed, it was deleted, or it's another tenant's.</summary>
    public static readonly Error RoleNotFound = Error.NotFound("access.role.not_found", "The role doesn't exist.");

    /// <summary>Another role of the tenant has the name, whatever the case of its ASCII letters.</summary>
    public static readonly Error RoleNameTaken = Error.Conflict("access.role.name_taken", "Another role has this name, whatever the case.");

    /// <summary>
    /// The role changed since the user read it, so their change would undo someone else's without anyone knowing (task E9; owner's decision, 2026-12-28).
    /// They read it again, then change it.
    /// </summary>
    public static readonly Error RoleChangedConcurrently =
        Error.Conflict("access.role.concurrent_change", "The role changed since it was read. Nothing was saved: read it again.");

    /// <summary>Tenant Admin holds every permission by definition (ADR-0028): a change may rename it, but not change its permissions.</summary>
    public static readonly Error RolePermissionsFixed =
        Error.Conflict("access.role.permissions_fixed", "Tenant Admin holds every permission: its permissions can't be changed.");

    /// <summary>Tenant Admin can't be deleted (ADR-0028).</summary>
    public static readonly Error RoleNotDeletable = Error.Conflict("access.role.not_deletable", "Tenant Admin can't be deleted.");

    /// <summary>
    /// A role that a role assignment points to can't be deleted, ended and revoked ones included: they're the history, and a foreign key keeps
    /// their role (owner's decision, 2026-12-16). Renaming it is the way out.
    /// </summary>
    public static readonly Error RoleHasAssignments =
        Error.Conflict("access.role.has_assignments", "The role has role assignments, ended ones included, so it can't be deleted.");

    /// <summary>The tenant has no role assignment with this id: it never existed, or it's another tenant's.</summary>
    public static readonly Error RoleAssignmentNotFound = Error.NotFound("access.role_assignment.not_found", "The role assignment doesn't exist.");

    /// <summary>The tenant has no user with this id: they never existed, or they're another tenant's, which must look the same.</summary>
    public static readonly Error RoleAssignmentUserNotFound = Error.NotFound("access.role_assignment.user_not_found", "The user doesn't exist.");

    /// <summary>The tenant has no position with this id.</summary>
    public static readonly Error RoleAssignmentPositionNotFound =
        Error.NotFound("access.role_assignment.position_not_found", "The position doesn't exist.");

    /// <summary>The tenant has no org unit with this id.</summary>
    public static readonly Error RoleAssignmentUnitNotFound = Error.NotFound("access.role_assignment.unit_not_found", "The org unit doesn't exist.");

    /// <summary>A deactivated user can't be given a role. An invited one can.</summary>
    public static readonly Error RoleAssignmentUserDeactivated =
        Error.Conflict("access.role_assignment.user_deactivated", "The user is deactivated, so they can't be given a role.");

    /// <summary>An archived position has no holder, now or later, so a role given to it would give nothing (owner's decision, 2026-12-16).</summary>
    public static readonly Error RoleAssignmentPositionArchived =
        Error.Conflict("access.role_assignment.position_archived", "The position is archived, so it can't be given a role.");

    /// <summary>An archived org unit takes nothing new, and a role given on it would give nothing (owner's decision, 2026-12-16).</summary>
    public static readonly Error RoleAssignmentUnitArchived =
        Error.Conflict("access.role_assignment.unit_archived", "The org unit is archived, so no role can be given on it.");

    /// <summary>Tenant Admin is assigned at Tenant scope only (ADR-0028): an administrator of one division is a role the tenant defines.</summary>
    public static readonly Error RoleAssignmentTenantScopeOnly =
        Error.Conflict("access.role_assignment.tenant_scope_only", "Tenant Admin is assigned at Tenant scope only.");

    /// <summary>
    /// The principal already has the role on this scope (the same unit and the same choice of sub-units) at dates that overlap
    /// (owner's decision, 2026-12-16).
    /// </summary>
    public static readonly Error RoleAssignmentAlreadyAssigned = Error.Conflict(
        "access.role_assignment.already_assigned", "The principal already has this role on this scope during this period.");

    /// <summary>A role assignment ends after it starts: its end is excluded, so an end at its start would give the role for no time at all.</summary>
    public static readonly Error RoleAssignmentEndNotAfterStart =
        Error.Invalid("access.role_assignment.end_not_after_start", "The role assignment's end must come after its start.");

    /// <summary>A new end is never in the past: rights are never withdrawn retroactively (owner's decision, 2026-12-16). Revoking ends one now.</summary>
    public static readonly Error RoleAssignmentEndInPast =
        Error.Invalid("access.role_assignment.end_in_past", "The role assignment's end can't be in the past.");

    /// <summary>A role assignment that has ended, or was revoked, stays as it is: grant a new one.</summary>
    public static readonly Error RoleAssignmentEnded = Error.Conflict("access.role_assignment.ended", "The role assignment has already ended.");

    /// <summary>
    /// Last-admin protection (ADR-0028): the tenant keeps at least one Tenant Admin assignment made directly to an Active user, started, with no end.
    /// The successor's is granted first, then this one can end.
    /// </summary>
    public static readonly Error RoleAssignmentLastAdmin = Error.Conflict(
        "access.role_assignment.last_admin",
        "This is the tenant's last Tenant Admin assignment to an active user with no end. Give Tenant Admin to another user first.");

    /// <summary>A validation code: sub-units without a unit, at Tenant scope, which covers everything already.</summary>
    public const string RoleAssignmentSubUnitsWithoutUnit = "access.role_assignment.sub_units_without_unit";

    /// <summary>A validation code: a permission that isn't in the catalog.</summary>
    public const string PermissionUnknown = "access.role.permission_unknown";

    /// <summary>A validation code: a permission that every user holds (<c>EveryUser</c>), which no role holds (ADR-0028).</summary>
    public const string PermissionEveryUser = "access.role.permission_every_user";
}
