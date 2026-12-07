using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Messaging;

// Saves that never reach a database: the outbox refuses them first. Publishing itself is tested against Postgres (Sgc.IntegrationTests).
public sealed class IntegrationEventOutboxTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveChangesAsync_WithoutMessaging_RefusesToLoseTheEvents()
    {
        await using var context = Parcels();
        var parcel = Parcel.Ship();
        context.Parcels.Add(parcel);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));

        Assert.Contains("AddMessaging", error.Message, StringComparison.Ordinal);
        Assert.Single(((IHasIntegrationEvents)parcel).IntegrationEvents);
    }

    [Fact]
    public void SaveChanges_RefusesToPublish_WhichOnlySaveChangesAsyncDoes()
    {
        using var context = Parcels();
        context.Parcels.Add(Parcel.Ship());

        var error = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        Assert.Contains("SaveChangesAsync", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChangesAsync_InATransactionScope_RefusesToPublish_SinceItCantFollowTheCommit()
    {
        await using var context = Parcels();
        var parcel = Parcel.Ship();
        context.Parcels.Add(parcel);
        using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));

        Assert.Contains("TransactionScope", error.Message, StringComparison.Ordinal);
        Assert.Single(((IHasIntegrationEvents)parcel).IntegrationEvents);
    }

    // Built without a service provider, as a design-time factory or a test builds a context: no Wolverine to publish through.
    private static ParcelDbContext Parcels()
    {
        var tenantContext = new TenantContext();
        tenantContext.Set(TenantId.New());
        return new ParcelDbContext(
            new DbContextOptionsBuilder<ParcelDbContext>().UseModulePostgres("Host=unused", ParcelDbContext.Schema).Options,
            tenantContext);
    }

    private sealed record ParcelShipped(Guid ParcelId) : IIntegrationEvent;

    private sealed class Parcel : AggregateRoot, ITenantOwned
    {
        public Guid Id { get; init; } = Guid.CreateVersion7();

        public TenantId TenantId { get; init; }

        public static Parcel Ship()
        {
            var parcel = new Parcel();
            parcel.Raise(new ParcelShipped(parcel.Id));
            return parcel;
        }
    }

    private sealed class ParcelDbContext(DbContextOptions<ParcelDbContext> options, ITenantContext tenantContext)
        : ModuleDbContext(options, Schema, tenantContext)
    {
        internal const string Schema = "parcels";

        public DbSet<Parcel> Parcels => Set<Parcel>();
    }
}
