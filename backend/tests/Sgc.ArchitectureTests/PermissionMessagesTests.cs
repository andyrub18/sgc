using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.ArchitectureTests;

/// <summary>
/// Every permission a role can give has a label and a description in each of the web app's languages, and so does the module that owns it
/// (Phase 1 task E9). The catalog serves names and reach, and the role's page and its editor show <c>web/messages/{fr,ht,en}.json</c>:
/// <c>permission_</c> and the name with its dots as underscores, the same with <c>_desc</c>, and <c>permissionModule_</c> and the module.
/// </summary>
/// <remarks>
/// The catalog is the real one: each module's <c>Add&lt;Name&gt;Module</c> registers its permissions, as in the Host. The permissions that
/// every signed-in user holds aren't in it: no role gives them. <c>web/src/features/roles/permission-labels.ts</c> lists the same
/// messages by permission, and the web tests compare the two.
/// </remarks>
public sealed class PermissionMessagesTests
{
    private const string PermissionPrefix = "permission_";
    private const string ModulePrefix = "permissionModule_";
    private const string DescriptionSuffix = "_desc";

    private static readonly Lazy<IReadOnlyList<PermissionDefinition>> _permissions = new(FindPermissions);

    public static TheoryData<string> Locales => ["fr", "ht", "en"];

    [Fact]
    public void Catalog_HasThePermissionsOfEveryModule()
    {
        // A module whose Add<Name>Module the scan missed would have its permissions unchecked.
        var modules = SgcAssemblies.Paths
            .Select(path => Path.GetFileNameWithoutExtension(path).Split('.'))
            .Where(name => name is [_, "Modules", _])
            .Select(name => name[2].ToLowerInvariant())
            .ToList();
        Assert.NotEmpty(modules);

        Assert.Equal(modules.Order(StringComparer.Ordinal), _permissions.Value.Select(permission => permission.Module).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Keys_AreDistinct()
    {
        // audit.read_all and audit.read.all would share one, and so would a permission named after another's description.
        var keys = _permissions.Value.SelectMany(KeysOf).ToList();

        Assert.Equal(keys.Distinct(), keys);
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryPermission_HasItsMessages(string locale)
    {
        var messages = WebMessages.Of(locale);

        var missing = ExpectedKeys()
            .Where(key => !messages.TryGetValue(key, out var message) || string.IsNullOrWhiteSpace(message))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"web/messages/{locale}.json doesn't have these messages. Add each to fr.json, ht.json and en.json, " +
            "and the permission to web/src/features/roles/permission-labels.ts:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryPermissionMessage_HasAPermission(string locale)
    {
        var expected = ExpectedKeys().ToHashSet(StringComparer.Ordinal);

        var orphans = WebMessages.Of(locale).Keys.Where(key =>
            (key.StartsWith(PermissionPrefix, StringComparison.Ordinal) || key.StartsWith(ModulePrefix, StringComparison.Ordinal)) &&
            !expected.Contains(key));

        Assert.Empty(orphans);
    }

    private static IEnumerable<string> ExpectedKeys() =>
        _permissions.Value.SelectMany(KeysOf)
            .Concat(_permissions.Value.Select(permission => ModulePrefix + permission.Module).Distinct());

    private static IEnumerable<string> KeysOf(PermissionDefinition permission)
    {
        var key = PermissionPrefix + permission.Name.Replace('.', '_');
        return [key, key + DescriptionSuffix];
    }

    // The permissions a role can give, from the catalog that the modules' own registrations make. Nothing connects to a database.
    private static List<PermissionDefinition> FindPermissions()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var registrations =
            from path in SgcAssemblies.Paths
            from type in Assembly.LoadFrom(path).GetExportedTypes()
            from method in type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            where method.Name.StartsWith("Add", StringComparison.Ordinal) && method.Name.EndsWith("Module", StringComparison.Ordinal)
            select method;
        foreach (var register in registrations)
        {
            register.Invoke(null, [services, configuration]);
        }

        using var provider = services.BuildServiceProvider();
        return [.. provider.GetRequiredService<PermissionCatalog>().Permissions.Where(permission => permission.Reach != PermissionReach.EveryUser)];
    }
}
