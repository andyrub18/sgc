using System.Data;
using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sgc.Shared.Infrastructure.Tenancy;

// Code that breaks the rules on purpose. Nothing runs it. SGC's own code gives most rules nothing to find, so a rule with a wrong type name or
// a blind spot would pass unnoticed: each rule's test also scans this code and must report every case here.
// The compiler moves the code of async methods and lambdas into nested types of its own, so several cases hide there.
namespace Sgc.ArchitectureTests.Canaries;

/// <summary>Skips the tenant query filter, or takes a connection that EF Core didn't open (ADR-0005, see <see cref="PersistenceTests"/>).</summary>
internal static class BypassesTenancy
{
    public static IQueryable<object> IgnoreEveryFilter(IQueryable<object> query) => query.IgnoreQueryFilters();

    public static IQueryable<object> IgnoreTheTenantFilter(IQueryable<object> query) => query.IgnoreQueryFilters(["tenant"]);

    public static async Task<DbConnection> ConnectionAsync(DbContext db, CancellationToken ct)
    {
        await Task.Yield();
        return db.Database.GetDbConnection();
    }
}

/// <summary>Uses savepoints, through EF Core, ADO.NET and SQL (C5, see <see cref="PersistenceTests"/>).</summary>
internal static class UsesSavepoints
{
    public static async Task EfCoreAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        transaction.CreateSavepoint("canary");
        await transaction.CreateSavepointAsync("canary", ct);
        transaction.RollbackToSavepoint("canary");
        await transaction.RollbackToSavepointAsync("canary", ct);
        transaction.ReleaseSavepoint("canary");
        await transaction.ReleaseSavepointAsync("canary", ct);
    }

    public static async Task AdoNetAsync(DbTransaction transaction, CancellationToken ct)
    {
        transaction.Save("canary");
        await transaction.SaveAsync("canary", ct);
        transaction.Rollback("canary");
        await transaction.RollbackAsync("canary", ct);
        transaction.Release("canary");
        await transaction.ReleaseAsync("canary", ct);
    }

    public static Task<int> SqlAsync(DbContext db, CancellationToken ct) => db.Database.ExecuteSqlRawAsync("savepoint canary", ct);
}

/// <summary>Rolls back a whole transaction, which is allowed: only the overloads that name a savepoint are forbidden.</summary>
internal static class RollsBackATransaction
{
    public static async Task RollBackAsync(DbTransaction transaction, CancellationToken ct)
    {
        transaction.Rollback();
        await transaction.RollbackAsync(ct);
    }
}

/// <summary>Opens a connection of its own, in an async method's body only (see <see cref="PersistenceTests"/>).</summary>
internal static class OpensItsOwnConnection
{
    public static async Task<int> ProcessIdAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var connection = await services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(ct);
        return connection.ProcessID;
    }
}

/// <summary>Uses a connection through ADO.NET's interface only, as Dapper does, in a lambda only (see <see cref="PersistenceTests"/>).</summary>
internal static class UsesAnAdoNetConnection
{
    public static Func<object, int> Timeout { get; } = connection => ((IDbConnection)connection).ConnectionTimeout;
}

/// <summary>Uses EF Core in an async method's body only (see <see cref="DomainTests"/>).</summary>
internal static class DomainUsingEfCoreInAnAsyncMethod
{
    public static async Task<int> CountAsync(IQueryable<object> query, CancellationToken ct)
    {
        await Task.Yield();
        return await query.CountAsync(ct);
    }
}

/// <summary>Uses EF Core in a lambda only (see <see cref="DomainTests"/>).</summary>
internal static class DomainUsingEfCoreInALambda
{
    public static Func<IQueryable<object>, IQueryable<object>> Tracked { get; } = query => query.AsTracking();
}

/// <summary>Uses ASP.NET Core in a method's body only (see <see cref="DomainTests"/>).</summary>
internal static class DomainUsingAspNetCore
{
    public static object Path(object context) => ((HttpContext)context).Request.Path;
}

/// <summary>Uses Shared.Infrastructure, which wraps EF Core, in a lambda only (see <see cref="DomainTests"/>).</summary>
internal static class DomainUsingSharedInfrastructure
{
    public static Func<object, bool> HasTenant { get; } = context => ((ITenantContext)context).HasTenant;
}
