using System.Security.Claims;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Queries;

/// <summary>What other modules ask the Identity module, in process (ADR-0002). <c>AddIdentityModule</c> registers it, scoped.</summary>
public interface IIdentityQueries
{
    /// <summary>
    /// The signed-in user's id in SGC, from the session (<c>sgc:user_id</c>, ADR-0006), or <see langword="null"/> without a session
    /// or with one that has no valid id. Behind <c>RequirePermission</c> the session always has it: the session cookie ends a session without it (D3).
    /// </summary>
    /// <param name="principal">The request's user.</param>
    UserId? FindUserId(ClaimsPrincipal principal);
}
