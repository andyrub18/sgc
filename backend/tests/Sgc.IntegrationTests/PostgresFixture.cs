using Npgsql;
using Sgc.IntegrationTests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Sgc.IntegrationTests;

/// <summary>One Postgres container for the whole test run. Each test gets its own empty database from it.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // The image of the local environment (ADR-0004, task H1): keep the two equal.
    private const string Image = "pgvector/pgvector:0.8.7-pg18";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    /// <summary>Creates an empty database and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(CancellationToken ct)
    {
        var name = $"test_{Guid.NewGuid():N}";

        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection); // generated name, never input
        await command.ExecuteNonQueryAsync(ct);

        // No pooling: idle pooled connections to hundreds of test databases would exhaust max_connections.
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name, Pooling = false }.ConnectionString;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => await _container.StartAsync();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
