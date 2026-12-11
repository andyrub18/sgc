namespace Sgc.Shared.Tests;

public sealed class CiProbeTests
{
    [Fact]
    public void Fails() => Assert.Fail("A deliberate failure: CI must report it.");
}
