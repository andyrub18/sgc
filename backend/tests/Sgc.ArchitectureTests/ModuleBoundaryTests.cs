using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace Sgc.ArchitectureTests;

/// <summary>Module boundary rules from ADR-0002, checked for every module the Host registers.</summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulePrefix = "Sgc.Modules.";

    // The modules the Host's code uses. EveryModuleFolder_IsRegisteredInTheHost makes sure none is missing.
    private static readonly Assembly[] _modules =
    [
        .. Assembly.Load("Sgc.Host")
            .GetReferencedAssemblies()
            .Where(name => name.Name is { } n && n.StartsWith(ModulePrefix, StringComparison.Ordinal)
                && !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(Assembly.Load),
    ];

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

        var rule = Types().That().ResideInAssembly(self)
            .Should().NotDependOnAny(Types().That().ResideInAssembly(others[0], others[1..]))
            .Because("a module may use another module only through its Contracts (ADR-0002)");

        ArchAssert.NoViolations(rule, _architecture);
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
        var rule = Types().That().ResideInAssembly(Find(module))
            .And().DoNotHaveFullName(EntryClassName(module))
            .Should().NotBePublic()
            .Because("implementation types are internal; a module's only public type is its entry class (ADR-0002)")
            .WithoutRequiringPositiveResults();

        ArchAssert.NoViolations(rule, _architecture);
    }

    private static string EntryClassName(string module) => $"{ModulePrefix}{module}.{module}Module";

    private static Assembly Find(string module) => _modules.Single(assembly => ShortName(assembly) == module);

    private static string ShortName(Assembly assembly) => assembly.GetName().Name![ModulePrefix.Length..];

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
