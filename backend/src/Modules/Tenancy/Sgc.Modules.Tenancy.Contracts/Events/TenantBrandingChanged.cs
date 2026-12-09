using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Contracts.Events;

/// <summary>
/// A tenant's branding changed. A configuration change, which the audit log records with its before and after (ADR-0014).
/// </summary>
/// <remarks>
/// It's published in the tenant it concerns: an administrator changes their own tenant's branding, so the request's tenant, which the outbox stamps
/// on the event, is the right one (ADR-0005). <see cref="TenantId"/> names it too.
/// </remarks>
/// <param name="TenantId">The tenant whose branding changed.</param>
/// <param name="Before">The branding before the change.</param>
/// <param name="After">The branding after the change. At least one of its values differs from <paramref name="Before"/>.</param>
/// <param name="ChangedBy">The user who changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record TenantBrandingChanged(
    TenantId TenantId, TenantBranding Before, TenantBranding After, UserId ChangedBy, DateTimeOffset OccurredAt) : IIntegrationEvent;
