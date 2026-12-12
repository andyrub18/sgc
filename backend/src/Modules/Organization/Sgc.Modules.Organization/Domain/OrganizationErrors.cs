using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// The Organization module's expected failures and validation codes, each starting with <c>organization.</c>.
/// The web app has an FR/HT/EN message for each code.
/// </summary>
internal static class OrganizationErrors
{
    /// <summary>The tenant has no org unit with this id: it never existed, or it's another tenant's.</summary>
    public static readonly Error UnitNotFound = Error.NotFound("organization.unit.not_found", "The org unit doesn't exist.");

    /// <summary>The tenant has no org unit with the parent's id: it never existed, or it's another tenant's, which must look the same.</summary>
    public static readonly Error ParentNotFound = Error.NotFound("organization.unit.parent_not_found", "The parent org unit doesn't exist.");

    /// <summary>Another active org unit of the tenant has the code, whatever the case. An archived unit's code is free again.</summary>
    public static readonly Error CodeTaken = Error.Conflict("organization.unit.code_taken", "Another active org unit has this code, whatever the case.");

    /// <summary>A unit can't be created or moved under an archived one.</summary>
    public static readonly Error ParentArchived = Error.Conflict("organization.unit.parent_archived", "The parent org unit is archived.");

    /// <summary>An archived unit can't be changed, moved or archived again (Phase 1 has no restore).</summary>
    public static readonly Error UnitArchived = Error.Conflict("organization.unit.archived", "The org unit is archived, so it can't be changed or moved.");

    /// <summary>A move under the unit itself or one of its descendants would cut its subtree out of the tree.</summary>
    public static readonly Error MoveIntoOwnSubtree =
        Error.Conflict("organization.unit.move_into_own_subtree", "An org unit can't move under itself or one of its sub-units.");

    /// <summary>A unit with an active sub-unit (and, from task B3, an active position) can't be archived: they'd be left in an archived unit.</summary>
    public static readonly Error UnitNotEmpty =
        Error.Conflict("organization.unit.not_empty", "The org unit has an active sub-unit. Archive or move it first.");
}
