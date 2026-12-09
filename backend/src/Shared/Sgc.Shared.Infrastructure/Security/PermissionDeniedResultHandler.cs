using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Answers a signed-in user who lacks an endpoint's permission with a 403 problem whose code is <c>authorization.permission_missing</c>.
/// Every other result goes to the framework's handler: a challenge (401, <c>http.unauthorized</c>), or another forbid (403, <c>http.forbidden</c>).
/// </summary>
/// <remarks>
/// The authorization middleware runs before the endpoint's filters, so the caller gets this 403 before the API group checks <c>X-CSRF</c>
/// or validates the request: a user without the permission never learns which fields would be invalid.
/// </remarks>
internal sealed partial class PermissionDeniedResultHandler(ILogger<PermissionDeniedResultHandler> logger) : IAuthorizationMiddlewareResultHandler
{
    // The web app tells it apart from csrf.header_missing, the other 403 of the API, by its code.
    internal static readonly Error PermissionMissing = Error.Forbidden("authorization.permission_missing", "The signed-in user lacks the permission this request needs.");

    private readonly AuthorizationMiddlewareResultHandler _framework = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Forbidden
            && authorizeResult.AuthorizationFailure?.FailedRequirements.OfType<PermissionRequirement>().FirstOrDefault() is { } missing)
        {
            // For support: the request's span already carries the tenant and the user (C7). Not audited (ADR-0007).
            LogPermissionMissing(logger, missing.Permission);
            await PermissionMissing.ToProblem().ExecuteAsync(context);
            return;
        }

        await _framework.HandleAsync(next, context, policy, authorizeResult);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Request refused: the user lacks the permission {Permission}")]
    private static partial void LogPermissionMissing(ILogger logger, string permission);
}
