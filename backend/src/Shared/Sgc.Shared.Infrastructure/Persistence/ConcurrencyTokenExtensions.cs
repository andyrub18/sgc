using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Optimistic concurrency for aggregates that have concurrent writers.</summary>
public static class ConcurrencyTokenExtensions
{
    /// <summary>The Postgres system column that changes on every update of a row.</summary>
    public const string XminColumn = "xmin";

    /// <summary>
    /// Uses Postgres's <c>xmin</c> system column as the entity's concurrency token, through a shadow property:
    /// the domain class gets no version field and the table gets no extra column.
    /// Saving a row that changed after it was read throws <see cref="DbUpdateConcurrencyException"/>.
    /// </summary>
    /// <param name="builder">The entity to protect.</param>
    public static EntityTypeBuilder<TEntity> HasXminConcurrencyToken<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Npgsql maps a uint row version to the xid type; the column already exists on every table.
        builder.Property<uint>(XminColumn).IsRowVersion();
        return builder;
    }
}
