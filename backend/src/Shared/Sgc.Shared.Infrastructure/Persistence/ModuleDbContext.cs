using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore.Internals;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// Base class for a module's DbContext (ADR-0002, ADR-0004). The module's tables go in its own Postgres schema,
/// the <see cref="IEntityTypeConfiguration{TEntity}"/> classes of its assembly are applied, the application generates every key,
/// strongly-typed ids are stored as <c>uuid</c> and instants as <c>timestamptz</c>.
/// Tenancy (ADR-0005): every entity is either <see cref="ITenantOwned"/> or marked global with
/// <see cref="GlobalEntityExtensions.IsGlobal"/>, or building the model fails. <see cref="ITenantOwned"/> entities get the
/// <see cref="TenantQueryFilter"/>, and their <c>tenant_id</c> becomes a concurrency token, so an update or delete
/// only reaches a row of the current tenant.
/// Messaging (ADR-0010): <c>SaveChangesAsync</c> publishes the integration events of the saved aggregates (<see cref="AggregateRoot"/>)
/// through Wolverine's outbox, in the same transaction. Wolverine's envelope tables are mapped for that, as global tables outside the module's migrations.
/// Register it with <see cref="ModuleDbContextRegistration.AddModuleDbContext{TContext}"/>, which adds snake_case names
/// and keeps the migrations history in the same schema.
/// </summary>
/// <remarks>
/// Each context type has one fixed schema, because EF Core builds the model once per type.
/// The model and convention methods are sealed so that no module can skip these rules: configure the model in <see cref="ConfigureModel"/>.
/// </remarks>
public abstract class ModuleDbContext : DbContext
{
    /// <summary>The name of the query filter that limits <see cref="ITenantOwned"/> entities to the current tenant.</summary>
    public const string TenantQueryFilter = "tenant";

    private const string TimestampWithTimeZone = "timestamp with time zone";

