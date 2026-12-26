using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// The locks that serialize a tenant's writes when a rule reads other rows of the tenant: a unique name, the shape of a tree, the last administrator.
/// In a transaction, take the lock first, then read, decide and save.
/// </summary>
public static class TenantLockExtensions
{
    /// <summary>
    /// Takes the lock <paramref name="name"/> of <paramref name="tenant"/> until the transaction ends, and waits for whoever holds it.
    /// It's an advisory lock, which belongs to the database and not to a table: a module that takes another module's lock, whose name that module's
    /// Contracts publish, reads none of its tables (ADR-0002, ADR-0030). A transaction that takes several takes them in the order backend.md gives (Persistence).
    /// </summary>
    /// <param name="db">The module's context, with a transaction (<c>Database.BeginTransactionAsync</c>).</param>
    /// <param name="name">What the lock protects, as <c>&lt;module&gt;.&lt;what&gt;</c>, such as <c>identity.users</c>.</param>
    /// <param name="tenant">The current tenant: another tenant's writes never wait.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <exception cref="InvalidOperationException">There is no transaction: Postgres would release the lock at once.</exception>
    public static async Task LockTenantAsync(this ModuleDbContext db, string name, TenantId tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException($"The lock {name} lasts for a transaction: begin one first.");
        }

        // One key per name and tenant, hashed to the 64 bits an advisory lock takes.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name + ":" + tenant}, 0))", ct);
    }
}
