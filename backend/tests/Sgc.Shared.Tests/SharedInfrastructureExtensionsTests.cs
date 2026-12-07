using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure;

namespace Sgc.Shared.Tests;

public sealed class SharedInfrastructureExtensionsTests
{
    [Fact]
    public void AddSharedInfrastructure_RegistersTheSystemClock()
    {
        using var provider = new ServiceCollection().AddSharedInfrastructure().BuildServiceProvider();

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddSharedInfrastructure_KeepsAClockRegisteredBefore()
    {
        var fakeClock = new FixedClock();
        var services = new ServiceCollection().AddSingleton<TimeProvider>(fakeClock);

        using var provider = services.AddSharedInfrastructure().BuildServiceProvider();

        Assert.Same(fakeClock, provider.GetRequiredService<TimeProvider>());
    }

    private sealed class FixedClock : TimeProvider;
}
