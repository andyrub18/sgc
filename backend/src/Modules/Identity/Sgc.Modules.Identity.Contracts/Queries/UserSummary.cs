using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Queries;

/// <summary>A user of the current tenant as other modules see them (<see cref="IIdentityQueries.FindUserAsync"/>).</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name, as the UI shows it.</param>
/// <param name="IsDeactivated">
/// Whether they're deactivated: kept, with their history, but refused at sign-in. Any other user may be given a position,
/// an invited one too (Phase 1 task D3).
/// </param>
public sealed record UserSummary(UserId Id, string DisplayName, bool IsDeactivated);
