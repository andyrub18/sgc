namespace Sgc.Modules.Audit.Contracts;

/// <summary>
/// The Audit module's permissions (ADR-0007). Reading the audit log is the Auditor's own permission, beyond a read-only role:
/// in Phase 0, only <c>sgc-admin</c> holds these (D4's resolver leaves the audit module out of the read permissions).
/// </summary>
public static class AuditPermissions
{
    /// <summary>Read the tenant's audit log, newest entry first: <c>GET /api/v1/audit/entries</c> (ADR-0014, task F4).</summary>
    public const string Read = "audit.read";

    /// <summary>Recompute the tenant's audit chain and find the first broken link: <c>GET /api/v1/audit/verify</c> (ADR-0014, task F3).</summary>
    public const string Verify = "audit.verify";
}
