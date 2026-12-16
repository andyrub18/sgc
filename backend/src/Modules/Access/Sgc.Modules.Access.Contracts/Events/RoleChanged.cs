using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role's name, description or permissions changed. A configuration change, which the audit log records with its before and after (ADR-0014):
/// <c>access.role.changed</c>, by <see cref="ChangedBy"/>, about the role under its new name.
/// </summary>
/// <param name="RoleId">The role.</param>
/// <param name="Before">Its name, description and permissions before the change.</param>
/// <param name="After">Its name, description and permissions after the change. At least one of them differs from <paramref name="Before"/>.</param>
/// <param name="ChangedBy">
/// The user who changed it, or <see langword="null"/> when SGC itself did, as it gives a template's copy the permissions the template gained (task C3).
/// </param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record RoleChanged(RoleId RoleId, RoleDetails Before, RoleDetails After, UserId? ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role.changed";

    AuditSubject? IAuditFact.Subject => new("role", RoleId.ToString(), After.Name);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;
}
