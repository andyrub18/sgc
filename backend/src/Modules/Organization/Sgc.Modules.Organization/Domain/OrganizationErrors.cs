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

    /// <summary>An archived unit can't be changed, moved, archived again or given a head (Phase 1 has no restore).</summary>
    public static readonly Error UnitArchived = Error.Conflict("organization.unit.archived", "The org unit is archived, so it can't be changed, moved or given a head.");

    /// <summary>A move under the unit itself or one of its descendants would cut its subtree out of the tree.</summary>
    public static readonly Error MoveIntoOwnSubtree =
        Error.Conflict("organization.unit.move_into_own_subtree", "An org unit can't move under itself or one of its sub-units.");

    /// <summary>A unit with an active sub-unit can't be archived: the sub-unit would be left under an archived unit.</summary>
    public static readonly Error UnitNotEmpty =
        Error.Conflict("organization.unit.not_empty", "The org unit has an active sub-unit. Archive or move it first.");

    /// <summary>A unit with an active position can't be archived: the position would be left in an archived unit (B3).</summary>
    public static readonly Error UnitHasPositions =
        Error.Conflict("organization.unit.has_positions", "The org unit has an active position. Archive or move it first.");

    /// <summary>A unit's head is one of its own positions (ADR-0009's <c>UnitHead</c>).</summary>
    public static readonly Error HeadOutsideUnit =
        Error.Conflict("organization.unit.head_outside_unit", "The head of an org unit must be one of its own positions.");

    /// <summary>The tenant has no position with this id: it never existed, or it's another tenant's.</summary>
    public static readonly Error PositionNotFound = Error.NotFound("organization.position.not_found", "The position doesn't exist.");

    /// <summary>The tenant has no position with the id the position would report to: it never existed, or it's another tenant's.</summary>
    public static readonly Error ReportsToNotFound =
        Error.NotFound("organization.position.reports_to_not_found", "The position to report to doesn't exist.");

    /// <summary>Another active position of the tenant has the code, whatever the case. An archived position's code is free again.</summary>
    public static readonly Error PositionCodeTaken =
        Error.Conflict("organization.position.code_taken", "Another active position has this code, whatever the case.");

    /// <summary>A position can't be created in an archived unit, or moved to one.</summary>
    public static readonly Error PositionUnitArchived = Error.Conflict("organization.position.unit_archived", "The org unit is archived.");

    /// <summary>An archived position can't be changed, archived again, or made a unit's head (Phase 1 has no restore).</summary>
    public static readonly Error PositionArchived =
        Error.Conflict("organization.position.archived", "The position is archived, so it can't be changed or be a unit's head.");

    /// <summary>A position can't report to an archived one.</summary>
    public static readonly Error ReportsToArchived =
        Error.Conflict("organization.position.reports_to_archived", "The position to report to is archived.");

    /// <summary>Following the reporting lines from the position to report to would come back to the position itself.</summary>
    public static readonly Error ReportingCycle =
        Error.Conflict("organization.position.reporting_cycle", "A position can't report to itself or to a position that reports to it, directly or not.");

    /// <summary>A position that an active position reports to can't be archived: the reporting line would point to an archived position.</summary>
    public static readonly Error PositionHasReports =
        Error.Conflict("organization.position.has_reports", "An active position reports to this one. Change its reporting line first.");
}
