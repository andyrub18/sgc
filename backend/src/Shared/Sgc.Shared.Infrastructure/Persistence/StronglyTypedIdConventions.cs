using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Stores strongly-typed ids (<see cref="IStronglyTypedId{TSelf}"/>) as their <see cref="Guid"/> value.</summary>
public static class StronglyTypedIdConventions
{
    /// <summary>
    /// Registers a value converter for every strongly-typed id declared in the shared kernel and in <paramref name="assemblies"/>.
    /// Call it from <c>ConfigureConventions</c> with the module's own assembly and the Contracts assemblies whose ids it stores.
    /// </summary>
    public static ModelConfigurationBuilder AddStronglyTypedIds(
        this ModelConfigurationBuilder configurationBuilder,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        var idTypes = assemblies
            .Append(typeof(TenantId).Assembly)
            .Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(IsStronglyTypedId);

        foreach (var idType in idTypes)
        {
            configurationBuilder.Properties(idType)
                .HaveConversion(typeof(StronglyTypedIdConverter<>).MakeGenericType(idType));
        }

        return configurationBuilder;
    }

    private static bool IsStronglyTypedId(Type type) =>
        type is { IsValueType: true, IsGenericTypeDefinition: false }
        && type.GetInterfaces().Any(contract => contract.IsGenericType
            && contract.GetGenericTypeDefinition() == typeof(IStronglyTypedId<>)
            && contract.GenericTypeArguments[0] == type);
}

/// <summary>Converts an id to its <see cref="Guid"/> and back.</summary>
internal sealed class StronglyTypedIdConverter<TId>() : ValueConverter<TId, Guid>(id => id.Value, value => Create(value))
    where TId : struct, IStronglyTypedId<TId>
{
    // Expression trees can't call static abstract members directly, so the converter goes through this method.
    private static TId Create(Guid value) => TId.From(value);
}
