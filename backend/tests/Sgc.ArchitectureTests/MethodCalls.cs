using Mono.Cecil;

namespace Sgc.ArchitectureTests;

/// <summary>
/// The methods an SGC assembly calls, read from its method bodies with Mono.Cecil, which sees the top-level statements of <c>Program.cs</c>
/// (ArchUnitNET skips that compiler-generated type, see <see cref="SystemClockTests"/>).
/// </summary>
internal static class MethodCalls
{
    /// <summary>Every call in <paramref name="assemblyName"/>, one of <see cref="SgcAssemblies.Paths"/>.</summary>
    public static List<MethodCall> Of(string assemblyName)
    {
        using var module = ModuleDefinition.ReadModule(SgcAssemblies.Paths.Single(path => Path.GetFileNameWithoutExtension(path) == assemblyName));

        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               let target = instruction.Operand as MethodReference
               where target is not null
               select new MethodCall($"{type.FullName}::{method.Name}", $"{target.DeclaringType.FullName}::{target.Name}"),
        ];
    }
}

/// <summary>A call from <see cref="Method"/> to <see cref="Member"/>, both written <c>Namespace.Type::Name</c>.</summary>
internal sealed record MethodCall(string Method, string Member);
