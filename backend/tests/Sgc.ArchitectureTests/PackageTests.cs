using System.Text.Json;
using System.Xml.Linq;

namespace Sgc.ArchitectureTests;

/// <summary>
/// No package from ADR-0015's list to avoid, directly or through another package (Phase 0 task I1).
/// Read from the committed <c>packages.lock.json</c> of every project, which list every package restored, and from <c>Directory.Packages.props</c>.
/// </summary>
public sealed class PackageTests
{
    // ADR-0015, "Known packages to avoid", banned at every version (backend.md, Banned): an older version gets no fixes,
    // and updating it would cross into the commercial license. A family's other packages count too (MediatR.Contracts, Duende.BFF).
    private static readonly string[] _banned = ["MediatR", "AutoMapper", "MassTransit", "FluentAssertions", "Moq", "Duende"];

    private static readonly string[] _projects =
    [
        .. Directory.EnumerateFiles(Backend.Root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(folder => folder is "bin" or "obj"))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [InlineData("MediatR", true)]
    [InlineData("mediatr.contracts", true)] // NuGet ids ignore case
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", true)]
    [InlineData("Duende.BFF", true)]
    [InlineData("Duende.IdentityServer", true)]
    [InlineData("Moq", true)]
    [InlineData("Moq.AutoMock", true)]
    [InlineData("Moqzilla", false)]
    [InlineData("MediatRLike", false)]
    [InlineData("WolverineFx", false)]
    public void IsBanned_MatchesAPackageAndItsFamily_ButNotAPrefix(string id, bool banned)
    {
        Assert.Equal(banned, IsBanned(id));
    }

    // The scan reads the lock files: a project without one would escape it. Directory.Build.props turns them on for every project.
    [Fact]
    public void EveryProject_HasALockFile()
    {
        var missing = _projects.Where(project => !File.Exists(LockFileOf(project))).Select(project => Path.GetRelativePath(Backend.Root, project));

        Assert.True(_projects.Length > 10, $"Found only {_projects.Length} projects under {Backend.Root}.");
        Assert.Empty(missing);
    }

    [Fact]
    public void TheScan_SeesDirectAndTransitivePackages()
    {
        Assert.Contains("TngTech.ArchUnitNET", PackagesOf("Sgc.ArchitectureTests.csproj")); // a direct reference
        Assert.Contains("WolverineFx", PackagesOf("Sgc.Host.csproj")); // brought by WolverineFx.Postgresql, and not in Directory.Packages.props
        Assert.Contains("Microsoft.EntityFrameworkCore", DeclaredPackages());

        static IEnumerable<string> PackagesOf(string project) =>
            PackagesIn(LockFileOf(_projects.Single(path => Path.GetFileName(path) == project)));
    }

    [Fact]
    public void NoProject_UsesABannedPackage()
    {
        var found = _projects
            .SelectMany(project => PackagesIn(LockFileOf(project)).Select(package => (Source: Path.GetFileName(project), Package: package)))
            .Concat(DeclaredPackages().Select(package => (Source: "Directory.Packages.props", Package: package)))
            .Where(entry => IsBanned(entry.Package))
            .Select(entry => $"{entry.Source}: {entry.Package}")
            .Distinct()
            .ToList();

        Assert.True(
            found.Count == 0,
            "These packages are on ADR-0015's list to avoid. Use what the ADR names instead:" + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    // I6: Directory.Build.props prunes what WolverineFx.EntityFrameworkCore and JasperFx.RuntimeCompiler declare without loading it (12 MB).
    // A package that moves past a prune's version brings it all back into the image, with no error.
    [Theory]
    [InlineData("Sgc.Host.csproj")]
    [InlineData("Sgc.MigrationService.csproj")]
    public void TheShippedProjects_LeaveOutTheDesignTimePackages_ButKeepRoslynsCSharpCompiler(string project)
    {
        string[] designTime =
        [
            "Microsoft.EntityFrameworkCore.Design", "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.Workspaces.Common",
            "Microsoft.CodeAnalysis.Workspaces.MSBuild", "Microsoft.CodeAnalysis.VisualBasic", "Microsoft.Build.Framework", "Humanizer.Core",
        ];
        var packages = PackagesIn(LockFileOf(_projects.Single(path => Path.GetFileName(path) == project))).ToList();

        var found = packages.Intersect(designTime, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(
            found.Count == 0,
            $"{project} ships design-time packages again: {string.Join(", ", found)}. Raise the PrunePackageReference versions in "
                + "Directory.Build.props to the new ones, then run dotnet restore --force-evaluate.");

        // Wolverine compiles its handlers with it (ADR-0019).
        Assert.Contains("Microsoft.CodeAnalysis.CSharp", packages);
    }

    private static bool IsBanned(string id) =>
        _banned.Any(banned => id.Equals(banned, StringComparison.OrdinalIgnoreCase) || id.StartsWith(banned + ".", StringComparison.OrdinalIgnoreCase));

    private static string LockFileOf(string project) => Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json");

    // Every package of every target, direct or transitive. Project entries are SGC's own projects.
    private static IEnumerable<string> PackagesIn(string lockFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));

        return
        [
            .. from target in document.RootElement.GetProperty("dependencies").EnumerateObject()
               from package in target.Value.EnumerateObject()
               where package.Value.GetProperty("type").GetString() != "Project"
               select package.Name,
        ];
    }

    // The versions Central Package Management declares, used or not.
    private static IEnumerable<string> DeclaredPackages() =>
        XDocument.Load(Path.Combine(Backend.Root, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>();
}
