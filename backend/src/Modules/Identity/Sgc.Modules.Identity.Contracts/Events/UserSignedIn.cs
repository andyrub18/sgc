using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// A user signed in, in the tenant the event is published for (ADR-0005). A security event, which the audit log records (ADR-0014).
/// </summary>
/// <param name="UserId">The user who signed in.</param>
/// <param name="OccurredAt">When the sign-in completed.</param>
/// <param name="FirstSignIn">Whether it was the user's first sign-in in the tenant, which created their account in SGC.</param>
public sealed record UserSignedIn(UserId UserId, DateTimeOffset OccurredAt, bool FirstSignIn) : IIntegrationEvent;
