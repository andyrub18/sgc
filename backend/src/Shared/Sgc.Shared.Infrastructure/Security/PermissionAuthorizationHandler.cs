using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Meets a <see cref="PermissionRequirement"/> as the registered <see cref="IPermissionResolver"/> decides (ADR-0007):
/// <list type="bullet">
/// <item>at the endpoint, where the resource is the request or nothing, when the user holds the permission in any scope;</item>
/// <item>on an <see cref="OrgUnitResource"/>, a handler's resource check (Phase 1 task C6), when the user's scope for the permission covers it.
/// A refusal is logged with its reason, for support, and not audited.</item>
/// </list>
/// With any other resource, such as a document (Phase 2), it decides nothing, so the resource's own check must succeed.
/// </summary>
internal sealed partial class PermissionAuthorizationHandler(IPermissionResolver resolver, ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    /// <summary>Why a check on an org unit was refused, as the log says it.</summary>
    internal enum UnitRefusal
    {
        /// <summary>The user holds the permission in no scope.</summary>
        NotHeld = 1,

        /// <summary>The top level needs the permission at Tenant scope, and the user holds it on units only.</summary>
        TenantScopeRequired = 2,

        /// <summary>The user holds the permission on units, and none of their scopes covers this one.</summary>
        OutsideScope = 3,
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        switch (context.Resource)
        {
            // The authorization middleware passes the request as the resource.
            case null or HttpContext:
                var ct = context.Resource is HttpContext http ? http.RequestAborted : CancellationToken.None;
                if (await resolver.HasPermissionAsync(context.User, requirement.Permission, ct))
                {
                    context.Succeed(requirement);
                }

                break;

            // A handler's check passes no token (IAuthorizationService takes none). The resolver read the request's assignments at the endpoint's check.
            case OrgUnitResource unit:
                var scope = await resolver.FindScopeAsync(context.User, requirement.Permission, CancellationToken.None);
                if (scope.Covers(unit))
                {
                    context.Succeed(requirement);
                }
                else
                {
                    // The request's span carries the tenant and the user (C7); the path is ids only.
                    var reason = scope.IsNone ? UnitRefusal.NotHeld : unit.Path is null ? UnitRefusal.TenantScopeRequired : UnitRefusal.OutsideScope;
                    LogRefusedOnUnit(logger, requirement.Permission, unit.Path ?? OrgUnitResource.TopLevelText, reason);
                }

                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Request refused: the user lacks the permission {Permission} on the org unit {Unit} ({Reason})")]
    private static partial void LogRefusedOnUnit(ILogger logger, string permission, string unit, UnitRefusal reason);
}
