namespace Sgc.Modules.Audit.Contracts;

/// <summary>
/// The Audit module's permissions (ADR-0007). Reading the audit log is the Auditor's own permission, beyond a read-only role.
/// They have Tenant reach (ADR-0028): the log is the whole tenant's, so only a role assignment at Tenant scope gives them.
/// </summary>
public static class AuditPermissions
{
    /// <summary>Read the tenant's audit log, newest entry first: <c>GET /api/v1/audit/entries</c> (ADR-0014, task F4).</summary>
    public const string Read = "audit.read";

    /// <summary>Recompute the tenant's audit chain and find the first broken link: <c>GET /api/v1/audit/verify</c> (ADR-0014, task F3).</summary>
    public const string Verify = "audit.verify";
}
