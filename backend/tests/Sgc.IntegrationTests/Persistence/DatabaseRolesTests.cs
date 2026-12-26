using DotNet.Testcontainers.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;
using Testcontainers.PostgreSql;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>
/// The local database's two roles and its extensions (task H1): the scripts in <c>deploy/postgres/init</c>, run by the Postgres image
/// as in the AppHost, and the default privileges with which the migration service lets the application role use what it creates.
/// </summary>
public sealed class DatabaseRolesTests(RolesDatabase database) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheInitScript_CreatesTheMigrator_WhichBypassesRowLevelSecurity_AndTheAppRole_WhichDoesNot()
    {
        var roles = await PostgresFixture.QueryAsync(
            database.Superuser,
            """
            SELECT rolname, rolcanlogin, rolsuper, rolbypassrls, rolcreatedb, rolcreaterole,
                   has_database_privilege(rolname, current_database(), 'CREATE')
            FROM pg_roles WHERE rolname IN ('sgc_migrator', 'sgc_app') ORDER BY rolname
            """,
            reader => (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3),
                reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6)),
            Ct);

        // Columns: login, superuser, bypasses RLS, creates databases, creates roles, creates schemas in the database.
        Assert.Equal(
            [
                ("sgc_app", true, false, false, false, false, false),
                ("sgc_migrator", true, false, true, false, false, true),
            ],
            roles);
    }

    [Fact]
    public async Task TheInitScript_RefusesToRunWithoutBothPasswords()
    {
        var result = await database.Container.ExecAsync(
            ["env", "-u", "SGC_APP_PASSWORD", "psql", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "sgc", "-f", $"{RolesDatabase.InitFolder}/01-roles.sql"],
            Ct);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("SGC_MIGRATOR_PASSWORD and SGC_APP_PASSWORD must both be set", result.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheInitScripts_EnableTheExtensions_WhichTheAppRoleCanUse()
    {
        Assert.Equal(
            ["ltree", "pg_trgm", "unaccent", "vector"],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT extname FROM pg_extension WHERE extname <> 'plpgsql' ORDER BY extname",
                reader => reader.GetString(0),
                Ct));

        Assert.Equal(
            [true],
            await PostgresFixture.QueryAsync(
                database.App,
                """
                SELECT 'a.b'::ltree @> 'a.b.c'::ltree
                   AND similarity('procédure', 'procedure') > 0
                   AND unaccent('procédure') = 'procedure'
                   AND '[1,2]'::vector <-> '[1,2]'::vector = 0
                """,
                reader => reader.GetBoolean(0),
                Ct));
    }

    /// <summary>
    /// A search runs <c>unaccent</c> on a pattern that <see cref="LikePattern"/> already escaped (Phase 1 task D6). A new Postgres version may turn
    /// more characters into a wildcard: this reads them all, so that <see cref="LikePattern"/> learns the new ones.
    /// </summary>
    [Fact]
    public async Task EveryCharacterThatUnaccentTurnsIntoAWildcard_IsEscapedByLikePattern()
    {
        var characters = await PostgresFixture.QueryAsync(
            database.App,
            """
            SELECT chr(code), unaccent(chr(code)) FROM generate_series(1, 65535) AS code
            WHERE code NOT BETWEEN 55296 AND 57343 AND unaccent(chr(code)) ~ '[%_\\]' ORDER BY code
            """,
            reader => (Typed: reader.GetString(0), Unaccented: reader.GetString(1)),
            Ct);

        // The full-width percent sign is one, so the query finds what it looks for.
        Assert.Contains(("\uFF05", "%"), characters);
        Assert.All(characters, character => Assert.Equal(LikePattern.Contains(character.Unaccented), LikePattern.Contains(character.Typed)));
    }

    [Fact]
    public async Task ATestDatabase_HasTheExtensionsOfTheRealOne()
    {
        var test = await database.CreateDatabaseAsync(Ct);
        const string extensions = "SELECT extname FROM pg_extension WHERE extname <> 'plpgsql' ORDER BY extname";

        Assert.Equal(
            await PostgresFixture.QueryAsync(database.Superuser, extensions, reader => reader.GetString(0), Ct),
            await PostgresFixture.QueryAsync(test.Superuser, extensions, reader => reader.GetString(0), Ct));
    }

    [Fact]
    public async Task AfterTheGrants_TheAppRoleReadsAndWritesWhatTheMigratorCreates_ButCannotChangeIt()
    {
        // As the migration service does: the grants first, then the schemas.
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct); // running it again changes nothing
        await PostgresFixture.ExecuteAsync(database.Migrator, "CREATE SCHEMA shelf; CREATE TABLE shelf.items (id serial PRIMARY KEY, name text NOT NULL)", Ct);
        await MessagingRegistration.CreateMessageStorageAsync(Configuration(database.Migrator), NullLoggerFactory.Instance, Ct);

        // The serial column also needs the sequence.
        await PostgresFixture.ExecuteAsync(
            database.App,
            """
            INSERT INTO shelf.items (name) VALUES ('a');
            UPDATE shelf.items SET name = 'b';
            DELETE FROM shelf.items;
            DELETE FROM wolverine.wolverine_incoming_envelopes;
            """,
            Ct);

        var denied = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(database.App, "CREATE TABLE shelf.other (id int)", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        Assert.Equal(
            [0L],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT (SELECT count(*) FROM pg_class WHERE relowner = 'sgc_app'::regrole) + (SELECT count(*) FROM pg_namespace WHERE nspowner = 'sgc_app'::regrole)",
                reader => reader.GetInt64(0),
                Ct));
    }

    [Fact]
    public async Task RightsThatAMigrationTakesBack_StayTakenBack_WhenTheMigrationServiceRunsAgain()
    {
        // The audit log's shape (F1): the Host appends and reads, but never changes or deletes an entry.
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        await PostgresFixture.ExecuteAsync(
            database.Migrator,
            """
            CREATE SCHEMA journal;
            CREATE TABLE journal.entries (id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, text text NOT NULL);
            REVOKE UPDATE, DELETE ON journal.entries FROM sgc_app;
            """,
            Ct);

        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct); // the next start

        await PostgresFixture.ExecuteAsync(database.App, "INSERT INTO journal.entries (text) VALUES ('a'); SELECT count(*) FROM journal.entries", Ct);
        foreach (var change in (string[])["UPDATE journal.entries SET text = 'b'", "DELETE FROM journal.entries"])
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(database.App, change, Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    [Fact]
    public async Task TheGrants_SetExactlyTheirRights_OverWiderOnesGrantedEarlier()
    {
        // What an earlier version granted on sequences.
        await PostgresFixture.ExecuteAsync(database.Migrator, "ALTER DEFAULT PRIVILEGES GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO sgc_app", Ct);

        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        await PostgresFixture.ExecuteAsync(database.Migrator, "CREATE SCHEMA counters; CREATE SEQUENCE counters.next_number", Ct);

        Assert.Equal(
            [(true, false, false)],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                """
                SELECT has_sequence_privilege('sgc_app', 'counters.next_number', 'USAGE'),
                       has_sequence_privilege('sgc_app', 'counters.next_number', 'SELECT'),
                       has_sequence_privilege('sgc_app', 'counters.next_number', 'UPDATE')
                """,
                reader => (reader.GetBoolean(0), reader.GetBoolean(1), reader.GetBoolean(2)),
                Ct));
    }

    [Fact]
    public async Task TheMigrator_SeesEveryTenantsRows_WhileTheAppRoleSeesOnlyItsTenants()
    {
        var tenantA = TenantId.New();
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRls("ledger", "postings");
        await PostgresFixture.ExecuteAsync(
            database.Migrator,
            $"""
            CREATE SCHEMA ledger;
            CREATE TABLE ledger.postings (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
            {string.Join(Environment.NewLine, migration.Operations.Cast<SqlOperation>().Select(operation => operation.Sql))}
            INSERT INTO ledger.postings VALUES ('{Guid.CreateVersion7()}', '{tenantA}'), ('{Guid.CreateVersion7()}', '{TenantId.New()}');
            """,
            Ct);

        // A data migration sees and changes every tenant's rows, although row-level security is forced on the owner.
        Assert.Equal(2, await CountPostingsAsync(database.Migrator, tenant: null));
        Assert.Equal(0, await CountPostingsAsync(database.App, tenant: null));
        Assert.Equal(1, await CountPostingsAsync(database.App, tenantA));
    }

    [Fact]
    public async Task AViewReadsItsTablesAsItsOwner_SoOnlyASecurityInvokerViewKeepsTheAppRoleInItsTenant()
    {
        var tenantA = TenantId.New();
        await DatabaseRoles.GrantAppRoleAsync(database.Migrator, Ct);
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRls("library", "books");
        await PostgresFixture.ExecuteAsync(
            database.Migrator,
            $"""
            CREATE SCHEMA library;
            CREATE TABLE library.books (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
            {string.Join(Environment.NewLine, migration.Operations.Cast<SqlOperation>().Select(operation => operation.Sql))}
            INSERT INTO library.books VALUES ('{Guid.CreateVersion7()}', '{tenantA}'), ('{Guid.CreateVersion7()}', '{TenantId.New()}');
            CREATE VIEW library.all_books AS SELECT * FROM library.books;
            CREATE VIEW library.my_books WITH (security_invoker = true) AS SELECT * FROM library.books;
            """,
            Ct);

        // Why backend.md requires security_invoker: the owner bypasses row-level security, and a plain view reads as its owner.
        Assert.Equal(2, await CountAsync(database.App, "library.all_books", tenantA));
        Assert.Equal(1, await CountAsync(database.App, "library.my_books", tenantA));
    }

    private static Task<long> CountPostingsAsync(string connectionString, TenantId? tenant) =>
        CountAsync(connectionString, "ledger.postings", tenant);

    private static async Task<long> CountAsync(string connectionString, string relation, TenantId? tenant)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            $"SELECT set_config('app.tenant_id', @tenant, false); SELECT count(*) FROM {relation}", // a name written by the test
            connection);
        command.Parameters.AddWithValue("tenant", tenant?.ToString() ?? "");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        await reader.NextResultAsync(Ct);
        await reader.ReadAsync(Ct);
        return reader.GetInt64(0);
    }

    private static IConfiguration Configuration(string connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)])
            .Build();
}

