using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Sgc.Shared.Infrastructure.Time;

/// <summary>
/// Time zones by their IANA names (<c>America/Port-au-Prince</c>), as a browser names its own (<c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>).
/// </summary>
/// <remarks>
/// The server keeps no zone of its own, and stores instants in UTC. A request that sends calendar days rather than instants, such as the people file
/// of the org chart's import (Phase 1 task B8), names the browser's zone, and the server turns each day into an instant with it, as the browser does
/// for a day picked on screen (owner's decision, 2026-12-15): each SaaS tenant's users get their own zone, and a day across a daylight-saving change
/// gets that day's offset. The image carries the zones' data (<c>-chiseled-extra</c>), which <see cref="AddTimeZoneDataCheck"/> checks at startup.
/// </remarks>
public static partial class TimeZones
{
    /// <summary>The longest name accepted: IANA's longest have about 30 characters (<c>America/Argentina/ComodRivadavia</c>).</summary>
    public const int NameMaxLength = 64;

    // A zone the data has: the product's first market. Without the data, .NET still knows UTC, so UTC proves nothing.
    private const string ProbeZone = "America/Port-au-Prince";

    /// <summary>
    /// The zone named <paramref name="name"/>, an IANA name. A name of anything but letters, digits, <c>_</c>, <c>+</c> and <c>-</c>,
    /// in segments separated by <c>/</c>, is refused before the lookup, so that it never reaches the file system as a path.
    /// </summary>
    /// <param name="name">The name, such as <c>America/Port-au-Prince</c> or <c>UTC</c>.</param>
    /// <param name="zone">The zone, or <see langword="null"/>.</param>
    /// <returns>Whether the zone is known.</returns>
    public static bool TryFind([NotNullWhen(true)] string? name, [NotNullWhen(true)] out TimeZoneInfo? zone)
    {
        zone = null;
        return name is { Length: > 0 and <= NameMaxLength } && NamePattern().IsMatch(name) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out zone);
    }

    /// <summary>
    /// The first instant of <paramref name="day"/> in <paramref name="zone"/>, in UTC: midnight, at that day's own offset. A day whose midnight
    /// the clocks skip starts when they jump forward, and one whose midnight they repeat starts at the first of the two.
    /// </summary>
    /// <param name="day">The day, after <see cref="DateOnly.MinValue"/> and before <see cref="DateOnly.MaxValue"/>: an offset could take the first
    /// or the last day out of <see cref="DateTimeOffset"/>'s range.</param>
    /// <param name="zone">The zone.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="day"/> is the first or the last day <see cref="DateOnly"/> has.</exception>
    public static DateTimeOffset StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (day == DateOnly.MinValue || day == DateOnly.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(day), day, "The first and the last day may fall outside the range of an instant.");
        }

        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // Skipped or repeated, midnight starts with the offset the day before ends with: that's when the clocks jump, or the first midnight.
        var offset = zone.IsInvalidTime(midnight) || zone.IsAmbiguousTime(midnight)
            ? zone.GetUtcOffset(midnight.AddTicks(-1))
            : zone.GetUtcOffset(midnight);
        return new DateTimeOffset(midnight, offset).ToUniversalTime();
    }

    /// <summary>
    /// Refuses to start the host without the time zones' data, which a chiseled image lacks unless it's the <c>-chiseled-extra</c> variant:
    /// an image without it fails its smoke test, rather than every import of a people file. The check runs before any hosted service starts.
    /// </summary>
    /// <param name="services">The service collection.</param>
    public static IServiceCollection AddTimeZoneDataCheck(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TimeZoneDataCheck>(_ => new TimeZoneDataCheck(ProbeZone)));
        return services;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_+\-]+(/[A-Za-z0-9_+\-]+)*\z")]
    private static partial Regex NamePattern();
}

/// <summary>Checks, while the host is starting, that <paramref name="probeZone"/> is known: the time zones' data is there.</summary>
/// <param name="probeZone">A zone that every copy of the data has.</param>
internal sealed class TimeZoneDataCheck(string probeZone) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(probeZone, out _))
        {
            throw new InvalidOperationException(
                $"The server has no time zone data: the zone {probeZone} is unknown. Requests that send days name the browser's zone, which the server "
                + "needs the data to read. Run the image built on the -chiseled-extra base, or install tzdata.");
        }

        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
