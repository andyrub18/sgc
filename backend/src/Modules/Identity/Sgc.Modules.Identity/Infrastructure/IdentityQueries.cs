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

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<UserSummary>>> FindUsersByEmailAsync(IReadOnlyCollection<string> emails, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(emails);
        string[] folded = [.. emails.Where(email => !string.IsNullOrWhiteSpace(email)).Select(email => EmailAddress.Fold(email.Trim())).Distinct(StringComparer.Ordinal)];
        if (folded.Length == 0)
        {
            return new Dictionary<string, IReadOnlyList<UserSummary>>(EmailAddress.Comparer);
        }

        // lower(email COLLATE "C") = ANY(…): the "C" collation lowers ASCII letters only, as EmailAddress.Fold does, whatever the database's locale.
        // Npgsql translates ToLower() to lower(), and it never runs in .NET, so the analyzers' culture rules don't apply.
#pragma warning disable CA1304, CA1311, CA1862
        var users = await db.Users.AsNoTracking()
            .Where(user => user.Email != null && folded.Contains(EF.Functions.Collate(user.Email, "C").ToLower()))
            .Select(user => new { Email = user.Email!, Summary = new UserSummary(user.Id, user.DisplayName, user.Status == UserStatus.Deactivated) })
            .ToListAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862
        return users
            .GroupBy(user => EmailAddress.Fold(user.Email), StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                IReadOnlyList<UserSummary> (group) => [.. group.Select(user => user.Summary).OrderBy(user => user.Id.Value)],
                EmailAddress.Comparer);
    }
}
