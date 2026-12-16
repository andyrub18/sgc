using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role was deleted: nothing points to it any more. A configuration change, which the audit log records (ADR-0014): <c>access.role.deleted</c>,
/// by <see cref="DeletedBy"/>, about the role under its last name.
/// </summary>
/// <param name="RoleId">The role.</param>
/// <param name="Role">Its name, description and permissions when it was deleted.</param>
/// <param name="TemplateKey">The key of the template it came from, or <see langword="null"/>.</param>
/// <param name="DeletedBy">The user who deleted it.</param>
/// <param name="OccurredAt">When it was deleted.</param>
public sealed record RoleDeleted(RoleId RoleId, RoleDetails Role, string? TemplateKey, UserId DeletedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role.deleted";

    AuditSubject? IAuditFact.Subject => new("role", RoleId.ToString(), Role.Name);

    object? IAuditFact.Data => new { Role.Name, Role.Description, Role.Permissions, TemplateKey };

    UserId? IAuditFact.Actor => DeletedBy;
}
