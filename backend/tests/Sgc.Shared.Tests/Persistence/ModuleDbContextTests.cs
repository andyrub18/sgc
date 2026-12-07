using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Persistence;

public sealed class ModuleDbContextTests
{
    private const string ConnectionString = "Host=unused"; // models are built without connecting

    private static readonly IModel _model = BuildModel();

    [Fact]
    public void Tables_GoInTheModuleSchema_WithSnakeCaseNames()
    {
        var item = Entity<ShelfItem>();

        Assert.Equal(ShelfDbContext.Schema, item.GetSchema());
        Assert.Equal("shelf_items", item.GetTableName());
        Assert.Equal("display_name", Column(item, nameof(ShelfItem.DisplayName)));
        Assert.Equal("tenant_id", Column(item, nameof(ShelfItem.TenantId)));
    }

    [Fact]
    public void KeysForeignKeysAndIndexes_HaveSnakeCaseNames()
    {
        var label = Entity<ShelfLabel>();

        Assert.Equal("pk_shelf_labels", label.FindPrimaryKey()?.GetName());
        Assert.Equal("fk_shelf_labels_shelf_items_shelf_item_id", Assert.Single(label.GetForeignKeys()).GetConstraintName());
        Assert.Equal("ix_shelf_labels_text", IndexOn(label, nameof(ShelfLabel.Text)));
        Assert.Equal("ix_shelf_labels_shelf_item_id", IndexOn(label, nameof(ShelfLabel.ShelfItemId)));
    }

    [Fact]
    public void ConfigurationsFromTheModuleAssembly_AreApplied()
    {
        // ShelfLabelConfiguration declares the index on Text; nothing else would.
        Assert.NotNull(IndexOn(Entity<ShelfLabel>(), nameof(ShelfLabel.Text)));
    }

    [Theory]
    [InlineData(nameof(ShelfItem.CreatedAt), "timestamp with time zone")]
    [InlineData(nameof(ShelfItem.ImportedAt), "timestamp with time zone")]
    [InlineData(nameof(ShelfItem.ReviewDueOn), "date")]
    [InlineData(nameof(ShelfItem.Id), "uuid")]
    public void ColumnTypes_FollowTheConventions(string propertyName, string columnType)
    {
        Assert.Equal(columnType, Entity<ShelfItem>().FindProperty(propertyName)?.GetColumnType());
    }

    [Fact]
    public void Keys_AreGeneratedByTheApplication_IncludingPlainGuidKeys()
    {
        Assert.Equal(ValueGenerated.Never, Entity<ShelfItem>().FindPrimaryKey()?.Properties.Single().ValueGenerated);
        Assert.Equal(ValueGenerated.Never, Entity<ShelfLabel>().FindPrimaryKey()?.Properties.Single().ValueGenerated);
    }

    [Fact]
    public void TenantOwnedEntities_GetTheTenantQueryFilter_NextToTheModulesOwnFilters()
    {
        var filters = Entity<ShelfItem>().GetDeclaredQueryFilters().Select(filter => filter.Key).Order(StringComparer.Ordinal);

        Assert.Equal(["not_archived", ModuleDbContext.TenantQueryFilter], filters);
    }

    [Fact]
    public void AggregateChildren_AreTenantOwnedToo()
    {
        Assert.Equal([ModuleDbContext.TenantQueryFilter], Entity<ShelfLabel>().GetDeclaredQueryFilters().Select(filter => filter.Key));
    }

    [Fact]
    public void GlobalEntities_GetNoTenantQueryFilter()
    {
        Assert.Empty(Entity<ShelfCatalogEntry>().GetDeclaredQueryFilters());
    }

    [Fact]
    public void TenantId_IsAConcurrencyToken()
    {
        // UPDATE and DELETE then include "AND tenant_id = @original".
        Assert.True(Entity<ShelfItem>().FindProperty(nameof(ShelfItem.TenantId))?.IsConcurrencyToken);
    }

    [Fact]
    public void XminConcurrencyToken_MapsToTheSystemColumn()
    {
        var xmin = Entity<ShelfItem>().FindProperty(ConcurrencyTokenExtensions.XminColumn);

        Assert.NotNull(xmin);
        Assert.True(xmin.IsShadowProperty());
        Assert.True(xmin.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, xmin.ValueGenerated);
        Assert.Equal("xmin", xmin.GetColumnName());
        Assert.Equal("xid", xmin.GetColumnType());
    }

    [Fact]
    public void XminConcurrencyToken_AddsNoColumn()
    {
        using var context = new ShelfDbContext(Options(), new TenantContext());

        var script = context.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE shelf.shelf_items", script, StringComparison.Ordinal);
        Assert.DoesNotContain("xmin", script, StringComparison.Ordinal);
    }

    [Fact]
    public void UseModulePostgres_KeepsTheMigrationsHistoryInTheModuleSchema()
    {
        var relational = RelationalOptionsExtension.Extract(Options());

        Assert.Equal("__ef_migrations_history", relational.MigrationsHistoryTableName);
        Assert.Equal(ShelfDbContext.Schema, relational.MigrationsHistoryTableSchema);
    }

    [Theory]
    [InlineData("Shelf")]
    [InlineData("1shelf")]
    [InlineData("shelf-items")]
    [InlineData(" ")]
    public void UseModulePostgres_RejectsASchemaThatIsNotALowercaseIdentifier(string schema)
    {
        Assert.Throws<ArgumentException>(() => new DbContextOptionsBuilder<ShelfDbContext>().UseModulePostgres(ConnectionString, schema));
    }

