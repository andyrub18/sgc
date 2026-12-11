using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Sgc.ArchitectureTests.Canaries;
using Sgc.Shared.Infrastructure.Persistence;
using Wolverine.EntityFrameworkCore.Internals;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace Sgc.ArchitectureTests;

/// <summary>
/// Persistence rules that keep each tenant's data in its tenant (ADR-0005) and the outbox whole (ADR-0010):
/// what may skip the tenancy layers, and which transactions and connections a module may use (Phase 0 task I1; <c>backend.md</c>, Persistence).
/// </summary>
public sealed partial class PersistenceTests
{
    private const string ModulePrefix = "Sgc.Modules.";

    // Wolverine's source generators emit internal types into every assembly that references it (see ModuleBoundaryTests).
    private const string GeneratedNamespace = "JasperFx.Generated";

    // CLAUDE.md, rule 1. IgnoreQueryFilters skips the tenant filter (every overload, the one that names a filter included).
    // A connection that EF Core doesn't open never gets app.tenant_id, so raw SQL on it sees no rows, or every tenant's once someone works around that.
    private static readonly HashSet<string> _tenancyBypasses =
    [
        "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions::IgnoreQueryFilters",
        "Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions::GetDbConnection",
    ];

    // The allow-listed system code that may bypass tenancy (CLAUDE.md, rule 1): full type names as Mono.Cecil writes them (a nested type's
    // separator is '/', where typeof(…).FullName has '+'), each with its reason in a comment. None needs it yet. Adding one is the owner's decision.
    private static readonly HashSet<string> _allowedTenancyBypasses = [];

    private static readonly HashSet<string> _efCoreSavepointMethods =
    [
        "CreateSavepoint", "CreateSavepointAsync", "RollbackToSavepoint", "RollbackToSavepointAsync", "ReleaseSavepoint", "ReleaseSavepointAsync",
    ];

    private static readonly HashSet<string> _adoNetTransactions = ["System.Data.Common.DbTransaction", "Npgsql.NpgsqlTransaction"];

    private static readonly string[] _sgcPaths = SgcAssemblies.Paths;

    private static readonly string[] _modulePaths =
        [.. _sgcPaths.Where(path => Path.GetFileName(path).StartsWith(ModulePrefix, StringComparison.Ordinal))];

    private static readonly Architecture _modules = new ArchLoader().LoadAssemblies([.. _modulePaths.Select(Assembly.LoadFrom)]).Build();

    private static readonly string _canaryPath = typeof(BypassesTenancy).Assembly.Location;

    public static TheoryData<string> Modules => [.. _modulePaths.Select(path => Path.GetFileNameWithoutExtension(path)!)];

