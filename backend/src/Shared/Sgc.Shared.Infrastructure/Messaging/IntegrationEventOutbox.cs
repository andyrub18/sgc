using System.Data.Common;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore.Internals;
using Wolverine.Runtime;

namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// The integration events of one <see cref="ModuleDbContext"/> on their way to Wolverine (ADR-0010):
/// stored by a save, then handed to their queues once the transaction that stored them has committed.
/// </summary>
/// <remarks>
/// <para>
/// Saving stores each event as an envelope row in Wolverine's tables, through the context's own change tracker, so that the rows
/// commit or roll back with the business change. Until the commit, the envelopes wait here: a handler never runs for a change that isn't committed.
/// </para>
/// <para>
/// EF Core doesn't report every way a save or a transaction can end (a concurrency conflict, a transaction disposed without a commit),
/// so nothing here waits for a failure to be reported. Each save starts by discarding what an unfinished save left,
/// and envelopes are handed over only when the very transaction that stored them commits.
/// </para>
/// </remarks>
internal sealed class IntegrationEventOutbox
{
    private readonly List<AwaitingCommit> _awaitingCommit = [];
    private Save? _save;

    /// <summary>Stores the events of the aggregates being saved, in the save's transaction.</summary>
    public async Task StoreAsync(ModuleDbContext context, CancellationToken ct)
    {
        DiscardUnfinishedSave(context);

        var raisers = context.ChangeTracker.Entries<IHasIntegrationEvents>()
            .Select(entry => entry.Entity)
            .Where(entity => entity.IntegrationEvents.Count > 0)
            .ToList();

        if (raisers.Count == 0)
        {
            return;
        }

        // An ambient transaction commits out of this context's sight, so the envelopes would be handed over before it does.
        if (Transaction.Current is not null || context.Database.GetEnlistedTransaction() is not null)
        {
            throw new InvalidOperationException(
                $"{context.GetType().Name} has integration events to publish inside a TransactionScope, whose commit the outbox can't follow. "
                + "Use Database.BeginTransactionAsync instead. Nothing was saved.");
        }

        var services = ApplicationServices(context);
        var outbox = new DbContextOutbox(Runtime(context, services), []);
        outbox.Enroll(context);

        // The envelope carries the tenant, and the handler gets it back (MessageTenantMiddleware). Without a tenant, the handler runs without one.
        outbox.TenantId = context.TenantContext.HasTenant ? context.TenantContext.TenantId.ToString() : null;
        var origin = services?.GetService<RequestOrigin>();

        _save = new Save(outbox, raisers);
        try
        {
            foreach (var integrationEvent in raisers.SelectMany(raiser => raiser.IntegrationEvents))
            {
                ct.ThrowIfCancellationRequested();

                // Adds the envelope rows to the change tracker; the save inserts them with the business change.
                await outbox.PublishAsync(integrationEvent, Delivery(origin));
            }
        }
        catch
        {
            // EF Core doesn't report a failure of this step: leave no envelope row behind for the next save.
            DiscardUnfinishedSave(context);
            throw;
        }
    }

    /// <summary>Whether a save would have events to store.</summary>
    public static bool HasEventsToStore(DbContext context) =>
        context.ChangeTracker.Entries<IHasIntegrationEvents>().Any(entry => entry.Entity.IntegrationEvents.Count > 0);

    /// <summary>
    /// The save succeeded: the aggregates forget their events, and the envelopes go to their queues now, or when the
    /// caller's transaction commits.
    /// </summary>
    public async Task SavedAsync(DbContext context)
    {
        if (TakeSave() is not { } save)
        {
            return;
        }

        foreach (var raiser in save.Raisers)
        {
            raiser.ClearIntegrationEvents();
        }

        ForgetEnvelopeRows(context);

        if (context.Database.CurrentTransaction is { } transaction)
        {
            _awaitingCommit.Add(new AwaitingCommit(transaction.GetDbTransaction(), save.Outbox));
        }
        else
        {
            await EfCoreOutboxFlushing.FlushOutgoingMessagesAsync(save.Outbox);
        }
    }

