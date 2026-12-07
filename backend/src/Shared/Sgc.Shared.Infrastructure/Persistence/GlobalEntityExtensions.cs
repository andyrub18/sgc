using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Declares the few entities that no tenant owns (ADR-0005), such as <c>tenancy.tenants</c> or the permission catalog.</summary>
public static class GlobalEntityExtensions
{
    /// <summary>The model annotation set by <see cref="IsGlobal"/>.</summary>
    public const string Annotation = "Sgc:Global";

    /// <summary>
    /// Marks the entity as global: it has no tenant, no tenant query filter and no row-level security.
    /// Every entity of a module's DbContext is either <see cref="Kernel.ITenantOwned"/> or marked global.
    /// </summary>
    /// <param name="builder">The entity's configuration.</param>
    public static EntityTypeBuilder IsGlobal(this EntityTypeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.HasAnnotation(Annotation, true);
    }

    /// <inheritdoc cref="IsGlobal(EntityTypeBuilder)"/>
    public static EntityTypeBuilder<TEntity> IsGlobal<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.HasAnnotation(Annotation, true);
    }
}
