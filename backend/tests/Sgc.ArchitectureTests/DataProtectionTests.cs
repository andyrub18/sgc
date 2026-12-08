namespace Sgc.ArchitectureTests;

/// <summary>ADR-0020: Data Protection is configured in one place.</summary>
public sealed class DataProtectionTests
{
    // A second configuration elsewhere (another application name, key store or key lifetime) would change the key ring the session cookie depends on.
    // ASP.NET Core's own AddAuthentication and AddAntiforgery call AddDataProtection inside the framework, which only adds what's missing.
    [Fact]
    public void OnlyTheIdentityModule_ConfiguresDataProtection()
    {
        var configuring = SgcAssemblies.Paths
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Where(assembly => MethodCalls.Of(assembly).Exists(call => IsDataProtectionConfiguration(call.Member)));

        Assert.Equal(["Sgc.Modules.Identity"], configuring);
    }

    private static bool IsDataProtectionConfiguration(string member) =>
        member.StartsWith("Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions::", StringComparison.Ordinal)
        || member.StartsWith("Microsoft.AspNetCore.DataProtection.EntityFrameworkCoreDataProtectionExtensions::", StringComparison.Ordinal)
        || member.StartsWith("Microsoft.Extensions.DependencyInjection.DataProtectionServiceCollectionExtensions::", StringComparison.Ordinal);
}
