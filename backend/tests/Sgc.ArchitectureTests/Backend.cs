namespace Sgc.ArchitectureTests;

/// <summary>The repository's <c>backend</c> folder, which holds <c>Sgc.slnx</c>, found from the test's output folder.</summary>
internal static class Backend
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Sgc.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"Sgc.slnx not found above {AppContext.BaseDirectory}.");
    }
}
