namespace Sgc.ArchitectureTests;

/// <summary>
/// The repository's <c>backend</c> folder, found from the test's output folder by <c>Directory.Packages.props</c>, which only that folder holds.
/// The solution file is at the repository root (ADR-0029), so it doesn't mark this folder.
/// </summary>
internal static class Backend
{
    private const string Marker = "Directory.Packages.props";

    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, Marker)))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"{Marker} not found above {AppContext.BaseDirectory}.");
    }
}
