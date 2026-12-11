using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.IntegrationTests;

/// <summary>
/// Signs a request in from its headers, with the claims that the session carries after a real sign-in: <c>sub</c>, SGC's <c>sgc:user_id</c>
/// and <c>sgc:tenant_id</c> (the request's tenant, already resolved), and the realm roles as <c>roles</c>, the role claim type (D2).
/// A request without the user header is anonymous.
/// </summary>
internal sealed class TestAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ITenantContext tenantContext)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    public const string UserHeader = "X-Test-User";

    public const string RolesHeader = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var userId))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims =
        [
            new("sub", userId.ToString()),
            new(SgcClaimTypes.UserId, userId.ToString()),
            new(SgcClaimTypes.TenantId, tenantContext.TenantId.ToString()),
            .. Request.Headers[RolesHeader].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(role => new Claim("roles", role)),
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, nameType: "name", roleType: "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
