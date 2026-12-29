using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary>
/// <c>PUT /api/v1/access/roles/{id}</c>: changes a role's name, description and permissions (Phase 1 task C2). A change publishes
/// <c>RoleChanged</c> with the values before and after, which the audit log records; values equal to the current ones publish nothing.
/// Tenant Admin can be renamed, but its permissions can't change (409). A role that changed since the user read it, whose version isn't the request's
/// any more, isn't changed either (409): the user's change would undo someone else's without anyone knowing (task E9).
/// </summary>
internal static class ChangeRole
{
    public static RouteGroupBuilder MapChangeRole(this RouteGroupBuilder roles)
    {
        roles.MapPut("/{id}", HandleAsync)
            .RequirePermission(AccessPermissions.RolesManage)
            .WithName("ChangeRole")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roles;
    }

    private static async Task<Results<Ok<RoleResponse>, ProblemHttpResult>> HandleAsync(
        RoleId id,
        ChangeRoleRequest request,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        PermissionCatalog catalog,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");
        var roleCatalog = catalog.ForRoles();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        // The query filter reads the request's tenant only, so another tenant's role is as missing as one that never existed (ADR-0005).
        var role = await db.Roles.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (role is null)
        {
            return AccessErrors.RoleNotFound.ToProblem();
        }

        // Read under the roles lock, as the name is: no other change can come between the comparison and the save.
        var stale = db.VersionOf(role) != request.Version;
        var nameTaken = await db.IsRoleNameTakenAsync(request.Name, except: id, ct);
        if (role.Change(request.Name, request.Description, request.Permissions, roleCatalog, stale, nameTaken, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(RoleResponse.From(role, db.VersionOf(role), roleCatalog));
    }
}

/// <summary>The role's new name, description and permissions. All three are required: the request replaces them. So is the version they start from.</summary>
/// <param name="Name">
/// 1 to 100 characters on one line, once the spaces around it are removed. It's stored trimmed. No other role of the tenant may have it,
/// whatever the case of its ASCII letters.
/// </param>
/// <param name="Description">Up to 500 characters on one line, stored trimmed. It may be empty.</param>
/// <param name="Permissions">
/// The permissions it gives from now on, by name, in any order; a name given twice counts once. Each must be in the catalog,
/// and not one every user holds. Tenant Admin's must be the ones it holds, as its <c>GET</c> lists them: they can't change.
/// </param>
/// <param name="Version">The <c>version</c> of the role as the user read it, when they started to change it.</param>
internal sealed record ChangeRoleRequest(string Name, string Description, IReadOnlyList<string> Permissions, string Version);

internal sealed class ChangeRoleRequestValidator(PermissionCatalog catalog) : IRequestValidator<ChangeRoleRequest>
{
    public void Validate(ChangeRoleRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateRole(request.Name, request.Description, request.Permissions, catalog);

        // Opaque: one that no role ever had is an old one.
        if (request.Version is null)
        {
            errors.Add(nameof(request.Version), ValidationCodes.Required);
        }
    }
}