    private static readonly PropertyInfo _currentTenantIdProperty =
        typeof(ModuleDbContext).GetProperty(nameof(CurrentTenantId), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly string _schema;

    /// <summary>Creates the context for the module that owns <paramref name="schema"/>.</summary>
    /// <param name="options">Options built by <see cref="ModuleDbContextRegistration.AddModuleDbContext{TContext}"/> or <c>UseModulePostgres</c>.</param>
    /// <param name="schema">The module's Postgres schema, such as <c>tenancy</c>.</param>
    /// <param name="tenantContext">The scope's tenant. A design-time factory passes a new <see cref="Tenancy.TenantContext"/>, which has none.</param>
    /// <exception cref="InvalidOperationException">
    /// The options weren't built by <c>UseModulePostgres</c> with this schema: the migrations history is elsewhere, or the tenant or outbox interceptors are missing.
    /// </exception>
    protected ModuleDbContext(DbContextOptions options, string schema, ITenantContext tenantContext)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ModuleDbContextRegistration.ThrowIfInvalidIdentifier(schema, nameof(schema));

        var historySchema = options.Extensions.OfType<RelationalOptionsExtension>().SingleOrDefault()?.MigrationsHistoryTableSchema;
        if (historySchema != schema)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} owns the schema '{schema}', but its options keep the migrations history in '{historySchema}'. "
                + "Build the options with AddModuleDbContext or UseModulePostgres and the same schema.");
        }

        // The outbox comes after the tenant interceptors, so that the tenant guard has accepted a save before its events are stored.
        var interceptors = (options.FindExtension<CoreOptionsExtension>()?.Interceptors ?? []).ToList();
        var tenantSave = interceptors.IndexOf(TenantSaveChangesInterceptor.Instance);
        var tenantRls = interceptors.IndexOf(TenantRlsConnectionInterceptor.Instance);
        var outbox = interceptors.IndexOf(IntegrationEventOutboxInterceptor.Instance);
        if (tenantSave < 0 || tenantRls < 0 || outbox < Math.Max(tenantSave, tenantRls))
        {
            throw new InvalidOperationException(
                $"{GetType().Name}'s options lack the tenant or outbox interceptors, or add the outbox before the tenant interceptors. "
                + "Build them with AddModuleDbContext or UseModulePostgres.");
        }

        _schema = schema;
        TenantContext = tenantContext;
    }

    /// <summary>The scope's tenant, read by the query filter and the tenant interceptors.</summary>
    internal ITenantContext TenantContext { get; }

    /// <summary>The integration events this context is publishing, read by the outbox interceptor.</summary>
    internal IntegrationEventOutbox IntegrationEvents { get; } = new();

    // Read by the tenant query filter each time a query runs, on the context that runs it. Throws when no tenant is set.
    private TenantId CurrentTenantId => TenantContext.TenantId;

    /// <inheritdoc />
    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(_schema);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
        ConfigureModel(modelBuilder);
        MapEnvelopeStorage(modelBuilder);
        LeaveGuidKeysToTheApplication(modelBuilder.Model);
        TenancyModelRules.ThrowIfUndeclared(modelBuilder.Model);
        AddTenantQueryFilters(modelBuilder);
    }

    /// <summary>Configures what the module's <see cref="IEntityTypeConfiguration{TEntity}"/> classes don't. Does nothing by default.</summary>
    /// <param name="modelBuilder">The module's model.</param>
    protected virtual void ConfigureModel(ModelBuilder modelBuilder)
    {
    }

    /// <inheritdoc />
    protected sealed override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Ids declared in the module, in its own Contracts (most of them) and in other modules' Contracts.
        configurationBuilder.AddStronglyTypedIds([GetType().Assembly, .. ReferencedSgcAssemblies()]);

        // ADR-0004: instants are timestamptz, stored in UTC (TimeProvider.GetUtcNow()). Calendar dates are DateOnly (date).
        configurationBuilder.Properties<DateTimeOffset>().HaveColumnType(TimestampWithTimeZone);
        configurationBuilder.Properties<DateTime>().HaveColumnType(TimestampWithTimeZone);
    }

    private IEnumerable<Assembly> ReferencedSgcAssemblies() =>
        GetType().Assembly.GetReferencedAssemblies()
            .Where(name => name.Name?.StartsWith("Sgc.", StringComparison.Ordinal) == true)
            .Select(Assembly.Load);

    // ADR-0005, layer 1: entity => entity.TenantId == this.CurrentTenantId, on each root entity type that is ITenantOwned.
    // Named, so that a module's own query filters don't replace it. TenantId is also a concurrency token: EF adds
    // "AND tenant_id = @original" to each UPDATE and DELETE, so a tracked entity that claims the current tenant
    // can't overwrite another tenant's row with the same id.
    private void AddTenantQueryFilters(ModelBuilder modelBuilder)
    {
        var currentTenantId = Expression.Property(Expression.Constant(this), _currentTenantIdProperty);
        var tenantOwnedTypes = modelBuilder.Model.GetEntityTypes()
            .Where(entityType => entityType.BaseType is null && !entityType.IsOwned() && typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType))
            .Select(entityType => entityType.ClrType)
            .ToList();

        foreach (var clrType in tenantOwnedTypes)
        {
            var entity = Expression.Parameter(clrType, "entity");
            var sameTenant = Expression.Equal(Expression.Property(entity, nameof(ITenantOwned.TenantId)), currentTenantId);
            var entityBuilder = modelBuilder.Entity(clrType);
            entityBuilder.HasQueryFilter(TenantQueryFilter, Expression.Lambda(sameTenant, entity));
            entityBuilder.Property(nameof(ITenantOwned.TenantId)).IsConcurrencyToken();
        }
    }

    // ADR-0010: the outbox adds envelope rows to the change tracker, so that the save inserts them in its own transaction.
    // Wolverine's tables have no tenant and no row-level security; the migration service creates them, not the module's migrations.
    private static void MapEnvelopeStorage(ModelBuilder modelBuilder)
    {
        modelBuilder.MapWolverineEnvelopeStorage(MessagingRegistration.Schema);
        modelBuilder.Entity<IncomingMessage>().IsGlobal();
        modelBuilder.Entity<OutgoingMessage>().IsGlobal();
    }

    // ADR-0004: the application creates every key (UUIDv7). By default EF Core treats a Guid key as generated on add,
    // so a new child entity added to a loaded aggregate would be saved as an UPDATE and fail.
    private static void LeaveGuidKeysToTheApplication(IMutableModel model)
    {
        var guidKeys = model.GetEntityTypes()
            .Select(entityType => entityType.FindPrimaryKey())
            .OfType<IMutableKey>()
            .SelectMany(key => key.Properties)
            .Where(property => property.ClrType == typeof(Guid));

        foreach (var property in guidKeys)
        {
            property.ValueGenerated = ValueGenerated.Never;
        }
    }
}
