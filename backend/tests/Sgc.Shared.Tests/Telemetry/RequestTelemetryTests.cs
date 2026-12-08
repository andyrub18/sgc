using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Telemetry;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Sgc.Shared.Tests.Http;

namespace Sgc.Shared.Tests.Telemetry;

/// <summary>Task C7: a request's span and logs carry its tenant, and its span carries its user once authentication has run.</summary>
public sealed class RequestTelemetryTests : IDisposable
{
    private readonly TenantId _tenant = TenantId.New();
    private readonly TaskCompletionSource<Activity> _span = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ActivityListener _listener;

    public RequestTelemetryTests()
    {
        // Records the request spans of ASP.NET Core, as OpenTelemetry does in the Host. It also hears the requests of tests running at the same time,
        // so it keeps the one of this test's tenant. ASP.NET Core stops a request's span after sending the response, so the test waits for it.
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (Equals(activity.GetTagItem(TelemetryAttributes.TenantId), _tenant.ToString()))
                {
                    _span.TrySetResult(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARequestsSpan_CarriesItsTenant_AndItsUserOnceAuthenticated()
    {
        var user = Guid.CreateVersion7().ToString();
        await using var api = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/work");
        request.Headers.Add("X-Test-User", user);

        Assert.Equal("done", await (await api.Client.SendAsync(request, Ct)).Content.ReadAsStringAsync(Ct));

        var span = await SpanAsync();
        Assert.Equal(_tenant.ToString(), span.GetTagItem(TelemetryAttributes.TenantId));
        Assert.Equal(user, span.GetTagItem(TelemetryAttributes.UserId));
    }

    [Fact]
    public async Task AnAnonymousRequestsSpan_CarriesItsTenant_AndNoUser()
    {
        await using var api = await StartAsync();

        Assert.Equal("done", await api.Client.GetStringAsync(new Uri("/work", UriKind.Relative), Ct));

        var span = await SpanAsync();
        Assert.Equal(_tenant.ToString(), span.GetTagItem(TelemetryAttributes.TenantId));
        Assert.Null(span.GetTagItem(TelemetryAttributes.UserId));
    }

    // ADR-0005: logs carry tenant.id like traces, including the error log that the exception handler writes after the tenant middleware has returned.
    [Fact]
    public async Task TheLogsOfARequest_CarryItsTenant_EvenTheErrorLogOfAFailedRequest()
    {
        var logs = new ConcurrentBag<(LogLevel Level, string? Message, string? Error, object? Tenant)>();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection([new("Tenancy:DefaultTenantSlug", "demo")]);
        builder.AddServiceDefaults();
        builder.Services
            .AddErrorHandling()
            .AddTenantResolution(builder.Configuration)
            .AddSingleton<ITenantDirectory>(new FixedDirectory(_tenant))
            .ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(new SimpleLogRecordExportProcessor(new LogExporter(record => logs.Add((
                record.LogLevel,
                record.FormattedMessage,
                record.Exception?.Message,
                record.Attributes?.FirstOrDefault(attribute => attribute.Key == TelemetryAttributes.TenantId).Value))))));
        await using var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.MapGet("/work", (ILogger<RequestTelemetryTests> logger) =>
        {
            logger.LogInformation("Working");
            return "done";
        });
        app.MapGet("/fail", string () => throw new InvalidOperationException("The work failed."));
        await app.StartAsync(Ct);
        using var client = new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single()),
        };

        Assert.Equal("done", await client.GetStringAsync(new Uri("/work", UriKind.Relative), Ct));
        using var failed = await client.GetAsync(new Uri("/fail", UriKind.Relative), Ct);
        await app.StopAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(_tenant.ToString(), Assert.Single(logs, log => log.Message == "Working").Tenant);
        Assert.Equal(_tenant.ToString(), Assert.Single(logs, log => log.Level == LogLevel.Error && log.Error == "The work failed.").Tenant);
    }

    public void Dispose() => _listener.Dispose();

    private Task<Activity> SpanAsync() => _span.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

    private Task<TestApi> StartAsync()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("Tenancy:DefaultTenantSlug", "demo")]).Build();

        return TestApi.StartAsync(
            app =>
            {
                app.UseTenantResolution();

                // Stands for authentication, which comes after tenant resolution in the Host (D2).
                app.Use((context, next) =>
                {
                    if (context.Request.Headers.TryGetValue("X-Test-User", out var user))
                    {
                        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(SgcClaimTypes.UserId, user.ToString())], "test"));
                    }

                    return next(context);
                });

                app.MapGet("/work", (ILogger<RequestTelemetryTests> logger) =>
                {
                    logger.LogInformation("Working");
                    return "done";
                });
            },
            configureServices: services => services
                .AddTenantResolution(configuration)
                .AddSingleton<ITenantDirectory>(new FixedDirectory(_tenant)));
    }

    private sealed class FixedDirectory(TenantId tenant) : ITenantDirectory
    {
        public ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct) => ValueTask.FromResult<TenantId?>(tenant);
    }

    // Hands each exported log record to the test as it's exported: records are reused afterwards.
    private sealed class LogExporter(Action<LogRecord> record) : BaseExporter<LogRecord>
    {
        public override ExportResult Export(in Batch<LogRecord> batch)
        {
            foreach (var item in batch)
            {
                record(item);
            }

            return ExportResult.Success;
        }
    }
}
