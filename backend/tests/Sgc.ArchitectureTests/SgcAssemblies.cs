namespace Sgc.ArchitectureTests;

/// <summary>The SGC assemblies next to the tests (Host, migration service, modules, Contracts, Shared), except the tests themselves.</summary>
/// <remarks>Ee assemblies (ADR-0016) are included once this project references them.</remarks>
internal static class SgcAssemblies
{
    public static readonly string[] Paths =
    [
        .. Directory.GetFiles(AppContext.BaseDirectory, "Sgc.*.dll")
            .Where(path => !Path.GetFileName(path).StartsWith("Sgc.ArchitectureTests", StringComparison.Ordinal)),
    ];
}
