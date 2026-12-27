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

    /// <summary>
    /// The unit, or one of its sub-units, archived ones included, would be past the tree's last level (<see cref="OrgUnit.MaxDepth"/>).
    /// A create and a move answer it, and the import reports it on a row.
    /// </summary>
    public static readonly Error TooDeep =
        Error.Conflict("organization.unit.too_deep", "An org chart has at most 20 levels: the org unit or one of its sub-units would be past the last.");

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

    /// <summary>An archived position can't be changed, archived again, made a unit's head or given a holder (Phase 1 has no restore).</summary>
    public static readonly Error PositionArchived =
        Error.Conflict("organization.position.archived", "The position is archived, so it can't be changed, be a unit's head or be given a holder.");

    /// <summary>A position can't report to an archived one.</summary>
    public static readonly Error ReportsToArchived =
        Error.Conflict("organization.position.reports_to_archived", "The position to report to is archived.");

    /// <summary>Following the reporting lines from the position to report to would come back to the position itself.</summary>
    public static readonly Error ReportingCycle =
        Error.Conflict("organization.position.reporting_cycle", "A position can't report to itself or to a position that reports to it, directly or not.");

    /// <summary>A position that an active position reports to can't be archived: the reporting line would point to an archived position.</summary>
    public static readonly Error PositionHasReports =
        Error.Conflict("organization.position.has_reports", "An active position reports to this one. Change its reporting line first.");

    /// <summary>A position that a user holds, now or later, can't be archived: the assignment would give an archived position (B4).</summary>
    public static readonly Error PositionHasHolders =
        Error.Conflict("organization.position.has_holders", "A user holds the position, now or later. End their assignments first.");

    /// <summary>The tenant has no assignment with this id: it never existed, or it's another tenant's.</summary>
    public static readonly Error AssignmentNotFound = Error.NotFound("organization.assignment.not_found", "The assignment doesn't exist.");

    /// <summary>The tenant has no user with this id: they never existed, or they're another tenant's, which must look the same.</summary>
    public static readonly Error AssignmentUserNotFound = Error.NotFound("organization.assignment.user_not_found", "The user doesn't exist.");

    /// <summary>A deactivated user can't be given a position. An invited one can (Phase 1 task B4).</summary>
    public static readonly Error AssignmentUserDeactivated =
        Error.Conflict("organization.assignment.user_deactivated", "The user is deactivated, so they can't be given a position.");

    /// <summary>
    /// A user has at most one primary assignment at a time (docs/vision.md), unless the new one replaces the current one: one that started
    /// before it and hasn't ended yet.
    /// </summary>
    public static readonly Error PrimaryExists = Error.Conflict(
        "organization.assignment.primary_exists",
        "The user has another primary assignment during this period. Replace it, or make this one acting.");

    /// <summary>A user holds a position once at a time, whatever the kinds (owner's decision, 2026-12-14).</summary>
    public static readonly Error AlreadyHolder =
        Error.Conflict("organization.assignment.already_holder", "The user already holds this position during this period.");

    /// <summary>An assignment ends after it starts: its end is excluded, so an end at its start would give the position for no time at all.</summary>
    public static readonly Error EndNotAfterStart =
        Error.Invalid("organization.assignment.end_not_after_start", "The assignment's end must come after its start.");

    /// <summary>An assignment that has ended, or was withdrawn, can't be ended again.</summary>
    public static readonly Error AssignmentEnded = Error.Conflict("organization.assignment.ended", "The assignment has already ended.");

    /// <summary>Ending only brings an assignment's end closer: a later end could overlap another assignment (owner's decision, 2026-12-14).</summary>
    public static readonly Error EndAfterCurrent =
        Error.Conflict("organization.assignment.end_after_current", "The assignment already ends earlier. Ending can only bring its end closer.");

    // The import's codes (tasks B7 and B8). A request without any file is a validation error; the others are errors of a file's rows, which the report
    // gives with the file, the line and the column. A line of the people file that breaks a rule of assignments gets that rule's code (B4).

    /// <summary>The import's request has no file: <c>units</c>, <c>positions</c> and <c>people</c> each get it.</summary>
    public const string ImportFileRequired = "organization.import.file_required";

    /// <summary>The file is over 2 MiB (the Phase 1 spec's 2 MB). A whole request over 7 MiB gets 413 from the server instead.</summary>
    public const string ImportFileTooLarge = "organization.import.file_too_large";

    /// <summary>The code is on an earlier row of the same file, whatever the case. The later row gets it.</summary>
    public const string ImportDuplicateCode = "organization.import.duplicate_code";

    /// <summary>
    /// No row of the units file and no active unit of the tenant has the code in <c>parent_code</c> or <c>unit_code</c>. An archived unit's code
    /// names nothing: its row would create a new unit.
    /// </summary>
    public const string ImportUnknownUnit = "organization.import.unknown_unit";

    /// <summary>
    /// No row of the positions file and no active position of the tenant has the code in <c>reports_to_code</c>, or in the people file's <c>position_code</c>.
    /// </summary>
    public const string ImportUnknownPosition = "organization.import.unknown_position";

    /// <summary>
    /// Following the parents, as the files would leave them, leads back to the unit: a unit would be its own ancestor. Each row of the loop gets it,
    /// on <c>parent_code</c>.
    /// </summary>
    public const string ImportParentCycle = "organization.import.parent_cycle";

    /// <summary>
    /// Following the reporting lines, as the files would leave them, leads back to the position. Each row of the loop gets it, on <c>reports_to_code</c>.
    /// </summary>
    public const string ImportReportingCycle = "organization.import.reporting_cycle";

    /// <summary>An earlier row of the positions file already makes another position the head of the same unit. The later row gets it.</summary>
    public const string ImportTwoHeads = "organization.import.two_heads";

    /// <summary>
    /// A commit's people file has an address that no user of the tenant has, whatever the case. A dry run counts that person as someone to invite:
    /// the import wizard invites the people first (tasks D7 and E7), then commits.
    /// </summary>
    public const string ImportUserNotFound = "organization.import.user_not_found";

    /// <summary>
    /// Two users of the tenant have the address: one kept an address the identity provider has since given the other (<c>IIdentityQueries</c>).
    /// The line could give the position to the wrong person, so it gives it to neither.
    /// </summary>
    public const string ImportUserAmbiguous = "organization.import.user_ambiguous";
}
