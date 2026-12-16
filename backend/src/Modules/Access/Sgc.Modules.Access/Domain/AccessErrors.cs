using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// The Access module's expected failures and validation codes, each starting with <c>access.</c>.
/// The web app has an FR/HT/EN message for each code. Task C4 adds the role assignments'.
/// </summary>
internal static class AccessErrors
{
    /// <summary>The tenant has no role with this id: it never existed, it was deleted, or it's another tenant's.</summary>
    public static readonly Error RoleNotFound = Error.NotFound("access.role.not_found", "The role doesn't exist.");

    /// <summary>Another role of the tenant has the name, whatever the case of its ASCII letters.</summary>
    public static readonly Error RoleNameTaken = Error.Conflict("access.role.name_taken", "Another role has this name, whatever the case.");

    /// <summary>Tenant Admin holds every permission by definition (ADR-0028): a change may rename it, but not change its permissions.</summary>
    public static readonly Error RolePermissionsFixed =
        Error.Conflict("access.role.permissions_fixed", "Tenant Admin holds every permission: its permissions can't be changed.");

    /// <summary>Tenant Admin can't be deleted (ADR-0028).</summary>
    public static readonly Error RoleNotDeletable = Error.Conflict("access.role.not_deletable", "Tenant Admin can't be deleted.");

    /// <summary>A validation code: a permission that isn't in the catalog.</summary>
    public const string PermissionUnknown = "access.role.permission_unknown";

    /// <summary>A validation code: a permission that every user holds (<c>EveryUser</c>), which no role holds (ADR-0028).</summary>
    public const string PermissionEveryUser = "access.role.permission_every_user";
}
