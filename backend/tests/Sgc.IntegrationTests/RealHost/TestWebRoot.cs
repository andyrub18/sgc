namespace Sgc.IntegrationTests.RealHost;

/// <summary>A web root that holds an SPA's <c>index.html</c>, for <see cref="HostFactoryOptions.WebRoot"/>. Disposing deletes it.</summary>
internal sealed class TestWebRoot : IDisposable
{
    /// <summary>The page's title, which only this <c>index.html</c> has.</summary>
    public const string Marker = "SGC test SPA";

    public TestWebRoot()
    {
        Path = Directory.CreateTempSubdirectory("sgc-web-root-").FullName;
        File.WriteAllText(System.IO.Path.Combine(Path, "index.html"), $"<!doctype html><title>{Marker}</title>");
    }

    public string Path { get; }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
