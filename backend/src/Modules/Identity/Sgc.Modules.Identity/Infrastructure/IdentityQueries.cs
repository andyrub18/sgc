using System.Security.Claims;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>The Identity module's answers to other modules (<see cref="IIdentityQueries"/>).</summary>
internal sealed class IdentityQueries : IIdentityQueries
{
    public UserId? FindUserId(ClaimsPrincipal principal) => principal.FindUserId();
}
