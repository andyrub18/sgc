using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Registers a module's <see cref="ModuleDbContext"/> on the shared Postgres database (ADR-0004).</summary>
public static partial class ModuleDbContextRegistration
{
    /// <summary>The connection string every module uses: <c>ConnectionStrings:sgc</c>.</summary>
    public const string ConnectionStringName = "sgc";

    /// <summary>The migrations history table. Each module has its own, in its own schema.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Registers <typeparamref name="TContext"/> with <see cref="UseModulePostgres(DbContextOptionsBuilder, string, string)"/>,
    /// and the scoped tenant context it needs.
    /// The connection string is read when the context is first resolved, so a host can start before a database is configured.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration holding <c>ConnectionStrings:sgc</c>.</param>
    /// <param name="schema">The module's schema: the same value the context passes to <see cref="ModuleDbContext"/>.</param>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema)
        where TContext : ModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ThrowIfInvalidIdentifier(schema, nameof(schema));

        return services.AddTenantContext().AddDbContext<TContext>(options => options.UseModulePostgres(
            configuration.GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"The connection string '{ConnectionStringName}' is not configured."),
            schema));
    }

    /// <summary>
    /// Configures Npgsql with snake_case names, keeps the migrations history in <paramref name="schema"/>
    /// (<c>&lt;schema&gt;.__ef_migrations_history</c>), and adds the tenant interceptors: tenant stamping on save,
    /// and the row-level security setting on every connection (ADR-0005). Use it directly in design-time factories and tests.
    /// </summary>
    /// <param name="optionsBuilder">The options to configure.</param>
    /// <param name="connectionString">The Postgres connection string.</param>
    /// <param name="schema">The module's schema.</param>
    public static DbContextOptionsBuilder UseModulePostgres(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString,
        string schema)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ThrowIfInvalidIdentifier(schema, nameof(schema));

        return optionsBuilder
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(TenantSaveChangesInterceptor.Instance, TenantRlsConnectionInterceptor.Instance);
    }

    /// <inheritdoc cref="UseModulePostgres(DbContextOptionsBuilder, string, string)"/>
    public static DbContextOptionsBuilder<TContext> UseModulePostgres<TContext>(
        this DbContextOptionsBuilder<TContext> optionsBuilder,
        string connectionString,
        string schema)
        where TContext : ModuleDbContext =>
        (DbContextOptionsBuilder<TContext>)UseModulePostgres((DbContextOptionsBuilder)optionsBuilder, connectionString, schema);

    /// <summary>Schema and table names are unquoted Postgres identifiers, so that grants and SQL can name them as written.</summary>
    internal static void ThrowIfInvalidIdentifier(string name, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, paramName);
        if (!Identifier().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid name: use lowercase letters, digits and underscores, starting with a letter.",
                paramName);
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex Identifier();
}
