namespace Sgc.Shared.Kernel;

/// <summary>
/// A fact that other modules may react to (ADR-0010), such as <c>VersionBecameEffective</c>: a public sealed record,
/// named in the past tense, in the publishing module's <c>Contracts/Events</c>.
/// </summary>
/// <remarks>
/// An aggregate raises it with <see cref="AggregateRoot.Raise"/>. Saving the aggregate stores the event in the outbox,
/// in the same transaction, together with the current tenant. It's delivered at least once, so handlers are idempotent.
/// Its shape evolves by addition only: a breaking change is a new event type.
/// </remarks>
#pragma warning disable CA1040 // A marker: the outbox, the handler rules and the architecture tests find integration events by it.
public interface IIntegrationEvent;
#pragma warning restore CA1040
