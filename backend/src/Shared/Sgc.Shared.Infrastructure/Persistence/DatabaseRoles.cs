using Npgsql;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// The application's database role (ADR-0005): it reads and writes rows, owns nothing, and row-level security applies to it.
/// The migration service creates the schemas as the role that owns them, and that role gives the application role the use of them
/// (<see cref="DatabaseMigration"/>).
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
    internal static async Task GrantAppRoleAsync(string connectionString, CancellationToken ct)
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

    /// <summary>
    /// What makes the connection unfit for the Host (Phase 0 task H3), or nothing when it's connected as <see cref="AppRole"/>
    /// and row-level security always applies to it. The Host refuses to start otherwise (<see cref="AppRoleCheckRegistration.AddAppRoleCheck"/>).
    /// </summary>
    /// <remarks>
    /// Membership counts as much as the role itself: a member can take a role's rights (<c>SET ROLE</c>), and a role's objects too.
    /// Superuser and <c>BYPASSRLS</c> each skip row-level security, and an owner can turn it off on its tables.
    /// </remarks>
    /// <param name="connectionString">The Host's connection.</param>
    /// <param name="ct">Cancels the check.</param>
    internal static async Task<IReadOnlyList<string>> FindAppRoleProblemsAsync(string connectionString, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT current_user::text,
                   (SELECT string_agg(r.rolname, ', ' ORDER BY r.rolname) FROM pg_roles r
                    WHERE pg_has_role(current_user, r.oid, 'MEMBER') AND (r.rolsuper OR r.rolbypassrls)),
                   (SELECT count(*) FROM pg_namespace n WHERE pg_has_role(current_user, n.nspowner, 'MEMBER'))
                   + (SELECT count(*) FROM pg_class c WHERE pg_has_role(current_user, c.relowner, 'MEMBER'))
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        var role = reader.GetString(0);
        var problems = new List<string>();
        if (role != AppRole)
        {
            problems.Add($"it is connected as {role}, not {AppRole}");
        }

        if (!await reader.IsDBNullAsync(1, ct))
        {
            problems.Add($"{role} skips row-level security as, or through, {reader.GetString(1)} (superuser or BYPASSRLS)");
        }

        if (reader.GetInt64(2) is var owned and > 0)
        {
            problems.Add($"{role} owns {owned} schemas, tables or other objects, directly or through a role it belongs to");
        }

        return problems;
    }

    /// <summary>
    /// Takes every right of <see cref="AppRole"/> away on the migration history tables the connected role owns
    /// (<c>&lt;schema&gt;.__ef_migrations_history</c>): default privileges gave it the same rights as on any table,
    /// but the Host never reads them, and they decide what the next migration does. Running it again changes nothing.
    /// </summary>
    /// <param name="connectionString">The connection, as the role that runs the migrations and owns what they create.</param>
    /// <param name="ct">Cancels the change, which runs in one transaction.</param>
    internal static async Task RevokeAppRoleOnMigrationsHistoryAsync(string connectionString, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // format() quotes the names, so a schema's name can't change the statement.
        var statements = new List<string>();
        await using (var query = new NpgsqlCommand(
            """
            SELECT format('REVOKE ALL ON TABLE %I.%I FROM %I', n.nspname, c.relname, @appRole)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'r' AND c.relname = @history AND c.relowner = (SELECT oid FROM pg_roles WHERE rolname = current_user)
            ORDER BY n.nspname
            """,
            connection,
            transaction))
        {
            query.Parameters.AddWithValue("appRole", AppRole);
            query.Parameters.AddWithValue("history", ModuleDbContextRegistration.MigrationsHistoryTable);
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                statements.Add(reader.GetString(0));
            }
        }

        foreach (var statement in statements)
        {
            await using var revoke = new NpgsqlCommand(statement, connection, transaction);
            await revoke.ExecuteNonQueryAsync(ct);
        }

        await transaction.CommitAsync(ct);
    }
}
