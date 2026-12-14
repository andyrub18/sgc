using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// A position's unit, code, title or reporting line changed. A configuration change, which the audit log records with its before and after
/// (ADR-0014): <c>organization.position.changed</c>, by <see cref="ChangedBy"/>, about the position under its new title.
/// </summary>
/// <param name="PositionId">The position.</param>
/// <param name="Before">Its unit, code, title and reporting line before the change.</param>
/// <param name="After">The same after the change. At least one of them differs from <paramref name="Before"/>.</param>
/// <param name="ChangedBy">The user who changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record PositionChanged(PositionId PositionId, PositionDetails Before, PositionDetails After, UserId ChangedBy, DateTimeOffset OccurredAt)
    : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.position.changed";

    AuditSubject? IAuditFact.Subject => new("position", PositionId.ToString(), After.Title);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;
}
