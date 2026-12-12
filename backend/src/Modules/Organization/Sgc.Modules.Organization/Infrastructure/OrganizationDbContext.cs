using Microsoft.EntityFrameworkCore;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>The Organization module's tables, in the <c>organization</c> schema. Org units come with task B2, positions with B3, assignments with B4.</summary>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "organization";
}
