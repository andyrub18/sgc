using Microsoft.AspNetCore.Authorization;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>The authorization requirement that <see cref="PermissionAuthorization.RequirePermission{TBuilder}"/> puts on an endpoint.</summary>
/// <param name="Permission">The permission the user must hold, such as <c>tenancy.branding.manage</c>.</param>
internal sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;
