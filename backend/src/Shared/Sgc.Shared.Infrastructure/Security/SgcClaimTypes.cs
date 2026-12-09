namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// The claims SGC adds to a signed-in user. The Identity module adds them when the user signs in (task D3, ADR-0006), after removing
/// any claim of this prefix that the identity provider sent. Application code reads the user from these claims only.
/// </summary>
public static class SgcClaimTypes
{
    /// <summary>The prefix of SGC's claims. A claim with it never comes from the identity provider.</summary>
    public const string Prefix = "sgc:";

    /// <summary>The user's id in SGC, which telemetry records as <c>user.id</c>.</summary>
    public const string UserId = Prefix + "user_id";

    /// <summary>The tenant the user signed in to (ADR-0005). The tenant of a request is still the resolved one (<c>ITenantContext</c>), never this claim.</summary>
    public const string TenantId = Prefix + "tenant_id";
}
