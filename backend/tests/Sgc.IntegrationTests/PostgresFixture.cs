using Npgsql;
using Sgc.IntegrationTests;
using Sgc.Shared.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Sgc.IntegrationTests;

/// <summary>
/// One Postgres container for the whole test run. Each test gets its own empty database from it.
/// The container's user is a superuser, which bypasses row-level security; <see cref="AppRole"/> doesn't.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    /// <summary>
    /// The application's role, without superuser rights: row-level security applies to it. It has the real name,
    /// so that a migration naming it (<c>REVOKE … FROM sgc_app</c>, F1) runs here too.
    /// </summary>
    public const string AppRole = DatabaseRoles.AppRole;

    // The image of the local environment (ADR-0004, task H1): keep the two equal.
    internal const string Image = "pgvector/pgvector:0.8.7-pg18";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();
    private readonly string _appRolePassword = Guid.NewGuid().ToString("N"); // generated per run, never stored

    /// <summary>Creates an empty database and returns its connection string, for the superuser.</summary>
    public async Task<string> CreateDatabaseAsync(CancellationToken ct)
    {
        var name = $"test_{Guid.NewGuid():N}";
        await ExecuteAsync(_container.GetConnectionString(), $"CREATE DATABASE {name}", ct); // generated name, never input

        // No pooling: idle pooled connections to hundreds of test databases would exhaust max_connections.
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name, Pooling = false }.ConnectionString;
    }

    /// <summary>The same database, connected as <see cref="AppRole"/>.</summary>
    public string AsAppRole(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Username = AppRole, Password = _appRolePassword }.ConnectionString;

    /// <summary>Runs SQL written by the test itself.</summary>
    public static async Task ExecuteAsync(string connectionString, string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Runs a query written by the test itself and reads each row.</summary>
    public static async Task<List<T>> QueryAsync<T>(string connectionString, string sql, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);

        var rows = new List<T>();
        while (await reader.ReadAsync(ct))
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ExecuteAsync(
            _container.GetConnectionString(),
            $"CREATE ROLE {AppRole} LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD '{_appRolePassword}'",
            CancellationToken.None);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
