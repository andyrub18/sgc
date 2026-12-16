namespace Sgc.Modules.Access.Contracts;

/// <summary>
/// The Access module's permissions (ADR-0007), each registered with its reach (ADR-0028, Phase 1 §3). All three are Tenant:
/// roles and role assignments belong to no org unit. Their endpoints come with tasks C1, C2 and C4.
/// </summary>
public static class AccessPermissions
{
    /// <summary>Read the permission catalog (C1), the roles (C2) and the role assignments (C4).</summary>
    public const string RolesRead = "access.roles.read";

    /// <summary>Create, change and delete roles (C2).</summary>
    public const string RolesManage = "access.roles.manage";

    /// <summary>
    /// Give, change and revoke role assignments (C4). With <see cref="RolesManage"/>, it amounts to Tenant Admin:
    /// no template but Tenant Admin holds either (Phase 1 §6).
    /// </summary>
    public const string AssignmentsManage = "access.assignments.manage";
}
