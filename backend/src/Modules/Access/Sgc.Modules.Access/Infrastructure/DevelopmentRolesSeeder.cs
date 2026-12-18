using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.DefaultRoles;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// At each start of the Host, gives the development tenant its default roles (Phase 1 tasks A2, C3), then gives the development realm's
/// administrator, <see cref="AdministratorEmail"/>, Tenant Admin at Tenant scope (C7), so that the demo tenant has an administrator to sign in with.
/// Each step adds only what's missing.
/// </summary>
/// <remarks>
/// The administrator gets the assignment once: one they ever had, revoked or ended since, means an administrator decided otherwise,
/// and the seeder leaves it so, as it leaves a deleted default role (owner's decision, 2026-12-15). It runs after Identity's seeder,
/// which adds the account to the tenant (D1): the Host registers the Identity module first.
/// </remarks>
internal sealed partial class DevelopmentRolesSeeder(
    DefaultRoles defaultRoles,
    AccessDbContext db,
    ITenantContext tenantContext,
    IIdentityQueries identity,
    TimeProvider clock,
    ILogger<DevelopmentRolesSeeder> logger) : IDevelopmentTenantSeeder
{
    /// <summary>The development realm's administrator account, a user of the development tenant from Identity's development seeder (D1).</summary>
    internal const string AdministratorEmail = "admin@demo.test";

    public async Task SeedAsync(CancellationToken ct)
    {
        await defaultRoles.ApplyAsync(ct);
        await GiveTenantAdminAsync(ct);
    }

    private async Task GiveTenantAdminAsync(CancellationToken ct)
    {
        // Read before the lock, as DefaultRoles reads the tenant's language: Identity's context takes a connection of its own.
        var users = (await identity.FindUsersByEmailAsync([AdministratorEmail], ct)).GetValueOrDefault(AdministratorEmail) ?? [];
        if (users is not [var user])
        {
            LogAdministratorNotFound(logger, users.Count);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        // DefaultRoles skips Tenant Admin when another role has its name.
        if (await db.Roles.SingleOrDefaultAsync(role => role.TemplateKey == Role.TenantAdminKey, ct) is not { } tenantAdmin)
        {
            LogTenantAdminMissing(logger);
            return;
        }

        var principal = new PrincipalReference(PrincipalType.User, user.Id.Value, user.DisplayName, Code: null);
        var sameGrants = await db.SameGrantsAsync(tenantAdmin.Id, principal, unit: null, includeSubUnits: false, ct);
        if (sameGrants.Count != 0)
        {
            return;
        }

        var granted = RoleAssignment.Grant(
            tenantAdmin, principal, user.IsDeactivated, unit: null, unitArchived: false, includeSubUnits: false, validFrom: null, validTo: null,
            sameGrants, grantedBy: null, clock.GetUtcNow());
        if (granted.Error is { } error)
        {
            LogNotGiven(logger, user.Id.Value, error.Code);
            return;
        }

        // Saving publishes RoleAssignmentGranted, which the audit log records with no actor, and bumps the authz version (ADR-0010, ADR-0007).
        db.RoleAssignments.Add(granted.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogGiven(logger, user.Id.Value);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gave Tenant Admin to the development administrator, user {UserId}")]
    private static partial void LogGiven(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gave no Tenant Admin to the development administrator: {Count} users of the tenant have its address")]
    private static partial void LogAdministratorNotFound(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gave no Tenant Admin to the development administrator: the tenant has no Tenant Admin role")]
    private static partial void LogTenantAdminMissing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gave no Tenant Admin to the development administrator, user {UserId}: {Code}")]
    private static partial void LogNotGiven(ILogger logger, Guid userId, string code);
}
