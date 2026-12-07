using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Persistence;

/// <summary>Each context declares one model; EF Core builds a model once per context type, hence one type per case.</summary>
public sealed class TenancyModelRulesTests
{
    [Fact]
    public void AnEntityWithoutDeclaredTenancy_FailsTheModel()
    {
        var error = ModelError<UndeclaredContext>();

        Assert.Contains("Loose is neither ITenantOwned nor marked global", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedCollectionInATableOfItsOwn_FailsTheModel()
    {
        var error = ModelError<OwnedTableContext>();

        Assert.Contains("has a table of its own", error, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedDataInTheOwnersRowOrAsJson_IsCoveredByTheOwner()
    {
        using var context = Create<OwnedInRowContext>();

        Assert.NotNull(context.Model);
    }

    [Fact]
    public void ATenantOwnedTypeDerivedFromAGlobalType_FailsTheModel()
    {
        var error = ModelError<DerivedContext>();

        Assert.Contains("TenantCatalog is ITenantOwned but its base type Catalog isn't", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnImplicitManyToManyJoin_FailsTheModel()
    {
        var error = ModelError<ManyToManyContext>();

        Assert.Contains("implicit many-to-many join table", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ATenantOwnedEntityMarkedGlobal_FailsTheModel()
    {
        var error = ModelError<BothContext>();

        Assert.Contains("Folder is ITenantOwned and also marked global", error, StringComparison.Ordinal);
    }

    private static string ModelError<TContext>()
        where TContext : ModuleDbContext
    {
        using var context = Create<TContext>();
        return Assert.Throws<InvalidOperationException>(() => context.Model).Message;
    }

    private static TContext Create<TContext>()
        where TContext : ModuleDbContext
    {
        var options = new DbContextOptionsBuilder<TContext>().UseModulePostgres("Host=unused", "rules").Options;
        return (TContext)Activator.CreateInstance(typeof(TContext), options, new TenantContext())!;
    }

    internal sealed class Loose
    {
        public Guid Id { get; init; }
    }

    internal sealed class Binder : ITenantOwned
    {
        public Guid Id { get; init; }

        public TenantId TenantId { get; init; }

        public List<Tab> Tabs { get; } = [];

        public Tab? Cover { get; set; }
    }

    internal sealed class Tab
    {
        public string Title { get; set; } = "";
    }

    internal class Catalog
    {
        public Guid Id { get; init; }
    }

    internal sealed class TenantCatalog : Catalog, ITenantOwned
    {
        public TenantId TenantId { get; init; }
    }

    internal sealed class Folder : ITenantOwned
    {
        public Guid Id { get; init; }

        public TenantId TenantId { get; init; }

        public List<Badge> Badges { get; } = [];
    }

    internal sealed class Badge : ITenantOwned
    {
        public Guid Id { get; init; }

        public TenantId TenantId { get; init; }

        public List<Folder> Folders { get; } = [];
    }

    internal sealed class UndeclaredContext(DbContextOptions<UndeclaredContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Loose>();
    }

    internal sealed class OwnedTableContext(DbContextOptions<OwnedTableContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Binder>(binder =>
            {
                binder.OwnsMany(b => b.Tabs);
                binder.OwnsOne(b => b.Cover);
            });
    }

    internal sealed class OwnedInRowContext(DbContextOptions<OwnedInRowContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Binder>(binder =>
            {
                binder.OwnsMany(b => b.Tabs, tabs => tabs.ToJson());
                binder.OwnsOne(b => b.Cover);
            });
    }

    internal sealed class DerivedContext(DbContextOptions<DerivedContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Catalog>().IsGlobal();
            modelBuilder.Entity<TenantCatalog>();
        }
    }

    internal sealed class ManyToManyContext(DbContextOptions<ManyToManyContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Folder>().HasMany(folder => folder.Badges).WithMany(badge => badge.Folders);
    }

    internal sealed class BothContext(DbContextOptions<BothContext> options, ITenantContext tenant)
        : ModuleDbContext(options, "rules", tenant)
    {
        protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>().IsGlobal();
    }
}
