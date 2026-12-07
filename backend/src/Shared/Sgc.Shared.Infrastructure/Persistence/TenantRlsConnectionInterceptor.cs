using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// ADR-0005, layer 2: sets <c>app.tenant_id</c>, which the row-level security policies read, every time EF Core opens a connection.
/// Without a tenant it sets an empty value, which matches no row. A connection opened outside EF Core isn't seen here:
/// raw SQL goes through the DbContext only (<c>backend.md</c>).
/// </summary>
internal sealed class TenantRlsConnectionInterceptor : DbConnectionInterceptor
{
    public static readonly TenantRlsConnectionInterceptor Instance = new();

    private TenantRlsConnectionInterceptor()
    {
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = SetTenantCommand(connection, eventData.Context);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = SetTenantCommand(connection, eventData.Context);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand SetTenantCommand(DbConnection connection, DbContext? context)
    {
        var tenantContext = (context as ModuleDbContext)?.TenantContext;
        var tenantId = tenantContext is { HasTenant: true } ? tenantContext.TenantId.ToString() : "";

        var command = connection.CreateCommand();
        command.CommandText = $"SELECT set_config('{TenantRlsMigrationExtensions.TenantSetting}', @tenant_id, false)";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = tenantId;
        command.Parameters.Add(parameter);
        return command;
    }
}
