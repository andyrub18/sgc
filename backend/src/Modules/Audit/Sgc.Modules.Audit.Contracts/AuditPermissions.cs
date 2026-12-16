namespace Sgc.Modules.Audit.Contracts;

/// <summary>
/// The Audit module's permissions (ADR-0007). Reading the audit log is the Auditor's own permission, beyond a read-only role:
/// until the Access module's resolver (Phase 1, C7), only <c>sgc-admin</c> holds these, as they have Tenant reach (ADR-0028).
/// </summary>
public static class AuditPermissions
{
    /// <summary>Read the tenant's audit log, newest entry first: <c>GET /api/v1/audit/entries</c> (ADR-0014, task F4).</summary>
    public const string Read = "audit.read";

    /// <summary>Recompute the tenant's audit chain and find the first broken link: <c>GET /api/v1/audit/verify</c> (ADR-0014, task F3).</summary>
    public const string Verify = "audit.verify";
}
