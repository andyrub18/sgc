using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.ArchitectureTests.Canaries;

/// <summary>
/// A model whose global data reaches tables that <c>IsGlobal()</c> doesn't mark itself: an owned collection in a table of its own, and a derived type
/// in a table of its own (TPT). <c>TenancyModelRules</c> accepts both. Nothing saves to it; <see cref="PersistenceTests"/> only reads its model.
/// </summary>
internal sealed class GlobalCanaryDbContext(DbContextOptions<GlobalCanaryDbContext> options) : ModuleDbContext(options, Schema, new TenantContext())
{
    private const string Schema = "canary";

    public static GlobalCanaryDbContext Create() =>
        new(new DbContextOptionsBuilder<GlobalCanaryDbContext>().UseModulePostgres("Host=design-time", Schema).Options);

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GlobalRoot>(root =>
        {
            root.ToTable("roots").UseTptMappingStrategy().IsGlobal();
            root.OwnsOne(entity => entity.InItsRow);
            root.OwnsMany(entity => entity.InATableOfTheirOwn, item => item.ToTable("root_items"));
        });
        modelBuilder.Entity<DerivedGlobal>().ToTable("derived");
        modelBuilder.Entity<TenantRow>();
    }
}

internal class GlobalRoot
{
    public Guid Id { get; set; }

    public RowDetail InItsRow { get; set; } = new();

    public List<ItemDetail> InATableOfTheirOwn { get; set; } = [];
}

internal sealed class DerivedGlobal : GlobalRoot
{
    public string Extra { get; set; } = "";
}

internal sealed class RowDetail
{
    public string Text { get; set; } = "";
}

internal sealed class ItemDetail
{
    public string Text { get; set; } = "";
}

internal sealed class TenantRow : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; private set; }
}
