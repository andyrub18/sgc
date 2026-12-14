using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>The Identity module's answers to other modules (<see cref="IIdentityQueries"/>).</summary>
internal sealed class IdentityQueries(IdentityDbContext db) : IIdentityQueries
{
    public UserId? FindUserId(ClaimsPrincipal principal) => principal.FindUserId();

    // The query filter and row-level security keep it to the current tenant's users (ADR-0005).
    public Task<string?> FindDisplayNameAsync(UserId userId, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => (string?)user.DisplayName).FirstOrDefaultAsync(ct);

    public Task<UserSummary?> FindUserAsync(UserId userId, CancellationToken ct) =>
        db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserSummary(user.Id, user.DisplayName, user.Status == UserStatus.Deactivated))
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<UserId, UserSummary>> FindUsersAsync(IReadOnlyCollection<UserId> userIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return new Dictionary<UserId, UserSummary>();
        }

        UserId[] ids = [.. userIds.Distinct()];
        return await db.Users.AsNoTracking()
            .Where(user => ids.Contains(user.Id))
            .Select(user => new UserSummary(user.Id, user.DisplayName, user.Status == UserStatus.Deactivated))
            .ToDictionaryAsync(user => user.Id, ct);
    }
}
