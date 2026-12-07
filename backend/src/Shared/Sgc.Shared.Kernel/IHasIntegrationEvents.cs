namespace Sgc.Shared.Kernel;

/// <summary>
/// An entity whose integration events the outbox publishes when it's saved. Derive aggregates from <see cref="AggregateRoot"/>
/// rather than implementing this yourself.
/// </summary>
public interface IHasIntegrationEvents
{
    /// <summary>The events raised since the entity was last saved, in the order they were raised.</summary>
    IReadOnlyList<IIntegrationEvent> IntegrationEvents { get; }

    /// <summary>Forgets the events once they're saved. Only the outbox calls it.</summary>
    void ClearIntegrationEvents();
}
