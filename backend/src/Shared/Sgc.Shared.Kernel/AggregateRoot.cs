namespace Sgc.Shared.Kernel;

/// <summary>
/// Base class for an aggregate root that publishes integration events (ADR-0010). The aggregate raises them as its state changes,
/// and saving it publishes them through the outbox, in the same transaction.
/// </summary>
public abstract class AggregateRoot : IHasIntegrationEvents
{
    // Neither the field nor the explicit interface members are mapped by EF Core.
    private readonly List<IIntegrationEvent> _pendingIntegrationEvents = [];

    IReadOnlyList<IIntegrationEvent> IHasIntegrationEvents.IntegrationEvents => _pendingIntegrationEvents;

    void IHasIntegrationEvents.ClearIntegrationEvents() => _pendingIntegrationEvents.Clear();

    /// <summary>Records an integration event, published when the aggregate is saved.</summary>
    /// <param name="integrationEvent">The event, such as <c>new VersionBecameEffective(...)</c>.</param>
    protected void Raise(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        _pendingIntegrationEvents.Add(integrationEvent);
    }
}
