using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// An administrator invited a user (Phase 1 task D3, ADR-0027): SGC saved them as <see cref="UserStatus.Invited"/>, keyed by the account the identity provider
/// created or already had. A security action, which the audit log records (ADR-0014): <c>identity.user.invited</c>, by the administrator, about the user,
/// with the invitation's language and whether the account already existed. Identity's handler then asks the provider to send the set-up email.
/// </summary>
/// <remarks>The address stays out of it: the audit log keeps its data for good, and the user's record has it.</remarks>
/// <param name="UserId">The invited user.</param>
/// <param name="DisplayName">Their name, from the invitation's first and last names.</param>
/// <param name="InvitedBy">The administrator who invited them.</param>
/// <param name="Language">
/// The invitation's language: the one the administrator picked, or the tenant's default. The provider writes a new account's email and pages in it;
/// an account it had already (<paramref name="ExistingAccount"/>) keeps its own language.
/// </param>
/// <param name="ExistingAccount">
/// Whether the provider already had an account with the address, which the invitation took as it was: an earlier attempt that failed halfway,
/// or an account someone created at the provider.
/// </param>
/// <param name="OccurredAt">When the invitation was saved.</param>
public sealed record UserInvited(UserId UserId, string DisplayName, UserId InvitedBy, string Language, bool ExistingAccount, DateTimeOffset OccurredAt)
    : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.invited";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString(), DisplayName);

    object? IAuditFact.Data => new { Language, ExistingAccount };

    UserId? IAuditFact.Actor => InvitedBy;
}
