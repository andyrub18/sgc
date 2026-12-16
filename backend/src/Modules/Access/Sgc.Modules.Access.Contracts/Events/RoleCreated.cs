using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role was created. A configuration change, which the audit log records (ADR-0014): <c>access.role.created</c>,
/// by <see cref="CreatedBy"/>, about the role under its name.
/// </summary>
/// <param name="RoleId">The new role.</param>
/// <param name="Role">Its name, description and permissions.</param>
/// <param name="TemplateKey">
/// The key of the template it came from, such as <c>tenant_admin</c>, or <see langword="null"/> for a role the tenant created (ADR-0028).
/// </param>
/// <param name="CreatedBy">The user who created it, or <see langword="null"/> when SGC itself did, as it gives a tenant its default roles (task C3).</param>
/// <param name="OccurredAt">When it was created.</param>
public sealed record RoleCreated(RoleId RoleId, RoleDetails Role, string? TemplateKey, UserId? CreatedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role.created";

    AuditSubject? IAuditFact.Subject => new("role", RoleId.ToString(), Role.Name);

    object? IAuditFact.Data => new { Role.Name, Role.Description, Role.Permissions, TemplateKey };

    UserId? IAuditFact.Actor => CreatedBy;
}
