using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An org unit's head position was set, replaced or cleared: by hand, or because the head was archived or moved to another unit.
/// A configuration change, which the audit log records with the head before and after (ADR-0014): <c>organization.unit.head_changed</c>,
/// by <see cref="ChangedBy"/>, about the unit under its name. Approval workflows route to the head from Phase 3 (ADR-0009's <c>UnitHead</c>).
/// </summary>
/// <param name="UnitId">The unit.</param>
/// <param name="Name">Its name.</param>
/// <param name="Before">The head before, or <see langword="null"/> when it had none.</param>
/// <param name="After">The head after, or <see langword="null"/> when it has none. Never the same position as <paramref name="Before"/>.</param>
/// <param name="ChangedBy">The user whose request changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record OrgUnitHeadChanged(
    OrgUnitId UnitId, string Name, PositionReference? Before, PositionReference? After, UserId ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.unit.head_changed";

    AuditSubject? IAuditFact.Subject => new("org_unit", UnitId.ToString(), Name);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;
}