/// <summary>A Postgres container started as the AppHost starts it: the <c>sgc</c> database, and the init scripts with both passwords.</summary>
public sealed class RolesDatabase : IAsyncLifetime
{
    public const string InitFolder = "/docker-entrypoint-initdb.d";

    private readonly string _migratorPassword = Guid.NewGuid().ToString("N"); // generated per run, never stored
    private readonly string _appPassword = Guid.NewGuid().ToString("N");

    public RolesDatabase()
    {
        var builder = new PostgreSqlBuilder(PostgresFixture.Image)
            .WithDatabase("sgc")
            .WithEnvironment("SGC_MIGRATOR_PASSWORD", _migratorPassword)
            .WithEnvironment("SGC_APP_PASSWORD", _appPassword);

        foreach (var script in Directory.GetFiles(InitScriptsPath(), "*.sql"))
        {
            builder = builder.WithResourceMapping(FilePath.Of(script), DirectoryPath.Of(InitFolder));
        }

        Container = builder.Build();
    }

    public PostgreSqlContainer Container { get; }

    public string Superuser => Container.GetConnectionString();

    public string Migrator => As("sgc_migrator", _migratorPassword);

    public string App => As("sgc_app", _appPassword);

    public async ValueTask InitializeAsync()
    {
        await Container.StartAsync();

        // The image runs the init scripts on sgc alone, and every test database is a copy of template1. Giving template1 the extensions,
        // from the same script, lets a migration that uses one (the org units' ltree paths, Phase 1 task B2) run on a test database
        // as on a real one, where the database's administrator creates them (ADR-0004).
        var extensions = await Container.ExecAsync(
            ["psql", "-v", "ON_ERROR_STOP=1", "-U", "postgres", "-d", "template1", "-f", $"{InitFolder}/02-extensions.sql"]);
        if (extensions.ExitCode != 0)
        {
            throw new InvalidOperationException($"02-extensions.sql failed on template1: {extensions.Stderr}");
        }
    }

