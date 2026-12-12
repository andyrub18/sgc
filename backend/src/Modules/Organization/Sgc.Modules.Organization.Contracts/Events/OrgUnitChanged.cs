using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An org unit's code, name or type changed. A configuration change, which the audit log records with its before and after (ADR-0014):
/// <c>organization.unit.changed</c>, by <see cref="ChangedBy"/>, about the unit under its new name.
/// </summary>
/// <param name="UnitId">The unit.</param>
/// <param name="Before">Its code, name and type before the change.</param>
/// <param name="After">Its code, name and type after the change. At least one of them differs from <paramref name="Before"/>.</param>
/// <param name="ChangedBy">The user who changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record OrgUnitChanged(OrgUnitId UnitId, OrgUnitDetails Before, OrgUnitDetails After, UserId ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.unit.changed";

    AuditSubject? IAuditFact.Subject => new("org_unit", UnitId.ToString(), After.Name);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;
}
