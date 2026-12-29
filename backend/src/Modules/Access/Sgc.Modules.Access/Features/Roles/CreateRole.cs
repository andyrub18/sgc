using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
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
/// <c>POST /api/v1/access/roles</c>: creates a role of the tenant's, without a template key (Phase 1 task C2).
/// It publishes <c>RoleCreated</c>, which the audit log records.
/// </summary>
internal static class CreateRole
{
    public static RouteGroupBuilder MapCreateRole(this RouteGroupBuilder roles)
    {
        roles.MapPost("/", HandleAsync)
            .RequirePermission(AccessPermissions.RolesManage)
            .WithName("CreateRole")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roles;
    }

    private static async Task<Results<Created<RoleResponse>, ProblemHttpResult>> HandleAsync(
        CreateRoleRequest request,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        PermissionCatalog catalog,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");
        var roleCatalog = catalog.ForRoles();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        var nameTaken = await db.IsRoleNameTakenAsync(request.Name, except: null, ct);
        var created = Role.Create(request.Name, request.Description, request.Permissions, roleCatalog, nameTaken, userId, clock.GetUtcNow());
        if (created.Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes RoleCreated through the outbox, in the same transaction (ADR-0010).
        db.Roles.Add(created.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Created($"/api/v1/access/roles/{created.Value.Id}", RoleResponse.From(created.Value, db.VersionOf(created.Value), roleCatalog));
    }
}

/// <summary>A new role.</summary>
/// <param name="Name">
/// 1 to 100 characters on one line, once the spaces around it are removed. It's stored trimmed. No other role of the tenant may have it,
/// whatever the case of its ASCII letters.
/// </param>
/// <param name="Description">Up to 500 characters on one line, stored trimmed. It may be empty.</param>
/// <param name="Permissions">
/// The permissions it gives, by name, in any order; a name given twice counts once. Each must be in the catalog (<c>GET /access/permissions</c>),
/// and not one every user holds (reach <c>everyUser</c>). It may be empty.
/// </param>
internal sealed record CreateRoleRequest(string Name, string Description, IReadOnlyList<string> Permissions);

internal sealed class CreateRoleRequestValidator(PermissionCatalog catalog) : IRequestValidator<CreateRoleRequest>
{
    public void Validate(CreateRoleRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateRole(request.Name, request.Description, request.Permissions, catalog);
    }
}
