using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// ADR-0005: tenancy is declared, never assumed. An entity that is neither tenant-owned nor marked global would get
/// no query filter, no stamping and no row-level security; building the model fails instead.
/// </summary>
internal static class TenancyModelRules
{
    public static void ThrowIfUndeclared(IMutableModel model)
    {
        var problems = model.GetEntityTypes().Select(Problem).OfType<string>().ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Every entity must declare its tenancy (ADR-0005): implement ITenantOwned, or call IsGlobal() for the few global tables."
                + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }
    }

    private static string? Problem(IMutableEntityType entityType)
    {
        var name = entityType.DisplayName();
        var tenantOwned = IsTenantOwned(entityType);

        if (entityType.FindOwnership() is { } ownership)
        {
            // Owned data stored in its owner's row (or as JSON in it) is covered by the owner. In a table of its own, it isn't.
            var owner = ownership.PrincipalEntityType;
            var ownTable = !entityType.IsMappedToJson()
                && (entityType.GetTableName() != owner.GetTableName() || entityType.GetSchema() != owner.GetSchema());
            return ownTable && IsTenantOwned(OwnershipRoot(owner))
                ? $"- {name} is owned by a tenant-owned entity but has a table of its own: map it with ToJson(), or make it an ITenantOwned entity."
                : null;
        }

        var root = entityType.GetRootType();
        var global = root.FindAnnotation(GlobalEntityExtensions.Annotation)?.Value is true;

        if (entityType != root)
        {
            return tenantOwned && !IsTenantOwned(root)
                ? $"- {name} is ITenantOwned but its base type {root.DisplayName()} isn't: the tenant query filter applies to the base type."
                : null;
        }

        return (tenantOwned, global) switch
        {
            (true, true) => $"- {name} is ITenantOwned and also marked global.",
            (false, false) when entityType.HasSharedClrType =>
                $"- {name} (an implicit many-to-many join table) has no tenant: map the join as an ITenantOwned entity.",
            (false, false) => $"- {name} is neither ITenantOwned nor marked global. Children of a tenant-owned aggregate are ITenantOwned too.",
            _ => null,
        };
    }

    private static bool IsTenantOwned(IReadOnlyEntityType entityType) => typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType);

    private static IMutableEntityType OwnershipRoot(IMutableEntityType entityType) =>
        entityType.FindOwnership() is { } ownership ? OwnershipRoot(ownership.PrincipalEntityType) : entityType;
}
