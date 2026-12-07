using Mono.Cecil;

namespace Sgc.ArchitectureTests;

/// <summary>Time comes from the injected <see cref="TimeProvider"/>, never from the system clock (Phase 0 task C1).</summary>
/// <remarks>
/// Reads method bodies with Mono.Cecil rather than ArchUnitNET, because ArchUnitNET skips compiler-generated types
/// such as the one holding top-level statements (<c>Program.cs</c>).
/// </remarks>
public sealed class SystemClockTests
{
    private static readonly HashSet<string> _bannedClockReads =
    [
        "System.DateTime::get_Now",
        "System.DateTime::get_UtcNow",
        "System.DateTime::get_Today",
        "System.DateTimeOffset::get_Now",
        "System.DateTimeOffset::get_UtcNow",
        "System.TimeProvider::get_System",
    ];

    // The one allowed read: it registers the system clock that everything else gets injected.
    private static readonly ClockRead _clockRegistration = new(
        "Sgc.Shared.Infrastructure.SharedInfrastructureExtensions::AddSharedInfrastructure",
        "System.TimeProvider::get_System");

    // Every SGC assembly next to the tests (Host, migration service, modules, Contracts, Shared), except the tests themselves.
    // Ee assemblies (ADR-0016) are scanned once this project references them.
    private static readonly string[] _sgcAssemblies =
    [
        .. Directory.GetFiles(AppContext.BaseDirectory, "Sgc.*.dll")
            .Where(path => !Path.GetFileName(path).StartsWith("Sgc.ArchitectureTests", StringComparison.Ordinal)),
    ];

    [Fact]
    public void ScannedAssemblies_IncludeTheHostAndTheMigrationService()
    {
        var names = _sgcAssemblies.Select(Path.GetFileNameWithoutExtension).ToHashSet();

        Assert.Contains("Sgc.Host", names);
        Assert.Contains("Sgc.MigrationService", names);
    }

    [Fact]
    public void SgcCode_NeverReadsTheSystemClock()
    {
        var violations = _sgcAssemblies
            .SelectMany(FindClockReads)
            .Where(read => read != _clockRegistration)
            .Select(read => $"{read.Method} reads {read.Member}")
            .Distinct()
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Inject TimeProvider instead of reading the system clock:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void AllowedClockRead_StillExists()
    {
        Assert.Contains(_clockRegistration, _sgcAssemblies.SelectMany(FindClockReads));
    }

    private static List<ClockRead> FindClockReads(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        // GetTypes() includes nested and compiler-generated types: lambdas, async state machines, top-level statements.
        // A method group (ldftn) and an expression tree (ldtoken) also carry the member as their operand.
        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               let target = instruction.Operand as MethodReference
               where target is not null
               let member = $"{target.DeclaringType.FullName}::{target.Name}"
               where _bannedClockReads.Contains(member)
               select new ClockRead($"{type.FullName}::{method.Name}", member),
        ];
    }

    private sealed record ClockRead(string Method, string Member);
}
