using Sgc.Modules.Access.Features.DefaultRoles;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>
/// Gives the development tenant its default roles at each start of the Host (Phase 1 tasks A2, C3): the step adds only what's missing,
/// so a start after a template gained a permission gives it to the demo tenant's copy.
/// </summary>
internal sealed class DevelopmentRolesSeeder(DefaultRoles defaultRoles) : IDevelopmentTenantSeeder
{
    public Task SeedAsync(CancellationToken ct) => defaultRoles.ApplyAsync(ct);
}
