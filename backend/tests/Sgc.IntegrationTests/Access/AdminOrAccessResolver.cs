using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Modules.Identity.Infrastructure.Authorization;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.IntegrationTests.Access;

// PHASE-1: C7 runs Access's resolver in ApiHost, where TestUser.Admin() holds Tenant Admin through a role assignment, and deletes this one.
/// <summary>
/// A resolver for <see cref="ApiHost"/> while the Host still runs Phase 0's (Phase 1 task C6): Phase 0's decides for <see cref="TestUser.Admin"/>,
/// so that a test sets up units, roles and role assignments as the other tests do, and the Access module's decides for everyone else,
/// from their role assignments, as it will once C7 registers it. One instance per request, as C7 registers Access's.
/// </summary>
internal sealed class AdminOrAccessResolver(IServiceProvider services) : IPermissionResolver
{
    private readonly TemporaryPermissionResolver _admin = ActivatorUtilities.CreateInstance<TemporaryPermissionResolver>(services);
    private readonly AccessPermissionResolver _access = ActivatorUtilities.CreateInstance<AccessPermissionResolver>(services);

    /// <summary>Replaces the Host's resolver with this one.</summary>
    public static void Register(IServiceCollection services) => services.Replace(ServiceDescriptor.Scoped<IPermissionResolver, AdminOrAccessResolver>());

    public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct) =>
        For(user).HasPermissionAsync(user, permission, ct);

    public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => For(user).ListPermissionsAsync(user, ct);

    public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct) =>
        For(user).FindScopeAsync(user, permission, ct);

    private IPermissionResolver For(ClaimsPrincipal user) => user.IsInRole(TemporaryPermissionResolver.AdminRole) ? _admin : _access;
}
