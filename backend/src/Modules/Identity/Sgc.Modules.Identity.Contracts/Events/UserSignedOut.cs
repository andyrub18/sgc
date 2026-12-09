using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// A user signed out with <c>POST /bff/logout</c>, in the tenant the event is published for (ADR-0005). A session that simply expires raises nothing.
/// A security event, which the audit log records (ADR-0014).
/// </summary>
/// <param name="UserId">The user who signed out.</param>
/// <param name="OccurredAt">When the session ended.</param>
public sealed record UserSignedOut(UserId UserId, DateTimeOffset OccurredAt) : IIntegrationEvent;
