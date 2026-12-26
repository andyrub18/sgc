using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Tenancy.Contracts.Events;

namespace Sgc.Modules.Audit.Features.AppendFact;

/// <summary>
/// The Audit module's message handler (ADR-0019): appends each audited event to its tenant's chain (ADR-0014, ADR-0022).
/// It has one method per event that implements <c>IAuditFact</c>, since Wolverine routes each concrete event; an architecture test
/// fails when one is missing.
/// </summary>
public static class AuditFactHandler
{
    /// <summary>Appends <c>identity.user.signed_in</c>.</summary>
    public static Task HandleAsync(UserSignedIn message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>identity.user.signed_out</c>.</summary>
    public static Task HandleAsync(UserSignedOut message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>identity.user.invited</c>.</summary>
    public static Task HandleAsync(UserInvited message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>identity.user.invitation_resent</c>.</summary>
    public static Task HandleAsync(UserInvitationResent message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>identity.user.deactivated</c>.</summary>
    public static Task HandleAsync(UserDeactivated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>identity.user.reactivated</c>.</summary>
    public static Task HandleAsync(UserReactivated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>tenancy.branding.changed</c>.</summary>
    public static Task HandleAsync(TenantBrandingChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.unit.created</c>.</summary>
    public static Task HandleAsync(OrgUnitCreated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.unit.changed</c>.</summary>
    public static Task HandleAsync(OrgUnitChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.unit.moved</c>.</summary>
    public static Task HandleAsync(OrgUnitMoved message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.unit.archived</c>.</summary>
    public static Task HandleAsync(OrgUnitArchived message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.unit.head_changed</c>.</summary>
    public static Task HandleAsync(OrgUnitHeadChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.position.created</c>.</summary>
    public static Task HandleAsync(PositionCreated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.position.changed</c>.</summary>
    public static Task HandleAsync(PositionChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.position.archived</c>.</summary>
    public static Task HandleAsync(PositionArchived message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.assignment.started</c>.</summary>
    public static Task HandleAsync(AssignmentStarted message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.assignment.ended</c>.</summary>
    public static Task HandleAsync(AssignmentEnded message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>organization.chart.imported</c>.</summary>
    public static Task HandleAsync(OrgChartImported message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role.created</c>.</summary>
    public static Task HandleAsync(RoleCreated message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role.changed</c>.</summary>
    public static Task HandleAsync(RoleChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role.deleted</c>.</summary>
    public static Task HandleAsync(RoleDeleted message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role_assignment.granted</c>.</summary>
    public static Task HandleAsync(RoleAssignmentGranted message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role_assignment.changed</c>.</summary>
    public static Task HandleAsync(RoleAssignmentChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);

    /// <summary>Appends <c>access.role_assignment.revoked</c>.</summary>
    public static Task HandleAsync(RoleAssignmentRevoked message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);
}
