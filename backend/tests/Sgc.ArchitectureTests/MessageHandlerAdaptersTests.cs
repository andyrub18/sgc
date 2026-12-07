using Sgc.Shared.Kernel;

namespace Sgc.ArchitectureTests;

public sealed class MessageHandlerAdaptersTests
{
    [Fact]
    public void AStaticHandlerClass_WithOnlyHandleMethodsForIntegrationEvents_IsAnAdapter()
    {
        Assert.True(MessageHandlerAdapters.IsAdapter(typeof(ThingHappenedHandler)));
    }

    [Theory]
    [InlineData(typeof(InstanceThingHandler))] // not static
    [InlineData(typeof(ThingHappenedReaction))] // not named *Handler
    [InlineData(typeof(TextHandler))] // the message isn't an integration event
    [InlineData(typeof(ThingWithoutServicesHandler))] // doesn't take the message's services
    [InlineData(typeof(ThingWithHelperHandler))] // another public member
    [InlineData(typeof(AnyMessageHandler))] // every module's events: IIntegrationEvent itself
    [InlineData(typeof(ThingFamilyHandler))] // an abstract base of events
    [InlineData(typeof(CountingThingHandler))] // a field: state of its own
    public void AnythingElse_IsNotAnAdapter(Type type)
    {
        Assert.False(MessageHandlerAdapters.IsAdapter(type));
    }
}

public sealed record ThingHappened : IIntegrationEvent;

public static class ThingHappenedHandler
{
    public static Task HandleAsync(ThingHappened message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public sealed class InstanceThingHandler
{
    private readonly Task _done = Task.CompletedTask;

    public Task HandleAsync(ThingHappened message, IServiceProvider services, CancellationToken ct) => _done;
}

public static class ThingHappenedReaction
{
    public static Task HandleAsync(ThingHappened message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public static class TextHandler
{
    public static Task HandleAsync(string message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public static class ThingWithoutServicesHandler
{
    public static Task HandleAsync(ThingHappened message, CancellationToken ct) => Task.CompletedTask;
}

public abstract record ThingEvent : IIntegrationEvent;

public static class AnyMessageHandler
{
    public static Task HandleAsync(IIntegrationEvent message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public static class ThingFamilyHandler
{
    public static Task HandleAsync(ThingEvent message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

public static class CountingThingHandler
{
    private static int _handled;

    public static Task HandleAsync(ThingHappened message, IServiceProvider services, CancellationToken ct)
    {
        Interlocked.Increment(ref _handled);
        return Task.CompletedTask;
    }
}

public static class ThingWithHelperHandler
{
    public static Task HandleAsync(ThingHappened message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;

    public static int Helper() => 0;
}
