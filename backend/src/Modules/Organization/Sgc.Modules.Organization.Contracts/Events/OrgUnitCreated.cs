using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An org unit was created, active. A configuration change, which the audit log records (ADR-0014): <c>organization.unit.created</c>,
/// by <see cref="CreatedBy"/>, about the unit under its name.
/// </summary>
/// <param name="UnitId">The new unit.</param>
/// <param name="Parent">The unit it was created under, or <see langword="null"/> for a top-level unit.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type, a label the tenant writes.</param>
/// <param name="CreatedBy">The user who created it.</param>
/// <param name="OccurredAt">When it was created.</param>
public sealed record OrgUnitCreated(
    OrgUnitId UnitId, OrgUnitReference? Parent, string Code, string Name, string Type, UserId CreatedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.unit.created";

    AuditSubject? IAuditFact.Subject => new("org_unit", UnitId.ToString(), Name);

    object? IAuditFact.Data => new { Parent, Code, Name, Type };

    UserId? IAuditFact.Actor => CreatedBy;
}
