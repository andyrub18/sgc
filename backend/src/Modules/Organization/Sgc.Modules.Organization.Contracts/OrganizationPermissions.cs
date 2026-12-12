namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// The Organization module's permissions (ADR-0007), each registered with its reach (ADR-0028, Phase 1 §3).
/// Its endpoints come with tasks B2 to B8.
/// </summary>
public static class OrganizationPermissions
{
    /// <summary>
    /// Read org units, positions and their holders. EveryUser: every signed-in user reads the whole org chart,
    /// which later pickers (approvers, readers) need (project owner, 2026-12-12).
    /// </summary>
    public const string Read = "organization.read";

    /// <summary>Create, change, move and archive org units and positions. OrgUnit: the handler checks the unit concerned (C6).</summary>
    public const string StructureManage = "organization.structure.manage";

    /// <summary>
    /// Start and end assignments on a unit's positions. OrgUnit: the handler checks the position's unit (C6).
    /// A holder gets the roles assigned to the position, so every assignment is audited.
    /// </summary>
    public const string AssignmentsManage = "organization.assignments.manage";

    /// <summary>Import the org chart from CSV files (B7, B8). Tenant: an import may touch any unit of the tenant.</summary>
    public const string Import = "organization.import";
}
