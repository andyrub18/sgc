using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Features.DefaultRoles;

/// <summary>
/// Gives the scope's tenant its default roles (Phase 1 task C3): Tenant Admin, and a copy of each template (<see cref="RoleTemplates"/>),
/// named in the tenant's default language. Access's development seeder runs it for the demo tenant at each start.
/// </summary>
/// <remarks>
/// <para>It can run again, and changes only what a template added since its last run, as <c>role_template_grants</c> remembers it:</para>
/// <list type="bullet">
/// <item>a template it never gave the tenant: it creates its copy, Tenant Admin included;</item>
/// <item>a permission a template gained: it adds it to the copy that carries the template's key, edited or not, and to nothing else;</item>
/// <item>a copy the tenant deleted isn't created again, and a permission an administrator took away isn't given again (project owner, 2026-12-15);</item>
/// <item>it renames nothing and removes nothing: a role whose template SGC no longer ships is left alone.</item>
/// </list>
/// <para>
/// It runs in one transaction, under the tenant's roles lock, and checks names as the endpoints do: a user creating a role at the same moment
/// waits for it, then gets a 409 if they chose a template's name. A template whose name another role of the tenant already has is skipped,
/// and tried again at the next run.
/// </para>
/// </remarks>
internal sealed partial class DefaultRoles(
    AccessDbContext db,
    ITenantContext tenantContext,
    ITenancyQueries tenancy,
    RoleTemplates templates,
    PermissionCatalog catalog,
    TimeProvider clock,
    ILogger<DefaultRoles> logger)
{
    /// <summary>Gives the scope's tenant what its default roles lack, and saves it with the facts it raises.</summary>
    /// <param name="ct">Cancels the step: nothing is saved.</param>
    /// <returns>The template keys whose copy it created, changed, or skipped because its name is taken.</returns>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    public async Task<DefaultRolesResult> ApplyAsync(CancellationToken ct)
    {
        var roleCatalog = catalog.ForRoles();
        var now = clock.GetUtcNow();
        var (created, changed, skipped) = (new List<string>(), new List<string>(), new List<string>());

        // Read before the lock: Tenancy's context takes a connection of its own, which a run holding the lock shouldn't wait for.
        var locale = await tenancy.GetDefaultLocaleAsync(ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        var copies = await db.Roles.Where(role => role.TemplateKey != null).ToDictionaryAsync(role => role.TemplateKey!, StringComparer.Ordinal, ct);
        var grants = await db.RoleTemplateGrants.ToDictionaryAsync(grant => grant.TemplateKey, StringComparer.Ordinal, ct);

        // Tenant Admin: created once, and never deleted. It has no grant: it holds every permission, whatever the catalog becomes.
        if (!copies.ContainsKey(Role.TenantAdminKey))
        {
            var text = templates.TenantAdmin.TextIn(locale);
            var tenantAdmin = Role.CreateTenantAdmin(
                text.Name, text.Description, roleCatalog, await db.IsRoleNameTakenAsync(text.Name, except: null, ct), createdBy: null, now);
            if (tenantAdmin.IsSuccess)
            {
                db.Roles.Add(tenantAdmin.Value);
                created.Add(Role.TenantAdminKey);
            }
            else
            {
                skipped.Add(Role.TenantAdminKey);
            }
        }

        foreach (var template in templates.Copies)
        {
            if (grants.TryGetValue(template.Key, out var grant))
            {
                // Given before: only what the template gained since, to the copy if the tenant kept it.
                var gained = grant.NewPermissions(template);
                if (gained.Count == 0)
                {
                    continue;
                }

                // The copy may hold them already, given by an administrator: then it doesn't change.
                if (copies.TryGetValue(template.Key, out var copy) && copy.AddTemplatePermissions(gained, roleCatalog, now))
                {
                    changed.Add(template.Key);
                }

                grant.Record(template);
            }
            else if (copies.ContainsKey(template.Key))
            {
                // A copy with no grant: nothing creates one today. Remember the template's permissions as given, and leave the copy as it is.
                db.RoleTemplateGrants.Add(RoleTemplateGrant.Create(template));
            }
            else
            {
                var name = template.TextIn(locale).Name;
                var copy = Role.CreateFromTemplate(template, locale, roleCatalog, await db.IsRoleNameTakenAsync(name, except: null, ct), now);
                if (copy.IsFailure)
                {
                    // Another role has its name: no grant, so the next run tries again, once the tenant renamed theirs.
                    skipped.Add(template.Key);
                    continue;
                }

                db.Roles.Add(copy.Value);
                db.RoleTemplateGrants.Add(RoleTemplateGrant.Create(template));
                created.Add(template.Key);
            }
        }

        // Saving publishes the copies' RoleCreated and RoleChanged through the outbox, in the same transaction (ADR-0010).
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var result = new DefaultRolesResult(created, changed, skipped);
        if (result.Created.Count + result.Changed.Count > 0)
        {
            LogApplied(logger, result.Created, result.Changed);
        }

        if (result.Skipped.Count > 0)
        {
            LogSkipped(logger, result.Skipped);
        }

        return result;
    }

    // Template keys only: they're SGC's, not the tenant's. The logger writes a list as its items separated by commas.
    [LoggerMessage(Level = LogLevel.Information, Message = "Gave the default roles: created {Created}; changed {Changed}")]
    private static partial void LogApplied(ILogger logger, IReadOnlyList<string> created, IReadOnlyList<string> changed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped the default roles {Skipped}: another role of the tenant has the name")]
    private static partial void LogSkipped(ILogger logger, IReadOnlyList<string> skipped);
}

/// <summary>What a run of <see cref="DefaultRoles"/> did, by template key.</summary>
/// <param name="Created">The templates whose copy it created, Tenant Admin included.</param>
/// <param name="Changed">The templates whose copy got the permissions the template gained.</param>
/// <param name="Skipped">The templates whose copy it didn't create, because another role of the tenant has its name. The next run tries again.</param>
internal sealed record DefaultRolesResult(IReadOnlyList<string> Created, IReadOnlyList<string> Changed, IReadOnlyList<string> Skipped);
