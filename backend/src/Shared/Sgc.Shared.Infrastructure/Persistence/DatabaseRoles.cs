using Npgsql;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// The application's database role (ADR-0005): it reads and writes rows, owns nothing, and row-level security applies to it.
/// The migration service creates the schemas as the role that owns them, and that role gives the application role the use of them.
/// </summary>
public static class DatabaseRoles
{
    /// <summary>
    /// The application role, created by <c>deploy/postgres/init/01-roles.sql</c>. Its name is the same in every environment,
    /// so that a migration can name it (<c>REVOKE … FROM sgc_app</c>).
    /// </summary>
    public const string AppRole = "sgc_app";

    /// <summary>
    /// Gives <see cref="AppRole"/> the use of every schema, table and sequence that the connected role creates from now on:
    /// <c>USAGE</c> on schemas, <c>SELECT, INSERT, UPDATE, DELETE</c> on tables (views included), and <c>USAGE</c> on sequences,
    /// which is enough for <c>nextval</c> but not for <c>setval</c>. It sets exactly these rights, whatever an earlier run granted,
    /// and running it again changes nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These are Postgres default privileges: each object gets its grants when it's created, so the migration service runs this
    /// before it creates anything. Objects that existed before it ran get nothing from it.
    /// </para>
    /// <para>
    /// A migration may take rights back on a table it creates, and nothing gives them back later: the audit log (Phase 0 task F1)
    /// revokes <c>UPDATE</c> and <c>DELETE</c> from the application role, and a trigger refuses them anyway.
    /// </para>
    /// <para>
    /// The owner bypasses row-level security, and a view reads its tables as its owner: a view over tenant data is created
    /// <c>WITH (security_invoker = true)</c>, or the application role would see every tenant's rows through it.
    /// </para>
    /// </remarks>
    /// <param name="connectionString">The connection, as the role that runs the migrations and owns what they create.</param>
    /// <param name="ct">Cancels the change, which runs in one transaction. The role must exist.</param>
    public static async Task GrantAppRoleAsync(string connectionString, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // DDL as the owner, not tenant data: it doesn't need EF Core's connection, nor app.tenant_id.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        // REVOKE first, since GRANT only adds: rights an earlier version granted must not linger.
        await using var command = new NpgsqlCommand(
            $"""
            ALTER DEFAULT PRIVILEGES REVOKE ALL ON SCHEMAS FROM {AppRole};
            ALTER DEFAULT PRIVILEGES REVOKE ALL ON TABLES FROM {AppRole};
            ALTER DEFAULT PRIVILEGES REVOKE ALL ON SEQUENCES FROM {AppRole};
            ALTER DEFAULT PRIVILEGES GRANT USAGE ON SCHEMAS TO {AppRole};
            ALTER DEFAULT PRIVILEGES GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {AppRole};
            ALTER DEFAULT PRIVILEGES GRANT USAGE ON SEQUENCES TO {AppRole};
            """,
            connection,
            transaction);
        await command.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