    /// <summary>
    /// A new, empty database in the same container, for a test that needs one of its own: default privileges and schemas belong to a database,
    /// while the roles belong to the whole container. Like <c>sgc</c>, it has the extensions of <c>02-extensions.sql</c>.
    /// </summary>
    public async Task<TestDatabase> CreateDatabaseAsync(CancellationToken ct)
    {
        var name = $"test_{Guid.NewGuid():N}"; // generated, never input
        await PostgresFixture.ExecuteAsync(Superuser, $"CREATE DATABASE {name}; GRANT CREATE ON DATABASE {name} TO sgc_migrator", ct);
        return new(In(Superuser, name), In(Migrator, name), In(App, name));
    }

    public ValueTask DisposeAsync() => Container.DisposeAsync();

    private string As(string role, string password) =>
        new NpgsqlConnectionStringBuilder(Container.GetConnectionString()) { Username = role, Password = password }.ConnectionString;

    // No pooling, as in PostgresFixture: each test's database would keep its own pool of idle connections after its host stops,
    // and the hosts of a run would exhaust max_connections.
    private static string In(string connectionString, string database) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Database = database, Pooling = false }.ConnectionString;

    private static string InitScriptsPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var scripts = Path.Combine(directory.FullName, "deploy", "postgres", "init");
            if (File.Exists(Path.Combine(scripts, "01-roles.sql")))
            {
                return scripts;
            }
        }

        throw new InvalidOperationException($"deploy/postgres/init/01-roles.sql not found above {AppContext.BaseDirectory}.");
    }
}

/// <summary>The connection strings of one database of <see cref="RolesDatabase"/>'s container, for each role.</summary>
public sealed record TestDatabase(string Superuser, string Migrator, string App);
