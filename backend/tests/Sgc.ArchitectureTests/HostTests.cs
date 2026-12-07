namespace Sgc.ArchitectureTests;

/// <summary>What the Host must do at startup.</summary>
public sealed class HostTests
{
    // Task H3: the Host refuses to start unless it connects as sgc_app (ADR-0005). AppRoleCheckTests tests the check itself.
    [Fact]
    public void TheHost_ChecksItsDatabaseRole()
    {
        Assert.Contains(
            MethodCalls.Of("Sgc.Host"),
            call => call.Member == "Sgc.Shared.Infrastructure.Persistence.AppRoleCheckRegistration::AddAppRoleCheck");
    }
}
