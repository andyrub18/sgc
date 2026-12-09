using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Meets a <see cref="PermissionRequirement"/> when the registered <see cref="IPermissionResolver"/> says the user holds the permission, in any scope.
/// That's the endpoint's coarse check only: with a resource, such as a document (ADR-0007), it decides nothing, so the resource's own check must succeed.
/// </summary>
internal sealed class PermissionAuthorizationHandler(IPermissionResolver resolver) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        // The authorization middleware passes the request as the resource; a handler's resource check passes the resource itself.
        if (context.User.Identity?.IsAuthenticated != true || context.Resource is not (null or HttpContext))
        {
            return;
        }

        var ct = context.Resource is HttpContext http ? http.RequestAborted : CancellationToken.None;
        if (await resolver.HasPermissionAsync(context.User, requirement.Permission, ct))
        {
            context.Succeed(requirement);
        }
    }
}