    [Fact]
    public void Constructor_RejectsOptionsForAnotherSchema()
    {
        // As if a module registered its context with another module's schema: the history table would land there.
        var options = new DbContextOptionsBuilder<ShelfDbContext>().UseModulePostgres(ConnectionString, "other").Options;

        var error = Assert.Throws<InvalidOperationException>(() => new ShelfDbContext(options, new TenantContext()));
        Assert.Contains("'other'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_RejectsOptionsNotBuiltByUseModulePostgres()
    {
        var options = new DbContextOptionsBuilder<ShelfDbContext>().UseNpgsql(ConnectionString).Options;

        Assert.Throws<InvalidOperationException>(() => new ShelfDbContext(options, new TenantContext()));
    }

    [Fact]
    public void Constructor_RejectsOptionsWithoutTheTenantInterceptors()
    {
        var options = new DbContextOptionsBuilder<ShelfDbContext>()
            .UseNpgsql(ConnectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", ShelfDbContext.Schema))
            .Options;

        var error = Assert.Throws<InvalidOperationException>(() => new ShelfDbContext(options, new TenantContext()));
        Assert.Contains("interceptors", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=db;Multiplexing=true")]
    [InlineData("Host=db;No Reset On Close=true")]
    public void UseModulePostgres_RefusesConnectionsWhoseSessionCanBeShared(string connectionString)
    {
        Assert.Throws<ArgumentException>(() =>
            new DbContextOptionsBuilder<ShelfDbContext>().UseModulePostgres(connectionString, ShelfDbContext.Schema));
    }

    [Fact]
    public void AddModuleDbContext_UsesTheSgcConnectionString()
    {
        const string configured = "Host=db.example;Database=sgc";
        using var provider = Services(new() { ["ConnectionStrings:sgc"] = configured });
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<ShelfDbContext>();

        Assert.Equal(configured, context.Database.GetConnectionString());
    }

    [Fact]
    public void AddModuleDbContext_FailsOnFirstUse_WhenTheConnectionStringIsMissing()
    {
        // Registration alone succeeds: the host can start before a database is configured.
        using var provider = Services([]);
        using var scope = provider.CreateScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ShelfDbContext>());
        Assert.Contains("'sgc'", error.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider Services(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddModuleDbContext<ShelfDbContext>(configuration, ShelfDbContext.Schema)
            .BuildServiceProvider();
    }

    private static DbContextOptions<ShelfDbContext> Options() =>
        new DbContextOptionsBuilder<ShelfDbContext>().UseModulePostgres(ConnectionString, ShelfDbContext.Schema).Options;

    private static IModel BuildModel()
    {
        using var context = new ShelfDbContext(Options(), new TenantContext());
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IEntityType Entity<T>() =>
        _model.FindEntityType(typeof(T)) ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped.");

    private static string? IndexOn(IEntityType entity, string propertyName) =>
        entity.GetIndexes().SingleOrDefault(index => index.Properties.Single().Name == propertyName)?.GetDatabaseName();

    private static string? Column(IEntityType entity, string propertyName) =>
        entity.FindProperty(propertyName)?.GetColumnName();

    internal readonly record struct ShelfItemId(Guid Value) : IStronglyTypedId<ShelfItemId>
    {
        public static ShelfItemId New() => new(Guid.CreateVersion7());

        public static ShelfItemId From(Guid value) => new(value);
    }

    internal sealed class ShelfItem : ITenantOwned
    {
        public ShelfItemId Id { get; init; }

        public TenantId TenantId { get; init; }

        public string DisplayName { get; set; } = "";

        public DateTimeOffset CreatedAt { get; init; }

        public DateTime ImportedAt { get; init; }

        public DateOnly ReviewDueOn { get; init; }

        public bool Archived { get; init; }

        public List<ShelfLabel> Labels { get; } = [];
    }

    internal sealed class ShelfLabel : ITenantOwned
    {
        public Guid Id { get; init; }

        public TenantId TenantId { get; init; }

        public ShelfItemId ShelfItemId { get; init; }

        public string Text { get; init; } = "";
    }

    internal sealed class ShelfCatalogEntry
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = "";
    }

    internal sealed class ShelfLabelConfiguration : IEntityTypeConfiguration<ShelfLabel>
    {
        public void Configure(EntityTypeBuilder<ShelfLabel> builder) => builder.HasIndex(label => label.Text);
    }

    // Written the way new-module's template writes a module's DbContext.
    internal sealed class ShelfDbContext(DbContextOptions<ShelfDbContext> options, ITenantContext tenantContext)
        : ModuleDbContext(options, Schema, tenantContext)
    {
        internal const string Schema = "shelf";

        public DbSet<ShelfItem> ShelfItems => Set<ShelfItem>();

        public DbSet<ShelfLabel> ShelfLabels => Set<ShelfLabel>();

        public DbSet<ShelfCatalogEntry> ShelfCatalog => Set<ShelfCatalogEntry>();

        protected override void ConfigureModel(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShelfItem>()
                .HasXminConcurrencyToken()
                .HasQueryFilter("not_archived", item => !item.Archived); // a module's own filter, next to the tenant one
            modelBuilder.Entity<ShelfCatalogEntry>().IsGlobal();
        }
    }
}
