namespace Sgc.Modules.Access.Contracts;

/// <summary>The Access module's locks that another module's transaction takes too.</summary>
public static class AccessLocks
{
    /// <summary>
    /// The tenant's roles lock, which every write to roles and role assignments takes. Identity takes it to deactivate a user (Phase 1 task D5), after
    /// its own users lock, before it asks <c>IAccessQueries.HoldsLastTenantAdminAssignmentAsync</c>: otherwise a deactivation and a revoke sent at the
    /// same moment could each pass, and leave the tenant without a Tenant Admin (ADR-0028). Take it with <c>LockTenantAsync</c> (Shared.Infrastructure).
    /// </summary>
    public const string Roles = "access.roles";
}
