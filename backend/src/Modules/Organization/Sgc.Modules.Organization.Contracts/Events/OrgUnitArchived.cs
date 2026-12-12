using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An org unit was archived: it stays, for what points to it, but it's no longer part of the active org chart, and its code is free again.
/// A configuration change, which the audit log records (ADR-0014): <c>organization.unit.archived</c>, by <see cref="ArchivedBy"/>, about the unit under its name.
/// </summary>
/// <param name="UnitId">The unit.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="ArchivedBy">The user who archived it.</param>
/// <param name="OccurredAt">When it was archived.</param>
public sealed record OrgUnitArchived(OrgUnitId UnitId, string Code, string Name, UserId ArchivedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.unit.archived";

    AuditSubject? IAuditFact.Subject => new("org_unit", UnitId.ToString(), Name);

    object? IAuditFact.Data => new { Code, Name };

    UserId? IAuditFact.Actor => ArchivedBy;
}
