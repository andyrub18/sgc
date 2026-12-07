namespace Sgc.ArchitectureTests;

/// <summary>
/// The migration service runs as <c>sgc_migrator</c>, which bypasses row-level security, so it builds only what migrating needs (task H2):
/// each module's persistence, and never messaging, whose handlers would run as that role.
/// </summary>
public sealed class MigrationServiceTests
{
    private const string ModuleNamespacePrefix = "Sgc.Modules.";

    private static readonly List<MethodCall> _calls = MethodCalls.Of("Sgc.MigrationService");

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
}
