using System.Reflection;
using Sgc.Shared.Kernel;

namespace Sgc.ArchitectureTests;

/// <summary>
/// The public message handlers a module may have (ADR-0019). Wolverine calls only public classes, so a module's handler
/// is a public static adapter that hands the event to internal code: a <c>*Handler</c> class with no fields, whose only public members are
/// <c>Task Handle[Async](TEvent, IServiceProvider, CancellationToken)</c> methods, for concrete public integration events.
/// </summary>
internal static class MessageHandlerAdapters
{
    private const BindingFlags PublicMembers = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private const BindingFlags AllFields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static bool IsAdapter(Type type) =>
        type is { IsPublic: true, IsAbstract: true, IsSealed: true } // a public static class
        && type.Name.EndsWith("Handler", StringComparison.Ordinal)
        && type.GetFields(AllFields).Length == 0 // no state: the logic and its data live in the internal code it calls
        && type.GetMembers(PublicMembers) is { Length: > 0 } members
        && members.All(member => member is MethodInfo method && IsHandleMethod(method));

    private static bool IsHandleMethod(MethodInfo method) =>
        method.Name is "Handle" or "HandleAsync"
        && method.ReturnType == typeof(Task)
        && method.GetParameters() is [var message, var services, var cancellation]
        && message.ParameterType is { IsPublic: true, IsClass: true, IsAbstract: false } messageType // one event, not a base type or IIntegrationEvent
        && typeof(IIntegrationEvent).IsAssignableFrom(messageType)
        && services.ParameterType == typeof(IServiceProvider)
        && cancellation.ParameterType == typeof(CancellationToken);
}
