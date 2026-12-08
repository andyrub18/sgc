namespace Sgc.Shared.Infrastructure.Security;

/// <summary>The claims SGC adds to a signed-in user. The Identity module adds them when the user signs in (task D3).</summary>
public static class SgcClaimTypes
{
    /// <summary>The user's id in SGC, which telemetry records as <c>user.id</c>.</summary>
    public const string UserId = "sgc:user_id";
}
