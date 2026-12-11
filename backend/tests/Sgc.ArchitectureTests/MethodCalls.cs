using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Sgc.ArchitectureTests;

/// <summary>
/// The methods an SGC assembly calls, read from its method bodies with Mono.Cecil, which sees the top-level statements of <c>Program.cs</c>
/// (ArchUnitNET skips that compiler-generated type, see <see cref="SystemClockTests"/>).
/// </summary>
internal static class MethodCalls
{
    /// <summary>Every call in <paramref name="assemblyName"/>, one of <see cref="SgcAssemblies.Paths"/>.</summary>
    public static List<MethodCall> Of(string assemblyName) =>
        InFile(SgcAssemblies.Paths.Single(path => Path.GetFileNameWithoutExtension(path) == assemblyName));

    /// <summary>Every call in the assembly at <paramref name="assemblyPath"/>.</summary>
    /// <remarks>A method group (<c>ldftn</c>) and an expression tree (<c>ldtoken</c>) also carry the method as their operand, so they count as calls.</remarks>
    public static List<MethodCall> InFile(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               let target = instruction.Operand as MethodReference
               where target is not null
               select new MethodCall(
                   $"{type.FullName}::{method.Name}",
                   OwningType(type).FullName,
                   $"{target.DeclaringType.FullName}::{target.Name}",
                   string.Join(",", target.Parameters.Select(parameter => parameter.ParameterType.FullName))),
        ];
    }

    /// <summary>Every string literal (<c>ldstr</c>) in the assembly at <paramref name="assemblyPath"/>, such as the SQL of a raw query.</summary>
    public static List<StringLiteral> StringsInFile(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               where instruction.OpCode.Code == Code.Ldstr
               select new StringLiteral($"{type.FullName}::{method.Name}", OwningType(type).FullName, (string)instruction.Operand),
        ];
    }

    // The compiler puts a lambda's or an async method's code in a type it nests in the type that declares it, and names it with angle brackets
    // (<>c, <RunAsync>d__2). That code belongs to the declaring type. A nested type that the source declares is its own.
    private static TypeDefinition OwningType(TypeDefinition type)
    {
        while (type.DeclaringType is not null && type.Name.StartsWith('<'))
        {
            type = type.DeclaringType;
        }

        return type;
    }
}

/// <summary>A call from <see cref="Method"/> to <see cref="Member"/>, both written <c>Namespace.Type::Name</c>.</summary>
/// <param name="Method">The method that makes the call, compiler-generated ones included.</param>
/// <param name="Type">The type whose code makes the call: for a lambda or an async method, the type that declares it.</param>
/// <param name="Member">The method called.</param>
/// <param name="Parameters">The parameter types of <paramref name="Member"/>, separated by commas, to tell its overloads apart.</param>
internal sealed record MethodCall(string Method, string Type, string Member, string Parameters);

/// <summary>A string literal in <see cref="Method"/>, whose code belongs to <see cref="Type"/> (as in <see cref="MethodCall"/>).</summary>
internal sealed record StringLiteral(string Method, string Type, string Value);
