using System.Security.Claims;
using Microsoft.Extensions.Caching.Hybrid;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure.Authorization;

/// <summary>
/// The Access module's permission resolver (ADR-0007, ADR-0028; Phase 1 task C5): what a user holds comes from role assignments in SGC,
/// made to them or to the positions they hold, primary or acting, as each permission's reach says.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An EveryUser permission is held by every signed-in user whom the tenant has and who isn't deactivated. Such a user who isn't holds nothing.</item>
/// <item>A Tenant permission needs a role assignment in force at Tenant scope, and an OrgUnit one a role assignment in force in any scope:
/// the handler then checks the resource (task C6) against <see cref="FindScopeAsync"/>. Tenant Admin holds every permission of the catalog.</item>
/// <item>A permission outside the catalog is no one's: the Host's build refuses an endpoint that requires one.</item>
/// </list>
/// <para>
/// Each request reads the user's status, then Access's and Organization's authz versions, and finds the user's <see cref="EffectiveAssignments"/>
/// in the cache under <c>t:{tenant}:authz:{user}:{access version}.{organization version}</c>, or reads and caches them: a change that can alter
/// a decision bumps a version in its own transaction, so the next request reads under a new key, on any instance of the Host.
/// The cached assignments keep their dates, and each check compares them with the clock: one that starts or ends at its date needs no write.
/// </para>
/// <para>
/// It's scoped, so it reads all that once per request, whatever the number of checks: <see cref="ListPermissionsAsync"/> costs the same SQL
/// statements as one <see cref="HasPermissionAsync"/>, whatever the catalog's size. Task C7 registers it in the Host, as one instance per request
/// that <see cref="IPermissionResolver"/> and a handler's resource check (C6) share, so that the endpoint's check makes the request's only read.
/// </para>
/// <para>
/// That read happens before the handler writes: the endpoint's check runs in the authorization middleware. A first read inside a write transaction
/// would see the transaction's own changes, such as a move's new paths, which <c>MoveSubtreeAsync</c> writes before the save that bumps the version,
/// and would cache them under the committed version even if the transaction then rolled back.
/// </para>
/// </remarks>
internal sealed class AccessPermissionResolver(
    PermissionCatalog catalog,
    ITenantContext tenantContext,
    IIdentityQueries identity,
    IOrganizationQueries organization,
    AccessDbContext db,
    HybridCache cache,
    TimeProvider clock) : IPermissionResolver
{
    // An entry is never wrong, since a change makes a new key: the expiration only frees the memory of keys that no request reads anymore.
    private static readonly HybridCacheEntryOptions _kept = new() { Expiration = TimeSpan.FromMinutes(10), LocalCacheExpiration = TimeSpan.FromMinutes(10) };

    // Reads the cache only. The resolver reads a miss itself, with its own request's DbContext: HybridCache would run the first caller's factory for
    // every request waiting on the key, so a request could read through another's DbContext after that request had ended.
    private static readonly HybridCacheEntryOptions _cacheOnly = new() { Flags = HybridCacheEntryFlags.DisableUnderlyingData };

    // What this request has read, for the user it read it for.
    private (UserId User, EffectiveAssignments? Assignments)? _read;

    public async ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permission);

        return catalog.Find(permission) is { } definition
            && await FindEffectiveAssignmentsAsync(user, ct) is { } assignments
            && assignments.Holds(definition, clock.GetUtcNow());
    }

    public async ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        return await FindEffectiveAssignmentsAsync(user, ct) is { } assignments ? assignments.HeldPermissions(catalog, clock.GetUtcNow()) : [];
    }

    public async ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permission);

        return catalog.Find(permission) is { } definition && await FindEffectiveAssignmentsAsync(user, ct) is { } assignments
            ? assignments.ScopeOf(definition, clock.GetUtcNow())
            : PermissionScope.None;
    }

    /// <summary>
    /// <paramref name="user"/>'s effective assignments, or <see langword="null"/> when they hold no permission at all: not signed in, unknown to
    /// the tenant, or deactivated. Read once per request.
    /// </summary>
    internal async ValueTask<EffectiveAssignments?> FindEffectiveAssignmentsAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Identity?.IsAuthenticated != true || identity.FindUserId(user) is not { } userId)
        {
            return null;
        }

        if (_read is { } read && read.User == userId)
        {
            return read.Assignments;
        }

        var assignments = await ReadAsync(userId, ct);
        _read = (userId, assignments);
        return assignments;
    }

    /// <summary>The cache key of a user's effective assignments under the tenant's two authz versions (ADR-0007).</summary>
    internal static string CacheKey(TenantId tenant, UserId user, long accessVersion, long organizationVersion) =>
        $"t:{tenant}:authz:{user}:{accessVersion}.{organizationVersion}";

    private async Task<EffectiveAssignments?> ReadAsync(UserId userId, CancellationToken ct)
    {
        // Not cached: no version covers it. A deactivated user's assignments stay (Phase 1 §1), and give nothing.
        if (await identity.FindUserAsync(userId, ct) is not { IsDeactivated: false })
        {
            return null;
        }

        // The versions before the data they cover (IOrganizationQueries): a change that commits in between caches newer data under the older key,
        // which the next request replaces, and never older data under the newer one.
        var accessVersion = await db.ReadAuthzVersionAsync(ct);
        var organizationVersion = await organization.GetAuthzVersionAsync(ct);
        var key = CacheKey(tenantContext.TenantId, userId, accessVersion, organizationVersion);

        if (await cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult<EffectiveAssignments?>(null), _cacheOnly, cancellationToken: ct)
            is { } cached)
        {
            return cached;
        }

        var assignments = await db.ReadEffectiveAssignmentsAsync(organization, userId, clock.GetUtcNow(), ct);
        await cache.SetAsync(key, assignments, _kept, cancellationToken: ct);
        return assignments;
    }
}
