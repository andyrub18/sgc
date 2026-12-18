using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.IntegrationTests;

/// <summary>
/// Signs a request in from its header (<see cref="TestUser"/>), with the claims that the session carries after a real sign-in: <c>sub</c>,
/// and SGC's <c>sgc:user_id</c> and <c>sgc:tenant_id</c> (the request's tenant, already resolved; D3). A request without the header is anonymous.
/// </summary>
internal sealed class TestAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ITenantContext tenantContext)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    public const string UserHeader = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var header))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var userId = TestUser.SignedInAs(header.ToString(), tenantContext.TenantId).ToString();
        List<Claim> claims =
        [
            new("sub", userId),
            new(SgcClaimTypes.UserId, userId),
            new(SgcClaimTypes.TenantId, tenantContext.TenantId.ToString()),
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, nameType: "name", roleType: null));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
