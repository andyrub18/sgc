using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Sgc.ArchitectureTests.Canaries;
using Sgc.Shared.Kernel;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace Sgc.ArchitectureTests;

/// <summary>The rules of a module's <c>Domain</c> folder (<c>backend.md</c>, Domain; Phase 0 tasks I1 and C4).</summary>
public sealed class DomainTests
{
    private const string ModulePrefix = "Sgc.Modules.";

    // Invalid, NotFound, Conflict, Forbidden, Unavailable: Error's constructor is private, so its factories are the only way to create one.
    private static readonly HashSet<string> _errorFactories =
    [
        .. typeof(Error).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(Error))
            .Select(method => $"{typeof(Error).FullName}::{method.Name}"),
    ];

    // Every module assembly, its Contracts included.
    private static readonly string[] _modulePaths =
        [.. SgcAssemblies.Paths.Where(path => Path.GetFileName(path).StartsWith(ModulePrefix, StringComparison.Ordinal))];

    private static readonly Architecture _modules = new ArchLoader().LoadAssemblies([.. _modulePaths.Select(Assembly.LoadFrom)]).Build();

    private static readonly Architecture _canaries = new ArchLoader().LoadAssemblies(typeof(DomainUsingAspNetCore).Assembly).Build();

    public static TheoryData<string> DomainCanaries =>
    [
        typeof(DomainUsingEfCoreInAnAsyncMethod).FullName!,
        typeof(DomainUsingEfCoreInALambda).FullName!,
        typeof(DomainUsingAspNetCore).FullName!,
        typeof(DomainUsingSharedInfrastructure).FullName!,
    ];

    [Fact]
    public void Domain_UsesNoEfCoreAspNetCoreOrSharedInfrastructure()
    {
        // Positive results required: a namespace pattern that matched nothing would pass.
        var rule = StayOutOfInfrastructure(Types().That().ResideInNamespaceMatching(@"^Sgc\.Modules\.[^.]+\.Domain(\..+)?$"));

        ArchAssert.NoViolations(rule, _modules);
    }

    // The rule sees the framework's types: a module's Infrastructure folder uses EF Core.
    [Fact]
    public void TheDomainRule_SeesEfCore()
    {
        var rule = StayOutOfInfrastructure(Types().That().ResideInNamespaceMatching(@"^Sgc\.Modules\.[^.]+\.Infrastructure(\..+)?$"));

        Assert.False(rule.HasNoViolations(_modules));
    }

    // Each canary uses one forbidden namespace in one place: an async method's body, a lambda, or a method's body.
    [Theory]
    [MemberData(nameof(DomainCanaries))]
    public void TheDomainRule_SeesUsesInMethodBodiesAndLambdas(string canary)
    {
        var rule = StayOutOfInfrastructure(Types().That().HaveFullName(canary));

        Assert.False(rule.HasNoViolations(_canaries), $"The rule doesn't see what {canary} uses.");
    }

    // C4: a module returns the Errors its <Name>Errors class lists, so that one class holds every code the module answers with.
    // ErrorMessagesTests adds that each Error is created in a static field, where it reads the codes.
    [Fact]
    public void ModuleErrors_AreCreatedOnlyInTheModuleErrorsClass()
    {
        var creations = _modulePaths
            .SelectMany(path => MethodCalls.InFile(path).Select(call => (Module: ModuleName(path), Call: call)))
            .Where(creation => _errorFactories.Contains(creation.Call.Member))
            .ToList();

        Assert.NotEmpty(creations); // the rule would pass vacuously if the factories were renamed

        var violations = creations
            .Where(creation => creation.Call.Type != $"{ModulePrefix}{creation.Module}.Domain.{creation.Module}Errors")
            .Select(creation => $"{creation.Call.Method} calls {creation.Call.Member}")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Create a module's Errors in its Domain/<Name>Errors class, and return them from there:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    // backend.md: "Domain/ ... No EF Core / ASP.NET Core references". Shared.Infrastructure wraps both, so it counts as them.
    private static ArchRule<IType> StayOutOfInfrastructure(GivenTypesConjunction types) => types
        .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Microsoft\.(EntityFrameworkCore|AspNetCore)(\..+)?$")
        .AndShould().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Sgc\.Shared\.Infrastructure(\..+)?$")
        .Because("a module's Domain holds its business rules, apart from persistence and HTTP (backend.md, Domain)");

    // Sgc.Modules.Tenancy and Sgc.Modules.Tenancy.Contracts are both the module Tenancy.
    private static string ModuleName(string path) => Path.GetFileNameWithoutExtension(path)[ModulePrefix.Length..].Split('.')[0];
}
