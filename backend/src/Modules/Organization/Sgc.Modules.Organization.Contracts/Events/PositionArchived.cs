using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// A position was archived. A lifecycle change, which the audit log records (ADR-0014): <c>organization.position.archived</c>,
/// by <see cref="ArchivedBy"/>, about the position under its title. Its code is free again.
/// </summary>
/// <param name="PositionId">The position.</param>
/// <param name="Unit">The unit it's in.</param>
/// <param name="Code">Its code, which an active position may now take.</param>
/// <param name="Title">Its title.</param>
/// <param name="ArchivedBy">The user who archived it.</param>
/// <param name="OccurredAt">When it was archived.</param>
public sealed record PositionArchived(PositionId PositionId, OrgUnitReference Unit, string Code, string Title, UserId ArchivedBy, DateTimeOffset OccurredAt)
    : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.position.archived";

    AuditSubject? IAuditFact.Subject => new("position", PositionId.ToString(), Title);

    object? IAuditFact.Data => new { Unit, Code, Title };

    UserId? IAuditFact.Actor => ArchivedBy;
}
