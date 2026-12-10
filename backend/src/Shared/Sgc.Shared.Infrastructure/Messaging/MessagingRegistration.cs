using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration.Model;
using JasperFx.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// Registers Wolverine (ADR-0010): a durable inbox and outbox in the <see cref="Schema"/> schema of the shared database,
/// durable local queues, and the tenant and the request's origin restored for each message. Integration events are published by saving
/// the aggregates that raised them (<see cref="Kernel.AggregateRoot"/>), in the same transaction.
/// </summary>
public static class MessagingRegistration
{
    /// <summary>The schema of Wolverine's tables. The migration service creates it (<see cref="CreateMessageStorageAsync"/>), never the Host.</summary>
    public const string Schema = "wolverine";

    /// <summary>
    /// Adds Wolverine on <c>ConnectionStrings:sgc</c>. Startup fails when that connection string is missing, or when the message storage
    /// hasn't been created (<see cref="CreateMessageStorageAsync"/>): the Host never changes the database schema.
    /// </summary>
    /// <remarks>
    /// Modules add their handlers with <see cref="AddMessageHandlers"/>. Each handler gets its own durable queue and retries,
    /// so a failing handler doesn't run the other handlers of the same event again (ADR-0019).
    /// </remarks>
    public static IServiceCollection AddMessaging(this IServiceCollection services) =>
        services.AddTenantContext().AddWolverine(ExtensionDiscovery.ManualOnly, Configure);

    /// <summary>Adds the message handlers of <paramref name="assembly"/>: its public <c>*Handler</c> classes (ADR-0019).</summary>
    public static IServiceCollection AddMessageHandlers(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return services.ConfigureWolverine(options => options.Discovery.IncludeAssembly(assembly));
    }

    /// <summary>
    /// Creates Wolverine's tables in the <see cref="Schema"/> schema, or updates them to the version in use. Running it again changes nothing.
    /// The migration service calls it, as the role that owns the schema. It configures Wolverine as <see cref="AddMessaging"/> does,
    /// so that the tables match what the Host expects, but doesn't start it.
    /// </summary>
    /// <param name="configuration">The configuration holding <c>ConnectionStrings:sgc</c>.</param>
    /// <param name="loggerFactory">Receives Wolverine's log messages.</param>
    /// <param name="ct">Cancels the migration.</param>
    public static async Task CreateMessageStorageAsync(IConfiguration configuration, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddConfiguration(configuration);
        builder.Services.AddSingleton(loggerFactory);
        builder.Services.AddMessaging();

        // Built but never started: no node joins, no queue listens, no handler runs.
        using var host = builder.Build();
        await host.SetupResources(ct);
    }

    private static void Configure(WolverineOptions options)
    {
        // Wolverine would otherwise scan the assembly that called it, or the entry assembly; modules add theirs explicitly.
        options.ApplicationAssembly = typeof(MessagingRegistration).Assembly;
        options.UseRuntimeCompilation();

        options.PersistMessagesWithPostgresqlUsingNamedConnection(ModuleDbContextRegistration.ConnectionStringName, Schema);
        options.AutoBuildMessageStorageOnStartup = AutoCreate.None;

        // Strongly-typed ids as UUID strings, as the API writes them (C6). System.Text.Json can't set their get-only Value, so without this
        // a message read back from the database (a restart, a scheduled retry, a replayed dead letter) would get empty ids.
        options.UseSystemTextJsonForSerialization(json => json.Converters.Add(new StronglyTypedIdJsonConverter()));

        // A message published inside a transaction waits in the database until the commit, then runs from a durable queue.
        // Each handler of an event has its own queue, so a failing handler is retried alone (ADR-0019).
        options.Policies.UseDurableLocalQueues();
        options.MultipleHandlerBehavior = MultipleHandlerBehavior.Separated;

        // ADR-0010, rule 3: two quick retries for a passing fault, three later ones for an outage (the message waits in the database),
        // then the dead-letter table (wolverine_dead_letters). Handlers are idempotent, so running one again is safe.
        // The first rule that matches applies: a message that can't succeed, such as one whose tenant isn't a tenant id, isn't retried.
        options.OnException<UnprocessableMessageException>().MoveToErrorQueue();
        options.OnAnyException()
            .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1))
            .Then.ScheduleRetry(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

        // ADR-0019: a handler is a public adapter that takes the message's IServiceProvider and hands the message to internal code.
        // That is service location by design, and the architecture tests keep handler signatures to it.
        options.ServiceLocationPolicy = ServiceLocationPolicy.AlwaysAllowed;

        // ADR-0005: each message runs in a scope of its own, with the tenant it was published for (MessageTenantMiddleware).
        // Since the handler takes the scope's IServiceProvider, Wolverine resolves all of the message's scoped services from that scope,
        // so the middleware's TenantContext is the instance that the handler's DbContext reads (OutboxTests checks it).
        options.Policies.AddMiddleware(typeof(MessageTenantMiddleware), MessageTenantMiddleware.AppliesTo);

        // ADR-0022: and with the origin of the request that led to it, from the envelope's headers and correlation id (MessageOriginMiddleware).
        options.Policies.AddMiddleware(typeof(MessageOriginMiddleware), MessageTenantMiddleware.AppliesTo);
    }
}
