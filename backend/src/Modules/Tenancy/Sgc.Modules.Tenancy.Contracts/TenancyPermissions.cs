namespace Sgc.Modules.Tenancy.Contracts;

/// <summary>The Tenancy module's permissions (ADR-0007).</summary>
public static class TenancyPermissions
{
    /// <summary>Read the tenant's branding: <c>GET /api/v1/tenant/branding</c>. In Phase 0, every signed-in user holds it, as every read permission (D4).</summary>
    public const string BrandingRead = "tenancy.branding.read";

    /// <summary>Change the tenant's branding: <c>PUT /api/v1/tenant/branding</c>. A configuration change, so task E3 audits it (ADR-0014).</summary>
    public const string BrandingManage = "tenancy.branding.manage";
}
