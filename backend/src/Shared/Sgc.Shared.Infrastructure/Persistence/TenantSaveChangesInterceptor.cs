using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// ADR-0005, layer 1: stamps the current tenant on new <see cref="ITenantOwned"/> entities, and refuses to save
/// an entity of another tenant or one whose tenant changed. Stateless: the tenant comes from the context being saved.
/// </summary>
internal sealed class TenantSaveChangesInterceptor : SaveChangesInterceptor
{
    public static readonly TenantSaveChangesInterceptor Instance = new();

    private TenantSaveChangesInterceptor()
    {
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ApplyTenant(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyTenant(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void ApplyTenant(DbContext? context)
    {
        if (context is not ModuleDbContext moduleContext)
        {
            return;
        }

        // SaveChanges detects changes after this interceptor runs; a changed TenantId must be seen now.
        context.ChangeTracker.DetectChanges();

        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var tenantId = moduleContext.TenantContext.TenantId; // throws without a tenant: no tenant data is written unscoped
            var property = entry.Property(nameof(ITenantOwned.TenantId));

            if (entry.State == EntityState.Added && entry.Entity.TenantId.Value == Guid.Empty)
            {
                property.CurrentValue = tenantId;
            }
            else if (entry.Entity.TenantId != tenantId || !Equals(property.OriginalValue, tenantId))
            {
                throw new InvalidOperationException(
                    $"A {entry.Metadata.DisplayName()} of another tenant can't be saved, and an entity's tenant never changes.");
            }
        }
    }
}
