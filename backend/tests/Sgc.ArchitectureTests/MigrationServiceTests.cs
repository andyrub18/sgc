using Mono.Cecil;

namespace Sgc.ArchitectureTests;

/// <summary>
/// The migration service runs as <c>sgc_migrator</c>, which bypasses row-level security, so it builds only what migrating needs (task H2):
/// each module's persistence, and never messaging, whose handlers would run as that role.
/// </summary>
/// <remarks>Reads method bodies with Mono.Cecil, which sees the top-level statements of <c>Program.cs</c> (see <see cref="SystemClockTests"/>).</remarks>
public sealed class MigrationServiceTests
{
    private const string ModuleNamespacePrefix = "Sgc.Modules.";

    private static readonly List<Call> _calls = CallsOf(SgcAssemblies.Paths.Single(path => Path.GetFileNameWithoutExtension(path) == "Sgc.MigrationService"));

    [Fact]
    public void TheMigrationService_NeverRegistersMessaging()
    {
        Assert.DoesNotContain(_calls, call => call.Member == "Sgc.Shared.Infrastructure.Messaging.MessagingRegistration::AddMessaging");
    }

    [Fact]
    public void TheMigrationService_RegistersOnlyTheModulesPersistence()
    {
        var moduleCalls = _calls.Where(call => call.Member.StartsWith(ModuleNamespacePrefix, StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(moduleCalls); // the rule would pass vacuously if Program.cs moved
        Assert.All(moduleCalls, call => Assert.Matches(@"::Add[A-Za-z]+Persistence$", call.Member));
    }

    private static List<Call> CallsOf(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               let target = instruction.Operand as MethodReference
               where target is not null
               select new Call($"{type.FullName}::{method.Name}", $"{target.DeclaringType.FullName}::{target.Name}"),
        ];
    }

    private sealed record Call(string Method, string Member);
}
