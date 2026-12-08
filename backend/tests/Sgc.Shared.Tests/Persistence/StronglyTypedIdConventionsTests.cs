using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Persistence;

public sealed class StronglyTypedIdConventionsTests
{
    private static readonly IModel _model = BuildModel();

    [Theory]
    [InlineData(nameof(Sample.Id))]
    [InlineData(nameof(Sample.TenantId))]
    [InlineData(nameof(Sample.PreviousTenantId))]
    public void AddStronglyTypedIds_StoresIdsAsUuid(string propertyName)
    {
        var property = SampleProperty(propertyName);

        Assert.Equal(typeof(Guid), property.GetValueConverter()?.ProviderClrType);
        Assert.Equal("uuid", property.GetColumnType());
    }

    [Fact]
    public void AddStronglyTypedIds_RoundTripsTheValue()
    {
        var converter = SampleProperty(nameof(Sample.TenantId)).GetValueConverter();
        var id = TenantId.New();

        Assert.NotNull(converter);
        Assert.Equal(id.Value, converter.ConvertToProvider(id));
        Assert.Equal(id, converter.ConvertFromProvider(id.Value));
    }

    [Fact]
    public void AddStronglyTypedIds_LeavesKeyGenerationToTheDomain()
    {
        // Aggregates create their ids with New(); the database never generates them.
        Assert.Equal(ValueGenerated.Never, SampleProperty(nameof(Sample.Id)).ValueGenerated);
    }

    private static IProperty SampleProperty(string name) =>
        _model.FindEntityType(typeof(Sample))?.FindProperty(name)
        ?? throw new InvalidOperationException($"Sample.{name} is not mapped.");

    private static IModel BuildModel()
    {
        var options = new DbContextOptionsBuilder<SampleDbContext>()
            .UseNpgsql("Host=unused") // the model is built without connecting
            .Options;
        using var context = new SampleDbContext(options);
        return context.GetService<IDesignTimeModel>().Model;
    }

    internal readonly record struct SampleId(Guid Value) : IStronglyTypedId<SampleId>
    {
        public static SampleId New() => new(Guid.CreateVersion7());

        public static SampleId From(Guid value) => new(value);

        public static SampleId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<SampleId>(s);

        public static bool TryParse(string? s, IFormatProvider? provider, out SampleId result) => StronglyTypedId.TryParse(s, out result);
    }

    internal sealed class Sample
    {
        public SampleId Id { get; init; }

        public TenantId TenantId { get; init; }

        public TenantId? PreviousTenantId { get; init; }
    }

    private sealed class SampleDbContext(DbContextOptions<SampleDbContext> options) : DbContext(options)
    {
        public DbSet<Sample> Samples => Set<Sample>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
            configurationBuilder.AddStronglyTypedIds(typeof(SampleId).Assembly);
    }
}
