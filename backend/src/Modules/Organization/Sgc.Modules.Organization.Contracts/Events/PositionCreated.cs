using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// A position was created in an org unit. A configuration change, which the audit log records (ADR-0014):
/// <c>organization.position.created</c>, by <see cref="CreatedBy"/>, about the position under its title.
/// </summary>
/// <param name="PositionId">The new position.</param>
/// <param name="Unit">The unit it's in.</param>
/// <param name="Code">Its code, as typed.</param>
/// <param name="Title">Its title.</param>
/// <param name="ReportsTo">The position it reports to, or <see langword="null"/> for none.</param>
/// <param name="CreatedBy">The user who created it.</param>
/// <param name="OccurredAt">When it was created.</param>
public sealed record PositionCreated(
    PositionId PositionId, OrgUnitReference Unit, string Code, string Title, PositionReference? ReportsTo, UserId CreatedBy, DateTimeOffset OccurredAt)
    : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.position.created";

    AuditSubject? IAuditFact.Subject => new("position", PositionId.ToString(), Title);

    object? IAuditFact.Data => new { Unit, Code, Title, ReportsTo };

    UserId? IAuditFact.Actor => CreatedBy;
}
