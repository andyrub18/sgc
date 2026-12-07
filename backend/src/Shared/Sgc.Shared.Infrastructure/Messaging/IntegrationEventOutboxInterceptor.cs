using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// ADR-0010: saving an aggregate publishes its integration events through Wolverine's outbox, in the same transaction.
/// Stateless: each <see cref="ModuleDbContext"/> keeps its own <see cref="IntegrationEventOutbox"/>.
/// </summary>
/// <remarks>
/// Registered after the tenant interceptors, so that the tenant guard has accepted the save before any event is stored.
/// Publishing is asynchronous: <c>SaveChanges</c> and <c>Commit</c> refuse to run while they'd have events to publish;
/// use <c>SaveChangesAsync</c> and <c>CommitAsync</c>.
/// </remarks>
internal sealed class IntegrationEventOutboxInterceptor : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    public static readonly IntegrationEventOutboxInterceptor Instance = new();

    private IntegrationEventOutboxInterceptor()
    {
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is ModuleDbContext context)
        {
            context.IntegrationEvents.DiscardUnfinishedSave(context);
            if (IntegrationEventOutbox.HasEventsToStore(context))
            {
                throw new InvalidOperationException(
                    $"{context.GetType().Name} has integration events to publish, which only SaveChangesAsync can do. Nothing was saved.");
            }
        }

        return result;
    }

    public async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ModuleDbContext context)
        {
            await context.IntegrationEvents.StoreAsync(context, cancellationToken);
        }

        return result;
    }

    public async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ModuleDbContext context)
        {
            await context.IntegrationEvents.SavedAsync(context);
        }

        return result;
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => DiscardSave(eventData.Context);

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        DiscardSave(eventData.Context);
        return Task.CompletedTask;
    }

    public void SaveChangesCanceled(DbContextEventData eventData) => DiscardSave(eventData.Context);

    public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        DiscardSave(eventData.Context);
        return Task.CompletedTask;
    }

    // EF Core reports a concurrency conflict here, and not through SaveChangesFailed.
    public InterceptionResult ThrowingConcurrencyException(ConcurrencyExceptionEventData eventData, InterceptionResult result)
    {
        DiscardSave(eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult> ThrowingConcurrencyExceptionAsync(
        ConcurrencyExceptionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        DiscardSave(eventData.Context);
        return ValueTask.FromResult(result);
    }

    // A context has one transaction at a time, so a new one means the previous one has ended, maybe disposed without a commit,
    // which EF Core doesn't report.
    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        TransactionEnded(eventData.Context);
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        TransactionEnded(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        TransactionEnded(eventData.Context);
        return result;
    }

    public ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection,
        TransactionEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        TransactionEnded(eventData.Context);
        return ValueTask.FromResult(result);
    }

    // Refused before the commit, so that the caller doesn't see a failure for data that is committed.
    public InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        if (eventData.Context is ModuleDbContext context && context.IntegrationEvents.IsAwaitingCommit(transaction))
        {
            throw new InvalidOperationException(
                $"The transaction of {context.GetType().Name} stored integration events, which only CommitAsync hands to their handlers. Nothing was committed.");
        }

        return result;
    }

    public async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ModuleDbContext context)
        {
            await context.IntegrationEvents.CommittedAsync(transaction);
        }
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => TransactionEnded(eventData.Context);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionEnded(eventData.Context);
        return Task.CompletedTask;
    }

    private static void DiscardSave(DbContext? context)
    {
        if (context is ModuleDbContext moduleContext)
        {
            moduleContext.IntegrationEvents.DiscardUnfinishedSave(moduleContext);
        }
    }

    private static void TransactionEnded(DbContext? context)
    {
        if (context is ModuleDbContext moduleContext)
        {
            moduleContext.IntegrationEvents.TransactionEnded();
        }
    }
}
