using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Contracts.Events;

/// <summary>
/// A tenant's branding changed. A configuration change, which the audit log records with its before and after (ADR-0014):
/// <c>tenancy.branding.changed</c>, by <see cref="ChangedBy"/>, about the tenant under its new name.
/// </summary>
/// <remarks>
/// It's published in the tenant it concerns: an administrator changes their own tenant's branding, so the request's tenant, which the outbox stamps
/// on the event, is the right one (ADR-0005). <see cref="TenantId"/> names it too: handled in another tenant, the fact goes to the dead letters (ADR-0022).
/// </remarks>
/// <param name="TenantId">The tenant whose branding changed.</param>
/// <param name="Before">The branding before the change.</param>
/// <param name="After">The branding after the change. At least one of its values differs from <paramref name="Before"/>.</param>
/// <param name="ChangedBy">The user who changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record TenantBrandingChanged(
    TenantId TenantId, TenantBranding Before, TenantBranding After, UserId ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "tenancy.branding.changed";

    AuditSubject? IAuditFact.Subject => new("tenant", TenantId.ToString(), After.DisplayName);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;

    TenantId? IAuditFact.ConcernedTenant => TenantId;
}
