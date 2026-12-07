using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>The C2 persistence conventions, checked against a real Postgres.</summary>
public sealed class ModulePersistenceTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_KeepsTheHistoryTableInTheModuleSchema()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Ct);
        await using var context = new HistoryProbeDbContext(
            new DbContextOptionsBuilder<HistoryProbeDbContext>().UseModulePostgres(connectionString, HistoryProbeDbContext.Schema).Options);

        await context.Database.MigrateAsync(Ct);

        var schemas = await QueryAsync(
            connectionString,
            "SELECT table_schema FROM information_schema.tables WHERE table_name = '__ef_migrations_history'",
            reader => reader.GetString(0));
        Assert.Equal([HistoryProbeDbContext.Schema], schemas);
    }

    [Fact]
    public async Task Tables_UseSnakeCaseColumns_AndStoreInstantsAsTimestamptz()
    {
        var connectionString = await CreateShelfDatabaseAsync();

        var columns = await QueryAsync(
            connectionString,
            "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'shelf' AND table_name = 'shelf_items'",
            reader => (Name: reader.GetString(0), Type: reader.GetString(1)));

        Assert.Equal(
            [("created_at", "timestamp with time zone"), ("display_name", "text"), ("id", "uuid"), ("tenant_id", "uuid")],
            columns.Order());
    }

    [Fact]
    public async Task Instants_RoundTripInUtc()
    {
        var connectionString = await CreateShelfDatabaseAsync();
        var createdAt = new DateTimeOffset(2026, 12, 6, 15, 30, 0, TimeSpan.Zero);
        var item = new ShelfItem { Id = Guid.CreateVersion7(), TenantId = TenantId.New(), DisplayName = "SOP-001", CreatedAt = createdAt };

        await using (var writer = Shelf(connectionString))
        {
            writer.ShelfItems.Add(item);
            await writer.SaveChangesAsync(Ct);
        }

        await using var reader = Shelf(connectionString);
        var stored = await reader.ShelfItems.SingleAsync(Ct);
        Assert.Equal(createdAt, stored.CreatedAt);
        Assert.Equal(TimeSpan.Zero, stored.CreatedAt.Offset);
        Assert.Equal(item.TenantId, stored.TenantId);
    }

    [Fact]
    public async Task XminConcurrencyToken_RejectsAConcurrentUpdate()
    {
        var connectionString = await CreateShelfDatabaseAsync();
        await using (var setup = Shelf(connectionString))
        {
            setup.ShelfItems.Add(new ShelfItem { Id = Guid.CreateVersion7(), TenantId = TenantId.New(), DisplayName = "Draft" });
            await setup.SaveChangesAsync(Ct);
        }

        await using var first = Shelf(connectionString);
        await using var second = Shelf(connectionString);
        var firstCopy = await first.ShelfItems.SingleAsync(Ct);
        var secondCopy = await second.ShelfItems.SingleAsync(Ct);

        firstCopy.DisplayName = "Saved first";
        await first.SaveChangesAsync(Ct);

        secondCopy.DisplayName = "Saved second";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task AChildWithAnApplicationGeneratedGuid_IsInsertedIntoALoadedAggregate()
    {
        var connectionString = await CreateShelfDatabaseAsync();
        await using (var setup = Shelf(connectionString))
        {
            setup.ShelfItems.Add(new ShelfItem { Id = Guid.CreateVersion7(), TenantId = TenantId.New(), DisplayName = "SOP-002" });
            await setup.SaveChangesAsync(Ct);
        }

        await using (var context = Shelf(connectionString))
        {
            var item = await context.ShelfItems.Include(shelfItem => shelfItem.Labels).SingleAsync(Ct);
            item.Labels.Add(new ShelfLabel { Id = Guid.CreateVersion7(), Text = "quality" });
            await context.SaveChangesAsync(Ct); // fails with an UPDATE of a missing row if the key counts as database-generated
        }

        await using var reader = Shelf(connectionString);
        Assert.Equal("quality", (await reader.ShelfLabels.SingleAsync(Ct)).Text);
    }

    private async Task<string> CreateShelfDatabaseAsync()
    {
        var connectionString = await postgres.CreateDatabaseAsync(Ct);
        await using var context = Shelf(connectionString);
        await context.Database.EnsureCreatedAsync(Ct);
        return connectionString;
    }

    private static ShelfDbContext Shelf(string connectionString) =>
        new(new DbContextOptionsBuilder<ShelfDbContext>().UseModulePostgres(connectionString, ShelfDbContext.Schema).Options);

    private static async Task<List<T>> QueryAsync<T>(string connectionString, string sql, Func<NpgsqlDataReader, T> read)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);

        var rows = new List<T>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(read(reader));
        }

        return rows;
    }

    internal sealed class ShelfItem
    {
        public Guid Id { get; init; }

        public TenantId TenantId { get; init; }

        public string DisplayName { get; set; } = "";

        public DateTimeOffset CreatedAt { get; init; }

        public List<ShelfLabel> Labels { get; } = [];
    }

    internal sealed class ShelfLabel
    {
        public Guid Id { get; init; }

        public string Text { get; init; } = "";
    }

    // Test contexts configure their model in ConfigureModel, never through IEntityTypeConfiguration classes:
    // ModuleDbContext applies every configuration in the assembly, and this assembly holds two contexts.
    internal sealed class ShelfDbContext(DbContextOptions<ShelfDbContext> options) : ModuleDbContext(options, Schema)
    {
        internal const string Schema = "shelf";

        public DbSet<ShelfItem> ShelfItems => Set<ShelfItem>();

        public DbSet<ShelfLabel> ShelfLabels => Set<ShelfLabel>();

        protected override void ConfigureModel(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<ShelfItem>().HasXminConcurrencyToken();
    }

    /// <summary>A module with no tables yet: migrating it only creates its schema and its history table.</summary>
    internal sealed class HistoryProbeDbContext(DbContextOptions<HistoryProbeDbContext> options) : ModuleDbContext(options, Schema)
    {
        internal const string Schema = "history_probe";
    }
}
