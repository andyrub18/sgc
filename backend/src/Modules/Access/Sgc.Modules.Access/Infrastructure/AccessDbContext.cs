using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>The Access module's tables, in the <c>access</c> schema. Roles come with task C2, role assignments and the authz version with C4.</summary>
internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "access";
}
