using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>What the writes to a tenant's roles need beyond EF Core's tracking: the roles lock, and the stored state the rules read (task C2).</summary>
internal static class RoleWrites
{
    /// <summary>
    /// Takes the tenant's roles lock until the transaction ends. Every write to roles takes it first, before it reads anything,
    /// so that two roles never get the same name at once. Task C4's role assignments take it too, so that a role is never deleted
    /// while it's being assigned. The unique index on the names backs the rule anyway.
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
}
