using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Queries;

/// <summary>A user of the current tenant as other modules see them (<see cref="IIdentityQueries.FindUserAsync"/>).</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name, as the UI shows it.</param>
/// <param name="Status">
/// Whether they're invited, active or deactivated. Any user who isn't deactivated may be given a position or a role, an invited one too (Phase 1 task D3).
/// </param>
public sealed record UserSummary(UserId Id, string DisplayName, UserStatus Status)
{
    /// <summary>Whether they're deactivated: kept, with their history, but refused at sign-in.</summary>
    public bool IsDeactivated => Status == UserStatus.Deactivated;
}
