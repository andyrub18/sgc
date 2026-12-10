using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace Sgc.ArchitectureTests;

/// <summary>Module boundary rules from ADR-0002, checked for every module the Host registers.</summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulePrefix = "Sgc.Modules.";

    // Wolverine's source generators (JasperFx.SourceGenerator) emit internal types with the same names into every assembly that references it.
    private const string GeneratedNamespace = "JasperFx.Generated";

    // The modules the Host's code uses. EveryModuleFolder_IsRegisteredInTheHost makes sure none is missing.
    private static readonly Assembly[] _modules = [.. ModulesUsedBy("Sgc.Host")];

    private static readonly Architecture _architecture = new ArchLoader().LoadAssemblies(_modules).Build();

    public static TheoryData<string> Modules => new(_modules.Select(ShortName));

    [Fact]
    public void EveryModuleFolder_IsRegisteredInTheHost()
    {
        var onDisk = new DirectoryInfo(Path.Combine(FindBackendRoot(), "src", "Modules"))
            .GetDirectories()
            .Select(directory => directory.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(onDisk, _modules.Select(ShortName).Order(StringComparer.Ordinal));
    }

    // The migration service applies the migrations of the contexts that each module's Add<Name>Persistence registers:
    // a module it leaves out never gets its tables. MigrationServiceTests checks that it calls nothing else of the modules.
    [Fact]
    public void EveryModule_IsRegisteredInTheMigrationService()
    {
        Assert.Equal(
            _modules.Select(ShortName).Order(StringComparer.Ordinal),
            ModulesUsedBy("Sgc.MigrationService").Select(ShortName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_UsesOtherModulesOnlyThroughTheirContracts(string module)
    {
        var self = Find(module);
        var others = _modules.Where(assembly => assembly != self).ToArray();
        if (others.Length == 0)
        {
            return;
        }

        var rule = Types().That().ResideInAssembly(self).And().DoNotResideInNamespace(GeneratedNamespace)
            .Should().NotDependOnAny(Types().That().ResideInAssembly(others[0], others[1..]).And().DoNotResideInNamespace(GeneratedNamespace))
            .Because("a module may use another module only through its Contracts (ADR-0002)");

        ArchAssert.NoViolations(rule, _architecture);
    }

    [Fact]
    public void Contracts_UseOnlyTheKernelAndOtherContracts_AndAuditContractsOnlyTheKernel()
    {
        // backend.md's Module layout. Every Contracts project may implement Audit.Contracts' IAuditFact (ADR-0022),
        // so Audit.Contracts using another module's Contracts would put the two in a cycle.
        const string kernel = "Sgc.Shared.Kernel";
        const string auditContracts = "Sgc.Modules.Audit.Contracts";
        var contracts = SgcAssemblies.Paths
            .Where(path => path.EndsWith(".Contracts.dll", StringComparison.Ordinal))
            .Select(Assembly.LoadFrom)
            .ToList();

        var forbidden = contracts
            .SelectMany(assembly => assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(reference => reference.StartsWith("Sgc.", StringComparison.Ordinal))
                .Where(reference => reference != kernel
                    && (assembly.GetName().Name == auditContracts || !reference.EndsWith(".Contracts", StringComparison.Ordinal)))
                .Select(reference => $"{assembly.GetName().Name} -> {reference}"))
            .ToList();

        Assert.Contains(contracts, assembly => assembly.GetName().Name == auditContracts);
        Assert.Empty(forbidden);
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_HasAPublicStaticEntryClass(string module)
    {
        var entry = Find(module).GetType(EntryClassName(module));

        Assert.NotNull(entry);
        Assert.True(entry.IsPublic && entry.IsAbstract && entry.IsSealed, $"{entry.FullName} must be a public static class.");
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_ExposesOnlyItsEntryClass(string module)
    {
        // EF Core generates migrations as public classes and regenerates them on every change, so they're exempt.
        // Wolverine calls only public handler classes: the adapters ADR-0019 allows are exempt too.
        // Found by reflection: ArchUnitNET only resolves types inside the loaded assemblies, and Migration is in EF Core.
        var exempt = Find(module).GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Migration)) || MessageHandlerAdapters.IsAdapter(type))
            .Select(type => type.FullName)
            .ToHashSet(StringComparer.Ordinal);

        var rule = Types().That().ResideInAssembly(Find(module))
            .And().DoNotHaveFullName(EntryClassName(module))
            .And().FollowCustomPredicate(type => !exempt.Contains(type.FullName), "are not EF Core migrations or message handler adapters")
            .Should().NotBePublic()
            .Because("implementation types are internal; a module's only public types are its entry class, its migrations (ADR-0002) "
                + "and its message handler adapters (ADR-0019)")
            .WithoutRequiringPositiveResults();

        ArchAssert.NoViolations(rule, _architecture);
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_DoesNotUseWolverineDirectly(string module)
    {
        var rule = DoNotUseWolverineDirectly(Types().That().ResideInAssembly(Find(module)).And().DoNotResideInNamespace(GeneratedNamespace));

        ArchAssert.NoViolations(rule, _architecture);
    }

    [Fact]
    public void TheWolverineRule_SeesWolverineTypes()
    {
        // Shared.Infrastructure uses Wolverine: the rule must see it there, or a module could break it unseen.
        var infrastructure = typeof(MessagingRegistration).Assembly;
        var rule = DoNotUseWolverineDirectly(Types().That().ResideInAssembly(infrastructure).And().DoNotResideInNamespace(GeneratedNamespace));

        Assert.False(rule.HasNoViolations(new ArchLoader().LoadAssemblies(infrastructure).Build()));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_HasAtMostOneDbContext_DerivedFromModuleDbContext(string module)
    {
        var contexts = Find(module).GetTypes()
            .Where(type => type.IsSubclassOf(typeof(DbContext)) && !type.IsAbstract)
            .ToList();

        Assert.True(contexts.Count <= 1, $"{module} has {contexts.Count} DbContexts; a module owns one schema and one DbContext (ADR-0002).");
        Assert.All(contexts, context => Assert.True(
            context.IsSubclassOf(typeof(ModuleDbContext)),
            $"{context.FullName} must derive from ModuleDbContext, which applies the module schema and the persistence conventions."));
    }

    // ADR-0019: a module publishes by raising events on its aggregates and handles them through adapters. Used directly, Wolverine would publish
    // outside the business transaction (IMessageBus), read every tenant's envelopes (its tables are global), or set any tenant or origin on a scope.
    private static ArchRule<IType> DoNotUseWolverineDirectly(GivenTypesConjunction types) => types
        .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^(Wolverine|JasperFx)(\.(?!Generated$).+)?$") // all but GeneratedNamespace
        .AndShould().NotDependOnAnyTypesThat().HaveFullName(typeof(MessageTenantMiddleware).FullName!)
        .AndShould().NotDependOnAnyTypesThat().HaveFullName(typeof(MessageOriginMiddleware).FullName!)
        .Because("modules publish integration events by raising them on aggregates, and handle them through adapters (ADR-0010, ADR-0019)")
        .WithoutRequiringPositiveResults();

    private static string EntryClassName(string module) => $"{ModulePrefix}{module}.{module}Module";

    private static Assembly Find(string module) => _modules.Single(assembly => ShortName(assembly) == module);

    private static string ShortName(Assembly assembly) => assembly.GetName().Name![ModulePrefix.Length..];

    // A compiled assembly references only the assemblies its code uses, so these are the modules whose entry points it calls.
    private static IEnumerable<Assembly> ModulesUsedBy(string assemblyName) =>
        Assembly.Load(assemblyName)
            .GetReferencedAssemblies()
            .Where(name => name.Name is { } n && n.StartsWith(ModulePrefix, StringComparison.Ordinal)
                && !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(Assembly.Load);

    private static string FindBackendRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Sgc.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"Sgc.slnx not found above {AppContext.BaseDirectory}.");
    }
}
