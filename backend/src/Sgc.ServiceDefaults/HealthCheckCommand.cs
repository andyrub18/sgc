using System.Globalization;
using System.Net;

namespace Sgc.ServiceDefaults;

/// <summary>
/// The container's health check (I6): <c>dotnet Sgc.Host.dll --health-check</c> asks the running Host's <c>/health/live</c>, then exits
/// with 0 when it answers 200 and 1 otherwise. The chiseled image has no shell or curl, so the Host's own assembly checks it,
/// before building anything (Program.cs).
/// </summary>
public static class HealthCheckCommand
{
    /// <summary>The only argument of the command.</summary>
    public const string Argument = "--health-check";

    // The ports ASP.NET Core listens on over HTTP, separated by semicolons. The .NET images set it to 8080.
    private const string HttpPortsSetting = "ASPNETCORE_HTTP_PORTS";
    private const int DefaultPort = 8080;

    // Below the image's HEALTHCHECK timeout, so that a slow answer is reported as a failure, not killed.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(3);

    /// <summary>Whether the process was started to check the Host rather than to be it.</summary>
    public static bool IsRequested(string[] args) => args is [Argument];

    /// <summary>Asks the liveness endpoint on the first port of <c>ASPNETCORE_HTTP_PORTS</c>, and returns the exit code.</summary>
    public static Task<int> RunAsync(CancellationToken ct = default) => RunAsync(Environment.GetEnvironmentVariable(HttpPortsSetting), ct);

    internal static async Task<int> RunAsync(string? httpPorts, CancellationToken ct)
    {
        using var client = new HttpClient(CreateHandler()) { Timeout = _timeout };
        try
        {
            using var response = await client.GetAsync(LivenessUri(httpPorts), ct);
            return response.StatusCode == HttpStatusCode.OK ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return 1; // the timeout
        }
    }

    // Never through a proxy: HTTP_PROXY, which an install behind a corporate proxy may set, would take the loopback request elsewhere.
    internal static SocketsHttpHandler CreateHandler() => new() { UseProxy = false };

    // On the loopback address, which Kestrel's wildcard binding includes. Host filtering checks its Host header:
    // an install that restricts AllowedHosts includes 127.0.0.1. A port that doesn't parse is left to the Host, which refuses to start.
    internal static Uri LivenessUri(string? httpPorts)
    {
        var first = httpPorts?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var port = int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed is > 0 and <= IPEndPoint.MaxPort
            ? parsed
            : DefaultPort;
        return new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), port, ServiceDefaultsExtensions.LivenessPath).Uri;
    }
}
