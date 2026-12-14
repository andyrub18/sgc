using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features;

/// <summary>A user who holds, held or will hold a position, as the org chart's reads show them (Phase 1 task B5).</summary>
/// <param name="AssignmentId">The assignment that gives them the position.</param>
/// <param name="User">The user.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When they start holding the position, in UTC.</param>
/// <param name="EndsAt">When they stop, excluded, in UTC, or <see langword="null"/> when the assignment has no end.</param>
internal sealed record PositionHolder(AssignmentId AssignmentId, HolderUser User, AssignmentKind Kind, DateTimeOffset StartsAt, DateTimeOffset? EndsAt);

/// <summary>A user as the org chart's reads name them, from the Identity module.</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name now, as the UI shows it.</param>
/// <param name="IsDeactivated">
/// Whether they're deactivated. Deactivating a user leaves their assignments, and the org chart shows them as deactivated (Phase 1 spec, rules).
/// </param>
internal sealed record HolderUser(UserId Id, string DisplayName, bool IsDeactivated);

/// <summary>An assignment as a read projects it in SQL, before its user is named.</summary>
internal sealed record HolderRow(AssignmentId Id, UserId UserId, AssignmentKind Kind, DateTimeOffset StartsAt, DateTimeOffset? EndsAt);

/// <summary>The names of a read's holders, which Identity gives in one call however many there are (B5: no query per row).</summary>
internal sealed class HolderNames
{
    private readonly IReadOnlyDictionary<UserId, UserSummary> _users;

    private HolderNames(IReadOnlyDictionary<UserId, UserSummary> users) => _users = users;

    /// <summary>Asks Identity for the users of <paramref name="rows"/>, in one call; none when there are no rows.</summary>
    public static async Task<HolderNames> FindAsync(IIdentityQueries identity, IEnumerable<HolderRow> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(rows);
        return new HolderNames(await identity.FindUsersAsync([.. rows.Select(row => row.UserId).Distinct()], ct));
    }

    /// <summary>
    /// The user, named. Users are never deleted and an assignment is given only to a user of the tenant (B4), so Identity has them all;
    /// the id stands in for a missing name rather than fail the read, as it does when an assignment ends (<c>EndAssignment</c>).
    /// </summary>
    public HolderUser User(UserId id) =>
        _users.TryGetValue(id, out var user) ? new HolderUser(id, user.DisplayName, user.IsDeactivated) : new HolderUser(id, id.ToString(), IsDeactivated: false);

    public PositionHolder Holder(HolderRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PositionHolder(row.Id, User(row.UserId), row.Kind, row.StartsAt, row.EndsAt);
    }
}
