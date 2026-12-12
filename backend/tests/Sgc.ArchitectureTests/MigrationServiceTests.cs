using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.ArchitectureTests;

/// <summary>
/// The migration service runs as <c>sgc_migrator</c>, which bypasses row-level security, so it builds only what migrating needs (task H2):
/// each module's persistence, and never messaging, whose handlers would run as that role.
/// </summary>
public sealed class MigrationServiceTests
{
    private const string ModuleNamespacePrefix = "Sgc.Modules.";

    private const string RunMigrations = "Sgc.Shared.Infrastructure.Persistence.DatabaseMigration::RunAsync";

    private const string CreateMessageStorage = "Sgc.Shared.Infrastructure.Messaging.MessagingRegistration::CreateMessageStorageAsync";

    private static readonly List<MethodCall> _calls = MethodCalls.Of("Sgc.MigrationService");

    [Fact]
    public void TheMigrationService_NeverRegistersMessaging()
    {
        Assert.DoesNotContain(_calls, call => call.Member == "Sgc.Shared.Infrastructure.Messaging.MessagingRegistration::AddMessaging");
    }

    // Task H2: the Host never changes the schema. Migrating also creates Wolverine's storage, which the Host only checks for.
    [Fact]
    public void OnlyTheMigrationService_RunsDatabaseMigration()
    {
        var calls = SgcAssemblies.Paths
            .SelectMany(path => MethodCalls.InFile(path).Select(call => (Assembly: Path.GetFileNameWithoutExtension(path), Call: call)))
            .ToList();
        var migrations = calls.Where(entry => entry.Call.Member == RunMigrations).ToList();
        var storage = calls.Where(entry => entry.Call.Member == CreateMessageStorage).ToList();

        Assert.NotEmpty(migrations); // the rule would pass vacuously if either method were renamed
        Assert.NotEmpty(storage);

        var violations = migrations.Where(entry => entry.Assembly != "Sgc.MigrationService")
            .Concat(storage.Where(entry => entry.Call.Type != "Sgc.Shared.Infrastructure.Persistence.DatabaseMigration"))
            .Select(entry => $"{entry.Call.Method} calls {entry.Call.Member}")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only the migration service migrates, through DatabaseMigration.RunAsync, which creates Wolverine's storage:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    // Phase 1 task A2: a seeder of the development tenant runs in the Host, as sgc_app. Registered in Add<Name>Persistence, which the migration service
    // calls, it would run there too, as sgc_migrator, which bypasses row-level security. No module has one before task D1: each new one meets the rule.
    [Fact]
    public void SeedersOfTheDevelopmentTenant_AreRegisteredOnlyInAModulesAddModule()
    {
        var register = $"{typeof(DevelopmentTenantSeederRegistration).FullName}::{nameof(DevelopmentTenantSeederRegistration.AddDevelopmentTenantSeeder)}";

        var violations = SgcAssemblies.Paths
            .SelectMany(MethodCalls.InFile)
            .Where(call => call.Member == register && !IsAModulesAddModule(call.Method))
            .Select(call => $"{call.Method} calls AddDevelopmentTenantSeeder")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only a module's Add<Name>Module registers a seeder of the development tenant, so that the migration service never runs it:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TheMigrationService_RegistersOnlyTheModulesPersistence()
    {
        var moduleCalls = _calls.Where(call => call.Member.StartsWith(ModuleNamespacePrefix, StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(moduleCalls); // the rule would pass vacuously if Program.cs moved
        Assert.All(moduleCalls, call => Assert.Matches(@"::Add[A-Za-z]+Persistence$", call.Member));
    }

    // Sgc.Modules.<Name>.<Name>Module::Add<Name>Module, and nothing else: not Add<Name>Persistence, nor a helper it calls.
    private static bool IsAModulesAddModule(string method)
    {
        if (method.Split("::") is not [var type, var name] || !type.StartsWith(ModuleNamespacePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var module = type[ModuleNamespacePrefix.Length..].Split('.')[0];
        return type == $"{ModuleNamespacePrefix}{module}.{module}Module" && name == $"Add{module}Module";
    }
}
