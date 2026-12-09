using System.Security.Claims;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>SGC's claims in the session (ADR-0006): <c>sgc:user_id</c> and <c>sgc:tenant_id</c>, which only sign-in adds.</summary>
internal static class SessionClaims
{
    /// <summary>
    /// Removes every <c>sgc:*</c> claim that came with the provider's token (ADR-0005). <c>FindFirst</c> returns the first match,
    /// so one the provider sent would be read as SGC's: a tenant or a user id taken from outside SGC.
    /// It ignores case, as <c>FindFirst</c> does: <c>SGC:tenant_id</c> would match too.
    /// </summary>
    public static void RemoveProviderClaims(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        foreach (var identity in principal.Identities)
        {
            foreach (var claim in identity.FindAll(claim => claim.Type.StartsWith(SgcClaimTypes.Prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                identity.RemoveClaim(claim);
            }
        }
    }

    /// <summary>Adds the user's SGC id and tenant to the identity that becomes the session.</summary>
    public static void Add(ClaimsIdentity identity, UserId userId, TenantId tenantId)
    {
        ArgumentNullException.ThrowIfNull(identity);
        identity.AddClaim(new Claim(SgcClaimTypes.UserId, userId.ToString()));
        identity.AddClaim(new Claim(SgcClaimTypes.TenantId, tenantId.ToString()));
    }

    /// <summary>The signed-in user's SGC id, or <see langword="null"/> without a session, or with one that has no valid id.</summary>
    public static UserId? FindUserId(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return UserId.TryParse(principal.FindFirstValue(SgcClaimTypes.UserId), null, out var userId) ? userId : null;
    }

    /// <summary>
    /// Whether the session carries both of SGC's claims, as each session since task D3 does. A session without them, such as one started
    /// before D3, can't say who the user is in SGC.
    /// </summary>
    public static bool HasSgcClaims(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindUserId() is not null && TenantId.TryParse(principal.FindFirstValue(SgcClaimTypes.TenantId), null, out _);
    }
}
