using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>The Access module's tables, in the <c>access</c> schema: roles (task C2). Role assignments and the authz version come with C4.</summary>
internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "access";

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<RoleTemplateGrant> RoleTemplateGrants => Set<RoleTemplateGrant>();
}
