using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

public sealed class AggregateRootTests
{
    [Fact]
    public void Raise_KeepsTheEventsInTheOrderTheyWereRaised_UntilTheyAreCleared()
    {
        var order = new Order();

        order.Ship();
        order.Ship();
        var events = (IHasIntegrationEvents)order;

        Assert.Equal([new OrderShipped(1), new OrderShipped(2)], events.IntegrationEvents);

        events.ClearIntegrationEvents();

        Assert.Empty(events.IntegrationEvents);
    }

    [Fact]
    public void Raise_RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => new Order().RaiseNothing());
    }

    private sealed record OrderShipped(int Shipment) : IIntegrationEvent;

    private sealed class Order : AggregateRoot
    {
        private int _shipments;

        public void Ship() => Raise(new OrderShipped(++_shipments));

        public void RaiseNothing() => Raise(null!);
    }
}