    [Fact]
    public void SgcCode_BypassesTenancyOnlyWhereAllowed()
    {
        var violations = _sgcPaths
            .SelectMany(MethodCalls.InFile)
            .Where(call => _tenancyBypasses.Contains(call.Member) && !_allowedTenancyBypasses.Contains(call.Type))
            .Select(call => $"{call.Method} calls {call.Member}")
            .Distinct()
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Never skip the tenant query filter or open the DbContext's connection yourself (CLAUDE.md, rule 1). "
            + "Use Database.SqlQuery, ExecuteSql or FromSql for raw SQL:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TheTenancyRule_SeesEveryOverload_AndCallsInAsyncMethods()
    {
        var found = MethodCalls.InFile(_canaryPath).Where(call => _tenancyBypasses.Contains(call.Member)).ToList();

        Assert.Equal(_tenancyBypasses.Order(StringComparer.Ordinal), found.Select(call => call.Member).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(2, found.Where(call => call.Member.EndsWith("::IgnoreQueryFilters", StringComparison.Ordinal)).Select(call => call.Parameters).Distinct().Count());
        Assert.All(found, call => Assert.Equal(typeof(BypassesTenancy).FullName, call.Type));
    }

    // C5: rolling back to a savepoint doesn't drop the integration events saved after it, which would then be published for a change that never happened.
    // The SQL check reads string literals: SQL kept in a resource, a UTF-8 literal or another assembly's field escapes it.
    [Fact]
    public void Modules_NeverUseSavepoints()
    {
        var calls = _modulePaths
            .SelectMany(MethodCalls.InFile)
            .Where(UsesASavepoint)
            .Select(call => $"{call.Method} calls {call.Member}");
        var sql = _modulePaths
            .SelectMany(MethodCalls.StringsInFile)
            .Where(literal => SavepointSql().IsMatch(literal.Value))
            .Select(literal => $"{literal.Method} has the SQL \"{literal.Value}\"");
        var violations = calls.Concat(sql).Distinct().ToList();

        Assert.True(
            violations.Count == 0,
            "Modules don't use savepoints: rolling back to one doesn't drop the events saved after it (backend.md, Messaging):"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TheSavepointRule_SeesEfCoreAdoNetAndSql_ButNotAWholeRollback()
    {
        var calls = MethodCalls.InFile(_canaryPath);

        Assert.Equal(12, calls.Count(call => call.Type == typeof(UsesSavepoints).FullName && UsesASavepoint(call)));
        Assert.Contains(MethodCalls.StringsInFile(_canaryPath), literal => literal.Type == typeof(UsesSavepoints).FullName && SavepointSql().IsMatch(literal.Value));

        var rollbacks = calls.Where(call => call.Type == typeof(RollsBackATransaction).FullName && call.Member.Contains("::Rollback", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, rollbacks.Count);
        Assert.DoesNotContain(rollbacks, UsesASavepoint);
    }

    // A connection that EF Core doesn't open never gets app.tenant_id (backend.md, Persistence: no Dapper, no connection of your own).
    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_OpensNoConnectionOfItsOwn(string module)
    {
        var rule = OpenNoConnection(Types().That().ResideInAssembly(Assembly.Load(module)).And().DoNotResideInNamespace(GeneratedNamespace));

        ArchAssert.NoViolations(rule, _modules);
    }

    [Theory]
    [InlineData(typeof(OpensItsOwnConnection))] // Npgsql's data source and connection, in an async method
    [InlineData(typeof(UsesAnAdoNetConnection))] // ADO.NET's interface, in a lambda
    public void TheConnectionRule_SeesConnectionsInAsyncMethodsAndLambdas(System.Type canary)
    {
        var rule = OpenNoConnection(Types().That().HaveFullName(canary.FullName!));

        Assert.False(rule.HasNoViolations(new ArchLoader().LoadAssemblies(canary.Assembly).Build()), $"The rule doesn't see what {canary.Name} uses.");
    }

    // E1, C8: IsGlobal() skips the tenant query filter and row-level security. ADR-0005 lists the global tables, so a new one is a deliberate change here.
    // Read from each module's model, as its design-time factory builds it (no database needed), rather than from the IsGlobal() calls,
    // whose untyped overload doesn't say which entity it marks.
    [Fact]
    public void OnlyTheKnownTables_AreGlobal()
    {
        var models = ModuleModels();
        string[] everyModule = [typeof(IncomingMessage).FullName!, typeof(OutgoingMessage).FullName!]; // Wolverine's envelopes, mapped by ModuleDbContext
        var allowed = models.Keys
            .SelectMany(module => everyModule.Select(type => $"{module}: {type}"))
            .Append("Sgc.Modules.Tenancy: Sgc.Modules.Tenancy.Domain.Tenant") // tenancy.tenants, the tenants themselves
            .Append($"Sgc.Modules.Identity: {typeof(DataProtectionKey).FullName}") // the key ring of the whole deployment (ADR-0020)
            .ToHashSet(StringComparer.Ordinal);

        var global = models
            .SelectMany(model => GlobalEntities(model.Value).Select(entity => $"{model.Key}: {entity}"))
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(
            global.SetEquals(allowed),
            "A global table has neither the tenant query filter nor row-level security (ADR-0005). Global but not allowed:" + Environment.NewLine
            + string.Join(Environment.NewLine, global.Except(allowed).Order(StringComparer.Ordinal)) + Environment.NewLine
            + "Allowed but no longer global (remove it from the list):" + Environment.NewLine
            + string.Join(Environment.NewLine, allowed.Except(global).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void TheGlobalTablesRule_SeesOwnedAndDerivedTablesOfAGlobalEntity()
    {
        using var context = GlobalCanaryDbContext.Create();
        var model = context.GetService<IDesignTimeModel>().Model;
        var global = GlobalEntities(model).ToList();

        string Entity(System.Type type) => model.GetEntityTypes().Single(entity => entity.ClrType == type).Name;
        Assert.Contains(Entity(typeof(GlobalRoot)), global);
        Assert.Contains(Entity(typeof(DerivedGlobal)), global); // its own table (TPT)
        Assert.Contains(Entity(typeof(ItemDetail)), global); // an owned collection in its own table
        Assert.DoesNotContain(Entity(typeof(RowDetail)), global); // stored in its owner's row
        Assert.DoesNotContain(Entity(typeof(TenantRow)), global);
    }

    // Every entity type whose rows no tenant owns and that has a table of its own: one marked with IsGlobal(), and an owned or derived type of one
    // that has another table than its owner or base type (TenancyModelRules accepts those without the mark). Data stored in its owner's row,
    // or as JSON in it, belongs to that row.
    private static IEnumerable<string> GlobalEntities(IModel model) =>
        model.GetEntityTypes()
            .Where(entity => TenancyRoot(entity).FindAnnotation(GlobalEntityExtensions.Annotation)?.Value is true)
            .Where(entity => (entity.FindOwnership()?.PrincipalEntityType ?? entity.BaseType) is not { } parent
                || (!entity.IsMappedToJson() && (entity.GetTableName() != parent.GetTableName() || entity.GetSchema() != parent.GetSchema())))
            .Select(entity => entity.Name);

    // The entity whose declaration covers this one: its owner's, or its base type's, up to one that is neither owned nor derived.
    private static IReadOnlyEntityType TenancyRoot(IReadOnlyEntityType entity)
    {
        while ((entity.FindOwnership()?.PrincipalEntityType ?? entity.BaseType) is { } parent)
        {
            entity = parent;
        }

        return entity;
    }

    // The model of each module that has a DbContext, built by its design-time factory, by module assembly name.
    private static Dictionary<string, IModel> ModuleModels()
    {
        var models = new Dictionary<string, IModel>(StringComparer.Ordinal);
        foreach (var assembly in _modulePaths.Select(Assembly.LoadFrom))
        {
            var contexts = assembly.GetTypes().Count(type => type.IsSubclassOf(typeof(DbContext)) && !type.IsAbstract);
            var factories = assembly.GetTypes()
                .Where(type => !type.IsAbstract && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDesignTimeDbContextFactory<>)))
                .ToList();
            Assert.True(contexts == factories.Count, $"{assembly.GetName().Name} has {contexts} DbContexts and {factories.Count} design-time factories (backend.md, Migrations).");

            foreach (var factory in factories)
            {
                using var context = (DbContext)factory.GetMethod(nameof(IDesignTimeDbContextFactory<>.CreateDbContext))!
                    .Invoke(Activator.CreateInstance(factory, nonPublic: true), [Array.Empty<string>()])!;
                models.Add(assembly.GetName().Name!, context.GetService<IDesignTimeModel>().Model);
            }
        }

        Assert.Contains("Sgc.Modules.Tenancy", models.Keys); // the scan would pass vacuously if it found no model
        return models;
    }

    private static bool UsesASavepoint(MethodCall call)
    {
        var separator = call.Member.IndexOf("::", StringComparison.Ordinal);
        var type = call.Member[..separator];
        var name = call.Member[(separator + 2)..];

        return (type.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal) && _efCoreSavepointMethods.Contains(name))
            || (_adoNetTransactions.Contains(type)
                && (name is "Save" or "SaveAsync" or "Release" or "ReleaseAsync"
                    || (name is "Rollback" or "RollbackAsync" && call.Parameters.StartsWith("System.String", StringComparison.Ordinal))));
    }

    private static ArchRule<IType> OpenNoConnection(GivenTypesConjunction types) => types
        .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(
            @"^(Npgsql\.Npgsql(Connection|DataSource|MultiHostDataSource|DataSourceBuilder|SlimDataSourceBuilder|Command|Batch)"
            + @"|System\.Data\.Common\.Db(Connection|DataSource|Command|Batch)"
            + @"|System\.Data\.IDb(Connection|Command))$") // Dapper's extension methods take an IDbConnection
        .Because("a connection that EF Core doesn't open never gets app.tenant_id: use Database.SqlQuery, ExecuteSql or FromSql (ADR-0005)");

    [GeneratedRegex(@"\bsavepoint\b", RegexOptions.IgnoreCase)]
    private static partial Regex SavepointSql();
}