    /// <summary>
    /// The save failed, was canceled, or ended without saying so: nothing was stored, and its envelope rows must not be inserted by a later save.
    /// The aggregates keep their events, so saving again publishes them once.
    /// </summary>
    public void DiscardUnfinishedSave(DbContext context)
    {
        if (TakeSave() is not null)
        {
            ForgetEnvelopeRows(context);
        }
    }

    /// <summary>Whether <paramref name="transaction"/> stored envelopes that its commit must hand to their queues.</summary>
    public bool IsAwaitingCommit(DbTransaction transaction) => _awaitingCommit.Exists(awaiting => awaiting.Transaction == transaction);

    /// <summary><paramref name="transaction"/> committed: the envelopes it stored go to their queues.</summary>
    public async Task CommittedAsync(DbTransaction transaction)
    {
        var committed = _awaitingCommit.Where(awaiting => awaiting.Transaction == transaction).ToArray();
        _awaitingCommit.Clear(); // any other transaction ended earlier without a commit

        foreach (var awaiting in committed)
        {
            await EfCoreOutboxFlushing.FlushOutgoingMessagesAsync(awaiting.Outbox);
        }
    }

    /// <summary>
    /// A transaction rolled back, or a new one began, so the previous one has ended: committed, rolled back, or disposed without a commit.
    /// Either way, envelopes still waiting for it will never be handed over by it.
    /// </summary>
    public void TransactionEnded() => _awaitingCommit.Clear();

    private Save? TakeSave()
    {
        var save = _save;
        _save = null;
        return save;
    }

    // Saved rows belong to Wolverine from now on, and unsaved ones must not be inserted by a later save.
    private static void ForgetEnvelopeRows(DbContext context)
    {
        var envelopeRows = context.ChangeTracker.Entries()
            .Where(entry => entry.Entity is IncomingMessage or OutgoingMessage)
            .ToList();

        foreach (var entry in envelopeRows)
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// The envelope also carries the origin of the scope that saves, and the handler gets it back (<see cref="MessageOriginMiddleware"/>, ADR-0022):
    /// the request's IP address and user agent as headers, the request's trace id as the correlation id. Without an origin, such as in a job,
    /// there are no headers, and the correlation id is the one Wolverine takes from the current trace.
    /// </summary>
    /// <remarks>
    /// In a handler, the scope's origin is the one its envelope brought, so an event raised by a handler keeps the origin of the request
    /// that started the chain, even when no span is recorded.
    /// </remarks>
    private static DeliveryOptions? Delivery(RequestOrigin? origin)
    {
        if (origin is null)
        {
            return null;
        }

        var delivery = new DeliveryOptions { CorrelationId = origin.CorrelationId };
        if (origin.IpAddress is { } ipAddress)
        {
            delivery.WithHeader(MessageOriginMiddleware.IpAddressHeader, ipAddress.ToString());
        }

        if (origin.UserAgent is { } userAgent)
        {
            delivery.WithHeader(MessageOriginMiddleware.UserAgentHeader, userAgent);
        }

        return delivery;
    }

    // The provider the context was resolved from: the scope of the request or message, whose origin it reads.
    private static IServiceProvider? ApplicationServices(ModuleDbContext context) =>
        context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;

    private static IWolverineRuntime Runtime(ModuleDbContext context, IServiceProvider? services) =>
        services?.GetService<IWolverineRuntime>()
        ?? throw new InvalidOperationException(
            $"{context.GetType().Name} has integration events to publish, but messaging isn't registered (AddMessaging), "
            + "or the context wasn't resolved from the service provider. Its events would be lost, so nothing was saved.");

    private sealed record Save(DbContextOutbox Outbox, List<IHasIntegrationEvents> Raisers);

    private sealed record AwaitingCommit(DbTransaction Transaction, DbContextOutbox Outbox);
}
