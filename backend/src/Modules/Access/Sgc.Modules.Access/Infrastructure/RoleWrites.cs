using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// What the writes to a tenant's roles and role assignments need beyond EF Core's tracking: the roles lock, and the stored state the rules read
/// (tasks C2 and C4).
/// </summary>
internal static class RoleWrites
{
    /// <summary>
    /// Takes the tenant's roles lock until the transaction ends. Every write to roles and role assignments takes it first, before it reads anything,
    /// so that two roles never get the same name at once, a role is never deleted while it's being assigned, two grants never overlap, and two
    /// administrators who revoke each other at the same moment leave one of the two (C4). Unique indexes and a foreign key back the rules anyway.
    /// </summary>
    /// <remarks>It needs a transaction (<c>Database.BeginTransactionAsync</c>): Postgres releases the lock when the transaction ends.</remarks>
    public static async Task LockRolesAsync(this AccessDbContext db, TenantId tenant, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The roles lock lasts for a transaction: begin one first.");
        }

        // As Organization's structure lock: one key per tenant, hashed to the 64 bits an advisory lock takes.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"access.roles:" + tenant}, 0))", ct);
    }

    /// <summary>Whether another role of the tenant has <paramref name="name"/>, whatever the case of its ASCII letters (<see cref="Role.NameKey"/>).</summary>
    /// <param name="db">The module's context.</param>
    /// <param name="name">A valid name, trimmed.</param>
    /// <param name="except">The role whose own name doesn't count, when it changes its name.</param>
    /// <param name="ct">Cancels the query.</param>
    public static Task<bool> IsRoleNameTakenAsync(this AccessDbContext db, string name, RoleId? except, CancellationToken ct)
    {
        // lower(name COLLATE "C"), as the unique index has it, so the index answers. It lowers ASCII letters only, as NameKey does,
        // whatever the database's own collation. Npgsql translates ToLower() to lower(): it never runs in .NET, so the culture rules don't apply.
        var key = Role.NameKey(name.Trim());
#pragma warning disable CA1304, CA1311, CA1862
        return db.Roles.AnyAsync(role => role.Id != except && EF.Functions.Collate(role.Name, "C").ToLower() == key, ct);
#pragma warning restore CA1304, CA1311, CA1862
    }

    /// <summary>
    /// The tenant's role assignments that give <paramref name="role"/> to the principal on the scope, whatever their dates: those that overlap
    /// refuse a new grant (<see cref="RoleAssignment.Grant"/>).
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="role">The role.</param>
    /// <param name="principal">The user or the position.</param>
    /// <param name="unit">The unit, or <see langword="null"/> for Tenant scope.</param>
    /// <param name="includeSubUnits">Whether the scope includes the unit's sub-units.</param>
    /// <param name="ct">Cancels the query.</param>
    public static Task<List<RoleAssignment>> SameGrantsAsync(
        this AccessDbContext db, RoleId role, PrincipalReference principal, OrgUnitId? unit, bool includeSubUnits, CancellationToken ct) =>
        db.RoleAssignments.AsNoTracking()
            .Where(assignment => assignment.RoleId == role
                && assignment.PrincipalType == principal.Type
                && assignment.PrincipalId == principal.Id
                && assignment.UnitId == unit
                && assignment.IncludeSubUnits == includeSubUnits)
            .ToListAsync(ct);

    /// <summary>
    /// The tenant's Tenant Admin assignments that count for last-admin protection at <paramref name="now"/> (ADR-0028,
    /// <see cref="RoleAssignment.CountsAsAdminAt"/>): made directly to an Active user, started, with no end. Read them under the roles lock
    /// to decide a refusal, so that two revokes sent together see each other.
    /// </summary>
    /// <remarks>
    /// The users' status comes from the Identity module, in one query: only an Active user counts, so neither a deactivated user nor an invited one,
    /// who hasn't signed in yet, does (Phase 1 task D3; owner's decision, 2026-12-16).
    /// </remarks>
    /// <param name="db">The module's context.</param>
    /// <param name="identity">The Identity module's queries.</param>
    /// <param name="now">The instant.</param>
    /// <param name="ct">Cancels the queries.</param>
    public static async Task<IReadOnlyList<RoleAssignment>> CountingAdminAssignmentsAsync(
        this AccessDbContext db, IIdentityQueries identity, DateTimeOffset now, CancellationToken ct)
    {
        var tenantAdmin = await db.Roles.SingleOrDefaultAsync(role => role.TemplateKey == Role.TenantAdminKey, ct);
        if (tenantAdmin is null)
        {
            return [];
        }

        // The rule's conditions that SQL can check, then the users' status.
        var candidates = await db.RoleAssignments.AsNoTracking()
            .Where(assignment => assignment.RoleId == tenantAdmin.Id
                && assignment.PrincipalType == PrincipalType.User
                && assignment.ValidTo == null
                && assignment.ValidFrom <= now)
            .ToListAsync(ct);
        var users = await identity.FindUsersAsync([.. candidates.Select(assignment => UserId.From(assignment.PrincipalId))], ct);
        return [.. candidates.Where(assignment => assignment.CountsAsAdminAt(
            tenantAdmin, users.TryGetValue(UserId.From(assignment.PrincipalId), out var user) && user.Status == UserStatus.Active, now))];
    }
}
