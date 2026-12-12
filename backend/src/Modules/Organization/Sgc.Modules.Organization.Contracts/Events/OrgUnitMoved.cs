using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An org unit moved under another parent, with its whole subtree. A configuration change, which the audit log records with the parent
/// before and after (ADR-0014): <c>organization.unit.moved</c>, by <see cref="MovedBy"/>, about the unit under its name.
/// </summary>
/// <param name="UnitId">The unit that moved.</param>
/// <param name="Name">Its name.</param>
/// <param name="Before">Its parent before the move, or <see langword="null"/> when it was a top-level unit.</param>
/// <param name="After">Its parent after the move, or <see langword="null"/> when it became a top-level unit. Never the same unit as <paramref name="Before"/>.</param>
/// <param name="MovedBy">The user who moved it.</param>
/// <param name="OccurredAt">When it moved.</param>
public sealed record OrgUnitMoved(
    OrgUnitId UnitId, string Name, OrgUnitReference? Before, OrgUnitReference? After, UserId MovedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.unit.moved";

    AuditSubject? IAuditFact.Subject => new("org_unit", UnitId.ToString(), Name);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => MovedBy;
}
